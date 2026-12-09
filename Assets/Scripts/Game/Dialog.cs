using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Sanctuary.Game
{
    /// <summary>
    /// A modal dialog: title, message, and a row of buttons, on a parchment panel over a dark shade.
    /// Built from code using <see cref="SanctuaryTheme"/>. Escape picks the last (cancel) choice.
    /// </summary>
    public class Dialog : MonoBehaviour
    {
        public struct Choice
        {
            public string Label;
            public bool Primary;
            public Action OnChosen;

            public Choice(string label, bool primary, Action onChosen)
            {
                Label = label;
                Primary = primary;
                OnChosen = onChosen;
            }
        }

        private Choice[] _choices;

        /// <summary>Shows a dialog. The last choice is treated as Cancel (Escape key).</summary>
        public static Dialog Show(string title, string message, params Choice[] choices)
        {
            var theme = SanctuaryTheme.Load();
            var root = Ui.Overlay("Dialog " + title, 100);
            var dialog = root.gameObject.AddComponent<Dialog>();
            dialog._choices = choices;

            var shade = Ui.Image(root, "Shade", null, new Color(0, 0, 0, 0.65f));
            shade.raycastTarget = true; // blocks clicks on the screen behind
            Ui.Stretch(shade.rectTransform);

            var panel = Ui.Image(shade.transform, "Panel", null, theme.row);
            var rt = panel.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(900, 0);
            var layout = panel.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(50, 50, 36, 36);
            layout.spacing = 22;
            layout.childAlignment = TextAnchor.UpperCenter;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            panel.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            Ui.Text(panel.transform, title, theme.titleFont, 44, theme.rowText, TextAlignmentOptions.Center);
            Ui.Text(panel.transform, message, theme.bodyFont, 26, theme.rowText, TextAlignmentOptions.Center);

            var buttons = Ui.Rect(panel.transform, "Buttons");
            Ui.HorizontalBar(buttons, 24, TextAnchor.MiddleCenter);
            foreach (var choice in choices)
            {
                var c = choice;
                Ui.Button(buttons, c.Label, c.Primary ? theme.buttonGo : theme.button, c.Primary ? theme.accent : Color.gray,
                    theme.titleFont, 240, 62, () => dialog.Choose(c), c.Primary ? Color.white : theme.rowText);
            }
            return dialog;
        }

        private void Update()
        {
            var escape = UnityEngine.InputSystem.Keyboard.current?.escapeKey.wasPressedThisFrame ?? false;
            if (escape && _choices != null && _choices.Length > 0)
            {
                Choose(_choices[_choices.Length - 1]);
            }
        }

        private void Choose(Choice choice)
        {
            Destroy(gameObject);
            choice.OnChosen?.Invoke();
        }

        public void Close() => Destroy(gameObject);
    }
}
