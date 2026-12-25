using System;
using System.Collections.Generic;
using System.Reflection;
using CUSteamDeckMod.Aim;
using CUSteamDeckMod.Loot;
using CUSteamDeckMod.UI;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;

namespace CUSteamDeckMod.Input
{
    /// <summary>
    /// Harmony input hooks translating Steam Deck virtual cursor, triggers, buttons, and paddles
    /// into Unity Input, EventSystem BaseInput, and Casualties: Unknown actions.
    /// </summary>
    public static class InputHooks
    {
        public static bool SuppressInputHooks;

        // Per-frame virtual states (reset and recomputed by SteamDeckController before Update)
        public static bool VirtualMouse0Held;
        public static bool VirtualMouse0Down;
        public static bool VirtualMouse0Up;

        public static bool VirtualMouse1Held;
        public static bool VirtualMouse1Down;
        public static bool VirtualMouse1Up;

        public static bool BlockWorldAttackThisFrame;

        private static readonly Dictionary<KeyCode, bool> _heldKeys = new Dictionary<KeyCode, bool>();
        private static readonly Dictionary<KeyCode, bool> _downKeys = new Dictionary<KeyCode, bool>();
        private static readonly Dictionary<KeyCode, bool> _upKeys = new Dictionary<KeyCode, bool>();

        private static readonly FieldInfo _altHoverActiveField = AccessTools.Field(typeof(AltHoverScript), "active");
        private static bool _forcedAltHoverLastFrame;
        private static bool _savedAltHoverState;

        public static void ClearFrameState()
        {
            VirtualMouse0Held = false;
            VirtualMouse0Down = false;
            VirtualMouse0Up = false;
            VirtualMouse1Held = false;
            VirtualMouse1Down = false;
            VirtualMouse1Up = false;
            BlockWorldAttackThisFrame = false;

            _heldKeys.Clear();
            _downKeys.Clear();
            _upKeys.Clear();
        }

        public static void SetVirtualKey(KeyCode key, bool held, bool down, bool up)
        {
            if (key == KeyCode.None) return;
            if (held) _heldKeys[key] = true;
            if (down) _downKeys[key] = true;
            if (up) _upKeys[key] = true;
        }

        public static void SetVirtualAction(string actionName, bool held, bool down, bool up)
        {
            KeyCode bind = KeyBinds.GetBind(actionName);
            if (bind != KeyCode.None)
            {
                SetVirtualKey(bind, held, down, up);
            }
        }

        private static bool HasVirtualKey(Dictionary<KeyCode, bool> map, KeyCode key)
        {
            return map.TryGetValue(key, out bool val) && val;
        }

        private static bool ShouldInjectVirtualCursor()
        {
            return CursorAimController.IsVirtualCursorActive || GamepadInput.IsConnected;
        }

        // --- UnityEngine.Input Patches ---

        [HarmonyPatch(typeof(UnityEngine.Input), nameof(UnityEngine.Input.mousePosition), MethodType.Getter)]
        [HarmonyPrefix]
        private static bool InputMousePositionPrefix(ref Vector3 __result)
        {
            if (SuppressInputHooks || !ShouldInjectVirtualCursor()) return true;
            Vector2 v = CursorAimController.GetEffectiveMousePosition();
            __result = new Vector3(v.x, v.y, 0f);
            return false;
        }

        [HarmonyPatch(typeof(UnityEngine.Input), nameof(UnityEngine.Input.GetMouseButton), new[] { typeof(int) })]
        [HarmonyPostfix]
        private static void InputGetMouseButtonPostfix(int button, ref bool __result)
        {
            if (SuppressInputHooks) return;
            if (button == 0 && VirtualMouse0Held) __result = true;
            if (button == 1 && VirtualMouse1Held) __result = true;
        }

        [HarmonyPatch(typeof(UnityEngine.Input), nameof(UnityEngine.Input.GetMouseButtonDown), new[] { typeof(int) })]
        [HarmonyPostfix]
        private static void InputGetMouseButtonDownPostfix(int button, ref bool __result)
        {
            if (SuppressInputHooks) return;
            if (button == 0 && VirtualMouse0Down) __result = true;
            if (button == 1 && VirtualMouse1Down) __result = true;
        }

        [HarmonyPatch(typeof(UnityEngine.Input), nameof(UnityEngine.Input.GetMouseButtonUp), new[] { typeof(int) })]
        [HarmonyPostfix]
        private static void InputGetMouseButtonUpPostfix(int button, ref bool __result)
        {
            if (SuppressInputHooks) return;
            if (button == 0 && VirtualMouse0Up) __result = true;
            if (button == 1 && VirtualMouse1Up) __result = true;
        }

        [HarmonyPatch(typeof(UnityEngine.Input), nameof(UnityEngine.Input.GetKey), new[] { typeof(KeyCode) })]
        [HarmonyPostfix]
        private static void InputGetKeyPostfix(KeyCode key, ref bool __result)
        {
            if (SuppressInputHooks) return;
            if (HasVirtualKey(_heldKeys, key)) __result = true;
            else if (key == KeyCode.Mouse0 && VirtualMouse0Held) __result = true;
            else if (key == KeyCode.Mouse1 && VirtualMouse1Held) __result = true;
        }

        [HarmonyPatch(typeof(UnityEngine.Input), nameof(UnityEngine.Input.GetKeyDown), new[] { typeof(KeyCode) })]
        [HarmonyPostfix]
        private static void InputGetKeyDownPostfix(KeyCode key, ref bool __result)
        {
            if (SuppressInputHooks) return;
            if (HasVirtualKey(_downKeys, key)) __result = true;
            else if (key == KeyCode.Mouse0 && VirtualMouse0Down) __result = true;
            else if (key == KeyCode.Mouse1 && VirtualMouse1Down) __result = true;
        }

        [HarmonyPatch(typeof(UnityEngine.Input), nameof(UnityEngine.Input.GetKeyUp), new[] { typeof(KeyCode) })]
        [HarmonyPostfix]
        private static void InputGetKeyUpPostfix(KeyCode key, ref bool __result)
        {
            if (SuppressInputHooks) return;
            if (HasVirtualKey(_upKeys, key)) __result = true;
            else if (key == KeyCode.Mouse0 && VirtualMouse0Up) __result = true;
            else if (key == KeyCode.Mouse1 && VirtualMouse1Up) __result = true;
        }

        // --- EventSystem BaseInput Patches (ensures Unity UI clicks & drags match virtual cursor & LT) ---

        [HarmonyPatch(typeof(UnityEngine.Input), nameof(UnityEngine.Input.mousePresent), MethodType.Getter)]
        [HarmonyPostfix]
        private static void InputMousePresentPostfix(ref bool __result)
        {
            if (SuppressInputHooks) return;
            if (ShouldInjectVirtualCursor()) __result = true;
        }

        [HarmonyPatch(typeof(BaseInput), nameof(BaseInput.mousePresent), MethodType.Getter)]
        [HarmonyPostfix]
        private static void BaseInputMousePresentPostfix(ref bool __result)
        {
            if (SuppressInputHooks) return;
            if (ShouldInjectVirtualCursor()) __result = true;
        }

        [HarmonyPatch(typeof(BaseInput), nameof(BaseInput.mousePosition), MethodType.Getter)]
        [HarmonyPrefix]
        private static bool BaseInputMousePositionPrefix(ref Vector2 __result)
        {
            if (SuppressInputHooks || !ShouldInjectVirtualCursor()) return true;
            __result = CursorAimController.GetEffectiveMousePosition();
            return false;
        }

        [HarmonyPatch(typeof(BaseInput), nameof(BaseInput.GetMouseButton), new[] { typeof(int) })]
        [HarmonyPostfix]
        private static void BaseInputGetMouseButtonPostfix(int button, ref bool __result)
        {
            if (SuppressInputHooks) return;
            if (button == 0 && VirtualMouse0Held) __result = true;
            if (button == 1 && VirtualMouse1Held) __result = true;
        }

        [HarmonyPatch(typeof(BaseInput), nameof(BaseInput.GetMouseButtonDown), new[] { typeof(int) })]
        [HarmonyPostfix]
        private static void BaseInputGetMouseButtonDownPostfix(int button, ref bool __result)
        {
            if (SuppressInputHooks) return;
            if (button == 0 && VirtualMouse0Down) __result = true;
            if (button == 1 && VirtualMouse1Down) __result = true;
        }

        [HarmonyPatch(typeof(BaseInput), nameof(BaseInput.GetMouseButtonUp), new[] { typeof(int) })]
        [HarmonyPostfix]
        private static void BaseInputGetMouseButtonUpPostfix(int button, ref bool __result)
        {
            if (SuppressInputHooks) return;
            if (button == 0 && VirtualMouse0Up) __result = true;
            if (button == 1 && VirtualMouse1Up) __result = true;
        }

        // --- Game-specific guard patches ---

        [HarmonyPatch(typeof(PlayerCamera), "HandleAttacks")]
        [HarmonyPrefix]
        private static bool PlayerCameraHandleAttacksPrefix(PlayerCamera __instance)
        {
            if (BlockWorldAttackThisFrame) return false;
            if (SmartPickupController.IsSlotMenuOpen) return false;
            if (CursorAimController.IsAnyMenuOpen()) return false;
            return true;
        }

        [HarmonyPatch(typeof(PlayerCamera), "HandleInput")]
        [HarmonyPrefix]
        private static bool PlayerCameraHandleInputPrefix(PlayerCamera __instance)
        {
            // When Quick-Loot Slot Menu is open, prevent world actions/jump/throw/inventory toggles
            if (SmartPickupController.IsSlotMenuOpen)
            {
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(AltHoverScript), "Update")]
        [HarmonyPrefix]
        private static void AltHoverScriptUpdatePrefix(AltHoverScript __instance)
        {
            if (_altHoverActiveField == null) return;

            bool wantSmartHighlight = SmartPickupController.IsHighlightActive;
            if (wantSmartHighlight && !_forcedAltHoverLastFrame)
            {
                _savedAltHoverState = (bool)_altHoverActiveField.GetValue(__instance);
                _forcedAltHoverLastFrame = true;
            }
            else if (!wantSmartHighlight && _forcedAltHoverLastFrame)
            {
                _altHoverActiveField.SetValue(__instance, _savedAltHoverState);
                _forcedAltHoverLastFrame = false;
            }
        }

        [HarmonyPatch(typeof(AltHoverScript), "Update")]
        [HarmonyPostfix]
        private static void AltHoverScriptUpdatePostfix(AltHoverScript __instance)
        {
            // Ensure AltHoverScript shows labels when SmartPickup is active even with togglelabels enabled
            if (!SmartPickupController.IsHighlightActive || _altHoverActiveField == null) return;

            bool currentlyActive = (bool)_altHoverActiveField.GetValue(__instance);
            if (!currentlyActive)
            {
                _altHoverActiveField.SetValue(__instance, true);
            }
        }
    }
}
