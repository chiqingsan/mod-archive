using HarmonyLib;
using SushiBar.Customer;

namespace DaveQoLPack;

internal static class MealTrash
{
    internal static void Install(Harmony harmony)
    {
        harmony.CreateClassProcessor(typeof(CustomerOption)).Patch();
        harmony.CreateClassProcessor(typeof(SpecialCustomerOption)).Patch();
    }

    private static void SkipRandomTrash(EntityOverrideType type, ref EntityOverrideOptionValue option)
    {
        // MoveExit handles Skip before it rolls for trash or records a cleanup event.
        if (type == EntityOverrideType.QTETrash && option == EntityOverrideOptionValue.Default &&
            Plugin.Instance.Options.NoMealTrash.Value)
            option = EntityOverrideOptionValue.Skip;
    }

    [HarmonyPatch(typeof(SushiBarCustomer), nameof(SushiBarCustomer.GetEntityOverrideOption))]
    private static class CustomerOption
    {
        private static void Postfix(EntityOverrideType type, ref EntityOverrideOptionValue __result) =>
            SkipRandomTrash(type, ref __result);
    }

    [HarmonyPatch(typeof(SushiBarSpecialCustomer), nameof(SushiBarSpecialCustomer.GetEntityOverrideOption))]
    private static class SpecialCustomerOption
    {
        private static void Postfix(EntityOverrideType type, ref EntityOverrideOptionValue __result) =>
            SkipRandomTrash(type, ref __result);
    }
}
