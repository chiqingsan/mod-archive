using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DaveQoLPack;

internal static class JungleFilterRecovery
{
    private const float IdleDelay = 2f;
    private const float RecoveryInterval = 0.25f;
    private const float RecoveryPerSecond = 0.01f;
    // HazardLevelDefiner.OnExit writes this value. Low and negative difficulty differences can still drain the filter.
    private const int OutsideHazard = int.MinValue;

    private static IntPtr divePlayer;
    private static int diveScene;
    private static IntPtr chargingPlayer;
    private static int lastChargeFrame;
    private static float cleanSeconds;

    internal static void Install(Harmony harmony)
    {
        harmony.CreateClassProcessor(typeof(TrackNativeCharge)).Patch();
        harmony.CreateClassProcessor(typeof(RecoverIdleFilter)).Patch();
    }

    [HarmonyPatch(typeof(PlayerCharacter._ShieldChargeUpdate_d__767), nameof(PlayerCharacter._ShieldChargeUpdate_d__767.MoveNext))]
    private static class TrackNativeCharge
    {
        private static void Prefix(PlayerCharacter._ShieldChargeUpdate_d__767 __instance)
        {
            chargingPlayer = __instance.__4__this.Pointer;
            lastChargeFrame = Time.frameCount;
        }
    }

    [HarmonyPatch(typeof(PlayerCharacter), nameof(PlayerCharacter.Update))]
    private static class RecoverIdleFilter
    {
        private static void Postfix(PlayerCharacter __instance)
        {
            if (!Plugin.Instance.Options.JungleFilterRecovery.Value || SceneLoader.IsSceneLoading)
            {
                cleanSeconds = 0f;
                return;
            }

            if (!InGameManager.hasInstance || InGameManager.TryGetPlayerCharacter?.Pointer != __instance.Pointer)
                return;

            var scene = SceneManager.GetActiveScene();
            if (divePlayer != __instance.Pointer || diveScene != scene.handle)
            {
                divePlayer = __instance.Pointer;
                diveScene = scene.handle;
                cleanSeconds = 0f;
            }

            if (!__instance.isShieldInited || !InGameManager.Instance.IsLoadedAll ||
                !scene.name.StartsWith("DR_Jungle_Lake", StringComparison.Ordinal) ||
                !DiveProgress.HasLiveDiver(__instance) || __instance.BreathHandler.isAboveSealevel ||
                __instance.IsScenarioPlaying || __instance.DiffShieldLevel is not { Value: OutsideHazard } ||
                (chargingPlayer == __instance.Pointer && Time.frameCount - lastChargeFrame <= 1))
            {
                cleanSeconds = 0f;
                return;
            }

            if (Overlay.IsOpen || Time.timeScale == 0f || __instance.IsActionLock)
                return;

            float max = __instance.HazardShieldMaxHP;
            float current = __instance.HazardShieldHP;
            if (max <= 0f || current >= max)
            {
                cleanSeconds = Math.Min(cleanSeconds, IdleDelay);
                return;
            }

            cleanSeconds += Time.deltaTime;
            if (cleanSeconds < IdleDelay + RecoveryInterval)
                return;

            float target = Math.Min(max, current + max * RecoveryPerSecond * (cleanSeconds - IdleDelay));
            cleanSeconds = IdleDelay;
            __instance.ApplyShieldHP(target);
        }
    }
}
