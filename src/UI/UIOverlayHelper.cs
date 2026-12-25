using UnityEngine;

namespace CUSteamDeckMod.UI
{
    /// <summary>
    /// OnGUI helpers for crisp UI selection outlines, button badges, and virtual cursor rendering.
    /// </summary>
    public static class UIOverlayHelper
    {
        private static GUIStyle _badgeStyle;
        private static GUIStyle _labelStyle;
        private static Texture2D _solidTex;
        private static readonly Vector3[] _corners = new Vector3[4];

        private static Texture2D SolidTex
        {
            get
            {
                if (_solidTex == null)
                {
                    _solidTex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                    _solidTex.SetPixel(0, 0, Color.white);
                    _solidTex.Apply();
                }
                return _solidTex;
            }
        }

        private static GUIStyle BadgeStyle
        {
            get
            {
                if (_badgeStyle == null)
                {
                    _badgeStyle = new GUIStyle(GUI.skin.box)
                    {
                        alignment = TextAnchor.MiddleCenter,
                        fontSize = 15,
                        fontStyle = FontStyle.Bold,
                        padding = new RectOffset(6, 6, 2, 2)
                    };
                    _badgeStyle.normal.textColor = Color.white;
                }
                return _badgeStyle;
            }
        }

        public static GUIStyle LabelStyle
        {
            get
            {
                if (_labelStyle == null)
                {
                    _labelStyle = new GUIStyle(GUI.skin.label)
                    {
                        alignment = TextAnchor.MiddleCenter,
                        fontSize = 14,
                        fontStyle = FontStyle.Bold
                    };
                    _labelStyle.normal.textColor = Color.white;
                }
                return _labelStyle;
            }
        }

        /// <summary>
        /// Converts a UI RectTransform into a GUI-space Rect (origin top-left).
        /// </summary>
        public static Rect GetGuiRect(RectTransform rt, float expand = 4f)
        {
            if (rt == null) return Rect.zero;
            Canvas canvas = rt.GetComponentInParent<Canvas>();
            UnityEngine.Camera cam = (canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay)
                ? canvas.worldCamera
                : null;

            rt.GetWorldCorners(_corners);
            float minX = float.MaxValue;
            float maxX = float.MinValue;
            float minY = float.MaxValue;
            float maxY = float.MinValue;

            for (int i = 0; i < 4; i++)
            {
                Vector2 sp = RectTransformUtility.WorldToScreenPoint(cam, _corners[i]);
                if (sp.x < minX) minX = sp.x;
                if (sp.x > maxX) maxX = sp.x;
                if (sp.y < minY) minY = sp.y;
                if (sp.y > maxY) maxY = sp.y;
            }

            float guiX = minX - expand;
            float guiY = Screen.height - maxY - expand;
            float w = (maxX - minX) + expand * 2f;
            float h = (maxY - minY) + expand * 2f;
            return new Rect(guiX, guiY, w, h);
        }

        public static Vector2 GetScreenCenter(RectTransform rt)
        {
            if (rt == null) return Vector2.zero;
            Canvas canvas = rt.GetComponentInParent<Canvas>();
            UnityEngine.Camera cam = (canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay)
                ? canvas.worldCamera
                : null;
            rt.GetWorldCorners(_corners);
            Vector2 sum = Vector2.zero;
            for (int i = 0; i < 4; i++)
            {
                sum += RectTransformUtility.WorldToScreenPoint(cam, _corners[i]);
            }
            return sum * 0.25f;
        }

        public static void DrawOutline(Rect guiRect, Color color, float thickness = 3f)
        {
            if (guiRect.width <= 0f || guiRect.height <= 0f) return;

            Color prev = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, color.a * 0.65f);
            DrawRectBorder(new Rect(guiRect.x - 1f, guiRect.y - 1f, guiRect.width + 2f, guiRect.height + 2f), thickness + 2f);

            GUI.color = color;
            DrawRectBorder(guiRect, thickness);
            GUI.color = prev;
        }

        public static void DrawSolidRect(Rect guiRect, Color color)
        {
            Color prev = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(guiRect, SolidTex);
            GUI.color = prev;
        }

        /// <summary>
        /// Draws a sharp 1px pixel-style outline with an optional subtle 1px dark outer shadow for legibility.
        /// </summary>
        public static void DrawPixelOutline(Rect guiRect, Color color, float thickness = 1f, bool shadow = true)
        {
            if (guiRect.width <= 0f || guiRect.height <= 0f) return;

            Color prev = GUI.color;
            if (shadow)
            {
                GUI.color = new Color(0f, 0f, 0f, color.a * 0.75f);
                DrawRectBorder(new Rect(guiRect.x - 1f, guiRect.y - 1f, guiRect.width + 2f, guiRect.height + 2f), 1f);
            }

            GUI.color = color;
            DrawRectBorder(guiRect, thickness);
            GUI.color = prev;
        }

        /// <summary>
        /// Draws 4 tactical pixel L-brackets at the corners of guiRect without obscuring the center sprite.
        /// </summary>
        public static void DrawCornerBrackets(Rect guiRect, float armLength, float thickness, Color color)
        {
            if (guiRect.width <= 0f || guiRect.height <= 0f) return;
            float len = Mathf.Min(armLength, guiRect.width * 0.45f, guiRect.height * 0.45f);
            if (len <= 0f) return;

            Color prev = GUI.color;

            // 1px dark shadow behind brackets for bright backgrounds
            GUI.color = new Color(0f, 0f, 0f, color.a * 0.70f);
            DrawCornerArms(new Rect(guiRect.x - 1f, guiRect.y - 1f, guiRect.width + 2f, guiRect.height + 2f), len + 1f, thickness + 1f);

            GUI.color = color;
            DrawCornerArms(guiRect, len, thickness);
            GUI.color = prev;
        }

        private static void DrawCornerArms(Rect r, float len, float t)
        {
            // Top-left
            GUI.DrawTexture(new Rect(r.x, r.y, len, t), SolidTex);
            GUI.DrawTexture(new Rect(r.x, r.y, t, len), SolidTex);
            // Top-right
            GUI.DrawTexture(new Rect(r.xMax - len, r.y, len, t), SolidTex);
            GUI.DrawTexture(new Rect(r.xMax - t, r.y, t, len), SolidTex);
            // Bottom-left
            GUI.DrawTexture(new Rect(r.x, r.yMax - t, len, t), SolidTex);
            GUI.DrawTexture(new Rect(r.x, r.yMax - len, t, len), SolidTex);
            // Bottom-right
            GUI.DrawTexture(new Rect(r.xMax - len, r.yMax - t, len, t), SolidTex);
            GUI.DrawTexture(new Rect(r.xMax - t, r.yMax - len, t, len), SolidTex);
        }

        /// <summary>
        /// Draws a Unity Sprite inside guiRect preserving aspect ratio and atlas UVs.
        /// </summary>
        public static void DrawSpriteIcon(Rect guiRect, Sprite sprite, Color tint)
        {
            if (sprite == null || sprite.texture == null) return;
            Texture2D tex = sprite.texture;
            if (tex.width <= 0 || tex.height <= 0) return;

            Rect tr = sprite.textureRect;
            Rect uv = new Rect(
                tr.x / tex.width,
                tr.y / tex.height,
                tr.width / tex.width,
                tr.height / tex.height
            );

            float aspect = tr.width / Mathf.Max(1f, tr.height);
            float w = guiRect.width;
            float h = w / aspect;
            if (h > guiRect.height)
            {
                h = guiRect.height;
                w = h * aspect;
            }

            Rect dest = new Rect(
                guiRect.x + (guiRect.width - w) * 0.5f,
                guiRect.y + (guiRect.height - h) * 0.5f,
                w,
                h
            );

            Color prev = GUI.color;
            GUI.color = tint;
            GUI.DrawTextureWithTexCoords(dest, tex, uv);
            GUI.color = prev;
        }

        /// <summary>
        /// Draws a crisp line in GUI coordinates between pointA and pointB.
        /// </summary>
        public static void DrawLineScreen(Vector2 pointA, Vector2 pointB, float thickness, Color color)
        {
            Vector2 delta = pointB - pointA;
            float len = delta.magnitude;
            if (len < 1f) return;

            float angle = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;
            Matrix4x4 prevMatrix = GUI.matrix;
            Color prevColor = GUI.color;

            GUI.color = color;
            GUIUtility.RotateAroundPivot(angle, pointA);
            GUI.DrawTexture(new Rect(pointA.x, pointA.y - thickness * 0.5f, len, thickness), SolidTex);
            GUI.matrix = prevMatrix;
            GUI.color = prevColor;
        }

        private static void DrawRectBorder(Rect r, float t)
        {
            GUI.DrawTexture(new Rect(r.x, r.y, r.width, t), SolidTex);
            GUI.DrawTexture(new Rect(r.x, r.yMax - t, r.width, t), SolidTex);
            GUI.DrawTexture(new Rect(r.x, r.y + t, t, r.height - t * 2f), SolidTex);
            GUI.DrawTexture(new Rect(r.xMax - t, r.y + t, t, r.height - t * 2f), SolidTex);
        }

        public static void DrawBadge(Vector2 screenPos, string text, Color bgColor, Color textColor)
        {
            GUIContent content = new GUIContent(text);
            Vector2 size = BadgeStyle.CalcSize(content);
            size.x = Mathf.Max(size.x, 30f);
            size.y = Mathf.Max(size.y, 24f);

            float gx = screenPos.x - size.x * 0.5f;
            float gy = (Screen.height - screenPos.y) - size.y * 0.5f;
            Rect r = new Rect(gx, gy, size.x, size.y);

            DrawSolidRect(r, bgColor);
            DrawOutline(r, new Color(1f, 1f, 1f, 0.85f), 1.5f);

            Color prev = BadgeStyle.normal.textColor;
            BadgeStyle.normal.textColor = textColor;
            GUI.Label(r, content, BadgeStyle);
            BadgeStyle.normal.textColor = prev;
        }

        public static void DrawVirtualCursor(Vector2 screenPos, bool freeMode, bool holdingAction)
        {
            float cx = screenPos.x;
            float cy = Screen.height - screenPos.y;

            if (freeMode)
            {
                Color c = holdingAction ? new Color(1f, 0.85f, 0.2f, 0.95f) : new Color(1f, 1f, 1f, 0.95f);
                DrawSolidRect(new Rect(cx - 8f, cy - 1.5f, 16f, 3f), new Color(0f, 0f, 0f, 0.7f));
                DrawSolidRect(new Rect(cx - 1.5f, cy - 8f, 3f, 16f), new Color(0f, 0f, 0f, 0.7f));
                DrawSolidRect(new Rect(cx - 7f, cy - 1f, 14f, 2f), c);
                DrawSolidRect(new Rect(cx - 1f, cy - 7f, 2f, 14f), c);
            }
            else
            {
                // Subtle clean combat aim reticle inside the invisible ring
                Color c = holdingAction ? new Color(1f, 0.35f, 0.35f, 0.9f) : new Color(1f, 1f, 1f, 0.75f);
                DrawSolidRect(new Rect(cx - 2f, cy - 2f, 4f, 4f), c);
                DrawOutline(new Rect(cx - 7f, cy - 7f, 14f, 14f), new Color(c.r, c.g, c.b, c.a * 0.65f), 1.5f);
            }
        }

        /// <summary>
        /// Returns the game-native item display name respecting character INT (Stats.rec.recognizable),
        /// returning the localized unknown category/object placeholder when unidentified.
        /// </summary>
        public static string GetMaskedItemName(Item item)
        {
            if (item == null) return "";
            string masked = PlayerCamera.ItemHoverDescription(item).Item1;
            if (!string.IsNullOrEmpty(masked)) return masked;

            if (item.Stats != null && item.Stats.rec != null && !item.Stats.rec.recognizable)
            {
                return Locale.GetOther("unknownobject");
            }
            return !string.IsNullOrEmpty(item.fullName) ? item.fullName : item.id;
        }
    }
}
