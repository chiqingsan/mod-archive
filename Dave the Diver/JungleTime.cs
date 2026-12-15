using HarmonyLib;
using JDLC;

namespace DaveQoLPack;

internal static class JungleTime
{
    [ThreadStatic] private static IntPtr pendingTick;

    internal static void Install(Harmony harmony)
    {
        harmony.CreateClassProcessor(typeof(TrackTimerTick)).Patch();
        harmony.CreateClassProcessor(typeof(ScaleTimerTick)).Patch();
    }

    [HarmonyPatch(typeof(JungleTimeController._TimerRoutine_d__159), nameof(JungleTimeController._TimerRoutine_d__159.MoveNext))]
    private static class TrackTimerTick
    {
        private static void Prefix(JungleTimeController._TimerRoutine_d__159 __instance, out IntPtr __state)
        {
            __state = pendingTick;
            pendingTick = __instance.__4__this.Pointer;
        }

        private static Exception Finalizer(IntPtr __state, Exception __exception)
        {
            pendingTick = __state;
            return __exception;
        }
    }

    [HarmonyPatch(typeof(JungleTimeController), nameof(JungleTimeController.AddTime))]
    private static class ScaleTimerTick
    {
        private static void Prefix(JungleTimeController __instance, ref float __0)
        {
            if (pendingTick != __instance.Pointer)
                return;

            // Consume the automatic tick so time spent by events raised within AddTime keeps its original value.
            pendingTick = IntPtr.Zero;
            int extension = Plugin.Instance.Options.JungleTimeExtension.Value;
            if (extension > 0 && __instance.CurrentTimeSection is JungleTimeSection.Jungle_Day or JungleTimeSection.Jungle_Night)
                __0 /= 1f + extension / 100f;
        }
    }
}
