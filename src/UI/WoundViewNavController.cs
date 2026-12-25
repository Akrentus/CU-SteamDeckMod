using System.Collections.Generic;
using CUSteamDeckMod.Aim;
using CUSteamDeckMod.Input;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CUSteamDeckMod.UI
{
    /// <summary>
    /// Health/Status menu (View -> R) navigation:
    /// - D-Pad item navigation with white outline; hold A + Left Stick to drag meds onto limbs.
    /// - [X] badge & 2-step sleep confirmation (B cancels step 1 before closing menu).
    /// - [Y] badge & workout selector (D-Pad Up/Down cycles Plank/Pushups/Squats/etc., A confirms).
    /// </summary>
    public static class WoundViewNavController
    {
        private static readonly List<InvButton> _itemButtons = new List<InvButton>();
        private static readonly List<Button> _workoutButtons = new List<Button>();

        private static InvButton _selectedItemButton;
        private static bool _wasOpen;
        private static bool _isMedicalDragging;
        private static bool _medicalDragReleaseFrame;
        private static bool _triggerStartDragThisFrame;
        private static bool _triggerReleaseDragThisFrame;

        private static bool _sleepConfirmArmed;
        private static bool _workoutSelectActive;
        private static int _selectedWorkoutIndex;
        private static Button _cachedWorkoutToggleBtn;

        public static bool IsActive
        {
            get
            {
                PlayerCamera pc = PlayerCamera.main;
                if (pc == null || pc.body == null) return false;
                if (pc.woundView == null || !pc.woundView.activeSelf) return false;
                if (PauseHandler.paused || SettingsMenu.instance != null) return false;
                if (MinigameBase.main != null && MinigameBase.main.currentMinigame != null) return false;
                if (ScrollableText.textExists) return false;
                return true;
            }
        }

        public static bool IsMedicalDragging => IsActive && _isMedicalDragging;
        public static bool IsMedicalDragActiveOrReleasing => IsActive && (_isMedicalDragging || _medicalDragReleaseFrame);
        public static bool IsSleepConfirmArmed => IsActive && _sleepConfirmArmed;

        public static Vector2? GetSelectedSlotScreenCenter()
        {
            if (!IsActive || _selectedItemButton == null) return null;
            return UIOverlayHelper.GetScreenCenter(_selectedItemButton.GetComponent<RectTransform>());
        }
        public static bool ConsumeStartDragThisFrame()
        {
            bool v = _triggerStartDragThisFrame;
            _triggerStartDragThisFrame = false;
            return v;
        }
        public static bool ConsumeReleaseDragThisFrame()
        {
            bool v = _triggerReleaseDragThisFrame;
            _triggerReleaseDragThisFrame = false;
            return v;
        }

        public static void Reset()
        {
            _itemButtons.Clear();
            _workoutButtons.Clear();
            _selectedItemButton = null;
            _wasOpen = false;
            _isMedicalDragging = false;
            _medicalDragReleaseFrame = false;
            _triggerStartDragThisFrame = false;
            _triggerReleaseDragThisFrame = false;
            _sleepConfirmArmed = false;
            _workoutSelectActive = false;
            _selectedWorkoutIndex = 0;
            _cachedWorkoutToggleBtn = null;
        }

        /// <summary>
        /// Called when B is pressed inside WoundView. Returns true if B was consumed by a sub-state (sleep confirm or workout menu).
        /// </summary>
        public static bool TryConsumeCancelB()
        {
            if (!IsActive) return false;
            PlayerCamera pc = PlayerCamera.main;

            if (_sleepConfirmArmed)
            {
                _sleepConfirmArmed = false;
                if (EventSystem.current != null && WoundView.view != null && WoundView.view.napbutton != null)
                {
                    ExecuteEvents.Execute(WoundView.view.napbutton.gameObject, new PointerEventData(EventSystem.current), ExecuteEvents.pointerExitHandler);
                    EventSystem.current.SetSelectedGameObject(null);
                }
                pc?.PlayUISound(PlayerCamera.UISoundType.Close);
                return true;
            }

            if (_workoutSelectActive)
            {
                _workoutSelectActive = false;
                if (WoundView.view != null && WoundView.view.workoutList != null)
                {
                    WoundView.view.workoutList.SetActive(false);
                }
                pc?.PlayUISound(PlayerCamera.UISoundType.Close);
                return true;
            }

            return false;
        }

        public static void Update()
        {
            _triggerStartDragThisFrame = false;
            _triggerReleaseDragThisFrame = false;
            _medicalDragReleaseFrame = false;

            if (!IsActive)
            {
                if (_wasOpen) Reset();
                return;
            }

            PlayerCamera pc = PlayerCamera.main;
            WoundView wv = WoundView.view;
            if (wv == null) return;

            if (!_wasOpen)
            {
                _wasOpen = true;
                _sleepConfirmArmed = false;
                _workoutSelectActive = wv.workoutList != null && wv.workoutList.activeSelf;
                _selectedWorkoutIndex = 0;
                _cachedWorkoutToggleBtn = FindWorkoutToggleButton(wv);
            }

            CollectItemButtons(pc);
            if (_selectedItemButton == null || !_itemButtons.Contains(_selectedItemButton))
            {
                _selectedItemButton = FindFirstWithItem() ?? (_itemButtons.Count > 0 ? _itemButtons[0] : null);
            }

            // Sleep two-step confirmation on X
            HandleSleepX(pc, wv);

            // Workout selector toggle on Y
            HandleWorkoutY(pc, wv);

            if (_workoutSelectActive)
            {
                UpdateWorkoutNavigation(pc, wv);
                return;
            }

            // Item D-Pad navigation + A hold-drag onto limbs
            if (!_isMedicalDragging)
            {
                HandleItemDPadNavigation(pc);
            }

            if (_selectedItemButton != null)
            {
                _selectedItemButton.hovered = true;
            }

            HandleMedicalDragA(pc);
        }

        private static void CollectItemButtons(PlayerCamera pc)
        {
            _itemButtons.Clear();
            InvButton[] found = pc.woundView.GetComponentsInChildren<InvButton>(false);
            for (int i = 0; i < found.Length; i++)
            {
                if (found[i] != null && found[i].gameObject.activeInHierarchy)
                {
                    _itemButtons.Add(found[i]);
                }
            }
        }

        private static InvButton FindFirstWithItem()
        {
            for (int i = 0; i < _itemButtons.Count; i++)
            {
                if (_itemButtons[i].GetItem() != null) return _itemButtons[i];
            }
            return null;
        }

        private static void HandleItemDPadNavigation(PlayerCamera pc)
        {
            Vector2 dir = Vector2.zero;
            if (GamepadInput.GetDPadStep(GamepadButton.DPadUp)) dir = Vector2.up;
            else if (GamepadInput.GetDPadStep(GamepadButton.DPadDown)) dir = Vector2.down;
            else if (GamepadInput.GetDPadStep(GamepadButton.DPadLeft)) dir = Vector2.left;
            else if (GamepadInput.GetDPadStep(GamepadButton.DPadRight)) dir = Vector2.right;

            if (dir == Vector2.zero || _itemButtons.Count == 0) return;

            if (_selectedItemButton == null)
            {
                _selectedItemButton = _itemButtons[0];
                return;
            }

            Vector2 curPos = UIOverlayHelper.GetScreenCenter(_selectedItemButton.GetComponent<RectTransform>());
            InvButton best = null;
            float bestScore = float.MaxValue;

            for (int i = 0; i < _itemButtons.Count; i++)
            {
                InvButton cand = _itemButtons[i];
                if (cand == _selectedItemButton) continue;

                Vector2 candPos = UIOverlayHelper.GetScreenCenter(cand.GetComponent<RectTransform>());
                Vector2 delta = candPos - curPos;
                float dist = delta.magnitude;
                if (dist < 1f) continue;

                float dot = Vector2.Dot(dir, delta / dist);
                if (dot <= 0.2f) continue;

                float score = dist * (1f + (1f - dot) * 2.5f);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = cand;
                }
            }

            if (best != null)
            {
                _selectedItemButton = best;
                pc.PlayUISound(PlayerCamera.UISoundType.MiniClick);
            }
        }

        private static void HandleMedicalDragA(PlayerCamera pc)
        {
            if (GamepadInput.GetButtonDown(GamepadButton.A) && _selectedItemButton != null)
            {
                Item item = _selectedItemButton.GetItem();
                if (item != null)
                {
                    RectTransform rt = _selectedItemButton.GetComponent<RectTransform>();
                    CursorAimController.VirtualCursorPos = UIOverlayHelper.GetScreenCenter(rt);
                    _isMedicalDragging = true;
                    _triggerStartDragThisFrame = true;
                }
            }

            if (_isMedicalDragging && (GamepadInput.GetButtonUp(GamepadButton.A) || !GamepadInput.GetButton(GamepadButton.A)))
            {
                _isMedicalDragging = false;
                _medicalDragReleaseFrame = true;
                _triggerReleaseDragThisFrame = true;
            }
        }

        private static void HandleSleepX(PlayerCamera pc, WoundView wv)
        {
            if (!GamepadInput.GetButtonDown(GamepadButton.X)) return;
            if (wv.napbutton == null) return;

            if (!_sleepConfirmArmed)
            {
                _sleepConfirmArmed = true;
                _workoutSelectActive = false;
                if (wv.workoutList != null) wv.workoutList.SetActive(false);

                RectTransform rt = wv.napbutton.GetComponent<RectTransform>();
                CursorAimController.VirtualCursorPos = UIOverlayHelper.GetScreenCenter(rt);
                if (EventSystem.current != null)
                {
                    ExecuteEvents.Execute(wv.napbutton.gameObject, new PointerEventData(EventSystem.current)
                    {
                        position = CursorAimController.VirtualCursorPos
                    }, ExecuteEvents.pointerEnterHandler);
                    wv.napbutton.Select();
                }
                pc.PlayUISound(PlayerCamera.UISoundType.MiniClick);
            }
            else
            {
                _sleepConfirmArmed = false;
                if (pc.body.canTakeNap)
                {
                    wv.TakeANap();
                }
                else
                {
                    pc.PlayUISound(PlayerCamera.UISoundType.Deny);
                }
            }
        }

        private static void HandleWorkoutY(PlayerCamera pc, WoundView wv)
        {
            if (!GamepadInput.GetButtonDown(GamepadButton.Y)) return;

            _sleepConfirmArmed = false;
            _workoutSelectActive = !_workoutSelectActive;
            if (wv.workoutList != null)
            {
                wv.workoutList.SetActive(_workoutSelectActive);
            }

            if (_workoutSelectActive)
            {
                RefreshWorkoutButtons(wv);
                _selectedWorkoutIndex = Mathf.Clamp(_selectedWorkoutIndex, 0, Mathf.Max(0, _workoutButtons.Count - 1));
                pc.PlayUISound(PlayerCamera.UISoundType.Click);
            }
            else
            {
                pc.PlayUISound(PlayerCamera.UISoundType.Close);
            }
        }

        private static void RefreshWorkoutButtons(WoundView wv)
        {
            _workoutButtons.Clear();
            if (wv.workoutList == null) return;
            Button[] btns = wv.workoutList.GetComponentsInChildren<Button>(false);
            for (int i = 0; i < btns.Length; i++)
            {
                if (btns[i] != null && btns[i].gameObject.activeInHierarchy)
                {
                    _workoutButtons.Add(btns[i]);
                }
            }
            // Top-to-bottom ordering
            _workoutButtons.Sort((a, b) =>
            {
                float ay = UIOverlayHelper.GetScreenCenter(a.GetComponent<RectTransform>()).y;
                float by = UIOverlayHelper.GetScreenCenter(b.GetComponent<RectTransform>()).y;
                return by.CompareTo(ay);
            });
        }

        private static void UpdateWorkoutNavigation(PlayerCamera pc, WoundView wv)
        {
            if (wv.workoutList == null || !wv.workoutList.activeSelf)
            {
                _workoutSelectActive = false;
                return;
            }

            RefreshWorkoutButtons(wv);
            int count = _workoutButtons.Count > 0 ? _workoutButtons.Count : 3;

            if (GamepadInput.GetDPadStep(GamepadButton.DPadUp))
            {
                _selectedWorkoutIndex = (_selectedWorkoutIndex - 1 + count) % count;
                pc.PlayUISound(PlayerCamera.UISoundType.MiniClick);
            }
            else if (GamepadInput.GetDPadStep(GamepadButton.DPadDown))
            {
                _selectedWorkoutIndex = (_selectedWorkoutIndex + 1) % count;
                pc.PlayUISound(PlayerCamera.UISoundType.MiniClick);
            }

            if (GamepadInput.GetButtonDown(GamepadButton.A))
            {
                if (_workoutButtons.Count > 0 && _selectedWorkoutIndex < _workoutButtons.Count)
                {
                    _workoutButtons[_selectedWorkoutIndex].onClick.Invoke();
                }
                else
                {
                    pc.DoBodyWorkout(_selectedWorkoutIndex);
                }
                _workoutSelectActive = false;
            }
        }

        private static Button FindWorkoutToggleButton(WoundView wv)
        {
            Button[] buttons = wv.GetComponentsInChildren<Button>(true);
            for (int i = 0; i < buttons.Length; i++)
            {
                Button b = buttons[i];
                if (b == null || b == wv.napbutton) continue;
                if (wv.workoutList != null && b.transform.IsChildOf(wv.workoutList.transform)) continue;

                string n = b.gameObject.name.ToLowerInvariant();
                if (n.Contains("workout") || n.Contains("exercise"))
                {
                    return b;
                }

                int evtCount = b.onClick.GetPersistentEventCount();
                for (int e = 0; e < evtCount; e++)
                {
                    Object target = b.onClick.GetPersistentTarget(e);
                    if (wv.workoutList != null && target == wv.workoutList)
                    {
                        return b;
                    }
                }
            }
            return null;
        }

        public static void OnGUI()
        {
            if (!IsActive) return;
            WoundView wv = WoundView.view;
            if (wv == null) return;

            // 1. [X] Sleep badge & confirm state
            if (wv.napbutton != null && wv.napbutton.gameObject.activeInHierarchy)
            {
                Rect napRect = UIOverlayHelper.GetGuiRect(wv.napbutton.GetComponent<RectTransform>(), 3f);
                Vector2 napCenter = UIOverlayHelper.GetScreenCenter(wv.napbutton.GetComponent<RectTransform>());
                UIOverlayHelper.DrawBadge(
                    new Vector2(napCenter.x + napRect.width * 0.5f + 22f, napCenter.y),
                    _sleepConfirmArmed ? "[X] Confirm?" : "[X]",
                    _sleepConfirmArmed ? new Color(0.18f, 0.45f, 0.22f, 0.92f) : new Color(0.1f, 0.1f, 0.12f, 0.85f),
                    _sleepConfirmArmed ? new Color(0.75f, 1f, 0.75f) : Color.white
                );

                if (_sleepConfirmArmed)
                {
                    UIOverlayHelper.DrawOutline(napRect, new Color(0.55f, 1f, 0.55f, 0.95f), 3f);
                }
            }

            // 2. [Y] Workout badge & workout selection highlight
            if (_cachedWorkoutToggleBtn == null)
            {
                _cachedWorkoutToggleBtn = FindWorkoutToggleButton(wv);
            }
            if (_cachedWorkoutToggleBtn != null && _cachedWorkoutToggleBtn.gameObject.activeInHierarchy)
            {
                Rect wRect = UIOverlayHelper.GetGuiRect(_cachedWorkoutToggleBtn.GetComponent<RectTransform>(), 2f);
                Vector2 wCenter = UIOverlayHelper.GetScreenCenter(_cachedWorkoutToggleBtn.GetComponent<RectTransform>());
                UIOverlayHelper.DrawBadge(
                    new Vector2(wCenter.x + wRect.width * 0.5f + 20f, wCenter.y),
                    "[Y]",
                    new Color(0.1f, 0.1f, 0.12f, 0.85f),
                    Color.white
                );
            }
            else if (wv.workoutList != null)
            {
                RectTransform wrt = wv.workoutList.GetComponent<RectTransform>();
                Vector2 wp = UIOverlayHelper.GetScreenCenter(wrt);
                UIOverlayHelper.DrawBadge(new Vector2(wp.x, wp.y + 24f), "[Y] Workout", new Color(0.1f, 0.1f, 0.12f, 0.85f), Color.white);
            }

            if (_workoutSelectActive && _workoutButtons.Count > 0 && _selectedWorkoutIndex < _workoutButtons.Count)
            {
                Button selBtn = _workoutButtons[_selectedWorkoutIndex];
                if (selBtn != null)
                {
                    Rect selRect = UIOverlayHelper.GetGuiRect(selBtn.GetComponent<RectTransform>(), 4f);
                    UIOverlayHelper.DrawOutline(selRect, Color.white, 3f);
                }
                return;
            }

            // 3. White outline on selected medical/inventory item in WoundView
            if (!_isMedicalDragging && _selectedItemButton != null)
            {
                Rect itemRect = UIOverlayHelper.GetGuiRect(_selectedItemButton.GetComponent<RectTransform>(), 4f);
                UIOverlayHelper.DrawOutline(itemRect, Color.white, 3f);
            }
        }
    }
}
