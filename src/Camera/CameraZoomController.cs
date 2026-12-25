using HarmonyLib;
using UnityEngine;

namespace CUSteamDeckMod.CameraControl
{
    /// <summary>
    /// Mutually exclusive camera mode controller:
    /// - EnableZoomMode = false (Original + Pixelated): enables native "pixelate" setting and leaves camera/orthographicSize untouched.
    /// - EnableZoomMode = true  (Zoom + No Pixelation): disables native "pixelate" setting and applies smooth zoom (with L4 zoom-out).
    /// </summary>
    public static class CameraZoomController
    {
        private static float _currentZoom = 1f;
        private static float? _baseOrthoSize;
        private static bool _initialized;
        private static bool? _lastAppliedZoomMode;
        private static bool _hasModifiedOrtho;

        public static float CurrentZoom => _currentZoom;

        public static void Init()
        {
            ModConfig.EnableZoomMode.SettingChanged += (_, __) => ApplyCameraMode();
            ApplyCameraMode();
        }

        public static void ApplyOptionalPatches(Harmony harmony)
        {
            // No extra URP PixelPerfectCamera patches needed when using the game's native pixelate setting.
        }

        public static void ResetState()
        {
            _baseOrthoSize = null;
            _initialized = false;
            _lastAppliedZoomMode = null;
            _hasModifiedOrtho = false;
            _currentZoom = ModConfig.EnableZoomMode.Value ? ModConfig.ZoomMultiplier.Value : 1f;
        }

        public static void ApplyCameraMode()
        {
            bool zoomMode = ModConfig.EnableZoomMode.Value;
            _lastAppliedZoomMode = zoomMode;

            Settings.EnsureLoaded();
            SettingBool pixelate = Settings.Get<SettingBool>("pixelate");
            if (pixelate != null)
            {
                bool desiredPixelate = !zoomMode;
                if (pixelate.value != desiredPixelate)
                {
                    pixelate.SetValue(desiredPixelate);
                    pixelate.Apply();
                    Settings.SaveSettings();
                }
                else
                {
                    pixelate.Apply();
                }
            }

            if (!zoomMode)
            {
                _currentZoom = 1f;
                if (_hasModifiedOrtho && Camera.main != null && _baseOrthoSize.HasValue)
                {
                    Camera.main.orthographicSize = _baseOrthoSize.Value;
                    _hasModifiedOrtho = false;
                }
            }
            else if (!_initialized)
            {
                _currentZoom = ModConfig.ZoomMultiplier.Value;
            }
        }

        private static bool IsHoldingZoomOutKey()
        {
            if (!ModConfig.EnableZoomMode.Value) return false;
            KeyCode key = ModConfig.PaddleL4_ZoomOutKey.Value;
            if (key == KeyCode.None) return false;

            Input.InputHooks.SuppressInputHooks = true;
            try
            {
                return UnityEngine.Input.GetKey(key);
            }
            finally
            {
                Input.InputHooks.SuppressInputHooks = false;
            }
        }

        [HarmonyPatch(typeof(PlayerCamera), "Awake")]
        [HarmonyPostfix]
        private static void PlayerCameraAwakePostfix()
        {
            ResetState();
        }

        [HarmonyPatch(typeof(PlayerCamera), "Start")]
        [HarmonyPostfix]
        private static void PlayerCameraStartPostfix()
        {
            ApplyCameraMode();
        }

        [HarmonyPatch(typeof(PlayerCamera), "LateUpdate")]
        [HarmonyPostfix]
        private static void PlayerCameraLateUpdatePostfix()
        {
            Camera cam = Camera.main;
            if (cam == null) return;

            bool zoomMode = ModConfig.EnableZoomMode.Value;
            if (!_lastAppliedZoomMode.HasValue || _lastAppliedZoomMode.Value != zoomMode)
            {
                ApplyCameraMode();
            }

            if (!zoomMode)
            {
                if (_hasModifiedOrtho && _baseOrthoSize.HasValue)
                {
                    cam.orthographicSize = _baseOrthoSize.Value;
                    _hasModifiedOrtho = false;
                }
                return;
            }

            if (!_initialized)
            {
                _initialized = true;
                _currentZoom = ModConfig.ZoomMultiplier.Value;
                _baseOrthoSize = cam.orthographicSize;
            }
            else if (!_baseOrthoSize.HasValue)
            {
                _baseOrthoSize = cam.orthographicSize;
            }

            float targetZoom = IsHoldingZoomOutKey() ? 1.0f : ModConfig.ZoomMultiplier.Value;
            _currentZoom = Mathf.Lerp(_currentZoom, targetZoom, Time.unscaledDeltaTime * ModConfig.ZoomLerpSpeed.Value);
            if (Mathf.Abs(_currentZoom - targetZoom) < 0.0005f)
            {
                _currentZoom = targetZoom;
            }

            cam.orthographicSize = _baseOrthoSize.Value * _currentZoom;
            _hasModifiedOrtho = true;
        }
    }
}
