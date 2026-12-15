using DR;
using DR.AI;
using HarmonyLib;
using JDLC;
using UnityEngine;

namespace DaveQoLPack;

internal static class HarvestBonus
{
    private const int PurpleUrchin = 1014021;
    private const int GreenUrchin = 1014030;
    private const int GreenUrchinPickup = 1010020;
    private const int PurpleUrchinDropPackage = 2110072;
    private const int GreenUrchinDropPackage = 2110085;

    [ThreadStatic] private static (IntPtr Spawner, GatheringKind Kind) gathering;
    [ThreadStatic] private static UrchinPickup urchinPickup;

    private struct UrchinPickup
    {
        internal int ItemId;
        internal bool Attempted;
        internal int CollectedCount;
    }

    private enum GatheringKind { Ore, Seaweed, JungleLakeOre }

    internal static void Install(Harmony harmony)
    {
        harmony.CreateClassProcessor(typeof(TrackGathering)).Patch();
        harmony.CreateClassProcessor(typeof(TrackJungleLakeOre)).Patch();
        harmony.CreateClassProcessor(typeof(SpawnGathering)).Patch();
        harmony.CreateClassProcessor(typeof(SpawnWithNativeBonus)).Patch();
        harmony.CreateClassProcessor(typeof(TrackUrchin)).Patch();
        harmony.CreateClassProcessor(typeof(TrackUrchinCatch)).Patch();
        harmony.CreateClassProcessor(typeof(AddUrchin)).Patch();
        harmony.CreateClassProcessor(typeof(ShowUrchin)).Patch();
    }

    private static bool Enabled => Plugin.Instance.Options.HarvestBonus.Value;

    private static int RollBonus()
    {
        int bonus = 0;
        while (System.Random.Shared.Next(100) < 30)
            bonus++;
        return bonus;
    }

    private static bool IsHarvestLoot(int itemId, GatheringKind kind)
    {
        var item = DataManager.Instance.GetItemV2(itemId);
        if (item is null)
            return false;

        var type = (ItemType)item.ItemType;
        if (type is ItemType.Mission or ItemType.JungleMissionItem or ItemType.KeyItems)
            return false;

        return kind == GatheringKind.Seaweed || type == ItemType.Ore ||
            (kind == GatheringKind.JungleLakeOre && JungleAchievementManager.hasInstance &&
                JungleAchievementManager.Instance.IsOreTID(itemId));
    }

    private static int RollGatheringBonus(InstanceItemSpawnHandler spawner, IntegratedItem item, string prefab)
    {
        if (gathering.Spawner != spawner.Pointer)
            return 0;

        // Only the first spawn is the base drop. The food buff may spawn more from the same table.
        var kind = gathering.Kind;
        gathering = default;
        if (string.IsNullOrEmpty(prefab) || item.IntegratedType != (int)IntegratedItemType.Loot ||
            !IsHarvestLoot(item.TID, kind))
            return 0;

        int bonus = RollBonus();
        if (kind != GatheringKind.Ore && Plugin.Instance.Options.DiveProbe.Value)
        {
            string label = kind == GatheringKind.Seaweed ? "seaweed" : "jungle-lake-ore";
            Plugin.Instance.Log.LogInfo($"[harvest] {label} item={item.TID} bonus={bonus}");
        }
        return bonus;
    }

    [HarmonyPatch(typeof(BreakableLootObject), nameof(BreakableLootObject.OnTakeDamage))]
    private static class TrackGathering
    {
        private static void Prefix(BreakableLootObject __instance, AttackData attackData,
            out (IntPtr Spawner, GatheringKind Kind) __state)
        {
            __state = gathering;
            gathering = default;
            if (!Enabled || attackData?.attacker is not { } attacker)
                return;

            var type = __instance.lootObjectType;
            bool seaweed = type == BreakableLootObject.BreakableLootObjectType.SeaWeed;
            // Seaweed and gemstone nodes can opt out of the game's mining bonus. The mod rolls separately.
            if (!seaweed && type is not (>= BreakableLootObject.BreakableLootObjectType.Ore_Opal and
                                        <= BreakableLootObject.BreakableLootObjectType.Ore_Amethyst))
                return;

            var owner = ExtensionIDamager.GetOwnerTransform(attacker);
            var player = InGameManager.TryGetPlayerCharacter;
            if (player && owner && (owner == player.transform || owner.IsChildOf(player.transform)))
                gathering = (__instance.ItemSpawner?.Pointer ?? IntPtr.Zero,
                    seaweed ? GatheringKind.Seaweed : GatheringKind.Ore);
        }

        private static Exception Finalizer((IntPtr Spawner, GatheringKind Kind) __state, Exception __exception)
        {
            gathering = __state;
            return __exception;
        }
    }

    [HarmonyPatch(typeof(InteractionGatheringObject), nameof(InteractionGatheringObject.SuccessInteract))]
    private static class TrackJungleLakeOre
    {
        private static void Prefix(InteractionGatheringObject __instance, BaseCharacter player,
            out (IntPtr Spawner, GatheringKind Kind) __state)
        {
            __state = gathering;
            gathering = default;
            if (!Enabled || player.Pointer != InGameManager.TryGetPlayerCharacter?.Pointer)
                return;

            // Tin, black iron, silver and gold use this property. The scripted deep-sea stone has its own property.
            if (__instance.core.property?.TryCast<InteractionInLakeOreProperty>() is not null)
                gathering = (__instance._itemSpawner?.Pointer ?? IntPtr.Zero, GatheringKind.JungleLakeOre);
        }

        private static Exception Finalizer((IntPtr Spawner, GatheringKind Kind) __state, Exception __exception)
        {
            gathering = __state;
            return __exception;
        }
    }

    [HarmonyPatch(typeof(InstanceItemSpawnHandler), nameof(InstanceItemSpawnHandler.InstantiateItem))]
    private static class SpawnGathering
    {
        private static void Prefix(InstanceItemSpawnHandler __instance, IntegratedItem spawnItem,
            string spawnObjectName, ref int bonus) =>
            bonus += RollGatheringBonus(__instance, spawnItem, spawnObjectName);
    }

    [HarmonyPatch(typeof(InstanceItemSpawnHandler), nameof(InstanceItemSpawnHandler.InstantiateSingleItem))]
    private static class SpawnWithNativeBonus
    {
        private static void Prefix(InstanceItemSpawnHandler __instance, IntegratedItem spawnItem,
            string spawnObjectName, out int __state) =>
            __state = RollGatheringBonus(__instance, spawnItem, spawnObjectName);

        private static void Postfix(InstanceItemSpawnHandler __instance, IntegratedItem spawnItem,
            string spawnObjectName, int __state)
        {
            // Reuse the base drop's resolved item. The native bonus coroutine rolls its own table.
            for (int i = 1; i <= __state; i++)
            {
                var position = __instance.GetSpawnPosition(i, __state + 1);
                __instance.InstantiateSingleItem(spawnItem, spawnObjectName, position);
            }
        }
    }

    // The green urchin world pickup uses a generic pickup component and shares its ingredient with the fish drop.
    private static int GetUrchin(int itemId) => itemId switch
    {
        PurpleUrchin => PurpleUrchin,
        GreenUrchin or GreenUrchinPickup => GreenUrchin,
        _ => 0,
    };

    [HarmonyPatch(typeof(PlayerCharacter), nameof(PlayerCharacter.TryStoreItem))]
    private static class TrackUrchin
    {
        private static void Prefix(IPickupInstanceItem itemPickup, out UrchinPickup __state)
        {
            __state = urchinPickup;
            urchinPickup = new UrchinPickup { ItemId = Enabled ? GetUrchin(itemPickup.GetItemID()) : 0 };
        }

        private static Exception Finalizer(UrchinPickup __state, Exception __exception)
        {
            urchinPickup = __state;
            return __exception;
        }
    }

    [HarmonyPatch(typeof(FishAISystem), nameof(FishAISystem.AddDropItem_Impl))]
    private static class TrackUrchinCatch
    {
        private static void Prefix(FishAISystem __instance, out UrchinPickup __state)
        {
            __state = urchinPickup;
            urchinPickup = default;
            if (Enabled)
                urchinPickup.ItemId = __instance.FishInfo?.DropItemID switch
                {
                    PurpleUrchinDropPackage => PurpleUrchin,
                    GreenUrchinDropPackage => GreenUrchin,
                    _ => 0,
                };
        }

        private static Exception Finalizer(UrchinPickup __state, Exception __exception)
        {
            urchinPickup = __state;
            return __exception;
        }
    }

    // Both pickup routes end here after the original capacity check (when applicable).
    [HarmonyPatch(typeof(LootBox), nameof(LootBox.Add_Impl))]
    private static class AddUrchin
    {
        private static void Prefix(IItemBase itemData, ref int count, out int __state)
        {
            __state = 0;
            if (urchinPickup.ItemId == 0 || urchinPickup.Attempted ||
                urchinPickup.ItemId != GetUrchin(itemData.TID))
                return;

            urchinPickup.Attempted = true;
            __state = count;
            count += RollBonus();
        }

        private static void Postfix(int count, int __state)
        {
            if (__state <= 0)
                return;

            urchinPickup.CollectedCount = count;
            if (Plugin.Instance.Options.DiveProbe.Value)
                Plugin.Instance.Log.LogInfo($"[harvest] urchin item={urchinPickup.ItemId} bonus={count - __state} count={count}");
        }
    }

    [HarmonyPatch(typeof(GetInfoPanelUI), nameof(GetInfoPanelUI.ShowGetInfoAnimaiton))]
    private static class ShowUrchin
    {
        private static void Prefix(int getID, ref int count)
        {
            if (urchinPickup.CollectedCount > 0 && urchinPickup.ItemId == GetUrchin(getID))
                count = urchinPickup.CollectedCount;
        }
    }
}
