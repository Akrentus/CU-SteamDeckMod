using BepInEx.Configuration;
using UnityEngine;

namespace CUSteamDeckMod
{
    /// <summary>
    /// BepInEx configuration entries for camera mode, aiming, cursor sensitivity, and Steam Deck back paddles.
    /// </summary>
    public static class ModConfig
    {
        private static ConfigFile _configFile;

        public static ConfigEntry<bool> EnableZoomMode { get; private set; }
        public static ConfigEntry<float> ZoomMultiplier { get; private set; }
        public static ConfigEntry<float> ZoomLerpSpeed { get; private set; }
        public static ConfigEntry<float> AimRingRadiusWorld { get; private set; }
        public static ConfigEntry<float> RingAimSensitivity { get; private set; }
        public static ConfigEntry<float> FreeMouseSensitivity { get; private set; }
        public static ConfigEntry<float> MedicalDragSensitivity { get; private set; }

        public static ConfigEntry<KeyCode> PaddleL4_ZoomOutKey { get; private set; }
        public static ConfigEntry<KeyCode> PaddleL5_BarkKey { get; private set; }
        public static ConfigEntry<KeyCode> PaddleR4_DropItemKey { get; private set; }
        public static ConfigEntry<KeyCode> PaddleR5_RagdollKey { get; private set; }

        public static ConfigEntry<bool> EnableVibration { get; private set; }
        public static ConfigEntry<float> VibrationIntensity { get; private set; }

        public static void Init(ConfigFile config)
        {
            _configFile = config;

            EnableZoomMode = config.Bind(
                "Camera",
                "EnableZoomMode",
                true,
                "Mutually exclusive camera mode: false = Original (Pixelated), true = Zoom (No Pixelation)."
            );

            ZoomMultiplier = config.Bind(
                "Camera",
                "ZoomMultiplier",
                0.8f,
                new ConfigDescription(
                    "Default camera zoom multiplier when EnableZoomMode is true (0.8 = 20% zoomed in).",
                    new AcceptableValueRange<float>(0.3f, 1.5f)
                )
            );

            ZoomLerpSpeed = config.Bind(
                "Camera",
                "ZoomLerpSpeed",
                12.0f,
                new ConfigDescription(
                    "Smoothing speed when transitioning between zoomed and unzoomed camera.",
                    new AcceptableValueRange<float>(1.0f, 30.0f)
                )
            );

            AimRingRadiusWorld = config.Bind(
                "Aim & Cursor",
                "AimRingRadiusWorld",
                10.0f,
                new ConfigDescription(
                    "Radius of the invisible aim ring around the character in world units (matches world interaction distance).",
                    new AcceptableValueRange<float>(1.0f, 15.0f)
                )
            );

            RingAimSensitivity = config.Bind(
                "Aim & Cursor",
                "RingAimSensitivity",
                1.5f,
                new ConfigDescription(
                    "Movement speed multiplier of the virtual reticle inside the aim ring.",
                    new AcceptableValueRange<float>(0.3f, 5.0f)
                )
            );

            FreeMouseSensitivity = config.Bind(
                "Aim & Cursor",
                "FreeMouseSensitivity",
                900.0f,
                new ConfigDescription(
                    "Free cursor speed in pixels/sec (after R3 toggle and inside menus).",
                    new AcceptableValueRange<float>(100.0f, 3000.0f)
                )
            );

            MedicalDragSensitivity = config.Bind(
                "Aim & Cursor",
                "MedicalDragSensitivity",
                220.0f,
                new ConfigDescription(
                    "Left stick speed in pixels/sec when dragging medical items onto limbs in the health menu.",
                    new AcceptableValueRange<float>(50.0f, 1000.0f)
                )
            );

            PaddleL4_ZoomOutKey = config.Bind(
                "Steam Deck Paddles",
                "PaddleL4_ZoomOutKey",
                KeyCode.V,
                "Keyboard key mapped to Steam Deck L4 paddle (hold to zoom out to 100%)."
            );

            PaddleL5_BarkKey = config.Bind(
                "Steam Deck Paddles",
                "PaddleL5_BarkKey",
                KeyCode.B,
                "Keyboard key mapped to Steam Deck L5 paddle (bark)."
            );

            PaddleR4_DropItemKey = config.Bind(
                "Steam Deck Paddles",
                "PaddleR4_DropItemKey",
                KeyCode.T,
                "Keyboard key mapped to Steam Deck R4 paddle (drop/throw held item)."
            );

            PaddleR5_RagdollKey = config.Bind(
                "Steam Deck Paddles",
                "PaddleR5_RagdollKey",
                KeyCode.X,
                "Keyboard key mapped to Steam Deck R5 paddle (ragdoll)."
            );

            EnableVibration = config.Bind(
                "Vibration",
                "EnableVibration",
                true,
                "Enable or disable controller XInput vibration feedback."
            );

            VibrationIntensity = config.Bind(
                "Vibration",
                "VibrationIntensity",
                1.0f,
                new ConfigDescription(
                    "Master vibration intensity multiplier (0.0 to 1.0).",
                    new AcceptableValueRange<float>(0.0f, 1.0f)
                )
            );
        }

        public static void ResetToDefaults()
        {
            EnableZoomMode.Value = true;
            ZoomMultiplier.Value = 0.8f;
            ZoomLerpSpeed.Value = 12.0f;
            AimRingRadiusWorld.Value = 10.0f;
            RingAimSensitivity.Value = 1.5f;
            FreeMouseSensitivity.Value = 900.0f;
            MedicalDragSensitivity.Value = 220.0f;

            PaddleL4_ZoomOutKey.Value = KeyCode.V;
            PaddleL5_BarkKey.Value = KeyCode.B;
            PaddleR4_DropItemKey.Value = KeyCode.T;
            PaddleR5_RagdollKey.Value = KeyCode.X;

            EnableVibration.Value = true;
            VibrationIntensity.Value = 1.0f;

            _configFile?.Save();
        }
    }
}
