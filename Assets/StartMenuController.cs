using TMPro;
using UnityEngine;

/// <summary>
/// Start screen flow: Start -> Twitch sign-in (via the backend) -> main menu.
/// Button hooks (Authenticate, Quit, Options, Back, Continue) keep the same names as before,
/// so the existing scene wiring still works.
/// </summary>
public class StartMenuController : MonoBehaviour
{
    [SerializeField] private AuthManager authReference;
    [SerializeField] private GameObject startScreen;
    [SerializeField] private GameObject menuScreen;
    [SerializeField] private GameObject optionsScreen;
    [SerializeField] private GameObject Loading;

    [Header("Optional text fields")]
    [Tooltip("Shows sign-in progress, the Twitch code, or errors on the start screen.")]
    [SerializeField] private TMP_Text statusText;
    [Tooltip("Shows the signed-in player's name on the menu screen.")]
    [SerializeField] private TMP_Text playerNameText;
    [Tooltip("Optional 'Remember this device' toggle on the start screen. Just assign it; no event wiring needed.")]
    [SerializeField] private UnityEngine.UI.Toggle rememberDeviceToggle;

    private void Start()
    {
        ShowStartScreen();
        SetLoading(false);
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

    /// <summary>Start button.</summary>
    public void Authenticate()
    {
        if (authReference.IsSignedIn)
        {
            ShowMenuScreen();
            return;
        }
        authReference.BeginSignIn();
    }

    /// <summary>Quit button on the menu: sign out and return to the start screen.</summary>
    public void Quit()
    {
        authReference.SignOut();
        ShowStartScreen();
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

    public void Continue()
    {
        // Phase 2: load the sanctuary scene.
    }

    private void OnAuthStatusChanged(AuthManager.AuthStatus status)
    {
        SetText(statusText, authReference.StatusMessage);

        switch (status)
        {
            case AuthManager.AuthStatus.Starting:
            case AuthManager.AuthStatus.WaitingForTwitch:
                SetLoading(true);
                break;

            case AuthManager.AuthStatus.SignedIn:
                SetLoading(false);
                SetText(playerNameText, authReference.CurrentPlayer?.displayName);
                ShowMenuScreen();
                break;

            case AuthManager.AuthStatus.SignedOut:
                // Also covers a session that ends while the menu is open.
                SetLoading(false);
                ShowStartScreen();
                break;

            default:
                SetLoading(false);
                break;
        }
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
