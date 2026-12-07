using UnityEngine;

namespace Sanctuary.Backend
{
    /// <summary>
    /// Where the game's backend lives. Optional: create one via
    /// Assets > Create > Sanctuary > Backend Settings, name it "BackendSettings" and keep it in a Resources folder.
    /// Without it, the game uses the local development server.
    /// </summary>
    [CreateAssetMenu(fileName = "BackendSettings", menuName = "Sanctuary/Backend Settings")]
    public class BackendSettings : ScriptableObject
    {
        public const string LocalDevelopmentUrl = "https://localhost:7193";

        [Tooltip("Base URL of the Sanctuary API, without a trailing slash.")]
        public string baseUrl = LocalDevelopmentUrl;

        private static BackendSettings _instance;

        public static string BaseUrl
        {
            get
            {
                if (_instance == null)
                {
                    _instance = Resources.Load<BackendSettings>("BackendSettings");
                }
                var url = _instance != null && !string.IsNullOrWhiteSpace(_instance.baseUrl) ? _instance.baseUrl : LocalDevelopmentUrl;
                return url.TrimEnd('/');
            }
        }
    }
}
