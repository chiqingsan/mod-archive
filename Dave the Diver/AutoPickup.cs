using DR;
using HarmonyLib;
using UnityEngine;

namespace DaveQoLPack;

// Pickup items and dead fish are registered on creation and sampled in distance order. A candidate is
// only interacted with when the native command is a single tap (no hold duration) and the object is
// not a quest/exploration target. New pickups request an immediate scan instead of waiting a tick.
internal static class AutoPickup
{
    private readonly record struct Candidate(PickupInstanceItem Item, float Distance);

    private readonly record struct ItemMeta(ItemType Type, bool Disposable, bool Equipment, bool IsItems);

    private readonly record struct Retry(float At, float Weight, float Threshold);

    [HarmonyPatch(typeof(PickupInstanceItem), "OnEnable")]
    private static class RegisterPickup
    {
        private static void Postfix(PickupInstanceItem __instance)
        {
            if (!__instance)
                return;
            if (itemIndices.TryAdd(__instance.Pointer, activeItems.Count))
                activeItems.Add(__instance);
            nextPass = 0f;
        }
    }

    [HarmonyPatch(typeof(PickupInstanceItem), "OnDisable")]
    private static class UnregisterPickup
    {
        private static void Postfix(PickupInstanceItem __instance)
        {
            if (!__instance)
                return;
            retries.Remove(__instance.Pointer);
            if (!itemIndices.Remove(__instance.Pointer, out int index))
                return;
            int last = activeItems.Count - 1;
            if (index != last)
            {
                var moved = activeItems[last];
                activeItems[index] = moved;
                itemIndices[moved.Pointer] = index;
            }
            activeItems.RemoveAt(last);
            if (activeItems.Count == 0)
                cursor = 0;
        }
    }


    private const int CandidateLimit = 16;
    private const int DistanceCheckLimit = 64;
    private const float ScanInterval = 0.2f;
    private const float RetryDelay = 0.3f;

    private static readonly List<PickupInstanceItem> activeItems = new();
    private static readonly Dictionary<IntPtr, int> itemIndices = new();
    private static readonly List<Candidate> pending = new(CandidateLimit);
    private static readonly Comparison<Candidate> nearestFirst = static (a, b) => a.Distance.CompareTo(b.Distance);
    private static readonly Dictionary<IntPtr, Retry> retries = new();
    private static readonly Dictionary<int, ItemMeta> itemMeta = new();

    private static IntPtr activePlayer;
    private static int cursor;
    private static int nextPending;
    private static float nextPass;
    private static PlayerCharacter currentPlayer;
    private static bool wasEnabled;
    private static IntPtr orphanedPickupPlayer;
    private static float pickupStartedAt;
    private static readonly HashSet<string> sampled = new();

    internal static void Install(Harmony harmony)
    {
        harmony.CreateClassProcessor(typeof(RegisterPickup)).Patch();
        harmony.CreateClassProcessor(typeof(UnregisterPickup)).Patch();
        harmony.CreateClassProcessor(typeof(ForgetPreviousInteraction)).Patch();
    }

    [HarmonyPatch(typeof(PlayerCharacter), nameof(PlayerCharacter.StartInteraction))]
    private static class ForgetPreviousInteraction
    {
        private static void Prefix(PlayerCharacter __instance)
        {
            if (orphanedPickupPlayer == __instance.Pointer)
                orphanedPickupPlayer = IntPtr.Zero;
        }
    }

    internal static void Update()
    {
        var options = Plugin.Instance.Options;
        if (orphanedPickupPlayer != IntPtr.Zero)
            CheckOrphanedPickup(options.AutoPickup.Value);
        if (!options.AutoPickup.Value)
        {
            if (wasEnabled)
            {
                wasEnabled = false;
                pending.Clear();
                nextPending = 0;
                retries.Clear();
            }
            return;
        }
        wasEnabled = true;
        if (activeItems.Count == 0)
            return;
        float now = Time.unscaledTime;
        if ((nextPending >= pending.Count && now < nextPass) || Time.timeScale == 0f ||
            SceneLoader.IsSceneLoading || !LootBox.hasInstance || !InGameManager.hasInstance ||
            !InGameManager.Instance.IsLoadedAll)
            return;
        var player = InGameManager.TryGetPlayerCharacter;
        if (!player)
            return;
        currentPlayer = player;
        var breath = player.BreathHandler;
        if (!DiveProgress.HasLiveDiver(player) || breath.isAboveSealevel ||
            player.IsActionLock || player.IsScenarioPlaying)
            return;
        if (player.isInteracting?.Value == true || player.IsInteractionAnim)
            return;

        if (activePlayer != player.Pointer)
        {
            activePlayer = player.Pointer;
            cursor = nextPending = 0;
            pending.Clear();
            retries.Clear();
            sampled.Clear();
        }

        var position = (Vector2)player.transform.position;
        float radius = options.PickupRadius.Value;
        float limit = radius * radius;
        var box = LootBox.Instance;
        if (box is null)
            return;


        if (nextPending >= pending.Count && now >= nextPass)
        {
            nextPass = now + ScanInterval;
            Sample(position, limit, box, now);

        }
        while (nextPending < pending.Count)
        {
            var item = pending[nextPending++].Item;
            if (!item || !itemIndices.ContainsKey(item.Pointer) || !item.m_IsInteractable)
                continue;
            var offset = item.Center - position;
            if (((Vector2)offset).sqrMagnitude > limit)
                continue;
            int tid = item.m_ItemData.TID;
            if (box.CheckOverloadedState(tid))
            {
                retries[item.Pointer] = new Retry(0f, box.weight, box.overloadedThreshold);

                break;
            }
            bool available = item.CheckAvailableInteraction(player);

            if (available)
            {
                item.SuccessInteract(player);
                if ((player.isInteracting?.Value == true || player.IsInteractionAnim) &&
                    player.CurrentInteractionObject is null)
                {
                    orphanedPickupPlayer = player.Pointer;
                    pickupStartedAt = now;
                }
            }
            else
                retries[item.Pointer] = new Retry(now + RetryDelay, 0f, 0f);

            break;
        }

    }

    private static void CheckOrphanedPickup(bool enabled)
    {
        var player = InGameManager.hasInstance && InGameManager.Instance.IsLoadedAll &&
            !SceneLoader.IsSceneLoading ? InGameManager.TryGetPlayerCharacter : null;
        if (!player || player.Pointer != orphanedPickupPlayer || !DiveProgress.HasLiveDiver(player) ||
            player.CurrentInteractionObject is not null ||
            (player.isInteracting?.Value != true && !player.IsInteractionAnim) ||
            player.IsActionLock || player.IsScenarioPlaying)
        {
            orphanedPickupPlayer = IntPtr.Zero;
            return;
        }
        if (enabled || Time.timeScale == 0f || Time.unscaledTime < pickupStartedAt + RetryDelay)
            return;
        orphanedPickupPlayer = IntPtr.Zero;
        player.StopInteraction();
        player.ReleaseCurrentInteractionObject();
        Plugin.Instance.Log.LogWarning("AutoPickup released a stuck interaction state after being disabled.");
    }

    private static void Sample(Vector2 position, float limit, LootBox box, float now)
    {
        pending.Clear();
        nextPending = 0;
        int taken = 0;
        int scanned = Math.Min(activeItems.Count, DistanceCheckLimit);
        for (int i = 0; i < scanned && taken < CandidateLimit; i++)
        {
            if (cursor >= activeItems.Count)
                cursor = 0;
            var item = activeItems[cursor++];
            if (!item)
                continue;
            var offset = item.Center - position;
            if (((Vector2)offset).sqrMagnitude > limit || WaitingToRetry(item.Pointer, box, now))
                continue;
            taken++;
            if (item.m_IsInteractable && IsSinglePickup(item))
                pending.Add(new Candidate(item, ((Vector2)offset).sqrMagnitude));
        }
        pending.Sort(nearestFirst);
    }


    private static bool WaitingToRetry(IntPtr item, LootBox box, float now)
    {
        if (!retries.TryGetValue(item, out var retry))
            return false;
        bool wait = retry.At > 0f
            ? now < retry.At
            : box.weight == retry.Weight && box.overloadedThreshold == retry.Threshold;
        if (wait)
            return true;
        retries.Remove(item);
        return false;
    }

    // Reference-shaped filter: single-tap, non-quest, non-break pickups only. A blacklist is used
    // instead of a whitelist so materials such as weapon fragments are not skipped by item type.
    private static bool IsSinglePickup(PickupInstanceItem item)
    {
        var data = item.m_ItemData;
        if (data is null)
            return Reject(item, "no data");

        var name = item.gameObject.name;
        if (!itemMeta.TryGetValue(data.TID, out var meta))
        {
            var itemBase = DataManager.Instance?.GetItemBase(data.TID);
            var entry = itemBase?.TryCast<Items>();
            meta = entry is null
                ? new ItemMeta((ItemType)(-1), false, data.IsEquipmentType(), false)
                : new ItemMeta((ItemType)entry.ItemType, entry.IsDisposable, data.IsEquipmentType(), true);
            itemMeta[data.TID] = meta;
        }
        var type = meta.Type;
        bool fragment = name.Contains("Fragment") || name.Contains("Scrap") || name.Contains("Shard") ||
            name.Contains("碎片");


        if (item.isNeedSwapSetID != 0 || item.breakItemCommand)
            return Reject(item, "swap/break");
        if (item.IsExplorationTarget)
            return Reject(item, "exploration");
        if (!meta.IsItems)
            return Reject(item, "not Items");

        bool loose = type is ItemType.Ore or ItemType.Material or ItemType.Ingredient or ItemType.Loot
            or ItemType.Common or ItemType.Ingredient_Catch or ItemType.JungleCommon;
        if (!loose)
            return Reject(item, $"type {type}");
        // IsDisposable was too strict for minerals (amethyst) and weapon fragments; a loose material
        // type plus a single-tap command is enough and the native check still guards the interaction.
        if (meta.Equipment && !fragment && type is not (ItemType.Ore or ItemType.Material))
            return Reject(item, "equipment");
        if (name.Contains("BulletBox"))
        {
            var gun = currentPlayer?.CurrentInstanceItemInventory?.gunHandler;
            if (gun && gun.IsBulletFull())
                return Reject(item, "ammo full");
        }
        if (item.TryCast<PickupInstanceItem_SeaUrchin>() is { } urchin && urchin)
            return Reject(item, "sea urchin");

        var command = item.GetInteractionCommand();
        if (command is null)
            return Reject(item, "command missing");
        if (command.IsExecuted)
            return false;
        var duration = command.TryCast<Command_SO>();
        if (duration && duration.commandDuration > 0f)
            return Reject(item, "hold duration");




        return true;
    }

    private static bool Reject(PickupInstanceItem item, string reason)
    {
        if (Diagnostics.Enabled && sampled.Add($"reject|{item.gameObject.name}|{reason}"))
            Diagnostics.Note($"pickup-reject '{item.gameObject.name}' reason={reason}");
        return false;
    }
}


















