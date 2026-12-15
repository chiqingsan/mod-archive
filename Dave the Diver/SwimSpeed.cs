using HarmonyLib;
using UnityEngine;

namespace DaveQoLPack;

// Swim speed is a postfix multiplier on the player's own move speed calculation. It is applied only
// while underwater in a real dive, after the native speed (including cargo slowdown) is computed.
internal static class SwimSpeed
{
    private static float nextProbe;

    internal static void Install(Harmony harmony) =>
        harmony.CreateClassProcessor(typeof(MultiplyMoveSpeed)).Patch();

    [HarmonyPatch(typeof(PlayerCharacter), nameof(PlayerCharacter.DetermineMoveSpeed))]
    private static class MultiplyMoveSpeed
    {
        private static void Postfix(PlayerCharacter __instance, ref float __result)
        {
            var options = Plugin.Instance.Options;
            float native = __result;
            var player = InGameManager.hasInstance ? InGameManager.TryGetPlayerCharacter : null;
            bool diving = options.Swim.Value && player && player.Pointer == __instance.Pointer &&
                InGameManager.Instance.IsLoadedAll &&
                !__instance.IsActionLock && !__instance.IsScenarioPlaying;
            var breath = diving ? __instance.BreathHandler : null;
            if (breath is null || breath.isAboveSealevel)
            {
                Probe(native, native);
                return;
            }

            float bonus = Math.Min(DiveProgress.SwimBonus, options.SwimCap.Value);
            if (bonus > 0f)
                __result = native * (1f + bonus / 100f);
            Probe(native, __result);
        }
    }

    private static void Probe(float native, float result)
    {
        if (!Diagnostics.Enabled || Time.unscaledTime < nextProbe)
            return;
        nextProbe = Time.unscaledTime + 2f;
        var player = InGameManager.hasInstance ? InGameManager.TryGetPlayerCharacter : null;
        var breath = player ? player.BreathHandler : null;
        Diagnostics.Note($"swim native={native:0.00} result={result:0.00} " +
            $"bonus={DiveProgress.SwimBonus:0.#} above={(breath is null || breath.isAboveSealevel)}");
    }
}



