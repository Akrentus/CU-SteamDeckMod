using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using CUSteamDeckMod.Input;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CUSteamDeckMod.UI
{
    /// <summary>
    /// Crafting menu (Menu button) D-Pad navigation:
    /// - Up/Down browses recipe list (auto-scrolling ScrollRect) and moves up into the search field.
    /// - Left/Right switches category tabs and moves focus to the Craft button.
    /// - White outline/bar highlights the active recipe, search field, category tab, or Craft button.
    /// - A on the search field focuses the TMP_InputField and opens Steam Deck's floating OSK.
    /// - A or LT confirms crafting on recipes / Craft button.
    /// </summary>
    public static class CraftingNavController
    {
        private enum CraftFocus
        {
            SearchField,
            RecipeList,
            CategoryTabs,
            CraftButton
        }

        private const float SearchFocusGraceSeconds = 0.25f;

        private static readonly FieldInfo _recipeObjectsField =
            AccessTools.Field(typeof(PlayerCamera), "recipeObjects");

        private static readonly FieldInfo _selectedCategoryField =
            AccessTools.Field(typeof(PlayerCamera), "selectedRecipeCategory");

        private static readonly FieldInfo _steamInitializedField =
            AccessTools.Field(typeof(SteamManager), "initialized");

        private static CraftFocus _focus = CraftFocus.RecipeList;
        private static int _recipeIndex;
        private static int _categoryIndex;
        private static bool _wasOpen;
        private static Button _cachedCraftButton;

        // Search input / Steam Deck OSK state
        private static bool _searchEditRequested;
        private static bool _steamOskOpen;
        private static bool _sawFieldFocused;
        private static bool _wasTypingInSearch;
        private static bool _suppressNavOneFrame;
        private static float _searchOpenTime;

        private static bool IsCraftingOpen
        {
            get
            {
                PlayerCamera pc = PlayerCamera.main;
                if (pc == null || pc.body == null) return false;
                if (pc.craftingPanel == null || !pc.craftingPanel.activeSelf) return false;
                if (PauseHandler.paused || SettingsMenu.instance != null) return false;
                return true;
            }
        }

        public static bool IsTypingInSearch
        {
            get
            {
                if (!IsCraftingOpen) return false;
                PlayerCamera pc = PlayerCamera.main;
                if (pc.recipeFilterField != null && pc.recipeFilterField.isFocused) return true;
                if (_steamOskOpen) return true;
                if (_searchEditRequested && !_sawFieldFocused && (Time.unscaledTime - _searchOpenTime) < SearchFocusGraceSeconds)
                {
                    return true;
                }
                return false;
            }
        }

        public static bool IsActive
        {
            get
            {
                return IsCraftingOpen && !IsTypingInSearch;
            }
        }

        public static void Reset()
        {
            if (_steamOskOpen)
            {
                SafeDismissOsk();
            }
            _focus = CraftFocus.RecipeList;
            _recipeIndex = 0;
            _categoryIndex = 0;
            _wasOpen = false;
            _cachedCraftButton = null;
            ClearSearchEditState();
        }

        private static void ClearSearchEditState()
        {
            _searchEditRequested = false;
            _steamOskOpen = false;
            _sawFieldFocused = false;
            _wasTypingInSearch = false;
            _suppressNavOneFrame = false;
            _searchOpenTime = 0f;
        }

        public static bool TryConsumeCancelB()
        {
            if (!IsTypingInSearch) return false;

            PlayerCamera pc = PlayerCamera.main;
            ExitSearchEdit(pc, dismissOsk: true);
            _suppressNavOneFrame = true;
            return true;
        }

        private static bool IsSearchFieldAvailable(PlayerCamera pc)
        {
            return pc != null
                && pc.recipeFilterField != null
                && pc.recipeFilterField.gameObject.activeInHierarchy
                && pc.recipeFilterField.interactable;
        }

        public static void Update()
        {
            if (!IsCraftingOpen)
            {
                if (_wasOpen || _steamOskOpen || _searchEditRequested) Reset();
                return;
            }

            PlayerCamera pc = PlayerCamera.main;
            if (!_wasOpen)
            {
                _wasOpen = true;
                _focus = CraftFocus.RecipeList;
                _recipeIndex = 0;
                _cachedCraftButton = FindDoCraftButton(pc);
            }

            bool fieldFocused = pc.recipeFilterField != null && pc.recipeFilterField.isFocused;
            if (fieldFocused)
            {
                _sawFieldFocused = true;
            }

            // If user opened search via A/OSK and then unfocused the field (e.g. Enter on OSK or clicked away),
            // dismiss OSK and restore D-Pad navigation cleanly.
            if (_searchEditRequested && _sawFieldFocused && !fieldFocused)
            {
                ExitSearchEdit(pc, dismissOsk: _steamOskOpen);
                _suppressNavOneFrame = true;
            }

            bool typing = IsTypingInSearch;
            if (typing)
            {
                _wasTypingInSearch = true;
                // Keep Steam Deck OSK callback registered/polled via SteamManager while typing;
                // isolate all D-Pad / A / X / Y crafting actions until typing finishes.
                return;
            }

            if (_wasTypingInSearch)
            {
                _wasTypingInSearch = false;
                _searchEditRequested = false;
                _sawFieldFocused = false;
                if (IsSearchFieldAvailable(pc))
                {
                    _focus = CraftFocus.SearchField;
                }
                _recipeIndex = 0;
                // Swallow inputs on the exact frame typing exits (e.g., OSK confirm/Enter/A)
                return;
            }

            if (_suppressNavOneFrame)
            {
                _suppressNavOneFrame = false;
                return;
            }

            SyncCategoryIndex(pc);

            List<GameObject> recipes = GetRecipeObjects(pc);
            if (recipes.Count > 0)
            {
                _recipeIndex = Mathf.Clamp(_recipeIndex, 0, recipes.Count - 1);
            }
            else
            {
                _recipeIndex = 0;
            }

            int catCount = pc.recipeCategorySelectImages != null ? pc.recipeCategorySelectImages.Length : 0;

            switch (_focus)
            {
                case CraftFocus.SearchField:
                    UpdateSearchFieldFocus(pc, recipes, catCount);
                    break;
                case CraftFocus.RecipeList:
                    UpdateRecipeListFocus(pc, recipes, catCount);
                    break;
                case CraftFocus.CategoryTabs:
                    UpdateCategoryFocus(pc, recipes, catCount);
                    break;
                case CraftFocus.CraftButton:
                    UpdateCraftButtonFocus(pc, recipes);
                    break;
            }
        }

        private static void UpdateSearchFieldFocus(PlayerCamera pc, List<GameObject> recipes, int catCount)
        {
            if (!IsSearchFieldAvailable(pc))
            {
                _focus = CraftFocus.RecipeList;
                return;
            }

            if (GamepadInput.GetDPadStep(GamepadButton.DPadDown))
            {
                _focus = CraftFocus.RecipeList;
                _recipeIndex = 0;
                if (recipes.Count > 0)
                {
                    SelectRecipeAt(pc, recipes, 0);
                }
                else
                {
                    pc.PlayUISound(PlayerCamera.UISoundType.MiniClick);
                }
            }
            else if (GamepadInput.GetDPadStep(GamepadButton.DPadLeft) && catCount > 0)
            {
                _focus = CraftFocus.CategoryTabs;
                pc.PlayUISound(PlayerCamera.UISoundType.MiniClick);
            }
            else if (GamepadInput.GetDPadStep(GamepadButton.DPadRight))
            {
                if (_cachedCraftButton == null) _cachedCraftButton = FindDoCraftButton(pc);
                if (_cachedCraftButton != null)
                {
                    _focus = CraftFocus.CraftButton;
                    pc.PlayUISound(PlayerCamera.UISoundType.MiniClick);
                }
            }

            if (GamepadInput.GetButtonDown(GamepadButton.A))
            {
                BeginSearchEdit(pc);
            }
        }

        private static void BeginSearchEdit(PlayerCamera pc)
        {
            TMP_InputField field = pc.recipeFilterField;
            if (field == null || !field.gameObject.activeInHierarchy || !field.interactable) return;

            _searchEditRequested = true;
            _searchOpenTime = Time.unscaledTime;
            _sawFieldFocused = false;
            _wasTypingInSearch = true;

            if (EventSystem.current != null)
            {
                EventSystem.current.SetSelectedGameObject(field.gameObject, new BaseEventData(EventSystem.current));
            }
            field.Select();
            field.ActivateInputField();

            // Place caret at end so typing appends to any existing filter text
            int len = field.text != null ? field.text.Length : 0;
            field.caretPosition = len;
            field.selectionAnchorPosition = len;
            field.selectionFocusPosition = len;
            field.ForceLabelUpdate();

            if (field.isFocused)
            {
                _sawFieldFocused = true;
            }

            // Open Steam Deck native floating on-screen keyboard if Steamworks is initialized
            _steamOskOpen = false;
            if (IsSteamInitialized())
            {
                Rect guiRect = UIOverlayHelper.GetGuiRect(field.GetComponent<RectTransform>(), 0f);
                _steamOskOpen = SafeShowOskSingleLine(
                    Mathf.RoundToInt(guiRect.x),
                    Mathf.RoundToInt(guiRect.y),
                    Mathf.RoundToInt(guiRect.width),
                    Mathf.RoundToInt(guiRect.height)
                );
            }

            pc.PlayUISound(PlayerCamera.UISoundType.Click);
        }

        private static void ExitSearchEdit(PlayerCamera pc, bool dismissOsk)
        {
            if (dismissOsk)
            {
                SafeDismissOsk();
            }

            _steamOskOpen = false;
            _searchEditRequested = false;
            _sawFieldFocused = false;
            _wasTypingInSearch = false;

            if (pc != null && pc.recipeFilterField != null)
            {
                TMP_InputField field = pc.recipeFilterField;
                if (field.isFocused)
                {
                    field.DeactivateInputField();
                }
                if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject == field.gameObject)
                {
                    EventSystem.current.SetSelectedGameObject(null);
                }
                if (IsSearchFieldAvailable(pc))
                {
                    _focus = CraftFocus.SearchField;
                }
            }
        }

        private static void OnSteamOskDismissed()
        {
            if (!_steamOskOpen) return;
            PlayerCamera pc = PlayerCamera.main;
            ExitSearchEdit(pc, dismissOsk: false);
            _suppressNavOneFrame = true;
        }

        private static bool _loggedOskUnavailable;

        private static bool SafeShowOskSingleLine(int x, int y, int width, int height)
        {
            try
            {
                return SteamOskBridge.TryShowSingleLine(x, y, width, height, OnSteamOskDismissed);
            }
            catch (Exception ex)
            {
                if (!_loggedOskUnavailable)
                {
                    _loggedOskUnavailable = true;
                    Plugin.Log?.LogWarning($"Steam floating keyboard unavailable: {ex.Message}");
                }
                return false;
            }
        }

        private static void SafeDismissOsk()
        {
            try
            {
                SteamOskBridge.TryDismiss();
            }
            catch (Exception ex)
            {
                if (!_loggedOskUnavailable)
                {
                    _loggedOskUnavailable = true;
                    Plugin.Log?.LogWarning($"Steam floating keyboard dismiss failed: {ex.Message}");
                }
            }
        }

        private static bool IsSteamInitialized()
        {
            if (SteamManager.instance == null || _steamInitializedField == null) return false;
            object val = _steamInitializedField.GetValue(SteamManager.instance);
            return val is bool b && b;
        }

        private static void UpdateRecipeListFocus(PlayerCamera pc, List<GameObject> recipes, int catCount)
        {
            if (GamepadInput.GetDPadStep(GamepadButton.DPadUp))
            {
                if ((recipes.Count == 0 || _recipeIndex == 0) && IsSearchFieldAvailable(pc))
                {
                    _focus = CraftFocus.SearchField;
                    pc.PlayUISound(PlayerCamera.UISoundType.MiniClick);
                    return;
                }
                if (recipes.Count > 0)
                {
                    _recipeIndex = (_recipeIndex - 1 + recipes.Count) % recipes.Count;
                    SelectRecipeAt(pc, recipes, _recipeIndex);
                }
            }
            else if (GamepadInput.GetDPadStep(GamepadButton.DPadDown) && recipes.Count > 0)
            {
                _recipeIndex = (_recipeIndex + 1) % recipes.Count;
                SelectRecipeAt(pc, recipes, _recipeIndex);
            }
            else if (GamepadInput.GetDPadStep(GamepadButton.DPadRight))
            {
                if (_cachedCraftButton == null) _cachedCraftButton = FindDoCraftButton(pc);
                if (_cachedCraftButton != null)
                {
                    _focus = CraftFocus.CraftButton;
                    pc.PlayUISound(PlayerCamera.UISoundType.MiniClick);
                }
            }
            else if (GamepadInput.GetDPadStep(GamepadButton.DPadLeft) && catCount > 0)
            {
                _focus = CraftFocus.CategoryTabs;
                pc.PlayUISound(PlayerCamera.UISoundType.MiniClick);
            }

            if (GamepadInput.GetButtonDown(GamepadButton.A))
            {
                pc.TryCraft();
            }
        }

        private static void UpdateCategoryFocus(PlayerCamera pc, List<GameObject> recipes, int catCount)
        {
            if (catCount <= 0)
            {
                _focus = CraftFocus.RecipeList;
                return;
            }

            if (GamepadInput.GetDPadStep(GamepadButton.DPadLeft))
            {
                _categoryIndex = (_categoryIndex - 1 + catCount) % catCount;
                pc.SetRecipeCategory(_categoryIndex);
                _recipeIndex = 0;
                recipes = GetRecipeObjects(pc);
                if (recipes.Count > 0) SelectRecipeAt(pc, recipes, 0);
            }
            else if (GamepadInput.GetDPadStep(GamepadButton.DPadRight))
            {
                if (_categoryIndex < catCount - 1)
                {
                    _categoryIndex++;
                    pc.SetRecipeCategory(_categoryIndex);
                    _recipeIndex = 0;
                    recipes = GetRecipeObjects(pc);
                    if (recipes.Count > 0) SelectRecipeAt(pc, recipes, 0);
                }
                else
                {
                    _focus = CraftFocus.RecipeList;
                    pc.PlayUISound(PlayerCamera.UISoundType.MiniClick);
                }
            }
            else if (GamepadInput.GetDPadStep(GamepadButton.DPadDown) || GamepadInput.GetButtonDown(GamepadButton.A))
            {
                _focus = CraftFocus.RecipeList;
                pc.PlayUISound(PlayerCamera.UISoundType.MiniClick);
            }
            else if (GamepadInput.GetDPadStep(GamepadButton.DPadUp))
            {
                _focus = IsSearchFieldAvailable(pc) ? CraftFocus.SearchField : CraftFocus.CraftButton;
                pc.PlayUISound(PlayerCamera.UISoundType.MiniClick);
            }
        }

        private static void UpdateCraftButtonFocus(PlayerCamera pc, List<GameObject> recipes)
        {
            if (GamepadInput.GetDPadStep(GamepadButton.DPadLeft))
            {
                _focus = CraftFocus.RecipeList;
                pc.PlayUISound(PlayerCamera.UISoundType.MiniClick);
            }
            else if (GamepadInput.GetDPadStep(GamepadButton.DPadUp))
            {
                if (recipes.Count > 0)
                {
                    _focus = CraftFocus.RecipeList;
                    _recipeIndex = (_recipeIndex - 1 + recipes.Count) % recipes.Count;
                    SelectRecipeAt(pc, recipes, _recipeIndex);
                }
                else if (IsSearchFieldAvailable(pc))
                {
                    _focus = CraftFocus.SearchField;
                    pc.PlayUISound(PlayerCamera.UISoundType.MiniClick);
                }
            }
            else if (GamepadInput.GetDPadStep(GamepadButton.DPadDown) && recipes.Count > 0)
            {
                _focus = CraftFocus.RecipeList;
                _recipeIndex = (_recipeIndex + 1) % recipes.Count;
                SelectRecipeAt(pc, recipes, _recipeIndex);
            }

            if (GamepadInput.GetButtonDown(GamepadButton.A))
            {
                pc.TryCraft();
            }
        }

        private static void SelectRecipeAt(PlayerCamera pc, List<GameObject> recipes, int idx)
        {
            if (idx < 0 || idx >= recipes.Count) return;
            GameObject go = recipes[idx];
            if (go == null) return;

            Button btn = go.GetComponent<Button>();
            if (btn != null)
            {
                btn.onClick.Invoke();
            }
            EnsureRecipeVisible(pc, idx, recipes.Count);
        }

        private static void EnsureRecipeVisible(PlayerCamera pc, int idx, int totalCount)
        {
            if (pc.recipeScrollRect == null || totalCount <= 1) return;
            if (pc.recipeScrollRect.content == null || pc.recipeScrollRect.viewport == null) return;

            float contentH = pc.recipeScrollRect.content.rect.height;
            float viewportH = pc.recipeScrollRect.viewport.rect.height;
            if (contentH <= viewportH)
            {
                pc.recipeScrollRect.verticalNormalizedPosition = 1f;
                return;
            }

            float itemTop = idx * 64f;
            float itemBottom = itemTop + 64f;
            float maxScroll = contentH - viewportH;
            float currentScroll = (1f - pc.recipeScrollRect.verticalNormalizedPosition) * maxScroll;

            if (itemTop < currentScroll)
            {
                currentScroll = itemTop;
            }
            else if (itemBottom > currentScroll + viewportH)
            {
                currentScroll = itemBottom - viewportH;
            }

            pc.recipeScrollRect.verticalNormalizedPosition = 1f - Mathf.Clamp01(currentScroll / maxScroll);
        }

        private static void SyncCategoryIndex(PlayerCamera pc)
        {
            if (_selectedCategoryField == null) return;
            object val = _selectedCategoryField.GetValue(pc);
            if (val is Recipes.RecipeCategory cat)
            {
                _categoryIndex = (int)cat + 1;
            }
            else
            {
                _categoryIndex = 0;
            }
        }

        private static List<GameObject> GetRecipeObjects(PlayerCamera pc)
        {
            if (_recipeObjectsField != null)
            {
                List<GameObject> list = _recipeObjectsField.GetValue(pc) as List<GameObject>;
                if (list != null) return list;
            }

            List<GameObject> fallback = new List<GameObject>();
            if (pc.recipeListContent != null)
            {
                for (int i = 0; i < pc.recipeListContent.childCount; i++)
                {
                    GameObject child = pc.recipeListContent.GetChild(i).gameObject;
                    if (child.activeInHierarchy) fallback.Add(child);
                }
            }
            return fallback;
        }

        private static Button FindDoCraftButton(PlayerCamera pc)
        {
            if (pc.craftingPanel == null) return null;
            Button[] buttons = pc.craftingPanel.GetComponentsInChildren<Button>(true);
            for (int i = 0; i < buttons.Length; i++)
            {
                Button b = buttons[i];
                if (b == null) continue;
                int evtCount = b.onClick.GetPersistentEventCount();
                for (int e = 0; e < evtCount; e++)
                {
                    if (b.onClick.GetPersistentMethodName(e) == "TryCraft")
                    {
                        return b;
                    }
                }
            }
            return null;
        }

        public static void OnGUI()
        {
            if (!IsCraftingOpen) return;
            PlayerCamera pc = PlayerCamera.main;
            if (pc == null) return;

            if (IsTypingInSearch)
            {
                if (pc.recipeFilterField != null && pc.recipeFilterField.gameObject.activeInHierarchy)
                {
                    Rect r = UIOverlayHelper.GetGuiRect(pc.recipeFilterField.GetComponent<RectTransform>(), 3f);
                    UIOverlayHelper.DrawOutline(r, new Color(0.35f, 0.85f, 1f, 0.95f), 3f);
                }
                return;
            }

            if (_focus == CraftFocus.SearchField)
            {
                if (pc.recipeFilterField != null && pc.recipeFilterField.gameObject.activeInHierarchy)
                {
                    Rect r = UIOverlayHelper.GetGuiRect(pc.recipeFilterField.GetComponent<RectTransform>(), 3f);
                    UIOverlayHelper.DrawOutline(r, Color.white, 3f);
                }
            }
            else if (_focus == CraftFocus.CategoryTabs && pc.recipeCategorySelectImages != null &&
                _categoryIndex >= 0 && _categoryIndex < pc.recipeCategorySelectImages.Length)
            {
                Image img = pc.recipeCategorySelectImages[_categoryIndex];
                if (img != null && img.gameObject.activeInHierarchy)
                {
                    Rect r = UIOverlayHelper.GetGuiRect(img.rectTransform, 3f);
                    UIOverlayHelper.DrawOutline(r, Color.white, 3f);
                }
            }
            else if (_focus == CraftFocus.CraftButton)
            {
                if (_cachedCraftButton == null) _cachedCraftButton = FindDoCraftButton(pc);
                if (_cachedCraftButton != null && _cachedCraftButton.gameObject.activeInHierarchy)
                {
                    Rect r = UIOverlayHelper.GetGuiRect(_cachedCraftButton.GetComponent<RectTransform>(), 4f);
                    UIOverlayHelper.DrawOutline(r, Color.white, 3f);
                }
            }
            else if (_focus == CraftFocus.RecipeList)
            {
                List<GameObject> recipes = GetRecipeObjects(pc);
                if (_recipeIndex >= 0 && _recipeIndex < recipes.Count && recipes[_recipeIndex] != null)
                {
                    RectTransform rt = recipes[_recipeIndex].GetComponent<RectTransform>();
                    if (rt != null)
                    {
                        Rect r = UIOverlayHelper.GetGuiRect(rt, 2f);
                        // White outline + bright left white accent bar
                        UIOverlayHelper.DrawOutline(r, Color.white, 2.5f);
                        UIOverlayHelper.DrawSolidRect(new Rect(r.x, r.y, 6f, r.height), Color.white);
                    }
                }
            }
        }

        /// <summary>
        /// Isolated Steamworks.NET wrapper so Steamworks types are only loaded if Steam is initialized.
        /// Fails gracefully on PC/non-Big-Picture or if Steamworks is unavailable.
        /// </summary>
        private static class SteamOskBridge
        {
            private static bool _loggedUnavailable;
            private static Action _onDismissed;
            private static object _dismissedCallback;

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static bool TryShowSingleLine(int x, int y, int width, int height, Action onDismissed)
            {
                try
                {
                    EnsureDismissCallback();
                    _onDismissed = onDismissed;
                    return Steamworks.SteamUtils.ShowFloatingGamepadTextInput(
                        Steamworks.EFloatingGamepadTextInputMode.k_EFloatingGamepadTextInputModeModeSingleLine,
                        x, y, width, height
                    );
                }
                catch (Exception ex)
                {
                    if (!_loggedUnavailable)
                    {
                        _loggedUnavailable = true;
                        Plugin.Log?.LogWarning($"Steam floating keyboard unavailable: {ex.Message}");
                    }
                    return false;
                }
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static void TryDismiss()
            {
                try
                {
                    _onDismissed = null;
                    Steamworks.SteamUtils.DismissFloatingGamepadTextInput();
                }
                catch (Exception ex)
                {
                    if (!_loggedUnavailable)
                    {
                        _loggedUnavailable = true;
                        Plugin.Log?.LogWarning($"Steam floating keyboard dismiss failed: {ex.Message}");
                    }
                }
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            private static void EnsureDismissCallback()
            {
                if (_dismissedCallback != null) return;
                _dismissedCallback = Steamworks.Callback<Steamworks.FloatingGamepadTextInputDismissed_t>.Create(
                    _ => _onDismissed?.Invoke()
                );
            }
        }
    }
}
