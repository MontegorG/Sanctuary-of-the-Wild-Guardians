using Sanctuary.Api.Players;
using Sanctuary.Api.Twitch;

namespace Sanctuary.Api.Auth;

public sealed record StartLoginResponse(
    string LoginId,
    string UserCode,
    string VerificationUri,
    int ExpiresInSeconds,
    int PollIntervalSeconds);

public sealed record PollLoginRequest(string LoginId);

public sealed record PlayerDto(Guid Id, string DisplayName, string? TwitchLogin, DateTimeOffset CreatedAt);

/// <summary>status is one of: pending, complete, expired, failed.</summary>
public sealed record PollLoginResponse(
    string Status,
    int? PollIntervalSeconds = null,
    string? SessionToken = null,
    DateTimeOffset? ExpiresAt = null,
    PlayerDto? Player = null);

public static class AuthEndpoints
{
    public const string RateLimitPolicy = "auth";

    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/auth/twitch").RequireRateLimiting(RateLimitPolicy);

        // Step 1: the game asks to sign in. We start Twitch's device flow and hand back a link to open.
        group.MapPost("/device", async (ITwitchAuthClient twitch, PendingLoginStore store, TimeProvider clock, CancellationToken ct) =>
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
                TimeSpan.FromSeconds(device.ExpiresInSeconds), TimeSpan.FromSeconds(device.IntervalSeconds));

            return Results.Ok(new StartLoginResponse(
                pending.LoginId, device.UserCode, device.VerificationUri, device.ExpiresInSeconds, device.IntervalSeconds));
        });

        // Step 2: the game polls until the player has approved on Twitch. Then we issue a game session.
        group.MapPost("/device/poll", async (
            PollLoginRequest request,
            ITwitchAuthClient twitch,
            PendingLoginStore store,
            PlayerService players,
            SessionTokenService tokens,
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
                        var session = tokens.Issue(player);
                        return Results.Ok(new PollLoginResponse("complete",
                            SessionToken: session.Token,
                            ExpiresAt: session.ExpiresAt,
                            Player: new PlayerDto(player.Id, player.DisplayName, player.TwitchAccount?.Login, player.CreatedAt)));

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

        return app;
    }
}
