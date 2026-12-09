using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Start screen flow: Login -> Twitch sign-in (via the backend) -> main menu.
/// Button hooks (Authenticate, Quit, Options, Back, Continue) keep the same names as before,
/// so the existing scene wiring still works. Cancel is added at runtime if not assigned.
/// </summary>
public class StartMenuController : MonoBehaviour
{
    private const string CancelSpritePath = "UI/Word_CANCEL";
    private const float ButtonGap = 24f;

    [SerializeField] private AuthManager authReference;
    [SerializeField] private GameObject startScreen;
    [SerializeField] private GameObject menuScreen;
    [SerializeField] private GameObject optionsScreen;
    [SerializeField] private GameObject Loading;

    [Header("Optional (created automatically when empty)")]
    [Tooltip("Sign-in progress and errors on the start screen. Empty: a white, single-line copy of the title text is placed under the Login button.")]
    [SerializeField] private TMP_Text statusText;
    [Tooltip("Login button on the start screen. Empty: the first button found on the start screen.")]
    [SerializeField] private Button loginButton;
    [Tooltip("Cancel button shown beside Login while signing in. Empty: a copy of the Login button with the CANCEL word.")]
    [SerializeField] private Button cancelButton;

    [Header("Optional")]
    [Tooltip("Shows the signed-in player's name on the menu screen.")]
    [SerializeField] private TMP_Text playerNameText;
    [Tooltip("'Remember this device' toggle on the start screen. Just assign it; no event wiring needed.")]
    [SerializeField] private Toggle rememberDeviceToggle;

    [Header("Timing")]
    [Tooltip("Seconds a short notice (like 'Sign-in cancelled.') stays before fading out.")]
    [SerializeField] private float noticeSeconds = 5f;
    [SerializeField] private float noticeFadeSeconds = 1f;

    private Coroutine _fade;
    private Sanctuary.Game.SanctuaryHud _hud;
    private Sanctuary.Game.Dialog _dialog;
    private RectTransform _loginRect;
    private RectTransform _cancelRect;
    private Vector2 _loginHome;

    private void Start()
    {
        ShowStartScreen();
        SetLoading(false);
        SetUpLoginButtons();
        EnsureStatusText();
        KeepButtonsLightAfterClick();
        authReference.StatusChanged += OnAuthStatusChanged;

        if (rememberDeviceToggle != null)
        {
            rememberDeviceToggle.SetIsOnWithoutNotify(authReference.RememberDevice);
            rememberDeviceToggle.onValueChanged.AddListener(authReference.SetRememberDevice);
        }

        // A saved session may already be resuming.
        OnAuthStatusChanged(authReference.Status);
    }

    private void OnDestroy()
    {
        if (authReference != null)
        {
            authReference.StatusChanged -= OnAuthStatusChanged;
        }
        if (rememberDeviceToggle != null && authReference != null)
        {
            rememberDeviceToggle.onValueChanged.RemoveListener(authReference.SetRememberDevice);
        }
    }

    /// <summary>Login button. While waiting on Twitch, it reopens the Twitch page instead.</summary>
    public void Authenticate()
    {
        if (authReference.IsSignedIn)
        {
            ShowMenuScreen();
            return;
        }
        if (authReference.Status == AuthManager.AuthStatus.WaitingForTwitch)
        {
            authReference.ReopenTwitchPage();
            return;
        }
        if (authReference.IsSigningIn || _dialog != null)
        {
            return;
        }

        // Ask before sending the player to Twitch whether this device should remember them.
        var remembered = authReference.RememberDevice;
        _dialog = Sanctuary.Game.Dialog.Show(
            "Remember this device?",
            "Next, Twitch will open in your browser so you can sign in.\n\n" +
            "Remember this device: stay signed in on this computer for 30 days after you last play.\n" +
            "Just this time: you'll sign in with Twitch again next time you open the game.\n" +
            "(Choose \"Just this time\" on a shared computer.)",
            new Sanctuary.Game.Dialog.Choice("Remember me", remembered, () => SignInRemembering(true)),
            new Sanctuary.Game.Dialog.Choice("Just this time", !remembered, () => SignInRemembering(false)),
            new Sanctuary.Game.Dialog.Choice("Cancel", false, () => _dialog = null));
    }

    private void SignInRemembering(bool remember)
    {
        _dialog = null;
        authReference.SetRememberDevice(remember);
        if (rememberDeviceToggle != null) rememberDeviceToggle.SetIsOnWithoutNotify(remember);
        authReference.BeginSignIn();
    }

    /// <summary>Cancel button: abandon the sign-in and return to the normal start screen.</summary>
    public void CancelLogin()
    {
        authReference.CancelSignIn();
    }

    /// <summary>Logout button on the menu: confirm, then sign out and return to the start screen.</summary>
    public void Quit()
    {
        if (_dialog != null)
        {
            return;
        }
        _dialog = Sanctuary.Game.Dialog.Show(
            "Log out?",
            "If you log out, you'll need to sign in with Twitch again the next time you want to play.\n\n" +
            "Your sanctuary, animals and gear are saved either way.",
            new Sanctuary.Game.Dialog.Choice("Log out", true, () =>
            {
                _dialog = null;
                authReference.SignOut();
                ShowStartScreen();
            }),
            new Sanctuary.Game.Dialog.Choice("Stay", false, () => _dialog = null));
    }

    public void Options()
    {
        optionsScreen.SetActive(true);
        menuScreen.SetActive(false);
    }

    public void Back()
    {
        optionsScreen.SetActive(false);
        menuScreen.SetActive(true);
    }

    /// <summary>Continue button: opens the sanctuary screens over the menu.</summary>
    public void Continue()
    {
        if (!authReference.IsSignedIn || _hud != null)
        {
            return;
        }
        menuScreen.SetActive(false);
        _hud = Sanctuary.Game.SanctuaryHud.Open(authReference, () =>
        {
            _hud = null;
            if (authReference.IsSignedIn) ShowMenuScreen();
        });
    }

    private void CloseHud()
    {
        if (_hud != null)
        {
            Destroy(_hud.gameObject);
            _hud = null;
        }
    }

    private void OnAuthStatusChanged(AuthManager.AuthStatus status)
    {
        ShowStatus(status == AuthManager.AuthStatus.SignedIn ? string.Empty : authReference.StatusMessage);
        ShowCancel(authReference.IsSigningIn);

        switch (status)
        {
            case AuthManager.AuthStatus.Starting:
            case AuthManager.AuthStatus.WaitingForTwitch:
                SetLoading(true);
                break;

            case AuthManager.AuthStatus.SignedIn:
                SetLoading(false);
                SetText(playerNameText, authReference.CurrentPlayer?.displayName);
                if (_hud == null) ShowMenuScreen(); // a background session renewal shouldn't close the sanctuary
                break;

            case AuthManager.AuthStatus.SignedOut:
                // Also covers a session that ends while the menu or sanctuary is open.
                CloseHud();
                SetLoading(false);
                ShowStartScreen();
                break;

            default:
                SetLoading(false);
                break;
        }
    }

    // ---------- Login / Cancel buttons ----------

    private void SetUpLoginButtons()
    {
        if (loginButton == null && startScreen != null)
        {
            loginButton = startScreen.GetComponentInChildren<Button>(true);
        }
        if (loginButton == null)
        {
            return;
        }

        _loginRect = (RectTransform)loginButton.transform;
        _loginHome = _loginRect.anchoredPosition;

        if (cancelButton == null)
        {
            cancelButton = CreateCancelButton();
        }
        else
        {
            cancelButton.onClick.AddListener(CancelLogin);
        }

        if (cancelButton != null)
        {
            _cancelRect = (RectTransform)cancelButton.transform;
            cancelButton.gameObject.SetActive(false);
        }
    }

    /// <summary>Copies the Login button (same tint, colors and size rules) and swaps in the CANCEL word.</summary>
    private Button CreateCancelButton()
    {
        var copy = Instantiate(loginButton.gameObject, loginButton.transform.parent);
        copy.name = "Cancel (auto)";
        var button = copy.GetComponent<Button>();
        button.onClick = new Button.ButtonClickedEvent(); // drop the copied Login handler
        button.onClick.AddListener(CancelLogin);

        var word = Resources.Load<Sprite>(CancelSpritePath);
        var image = copy.GetComponent<Image>();
        if (word != null && image != null)
        {
            var loginSprite = loginButton.GetComponent<Image>()?.sprite;
            image.sprite = word;

            // Keep the same on-screen proportions as the Login word.
            var rect = (RectTransform)copy.transform;
            if (loginSprite != null)
            {
                var scaleX = _loginRect.sizeDelta.x / loginSprite.rect.width;
                var heightRatio = loginSprite.rect.height / word.rect.height;
                rect.sizeDelta = new Vector2(word.rect.width * scaleX * heightRatio, _loginRect.sizeDelta.y);
            }
        }
        else
        {
            Debug.LogWarning($"Cancel word sprite not found at Resources/{CancelSpritePath}.");
        }
        return button;
    }

    /// <summary>Shows or hides Cancel. With Cancel visible, the pair is centered where Login normally sits.</summary>
    private void ShowCancel(bool show)
    {
        if (_loginRect == null || _cancelRect == null)
        {
            return;
        }

        cancelButton.gameObject.SetActive(show);
        if (!show)
        {
            _loginRect.anchoredPosition = _loginHome;
            return;
        }

        var loginWidth = _loginRect.sizeDelta.x;
        var cancelWidth = _cancelRect.sizeDelta.x;
        var total = loginWidth + ButtonGap + cancelWidth;
        _loginRect.anchoredPosition = new Vector2(_loginHome.x - total / 2f + loginWidth / 2f, _loginHome.y);
        _cancelRect.anchoredPosition = new Vector2(_loginHome.x + total / 2f - cancelWidth / 2f, _loginHome.y);
    }

    /// <summary>
    /// Unity keeps a clicked button in its "Selected" state, which uses the dark hover color until you click
    /// elsewhere, so a pressed button looks stuck. Making Selected look like Normal means a button returns to
    /// its light color after a click and darkens again on hover, showing it can still be pressed.
    /// </summary>
    private void KeepButtonsLightAfterClick()
    {
        var root = startScreen != null ? startScreen.transform.root : transform;
        foreach (var button in root.GetComponentsInChildren<Button>(true))
        {
            var colors = button.colors;
            colors.selectedColor = colors.normalColor;
            button.colors = colors;
        }
    }

    // ---------- Status line ----------

    /// <summary>Shows a message; short notices (like "Sign-in cancelled.") fade out after a few seconds.</summary>
    private void ShowStatus(string message)
    {
        if (_fade != null)
        {
            StopCoroutine(_fade);
            _fade = null;
        }
        if (statusText == null)
        {
            return;
        }

        statusText.text = message ?? string.Empty;
        statusText.alpha = 1f;
        if (message == AuthMessages.Cancelled)
        {
            _fade = StartCoroutine(FadeStatus());
        }
    }

    private System.Collections.IEnumerator FadeStatus()
    {
        yield return new WaitForSecondsRealtime(noticeSeconds);
        for (var t = 0f; t < noticeFadeSeconds; t += Time.unscaledDeltaTime)
        {
            statusText.alpha = 1f - t / noticeFadeSeconds;
            yield return null;
        }
        statusText.text = string.Empty;
        statusText.alpha = 1f;
        _fade = null;
    }

    /// <summary>
    /// If no status text is assigned, copy the start screen's title text (same font and outline) into a
    /// white, single-line status under the Login button. One font size is used for every message: the
    /// largest size at which the longest possible message still fits on one line.
    /// </summary>
    private void EnsureStatusText()
    {
        if (statusText != null || startScreen == null)
        {
            return;
        }

        var title = startScreen.GetComponentInChildren<TMP_Text>(true);
        if (title == null)
        {
            return;
        }

        var label = Instantiate(title.gameObject, startScreen.transform);
        label.name = "Status Text (auto)";
        statusText = label.GetComponent<TMP_Text>();
        statusText.text = string.Empty;
        statusText.enableVertexGradient = false; // the title uses a color gradient; messages are plain white
        statusText.color = Color.white;
        statusText.fontStyle = FontStyles.Normal;
        statusText.enableAutoSizing = false;
        statusText.alignment = TextAlignmentOptions.Center;
        statusText.textWrappingMode = TextWrappingModes.NoWrap;
        statusText.overflowMode = TextOverflowModes.Overflow;
        statusText.raycastTarget = false;

        var rect = (RectTransform)label.transform;
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 1f);
        var canvasWidth = ((RectTransform)startScreen.transform).rect.width;
        var width = Mathf.Max(300f, (canvasWidth > 0 ? canvasWidth : 800f) - 80f);
        rect.sizeDelta = new Vector2(width, 40f);

        statusText.fontSize = FitOneLine(statusText, width, title.fontSize * 0.4f);

        var loginY = _loginRect != null ? _loginHome.y - _loginRect.sizeDelta.y * 0.5f : -160f;
        rect.anchoredPosition = new Vector2(0f, loginY - 14f);
    }

    private static float FitOneLine(TMP_Text text, float width, float maxSize)
    {
        var size = maxSize;
        foreach (var message in AuthMessages.AllForSizing)
        {
            text.fontSize = 100f;
            var preferred = text.GetPreferredValues(message, float.PositiveInfinity, float.PositiveInfinity).x;
            if (preferred > 0f)
            {
                size = Mathf.Min(size, 100f * width / preferred);
            }
        }
        return Mathf.Floor(size);
    }

    private void ShowStartScreen()
    {
        startScreen.SetActive(true);
        menuScreen.SetActive(false);
        optionsScreen.SetActive(false);
    }

    private void ShowMenuScreen()
    {
        startScreen.SetActive(false);
        menuScreen.SetActive(true);
        optionsScreen.SetActive(false);
    }

    private void SetLoading(bool on)
    {
        if (Loading != null) Loading.SetActive(on);
    }

    private static void SetText(TMP_Text field, string value)
    {
        if (field != null) field.text = value ?? string.Empty;
    }
}
