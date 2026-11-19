using UnityEngine;

namespace DaveQoLPack;

internal static class NoticeBar
{
    private const float Duration = 3.5f;
    private const float TextOpticalLift = 1.5f;
    private static readonly GUIContent title = new();
    private static readonly GUIContent detail = new();
    private static GUIStyle titleStyle, detailStyle;
    private static GUIStyleState titleState, detailState;
    private static Texture2D white;
    private static Font chineseFallback;
    private static float startedAt, lastTextAlpha = -1f;
    private static bool visible, hasDetail, catchNotice, layoutDirty;
    private static int screenWidth, screenHeight;
    private static float pointScale, viewportWidth, viewportHeight, scale, padding, textWidth, titleHeight, detailHeight, textLift;

    internal static bool IsVisible => visible;

    internal static void Show(string message, string secondary = null, bool fromCatch = false)
    {
        if (string.IsNullOrEmpty(message))
            return;
        title.text = message;
        detail.text = secondary ?? string.Empty;
        hasDetail = !string.IsNullOrEmpty(secondary);
        visible = true;
        startedAt = Time.unscaledTime;
        catchNotice = fromCatch;
        layoutDirty = true;
    }

    internal static void ClearCatch()
    {
        if (catchNotice)
            visible = false;
    }

    internal static void Draw()
    {
        if (!visible)
            return;
        float elapsed = Time.unscaledTime - startedAt;
        if (elapsed >= Duration)
        {
            visible = false;
            return;
        }
        if (catchNotice && (Overlay.IsOpen || !Plugin.Instance.Options.CatchNotice.Value ||
            !Plugin.Instance.Options.Fishing.Value))
            return;

        int width = Screen.width;
        int height = Screen.height;
        float pixelsPerPoint = GUIUtility.pixelsPerPoint;
        if (layoutDirty || screenWidth != width || screenHeight != height || pointScale != pixelsPerPoint)
            Layout(width, height, pixelsPerPoint);

        float alpha = Mathf.Min(Mathf.Clamp01(elapsed / 0.14f), Mathf.Clamp01((Duration - elapsed) / 0.32f));
        float border = 2f * scale;
        float radius = 10f * scale;
        float barWidth = textWidth + padding * 2f;
        float barHeight = titleHeight + detailHeight + 15f * scale;
        var rect = new Rect(Mathf.Round((viewportWidth - barWidth) / 2f),
            Mathf.Round(viewportHeight * 0.065f - (1f - alpha) * 7f * scale), barWidth, barHeight);

        Round(new Rect(rect.x + 2f * scale, rect.y + 3f * scale, barWidth, barHeight), radius,
            WithAlpha(SettingsPanel.Shadow, alpha * 0.64f));
        Round(rect, radius, WithAlpha(SettingsPanel.Edge, alpha));
        Round(new Rect(rect.x + border, rect.y + border, barWidth - border * 2f, barHeight - border * 2f),
            radius - border, WithAlpha(SettingsPanel.Casing, alpha));

        if (lastTextAlpha != alpha)
        {
            titleState.textColor = WithAlpha(SettingsPanel.Paper, alpha);
            detailState.textColor = WithAlpha(SettingsPanel.Amber, alpha);
            lastTextAlpha = alpha;
        }
        float y = rect.center.y - (titleHeight + detailHeight) / 2f - textLift;
        GUI.Label(new Rect(rect.x + padding, y, textWidth, titleHeight), title, titleStyle);
        if (hasDetail)
            GUI.Label(new Rect(rect.x + padding, y + titleHeight + 4f * scale, textWidth,
                detailHeight - 4f * scale), detail, detailStyle);
    }

    private static void Layout(int width, int height, float pixelsPerPoint)
    {
        screenWidth = width;
        screenHeight = height;
        pointScale = pixelsPerPoint;
        viewportWidth = width / pointScale;
        viewportHeight = height / pointScale;
        scale = Mathf.Clamp(viewportHeight / 1080f, 0.70f, 1.30f);
        textLift = Mathf.Round(TextOpticalLift * scale * pointScale) / pointScale;
        padding = 24f * scale;
        EnsureStyles();
        float maxWidth = Mathf.Min(viewportWidth * 0.86f, 660f * scale);
        float preferredWidth = titleStyle.CalcSize(title).x;
        if (hasDetail)
            preferredWidth = Mathf.Max(preferredWidth, detailStyle.CalcSize(detail).x);
        textWidth = Mathf.Min(maxWidth - padding * 2f, Mathf.Ceil(preferredWidth + 8f * scale));
        titleHeight = MeasureLineBox(titleStyle, title, textWidth);
        detailHeight = hasDetail ? MeasureLineBox(detailStyle, detail, textWidth) + 4f * scale : 0f;
        layoutDirty = false;
    }

    private static void EnsureStyles()
    {
        if (titleStyle is null)
        {
            titleStyle = new GUIStyle
            {
                alignment = TextAnchor.MiddleCenter,
                wordWrap = true,
                clipping = TextClipping.Overflow,
                richText = false
            };
            detailStyle = new GUIStyle(titleStyle);
            titleState = titleStyle.normal;
            detailState = detailStyle.normal;
            white = Texture2D.whiteTexture;
        }
        titleStyle.fontSize = Mathf.Max(15, Mathf.RoundToInt(22f * scale));
        detailStyle.fontSize = Mathf.Max(13, Mathf.RoundToInt(16f * scale));
        titleStyle.font = detailStyle.font = SettingsPanel.ResolveFont(SettingsText.ForGame(), ref chineseFallback);
    }

    private static float MeasureLineBox(GUIStyle style, GUIContent content, float width) =>
        Mathf.Ceil(Mathf.Max(style.CalcHeight(content, width), style.fontSize * 1.55f));

    private static Color WithAlpha(Color color, float alpha)
    {
        color.a *= alpha;
        return color;
    }

    private static void Round(Rect rect, float radius, Color color) =>
        GUI.DrawTexture(rect, white, ScaleMode.StretchToFill, true, 0f, color, 0f, radius);
}

