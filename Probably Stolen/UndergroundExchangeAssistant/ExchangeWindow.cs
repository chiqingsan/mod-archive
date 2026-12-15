using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace UndergroundExchangeAssistant;

// The mod's own paper window. It follows the game's paper-window contract
// (CustomUIManager window + CustomUIWindowFrame + TabletSkin frames), so it reads
// as a proper in-game popup, but the layout, rows and exchange buttons are ours.
// The shipped exchange rows are used as icon and label artwork only.
internal sealed class ExchangeWindow
{
    private sealed class Row
    {
        internal string Id = "";
        internal Button Button = null!;
        internal TextMeshProUGUI ActionLabel = null!;
        internal TextMeshProUGUI Status = null!;
        internal string TipText = "";
    }

    private const float Width = 760f;
    private const float RowLeft = 24f;
    private const float RowWidth = Width - 2 * RowLeft;
    private const float RowTop = 96f;
    private const float RowHeight = 64f;
    private const float InputX = 102f, OutputX = 338f, StatusX = 518f, ActionX = 648f;
    private const float ButtonWidth = 108f;
    private static readonly Color InkSoft = new(.36f, .32f, .30f, 1f);
    private static readonly Color Teal = new(.24f, .33f, .29f, 1f);
    private static readonly Color Cream = new(1f, .94f, .80f, 1f);
    internal static readonly Color PaperColor = new(190f / 255, 159f / 255, 158f / 255, 1f);
    internal static readonly Color InkColor = new(69f / 255, 57f / 255, 69f / 255, 1f);

    private CustomUIWindow? window;
    private readonly List<Row> rows = new();
    private Action<string>? onExchange;
    private Action? onClose;
    private float sheetHeight;

    internal bool IsOpen => window != null && window.IsAlive;

    internal IReadOnlyList<string> RowIds
    {
        get
        {
            var ids = new List<string>(rows.Count);
            foreach (var row in rows) ids.Add(row.Id);
            return ids;
        }
    }

    internal void Open(TabletSkin skin, IReadOnlyList<(string Id, Transform Source)> offers,
        Action<string> exchange, Action close)
    {
        if (IsOpen || offers.Count == 0) return;
        onExchange = exchange;
        onClose = close;
        sheetHeight = RowTop + offers.Count * RowHeight + 46f;

        var template = new GameObject("UndergroundExchangeSheetTemplate",
            typeof(RectTransform), typeof(CustomUIWindowFrame));
        template.SetActive(false);
        window = CustomUIManager.Instance.CreateWindow("underground_exchange_sheet", null, "paper", template)
            .SetSize(Width, sheetHeight).Center().SetDraggable(true).SetCloseOnEscape()
            .OnClose(() => { window = null; var callback = onClose; onClose = null; callback?.Invoke(); })
            .GetWindow();
        UnityEngine.Object.Destroy(template);

        var root = window.Rect;
        root.anchorMin = root.anchorMax = root.pivot = new Vector2(.5f, .5f);
        var canvas = root.GetComponentInParent<Canvas>();
        var area = canvas != null && canvas.rootCanvas != null
            ? canvas.rootCanvas.GetComponent<RectTransform>().rect
            : new Rect(0, 0, 1600, 900);
        float scale = Mathf.Min(1f, (area.width - 32f) / Width, (area.height - 32f) / sheetHeight);
        scale = Mathf.Max(scale, .35f);
        root.localScale = new Vector3(scale, scale, 1f);
        foreach (var storeUI in root.GetComponents<StoreUI>()) storeUI.zoomable = false;
        root.GetComponent<UIDragHandler>()?.SetHomeScale(scale);

        BuildSheet(root, skin, offers);
        window.Show();
        window.SetTitle("地下交易所材料单");
    }

    private void BuildSheet(RectTransform sheet, TabletSkin skin,
        IReadOnlyList<(string Id, Transform Source)> offers)
    {
        // Same construction as the game's paper windows: a bezel, a frame2 border
        // and a SCREEN paper face, then our own content on top.
        var bezel = TabletUI.NewFlat(sheet, "BezelFill", 0, 0, Width, sheetHeight,
            InkSoft, true);
        TabletUI.Stretch(bezel.rectTransform);
        var bezelBorder = TabletUI.NewStretched(sheet, "BezelBorder", skin.frame2, TabletStyle.INK);
        TabletUI.Stretch(bezelBorder.rectTransform);

        var paper = TabletUI.NewFlat(sheet, "PaperFill", 10, 10, Width - 20, sheetHeight - 20,
            new Color(.84f, .80f, .73f), true);
        TabletUI.Stretch(paper.rectTransform, 10);
        var paperBorder = TabletUI.NewStretched(sheet, "PaperBorder", skin.frame2, TabletStyle.INK);
        TabletUI.Stretch(paperBorder.rectTransform, 10);

        var title = TabletUI.NewText(skin, sheet, "Title", RowLeft + 4, 18, 236, 38,
            FontLoader.FontRole.Noto_Sans, 23, InkColor, TextAlignmentOptions.MidlineLeft);
        title.text = "地下交易所材料单";
        if (window != null && window.frame != null) window.frame.titleText = title;
        var subtitle = TabletUI.NewText(skin, sheet, "Subtitle", 264, 20, 418, 34,
            FontLoader.FontRole.Noto_Sans, 13, InkSoft, TextAlignmentOptions.MidlineRight);
        subtitle.text = "材料投入垃圾桶后，由夜间清洁服务统一结算";
        var closeFace = TabletUI.NewImage(sheet, "Close", Width - 64, 20, 40, 34,
            skin.tagRounded, Color.white, true);
        closeFace.type = Image.Type.Sliced;
        var close = closeFace.gameObject.AddComponent<Button>();
        close.targetGraphic = closeFace;
        TabletUI.NoKeyboardFocus(close);
        var closeColors = close.colors;
        closeColors.normalColor = new Color(.36f, .32f, .30f);
        closeColors.highlightedColor = new Color(.61f, .23f, .19f);
        closeColors.pressedColor = new Color(.40f, .15f, .13f);
        close.colors = closeColors;
        close.onClick.AddListener(() => onClose?.Invoke());
        TabletUI.NewText(skin, closeFace.transform, "Label", 0, 0, 40, 34,
            FontLoader.FontRole.Noto_Sans, 20, Cream, TextAlignmentOptions.Center).text = "×";

        TabletUI.NewFlat(sheet, "ColumnBand", RowLeft, 62, RowWidth, 30, new Color(.37f, .32f, .30f));
        void Heading(string text, float x)
        {
            var label = TabletUI.NewText(skin, sheet, "Heading", RowLeft + x - 55, 62, 110, 30,
                FontLoader.FontRole.Noto_Sans, 13, Cream, TextAlignmentOptions.Center);
            label.text = text;
        }
        Heading("所需材料", InputX);
        Heading("交易奖励", OutputX);
        Heading("桶内进度", StatusX);
        Heading("操作", ActionX);

        for (int i = 0; i < offers.Count; i++)
            BuildRow(sheet, skin, offers[i].Id, offers[i].Source, i);

        var hint = TabletUI.NewText(skin, sheet, "Hint", RowLeft, sheetHeight - 42, RowWidth, 26,
            FontLoader.FontRole.Noto_Sans, 12, InkSoft, TextAlignmentOptions.Center);
        hint.text = "优先使用耗尽的滤芯和损坏的模组。会检查容器内的材料，跳过机器内的物品。";
    }

    private void BuildRow(RectTransform sheet, TabletSkin skin, string id, Transform source, int index)
    {
        var rect = TabletUI.NewRect(sheet, "Row_" + id, RowLeft, RowTop + index * RowHeight, RowWidth, RowHeight);
        TabletUI.NewFlat(rect, "Stripe", 0, 0, RowWidth, RowHeight,
            index % 2 == 0 ? new Color(1, 1, 1, .13f) : Color.clear, true);
        var highlight = TabletUI.NewFlat(rect, "Highlight", 0, 0, RowWidth, RowHeight - 1, new Color(.72f, .76f, .67f, .43f));
        TabletUI.NewFlat(highlight.transform, "Mark", 0, 0, 4, RowHeight - 1, Teal);
        rect.gameObject.AddComponent<PaperHover>().Init(highlight.gameObject);
        TabletUI.NewFlat(rect, "Rule", 0, RowHeight - 1, RowWidth, 1, new Color(.32f, .21f, .28f, .25f));

        BuildCell(rect, source, "Input", InputX);
        BuildCell(rect, source, "Output", OutputX);
        var arrow = TabletUI.NewText(skin, rect, "Arrow", 204, 0, 32, RowHeight,
            FontLoader.FontRole.Noto_Sans, 20, InkSoft, TextAlignmentOptions.Center);
        arrow.text = "→";

        var row = new Row { Id = id };
        row.Status = TabletUI.NewText(skin, rect, "Status", StatusX - 70, 0, 140, RowHeight,
            FontLoader.FontRole.Noto_Sans, 13, InkColor, TextAlignmentOptions.Center);
        var face = TabletUI.NewImage(rect, "Action", ActionX - ButtonWidth / 2, 15, ButtonWidth, 34,
            skin.tagRounded, Color.white, true);
        face.type = Image.Type.Sliced;
        row.Button = face.gameObject.AddComponent<Button>();
        row.Button.targetGraphic = face;
        TabletUI.NoKeyboardFocus(row.Button);
        var colors = row.Button.colors;
        colors.normalColor = Teal;
        colors.highlightedColor = new Color(.31f, .43f, .37f);
        colors.pressedColor = InkColor;
        colors.disabledColor = new Color(.32f, .21f, .28f, .09f);
        row.Button.colors = colors;
        row.Button.interactable = false;
        row.Button.onClick.AddListener(() => onExchange?.Invoke(id));
        row.ActionLabel = TabletUI.NewText(skin, face.transform, "Label", 0, 0, ButtonWidth, 34,
            FontLoader.FontRole.Noto_Sans, 13, InkColor, TextAlignmentOptions.Center);
        TabletUI.AddTooltip(face.gameObject, () => row.TipText);
        rows.Add(row);
    }

    // Keep the native localized notes and sprites, without the hidden counter column.
    private static void BuildCell(RectTransform row, Transform source, string side, float center)
    {
        var group = UnityEngine.Object.Instantiate((RectTransform)source.Find(side + "Group"), row, false);
        var note = UnityEngine.Object.Instantiate(source.Find(side + "Note").GetComponent<TextMeshProUGUI>(), row, false);
        bool hasNote = note.gameObject.activeSelf;
        float width = 0, height = 0;
        foreach (RectTransform item in group)
        {
            if (!item.gameObject.activeSelf) continue;
            width += item.rect.width;
            height = Mathf.Max(height, item.rect.height);
        }
        foreach (var graphic in group.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
        var layout = group.GetComponent<HorizontalLayoutGroup>();
        layout.childAlignment = TextAnchor.MiddleCenter;
        layout.spacing = 0;
        group.sizeDelta = new Vector2(width, height);
        group.anchorMin = group.anchorMax = new Vector2(0, .5f);
        group.pivot = new Vector2(.5f, .5f);
        group.anchoredPosition = new Vector2(center, hasNote ? -10 : 0);
        if (height > 0)
            group.localScale = Vector3.one * Mathf.Min(1, Mathf.Min((hasNote ? 34f : 52f) / height, 192f / width));

        var label = note.rectTransform;
        label.anchorMin = label.anchorMax = new Vector2(0, .5f);
        label.pivot = new Vector2(.5f, .5f);
        label.anchoredPosition = new Vector2(center, height > 0 ? 19 : 0);
        label.sizeDelta = new Vector2(198, 20);
        note.raycastTarget = false;
        note.alignment = TextAlignmentOptions.Center;
        note.enableWordWrapping = false;
        note.enableAutoSizing = true;
        note.fontSizeMin = 10;
        note.fontSizeMax = 13;
        note.color = InkColor;
    }

    internal void SetRowState(string id, bool enabled, string label, string status, string tip)
    {
        foreach (var row in rows)
        {
            if (row.Id != id) continue;
            row.Button.interactable = enabled;
            row.ActionLabel.text = label;
            row.ActionLabel.color = enabled ? Cream : InkSoft;
            row.TipText = tip;
            row.Status.text = status;
            row.Status.color = enabled ? Teal : InkColor;
            return;
        }
    }

    internal void Close()
    {
        rows.Clear();
        onExchange = null;
        onClose = null;
        if (window == null) return;
        if (window.IsAlive) window.Close();
        window = null;
    }
}
