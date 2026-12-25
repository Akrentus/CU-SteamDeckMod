using System.Collections.Generic;
using CUSteamDeckMod.Aim;
using CUSteamDeckMod.Input;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CUSteamDeckMod.UI
{
    /// <summary>
    /// D-Pad navigation, crisp white slot outline, short-tap A (open container / use item),
    /// hold A >= 0.2s (grab & move item to slot/backpack via D-Pad or stick), and X (drop item) in radial inventory.
    /// </summary>
    public static class InventoryNavController
    {
        private const float GrabHoldThreshold = 0.2f;

        private static readonly List<InvButton> _slots = new List<InvButton>();
        private static InvButton _selectedButton;
        private static bool _wasOpen;
        private static bool _pendingFocusContainer;

        private static bool _aHeld;
        private static float _aDownTime;
        private static InvButton _aPressedButton;
        private static bool _grabActive;
        private static Item _grabItem;
        private static bool _grabUsedRightStick;
        private static bool _dpadDescActive;

        private static GameObject _descPanelObj;
        private static RectTransform _descPanelRect;
        private static TextMeshProUGUI _descNameText;
        private static TextMeshProUGUI _descBodyText;
        private static RectTransform _descNameBg;
        private static RectTransform _descBodyBg;
        private static float _origDescWidth = 420f;
        private static float _origNameBgHeight = 40f;
        private static Vector2 _origBodyBgPos;
        private static readonly Vector3[] _panelCorners = new Vector3[4];

        public static Vector2? GetSelectedSlotScreenCenter()
        {
            if (!IsActive || _selectedButton == null) return null;
            return UIOverlayHelper.GetScreenCenter(_selectedButton.GetComponent<RectTransform>());
        }

        public static Item GetSelectedItem()
        {
            if (!IsActive || _selectedButton == null) return null;
            return _selectedButton.GetItem();
        }

        public static RectTransform GetSelectedRectTransform()
        {
            if (!IsActive || _selectedButton == null) return null;
            return _selectedButton.GetComponent<RectTransform>();
        }

        public static bool IsActive
        {
            get
            {
                PlayerCamera pc = PlayerCamera.main;
                if (pc == null || pc.body == null) return false;
                if (!pc.radialOpen) return false;
                if (PauseHandler.paused || SettingsMenu.instance != null) return false;
                if (pc.woundView != null && pc.woundView.activeSelf) return false;
                if (pc.craftingPanel != null && pc.craftingPanel.activeSelf) return false;
                if (pc.itemCustomizer != null && pc.itemCustomizer.activeSelf) return false;
                if (MinigameBase.main != null && MinigameBase.main.currentMinigame != null) return false;
                if (ScrollableText.textExists) return false;
                if (LiquidTransfer.instance != null) return false;
                if (TradeNavController.IsMenuOpen && !TradeNavController.IsInventoryFocused) return false;
                return true;
            }
        }

        public static bool IsGrabbing => _grabActive && _grabItem != null;

        public static void Reset()
        {
            _slots.Clear();
            _selectedButton = null;
            _wasOpen = false;
            _pendingFocusContainer = false;
            _dpadDescActive = false;
            HideDescriptionPanel();
            ClearGrabState();
        }

        private static void ClearGrabState()
        {
            _aHeld = false;
            _aDownTime = 0f;
            _aPressedButton = null;
            _grabActive = false;
            _grabItem = null;
            _grabUsedRightStick = false;
        }

        public static void Update()
        {
            PlayerCamera pc = PlayerCamera.main;
            if (!IsActive)
            {
                if (_wasOpen)
                {
                    Reset();
                }
                return;
            }

            if (!_wasOpen)
            {
                _wasOpen = true;
                _dpadDescActive = true;
                ClearGrabState();
            }

            if (GamepadInput.RightStick.sqrMagnitude > 0.0001f)
            {
                _dpadDescActive = false;
            }

            CollectVisibleSlots(pc);

            if (_pendingFocusContainer && pc.containerMenu != null && pc.containerMenu.activeSelf)
            {
                InvButton firstCont = FindFirstContainerButton(pc);
                if (firstCont != null)
                {
                    _selectedButton = firstCont;
                    _pendingFocusContainer = false;
                }
                else if (pc.currentContainer == null || pc.currentContainer.GetActualItemCount() == 0)
                {
                    _pendingFocusContainer = false;
                }
            }

            if (_selectedButton == null || !_slots.Contains(_selectedButton))
            {
                _selectedButton = FindBestDefaultSlot(pc);
            }

            HandleDPadNavigation(pc);

            if (_selectedButton != null)
            {
                _selectedButton.hovered = true;
            }

            HandleActionA(pc);
            HandleDropX(pc);
            UpdateDescriptionPanel(pc);
        }

        private static void CollectVisibleSlots(PlayerCamera pc)
        {
            _slots.Clear();
            bool radialHiddenForTradeContainer = pc.tradeMenu != null && pc.tradeMenu.activeSelf &&
                                                 pc.containerMenu != null && pc.containerMenu.activeSelf;
            if (!radialHiddenForTradeContainer && pc.radialMenu != null && pc.radialMenu.gameObject.activeInHierarchy)
            {
                InvButton[] radialBtns = pc.radialMenu.GetComponentsInChildren<InvButton>(false);
                for (int i = 0; i < radialBtns.Length; i++)
                {
                    if (IsSlotValid(radialBtns[i]))
                    {
                        _slots.Add(radialBtns[i]);
                    }
                }
            }

            if (pc.containerMenu != null && pc.containerMenu.activeInHierarchy && pc.contPopulate != null)
            {
                InvButton[] contBtns = pc.contPopulate.GetComponentsInChildren<InvButton>(false);
                for (int i = 0; i < contBtns.Length; i++)
                {
                    if (IsSlotValid(contBtns[i]) && !_slots.Contains(contBtns[i]))
                    {
                        _slots.Add(contBtns[i]);
                    }
                }
            }
        }

        private static bool IsSlotValid(InvButton btn)
        {
            if (btn == null || !btn.gameObject.activeInHierarchy) return false;
            if (btn.woundView) return false;
            // Container/wearable buttons without items get destroyed by InvButton, check non-body has item
            if (!btn.isBody && btn.GetItem() == null) return false;
            return true;
        }

        private static InvButton FindFirstContainerButton(PlayerCamera pc)
        {
            if (pc.contPopulate == null) return null;
            InvButton[] btns = pc.contPopulate.GetComponentsInChildren<InvButton>(false);
            for (int i = 0; i < btns.Length; i++)
            {
                if (IsSlotValid(btns[i])) return btns[i];
            }
            return null;
        }

        private static InvButton FindBestDefaultSlot(PlayerCamera pc)
        {
            if (_slots.Count == 0) return null;
            for (int i = 0; i < _slots.Count; i++)
            {
                if (_slots[i].isBody && _slots[i].slot == pc.body.handSlot)
                {
                    return _slots[i];
                }
            }
            return _slots[0];
        }

        private static void HandleDPadNavigation(PlayerCamera pc)
        {
            Vector2 dir = Vector2.zero;
            if (GamepadInput.GetDPadStep(GamepadButton.DPadUp)) dir = Vector2.up;
            else if (GamepadInput.GetDPadStep(GamepadButton.DPadDown)) dir = Vector2.down;
            else if (GamepadInput.GetDPadStep(GamepadButton.DPadLeft)) dir = Vector2.left;
            else if (GamepadInput.GetDPadStep(GamepadButton.DPadRight)) dir = Vector2.right;

            if (dir == Vector2.zero || _slots.Count == 0) return;

            _dpadDescActive = true;

            if (_grabActive)
            {
                _grabUsedRightStick = false;
            }

            if (_selectedButton == null)
            {
                _selectedButton = _slots[0];
                return;
            }

            Vector2 curPos = UIOverlayHelper.GetScreenCenter(_selectedButton.GetComponent<RectTransform>());
            InvButton best = null;
            float bestScore = float.MaxValue;

            for (int i = 0; i < _slots.Count; i++)
            {
                InvButton cand = _slots[i];
                if (cand == _selectedButton) continue;

                Vector2 candPos = UIOverlayHelper.GetScreenCenter(cand.GetComponent<RectTransform>());
                Vector2 delta = candPos - curPos;
                float dist = delta.magnitude;
                if (dist < 1f) continue;

                float dot = Vector2.Dot(dir, delta / dist);
                if (dot <= 0.2f) continue;

                // Prefer slots well-aligned with the pressed direction
                float score = dist * (1f + (1f - dot) * 2.5f);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = cand;
                }
            }

            if (best != null)
            {
                _selectedButton = best;
                pc.PlayUISound(PlayerCamera.UISoundType.MiniClick);
            }
        }

        private static void HandleActionA(PlayerCamera pc)
        {
            if (GamepadInput.GetButtonDown(GamepadButton.A) && _selectedButton != null)
            {
                _aHeld = true;
                _aDownTime = Time.unscaledTime;
                _aPressedButton = _selectedButton;
                _grabActive = false;
                _grabItem = null;
                _grabUsedRightStick = false;
            }

            if (!_aHeld) return;

            if (GamepadInput.GetButton(GamepadButton.A))
            {
                if (!_grabActive && Time.unscaledTime - _aDownTime >= GrabHoldThreshold)
                {
                    Item item = _aPressedButton != null ? _aPressedButton.GetItem() : null;
                    if (item != null)
                    {
                        _grabActive = true;
                        _grabItem = item;
                        _grabUsedRightStick = false;
                        pc.PlayUISound(PlayerCamera.UISoundType.MiniClick);
                    }
                }

                if (_grabActive && GamepadInput.RightStick.sqrMagnitude > 0.04f)
                {
                    _grabUsedRightStick = true;
                }
                return;
            }

            // A released
            if (_grabActive && _grabItem != null)
            {
                ExecuteGrabDrop(pc);
            }
            else if (!_grabActive)
            {
                ExecuteShortTapA(pc);
            }

            ClearGrabState();
        }

        private static void ExecuteShortTapA(PlayerCamera pc)
        {
            InvButton btn = _aPressedButton ?? _selectedButton;
            if (btn == null) return;
            Item item = btn.GetItem();
            if (item == null) return;

            if (item.TryGetComponent(out Container cont))
            {
                pc.OpenContainer(cont);
                _pendingFocusContainer = true;
                return;
            }

            if (pc.blockItemUsage || !pc.body.conscious) return;

            if (!pc.body.allowUseItem)
            {
                pc.UseFailUnhappiness();
                return;
            }

            bool didAnything = false;
            if (item.Stats.wearable)
            {
                pc.body.WearWearable(item);
                pc.UpdateWearables();
                didAnything = true;
            }
            if (item.Stats.usable)
            {
                pc.body.UseItem(item);
                didAnything = true;
            }

            if (didAnything)
            {
                pc.RepopulateContainer();
                pc.PlayUISound(PlayerCamera.UISoundType.Click);
            }
        }

        private static void ExecuteGrabDrop(PlayerCamera pc)
        {
            Body body = pc.body;
            Item grabbed = _grabItem;
            if (grabbed == null || !body.DoPickupCheck(grabbed)) return;

            InvButton targetBtn = null;
            bool hitContainerBack = false;
            bool hitRadialCenter = false;

            if (_grabUsedRightStick)
            {
                List<RaycastResult> casts = UIUtil.GetEventSystemRaycastResults(CursorAimController.VirtualCursorPos);
                foreach (RaycastResult cast in casts)
                {
                    if (cast.gameObject.TryGetComponent(out InvButton btn) && btn.Overlaps(casts))
                    {
                        targetBtn = btn;
                        break;
                    }
                    if (cast.gameObject.CompareTag("ContainerBack") && pc.currentContainer != null)
                    {
                        hitContainerBack = true;
                        break;
                    }
                    if (cast.gameObject.CompareTag("RadialCenter"))
                    {
                        hitRadialCenter = true;
                        break;
                    }
                }
            }
            else
            {
                targetBtn = _selectedButton;
            }

            if (hitRadialCenter)
            {
                if (!pc.blockItemUsage)
                {
                    if (grabbed.Stats.wearable) body.WearWearable(grabbed);
                    if (grabbed.Stats.usable) body.UseItem(grabbed);
                }
                pc.UpdateWearables();
                pc.RepopulateContainer();
                pc.PlayUISound(PlayerCamera.UISoundType.Click);
                return;
            }

            if (hitContainerBack && pc.currentContainer != null)
            {
                MoveItemToContainer(pc, grabbed, pc.currentContainer);
                return;
            }

            if (targetBtn == null)
            {
                // Released over empty space with stick: drop into world
                if (_grabUsedRightStick)
                {
                    DetachFromCurrentHolder(pc, grabbed);
                    pc.UpdateWearables();
                    pc.RepopulateContainer();
                    pc.PlayUISound(PlayerCamera.UISoundType.Click);
                }
                return;
            }

            Item targetItem = targetBtn.GetItem();
            if (targetItem == grabbed)
            {
                return;
            }

            if (targetItem != null && targetItem.battery != null)
            {
                if (grabbed.Stats.HasTag("tool"))
                {
                    targetItem.battery.UnloadBattery();
                    return;
                }
                if (grabbed.Stats.HasTag("battery"))
                {
                    targetItem.battery.LoadBattery(grabbed);
                    pc.RepopulateContainer();
                    return;
                }
            }

            if (targetItem != null && targetItem.TryGetComponent(out Container targetCont))
            {
                MoveItemToContainer(pc, grabbed, targetCont);
                return;
            }

            if (targetItem != null && body.CanCombine(targetItem, grabbed))
            {
                body.CombineItems(targetItem, grabbed);
                pc.UpdateWearables();
                pc.RepopulateContainer();
                pc.PlayUISound(PlayerCamera.UISoundType.Click);
                return;
            }

            if (targetBtn.isBody)
            {
                if (grabbed.Stats.wearable && !grabbed.Stats.wearableCanBeHeld)
                {
                    pc.DoAlert(Locale.GetOther("alertpickupwearable"));
                    return;
                }
                if (grabbed.Stats.onlyHoldInHands && !body.slots[targetBtn.slot].isHand)
                {
                    pc.PlayUISound(PlayerCamera.UISoundType.Deny);
                    return;
                }

                if (body.HoldingItem(targetBtn.slot) && body.HoldingItem(grabbed))
                {
                    body.SwapSlots(targetBtn.slot, body.SlotOf(grabbed));
                }
                else
                {
                    DetachFromCurrentHolder(pc, grabbed);
                    if (body.HoldingItem(targetBtn.slot))
                    {
                        body.DropItem(targetBtn.slot);
                    }
                    body.PickUpItem(grabbed, targetBtn.slot);
                }

                pc.UpdateWearables();
                pc.RepopulateContainer();
                pc.PlayUISound(PlayerCamera.UISoundType.Click);
            }
        }

        private static void MoveItemToContainer(PlayerCamera pc, Item grabbed, Container targetCont)
        {
            if (grabbed.TryGetComponent(out Container grabbedCont) && grabbedCont.GetHoldingWeight() > 0f)
            {
                pc.DoAlert(Locale.GetOther("alertcontainerstacking"));
                return;
            }
            Item targetItem = targetCont.GetComponent<Item>();
            if (targetItem != null && targetItem.TryGetParentContainer(out _))
            {
                pc.DoAlert(Locale.GetOther("alertcontainerstackingalt"));
                return;
            }
            if (!targetCont.CanHoldItem(grabbed))
            {
                pc.PlayUISound(PlayerCamera.UISoundType.Deny);
                return;
            }

            DetachFromCurrentHolder(pc, grabbed);
            targetCont.LoadItem(grabbed);
            pc.PlayBackpackSound();
            pc.UpdateWearables();
            pc.RepopulateContainer();
        }

        private static void DetachFromCurrentHolder(PlayerCamera pc, Item item)
        {
            Body body = pc.body;
            if (item.TryGetParentContainer(out Container prevCont))
            {
                prevCont.UnloadItem(item);
                pc.PlayBackpackSound();
            }
            if (body.HoldingItem(item))
            {
                body.DropItem(item);
            }
            if (item.Stats.wearable && body.HasWearable(item))
            {
                body.DropWearable(item);
            }
        }

        private static void HandleDropX(PlayerCamera pc)
        {
            if (pc.tradeMenu != null && pc.tradeMenu.activeSelf) return;
            if (!GamepadInput.GetButtonDown(GamepadButton.X)) return;
            if (_selectedButton == null) return;

            Item item = _selectedButton.GetItem();
            if (item == null) return;

            DetachFromCurrentHolder(pc, item);
            pc.UpdateWearables();
            pc.RepopulateContainer();
            pc.PlayUISound(PlayerCamera.UISoundType.Click);
        }

        private static bool EnsureDescriptionPanel()
        {
            if (_descPanelObj != null) return true;
            if (GlobalDark.main == null || GlobalDark.main.tooltipRect == null || GlobalDark.main.canvas == null)
            {
                return false;
            }

            _descPanelObj = Object.Instantiate(GlobalDark.main.tooltipRect.gameObject, GlobalDark.main.canvas.transform);
            _descPanelObj.name = "CUSteamDeck_DPadItemDesc";
            _descPanelRect = _descPanelObj.GetComponent<RectTransform>();

            Graphic[] graphics = _descPanelObj.GetComponentsInChildren<Graphic>(true);
            for (int i = 0; i < graphics.Length; i++)
            {
                graphics[i].raycastTarget = false;
            }

            Transform[] transforms = _descPanelObj.GetComponentsInChildren<Transform>(true);
            string nameObjTarget = GlobalDark.main.tooltipNameObj.name;
            string descObjTarget = GlobalDark.main.tooltipDescObj.name;
            string nameBgTarget = GlobalDark.main.hoverNameBackground.name;
            string descBgTarget = GlobalDark.main.hoverDescriptionBackground.name;

            for (int i = 0; i < transforms.Length; i++)
            {
                Transform t = transforms[i];
                if (_descNameText == null && t.name == nameObjTarget) _descNameText = t.GetComponent<TextMeshProUGUI>();
                if (_descBodyText == null && t.name == descObjTarget) _descBodyText = t.GetComponent<TextMeshProUGUI>();
                if (_descNameBg == null && t.name == nameBgTarget) _descNameBg = t.GetComponent<RectTransform>();
                if (_descBodyBg == null && t.name == descBgTarget) _descBodyBg = t.GetComponent<RectTransform>();
            }

            if (_descNameText != null)
            {
                _descNameText.enableWordWrapping = true;
            }
            if (_descNameBg != null)
            {
                _origNameBgHeight = _descNameBg.sizeDelta.y;
            }
            if (_descBodyBg != null)
            {
                _origBodyBgPos = _descBodyBg.anchoredPosition;
            }
            if (_descBodyText != null)
            {
                _origDescWidth = _descBodyText.rectTransform.sizeDelta.x;
                _descBodyText.enableWordWrapping = true;
            }

            _descPanelObj.SetActive(false);
            return _descNameText != null && _descBodyText != null && _descNameBg != null && _descBodyBg != null;
        }

        private static void HideDescriptionPanel()
        {
            if (_descPanelObj != null && _descPanelObj.activeSelf)
            {
                _descPanelObj.SetActive(false);
            }
        }

        private static void UpdateDescriptionPanel(PlayerCamera pc)
        {
            if (pc.tradeMenu != null && pc.tradeMenu.activeSelf)
            {
                HideDescriptionPanel();
                return;
            }
            if (!_dpadDescActive || _selectedButton == null)
            {
                HideDescriptionPanel();
                return;
            }

            Item item = _selectedButton.GetItem();
            if (item == null)
            {
                HideDescriptionPanel();
                return;
            }

            if (!EnsureDescriptionPanel()) return;

            bool prevAlwaysExpand = PlayerCamera.alwaysExpandDescriptions;
            (string itemName, string itemDesc) info;
            try
            {
                // Format with Shift-expanded details natively
                PlayerCamera.alwaysExpandDescriptions = true;
                info = PlayerCamera.ItemHoverDescription(item);
            }
            finally
            {
                PlayerCamera.alwaysExpandDescriptions = prevAlwaysExpand;
            }

            if (string.IsNullOrEmpty(info.itemName))
            {
                HideDescriptionPanel();
                return;
            }

            if (GlobalDark.main.distortionAmount > 0f)
            {
                info.itemName = GlobalDark.main.DistortStr(info.itemName);
                info.itemDesc = GlobalDark.main.DistortStr(info.itemDesc);
            }

            _descPanelObj.SetActive(true);
            float scale = GlobalDark.main.uiScale;
            _descPanelRect.localScale = Vector3.one * scale;

            // Find the leftmost edge of the radial inventory slots so we never overlap them
            float minRadialX = Screen.width * 0.35f;
            if (pc.radialMenu != null)
            {
                float foundMin = float.MaxValue;
                InvButton[] radialSlots = pc.radialMenu.GetComponentsInChildren<InvButton>(false);
                for (int i = 0; i < radialSlots.Length; i++)
                {
                    RectTransform srt = radialSlots[i].GetComponent<RectTransform>();
                    if (srt == null) continue;
                    srt.GetWorldCorners(_panelCorners);
                    for (int c = 0; c < 4; c++)
                    {
                        if (_panelCorners[c].x < foundMin) foundMin = _panelCorners[c].x;
                    }
                }
                if (foundMin < float.MaxValue)
                {
                    minRadialX = foundMin;
                }
            }

            // Leave generous clearance left of radial slots AND "Right Hand" / "Правая рука" labels at 1280x800 (16:10)
            float leftMargin = 14f * scale;
            float rightLimitX = Mathf.Min(minRadialX - 48f * scale, Screen.width * 0.275f);
            float maxAvailScreenW = Mathf.Max(160f * scale, rightLimitX - leftMargin);
            float maxUnscaledW = Mathf.Min(_origDescWidth, maxAvailScreenW / Mathf.Max(0.1f, scale));

            _descNameText.rectTransform.sizeDelta = new Vector2(maxUnscaledW, _descNameText.rectTransform.sizeDelta.y);
            _descBodyText.rectTransform.sizeDelta = new Vector2(maxUnscaledW, _descBodyText.rectTransform.sizeDelta.y);

            _descNameText.text = info.itemName;
            _descBodyText.text = info.itemDesc;
            _descNameText.ForceMeshUpdate();
            _descBodyText.ForceMeshUpdate();

            float nameBgW = Mathf.Min(_descNameText.preferredWidth + 8f, maxUnscaledW);
            float nameBgH = Mathf.Max(_origNameBgHeight, _descNameText.preferredHeight + 8f);
            _descNameBg.sizeDelta = new Vector2(nameBgW, nameBgH);

            float extraNameH = Mathf.Max(0f, nameBgH - _origNameBgHeight);
            _descBodyBg.anchoredPosition = _origBodyBgPos + Vector2.down * extraNameH;
            _descBodyBg.sizeDelta = new Vector2(
                Mathf.Min(_descBodyText.preferredWidth + 8f, maxUnscaledW),
                _descBodyText.preferredHeight + 8f
            );

            float panelH = (nameBgH + _descBodyBg.sizeDelta.y) * scale;

            // Anchor near left edge and center vertically between upper-left hand slot and bottom-left HUD icons
            float leftX = leftMargin;
            float desiredTopY = Screen.height * 0.52f + panelH * 0.5f;
            float minTopY = panelH + 130f * scale;
            float maxTopY = Mathf.Max(minTopY, Screen.height - 80f * scale);
            float topY = Mathf.Clamp(desiredTopY, minTopY, maxTopY);

            _descPanelRect.anchoredPosition = new Vector2(leftX, topY);
        }

        public static void OnGUI()
        {
            if (!IsActive || _selectedButton == null) return;
            RectTransform rt = _selectedButton.GetComponent<RectTransform>();
            if (rt == null) return;

            Rect guiRect = UIOverlayHelper.GetGuiRect(rt, 4f);
            if (_grabActive && _grabItem != null)
            {
                float pulse = 0.7f + 0.3f * Mathf.Sin(Time.unscaledTime * 10f);
                Color grabColor = new Color(1f, 0.88f, 0.25f, pulse);
                UIOverlayHelper.DrawOutline(guiRect, grabColor, 3.5f);
                UIOverlayHelper.DrawOutline(new Rect(guiRect.x - 4f, guiRect.y - 4f, guiRect.width + 8f, guiRect.height + 8f), Color.white, 1.5f);

                Vector2 pos = _grabUsedRightStick
                    ? CursorAimController.VirtualCursorPos
                    : UIOverlayHelper.GetScreenCenter(rt);
                string itemName = UIOverlayHelper.GetMaskedItemName(_grabItem);
                UIOverlayHelper.DrawBadge(new Vector2(pos.x, pos.y + 38f), $"Move: {itemName}", new Color(0.1f, 0.1f, 0.12f, 0.9f), grabColor);
            }
            else
            {
                UIOverlayHelper.DrawOutline(guiRect, Color.white, 3f);
            }
        }
    }
}
