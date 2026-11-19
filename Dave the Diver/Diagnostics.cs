using HarmonyLib;
using UnityEngine;

namespace DaveQoLPack;

// The native death hook logs immediately. A low-frequency probe catches paths that skip that hook.
internal static class Diagnostics
{
    private static bool deathLogged;
    private static float nextDeathCheck;

    internal static bool Enabled => Plugin.Instance.Options.DiveProbe.Value;

    internal static void Install(Harmony harmony) =>
        harmony.CreateClassProcessor(typeof(DeathProbe)).Patch();

    internal static void Update()
    {
        if (!Enabled || deathLogged)
            return;
        float now = Time.unscaledTime;
        if (now < nextDeathCheck)
            return;
        nextDeathCheck = now + 0.25f;
        if (!InGameManager.hasInstance || !InGameManager.Instance.IsLoadedAll)
            return;
        var player = InGameManager.TryGetPlayerCharacter;
        if (player && player.IsRealDead())
        {
            deathLogged = true;
            Plugin.Instance.Log.LogWarning(State("real-dead"));
        }
    }

    internal static void BeginDive()
    {
        deathLogged = false;
        nextDeathCheck = 0f;
    }

    internal static void Note(string message)
    {
        if (!Enabled)
            return;
        Plugin.Instance.Log.LogInfo($"[diag] {message} | {State(null)}");
    }

    internal static string State(string tag)
    {
        var player = InGameManager.TryGetPlayerCharacter;
        if (!player)
            return tag is null ? "player=null" : $"[diag] {tag} player=null";
        var breath = player.BreathHandler;
        var box = LootBox.Instance;
        var position = player.transform.position;
        string prefix = tag is null ? "[diag]" : $"[diag] {tag}";
        return $"{prefix} breath={(breath is null ? -1f : breath.HP):0.0}/" +
            $"{(breath is null ? -1f : breath.MaxHP):0.0} dead={player.IsDead()} real={player.IsRealDead()} " +
            $"weight={(box is null ? -1f : box.weight):0.0}/{(box is null ? -1f : box.weightMax):0.0} " +
            $"pos={position.x:0.0},{position.y:0.0}";
    }

    [HarmonyPatch(typeof(PlayerCharacter), nameof(PlayerCharacter.Freeze_Die))]
    private static class DeathProbe
    {
        private static void Prefix()
        {
            if (!Enabled)
                return;
            deathLogged = true;
            Plugin.Instance.Log.LogWarning(State("Freeze_Die"));
        }
    }
}
