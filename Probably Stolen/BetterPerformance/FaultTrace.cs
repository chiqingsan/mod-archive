using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace BetterPerformance;

// Observe exact call arguments at the input/chemical callers. Public slot,
// ModifyTag and item tooltip methods are not detoured by these probes.
internal static class FaultTrace
{
    private static readonly HashSet<string> reported = new();
    private static readonly MethodInfo Slot = AccessTools.Method(typeof(GameGridInventory), nameof(GameGridInventory.GetIncompleteItemInventorySlot));
    private static readonly MethodInfo Tag = AccessTools.Method(typeof(GameItem), nameof(GameItem.ModifyTag),
        new[] { typeof(string), typeof(Action<TagState>), typeof(bool) });
    private static readonly FieldInfo Destroyed = AccessTools.Field(typeof(GameItemElement), "destroyed");
    internal static Action<string> Write = text => Core.Log?.Warning(text);

    internal static bool Enabled => Core.FaultTraceEnabled?.Value == true;

    internal static void Reset() => reported.Clear();

    internal static void Install(Harmony harmony)
    {
        if (!Enabled)
        {
            Core.Log?.Log("[首错诊断] 已关闭，跳过挂接（可在设置中打开）");
            return;
        }
        harmony.Patch(AccessTools.Method(typeof(ItemMouseHandler), "OnEventUpdate"),
            transpiler: new HarmonyMethod(typeof(FaultTrace), nameof(MouseReads)));
        harmony.Patch(AccessTools.Method(typeof(ItemTooltipHandler), "OnEventUpdate"),
            transpiler: new HarmonyMethod(typeof(FaultTrace), nameof(TooltipReads)));
        harmony.Patch(AccessTools.Method(typeof(ChemicalHelper), nameof(ChemicalHelper.HandleAmbientTempDrop)),
            transpiler: new HarmonyMethod(typeof(FaultTrace), nameof(TemperatureWrites)));
        Core.Log?.Log("[首错诊断] 鼠标槽位、提示框、化学降温已挂接调用点；每场景每类仅记录首次异常，保留原异常");
    }

    internal static SlotMarker ReadItemSlot(GameItem item)
    {
        try { return item.GetIncompleteSlotInInventory(); }
        catch (Exception error)
        {
            Record("槽位", error, item, item?.parentInventory, "鼠标悬停");
            throw;
        }
    }

    internal static GameItem WriteTag(GameItem item, string tag, Action<TagState> action, bool skipValidate)
    {
        try { return item.ModifyTag(tag, action, skipValidate); }
        catch (Exception error)
        {
            Record("标签", error, item, item?.parentInventory,
                $"tag={tag}, skipValidate={skipValidate}, action={action?.Method.DeclaringType?.FullName}.{action?.Method.Name}");
            throw;
        }
    }

    private static RichText ReadTooltip(TooltipListener listener) => BuildTooltip(listener, false);
    private static RichText ReadAdvancedTooltip(TooltipListener listener) => BuildTooltip(listener, true);

    internal static RichText BuildTooltip(TooltipListener listener, bool advanced)
    {
        try
        {
            if (listener is GameItemElement item)
            {
                RichText? text = null;
                bool build = advanced ? TooltipCache.GetAdvancedTooltipPrefix(item, ref text) : TooltipCache.GetTooltipPrefix(item, ref text);
                if (build) text = advanced ? listener.GetTooltipAdvanced() : listener.GetTooltip();
                if (advanced) TooltipCache.GetAdvancedTooltipPostfix(item, text);
                else TooltipCache.GetTooltipPostfix(item, text);
                return text!;
            }
            return advanced ? listener.GetTooltipAdvanced() : listener.GetTooltip();
        }
        catch (Exception error)
        {
            var item = listener as GameItem;
            Record("提示框", error, item, item?.parentInventory, $"listener={listener?.GetType().FullName}, advanced={advanced}");
            throw;
        }
    }

    private static string Owners(MethodBase method) => string.Join(",", (IEnumerable<string>?)Harmony.GetPatchInfo(method)?.Owners ?? Array.Empty<string>());

    private static void Record(string kind, Exception error, GameItem? item, GameInventory? inventory, string context)
    {
        if (!reported.Add(kind)) return;
        try
        {
            string description = item == null ? "item=null" :
                $"item={item.GetType().FullName}, id={item.identifier}, uid={item.uniqueId}, stateNull={item.state == null}, modifiedStateNull={item.modifiedState == null}, shapeNull={item.modifiedShape == null}";
            if (item is GameItemElement element) description += $", destroyedFlag={Destroyed.GetValue(element)}";
            string residents = "n/a";
            if (inventory?.GetType() == typeof(GameGridInventory))
            {
                var items = InventoryReadFix.ReadItems((GameGridInventory)inventory);
                residents = items == null ? "null" : items.Count.ToString();
            }
            Write($"[交互首错:{kind}] {context} | {description} | inventory={inventory?.GetType().FullName}, residents={residents}, parentMatches={ReferenceEquals(inventory, item?.parentInventory)} | slotOwners={Owners(Slot)} | tagOwners={Owners(Tag)} | {error}");
        }
        catch (Exception diagnosticError)
        {
            // A diagnostic failure must not replace the original gameplay exception.
            Core.Log?.Warning($"[交互首错诊断失败] {diagnosticError}");
        }
    }

    private static IEnumerable<CodeInstruction> MouseReads(IEnumerable<CodeInstruction> code) => Replace(code,
        AccessTools.Method(typeof(GameItem), nameof(GameItem.GetIncompleteSlotInInventory)),
        AccessTools.Method(typeof(FaultTrace), nameof(ReadItemSlot)), 1);

    private static IEnumerable<CodeInstruction> TemperatureWrites(IEnumerable<CodeInstruction> code) => Replace(code,
        Tag, AccessTools.Method(typeof(FaultTrace), nameof(WriteTag)), 1);

    private static IEnumerable<CodeInstruction> TooltipReads(IEnumerable<CodeInstruction> code)
    {
        var result = Replace(code, AccessTools.Method(typeof(TooltipListener), nameof(TooltipListener.GetTooltip)),
            AccessTools.Method(typeof(FaultTrace), nameof(ReadTooltip)), 1);
        return Replace(result, AccessTools.Method(typeof(TooltipListener), nameof(TooltipListener.GetTooltipAdvanced)),
            AccessTools.Method(typeof(FaultTrace), nameof(ReadAdvancedTooltip)), 1);
    }

    private static IEnumerable<CodeInstruction> Replace(IEnumerable<CodeInstruction> instructions, MethodInfo original, MethodInfo replacement, int expected)
    {
        var code = instructions.ToList();
        var sites = code.Where(i => i.Calls(original)).ToList();
        if (sites.Count != expected) throw new InvalidOperationException($"首错调用点 {original.Name} IL 已变化：期望 {expected}，实际 {sites.Count}");
        foreach (var site in sites)
        {
            site.opcode = OpCodes.Call;
            site.operand = replacement;
        }
        return code;
    }
}
