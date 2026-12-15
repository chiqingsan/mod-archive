using System.Reflection;
using System.Runtime.Serialization;

namespace BetterPerformance.Tests;

// Exercise the built mod's managed logic without starting Unity or constructing UI.
internal static class RuntimeRegressionTests
{
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

    internal static void Run()
    {
        TestTooltipCache();
        TestOccupancy();
        TestSearchAfterMove();
        TestSearchRules();
        TestSearchPaddedEdges();
        TestShowFailure();
        TestModuleFailure();
        TestVanillaTempStatReset();
        TestQueriesDisabled();
        TestDiagnostics();
        TestSoldTraceScope();
        TestInventoryReadFix();
        TestSoldCleanupFix();
        TestBatchInventoryVisuals();
        TestSaveLoadFix();
        TestInteractionRepair();
        var loadInstaller = ModType("SaveLoadFix").GetMethod("Install", Static)!;
        Check(HarmonyLib.PatchProcessor.GetOriginalInstructions(typeof(Core).GetMethod(nameof(Core.OnEnable))!)
                .Any(i => Equals(i.operand, loadInstaller)), "Repair must retain the separately tested load optimization installation.");
        Call("FrameProbe", "Reset");
        foreach (float delta in new[] { .005f, .02f, .04f, .08f, .2f }) Call("FrameProbe", "Add", delta);
        Check((int)ModType("FrameProbe").GetField("frames", Static)!.GetValue(null)! == 5, "Frame probe must count every sample.");
        Check((int)ModType("FrameProbe").GetField("over50", Static)!.GetValue(null)! == 2, "Frame thresholds must count long frames.");
        Call("FrameProbe", "Reset");
        // The offline process has no initialized ModLoader game-assembly catalog.
        var scan = ModScanner.Scan(new[] { typeof(Core).Assembly.Location }, new[]
        {
            "netstandard", "Assembly-CSharp", "0Harmony", "UnityEngine.CoreModule",
            "UnityEngine.UI", "UnityEngine.TextRenderingModule", "UnityEngine.InputLegacyModule"
        });
        Check(!scan.Refused && scan.Pending.Count == 0 && scan.Capabilities.Count == 0,
            "Built mod must pass the current game's scanner without permissions: " + scan.Error + " " + scan.FormatFindings());
        Console.WriteLine("Runtime regressions passed (tooltip, occupancy, moved-item search, admission, stacking order/priority, passthrough, padded edges, exception cleanup, disabled queries, optional diagnostics).");
    }

    private static Type ModType(string name) => typeof(Core).Assembly.GetType("BetterPerformance." + name, true)!;

    private static object? Call(string type, string method, params object?[] args) =>
        ModType(type).GetMethod(method, Static)!.Invoke(null, args);

    private static void Set(string type, string field, object value) =>
        ModType(type).GetField(field, Static)!.SetValue(null, value);

    private static T Empty<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));

    private sealed class TraceTooltipItem : GameItemElement
    {
        private TraceTooltipItem() : base("test", "", "") { }
        internal int Builds;
        internal RichText Text = null!;
        internal Exception? Failure;
        public override RichText GetTooltip() { Builds++; if (Failure != null) throw Failure; return Text; }
        public override RichText GetTooltipAdvanced() => GetTooltip();
    }

    private static void TestInteractionRepair()
    {
        var probe = ModType("FaultTrace");
        var output = probe.GetField("Write", Static)!;
        var originalOutput = output.GetValue(null);
        var messages = new List<string>();
        output.SetValue(null, (Action<string>)messages.Add);
        Call("FaultTrace", "Reset");
        try
        {
            foreach (var pair in new[]
            {
                (typeof(ItemMouseHandler), "OnEventUpdate", "MouseReads"),
                (typeof(ItemTooltipHandler), "OnEventUpdate", "TooltipReads"),
                (typeof(ChemicalHelper), nameof(ChemicalHelper.HandleAmbientTempDrop), "TemperatureWrites"),
                (typeof(PreBuiltItemHelper), nameof(PreBuiltItemHelper.CreateHandnote), "Rewrite")
            })
            {
                var target = HarmonyLib.AccessTools.Method(pair.Item1, pair.Item2);
                var code = HarmonyLib.PatchProcessor.GetOriginalInstructions(target);
                var result = ((IEnumerable<HarmonyLib.CodeInstruction>)Call(pair.Item1 == typeof(PreBuiltItemHelper) ? "HandnoteFix" : "FaultTrace", pair.Item3, code)!).ToList();
                Check(result.Any(i => i.operand is MethodInfo method && (method.DeclaringType == probe || method.DeclaringType == ModType("HandnoteFix"))),
                    "Current game's exact caller IL must bind the local helper: " + pair.Item3);
            }

            var item = Item(new GridShapeBuilder(1, 1));
            var grid = Inventory<GameGridInventory>(new GridShapeBuilder(2, 2), item);
            item.parentInventory = grid;
            Check(((SlotMarker)Call("FaultTrace", "ReadItemSlot", item)!).index == 0 && messages.Count == 0,
                "Healthy slot calls must preserve the stock result and produce no diagnostic output.");
            HarmonyLib.AccessTools.Field(typeof(GameGridInventory), "items").SetValue(grid, null);
            for (int i = 0; i < 3; i++)
            {
                bool failed = false;
                try { Call("FaultTrace", "ReadItemSlot", item); }
                catch (TargetInvocationException e) when (e.InnerException is ArgumentNullException) { failed = true; }
                Check(failed, "Malformed inventory must still throw its original exception, not return an empty slot.");
            }
            Check(messages.Count == 1 && messages[0].Contains("residents=null") && messages[0].Contains("parentMatches=True"),
                "First slot failure must capture actual inventory state once per scene.");

            var sentinel = new InvalidOperationException("tag action failure");
            item.state = new TagSystem();
            Action<TagState> failAction = _ => throw sentinel;
            try { Call("FaultTrace", "WriteTag", item, "test", failAction, true); }
            catch (TargetInvocationException e) { Check(ReferenceEquals(e.InnerException, sentinel), "Tag probe must preserve exact exception identity."); }
            Check(messages.Count == 2 && messages[1].Contains("tag=test"), "Tag failure must capture its actual tag and action.");

            Config("TooltipCacheEnabled", true);
            ConfigInt("TooltipCacheFrames", 30);
            SetClock(100);
            Call("TooltipCache", "Clear");
            var tooltip = Empty<TraceTooltipItem>();
            tooltip.Text = Empty<RichText>();
            Check(ReferenceEquals(Call("FaultTrace", "BuildTooltip", tooltip, false), tooltip.Text), "Caller cache must retain actual tooltip text.");
            Call("FaultTrace", "BuildTooltip", tooltip, false);
            Check(tooltip.Builds == 1, "Caller cache must avoid a second shared-method call.");
            SetClock(130);
            Call("FaultTrace", "BuildTooltip", tooltip, false);
            Check(tooltip.Builds == 2, "Caller cache must expire.");
            Config("TooltipCacheEnabled", false);
            tooltip.Failure = sentinel;
            try { Call("FaultTrace", "BuildTooltip", tooltip, true); }
            catch (TargetInvocationException e) { Check(ReferenceEquals(e.InnerException, sentinel), "Tooltip failure must not become empty content."); }
            Check(messages.Count == 3 && messages[2].Contains("advanced=True"), "Tooltip probe must identify the actual failing listener.");
            Call("FaultTrace", "Reset");
            output.SetValue(null, (Action<string>)(_ => throw new Exception("diagnostic writer failure")));
            try { Call("FaultTrace", "WriteTag", item, "test", failAction, true); }
            catch (TargetInvocationException e) { Check(ReferenceEquals(e.InnerException, sentinel), "Diagnostic failure must not replace the gameplay failure."); }

            foreach (bool enabled in new[] { false, true })
            {
                Config("HandnoteSkipValidate", enabled);
                var note = Empty<StatItem>();
                note.shape = note.modifiedShape = new GridShapeBuilder(1, 1).SetDataFill(1);
                note.state = new TagSystem();
                Action<TagState> write = tag => tag.SetInt(42);
                foreach (string tag in new[] { "HANDNOTE_TITLE", "HANDNOTE_BODY", "HANDNOTE_SIGN", "HANDNOTE_FONT" })
                    Call("HandnoteFix", "WriteTag", note, tag, write, false);
                Check(note.Validations == (enabled ? 0 : 4), "Local note optimization must honor its toggle and preserve all writes.");
                Check(note.state.GetTag("HANDNOTE_FONT").GetInt() == 42, "Paper values must still be written.");
            }
        }
        finally { output.SetValue(null, originalOutput); Call("FaultTrace", "Reset"); }
    }

    private static void TestSaveLoadFix()
    {
        Config("OptimizeSaveLoading", true);
        Config("PerfTraceEnabled", true);
        Call("SaveLoadFix", "Reset");
        var item = Item(new GridShapeBuilder(1, 1).SetDataFill(1));
        item.state = new TagSystem();
        var parent = Empty<GameItemElement>();
        var inventory = Inventory<GameGridInventory>(new GridShapeBuilder(2, 2), item);
        object? Begin()
        {
            object?[] args = { null };
            Call("SaveLoadFix", "BeginLoad", args);
            return args[0];
        }
        SlotMarker? Slot(bool shape) => (SlotMarker?)Call("SaveLoadFix", shape ? "ShapeSlot" : "StateSlot", inventory, item);
        void End(object? scope, Exception? error = null) => Call("SaveLoadFix", "End", scope, error);
        try
        {
            Check(Slot(true)?.index == 0 && Slot(false)?.index == 0, "Outside loading must construct original slots.");
            var scope = Begin()!;
            Check(Slot(true) == null && Slot(false) == null, "Unmodified children need no slots while loading.");
            Check(item.GetParentShapeModifier(parent, Slot(true), item.modifiedShape, item.state) ==
                item.GetParentShapeModifier(parent, inventory.GetIncompleteItemInventorySlot(item), item.modifiedShape, item.state),
                "Empty shape modifiers must agree with actual vanilla method.");
            Check(item.GetParentStateModifier(parent, Slot(false), item.modifiedShape, item.state) ==
                item.GetParentStateModifier(parent, inventory.GetIncompleteItemInventorySlot(item), item.modifiedShape, item.state),
                "Empty state modifiers must agree with actual vanilla method.");
            Check(Begin() == null, "Nested loading must retain the outer scope.");
            End(null);
            Check(Slot(true) == null, "Nested finalizer must not end outer loading.");
            object?[] decode = { new List<SaveItemNode> { new(), new() }, null };
            Call("SaveLoadFix", "BeginDecode", decode);
            Check(decode[1] == null && (int)scope.GetType().GetField("Items", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(scope)! == 2,
                "Nested decode must aggregate counts without owning outer scope.");

            int callbacks = 0;
            var shapeValue = new GridShapeBuilder(1, 1).SetDataFill(1);
            var stateValue = new List<ItemStateModifier>();
            for (int bits = 0; bits < 4; bits++)
            {
                item.parentItemShapeModifierForItemFunc = (bits & 1) == 0 ? null : (_, _, s, _, _, _) =>
                { Check(s.index == 0 && ReferenceEquals(s.inventory, inventory), "Item shape callback must receive original slot."); callbacks++; return shapeValue; };
                inventory.parentItemShapeModifierForItemFunc = (bits & 2) == 0 ? null : (_, _, s, _, _, _) =>
                { Check(s.index == 0, "Inventory shape callback must receive original index."); callbacks++; return shapeValue; };
                item.parentItemStateModifierForItemFunc = (bits & 1) == 0 ? null : (_, _, s, _, _, _) =>
                { Check(s.index == 0, "Item state callback must receive original index."); callbacks++; return stateValue; };
                inventory.parentItemStateModifierForItemFunc = (bits & 2) == 0 ? null : (_, _, s, _, _, _) =>
                { Check(s.index == 0, "Inventory state callback must receive original index."); callbacks++; return stateValue; };
                Check(item.GetParentShapeModifier(parent, Slot(true), item.modifiedShape, item.state) ==
                    item.GetParentShapeModifier(parent, inventory.GetIncompleteItemInventorySlot(item), item.modifiedShape, item.state),
                    "Item/inventory shape modifier results must match vanilla in all four combinations.");
                Check(item.GetParentStateModifier(parent, Slot(false), item.modifiedShape, item.state) ==
                    item.GetParentStateModifier(parent, inventory.GetIncompleteItemInventorySlot(item), item.modifiedShape, item.state),
                    "Item/inventory state modifier results must match vanilla in all four combinations.");
            }
            Check(callbacks == 16, "Every expected original modifier callback must run, without loss or extra invocation.");
            item.parentItemShapeModifierForItemFunc = null;
            inventory.parentItemShapeModifierForItemFunc = null;
            item.parentItemStateModifierForItemFunc = null;
            inventory.parentItemStateModifierForItemFunc = null;
            var derivedGrid = Inventory<DerivedGrid>(new GridShapeBuilder(2, 2), item);
            Check(Call("SaveLoadFix", "ShapeSlot", derivedGrid, item) is SlotMarker, "Derived inventory must keep virtual slot access.");
            Check(Call("SaveLoadFix", "StateSlot", inventory, Empty<StatItem>()) is SlotMarker, "Derived item must keep original slot access.");
            End(scope, new InvalidOperationException("load failure"));
            Check(Slot(true) != null, "Failed load must release the optimization scope.");

            Config("OptimizeSaveLoading", false);
            scope = Begin()!;
            Check(Slot(true) != null && Slot(false) != null, "Disabled optimization must preserve original slots even with tracing enabled.");
            End(scope);
            Config("PerfTraceEnabled", false);
            Check(Begin() == null, "Disabled optimization and probes must not allocate a scope.");
            Config("OptimizeSaveLoading", true);
            object?[] standalone = { new List<SaveItemNode>(), null };
            Call("SaveLoadFix", "BeginDecode", standalone);
            Check(standalone[1] != null && Slot(true) == null, "Standalone decoding must have its own bounded scope.");
            End(standalone[1]);

            var method = HarmonyLib.AccessTools.Method(typeof(GameItem), nameof(GameItem.ComputeModifiedShapeState));
            var original = HarmonyLib.PatchProcessor.GetOriginalInstructions(method);
            var rewritten = ((IEnumerable<HarmonyLib.CodeInstruction>)Call("SaveLoadFix", "Rewrite",
                original.Select(i => new HarmonyLib.CodeInstruction(i)).ToList())!).ToList();
            Check(rewritten.Count(i => Equals(i.operand, ModType("SaveLoadFix").GetMethod("ShapeSlot", Static))) == 1 &&
                rewritten.Count(i => Equals(i.operand, ModType("SaveLoadFix").GetMethod("StateSlot", Static))) == 1,
                "Current Rev13 IL must bind exactly one shape slot and one state slot.");
            var changed = original.Select(i => new HarmonyLib.CodeInstruction(i)).ToList();
            changed.RemoveAt(changed.FindIndex(i => HarmonyLib.CodeInstructionExtensions.Calls(i,
                HarmonyLib.AccessTools.Method(typeof(GameInventory), nameof(GameInventory.GetIncompleteItemInventorySlot)))));
            // 游戏 IL 变化时回退原版指令（不再抛异常打断读档），且不得替换任何槽位调用。
            var rejected = ((IEnumerable<HarmonyLib.CodeInstruction>)Call("SaveLoadFix", "Rewrite", changed)!).ToList();
            Check(rejected.Count == changed.Count &&
                !rejected.Any(i => Equals(i.operand, ModType("SaveLoadFix").GetMethod("ShapeSlot", Static)) ||
                                   Equals(i.operand, ModType("SaveLoadFix").GetMethod("StateSlot", Static))),
                "Changed game IL must fall back to the original instructions without rewriting any slot call.");

            // The game's MonoMod emitter cannot detour under this .NET 6 host.
            // Populate its real patch registry to exercise the ownership check only.
            var target = HarmonyLib.AccessTools.Method(typeof(GameItem), nameof(GameItem.GetParentShapeModifier));
            var shared = typeof(HarmonyLib.Harmony).Assembly.GetType("HarmonyLib.HarmonySharedState", true)!;
            var registry = (Dictionary<MethodBase, byte[]>)shared.GetField("state", Static)!.GetValue(null)!;
            registry.TryGetValue(target, out var previous);
            var info = new HarmonyLib.PatchInfo
            {
                prefixes = new[] { new HarmonyLib.Patch(new HarmonyLib.HarmonyMethod(typeof(RuntimeRegressionTests), nameof(ObserveLoadModifier)),
                    0, "BetterPerformance.Tests.LoadConflict") }
            };
            var serialization = typeof(HarmonyLib.Harmony).Assembly.GetType("HarmonyLib.PatchInfoSerialization", true)!;
            try
            {
                registry[target] = (byte[])serialization.GetMethod("Serialize", Static)!.Invoke(null, new object[] { info })!;
                Check(!(bool)Call("SaveLoadFix", "Compatible")!, "Foreign modifier patches must disable the load shortcut.");
                scope = Begin()!;
                Check(Slot(true) != null, "Conflicting patches must retain original slots.");
                End(scope);
            }
            finally
            {
                if (previous == null) registry.Remove(target);
                else registry[target] = previous;
            }
            Check((bool)Call("SaveLoadFix", "Compatible")!, "A later load must recheck compatibility after another mod is removed.");
        }
        finally { Call("SaveLoadFix", "Reset"); }
    }

    private static void ObserveLoadModifier() { }

    private static void TestBatchInventoryVisuals()
    {
        var type = ModType("BatchInventoryVisuals");
        var scopeType = type.GetNestedType("Scope", BindingFlags.NonPublic)!;
        var table = Empty<GameGridInventory>();
        var sold = Empty<GameGridInventory>();
        var other = Empty<GameGridInventory>();
        object Scope(bool batch)
        {
            var scope = Activator.CreateInstance(scopeType, true)!;
            scopeType.GetField("Table", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(scope, table);
            scopeType.GetField("Sold", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(scope, sold);
            scopeType.GetField("Batch", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(scope, batch);
            Set("BatchInventoryVisuals", "active", scope);
            return scope;
        }
        var flushed = new List<GameInventory>();
        var flushField = type.GetField("FlushVisual", Static)!;
        var original = flushField.GetValue(null)!;
        flushField.SetValue(null, (Action<GameInventory>)(i => flushed.Add(i)));
        try
        {
            Check(!(bool)Call("BatchInventoryVisuals", "TryDefer", table)!, "Outside batch must refresh synchronously.");
            var scope = Scope(true);
            for (int i = 0; i < 80; i++)
            {
                Check((bool)Call("BatchInventoryVisuals", "TryDefer", table)!, "Table refresh must be deferred in batch.");
                Check((bool)Call("BatchInventoryVisuals", "TryDefer", sold)!, "Sold inventory refresh must be deferred in batch.");
            }
            Check((bool)Call("BatchInventoryVisuals", "TryDefer", other)!, "Any plain GameGridInventory refresh must be deferred in batch.");
            Check(!(bool)Call("BatchInventoryVisuals", "TryDefer", Empty<DerivedGrid>())!, "Derived inventory must remain synchronous.");
            Call("BatchInventoryVisuals", "End", new object?[] { null, null });
            Check(flushed.Count == 0, "Nested scope must not flush its outer operation.");
            Call("BatchInventoryVisuals", "End", scope, null);
            Check(flushed.SequenceEqual(new GameInventory[] { table, sold, other }), "161 requests must flush exactly three in original target order.");
            Check(!(bool)Call("BatchInventoryVisuals", "TryDefer", table)!, "Scope must end after flush.");
            flushed.Clear();
            scope = Scope(false);
            Check(!(bool)Call("BatchInventoryVisuals", "TryDefer", table)!, "Disabled optimization must keep synchronous behavior.");
            Call("BatchInventoryVisuals", "End", scope, null);
            Check(flushed.Count == 0, "Disabled optimization must not repeat already synchronous refreshes.");
            scope = Scope(true);
            Call("BatchInventoryVisuals", "TryDefer", table);
            flushField.SetValue(null, (Action<GameInventory>)(_ => throw new InvalidOperationException("visual failure")));
            // 视觉补刷失败只记录日志，不再把异常抛回拖放/开门调用链。
            Call("BatchInventoryVisuals", "End", scope, null);
            Check(!(bool)Call("BatchInventoryVisuals", "TryDefer", table)!, "Flush failure must release scope.");
            scope = Scope(true);
            Call("BatchInventoryVisuals", "TryDefer", table);
            Call("BatchInventoryVisuals", "End", scope, new Exception("primary gameplay failure"));
            Check(!(bool)Call("BatchInventoryVisuals", "TryDefer", table)!, "Gameplay failure cleanup must release scope.");
            var code = HarmonyLib.PatchProcessor.GetOriginalInstructions(HarmonyLib.AccessTools.Method(typeof(GameItem), nameof(GameItem.ValidateShapeState)));
            var rewritten = ((IEnumerable<HarmonyLib.CodeInstruction>)Call("BatchInventoryVisuals", "Rewrite", code)!).ToList();
            Check(rewritten.Count(i => Equals(i.operand, type.GetMethod("RefreshParent", Static))) == 1,
                "Current game must have exactly one parent inventory visual call to replace.");
        }
        finally { flushField.SetValue(null, original); }
    }

    private static void TestSoldCleanupFix()
    {
        var items = Enumerable.Range(0, 1000).Select(_ => (GameItem)Empty<GameItemElement>()).ToList();
        var expected = new List<GameItem>(items);
        var unrelated = new List<GameItem>(items);
        Set("SoldCleanupFix", "activeItems", items);
        // Non-tail removal can occur if a callback rearranges the inventory.
        foreach (var index in new[] { 37, 0, 500 })
        {
            var item = expected[index];
            Check((bool)Call("SoldCleanupFix", "Contains", items, item)! == expected.Contains(item), "Membership must agree before removal.");
            Check((bool)Call("SoldCleanupFix", "Remove", items, item)! == expected.Remove(item), "Non-tail removal must preserve vanilla behavior.");
            Check(items.SequenceEqual(expected), "Non-tail removal must preserve order.");
        }
        while (expected.Count > 0)
        {
            var item = expected[expected.Count - 1];
            Check((bool)Call("SoldCleanupFix", "Contains", items, item)!, "Tail membership must be true.");
            Check((bool)Call("SoldCleanupFix", "Remove", items, item)! == expected.Remove(item), "Tail removal must agree with vanilla.");
            Check(items.SequenceEqual(expected), "Every intermediate inventory must match vanilla.");
        }
        Check(!(bool)Call("SoldCleanupFix", "Remove", items, Empty<GameItemElement>())!, "Missing items must return false.");
        var other = unrelated[0];
        Call("SoldCleanupFix", "Remove", unrelated, other);
        Check(unrelated.Count == 999 && !unrelated.Contains(other), "Unrelated inventories must keep ordinary removal.");
        Call("SoldCleanupFix", "End", new object?[] { null });
        Check(ModType("SoldCleanupFix").GetField("activeItems", Static)!.GetValue(null) == null, "Finalizer must release the sold inventory reference.");
        var code = HarmonyLib.PatchProcessor.GetOriginalInstructions(HarmonyLib.AccessTools.Method(typeof(GameGridInventory), nameof(GameGridInventory.Expel)));
        var rewritten = ((IEnumerable<HarmonyLib.CodeInstruction>)Call("SoldCleanupFix", "Rewrite", code)!).ToList();
        Check(rewritten.Count == code.Count, "Rewrite must preserve the original Expel body and callbacks.");
        foreach (string name in new[] { "Contains", "Remove" })
            Check(rewritten.Count(i => Equals(i.operand, ModType("SoldCleanupFix").GetMethod(name, Static))) == 1, "Current game IL must match each replacement once.");
    }

    private static void TestInventoryReadFix()
    {
        var first = Item(new GridShapeBuilder(1, 1).SetDataFill(1));
        var second = Item(new GridShapeBuilder(1, 1).SetDataFill(1));
        var inventory = Inventory<GameGridInventory>(new GridShapeBuilder(2, 2).SetDataFill(0), first, second);
        var snapshot = inventory.childItems;
        var field = HarmonyLib.AccessTools.Field(typeof(GameGridInventory), "items");
        var live = (List<GameItem>)Call("InventoryReadFix", "ReadItems", inventory)!;
        Check(live.Count == snapshot.Count && live.IndexOf(second) == snapshot.IndexOf(second), "Direct reads must preserve count and slot indices.");
        live.Remove(first);
        Check(live.IndexOf(second) == 0 && inventory.childItems.IndexOf(second) == 0, "Index must reflect removals immediately.");
        Check(snapshot.Count == 2, "Public snapshots must remain independent.");
        var derived = Inventory<DerivedGrid>(new GridShapeBuilder(2, 2).SetDataFill(0), first);
        Check(!ReferenceEquals(Call("InventoryReadFix", "ReadItems", derived), Call("InventoryReadFix", "ReadItems", derived)),
            "Derived inventories must retain their virtual snapshot getter.");
        foreach (var target in new[]
        {
            (HarmonyLib.AccessTools.Method(typeof(GameGridInventory), "GetIncompleteItemInventorySlot"), 1),
            (HarmonyLib.AccessTools.Method(typeof(SoldItem), nameof(SoldItem.HandleSoldItem)), 2)
        })
        {
            var code = HarmonyLib.PatchProcessor.GetOriginalInstructions(target.Item1);
            var rewritten = ((IEnumerable<HarmonyLib.CodeInstruction>)Call("InventoryReadFix", "Rewrite", code, target.Item2)!).ToList();
            Check(rewritten.Count(i => Equals(i.operand, ModType("InventoryReadFix").GetMethod("ReadItems", Static))) == target.Item2,
                "Current game IL must contain exactly the expected immediate snapshot reads.");
        }
    }

    private sealed class DerivedGrid : GameGridInventory
    {
        public DerivedGrid() : base(1, 1) { }
    }

    private static void TestSoldTraceScope()
    {
        Config("PerfTraceEnabled", true);
        Call("PerfTrace", "Reset");
        object?[] outside = { 0L };
        Call("PerfTrace", "BeginSoldLookup", outside);
        Check((long)outside[0]! == 0, "Sold lookup outside settlement must not be timed.");
        object?[] scope = { 0L };
        Call("PerfTrace", "BeginHandleSoldItem", scope);
        object?[] inside = { 0L };
        Call("PerfTrace", "BeginSoldLookup", inside);
        Check((long)inside[0]! > 0, "Sold lookup inside settlement must be timed.");
        Call("PerfTrace", "EndHandleSoldItem", scope[0]);
        outside[0] = 0L;
        Call("PerfTrace", "BeginSoldLookup", outside);
        Check((long)outside[0]! == 0, "Settlement finalizer must clear the timing scope.");
        Call("PerfTrace", "Reset");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void Config(string key, bool value)
    {
        var entry = Activator.CreateInstance(typeof(ConfigEntry<bool>), BindingFlags.Instance | BindingFlags.NonPublic,
            null, new object[] { value }, null)!;
        Set("Core", "<" + key + ">k__BackingField", entry);
    }

    private static void ConfigInt(string key, int value)
    {
        var entry = Activator.CreateInstance(typeof(ConfigEntry<int>), BindingFlags.Instance | BindingFlags.NonPublic,
            null, new object[] { value }, null)!;
        Set("Core", "<" + key + ">k__BackingField", entry);
    }

    private static void SetClock(int frame)
    {
        var field = ModType("TooltipCache").GetField("Clock", Static)!;
        field.SetValue(null, (Func<int>)(() => frame));
    }

    private static void TestTooltipCache()
    {
        Config("TooltipCacheEnabled", true);
        ConfigInt("TooltipCacheFrames", 30);
        SetClock(100);

        var element = Empty<GameItemElement>();
        var other = Empty<GameItemElement>();
        var text = Empty<RichText>();

        // First call: cache miss, vanilla builds, the postfix stores frame 100.
        Check((bool)Call("Hooks", "GetTooltipPrefix", element, null)!, "First call must let vanilla build the tooltip.");
        Call("Hooks", "GetTooltipPostfix", element, text);

        // Inside the window the cached text is reused and the postfix must not
        // refresh the stored frame (that would freeze the tooltip forever).
        SetClock(129);
        Check(!(bool)Call("Hooks", "GetTooltipPrefix", element, null)!, "Cache hit expected inside the frame window.");
        Call("Hooks", "GetTooltipPostfix", element, text);

        // Age reaches the configured lifetime: the entry must expire.
        SetClock(130);
        Check((bool)Call("Hooks", "GetTooltipPrefix", element, null)!, "Cache must expire after TooltipCacheFrames.");

        // Another element never reuses the cached text.
        SetClock(101);
        Check((bool)Call("Hooks", "GetTooltipPrefix", other, null)!, "Another element must not use the cached tooltip.");
    }

    private static GameItemElement Item(GridShape shape)
    {
        var item = Empty<GameItemElement>();
        item.modifiedShape = shape;
        item.unitCount = 1;
        return item;
    }

    private static T Inventory<T>(GridShape shape, params GameItem[] items) where T : GameGridInventory
    {
        var inventory = Empty<T>();
        typeof(GameGridInventory).GetField("items", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(inventory, items.ToList());
        typeof(GameGridInventory).GetField("<inventoryShape>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(inventory, shape);
        return inventory;
    }

    private static void TestOccupancy()
    {
        Config("GridOccupancyShortcut", true);
        for (var width = 1; width <= 3; width++)
        for (var height = 1; height <= 3; height++)
        {
            var cells = width * height;
            for (var mask = 0; mask < (1 << cells); mask++)
            {
                var items = new List<GameItem>();
                for (var cell = 0; cell < cells; cell++)
                    if ((mask & (1 << cell)) != 0)
                        items.Add(Item(new GridShapeBuilder(1, 1).SetDataFill(1).SetPosition(cell % width, cell / width)));
                var inventory = Inventory<GameGridInventory>(new GridShapeBuilder(width, height), items.ToArray());
                object?[] args = { inventory, false, null };
                Check(!(bool)Call("RefQueries", "HasFreeCellPrefix", args)!, "Valid grid should use the occupancy shortcut.");
                Check((bool)args[1]! == inventory.HasFreeCell(), "Occupancy must agree with vanilla, including edge cells.");
            }
        }
        var rotated = Item(new GridShapeBuilder(1, 2).SetDataFill(1).SetOrientation(1));
        var full = Inventory<GameGridInventory>(new GridShapeBuilder(2, 1), rotated);
        object?[] rotatedArgs = { full, true, null };
        Check(!(bool)Call("RefQueries", "HasFreeCellPrefix", rotatedArgs)! && !(bool)rotatedArgs[1]!,
            "Rotated items must cover their last row and column.");
    }

    // Keep the real search and bitmap logic; substitute only Unity's slot/UI boundary.
    private sealed class SearchInventory : GameGridInventory
    {
        private SearchInventory() : base(1, 1) { }
        internal bool Reject;
        public override bool MayHaveValidInventorySlot(GameItem item) => !Reject;

        public override SlotMarker TryInventorySlot(GameItem item, int amount, UnityEngine.Vector2 position,
            GridShape shape, TagSystem state)
        {
            return new SlotMarker { item = item, inventory = this, itemGridShape = shape,
                numTransfer = !shape.FullyIntersects(inventoryShape, (b, other) => b != 1 || other == 0)
                    || childItems.Any(other => shape.Intersects(other.modifiedShape)) ? 0 : 1 };
        }
    }

    private static void TestSearchAfterMove()
    {
        Config("Fix4", true);
        var blocker = Item(new GridShapeBuilder(1, 1).SetDataFill(1));
        var inventory = Inventory<SearchInventory>(new GridShapeBuilder(3, 1), blocker);
        var incoming = Item(new GridShapeBuilder(2, 1).SetDataFill(1));
        object?[] first = { inventory, incoming, true, null, false };
        Check(!(bool)Call("Fix4", "TryFindOneValidInventorySlotPrefix", first)! && first[3] is SlotMarker,
            "First search must find the right-hand space.");
        blocker.modifiedShape = new GridShapeBuilder(1, 1).SetDataFill(1).SetPosition(2, 0);
        object?[] moved = { inventory, incoming, true, null, false };
        Check(!(bool)Call("Fix4", "TryFindOneValidInventorySlotPrefix", moved)! && moved[3] is SlotMarker marker
            && marker.itemGridShape.minX == 0, "Moving a blocker must expose the newly free left-hand space.");
    }

    private static void TestSearchRules()
    {
        Config("Fix4", true);
        var incoming = Item(new GridShapeBuilder(1, 1).SetDataFill(1));
        var right = Item(new GridShapeBuilder(1, 1).SetDataFill(1).SetPosition(1, 0));
        var left = Item(new GridShapeBuilder(1, 1).SetDataFill(1));
        incoming.mayStackItemFunc = (_, _) => true;
        right.mayStackItemFunc = (_, _) => true;
        left.mayStackItemFunc = (_, _) => true;
        var inventory = Inventory<SearchInventory>(new GridShapeBuilder(2, 1), right, left);
        inventory.slotPriorityFunc = (_, _, _) => 4;
        incoming.slotPriorityFunc = (_, _, _) => 9;

        inventory.Reject = true;
        object?[] denied = { inventory, incoming, true, null, false };
        Check(!(bool)Call("Fix4", "TryFindOneValidInventorySlotPrefix", denied)! && denied[3] == null,
            "Rejected inventories must not return a stacking slot.");
        Check(inventory.TryFindOneValidInventorySlot(incoming, true) == null,
            "Vanilla also rejects the same stacking request.");

        inventory.Reject = false;
        // Reverse the stored order again: both searches must choose the left stack.
        typeof(GameGridInventory).GetField("items", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(inventory, new List<GameItem> { right, left });
        object?[] allowed = { inventory, incoming, true, null, false };
        Check(!(bool)Call("Fix4", "TryFindOneValidInventorySlotPrefix", allowed)!, "Stacking shortcut should run.");
        var marker = (SlotMarker)allowed[3]!;
        var vanilla = inventory.TryFindOneValidInventorySlot(incoming, true);
        Check(ReferenceEquals(marker.targetItem, left) && ReferenceEquals(marker.targetItem, vanilla.targetItem)
            && marker.priority == 9 && marker.priority == vanilla.priority && marker.numTransfer == vanilla.numTransfer,
            "Stack target, priority and amount must match vanilla.");

        // Either passthrough callback must leave the whole search to vanilla,
        // before admission rejects the outer inventory.
        inventory.Reject = true;
        for (var source = 0; source < 2; source++)
        {
            var calls = 0;
            Func<GameItem, GameInventory, SlotMarker, GameItem, bool> callback = (_, _, _, _) => { calls++; return false; };
            inventory.slotSearchPassthroughForItemFunc = source == 0 ? callback : null;
            left.slotSearchPassthroughForItemFunc = source == 1 ? callback : null;
            object?[] passthrough = { inventory, incoming, true, null, false };
            Check((bool)Call("Fix4", "TryFindOneValidInventorySlotPrefix", passthrough)! && calls == 0,
                "Passthrough inventories must run the original search without evaluating callbacks twice.");
            inventory.TryFindOneValidInventorySlot(incoming, true);
            Check(calls > 0, "Vanilla must evaluate passthrough before checking outer admission.");
        }
    }

    private static void TestSearchPaddedEdges()
    {
        Config("Fix4", true);
        foreach (var vertical in new[] { false, true })
        foreach (var padded in new[] { false, true })
        {
            var width = vertical ? 1 : 2;
            var height = vertical ? 2 : 1;
            var blocker = Item(new GridShapeBuilder(1, 1).SetDataFill(1));
            var inventory = Inventory<SearchInventory>(
                new GridShapeBuilder(width, height).SetDataOutside(1), blocker);
            var incoming = Item(new GridShapeBuilder().SetData(padded ? "10" : "11", width));
            object?[] args = { inventory, incoming, true, null, false };
            Check(!(bool)Call("Fix4", "TryFindOneValidInventorySlotPrefix", args)!,
                "Edge searches must exercise the optimized path.");
            var actual = args[3] as SlotMarker;
            var vanilla = inventory.TryFindOneValidInventorySlot(incoming, true);
            if (padded)
            {
                Check(actual != null && vanilla != null && actual.itemGridShape.minX == vanilla.itemGridShape.minX
                    && actual.itemGridShape.minY == vanilla.itemGridShape.minY && actual.numTransfer == vanilla.numTransfer,
                    "Blank padding may extend past the right or bottom edge, as in vanilla.");
            }
            else
            {
                Check(actual == null && vanilla == null, "Occupied cells must not extend outside the inventory.");
            }
        }
    }

    private static void TestShowFailure()
    {
        Set("LayoutSuppressor", "Clock", (Func<int>)(() => 100));
        Config("SkipLayoutMark", true);
        ConfigInt("StickyLayoutFrames", 0);
        Set("LayoutSuppressor", "_depth", 2);
        Set("LayoutSuppressor", "_active", true);
        var failure = new InvalidOperationException("Show failed");
        Check(ReferenceEquals(Call("Hooks", "ShowFinalizer", failure, (1, 0L)), failure), "Keep the Show failure.");
        Check((int)ModType("LayoutSuppressor").GetProperty("Depth", Static)!.GetValue(null)! == 1,
            "An inner Show must preserve the outer suppression scope.");
        Call("Hooks", "ShowFinalizer", failure, (0, 0L));
        Check(!(bool)ModType("LayoutSuppressor").GetField("_active", Static)!.GetValue(null)!,
            "A failed outer Show must release layout suppression.");
    }

    private static void TestModuleFailure()
    {
        Config("ModuleRecomputeDedup", true);
        var brokenModule = Empty<GameItemElement>();
        // Broken module fails during activation; empty bay fails later when writing
        // effects to the deliberately uninitialized machine. Both must propagate.
        foreach (var items in new[] { new GameItem[] { brokenModule }, Array.Empty<GameItem>() })
        {
            var inventory = Inventory<GameGridInventory>(new GridShapeBuilder(1, 1), items);
            try
            {
                Call("RefVisual", "ModuleActionedPrefix", Empty<GameItemElement>(), inventory, null);
                throw new Exception("Module failure must propagate instead of retrying vanilla or being swallowed.");
            }
            catch (TargetInvocationException ex) when (ex.InnerException is NullReferenceException) { }
            Check(!(bool)ModType("RefVisual").GetField("_suppress", Static)!.GetValue(null)!,
                "Module suppression must be released on failure.");
        }
    }

    private static void TestQueriesDisabled()
    {
        Config("GridOccupancyShortcut", false);
        var harmony = new HarmonyLib.Harmony("BetterPerformance.Tests.DisabledQueries");
        Call("RefQueries", "Install", harmony);
        Check(!harmony.GetPatchedMethods().Any(), "Disabled queries must not install any detours.");
    }

    // Substitute only the Unity visual refresh; retain the game's tag writes and
    // shape/state validation so all three intermediate validations are observable.
    private sealed class StatItem : GameItemElement
    {
        private StatItem() : base("test", "", "") { }
        internal int Validations;
        public override void Validate() => Validations++;
    }

    private static void TestVanillaTempStatReset()
    {
        var module = Empty<StatItem>();
        module.shape = new GridShapeBuilder(1, 1).SetDataFill(1);
        module.modifiedShape = module.shape;
        module.state = new TagSystem();
        var stats = new[] { "PERFORMANCE", "EFFICIENCY", "QUALITY" };
        for (var i = 0; i < stats.Length; i++)
        {
            module.state.GetTag($"BONUS_PERCENTAGE_{stats[i]}_INT").SetInt(11 + i);
            module.state.GetTag($"TEMP_PERCENTAGE_{stats[i]}_INT").SetInt(99);
        }
        module.modifiedState = module.state.Clone();
        ModuleEffectHelper.ResetAllTempStat(module);
        Check(module.Validations == 3, "Vanilla reset must validate all three tag writes.");
        for (var i = 0; i < stats.Length; i++)
            Check(module.GetTagReadonly($"TEMP_PERCENTAGE_{stats[i]}_INT").GetInt() == 11 + i,
                "Temporary stats must retain the permanent bonus after resetting.");
    }

    private static void TestDiagnostics()
    {
        var messages = new List<string>();
        var clock = ModType("Diagnostics").GetField("Clock", Static)!;
        var writer = ModType("Diagnostics").GetField("Write", Static)!;
        var originalClock = clock.GetValue(null);
        var originalWriter = writer.GetValue(null);
        try
        {
            Call("Diagnostics", "Reset");
            Config("DiagnosticsEnabled", false);
            Set("Diagnostics", "Clock", (Func<long>)(() => throw new Exception("Disabled diagnostics must not read the clock.")));
            Set("Diagnostics", "Write", (Action<string>)messages.Add);
            Check((long)Call("Diagnostics", "Begin")! == 0, "Disabled diagnostics must return an inactive measurement.");
            Call("Diagnostics", "Count", "disabled");
            Call("Diagnostics", "Tick");
            Call("Diagnostics", "ReportTagPatchOwners");
            Call("Diagnostics", "Flush");
            Check(messages.Count == 0, "Disabled diagnostics must not write logs.");

            var now = 100L * System.Diagnostics.Stopwatch.Frequency;
            Set("Diagnostics", "Clock", (Func<long>)(() => now));
            Config("DiagnosticsEnabled", true);
            Call("Diagnostics", "Tick");
            Check(messages.Count == 1 && messages[0].Contains("已开启"), "Enabling must announce the diagnostic session once.");
            var patchedBefore = HarmonyLib.Harmony.GetAllPatchedMethods().ToArray();
            Call("Diagnostics", "ReportTagPatchOwners");
            Check(messages.Count == 3 && messages.Any(line => line.Contains("GameItem.ModifyTag: none"))
                && messages.Any(line => line.Contains("ModuleEffectHelper.ResetAllTempStat: none")),
                "Enabled diagnostics must report both target owners after installation.");
            Call("Diagnostics", "ReportTagPatchOwners");
            Check(messages.Count == 3 && patchedBefore.SequenceEqual(HarmonyLib.Harmony.GetAllPatchedMethods()),
                "Owner reporting must run once and must not install detours.");
            var started = (long)Call("Diagnostics", "Begin")!;
            now += System.Diagnostics.Stopwatch.Frequency / 100;
            var failure = new InvalidOperationException("diagnostic failure");
            Check(ReferenceEquals(Call("Hooks", "ShowFinalizer", failure, (0, started)), failure),
                "Diagnostic finalizers must preserve the original exception.");
            started = (long)Call("Diagnostics", "Begin")!;
            now += System.Diagnostics.Stopwatch.Frequency / 50;
            Call("Hooks", "ShowFinalizer", null, (0, started));
            Call("Diagnostics", "Count", "fallback");
            Call("Diagnostics", "Count", "fallback");
            Call("Diagnostics", "Tick");
            Check(messages.Count == 3, "Diagnostics must not log each invocation.");
            now += 10L * System.Diagnostics.Stopwatch.Frequency;
            Call("Diagnostics", "Tick");
            Check(messages.Any(line => line.Contains("WindowShow") && line.Contains("次数=2") && line.Contains("异常=1")
                && line.Contains($"均值={15.0:F3}ms") && line.Contains($"最大={20.0:F3}ms")),
                "Summary must contain the call and exception counts.");
            Check(messages.Any(line => line.Contains("diagnostic failure")) && messages.Any(line => line.Contains("fallback: 2")),
                "Summary must retain the first exception and fallback counts.");
            var count = messages.Count;
            Call("Diagnostics", "Flush");
            Check(messages.Count == count, "Flushed samples must not be reported twice.");
            Config("DiagnosticsEnabled", false);
            Call("Diagnostics", "Tick");
            Check(messages.Last().Contains("已关闭") && (long)Call("Diagnostics", "Begin")! == 0,
                "Disabling must take effect without restarting.");
            Config("DiagnosticsEnabled", true);
            Call("Diagnostics", "Tick");
            count = messages.Count;
            Call("Diagnostics", "ReportTagPatchOwners");
            Check(messages.Count == count + 2, "Re-enabling diagnostics must refresh the owner snapshot.");
        }
        finally
        {
            Config("DiagnosticsEnabled", false);
            Call("Diagnostics", "Reset");
            clock.SetValue(null, originalClock);
            writer.SetValue(null, originalWriter);
        }
    }

}
