using TMPro;
using UnityEngine;

namespace Sanctuary.Game
{
    /// <summary>
    /// Art used by the runtime-built sanctuary screens. Lives at Resources/UI/SanctuaryTheme so the
    /// screens can find it without scene wiring. Any empty slot falls back to a plain colored panel,
    /// so the screens still work while art is being swapped out.
    /// </summary>
    [CreateAssetMenu(menuName = "Sanctuary/UI Theme", fileName = "SanctuaryTheme")]
    public class SanctuaryTheme : ScriptableObject
    {
        public const string ResourcePath = "UI/SanctuaryTheme";

        [Header("Fonts")]
        [Tooltip("Headings and buttons.")]
        public TMP_FontAsset titleFont;
        [Tooltip("Body text, numbers and descriptions (should be easy to read at small sizes).")]
        public TMP_FontAsset bodyFont;

        [Header("Panels")]
        public Sprite window;
        public Sprite titleBanner;

        [Header("Buttons")]
        public Sprite button;
        public Sprite buttonGo;
        public Sprite buttonStop;
        public Sprite buttonDisabled;

        [Header("Colors")]
        public Color background = new Color(0.10f, 0.16f, 0.12f, 0.96f);
        public Color row = new Color(0.95f, 0.88f, 0.70f, 1f);
        public Color rowText = new Color(0.25f, 0.16f, 0.09f, 1f);
        public Color heading = Color.white;
        public Color accent = new Color(0.35f, 0.55f, 0.20f, 1f);
        public Color warning = new Color(0.70f, 0.20f, 0.15f, 1f);

        private static SanctuaryTheme _cached;

        public static SanctuaryTheme Load()
        {
            if (_cached != null) return _cached;
            _cached = UnityEngine.Resources.Load<SanctuaryTheme>(ResourcePath);
            if (_cached == null)
            {
                Debug.LogWarning($"No theme at Resources/{ResourcePath}; using plain colors.");
                _cached = CreateInstance<SanctuaryTheme>();
            }
            if (_cached.bodyFont == null) _cached.bodyFont = TMP_Settings.defaultFontAsset;
            if (_cached.titleFont == null) _cached.titleFont = _cached.bodyFont;
            return _cached;
        }
    }
}
