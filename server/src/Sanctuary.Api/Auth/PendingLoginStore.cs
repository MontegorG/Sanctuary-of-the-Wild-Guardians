using System.Security.Cryptography;
using Microsoft.Extensions.Caching.Memory;

namespace Sanctuary.Api.Auth;

/// <summary>A sign-in that has started but the player hasn't finished on Twitch yet.</summary>
public sealed class PendingLogin
{
    public required string LoginId { get; init; }

    /// <summary>Twitch's device code. Stays on the server; the game client never sees it.</summary>
    public required string DeviceCode { get; init; }

    public required DateTimeOffset ExpiresAt { get; init; }

    public bool RememberDevice { get; init; }

    public TimeSpan Interval { get; set; }

    public DateTimeOffset NextPollAt { get; set; }

    /// <summary>Serializes polls for the same login so we never hit Twitch twice at once.</summary>
    public SemaphoreSlim Gate { get; } = new(1, 1);
}

/// <summary>
/// In-memory store of pending sign-ins. Fine for a single server instance (the free App Service tier).
/// If we ever scale out, move this to the database or a distributed cache.
/// </summary>
public sealed class PendingLoginStore(IMemoryCache cache)
{
    public PendingLogin Add(string deviceCode, DateTimeOffset now, TimeSpan lifetime, TimeSpan interval, bool rememberDevice = false)
    {
        var login = new PendingLogin
        {
            RememberDevice = rememberDevice,
            LoginId = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant(),
            DeviceCode = deviceCode,
            ExpiresAt = now + lifetime,
            Interval = interval,
            NextPollAt = now,
        };
        cache.Set(Key(login.LoginId), login, login.ExpiresAt);
        return login;
    }

    public PendingLogin? Get(string loginId, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(loginId) || !cache.TryGetValue(Key(loginId), out PendingLogin? login) || login is null)
        {
            return null;
        }
        if (login.ExpiresAt <= now)
        {
            Remove(loginId);
            return null;
        }
        return login;
    }

    public void Remove(string loginId) => cache.Remove(Key(loginId));

    private static string Key(string loginId) => "pending-login:" + loginId;
}
