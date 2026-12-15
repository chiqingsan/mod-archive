using HarmonyLib;

namespace DaveQoLPack;

[HarmonyPatch(typeof(CrabTrapObject), nameof(CrabTrapObject.Update))]
internal static class InstantCrabTraps
{
    internal static void Install(Harmony harmony) =>
        harmony.CreateClassProcessor(typeof(InstantCrabTraps)).Patch();

    private static void Prefix(CrabTrapObject __instance)
    {
        if (!Plugin.Instance.Options.InstantCrabTraps.Value ||
            __instance.currentState != CrabTrapObject.CrabTrapState.SetUp)
            return;

        // The native Update uses a strict greater-than check and enables collection on completion.
        float completeTime = __instance.completeTime;
        if (__instance.timer <= completeTime)
            __instance.timer = completeTime + 1f;
    }
}
