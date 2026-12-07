namespace Sanctuary.Domain.Players;

/// <summary>A game account. A player signs in with an external identity (Twitch today).</summary>
public class Player
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Name shown in game. Defaults to the Twitch display name on first login.</summary>
    public string DisplayName { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset LastLoginAt { get; set; }

    public TwitchAccount? TwitchAccount { get; set; }
}
