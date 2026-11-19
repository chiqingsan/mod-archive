namespace DaveQoLPack;

internal static class AutoSupply
{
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
        var sheet = RestaurantContext.FindOpenMenu(out var owner);
        if (!sheet || !SushiBarMenuManager.hasInstance || SceneLoader.IsSceneLoading)
            return text["OpenRestaurantMenu"];
        var tutorial = TutorialManager.Instance;
        if (tutorial is not null && tutorial.IsActiveTutorialProceeding)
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
        int changed = 0;
        var slots = manager.GetMenuSlotEnumerator(place);
        var iterator = slots.Cast<Il2CppSystem.Collections.IEnumerator>();
        try
        {
            while (iterator.MoveNext())
                if (Enable(slots.Current, place))
                    changed++;
        }
        finally
        {
            slots.Cast<Il2CppSystem.IDisposable>().Dispose();
        }

        if (changed > 0)
            Refresh(sheet, controller, manager);
        return changed == 0 ? text["SupplyNoChange"] : string.Format(text.Culture, text["SupplyChanged"], changed);
    }

    private static bool Enable(SushibarMenuSlot slot, SushiBar.Place place)
    {
        if (slot is null || slot.slotID == SushiBarMenuManager.k_SystemMenuSlotID ||
            slot.placeTag != place || !slot.isUnlock || !slot.IsValidated || slot.isAutoCooking)
            return false;
        int recipeId = slot.recipeID;
        if (recipeId <= 0 || slot.Recipe is null || slot.Recipe.IsNotSystemRecipe != true)
            return false;
        var kitchen = SushiBarKitchen.Instance;
        if (kitchen is null || !kitchen.IsLearned(recipeId) || kitchen.IsSystemRecipe(recipeId))
            return false;

        // Preserve the prepared portions and let native Order decide when to consume more ingredients.
        slot.isAutoCooking = true;
        slot.UpdateSaveData();
        return true;
    }

    private static void Refresh(RecipeScrollerSheet sheet, RecipeListScroller controller, SushiBarMenuManager manager)
    {
        // SortItemsKeepForcus throws inside its own predicate right after SaveMenuAll (cell data is
        // rebuilt asynchronously), so only refresh the views and let the native list sort itself.
        try
        {
            manager.SaveMenuAll(false);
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

