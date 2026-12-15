using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;

namespace BetterPerformance;

// Modify only the four writes in CreateHandnote, not the shared ModifyTag method.
internal static class HandnoteFix
{
    internal static void Install(Harmony harmony)
    {
        harmony.Patch(AccessTools.Method(typeof(PreBuiltItemHelper), nameof(PreBuiltItemHelper.CreateHandnote),
                new[] { typeof(string), typeof(string), typeof(string), typeof(int) }),
            transpiler: new HarmonyMethod(typeof(HandnoteFix), nameof(Rewrite)));
        Core.Log?.Log("[优化] 纸条四次写入已局部优化；不挂接公共 ModifyTag");
    }

    internal static GameItem WriteTag(GameItem item, string tag, Action<TagState> action, bool skipValidate) =>
        FaultTrace.WriteTag(item, tag, action, skipValidate || Core.HandnoteSkipValidate?.Value == true);

    internal static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var method = AccessTools.Method(typeof(GameItem), nameof(GameItem.ModifyTag),
            new[] { typeof(string), typeof(Action<TagState>), typeof(bool) });
        var matches = code.Where(i => i.Calls(method)).ToList();
        if (matches.Count != 4) throw new InvalidOperationException($"纸条写入 IL 已变化：期望 4 处，实际 {matches.Count} 处");
        var replacement = AccessTools.Method(typeof(HandnoteFix), nameof(WriteTag));
        foreach (var instruction in matches)
        {
            instruction.opcode = OpCodes.Call;
            instruction.operand = replacement;
        }
        return code;
    }
}
