using HarmonyLib;
using Il2CppInterop.Runtime.Injection;
using JDLC;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace DaveQoLPack;

internal static class NativeButtons
{
    private const string MenuReturnPath = "DialogueButton_Cancel";
    private const string JungleMenuReturnPath = "ButtonArea/DialogueButton_Cancel";
    private const string RecipeReturnPath = "SushibarPopup/Bottom_buttons/DialogueButton_Cancel";
    // The popup close only exists while the native popup is open; these are the resident detail
    // buttons, used as anchors when the popup is closed so the action stays visible.
    private static readonly string[] RecipeFallbackPaths =
    {
        "RecipeIngredientsPanel/Bottom_Area/ButtonArea/DialogueButton_AddOne",
        "RecipeIngredientsPanel/Bottom_Area/ButtonArea/DialogueButton_Select"
    };
    private const int MountAttempts = 3;
    private static ButtonPair menuPair;
    private static ButtonPair recipePair;
    private static RecipeScrollerSheet activeSheet;
    private static JungleSushiBarRecipeScrollerSheet activeJungleSheet;
    private static SettingsText buttonText;
    private static Transform menuReturn, recipeReturn;
    private static int refreshesLeft;
    private static bool refreshing;

    internal static void Install(Harmony harmony)
    {
        ClassInjector.RegisterTypeInIl2Cpp<RestaurantButtonAnchor>();
        harmony.CreateClassProcessor(typeof(MenuShown)).Patch();
        harmony.CreateClassProcessor(typeof(MenuHidden)).Patch();
        harmony.CreateClassProcessor(typeof(PanelOpened)).Patch();
        harmony.CreateClassProcessor(typeof(PanelClosed)).Patch();
        harmony.CreateClassProcessor(typeof(JungleMenuShown)).Patch();
        harmony.CreateClassProcessor(typeof(JungleMenuHidden)).Patch();
        harmony.CreateClassProcessor(typeof(JunglePanelOpened)).Patch();
        harmony.CreateClassProcessor(typeof(JunglePanelClosed)).Patch();
    }

    internal static void Update()
    {
        if (refreshesLeft == 0 || refreshing)
            return;
        refreshing = true;
        refreshesLeft--;
        try
        {
            if (Refresh())
                refreshesLeft = 0;
        }
        finally
        {
            refreshing = false;
        }
    }

    internal static void SettingsChanged() => refreshesLeft = MountAttempts;

    internal static void AnchorChanged(Transform anchor)
    {
        if (!refreshing && (activeSheet || activeJungleSheet) && (anchor == menuReturn || anchor == recipeReturn))
            refreshesLeft = MountAttempts;
    }

    private static bool Refresh()
    {
        var options = Plugin.Instance.Options;
        if (!options.AutoSupply.Value)
            Remove(ref menuPair);
        if (!options.RecipeUpgrade.Value)
            Remove(ref recipePair);
        if (activeJungleSheet)
            return RefreshJungle(options);
        if ((!options.AutoSupply.Value && !options.RecipeUpgrade.Value) || !activeSheet)
            return true;
        if (!activeSheet.isActiveAndEnabled || SceneLoader.IsSceneLoading)
            return false;

        bool menuReady = !options.AutoSupply.Value;
        if (options.AutoSupply.Value && activeSheet.MenuController is { } menu && menu)
        {
            if (!menuReturn || !menuReturn.gameObject.activeInHierarchy)
                menuReturn = Watch(menu.transform, MenuReturnPath);
            if (menuReturn)
                menuReady = Ensure(ref menuPair, menu.transform, menuReturn, buttonText["AutoSupplyButton"], OnAutoSupply);
        }
        bool recipeReady = !options.RecipeUpgrade.Value;
        if (options.RecipeUpgrade.Value && activeSheet.recipeController is { } recipes && recipes)
        {
            if (!recipeReturn || !recipeReturn.gameObject.activeInHierarchy)
                recipeReturn = Watch(recipes.transform, RecipeReturnPath, RecipeFallbackPaths);
            if (recipeReturn)
                recipeReady = Ensure(ref recipePair, recipes.transform, recipeReturn, buttonText["UpgradeAllButton"], OnUpgradeAll);
        }
        return menuReady && recipeReady;
    }

    private static bool RefreshJungle(Settings options)
    {
        if (!activeJungleSheet.isActiveAndEnabled || SceneLoader.IsSceneLoading)
            return false;
        var menu = activeJungleSheet.MenuController.transform;
        var recipes = activeJungleSheet.recipeController.transform;
        bool menuReady = !options.AutoSupply.Value || MountJungle(ref menuPair, ref menuReturn,
            menu, JungleMenuReturnPath, buttonText["AutoSupplyButton"], OnAutoSupply);
        bool recipesReady = !options.RecipeUpgrade.Value || MountJungle(ref recipePair, ref recipeReturn,
            recipes, RecipeReturnPath, buttonText["UpgradeAllButton"], OnUpgradeAll);
        return menuReady && recipesReady;
    }

    private static bool MountJungle(ref ButtonPair pair, ref Transform anchor, Transform card, string path,
        string label, Action action)
    {
        if (!anchor)
            anchor = Watch(card, path);
        return anchor && Ensure(ref pair, card, anchor, label, action);
    }

    private static Transform Watch(Transform card, string path, params string[] fallbacks)
    {
        var first = card.Find(path);
        var anchor = first && first.gameObject.activeInHierarchy ? first : null;
        for (int i = 0; anchor is null && i < fallbacks.Length; i++)
        {
            var candidate = card.Find(fallbacks[i]);
            if (candidate && candidate.gameObject.activeInHierarchy)
                anchor = candidate;
        }
        anchor ??= first;
        if (anchor && !anchor.GetComponent<RestaurantButtonAnchor>())
            anchor.gameObject.AddComponent<RestaurantButtonAnchor>();
        return anchor;
    }

    private static void Track(RecipeScrollerSheet sheet)
    {
        activeJungleSheet = null;
        activeSheet = sheet;
        BeginMount();
    }

    private static void Track(JungleSushiBarRecipeScrollerSheet sheet)
    {
        activeSheet = null;
        activeJungleSheet = sheet;
        BeginMount();
    }

    private static void BeginMount()
    {
        buttonText = SettingsText.ForGame();
        menuReturn = recipeReturn = null;
        refreshesLeft = MountAttempts;
        Update();
    }

    private static void Untrack()
    {
        activeSheet = null;
        activeJungleSheet = null;
        menuReturn = recipeReturn = null;
        refreshesLeft = 0;
        menuPair?.Hide();
        recipePair?.Hide();
    }

    [HarmonyPatch(typeof(RecipeScrollerSheet), nameof(RecipeScrollerSheet.ShowSheet))]
    private static class MenuShown
    {
        private static void Postfix(RecipeScrollerSheet __instance) => Track(__instance);
    }

    [HarmonyPatch(typeof(RecipeScrollerSheet), nameof(RecipeScrollerSheet.HideSheet))]
    private static class MenuHidden
    {
        private static void Postfix(RecipeScrollerSheet __instance)
        {
            if (__instance == activeSheet)
                Untrack();
        }
    }

    [HarmonyPatch(typeof(ManagementPanel), nameof(ManagementPanel.ShowItemPanel))]
    private static class PanelOpened
    {
        private static void Postfix(ManagementPanel __instance)
        {
            // Reopening can retain focus on the already-initialized recipe sheet.
            var sheet = __instance.FocusSheet?.TryCast<RecipeScrollerSheet>();
            if (sheet && sheet != activeSheet)
                Track(sheet);
        }
    }

    [HarmonyPatch(typeof(ManagementPanel), nameof(ManagementPanel.HideItemPanel))]
    private static class PanelClosed
    {
        private static void Prefix(ManagementPanel __instance)
        {
            if (activeSheet && activeSheet.Pointer == __instance.FocusSheet?.Pointer)
                Untrack();
        }
    }

    [HarmonyPatch(typeof(JungleSushiBarRecipeScrollerSheet), nameof(JungleSushiBarRecipeScrollerSheet.ShowSheet))]
    private static class JungleMenuShown
    {
        private static void Postfix(JungleSushiBarRecipeScrollerSheet __instance) => Track(__instance);
    }

    [HarmonyPatch(typeof(JungleSushiBarRecipeScrollerSheet), nameof(JungleSushiBarRecipeScrollerSheet.HideSheet))]
    private static class JungleMenuHidden
    {
        private static void Postfix(JungleSushiBarRecipeScrollerSheet __instance)
        {
            if (__instance == activeJungleSheet)
                Untrack();
        }
    }

    [HarmonyPatch(typeof(JungleSushiBarManagementPanel), nameof(JungleSushiBarManagementPanel.ShowItemPanel))]
    private static class JunglePanelOpened
    {
        private static void Postfix(JungleSushiBarManagementPanel __instance)
        {
            var sheet = __instance.FocusSheet?.TryCast<JungleSushiBarRecipeScrollerSheet>();
            if (sheet && sheet != activeJungleSheet)
                Track(sheet);
        }
    }

    [HarmonyPatch(typeof(JungleSushiBarManagementPanel), nameof(JungleSushiBarManagementPanel.HideItemPanel))]
    private static class JunglePanelClosed
    {
        private static void Prefix(JungleSushiBarManagementPanel __instance)
        {
            if (activeJungleSheet && activeJungleSheet.Pointer == __instance.FocusSheet?.Pointer)
                Untrack();
        }
    }

    private static bool Ensure(ref ButtonPair pair, Transform card, Transform original, string label, Action action)
    {
        if (pair is not null && (!pair.IsValid || pair.Card != card))
            Remove(ref pair);

        if (pair is null)
        {
            if (!original.gameObject.activeInHierarchy)
                return true; // A visibility event will request another refresh.
            var source = original.GetComponent<Button>();
            var cardRect = card.TryCast<RectTransform>();
            var originalRect = original.TryCast<RectTransform>();
            var parent = original.parent.TryCast<RectTransform>();
            if (!source || !cardRect || !originalRect || !parent ||
                originalRect.rect.width <= 1f || originalRect.rect.height <= 1f)
                return false;

            var background = source.targetGraphic?.TryCast<Image>();
            if (!background)
                background = source.GetComponent<Image>();
            var sourceLabel = FindLabel(source);
            if (!background || !sourceLabel)
                return false;

            pair = new ButtonPair(cardRect, parent, originalRect, source, background, sourceLabel, action);
            Plugin.Instance.Log.LogInfo($"Added restaurant action beside {card.name}/{original.name}");
        }

        return pair.Update(label);
    }

    private static TextMeshProUGUI FindLabel(Button source)
    {
        TextMeshProUGUI label = null;
        var labels = source.GetComponentsInChildren<TextMeshProUGUI>(true);
        for (int i = 0; i < labels.Length; i++)
        {
            var candidate = labels[i];
            if (candidate && candidate.gameObject.activeInHierarchy && candidate.font &&
                candidate.text is { Length: > 1 } && (!label || candidate.text.Length > label.text.Length))
                label = candidate;
        }
        return label;
    }

    private static void Remove(ref ButtonPair pair)
    {
        pair?.Remove();
        pair = null;
    }

    private static void OnAutoSupply() => NoticeBar.Show(AutoSupply.Apply(SettingsText.ForGame()));

    private static void OnUpgradeAll() => RecipeUpgrade.Start(SettingsText.ForGame());

    private sealed class ButtonPair
    {
        internal readonly RectTransform Card;
        private readonly GameObject actionObject;
        private readonly RectTransform parent;
        private readonly RectTransform original;
        private readonly Button originalButton;
        private readonly Button actionButton;
        private readonly RectTransform actionRect;
        private readonly Vector2 originalPosition;
        private readonly Vector2 originalSize;
        private readonly float nativeWidth;
        private readonly float nativeHeight;
        private readonly LayoutElement originalLayout;
        private readonly bool hadLayoutElement;
        private readonly bool originalIgnoreLayout;
        private readonly TextMeshProUGUI actionLabel;
        private Rect lastCardRect;
        private Rect lastParentRect;
        private Vector3 lastScale;
        private bool positioned;
        private string appliedLabel;

        internal bool IsValid => Card && original && actionObject;

        internal ButtonPair(RectTransform card, RectTransform parent, RectTransform original, Button originalButton, Image background,
            TextMeshProUGUI sourceLabel, Action action)
        {
            Card = card;
            this.parent = parent;
            this.original = original;
            this.originalButton = originalButton;
            originalPosition = original.anchoredPosition;
            originalSize = original.sizeDelta;
            nativeWidth = original.rect.width;
            nativeHeight = original.rect.height;

            actionObject = new GameObject("DaveQoLPack_RestaurantAction", Il2CppInterop.Runtime.Il2CppType.Of<RectTransform>());
            actionObject.SetActive(false);
            actionObject.layer = original.gameObject.layer;
            actionRect = actionObject.GetComponent<RectTransform>();
            actionRect.SetParent(parent, false);
            actionRect.localScale = original.localScale;
            actionRect.anchorMin = actionRect.anchorMax = new Vector2(0.5f, 0.5f);
            actionRect.pivot = new Vector2(0.5f, 0.5f);
            actionObject.AddComponent<LayoutElement>().ignoreLayout = true;

            // Reuse only the sprite and font. A fresh Button has no copy of the game's key binding,
            // OnClickClose event or localization components.
            var image = actionObject.AddComponent<Image>();
            image.sprite = background.overrideSprite ? background.overrideSprite : background.sprite;
            image.type = background.type;
            image.color = background.color;
            image.preserveAspect = background.preserveAspect;
            image.pixelsPerUnitMultiplier = background.pixelsPerUnitMultiplier;
            actionButton = actionObject.AddComponent<Button>();
            actionButton.targetGraphic = image;
            var colors = actionButton.colors;
            colors.highlightedColor = new Color(1f, 0.91f, 0.76f);
            colors.pressedColor = new Color(0.78f, 0.67f, 0.53f);
            actionButton.colors = colors;
            var navigation = actionButton.navigation;
            navigation.mode = Navigation.Mode.None;
            actionButton.navigation = navigation;
            Action invoke = () =>
            {
                if (originalButton && originalButton.isActiveAndEnabled && originalButton.interactable)
                    action();
            };
            actionButton.onClick.AddListener((UnityAction)invoke);

            var caption = new GameObject("Caption", Il2CppInterop.Runtime.Il2CppType.Of<RectTransform>());
            caption.layer = actionObject.layer;
            caption.transform.SetParent(actionRect, false);
            var rect = caption.GetComponent<RectTransform>();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(7f, 2f);
            rect.offsetMax = new Vector2(-7f, -2f);
            actionLabel = caption.AddComponent<TextMeshProUGUI>();
            actionLabel.raycastTarget = false;
            actionLabel.font = sourceLabel.font;
            actionLabel.fontSharedMaterial = sourceLabel.fontSharedMaterial;
            actionLabel.fontStyle = sourceLabel.fontStyle;
            actionLabel.color = sourceLabel.color;
            actionLabel.alignment = TextAlignmentOptions.Center;
            actionLabel.enableWordWrapping = false;
            actionLabel.enableAutoSizing = true;
            actionLabel.fontSize = sourceLabel.fontSize;
            actionLabel.fontSizeMax = sourceLabel.fontSize;
            actionLabel.fontSizeMin = sourceLabel.fontSize * 0.65f;

            if (parent.GetComponent<LayoutGroup>())
            {
                originalLayout = original.GetComponent<LayoutElement>();
                hadLayoutElement = originalLayout;
                if (!originalLayout)
                    originalLayout = original.gameObject.AddComponent<LayoutElement>();
                originalIgnoreLayout = originalLayout.ignoreLayout;
                originalLayout.ignoreLayout = true;
            }
        }

        internal bool Update(string label)
        {
            if (appliedLabel != label)
            {
                actionLabel.text = label;
                appliedLabel = label;
            }
            bool visible = originalButton.isActiveAndEnabled;
            if (visible && (!positioned || lastCardRect != Card.rect || lastParentRect != parent.rect ||
                lastScale != original.localScale))
                Position();
            bool ready = !visible || positioned;
            visible &= positioned;
            bool interactable = originalButton.interactable;
            if (actionButton.interactable != interactable)
                actionButton.interactable = interactable;
            if (actionObject.activeSelf != visible)
                actionObject.SetActive(visible);
            return ready;
        }

        internal void Hide()
        {
            if (actionObject)
                actionObject.SetActive(false);
        }

        private void Position()
        {
            var scale = original.localScale;
            float scaleX = Mathf.Abs(scale.x);
            if (scaleX < 0.001f)
            {
                positioned = false;
                return;
            }
            lastCardRect = Card.rect;
            lastParentRect = parent.rect;
            lastScale = scale;
            actionRect.localScale = scale;
            original.sizeDelta = originalSize;
            original.anchoredPosition = originalPosition;
            var center = parent.InverseTransformPoint(Card.TransformPoint(lastCardRect.center));
            var left = parent.InverseTransformPoint(Card.TransformPoint(new Vector2(lastCardRect.xMin, 0f)));
            var right = parent.InverseTransformPoint(Card.TransformPoint(new Vector2(lastCardRect.xMax, 0f)));
            float cardWidth = Mathf.Abs(right.x - left.x);
            float scaledHeight = nativeHeight * Mathf.Abs(scale.y);
            float gap = Mathf.Min(scaledHeight * 0.30f, cardWidth * 0.05f);
            float width = Mathf.Min(nativeWidth * scaleX, (cardWidth - gap * 3f) / 2f);
            float offset = (width + gap) / 2f;
            float localWidth = width / scaleX;
            original.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, localWidth);
            var current = parent.InverseTransformPoint(original.TransformPoint(original.rect.center));
            original.anchoredPosition += new Vector2(center.x + offset - current.x, 0f);
            actionRect.sizeDelta = new Vector2(localWidth, nativeHeight);
            var position = new Vector2(center.x - offset, current.y) - lastParentRect.center;
            actionRect.anchoredPosition3D = new Vector3(position.x, position.y, original.anchoredPosition3D.z);
            positioned = true;
        }

        internal void Remove()
        {
            if (actionObject)
                UnityEngine.Object.Destroy(actionObject);
            if (!original)
                return;
            original.sizeDelta = originalSize;
            original.anchoredPosition = originalPosition;
            if (originalLayout)
            {
                originalLayout.ignoreLayout = originalIgnoreLayout;
                if (!hadLayoutElement)
                    UnityEngine.Object.Destroy(originalLayout);
                LayoutRebuilder.MarkLayoutForRebuild(parent);
            }
        }
    }
}

public sealed class RestaurantButtonAnchor : MonoBehaviour
{
    public RestaurantButtonAnchor(IntPtr pointer) : base(pointer) { }

    public void OnEnable() => NativeButtons.AnchorChanged(transform);
    public void OnDisable() => NativeButtons.AnchorChanged(transform);
    public void OnRectTransformDimensionsChange() => NativeButtons.AnchorChanged(transform);
}


