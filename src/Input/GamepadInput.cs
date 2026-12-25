using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace CUSteamDeckMod.Input
{
    public enum GamepadButton
    {
        A,
        B,
        X,
        Y,
        LB,
        RB,
        LT,
        RT,
        L3,
        R3,
        View,
        Menu,
        DPadUp,
        DPadDown,
        DPadLeft,
        DPadRight,
        Count
    }

    /// <summary>
    /// Polls Steam Deck / Xbox controller state via XInput (Windows/Proton) with Unity joystick fallback.
    /// Provides clean edge detection, radial deadzones, and D-Pad repeat helpers.
    /// </summary>
    public static class GamepadInput
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct XInputGamepad
        {
            public ushort wButtons;
            public byte bLeftTrigger;
            public byte bRightTrigger;
            public short sThumbLX;
            public short sThumbLY;
            public short sThumbRX;
            public short sThumbRY;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct XInputState
        {
            public uint dwPacketNumber;
            public XInputGamepad Gamepad;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct XInputVibration
        {
            public ushort wLeftMotorSpeed;
            public ushort wRightMotorSpeed;
        }

        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
        private static extern uint XInputGetState14(int dwUserIndex, out XInputState pState);

        [DllImport("xinput1_3.dll", EntryPoint = "XInputGetState")]
        private static extern uint XInputGetState13(int dwUserIndex, out XInputState pState);

        [DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")]
        private static extern uint XInputGetState910(int dwUserIndex, out XInputState pState);

        [DllImport("xinput1_4.dll", EntryPoint = "XInputSetState")]
        private static extern uint XInputSetState14(int dwUserIndex, ref XInputVibration pVibration);

        [DllImport("xinput1_3.dll", EntryPoint = "XInputSetState")]
        private static extern uint XInputSetState13(int dwUserIndex, ref XInputVibration pVibration);

        [DllImport("xinput9_1_0.dll", EntryPoint = "XInputSetState")]
        private static extern uint XInputSetState910(int dwUserIndex, ref XInputVibration pVibration);

        private const ushort XINPUT_GAMEPAD_DPAD_UP = 0x0001;
        private const ushort XINPUT_GAMEPAD_DPAD_DOWN = 0x0002;
        private const ushort XINPUT_GAMEPAD_DPAD_LEFT = 0x0004;
        private const ushort XINPUT_GAMEPAD_DPAD_RIGHT = 0x0008;
        private const ushort XINPUT_GAMEPAD_START = 0x0010;
        private const ushort XINPUT_GAMEPAD_BACK = 0x0020;
        private const ushort XINPUT_GAMEPAD_LEFT_THUMB = 0x0040;
        private const ushort XINPUT_GAMEPAD_RIGHT_THUMB = 0x0080;
        private const ushort XINPUT_GAMEPAD_LEFT_SHOULDER = 0x0100;
        private const ushort XINPUT_GAMEPAD_RIGHT_SHOULDER = 0x0200;
        private const ushort XINPUT_GAMEPAD_A = 0x1000;
        private const ushort XINPUT_GAMEPAD_B = 0x2000;
        private const ushort XINPUT_GAMEPAD_X = 0x4000;
        private const ushort XINPUT_GAMEPAD_Y = 0x8000;

        private const float StickDeadzone = 0.22f;
        private const float TriggerPressThreshold = 0.35f;
        private const float TriggerReleaseThreshold = 0.20f;
        private const float RepeatInitialDelay = 0.34f;
        private const float RepeatInterval = 0.10f;

        private static int _xinputBackend = -1; // -1=untested, 14, 13, 910, 0=unavailable
        private static int _activeUserIndex;
        private static ushort _lastSentLeft;
        private static ushort _lastSentRight;
        private static bool _hasSentVibration;
        private static readonly bool[] _current = new bool[(int)GamepadButton.Count];
        private static readonly bool[] _previous = new bool[(int)GamepadButton.Count];
        private static readonly float[] _repeatTimers = new float[4]; // Up, Down, Left, Right

        public static bool IsConnected { get; private set; }
        public static Vector2 LeftStick { get; private set; }
        public static Vector2 RightStick { get; private set; }
        public static float LeftTrigger { get; private set; }
        public static float RightTrigger { get; private set; }
        public static bool AnyGamepadActivityThisFrame { get; private set; }

        public static void Update()
        {
            for (int i = 0; i < (int)GamepadButton.Count; i++)
            {
                _previous[i] = _current[i];
                _current[i] = false;
            }

            LeftStick = Vector2.zero;
            RightStick = Vector2.zero;
            LeftTrigger = 0f;
            RightTrigger = 0f;
            AnyGamepadActivityThisFrame = false;

            if (TryPollXInput(out XInputState state))
            {
                IsConnected = true;
                ApplyXInputState(state);
            }
            else
            {
                IsConnected = PollUnityFallback();
            }

            UpdateRepeatTimers();
        }

        private static bool TryPollXInput(out XInputState bestState)
        {
            bestState = default;
            if (_xinputBackend == 0)
            {
                return false;
            }

            for (int user = 0; user < 4; user++)
            {
                if (CallXInput(user, out XInputState state))
                {
                    _activeUserIndex = user;
                    bestState = state;
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Sets left (low-frequency) and right (high-frequency) rumble motor speeds in normalized [0, 1] range.
        /// </summary>
        public static bool SetVibration(float leftMotor, float rightMotor, bool force = false)
        {
            ushort left = (ushort)Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp01(leftMotor) * 65535f), 0, 65535);
            ushort right = (ushort)Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp01(rightMotor) * 65535f), 0, 65535);
            return SetVibrationRaw(left, right, force);
        }

        /// <summary>
        /// Sets left (low-frequency) and right (high-frequency) rumble motor speeds in raw XInput [0..65535] range.
        /// </summary>
        public static bool SetVibrationRaw(ushort leftMotor, ushort rightMotor, bool force = false)
        {
            if (_xinputBackend == -1)
            {
                TryPollXInput(out _);
            }

            if (_xinputBackend == 0)
            {
                return false;
            }

            if (!force && _hasSentVibration && leftMotor == 0 && rightMotor == 0 && _lastSentLeft == 0 && _lastSentRight == 0)
            {
                return true;
            }

            XInputVibration vibration = new XInputVibration
            {
                wLeftMotorSpeed = leftMotor,
                wRightMotorSpeed = rightMotor
            };

            try
            {
                uint res = _xinputBackend switch
                {
                    14 => XInputSetState14(_activeUserIndex, ref vibration),
                    13 => XInputSetState13(_activeUserIndex, ref vibration),
                    910 => XInputSetState910(_activeUserIndex, ref vibration),
                    _ => 1u
                };

                _lastSentLeft = leftMotor;
                _lastSentRight = rightMotor;
                _hasSentVibration = true;
                return res == 0;
            }
            catch (DllNotFoundException)
            {
                _xinputBackend = 0;
                return false;
            }
            catch (EntryPointNotFoundException)
            {
                return false;
            }
            catch
            {
                return false;
            }
        }

        private static bool CallXInput(int userIndex, out XInputState state)
        {
            state = default;
            if (_xinputBackend == -1)
            {
                try
                {
                    uint res = XInputGetState14(userIndex, out state);
                    _xinputBackend = 14;
                    return res == 0;
                }
                catch (DllNotFoundException) { }
                catch (EntryPointNotFoundException) { }

                try
                {
                    uint res = XInputGetState13(userIndex, out state);
                    _xinputBackend = 13;
                    return res == 0;
                }
                catch (DllNotFoundException) { }
                catch (EntryPointNotFoundException) { }

                try
                {
                    uint res = XInputGetState910(userIndex, out state);
                    _xinputBackend = 910;
                    return res == 0;
                }
                catch (DllNotFoundException) { }
                catch (EntryPointNotFoundException) { }

                _xinputBackend = 0;
                return false;
            }

            try
            {
                uint res = _xinputBackend switch
                {
                    14 => XInputGetState14(userIndex, out state),
                    13 => XInputGetState13(userIndex, out state),
                    910 => XInputGetState910(userIndex, out state),
                    _ => 1u
                };
                return res == 0;
            }
            catch
            {
                _xinputBackend = 0;
                return false;
            }
        }

        private static void ApplyXInputState(XInputState state)
        {
            XInputGamepad gp = state.Gamepad;

            LeftStick = ApplyRadialDeadzone(gp.sThumbLX / 32767f, gp.sThumbLY / 32767f, StickDeadzone);
            RightStick = ApplyRadialDeadzone(gp.sThumbRX / 32767f, gp.sThumbRY / 32767f, StickDeadzone);
            LeftTrigger = gp.bLeftTrigger / 255f;
            RightTrigger = gp.bRightTrigger / 255f;

            ushort b = gp.wButtons;
            _current[(int)GamepadButton.A] = (b & XINPUT_GAMEPAD_A) != 0;
            _current[(int)GamepadButton.B] = (b & XINPUT_GAMEPAD_B) != 0;
            _current[(int)GamepadButton.X] = (b & XINPUT_GAMEPAD_X) != 0;
            _current[(int)GamepadButton.Y] = (b & XINPUT_GAMEPAD_Y) != 0;
            _current[(int)GamepadButton.LB] = (b & XINPUT_GAMEPAD_LEFT_SHOULDER) != 0;
            _current[(int)GamepadButton.RB] = (b & XINPUT_GAMEPAD_RIGHT_SHOULDER) != 0;
            _current[(int)GamepadButton.L3] = (b & XINPUT_GAMEPAD_LEFT_THUMB) != 0;
            _current[(int)GamepadButton.R3] = (b & XINPUT_GAMEPAD_RIGHT_THUMB) != 0;
            _current[(int)GamepadButton.View] = (b & XINPUT_GAMEPAD_BACK) != 0;
            _current[(int)GamepadButton.Menu] = (b & XINPUT_GAMEPAD_START) != 0;
            _current[(int)GamepadButton.DPadUp] = (b & XINPUT_GAMEPAD_DPAD_UP) != 0;
            _current[(int)GamepadButton.DPadDown] = (b & XINPUT_GAMEPAD_DPAD_DOWN) != 0;
            _current[(int)GamepadButton.DPadLeft] = (b & XINPUT_GAMEPAD_DPAD_LEFT) != 0;
            _current[(int)GamepadButton.DPadRight] = (b & XINPUT_GAMEPAD_DPAD_RIGHT) != 0;

            _current[(int)GamepadButton.LT] = _previous[(int)GamepadButton.LT]
                ? LeftTrigger > TriggerReleaseThreshold
                : LeftTrigger > TriggerPressThreshold;

            _current[(int)GamepadButton.RT] = _previous[(int)GamepadButton.RT]
                ? RightTrigger > TriggerReleaseThreshold
                : RightTrigger > TriggerPressThreshold;

            if (LeftStick.sqrMagnitude > 0.01f || RightStick.sqrMagnitude > 0.01f)
            {
                AnyGamepadActivityThisFrame = true;
            }
            for (int i = 0; i < (int)GamepadButton.Count; i++)
            {
                if (_current[i])
                {
                    AnyGamepadActivityThisFrame = true;
                    break;
                }
            }
        }

        private static bool PollUnityFallback()
        {
            string[] names = UnityEngine.Input.GetJoystickNames();
            bool hasJoy = names != null && names.Length > 0;
            if (!hasJoy)
            {
                return false;
            }

            InputHooks.SuppressInputHooks = true;
            try
            {
                _current[(int)GamepadButton.A] = UnityEngine.Input.GetKey(KeyCode.JoystickButton0);
                _current[(int)GamepadButton.B] = UnityEngine.Input.GetKey(KeyCode.JoystickButton1);
                _current[(int)GamepadButton.X] = UnityEngine.Input.GetKey(KeyCode.JoystickButton2);
                _current[(int)GamepadButton.Y] = UnityEngine.Input.GetKey(KeyCode.JoystickButton3);
                _current[(int)GamepadButton.LB] = UnityEngine.Input.GetKey(KeyCode.JoystickButton4);
                _current[(int)GamepadButton.RB] = UnityEngine.Input.GetKey(KeyCode.JoystickButton5);
                _current[(int)GamepadButton.View] = UnityEngine.Input.GetKey(KeyCode.JoystickButton6);
                _current[(int)GamepadButton.Menu] = UnityEngine.Input.GetKey(KeyCode.JoystickButton7);
                _current[(int)GamepadButton.L3] = UnityEngine.Input.GetKey(KeyCode.JoystickButton8);
                _current[(int)GamepadButton.R3] = UnityEngine.Input.GetKey(KeyCode.JoystickButton9);

                float hx = UnityEngine.Input.GetAxisRaw("Horizontal");
                float vy = UnityEngine.Input.GetAxisRaw("Vertical");
                LeftStick = ApplyRadialDeadzone(hx, vy, StickDeadzone);
            }
            finally
            {
                InputHooks.SuppressInputHooks = false;
            }

            return true;
        }

        private static Vector2 ApplyRadialDeadzone(float x, float y, float deadzone)
        {
            Vector2 v = new Vector2(Mathf.Clamp(x, -1f, 1f), Mathf.Clamp(y, -1f, 1f));
            float mag = v.magnitude;
            if (mag < deadzone)
            {
                return Vector2.zero;
            }
            float normalized = Mathf.Clamp01((mag - deadzone) / (1f - deadzone));
            return (v / mag) * normalized;
        }

        private static void UpdateRepeatTimers()
        {
            UpdateSingleRepeat(0, GamepadButton.DPadUp);
            UpdateSingleRepeat(1, GamepadButton.DPadDown);
            UpdateSingleRepeat(2, GamepadButton.DPadLeft);
            UpdateSingleRepeat(3, GamepadButton.DPadRight);
        }

        private static void UpdateSingleRepeat(int idx, GamepadButton btn)
        {
            if (GetButtonDown(btn))
            {
                _repeatTimers[idx] = RepeatInitialDelay;
            }
            else if (GetButton(btn))
            {
                _repeatTimers[idx] -= Time.unscaledDeltaTime;
                if (_repeatTimers[idx] <= 0f)
                {
                    _repeatTimers[idx] += RepeatInterval;
                    _repeatFired[idx] = true;
                    return;
                }
            }
            else
            {
                _repeatTimers[idx] = 0f;
            }
            _repeatFired[idx] = false;
        }

        private static readonly bool[] _repeatFired = new bool[4];

        public static bool GetButton(GamepadButton btn) => _current[(int)btn];
        public static bool GetButtonDown(GamepadButton btn) => _current[(int)btn] && !_previous[(int)btn];
        public static bool GetButtonUp(GamepadButton btn) => !_current[(int)btn] && _previous[(int)btn];

        public static bool GetDPadStep(GamepadButton dpadBtn)
        {
            if (GetButtonDown(dpadBtn)) return true;
            return dpadBtn switch
            {
                GamepadButton.DPadUp => _repeatFired[0],
                GamepadButton.DPadDown => _repeatFired[1],
                GamepadButton.DPadLeft => _repeatFired[2],
                GamepadButton.DPadRight => _repeatFired[3],
                _ => false
            };
        }
    }
}
