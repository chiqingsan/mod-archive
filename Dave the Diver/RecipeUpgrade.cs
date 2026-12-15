using DR;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using JDLC;
using UnityEngine;

namespace DaveQoLPack;

internal static class RecipeUpgrade
{
    private const int UpgradeStepsPerFrame = 2;
    private const int RecipeChecksPerFrame = 16;
    private const double ProgressDelaySeconds = 0.35;
    private static bool suppressAnimation;
    private static Batch batch;

    private readonly record struct PendingRecipe(int Id, bool AlreadyUpgraded = false);

    private sealed class Batch
    {
        internal ManagementPanel Owner;
        internal RecipeScrollerSheet Sheet;
        internal SushiBarKitchen Kitchen;
        internal CookingStudyStartPanel Executor;
        internal JungleSushiBarManagementPanel JungleOwner;
        internal JungleSushiBarRecipeScrollerSheet JungleSheet;
        internal JungleCookingStudyManager JungleKitchen;
        internal JungleSushiBarCookingStudyStartPanel JungleExecutor;
        internal Func<int, int> Available;
        internal SettingsText Text;
        internal readonly Queue<PendingRecipe> Recipes = new();
        internal readonly Dictionary<int, int> Cost = new();
        internal readonly Dictionary<int, int> Before = new();
        internal readonly double StartedAt = Time.realtimeSinceStartupAsDouble;
        internal bool ProgressShown;
        internal int Dishes;
        internal int Levels;
    }

    internal static void Install(Harmony harmony) =>
        harmony.CreateClassProcessor(typeof(SkipIntermediateAnimation)).Patch();

    internal static void Start(SettingsText text)
    {
        if (!Plugin.Instance.Options.RecipeUpgrade.Value || batch is not null)
            return;

        if (!RestaurantContext.CanUseMenu)
        {
            NoticeBar.Show(text["OpenRestaurantMenu"]);
            return;
        }
        var jungle = RestaurantContext.FindOpenJungleMenu(out var jungleOwner);
        if (jungle)
        {
            StartJungle(jungle, jungleOwner, text);
            return;
        }

        var sheet = RestaurantContext.FindOpenMenu(out var owner);
        if (!sheet)
        {
            NoticeBar.Show(text["OpenRestaurantMenu"]);
            return;
        }
        if (HasRecipePopup(sheet))
        {
            NoticeBar.Show(text["CloseRestaurantPopup"]);
            return;
        }
        var kitchen = SushiBarKitchen.Instance;
        var storage = IngredientsStorage.Instance;
        if (kitchen is null || storage is null)
        {
            NoticeBar.Show(text["OpenRestaurantMenu"]);
            return;
        }
        var executor = FindExecutor(sheet);
        if (!executor)
        {
            NoticeBar.Show(text["UpgradeUnavailable"]);
            return;
        }

        var request = new Batch { Owner = owner, Sheet = sheet, Kitchen = kitchen, Executor = executor, Text = text,
            Available = id => storage[id]?.TotalCount() ?? 0 };
        var recipes = kitchen.m_RecipeStudyBook.GetEnumerator();
        while (recipes.MoveNext())
        {
            var data = recipes.Current.Value;
            if (data is not null && !data.isVIPTemp && !data.IsMaxLevel &&
                kitchen.IsLearned(data.recipeID) && !kitchen.IsSystemRecipe(data.recipeID))
                request.Recipes.Enqueue(new PendingRecipe(data.recipeID));
        }
        batch = request;
        if (request.Recipes.Count == 0)
            Finish(request);
    }

    private static void StartJungle(JungleSushiBarRecipeScrollerSheet sheet, JungleSushiBarManagementPanel owner, SettingsText text)
    {
        if (RestaurantContext.HasJunglePopup(sheet))
        {
            NoticeBar.Show(text["CloseRestaurantPopup"]);
            return;
        }
        var executor = sheet.recipeController.studyStartPanel;
        if (!executor)
        {
            NoticeBar.Show(text["UpgradeUnavailable"]);
            return;
        }
        var kitchen = JungleCookingStudyManager.Instance;
        var storage = JungleIngredientStorage.Instance;
        var request = new Batch { JungleOwner = owner, JungleSheet = sheet, JungleKitchen = kitchen, JungleExecutor = executor,
            Text = text, Available = storage.GetIngredientAndItemCount };
        var recipes = kitchen.unlockRecipes;
        while (recipes.MoveNext())
        {
            var data = recipes.Current.Value;
            if (data is not null && data.studyLevel > 0 && !data.isVIPTemp && !data.IsMaxLevel &&
                data.Recipe is { CanUseInJungle: true, IsNotSystemRecipe: true })
                request.Recipes.Enqueue(new PendingRecipe(data.recipeID));
        }
        batch = request;
        if (request.Recipes.Count == 0)
            Finish(request);
    }

    internal static void Update()
    {
        var request = batch;
        if (request is null)
            return;
        bool jungle = request.JungleKitchen is not null;
        if (!Plugin.Instance.Options.RecipeUpgrade.Value || !OwnsOpenMenu(request))
        {
            Finish(request, "the recipe menu closed or changed");
            return;
        }
        if (jungle ? !request.JungleExecutor || RestaurantContext.HasJunglePopup(request.JungleSheet) :
            !request.Executor || HasRecipePopup(request.Sheet))
        {
            Finish(request, "a restaurant popup opened or the study panel became unavailable");
            return;
        }

        int steps = 0;
        double deadline = Time.realtimeSinceStartupAsDouble + 0.003;
        try
        {
            for (int checkedRecipes = 0; checkedRecipes < RecipeChecksPerFrame && steps < UpgradeStepsPerFrame &&
                request.Recipes.Count != 0; checkedRecipes++)
            {
                if (checkedRecipes > 0 && Time.realtimeSinceStartupAsDouble >= deadline)
                    break;
                var pending = request.Recipes.Dequeue();
                int gained = jungle
                    ? UpgradeJungleRecipe(request, pending.Id, out bool max, out string failure)
                    : UpgradeRecipe(request, pending.Id, out max, out failure);
                if (gained > 0)
                {
                    request.Levels += gained;
                    if (!pending.AlreadyUpgraded)
                        request.Dishes++;
                }
                if (failure is not null)
                {
                    Finish(request, failure);
                    return;
                }
                if (gained == 0)
                    continue;
                steps++;
                if (!max)
                    request.Recipes.Enqueue(pending with { AlreadyUpgraded = true });
            }
        }
        catch (Exception error)
        {
            Finish(request, error.Message);
            return;
        }

        if (request.Recipes.Count == 0)
            Finish(request);
        else if (request.Levels > 0 && !request.ProgressShown &&
            Time.realtimeSinceStartupAsDouble - request.StartedAt >= ProgressDelaySeconds)
        {
            request.ProgressShown = true;
            NoticeBar.Show(request.Text["UpgradeAllRunning"]);
        }
    }

    private static bool OwnsOpenMenu(Batch request)
    {
        if (SceneLoader.IsSceneLoading)
            return false;
        if (request.JungleKitchen is not null)
        {
            var sheet = request.JungleSheet;
            var owner = request.JungleOwner;
            return owner && owner.isActiveAndEnabled && owner.IsShow && !owner.IsTransitioning &&
                sheet && sheet.isActiveAndEnabled &&
                owner.FocusSheet?.Pointer == sheet.Pointer && JungleCookingStudyManager.Instance?.Pointer == request.JungleKitchen.Pointer;
        }
        return request.Owner && request.Owner.IsShow && !request.Owner.IsTransitioning &&
            request.Sheet && request.Sheet.isActiveAndEnabled && request.Owner.FocusSheet?.Pointer == request.Sheet.Pointer &&
            SushiBarKitchen.Instance?.Pointer == request.Kitchen.Pointer;
    }

    private static bool HasRecipePopup(RecipeScrollerSheet sheet)
    {
        var controller = sheet.recipeController;
        return controller && (controller.sortingPanel && controller.sortingPanel.gameObject.activeInHierarchy ||
            controller.studyStartPanel && controller.studyStartPanel.gameObject.activeInHierarchy ||
            controller.messagePopup && controller.messagePopup.gameObject.activeInHierarchy);
    }

    private static void Finish(Batch request, string failure = null)
    {
        batch = null;
        if (failure is not null)
            Plugin.Instance.Log.LogWarning($"Bulk recipe upgrade stopped after {request.Levels} successful levels: {failure}");
        if ((request.Levels > 0 || failure is not null) && OwnsOpenMenu(request))
        {
            try
            {
                if (request.JungleSheet)
                    request.JungleSheet.RefreshCellView();
                else
                {
                    request.Sheet.RefreshIngredients();
                    request.Sheet.RefreshCellView();
                }
            }
            catch (Exception error)
            {
                Plugin.Instance.Log.LogWarning($"Recipe menu refresh failed: {error}");
            }
        }
        var text = request.Text;
        string message = failure is not null
            ? string.Format(text.Culture, text["UpgradeAllStopped"], request.Dishes, request.Levels)
            : request.Levels == 0 ? text["UpgradeAllNone"]
            : string.Format(text.Culture, text["UpgradeAllDone"], request.Dishes, request.Levels);
        NoticeBar.Show(message);
    }

    private static int UpgradeRecipe(Batch request, int id, out bool max, out string failure)
    {
        max = false;
        failure = null;
        var data = request.Kitchen[id];
        if (data is null || data.IsMaxLevel || !data.CanNextLevel())
            return 0;
        int level = data.studyLevel;
        if (!PrepareCost(request, data.Recipe, level, CookingStudyData.GetRequiredIngredientsCount))
            return 0;

        var panel = request.Executor;
        CookingStudyData savedData = null;
        int savedTaste = 0;
        Il2CppStructArray<bool> savedDiff = null;
        bool touched = false;
        try
        {
            // The native panel keeps the previous recipe and its diff array between calls, so every
            // level starts from a clean state and the original panel state is restored afterwards.
            savedData = panel.m_Data;
            savedTaste = panel.m_NextStudyTasteValue;
            savedDiff = panel.m_DIffResult;
            touched = true;
            panel.m_Data = data;
            panel.m_DIffResult = new Il2CppStructArray<bool>(4L);
            panel.UpdateRecipeData();
            suppressAnimation = true;
            panel.OnStartStudy();

            failure = VerifyLevel(request, level, data.studyLevel);
            max = data.IsMaxLevel;
        }
        catch (Exception error)
        {
            failure = error.Message;
        }
        finally
        {
            suppressAnimation = false;
            if (touched && panel)
            {
                panel.m_Data = savedData;
                panel.m_NextStudyTasteValue = savedTaste;
                panel.m_DIffResult = savedDiff;
            }
        }
        return data.studyLevel - level;
    }

    private static int UpgradeJungleRecipe(Batch request, int id, out bool max, out string failure)
    {
        max = false;
        failure = null;
        var data = request.JungleKitchen[id];
        if (data is null || data.IsMaxLevel || !data.CanNextLevel())
            return 0;
        int level = data.studyLevel;
        if (!PrepareCost(request, data.Recipe, level, JungleCookingStudyData.GetRequiredIngredientsCount))
            return 0;

        var panel = request.JungleExecutor;
        var savedData = panel.m_Data;
        var savedTaste = panel.m_NextStudyTasteValue;
        var savedDiff = panel.m_DIffResult;
        var savedCallback = panel.m_OnActionNextLevelResult;
        try
        {
            panel.m_Data = data;
            panel.m_DIffResult = new Il2CppStructArray<bool>(4L);
            // Updating the preview also invokes the last manually opened recipe's callback.
            panel.m_OnActionNextLevelResult = null;
            panel.UpdateRecipeData();
            suppressAnimation = true;
            panel.OnStartStudy();
            failure = VerifyLevel(request, level, data.studyLevel);
            max = data.IsMaxLevel;
        }
        catch (Exception error)
        {
            failure = error.Message;
        }
        finally
        {
            suppressAnimation = false;
            if (panel)
            {
                panel.m_Data = savedData;
                panel.m_NextStudyTasteValue = savedTaste;
                panel.m_DIffResult = savedDiff;
                panel.m_OnActionNextLevelResult = savedCallback;
            }
        }
        return data.studyLevel - level;
    }

    private static string VerifyLevel(Batch request, int previous, int current)
    {
        if (current != previous + 1)
            return $"unexpected level {previous} -> {current}";
        foreach (var pair in request.Cost)
        {
            if (request.Before[pair.Key] - request.Available(pair.Key) != pair.Value)
                return $"ingredient {pair.Key} usage mismatch";
        }
        return null;
    }

    private static CookingStudyStartPanel FindExecutor(RecipeScrollerSheet sheet)
    {
        var controller = sheet.recipeController;
        if (controller && controller.studyStartPanel)
            return controller.studyStartPanel;
        var scene = sheet.gameObject.scene;
        var candidates = Resources.FindObjectsOfTypeAll<CookingStudyStartPanel>();
        for (int i = 0; i < candidates.Length; i++)
        {
            var candidate = candidates[i];
            if (candidate && candidate.gameObject.scene.handle == scene.handle &&
                !candidate.gameObject.activeInHierarchy)
                return candidate;
        }
        return null;
    }

    private static bool PrepareCost(Batch request, RecipeEntity recipe, int level, Func<int, int, int> requiredCount)
    {
        var ingredients = recipe?.IngredientsList;
        if (ingredients is null)
            return false;
        var cost = request.Cost;
        var before = request.Before;
        cost.Clear();
        before.Clear();
        for (int i = 0, count = ingredients.Count; i < count; i++)
        {
            var item = ingredients[i];
            cost[item.id] = cost.GetValueOrDefault(item.id) +
                requiredCount(level, item.quantity);
        }
        foreach (var pair in cost)
        {
            int available = request.Available(pair.Key);
            if (available < pair.Value)
                return false;
            before[pair.Key] = available;
        }
        return true;
    }

    [HarmonyPatch(typeof(SushiBarResultAnimManager), nameof(SushiBarResultAnimManager.Play))]
    private static class SkipIntermediateAnimation
    {
        private static bool Prefix() => !suppressAnimation;
    }
}
