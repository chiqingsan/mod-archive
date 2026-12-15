namespace QuickSell;

internal enum MenuCellKind
{
    Empty,
    Text,
    Grid,
    Other,
}

/// <summary>
/// 物品右键菜单的布局识别（纯逻辑，可 console 测试）。
/// 不写死按钮数量：0.46D 的原生菜单从 7 个按钮（1×7）变成 8 个按钮（1×8，新增「配置」），
/// 所以这里只判定“单列文本按钮”这一形态，具体哪一格是本 mod 的按钮由调用方用 GameObject 名字标记。
/// </summary>
internal static class MenuStructure
{
    /// <summary>单列且全部是文本按钮：原生菜单（7 个或 8 个按钮）与本 mod 接管后的菜单（原生 + 保护）都是这种形态。</summary>
    internal static bool IsTextColumn(int width, int height, System.Func<int, int, MenuCellKind> cell)
    {
        if (width != 1 || height < 1) return false;
        for (int y = 0; y < height; y++)
            if (cell(0, y) != MenuCellKind.Text) return false;
        return true;
    }

    /// <summary>在单列文本菜单里找本 mod 自己的按钮（靠 GameObject 名字标记），用于接管上次遗留的菜单。</summary>
    internal static bool TryFindOwnCell(int width, int height, System.Func<int, int, MenuCellKind> cell,
        System.Func<int, int, bool> isOwnCell, out int y)
    {
        y = -1;
        if (!IsTextColumn(width, height, cell)) return false;
        for (int row = 0; row < height; row++)
        {
            if (!isOwnCell(0, row)) continue;
            if (y >= 0) return false; // 多于一个自己的按钮：结构异常，不接管
            y = row;
        }
        return y > 0; // 自己的按钮必须在原生按钮之后
    }

    /// <summary>在容器网格中找“内层是原生菜单”的格子（其它 mod 的包裹形态）。</summary>
    internal static bool TryLocateWrappedRow(int width, int height, System.Func<int, int, MenuCellKind> cell,
        System.Func<int, int, bool> innerIsNative, out int x, out int y)
    {
        for (int row = 0; row < height; row++)
        {
            for (int col = 0; col < width; col++)
            {
                if (cell(col, row) != MenuCellKind.Grid || !innerIsNative(col, row)) continue;
                x = col;
                y = row;
                return true;
            }
        }
        x = 0;
        y = 0;
        return false;
    }
}
