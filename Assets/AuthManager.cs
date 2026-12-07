using System;
using System.Collections;
using Sanctuary.Backend;
using UnityEngine;

/// <summary>
/// Signs the player in with Twitch through the Sanctuary backend (Twitch device code flow) and keeps them signed in.
///
/// Sign-in: ask the backend to start, open the Twitch link, poll until the player approves.
/// The backend returns a short session token (about an hour) plus a single-use refresh token.
/// While the game runs, the session is renewed silently before it expires.
///
/// "Remember this device" (on by default): the refresh token is saved on this machine and the
/// session lasts 30 days since the player last played. Off: nothing is saved, so the player signs
/// in again next launch (or after 12 hours).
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

    private const string RefreshTokenKey = "sanctuary.refresh.token";
    private const string RefreshExpiryKey = "sanctuary.refresh.expiresAt";
    private const string RememberKey = "sanctuary.rememberDevice";

    [Tooltip("Default for the 'Remember this device' option. The player's last choice is saved and used instead.")]
    [SerializeField] private bool rememberDeviceByDefault = true;

    public AuthStatus Status { get; private set; } = AuthStatus.SignedOut;

    /// <summary>Short message for the UI, e.g. the code to confirm on Twitch or an error.</summary>
    public string StatusMessage { get; private set; } = string.Empty;

    /// <summary>The code shown on Twitch's page, so the player can check it matches.</summary>
    public string UserCode { get; private set; } = string.Empty;

    /// <summary>Bearer token for API calls. Renewed automatically while signed in.</summary>
    public string SessionToken { get; private set; }

    public PlayerDto CurrentPlayer { get; private set; }

    public bool IsSignedIn => Status == AuthStatus.SignedIn;

    /// <summary>Bind a Toggle's On Value Changed to <see cref="SetRememberDevice"/>.</summary>
    public bool RememberDevice { get; private set; }

    public event Action<AuthStatus> StatusChanged;

    private string _refreshToken;
    private string _verificationUri;
    private DateTimeOffset _sessionExpiresAt;
    private Coroutine _signIn;
    private Coroutine _keepAlive;

    private void Awake()
    {
        RememberDevice = PlayerPrefs.GetInt(RememberKey, rememberDeviceByDefault ? 1 : 0) == 1;

        // Clean up keys from the first version of sign-in.
        PlayerPrefs.DeleteKey("sanctuary.session.token");
        PlayerPrefs.DeleteKey("sanctuary.session.expiresAt");
    }

    private void Start()
    {
        var saved = PlayerPrefs.GetString(RefreshTokenKey, string.Empty);
        if (!string.IsNullOrEmpty(saved) && !SavedRefreshExpired())
        {
            _signIn = StartCoroutine(ResumeSession(saved));
        }
    }

    /// <summary>For a "Remember this device" Toggle (On Value Changed, dynamic bool).</summary>
    public void SetRememberDevice(bool remember)
    {
        RememberDevice = remember;
        PlayerPrefs.SetInt(RememberKey, remember ? 1 : 0);
        if (!remember)
        {
            ForgetSavedSession(); // takes effect immediately for this machine
        }
        PlayerPrefs.Save();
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

    /// <summary>True while a sign-in is in progress and can be cancelled.</summary>
    public bool IsSigningIn => Status == AuthStatus.Starting || Status == AuthStatus.WaitingForTwitch;

    /// <summary>
    /// Stops an in-progress sign-in (the Cancel button). The half-finished Twitch request simply expires
    /// on the server; nothing is left waiting in the game.
    /// </summary>
    public void CancelSignIn()
    {
        var wasSigningIn = IsSigningIn;
        if (_signIn != null)
        {
            StopCoroutine(_signIn);
            _signIn = null;
        }
        _verificationUri = null;
        if (Status != AuthStatus.SignedIn)
        {
            SetStatus(AuthStatus.SignedOut, wasSigningIn ? AuthMessages.Cancelled : string.Empty);
        }
    }

    /// <summary>Opens the Twitch approval page again, e.g. if the player closed the browser tab.</summary>
    public void ReopenTwitchPage()
    {
        if (Status == AuthStatus.WaitingForTwitch && !string.IsNullOrEmpty(_verificationUri))
        {
            Application.OpenURL(_verificationUri);
        }
    }

    /// <summary>Signs this device out on the server and forgets the saved session.</summary>
    public void SignOut()
    {
        CancelSignIn();
        if (!string.IsNullOrEmpty(SessionToken))
        {
            // Fire and forget: even if this fails, the local session is gone.
            StartCoroutine(ApiClient.PostJson("/auth/logout", null, SessionToken, _ => { }));
        }
        ClearSession();
        ForgetSavedSession();
        PlayerPrefs.Save();
        SetStatus(AuthStatus.SignedOut, string.Empty);
    }

    private IEnumerator SignInFlow()
    {
        SetStatus(AuthStatus.Starting, AuthMessages.Contacting);

        ApiResult start = default;
        yield return ApiClient.PostJson("/auth/twitch/device", new StartLoginRequest { rememberDevice = RememberDevice }, null, r => start = r);
        if (!start.IsSuccess)
        {
            Fail(start.IsNetworkError ? AuthMessages.Unreachable : AuthMessages.CouldNotStart, start);
            yield break;
        }

        var login = start.Parse<StartLoginResponse>();
        UserCode = login.userCode;
        _verificationUri = login.verificationUri;
        Application.OpenURL(login.verificationUri);
        SetStatus(AuthStatus.WaitingForTwitch, AuthMessages.ApproveOnTwitch(login.userCode));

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
                AcceptSession(body);
                yield break;
            }
            if (state == "expired")
            {
                Fail(AuthMessages.LinkExpired, poll);
                yield break;
            }

            Fail(AuthMessages.TwitchFailed, poll);
            yield break;
        }

        Fail(AuthMessages.LinkExpired, default);
    }

    private IEnumerator ResumeSession(string refreshToken)
    {
        SetStatus(AuthStatus.Starting, AuthMessages.WelcomeBack);

        ApiResult result = default;
        yield return ApiClient.PostJson("/auth/refresh", new RefreshRequest { refreshToken = refreshToken }, null, r => result = r);
        _signIn = null;

        if (result.IsSuccess)
        {
            AcceptSession(result.Parse<PollLoginResponse>());
            yield break;
        }

        if (!result.IsNetworkError)
        {
            ForgetSavedSession(); // expired or signed out elsewhere: sign in again
            PlayerPrefs.Save();
        }
        SetStatus(AuthStatus.SignedOut, result.IsNetworkError ? AuthMessages.Unreachable : string.Empty);
    }

    /// <summary>Renews the session a few minutes before it expires, for as long as the game is open.</summary>
    private IEnumerator KeepAlive()
    {
        while (IsSignedIn && !string.IsNullOrEmpty(_refreshToken))
        {
            var wait = (_sessionExpiresAt - DateTimeOffset.UtcNow - TimeSpan.FromMinutes(5)).TotalSeconds;
            yield return new WaitForSecondsRealtime((float)Math.Max(30, wait));

            ApiResult result = default;
            yield return ApiClient.PostJson("/auth/refresh", new RefreshRequest { refreshToken = _refreshToken }, null, r => result = r);

            if (result.IsSuccess)
            {
                StoreTokens(result.Parse<PollLoginResponse>());
            }
            else if (!result.IsNetworkError)
            {
                // Session ended (signed out elsewhere, or a short session ran out).
                _keepAlive = null;
                ClearSession();
                ForgetSavedSession();
                PlayerPrefs.Save();
                SetStatus(AuthStatus.SignedOut, AuthMessages.SessionEnded);
                yield break;
            }
            // Network error: try again shortly.
        }
        _keepAlive = null;
    }

    private void AcceptSession(PollLoginResponse body)
    {
        _signIn = null;
        CurrentPlayer = body.player;
        StoreTokens(body);
        SetStatus(AuthStatus.SignedIn, $"Signed in as {CurrentPlayer?.displayName}");
        if (_keepAlive == null)
        {
            _keepAlive = StartCoroutine(KeepAlive());
        }
    }

    private void StoreTokens(PollLoginResponse body)
    {
        SessionToken = body.sessionToken;
        _refreshToken = body.refreshToken;
        _sessionExpiresAt = DateTimeOffset.TryParse(body.expiresAt, out var exp) ? exp : DateTimeOffset.UtcNow.AddMinutes(30);

        if (RememberDevice && body.rememberDevice)
        {
            PlayerPrefs.SetString(RefreshTokenKey, body.refreshToken);
            PlayerPrefs.SetString(RefreshExpiryKey, body.refreshExpiresAt ?? string.Empty);
        }
        else
        {
            ForgetSavedSession();
        }
        PlayerPrefs.Save();
    }

    private void ClearSession()
    {
        if (_keepAlive != null)
        {
            StopCoroutine(_keepAlive);
            _keepAlive = null;
        }
        SessionToken = null;
        _refreshToken = null;
        CurrentPlayer = null;
    }

    private static void ForgetSavedSession()
    {
        PlayerPrefs.DeleteKey(RefreshTokenKey);
        PlayerPrefs.DeleteKey(RefreshExpiryKey);
    }

    private void Fail(string message, ApiResult result)
    {
        Debug.LogWarning($"Sign-in failed: {message} (HTTP {result.StatusCode}) {result.NetworkError}");
        _signIn = null;
        SetStatus(AuthStatus.Failed, message);
    }

    private static bool SavedRefreshExpired()
    {
        var raw = PlayerPrefs.GetString(RefreshExpiryKey, string.Empty);
        return !DateTimeOffset.TryParse(raw, out var expires) || expires <= DateTimeOffset.UtcNow;
    }

    private void SetStatus(AuthStatus status, string message)
    {
        Status = status;
        StatusMessage = message;
        StatusChanged?.Invoke(status);
    }
}
