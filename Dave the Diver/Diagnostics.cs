using HarmonyLib;
using Interaction.Escape;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DaveQoLPack;

// The native death hook logs immediately. A low-frequency probe catches paths that skip that hook.
internal static class Diagnostics
{
    private static bool deathLogged;
    private static float nextDeathCheck;
    private static bool tracingEntry;
    private static bool zeroOxygenLogged;
    private static int diveNumber;
    private static int entryNumber;
    private static int oxygenWrites;
    private static float entryDeadline;
    private static bool loggedReady;
    private static bool loggedUnderwater;
    private static bool loggedZeroState;
    private static string lastReturn;

    internal static bool Enabled => Plugin.Instance.Options.DiveProbe.Value;

    internal static void Install(Harmony harmony)
    {
        harmony.CreateClassProcessor(typeof(DeathProbe)).Patch();
        harmony.CreateClassProcessor(typeof(PlayerInitProbe)).Patch();
        harmony.CreateClassProcessor(typeof(OxygenWriteProbe)).Patch();
        harmony.CreateClassProcessor(typeof(PlayerRestoreProbe)).Patch();
        harmony.CreateClassProcessor(typeof(SceneRouteProbe)).Patch();
        harmony.CreateClassProcessor(typeof(EscapePodProbe)).Patch();
    }

    internal static void Update()
    {
        if (!Enabled)
            return;
        if (tracingEntry)
            SampleEntry();
        if (deathLogged)
            return;
        float now = Time.unscaledTime;
        if (now < nextDeathCheck)
            return;
        nextDeathCheck = now + 0.25f;
        if (!InGameManager.hasInstance || !InGameManager.Instance.IsLoadedAll)
            return;
        var player = InGameManager.TryGetPlayerCharacter;
        if (player && player.BreathHandler is { m_HP: >= 0f, MaxHP: > 0f } && player.IsRealDead())
        {
            deathLogged = true;
            Plugin.Instance.Log.LogWarning(State("real-dead"));
            EntryNote("confirmed death");
            tracingEntry = false;
        }
    }

    internal static void BeginDive(string sceneId, bool unloadActive)
    {
        deathLogged = false;
        nextDeathCheck = 0f;
        tracingEntry = Enabled;
        if (!Enabled)
            return;
        diveNumber++;
        entryNumber = 0;
        ResetEntry();
        var options = Plugin.Instance.Options;
        EntryNote($"depart target={sceneId} unload={unloadActive} " +
            $"cargo={options.Cargo.Value} schools={options.FishSchoolVariety.Value} " +
            $"swim={options.Swim.Value} pickup={options.AutoPickup.Value} previousReturn={lastReturn ?? "none"}");
        lastReturn = null;
    }

    internal static void ReturnToLobby(bool isPlayerDead)
    {
        if (!Enabled)
            return;
        var box = LootBox.hasInstance ? LootBox.Instance : null;
        lastReturn = $"dive={diveNumber} frame={Time.frameCount} scene={SceneManager.GetActiveScene().name} " +
            $"deadExit={isPlayerDead} overCapacity={(box is null ? null : (bool?)(box.weight > box.weightMax))}";
        EntryNote($"return {lastReturn}");
        tracingEntry = false;
    }

    private static void ResetEntry()
    {
        tracingEntry = true;
        zeroOxygenLogged = false;
        oxygenWrites = 0;
        loggedReady = loggedUnderwater = loggedZeroState = false;
        entryDeadline = Time.unscaledTime + 30f;
    }

    private static void SampleEntry()
    {
        if (Time.unscaledTime >= entryDeadline)
        {
            EntryNote("entry probe finished");
            tracingEntry = false;
            return;
        }
        if (!InGameManager.hasInstance)
            return;
        var player = InGameManager.TryGetPlayerCharacter;
        if (!player || player.BreathHandler is not { } breath)
            return;
        if (!loggedZeroState && breath.m_HP == 0f && breath.MaxHP > 0f)
        {
            loggedZeroState = true;
            EntryNote("observed zero oxygen with initialized maximum");
        }
        if (SceneLoader.IsSceneLoading || !InGameManager.Instance.IsLoadedAll)
            return;
        if (!loggedReady)
        {
            loggedReady = true;
            entryDeadline = Time.unscaledTime + 8f;
            EntryNote("scene ready");
        }
        if (!loggedUnderwater && !breath.isAboveSealevel)
        {
            loggedUnderwater = true;
            EntryNote("first underwater sample");
        }
    }

    internal static void EntryNote(string message, PlayerCharacter player = null)
    {
        if (!Enabled)
            return;
        player ??= InGameManager.hasInstance ? InGameManager.TryGetPlayerCharacter : null;
        var breath = player ? player.BreathHandler : null;
        string identity = player ? $"player={player.GetInstanceID()}" : "player=none";
        if (breath)
            identity += $" breathId={breath.GetInstanceID()} rawHP={breath.m_HP:R} " +
                $"above={breath.isAboveSealevel} hpUpdate={breath.m_IsHPUpdate}";
        Plugin.Instance.Log.LogInfo($"[entry] dive={diveNumber} entry={entryNumber} frame={Time.frameCount} " +
            $"scene={SceneManager.GetActiveScene().name} day={InGameManager.AppliedDayTimeState} " +
            $"{message} | {identity} {State(null, player)}");
    }

    internal static void Note(string message)
    {
        if (!Enabled)
            return;
        Plugin.Instance.Log.LogInfo($"[diag] {message} | {State(null)}");
    }

    internal static string State(string tag, PlayerCharacter player = null)
    {
        player ??= InGameManager.hasInstance ? InGameManager.TryGetPlayerCharacter : null;
        if (!player)
            return tag is null ? "player=null" : $"[diag] {tag} player=null";
        var breath = player.BreathHandler;
        // The native HP getter writes MaxHP back when m_HP is still the initialization sentinel.
        float rawOxygen = breath ? breath.m_HP : -1f;
        float maxOxygen = breath ? breath.MaxHP : -1f;
        bool oxygenInitialized = rawOxygen >= 0f && maxOxygen > 0f;
        string dead = oxygenInitialized ? player.IsDead().ToString() : "unknown";
        string realDead = oxygenInitialized ? player.IsRealDead().ToString() : "unknown";
        var box = LootBox.hasInstance ? LootBox.Instance : null;
        var position = player.transform.position;
        string prefix = tag is null ? "[diag]" : $"[diag] {tag}";
        return $"{prefix} breath={rawOxygen:0.0}/{maxOxygen:0.0} dead={dead} real={realDead} " +
            $"weight={(box is null ? -1f : box.weight):0.0}/{(box is null ? -1f : box.weightMax):0.0} " +
            $"pos={position.x:0.0},{position.y:0.0}";
    }

    [HarmonyPatch(typeof(InGameManager), nameof(InGameManager.InitPlayerCharacter))]
    private static class PlayerInitProbe
    {
        private static void Prefix()
        {
            if (!Enabled)
                return;
            entryNumber++;
            ResetEntry();
            EntryNote("player init enter");
        }

        private static void Postfix() => EntryNote("player init exit");
    }

    [HarmonyPatch(typeof(PlayerCharacter), nameof(PlayerCharacter.SetCharacterWithPlayerData))]
    private static class PlayerRestoreProbe
    {
        private static void Prefix(PlayerCharacter __instance, bool keepPlayerHP)
        {
            if (tracingEntry)
                EntryNote($"restore player enter keepHP={keepPlayerHP}", __instance);
        }

        private static void Postfix(PlayerCharacter __instance, bool keepPlayerHP)
        {
            if (tracingEntry)
                EntryNote($"restore player exit keepHP={keepPlayerHP}", __instance);
        }
    }

    [HarmonyPatch(typeof(PlayerBreathHandler), nameof(PlayerBreathHandler.SetHP), typeof(float))]
    private static class OxygenWriteProbe
    {
        private static void Prefix(PlayerBreathHandler __instance, float __0, out PlayerCharacter __state)
        {
            __state = null;
            if (!Enabled || !tracingEntry || (__0 > 0f ? oxygenWrites >= 6 : zeroOxygenLogged))
                return;
            var player = InGameManager.TryGetPlayerCharacter;
            if (!player || player.BreathHandler?.Pointer != __instance.Pointer)
                return;
            if (__0 > 0f)
                oxygenWrites++;
            else
                zeroOxygenLogged = true;
            __state = player;
            EntryNote($"SetHP enter request={__0:R}", player);
        }

        private static void Postfix(float __0, PlayerCharacter __state)
        {
            if (__state)
                EntryNote($"SetHP exit request={__0:R}", __state);
        }
    }

    [HarmonyPatch(typeof(ScenarioManager), nameof(ScenarioManager.SceneTransitionCutsceneSequence))]
    private static class SceneRouteProbe
    {
        private static void Prefix(MoveSceneType type, string sceneID)
        {
            if (Enabled)
                EntryNote($"transition route={type} target={sceneID}");
        }
    }

    [HarmonyPatch(typeof(EscapePod), nameof(EscapePod.PlayerMoveToEntrance))]
    private static class EscapePodProbe
    {
        private static void Prefix() => EntryNote("escape pod entrance");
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
