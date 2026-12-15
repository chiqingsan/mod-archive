using BepInEx.Configuration;
using UnityEngine;

namespace DaveQoLPack;

internal sealed class SettingsPanel : IDisposable
{
    internal enum Action { None, Close, Rebind, CancelRebind, UpgradeAll, EnableSupply, RestoreDefaults }
    private enum Page { Fishing, FishSchools, Gear, Health, Restaurant, Swim, Jungle, Controls }

    private const float Width = 1080;
    private const float Height = 684;
    private const float ContentX = 320;
    private const float ContentWidth = 724;
    private const float FirstRow = 190;
    private const float RowHeight = 56;
    private const float NavigationRowHeight = 52;
    private const float NavigationRowGap = 6;

    private static readonly Rect NavigationBounds = new(17, 126, 259, 458);
    private static readonly (Page Page, string Label)[] Navigation =
    {
        (Page.Fishing, "TabFishing"),
        (Page.FishSchools, "TabFishSchools"),
        (Page.Gear, "TabGear"),
        (Page.Health, "TabHealth"),
        (Page.Restaurant, "TabRestaurant"),
        (Page.Swim, "TabSwim"),
        (Page.Jungle, "TabJungle"),
        (Page.Controls, "TabControls")
    };

    private static readonly Color Backdrop = new Color32(8, 17, 30, 187);
    internal static readonly Color Shadow = new Color32(5, 11, 20, 226);
    internal static readonly Color Casing = new Color32(9, 28, 41, 255);
    internal static readonly Color Edge = new Color32(66, 126, 157, 255);
    private static readonly Color Rail = new Color32(12, 47, 61, 255);
    private static readonly Color Surface = new Color32(17, 53, 68, 255);
    private static readonly Color Selected = new Color32(50, 120, 151, 255);
    private static readonly Color Hover = new Color32(29, 77, 96, 255);
    private static readonly Color Divider = new Color32(62, 112, 137, 255);
    private static readonly Color Highlight = new Color32(126, 184, 211, 255);
    internal static readonly Color Paper = new Color32(248, 248, 234, 255);
    private static readonly Color Secondary = new Color32(185, 212, 222, 255);
    internal static readonly Color Amber = new Color32(255, 195, 90, 255);
    private static readonly Color AmberHover = new Color32(255, 215, 139, 255);
    private static readonly Color Mint = new Color32(96, 211, 172, 255);
    private static readonly Color FilledTrack = new Color32(100, 190, 230, 255);

    private readonly GUIStyle title = TextStyle(FontStyle.Bold);
    private readonly GUIStyle heading = TextStyle(FontStyle.Bold);
    private readonly GUIStyle nav = TextStyle(FontStyle.Bold);
    private readonly GUIStyle body = TextStyle();
    private readonly GUIStyle small = TextStyle();
    private readonly GUIStyle footerText = TextStyle(wrap: true);
    private readonly GUIStyle centred = TextStyle(FontStyle.Bold, TextAnchor.MiddleCenter);
    private readonly GUIStyle value = TextStyle(FontStyle.Bold, TextAnchor.MiddleRight);
    private readonly Texture2D white = Texture2D.whiteTexture;
    private readonly SettingsPointer pointer = new();

    private SettingsText text;
    private Font chineseFallback;
    private Page page;
    private int firstNavigationRow;
    private bool paint;
    private float scale, originX, originY, typeScale;
    private float dragOffset;
    private Vector2 cursor;

    internal void SetText(SettingsText localized)
    {
        if (ReferenceEquals(text, localized))
            return;
        text = localized;
        var font = ResolveFont(localized, ref chineseFallback);
        title.font = heading.font = nav.font = body.font = small.font = footerText.font = centred.font = value.font = font;
    }

    internal static Font ResolveFont(SettingsText localized, ref Font chineseFallback)
    {
        if (!localized.UsesChinese)
            return null;
        var font = FontManager.hasInstance ? FontManager.Instance.GetFont(SystemLanguage.ChineseSimplified) : null;
        if (font && font.HasCharacter(localized["TabControls"][0]))
            return font;
        return chineseFallback ??= Font.CreateDynamicFontFromOSFont("Microsoft YaHei", 14);
    }

    internal void CancelPointer() => pointer.Cancel();

    internal Action Draw(Settings options, bool rebinding)
    {
        var input = Event.current;
        var eventType = input.type;
        paint = eventType == EventType.Repaint;
        var phase = input.button == 0 ? eventType switch
        {
            EventType.MouseDown => PointerPhase.Down,
            EventType.MouseDrag => PointerPhase.Drag,
            EventType.MouseUp => PointerPhase.Up,
            _ => PointerPhase.None
        } : PointerPhase.None;
        if (eventType == EventType.MouseLeaveWindow)
            pointer.Cancel();
        if (!paint && phase == PointerPhase.None && eventType != EventType.ScrollWheel)
            return Action.None;

        var matrix = GUI.matrix;
        var color = GUI.color;
        var content = GUI.contentColor;
        bool enabled = GUI.enabled;
        int depth = GUI.depth;
        GUI.matrix = Matrix4x4.identity;
        GUI.color = GUI.contentColor = Color.white;
        GUI.enabled = true;
        GUI.depth = -100;

        Action result = Action.None;
        try
        {
            float viewportWidth = Screen.width / GUIUtility.pixelsPerPoint;
            float viewportHeight = Screen.height / GUIUtility.pixelsPerPoint;
            scale = Math.Min(viewportWidth * 0.90f / Width, viewportHeight * 0.82f / Height) * 0.70f;
            if (scale <= 0)
                return Action.None;
            originX = Mathf.Round((viewportWidth - Width * scale) / 2);
            originY = Mathf.Round((viewportHeight - Height * scale) / 2);
            var mouse = input.mousePosition;
            cursor = new Vector2((mouse.x - originX) / scale, (mouse.y - originY) / scale);
            pointer.Begin(phase);

            if (paint)
            {
                GUI.color = Backdrop;
                GUI.DrawTexture(new Rect(0, 0, viewportWidth, viewportHeight), white);
                GUI.color = Color.white;
                SetTypeSizes();
                DrawFrame();
            }

            DrawNavigation(input);
            if (rebinding && page != Page.Controls)
                result = Action.CancelRebind;

            switch (page)
            {
                case Page.Fishing:
                    DrawFishing(options);
                    break;
                case Page.FishSchools:
                    Header("TabFishSchools");
                    Toggle(FirstRow, "FishSchoolVariety", options.FishSchoolVariety);
                    Slider(FirstRow + RowHeight, "VisitingSchoolChance", options.VisitingSchoolChance, 0, 50, "Percent");
                    Slider(FirstRow + RowHeight * 2, "ExtraSchoolChance", options.ExtraSchoolChance, 0, 100, "Percent");
                    Toggle(FirstRow + RowHeight * 3, "FishSchoolNotice", options.FishSchoolNotice);
                    Label(new Rect(ContentX, FirstRow + RowHeight * 4 + 12, ContentWidth, 52),
                        text["FishSchoolScope"], footerText, Secondary);
                    break;
                case Page.Gear:
                    DrawGear(options);
                    break;
                case Page.Health:
                    DrawHealth(options);
                    break;
                case Page.Swim:
                    DrawSwim(options);
                    break;
                case Page.Jungle:
                    DrawJungle(options);
                    break;
                case Page.Restaurant:
                    result = DrawRestaurant(options);
                    if (result == Action.None && rebinding)
                        result = Action.CancelRebind;
                    break;
                case Page.Controls:
                    if (DrawControls(options, rebinding))
                        result = Action.Rebind;
                    break;
            }
            string footer = page is Page.Fishing or Page.Gear or Page.Health or Page.Swim
                    ? text["CargoNextDive"]
                    : null;
            if (footer is not null)
                Label(new Rect(32, 598, 461, 65), footer, footerText, Amber);
            if (Button(new Rect(513, 605, 237, 54), "RestoreDefaults", accent: false))
                result = Action.RestoreDefaults;
            if (Button(new Rect(770, 605, 274, 54), "Close"))
                result = Action.Close;

            if (phase != PointerPhase.None || eventType == EventType.ScrollWheel)
                input.Use();
            return result;
        }
        finally
        {
            pointer.End();
            GUI.matrix = matrix;
            GUI.color = color;
            GUI.contentColor = content;
            GUI.enabled = enabled;
            GUI.depth = depth;
        }
    }

    private void SetTypeSizes()
    {
        if (scale == typeScale)
            return;
        typeScale = scale;
        title.fontSize = Mathf.RoundToInt(49 * scale);
        heading.fontSize = Mathf.RoundToInt(42 * scale);
        nav.fontSize = Mathf.RoundToInt(29 * scale);
        body.fontSize = Mathf.RoundToInt(25 * scale);
        small.fontSize = Mathf.RoundToInt(21 * scale);
        footerText.fontSize = small.fontSize;
        centred.fontSize = Mathf.RoundToInt(24 * scale);
        value.fontSize = Mathf.RoundToInt(27 * scale);
    }

    private void DrawFrame()
    {
        Round(new Rect(7, 9, Width, Height), 20, Shadow);
        Round(new Rect(0, 0, Width, Height), 20, Edge);
        Round(new Rect(4, 4, Width - 8, Height - 8), 16, Casing);
        Round(new Rect(11, 106, 275, 484), 7, Rail);
        Round(new Rect(290, 106, 779, 484), 7, Surface);
        Fill(new Rect(286, 102, 4, 488), Edge);
        Fill(new Rect(17, 101, 1046, 3), Highlight);
        Fill(new Rect(17, 590, 1046, 2), Highlight);
        PixelMask(46, 28);
        Fill(new Rect(172, 25, 2, 58), Highlight);
        Label(new Rect(206, 21, 818, 68), text["Title"], title, Paper);
    }

    private void PixelMask(float x, float y)
    {
        Round(new Rect(x + 8, y, 76, 50), 11, Amber);
        Round(new Rect(x + 14, y + 6, 64, 38), 9, Casing);
        Round(new Rect(x + 19, y + 11, 54, 28), 7, FilledTrack);
        Fill(new Rect(x + 21, y + 13, 22, 5), Highlight);
        Fill(new Rect(x + 0, y + 15, 6, 18), Amber);
        Fill(new Rect(x + 86, y + 15, 6, 18), Amber);
        Round(new Rect(x + 36, y + 30, 20, 20), 6, Casing);
    }

    private void DrawNavigation(Event input)
    {
        const float stride = NavigationRowHeight + NavigationRowGap;
        int visible = Math.Min(Navigation.Length, (int)((NavigationBounds.height + NavigationRowGap) / stride));
        int lastOffset = Navigation.Length - visible;
        float width = NavigationBounds.width;
        if (lastOffset > 0)
        {
            width -= 12f;
            if (input.type == EventType.ScrollWheel && NavigationBounds.Contains(cursor))
            {
                firstNavigationRow = Mathf.Clamp(firstNavigationRow + Math.Sign(input.delta.y), 0, lastOffset);
                pointer.Cancel();
            }

            var track = new Rect(NavigationBounds.xMax - 9f, NavigationBounds.y, 9f, NavigationBounds.height);
            float thumbHeight = track.height * visible / Navigation.Length;
            float travel = track.height - thumbHeight;
            if (pointer.Owns("NavigationScrollbar", track.Contains(cursor)))
            {
                if (pointer.Phase == PointerPhase.Down)
                {
                    float grab = cursor.y - track.y - travel * firstNavigationRow / lastOffset;
                    dragOffset = grab >= 0f && grab <= thumbHeight ? grab : thumbHeight / 2f;
                }
                float position = Mathf.Clamp01((cursor.y - track.y - dragOffset) / travel);
                firstNavigationRow = Mathf.RoundToInt(position * lastOffset);
            }
            Round(track, 4f, Casing);
            Round(new Rect(track.x, track.y + travel * firstNavigationRow / lastOffset, track.width, thumbHeight), 4f, Selected);
        }

        for (int row = 0; row < visible; row++)
        {
            var (target, key) = Navigation[firstNavigationRow + row];
            DrawNavigationRow(target, key, new Rect(NavigationBounds.x, NavigationBounds.y + row * stride,
                width, NavigationRowHeight));
        }
    }

    private void DrawNavigationRow(Page target, string key, Rect rect)
    {
        bool selected = page == target;
        if (selected || rect.Contains(cursor))
            Round(rect, 8, selected ? Selected : Hover);
        if (selected)
            Round(new Rect(rect.x + 4, rect.y + 10, 5, rect.height - 20), 2, Amber);
        Label(new Rect(rect.x + 23, rect.y, rect.width - 28, rect.height), text[key], nav, Paper);
        if (pointer.Button(key, rect.Contains(cursor)))
            page = target;
    }

    private void Header(string key)
    {
        Label(new Rect(ContentX, 119, ContentWidth, 62), text[key], heading, Paper);
        Fill(new Rect(ContentX, 185, ContentWidth, 2), Highlight);
    }

    private void DrawFishing(Settings options)
    {
        Header("TabFishing");
        Toggle(FirstRow, "Fishing", options.Fishing);
        Toggle(FirstRow + RowHeight, "CatchProgress", options.CatchNotice);
        Slider(FirstRow + RowHeight * 2, "PlusOneAt", options.PlusOneAt, 1, 99,
            allowedMax: options.MaxStarsAt.Value - 1);
        Slider(FirstRow + RowHeight * 3, "MaxStarsAt", options.MaxStarsAt, 2, 100,
            allowedMin: options.PlusOneAt.Value + 1);
        Toggle(FirstRow + RowHeight * 4, "InstantCrabTraps", options.InstantCrabTraps);
    }

    private void DrawGear(Settings options)
    {
        Header("TabGear");
        Toggle(FirstRow, "Cargo", options.Cargo);
        Slider(FirstRow + RowHeight, "CargoPerDive", options.CargoPerDive, 0.1f, 10f, "Kilograms");
        Slider(FirstRow + RowHeight * 2, "CargoLimit", options.CargoCap,
            ProgressStore.MinimumCargoPercent, ProgressStore.MaximumCargoPercent, "Percent");
        Toggle(FirstRow + RowHeight * 3, "AutoPickup", options.AutoPickup);
        Slider(FirstRow + RowHeight * 4, "PickupRadius", options.PickupRadius, 0.5f, 2f);
        Toggle(FirstRow + RowHeight * 5, "AmmoOverflow", options.AmmoOverflow);
        Toggle(FirstRow + RowHeight * 6, "HarvestBonus", options.HarvestBonus);
    }

    private void DrawSwim(Settings options)
    {
        Header("TabSwim");
        Toggle(FirstRow, "SwimEnabled", options.Swim);
        Slider(FirstRow + RowHeight, "SwimPerDive", options.SwimPerDive, 1, 5, "Percent");
        Slider(FirstRow + RowHeight * 2, "SwimCap", options.SwimCap, 0, 100, "Percent");
        Label(new Rect(ContentX, FirstRow + RowHeight * 3 + 4, ContentWidth, 31),
            string.Format(text.Culture, text["SwimCurrent"], Math.Min(DiveProgress.SwimBonus, options.SwimCap.Value)),
            small, Secondary);
    }

    private void DrawHealth(Settings options)
    {
        Header("TabHealth");
        Toggle(FirstRow, "HealthBars", options.HealthBars);
        Slider(FirstRow + RowHeight, "HealthRange", options.HealthRange, 1f, 30f);
        Slider(FirstRow + RowHeight * 2, "HealthLimit", options.HealthLimit, 1, 12);
        Slider(FirstRow + RowHeight * 3, "HealthDuration", options.HealthSeconds, 1f, 60f, "Seconds");
        Slider(FirstRow + RowHeight * 4, "HealthRefreshFps", options.HealthRefreshFps, 5, 60);
    }

    private void DrawJungle(Settings options)
    {
        Header("TabJungle");
        Slider(FirstRow, "JungleTimeExtension", options.JungleTimeExtension, 0, 100, "Percent");
        Toggle(FirstRow + RowHeight, "JungleFilterRecovery", options.JungleFilterRecovery);
        Label(new Rect(ContentX, FirstRow + RowHeight * 2, ContentWidth, 32), text["JungleFilterScope"], small, Secondary);
        Toggle(FirstRow + RowHeight * 3, "BeetleBattleHint", options.BeetleBattleHint);
    }

    private Action DrawRestaurant(Settings options)
    {
        Header("TabRestaurant");
        Toggle(FirstRow, "RecipeUpgrade", options.RecipeUpgrade);
        Toggle(FirstRow + RowHeight, "AutoSupply", options.AutoSupply);
        Toggle(FirstRow + RowHeight * 2, "NoMealTrash", options.NoMealTrash);
        Label(new Rect(ContentX, 424, ContentWidth, 28), text["RestaurantWorkflow"], small, Secondary);
        if (Button(new Rect(ContentX, 466, 264, 49), "UpgradeAllButton", options.RecipeUpgrade.Value))
            return Action.UpgradeAll;
        if (Button(new Rect(ContentX + 286, 466, 286, 49), "EnableAutoSupply", options.AutoSupply.Value))
            return Action.EnableSupply;
        return Action.None;
    }

    private bool DrawControls(Settings options, bool rebinding)
    {
        Header("TabControls");
        Label(new Rect(ContentX, FirstRow, 465, RowHeight), text["ShortcutToggle"], body, Paper);
        const float keyHeight = 44;
        var keyRect = new Rect(787, FirstRow + (RowHeight - keyHeight) / 2, 257, keyHeight);
        Round(keyRect, 6, Casing);
        Label(keyRect, options.MenuKey.Value, centred, Mint);
        RowLine(FirstRow + RowHeight);
        return Button(new Rect(ContentX, 283, 359, 50), rebinding ? "ShortcutCapture" : "ShortcutEdit");
    }

    private void Toggle(float y, string key, ConfigEntry<bool> entry)
    {
        var row = new Rect(ContentX, y, ContentWidth, RowHeight);
        if (row.Contains(cursor))
            Round(row, 6, Hover);
        Label(new Rect(ContentX, y, 502, RowHeight), text[key], body, Paper);
        bool on = entry.Value;
        float middle = y + RowHeight / 2;
        var checkbox = new Rect(1012, middle - 16, 32, 32);
        Round(checkbox, 6, on ? Mint : Highlight);
        if (!on)
            Round(new Rect(1014, middle - 14, 28, 28), 4, Casing);
        if (on)
        {
            Fill(new Rect(1019, middle, 5, 5), Casing);
            Fill(new Rect(1023, middle + 4, 6, 5), Casing);
            Fill(new Rect(1027, middle, 5, 5), Casing);
            Fill(new Rect(1031, middle - 4, 5, 5), Casing);
            Fill(new Rect(1035, middle - 8, 4, 5), Casing);
        }
        Label(new Rect(925, y, 73, RowHeight), text[on ? "On" : "Off"], value, on ? Paper : Secondary);
        RowLine(row.yMax);
        if (pointer.Button(key, row.Contains(cursor)))
            entry.Value = !on;
    }

    private void Slider(float y, string key, ConfigEntry<float> entry, float min, float max, string unit = null)
    {
        if (DrawSlider(y, key, entry.Value, min, max, "0.#", unit, out float proposed))
            entry.Value = Mathf.Round(proposed * 10f) / 10f;
    }

    private void Slider(float y, string key, ConfigEntry<int> entry, int min, int max,
        string unit = null, int? allowedMin = null, int? allowedMax = null)
    {
        if (DrawSlider(y, key, entry.Value, min, max, "0", unit, out float proposed))
            entry.Value = Mathf.Clamp(Mathf.RoundToInt(proposed), allowedMin ?? min, allowedMax ?? max);
    }

    private bool DrawSlider(float y, string key, float current, float min, float max, string format,
        string unit, out float proposed)
    {
        const float trackX = 677;
        const float trackWidth = 236;
        float middle = y + RowHeight / 2;
        var hit = new Rect(trackX - 12, y + 3, trackWidth + 24, RowHeight - 6);
        Label(new Rect(ContentX, y, 344, RowHeight), text[key], body, Paper);
        if (paint)
            Label(new Rect(932, y, 112, RowHeight), text.FormatNumber(current, format, unit), value, Paper);
        Round(new Rect(trackX, middle - 4, trackWidth, 8), 4, Selected);
        float fill = Mathf.Clamp01((current - min) / (max - min)) * trackWidth;
        Round(new Rect(trackX, middle - 4, fill, 8), 4, FilledTrack);
        Round(new Rect(trackX + fill - 11, middle - 11, 22, 22), 11, hit.Contains(cursor) ? AmberHover : Amber);
        RowLine(y + RowHeight);
        if (pointer.Owns(key, hit.Contains(cursor)))
        {
            if (pointer.Phase == PointerPhase.Down)
            {
                float offset = cursor.x - (trackX + fill);
                dragOffset = Mathf.Abs(offset) <= 11f ? offset : 0f;
            }
            proposed = min + (max - min) * Mathf.Clamp01((cursor.x - trackX - dragOffset) / trackWidth);
            return true;
        }
        proposed = current;
        return false;
    }

    private bool Button(Rect rect, string key, bool enabled = true, bool accent = true)
    {
        bool hovered = rect.Contains(cursor);
        Color fill = !enabled ? Casing : accent ? (hovered ? AmberHover : Amber) : (hovered ? Selected : Hover);
        Round(rect, 8, fill);
        Label(rect, text[key], centred, enabled && accent ? Casing : Secondary);
        return enabled && pointer.Button(key, hovered);
    }

    private void RowLine(float y) => Fill(new Rect(ContentX, y, ContentWidth, 1.5f), Divider);

    private void Round(Rect rect, float radius, Color color)
    {
        if (!paint || rect.width <= 0 || rect.height <= 0)
            return;
        float clampedRadius = Math.Min(radius, Math.Min(rect.width / 2, rect.height / 2));
        GUI.DrawTexture(ToScreen(rect), white, ScaleMode.StretchToFill, true, 0, color, 0, clampedRadius * scale);
    }

    private Rect ToScreen(Rect rect) => new(originX + rect.x * scale, originY + rect.y * scale, rect.width * scale, rect.height * scale);

    private void Fill(Rect rect, Color color)
    {
        if (!paint || rect.width <= 0 || rect.height <= 0)
            return;
        GUI.color = color;
        GUI.DrawTexture(ToScreen(rect), white);
        GUI.color = Color.white;
    }

    private void Label(Rect rect, string label, GUIStyle style, Color color)
    {
        if (!paint)
            return;
        GUI.contentColor = color;
        GUI.Label(ToScreen(rect), label, style);
        GUI.contentColor = Color.white;
    }

    private static GUIStyle TextStyle(FontStyle weight = FontStyle.Normal, TextAnchor alignment = TextAnchor.MiddleLeft,
        bool wrap = false)
    {
        var style = new GUIStyle { fontStyle = weight, alignment = alignment, clipping = TextClipping.Clip, wordWrap = wrap };
        style.normal.textColor = Color.white;
        return style;
    }

    public void Dispose()
    {
        if (chineseFallback)
            UnityEngine.Object.Destroy(chineseFallback);
    }
}














