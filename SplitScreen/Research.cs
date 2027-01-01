using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

using static SplitScreen.Lang;

namespace SplitScreen;

/// Research trees of other mods: a picture larger than the window, which the mouse drags, and zooms with its wheel. For a controller the
/// highlight goes from project to project over the whole tree and the picture follows, the right stick moves the picture, LT and RT zoom, and
/// Y goes between the tree and the buttons around it.
public static class Research {
    /// What a player last saw of a tree, in pixels of their region.
    private sealed class Tree {
        public Trees Kind;
        public Window Window;
        public int Frame = -9;
        public Rect Room;                                       // where it is seen
        public readonly List<Rect> Covered = new();             // by buttons and panels
        public readonly List<(object node, Rect rect)> Nodes = new(); // all of them, also far outside of the window
        public object Left;                                     // the project that Y went to the buttons from
        public object Wanted;                                   // the highlight is on the way there
        public Vector2 Glide;                                   // how far the picture still has to go for that
        public Rect? Action;                                    // "Start research" or the like
        public bool Free(Vector2 at) { if (!Room.Contains(at)) return false; foreach (var c in Covered) if (c.Contains(at)) return false; return true; }
        public Rect? At(object node) { foreach (var n in Nodes) if (n.node == node) return n.rect; return null; }
    }

    /// How a mod's tree is drawn and moved.
    internal abstract class Trees {
        /// Moves the picture by so many pixels.
        public abstract void Pan(Window w, Vector2 by);
        /// With Shift, a project is added to what is queued, and replaces it otherwise.
        public virtual bool ShiftAdds => false;
    }

    private static readonly ConditionalWeakTable<Player, Tree> trees = new();
    private static readonly ConditionalWeakTable<object, Cache> caches = new();
    private sealed class Cache { public int Count = -1; public float At; public readonly List<(object node, Rect rect)> Nodes = new(); }

    private static Tree Of(Player p, Window w) => w != null && trees.TryGetValue(p, out var t) && t.Window == w && Time.frameCount - t.Frame <= 2 && t.Nodes.Count > 0 ? t : null;

    // ---------------------------------------------------------------- what is drawn

    /// The nodes of a tree with their places in it, looked up again once a second.
    internal static List<(object node, Rect rect)> Look(object graph, IList nodes, Func<object, Rect?> place) {
        var c = caches.GetOrCreateValue(graph);
        if (c.Count == nodes.Count && Time.realtimeSinceStartup - c.At < 1f) return c.Nodes;
        c.Count = nodes.Count; c.At = Time.realtimeSinceStartup; c.Nodes.Clear();
        foreach (var n in nodes) if (place(n) is { } r) c.Nodes.Add((n, r));
        return c.Nodes;
    }

    /// While the tree is drawn: where its projects are. "to" and "scale" lead from the tree to the coordinates that are drawn in now.
    internal static void Drawn(Trees kind, Window w, Rect room, List<Rect> covered, List<(object node, Rect rect)> nodes, Vector2 to, float scale, bool record) {
        if (Split.Cur is not { Pad: not null } p || Event.current.type != EventType.Repaint) return;
        var t = trees.GetOrCreateValue(p);
        if (t.Window != w) { t.Wanted = t.Left = null; t.Action = null; }
        t.Kind = kind; t.Window = w; t.Frame = Time.frameCount; t.Room = room;
        t.Covered.Clear(); if (covered != null) t.Covered.AddRange(covered);
        t.Nodes.Clear();
        Rect a = Nav.OnScreen(p, new Rect(to.x, to.y, scale * 100, scale * 100)); // the same for all of them
        float per = a.width / 100f;
        foreach (var (node, r) in nodes) {
            var at = new Rect(a.x + r.x * per, a.y + r.y * per, r.width * per, r.height * per);
            t.Nodes.Add((node, at));
            if (record && t.Free(at.center)) Nav.Record(new Rect(to.x + r.x * scale, to.y + r.y * scale, r.width * scale, r.height * scale), Nav.Kind.Button);
        }
        if (t.Wanted == null) return;
        if (t.At(t.Wanted) is { } goal) { p.Nav.FocusOn(goal); p.Pointer.Pos = goal.center; } else t.Wanted = null;
    }

    internal static void SetAction(Rect rect) { if (Split.Cur is { Pad: not null } p && Event.current.type == EventType.Repaint && trees.TryGetValue(p, out var t)) t.Action ??= Nav.OnScreen(p, rect); }
    internal static void NoAction() { if (Split.Cur is { Pad: not null } p && Event.current.type == EventType.Repaint && trees.TryGetValue(p, out var t)) t.Action = null; }

    // ---------------------------------------------------------------- the controller

    internal static bool Is(Player p, Window w) => Of(p, w) != null;

    /// The highlight is being moved here, not by what is nearest.
    internal static bool Holds(Player p, Window w) => Of(p, w)?.Wanted != null;

    /// Where the highlight starts: in the middle of the tree.
    internal static Rect? Start(Player p, Window w) {
        if (Of(p, w) is not { } t) return null;
        Rect? best = null; float score = float.MaxValue;
        foreach (var (_, r) in t.Nodes) { float d = (r.center - t.Room.center).sqrMagnitude; if (d < score && t.Free(r.center)) { score = d; best = r; } }
        return best;
    }

    /// "slack": how far off the highlight can be, as it is a frame behind while the picture moves.
    private static int NodeAt(Tree t, Player p, float slack = 4) {
        if (t.Wanted != null) return t.Nodes.FindIndex(n => n.node == t.Wanted);
        if (p.Nav.Focus is not { } f || !t.Free(f.center)) return -1;
        int best = -1; float score = slack * slack;
        for (int i = 0; i < t.Nodes.Count; i++) {
            var r = t.Nodes[i].rect; // only a part of it is seen at the edge, so not by its middle
            float d = new Vector2(Mathf.Max(r.xMin - f.center.x, f.center.x - r.xMax, 0), Mathf.Max(r.yMin - f.center.y, f.center.y - r.yMax, 0)).sqrMagnitude;
            if (d < score) { score = d; best = i; }
        }
        return best;
    }

    /// From a project to the next one in a direction, wherever that is. False when there is none, or the highlight isn't in the tree.
    internal static bool Go(Player p, Window w, Vector2 dir) {
        if (Of(p, w) is not { } t) return false;
        if (NodeAt(t, p) is not (>= 0 and var at)) return Bring(p, t);
        var from = t.Nodes[at].rect; int best = -1; float score = float.MaxValue;
        for (int i = 0; i < t.Nodes.Count; i++) {
            if (i == at) continue;
            var r = t.Nodes[i].rect; Vector2 d = r.center - from.center;
            float along = Vector2.Dot(d, dir), side = Mathf.Abs(dir.x != 0 ? d.y : d.x);
            if (along < 3f || side > along * 2f && side > (dir.x != 0 ? from.height : from.width)) continue;
            bool overlap = dir.x != 0 ? r.yMin < from.yMax - 2 && r.yMax > from.yMin + 2 : r.xMin < from.xMax - 2 && r.xMax > from.xMin + 2;
            float s = along + (overlap ? side * 0.2f : side * 2f + from.height);
            if (s < score) { score = s; best = i; }
        }
        if (best >= 0) ToNode(t, best);
        else { // past the end of the tree come the buttons
            Rect? button = null;
            foreach (var i in p.Nav.Items) {
                if (i.Window != w || !i.Visible || t.Free(i.Rect.center)) continue;
                Vector2 d = i.Rect.center - from.center; float along = Vector2.Dot(d, dir), side = Mathf.Abs(dir.x != 0 ? d.y : d.x);
                if (along < 3f || dir.x != 0 && side > along * 3f) continue;
                if (along + side * 2f < score) { score = along + side * 2f; button = i.Rect; }
            }
            if (button is not { } b) return false;
            t.Left = t.Nodes[at].node; t.Wanted = null; p.Nav.FocusOn(b);
        }
        SoundDefOf.Mouseover_Standard.PlayOneShotOnCamera();
        return true;
    }

    private static Rect Inner(Rect r) => new(r.x + r.width * 0.12f, r.y + r.height * 0.12f, r.width * 0.76f, r.height * 0.76f);

    private static void Nearest(Player p, Tree t, Vector2 at) {
        var room = Inner(Open(t)); float score = float.MaxValue; Rect? best = null;
        foreach (var (_, r) in t.Nodes) { float d = (r.center - at).sqrMagnitude; if (d < score && room.Contains(r.center) && t.Free(r.center)) { score = d; best = r; } }
        if (best is { } b) p.Nav.FocusOn(b);
    }

    /// When the picture was moved to where there are no projects: back to the nearest one.
    private static bool Bring(Player p, Tree t) {
        if (Start(p, t.Window) != null) return false;
        int best = -1; float score = float.MaxValue;
        for (int i = 0; i < t.Nodes.Count; i++) { float d = (t.Nodes[i].rect.center - t.Room.center).sqrMagnitude; if (d < score) { score = d; best = i; } }
        if (best < 0) return false;
        ToNode(t, best);
        return true;
    }

    /// Goes to a project, and brings it to where it can be seen well.
    private static void ToNode(Tree t, int i) {
        var r = t.Nodes[i].rect; t.Wanted = t.Nodes[i].node; t.Glide = default;
        var room = Open(t); float mx = Mathf.Min(room.width * 0.12f, 160), my = Mathf.Min(room.height * 0.12f, 110);
        static float By(float low, float high, float from, float to) => high - low >= to - from ? (from + to - low - high) / 2 : low < from ? from - low : high > to ? to - high : 0;
        t.Glide = new Vector2(By(r.xMin, r.xMax, room.xMin + mx, room.xMax - mx), By(r.yMin, r.yMax, room.yMin + my, room.yMax - my));
    }

    /// The largest part that no panel covers: they lie along the edges.
    private static Rect Open(Tree t) {
        var r = t.Room;
        foreach (var c in t.Covered) {
            if (c.width > t.Room.width * 0.4f && c.height < t.Room.height * 0.4f) { if (c.center.y < t.Room.center.y) r.yMin = Mathf.Max(r.yMin, c.yMax); else r.yMax = Mathf.Min(r.yMax, c.yMin); }
            else if (c.height > t.Room.height * 0.4f && c.width < t.Room.width * 0.6f) { if (c.center.x < t.Room.center.x) r.xMin = Mathf.Max(r.xMin, c.xMax); else r.xMax = Mathf.Min(r.xMax, c.xMin); }
        }
        return r.width > 100 && r.height > 100 ? r : t.Room;
    }

    /// Takes the right stick, LT, RT and Y in such a window, with the highlight and with the free cursor.
    internal static void Drive(Player p, Window w, ref PadState s, ref Btn pressed, float dt) {
        if (Of(p, w) is not { } t) return;
        if (t.Wanted != null) {
            float part = 1 - Mathf.Exp(-16f * dt); var by = t.Glide.sqrMagnitude < 4f ? t.Glide : t.Glide * part;
            if (by != Vector2.zero) t.Kind.Pan(w, by);
            t.Glide -= by;
            if (t.Glide == Vector2.zero) t.Wanted = null;
        }
        var stick = Pads.Shape(s.Right);
        if (stick != Vector2.zero) {
            var by = new Vector2(-stick.x, stick.y) * (1.1f * Settings.Cur.panSpeed * p.Region.height * dt);
            bool inTree = p.FreeIn != w && NodeAt(t, p, 8 + by.magnitude * 3) >= 0;
            t.Wanted = null; t.Kind.Pan(w, by);
            // The highlight goes along until it gets to the edge, and then on to another project.
            if (inTree && p.Nav.Focus is { } f && Open(t) is var o && (!Inner(o).Contains(f.center) || !t.Free(f.center + by * 3))) Nearest(p, t, new Vector2(Mathf.Clamp(f.center.x, Inner(o).xMin, Inner(o).xMax), Mathf.Clamp(f.center.y, Inner(o).yMin, Inner(o).yMax)));
        }
        s.Right = default;
        float zoom = s.RT - s.LT;
        if (Mathf.Abs(zoom) > 0.05f) {
            t.Wanted = null;
            if (!t.Free(p.Pointer.Pos)) p.Pointer.Pos = Open(t).center;
            p.Pointer.Scroll = new Vector2(0, zoom * 9f * dt);
        }
        if ((pressed & Btn.Y) != 0 && p.FreeIn != w) Between(p, t);
        pressed &= ~(Btn.LT | Btn.RT | Btn.Y);
    }

    /// From the tree to the buttons and back.
    private static void Between(Player p, Tree t) {
        t.Wanted = null;
        int at0 = NodeAt(t, p);
        if (at0 < 0) {
            var back = t.Left == null ? null : t.At(t.Left); // to the project that they came from
            if (back is not { } b || !t.Free(b.center)) back = Start(p, t.Window);
            if (back is { } go) p.Nav.FocusOn(go); else Bring(p, t);
        }
        else {
            Rect? to = t.Action;
            if (to == null) {
                float score = float.MaxValue;
                foreach (var i in p.Nav.Items) {
                    float at = i.Rect.y * 4 + i.Rect.x + (i.Kind == Nav.Kind.Text ? 1e5f : 0);
                    if (i.Window == t.Window && i.Visible && !t.Free(i.Rect.center) && at < score) { score = at; to = i.Rect; }
                }
            }
            if (to == null) return;
            t.Left = t.Nodes[at0].node; p.Nav.FocusOn(to.Value);
        }
        SoundDefOf.Mouseover_Standard.PlayOneShotOnCamera();
    }

    internal static void Hints(Player p, Window w, Action<string, Btn[]> add) {
        if (Of(p, w) is not { } t) return;
        if (p.FreeIn != w) add(T(NodeAt(t, p) >= 0 ? "ToButtons" : "ToTree"), new[] { Btn.Y });
        if (t.Kind.ShiftAdds) add(T("HoldAddQueue"), new[] { Btn.LS });
        add(T("Zoom"), new[] { Btn.LT, Btn.RT });
    }

    internal static Rect Shown(Rect r) => Nav.OnScreen(Split.Cur, r);
}

/// Yet Another Research Tree. It draws its projects itself, and doesn't look for the mouse on them while that is on one of its buttons.
[HarmonyPatch]
internal static class Research_Yart {
    private sealed class Yart : Research.Trees {
        public override void Pan(Window w, Vector2 by) { gliding.SetValue(w, false); scroll.SetValue(w, (Vector2) scroll.GetValue(w) + by / Prefs.UIScale); }
    }

    private static readonly Type type = AccessTools.TypeByName("YART.MainTabWindow_YART"), node = AccessTools.TypeByName("YART.Data.ResearchNode");
    private static readonly FieldInfo scroll = Field("scrollPosition"), gliding = Field("scrollAnimating"), canvas = Field("canvasRect"), covered = Field("interactionExcludeRects");
    private static readonly MethodInfo draw = Method("DrawSubGraph");
    private static readonly PropertyInfo rect = Property("Rect"), dummy = Property("IsDummy"), hidden = Property("IsHidden");
    private static readonly Yart kind = new();
    private static readonly List<Rect> over = new();
    private static PropertyInfo nodes;

    private static FieldInfo Field(string n) => type == null ? null : AccessTools.Field(type, n);
    private static MethodInfo Method(string n) => type == null ? null : AccessTools.Method(type, n);
    private static PropertyInfo Property(string n) => node == null ? null : AccessTools.Property(node, n);

    private static bool Prepare() => scroll?.FieldType == typeof(Vector2) && gliding != null && canvas?.FieldType == typeof(Rect) && covered?.FieldType == typeof(List<Rect>) && rect != null && dummy != null && hidden != null
                                     && draw?.GetParameters() is { Length: 3 } a && a[1].ParameterType == typeof(Vector2) && a[2].ParameterType == typeof(float) && (nodes = AccessTools.Property(a[0].ParameterType, "Nodes")) != null;
    private static MethodBase TargetMethod() => draw;

    private static void Prefix(object __instance, object __0, Vector2 __1, float __2) {
        if (Split.Cur is not { Pad: not null } || Event.current.type != EventType.Repaint) return;
        over.Clear(); foreach (var r in (List<Rect>) covered.GetValue(__instance)) over.Add(Research.Shown(r));
        var all = Research.Look(__0, (IList) nodes.GetValue(__0), n => (bool) dummy.GetValue(n) || (bool) hidden.GetValue(n) ? null : (Rect) rect.GetValue(n));
        Research.Drawn(kind, (Window) __instance, Research.Shown((Rect) canvas.GetValue(__instance)), over, all, __1, __2, true);
    }
}

/// The button in its panel that queues the project, or stops it: Y goes there.
[HarmonyPatch]
internal static class Research_YartPanel {
    private static readonly Type type = AccessTools.TypeByName("YART.MainTabWindow_YART");
    private static readonly MethodInfo frame = Method("DrawFrame"), actions = Method("DrawResearchActionButtons"), button = Method("DrawPanelButton");
    private static bool inside;
    private static MethodInfo Method(string n) => type == null ? null : AccessTools.Method(type, n);
    private static bool Prepare() => frame != null && actions != null && button?.GetParameters() is { Length: 4 } a && a[0].ParameterType == typeof(Rect) && a[3].ParameterType == typeof(bool);
    private static IEnumerable<MethodBase> TargetMethods() => new MethodBase[] { frame, actions, button };
    private static void Prefix(MethodBase __originalMethod, object[] __args) {
        if (__originalMethod == frame) Research.NoAction();
        else if (__originalMethod == actions) inside = true;
        else if (inside && (bool) __args[3]) Research.SetAction((Rect) __args[0]);
    }
    private static void Finalizer(MethodBase __originalMethod) { if (__originalMethod == actions) inside = false; }
}

/// Research Tree and its forks that kept its names.
[HarmonyPatch]
internal static class Research_Fluffy {
    private sealed class Fluffy : Research.Trees {
        public override bool ShiftAdds => true;
        public override void Pan(Window w, Vector2 by) => scroll.SetValue(null, Vector2.Max(Vector2.zero, (Vector2) scroll.GetValue(null) - by * ((float) zoom.GetValue(w) / Prefs.UIScale)));
    }

    private static readonly Type type = AccessTools.TypeByName("FluffyResearchTree.MainTabWindow_ResearchTree"), tree = AccessTools.TypeByName("FluffyResearchTree.Tree"), node = AccessTools.TypeByName("FluffyResearchTree.ResearchNode");
    private static readonly FieldInfo scroll = type == null ? null : AccessTools.Field(type, "_scrollPosition");
    private static readonly PropertyInfo zoom = type == null ? null : AccessTools.Property(type, "ZoomLevel"), instance = type == null ? null : AccessTools.Property(type, "Instance");
    private static readonly PropertyInfo nodes = tree == null ? null : AccessTools.Property(tree, "Nodes"), rect = node == null ? null : AccessTools.Property(node, "Rect"), visible = node == null ? null : AccessTools.Property(node, "IsVisible");
    private static readonly MethodInfo draw = tree == null ? null : AccessTools.Method(tree, "Draw", new[] { typeof(Rect) });
    private static readonly Fluffy kind = new();

    private static bool Prepare() => scroll is { IsStatic: true } && scroll.FieldType == typeof(Vector2) && zoom?.PropertyType == typeof(float) && instance != null && nodes != null && rect?.PropertyType == typeof(Rect) && visible != null && draw != null;
    private static MethodBase TargetMethod() => draw;

    /// Everybody has their own place in the tree, and their own window, which it knows by a static field.
    internal static void PerPlayer(Action<FieldInfo> keep) {
        if (!Prepare()) return;
        keep(scroll);
        if (AccessTools.Field(type, "<Instance>k__BackingField") is { } f) keep(f);
    }

    private static void Prefix(Rect __0) {
        if (Split.Cur is not { Pad: not null } || Event.current.type != EventType.Repaint || instance.GetValue(null) is not Window w || nodes.GetValue(null) is not IList list) return;
        var all = Research.Look(list, list, n => node.IsInstanceOfType(n) && (bool) visible.GetValue(n) ? (Rect) rect.GetValue(n) : null);
        Research.Drawn(kind, w, Research.Shown(__0), null, all, Vector2.zero, 1, false);
    }
}

/// Research Tree measures its window once. When somebody joins or leaves that has to be done again; by itself it would build the whole tree
/// anew, over and over with several players (see Frame_NoNewSize).
[HarmonyPatch]
internal static class Research_FluffySize {
    private sealed class Size { public Vector3 For; }
    private static readonly ConditionalWeakTable<Window, Size> sizes = new();
    private static readonly Type type = AccessTools.TypeByName("FluffyResearchTree.MainTabWindow_ResearchTree");
    private static readonly MethodInfo measure = type == null ? null : AccessTools.Method(type, "setRects"), contents = type == null ? null : AccessTools.Method(type, "DoWindowContents");
    private static readonly FieldInfo outer = type == null ? null : AccessTools.Field(type, "ViewRectDirty"), inner = type == null ? null : AccessTools.Field(type, "ViewRectInnerDirty");
    private static bool Prepare() => contents != null && measure?.GetParameters().Length == 0 && outer?.FieldType == typeof(bool) && inner?.FieldType == typeof(bool);
    private static MethodBase TargetMethod() => contents;
    private static void Prefix(Window __instance) {
        if (Event.current.type != EventType.Layout) return;
        var now = new Vector3(Screen.width, Screen.height, Prefs.UIScale); var s = sizes.GetOrCreateValue(__instance);
        if (s.For == now) return;
        s.For = now; measure.Invoke(__instance, null); outer.SetValue(__instance, true); inner.SetValue(__instance, true);
    }
}
