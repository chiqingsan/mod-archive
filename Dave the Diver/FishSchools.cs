using HarmonyLib;
using Il2CppInterop.Runtime;
using UnityEngine;
using Random = System.Random;

namespace DaveQoLPack;

// Adds extra fish schools at existing spawn points. It only reuses prefabs that are already loaded
// with the current scene, so it never triggers asset loading of its own.
internal static class FishSchools
{
    private const float ScanInterval = 0.25f;
    private const int MaxSpeciesProbe = 6;

    private enum Layer
    {
        None = 0,
        Shallow = 1,
        Mid = 2,
        Deep = 3,
        Night = 4
    }

    private static readonly Dictionary<string, GameObject> ShallowPool = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, GameObject> MidPool = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, GameObject> DeepPool = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, GameObject> NightPool = new(StringComparer.Ordinal);
    private static readonly Dictionary<int, string> EligibleFishNames = new();
    private static readonly HashSet<(string Scene, string Name, Vector3 Position)> Processed = new();

    private static int generation = -1;
    private static float nextScan;
    private static bool spawnFailed;
    private static bool announcePending;
    private static int localCount;
    private static int crossCount;
    private static bool spawnLogged;

    internal static void Install(Harmony harmony) =>
        harmony.CreateClassProcessor(typeof(UpdateDuringDive)).Patch();

    [HarmonyPatch(typeof(PlayerCharacter), nameof(PlayerCharacter.Update))]
    private static class UpdateDuringDive
    {
        private static void Postfix(PlayerCharacter __instance)
        {
            var options = Plugin.Instance.Options;
            if (generation != DiveProgress.DiveGeneration)
            {
                generation = DiveProgress.DiveGeneration;
                if (Diagnostics.Enabled && (localCount > 0 || crossCount > 0))
                    Diagnostics.Note($"fishschool last dive local={localCount} cross={crossCount}");
                Processed.Clear();
                ClearPools();
                EligibleFishNames.Clear();
                spawnFailed = false;
                announcePending = true;
                localCount = 0;
                crossCount = 0;
                spawnLogged = false;
                nextScan = 0f;
            }

            if (spawnFailed || !options.FishSchoolVariety.Value || !DiveProgress.IsTracking ||
                SceneLoader.IsSceneLoading || Time.timeScale == 0f || Overlay.IsOpen ||
                Time.unscaledTime < nextScan)
                return;
            if (options.VisitingSchoolChance.Value == 0 && options.ExtraSchoolChance.Value == 0)
                return;

            nextScan = Time.unscaledTime + ScanInterval;
            var manager = Singleton<InGameManager>._instance;
            if (!manager || !manager.IsLoadedAll || manager.CurrentBossScene?.Value ||
                manager.FishAllocators is not { } allocators)
                return;
            var player = InGameManager.TryGetPlayerCharacter;
            if (!DiveProgress.HasLiveDiver(player) || player.Pointer != __instance.Pointer ||
                player.BreathHandler.isAboveSealevel || player.IsScenarioPlaying || player.IsActionLock)
                return;
            var playerPosition = player.transform.position;

            var day = InGameManager.AppliedDayTimeState;
            bool night = day is DayTimeState.Evening or DayTimeState.Mortgage or
                DayTimeState.BeforeEveningStart or DayTimeState.Jungle_Evening or DayTimeState.Jungle_Night;

            if (!TryFindScene(allocators, night, out _, out Layer layer))
                return;

            CollectPools(allocators, night);

            if (announcePending)
            {
                announcePending = false;
                Announce(options);
            }

            // Night adds nothing on top of the native night spawns.
            if (night)
                return;

            var targets = Targets(layer);
            for (int i = 0; i < allocators.Count; i++)
            {
                var point = allocators[i];
                if (!point || !point.isActiveAndEnabled || !point.IsInstanced || point._spawnManual ||
                    point._overwriteFishDataTID > 0 || point.SpawnToGround)
                    continue;
                string pointScene = point.gameObject.scene.name;
                if (LayerOfScene(pointScene, night) != layer)
                    continue;

                if ((point.GetCenterPos - playerPosition).sqrMagnitude < 144f ||
                    point.TryCast<FishWaveAllocator>() is not null)
                    continue;

                var key = (pointScene, point.name, point.transform.position);
                if (!Processed.Add(key))
                    continue;

                try
                {
                    if (Random.Shared.Next(100) < options.ExtraSchoolChance.Value)
                    {
                        var local = SelectLocal(point, layer);
                        if (local)
                        {
                            point.DoInstanceFishOrGroup(local);
                            localCount++;
                            LogSpawn(layer);
                        }
                    }

                    if (targets.Count > 0 && Random.Shared.Next(100) < options.VisitingSchoolChance.Value)
                    {
                        var target = PickTarget(targets);
                        var visitor = PickPrefab(target);
                        if (visitor)
                        {
                            point.DoInstanceFishOrGroup(visitor);
                            crossCount++;
                            LogSpawn(layer);
                        }
                    }
                }
                catch (Exception error)
                {
                    spawnFailed = true;
                    Plugin.Instance.Log.LogError($"Fish schools suspended for this dive at {pointScene}/{point.name}: {error}");
                    break;
                }
            }
        }
    }

    private static void LogSpawn(Layer layer)
    {
        if (!Diagnostics.Enabled || spawnLogged)
            return;
        spawnLogged = true;
        Diagnostics.Note($"fishschool first spawn layer={layer} local={localCount} cross={crossCount}");
    }

    private static bool TryFindScene(Il2CppSystem.Collections.Generic.List<FishAllocator> allocators, bool night,
        out string scene, out Layer layer)
    {
        for (int i = 0; i < allocators.Count; i++)
        {
            var point = allocators[i];
            if (!point)
                continue;
            string name = point.gameObject.scene.name;
            var candidate = LayerOfScene(name, night);
            if (candidate == Layer.None)
                continue;
            scene = name;
            layer = candidate;
            return true;
        }
        scene = null;
        layer = Layer.None;
        return false;
    }

    private static Layer LayerOfScene(string scene, bool night)
    {
        if (night)
            return Layer.Night;
        if (string.IsNullOrEmpty(scene) || scene.Length < 4)
            return Layer.None;
        if (scene[1] is < '0' or > '9' || scene[2] is < '0' or > '9' || scene[3] != '_')
            return Layer.None;
        return scene[0] switch
        {
            'A' => Layer.Shallow,
            'B' => Layer.Mid,
            'C' => Layer.Deep,
            _ => Layer.None
        };
    }

    private static Layer LayerOfSpecies(string species) =>
        int.TryParse(species, out int tid) ? LayerOfTid(tid) : Layer.None;

    private static Layer LayerOfTid(int tid) => tid switch
    {
        >= 2010001 and <= 2010040 => Layer.Shallow,
        >= 2010101 and <= 2010130 => Layer.Mid,
        >= 2010201 and <= 2010220 => Layer.Deep,
        >= 2010501 and <= 2010520 => Layer.Night,
        _ => Layer.None
    };

    private static List<Layer> Targets(Layer current)
    {
        var targets = new List<Layer>(2);
        switch (current)
        {
            case Layer.Shallow:
                targets.Add(Layer.Mid);
                targets.Add(Layer.Deep);
                break;
            case Layer.Mid:
                targets.Add(Layer.Deep);
                break;
        }
        return targets;
    }

    private static void CollectPools(Il2CppSystem.Collections.Generic.List<FishAllocator> allocators, bool night)
    {
        ClearPools();
        for (int i = 0; i < allocators.Count; i++)
        {
            var point = allocators[i];
            if (!point)
                continue;
            float depth = -point.transform.position.y;
            Layer layer = night ? Layer.Night : depth < 50f ? Layer.Shallow : depth < 130f ? Layer.Mid : Layer.Deep;
            if (point.instanceType == FishAllocator.InstanceType.Default)
            {
                AddToPool(point.FishPrefabOrGroup, layer);
                continue;
            }
            var entries = point.GetFishRandomSelects?.list;
            if (entries is null)
                continue;
            for (int j = 0; j < entries.Count; j++)
            {
                var entry = entries[j];
                if (entry is not null && entry.weight > 0)
                    AddToPool(entry.data, layer);
            }
        }
    }

    private static void AddToPool(GameObject prefab, Layer layer)
    {
        if (!TrySpecies(prefab, out string species))
            return;
        // Night species are kept in their own pool even in a daytime scene, so the NightInDay
        // option can pick them when the scene happens to load their prefabs.
        Layer poolLayer = LayerOfSpecies(species) == Layer.Night ? Layer.Night : layer;
        var pool = PoolOf(poolLayer);
        if (pool is not null)
            pool.TryAdd(species, prefab);
    }

    private static Dictionary<string, GameObject> PoolOf(Layer layer) => layer switch
    {
        Layer.Shallow => ShallowPool,
        Layer.Mid => MidPool,
        Layer.Deep => DeepPool,
        Layer.Night => NightPool,
        _ => null
    };

    private static GameObject SelectLocal(FishAllocator point, Layer layer)
    {
        if (point.instanceType == FishAllocator.InstanceType.Default)
        {
            var prefab = point.FishPrefabOrGroup;
            return TrySpecies(prefab, out string species) &&
                PoolOf(layer)?.ContainsKey(species) == true ? prefab : null;
        }

        var entries = point.GetFishRandomSelects?.list;
        if (entries is null)
            return null;
        int total = 0;
        for (int i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (entry is null || entry.weight <= 0)
                continue;
            if (!TrySpecies(entry.data, out string entrySpecies) ||
                PoolOf(layer)?.ContainsKey(entrySpecies) != true)
                return null;
            total += entry.weight;
        }
        if (total <= 0)
            return null;
        int roll = Random.Shared.Next(total);
        for (int i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (entry is null || entry.weight <= 0)
                continue;
            roll -= entry.weight;
            if (roll < 0)
                return entry.data;
        }
        return null;
    }

    private static Layer PickTarget(List<Layer> targets)
    {
        var available = new List<Layer>(targets.Count);
        for (int i = 0; i < targets.Count; i++)
        {
            var pool = PoolOf(targets[i]);
            if (pool is { Count: > 0 })
                available.Add(targets[i]);
        }
        return available.Count == 0 ? Layer.None : available[Random.Shared.Next(available.Count)];
    }

    private static GameObject PickPrefab(Layer layer)
    {
        var pool = PoolOf(layer);
        if (pool is null || pool.Count == 0)
            return null;
        int index = Random.Shared.Next(pool.Count);
        foreach (var pair in pool)
        {
            if (index-- == 0)
                return pair.Value;
        }
        return null;
    }

    private static bool TrySpecies(GameObject prefab, out string species)
    {
        species = null;
        if (!prefab)
            return false;
        string name = prefab.name;
        int offset;
        bool group;
        if (name.StartsWith("Boid_SA_", StringComparison.Ordinal))
        {
            offset = 8;
            group = true;
        }
        else if (name.StartsWith("SA_", StringComparison.Ordinal))
        {
            offset = 3;
            group = false;
        }
        else
        {
            return false;
        }
        if (name.Length < offset + 8 || name[offset + 7] != '_' ||
            !int.TryParse(name.AsSpan(offset, 7), out int tid) || LayerOfTid(tid) == Layer.None)
            return false;
        if (!EligibleFishNames.TryGetValue(tid, out string fishName))
        {
            var data = DataManager.Instance.GetFishData(tid);
            fishName = data is { Damage: 0, IsSaveTarget: false, FishCollectionNotAvailable: false, DLCType: 0 } &&
                !data.FishName.StartsWith("Boss_", StringComparison.OrdinalIgnoreCase) &&
                !data.FishName.Contains("Seahorse", StringComparison.OrdinalIgnoreCase) ? data.FishName : null;
            EligibleFishNames.Add(tid, fishName);
        }
        if (fishName is null)
            return false;

        // Match the ordinary prefab name from the species data and allow only numbered school sizes.
        ReadOnlySpan<char> variant = name.AsSpan(offset + 8);
        if (group)
        {
            int separator = variant.LastIndexOf('_');
            if (separator < 0 || !int.TryParse(variant[(separator + 1)..], out _) || !prefab.GetComponent<BoidGroup>())
                return false;
            variant = variant[..separator];
        }
        if (!variant.Equals(fishName.AsSpan(), StringComparison.OrdinalIgnoreCase))
            return false;
        species = name.Substring(offset, 7);
        return true;
    }

    private static void Announce(Settings options)
    {
        if (!options.FishSchoolNotice.Value)
            return;
        var text = SettingsText.ForGame();
        string message = string.Format(text.Culture, text["FishSchoolActive"],
            options.ExtraSchoolChance.Value, options.VisitingSchoolChance.Value);
        NoticeBar.Show(message, text["FishSchoolActiveDetail"]);
    }


    private static void ClearPools()
    {
        ShallowPool.Clear();
        MidPool.Clear();
        DeepPool.Clear();
        NightPool.Clear();
    }
}
















