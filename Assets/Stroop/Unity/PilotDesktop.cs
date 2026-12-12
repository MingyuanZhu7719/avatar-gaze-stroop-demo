#if STROOP_XR_PREVIEW
using System;
using System.Collections.Generic;
using UnityEngine;

namespace AvatarStroop.Unity
{
    // Desktop only. Coordinates are in a centered 1040 x 680 reference frame,
    // independent of SteamVR eye texture size, DPI and the legacy GUILayout skin.
    internal static class PilotDesktop
    {
        public static readonly Color Paper = Rgb(0xF3F6FA), Ink = Rgb(0x14263F), Muted = Rgb(0x50647B),
            Line = Rgb(0xD8E1ED), Blue = Rgb(0x2155CD), Sky = Rgb(0xEAF1FF),
            Green = Rgb(0x00776B), Mint = Rgb(0xDBF5EF), White = Color.white,
            Warn = Rgb(0x92490D), Cream = Rgb(0xFFF2DB), Red = Rgb(0xB32840), Blush = Rgb(0xFDEDF0);
        static readonly Dictionary<int, GUIStyle> styles = new Dictionary<int, GUIStyle>();
        static readonly Dictionary<int, GUIStyle> inputs = new Dictionary<int, GUIStyle>();

        public static Color Rgb(int rgb) => new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);

        internal readonly struct Canvas : IDisposable
        {
            readonly Matrix4x4 matrix;
            readonly Color color;
            readonly bool enabled;
            public Canvas(float width, float height)
            {
                matrix = GUI.matrix;
                color = GUI.color;
                enabled = GUI.enabled;
                GUI.color = White;
                float scale = Mathf.Max(.01f, Mathf.Min(width / 1040f, height / 680f));
                float x = (width / scale - 1040) * .5f, y = (height / scale - 680) * .5f;
                GUI.matrix = matrix * Matrix4x4.TRS(new Vector3(x * scale, y * scale), Quaternion.identity,
                    new Vector3(scale, scale, 1));
                Box(-x - 2, -y - 2, 1044 + 2 * x, 684 + 2 * y, Paper, 0);
                Box(-x - 2, -y - 2, 1044 + 2 * x, y + 74, White, 0);
                Box(-x - 2, 72, 1044 + 2 * x, 1, Line, 0);
            }
            public void Dispose()
            {
                // A control may disappear before release (e.g. a peer joins).
                if (Event.current.rawType == EventType.MouseUp ||
                    (Event.current.type == EventType.Repaint && !pressedVisible))
                    CancelPress();
                if (Event.current.type == EventType.Repaint) pressedVisible = false;
                GUI.color = color;
                GUI.enabled = enabled;
                GUI.matrix = matrix;
            }
        }

        public static void Box(float x, float y, float w, float h, Color c, float radius = 9)
        {
            if (Event.current.type == EventType.Repaint)
                GUI.DrawTexture(new Rect(x, y, w, h), Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, c, 0, radius);
        }

        public static void Panel(float x, float y, float w, float h)
        {
            Box(x, y + 3, w, h, Rgb(0xE5EAF2), 16);
            Box(x, y, w, h, Line, 16);
            Box(x + 1, y + 1, w - 2, h - 2, White, 15);
        }

        public static void Stroke(float x, float y, float dx, float dy, float thickness, Color c)
        {
            var old = GUI.matrix;
            GUI.matrix = old * Matrix4x4.TRS(new Vector3(x, y), Quaternion.Euler(0, 0,
                Mathf.Atan2(dy, dx) * Mathf.Rad2Deg), Vector3.one);
            Box(-thickness / 2, -thickness / 2, Mathf.Sqrt(dx * dx + dy * dy) + thickness, thickness, c, thickness / 2);
            GUI.matrix = old;
        }

        public static void Check(float x, float y, Color c)
        {
            Stroke(x, y, 4, 4, 2.4f, c);
            Stroke(x + 4, y + 4, 8, -9, 2.4f, c);
        }

        static GUIStyle Style(int size, bool bold, TextAnchor align)
        {
            int key = size * 32 + (int)align * 2 + (bold ? 1 : 0);
            if (!styles.TryGetValue(key, out var style))
            {
                style = new GUIStyle(GUI.skin.label) {
                    fontSize = size, fontStyle = bold ? FontStyle.Bold : FontStyle.Normal,
                    padding = new RectOffset(), alignment = align, wordWrap = true, richText = false,
                    clipping = TextClipping.Clip
                };
                styles.Add(key, style);
            }
            return style;
        }

        public static float Height(string text, float width, int size)
            => Style(size, false, TextAnchor.MiddleLeft).CalcHeight(new GUIContent(text), width);

        public static void Text(float x, float y, float w, float h, string text, int size, Color c,
            bool bold = false, TextAnchor align = TextAnchor.MiddleLeft)
        {
            if (Event.current.type != EventType.Repaint || string.IsNullOrEmpty(text)) return;
            var style = Style(size, bold, align);
            style.normal.textColor = style.hover.textColor = c;
            style.Draw(new Rect(x, y, w, h), new GUIContent(text), false, false, false, false);
        }

        public static void Center(float x, float y, float w, float h, string text, int size, Color c, bool bold = true)
            => Text(x, y, w, h, text, size, c, bold, TextAnchor.MiddleCenter);

        public static bool Hover(Rect r) => GUI.enabled && r.Contains(Event.current.mousePosition);

        static int pressedId;
        static bool pressedVisible;
        static string pressedLabel;
        static void CancelPress()
        {
            if (pressedId != 0 && GUIUtility.hotControl == pressedId) GUIUtility.hotControl = 0;
            pressedLabel = null;
            pressedId = 0;
        }

        public static bool Click(Rect r, string label)
        {
            // An action must match the one the user pressed, even if the room
            // changes state between MouseDown and MouseUp in the same rectangle.
            int id = GUIUtility.GetControlID(label.GetHashCode(), FocusType.Keyboard, r);
            var e = Event.current;
            ViveOwnerDesktopLayout.Observe(label, r);
            if (!GUI.enabled) return false;
            if (e.type == EventType.Repaint)
            {
                if (pressedId == id && pressedLabel == label) pressedVisible = true;
                if (GUIUtility.keyboardControl == id)
                    Box(r.x + 10, r.yMax - 4, r.width - 20, 3, Rgb(0x50C9C0));
            }
            if (e.type == EventType.KeyDown && GUIUtility.keyboardControl == id &&
                (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter || e.keyCode == KeyCode.Space))
            {
                e.Use();
                return true;
            }
            if (e.button != 0) return false;
            if (e.type == EventType.MouseDown && r.Contains(e.mousePosition) && GUIUtility.hotControl == 0)
            {
                GUIUtility.keyboardControl = 0;
                GUIUtility.hotControl = pressedId = id;
                pressedLabel = label;
                e.Use();
            }
            else if (e.type == EventType.MouseUp && GUIUtility.hotControl == id &&
                     pressedId == id && pressedLabel == label)
            {
                CancelPress();
                e.Use();
                return r.Contains(e.mousePosition);
            }
            return false;
        }

        public static bool Button(float x, float y, float w, float h, string label, Color? fill = null,
            bool enabled = true, Color? tint = null, int size = 17)
        {
            var r = new Rect(x, y, w, h);
            var bg = fill ?? White;
            Color fg = tint ?? (fill.HasValue ? White : Ink);
            if (!enabled) { bg = Rgb(0xE1E7EF); fg = Rgb(0x54677D); }
            else if (Hover(r)) bg = fill.HasValue ? Color.Lerp(bg, Ink, .17f) : Sky;
            if (!fill.HasValue && enabled) Box(x, y, w, h, Hover(r) ? Blue : Line, 10);
            int inset = fill.HasValue ? 0 : 2;
            Box(x + inset, y + inset, w - inset * 2, h - inset * 2, bg, 10 - inset);
            Center(x, y, w, h, label, size, fg);
            return enabled && Click(r, label);
        }

        public static string Field(float x, float y, float w, string name, string value, int size = 19)
        {
            var r = new Rect(x, y, w, 46);
            bool focus = GUI.GetNameOfFocusedControl() == name;
            Box(x, y, w, 46, focus ? Blue : Hover(r) ? Muted : Rgb(0xBCCADA));
            float inset = focus ? 3 : 2;
            Box(x + inset, y + inset, w - 2 * inset, 46 - 2 * inset, White, 9 - inset);
            if (!inputs.TryGetValue(size, out var style))
            {
                style = new GUIStyle(GUIStyle.none) { fontSize = size, alignment = TextAnchor.MiddleLeft,
                    clipping = TextClipping.Clip, wordWrap = false, richText = false, padding = new RectOffset(12,12,0,0) };
                style.normal.textColor = style.active.textColor = style.focused.textColor = style.hover.textColor = Ink;
                inputs.Add(size, style);
            }
            GUI.SetNextControlName(name);
            var old = GUI.skin.settings.cursorColor;
            GUI.skin.settings.cursorColor = Blue;
            string result = GUI.TextField(r, value ?? "", style);
            GUI.skin.settings.cursorColor = old;
            ViveOwnerDesktopLayout.Observe(name, r);
            return result;
        }

        public static bool Option(float x, float y, float w, bool selected, string label)
        {
            var r = new Rect(x, y, w, 40);
            if (Hover(r)) Box(x, y, w, 40, Paper);
            Square(x + 6, y + 9, selected);
            Text(x + 41, y, w - 44, 40, label, 16, Ink);
            return Click(r, label) ? !selected : selected;
        }

        public static void Square(float x, float y, bool selected)
        {
            Box(x, y, 22, 22, selected ? Blue : Rgb(0xABBDD2), 5);
            if (selected) Check(x + 5, y + 11, White);
            else Box(x + 1.5f, y + 1.5f, 19, 19, White, 4);
        }

        public static void Brand(string context)
        {
            Box(42, 15, 42, 42, Blue, 12);
            Stroke(52, 29, 10, 15, 5, White);
            Stroke(62, 44, 11, -16, 5, Rgb(0x81F5E1));
            Box(60, 25, 6, 6, White, 3);
            Text(96, 0, 148, 72, "Vive-Study", 24, Ink, true);
            Box(246, 24, 1, 25, Line, 0);
            Text(266, 0, 460, 72, context, 17, Muted, true);
        }
    }
}
#endif
