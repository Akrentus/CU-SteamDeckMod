using System.Collections.Generic;
using CUSteamDeckMod.Aim;
using CUSteamDeckMod.Haptics;
using CUSteamDeckMod.Input;
using CUSteamDeckMod.Loot;
using CUSteamDeckMod.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace CUSteamDeckMod
{
    /// <summary>
    /// Central per-frame coordinator running before game scripts (-1000 execution order).
    /// Polls Steam Deck gamepad + paddles, updates sub-controllers, and populates InputHooks.
    /// </summary>
    [DefaultExecutionOrder(-1000)]
    public class SteamDeckController : MonoBehaviour
    {
        private static readonly PlayerCamera.SpeedType[] TimeSteps =
        {
            PlayerCamera.SpeedType.Slowmo,
            PlayerCamera.SpeedType.Normal,
            PlayerCamera.SpeedType.Fast,
            PlayerCamera.SpeedType.SuperFast
        };

        private bool _prevStickLeft;
        private bool _prevStickRight;
        private bool _prevStickUp;
        private bool _prevStickDown;

        private bool _ltActive;
        private bool _ltStartedAsUI;
        private bool _suppressJumpUntilAReleased;
        private bool _suppressSwapHandsUntilXReleased;
        private bool _suppressInventoryUntilYReleased;

        // Layer-end savePanel state
        private bool _wasSavePanelOpen;
        private bool _ignoreSaveLeftWhileHeld;
        private bool _ignoreSaveRightWhileHeld;
        private Button _saveAndExitButton;
        private Button _continueRunButton;

        // Cutscene ending/surface art screen state (SurfaceBreachCutscene, MercEnding, EscapeEnding)
        private bool _wasCutsceneArtActive;
        private bool _ignoreCutsceneAdvanceWhileHeld;

        private void OnEnable()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDisable()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            _prevStickLeft = _prevStickRight = _prevStickUp = _prevStickDown = false;
            _ltActive = false;
            _ltStartedAsUI = false;
            _suppressJumpUntilAReleased = false;
            _suppressSwapHandsUntilXReleased = false;
            _suppressInventoryUntilYReleased = false;
            _wasSavePanelOpen = false;
            _ignoreSaveLeftWhileHeld = false;
            _ignoreSaveRightWhileHeld = false;
            _saveAndExitButton = null;
            _continueRunButton = null;
            _wasCutsceneArtActive = false;
            _ignoreCutsceneAdvanceWhileHeld = false;
            SmartPickupController.Reset();
            LiquidTransferNavController.Reset();
            TradeNavController.Reset();
            InventoryNavController.Reset();
            WoundViewNavController.Reset();
            CraftingNavController.Reset();
            SettingsTabController.Reset();
            CursorAimController.ResetForNewScene();
            VibrationEvents.ResetForNewScene();
        }

        private void Update()
        {
            // 1. Sample real hardware mouse & paddle keys without Harmony interference
            Vector2 realMousePos;
            bool realMouse0Held;
            bool l5Held, l5Down, l5Up;
            bool r4Held, r4Down, r4Up;
            bool r5Held, r5Down, r5Up;

            InputHooks.SuppressInputHooks = true;
            try
            {
                realMousePos = UnityEngine.Input.mousePosition;
                realMouse0Held = UnityEngine.Input.GetMouseButton(0);

                KeyCode l5 = ModConfig.PaddleL5_BarkKey.Value;
                KeyCode r4 = ModConfig.PaddleR4_DropItemKey.Value;
                KeyCode r5 = ModConfig.PaddleR5_RagdollKey.Value;

                l5Held = l5 != KeyCode.None && UnityEngine.Input.GetKey(l5);
                l5Down = l5 != KeyCode.None && UnityEngine.Input.GetKeyDown(l5);
                l5Up = l5 != KeyCode.None && UnityEngine.Input.GetKeyUp(l5);

                r4Held = r4 != KeyCode.None && UnityEngine.Input.GetKey(r4);
                r4Down = r4 != KeyCode.None && UnityEngine.Input.GetKeyDown(r4);
                r4Up = r4 != KeyCode.None && UnityEngine.Input.GetKeyUp(r4);

                r5Held = r5 != KeyCode.None && UnityEngine.Input.GetKey(r5);
                r5Down = r5 != KeyCode.None && UnityEngine.Input.GetKeyDown(r5);
                r5Up = r5 != KeyCode.None && UnityEngine.Input.GetKeyUp(r5);
            }
            finally
            {
                InputHooks.SuppressInputHooks = false;
            }

            // 2. Poll gamepad
            GamepadInput.Update();
            InputHooks.ClearFrameState();

            if (ConsoleScript.instance != null && ConsoleScript.instance.active)
            {
                return;
            }

            // 3. Sub-controllers (before CursorAimController so medical drag & loot slot menu states are current)
            bool slotMenuWasOpen = SmartPickupController.IsSlotMenuOpen;
            bool menuWasOpenBeforeUpdate = CursorAimController.IsAnyMenuOpen();
            SmartPickupController.Update();
            bool consumedYForLootMenu = !slotMenuWasOpen && SmartPickupController.IsSlotMenuOpen;
            bool consumedBForLootMenu = slotMenuWasOpen && !SmartPickupController.IsSlotMenuOpen;

            WoundViewNavController.Update();
            LiquidTransferNavController.Update();
            TradeNavController.Update();
            InventoryNavController.Update();
            CraftingNavController.Update();
            SettingsTabController.Update();

            // Prevent A held/pressed in any menu (especially Quick-Loot slot confirmation) from leaking into world jump
            if ((slotMenuWasOpen || menuWasOpenBeforeUpdate) &&
                (GamepadInput.GetButton(GamepadButton.A) || GamepadInput.GetButtonDown(GamepadButton.A)))
            {
                _suppressJumpUntilAReleased = true;
            }

            // Prevent X used in SmartPickup / Quick-Loot from leaking into Swap Hands until released
            if (SmartPickupController.ConsumedXThisFrame ||
                ((slotMenuWasOpen || menuWasOpenBeforeUpdate) &&
                 (GamepadInput.GetButton(GamepadButton.X) || GamepadInput.GetButtonDown(GamepadButton.X))))
            {
                _suppressSwapHandsUntilXReleased = true;
            }

            // Prevent Y used in Quick-Loot ([Y] Interact) or closing wheel from opening Inventory until released
            if (SmartPickupController.ConsumedYThisFrame ||
                (slotMenuWasOpen && !SmartPickupController.IsSlotMenuOpen &&
                 (GamepadInput.GetButton(GamepadButton.Y) || GamepadInput.GetButtonDown(GamepadButton.Y))))
            {
                _suppressInventoryUntilYReleased = true;
            }

            // 4. Cursor & Aim rings
            CursorAimController.Update(realMousePos);

            // 5. Translate controller & paddles into virtual game inputs
            ApplyVirtualInputs(
                realMouse0Held,
                consumedYForLootMenu,
                consumedBForLootMenu,
                l5Held, l5Down, l5Up,
                r4Held, r4Down, r4Up,
                r5Held, r5Down, r5Up
            );
        }

        private void ApplyVirtualInputs(
            bool realMouse0Held,
            bool consumedYForLootMenu,
            bool consumedBForLootMenu,
            bool l5Held, bool l5Down, bool l5Up,
            bool r4Held, bool r4Down, bool r4Up,
            bool r5Held, bool r5Down, bool r5Up)
        {
            PlayerCamera pc = PlayerCamera.main;
            bool worldActive = CursorAimController.IsWorldGameplayActive();

            // Left stick movement in world
            Vector2 ls = GamepadInput.LeftStick;
            bool stickLeft = worldActive && ls.x < -0.25f;
            bool stickRight = worldActive && ls.x > 0.25f;
            bool stickUp = worldActive && ls.y > 0.35f;
            bool stickDown = worldActive && ls.y < -0.45f;

            InputHooks.SetVirtualAction("left", stickLeft, stickLeft && !_prevStickLeft, !stickLeft && _prevStickLeft);
            InputHooks.SetVirtualAction("right", stickRight, stickRight && !_prevStickRight, !stickRight && _prevStickRight);
            InputHooks.SetVirtualAction("up", stickUp, stickUp && !_prevStickUp, !stickUp && _prevStickUp);
            InputHooks.SetVirtualAction("down", stickDown, stickDown && !_prevStickDown, !stickDown && _prevStickDown);

            _prevStickLeft = stickLeft;
            _prevStickRight = stickRight;
            _prevStickUp = stickUp;
            _prevStickDown = stickDown;

            // Back paddles -> bark (L5), drop/throw (R4), ragdoll (R5)
            if (pc != null && !PauseHandler.paused && SettingsMenu.instance == null)
            {
                InputHooks.SetVirtualAction("bark", l5Held, l5Down, l5Up);
                InputHooks.SetVirtualAction("throw", r4Held, r4Down, r4Up);
                InputHooks.SetVirtualAction("ragdoll", r5Held, r5Down, r5Up);
            }

            // World buttons (A=Jump, X=SwitchHands, Y=Inventory) + World D-Pad (TimeScale, Ctrl, Shift)
            if (worldActive)
            {
                if (!_suppressJumpUntilAReleased)
                {
                    InputHooks.SetVirtualAction(
                        "jump",
                        GamepadInput.GetButton(GamepadButton.A),
                        GamepadInput.GetButtonDown(GamepadButton.A),
                        GamepadInput.GetButtonUp(GamepadButton.A)
                    );
                }

                if (!_suppressSwapHandsUntilXReleased && !SmartPickupController.ConsumedXThisFrame)
                {
                    InputHooks.SetVirtualAction(
                        "switchhands",
                        false,
                        GamepadInput.GetButtonDown(GamepadButton.X),
                        false
                    );
                }

                if (!consumedYForLootMenu &&
                    !_suppressInventoryUntilYReleased &&
                    !SmartPickupController.ConsumedYThisFrame &&
                    GamepadInput.GetButtonDown(GamepadButton.Y))
                {
                    InputHooks.SetVirtualAction("toggleinventory", false, true, false);
                }

                // World D-Pad priority: 1) Layer-end savePanel, 2) SmartPickup [↓] Info, 3) Gun HUD (← Rack, ↓ Mag, → Safety), 4) World binds
                bool savePanelActive = UpdateSavePanelControls();
                bool holdingLootInfo = !savePanelActive && SmartPickupController.IsHoldingInfo;
                bool gunHudActive = !savePanelActive && !holdingLootInfo && GunHudController.Update(pc);

                if (!savePanelActive && !holdingLootInfo && !gunHudActive)
                {
                    if (GamepadInput.GetButtonDown(GamepadButton.DPadLeft))
                    {
                        StepTimeScale(pc, -1);
                    }
                    else if (GamepadInput.GetButtonDown(GamepadButton.DPadRight))
                    {
                        StepTimeScale(pc, +1);
                    }
                }

                InputHooks.SetVirtualAction(
                    "altview",
                    GamepadInput.GetButton(GamepadButton.DPadUp),
                    GamepadInput.GetButtonDown(GamepadButton.DPadUp),
                    GamepadInput.GetButtonUp(GamepadButton.DPadUp)
                );

                if (!savePanelActive && !holdingLootInfo && !gunHudActive)
                {
                    InputHooks.SetVirtualAction(
                        "expanddesc",
                        GamepadInput.GetButton(GamepadButton.DPadDown),
                        GamepadInput.GetButtonDown(GamepadButton.DPadDown),
                        GamepadInput.GetButtonUp(GamepadButton.DPadDown)
                    );
                }
            }
            else
            {
                if (_wasSavePanelOpen)
                {
                    ResetSavePanelState();
                }

                if (InventoryNavController.IsActive && !TradeNavController.IsMenuOpen && !consumedYForLootMenu && GamepadInput.GetButtonDown(GamepadButton.Y))
                {
                    // Y also closes inventory cleanly (outside trade menu, where Y toggles focus sides)
                    InputHooks.SetVirtualAction("toggleinventory", false, true, false);
                }
            }

            bool cutsceneArtActive = UpdateCutsceneArtControls();

            // View -> Health Menu (R) | Menu -> Crafting Menu (C)
            if (pc != null && !PauseHandler.paused && SettingsMenu.instance == null && !SmartPickupController.IsSlotMenuOpen && !ScrollableText.textExists && !CraftingNavController.IsTypingInSearch && !cutsceneArtActive)
            {
                if (GamepadInput.GetButtonDown(GamepadButton.View))
                {
                    InputHooks.SetVirtualAction("woundview", false, true, false);
                }

                if (GamepadInput.GetButtonDown(GamepadButton.Menu))
                {
                    if (pc.woundView != null && pc.woundView.activeSelf)
                    {
                        pc.ToggleWoundView(sound: false);
                    }
                    InputHooks.SetVirtualAction("craft", false, true, false);
                }
            }

            // ScrollableText advance on A
            if (ScrollableText.textExists && GamepadInput.GetButtonDown(GamepadButton.A))
            {
                ScrollableText st = Object.FindObjectOfType<ScrollableText>();
                if (st != null) st.Skip();
            }

            // B everywhere -> cancel sub-action / close current menu / pause
            if (!consumedBForLootMenu && GamepadInput.GetButtonDown(GamepadButton.B))
            {
                if (LiquidTransferNavController.TryConsumeCancelB())
                {
                    // Cancelled LiquidTransfer UI without confirming
                }
                else if (TradeNavController.TryConsumeCancelB())
                {
                    // Closed nested container or exited trade menu cleanly
                }
                else if (CraftingNavController.TryConsumeCancelB())
                {
                    // Exiting crafting search typing / Steam OSK; keep crafting panel open
                }
                else if (WoundViewNavController.TryConsumeCancelB())
                {
                    // Sub-action (sleep confirm or workout menu) consumed B; keep WoundView open
                }
                else if (SettingsMenu.instance != null)
                {
                    SettingsMenu.instance.Close();
                }
                else
                {
                    InputHooks.SetVirtualAction("pause", false, true, false);
                }
            }

            // Strict LT / RT trigger separation
            ApplyTriggers(pc, worldActive, realMouse0Held);

            // Clear jump suppression only after A has been fully released
            if (_suppressJumpUntilAReleased && !GamepadInput.GetButton(GamepadButton.A))
            {
                InputHooks.SuppressInputHooks = true;
                bool joystickAStillHeld;
                try
                {
                    joystickAStillHeld = UnityEngine.Input.GetKey(KeyCode.JoystickButton0) && !UnityEngine.Input.GetKeyUp(KeyCode.JoystickButton0);
                }
                finally
                {
                    InputHooks.SuppressInputHooks = false;
                }

                if (!joystickAStillHeld)
                {
                    _suppressJumpUntilAReleased = false;
                }
            }

            // Clear Swap Hands suppression only after X has been fully released
            if (_suppressSwapHandsUntilXReleased && !GamepadInput.GetButton(GamepadButton.X))
            {
                InputHooks.SuppressInputHooks = true;
                bool joystickXStillHeld;
                try
                {
                    joystickXStillHeld = UnityEngine.Input.GetKey(KeyCode.JoystickButton2) && !UnityEngine.Input.GetKeyUp(KeyCode.JoystickButton2);
                }
                finally
                {
                    InputHooks.SuppressInputHooks = false;
                }

                if (!joystickXStillHeld)
                {
                    _suppressSwapHandsUntilXReleased = false;
                }
            }

            // Clear Inventory suppression only after Y has been fully released
            if (_suppressInventoryUntilYReleased && !GamepadInput.GetButton(GamepadButton.Y))
            {
                InputHooks.SuppressInputHooks = true;
                bool joystickYStillHeld;
                try
                {
                    joystickYStillHeld = UnityEngine.Input.GetKey(KeyCode.JoystickButton3) && !UnityEngine.Input.GetKeyUp(KeyCode.JoystickButton3);
                }
                finally
                {
                    InputHooks.SuppressInputHooks = false;
                }

                if (!joystickYStillHeld)
                {
                    _suppressInventoryUntilYReleased = false;
                }
            }
        }

        private void ApplyTriggers(PlayerCamera pc, bool worldActive, bool realMouse0Held)
        {
            if (SmartPickupController.IsSlotMenuOpen)
            {
                InputHooks.BlockWorldAttackThisFrame = true;
                return;
            }

            // Check if pointer is currently over any UI element
            List<RaycastResult> uiCasts = null;
            bool pointerOverUI = false;
            bool pointerOverClickableUI = false;

            if (EventSystem.current != null)
            {
                uiCasts = UIUtil.GetEventSystemRaycastResults(CursorAimController.GetEffectiveMousePosition());
                pointerOverUI = UIUtil.IsPointerOverUIElement(uiCasts);
                pointerOverClickableUI = IsOverClickableControl(uiCasts);
            }

            // 1. RT: Strictly world attack / held item use. Blocked in any menu or when hovering UI.
            bool rtHeld = GamepadInput.GetButton(GamepadButton.RT);
            bool rtDown = GamepadInput.GetButtonDown(GamepadButton.RT);
            bool rtUp = GamepadInput.GetButtonUp(GamepadButton.RT);

            bool rtAllowed = worldActive && !pointerOverUI;
            if (!rtAllowed)
            {
                InputHooks.BlockWorldAttackThisFrame = !realMouse0Held || CursorAimController.IsAnyMenuOpen() || pointerOverUI;
            }
            else if (rtHeld || rtDown || rtUp)
            {
                InputHooks.SetVirtualAction("attack", rtHeld, rtDown, rtUp);
                if (KeyBinds.GetBind("attack") == KeyCode.Mouse0)
                {
                    InputHooks.VirtualMouse0Held |= rtHeld;
                    InputHooks.VirtualMouse0Down |= rtDown;
                    InputHooks.VirtualMouse0Up |= rtUp;
                }
            }

            // 2. LT: All interactions (UI click/drag + minigames + world interact / containers / doors)
            bool ltDown = GamepadInput.GetButtonDown(GamepadButton.LT);
            bool ltHeld = GamepadInput.GetButton(GamepadButton.LT);
            bool ltUp = GamepadInput.GetButtonUp(GamepadButton.LT);

            if (ltDown)
            {
                _ltActive = true;
                _ltStartedAsUI = ShouldLtActAsMouse0(pc, pointerOverClickableUI);
            }

            if (_ltActive)
            {
                if (_ltStartedAsUI)
                {
                    InputHooks.VirtualMouse0Held |= ltHeld;
                    InputHooks.VirtualMouse0Down |= ltDown;
                    InputHooks.VirtualMouse0Up |= ltUp;
                    InputHooks.SetVirtualAction("attack", ltHeld, ltDown, ltUp);

                    // Prevent LT from triggering world attacks when it simulates Mouse0 in UI/minigames
                    if (!rtHeld && !realMouse0Held)
                    {
                        InputHooks.BlockWorldAttackThisFrame = true;
                    }
                }
                else
                {
                    InputHooks.SetVirtualAction("iteminteract", ltHeld, ltDown, ltUp);
                    if (KeyBinds.GetBind("iteminteract") == KeyCode.Mouse1)
                    {
                        InputHooks.VirtualMouse1Held |= ltHeld;
                        InputHooks.VirtualMouse1Down |= ltDown;
                        InputHooks.VirtualMouse1Up |= ltUp;
                    }
                }

                if (ltUp || !ltHeld)
                {
                    _ltActive = false;
                    _ltStartedAsUI = false;
                }
            }

            // 3. Medical drag from WoundView (A hold/release on medical item)
            bool medStart = WoundViewNavController.ConsumeStartDragThisFrame();
            bool medHeld = WoundViewNavController.IsMedicalDragging;
            bool medEnd = WoundViewNavController.ConsumeReleaseDragThisFrame();
            if (medStart || medHeld || medEnd)
            {
                InputHooks.SetVirtualAction("iteminteract", medHeld, medStart, medEnd);
                if (KeyBinds.GetBind("iteminteract") == KeyCode.Mouse1)
                {
                    InputHooks.VirtualMouse1Held |= medHeld;
                    InputHooks.VirtualMouse1Down |= medStart;
                    InputHooks.VirtualMouse1Up |= medEnd;
                }
            }
        }

        private static bool ShouldLtActAsMouse0(PlayerCamera pc, bool pointerOverClickableUI)
        {
            if (pc == null) return true; // Main menu
            if (PauseHandler.paused || SettingsMenu.instance != null) return true;
            if (ScrollableText.textExists) return true;
            if (MinigameBase.main != null && MinigameBase.main.currentMinigame != null) return true;
            if (LiquidTransfer.instance != null) return true;
            if (pc.craftingPanel != null && pc.craftingPanel.activeSelf) return true;
            if (pc.itemCustomizer != null && pc.itemCustomizer.activeSelf) return true;
            if (pointerOverClickableUI) return true;
            return false;
        }

        private static bool IsOverClickableControl(List<RaycastResult> uiCasts)
        {
            if (uiCasts == null) return false;
            for (int i = 0; i < uiCasts.Count; i++)
            {
                GameObject go = uiCasts[i].gameObject;
                if (go == null) continue;
                // Note: InvButton / ItemLabel / WoundViewLimb use iteminteract (Mouse1), not Selectable Mouse0
                if (go.GetComponent<InvButton>() != null || go.GetComponent<ItemLabel>() != null || go.GetComponent<WoundViewLimb>() != null)
                {
                    continue;
                }
                if (go.GetComponent<Selectable>() != null || go.GetComponentInParent<Selectable>() != null)
                {
                    return true;
                }
            }
            return false;
        }

        private static void StepTimeScale(PlayerCamera pc, int delta)
        {
            if (pc == null || pc.body == null || !pc.body.conscious) return;
            if (WorldGeneration.world != null && WorldGeneration.world.biomeDepth == 11) return;

            int currentIdx = 1; // Default Normal
            for (int i = 0; i < TimeSteps.Length; i++)
            {
                if (TimeSteps[i] == pc.curTimeScale)
                {
                    currentIdx = i;
                    break;
                }
            }

            int nextIdx = Mathf.Clamp(currentIdx + delta, 0, TimeSteps.Length - 1);
            if (nextIdx == currentIdx) return;

            PlayerCamera.SpeedType nextSpeed = TimeSteps[nextIdx];
            pc.SetTimeScale(nextSpeed, switchSound: true);
            if (nextSpeed == PlayerCamera.SpeedType.Slowmo)
            {
                pc.PlayUISound(PlayerCamera.UISoundType.Time, 0.55f);
            }
        }

        private void ResetSavePanelState()
        {
            _wasSavePanelOpen = false;
            _ignoreSaveLeftWhileHeld = false;
            _ignoreSaveRightWhileHeld = false;
            _saveAndExitButton = null;
            _continueRunButton = null;
        }

        private static bool IsSavePanelOpen()
        {
            return WorldGeneration.world != null
                && WorldGeneration.world.savePanel != null
                && WorldGeneration.world.savePanel.activeSelf
                && !PauseHandler.paused
                && SettingsMenu.instance == null;
        }

        private bool UpdateSavePanelControls()
        {
            if (!IsSavePanelOpen())
            {
                if (_wasSavePanelOpen) ResetSavePanelState();
                return false;
            }

            if (!_wasSavePanelOpen)
            {
                _wasSavePanelOpen = true;
                _ignoreSaveLeftWhileHeld = GamepadInput.GetButton(GamepadButton.DPadLeft);
                _ignoreSaveRightWhileHeld = GamepadInput.GetButton(GamepadButton.DPadRight);
                CacheSavePanelButtons();
            }

            if (_ignoreSaveLeftWhileHeld && !GamepadInput.GetButton(GamepadButton.DPadLeft))
            {
                _ignoreSaveLeftWhileHeld = false;
            }
            if (_ignoreSaveRightWhileHeld && !GamepadInput.GetButton(GamepadButton.DPadRight))
            {
                _ignoreSaveRightWhileHeld = false;
            }

            if (!_ignoreSaveLeftWhileHeld && GamepadInput.GetButtonDown(GamepadButton.DPadLeft))
            {
                if (_saveAndExitButton != null && _saveAndExitButton.interactable)
                {
                    _saveAndExitButton.onClick.Invoke();
                }
                else
                {
                    WorldGeneration.world.SaveAndExit();
                }
                ResetSavePanelState();
            }
            else if (!_ignoreSaveRightWhileHeld && GamepadInput.GetButtonDown(GamepadButton.DPadRight))
            {
                if (_continueRunButton != null && _continueRunButton.interactable)
                {
                    _continueRunButton.onClick.Invoke();
                }
                else
                {
                    WorldGeneration.world.ContinueRun();
                }
                ResetSavePanelState();
            }

            return true;
        }

        private void CacheSavePanelButtons()
        {
            _saveAndExitButton = null;
            _continueRunButton = null;
            if (WorldGeneration.world == null || WorldGeneration.world.savePanel == null) return;

            Button[] buttons = WorldGeneration.world.savePanel.GetComponentsInChildren<Button>(true);
            for (int i = 0; i < buttons.Length; i++)
            {
                Button b = buttons[i];
                if (b == null) continue;
                int evtCount = b.onClick.GetPersistentEventCount();
                for (int e = 0; e < evtCount; e++)
                {
                    string method = b.onClick.GetPersistentMethodName(e);
                    if (method == "SaveAndExit") _saveAndExitButton = b;
                    else if (method == "ContinueRun") _continueRunButton = b;
                }
            }
        }

        private static bool IsCutsceneArtScreenActive()
        {
            WorldGeneration world = WorldGeneration.world;
            return world != null
                && world.cutsceneActive
                && world.cutsceneUnder != null
                && world.cutsceneUnder.gameObject.activeSelf
                && !ScrollableText.textExists
                && !PauseHandler.paused
                && SettingsMenu.instance == null;
        }

        private bool UpdateCutsceneArtControls()
        {
            if (!IsCutsceneArtScreenActive())
            {
                _wasCutsceneArtActive = false;
                _ignoreCutsceneAdvanceWhileHeld = false;
                return false;
            }

            if (!_wasCutsceneArtActive)
            {
                _wasCutsceneArtActive = true;
                _ignoreCutsceneAdvanceWhileHeld = GamepadInput.GetButton(GamepadButton.A) || GamepadInput.GetButton(GamepadButton.Menu);
            }

            if (_ignoreCutsceneAdvanceWhileHeld &&
                !GamepadInput.GetButton(GamepadButton.A) &&
                !GamepadInput.GetButton(GamepadButton.Menu))
            {
                _ignoreCutsceneAdvanceWhileHeld = false;
            }

            if (!_ignoreCutsceneAdvanceWhileHeld &&
                (GamepadInput.GetButtonDown(GamepadButton.A) || GamepadInput.GetButtonDown(GamepadButton.Menu)))
            {
                // SurfaceBreachCutscene, MercEnding, and EscapeEnding all wait on KeyBinds.GetBind("attack")
                InputHooks.SetVirtualAction("attack", false, true, false);
            }

            return true;
        }

        private void DrawSavePanelHints()
        {
            if (!IsSavePanelOpen()) return;
            if (_saveAndExitButton == null && _continueRunButton == null)
            {
                CacheSavePanelButtons();
            }

            Color bg = new Color(0.05f, 0.06f, 0.08f, 0.92f);
            DrawButtonHint(_saveAndExitButton, "[←] Save & Quit", bg, new Vector2(Screen.width * 0.35f, Screen.height * 0.32f));
            DrawButtonHint(_continueRunButton, "[→] Continue", bg, new Vector2(Screen.width * 0.65f, Screen.height * 0.32f));
        }

        private static void DrawButtonHint(Button btn, string text, Color bg, Vector2 fallbackScreenPos)
        {
            Vector2 pos = fallbackScreenPos;
            if (btn != null && btn.gameObject.activeInHierarchy)
            {
                RectTransform rt = btn.GetComponent<RectTransform>();
                if (rt != null)
                {
                    Rect r = UIOverlayHelper.GetGuiRect(rt, 0f);
                    float guiY = (r.yMax + 34f <= Screen.height) ? (r.yMax + 18f) : (r.y - 18f);
                    pos = new Vector2(r.center.x, Screen.height - guiY);
                }
            }
            UIOverlayHelper.DrawBadge(pos, text, bg, Color.white);
        }

        private void LateUpdate()
        {
            float dt = Time.unscaledDeltaTime;
            VibrationEvents.Update(dt);
            HapticsController.Update(dt);
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus)
            {
                HapticsController.StopAll(immediate: true);
            }
        }

        private void OnApplicationPause(bool pauseStatus)
        {
            if (pauseStatus)
            {
                HapticsController.StopAll(immediate: true);
            }
        }

        private void OnApplicationQuit()
        {
            HapticsController.StopAll(immediate: true, markQuitting: true);
        }

        private void OnDestroy()
        {
            HapticsController.StopAll(immediate: true);
        }

        private void OnGUI()
        {
            if (ConsoleScript.instance != null && ConsoleScript.instance.active)
            {
                return;
            }

            InventoryNavController.OnGUI();
            TradeNavController.OnGUI();
            LiquidTransferNavController.OnGUI();
            WoundViewNavController.OnGUI();
            CraftingNavController.OnGUI();
            SettingsTabController.OnGUI();
            GunHudController.OnGUI();
            SmartPickupController.OnGUI();
            DrawSavePanelHints();
            if (IsCutsceneArtScreenActive())
            {
                UIOverlayHelper.DrawBadge(
                    new Vector2(Screen.width * 0.5f, 38f),
                    "[A] Continue",
                    new Color(0.05f, 0.06f, 0.08f, 0.88f),
                    Color.white
                );
            }
            CursorAimController.OnGUI();
        }
    }
}
