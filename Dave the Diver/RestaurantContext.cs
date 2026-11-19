using UnityEngine;

namespace DaveQoLPack;

internal static class RestaurantContext
{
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
