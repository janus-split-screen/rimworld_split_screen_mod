using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using RimWorldWaylith.Imgui;
using UnityEngine;
using UnityStubs.Gui;
using Verse;

namespace SplitScreen;

/// Windows of other mods. Many draw their own buttons and look for the mouse themselves, so watching the game's widgets isn't
/// enough there. What they compare with the mouse while they draw is taken for something to point at.
public static class Foreign {
    private static readonly Dictionary<Type, bool> known = new();
    internal static bool Watching;      // a foreign window is being drawn for somebody with a controller
    internal static Window Outside;     // draws something outside of itself right now
    private static readonly List<Nav.Item> soft = new();
    private static readonly HashSet<(int, int, int, int)> seen = new();

    /// Neither the game's nor ours.
    public static bool Is(Type t) {
        if (t == null) return false;
        if (!known.TryGetValue(t, out bool f)) known[t] = f = t.Assembly != typeof(Window).Assembly && t.Assembly != typeof(Foreign).Assembly;
        return f;
    }

    public static bool Is(Window w) => w is not (null or ImmediateWindow) && (Is(w.GetType()) || w is IInspectPane { OpenTabType: { } tab } && Is(tab) || w is Dialog_ModSettings { mod: { } mod } && Is(mod.GetType()));

    /// Whose window this is: a window without a name belongs to the one that asked for it.
    internal static Window OwnerOf(Player p, Window w) => w is ImmediateWindow && p.Nav.PartOf(w.ID) is { } owner ? owner : w;

    internal static void Begin() { soft.Clear(); seen.Clear(); Watching = false; Outside = null; }

    /// The game's own windows are watched as well: much in them can only be read by pointing at it, such as a backstory or a trait.
    internal static void Watch(Window w) => Watching = Split.Cur is { Pad: not null } p && Event.current.type == EventType.Repaint && OwnerOf(p, w) is not (null or ImmediateWindow or FloatMenu);

    /// A tooltip was asked for.
    internal static void Tip(Rect rect) { if (Watching) Soft(rect); }

    /// The mouse was compared with this.
    internal static void Soft(Rect rect) {
        if (rect.width < 8 || rect.height < 8 || !UnityData.IsInMainThread || Event.current.type != EventType.Repaint) return;
        bool before = Watching; Watching = false; // not our own comparisons
        try {
            if (Nav.Make(rect, Nav.Kind.Button) is not { Window: { } w } it) return;
            if (!seen.Add((Mathf.RoundToInt(it.Rect.x), Mathf.RoundToInt(it.Rect.y), Mathf.RoundToInt(it.Rect.width), Mathf.RoundToInt(it.Rect.height)))) return;
            float s = Prefs.UIScale;
            if (w.windowRect.width > 0 && it.Rect.width * it.Rect.height > 0.4f * w.windowRect.width * w.windowRect.height * s * s) return;
            it.Soft = true; it.Info = !Is(w);
            soft.Add(it);
        } finally { Watching = before; }
    }

    /// Adds what is of use: not what has buttons of its own, nor lists and boxes around other things.
    internal static void End(List<Nav.Item> items, Dictionary<int, Nav.View> views) {
        Watching = false; Outside = null;
        if (soft.Count == 0 || soft.Count > 1500) { soft.Clear(); return; }
        int real = items.Count;
        for (int i = 0; i < soft.Count; i++) {
            var it = soft[i]; var c = it.Rect.center; float area = it.Rect.width * it.Rect.height;
            bool use = true;
            foreach (var v in views.Values) if (Mathf.Abs(v.Port.x - it.Rect.x) + Mathf.Abs(v.Port.y - it.Rect.y) + Mathf.Abs(v.Port.xMax - it.Rect.xMax) + Mathf.Abs(v.Port.yMax - it.Rect.yMax) < 8) { use = false; break; }
            for (int j = 0; use && j < real; j++) if (items[j].Window == it.Window && (it.Rect.Contains(items[j].Rect.center) || items[j].Rect.Contains(c))) use = false;
            for (int j = 0; use && j < soft.Count; j++) {
                if (j == i || soft[j].Window != it.Window) continue;
                float other = soft[j].Rect.width * soft[j].Rect.height;
                if (it.Rect.Contains(soft[j].Rect.center) && (other < area - 1 || other < area + 1 && j < i)) use = false;
            }
            if (use) items.Add(it);
        }
        soft.Clear();
    }
}

[HarmonyPatch]
internal static class Foreign_Watch {
    [HarmonyPrefix, HarmonyPatch(typeof(Window), "InnerWindowOnGUI")]
    private static void Drawing(Window __instance) => Foreign.Watch(__instance);
    [HarmonyFinalizer, HarmonyPatch(typeof(Window), "InnerWindowOnGUI")]
    private static void Drawn() => Foreign.Watching = false;


    [HarmonyPrefix, HarmonyPatch(typeof(Mouse), nameof(Mouse.IsOver))]
    private static void Over(Rect rect) { if (Foreign.Watching) Foreign.Soft(rect); }

    [HarmonyPrefix, HarmonyPatch(typeof(Rect), nameof(Rect.Contains), typeof(Vector2))]
    private static void Contains(ref Rect __instance, Vector2 point) { if (Foreign.Watching && UnityData.IsInMainThread && point == Event.current.mousePosition) Foreign.Soft(__instance); }
}

/// Everything with a tooltip can be read, also where nothing can be pressed. The ones by a key don't get any further unless the mouse is there.
[HarmonyPatch]
internal static class Foreign_Tips {
    private static IEnumerable<System.Reflection.MethodBase> TargetMethods() {
        foreach (var m in AccessTools.GetDeclaredMethods(typeof(TooltipHandler)))
            if (m.Name == nameof(TooltipHandler.TipRegionByKey) || m.Name == nameof(TooltipHandler.TipRegion) && m.GetParameters() is { Length: 2 }) yield return m;
    }
    [HarmonyPriority(Priority.First)]
    private static void Prefix(Rect __0) => Foreign.Tip(__0);
}

/// Before the windows, each of them can draw something outside of itself.
[HarmonyPatch]
internal static class Foreign_Outside {
    private static bool Prepare() => Targets().Count > 0;
    private static IEnumerable<System.Reflection.MethodBase> TargetMethods() => Targets();
    private static List<System.Reflection.MethodBase> Targets() {
        var all = new List<System.Reflection.MethodBase>();
        foreach (var t in GenTypes.AllTypes)
            if (typeof(Window).IsAssignableFrom(t) && Foreign.Is(t) && !t.ContainsGenericParameters && AccessTools.DeclaredMethod(t, nameof(Window.ExtraOnGUI)) is { IsAbstract: false } m) all.Add(m);
        return all;
    }
    private static void Prefix(Window __instance, out Window __state) { __state = Foreign.Outside; Foreign.Outside = __instance; Foreign.Watch(__instance); }
    private static void Finalizer(Window __state) { Foreign.Outside = __state; Foreign.Watching = false; }
}

/// Mods also draw into the game's windows, or draw one anew, with patches. While such a patch runs, it is watched like a window of theirs.
internal static class Foreign_Patches {
    private static readonly HashSet<Type> small = new() { typeof(Widgets), typeof(Text), typeof(GenUI), typeof(TooltipHandler), typeof(Mouse), typeof(Verse.Sound.MouseoverSounds) }; // called all the time, and a patch there is about what is a widget anyway

    /// After all mods have started, so that their patches are there.
    internal static void Find(Harmony h) {
        var game = typeof(Window).Assembly; var done = new HashSet<System.Reflection.MethodInfo>();
        var enter = new HarmonyMethod(typeof(Foreign_Patches), nameof(Enter)); var leave = new HarmonyMethod(typeof(Foreign_Patches), nameof(Leave));
        foreach (var m in new List<System.Reflection.MethodBase>(Harmony.GetAllPatchedMethods())) {
            if (m.DeclaringType is not { } t || t.Assembly != game || small.Contains(t) || !Array.Exists(m.GetParameters(), a => a.ParameterType == typeof(Rect) || a.ParameterType == typeof(Rect).MakeByRefType())) continue;
            var info = Harmony.GetPatchInfo(m);
            foreach (var list in new[] { info.Prefixes, info.Postfixes })
                foreach (var patch in list) {
                    var by = patch.PatchMethod;
                    if (!Foreign.Is(by.DeclaringType) || by.ContainsGenericParameters || by.DeclaringType.ContainsGenericParameters || !done.Add(by)) continue;
                    try { h.Patch(by, prefix: enter, finalizer: leave); } catch (Exception e) { Log.Message("[SplitScreen] not watching " + by.DeclaringType.FullName + "." + by.Name + ": " + e.Message); }
                }
        }
    }

    private static void Enter(out bool __state) { __state = Foreign.Watching; if (Split.Cur is { Pad: not null } && Event.current.type == EventType.Repaint) Foreign.Watching = true; }
    private static void Leave(bool __state) => Foreign.Watching = __state;
}

/// The engine's own controls, below the game's widgets.
[HarmonyPatch]
internal static class Foreign_Controls {
    [HarmonyPrefix, HarmonyPatch(typeof(GUI), "ButtonImpl")]
    private static void Button(Rect position) => Nav.Record(position, Nav.Kind.Button);

    [HarmonyPrefix, HarmonyPatch(typeof(GUI), "RepeatButtonImpl")]
    private static void Repeat(Rect position) => Nav.Record(position, Nav.Kind.Button);

    [HarmonyPrefix, HarmonyPatch(typeof(GUI), "TextFieldImpl")]
    private static void Text(Rect rect, GUIStyle style) { if (style == null || style != Verse.Text.CurTextAreaReadOnlyStyle) Nav.Record(rect, Nav.Kind.Text); }

    [HarmonyPostfix, HarmonyPatch(typeof(GUI), nameof(GUI.HorizontalSlider), typeof(Rect), typeof(float), typeof(float), typeof(float))]
    private static void Across(Rect position, float leftValue, float rightValue, ref float __result) => Slide(position, leftValue, rightValue, ref __result, false);

    [HarmonyPostfix, HarmonyPatch(typeof(GUI), nameof(GUI.VerticalSlider), typeof(Rect), typeof(float), typeof(float), typeof(float))]
    private static void Upright(Rect position, float topValue, float bottomValue, ref float __result) => Slide(position, topValue, bottomValue, ref __result, true);

    private static void Slide(Rect r, float from, float to, ref float value, bool upright) {
        int by = Nav.Push(r, upright);
        if (by == 0) return;
        value = Mathf.Clamp(value + by * (to - from) / 20f, Mathf.Min(from, to), Mathf.Max(from, to));
        GUI.changed = true;
    }

    /// Lists, so that the highlight can bring into view what is further down.
    [HarmonyPrefix, HarmonyPatch(typeof(GUI), "BeginScrollViewImpl")]
    private static void List(Rect position, out (Rect port, int parent)? __state) {
        __state = null;
        if (Split.Cur is not { Pad: not null } p || Event.current.type != EventType.Repaint) return;
        __state = (Nav.OnScreen(p, position), Nav.CurrentView);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(GUI), "BeginScrollViewImpl")]
    private static void ListBegun(Rect position, (Rect port, int parent)? __state) {
        if (__state is not { } s || GUI._scrollViewDepth == 0) return;
        var v = GUI._scrollViewStates[GUI._scrollViewDepth - 1];
        Split.Cur.Nav.AddView(new Nav.View { Id = v.id, Parent = s.parent, Port = s.port, At = v.scrollPosition, Max = new Vector2(v.maxX, v.maxY), Scale = position.width > 0 ? s.port.width / position.width : 1 });
    }
}
