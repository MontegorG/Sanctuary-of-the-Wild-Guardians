namespace Sanctuary.Api.Twitch;

public sealed record DeviceAuthorization(
    string DeviceCode,
    string UserCode,
    string VerificationUri,
    int ExpiresInSeconds,
    int IntervalSeconds);

public enum TokenPollStatus
{
    /// <summary>The player hasn't finished signing in on Twitch yet.</summary>
    Pending,
    /// <summary>We polled too fast; wait longer.</summary>
    SlowDown,
    Success,
    /// <summary>The device code expired or was already used.</summary>
    Expired,
    /// <summary>Twitch returned an unexpected error.</summary>
    Failed,
}

public sealed record TokenPollResult(TokenPollStatus Status, string? AccessToken = null, string? Error = null);

public sealed record TwitchIdentity(string UserId, string Login, string DisplayName);

/// <summary>Talks to Twitch's OAuth and Helix APIs for player sign-in (device code flow).</summary>
public interface ITwitchAuthClient
{
    Task<DeviceAuthorization> StartDeviceAuthorizationAsync(CancellationToken ct);

    Task<TokenPollResult> PollDeviceTokenAsync(string deviceCode, CancellationToken ct);

    /// <summary>
    /// Validates the token with Twitch, checks it was issued to OUR client id, and returns the user's identity.
    /// Returns null if the token is invalid or belongs to another app.
    /// </summary>
    Task<TwitchIdentity?> GetIdentityAsync(string accessToken, CancellationToken ct);

    /// <summary>Best-effort revoke. We only need the token once, to learn who the player is.</summary>
    Task RevokeAsync(string accessToken, CancellationToken ct);
}
