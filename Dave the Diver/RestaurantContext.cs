using JDLC;
using UnityEngine;

namespace DaveQoLPack;

internal static class RestaurantContext
{
    internal static bool CanUseMenu => !SceneLoader.IsSceneLoading &&
        TutorialManager.Instance is not { IsActiveTutorialProceeding: true };

    internal static JungleSushiBarRecipeScrollerSheet FindOpenJungleMenu(out JungleSushiBarManagementPanel owner)
    {
        owner = null;
        foreach (var panel in UnityEngine.Object.FindObjectsByType<JungleSushiBarManagementPanel>(FindObjectsSortMode.None))
        {
            if (!panel || !panel.isActiveAndEnabled || !panel.IsShow || panel.IsTransitioning)
                continue;
            var sheet = panel.FocusSheet?.TryCast<JungleSushiBarRecipeScrollerSheet>();
            if (sheet && sheet.isActiveAndEnabled)
            {
                owner = panel;
                return sheet;
            }
        }
        return null;
    }

    internal static bool HasJunglePopup(JungleSushiBarRecipeScrollerSheet sheet)
    {
        var recipes = sheet.recipeController;
        var actions = sheet.MenuController.actionPanel;
        return (recipes.sortingPanel && recipes.sortingPanel.gameObject.activeInHierarchy) ||
            (recipes.studyStartPanel && recipes.studyStartPanel.gameObject.activeInHierarchy) ||
            (recipes.messagePopup && recipes.messagePopup.gameObject.activeInHierarchy) ||
            (sheet.recipeAmountPanel && sheet.recipeAmountPanel.gameObject.activeInHierarchy) ||
            (actions && actions.actionStep2.gameObject.activeInHierarchy);
    }

    internal static RecipeScrollerSheet FindOpenMenu() => FindOpenMenu(out _);

    internal static RecipeScrollerSheet FindOpenMenu(out ManagementPanel owner)
    {
        owner = null;
        if (!SushiBarManager.hasInstance)
            return null;

        foreach (var panel in UnityEngine.Object.FindObjectsByType<ManagementPanel>(FindObjectsSortMode.None))
        {
            if (!panel || !panel.isActiveAndEnabled || !panel.IsShow || panel.IsTransitioning)
                continue;
            if (panel.FocusSheet?.TryCast<RecipeScrollerSheet>() is not { } sheet || !sheet.isActiveAndEnabled)
                continue;
            owner = panel;
            return sheet;
        }
        return null;
    }
}
