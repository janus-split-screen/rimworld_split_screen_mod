using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using RimWorld;
using UnityEngine;
using Verse;

namespace RwssPerf;

/// Does nothing unless $PERF_OUT is set. Loads $PERF_SAVE, measures, adds a line to that file and quits.
/// Knows the split screen mod only by reflection, so that the same thing is measured without it.
[StaticConstructorOnStartup]
public static class Perf {
    static Perf() {
        if (Environment.GetEnvironmentVariable("PERF_OUT") == null) return;
        var go = new GameObject("RwssPerf"); UnityEngine.Object.DontDestroyOnLoad(go); go.AddComponent<Runner>();
    }
}

public class NoPad : DispatchProxy {
    protected override object Invoke(MethodInfo m, object[] args) =>
        m.Name == "get_Name" ? "Perf pad" : m.ReturnType == typeof(bool) ? true : m.ReturnType.IsValueType && m.ReturnType != typeof(void) ? Activator.CreateInstance(m.ReturnType) : null;
}

public class Runner : MonoBehaviour {
    private static string Env(string n) => Environment.GetEnvironmentVariable(n);
    private void Start() => StartCoroutine(Safe(Run()));

    private static void Out(string s) { Console.WriteLine("PERF " + s); try { File.AppendAllText(Env("PERF_OUT"), s + "\n"); } catch (Exception x) { Console.WriteLine("PERF can't write: " + x.Message); } }

    private static IEnumerator Safe(IEnumerator e) {
        while (true) {
            object cur;
            try { if (!e.MoveNext()) break; cur = e.Current; } catch (Exception x) { Out("ERROR " + x.ToString().Replace('\n', ' ')); break; }
            yield return cur;
        }
        Root.Shutdown();
    }

    private static void Calm() {
        foreach (var w in Find.WindowStack.Windows.ToList()) if (w.forcePause) w.Close(false);
        Find.TickManager.slower.forceNormalSpeedUntil = 0;
    }

    private static IEnumerator Run() {
        AudioListener.volume = 0; Application.runInBackground = true; Prefs.AutosaveIntervalDays = 1000f;
        while (Current.ProgramState != ProgramState.Entry || LongEventHandler.ShouldWaitForEvent) yield return null;
        yield return new WaitForSecondsRealtime(3);
        GameDataSaveLoader.LoadGame(Env("PERF_SAVE"));
        while (Current.ProgramState != ProgramState.Playing || LongEventHandler.ShouldWaitForEvent || Find.CurrentMap == null) yield return null;
        yield return new WaitForSecondsRealtime(3);
        Find.TickManager.Pause(); Calm();
        // The same crowd every time, for a colony that the computer has trouble with.
        Rand.PushState(4711);
        for (int i = 0, extra = int.Parse(Env("PERF_EXTRA") ?? "0"); i < extra * 4; i++) {
            var pawn = i % 4 == 0 ? PawnGenerator.GeneratePawn(PawnKindDefOf.Colonist, Faction.OfPlayer) : PawnGenerator.GeneratePawn(PawnKindDef.Named(i % 4 == 1 ? "Muffalo" : i % 4 == 2 ? "Deer" : "Hare"));
            GenSpawn.Spawn(pawn, CellFinder.RandomClosewalkCellNear(Find.CurrentMap.Center, Find.CurrentMap, 40), Find.CurrentMap);
        }
        Rand.PopState();
        int want = int.Parse(Env("PERF_PLAYERS") ?? "0");
        var split = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "SplitScreen");
        if (want > 0) {
            var joining = (IList) split.GetType("SplitScreen.Session").GetField("Joining").GetValue(null);
            var create = typeof(DispatchProxy).GetMethods().First(m => m.Name == "Create" && m.GetGenericArguments().Length == 2).MakeGenericMethod(split.GetType("SplitScreen.IPad"), typeof(NoPad));
            for (int i = 0; i < want; i++) joining.Add(create.Invoke(null, null));
            yield return new WaitForSecondsRealtime(2);
        }
        int players = split == null ? -1 : ((IList) split.GetType("SplitScreen.Split").GetField("Players").GetValue(null)).Count;
        var tm = Find.TickManager;

        if (Env("PERF_COUNT") != null) { for (int i = 0; i < 500; i++) tm.DoSingleTick(); Out(Count.Run(2000)); yield break; }

        // 1. What a tick costs by itself. The first ones are for the compiler to warm up.
        var clock = new Stopwatch(); int first = tm.TicksGame; var each = new System.Collections.Generic.List<double>();
        for (int n = 0; n < 6000; n += 20) {
            Calm();
            clock.Restart(); for (int i = 0; i < 20; i++) tm.DoSingleTick(); clock.Stop();
            if (n >= 2000) each.Add(clock.Elapsed.TotalMilliseconds / 20);
            yield return null;
        }
        double tick = each.Average(); each.Sort(); double median = each[each.Count / 2];
        if (Env("PERF_QUICK") != null) { Out(string.Format(System.Globalization.CultureInfo.InvariantCulture, "{{\"config\":\"{0}\",\"players\":{1},\"msPerTick\":{2:0.0000},\"median\":{3:0.0000}}}", Env("PERF_NAME"), players, tick, median)); yield break; }

        // 2. Played at the highest speed, with everything that is drawn: 900 at most.
        IEnumerator Play(TimeSpeed speed, float seconds, Action<double, double> done) {
            float end = Time.realtimeSinceStartup + 2; while (Time.realtimeSinceStartup < end) { Calm(); tm.CurTimeSpeed = speed; yield return null; }
            int t = tm.TicksGame, frames = 0; var s = Stopwatch.StartNew();
            while (s.Elapsed.TotalSeconds < seconds) { Calm(); tm.CurTimeSpeed = speed; frames++; yield return null; }
            done((tm.TicksGame - t) / s.Elapsed.TotalSeconds, frames / s.Elapsed.TotalSeconds);
        }
        double tps = 0, fps = 0, tps3 = 0, fps3 = 0;
        var e = Play(TimeSpeed.Ultrafast, 20, (a, b) => { tps = a; fps = b; }); while (e.MoveNext()) yield return e.Current;
        e = Play(TimeSpeed.Superfast, 8, (a, b) => { tps3 = a; fps3 = b; }); while (e.MoveNext()) yield return e.Current;

        // 3. Frames without a limit, paused.
        tm.Pause(); Waylith.EngineWindow.TargetFrameRateOverride = 0; var vsync = typeof(Waylith.EngineWindow).GetMethod("SetVSyncMode"); vsync.Invoke(null, [Enum.Parse(vsync.GetParameters()[0].ParameterType, "Off")]);
        yield return new WaitForSecondsRealtime(1.5f);
        int f = 0; var c = Stopwatch.StartNew(); while (c.Elapsed.TotalSeconds < 5) { f++; yield return null; }
        Out(string.Format(System.Globalization.CultureInfo.InvariantCulture, "{{\"config\":\"{0}\",\"players\":{1},\"msPerTick\":{2:0.0000},\"tps\":{3:0.0},\"fpsAtTop\":{4:0.0},\"tpsSpeed3\":{5:0.0},\"fpsSpeed3\":{6:0.0},\"msPerPausedFrame\":{7:0.000},\"colonists\":{8},\"pawns\":{9},\"things\":{10},\"startTick\":{11}}}",
            Env("PERF_NAME"), players, tick, tps, fps, tps3, fps3, c.Elapsed.TotalMilliseconds / f, Find.CurrentMap.mapPawns.FreeColonistsCount, Find.CurrentMap.mapPawns.AllPawnsSpawnedCount, Find.CurrentMap.listerThings.AllThings.Count, first));
    }
}
