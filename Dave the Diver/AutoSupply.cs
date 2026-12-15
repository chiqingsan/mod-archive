using JDLC;

namespace DaveQoLPack;

internal static class AutoSupply
{
    // JungleSushiBarMenuManager.CreateEmptySlots assigns consecutive IDs from 4000.
    private const int FirstJungleMenuSlot = 4000;

    internal static string Apply(SettingsText text)
    {
        if (!Plugin.Instance.Options.AutoSupply.Value)
            return null;
        try
        {
            return ApplyCore(text);
        }
        catch (Exception error)
        {
            Plugin.Instance.Log.LogError($"Auto supply failed: {error.Message}");
            return text["ActionFailed"];
        }
    }

    private static string ApplyCore(SettingsText text)
    {
        if (!RestaurantContext.CanUseMenu)
            return text["OpenRestaurantMenu"];
        var jungle = RestaurantContext.FindOpenJungleMenu(out _);
        if (jungle)
            return ApplyJungle(jungle, text);

        var sheet = RestaurantContext.FindOpenMenu(out var owner);
        if (!sheet || !SushiBarMenuManager.hasInstance)
            return text["OpenRestaurantMenu"];
        var controller = sheet.recipeController;
        if (controller && (controller.sortingPanel && controller.sortingPanel.gameObject.activeInHierarchy ||
            controller.studyStartPanel && controller.studyStartPanel.gameObject.activeInHierarchy ||
            controller.messagePopup && controller.messagePopup.gameObject.activeInHierarchy))
            return text["CloseRestaurantPopup"];

        var manager = SushiBarMenuManager.Instance;
        if (manager is null)
            return text["OpenRestaurantMenu"];
        var place = owner.Place;
        var changed = new List<SushibarMenuSlot>();
        var slots = manager.GetMenuSlotEnumerator(place);
        var iterator = slots.Cast<Il2CppSystem.Collections.IEnumerator>();
        try
        {
            try
            {
                while (iterator.MoveNext())
                {
                    var slot = slots.Current;
                    if (!CanEnable(slot, place))
                        continue;
                    changed.Add(slot);
                    // Preserve the prepared portions and let native Order consume more ingredients.
                    slot.isAutoCooking = true;
                    slot.UpdateSaveData();
                }
            }
            finally
            {
                slots.Cast<Il2CppSystem.IDisposable>().Dispose();
            }
            if (changed.Count == 0)
                return text["SupplyNoChange"];
            manager.SaveMenuAll(false);
        }
        catch
        {
            foreach (var slot in changed)
            {
                slot.isAutoCooking = false;
                slot.UpdateSaveData();
            }
            throw;
        }

        Refresh(sheet, controller);
        return string.Format(text.Culture, text["SupplyChanged"], changed.Count);
    }

    private static string ApplyJungle(JungleSushiBarRecipeScrollerSheet sheet, SettingsText text)
    {
        if (RestaurantContext.HasJunglePopup(sheet))
            return text["CloseRestaurantPopup"];

        var manager = JungleSushiBarMenuManager.Instance;
        var recipes = JungleCookingStudyManager.Instance;
        int changed = 0;
        int slotCount = manager.menu.Count;
        for (int index = 0; index < slotCount; index++)
        {
            // The boxed IL2CPP enumerator from GetEnumerator crashes when the managed wrapper reads Current.
            var slot = manager.GetMenuSlot(FirstJungleMenuSlot + index);
            if (slot is null || !slot.isUnlock || slot.recipeID <= 0 || slot.isAutoCooking ||
                slot.Recipe is not { CanUseInJungle: true, IsNotSystemRecipe: true } ||
                !recipes.IsLearned(slot.recipeID))
                continue;

            // The native toggle prepares the first portion if the dish has run out.
            slot.isAutoCooking = true;
            if (slot.nowPlateCount == 0)
            {
                if (!manager.AddMenu(slot.slotID, slot.recipeID, out _, 1))
                {
                    slot.isAutoCooking = false;
                    continue;
                }
            }
            else
                DREventTriggerManager.JungleMenuEventTrigger(JungleMenuEvent.Type.AutoCooking, slot);

            slot.UpdateSaveData();
            var data = sheet.recipeController.FindMenuRecipeDataAtMenuSlotID(slot.slotID);
            if (data is not null)
                data.isAutoCooking = true;
            changed++;
        }
        if (changed == 0)
            return text["SupplyNoChange"];
        sheet.MenuController.RefreshUI();
        sheet.recipeController.RefreshActiveCellViews();
        return string.Format(text.Culture, text["SupplyChanged"], changed);
    }

    private static bool CanEnable(SushibarMenuSlot slot, SushiBar.Place place)
    {
        if (slot is null || slot.slotID == SushiBarMenuManager.k_SystemMenuSlotID ||
            slot.placeTag != place || !slot.isUnlock || !slot.IsValidated || slot.isAutoCooking)
            return false;
        int recipeId = slot.recipeID;
        if (recipeId <= 0 || slot.Recipe is null || slot.Recipe.IsNotSystemRecipe != true)
            return false;
        var kitchen = SushiBarKitchen.Instance;
        return kitchen is not null && kitchen.IsLearned(recipeId) && !kitchen.IsSystemRecipe(recipeId);
    }

    private static void Refresh(RecipeScrollerSheet sheet, RecipeListScroller controller)
    {
        // SortItemsKeepForcus throws inside its own predicate right after SaveMenuAll (cell data is
        // rebuilt asynchronously), so only refresh the views and let the native list sort itself.
        try
        {
            sheet.RefreshIngredients();
            var menu = sheet.MenuController;
            if (menu)
            {
                menu.RefreshData();
                menu.RefreshUI();
            }
            if (controller)
            {
                controller.AddData();
                controller.RefreshActiveCellViews();
            }
            sheet.RefreshCellView();
        }
        catch (Exception error)
        {
            Plugin.Instance.Log.LogWarning($"Auto supply refresh failed: {error.Message}");
        }
    }
}

