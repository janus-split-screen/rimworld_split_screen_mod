using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Waylith.Runtime;
using CoreMesh = Waylith.Graphics.Meshes.Mesh;

namespace SplitScreen;

/// Graphics memory that nobody can use any more. The engine frees a mesh only when somebody destroys it, but many mods just drop theirs and
/// make a new one, for example when the tool in hand or the view has changed. With several players that may be in every frame. So everything
/// that is uploaded is watched, and freed once nothing refers to it. It doesn't matter who made it.
public static class Leaks {
    private sealed class Watcher(CoreMesh mesh) { ~Watcher() { gone.Enqueue(mesh); } } // the table's value may refer to its key, that doesn't keep it

    private static readonly ConditionalWeakTable<CoreMesh, Watcher> watched = new();
    private static readonly ConcurrentQueue<CoreMesh> gone = new();
    private const long Much = 256L << 20;
    private static long low = long.MaxValue;
    private static float nextLook, lastFull = -999;
    private static int often;
    private static Dictionary<string, int> makers; // while looking for who makes so many
    public static long Freed { get; private set; }

    internal static void Setup() => CoreMesh.UploadRequested += Uploaded;

    private static void Uploaded(CoreMesh m) {
        if (m == null || watched.TryGetValue(m, out _)) return;
        watched.GetValue(m, k => new Watcher(k));
        if (makers is { } found && UnityData.IsInMainThread) Blame(found);
    }

    /// Once a frame, on the main thread.
    internal static void Sweep() {
        while (gone.TryDequeue(out var m)) if (!m.IsDisposed) { m.Dispose(); Freed++; }
        if (Time.unscaledTime < nextLook) return;
        nextLook = Time.unscaledTime + 1;
        // The runtime doesn't know how much memory hangs on its small objects, so it has to be told when to look.
        long now = NativeAllocationRuntime.GetAllocatedSize(AllocationKind.MeshBacking);
        low = Math.Min(low, now);
        if (now < low + Much) return;
        low = now;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, false);
        often = Time.unscaledTime - lastFull < 60 ? often + 1 : 0;
        lastFull = Time.unscaledTime;
        if (often == 2) makers = new();
    }

    private static void Blame(Dictionary<string, int> found) {
        string who = null;
        foreach (var f in new System.Diagnostics.StackTrace(2, false).GetFrames())
            if (f.GetMethod()?.DeclaringType is { } t && Foreign.Is(t) && t.Assembly.GetName().Name is var n && !n.StartsWith("Waylith") && !n.StartsWith("Unity") && !n.StartsWith("System") && n is not ("RimWorld" or "0Harmony")) { who = n + ", " + t.FullName; break; }
        found[who ?? "the game"] = found.GetValueOrDefault(who ?? "the game") + 1;
        int all = 0; string most = null;
        foreach (var (k, v) in found) { all += v; if (most == null || v > found[most]) most = k; }
        if (all < 40) return;
        makers = null;
        Log.Warning("[SplitScreen] new meshes are made all the time, which costs a lot of memory. Most are from: " + most);
    }
}

/// TD Enhancement Pack has one drawer for each of its overlays, and drops it as soon as the tool in hand isn't the right one for it. With two
/// players, of whom only one has that tool, it was made anew in every frame. Now it stays while anybody wants it.
[HarmonyPatch]
internal static class Leaks_TdOverlays {
    private sealed class State { public int Wanted = -9; public Map Map; public readonly ConditionalWeakTable<Map, CellBoolDrawer> Drawers = new(); }

    private static readonly ConditionalWeakTable<object, State> states = new();
    private static readonly Type type = AccessTools.TypeByName("TD_Enhancement_Pack.BaseOverlay");
    private static readonly MethodInfo update = Method("Update"), should = Method("ShouldAutoDraw"), auto = Method("AutoDraw"), dirty = Method("SetDirty"), clear = Method("Clear");
    private static readonly FieldInfo drawer = type == null ? null : AccessTools.Field(type, "drawer"), shown = type == null ? null : AccessTools.Field(type, "toggleShow");

    private static MethodInfo Method(string name) => type?.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);

    private static bool Prepare() => update != null && should != null && auto != null && dirty != null && clear != null && drawer?.FieldType == typeof(CellBoolDrawer) && shown?.FieldType == typeof(HashSet<Type>);
    private static MethodBase TargetMethod() => update;

    private static bool Prefix(object __instance) {
        if (!Split.Active || Split.Cur == null) return true;
        var s = states.GetOrCreateValue(__instance);
        bool wants = ((HashSet<Type>) shown.GetValue(null)).Contains(__instance.GetType()) || (bool) should.Invoke(__instance, null) && (bool) auto.Invoke(__instance, null);
        if (!wants) return Time.frameCount - s.Wanted > 1; // somebody else's
        s.Wanted = Time.frameCount;
        var map = Find.CurrentMap;
        if (s.Map != map) { // players on two maps: each map has its own
            if (s.Map != null && drawer.GetValue(__instance) is CellBoolDrawer old) s.Drawers.AddOrUpdate(s.Map, old);
            clear.Invoke(__instance, null);
            drawer.SetValue(__instance, s.Drawers.TryGetValue(map, out var mine) ? mine : null);
            dirty.Invoke(__instance, null);
            s.Map = map;
        }
        return true;
    }
}
