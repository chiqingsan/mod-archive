using System;

namespace SmartInventoryArrange;

internal static class ContextAccess
{
    private static T Field<T>(ItemContextHandler owner, string name) => ModReflect.Get<T>(owner, name);

    internal static PixelWindow SortWindow(ItemContextHandler owner) => Field<PixelWindow>(owner, "sortWindow");
    internal static GameGridInventory? CurrentInventory(ItemContextHandler owner) => Field<GameGridInventory?>(owner, "currentInventory");
    internal static RichTextElement SortBigStart(ItemContextHandler owner) => Field<RichTextElement>(owner, "buttonSortBigStart");
    internal static RichTextElement SortSmallStart(ItemContextHandler owner) => Field<RichTextElement>(owner, "buttonSortSmallStart");
    internal static RichTextElement SortBigEnd(ItemContextHandler owner) => Field<RichTextElement>(owner, "buttonSortBigEnd");
    internal static RichTextElement SortSmallEnd(ItemContextHandler owner) => Field<RichTextElement>(owner, "buttonSortSmallEnd");
    internal static RichTextElement SortUndo(ItemContextHandler owner) => Field<RichTextElement>(owner, "buttonSortUndo");
    internal static RenderHandler.ColorPalette TextColor(ItemContextHandler owner) => Field<RenderHandler.ColorPalette>(owner, "textColor");
    internal static RenderHandler.ColorPalette TextSelectColor(ItemContextHandler owner) => Field<RenderHandler.ColorPalette>(owner, "textSelectColor");
    internal static int GridXSpacing(GridPixelElement grid) => ModReflect.Get<int>(grid, "_xSpacing");
    internal static int GridYSpacing(GridPixelElement grid) => ModReflect.Get<int>(grid, "_ySpacing");
    internal static int LeftPadding(RichTextElement element) => ModReflect.Get<int>(element, "leftPadding");
    internal static int RightPadding(RichTextElement element) => ModReflect.Get<int>(element, "rightPadding");
    internal static int TopPadding(RichTextElement element) => ModReflect.Get<int>(element, "topPadding");
    internal static int BottomPadding(RichTextElement element) => ModReflect.Get<int>(element, "bottomPadding");
}
