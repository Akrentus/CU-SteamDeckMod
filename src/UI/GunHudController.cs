using System.Collections.Generic;
using CUSteamDeckMod.Aim;
using CUSteamDeckMod.Haptics;
using CUSteamDeckMod.Input;
using CUSteamDeckMod.Loot;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CUSteamDeckMod.UI
{
    /// <summary>
    /// Handles firearm HUD D-Pad shortcuts (Left=Rack, Down=Eject Mag, Right=Safety)
    /// via Unity UI ExecuteEvents without moving the virtual cursor, and draws [←] [↓] [→] badges.
    /// </summary>
    public static class GunHudController
    {
        private static GUIStyle _badgeTextStyle;

        public static bool IsGunHudActive(PlayerCamera pc)
        {
            if (pc == null || pc.body == null) return false;
            if (pc.gunMenu == null || !pc.gunMenu.activeInHierarchy) return false;
            if (!pc.body.HoldingItem(pc.body.handSlot)) return false;
            Item held = pc.body.GetItem(pc.body.handSlot);
            return held != null && held.Stats != null && held.Stats.HasTag("gun");
        }

        /// <summary>
        /// Processes firearm D-Pad actions when gun HUD is active and no UI/Info overlay has priority.
        /// Returns true when firearm D-Pad mode is active (blocking world time-scale & Shift binds).
        /// </summary>
        public static bool Update(PlayerCamera pc)
        {
            if (!CursorAimController.IsWorldGameplayActive()) return false;
            if (SmartPickupController.IsHoldingInfo) return false;
            if (!IsGunHudActive(pc)) return false;

            ResolveGunButtons(pc, out Button rackBtn, out Button magBtn, out Button safeBtn);

            if (GamepadInput.GetButtonDown(GamepadButton.DPadLeft))
            {
                if (rackBtn != null)
                {
                    SimulatePointerClick(rackBtn.gameObject);
                }
                else
                {
                    pc.GunRack();
                }
                HapticsController.PlayDoubleMetallicClick();
            }

            if (GamepadInput.GetButtonDown(GamepadButton.DPadDown))
            {
                if (magBtn != null)
                {
                    bool canEject = magBtn.interactable;
                    SimulatePointerClick(magBtn.gameObject);
                    if (canEject)
                    {
                        HapticsController.PlayCrispTap(0.60f, 0.85f, 0.085f, tag: "gun_mag");
                    }
                }
                else
                {
                    pc.GunEjectMag();
                    HapticsController.PlayCrispTap(0.60f, 0.85f, 0.085f, tag: "gun_mag");
                }
            }

            if (GamepadInput.GetButtonDown(GamepadButton.DPadRight))
            {
                if (safeBtn != null)
                {
                    SimulatePointerClick(safeBtn.gameObject);
                }
                else
                {
                    pc.GunToggleSafety();
                }
                HapticsController.PlayMicroTick(0.10f, 0.45f, 0.025f, tag: "gun_safety");
            }

            return true;
        }

        private static void SimulatePointerClick(GameObject target)
        {
            if (target == null) return;

            if (EventSystem.current != null)
            {
                PointerEventData ped = new PointerEventData(EventSystem.current)
                {
                    button = PointerEventData.InputButton.Left
                };
                ExecuteEvents.Execute(target, ped, ExecuteEvents.pointerDownHandler);
                ExecuteEvents.Execute(target, ped, ExecuteEvents.pointerClickHandler);
                ExecuteEvents.Execute(target, ped, ExecuteEvents.pointerUpHandler);
            }
            else if (target.TryGetComponent(out Button btn) && btn.interactable)
            {
                btn.onClick.Invoke();
            }
        }

        private static void ResolveGunButtons(PlayerCamera pc, out Button rackBtn, out Button magBtn, out Button safeBtn)
        {
            rackBtn = pc.gunRackImage != null
                ? (pc.gunRackImage.GetComponent<Button>() ?? pc.gunRackImage.GetComponentInParent<Button>())
                : null;
            magBtn = pc.gunMagButton;
            safeBtn = pc.gunSafeImage != null
                ? (pc.gunSafeImage.GetComponent<Button>() ?? pc.gunSafeImage.GetComponentInParent<Button>())
                : null;

            if (rackBtn != null && magBtn != null && safeBtn != null) return;

            // Fallback: sort active buttons inside gunMenu left-to-right
            Button[] all = pc.gunMenu.GetComponentsInChildren<Button>(false);
            if (all.Length >= 3)
            {
                List<Button> sorted = new List<Button>(all);
                sorted.Sort((a, b) =>
                    UIOverlayHelper.GetScreenCenter(a.GetComponent<RectTransform>()).x
                        .CompareTo(UIOverlayHelper.GetScreenCenter(b.GetComponent<RectTransform>()).x)
                );
                if (rackBtn == null) rackBtn = sorted[0];
                if (magBtn == null) magBtn = sorted[1];
                if (safeBtn == null) safeBtn = sorted[2];
            }
        }

        public static void OnGUI()
        {
            PlayerCamera pc = PlayerCamera.main;
            if (!CursorAimController.IsWorldGameplayActive()) return;
            if (SmartPickupController.IsHoldingInfo) return;
            if (!IsGunHudActive(pc)) return;

            EnsureStyle();
            ResolveGunButtons(pc, out Button rackBtn, out Button magBtn, out Button safeBtn);

            DrawButtonBadge(rackBtn, "←", true);
            DrawButtonBadge(magBtn, "↓", magBtn == null || magBtn.interactable);
            DrawButtonBadge(safeBtn, "→", true);
        }

        private static void DrawButtonBadge(Button btn, string glyph, bool active)
        {
            if (btn == null || !btn.gameObject.activeInHierarchy) return;
            RectTransform rt = btn.GetComponent<RectTransform>();
            if (rt == null) return;

            Rect btnRect = UIOverlayHelper.GetGuiRect(rt, 0f);
            if (btnRect.width <= 0f || btnRect.height <= 0f) return;

            float scale = Mathf.Clamp(Screen.height / 800f, 0.85f, 1.5f);
            int w = Mathf.RoundToInt(36f * scale);
            int h = Mathf.RoundToInt(28f * scale);
            int x = Mathf.RoundToInt(btnRect.center.x - w * 0.5f);
            int y = Mathf.RoundToInt(btnRect.y - h - 6f * scale);

            Rect r = new Rect(x, y, w, h);
            Color bg = active
                ? new Color(0.05f, 0.06f, 0.08f, 0.92f)
                : new Color(0.05f, 0.06f, 0.08f, 0.50f);
            Color border = active
                ? new Color(0.95f, 0.96f, 1.00f, 0.95f)
                : new Color(0.60f, 0.62f, 0.66f, 0.45f);

            UIOverlayHelper.DrawSolidRect(r, bg);
            UIOverlayHelper.DrawPixelOutline(r, border, 1f, shadow: true);

            _badgeTextStyle.fontSize = Mathf.RoundToInt(19f * scale);
            _badgeTextStyle.normal.textColor = active
                ? Color.white
                : new Color(0.65f, 0.67f, 0.70f, 0.55f);
            GUI.Label(r, glyph, _badgeTextStyle);
        }

        private static void EnsureStyle()
        {
            if (_badgeTextStyle != null) return;
            _badgeTextStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 19,
                fontStyle = FontStyle.Bold,
                padding = new RectOffset(4, 4, 2, 2)
            };
        }
    }
}
