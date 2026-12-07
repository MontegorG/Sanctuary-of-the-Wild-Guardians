using Sanctuary.Api.Players;
using Sanctuary.Api.Twitch;

namespace Sanctuary.Api.Auth;

public sealed record StartLoginResponse(
    string LoginId,
    string UserCode,
    string VerificationUri,
    int ExpiresInSeconds,
    int PollIntervalSeconds);

public sealed record StartLoginRequest(bool RememberDevice = false);

public sealed record PollLoginRequest(string LoginId);

public sealed record RefreshRequest(string RefreshToken);

public sealed record PlayerDto(Guid Id, string DisplayName, string? TwitchLogin, DateTimeOffset CreatedAt)
{
    public static PlayerDto From(Domain.Players.Player p) => new(p.Id, p.DisplayName, p.TwitchAccount?.Login, p.CreatedAt);
}

/// <summary>
/// status is one of: pending, complete, expired, failed.
/// On complete: SessionToken is short-lived (sent as Bearer), RefreshToken renews it via /auth/refresh.
/// </summary>
public sealed record PollLoginResponse(
    string Status,
    int? PollIntervalSeconds = null,
    string? SessionToken = null,
    DateTimeOffset? ExpiresAt = null,
    string? RefreshToken = null,
    DateTimeOffset? RefreshExpiresAt = null,
    bool? RememberDevice = null,
    PlayerDto? Player = null)
{
    public static PollLoginResponse Complete(AuthTokens t) => new("complete",
        SessionToken: t.SessionToken, ExpiresAt: t.ExpiresAt,
        RefreshToken: t.RefreshToken, RefreshExpiresAt: t.RefreshExpiresAt,
        RememberDevice: t.RememberDevice, Player: PlayerDto.From(t.Player));
}

public static class AuthEndpoints
{
    public const string RateLimitPolicy = "auth";

    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/auth/twitch").RequireRateLimiting(RateLimitPolicy);

        // Step 1: the game asks to sign in. We start Twitch's device flow and hand back a link to open.
        group.MapPost("/device", async (StartLoginRequest? request, ITwitchAuthClient twitch, PendingLoginStore store, TimeProvider clock, CancellationToken ct) =>
        {
            DeviceAuthorization device;
            try
            {
                device = await twitch.StartDeviceAuthorizationAsync(ct);
            }
            catch (Exception ex) when (ex is TwitchApiException or HttpRequestException)
            {
                return Results.Problem("Could not reach Twitch to start sign-in.", statusCode: StatusCodes.Status502BadGateway);
            }

            var pending = store.Add(device.DeviceCode, clock.GetUtcNow(),
                TimeSpan.FromSeconds(device.ExpiresInSeconds), TimeSpan.FromSeconds(device.IntervalSeconds),
                request?.RememberDevice ?? false);

            return Results.Ok(new StartLoginResponse(
                pending.LoginId, device.UserCode, device.VerificationUri, device.ExpiresInSeconds, device.IntervalSeconds));
        });

        // Step 2: the game polls until the player has approved on Twitch. Then we issue a game session.
        group.MapPost("/device/poll", async (
            PollLoginRequest request,
            ITwitchAuthClient twitch,
            PendingLoginStore store,
            PlayerService players,
            PlayerSessionService sessions,
            TimeProvider clock,
            CancellationToken ct) =>
        {
            var pending = store.Get(request.LoginId, clock.GetUtcNow());
            if (pending is null)
            {
                return Results.Json(new PollLoginResponse("expired"), statusCode: StatusCodes.Status410Gone);
            }

            await pending.Gate.WaitAsync(ct);
            try
            {
                var now = clock.GetUtcNow();
                var interval = (int)pending.Interval.TotalSeconds;

                // Respect Twitch's polling interval even if the client polls faster.
                if (now < pending.NextPollAt)
                {
                    return Results.Ok(new PollLoginResponse("pending", interval));
                }

                TokenPollResult poll;
                try
                {
                    poll = await twitch.PollDeviceTokenAsync(pending.DeviceCode, ct);
                }
                catch (HttpRequestException)
                {
                    pending.NextPollAt = now + pending.Interval;
                    return Results.Ok(new PollLoginResponse("pending", interval)); // transient; try again
                }

                switch (poll.Status)
                {
                    case TokenPollStatus.Pending:
                        pending.NextPollAt = now + pending.Interval;
                        return Results.Ok(new PollLoginResponse("pending", interval));

                    case TokenPollStatus.SlowDown:
                        pending.Interval += TimeSpan.FromSeconds(5);
                        pending.NextPollAt = now + pending.Interval;
                        return Results.Ok(new PollLoginResponse("pending", (int)pending.Interval.TotalSeconds));

                    case TokenPollStatus.Expired:
                        store.Remove(pending.LoginId);
                        return Results.Json(new PollLoginResponse("expired"), statusCode: StatusCodes.Status410Gone);

                    case TokenPollStatus.Success:
                        store.Remove(pending.LoginId); // device codes are single use
                        var identity = await twitch.GetIdentityAsync(poll.AccessToken!, ct);
                        await twitch.RevokeAsync(poll.AccessToken!, ct); // we only needed it to learn who this is
                        if (identity is null)
                        {
                            return Results.Json(new PollLoginResponse("failed"), statusCode: StatusCodes.Status401Unauthorized);
                        }

                        var player = await players.SignInWithTwitchAsync(identity, ct);
                        var signedIn = await sessions.CreateAsync(player, pending.RememberDevice, ct);
                        return Results.Ok(PollLoginResponse.Complete(signedIn));

                    default:
                        store.Remove(pending.LoginId);
                        return Results.Json(new PollLoginResponse("failed"), statusCode: StatusCodes.Status502BadGateway);
                }
            }
            finally
            {
                pending.Gate.Release();
            }
        });

        // Renew a session without Twitch. Each refresh token works once; the response carries the next one.
        app.MapPost("/auth/refresh", async (RefreshRequest request, PlayerSessionService sessions, CancellationToken ct) =>
        {
            var result = await sessions.RefreshAsync(request.RefreshToken, ct);
            return result.Outcome == RefreshOutcome.Ok
                ? Results.Ok(PollLoginResponse.Complete(result.Tokens!))
                : Results.Json(new PollLoginResponse("expired"), statusCode: StatusCodes.Status401Unauthorized);
        }).RequireRateLimiting(RateLimitPolicy);

        // Sign this device out (the Quit button).
        app.MapPost("/auth/logout", async (System.Security.Claims.ClaimsPrincipal user, PlayerSessionService sessions, CancellationToken ct) =>
        {
            if (user.GetSessionId() is { } sessionId && user.GetPlayerId() is { } playerId)
            {
                await sessions.RevokeAsync(sessionId, playerId, ct);
            }
            return Results.NoContent();
        }).RequireAuthorization();

        return app;
    }
}
