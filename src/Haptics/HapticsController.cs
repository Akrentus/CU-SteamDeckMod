using System;
using System.Collections.Generic;
using CUSteamDeckMod.Input;
using UnityEngine;

namespace CUSteamDeckMod.Haptics
{
    public enum HapticEnvelope
    {
        Constant,
        SharpDecay,
        FadeOut,
        HeavyThud,
        Swell
    }

    /// <summary>
    /// Unified haptic pattern manager.
    /// Mixes concurrent timed pulses and continuous state channels via Mathf.Max per motor,
    /// applies envelope shaping, scales by ModConfig.VibrationIntensity, and drives XInputSetState.
    /// </summary>
    public static class HapticsController
    {
        private sealed class TimedEffect
        {
            public string Tag;
            public float LeftStart;
            public float LeftEnd;
            public float RightStart;
            public float RightEnd;
            public float Duration;
            public float HoldDuration;
            public float DelayRemaining;
            public float Elapsed;
            public HapticEnvelope Envelope;
        }

        private sealed class ContinuousChannel
        {
            public float Left;
            public float Right;
            public bool Active;
        }

        private static readonly List<TimedEffect> _timedEffects = new List<TimedEffect>();
        private static readonly Dictionary<string, ContinuousChannel> _continuousChannels = new Dictionary<string, ContinuousChannel>();

        private static bool _applicationQuitting;

        public static void Init()
        {
            _applicationQuitting = false;
            if (ModConfig.EnableVibration != null)
            {
                ModConfig.EnableVibration.SettingChanged += OnVibrationSettingChanged;
            }
        }

        private static void OnVibrationSettingChanged(object sender, EventArgs e)
        {
            if (ModConfig.EnableVibration != null && !ModConfig.EnableVibration.Value)
            {
                StopAll(immediate: true);
            }
        }

        /// <summary>
        /// Triggers a timed haptic pulse with the given envelope and motor curves.
        /// If tag is non-empty and replaceExisting is true, any previous active effect with the same tag is replaced.
        /// </summary>
        public static void PlayPulse(
            float leftMotor,
            float rightMotor,
            float durationSeconds,
            HapticEnvelope envelope = HapticEnvelope.FadeOut,
            string tag = null,
            bool replaceExisting = false,
            float leftEndMotor = 0f,
            float rightEndMotor = 0f,
            float holdSeconds = 0f,
            float delaySeconds = 0f)
        {
            if (_applicationQuitting) return;
            if (!IsVibrationEnabled()) return;
            if (durationSeconds <= 0f) return;

            if (replaceExisting && !string.IsNullOrEmpty(tag))
            {
                for (int i = _timedEffects.Count - 1; i >= 0; i--)
                {
                    if (_timedEffects[i].Tag == tag)
                    {
                        _timedEffects.RemoveAt(i);
                    }
                }
            }

            _timedEffects.Add(new TimedEffect
            {
                Tag = tag,
                LeftStart = Mathf.Clamp01(leftMotor),
                LeftEnd = Mathf.Clamp01(leftEndMotor),
                RightStart = Mathf.Clamp01(rightMotor),
                RightEnd = Mathf.Clamp01(rightEndMotor),
                Duration = durationSeconds,
                HoldDuration = Mathf.Clamp(holdSeconds, 0f, durationSeconds),
                DelayRemaining = Mathf.Max(0f, delaySeconds),
                Elapsed = 0f,
                Envelope = envelope
            });
        }

        /// <summary>
        /// Sets or updates a named continuous haptic channel (used for sustained state-driven effects).
        /// Setting both motors to 0 immediately clears the channel.
        /// </summary>
        public static void SetContinuous(string key, float leftMotor, float rightMotor)
        {
            if (string.IsNullOrEmpty(key)) return;

            if (_applicationQuitting || !IsVibrationEnabled() || (leftMotor <= 0.0001f && rightMotor <= 0.0001f))
            {
                if (_continuousChannels.TryGetValue(key, out ContinuousChannel existing))
                {
                    existing.Left = 0f;
                    existing.Right = 0f;
                    existing.Active = false;
                }
                return;
            }

            if (!_continuousChannels.TryGetValue(key, out ContinuousChannel ch))
            {
                ch = new ContinuousChannel();
                _continuousChannels[key] = ch;
            }

            ch.Left = Mathf.Clamp01(leftMotor);
            ch.Right = Mathf.Clamp01(rightMotor);
            ch.Active = true;
        }

        public static void ClearContinuous(string key)
        {
            SetContinuous(key, 0f, 0f);
        }

        // --- Named Semantic Presets ---

        /// <summary>
        /// Crisp Tap: confident short feedback (default 25% L / 50% R, 45ms).
        /// Used for hostile kills and settings menu test feedback.
        /// </summary>
        public static void PlayCrispTap(float leftMotor = 0.25f, float rightMotor = 0.50f, float durationSeconds = 0.045f, string tag = null, float holdSeconds = 0f)
        {
            PlayPulse(leftMotor, rightMotor, durationSeconds, HapticEnvelope.SharpDecay, tag, replaceExisting: tag != null, holdSeconds: holdSeconds);
        }

        /// <summary>
        /// Micro-Tick: dry delicate click/tick (e.g. 0% L / 22% R, 18ms for heartbeat; 15% L / 30% R, 22ms for block break).
        /// </summary>
        public static void PlayMicroTick(float leftMotor, float rightMotor, float durationSeconds, string tag = null)
        {
            PlayPulse(leftMotor, rightMotor, durationSeconds, HapticEnvelope.SharpDecay, tag, replaceExisting: tag != null);
        }

        /// <summary>
        /// Sharp Buzz: high-frequency crisp impulse (90-140ms) for fatigue swings.
        /// </summary>
        public static void PlaySharpBuzz(float leftMotor, float rightMotor, float durationSeconds, string tag = null)
        {
            PlayPulse(leftMotor, rightMotor, durationSeconds, HapticEnvelope.SharpDecay, tag, replaceExisting: tag != null);
        }

        /// <summary>
        /// Heavy Thud: punchy low-frequency impact with dense high-frequency texture.
        /// </summary>
        public static void PlayHeavyThud(float leftMotor, float rightMotor, float durationSeconds, string tag = null, float holdSeconds = 0f)
        {
            PlayPulse(leftMotor, rightMotor, durationSeconds, HapticEnvelope.HeavyThud, tag, replaceExisting: tag != null, holdSeconds: holdSeconds);
        }

        /// <summary>
        /// Rolling Rumble: deep low-frequency blast with smooth fade-out.
        /// </summary>
        public static void PlayRollingRumble(float leftMotor, float rightMotor, float durationSeconds, string tag = null, float holdSeconds = 0f)
        {
            PlayPulse(leftMotor, rightMotor, durationSeconds, HapticEnvelope.FadeOut, tag, replaceExisting: tag != null, holdSeconds: holdSeconds);
        }

        /// <summary>
        /// Sharp double metallic click on the right motor (used for firearm bolt/rack action).
        /// </summary>
        public static void PlayDoubleMetallicClick()
        {
            PlayPulse(0.18f, 0.85f, 0.026f, HapticEnvelope.SharpDecay, tag: "gun_rack_1", replaceExisting: true);
            PlayPulse(0.22f, 0.92f, 0.028f, HapticEnvelope.SharpDecay, tag: "gun_rack_2", replaceExisting: true, delaySeconds: 0.065f);
        }

        /// <summary>
        /// Evaluates all active timed & continuous effects, mixes with Mathf.Max,
        /// scales by ModConfig.VibrationIntensity, and sends to XInputSetState.
        /// Samples BEFORE advancing elapsed time so short 15-20ms ticks always output at least 1 frame.
        /// </summary>
        public static void Update(float unscaledDeltaTime)
        {
            if (_applicationQuitting || !IsVibrationEnabled())
            {
                _timedEffects.Clear();
                ClearAllContinuous();
                GamepadInput.SetVibrationRaw(0, 0);
                return;
            }

            float left = 0f;
            float right = 0f;

            // Mix continuous state channels
            foreach (KeyValuePair<string, ContinuousChannel> kv in _continuousChannels)
            {
                ContinuousChannel ch = kv.Value;
                if (!ch.Active) continue;
                left = Mathf.Max(left, ch.Left);
                right = Mathf.Max(right, ch.Right);
            }

            // Mix timed effects (evaluate first, then advance time)
            for (int i = _timedEffects.Count - 1; i >= 0; i--)
            {
                TimedEffect fx = _timedEffects[i];
                if (fx.DelayRemaining > 0f)
                {
                    fx.DelayRemaining -= Mathf.Max(0f, unscaledDeltaTime);
                    continue;
                }

                float fxLeft;
                float fxRight;
                if (fx.HoldDuration > 0f && fx.Elapsed < fx.HoldDuration)
                {
                    fxLeft = fx.LeftStart;
                    fxRight = fx.RightStart;
                }
                else
                {
                    float decayWindow = Mathf.Max(0.0001f, fx.Duration - fx.HoldDuration);
                    float t = Mathf.Clamp01((fx.Elapsed - fx.HoldDuration) / decayWindow);
                    EvaluateEnvelope(fx, t, out fxLeft, out fxRight);
                }

                left = Mathf.Max(left, fxLeft);
                right = Mathf.Max(right, fxRight);

                fx.Elapsed += Mathf.Max(0f, unscaledDeltaTime);
                if (fx.Elapsed >= fx.Duration)
                {
                    _timedEffects.RemoveAt(i);
                }
            }

            float master = ModConfig.VibrationIntensity != null
                ? Mathf.Clamp01(ModConfig.VibrationIntensity.Value)
                : 1.0f;

            GamepadInput.SetVibration(left * master, right * master);
        }

        public static void StopAll(bool immediate = true, bool markQuitting = false)
        {
            if (markQuitting)
            {
                _applicationQuitting = true;
            }

            _timedEffects.Clear();
            ClearAllContinuous();

            if (immediate)
            {
                GamepadInput.SetVibrationRaw(0, 0, force: true);
            }
        }

        private static bool IsVibrationEnabled()
        {
            if (ModConfig.EnableVibration != null && !ModConfig.EnableVibration.Value)
            {
                return false;
            }
            if (ModConfig.VibrationIntensity != null && ModConfig.VibrationIntensity.Value <= 0.001f)
            {
                return false;
            }
            return true;
        }

        private static void ClearAllContinuous()
        {
            foreach (KeyValuePair<string, ContinuousChannel> kv in _continuousChannels)
            {
                kv.Value.Left = 0f;
                kv.Value.Right = 0f;
                kv.Value.Active = false;
            }
        }

        private static void EvaluateEnvelope(TimedEffect fx, float t, out float left, out float right)
        {
            switch (fx.Envelope)
            {
                case HapticEnvelope.Constant:
                    left = fx.LeftStart;
                    right = fx.RightStart;
                    break;

                case HapticEnvelope.SharpDecay:
                {
                    // Full strength for the first 35% of the impulse, then crisp decay to 0
                    float gain = t < 0.35f ? 1f : Mathf.Clamp01(1f - (t - 0.35f) / 0.65f);
                    left = fx.LeftStart * gain;
                    right = fx.RightStart * gain;
                    break;
                }

                case HapticEnvelope.HeavyThud:
                {
                    // Instant heavy punch on initial 20%, followed by dense quadratic tail
                    float gain = t < 0.20f ? 1f : Mathf.Pow(Mathf.Clamp01(1f - (t - 0.20f) / 0.80f), 1.4f);
                    left = fx.LeftStart * gain;
                    right = fx.RightStart * gain;
                    break;
                }

                case HapticEnvelope.FadeOut:
                {
                    // Smooth quadratic decay from peak to 0 (ideal for explosion rolling rumble)
                    float gain = Mathf.Pow(1f - t, 1.35f);
                    left = fx.LeftStart * gain;
                    right = fx.RightStart * gain;
                    break;
                }

                case HapticEnvelope.Swell:
                {
                    float smooth = Mathf.SmoothStep(0f, 1f, t);
                    left = Mathf.Lerp(fx.LeftStart, fx.LeftEnd, smooth);
                    right = Mathf.Lerp(fx.RightStart, fx.RightEnd, smooth);
                    break;
                }

                default:
                    left = fx.LeftStart * (1f - t);
                    right = fx.RightStart * (1f - t);
                    break;
            }
        }
    }
}
