using HarmonyLib;
using InsectBattle;
using UnityEngine;
using Move = InsectBattle.BattleInsectData.BehaviourType;

namespace DaveQoLPack;

internal static class BeetleBattleHint
{
    private static WaitingStateController waiting;
    private static InsectBattleManager battle;
    private static bool rolled;
    private static SettingsText text;
    private static Move displayedMove = Move.None;
    private static string enemyLabel, counterLabel, enemyLine, counterLine;
    private static GUIStyle labelStyle, enemyStyle, counterStyle;
    private static Font chineseFallback;

    private static bool Enabled => Plugin.Instance.Options.BeetleBattleHint.Value;
    internal static bool HasHint => battle is not null && Enabled;

    internal static void Install(Harmony harmony)
    {
        harmony.CreateClassProcessor(typeof(StartSelection)).Patch();
        harmony.CreateClassProcessor(typeof(FocusMove)).Patch();
        harmony.CreateClassProcessor(typeof(ExitSelection)).Patch();
        harmony.CreateClassProcessor(typeof(DisableSelection)).Patch();
    }

    private static void Prepare(WaitingStateController controller, InsectBattleManager manager)
    {
        if (manager is null || manager.IsSelectedBehaviour || manager.IsShownPausePanel || manager.IsChangingPlayer ||
            !manager.EnemyBattleInsect)
            return;

        if (!manager.IsSelectEnemyBehaviour)
        {
            var player = manager.EntryPlayerBattleInsect;
            if (rolled || !player || player.CurrentBehaviourType is < Move.Defense or > Move.Rush)
                return;
            // The original confirmation handler skips the roll once the enemy is marked selected.
            rolled = true;
            controller.SetRandomEnemyBehaviourType();
            if (manager.EnemyBattleInsect.CurrentBehaviourType is < Move.Defense or > Move.Rush)
                return;
            manager.IsSelectEnemyBehaviour = true;
        }

        battle = manager;
        text = SettingsText.ForGame();
        displayedMove = Move.None;
    }

    private static void Clear(WaitingStateController controller)
    {
        if (waiting is null || waiting.Pointer != controller.Pointer)
            return;
        waiting = null;
        battle = null;
    }

    [HarmonyPatch(typeof(WaitingStateController), nameof(WaitingStateController.StartWaitingTime))]
    private static class StartSelection
    {
        private static void Postfix(WaitingStateController __instance)
        {
            waiting = __instance;
            battle = null;
            rolled = false;
            if (Enabled)
                Prepare(__instance, InsectBattleManager.Instance);
        }
    }

    [HarmonyPatch(typeof(WaitingStateController), nameof(WaitingStateController.OnFocusedBehaviourType))]
    private static class FocusMove
    {
        private static void Postfix(WaitingStateController __instance, InsectBattleBehaviourFocusedEvent __0)
        {
            if (battle is not null || waiting is null || !Enabled || waiting.Pointer != __instance.Pointer)
                return;
            var manager = InsectBattleManager.Instance;
            if (manager is not null && __0.BattleInsect == manager.EntryPlayerBattleInsect)
                Prepare(__instance, manager);
        }
    }

    [HarmonyPatch(typeof(WaitingStateController), nameof(WaitingStateController.ExitState))]
    private static class ExitSelection
    {
        private static void Postfix(WaitingStateController __instance) => Clear(__instance);
    }

    [HarmonyPatch(typeof(WaitingStateController), nameof(WaitingStateController.OnDisable))]
    private static class DisableSelection
    {
        private static void Postfix(WaitingStateController __instance) => Clear(__instance);
    }

    private static (string Key, Color32 Color, Move Counter) Describe(Move move) => move switch
    {
        Move.Defense => ("BeetleDefense", new Color32(0xfe, 0xe5, 0x2a, 255), Move.HornAttack),
        Move.HornAttack => ("BeetleHornAttack", new Color32(0x37, 0xe8, 0xfd, 255), Move.Rush),
        _ => ("BeetleRush", new Color32(0xfe, 0x30, 0x53, 255), Move.Defense)
    };

    internal static void Draw()
    {
        if (!waiting || battle.IsSelectedBehaviour || battle.IsShownPausePanel ||
            battle.IsChangingPlayer || !battle.IsSelectEnemyBehaviour)
            return;

        var opponent = battle.EnemyBattleInsect;
        if (!opponent)
            return;
        Move enemy = opponent.CurrentBehaviourType;
        if (enemy is < Move.Defense or > Move.Rush || (battle.IsEnemyMoveBanned && enemy == battle.BannedEnemyMove))
            return;
        if (displayedMove != enemy)
        {
            var opposingMove = Describe(enemy);
            var counterMove = Describe(opposingMove.Counter);
            enemyLabel = text["BeetleEnemyMove"];
            counterLabel = text["BeetleCounterMove"];
            enemyLine = text[opposingMove.Key];
            counterLine = text[counterMove.Key];
            var font = SettingsPanel.ResolveFont(text, ref chineseFallback);
            labelStyle ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter };
            counterStyle ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            enemyStyle ??= new GUIStyle(counterStyle);
            labelStyle.font = enemyStyle.font = counterStyle.font = font;
            labelStyle.normal.textColor = new Color32(238, 222, 196, 255);
            enemyStyle.normal.textColor = opposingMove.Color;
            counterStyle.normal.textColor = counterMove.Color;
            displayedMove = enemy;
        }

        float points = GUIUtility.pixelsPerPoint;
        float width = Screen.width / points;
        float height = Screen.height / points;
        float baseWidth = text.UsesChinese ? 384f : 424f;
        float scale = Mathf.Min(Mathf.Clamp(height / 1080f, 0.60f, 1.50f), width * 0.85f / baseWidth);
        int labelSize = Mathf.RoundToInt(17f * scale);
        int moveSize = Mathf.RoundToInt((text.UsesChinese ? 27f : 21f) * scale);
        if (labelStyle.fontSize != labelSize)
            labelStyle.fontSize = labelSize;
        if (enemyStyle.fontSize != moveSize)
            enemyStyle.fontSize = counterStyle.fontSize = moveSize;

        float panelWidth = baseWidth * scale;
        float columnWidth = panelWidth * 0.5f;
        float labelHeight = 25f * scale;
        float moveHeight = 36f * scale;
        var panel = new Rect((width - panelWidth) / 2f, height * 0.59f, panelWidth, 74f * scale);
        float labelY = panel.y + 6f * scale;
        float moveY = labelY + labelHeight;
        float center = panel.x + columnWidth;
        Color color = GUI.color;
        GUI.color = Color.white;
        var white = Texture2D.whiteTexture;
        GUI.DrawTexture(panel, white, ScaleMode.StretchToFill, true, 0f,
            new Color32(54, 34, 15, 250), 0f, 7f * scale);
        GUI.color = new Color32(126, 99, 65, 160);
        GUI.DrawTexture(new Rect(center, panel.y + 7f * scale, Mathf.Max(1f / points, scale),
            panel.height - 14f * scale), white);
        GUI.color = Color.white;
        GUI.Label(new Rect(panel.x, labelY, columnWidth, labelHeight), counterLabel, labelStyle);
        GUI.Label(new Rect(center, labelY, columnWidth, labelHeight), enemyLabel, labelStyle);
        GUI.Label(new Rect(panel.x, moveY, columnWidth, moveHeight), counterLine, counterStyle);
        GUI.Label(new Rect(center, moveY, columnWidth, moveHeight), enemyLine, enemyStyle);
        GUI.color = color;
    }
}
