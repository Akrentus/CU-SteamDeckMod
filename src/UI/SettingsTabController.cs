using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using CUSteamDeckMod.CameraControl;
using CUSteamDeckMod.Haptics;
using CUSteamDeckMod.Input;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CUSteamDeckMod.UI
{
    /// <summary>
    /// Injects a native-styled "Steam Deck" tab into the game's SettingsMenu
    /// and provides full D-Pad navigation, slider adjustment, tab switching (LB/RB), and reset support.
    /// </summary>
    public static class SettingsTabController
    {
        private static readonly FieldInfo _spawnedSettingsField =
            AccessTools.Field(typeof(SettingsMenu), "spawnedSettings");

        private static readonly KeyCode[] PaddleKeyChoices =
        {
            KeyCode.V,
            KeyCode.B,
            KeyCode.T,
            KeyCode.X,
            KeyCode.Z,
            KeyCode.C,
            KeyCode.E,
            KeyCode.F,
            KeyCode.G,
            KeyCode.H,
            KeyCode.Q,
            KeyCode.R,
            KeyCode.LeftAlt,
            KeyCode.F1,
            KeyCode.F2,
            KeyCode.F3,
            KeyCode.F4,
            KeyCode.None
        };

        private static Button _steamDeckTabButton;
        private static bool _steamDeckTabActive;
        private static int _activeTabIndex;
        private static int _selectedRowIndex;
        private static float _lastVibrationTestTime;

        private static readonly List<Action<int>> _rowLeftRightHandlers = new List<Action<int>>();
        private static readonly List<Action> _rowRefreshActions = new List<Action>();

        public static void Reset()
        {
            _steamDeckTabButton = null;
            _steamDeckTabActive = false;
            _activeTabIndex = 0;
            _selectedRowIndex = 0;
            _rowLeftRightHandlers.Clear();
            _rowRefreshActions.Clear();
        }

        [HarmonyPatch(typeof(SettingsMenu), "Start")]
        [HarmonyPostfix]
        private static void SettingsMenuStartPostfix(SettingsMenu __instance)
        {
            InjectSteamDeckTab(__instance);
        }

        [HarmonyPatch(typeof(SettingsMenu), "SelectTab", new[] { typeof(Setting.SettingCategory) })]
        [HarmonyPostfix]
        private static void SettingsMenuSelectTabPostfix(SettingsMenu __instance, Setting.SettingCategory category)
        {
            _steamDeckTabActive = false;
            _activeTabIndex = (int)category;
            _selectedRowIndex = 0;
            _rowLeftRightHandlers.Clear();
            _rowRefreshActions.Clear();

            if (_steamDeckTabButton != null)
            {
                Image img = _steamDeckTabButton.GetComponent<Image>();
                if (img != null) img.sprite = __instance.buttonClosed;
            }
        }

        [HarmonyPatch(typeof(SettingsMenu), "Close")]
        [HarmonyPrefix]
        private static void SettingsMenuClosePrefix()
        {
            Reset();
        }

        private static void InjectSteamDeckTab(SettingsMenu menu)
        {
            if (menu == null || menu.buttons == null || menu.buttons.Count == 0) return;
            if (_steamDeckTabButton != null) return;

            Button template = menu.buttons[menu.buttons.Count - 1];
            GameObject tabObj = UnityEngine.Object.Instantiate(template.gameObject, template.transform.parent);
            tabObj.name = "SteamDeckTabButton";

            // Remove UILocalizer so Start() does not overwrite "Steam Deck" with "Language"
            UILocalizer[] localizers = tabObj.GetComponentsInChildren<UILocalizer>(true);
            for (int i = 0; i < localizers.Length; i++)
            {
                UnityEngine.Object.DestroyImmediate(localizers[i]);
            }

            // Position cleanly next to the last vanilla tab if parent has no LayoutGroup
            if (template.transform.parent.GetComponent<LayoutGroup>() == null)
            {
                RectTransform lastRt = template.GetComponent<RectTransform>();
                RectTransform newRt = tabObj.GetComponent<RectTransform>();
                Vector2 step = Vector2.right * (lastRt.sizeDelta.x + 8f);
                if (menu.buttons.Count >= 2)
                {
                    RectTransform prevRt = menu.buttons[menu.buttons.Count - 2].GetComponent<RectTransform>();
                    Vector2 delta = lastRt.anchoredPosition - prevRt.anchoredPosition;
                    if (delta.sqrMagnitude > 1f)
                    {
                        step = delta;
                    }
                }
                newRt.anchoredPosition = lastRt.anchoredPosition + step;
            }

            TextMeshProUGUI label = tabObj.GetComponentInChildren<TextMeshProUGUI>();
            if (label != null)
            {
                label.text = "Steam Deck";
            }

            _steamDeckTabButton = tabObj.GetComponent<Button>();
            if (_steamDeckTabButton != null)
            {
                // Clear persistent + runtime listeners on the cloned tab
                _steamDeckTabButton.onClick = new Button.ButtonClickedEvent();
                _steamDeckTabButton.onClick.AddListener(() => OpenSteamDeckTab(menu));
            }

            Image img = tabObj.GetComponent<Image>();
            if (img != null)
            {
                img.sprite = menu.buttonClosed;
            }
        }

        private static void OpenSteamDeckTab(SettingsMenu menu)
        {
            if (menu == null) return;

            List<GameObject> spawned = _spawnedSettingsField?.GetValue(menu) as List<GameObject>;
            if (spawned == null)
            {
                spawned = new List<GameObject>();
                _spawnedSettingsField?.SetValue(menu, spawned);
            }

            foreach (GameObject go in spawned)
            {
                if (go != null) UnityEngine.Object.Destroy(go);
            }
            spawned.Clear();
            _rowLeftRightHandlers.Clear();
            _rowRefreshActions.Clear();

            _steamDeckTabActive = true;
            _activeTabIndex = menu.buttons.Count;
            _selectedRowIndex = 0;

            for (int i = 0; i < menu.buttons.Count; i++)
            {
                Image bImg = menu.buttons[i].GetComponent<Image>();
                if (bImg != null) bImg.sprite = menu.buttonClosed;
            }
            if (_steamDeckTabButton != null)
            {
                Image sImg = _steamDeckTabButton.GetComponent<Image>();
                if (sImg != null) sImg.sprite = menu.buttonOpen;
            }

            float y = 0f;

            // 1. Camera Mode (mutually exclusive)
            AddActionButtonRow(
                menu, spawned, ref y,
                "Camera Mode",
                "Original (Pixelated) uses vanilla camera and pixelation; Zoom (No Pixelation) disables pixelation natively and enables L4 zoom.",
                () => ModConfig.EnableZoomMode.Value ? "Zoom (No Pixelation)" : "Original (Pixelated)",
                delta =>
                {
                    ModConfig.EnableZoomMode.Value = !ModConfig.EnableZoomMode.Value;
                    CameraZoomController.ApplyCameraMode();
                }
            );

            // 2. Ring Aim Sensitivity
            AddFloatSliderRow(
                menu, spawned, ref y,
                "Ring Aim Sensitivity",
                "Speed of virtual reticle inside the world interaction ring (default 1.50).",
                0.3f, 4.0f, 0.1f,
                () => ModConfig.RingAimSensitivity.Value,
                val => ModConfig.RingAimSensitivity.Value = Mathf.Round(val * 20f) / 20f,
                val => val.ToString("0.00")
            );

            // 3. Free Cursor Sensitivity
            AddFloatSliderRow(
                menu, spawned, ref y,
                "Free Cursor Sensitivity",
                "Cursor speed in menus and R3 free-mouse mode (pixels/sec).",
                200f, 2000f, 50f,
                () => ModConfig.FreeMouseSensitivity.Value,
                val => ModConfig.FreeMouseSensitivity.Value = Mathf.Round(val / 10f) * 10f,
                val => Mathf.RoundToInt(val).ToString()
            );

            // 4. Medical Drag Sensitivity
            AddFloatSliderRow(
                menu, spawned, ref y,
                "Medical Drag Sensitivity",
                "Left Stick speed when dragging medical items onto limbs in the health menu.",
                50f, 600f, 10f,
                () => ModConfig.MedicalDragSensitivity.Value,
                val => ModConfig.MedicalDragSensitivity.Value = Mathf.Round(val / 5f) * 5f,
                val => Mathf.RoundToInt(val).ToString()
            );

            // 5. Vibration
            AddActionButtonRow(
                menu, spawned, ref y,
                "Vibration",
                "Enable or disable native XInput haptic vibration feedback.",
                () => ModConfig.EnableVibration.Value ? "Enabled" : "Disabled",
                delta =>
                {
                    ModConfig.EnableVibration.Value = !ModConfig.EnableVibration.Value;
                    if (ModConfig.EnableVibration.Value)
                    {
                        TriggerVibrationTestImpulse(immediate: true);
                    }
                    else
                    {
                        HapticsController.StopAll(immediate: true);
                    }
                }
            );

            // 6. Vibration Intensity
            AddFloatSliderRow(
                menu, spawned, ref y,
                "Vibration Intensity",
                "Overall haptic vibration strength (0% - 100%).",
                0.0f, 1.0f, 0.05f,
                () => ModConfig.VibrationIntensity.Value,
                val =>
                {
                    float snapped = Mathf.Clamp01(Mathf.Round(val * 20f) / 20f);
                    bool changed = Mathf.Abs(ModConfig.VibrationIntensity.Value - snapped) > 0.001f;
                    ModConfig.VibrationIntensity.Value = snapped;
                    if (changed && ModConfig.EnableVibration.Value)
                    {
                        TriggerVibrationTestImpulse(immediate: false);
                    }
                },
                val => $"{Mathf.RoundToInt(val * 100f)}%"
            );

            // 7-10. Back Paddles (L4, L5, R4, R5)
            AddPaddleRow(menu, spawned, ref y, "Paddle L4 (Zoom Out)", "Keyboard key mapped to Steam Deck L4 paddle.", ModConfig.PaddleL4_ZoomOutKey);
            AddPaddleRow(menu, spawned, ref y, "Paddle L5 (Bark)", "Keyboard key mapped to Steam Deck L5 paddle.", ModConfig.PaddleL5_BarkKey);
            AddPaddleRow(menu, spawned, ref y, "Paddle R4 (Drop Item)", "Keyboard key mapped to Steam Deck R4 paddle.", ModConfig.PaddleR4_DropItemKey);
            AddPaddleRow(menu, spawned, ref y, "Paddle R5 (Ragdoll)", "Keyboard key mapped to Steam Deck R5 paddle.", ModConfig.PaddleR5_RagdollKey);

            // 9. Reset to Defaults
            AddActionButtonRow(
                menu, spawned, ref y,
                "Reset Steam Deck Settings",
                "Reset all Steam Deck mod settings to defaults (including Ring Aim Sensitivity = 1.50).",
                () => "Reset to Defaults",
                delta =>
                {
                    if (delta == 0)
                    {
                        ModConfig.ResetToDefaults();
                        CameraZoomController.ApplyCameraMode();
                        RefreshAllSteamDeckRows();
                        PlayerCamera.PlayUISound("click");
                    }
                }
            );

            menu.content.sizeDelta = new Vector2(menu.content.sizeDelta.x, y);
            ScrollRect sr = menu.content.GetComponentInParent<ScrollRect>();
            if (sr != null)
            {
                sr.verticalNormalizedPosition = 1f;
            }
            PlayerCamera.PlayUISound("miniClick");
        }

        private static void AddActionButtonRow(
            SettingsMenu menu,
            List<GameObject> spawned,
            ref float y,
            string title,
            string desc,
            Func<string> getButtonText,
            Action<int> onTrigger)
        {
            GameObject g = Utils.Create("Special/GameSettingInput", menu.content);
            TextMeshProUGUI label = g.transform.GetChild(0).GetComponent<TextMeshProUGUI>();
            label.text = title;
            AttachTooltip(label.gameObject, title, desc);

            Button btn = g.transform.GetChild(1).GetComponent<Button>();
            TextMeshProUGUI btnText = btn.GetComponentInChildren<TextMeshProUGUI>();
            btnText.text = getButtonText();

            btn.onClick = new Button.ButtonClickedEvent();
            btn.onClick.AddListener(() =>
            {
                onTrigger(0);
                btnText.text = getButtonText();
                PlayerCamera.PlayUISound("miniClick");
            });

            _rowLeftRightHandlers.Add(dir =>
            {
                onTrigger(dir);
                btnText.text = getButtonText();
                PlayerCamera.PlayUISound("miniClick");
            });
            _rowRefreshActions.Add(() => btnText.text = getButtonText());

            PlaceRow(g, spawned, ref y);
        }

        private static void AddFloatSliderRow(
            SettingsMenu menu,
            List<GameObject> spawned,
            ref float y,
            string title,
            string desc,
            float min,
            float max,
            float step,
            Func<float> getter,
            Action<float> setter,
            Func<float, string> formatter)
        {
            GameObject g = Utils.Create("Special/GameSettingFloat", menu.content);
            TextMeshProUGUI label = g.transform.GetChild(0).GetComponent<TextMeshProUGUI>();
            label.text = title;
            AttachTooltip(label.gameObject, title, desc);

            Slider slider = g.transform.GetChild(1).GetComponent<Slider>();
            TextMeshProUGUI valText = g.transform.GetChild(2).GetComponent<TextMeshProUGUI>();

            slider.minValue = min;
            slider.maxValue = max;
            slider.SetValueWithoutNotify(getter());
            valText.text = formatter(getter());

            slider.onValueChanged = new Slider.SliderEvent();
            slider.onValueChanged.AddListener(v =>
            {
                setter(v);
                float cur = getter();
                valText.text = formatter(cur);
            });

            _rowLeftRightHandlers.Add(dir =>
            {
                float next = Mathf.Clamp(getter() + dir * step, min, max);
                setter(next);
                float cur = getter();
                slider.SetValueWithoutNotify(cur);
                valText.text = formatter(cur);
                PlayerCamera.PlayUISound("miniClick");
            });
            _rowRefreshActions.Add(() =>
            {
                float cur = getter();
                slider.SetValueWithoutNotify(cur);
                valText.text = formatter(cur);
            });

            PlaceRow(g, spawned, ref y);
        }

        private static void AddPaddleRow(
            SettingsMenu menu,
            List<GameObject> spawned,
            ref float y,
            string title,
            string desc,
            ConfigEntry<KeyCode> entry)
        {
            AddActionButtonRow(
                menu,
                spawned,
                ref y,
                title,
                desc,
                () => entry.Value.ToString(),
                dir =>
                {
                    int step = dir < 0 ? -1 : 1;
                    int idx = Array.IndexOf(PaddleKeyChoices, entry.Value);
                    if (idx < 0)
                    {
                        entry.Value = PaddleKeyChoices[0];
                    }
                    else
                    {
                        int next = (idx + step + PaddleKeyChoices.Length) % PaddleKeyChoices.Length;
                        entry.Value = PaddleKeyChoices[next];
                    }
                }
            );
        }

        private static void TriggerVibrationTestImpulse(bool immediate)
        {
            float now = Time.unscaledTime;
            if (!immediate && now - _lastVibrationTestTime < 0.08f)
            {
                return;
            }
            _lastVibrationTestTime = now;
            HapticsController.PlayCrispTap(tag: "settings_test");
        }

        private static void RefreshAllSteamDeckRows()
        {
            for (int i = 0; i < _rowRefreshActions.Count; i++)
            {
                _rowRefreshActions[i]?.Invoke();
            }
        }

        private static void AttachTooltip(GameObject go, string title, string desc)
        {
            UITooltip tip = go.GetComponent<UITooltip>() ?? go.AddComponent<UITooltip>();
            tip.skipLocale = true;
            tip.tipName = title;
            tip.tipDesc = desc;
        }

        private static void PlaceRow(GameObject g, List<GameObject> spawned, ref float y)
        {
            RectTransform rt = g.GetComponent<RectTransform>();
            rt.anchoredPosition = new Vector2(0f, -y - rt.sizeDelta.y * 0.5f);
            y += rt.sizeDelta.y;
            spawned.Add(g);
        }

        public static void Update()
        {
            SettingsMenu menu = SettingsMenu.instance;
            if (menu == null) return;

            // LB / RB switches settings tabs (including Steam Deck tab)
            int totalTabs = menu.buttons != null ? menu.buttons.Count + (_steamDeckTabButton != null ? 1 : 0) : 0;
            if (totalTabs > 0)
            {
                if (GamepadInput.GetButtonDown(GamepadButton.RB))
                {
                    SwitchToTab(menu, (_activeTabIndex + 1) % totalTabs);
                    return;
                }
                if (GamepadInput.GetButtonDown(GamepadButton.LB))
                {
                    SwitchToTab(menu, (_activeTabIndex - 1 + totalTabs) % totalTabs);
                    return;
                }
            }

            List<GameObject> spawned = _spawnedSettingsField?.GetValue(menu) as List<GameObject>;
            if (spawned == null || spawned.Count == 0) return;

            _selectedRowIndex = Mathf.Clamp(_selectedRowIndex, 0, spawned.Count - 1);

            if (GamepadInput.GetDPadStep(GamepadButton.DPadUp))
            {
                _selectedRowIndex = (_selectedRowIndex - 1 + spawned.Count) % spawned.Count;
                EnsureRowVisible(menu, spawned[_selectedRowIndex]);
                PlayerCamera.PlayUISound("miniClick");
            }
            else if (GamepadInput.GetDPadStep(GamepadButton.DPadDown))
            {
                _selectedRowIndex = (_selectedRowIndex + 1) % spawned.Count;
                EnsureRowVisible(menu, spawned[_selectedRowIndex]);
                PlayerCamera.PlayUISound("miniClick");
            }

            GameObject row = spawned[_selectedRowIndex];
            if (row == null) return;

            int lrDir = 0;
            if (GamepadInput.GetDPadStep(GamepadButton.DPadLeft)) lrDir = -1;
            else if (GamepadInput.GetDPadStep(GamepadButton.DPadRight)) lrDir = 1;

            if (lrDir != 0)
            {
                if (_steamDeckTabActive && _selectedRowIndex < _rowLeftRightHandlers.Count)
                {
                    _rowLeftRightHandlers[_selectedRowIndex]?.Invoke(lrDir);
                }
                else
                {
                    Slider slider = row.GetComponentInChildren<Slider>(false);
                    if (slider != null)
                    {
                        float range = slider.maxValue - slider.minValue;
                        float step = Mathf.Max(0.01f, range * 0.05f);
                        slider.value = Mathf.Clamp(slider.value + lrDir * step, slider.minValue, slider.maxValue);
                        PlayerCamera.PlayUISound("miniClick");
                    }
                    else
                    {
                        TMP_Dropdown dd = row.GetComponentInChildren<TMP_Dropdown>(false);
                        if (dd != null && dd.options != null && dd.options.Count > 0)
                        {
                            dd.value = (dd.value + lrDir + dd.options.Count) % dd.options.Count;
                            PlayerCamera.PlayUISound("miniClick");
                        }
                    }
                }
            }

            if (GamepadInput.GetButtonDown(GamepadButton.A))
            {
                Toggle toggle = row.GetComponentInChildren<Toggle>(false);
                if (toggle != null)
                {
                    toggle.isOn = !toggle.isOn;
                    PlayerCamera.PlayUISound("miniClick");
                    return;
                }

                Button btn = row.GetComponentInChildren<Button>(false);
                if (btn != null && btn.interactable)
                {
                    btn.onClick.Invoke();
                }
            }
        }

        private static void SwitchToTab(SettingsMenu menu, int index)
        {
            if (menu.buttons == null) return;
            if (index >= 0 && index < menu.buttons.Count)
            {
                menu.SelectTab(index);
            }
            else if (index == menu.buttons.Count)
            {
                OpenSteamDeckTab(menu);
            }
        }

        private static void EnsureRowVisible(SettingsMenu menu, GameObject row)
        {
            if (menu == null || menu.content == null || row == null) return;
            ScrollRect sr = menu.content.GetComponentInParent<ScrollRect>();
            if (sr == null || sr.viewport == null) return;

            float contentH = menu.content.rect.height;
            float viewportH = sr.viewport.rect.height;
            if (contentH <= viewportH)
            {
                sr.verticalNormalizedPosition = 1f;
                return;
            }

            RectTransform rt = row.GetComponent<RectTransform>();
            float rowCenterFromTop = -rt.anchoredPosition.y;
            float halfH = rt.sizeDelta.y * 0.5f;
            float top = rowCenterFromTop - halfH;
            float bottom = rowCenterFromTop + halfH;

            float maxScroll = contentH - viewportH;
            float curScroll = (1f - sr.verticalNormalizedPosition) * maxScroll;

            if (top < curScroll) curScroll = top;
            else if (bottom > curScroll + viewportH) curScroll = bottom - viewportH;

            sr.verticalNormalizedPosition = 1f - Mathf.Clamp01(curScroll / maxScroll);
        }

        public static void OnGUI()
        {
            SettingsMenu menu = SettingsMenu.instance;
            if (menu == null) return;

            List<GameObject> spawned = _spawnedSettingsField?.GetValue(menu) as List<GameObject>;
            if (spawned == null || _selectedRowIndex < 0 || _selectedRowIndex >= spawned.Count) return;

            GameObject row = spawned[_selectedRowIndex];
            if (row == null) return;

            RectTransform rt = row.GetComponent<RectTransform>();
            if (rt == null) return;

            Rect r = UIOverlayHelper.GetGuiRect(rt, 2f);
            UIOverlayHelper.DrawOutline(r, Color.white, 2.5f);
        }
    }
}
