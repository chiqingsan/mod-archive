using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace QuickSell;

public sealed partial class QuickSellMod
{
    /// <summary>本 mod 保护按钮的 GameObject 名，用于把“自己的按钮”和原生按钮区分开。</summary>
    private const string ProtectionButtonName = "quickSellProtectButton";

    private PixelWindow? protectionWindow, protectionMenuSkippedFor;
    private GridPixelElement? originalMenu, protectionMenu, menuContainer;
    private int menuContainerX, menuContainerY;
    private RichTextElement? protectionButton;
    private RichTextElement[] nativeMenuButtons = System.Array.Empty<RichTextElement>();

    /// <summary>是否是本 mod 自己的保护按钮。原生按钮的 GameObject 名都以 nodeButton 开头。</summary>
    private static bool IsOwnButton(RichTextElement? button)
    {
        var handler = button?.handler;
        if (handler == null) return false; // Unity destroyed objects still have a managed reference.
        var owner = handler.gameObject;
        if (owner == null) return false;
        return owner.name == ProtectionButtonName || !owner.name.StartsWith("nodeButton", System.StringComparison.Ordinal);
    }

    private static bool HasOwnButton(GridPixelElement grid)
    {
        for (int y = 0; y < grid.gridHeight; y++)
            if (IsOwnButton(grid.GetElement(0, y) as RichTextElement)) return true;
        return false;
    }

    internal void PrepareProtectionMenu(PixelWindow window, GameItem item)
    {
        try
        {
            PrepareProtectionMenuCore(window, item);
        }
        catch (System.Exception error)
        {
            // 任何异常都不能外抛：EqualizeButtonWidths 的 Postfix 抛异常会让原版菜单根本打不开。
            try { RestoreProtectionMenu(); } catch (System.Exception) { }
            SkipProtectionMenu(window, error.GetType().Name);
        }
    }

    private void PrepareProtectionMenuCore(PixelWindow window, GameItem item)
    {
        if (!menuProtection.Value)
        {
            // 关闭时不碰原生菜单：已接管过的窗口还原，未接管过的保持原样。
            if (protectionWindow != null) RestoreProtectionMenu();
            return;
        }
        // 之前接管过的窗口如果被游戏重建，缓存里的控件已经失效：清掉状态重新接管。
        if (protectionWindow == window && (protectionMenu?.handler == null || protectionButton?.handler == null)) ClearMenuState();
        // 旧版本（1.3.3/1.3.4）曾把原生「固定」按钮误当成自己的按钮：缓存与原生不一致，直接丢弃缓存，不销毁任何原生控件。
        if (protectionButton != null && !IsOwnButton(protectionButton)) ClearMenuState();
        if (protectionWindow != window)
        {
            if (TryAdoptStaleMenu(window))
            {
                Debug.Log("[QuickSell] 检测到上次遗留的右键保护菜单，已重新接管。");
            }
            else
            {
                try
                {
                    InstallProtectionMenu(window);
                }
                catch (System.Exception error)
                {
                    try { RestoreProtectionMenu(); } catch (System.Exception) { }
                    SkipProtectionMenu(window, error.GetType().Name);
                }
            }
            if (protectionWindow != window) return;
        }
        UpdateProtectionMenu(item, null);
        protectionButton!.SetFixedSize(-1, -1);
        int width = System.Math.Max(protectionButton.widthPixels, nativeMenuButtons.Max(button => button.widthPixels));
        foreach (var button in nativeMenuButtons) button.SetFixedSize(width, -1);
        protectionButton.SetFixedSize(width, -1);
        protectionMenu!.Validate();
        LogMenuDiagnostics(window);
    }

    private PixelWindow? menuDiagnosticWindow;

    /// <summary>诊断用：把当前菜单网格的实际结构打进日志，便于定位「某一行不见了」。</summary>
    private void LogMenuDiagnostics(PixelWindow window)
    {
        if (menuDiagnosticWindow == window || protectionMenu == null) return;
        menuDiagnosticWindow = window;
        var parts = new System.Collections.Generic.List<string>();
        for (int y = 0; y < protectionMenu.gridHeight; y++)
        {
            for (int x = 0; x < protectionMenu.gridWidth; x++)
            {
                var cell = protectionMenu.GetElement(x, y);
                if (cell == null)
                {
                    parts.Add($"{x},{y}=null");
                    continue;
                }
                int nativeIndex = System.Array.IndexOf(nativeMenuButtons, cell);
                string tag = cell == protectionButton ? "own" : nativeIndex >= 0 ? "native" + nativeIndex : cell.GetType().Name;
                bool alive = cell.handler != null;
                var owner = alive ? cell.handler?.gameObject : null;
                string name = owner != null ? owner.name : "?";
                string text = "?";
                try
                {
                    var label = (cell as RichTextElement)?.GetText()?.text;
                    if (label != null) text = label.text + (label.enabled ? "" : "(off)");
                }
                catch (System.Exception) { }
                parts.Add($"{x},{y}={tag}:{(alive ? $"{cell.widthPixels}x{cell.heightPixels}" : "dead")}:{name}:'{text}'");
            }
        }
        Debug.Log($"[QuickSell] 菜单诊断 grid={protectionMenu.gridWidth}×{protectionMenu.gridHeight} " +
                  $"window={window.widthPixels}×{window.heightPixels} nativeCount={nativeMenuButtons.Length} " +
                  $"cells=[{string.Join(" ", parts)}]");
    }

    /// <summary>识别「原生菜单 + 本 Mod 保护按钮」这种上次遗留、没来得及还原的窗口，直接继续用。</summary>
    private bool TryAdoptStaleMenu(PixelWindow window)
    {
        if (!(window.childElement is GridPixelElement grid)) return false;
        if (!MenuStructure.TryFindOwnCell(grid.gridWidth, grid.gridHeight,
                (x, y) => CellKind(grid.GetElement(x, y)),
                (x, y) => IsOwnButton(grid.GetElement(x, y) as RichTextElement), out int ownRow)) return false;
        var buttons = Enumerable.Range(0, ownRow).Select(i => grid.GetElement(0, i) as RichTextElement).ToArray();
        if (buttons.Length == 0 || buttons.Any(button => button == null)) return false;
        if (!(grid.GetElement(0, ownRow) is RichTextElement ownButton)) return false;
        try { RestoreProtectionMenu(); } catch (System.Exception) { }
        protectionWindow = window;
        protectionMenu = grid;
        protectionButton = ownButton;
        nativeMenuButtons = buttons!;
        originalMenu = null;
        menuContainer = null;
        return true;
    }

    private void InstallProtectionMenu(PixelWindow window)
    {
        RestoreProtectionMenu();
        menuContainer = null;
        menuContainerX = 0;
        menuContainerY = 0;
        GridPixelElement? nativeMenu = null;
        // 原生菜单 = 单列文本按钮、且没有任何一格是本 mod 的按钮。不写死按钮数量：游戏更新后按钮数会变。
        static bool IsNativeMenu(GridPixelElement grid)
            => MenuStructure.IsTextColumn(grid.gridWidth, grid.gridHeight, (x, y) => CellKind(grid.GetElement(x, y)))
               && !HasOwnButton(grid);
        if (window.childElement is GridPixelElement root)
        {
            if (IsNativeMenu(root))
            {
                nativeMenu = root;
            }
            else if (MenuStructure.TryLocateWrappedRow(root.gridWidth, root.gridHeight,
                         (x, y) => CellKind(root.GetElement(x, y)),
                         (x, y) => root.GetElement(x, y) is GridPixelElement inner && IsNativeMenu(inner),
                         out menuContainerX, out menuContainerY))
            {
                nativeMenu = (GridPixelElement)root.GetElement(menuContainerX, menuContainerY);
                menuContainer = root;
            }
        }
        if (nativeMenu == null)
        {
            SkipProtectionMenu(window, "未识别的菜单结构 " + DescribeStructure(window));
            return;
        }

        originalMenu = nativeMenu;
        protectionWindow = window;
        nativeMenuButtons = Enumerable.Range(0, nativeMenu.gridHeight).Select(i => (RichTextElement)nativeMenu.GetElement(0, i)).ToArray();
        originalMenu.DetachAll();
        protectionMenu = new GridPixelElement(nativeMenu.gridWidth, nativeMenu.gridHeight + 1);
        foreach (var button in nativeMenuButtons) protectionMenu.Attach(button);
        protectionButton = new RichTextElement();
        protectionButton.handler.gameObject.name = ProtectionButtonName;
        protectionMenu.Attach(protectionButton);
        if (menuContainer == null)
        {
            window.Attach(protectionMenu);
        }
        else
        {
            if (!menuContainer.Detach(nativeMenu) || !menuContainer.AttachPos(protectionMenu, menuContainerX, menuContainerY))
                throw new System.InvalidOperationException("菜单容器替换失败");
            menuContainer.Validate();
            window.Validate();
        }
        originalMenu.handler.gameObject.SetActive(false);
        foreach (var child in protectionMenu.handler.GetComponentsInChildren<Transform>(true))
            child.gameObject.tag = "ContextMenuNode";
    }

    private static MenuCellKind CellKind(PixelElement? element)
        => element == null ? MenuCellKind.Empty
            : element is RichTextElement ? MenuCellKind.Text
            : element is GridPixelElement ? MenuCellKind.Grid
            : MenuCellKind.Other;

    /// <summary>降级日志用：描述当前窗口的实际结构，便于排查其它 Mod 的改写形态。</summary>
    private static string DescribeStructure(PixelWindow window)
    {
        var child = window.childElement;
        return child == null ? "（空菜单）"
            : child is GridPixelElement grid ? $"（{grid.gridWidth}×{grid.gridHeight} 网格）"
            : $"（{child.GetType().Name}）";
    }

    private void SkipProtectionMenu(PixelWindow window, string reason)
    {
        protectionWindow = null;
        if (protectionMenuSkippedFor != window)
            Debug.LogWarning($"[QuickSell] 物品右键菜单结构无法识别（{reason}），已跳过右键保护按钮；仍可在面板中保护物品。");
        protectionMenuSkippedFor = window;
    }

    private void ClearMenuState()
    {
        protectionWindow = null;
        originalMenu = null;
        protectionMenu = null;
        protectionButton = null;
        menuContainer = null;
        nativeMenuButtons = System.Array.Empty<RichTextElement>();
    }

    internal void UpdateProtectionMenu(GameItem item, RichTextElement? selected)
    {
        if (protectionButton == null || item == null) return;
        bool owned = GeneralHelper.IsItemOwned(item);
        var color = !owned ? RenderHandler.ColorPalette.DarkGray
            : selected == protectionButton ? RenderHandler.ColorPalette.VeryLightGray : RenderHandler.ColorPalette.LightGray;
        bool nameProtected = IsNameProtected(item);
        bool instanceProtected = item.uniqueId > 0 && protectedIds.Contains(item.uniqueId);
        bool released = item.uniqueId > 0 && unprotectedIds.Contains(item.uniqueId);
        protectionButton.SetText(!released && (instanceProtected || nameProtected) ? "解保" : "保护", 10000, color);
    }

    internal bool TriggerProtectionMenu(ItemContextHandler handler, GameItem item, RichTextElement button)
    {
        if (button != protectionButton) return true;
        if (item != null && GeneralHelper.IsItemOwned(item))
        {
            handler.Stop();
            int id = item.uniqueId;
            // 本身受保护：解保；仅受同类保护：单件解保；已单件解保：恢复保护。
            if (id > 0 && unprotectedIds.Contains(id)) RestoreProtected(item);
            else if (id > 0 && protectedIds.Contains(id)) Unprotect(id);
            else if (IsNameProtected(item)) ReleaseProtected(item);
            else Protect(item);
        }
        return false;
    }

    private void RestoreProtectionMenu()
    {
        var window = protectionWindow;
        try
        {
            if (window != null && window.handler != null)
            {
                // 先把自己的菜单从窗口/容器上摘下来，避免窗口 childElement 指向已销毁的 1×8 菜单。
                if (protectionMenu != null && protectionMenu.handler != null)
                {
                    if (menuContainer != null && menuContainer.handler != null) menuContainer.Detach(protectionMenu);
                    else window.Detach(protectionMenu);
                    protectionMenu.DetachAll();
                }
                GridPixelElement? native = null;
                if (originalMenu != null && originalMenu.handler != null)
                {
                    native = originalMenu;
                }
                else if (nativeMenuButtons.Length > 0 && nativeMenuButtons.All(button => button != null && button.handler != null))
                {
                    // 原网格已失效时用保存的原生按钮重建，保证窗口仍能显示原版菜单（按钮数量随游戏版本变化）。
                    native = new GridPixelElement(1, nativeMenuButtons.Length);
                    foreach (var button in nativeMenuButtons) native.Attach(button);
                    native.Validate();
                }
                if (native != null)
                {
                    if (menuContainer != null && menuContainer.handler != null)
                    {
                        menuContainer.AttachPos(native, menuContainerX, menuContainerY);
                        menuContainer.Validate();
                    }
                    else
                    {
                        window.Attach(native);
                    }
                    native.handler.gameObject.SetActive(true);
                    native.Validate();
                    window.Validate();
                }
            }
        }
        catch (System.Exception error)
        {
            Debug.LogWarning("[QuickSell] 还原物品右键菜单失败：" + error.Message);
        }
        finally
        {
            try
            {
                if (protectionMenu?.handler != null) UnityEngine.Object.Destroy(protectionMenu.handler.gameObject);
                // 只销毁本 mod 的按钮：旧版本可能把原生「固定」缓存在这里，绝不能连带销毁原生控件。
                if (protectionButton != null && IsOwnButton(protectionButton) && protectionButton.handler != null)
                    UnityEngine.Object.Destroy(protectionButton.handler.gameObject);
            }
            finally
            {
                ClearMenuState();
                protectionMenuSkippedFor = null;
            }
        }
    }
}

[HarmonyPatch(typeof(ItemContextHandler), "EqualizeButtonWidths")]
internal static class ProtectionMenuLayoutPatch
{
    private static void Postfix(PixelWindow ___contextWindow, GameItem ___currentItem)
        => QuickSellMod.Current?.PrepareProtectionMenu(___contextWindow, ___currentItem);
}

[HarmonyPatch(typeof(ItemContextHandler), "UpdateSelectButtonColor")]
internal static class ProtectionMenuHoverPatch
{
    private static void Postfix(GameItem ___currentItem, RichTextElement selectedButton)
        => QuickSellMod.Current?.UpdateProtectionMenu(___currentItem, selectedButton);
}

[HarmonyPatch(typeof(ItemContextHandler), "TriggerButton")]
internal static class ProtectionMenuClickPatch
{
    private static bool Prefix(ItemContextHandler __instance, GameItem ___currentItem, RichTextElement button)
        => QuickSellMod.Current == null || QuickSellMod.Current.TriggerProtectionMenu(__instance, ___currentItem, button);
}
