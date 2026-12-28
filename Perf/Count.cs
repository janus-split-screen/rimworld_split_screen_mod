using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RwssPerf;

/// PERF_COUNT=1: how often the simulation gets into methods that the split screen mod patches.
internal static class Count {
    private static readonly Dictionary<MethodBase, int> calls = new();
    private static void Prefix(MethodBase __originalMethod) { calls.TryGetValue(__originalMethod, out int n); calls[__originalMethod] = n + 1; }

    internal static string Run(int ticks) {
        var h = new Harmony("amonkeyboss.perf"); string bad = "";
        var mine = Harmony.GetAllPatchedMethods().Where(m => Harmony.GetPatchInfo(m).Owners.Any(o => o.Contains("splitscreen"))).ToList();
        foreach (var m in mine)
            try { h.Patch(m, prefix: new HarmonyMethod(typeof(Count), nameof(Prefix)) { priority = 10000 }); } catch (Exception e) { bad += " " + m.Name + ":" + e.GetType().Name; }
        calls.Clear();
        for (int i = 0; i < ticks; i++) Find.TickManager.DoSingleTick();
        var seen = calls.OrderByDescending(c => c.Value).Select(c => c.Key.DeclaringType.Name + "." + c.Key.Name + "=" + c.Value).ToList();
        return "COUNT of " + mine.Count + " patched, in " + ticks + " ticks: " + string.Join(", ", seen) + " | not counted:" + bad;
    }
}
