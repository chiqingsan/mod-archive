using HarmonyLib;
using JDLC;

namespace DaveQoLPack;

// Both world and portable ammo boxes add one full magazine while overflow is enabled.
internal static class AmmoOverflow
{
    [ThreadStatic] private static IntPtr reloadingMetaGun;
    [ThreadStatic] private static bool usingPortableBox;

    internal static void Install(Harmony harmony)
    {
        harmony.CreateClassProcessor(typeof(AllowFullPickup)).Patch();
        harmony.CreateClassProcessor(typeof(PreserveUpgradeAmmo)).Patch();
        harmony.CreateClassProcessor(typeof(OverflowReload)).Patch();
        harmony.CreateClassProcessor(typeof(AllowMetaGunReload)).Patch();
        harmony.CreateClassProcessor(typeof(PreserveInactiveOverflow)).Patch();
        harmony.CreateClassProcessor(typeof(IdentifyPortableBox)).Patch();
        harmony.CreateClassProcessor(typeof(PreserveMetaGunSlotAmmo)).Patch();
    }

    [HarmonyPatch(typeof(PlayerCharacter), nameof(PlayerCharacter.Event_OnUseAmmo))]
    private static class IdentifyPortableBox
    {
        private static void Prefix(out bool __state)
        {
            __state = usingPortableBox;
            usingPortableBox = true;
        }

        private static void Finalizer(bool __state) => usingPortableBox = __state;
    }

    [HarmonyPatch(typeof(InGameMetaGunSystem), nameof(InGameMetaGunSystem._InitRoutine_b__40_0))]
    private static class PreserveInactiveOverflow
    {
        private static void Prefix(InGameMetaGunSystem __instance,
            out (InGameMetaGunSlotData Slot, int ItemId, int Count)[] __state)
        {
            __state = null;
            if (__instance.Pointer != reloadingMetaGun)
                return;

            // The native reload notification refills all slots and clamps each to its cap.
            var slots = __instance.weaponslotDatas;
            int activeId = __instance.currentSettedID;
            int count = slots.Count;
            for (int i = 0; i < count; i++)
            {
                var slot = slots[i];
                int itemId = slot.itemID;
                int ammo = slot.currentAmmo;
                if (itemId == activeId || ammo <= slot.maxAmmo)
                    continue;
                __state ??= new (InGameMetaGunSlotData, int, int)[count];
                __state[i] = (slot, itemId, ammo);
            }
        }

        private static void Postfix((InGameMetaGunSlotData Slot, int ItemId, int Count)[] __state)
        {
            if (__state is null)
                return;
            foreach (var (slot, itemId, count) in __state)
                if (slot is not null && slot.itemID == itemId && slot.currentAmmo < count)
                    slot.currentAmmo = count;
        }
    }

    private static bool Enabled => Plugin.Instance.Options.AmmoOverflow.Value;

    [HarmonyPatch(typeof(GunWeaponHandler), nameof(GunWeaponHandler.IsBulletFull))]
    private static class AllowFullPickup
    {
        private static void Postfix(ref bool __result)
        {
            // The ammo-box interaction uses this check. ReloadItem has its own fullness check.
            if (__result && Enabled)
                __result = false;
        }
    }

    [HarmonyPatch(typeof(InstanceItemInventory), nameof(InstanceItemInventory.TryPickupItem))]
    private static class PreserveUpgradeAmmo
    {
        private static void Prefix(InstanceItemInventory __instance, bool isOverride, IPickupInstanceItem entry,
            out (GunSpecData Spec, int Overflow) __state)
        {
            __state = default;
            if (!Enabled || !isOverride || !entry.IsUpgradeKit())
                return;

            var gun = __instance.gunHandler;
            if (gun == null)
                return;

            int overflow = gun.m_CurrentAmmo - gun.m_MaxAmmo;
            if (overflow > 0)
                __state = (gun.GunSpec, overflow);
        }

        private static void Postfix(InstanceItemInventory __instance, (GunSpecData Spec, int Overflow) __state)
        {
            if (__state.Overflow <= 0)
                return;

            // Upgrading re-equips the gun and resets ammo to its new base magazine size.
            var gun = __instance.gunHandler;
            if (object.Equals(gun.GunSpec, __state.Spec))
                return;

            gun.UpdateAmmo(gun.m_CurrentAmmo + __state.Overflow);
        }
    }

    [HarmonyPatch(typeof(InGameMetaGunSystem), nameof(InGameMetaGunSystem.IsBulletFull))]
    private static class AllowMetaGunReload
    {
        private static bool Prefix(InGameMetaGunSystem __instance, ref bool __result)
        {
            // The jungle fullness check also copies the handler's ammo into the active slot.
            if (__instance.Pointer != reloadingMetaGun)
                return true;

            __result = false;
            return false;
        }
    }

    [HarmonyPatch(typeof(InGameMetaGunSystem), nameof(InGameMetaGunSystem.UpdateCurrentSettedItem))]
    private static class PreserveMetaGunSlotAmmo
    {
        private readonly record struct SlotAmmo(InGameMetaGunSlotData Slot, int ItemId, int Count)
        {
            internal static SlotAmmo Capture(InGameMetaGunSlotData slot) =>
                slot is null ? default : new SlotAmmo(slot, slot.itemID, slot.currentAmmo);

            internal bool Restore()
            {
                if (Slot is null || Slot.itemID != ItemId || Count <= Slot.maxAmmo || Slot.currentAmmo == Count)
                    return false;
                Slot.currentAmmo = Count;
                return true;
            }
        }

        private static void Prefix(InGameMetaGunSystem __instance, int itemID,
            out (SlotAmmo Outgoing, SlotAmmo Incoming) __state)
        {
            __state = default;
            if (!Enabled || __instance.currentSettedID == itemID)
                return;

            // The original saves the outgoing ammo, then equips the new gun before reading its slot.
            __state = (SlotAmmo.Capture(__instance.GetWeaponslotData(__instance.currentSettedID)),
                SlotAmmo.Capture(__instance.GetWeaponslotData(itemID)));
        }

        private static void Postfix(InGameMetaGunSystem __instance, InGameMetaGunSlotData __result,
            (SlotAmmo Outgoing, SlotAmmo Incoming) __state)
        {
            var (outgoing, incoming) = __state;
            if (incoming.Slot is null || __result is null || __result.Pointer != incoming.Slot.Pointer ||
                __result.itemID != incoming.ItemId || __instance.currentSettedID != incoming.ItemId ||
                __instance.cachedInventory?.gunHandler is not { } gun || gun.GunSpec?.TID != incoming.ItemId)
                return;

            bool trace = Diagnostics.Enabled;
            int nativeSlotAmmo = trace ? __result.currentAmmo : 0;
            int nativeGunAmmo = gun.m_CurrentAmmo;
            // Restore the value captured for this switch, including rounds already spent.
            outgoing.Restore();
            incoming.Restore();
            if (incoming.Count > __result.maxAmmo && nativeGunAmmo != incoming.Count)
                gun.UpdateAmmo(incoming.Count);
            if (trace)
                Plugin.Instance.Log.LogInfo($"[ammo] switch {outgoing.ItemId}:{outgoing.Count} -> " +
                    $"{incoming.ItemId} slot={__instance.currentIndex} before={incoming.Count} " +
                    $"nativeSlot={nativeSlotAmmo} nativeGun={nativeGunAmmo} final={__result.currentAmmo}/{__result.maxAmmo}");
        }
    }

    [HarmonyPatch(typeof(InstanceItemInventory), nameof(InstanceItemInventory.TryReload))]
    private static class OverflowReload
    {
        private static void Prefix(InstanceItemInventory __instance, ref float ratio,
            out (GunWeaponHandler Gun, int Previous, IntPtr MetaGun) __state)
        {
            __state = (null, 0, reloadingMetaGun);
            // Native callers are ammo-box pickup and Event_OnUseAmmo (the equipped reload container).
            if (!Enabled || ratio <= 0f || __instance.gunHandler is not { m_MaxAmmo: > 0 } gun)
                return;

            __state = (gun, gun.m_CurrentAmmo, reloadingMetaGun);

            // Let the native code refill one magazine, including any native capacity bonus.
            ratio = 1f;
            reloadingMetaGun = gun.inGameMetaGunSystem?.Pointer ?? IntPtr.Zero;
            gun.m_CurrentAmmo = 0;
        }

        private static void Postfix(bool __result, (GunWeaponHandler Gun, int Previous, IntPtr MetaGun) __state)
        {
            var (gun, previous, _) = __state;
            if (gun is null)
                return;
            if (!__result)
            {
                gun.m_CurrentAmmo = previous;
                return;
            }

            int refill = gun.m_CurrentAmmo;
            int total = previous + refill;
            gun.UpdateAmmo(total);
            var metaGun = gun.inGameMetaGunSystem;
            if (metaGun is not null && gun.GunSpec is { } spec && metaGun.currentSettedID == spec.TID &&
                metaGun.GetWeaponslotData(spec.TID) is { } slot && slot.itemID == spec.TID)
            {
                slot.currentAmmo = total;
                if (Diagnostics.Enabled)
                    Plugin.Instance.Log.LogInfo($"[ammo] reload source={(usingPortableBox ? "portable" : "pickup")} " +
                        $"slot={metaGun.currentIndex} item={slot.itemID} " +
                        $"before={previous} added={refill} final={total}/{slot.maxAmmo}");
            }
            Plugin.Instance.Log.LogInfo($"Ammo overflow: {previous} + {refill} = {total}");
        }

        private static void Finalizer((GunWeaponHandler Gun, int Previous, IntPtr MetaGun) __state, Exception __exception)
        {
            reloadingMetaGun = __state.MetaGun;
            if (__exception is not null && __state.Gun is not null)
                __state.Gun.m_CurrentAmmo = __state.Previous;
        }
    }
}




