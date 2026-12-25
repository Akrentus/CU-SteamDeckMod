using System.Collections.Generic;
using System.Reflection;
using CUSteamDeckMod.Input;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace CUSteamDeckMod.UI
{
    /// <summary>
    /// Crafting menu (Menu button) D-Pad navigation:
    /// - Up/Down browses recipe list (auto-scrolling ScrollRect).
    /// - Left/Right switches category tabs and moves focus to the Craft button.
    /// - White outline/bar highlights the active recipe, category tab, or Craft button.
    /// - A or LT confirms crafting.
    /// </summary>
    public static class CraftingNavController
    {
        private enum CraftFocus
        {
            RecipeList,
            CategoryTabs,
            CraftButton
        }

        private static readonly FieldInfo _recipeObjectsField =
            AccessTools.Field(typeof(PlayerCamera), "recipeObjects");

        private static readonly FieldInfo _selectedCategoryField =
            AccessTools.Field(typeof(PlayerCamera), "selectedRecipeCategory");

        private static CraftFocus _focus = CraftFocus.RecipeList;
        private static int _recipeIndex;
        private static int _categoryIndex;
        private static bool _wasOpen;
        private static Button _cachedCraftButton;

        public static bool IsActive
        {
            get
            {
                PlayerCamera pc = PlayerCamera.main;
                if (pc == null || pc.body == null) return false;
                if (pc.craftingPanel == null || !pc.craftingPanel.activeSelf) return false;
                if (PauseHandler.paused || SettingsMenu.instance != null) return false;
                if (pc.recipeFilterField != null && pc.recipeFilterField.isFocused) return false;
                return true;
            }
        }

        public static void Reset()
        {
            _focus = CraftFocus.RecipeList;
            _recipeIndex = 0;
            _categoryIndex = 0;
            _wasOpen = false;
            _cachedCraftButton = null;
        }

        public static void Update()
        {
            if (!IsActive)
            {
                if (_wasOpen) Reset();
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

        private static void UpdateRecipeListFocus(PlayerCamera pc, List<GameObject> recipes, int catCount)
        {
            if (GamepadInput.GetDPadStep(GamepadButton.DPadUp) && recipes.Count > 0)
            {
                _recipeIndex = (_recipeIndex - 1 + recipes.Count) % recipes.Count;
                SelectRecipeAt(pc, recipes, _recipeIndex);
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
                _focus = CraftFocus.CraftButton;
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
            else if (GamepadInput.GetDPadStep(GamepadButton.DPadUp) && recipes.Count > 0)
            {
                _focus = CraftFocus.RecipeList;
                _recipeIndex = (_recipeIndex - 1 + recipes.Count) % recipes.Count;
                SelectRecipeAt(pc, recipes, _recipeIndex);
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
            if (!IsActive) return;
            PlayerCamera pc = PlayerCamera.main;
            if (pc == null) return;

            if (_focus == CraftFocus.CategoryTabs && pc.recipeCategorySelectImages != null &&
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
    }
}
