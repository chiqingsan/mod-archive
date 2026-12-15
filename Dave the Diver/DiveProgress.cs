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
    private static readonly HashSet<int> caught = new();
    private static readonly Dictionary<int, List<int>> fishVariants = new();
    private static bool fishVariantsIndexed;
    private static readonly Dictionary<string, (ProgressSnapshot Snapshot, bool Replace)> pendingWrites =
        new(StringComparer.OrdinalIgnoreCase);
    private static ProgressSnapshot progress = new();
    private static SaveSystem bindSystem;
    private static string bindFile;
    private static bool bindIsAuto;
    private static bool loadedIsAuto;
    private static int bindTries;
    private static float bindNext;
    private static float nextWriteRetry;
    private static bool startingNewGame;
    private static string loadedSlotPath;
    private static string autoSlotPath;
    private static bool suspended;
    private static int loadGeneration;
    private static int diveGeneration;
    private static bool dive;
    private static bool returnedAlive;
    private static bool readyToCommit;
    private static float baseCapacity;
    private static float capacityMargin;
    private static bool countCapacity;
    private static LootBox pendingCargoRefresh;
    private static IntPtr resultRoutine;
    [ThreadStatic] private static bool loadingAutosave;
    [ThreadStatic] private static string loadingAutosavePath;
    [ThreadStatic] private static int confirmedSlotLoads;

    internal static bool IsTracking => dive && !suspended && loadedSlotPath is not null && !returnedAlive;
    internal static int DiveGeneration => diveGeneration;
    internal static bool HasLiveDiver(PlayerCharacter player) =>
        player && player.BreathHandler is { m_HP: > 0f, MaxHP: > 0f } &&
        !player.IsDead() && !player.IsRealDead();

    internal static float SwimBonus => progress.SwimBonus;

    internal static int Count(int collectionId)
    {
        if (!fishVariantsIndexed && DataManager.Instance.FishInfoDataDic is { Count: > 0 } fishData)
        {
            var entries = fishData.GetEnumerator();
            while (entries.MoveNext())
            {
                var fish = entries.Current.Value;
                int linkedId = fish.FishCollectionFishTID;
                if (linkedId <= 0 || linkedId == fish.TID || fish.FishCollectionNotAvailable)
                    continue;
                if (!fishVariants.TryGetValue(linkedId, out var variants))
                    fishVariants.Add(linkedId, variants = new List<int>());
                variants.Add(fish.TID);
            }
            fishVariantsIndexed = true;
        }

        // Keep saved buckets by encounter ID so old and new saves merge without counting twice.
        int total = progress.Fish.GetValueOrDefault(collectionId);
        if (fishVariants.TryGetValue(collectionId, out var linkedFish))
        {
            foreach (int fishId in linkedFish)
                total += progress.Fish.GetValueOrDefault(fishId);
        }
        return total;
    }

    internal static bool WasCaught(int instanceId) => caught.Contains(instanceId);

    internal static void Capture(int fishId, int collectionId, int instanceId, FishAISystem fish)
    {
        if (!IsTracking || !caught.Add(instanceId))
            return;
        int prior = Count(collectionId);
        int total = prior + 1;
        string file = loadedIsAuto ? autoSlotPath : loadedSlotPath;
        var fishCounts = new Dictionary<int, int>(progress.Fish);
        fishCounts[fishId] = fishCounts.GetValueOrDefault(fishId) + 1;
        progress = new ProgressSnapshot
        {
            Fish = fishCounts,
            ExtraCapacity = progress.ExtraCapacity,
            SwimBonus = progress.SwimBonus
        };
        bool notifyWriteFailure = !pendingWrites.ContainsKey(file);
        QueueWrite(file, progress);
        bool written = TryWrite(file, notify: notifyWriteFailure);
        if (Diagnostics.Enabled)
        {
            var caughtInfo = fish.FishInfo;
            Diagnostics.Note($"catch tid={fishId} name={caughtInfo.NameTextID} " +
                $"prior={prior} total={total} cardTid={collectionId} written={written}");
        }
        var options = Plugin.Instance.Options;
        if (!written || !options.CatchNotice.Value || prior >= options.MaxStarsAt.Value)
            return;
        var info = fish.FishInfo;
        string nameKey = info.NameTextID;
        string name = string.IsNullOrEmpty(nameKey) ? info.FishName : nameKey.ToDataText();
        var text = SettingsText.ForGame();
        int target = total <= options.PlusOneAt.Value ? options.PlusOneAt.Value : options.MaxStarsAt.Value;
        string detail = total == options.MaxStarsAt.Value ? text["FishNoticeThree"] :
            total == options.PlusOneAt.Value ? text["FishNoticePlusOne"] : null;
        NoticeBar.Show(string.Format(text.Culture, text["FishNoticeMain"], name, total, target), detail, fromCatch: true);
    }

    // The native code recomputes overloadedThreshold from its own base whenever weight changes, so
    // the pickup gate has to be raised for the duration of the check instead of only at dive entry.
    internal static float OverloadThreshold(LootBox box)
    {
        if (!countCapacity || progress.ExtraCapacity <= 0f)
            return 0f;
        return box.weightMax + capacityMargin;
    }

    private static void ClearDive()
    {
        diveGeneration++;
        caught.Clear();
        fishVariants.Clear();
        fishVariantsIndexed = false;
        dive = returnedAlive = readyToCommit = countCapacity = false;
        pendingCargoRefresh = null;
        resultRoutine = IntPtr.Zero;
        baseCapacity = 0;
        NoticeBar.ClearCatch();
    }

    private static void ClearBinding()
    {
        loadGeneration++;
        bindFile = null;
        bindTries = 0;
        bindNext = 0f;
        suspended = false;
        startingNewGame = false;
        loadedSlotPath = autoSlotPath = null;
        progress = new ProgressSnapshot();
        ClearDive();
    }

    private static string AutoPath(SaveSystem system) => system.GetSaveFilePath(SaveDataType.GameData, 0, SaveSlotType.Auto);

    private static bool IsSamePath(string left, string right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private static void Bind(SaveSystem system, string file, bool isAuto)
    {
        bindSystem = system;
        bindFile = file;
        bindIsAuto = isAuto;
        bindTries = 0;
        bindNext = 0f;
        TryBind();
    }

    private static void TryBind()
    {
        if (bindFile is null)
            return;
        try
        {
            string autoPath = AutoPath(bindSystem);
            // One snapshot per slot: rotating auto backups and manual slots read the same record, so
            // loading a different version of the same save cannot fall back to an older state.
            string progressPath = bindIsAuto ? autoPath : bindFile;
            progress = pendingWrites.TryGetValue(progressPath, out var pendingWrite)
                ? pendingWrite.Snapshot : store.ReadSlot(progressPath);
            loadedSlotPath = bindFile;
            autoSlotPath = autoPath;
            loadedIsAuto = bindIsAuto;
            suspended = false;
            bindFile = null;
            if (Diagnostics.Enabled)
            {
                int total = 0;
                foreach (var pair in progress.Fish)
                    total += pair.Value;
                Diagnostics.Note($"bind slot={(bindIsAuto ? autoPath : loadedSlotPath)} fish={progress.Fish.Count} sum={total}");
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            bindTries++;
            bindNext = Time.unscaledTime + 0.25f;
            if (bindTries >= 8)
            {
                Plugin.Instance.Log.LogError($"Could not read save progress: {error.Message}");
                bindFile = null;
            }
            else
            {
                Plugin.Instance.Log.LogWarning($"Progress bind retry {bindTries}: {error.Message}");
            }
        }
    }

    internal static void Update()
    {
        if (bindFile is not null && Time.unscaledTime >= bindNext)
            TryBind();
        if (pendingCargoRefresh is not null)
            RefreshCargoWhenReady();
        if (pendingWrites.Count == 0 || Time.unscaledTime < nextWriteRetry)
            return;
        foreach (string path in pendingWrites.Keys.ToArray())
            TryWrite(path);
    }

    // Old builds keyed captures by fish TID. Merge those entries into the encyclopedia key so the
    // existing progress survives the switch to FishCollectionFishTID.
    private static bool MigrateCollectionKeys(ProgressSnapshot snapshot)
    {
        var data = DataManager.Instance;
        if (data is null || snapshot.Fish.Count == 0)
            return false;
        var remapped = new Dictionary<int, int>(snapshot.Fish.Count);
        bool changed = false;
        foreach (var pair in snapshot.Fish)
        {
            int key = pair.Key;
            var info = data.GetFishData(pair.Key);
            if (info is not null && info.FishCollectionFishTID > 0)
            {
                key = info.FishCollectionFishTID;
                if (key != pair.Key)
                    changed = true;
            }
            remapped[key] = remapped.GetValueOrDefault(key) + pair.Value;
        }
        if (changed)
            snapshot.Fish = remapped;
        return changed;
    }

    private static void CommitDive()
    {
        if (!readyToCommit || !dive)
            return;
        string file = loadedIsAuto ? autoSlotPath : loadedSlotPath;
        if (file is null)
            return;
        var snapshot = new ProgressSnapshot
        {
            Fish = progress.Fish,
            ExtraCapacity = progress.ExtraCapacity,
            SwimBonus = progress.SwimBonus
        };
        var options = Plugin.Instance.Options;
        if (countCapacity)
            snapshot.ExtraCapacity = ProgressStore.AddCapacity(snapshot.ExtraCapacity,
                baseCapacity, options.CargoPerDive.Value, options.CargoCap.Value);
        if (options.Swim.Value)
            snapshot.SwimBonus = Math.Max(snapshot.SwimBonus, ProgressStore.AddSwimBonus(snapshot.SwimBonus,
                options.SwimPerDive.Value, options.SwimCap.Value));
        progress = snapshot;
        QueueWrite(file, snapshot);
        ClearDive();
        TryWrite(file, notify: true);
        if (Diagnostics.Enabled)
            Diagnostics.Note($"commit dive growth swim={snapshot.SwimBonus:0.#} cap={snapshot.ExtraCapacity:0.0}");
    }

    private static void OnSave(string file, bool replace)
    {
        if (readyToCommit)
        {
            CommitDive();
            if (IsSamePath(file, loadedIsAuto ? autoSlotPath : loadedSlotPath))
                return;
        }
        if (!replace && !progress.HasProgress)
            return;
        QueueWrite(file, progress, replace);
        TryWrite(file, notify: true);
    }

    private static void QueueWrite(string file, ProgressSnapshot snapshot, bool replace = false)
    {
        pendingWrites[file] = (snapshot, replace || pendingWrites.GetValueOrDefault(file).Replace);
    }

    private static bool TryWrite(string file, bool notify = false)
    {
        try
        {
            var write = pendingWrites[file];
            store.WriteSlot(file, write.Snapshot, write.Replace);
            pendingWrites.Remove(file);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            nextWriteRetry = Time.unscaledTime + 5f;
            if (notify)
            {
                Plugin.Instance.Log.LogError($"Could not write save progress: {error.Message}");
                NoticeBar.Show(SettingsText.ForGame()["ProgressSaveFailed"]);
            }
            return false;
        }
    }

    internal static void Install(Harmony harmony)
    {
        harmony.CreateClassProcessor(typeof(ConfirmSlotLoad)).Patch();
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
        harmony.CreateClassProcessor(typeof(OverloadGate)).Patch();
        harmony.CreateClassProcessor(typeof(LeaveDive)).Patch();
        harmony.CreateClassProcessor(typeof(WatchDiveResult)).Patch();
        harmony.CreateClassProcessor(typeof(FinishDive)).Patch();
        harmony.CreateClassProcessor(typeof(FinishJungleDive)).Patch();
    }

    [HarmonyPatch(typeof(SaveLoadPopup), nameof(SaveLoadPopup.LoadGameSlotAndGotoLobby))]
    private static class ConfirmSlotLoad
    {
        private static void Prefix() => confirmedSlotLoads++;

        private static Exception Finalizer(Exception __exception)
        {
            confirmedSlotLoads--;
            return __exception;
        }
    }

    [HarmonyPatch(typeof(SaveSystem), nameof(SaveSystem.LoadGameDataFromSlot))]
    private static class LoadSlot
    {
        private static void Postfix(SaveSystem __instance, int slotIndex, SaveSlotType slotType, bool __result)
        {
            // Browsing slot previews must leave both the active save and the dive alone.
            if (!__result || confirmedSlotLoads == 0)
                return;
            string file = __instance.GetSaveFilePath(SaveDataType.GameData, slotIndex, slotType);
            ClearBinding();
            Bind(__instance, file, slotType == SaveSlotType.Auto);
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
        private static void Prefix()
        {
            ClearBinding();
            startingNewGame = true;
        }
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

    private readonly record struct SaveWrite(string Path, string Before, int Load, int Dive, SaveSystem System,
        bool Replace = false);

    private static SaveWrite BeforeSave(SaveSystem system, string file)
    {
        try
        {
            return new SaveWrite(file, ProgressStore.Fingerprint(file), loadGeneration, diveGeneration, system);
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
            if (!write.Replace)
            {
                string fingerprint = ProgressStore.Fingerprint(write.Path);
                if (fingerprint is null || fingerprint == write.Before)
                    return;
            }
            if (loadedSlotPath is null)
            {
                if (write.System)
                {
                    if (startingNewGame)
                    {
                        store.ArchiveSlot(write.Path);
                        pendingWrites.Remove(write.Path);
                        startingNewGame = false;
                    }
                    Bind(write.System, write.Path, IsSamePath(write.Path, AutoPath(write.System)));
                }
                return;
            }
            OnSave(write.Path, write.Replace);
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
            ? BeforeSave(system, file) : default;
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
            __state = default;
            if (suspended || loadedSlotPath is null || slotType != SaveSlotType.Manual)
                return;

            string file = __instance.GetSaveFilePath(SaveDataType.GameData, slotIndex, slotType);
            __state = !loadedIsAuto && IsSamePath(file, loadedSlotPath)
                ? BeforeSave(__instance, file)
                : new SaveWrite(file, null, loadGeneration, diveGeneration, __instance, Replace: true);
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
        private static void Prefix(string sceneID, bool unloadActive)
        {
            ClearDive();
            Diagnostics.BeginDive(sceneID, unloadActive);
        }
    }

    [HarmonyPatch(typeof(LootBox), nameof(LootBox.Load))]
    private static class InitializeCargo
    {
        private static void Prefix() => Diagnostics.EntryNote("lootbox load enter");

        private static void Postfix(LootBox __instance)
        {
            Diagnostics.EntryNote("lootbox load exit");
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
            float nativeThreshold = __instance.overloadedThreshold;
            capacityMargin = nativeThreshold - nativeCapacity;
            baseCapacity = Math.Max(0, nativeCapacity - __instance.WeightParameter);
            float growth = countCapacity ? progress.ExtraCapacity : 0f;
            if (growth > 0f)
            {
                // The native pickup gate is overloadedThreshold, not weightMax: raising only the max
                // still rejects pickups at the original threshold. Move both by the same amount.
                __instance.m_WeightMax = nativeCapacity + growth;
                __instance.overloadedThreshold = nativeThreshold + growth;
                pendingCargoRefresh = __instance;
            }
            if (Diagnostics.Enabled)
                Diagnostics.Note($"cargo initialized max={__instance.m_WeightMax:0.0}/{__instance.weightMax:0.0} " +
                    $"threshold={__instance.overloadedThreshold:0.0} param={__instance.WeightParameter:0.0} growth={growth:0.0}");
        }
    }

    private static void RefreshCargoWhenReady()
    {
        if (!IsTracking)
        {
            pendingCargoRefresh = null;
            return;
        }
        if (SceneLoader.IsSceneLoading || !InGameManager.hasInstance ||
            !InGameManager.Instance.IsLoadedAll || !HasLiveDiver(InGameManager.TryGetPlayerCharacter))
            return;

        var box = pendingCargoRefresh;
        pendingCargoRefresh = null;
        if (!LootBox.hasInstance || LootBox.Instance.Pointer != box.Pointer)
            return;

        // The native Load already runs weight logic during initialization. Refresh the modded
        // HUD and overweight state once the new player is ready.
        float weight = box.weight;
        float threshold = OverloadThreshold(box);
        try
        {
            box.m_LootBoxEventListener?.OnUpdateWeight(weight, weight, box.weightMax);
            box.RefreshOverweight();
        }
        finally
        {
            box.overloadedThreshold = threshold;
        }
        if (Diagnostics.Enabled)
            Diagnostics.Note($"cargo refreshed max={box.weightMax:0.0} threshold={threshold:0.0} weight={weight:0.0}");
    }

    [HarmonyPatch(typeof(LootBox), nameof(LootBox.CheckOverloadedState))]
    private static class OverloadGate
    {
        private static float nextLog;

        private static void Prefix(LootBox __instance, out float __state)
        {
            __state = __instance.overloadedThreshold;
            float desired = OverloadThreshold(__instance);
            if (desired > __state)
                __instance.overloadedThreshold = desired;
        }

        private static void Postfix(LootBox __instance, float __state, int tid, bool __result)
        {
            float applied = __instance.overloadedThreshold;
            __instance.overloadedThreshold = __state;
            if (!Diagnostics.Enabled || Time.unscaledTime < nextLog)
                return;
            nextLog = Time.unscaledTime + 0.5f;
            Diagnostics.Note($"overload tid={tid} max={__instance.weightMax:0.0} gate={applied:0.0} " +
                $"base={__state:0.0} weight={__instance.weight:0.0} result={__result}");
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
            Diagnostics.ReturnToLobby(isPlayerDead);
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
            {
                Diagnostics.EntryNote("dive result finished");
                readyToCommit = true;
                CommitDive();
            }
        }
    }

    [HarmonyPatch(typeof(LootBox), nameof(LootBox.CommitDiveLootDataOnlyJungle))]
    private static class FinishJungleDive
    {
        private static void Postfix()
        {
            if (!dive || !returnedAlive)
                return;

            Diagnostics.EntryNote("jungle dive result finished");
            readyToCommit = true;
            CommitDive();
        }
    }
}


















