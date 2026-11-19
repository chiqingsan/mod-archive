using BepInEx;
using DR.AI;
using DR.Save;
using DR.Title;
using HarmonyLib;
using System.Text.Json;
using UnityEngine;

namespace DaveQoLPack;

internal static class DiveProgress
{
    private static readonly ProgressStore store = new(Path.Combine(Paths.BepInExRootPath, "data", Plugin.Id));
    private static readonly Dictionary<int, int> pending = new();
    private static readonly HashSet<int> caught = new();
    private static ProgressSnapshot progress = new();
    private static string loadedSlotPath;
    private static string autoSlotPath;
    private static bool suspended;
    private static int loadGeneration;
    private static int diveGeneration;
    private static bool dive;
    private static bool returnedAlive;
    private static bool readyToCommit;
    private static float baseCapacity;
    private static bool countCapacity;
    private static IntPtr resultRoutine;
    [ThreadStatic] private static bool loadingAutosave;
    [ThreadStatic] private static string loadingAutosavePath;

    internal static bool IsTracking => dive && !suspended && loadedSlotPath is not null && !returnedAlive;

    internal static int Count(int fishId) =>
        progress.Fish.GetValueOrDefault(fishId) + pending.GetValueOrDefault(fishId);

    internal static bool WasCaught(int instanceId) => caught.Contains(instanceId);

    internal static void Capture(int fishId, int instanceId, FishAISystem fish)
    {
        if (!IsTracking || !caught.Add(instanceId))
            return;
        int pendingCount = pending.GetValueOrDefault(fishId);
        int prior = progress.Fish.GetValueOrDefault(fishId) + pendingCount;
        pending[fishId] = pendingCount + 1;
        var options = Plugin.Instance.Options;
        if (!options.CatchNotice.Value || prior >= options.MaxStarsAt.Value)
            return;
        int total = prior + 1;
        var info = fish.FishInfo;
        string nameKey = info.NameTextID;
        string name = string.IsNullOrEmpty(nameKey) ? info.FishName : nameKey.ToDataText();
        var text = SettingsText.ForGame();
        int target = total <= options.PlusOneAt.Value ? options.PlusOneAt.Value : options.MaxStarsAt.Value;
        string detail = total == options.MaxStarsAt.Value ? text["FishNoticeThree"] :
            total == options.PlusOneAt.Value ? text["FishNoticePlusOne"] : null;
        NoticeBar.Show(string.Format(text.Culture, text["FishNoticeMain"], name, total, target), detail, fromCatch: true);
    }

    private static void ClearDive()
    {
        diveGeneration++;
        pending.Clear();
        caught.Clear();
        dive = returnedAlive = readyToCommit = countCapacity = false;
        resultRoutine = IntPtr.Zero;
        baseCapacity = 0;
        NoticeBar.ClearCatch();
    }

    private static void ClearBinding()
    {
        loadGeneration++;
        suspended = false;
        loadedSlotPath = autoSlotPath = null;
        progress = new ProgressSnapshot();
        ClearDive();
    }

    private static string AutoPath(SaveSystem system) => system.GetSaveFilePath(SaveDataType.GameData, 0, SaveSlotType.Auto);

    private static bool IsSamePath(string left, string right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private static void Bind(SaveSystem system, string file, bool isAuto)
    {
        try
        {
            string fingerprint = ProgressStore.Fingerprint(file);
            if (fingerprint is null)
                return;
            string autoPath = AutoPath(system);
            // The native rotating auto backups are versions of auto slot zero. Manual slots never
            // use this lookup, even when they contain the same bytes as an automatic save.
            progress = store.Read(isAuto ? autoPath : file, fingerprint);
            loadedSlotPath = file;
            autoSlotPath = autoPath;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Plugin.Instance.Log.LogError($"Could not read save progress: {error.Message}");
        }
    }

    private static void OnSave(string file, string fingerprint)
    {
        try
        {
            var snapshot = progress;
            if (readyToCommit)
            {
                snapshot = new ProgressSnapshot
                {
                    Fish = new Dictionary<int, int>(progress.Fish),
                    ExtraCapacity = progress.ExtraCapacity
                };
                foreach (var pair in pending)
                    snapshot.Fish[pair.Key] = snapshot.Fish.GetValueOrDefault(pair.Key) + pair.Value;
                if (countCapacity)
                {
                    var options = Plugin.Instance.Options;
                    snapshot.ExtraCapacity = ProgressStore.AddCapacity(snapshot.ExtraCapacity,
                        baseCapacity, options.CargoPerDive.Value, options.CargoCap.Value);
                }
                progress = snapshot;
                ClearDive();
            }
            if (snapshot.Fish.Count > 0 || snapshot.ExtraCapacity > 0)
                store.Write(file, fingerprint, snapshot);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Plugin.Instance.Log.LogError($"Could not write save progress: {error.Message}");
            NoticeBar.Show(SettingsText.ForGame()["ProgressSaveFailed"]);
        }
    }

    internal static void Install(Harmony harmony)
    {
        harmony.CreateClassProcessor(typeof(LoadSlot)).Patch();
        harmony.CreateClassProcessor(typeof(LoadAutomatic)).Patch();
        harmony.CreateClassProcessor(typeof(CaptureAutosavePath)).Patch();
        harmony.CreateClassProcessor(typeof(ResetNewGame)).Patch();
        harmony.CreateClassProcessor(typeof(ReturnToTitle)).Patch();
        harmony.CreateClassProcessor(typeof(ContinueFromTitle)).Patch();
        harmony.CreateClassProcessor(typeof(SaveAutomatic)).Patch();
        harmony.CreateClassProcessor(typeof(SaveAll)).Patch();
        harmony.CreateClassProcessor(typeof(SaveLoadedSlot)).Patch();
        harmony.CreateClassProcessor(typeof(BeginDive)).Patch();
        harmony.CreateClassProcessor(typeof(InitializeCargo)).Patch();
        harmony.CreateClassProcessor(typeof(LeaveDive)).Patch();
        harmony.CreateClassProcessor(typeof(WatchDiveResult)).Patch();
        harmony.CreateClassProcessor(typeof(FinishDive)).Patch();
    }

    [HarmonyPatch(typeof(SaveSystem), nameof(SaveSystem.LoadGameDataFromSlot))]
    private static class LoadSlot
    {
        private static void Prefix() => ClearBinding();

        private static void Postfix(SaveSystem __instance, int slotIndex, SaveSlotType slotType, bool __result)
        {
            if (__result)
                Bind(__instance, __instance.GetSaveFilePath(SaveDataType.GameData, slotIndex, slotType),
                    slotType == SaveSlotType.Auto);
        }
    }

    [HarmonyPatch(typeof(SaveSystem), nameof(SaveSystem.LoadAllData))]
    private static class LoadAutomatic
    {
        private static void Prefix()
        {
            ClearBinding();
            loadingAutosavePath = null;
            loadingAutosave = true;
        }

        private static Exception Finalizer(SaveSystem __instance, Exception __exception)
        {
            string path = loadingAutosavePath;
            loadingAutosave = false;
            loadingAutosavePath = null;
            if (__exception is null && path is not null)
            {
                var manager = __instance.GameDataManager;
                if (!manager.IsPrevLoadFailed && manager.GameSave is { LastUpdateLocalTime: > 0 })
                    Bind(__instance, path, isAuto: true);
            }
            return __exception;
        }
    }

    [HarmonyPatch(typeof(SaveSystem), nameof(SaveSystem.GetSaveFilePath),
        typeof(SaveDataType), typeof(int), typeof(SaveSlotType))]
    private static class CaptureAutosavePath
    {
        private static void Postfix(SaveDataType dataType, SaveSlotType slotType, string __result)
        {
            // The native load loop tries each autosave path and exits at the first successful decode.
            if (loadingAutosave && dataType == SaveDataType.GameData && slotType == SaveSlotType.Auto)
                loadingAutosavePath = __result;
        }
    }

    [HarmonyPatch(typeof(SaveSystem), nameof(SaveSystem.ResetDataOnNewGame))]
    private static class ResetNewGame
    {
        private static void Prefix() => ClearBinding();
    }

    [HarmonyPatch(typeof(SceneLoader), nameof(SceneLoader.GoToTitle))]
    private static class ReturnToTitle
    {
        private static void Prefix()
        {
            // Continue can use the SaveData already in memory, without issuing another load.
            // Suspend this binding until Continue; explicit loads and new game replace it.
            suspended = true;
            loadGeneration++;
            ClearDive();
        }
    }

    [HarmonyPatch(typeof(TitleManager), nameof(TitleManager.ContinueGame))]
    private static class ContinueFromTitle
    {
        private static void Prefix() => suspended = false;
    }

    private readonly record struct SaveWrite(string Path, string Before, int Load, int Dive);

    private static SaveWrite BeforeSave(string file)
    {
        try
        {
            return new SaveWrite(file, ProgressStore.Fingerprint(file), loadGeneration, diveGeneration);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Plugin.Instance.Log.LogError($"Could not identify the native save: {error.Message}");
            return default;
        }
    }

    private static void AfterSave(SaveWrite write)
    {
        if (write.Path is null || write.Load != loadGeneration || write.Dive != diveGeneration)
            return;
        try
        {
            string fingerprint = ProgressStore.Fingerprint(write.Path);
            if (fingerprint is null || fingerprint == write.Before)
                return;
            if (loadedSlotPath is null)
            {
                loadedSlotPath = autoSlotPath = write.Path;
                return;
            }
            OnSave(write.Path, fingerprint);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Plugin.Instance.Log.LogError($"Could not verify the native save: {error.Message}");
        }
    }

    private static SaveWrite BeforeAutomaticSave(SaveSystem system)
    {
        if (suspended)
            return default;
        string file = AutoPath(system);
        return IsSamePath(file, autoSlotPath) || (loadedSlotPath is null && system.IsGameLoaded)
            ? BeforeSave(file) : default;
    }

    [HarmonyPatch(typeof(SaveSystem), nameof(SaveSystem.SaveGameData))]
    private static class SaveAutomatic
    {
        private static void Prefix(SaveSystem __instance, out SaveWrite __state) =>
            __state = BeforeAutomaticSave(__instance);

        private static void Postfix(bool __result, SaveWrite __state)
        {
            if (__result)
                AfterSave(__state);
        }
    }

    [HarmonyPatch(typeof(SaveSystem), nameof(SaveSystem.SaveAllData))]
    private static class SaveAll
    {
        private static void Prefix(SaveSystem __instance, out SaveWrite __state) =>
            __state = BeforeAutomaticSave(__instance);

        // SaveAllData returns void, so the changed native file fingerprint is the success signal.
        private static void Postfix(SaveWrite __state) => AfterSave(__state);
    }

    [HarmonyPatch(typeof(SaveSystem), nameof(SaveSystem.SaveGameDataInSlot), typeof(int), typeof(bool), typeof(SaveSlotType))]
    private static class SaveLoadedSlot
    {
        private static void Prefix(SaveSystem __instance, int slotIndex, SaveSlotType slotType, out SaveWrite __state)
        {
            string file = __instance.GetSaveFilePath(SaveDataType.GameData, slotIndex, slotType);
            __state = !suspended && slotType != SaveSlotType.Auto && IsSamePath(file, loadedSlotPath)
                ? BeforeSave(file) : default;
        }

        private static void Postfix(bool __result, SaveWrite __state)
        {
            if (__result)
                AfterSave(__state);
        }
    }

    [HarmonyPatch(typeof(InGameManager), nameof(InGameManager.GotoInGame))]
    private static class BeginDive
    {
        private static void Prefix()
        {
            ClearDive();
            Diagnostics.BeginDive();
        }
    }

    [HarmonyPatch(typeof(LootBox), nameof(LootBox.Load))]
    private static class InitializeCargo
    {
        private static void Postfix(LootBox __instance)
        {
            if (suspended || loadedSlotPath is null)
                return;
            // LootBox.Load is an underwater entry. A repeat within the same trip keeps its tally.
            // An entry after a return also handles routes that do not use GotoInGame.
            if (returnedAlive)
                ClearDive();
            if (!dive)
            {
                dive = true;
                var options = Plugin.Instance.Options;
                countCapacity = options.Cargo.Value;
            }
            // The native Load path rebuilds this field from the current player status.
            float nativeCapacity = __instance.m_WeightMax;
            baseCapacity = Math.Max(0, nativeCapacity - __instance.WeightParameter);
            float growth = countCapacity ? progress.ExtraCapacity : 0f;
            if (growth > 0f)
                __instance.m_WeightMax = nativeCapacity + growth;

            if (growth <= 0f)
                return;
            float weight = __instance.weight;
            __instance.m_LootBoxEventListener?.OnUpdateWeight(weight, weight, __instance.weightMax);
            __instance.RefreshOverweight();
        }
    }

    [HarmonyPatch(typeof(LobbyPostRoutine), nameof(LobbyPostRoutine.StartDiveResultProcess))]
    private static class WatchDiveResult
    {
        private static void Postfix(Il2CppSystem.Collections.IEnumerator __result)
        {
            if (dive && returnedAlive)
                resultRoutine = __result.Pointer;
        }
    }

    [HarmonyPatch(typeof(InGameManager), nameof(InGameManager.GoToLobby))]
    private static class LeaveDive
    {
        private static void Prefix(bool isPlayerDead)
        {

            NoticeBar.ClearCatch();
            if (isPlayerDead)
                ClearDive();
            else if (dive)
                returnedAlive = true;
        }
    }

    [HarmonyPatch(typeof(LobbyPostRoutine._StartDiveResultProcess_d__19), "MoveNext")]
    private static class FinishDive
    {
        private static void Postfix(LobbyPostRoutine._StartDiveResultProcess_d__19 __instance, bool __result)
        {
            if (!__result && dive && returnedAlive && __instance.Pointer == resultRoutine)
                readyToCommit = true;
        }
    }
}







