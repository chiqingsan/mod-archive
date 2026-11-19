using DR.AI;
using HarmonyLib;
using UnityEngine;

namespace DaveQoLPack;

internal static class FishHealth
{
    private readonly record struct Target(FishAISystem Fish, FishInteractionBody Body, float HitAt);
    private readonly record struct Candidate(Target Target, float Distance, float Ratio);
    private readonly record struct Bar(Rect Rect, float Ratio);

    private const int TrackedLimit = 24;
    private const float BarWidth = 46f;
    private const float BarHeight = 7f;
    private static readonly List<Target> targets = new(TrackedLimit);
    private static readonly List<Candidate> candidates = new(TrackedLimit);
    private static readonly List<Bar> bars = new(12);
    private static readonly Comparison<Candidate> nearestFirst = static (a, b) => a.Distance.CompareTo(b.Distance);
    private static Camera camera;
    private static float nextSample;
    private static float nextPosition;
    private static readonly Color FrameColor = new(0.06f, 0.02f, 0.04f, 0.95f);
    private static readonly Color BackColor = new(0.15f, 0.03f, 0.06f, 0.95f);
    private static readonly Color Green = new(0.15f, 0.80f, 0.31f, 1f);
    private static readonly Color Yellow = new(0.95f, 0.67f, 0.12f, 1f);
    private static readonly Color Red = new(0.88f, 0.16f, 0.13f, 1f);

    internal static bool HasBars => bars.Count != 0;

    internal static void Install(Harmony harmony)
    {
        harmony.CreateClassProcessor(typeof(TrackDamage)).Patch();
        harmony.CreateClassProcessor(typeof(TrackHarpoonDamage)).Patch();
        harmony.CreateClassProcessor(typeof(TrackHpChange)).Patch();
        harmony.CreateClassProcessor(typeof(TrackBattleDamage)).Patch();
        harmony.CreateClassProcessor(typeof(TrackWeakPointHarpoon)).Patch();

    }

    internal static void Clear()
    {
        targets.Clear();
        candidates.Clear();
        bars.Clear();
        camera = null;
        nextSample = nextPosition = 0f;
    }

    private static void Track(FishAISystem fish)
    {
        float now = Time.unscaledTime;
        int oldest = 0;
        for (int i = 0; i < targets.Count; i++)
        {
            var target = targets[i];
            if (target.Fish.Pointer == fish.Pointer)
            {
                targets[i] = target with { HitAt = now };
                return;
            }
            if (target.HitAt < targets[oldest].HitAt)
                oldest = i;
        }

        var incoming = new Target(fish, fish.GetComponentInChildren<FishInteractionBody>(), now);
        if (targets.Count == TrackedLimit)
            targets[oldest] = incoming;
        else
            targets.Add(incoming);
    }

    internal static void UpdateBars()
    {
        if (targets.Count == 0)
            return;
        var options = Plugin.Instance.Options;
        if (!options.HealthBars.Value || SceneLoader.IsSceneLoading || !InGameManager.hasInstance)
        {
            Clear();
            return;
        }
        if (Overlay.IsOpen)
        {
            bars.Clear();
            return;
        }

        float now = Time.unscaledTime;
        if (now < nextPosition)
            return;
        nextPosition = now + 1f / Mathf.Clamp(options.HealthRefreshFps.Value, 5, 60);
        if (now >= nextSample)
        {
            nextSample = now + 0.10f;
            Sample(options, now);
        }

        bars.Clear();
        if (!camera)
            return;
        int limit = options.HealthLimit.Value;
        int screenWidth = Screen.width;
        int screenHeight = Screen.height;
        for (int i = 0; i < candidates.Count && bars.Count < limit; i++)
        {
            var candidate = candidates[i];
            if (!candidate.Target.Fish)
                continue;
            var screen = camera.WorldToScreenPoint(Anchor(candidate.Target));
            if (screen.z <= 0f || screen.x < 0f || screen.x > screenWidth ||
                screen.y < 0f || screen.y > screenHeight)
                continue;
            float x = Mathf.Clamp(screen.x, BarWidth * 0.5f, screenWidth - BarWidth * 0.5f);
            float y = Mathf.Clamp(screenHeight - screen.y, BarHeight + 2f, screenHeight - 2f);
            bars.Add(new Bar(new Rect(Mathf.Round(x - BarWidth * 0.5f), Mathf.Round(y - BarHeight),
                BarWidth, BarHeight), candidate.Ratio));
        }
    }

    private static void Sample(Settings options, float now)
    {
        candidates.Clear();
        var player = InGameManager.TryGetPlayerCharacter;
        if (!player)
        {
            Clear();
            return;
        }
        if (!camera)
            camera = Camera.main;
        var origin = player.transform.position;
        float radius = options.HealthRange.Value;
        float range = radius * radius;
        float duration = options.HealthSeconds.Value;
        for (int i = targets.Count - 1; i >= 0; i--)
        {
            var target = targets[i];
            var fish = target.Fish;
            if (!fish || now - target.HitAt >= duration || !fish.isActiveAndEnabled)
            {
                targets.RemoveAt(i);
                continue;
            }
            float hp = fish.HP;
            if (hp <= 0f)
            {
                targets.RemoveAt(i);
                continue;
            }
            // A fish that was just hit keeps its bar for two seconds even outside the display range,
            // so long-range harpoon hits are not swallowed by the distance setting.
            float distance = (fish.transform.position - origin).sqrMagnitude;
            if (distance > range && now - target.HitAt >= 2f)
                continue;
            float maxHp = fish.MaxHP;
            if (maxHp <= 0f)
                continue;
            float ratio = Mathf.Clamp01(hp / maxHp);
            if (ratio < 1f)
                candidates.Add(new Candidate(target, distance, ratio));
        }
        candidates.Sort(nearestFirst);
    }

    private static Vector3 Anchor(Target target)
    {
        if (target.Body && target.Body.targetRenderer is { } renderer && renderer && renderer.enabled)
        {
            var bounds = renderer.bounds;
            if (bounds.size.sqrMagnitude > 0.0001f)
                return new Vector3(bounds.center.x, bounds.max.y + 0.08f, bounds.center.z);
        }
        return target.Fish.transform.position + Vector3.up * 0.6f;
    }

    internal static void Draw()
    {
        if (bars.Count == 0 || Overlay.IsOpen || !Plugin.Instance.Options.HealthBars.Value)
            return;
        var prior = GUI.color;
        var white = Texture2D.whiteTexture;
        for (int i = 0; i < bars.Count; i++)
        {
            var bar = bars[i];
            var rect = bar.Rect;
            GUI.color = FrameColor;
            GUI.DrawTexture(rect, white);
            var inner = new Rect(rect.x + 1f, rect.y + 1f, rect.width - 2f, rect.height - 2f);
            GUI.color = BackColor;
            GUI.DrawTexture(inner, white);
            float width = Mathf.Floor(inner.width * bar.Ratio);
            if (width > 0f)
            {
                GUI.color = bar.Ratio > 0.5f ? Green : bar.Ratio > 0.25f ? Yellow : Red;
                GUI.DrawTexture(new Rect(inner.x, inner.y, width, inner.height), white);
            }
        }
        GUI.color = prior;
    }

    [HarmonyPatch(typeof(FishAISystem), nameof(FishAISystem.OnTakeDamage))]
    private static class TrackDamage
    {
        private static void Prefix(FishAISystem __instance, out float __state) =>
            __state = Plugin.Instance.Options.HealthBars.Value ? __instance.HP : 0f;

        private static void Postfix(FishAISystem __instance, AttackData attackData, float __state)
        {
            if (__state <= 0f || attackData?.attacker is not { } attacker)
                return;
            float hp = __instance.HP;
            if (hp >= __state || hp <= 0f)
                return;
            var owner = ExtensionIDamager.GetOwnerTransform(attacker);
            if (IsPlayerOwner(owner))
                Track(__instance);

        }
    }

    [HarmonyPatch(typeof(FishAISystem), nameof(FishAISystem.OnReflectProjectile))]
    private static class TrackHarpoonDamage
    {
        // The fourth argument is the weapon handler's owner, separate from the projectile transform.
        private static void Prefix(FishAISystem __instance, Transform __3, out float __state)
        {
            bool player = IsPlayerOwner(__3);

            __state = Plugin.Instance.Options.HealthBars.Value && player ? __instance.HP : 0f;
        }

        private static void Postfix(FishAISystem __instance, float __state)
        {
            if (__state <= 0f)
                return;
            float hp = __instance.HP;
            if (hp > 0f && hp < __state)
                Track(__instance);
        }
    }

    // Elemental / damage-over-time effects and some harpoon hits never reach OnTakeDamage; every HP
    // mutation goes through FishAISystem.SetHP, so this hook catches all of them.
    [HarmonyPatch(typeof(FishAISystem), nameof(FishAISystem.SetHP))]
    private static class TrackHpChange
    {
        private static void Prefix(FishAISystem __instance, out float __state) =>
            __state = Plugin.Instance.Options.HealthBars.Value ? __instance.HP : 0f;

        private static void Postfix(FishAISystem __instance, float __state)
        {
            if (__state <= 0f)
                return;
            float hp = __instance.HP;
            if (hp >= __state)
                return;

            if (hp <= 0f)
                return;
            Track(__instance);
        }
    }

    // Battle / weak-point damage applies through OnDamage instead of OnTakeDamage on fighting fish.
    [HarmonyPatch(typeof(FishAISystem), nameof(FishAISystem.OnDamage))]
    private static class TrackBattleDamage
    {
        private static void Prefix(FishAISystem __instance, out float __state) =>
            __state = Plugin.Instance.Options.HealthBars.Value ? __instance.HP : 0f;

        private static void Postfix(FishAISystem __instance, float __state)
        {
            if (__state <= 0f)
                return;
            float hp = __instance.HP;

            if (hp <= 0f || hp >= __state)
                return;
            Track(__instance);
        }
    }

    // Harpoon hits on weak-point fish use a dedicated notification instead of OnTakeDamage.
    [HarmonyPatch(typeof(FishAISystem), nameof(FishAISystem.SetDamagedByWeakPointHarpoon))]
    private static class TrackWeakPointHarpoon
    {
        private static void Postfix(FishAISystem __instance)
        {
            if (!Plugin.Instance.Options.HealthBars.Value)
                return;
            float hp = __instance.HP;
            if (hp <= 0f || hp >= __instance.MaxHP)
                return;

            Track(__instance);
        }
    }


    private static bool IsPlayerOwner(Transform owner)
    {
        var player = InGameManager.TryGetPlayerCharacter;
        if (!player)
            return false;
        if (!owner)
            return true;
        if (owner == player.transform || owner.IsChildOf(player.transform))
            return true;
        // Harpoon projectiles are spawned outside the player hierarchy on some builds.
        var name = owner.name;
        return name.Contains("Harpoon") || name.Contains("Spear");
    }
}









