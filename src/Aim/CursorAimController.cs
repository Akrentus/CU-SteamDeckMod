using CUSteamDeckMod.Input;
using CUSteamDeckMod.Loot;
using CUSteamDeckMod.UI;
using UnityEngine;

namespace CUSteamDeckMod.Aim
{
    /// <summary>
    /// Manages the virtual mouse cursor across 3 contextual Right Stick modes:
    /// 1) Invisible world aim ring around the character (retaining last position on release),
    /// 2) Free mouse (R3 toggle or automatically in menus/UI),
    /// 3) Quick-loot slot selection (delegated to SmartPickupController).
    /// Also supports slow Left Stick medical dragging in WoundView.
    /// </summary>
    public static class CursorAimController
    {
        /// <summary>
        /// Exact world interaction / pickup radius from Body.DoPickupCheck and PlayerCamera.TryPickupFromWorld.
        /// </summary>
        public const float WorldInteractionRadius = 10.0f;

        private static Vector2 _virtualCursorPos;
        private static Vector2 _aimOffsetWorld = new Vector2(2.0f, 0.25f);
        private static bool _freeMouseToggled;
        private static bool _initialized;
        private static Vector2 _lastRealMousePos;
        private static bool _virtualCursorActive = true;
        private static int _prevMenuMask;
        private static bool _hideMenuCursorUntilStickMoved;

        public static Vector2 VirtualCursorPos
        {
            get => _virtualCursorPos;
            set => _virtualCursorPos = ClampToScreen(value);
        }

        public static bool IsFreeMouseToggled => _freeMouseToggled;
        public static bool IsVirtualCursorActive => _virtualCursorActive;
        public static bool HasStickMovedInCurrentMenu => !_hideMenuCursorUntilStickMoved;

        public static bool ShouldParkCursorOffscreen =>
            IsAnyMenuOpen()
            && _hideMenuCursorUntilStickMoved
            && !WoundViewNavController.IsMedicalDragActiveOrReleasing
            && !WoundViewNavController.IsSleepConfirmArmed;

        public static Vector2 GetEffectiveMousePosition() =>
            ShouldParkCursorOffscreen ? new Vector2(-9999f, -9999f) : _virtualCursorPos;

        public static bool IsInFreeMouseMode =>
            _freeMouseToggled || IsAnyMenuOpen();

        public static void ResetForNewScene()
        {
            _freeMouseToggled = false;
            _aimOffsetWorld = new Vector2(2.0f, 0.25f);
            _virtualCursorPos = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            _prevMenuMask = 0;
            _hideMenuCursorUntilStickMoved = true;
        }

        private static int GetActiveMenuMask()
        {
            PlayerCamera pc = PlayerCamera.main;
            if (pc == null || pc.body == null) return 1 << 0;
            int mask = 0;
            if (PauseHandler.paused) mask |= 1 << 1;
            if (SettingsMenu.instance != null) mask |= 1 << 2;
            if (ScrollableText.textExists) mask |= 1 << 3;
            if (ConsoleScript.instance != null && ConsoleScript.instance.active) mask |= 1 << 4;
            if (MinigameBase.main != null && MinigameBase.main.currentMinigame != null) mask |= 1 << 5;
            if (LiquidTransfer.instance != null) mask |= 1 << 6;
            if (pc.radialOpen) mask |= 1 << 7;
            if (pc.woundView != null && pc.woundView.activeSelf) mask |= 1 << 8;
            if (pc.craftingPanel != null && pc.craftingPanel.activeSelf) mask |= 1 << 9;
            if (pc.tradeMenu != null && pc.tradeMenu.activeSelf) mask |= 1 << 10;
            if (pc.itemCustomizer != null && pc.itemCustomizer.activeSelf) mask |= 1 << 11;
            if (SmartPickupController.IsSlotMenuOpen) mask |= 1 << 12;
            if (pc.didDeathScreen) mask |= 1 << 13;
            return mask;
        }

        public static bool IsAnyMenuOpen()
        {
            PlayerCamera pc = PlayerCamera.main;
            if (pc == null || pc.body == null) return true; // Main menu / pre-run
            if (PauseHandler.paused) return true;
            if (SettingsMenu.instance != null) return true;
            if (ScrollableText.textExists) return true;
            if (ConsoleScript.instance != null && ConsoleScript.instance.active) return true;
            if (MinigameBase.main != null && MinigameBase.main.currentMinigame != null) return true;
            if (LiquidTransfer.instance != null) return true;
            if (pc.radialOpen) return true;
            if (pc.woundView != null && pc.woundView.activeSelf) return true;
            if (pc.craftingPanel != null && pc.craftingPanel.activeSelf) return true;
            if (pc.tradeMenu != null && pc.tradeMenu.activeSelf) return true;
            if (pc.itemCustomizer != null && pc.itemCustomizer.activeSelf) return true;
            if (SmartPickupController.IsSlotMenuOpen) return true;
            if (pc.didDeathScreen) return true;
            return false;
        }

        public static bool IsWorldGameplayActive()
        {
            PlayerCamera pc = PlayerCamera.main;
            if (pc == null || pc.body == null) return false;
            if (!pc.body.alive) return false;
            if (WorldGeneration.world != null && WorldGeneration.world.cutsceneActive) return false;
            if (IsAnyMenuOpen()) return false;
            if (SmartPickupController.IsSlotMenuOpen) return false;
            return true;
        }

        public static void Update(Vector2 realMousePos)
        {
            if (!_initialized)
            {
                _initialized = true;
                _virtualCursorPos = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
                _lastRealMousePos = realMousePos;
            }

            Vector2 realDelta = realMousePos - _lastRealMousePos;
            _lastRealMousePos = realMousePos;

            if (GamepadInput.AnyGamepadActivityThisFrame)
            {
                _virtualCursorActive = true;
            }
            else if (realDelta.sqrMagnitude > 9f)
            {
                _virtualCursorActive = false;
                _virtualCursorPos = ClampToScreen(realMousePos);
                if (IsWorldGameplayActive() && Camera.main != null && !_freeMouseToggled)
                {
                    Vector2 world = Camera.main.ScreenToWorldPoint(_virtualCursorPos);
                    _aimOffsetWorld = Vector2.ClampMagnitude(world - GetCharacterCenterWorld(), WorldInteractionRadius);
                }
            }

            if (GamepadInput.IsConnected)
            {
                Cursor.visible = !_virtualCursorActive && !ShouldParkCursorOffscreen;
            }

            // Hide custom menu crosshair and park cursor offscreen when a menu opens until Right Stick moves past deadzone
            int menuMask = GetActiveMenuMask();
            if (menuMask != _prevMenuMask)
            {
                _prevMenuMask = menuMask;
                _hideMenuCursorUntilStickMoved = menuMask != 0;
            }

            // Mode 3: Quick-loot slot selection owns Right Stick
            if (SmartPickupController.IsSlotMenuOpen)
            {
                return;
            }

            // Handle R3 toggle in world gameplay
            if (IsWorldGameplayActive() && GamepadInput.GetButtonDown(GamepadButton.R3))
            {
                _freeMouseToggled = !_freeMouseToggled;
                if (!_freeMouseToggled && Camera.main != null)
                {
                    // Return smoothly into aim ring from current cursor world direction
                    Vector2 world = Camera.main.ScreenToWorldPoint(_virtualCursorPos);
                    _aimOffsetWorld = Vector2.ClampMagnitude(world - GetCharacterCenterWorld(), WorldInteractionRadius);
                }
                if (PlayerCamera.main != null)
                {
                    PlayerCamera.main.PlayUISound(PlayerCamera.UISoundType.MiniClick);
                }
            }

            // Medical drag in WoundView with Left Stick (slow precision movement)
            if (WoundViewNavController.IsMedicalDragging)
            {
                Vector2 ls = GamepadInput.LeftStick;
                if (ls.sqrMagnitude > 0.0001f)
                {
                    _virtualCursorPos += ls * (ModConfig.MedicalDragSensitivity.Value * Time.unscaledDeltaTime);
                    _virtualCursorPos = ClampToScreen(_virtualCursorPos);
                }
            }

            // Right stick control
            Vector2 rs = GamepadInput.RightStick;
            if (IsInFreeMouseMode)
            {
                // Mode 2: Free Mouse
                if (rs.sqrMagnitude > 0.0001f)
                {
                    if (_hideMenuCursorUntilStickMoved)
                    {
                        _hideMenuCursorUntilStickMoved = false;
                        // Spawn cursor cleanly on the currently focused D-Pad slot or screen center
                        Vector2? focusedPos = InventoryNavController.GetSelectedSlotScreenCenter()
                            ?? WoundViewNavController.GetSelectedSlotScreenCenter();
                        _virtualCursorPos = ClampToScreen(focusedPos ?? new Vector2(Screen.width * 0.5f, Screen.height * 0.5f));
                    }
                    _virtualCursorPos += rs * (ModConfig.FreeMouseSensitivity.Value * Time.unscaledDeltaTime);
                    _virtualCursorPos = ClampToScreen(_virtualCursorPos);
                }
            }
            else if (Camera.main != null && PlayerCamera.main != null && PlayerCamera.main.body != null)
            {
                // Mode 1: Invisible circle around character (radius = WorldInteractionRadius)
                if (rs.sqrMagnitude > 0.0001f)
                {
                    float worldSpeed = 12.0f * ModConfig.RingAimSensitivity.Value;
                    _aimOffsetWorld += rs * (worldSpeed * Time.unscaledDeltaTime);
                }
                // Clamp to exact world interaction radius and NEVER auto-return when rs == 0
                _aimOffsetWorld = Vector2.ClampMagnitude(_aimOffsetWorld, WorldInteractionRadius);

                Vector3 worldAim = (Vector3)GetCharacterCenterWorld() + (Vector3)_aimOffsetWorld;
                _virtualCursorPos = ClampToScreen(Camera.main.WorldToScreenPoint(worldAim));
            }
        }

        public static void SetCursorToWorldPos(Vector2 worldPos)
        {
            if (Camera.main != null)
            {
                _virtualCursorPos = ClampToScreen(Camera.main.WorldToScreenPoint(worldPos));
            }
        }

        public static Vector2 GetCharacterCenterWorld()
        {
            if (PlayerCamera.main != null && PlayerCamera.main.body != null)
            {
                return PlayerCamera.main.body.transform.position;
            }
            return Vector2.zero;
        }

        private static Vector2 ClampToScreen(Vector2 pos)
        {
            pos.x = Mathf.Clamp(pos.x, 1f, Mathf.Max(1f, Screen.width - 1f));
            pos.y = Mathf.Clamp(pos.y, 1f, Mathf.Max(1f, Screen.height - 1f));
            return pos;
        }

        public static void OnGUI()
        {
            if (!_virtualCursorActive) return;
            if (SmartPickupController.IsSlotMenuOpen) return;
            if (IsAnyMenuOpen() && _hideMenuCursorUntilStickMoved) return;

            bool holding = GamepadInput.GetButton(GamepadButton.LT)
                || GamepadInput.GetButton(GamepadButton.RT)
                || WoundViewNavController.IsMedicalDragging
                || InventoryNavController.IsGrabbing;

            UIOverlayHelper.DrawVirtualCursor(_virtualCursorPos, IsInFreeMouseMode, holding);
        }
    }
}
