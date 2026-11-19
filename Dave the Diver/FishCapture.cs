using DR.AI;
using HarmonyLib;

namespace DaveQoLPack;

[HarmonyPatch(typeof(FishAISystem), nameof(FishAISystem.AddDropItem_Impl))]
internal static class FishCapture
{
    private static int depth;
    private static bool accepted;

    private struct State
    {
        internal int FishId, InstanceId;
        internal bool Active;
    }

    private static void Prefix(FishAISystem __instance, ref int bonusGrade, out State __state)
    {
        __state = default;
        if (depth != 0 || !DiveProgress.IsTracking || !Plugin.Instance.Options.Fishing.Value ||
            __instance.FishInfo is not { } info || info.FishCollectionNotAvailable)
            return;
        var options = Plugin.Instance.Options;
        __state = new State { FishId = info.TID, InstanceId = __instance.GetInstanceID(), Active = true };
        depth++;
        accepted = false;
        int previous = DiveProgress.Count(info.TID);
        if (DiveProgress.WasCaught(__state.InstanceId))
            previous--;
        bonusGrade = ProgressStore.GetBonusGrade(previous, bonusGrade,
            options.PlusOneAt.Value, options.MaxStarsAt.Value, LootBox.k_NoneBonusGrade, LootBox.k_HighBonusGrade);
    }

    private static Exception Finalizer(FishAISystem __instance, State __state, Exception __exception)
    {
        if (!__state.Active)
            return __exception;
        depth--;
        if (__exception is null && accepted)
            DiveProgress.Capture(__state.FishId, __state.InstanceId, __instance);
        return __exception;
    }

    internal static void Install(Harmony harmony)
    {
        harmony.CreateClassProcessor(typeof(FishCapture)).Patch();
        harmony.CreateClassProcessor(typeof(ConfirmLoot)).Patch();
        harmony.CreateClassProcessor(typeof(ConfirmForcedLoot)).Patch();
    }

    [HarmonyPatch(typeof(LootBox), nameof(LootBox.Add))]
    private static class ConfirmLoot
    {
        private static void Postfix(bool __result)
        {
            if (depth > 0 && __result)
                accepted = true;
        }
    }

    [HarmonyPatch(typeof(LootBox), nameof(LootBox.AddIgnoreOverloaded))]
    private static class ConfirmForcedLoot
    {
        private static void Postfix(bool __result)
        {
            if (depth > 0 && __result)
                accepted = true;
        }
    }
}
