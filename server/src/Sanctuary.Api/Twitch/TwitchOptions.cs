namespace Sanctuary.Api.Twitch;

public sealed class TwitchOptions
{
    public const string Section = "Twitch";

    /// <summary>The Twitch app's client id (public value, from dev.twitch.tv).</summary>
    public string ClientId { get; set; } = string.Empty;

    /// <summary>
    /// Only needed if the Twitch app is registered as a "Confidential" client.
    /// Keep it in user secrets / App Service settings, never in appsettings.json.
    /// </summary>
    public string? ClientSecret { get; set; }

    /// <summary>
    /// Space-separated scopes for player sign-in. Empty = identity only, which is all a player needs.
    /// Streamer scopes will be requested separately when a streamer starts hosting (Phase 4).
    /// </summary>
    public string PlayerScopes { get; set; } = string.Empty;

    public string AuthBaseUrl { get; set; } = "https://id.twitch.tv/oauth2/";

    public string HelixBaseUrl { get; set; } = "https://api.twitch.tv/helix/";
}
