namespace Sanctuary.Domain.Players;

/// <summary>
/// Links a Twitch user to a player. A Twitch user can be linked to at most one player
/// (unique index on <see cref="TwitchUserId"/>). We store identity only, never Twitch tokens.
/// </summary>
public class TwitchAccount
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid PlayerId { get; set; }

    public Player Player { get; set; } = null!;

    /// <summary>Twitch's stable numeric user id (as a string). Logins can change; this can't.</summary>
    public string TwitchUserId { get; set; } = string.Empty;

    /// <summary>Lowercase Twitch login name, refreshed on each sign-in.</summary>
    public string Login { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;

    public DateTimeOffset LinkedAt { get; set; }
}
