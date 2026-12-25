using System.Collections.Generic;
using CUSteamDeckMod.Haptics;
using CUSteamDeckMod.Input;
using UnityEngine;
using UnityEngine.UI;

namespace CUSteamDeckMod.UI
{
    /// <summary>
    /// Two-panel Steam Deck navigation for the trade menu:
    /// - Y toggles D-Pad focus between the Trader Shop panel (left) and Player Inventory wheel (right).
    /// - On Shop side: Up/Down scrolls visible category headers and item rows; Right enters the
    ///   vertical action button column (and extra Move button if active); Left returns; A clicks/buys
    ///   (with a double-press safety confirmation on Threaten).
    /// - On Inventory side: InventoryNavController handles radial wheel navigation while holding X
    ///   sells the selected item via TraderScript.GiveItem.
    /// - B steps out of a nested container first, otherwise closes tradeMenu cleanly.
    /// </summary>
    public static class TradeNavController
    {
        private enum TradeFocusSide
        {
            Shop,
            Inventory
        }

        private enum ShopSubFocus
        {
            ItemList,
            ActionColumn,
            ExtraButtons
        }

        private sealed class TraderRowEntry
        {
            public GameObject RowObject;
            public RectTransform RowRect;
            public Button ActionButton;
            public bool IsCategoryHeader;
        }

        private sealed class ActionButtonEntry
        {
            public Button Button;
            public RectTransform Rect;
            public bool IsThreaten;
        }

        private const float SellHoldDuration = 0.45f;
        private const float ThreatenConfirmWindow = 2.5f;
        private const string SellChargeChannel = "trade_sell_charge";

        private static readonly List<TraderRowEntry> _rows = new List<TraderRowEntry>();
        private static readonly List<ActionButtonEntry> _actionButtons = new List<ActionButtonEntry>();
        private static readonly List<ActionButtonEntry> _extraButtons = new List<ActionButtonEntry>();

        private static TradeFocusSide _focusSide = TradeFocusSide.Shop;
        private static ShopSubFocus _shopFocus = ShopSubFocus.ItemList;
        private static int _rowIndex;
        private static int _actionIndex;
        private static int _extraIndex;

        private static bool _wasOpen;
        private static bool _rowsDirty;
        private static bool _ignoreYWhileHeld;
        private static bool _ignoreAWhileHeld;
        private static TraderScript _trackedTrader;
        private static int _lastInventoryChildCount = -1;
        private static bool _lastMoveButtonActive;
        private static ScrollRect _cachedScrollRect;

        // Threaten safety confirmation
        private static bool _threatenArmed;
        private static float _threatenArmedTime;

        // Hold-X to sell state (Inventory side)
        private static bool _sellHolding;
        private static bool _sellTriggered;
        private static float _sellHoldElapsed;
        private static Item _sellTargetItem;

        // OnGUI styles
        private static GUIStyle _hintStyle;
        private static GUIStyle _badgeStyle;

        public static bool IsMenuOpen
        {
            get
            {
                PlayerCamera pc = PlayerCamera.main;
                if (pc == null || pc.body == null) return false;
                if (pc.tradeMenu == null || !pc.tradeMenu.activeSelf) return false;
                if (PauseHandler.paused || SettingsMenu.instance != null) return false;
                return true;
            }
        }

        public static bool IsActive
        {
            get
            {
                if (!IsMenuOpen) return false;
                if (LiquidTransfer.instance != null) return false;
                if (ScrollableText.textExists) return false;
                return true;
            }
        }

        public static bool IsInventoryFocused => IsMenuOpen && _focusSide == TradeFocusSide.Inventory;

        public static bool IsShopFocused => IsActive && _focusSide == TradeFocusSide.Shop;

        public static void Reset()
        {
            _rows.Clear();
            _actionButtons.Clear();
            _extraButtons.Clear();
            _focusSide = TradeFocusSide.Shop;
            _shopFocus = ShopSubFocus.ItemList;
            _rowIndex = 0;
            _actionIndex = 0;
            _extraIndex = 0;
            _wasOpen = false;
            _rowsDirty = false;
            _ignoreYWhileHeld = false;
            _ignoreAWhileHeld = false;
            _trackedTrader = null;
            _lastInventoryChildCount = -1;
            _lastMoveButtonActive = false;
            _cachedScrollRect = null;
            ClearThreatenArm();
            ClearSellHold();
        }

        private static void ClearThreatenArm()
        {
            _threatenArmed = false;
            _threatenArmedTime = 0f;
        }

        private static void ClearSellHold()
        {
            _sellHolding = false;
            _sellTriggered = false;
            _sellHoldElapsed = 0f;
            _sellTargetItem = null;
            HapticsController.ClearContinuous(SellChargeChannel);
        }

        public static bool TryConsumeCancelB()
        {
            if (!IsActive) return false;
            PlayerCamera pc = PlayerCamera.main;
            if (pc == null) return false;

            // Step back out of nested container before closing tradeMenu
            if (pc.containerMenu != null && pc.containerMenu.activeSelf)
            {
                pc.CloseContainer();
                pc.PlayUISound(PlayerCamera.UISoundType.Close);
                ClearSellHold();
                return true;
            }

            pc.ToggleTradeMenu();
            Reset();
            return true;
        }

        public static void Update()
        {
            if (!IsMenuOpen)
            {
                if (_wasOpen) Reset();
                return;
            }

            if (!IsActive)
            {
                ClearSellHold();
                return;
            }

            PlayerCamera pc = PlayerCamera.main;
            if (!_wasOpen)
            {
                _wasOpen = true;
                _focusSide = TradeFocusSide.Shop;
                _shopFocus = ShopSubFocus.ItemList;
                _rowIndex = 0;
                _actionIndex = 0;
                _extraIndex = 0;
                _rowsDirty = true;
                _ignoreYWhileHeld = GamepadInput.GetButton(GamepadButton.Y);
                _ignoreAWhileHeld = GamepadInput.GetButton(GamepadButton.A);
                _trackedTrader = pc.currentTrader;
                _cachedScrollRect = pc.traderInventory != null ? pc.traderInventory.GetComponentInParent<ScrollRect>() : null;
                ClearThreatenArm();
                ClearSellHold();
            }

            if (_ignoreYWhileHeld && !GamepadInput.GetButton(GamepadButton.Y))
            {
                _ignoreYWhileHeld = false;
            }
            if (_ignoreAWhileHeld && !GamepadInput.GetButton(GamepadButton.A))
            {
                _ignoreAWhileHeld = false;
            }

            // Expire Threaten double-press confirmation window
            if (_threatenArmed && Time.unscaledTime - _threatenArmedTime > ThreatenConfirmWindow)
            {
                ClearThreatenArm();
            }

            // Toggle focus side with Y
            if (!_ignoreYWhileHeld && GamepadInput.GetButtonDown(GamepadButton.Y))
            {
                _focusSide = (_focusSide == TradeFocusSide.Shop)
                    ? TradeFocusSide.Inventory
                    : TradeFocusSide.Shop;
                ClearThreatenArm();
                ClearSellHold();
                pc.PlayUISound(PlayerCamera.UISoundType.MiniClick);
                HapticsController.PlayMicroTick(0.07f, 0.24f, 0.020f, tag: "trade_switch");
                return;
            }

            RefreshCacheIfNeeded(pc);

            if (_focusSide == TradeFocusSide.Shop)
            {
                ClearSellHold();
                UpdateShopSide(pc);
            }
            else
            {
                ClearThreatenArm();
                UpdateInventorySellHold(pc);
            }
        }

        private static void RefreshCacheIfNeeded(PlayerCamera pc)
        {
            int childCount = pc.traderInventory != null ? pc.traderInventory.childCount : -1;
            bool moveActive = pc.traderMoveButon != null && pc.traderMoveButon.activeInHierarchy;

            if (!_rowsDirty &&
                pc.currentTrader == _trackedTrader &&
                childCount == _lastInventoryChildCount &&
                moveActive == _lastMoveButtonActive &&
                !HasDestroyedRow())
            {
                return;
            }

            _trackedTrader = pc.currentTrader;
            _lastInventoryChildCount = childCount;
            _lastMoveButtonActive = moveActive;
            _rowsDirty = false;

            RebuildRows(pc);
            RebuildActionButtons(pc);

            if (_rows.Count > 0) _rowIndex = Mathf.Clamp(_rowIndex, 0, _rows.Count - 1);
            else _rowIndex = 0;

            if (_actionButtons.Count > 0) _actionIndex = Mathf.Clamp(_actionIndex, 0, _actionButtons.Count - 1);
            else _actionIndex = 0;

            if (_extraButtons.Count > 0) _extraIndex = Mathf.Clamp(_extraIndex, 0, _extraButtons.Count - 1);
            else _extraIndex = 0;

            if (_shopFocus == ShopSubFocus.ExtraButtons && _extraButtons.Count == 0)
            {
                _shopFocus = _actionButtons.Count > 0 ? ShopSubFocus.ActionColumn : ShopSubFocus.ItemList;
            }
            if (_shopFocus == ShopSubFocus.ActionColumn && _actionButtons.Count == 0)
            {
                _shopFocus = ShopSubFocus.ItemList;
            }
        }

        private static bool HasDestroyedRow()
        {
            for (int i = 0; i < _rows.Count; i++)
            {
                if (_rows[i].RowObject == null) return true;
            }
            return false;
        }

        private static void RebuildRows(PlayerCamera pc)
        {
            _rows.Clear();
            if (pc.traderInventory == null) return;

            for (int i = 0; i < pc.traderInventory.childCount; i++)
            {
                Transform child = pc.traderInventory.GetChild(i);
                if (child == null || !child.gameObject.activeInHierarchy) continue;

                RectTransform rt = child.GetComponent<RectTransform>();
                if (rt == null) continue;

                // Category header (Special/TraderInvSplit): child(1) has the toggle Button
                // Item row (Special/TraderItemPanel): child(6) has the buy bag Button
                if (child.childCount >= 7)
                {
                    Button buyBtn = child.GetChild(6).GetComponent<Button>();
                    if (buyBtn != null)
                    {
                        _rows.Add(new TraderRowEntry
                        {
                            RowObject = child.gameObject,
                            RowRect = rt,
                            ActionButton = buyBtn,
                            IsCategoryHeader = false
                        });
                        continue;
                    }
                }

                if (child.childCount >= 2)
                {
                    Button catBtn = child.GetChild(1).GetComponent<Button>();
                    if (catBtn != null)
                    {
                        _rows.Add(new TraderRowEntry
                        {
                            RowObject = child.gameObject,
                            RowRect = rt,
                            ActionButton = catBtn,
                            IsCategoryHeader = true
                        });
                    }
                }
            }
        }

        private static void RebuildActionButtons(PlayerCamera pc)
        {
            _actionButtons.Clear();
            _extraButtons.Clear();
            if (pc.tradeMenu == null) return;

            HashSet<Button> seen = new HashSet<Button>();
            Button[] allButtons = pc.tradeMenu.GetComponentsInChildren<Button>(false);

            float columnRefX = float.NaN;
            if (pc.tradeHaggleButton != null && pc.tradeHaggleButton.gameObject.activeInHierarchy)
            {
                columnRefX = UIOverlayHelper.GetScreenCenter(pc.tradeHaggleButton.GetComponent<RectTransform>()).x;
            }
            else if (pc.tradeSleepButton != null && pc.tradeSleepButton.gameObject.activeInHierarchy)
            {
                columnRefX = UIOverlayHelper.GetScreenCenter(pc.tradeSleepButton.GetComponent<RectTransform>()).x;
            }

            Button moveBtn = pc.traderMoveButon != null && pc.traderMoveButon.activeInHierarchy
                ? pc.traderMoveButon.GetComponent<Button>()
                : null;

            for (int i = 0; i < allButtons.Length; i++)
            {
                Button b = allButtons[i];
                if (b == null || !b.gameObject.activeInHierarchy || !seen.Add(b)) continue;

                // Exclude trader inventory list buttons, radial/container buttons, and container close button
                if (pc.traderInventory != null && b.transform.IsChildOf(pc.traderInventory)) continue;
                if (pc.radialMenu != null && b.transform.IsChildOf(pc.radialMenu)) continue;
                if (pc.containerMenu != null && b.transform.IsChildOf(pc.containerMenu.transform)) continue;
                if (pc.traderContainerClose != null && b.gameObject == pc.traderContainerClose) continue;

                RectTransform rt = b.GetComponent<RectTransform>();
                if (rt == null) continue;

                bool isKnownColumnBtn =
                    b == pc.tradeHaggleButton ||
                    b == pc.tradeHugButton ||
                    b == pc.tradeThreatenButton ||
                    b == pc.tradeSleepButton ||
                    HasPersistentMethod(b, "ToggleTradeMenu");

                bool isMoveBtn = (moveBtn != null && b == moveBtn) || HasPersistentMethod(b, "TraderTryMove");

                ActionButtonEntry entry = new ActionButtonEntry
                {
                    Button = b,
                    Rect = rt,
                    IsThreaten = (b == pc.tradeThreatenButton)
                };

                if (isKnownColumnBtn)
                {
                    _actionButtons.Add(entry);
                }
                else if (isMoveBtn)
                {
                    _extraButtons.Add(entry);
                }
                else if (!float.IsNaN(columnRefX))
                {
                    float bx = UIOverlayHelper.GetScreenCenter(rt).x;
                    if (Mathf.Abs(bx - columnRefX) <= 45f)
                    {
                        _actionButtons.Add(entry);
                    }
                    else
                    {
                        _extraButtons.Add(entry);
                    }
                }
            }

            // Sort vertical action column top-to-bottom by screen Y (higher screen Y = closer to top)
            _actionButtons.Sort((a, b) =>
                UIOverlayHelper.GetScreenCenter(b.Rect).y.CompareTo(UIOverlayHelper.GetScreenCenter(a.Rect).y));
            _extraButtons.Sort((a, b) =>
                UIOverlayHelper.GetScreenCenter(b.Rect).y.CompareTo(UIOverlayHelper.GetScreenCenter(a.Rect).y));
        }

        private static bool HasPersistentMethod(Button btn, string methodName)
        {
            int count = btn.onClick.GetPersistentEventCount();
            for (int i = 0; i < count; i++)
            {
                if (btn.onClick.GetPersistentMethodName(i) == methodName) return true;
            }
            return false;
        }

        private static void UpdateShopSide(PlayerCamera pc)
        {
            switch (_shopFocus)
            {
                case ShopSubFocus.ItemList:
                    UpdateItemListFocus(pc);
                    break;
                case ShopSubFocus.ActionColumn:
                    UpdateActionColumnFocus(pc);
                    break;
                case ShopSubFocus.ExtraButtons:
                    UpdateExtraButtonsFocus(pc);
                    break;
            }
        }

        private static void UpdateItemListFocus(PlayerCamera pc)
        {
            if (GamepadInput.GetDPadStep(GamepadButton.DPadUp) && _rows.Count > 0)
            {
                _rowIndex = (_rowIndex - 1 + _rows.Count) % _rows.Count;
                EnsureRowVisible(_rows[_rowIndex]);
                PlayNavTick(pc);
            }
            else if (GamepadInput.GetDPadStep(GamepadButton.DPadDown) && _rows.Count > 0)
            {
                _rowIndex = (_rowIndex + 1) % _rows.Count;
                EnsureRowVisible(_rows[_rowIndex]);
                PlayNavTick(pc);
            }
            else if (GamepadInput.GetDPadStep(GamepadButton.DPadRight) && _actionButtons.Count > 0)
            {
                _shopFocus = ShopSubFocus.ActionColumn;
                ClearThreatenArm();
                PlayNavTick(pc);
            }

            if (!_ignoreAWhileHeld && GamepadInput.GetButtonDown(GamepadButton.A) && _rows.Count > 0)
            {
                ActivateTraderRow(pc, _rows[_rowIndex]);
            }
        }

        private static void UpdateActionColumnFocus(PlayerCamera pc)
        {
            if (_actionButtons.Count == 0)
            {
                _shopFocus = ShopSubFocus.ItemList;
                return;
            }

            if (GamepadInput.GetDPadStep(GamepadButton.DPadUp))
            {
                _actionIndex = (_actionIndex - 1 + _actionButtons.Count) % _actionButtons.Count;
                ClearThreatenArm();
                PlayNavTick(pc);
            }
            else if (GamepadInput.GetDPadStep(GamepadButton.DPadDown))
            {
                _actionIndex = (_actionIndex + 1) % _actionButtons.Count;
                ClearThreatenArm();
                PlayNavTick(pc);
            }
            else if (GamepadInput.GetDPadStep(GamepadButton.DPadLeft))
            {
                _shopFocus = ShopSubFocus.ItemList;
                ClearThreatenArm();
                PlayNavTick(pc);
            }
            else if (GamepadInput.GetDPadStep(GamepadButton.DPadRight) && _extraButtons.Count > 0)
            {
                _shopFocus = ShopSubFocus.ExtraButtons;
                ClearThreatenArm();
                PlayNavTick(pc);
            }

            if (!_ignoreAWhileHeld && GamepadInput.GetButtonDown(GamepadButton.A))
            {
                ActivateActionButton(pc, _actionButtons[_actionIndex]);
            }
        }

        private static void UpdateExtraButtonsFocus(PlayerCamera pc)
        {
            if (_extraButtons.Count == 0)
            {
                _shopFocus = _actionButtons.Count > 0 ? ShopSubFocus.ActionColumn : ShopSubFocus.ItemList;
                return;
            }

            if (GamepadInput.GetDPadStep(GamepadButton.DPadUp))
            {
                _extraIndex = (_extraIndex - 1 + _extraButtons.Count) % _extraButtons.Count;
                PlayNavTick(pc);
            }
            else if (GamepadInput.GetDPadStep(GamepadButton.DPadDown))
            {
                _extraIndex = (_extraIndex + 1) % _extraButtons.Count;
                PlayNavTick(pc);
            }
            else if (GamepadInput.GetDPadStep(GamepadButton.DPadLeft))
            {
                _shopFocus = _actionButtons.Count > 0 ? ShopSubFocus.ActionColumn : ShopSubFocus.ItemList;
                PlayNavTick(pc);
            }

            if (!_ignoreAWhileHeld && GamepadInput.GetButtonDown(GamepadButton.A))
            {
                ActivateActionButton(pc, _extraButtons[_extraIndex]);
            }
        }

        private static void ActivateTraderRow(PlayerCamera pc, TraderRowEntry row)
        {
            if (row == null || row.ActionButton == null) return;

            if (row.IsCategoryHeader)
            {
                row.ActionButton.onClick.Invoke();
                _rowsDirty = true;
                PlayNavTick(pc);
                return;
            }

            TraderScript trader = pc.currentTrader;
            if (trader == null) return;

            int prevCount = trader.items != null ? trader.items.Count : 0;
            int prevValue = trader.valueGiven;

            row.ActionButton.onClick.Invoke();
            _rowsDirty = true;

            int nextCount = trader.items != null ? trader.items.Count : 0;
            int nextValue = trader.valueGiven;

            if (nextCount < prevCount || nextValue < prevValue)
            {
                PlaySuccessHaptic();
            }
            else
            {
                PlayFailHaptic();
            }
        }

        private static void ActivateActionButton(PlayerCamera pc, ActionButtonEntry entry)
        {
            if (entry == null || entry.Button == null) return;

            if (!entry.Button.interactable)
            {
                pc.PlayUISound(PlayerCamera.UISoundType.Deny);
                PlayFailHaptic();
                return;
            }

            // Safety double-press confirmation on the knife / Threaten button
            if (entry.IsThreaten)
            {
                if (!_threatenArmed)
                {
                    _threatenArmed = true;
                    _threatenArmedTime = Time.unscaledTime;
                    pc.PlayUISound(PlayerCamera.UISoundType.MiniClick);
                    HapticsController.PlayMicroTick(0.08f, 0.25f, 0.022f, tag: "trade_warn");
                    return;
                }
                ClearThreatenArm();
            }

            entry.Button.onClick.Invoke();
            _rowsDirty = true;
            PlaySuccessHaptic();
        }

        private static void UpdateInventorySellHold(PlayerCamera pc)
        {
            Item selectedItem = InventoryNavController.GetSelectedItem();

            if (GamepadInput.GetButtonDown(GamepadButton.X))
            {
                if (selectedItem != null)
                {
                    _sellHolding = true;
                    _sellTriggered = false;
                    _sellHoldElapsed = 0f;
                    _sellTargetItem = selectedItem;
                }
                return;
            }

            if (!_sellHolding) return;

            if (!GamepadInput.GetButton(GamepadButton.X))
            {
                ClearSellHold();
                return;
            }

            if (_sellTriggered) return;

            if (selectedItem == null || selectedItem != _sellTargetItem)
            {
                ClearSellHold();
                return;
            }

            _sellHoldElapsed += Time.unscaledDeltaTime;
            float progress = Mathf.Clamp01(_sellHoldElapsed / SellHoldDuration);
            HapticsController.SetContinuous(
                SellChargeChannel,
                Mathf.Lerp(0.02f, 0.08f, progress),
                Mathf.Lerp(0.06f, 0.20f, progress)
            );

            if (_sellHoldElapsed >= SellHoldDuration)
            {
                HapticsController.ClearContinuous(SellChargeChannel);
                _sellTriggered = true;
                TrySellItem(pc, pc.currentTrader, _sellTargetItem);
                _sellTargetItem = null;
            }
        }

        private static void TrySellItem(PlayerCamera pc, TraderScript trader, Item item)
        {
            if (pc == null || pc.body == null || trader == null || item == null) return;

            // Non-empty container: call GiveItem so the game displays its alert without detaching
            if (item.TryGetComponent(out Container cont) && cont.GetHoldingWeight() > 0f)
            {
                trader.GiveItem(item);
                pc.PlayUISound(PlayerCamera.UISoundType.Deny);
                PlayFailHaptic();
                return;
            }

            if (item.Stats.GetValue(item) <= 0 || item.GetComponent<BoughtItem>() != null)
            {
                pc.PlayUISound(PlayerCamera.UISoundType.Deny);
                PlayFailHaptic();
                return;
            }

            if (trader.totalValueGiven >= TraderScript.MAX_VALUE_GIVEN)
            {
                trader.GiveItem(item);
                pc.PlayUISound(PlayerCamera.UISoundType.Deny);
                PlayFailHaptic();
                return;
            }

            int prevValue = trader.valueGiven;
            int prevTotal = trader.totalValueGiven;

            // Detach cleanly before GiveItem destroys item.gameObject
            if (item.TryGetParentContainer(out Container parentCont))
            {
                parentCont.UnloadItem(item);
            }
            if (pc.body.HoldingItem(item))
            {
                pc.body.DropItem(item);
            }
            if (item.Stats.wearable && pc.body.HasWearable(item))
            {
                pc.body.DropWearable(item);
            }

            trader.GiveItem(item);
            pc.UpdateWearables();
            if (pc.containerMenu != null && pc.containerMenu.activeSelf)
            {
                pc.RepopulateContainer();
            }

            if (trader.valueGiven > prevValue || trader.totalValueGiven > prevTotal)
            {
                pc.PlayUISound(PlayerCamera.UISoundType.Click);
                PlaySuccessHaptic();
                _rowsDirty = true;
            }
            else
            {
                pc.PlayUISound(PlayerCamera.UISoundType.Deny);
                PlayFailHaptic();
            }
        }

        private static void EnsureRowVisible(TraderRowEntry row)
        {
            if (row == null || row.RowRect == null) return;
            if (_cachedScrollRect == null)
            {
                PlayerCamera pc = PlayerCamera.main;
                _cachedScrollRect = pc?.traderInventory?.GetComponentInParent<ScrollRect>();
            }
            ScrollRect sr = _cachedScrollRect;
            if (sr == null || sr.content == null || sr.viewport == null) return;

            float contentH = sr.content.rect.height;
            float viewportH = sr.viewport.rect.height;
            if (contentH <= viewportH)
            {
                sr.verticalNormalizedPosition = 1f;
                return;
            }

            RectTransform rt = row.RowRect;
            float rowH = rt.rect.height;
            float rowTop = -rt.anchoredPosition.y - (1f - rt.pivot.y) * rowH;
            float rowBottom = rowTop + rowH;

            float maxScroll = contentH - viewportH;
            float currentScroll = (1f - sr.verticalNormalizedPosition) * maxScroll;

            if (rowTop < currentScroll)
            {
                currentScroll = rowTop;
            }
            else if (rowBottom > currentScroll + viewportH)
            {
                currentScroll = rowBottom - viewportH;
            }

            sr.verticalNormalizedPosition = 1f - Mathf.Clamp01(currentScroll / maxScroll);
        }

        private static void PlayNavTick(PlayerCamera pc)
        {
            pc?.PlayUISound(PlayerCamera.UISoundType.MiniClick);
            HapticsController.PlayMicroTick(0.04f, 0.14f, 0.014f, tag: "trade_nav");
        }

        private static void PlaySuccessHaptic()
        {
            HapticsController.PlayCrispTap(0.28f, 0.55f, 0.045f, tag: "trade_ok");
        }

        private static void PlayFailHaptic()
        {
            HapticsController.PlayPulse(0.26f, 0.12f, 0.032f, HapticEnvelope.SharpDecay, tag: "trade_fail_1", replaceExisting: true);
            HapticsController.PlayPulse(0.22f, 0.10f, 0.036f, HapticEnvelope.SharpDecay, tag: "trade_fail_2", replaceExisting: true, delaySeconds: 0.068f);
        }

        private static void EnsureStyles()
        {
            if (_hintStyle == null)
            {
                _hintStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 14,
                    fontStyle = FontStyle.Bold,
                    wordWrap = false,
                    padding = new RectOffset(8, 8, 3, 3)
                };
            }
            if (_badgeStyle == null)
            {
                _badgeStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 12,
                    fontStyle = FontStyle.Bold,
                    wordWrap = false,
                    padding = new RectOffset(5, 5, 1, 1)
                };
            }
        }

        public static void OnGUI()
        {
            if (!IsActive) return;
            EnsureStyles();

            // 1. Top-right active focus badge & minimal control hint
            bool shopSide = (_focusSide == TradeFocusSide.Shop);
            string sideLabel = shopSide ? "SHOP" : "INVENTORY";
            string hintText = shopSide
                ? "[Y] Switch: Inventory   [A] Select / Buy   [B] Exit"
                : "[Y] Switch: Shop   [Hold X] Sell";

            Color accent = shopSide ? new Color(0.95f, 0.72f, 0.22f, 1f) : new Color(0.35f, 0.90f, 0.65f, 1f);
            Color darkBg = new Color(0.05f, 0.06f, 0.08f, 0.92f);

            GUIContent hintContent = new GUIContent(hintText);
            GUIContent sideContent = new GUIContent(sideLabel);
            Vector2 hintSize = _hintStyle.CalcSize(hintContent);
            Vector2 sideSize = _badgeStyle.CalcSize(sideContent);
            float totalW = Mathf.Round(sideSize.x + 8f + hintSize.x + 12f);
            float barH = 28f;
            float rightMargin = 14f;
            float topMargin = 12f;
            Rect barRect = new Rect(Mathf.Round(Screen.width - rightMargin - totalW), topMargin, totalW, barH);

            UIOverlayHelper.DrawSolidRect(barRect, darkBg);
            UIOverlayHelper.DrawPixelOutline(barRect, accent, 1f, shadow: true);

            Rect sideRect = new Rect(barRect.x + 5f, barRect.y + 4f, Mathf.Round(sideSize.x + 4f), barH - 8f);
            UIOverlayHelper.DrawSolidRect(sideRect, accent);
            _badgeStyle.normal.textColor = new Color(0.05f, 0.06f, 0.08f, 1f);
            GUI.Label(sideRect, sideContent, _badgeStyle);

            _hintStyle.normal.textColor = Color.white;
            GUI.Label(new Rect(sideRect.xMax + 4f, barRect.y, hintSize.x + 4f, barH), hintContent, _hintStyle);

            // 2. Highlight on active side
            if (shopSide)
            {
                DrawShopHighlight();
            }
            else if (_sellHolding && !_sellTriggered && _sellTargetItem != null)
            {
                DrawSellHoldProgress();
            }
        }

        private static void DrawShopHighlight()
        {
            if (_shopFocus == ShopSubFocus.ItemList)
            {
                if (_rowIndex < 0 || _rowIndex >= _rows.Count) return;
                TraderRowEntry row = _rows[_rowIndex];
                if (row.RowObject == null || row.RowRect == null) return;

                Rect r = UIOverlayHelper.GetGuiRect(row.RowRect, 2f);
                UIOverlayHelper.DrawOutline(r, Color.white, 2.5f);
                UIOverlayHelper.DrawSolidRect(new Rect(r.x, r.y, 5f, r.height), Color.white);
            }
            else if (_shopFocus == ShopSubFocus.ActionColumn)
            {
                if (_actionIndex < 0 || _actionIndex >= _actionButtons.Count) return;
                ActionButtonEntry entry = _actionButtons[_actionIndex];
                if (entry.Button == null || entry.Rect == null) return;

                Rect r = UIOverlayHelper.GetGuiRect(entry.Rect, 3f);
                if (entry.IsThreaten && _threatenArmed)
                {
                    Color warn = new Color(1f, 0.35f, 0.25f, 1f);
                    UIOverlayHelper.DrawOutline(r, warn, 3f);
                    UIOverlayHelper.DrawBadge(new Vector2(r.center.x, Screen.height - r.y + 14f), "[A x2]!", new Color(0.22f, 0.05f, 0.05f, 0.94f), warn);
                }
                else
                {
                    Color outline = entry.Button.interactable ? Color.white : new Color(0.65f, 0.65f, 0.65f, 0.8f);
                    UIOverlayHelper.DrawOutline(r, outline, 3f);
                }
            }
            else if (_shopFocus == ShopSubFocus.ExtraButtons)
            {
                if (_extraIndex < 0 || _extraIndex >= _extraButtons.Count) return;
                ActionButtonEntry entry = _extraButtons[_extraIndex];
                if (entry.Button == null || entry.Rect == null) return;

                Rect r = UIOverlayHelper.GetGuiRect(entry.Rect, 3f);
                Color outline = entry.Button.interactable ? Color.white : new Color(0.65f, 0.65f, 0.65f, 0.8f);
                UIOverlayHelper.DrawOutline(r, outline, 3f);
            }
        }

        private static void DrawSellHoldProgress()
        {
            RectTransform rt = InventoryNavController.GetSelectedRectTransform();
            if (rt == null) return;

            Rect slotRect = UIOverlayHelper.GetGuiRect(rt, 4f);
            float progress = Mathf.Clamp01(_sellHoldElapsed / SellHoldDuration);
            float barW = Mathf.Max(78f, slotRect.width);
            float barH = 12f;
            float x = Mathf.Round(slotRect.center.x - barW * 0.5f);
            float y = Mathf.Round(slotRect.yMax + 6f);
            if (y + barH > Screen.height - 6f)
            {
                y = Mathf.Round(slotRect.y - barH - 6f);
            }

            Rect bg = new Rect(x, y, barW, barH);
            UIOverlayHelper.DrawSolidRect(bg, new Color(0.06f, 0.07f, 0.09f, 0.94f));
            UIOverlayHelper.DrawSolidRect(new Rect(bg.x + 1f, bg.y + 1f, (bg.width - 2f) * progress, bg.height - 2f), new Color(0.95f, 0.72f, 0.22f, 1f));
            UIOverlayHelper.DrawPixelOutline(bg, Color.white, 1f, shadow: true);
        }
    }
}
