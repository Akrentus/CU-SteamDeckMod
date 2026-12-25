using CUSteamDeckMod.Haptics;
using CUSteamDeckMod.Input;
using UnityEngine;
using UnityEngine.UI;

namespace CUSteamDeckMod.UI
{
    /// <summary>
    /// Steam Deck gamepad navigation for LiquidTransfer:
    /// - Auto-highlights the center confirm checkmark button for immediate A confirmation (Finish).
    /// - D-Pad Left / Right adjusts transfer volume in 5 ml steps with smooth hold acceleration.
    /// - B cancels and closes LiquidTransfer cleanly without confirming.
    /// </summary>
    public static class LiquidTransferNavController
    {
        private const float BaseStepMl = 5f;
        private const float InitialRepeatDelay = 0.30f;
        private const float FastRepeatMinInterval = 0.040f;
        private const float RepeatHapticCooldown = 0.085f;

        private static LiquidTransfer _trackedInstance;
        private static Button _cachedConfirmButton;
        private static bool _ignoreAWhileHeld;

        private static int _heldDir;
        private static float _holdElapsed;
        private static float _repeatTimer;
        private static float _lastHapticTime;

        public static bool IsActive => LiquidTransfer.instance != null;

        public static void Reset()
        {
            _trackedInstance = null;
            _cachedConfirmButton = null;
            _ignoreAWhileHeld = false;
            ClearRepeatState();
        }

        private static void ClearRepeatState()
        {
            _heldDir = 0;
            _holdElapsed = 0f;
            _repeatTimer = 0f;
        }

        public static bool TryConsumeCancelB()
        {
            LiquidTransfer lt = LiquidTransfer.instance;
            if (lt == null) return false;

            PlayerCamera.main?.PlayUISound(PlayerCamera.UISoundType.Close);
            Object.Destroy(lt.gameObject);
            Reset();
            return true;
        }

        public static void Update()
        {
            LiquidTransfer lt = LiquidTransfer.instance;
            if (lt == null)
            {
                if (_trackedInstance != null) Reset();
                return;
            }

            if (lt != _trackedInstance)
            {
                _trackedInstance = lt;
                _cachedConfirmButton = FindConfirmButton(lt);
                // Prevent the A press that triggered liquid transfer from confirming it on frame 0
                _ignoreAWhileHeld = GamepadInput.GetButton(GamepadButton.A);
                ClearRepeatState();
            }

            if (_ignoreAWhileHeld)
            {
                if (!GamepadInput.GetButton(GamepadButton.A))
                {
                    _ignoreAWhileHeld = false;
                }
            }

            UpdateVolumeDPad(lt);

            if (!_ignoreAWhileHeld && GamepadInput.GetButtonDown(GamepadButton.A))
            {
                ConfirmTransfer(lt);
            }
        }

        private static void UpdateVolumeDPad(LiquidTransfer lt)
        {
            bool leftDown = GamepadInput.GetButtonDown(GamepadButton.DPadLeft);
            bool rightDown = GamepadInput.GetButtonDown(GamepadButton.DPadRight);
            bool leftHeld = GamepadInput.GetButton(GamepadButton.DPadLeft);
            bool rightHeld = GamepadInput.GetButton(GamepadButton.DPadRight);

            if (leftHeld && rightHeld)
            {
                ClearRepeatState();
                return;
            }

            if (leftDown)
            {
                _heldDir = -1;
                _holdElapsed = 0f;
                _repeatTimer = InitialRepeatDelay;
                StepVolume(lt, -BaseStepMl, isRepeat: false);
                return;
            }

            if (rightDown)
            {
                _heldDir = +1;
                _holdElapsed = 0f;
                _repeatTimer = InitialRepeatDelay;
                StepVolume(lt, +BaseStepMl, isRepeat: false);
                return;
            }

            if (_heldDir == -1 && !leftHeld)
            {
                ClearRepeatState();
                return;
            }
            if (_heldDir == +1 && !rightHeld)
            {
                ClearRepeatState();
                return;
            }
            if (_heldDir == 0) return;

            float dt = Time.unscaledDeltaTime;
            _holdElapsed += dt;
            _repeatTimer -= dt;

            if (_repeatTimer <= 0f)
            {
                float accelTime = Mathf.Max(0f, _holdElapsed - InitialRepeatDelay);
                float t = Mathf.Clamp01(accelTime / 2.0f);

                float stepMl = BaseStepMl;
                if (accelTime >= 1.8f) stepMl = 20f;
                else if (accelTime >= 0.9f) stepMl = 10f;

                float interval = Mathf.Lerp(0.095f, FastRepeatMinInterval, t);
                _repeatTimer = interval;

                StepVolume(lt, _heldDir * stepMl, isRepeat: true);
            }
        }

        private static void StepVolume(LiquidTransfer lt, float deltaMl, bool isRepeat)
        {
            if (lt.transferFrom == null || lt.transferTo == null) return;

            float maxMl = Mathf.Max(0f, Mathf.Min(lt.transferFrom.CurrentTotal, lt.transferTo.SpaceLeft));
            if (maxMl <= 0.0001f)
            {
                lt.amount = 0f;
                lt.ml = 0f;
                SyncVisuals(lt);
                return;
            }

            float currentMl = maxMl * Mathf.Clamp01(lt.amount);
            float nextMl = Mathf.Clamp(currentMl + deltaMl, 0f, maxMl);
            if (Mathf.Abs(nextMl - currentMl) <= 0.001f)
            {
                return;
            }

            lt.amount = Mathf.Clamp01(nextMl / maxMl);
            lt.ml = maxMl * lt.amount;
            SyncVisuals(lt);

            float now = Time.unscaledTime;
            if (!isRepeat)
            {
                _lastHapticTime = now;
                HapticsController.PlayMicroTick(0.05f, 0.16f, 0.015f, tag: "liquid_step");
            }
            else if (now - _lastHapticTime >= RepeatHapticCooldown)
            {
                _lastHapticTime = now;
                HapticsController.PlayMicroTick(0.03f, 0.11f, 0.012f, tag: "liquid_step");
            }
        }

        private static void SyncVisuals(LiquidTransfer lt)
        {
            if (lt.amountBar != null)
            {
                lt.amountBar.fillAmount = lt.amount;
                if (lt.transferFrom != null)
                {
                    lt.amountBar.color = lt.transferFrom.AverageColor();
                }
            }
            if (lt.amountTick != null)
            {
                lt.amountTick.transform.eulerAngles = new Vector3(0f, 0f, Mathf.Lerp(180f, 0f, lt.amount));
            }
            if (lt.amountText != null)
            {
                lt.amountText.text = ">" + Mathf.RoundToInt(lt.ml) + "mL";
            }
        }

        private static void ConfirmTransfer(LiquidTransfer lt)
        {
            if (lt.transferFrom != null && lt.transferTo != null)
            {
                float maxMl = Mathf.Max(0f, Mathf.Min(lt.transferFrom.CurrentTotal, lt.transferTo.SpaceLeft));
                lt.ml = maxMl * Mathf.Clamp01(lt.amount);
            }

            if (_cachedConfirmButton == null)
            {
                _cachedConfirmButton = FindConfirmButton(lt);
            }

            if (_cachedConfirmButton != null)
            {
                _cachedConfirmButton.onClick.Invoke();
            }
            else
            {
                lt.Finish();
            }

            Reset();
        }

        private static Button FindConfirmButton(LiquidTransfer lt)
        {
            Button[] buttons = lt.GetComponentsInChildren<Button>(true);
            for (int i = 0; i < buttons.Length; i++)
            {
                Button b = buttons[i];
                if (b == null) continue;
                int evtCount = b.onClick.GetPersistentEventCount();
                for (int e = 0; e < evtCount; e++)
                {
                    if (b.onClick.GetPersistentMethodName(e) == "Finish")
                    {
                        return b;
                    }
                }
            }
            return buttons.Length > 0 ? buttons[0] : null;
        }

        public static void OnGUI()
        {
            LiquidTransfer lt = LiquidTransfer.instance;
            if (lt == null) return;

            if (_cachedConfirmButton == null)
            {
                _cachedConfirmButton = FindConfirmButton(lt);
            }

            if (_cachedConfirmButton != null && _cachedConfirmButton.gameObject.activeInHierarchy)
            {
                RectTransform rt = _cachedConfirmButton.GetComponent<RectTransform>();
                if (rt != null)
                {
                    Rect r = UIOverlayHelper.GetGuiRect(rt, 4f);
                    UIOverlayHelper.DrawOutline(r, Color.white, 3f);

                    Vector2 badgeScreenPos = new Vector2(r.center.x, Screen.height - r.yMax - 16f);
                    UIOverlayHelper.DrawBadge(
                        badgeScreenPos,
                        "[A]",
                        new Color(0.08f, 0.10f, 0.13f, 0.92f),
                        Color.white
                    );
                }
            }
        }
    }
}
