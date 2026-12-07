using UnityEngine;

public class StartMenuController : MonoBehaviour
{
    [SerializeField] private AuthManager authReference;
    [SerializeField] private GameObject startScreen;
    [SerializeField] private GameObject menuScreen;
    [SerializeField] private GameObject optionsScreen;
    [SerializeField] private GameObject Loading;
    private bool start;

    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        startScreen.SetActive(true);
        menuScreen.SetActive(false);
        optionsScreen.SetActive(false);
        start = false;
    }

    // Update is called once per frame
    void Update()
    {
        if (start && !authReference.UpdateAuthState())
        {
            startScreen.SetActive(true);
            menuScreen.SetActive(false);
            optionsScreen.SetActive(false);
            Authenticate();
        }
        else if (start && authReference.UpdateAuthState() && Loading.activeSelf)
        {
            Authenticate();
        }
    }

    public void Authenticate()
    {
        authReference.GetAuthInformation();
        start = true;
        Loading.SetActive(true);
        if (authReference.UpdateAuthState() && Loading.activeSelf)
        {
            Loading.SetActive(false);
            startScreen.SetActive(false);
            menuScreen.SetActive(true);
        }
    }

    public void Quit()
    {
        start = false;
        startScreen.SetActive(true);
        menuScreen.SetActive(false);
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

    }
}
