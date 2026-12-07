namespace Sanctuary.Domain.Players;

/// <summary>
/// A signed-in device. The device holds a refresh token; we store only its SHA-256 hash.
/// Each refresh replaces the token (rotation). If an old token is ever presented again,
/// it was probably copied, so the whole session is revoked.
/// </summary>
public class PlayerSession
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid PlayerId { get; set; }

    public Player Player { get; set; } = null!;

    /// <summary>Hash of the current refresh token.</summary>
    public string TokenHash { get; set; } = string.Empty;

    /// <summary>Hash of the token this one replaced, to detect reuse of a stolen token.</summary>
    public string? PreviousTokenHash { get; set; }

    /// <summary>True when the player chose "Remember this device": long, sliding lifetime.</summary>
    public bool RememberDevice { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset LastUsedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }

    public bool IsActive(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;
}
