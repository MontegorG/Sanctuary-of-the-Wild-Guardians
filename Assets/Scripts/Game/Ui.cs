using System;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Sanctuary.Game
{
    /// <summary>
    /// Small helpers for building uGUI screens from code. Keeps the sanctuary screens free of
    /// scene wiring so they can change quickly while the game takes shape; art comes from
    /// <see cref="SanctuaryTheme"/>.
    /// </summary>
    public static class Ui
    {
        public static RectTransform Overlay(string name, int sortingOrder)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            return (RectTransform)go.transform;
        }

        public static RectTransform Rect(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }

        /// <summary>Fills the parent, inset by the given margins.</summary>
        public static RectTransform Stretch(RectTransform rt, float left = 0, float right = 0, float top = 0, float bottom = 0)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
            return rt;
        }

        /// <summary>A strip along the top of the parent.</summary>
        public static RectTransform TopStrip(RectTransform rt, float top, float height, float left = 0, float right = 0)
        {
            rt.anchorMin = new Vector2(0, 1);
            rt.anchorMax = new Vector2(1, 1);
            rt.pivot = new Vector2(0.5f, 1);
            rt.offsetMin = new Vector2(left, -top - height);
            rt.offsetMax = new Vector2(-right, -top);
            return rt;
        }

        public static Image Image(Transform parent, string name, Sprite sprite, Color color)
        {
            var rt = Rect(parent, name);
            var image = rt.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.color = sprite != null ? Color.white : color;
            image.raycastTarget = false;
            return image;
        }

        public static TMP_Text Text(Transform parent, string text, TMP_FontAsset font, float size, Color color,
            TextAlignmentOptions align = TextAlignmentOptions.Left)
        {
            var rt = Rect(parent, "Text");
            var tmp = rt.gameObject.AddComponent<TextMeshProUGUI>();
            if (font != null) tmp.font = font;
            tmp.text = text;
            tmp.fontSize = size;
            tmp.color = color;
            tmp.alignment = align;
            tmp.textWrappingMode = TextWrappingModes.Normal;
            tmp.raycastTarget = false;
            return tmp;
        }

        public static Button Button(Transform parent, string label, Sprite sprite, Color fallback, TMP_FontAsset font,
            float width, float height, UnityAction onClick, Color? labelColor = null)
        {
            var image = Image(parent, "Button " + label, sprite, fallback);
            image.raycastTarget = true;
            var button = image.gameObject.AddComponent<UnityEngine.UI.Button>();
            button.targetGraphic = image;
            var colors = button.colors;
            colors.highlightedColor = new Color(0.85f, 0.85f, 0.85f);
            colors.pressedColor = new Color(0.7f, 0.7f, 0.7f);
            colors.selectedColor = colors.normalColor; // don't stay dark after a click
            colors.disabledColor = new Color(0.6f, 0.6f, 0.6f, 0.7f);
            button.colors = colors;
            if (onClick != null) button.onClick.AddListener(onClick);

            var size = image.gameObject.AddComponent<LayoutElement>();
            size.preferredWidth = width;
            size.preferredHeight = height;
            size.minWidth = width;
            size.minHeight = height;
            image.rectTransform.sizeDelta = new Vector2(width, height);

            var text = Text(image.transform, label, font, Mathf.Min(28, height * 0.45f), labelColor ?? Color.white, TextAlignmentOptions.Center);
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.enableAutoSizing = true;
            text.fontSizeMin = 12;
            text.fontSizeMax = Mathf.Min(28, height * 0.45f);
            Stretch(text.rectTransform, 10, 10, 4, 4);
            return button;
        }

        public static void SetLabelColor(UnityEngine.UI.Button button, Color color)
        {
            var text = button.GetComponentInChildren<TMP_Text>();
            if (text != null) text.color = color;
        }

        /// <summary>A vertical scrolling list. Add rows to the returned content transform.</summary>
        public static RectTransform ScrollList(RectTransform parent, float spacing)
        {
            var viewport = Rect(parent, "Viewport");
            Stretch(viewport);
            viewport.gameObject.AddComponent<RectMask2D>();
            var hit = viewport.gameObject.AddComponent<Image>();
            hit.color = new Color(0, 0, 0, 0); // catches scroll-wheel and drag events

            var content = Rect(viewport, "Content");
            content.anchorMin = new Vector2(0, 1);
            content.anchorMax = new Vector2(1, 1);
            content.pivot = new Vector2(0.5f, 1);
            content.offsetMin = Vector2.zero;
            content.offsetMax = Vector2.zero;
            var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = spacing;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            var fitter = content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var scroll = parent.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 40f;
            return content;
        }

        /// <summary>One list row: an info column that stretches, and a column of buttons on the right.</summary>
        public static (RectTransform Info, RectTransform Actions) Row(Transform list, Color background)
        {
            var row = Image(list, "Row", null, background);
            var layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.padding = new RectOffset(20, 20, 14, 14);
            layout.spacing = 16;
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;

            var info = Rect(row.transform, "Info");
            var infoLayout = info.gameObject.AddComponent<VerticalLayoutGroup>();
            infoLayout.spacing = 4;
            infoLayout.childControlWidth = true;
            infoLayout.childControlHeight = true;
            infoLayout.childForceExpandWidth = true;
            infoLayout.childForceExpandHeight = false;
            info.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1;

            var actions = Rect(row.transform, "Actions");
            var actionLayout = actions.gameObject.AddComponent<HorizontalLayoutGroup>();
            actionLayout.spacing = 10;
            actionLayout.childAlignment = TextAnchor.MiddleRight;
            actionLayout.childControlWidth = true;
            actionLayout.childControlHeight = true;
            actionLayout.childForceExpandWidth = false;
            actionLayout.childForceExpandHeight = false;
            return (info, actions);
        }

        /// <summary>A horizontal row of controls (tabs, toolbars).</summary>
        public static RectTransform HorizontalBar(RectTransform parent, float spacing, TextAnchor align)
        {
            var layout = parent.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = spacing;
            layout.childAlignment = align;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;
            return parent;
        }

        public static void Clear(Transform parent)
        {
            for (var i = parent.childCount - 1; i >= 0; i--)
            {
                var child = parent.GetChild(i).gameObject;
                if (Application.isPlaying)
                {
                    // Detach first so layout groups don't count it during the rest of this frame.
                    child.transform.SetParent(null, false);
                    UnityEngine.Object.Destroy(child);
                }
                else
                {
                    UnityEngine.Object.DestroyImmediate(child);
                }
            }
        }

        // ---------- formatting ----------

        public static string Duration(int seconds)
        {
            if (seconds <= 0) return "0s";
            var t = TimeSpan.FromSeconds(seconds);
            if (t.TotalHours >= 1) return $"{(int)t.TotalHours}h {t.Minutes:00}m";
            if (t.TotalMinutes >= 1) return $"{t.Minutes}m {t.Seconds:00}s";
            return $"{t.Seconds}s";
        }

        public static string ResourceName(string key)
        {
            switch (key)
            {
                case "supplies": return "Supplies";
                case "food": return "Food";
                case "medicine": return "Medicine";
                case "coins": return "Coins";
                case "gearParts": return "Gear parts";
                default: return key;
            }
        }

        /// <summary>"40 Supplies, 10 Coins" (only the non-zero amounts), or the fallback.</summary>
        public static string Amounts(ResourceAmounts r, string whenEmpty = "nothing")
        {
            if (r == null || r.IsEmpty) return whenEmpty;
            var parts = new System.Collections.Generic.List<string>();
            foreach (var key in new[] { "supplies", "food", "medicine", "coins", "gearParts" })
            {
                var amount = r.Get(key);
                if (amount > 0) parts.Add($"{amount} {ResourceName(key)}");
            }
            return string.Join(", ", parts);
        }

        public static string Title(string lowercase) =>
            string.IsNullOrEmpty(lowercase) ? lowercase : char.ToUpperInvariant(lowercase[0]) + lowercase.Substring(1);
    }
}
