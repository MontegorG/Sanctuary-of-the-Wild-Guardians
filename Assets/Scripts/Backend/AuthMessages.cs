/// <summary>
/// Every sign-in message the player can see on the start screen, in one place.
/// The start screen sizes its status line so the longest of these fits on one line,
/// so add any new message to <see cref="AllForSizing"/> too.
/// </summary>
public static class AuthMessages
{
    public const string Contacting = "Contacting the sanctuary...";
    public const string WelcomeBack = "Welcome back...";
    public const string Unreachable = "The sanctuary can't be reached. Please try again shortly.";
    public const string CouldNotStart = "Sign-in couldn't start. Please try again.";
    public const string LinkExpired = "The sign-in link expired. Press Login to try again.";
    public const string TwitchFailed = "Twitch sign-in failed. Please try again.";
    public const string SessionEnded = "Your session ended. Please log in again.";
    public const string Cancelled = "Sign-in cancelled.";

    public static string ApproveOnTwitch(string userCode) => $"Approve the sign-in on Twitch (code {userCode}).";

    public static readonly string[] AllForSizing =
    {
        Contacting, WelcomeBack, Unreachable, CouldNotStart, LinkExpired, TwitchFailed, SessionEnded, Cancelled,
        ApproveOnTwitch("WWWWWWWW"), // widest possible code
    };
}
