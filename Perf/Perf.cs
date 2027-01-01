using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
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
    /// What is held down, for the menu test. Each pad has its own.
    public int Buttons;
    protected override object Invoke(MethodInfo m, object[] args) {
        if (m.Name == "Read" && Buttons != 0) {
            var state = Activator.CreateInstance(m.ReturnType); var f = m.ReturnType.GetField("Buttons");
            f.SetValue(state, Enum.ToObject(f.FieldType, Buttons)); return state;
        }
        return m.ReturnType == typeof(bool) ? true : m.ReturnType.IsValueType && m.ReturnType != typeof(void) ? Activator.CreateInstance(m.ReturnType) : null;
    }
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

    /// What saving and loading the players' interface state costs, and which parts of it.
    private static class Swaps {
        public static long Count, Ticks, Bytes;
        public static void Reset() => Count = Ticks = Bytes = 0;
        private static void Before(out (long, long) __state) => __state = (Stopwatch.GetTimestamp(), GC.GetAllocatedBytesForCurrentThread());
        private static void After((long, long) __state) { Bytes += GC.GetAllocatedBytesForCurrentThread() - __state.Item2; Ticks += Stopwatch.GetTimestamp() - __state.Item1; }
        private static void Counted((long, long) __state) { Count++; After(__state); }

        public static void Measure(Assembly split) {
            var type = split.GetType("SplitScreen.StaticSwap");
            var flags = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public;
            var h = new Harmony("perf.swaps");
            h.Patch(type.GetMethod("Save", flags), new HarmonyMethod(typeof(Swaps), nameof(Before)), new HarmonyMethod(typeof(Swaps), nameof(Counted)));
            h.Patch(type.GetMethod("Load", flags), new HarmonyMethod(typeof(Swaps), nameof(Before)), new HarmonyMethod(typeof(Swaps), nameof(After)));
            var each = new System.Collections.Generic.List<(long bytes, string name)>();
            foreach (var slot in (IList) type.GetField("slots", flags).GetValue(null)) {
                var method = slot.GetType().GetMethod("Save"); Func<object> save;
                if (method.GetParameters().Length == 0) save = (Func<object>) method.CreateDelegate(typeof(Func<object>), slot);
                else { var keeping = (Func<object, object>) method.CreateDelegate(typeof(Func<object, object>), slot); object kept = null; save = () => kept = keeping(kept); }
                var load = (Action<object>) slot.GetType().GetMethod("Load").CreateDelegate(typeof(Action<object>), slot);
                for (int i = 0; i < 100; i++) load(save());
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 1000; i++) load(save());
                var field = slot.GetType().GetFields(flags).Select(f => f.GetValue(slot)).OfType<FieldInfo>().FirstOrDefault();
                each.Add(((GC.GetAllocatedBytesForCurrentThread() - before) / 1000, field != null ? field.DeclaringType.Name + "." + field.Name : slot.GetType().Name));
            }
            Out("SLOTS " + each.Count + ", " + each.Sum(x => x.bytes) + " bytes for one save and load. " + string.Join(", ", each.Where(x => x.bytes > 0).OrderByDescending(x => x.bytes).Select(x => x.name + " " + x.bytes)));
        }
    }

    private static readonly System.Collections.Generic.List<NoPad> Pads = new();

    /// Every player has the same menu open and moves around in it, each a few frames after the one before: d-pad, and A held
    /// while moving, which paints over cells and check boxes. The time of every frame, without a limit.
    private static IEnumerator Menus(Assembly split) {
        const int A = 1, Up = 1024, Down = 2048, Left = 4096, Right = 8192;
        var type = split.GetType("SplitScreen.Split");
        var players = (IList) type.GetField("Players").GetValue(null);
        var enter = type.GetMethod("Enter");
        Waylith.EngineWindow.TargetFrameRateOverride = 0; var vsync = typeof(Waylith.EngineWindow).GetMethod("SetVSyncMode"); vsync.Invoke(null, [Enum.Parse(vsync.GetParameters()[0].ParameterType, "Off")]);
        bool profile = Env("PERF_PROFILE") != null;
        if (profile) Swaps.Measure(split);
        foreach (var menu in new[] { "Work", "Schedule", "Architect" }) {
            for (int i = 0; i < players.Count; i++)
                using ((IDisposable) enter.Invoke(null, [players[i]])) {
                    Find.MainTabsRoot.SetCurrentTab(DefDatabase<MainButtonDef>.GetNamed(menu));
                    if (menu == "Architect" && MainButtonDefOf.Architect.TabWindow is MainTabWindow_Architect a) a.selectedDesPanel = a.desPanelsCached.First(x => x.def.defName == "Furniture");
                }
            yield return new WaitForSecondsRealtime(2);
            // Every eighth frame something else: along, down, and the same again with A held.
            int[] moves = { Right, 0, Right, 0, A, A | Right, A | Right, A | Down, 0, Left, 0, Down, 0, A, 0, Left, 0, Up, 0, Up };
            var times = new System.Collections.Generic.List<double>();
            int gc = GC.CollectionCount(0), gc2 = GC.CollectionCount(2); long bytes = GC.GetTotalAllocatedBytes();
            Swaps.Reset(); var pause = GC.GetTotalPauseDuration();
            var clock = Stopwatch.StartNew(); double last = 0;
            for (int frame = 0; clock.Elapsed.TotalSeconds < 12; frame++) {
                for (int i = 0; i < Pads.Count; i++) Pads[i].Buttons = moves[(frame + i * 3) / 8 % moves.Length];
                yield return null;
                double now = clock.Elapsed.TotalMilliseconds; times.Add(now - last); last = now;
            }
            foreach (var pad in Pads) pad.Buttons = 0;
            if (profile) Out(string.Format(System.Globalization.CultureInfo.InvariantCulture, "SWAP {0} {1}: per frame {2:0.0} switches, {3:0.000} ms, {4:0.0} KB. Memory cleanups paused {5:0} ms in all.",
                Env("PERF_NAME"), menu, Swaps.Count / (double) times.Count, Swaps.Ticks * 1000.0 / Stopwatch.Frequency / times.Count, Swaps.Bytes / 1024.0 / times.Count, (GC.GetTotalPauseDuration() - pause).TotalMilliseconds));
            double mean = times.Average(); times.Sort();
            Func<double, double> at = q => times[(int) (q * (times.Count - 1))];
            Out(string.Format(System.Globalization.CultureInfo.InvariantCulture, "{{\"config\":\"{0}\",\"menu\":\"{1}\",\"frames\":{2},\"mean\":{3:0.000},\"p50\":{4:0.000},\"p99\":{5:0.000},\"p999\":{6:0.000},\"max\":{7:0.00},\"over16\":{8},\"gc0\":{9},\"gc2\":{10},\"kbPerFrame\":{11:0.0}}}",
                Env("PERF_NAME"), menu, times.Count, mean, at(0.5), at(0.99), at(0.999), times[^1], times.Count(t => t > 16.7), GC.CollectionCount(0) - gc, GC.CollectionCount(2) - gc2, (GC.GetTotalAllocatedBytes() - bytes) / 1024.0 / times.Count));
            yield return new WaitForSecondsRealtime(0.5f);
        }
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
            for (int i = 0; i < want; i++) { var pad = create.Invoke(null, null); Pads.Add((NoPad) pad); joining.Add(pad); }
            yield return new WaitForSecondsRealtime(2);
        }
        int players = split == null ? -1 : ((IList) split.GetType("SplitScreen.Split").GetField("Players").GetValue(null)).Count;
        var tm = Find.TickManager;
        if (Env("PERF_MENUS") != null) { var menus = Menus(split); while (menus.MoveNext()) yield return menus.Current; yield break; }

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
