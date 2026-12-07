using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Sanctuary.Data;
using Sanctuary.Domain.Players;

namespace Sanctuary.Api.Auth;

/// <summary>Everything the game needs to stay signed in.</summary>
public sealed record AuthTokens(
    string SessionToken,
    DateTimeOffset ExpiresAt,
    string RefreshToken,
    DateTimeOffset RefreshExpiresAt,
    bool RememberDevice,
    Player Player);

public enum RefreshOutcome
{
    Ok,
    /// <summary>Unknown, expired or signed-out session: the player must sign in again.</summary>
    Invalid,
    /// <summary>An already-replaced token was used again (likely copied); the session was revoked.</summary>
    Reused,
}

public sealed record RefreshResult(RefreshOutcome Outcome, AuthTokens? Tokens = null);

/// <summary>Creates, refreshes (with rotation) and revokes device sessions.</summary>
public sealed class PlayerSessionService(
    SanctuaryDbContext db,
    SessionTokenService accessTokens,
    IOptions<JwtOptions> options,
    TimeProvider clock)
{
    private readonly JwtOptions _options = options.Value;

    public async Task<AuthTokens> CreateAsync(Player player, bool rememberDevice, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var refreshToken = NewRefreshToken();
        var session = new PlayerSession
        {
            PlayerId = player.Id,
            TokenHash = Hash(refreshToken),
            RememberDevice = rememberDevice,
            CreatedAt = now,
            LastUsedAt = now,
            ExpiresAt = now + Lifetime(rememberDevice),
        };
        db.PlayerSessions.Add(session);
        await db.SaveChangesAsync(ct);

        return Build(player, session, refreshToken);
    }

    public async Task<RefreshResult> RefreshAsync(string refreshToken, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return new RefreshResult(RefreshOutcome.Invalid);
        }

        var now = clock.GetUtcNow();
        var hash = Hash(refreshToken);
        var session = await db.PlayerSessions.Include(s => s.Player).ThenInclude(p => p.TwitchAccount)
            .FirstOrDefaultAsync(s => s.TokenHash == hash, ct);

        if (session is null)
        {
            // Not the current token. If it's the one we just replaced, someone is replaying an old token.
            var reused = await db.PlayerSessions.FirstOrDefaultAsync(s => s.PreviousTokenHash == hash, ct);
            if (reused is not null && reused.RevokedAt is null)
            {
                reused.RevokedAt = now;
                await db.SaveChangesAsync(ct);
                return new RefreshResult(RefreshOutcome.Reused);
            }
            return new RefreshResult(RefreshOutcome.Invalid);
        }

        if (!session.IsActive(now))
        {
            return new RefreshResult(RefreshOutcome.Invalid);
        }

        var next = NewRefreshToken();
        session.PreviousTokenHash = session.TokenHash;
        session.TokenHash = Hash(next);
        session.LastUsedAt = now;
        if (session.RememberDevice)
        {
            session.ExpiresAt = now + Lifetime(true); // sliding: playing keeps you signed in
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new RefreshResult(RefreshOutcome.Invalid);
        }

        return new RefreshResult(RefreshOutcome.Ok, Build(session.Player, session, next));
    }

    /// <summary>Signs this device out. Only the session's own player can do it.</summary>
    public async Task RevokeAsync(Guid sessionId, Guid playerId, CancellationToken ct)
    {
        var session = await db.PlayerSessions.FirstOrDefaultAsync(s => s.Id == sessionId && s.PlayerId == playerId, ct);
        if (session is { RevokedAt: null })
        {
            session.RevokedAt = clock.GetUtcNow();
            await db.SaveChangesAsync(ct);
        }
    }

    private AuthTokens Build(Player player, PlayerSession session, string refreshToken)
    {
        var access = accessTokens.Issue(player, session.Id);
        return new AuthTokens(access.Token, access.ExpiresAt, refreshToken, session.ExpiresAt, session.RememberDevice, player);
    }

    private TimeSpan Lifetime(bool rememberDevice) =>
        rememberDevice ? TimeSpan.FromDays(_options.RememberDeviceDays) : TimeSpan.FromHours(_options.SessionHours);

    private static string NewRefreshToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    internal static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
