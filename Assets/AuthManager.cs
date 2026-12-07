using System;
using System.Collections;
using Sanctuary.Backend;
using UnityEngine;

/// <summary>
/// Signs the player in with Twitch through the Sanctuary backend (Twitch device code flow).
/// 1. Ask the backend to start a sign-in; it returns a Twitch link.
/// 2. Open that link in the browser; the player approves on Twitch.
/// 3. Poll the backend until it confirms, then keep the game session token it returns.
/// Works the same in the standalone app and the WebGL build, and the Twitch token never reaches the client.
/// </summary>
public class AuthManager : MonoBehaviour
{
    public enum AuthStatus
    {
        SignedOut,
        Starting,
        WaitingForTwitch,
        SignedIn,
        Failed,
    }

    private const string TokenKey = "sanctuary.session.token";
    private const string ExpiryKey = "sanctuary.session.expiresAt";

    public AuthStatus Status { get; private set; } = AuthStatus.SignedOut;

    /// <summary>Short message for the UI, e.g. the code to confirm on Twitch or an error.</summary>
    public string StatusMessage { get; private set; } = string.Empty;

    /// <summary>The code shown on Twitch's page, so the player can check it matches.</summary>
    public string UserCode { get; private set; } = string.Empty;

    public string SessionToken { get; private set; }

    public PlayerDto CurrentPlayer { get; private set; }

    public bool IsSignedIn => Status == AuthStatus.SignedIn;

    public event Action<AuthStatus> StatusChanged;

    private Coroutine _signIn;

    private void Start()
    {
        // Resume a saved session if it hasn't expired; the backend confirms it's still valid.
        var saved = PlayerPrefs.GetString(TokenKey, string.Empty);
        if (!string.IsNullOrEmpty(saved) && !SavedSessionExpired())
        {
            _signIn = StartCoroutine(ResumeSession(saved));
        }
    }

    /// <summary>Starts sign-in. Safe to call repeatedly; does nothing if already signing in or signed in.</summary>
    public void BeginSignIn()
    {
        if (Status == AuthStatus.Starting || Status == AuthStatus.WaitingForTwitch || Status == AuthStatus.SignedIn)
        {
            return;
        }
        _signIn = StartCoroutine(SignInFlow());
    }

    public void CancelSignIn()
    {
        if (_signIn != null)
        {
            StopCoroutine(_signIn);
            _signIn = null;
        }
        if (Status != AuthStatus.SignedIn)
        {
            SetStatus(AuthStatus.SignedOut, string.Empty);
        }
    }

    public void SignOut()
    {
        CancelSignIn();
        SessionToken = null;
        CurrentPlayer = null;
        PlayerPrefs.DeleteKey(TokenKey);
        PlayerPrefs.DeleteKey(ExpiryKey);
        PlayerPrefs.Save();
        SetStatus(AuthStatus.SignedOut, string.Empty);
    }

    private IEnumerator SignInFlow()
    {
        SetStatus(AuthStatus.Starting, "Contacting the sanctuary...");

        ApiResult start = default;
        yield return ApiClient.PostJson("/auth/twitch/device", null, null, r => start = r);
        if (!start.IsSuccess)
        {
            Fail(start.IsNetworkError ? "Can't reach the game server. Is it running?" : "Sign-in couldn't start. Please try again.", start);
            yield break;
        }

        var login = start.Parse<StartLoginResponse>();
        UserCode = login.userCode;
        Application.OpenURL(login.verificationUri);
        SetStatus(AuthStatus.WaitingForTwitch, $"Approve the sign-in on Twitch (code {login.userCode}).");

        var interval = Mathf.Max(1, login.pollIntervalSeconds);
        var deadline = Time.realtimeSinceStartup + Mathf.Max(60, login.expiresInSeconds);

        while (Time.realtimeSinceStartup < deadline)
        {
            yield return new WaitForSecondsRealtime(interval);

            ApiResult poll = default;
            yield return ApiClient.PostJson("/auth/twitch/device/poll", new PollLoginRequest { loginId = login.loginId }, null, r => poll = r);

            if (poll.IsNetworkError)
            {
                continue; // brief network blip; keep waiting
            }

            var body = poll.Parse<PollLoginResponse>();
            var state = body?.status ?? string.Empty;

            if (state == "pending")
            {
                if (body.pollIntervalSeconds > 0) interval = body.pollIntervalSeconds;
                continue;
            }
            if (state == "complete")
            {
                CompleteSignIn(body.sessionToken, body.expiresAt, body.player);
                yield break;
            }
            if (state == "expired")
            {
                Fail("The sign-in link expired. Press Start to try again.", poll);
                yield break;
            }

            Fail("Twitch sign-in failed. Please try again.", poll);
            yield break;
        }

        Fail("The sign-in link expired. Press Start to try again.", default);
    }

    private IEnumerator ResumeSession(string token)
    {
        SetStatus(AuthStatus.Starting, "Welcome back...");
        ApiResult me = default;
        yield return ApiClient.Get("/me", token, r => me = r);

        if (me.IsSuccess)
        {
            SessionToken = token;
            CurrentPlayer = me.Parse<PlayerDto>();
            SetStatus(AuthStatus.SignedIn, $"Signed in as {CurrentPlayer.displayName}");
        }
        else
        {
            // Expired or revoked session (or server down): start fresh when the player presses Start.
            if (!me.IsNetworkError)
            {
                PlayerPrefs.DeleteKey(TokenKey);
                PlayerPrefs.DeleteKey(ExpiryKey);
            }
            SetStatus(AuthStatus.SignedOut, string.Empty);
        }
        _signIn = null;
    }

    private void CompleteSignIn(string token, string expiresAt, PlayerDto player)
    {
        SessionToken = token;
        CurrentPlayer = player;
        PlayerPrefs.SetString(TokenKey, token);
        PlayerPrefs.SetString(ExpiryKey, expiresAt ?? string.Empty);
        PlayerPrefs.Save();
        _signIn = null;
        SetStatus(AuthStatus.SignedIn, $"Signed in as {player?.displayName}");
    }

    private void Fail(string message, ApiResult result)
    {
        Debug.LogWarning($"Sign-in failed: {message} (HTTP {result.StatusCode}) {result.NetworkError}");
        _signIn = null;
        SetStatus(AuthStatus.Failed, message);
    }

    private static bool SavedSessionExpired()
    {
        var raw = PlayerPrefs.GetString(ExpiryKey, string.Empty);
        return !DateTimeOffset.TryParse(raw, out var expires) || expires <= DateTimeOffset.UtcNow.AddMinutes(5);
    }

    private void SetStatus(AuthStatus status, string message)
    {
        Status = status;
        StatusMessage = message;
        StatusChanged?.Invoke(status);
    }
}
