using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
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

        var sheet = RestaurantContext.FindOpenMenu(out var owner);
        if (!sheet || SceneLoader.IsSceneLoading ||
            TutorialManager.Instance is { IsActiveTutorialProceeding: true })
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
        if (kitchen is null)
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

        var request = new Batch { Owner = owner, Sheet = sheet, Kitchen = kitchen, Executor = executor, Text = text };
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

    internal static void Update()
    {
        var request = batch;
        if (request is null)
            return;
        if (!Plugin.Instance.Options.RecipeUpgrade.Value || !OwnsOpenMenu(request) ||
            !request.Executor || HasRecipePopup(request.Sheet))
        {
            Finish(request, "the recipe menu closed or changed");
            return;
        }

        int steps = 0;
        double deadline = Time.realtimeSinceStartupAsDouble + 0.003;
        try
        {
            var storage = IngredientsStorage.Instance;
            if (storage is null)
            {
                Finish(request, "ingredient storage unavailable");
                return;
            }
            for (int checkedRecipes = 0; checkedRecipes < RecipeChecksPerFrame && steps < UpgradeStepsPerFrame &&
                request.Recipes.Count != 0; checkedRecipes++)
            {
                if (checkedRecipes > 0 && Time.realtimeSinceStartupAsDouble >= deadline)
                    break;
                var pending = request.Recipes.Dequeue();
                var data = request.Kitchen[pending.Id];
                if (data is null || data.IsMaxLevel || !data.CanNextLevel())
                    continue;
                int level = data.studyLevel;
                if (!PrepareCost(request, storage, data, level))
                    continue;
                if (!ApplyOneLevel(request, storage, data, level, out string failure))
                {
                    Finish(request, failure);
                    return;
                }
                request.Levels++;
                if (!pending.AlreadyUpgraded)
                    request.Dishes++;
                steps++;
                if (!data.IsMaxLevel)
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

    private static bool OwnsOpenMenu(Batch request) =>
        !SceneLoader.IsSceneLoading && request.Owner && request.Owner.IsShow && !request.Owner.IsTransitioning &&
        request.Sheet && request.Sheet.isActiveAndEnabled && request.Owner.FocusSheet?.Pointer == request.Sheet.Pointer &&
        SushiBarKitchen.Instance?.Pointer == request.Kitchen.Pointer;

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
        if (request.Levels > 0 && OwnsOpenMenu(request))
        {
            try
            {
                request.Sheet.RefreshCellView();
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

    private static bool ApplyOneLevel(Batch request, IngredientsStorage storage, CookingStudyData data, int level,
        out string failure)
    {
        var panel = request.Executor;
        failure = null;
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

            if (data.studyLevel != level + 1)
            {
                failure = $"level stayed at {data.studyLevel}";
                return false;
            }
            foreach (var pair in request.Cost)
            {
                if (request.Before[pair.Key] - Available(storage, pair.Key) != pair.Value)
                {
                    failure = $"ingredient {pair.Key} usage mismatch";
                    return false;
                }
            }
            return true;
        }
        catch (Exception error)
        {
            failure = error.Message;
            return false;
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

    private static bool PrepareCost(Batch request, IngredientsStorage storage, CookingStudyData data, int level)
    {
        var ingredients = data.Recipe?.IngredientsList;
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
                CookingStudyData.GetRequiredIngredientsCount(level, item.quantity);
        }
        foreach (var pair in cost)
        {
            int available = Available(storage, pair.Key);
            if (available < pair.Value)
                return false;
            before[pair.Key] = available;
        }
        return true;
    }

    private static int Available(IngredientsStorage storage, int id)
    {
        var entry = storage[id];
        return entry is null ? 0 : entry.TotalCount();
    }

    [HarmonyPatch(typeof(SushiBarResultAnimManager), nameof(SushiBarResultAnimManager.Play))]
    private static class SkipIntermediateAnimation
    {
        private static bool Prefix() => !suppressAnimation;
    }
}
