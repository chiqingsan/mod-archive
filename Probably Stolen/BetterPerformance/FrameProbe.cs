using UnityEngine;

namespace BetterPerformance;

// Fixed counters only: no per-frame reflection, inventory scans or log writes.
internal static class FrameProbe
{
    private static int frames, over16, over33, over50, over100;
    private static float seconds, longest;

    internal static void Reset()
    {
        frames = over16 = over33 = over50 = over100 = 0;
        seconds = longest = 0;
    }

    internal static void Tick()
    {
        if (!PerfTrace.Enabled) { Reset(); return; }
        Add(Time.unscaledDeltaTime);
        if (seconds < 30) return;
        Core.Log?.Log($"[帧探针] 样本={frames} | 区间={seconds:F1}s | 均值={seconds * 1000 / frames:F2}ms | 最长={longest * 1000:F1}ms | 超16.7ms={over16} | 超33.3ms={over33} | 超50ms={over50} | 超100ms={over100}（包含加载、切后台及操作停顿，不是1% low）");
        Reset();
    }

    internal static void Add(float delta)
    {
        frames++;
        seconds += delta;
        if (delta > longest) longest = delta;
        if (delta > 1f / 60) over16++;
        if (delta > 1f / 30) over33++;
        if (delta > .05f) over50++;
        if (delta > .1f) over100++;
    }
}
