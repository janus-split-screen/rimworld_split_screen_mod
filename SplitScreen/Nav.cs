using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using RimWorldWaylith.Imgui;
using UnityEngine;
using UnityStubs.Gui;
using Verse;
using Verse.Sound;

namespace SplitScreen;

/// Moves a highlight between everything that can be pressed in a controller player's windows. What that is comes from watching
/// the game draw its widgets, so windows of DLCs and other mods work too. The player's pointer sits on the highlighted widget,
/// so tooltips and clicks are the game's own.
public sealed class Nav(Player player) {
    public enum Kind { Button, Slider, Text, Cell, End }

    public struct Item {
        public Rect Rect, Clip;     // pixels in the region
        public Window Window;
        public Kind Kind;
        public bool Gizmo;
        public bool Found;          // in the architect's menu, what its search has found
        public float Value, Step;   // sliders: 0..1
        public int Id;              // of one end of a range or a plain slider, which is moved with Adjust
        public int View;            // the list that it is in, 0: none
        public bool Soft;           // only looks at the mouse, see Foreign
        public bool Upright;        // a slider that goes up and down
        public bool Info;           // in a window of the game: only has something to read when it is pointed at
        public bool Count;          // changes how many of something are traded or taken along
        public bool First;          // what a mod's introduction asks for
        public bool Tab;            // one of the tabs of the pane about the selection
        public bool Visible => Clip.Contains(Rect.center);
    }

    /// A list that can be scrolled.
    public struct View {
        public int Id, Parent;
        public Rect Port;           // where it is seen, pixels in the region
        public Vector2 At, Max;     // how far it is scrolled, in units of its content
        public float Scale;
        /// Without the bars.
        public Rect Inside => new(Port.x, Port.y, Port.width - (Max.y > 0 ? 16 * Scale : 0), Port.height - (Max.x > 0 ? 16 * Scale : 0));
    }

    private Dictionary<int, View> views = new(), buildingViews = new();
    private List<Item> building = new();
    public List<Item> Items = new();
    public readonly List<TabRecord> Tabs = new();
    private readonly List<(Rect at, TabRecord tab)> buildingTabs = new();
    public bool InInspect;          // the highlight is in the pane about the selection
    public Rect? Focus;             // the highlighted widget
    public Kind FocusKind;
    private Rect focusClip;         // the list that it is in
    internal bool Scrolling;        // with the stick, right now
    internal Rect? Wide;            // a list that goes sideways, such as the research tree
    private float value, step, pushed = -1; // of the highlighted slider, and its value when it was last moved
    private int push, pushWait, pushes;     // a push of a slider that hasn't changed its value yet: which way, see Nudge
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Window, object> places = new(); // where the highlight was in a window
    private Window lastWindow; private bool lastGizmos;
    private int scrollTarget = -1, scrollTries, fresh;
    internal static int InGizmo, InFound;
    private int toFound;            // passes in which to look for what was found, to put the highlight there
    internal static Window Owner;                   // whose tabs are being drawn
    internal static int InFirst;                    // the introduction of a mod is being drawn
    internal static int InCount;                    // the controls for how many are being drawn
    internal Dictionary<int, Window> Parts = new(); // windows without a name that belong to a pane or another window
    private Dictionary<int, Window> partsBefore = new();
    private int focusId, focusView; private bool focusUpright;
    private (Window window, Window over) chosen;    // another open window that the highlight has gone to
    private readonly HashSet<Window> behind = new(); private bool hadTool; // stay open while a tool from them is used
    private (int id, int dir) adjust;
    private (int id, Vector2 dir, float value, int wait) end; // a push of one end of a range, see PassOn
    private Type lastTab;                           // that was opened about a selection

    // ---------------------------------------------------------------- what there is

    public void BeginPass() {
        building.Clear(); buildingTabs.Clear(); buildingViews.Clear(); Wide = null;
        (Parts, partsBefore) = (partsBefore, Parts); Parts.Clear(); // some are drawn before the window that asks for them
        Foreign.Begin();
    }

    public void EndPass() {
        Foreign.End(building, buildingViews);
        (Items, building) = (building, Items);
        (views, buildingViews) = (buildingViews, views);
        // As they are on the screen: the selected one is drawn last, and there can be several rows.
        buildingTabs.Sort((a, b) => Mathf.Abs(a.at.center.y - b.at.center.y) > a.at.height * 0.5f ? a.at.y.CompareTo(b.at.y) : a.at.x.CompareTo(b.at.x));
        Tabs.Clear(); foreach (var (_, tab) in buildingTabs) Tabs.Add(tab);
    }

    internal Window PartOf(int id) => Parts.TryGetValue(id, out var w) || partsBefore.TryGetValue(id, out w) ? w : null;
    internal static int CurrentView => GUI._scrollViewDepth > 0 ? GUI._scrollViewStates[GUI._scrollViewDepth - 1].id : 0;
    internal void AddView(View v) => buildingViews[v.Id] = v;

    internal static Rect OnScreen(Player p, Rect rect) {
        var b = (ImGuiGuiBackend) GuiBackend.Current; var o = p.Region.position;
        Vector2 min = b.GuiToDevicePoint(rect.min) - o, max = b.GuiToDevicePoint(rect.max) - o;
        return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
    }

    public static void Record(Rect rect, Kind kind, float value = 0, float step = 0.05f, int id = 0, bool upright = false) {
        if (Make(rect, kind, value, step, id) is not { } it) return;
        it.Upright = upright;
        // The game's widgets are made of the engine's, so most come twice.
        var all = Split.Cur.Nav.building;
        for (int i = all.Count - 1; i >= 0 && i >= all.Count - 2; i--) {
            var o = all[i];
            if (o.Window == it.Window && Mathf.Abs(o.Rect.x - it.Rect.x) + Mathf.Abs(o.Rect.y - it.Rect.y) + Mathf.Abs(o.Rect.xMax - it.Rect.xMax) + Mathf.Abs(o.Rect.yMax - it.Rect.yMax) < 2f) { if (kind == Kind.Text && o.Kind == Kind.Button) all[i] = it; return; }
        }
        all.Add(it);
    }

    internal static Item? Make(Rect rect, Kind kind, float value = 0, float step = 0.05f, int id = 0) {
        if (Split.Cur is not { Pad: not null } p || Event.current.type != EventType.Repaint || !GUI.enabled || rect.width < 4 || rect.height < 4) return null;
        var b = (ImGuiGuiBackend) GuiBackend.Current;
        var o = p.Region.position;
        Vector2 min = b.GuiToDevicePoint(rect.min) - o, max = b.GuiToDevicePoint(rect.max) - o;
        var clip = new Rect(0, 0, p.Region.width, p.Region.height);
        if (b.hitClipStack.Count > 0) { var c = b.hitClipStack.Peek(); clip = Rect.MinMaxRect(c.X - o.x, c.Y - o.y, c.Z - o.x, c.W - o.y); }
        var window = Owner ?? Find.WindowStack.currentlyDrawnWindow;
        window = Foreign.OwnerOf(p, window ?? Foreign.Outside);
        // Some are wider than the list or window that they are in. What can be seen of them counts.
        if (min.x < clip.xMax - 10 && max.x > clip.xMin + 10 && (CurrentView == 0 || GUI._scrollViewStates[GUI._scrollViewDepth - 1].maxX <= 0)) { min.x = Mathf.Max(min.x, clip.xMin); max.x = Mathf.Min(max.x, clip.xMax); }
        return new Item { Rect = Rect.MinMaxRect(min.x, min.y, max.x, max.y), Clip = clip, Kind = kind, Window = window, Gizmo = InGizmo > 0, Found = InFound > 0, Value = value, Step = step, Id = id, View = CurrentView, Count = InCount > 0, First = InFirst > 0, Tab = Owner != null };
    }

    internal static void RecordWide(Rect rect) {
        if (Split.Cur is not { Pad: not null } p || Event.current.type != EventType.Repaint) return;
        var b = (ImGuiGuiBackend) GuiBackend.Current; var o = p.Region.position;
        Vector2 min = b.GuiToDevicePoint(rect.min) - o, max = b.GuiToDevicePoint(rect.max) - o;
        p.Nav.Wide = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
    }

    internal static void RecordTab(TabRecord t, Rect rect) {
        if (Split.Cur is { Pad: not null } p && Event.current.type == EventType.Repaint) p.Nav.buildingTabs.Add((OnScreen(p, rect), t));
    }

    /// The window that the highlight is for, or null when the map has the controls.
    public Window Target() {
        if (player == Whole.P) return TopDialog(false) ?? (InInspect && Whole.World && Find.WorldSelector.AnyObjectOrTileSelected ? Find.WindowStack.WindowOfType<RimWorld.Planet.WorldInspectPane>() : null);
        var ui = player.Ui;
        bool tool = ui.mapUI.designatorManager.SelectedDesignator != null || ui.mapUI.targeter.IsTargeting;
        // A palette that has given its player a tool leaves them the map, and is there again when the tool is put away.
        if (!tool) behind.Clear();
        else if (!hadTool) foreach (var w in Find.WindowStack.windows) if (w is { layer: WindowLayer.Dialog, absorbInputAroundWindow: false, forcePause: false } and not (FloatMenu or ImmediateWindow)) behind.Add(w);
        hadTool = tool;
        if (tool) return TopDialog(true);
        return TopDialog(false) ?? (InInspect && ui.mapUI.selector.NumSelected > 0 ? ui.windows.WindowOfType<MainTabWindow_Inspect>() : null);
    }

    /// The one in front, unless the highlight has gone to another one since.
    private Window TopDialog(bool overTool) {
        var top = Topmost(overTool);
        if (chosen.window == null) return top;
        if (top == chosen.over && top != null && !overTool && Beside(chosen.window)) return chosen.window;
        chosen = default;
        return top;
    }

    /// Whether a window can be used beside others.
    private static bool Beside(Window w) => w is not (null or ImmediateWindow or FloatMenu or MainTabWindow_Inspect or RimWorld.Planet.WorldInspectPane or LudeonTK.EditWindow) && (w is MainTabWindow || w.layer != WindowLayer.GameUI) && Find.WindowStack.windows.Contains(w) && Find.WindowStack.GetsInput(w);

    private Window Topmost(bool overTool) {
        var w = Find.WindowStack.windows;
        for (int i = w.Count - 1; i >= 0; i--) {
            if (w[i] is ImmediateWindow or MainTabWindow_Inspect or RimWorld.Planet.WorldInspectPane or LudeonTK.EditWindow) continue;
            if (w[i] is MainTabWindow) { if (!overTool) return w[i]; continue; }
            if (Furniture(w[i])) continue;
            // Nothing to see: some mods run code in one. But others draw next to themselves.
            if ((w[i].windowRect.width < 8 || w[i].windowRect.height < 8) && w[i] is not Page && !Items.Exists(x => x.Window == w[i])) continue;
            if (overTool && behind.Contains(w[i])) continue;
            if (w[i] is FloatMenu || w[i].absorbInputAroundWindow || w[i].forcePause || w[i].layer is WindowLayer.Dialog or WindowLayer.Super or WindowLayer.SubSuper) return w[i];
        }
        return null;
    }

    /// Lies beside the map for as long as it wants, and there is no way to close it. The cursor gets at it like at the rest of the screen.
    private static bool Furniture(Window w) => w is { closeOnCancel: false, doCloseX: false, doCloseButton: false, closeOnClickedOutside: false, absorbInputAroundWindow: false, forcePause: false, preventCameraMotion: false } and not (FloatMenu or Page) && !OwnCancel(w);
    private static bool OwnCancel(Window w) => AccessTools.Method(w.GetType(), nameof(Window.OnCancelKeyPressed)).DeclaringType != typeof(Window);

    private bool ForGizmos(Window w) => w is MainTabWindow_Architect a && a.selectedDesPanel != null;
    private bool Mine(in Item i, Window w, bool gizmos) => gizmos ? i.Gizmo : i.Window == w || i.Gizmo && w is IInspectPane || w is Page_SelectStartingSite && i.Window is null or RimWorld.Planet.WorldInspectPane;

    // ---------------------------------------------------------------- moving

    private Vector2 led; private bool untouched; private float scale; // nothing pressed yet in this window

    /// Once the menu has been drawn with what the search has found.
    internal void ToFound() => toFound = 30;

    /// Keeps the highlight on a widget of this window, also when it moves or goes away.
    public void Settle(Window w) {
        bool gizmos = ForGizmos(w);
        if (w != lastWindow || gizmos != lastGizmos) {
            if (lastWindow != null && !lastGizmos && Focus is { } was) places.AddOrUpdate(lastWindow, was);
            lastWindow = w; lastGizmos = gizmos; scrollTarget = -1;
            Focus = w != null && !gizmos && places.TryGetValue(w, out var old) ? (Rect) old : null; // back from a menu
            untouched = Focus == null;
        }
        int first = w != null ? Items.FindIndex(i => i.First && i.Window == w && i.Visible) : -1;
        var lead = first >= 0 ? Items[first].Rect.center : default;
        if (first >= 0 && (lead - led).sqrMagnitude > 9f) { Focus = null; scrollTarget = -1; }
        led = lead;
        if (untouched && scale != player.Scale) Focus = null; // the window has just been fitted into the view, start over in it
        scale = player.Scale;
        if (fresh > 0) { fresh--; scrollTarget = -1; Focus = null; return; } // what is in the new tab comes first
        if (scrollTarget >= 0) { ScrollOn(w, gizmos); return; }
        if (toFound > 0 && gizmos) {
            toFound--;
            // The first in reading order, of those that can be seen if there are any.
            int at = -1;
            for (int i = 0; i < Items.Count; i++)
                if (Items[i] is { Found: true } it && Mine(it, w, gizmos) && (at < 0 || (it.Visible ? 0 : 1, it.Rect.y, it.Rect.x).CompareTo((Items[at].Visible ? 0 : 1, Items[at].Rect.y, Items[at].Rect.x)) < 0)) at = i;
            if (at >= 0) {
                toFound = 0; untouched = false;
                if (Items[at].Visible) Put(Items[at]); else if (!Reveal(Items[at])) { scrollTarget = at; scrollTries = 60; ScrollOn(w, gizmos); }
                return;
            }
        }
        if (Research.Holds(player, w)) return;
        Focus ??= Research.Start(player, w);
        int best = -1; float score = float.MaxValue; bool same = false;
        var open = Focus == null && w is IInspectPane about ? OpenTab(about) : null;
        for (int i = 0; i < Items.Count; i++) {
            var it = Items[i];
            if (!Mine(it, w, gizmos) || !it.Visible) continue;
            // At first the topmost, then whatever is nearest to where it was.
            float s = Focus is { } f ? (it.Rect.center - f.center).sqrMagnitude + Mathf.Abs(it.Rect.width - f.width) * 0.5f + (focusCount ? Beside(it, f) : 0) : it.Rect.y * 4f + it.Rect.x + (it.Kind == Kind.Text ? 4000f : 0) + (it.Soft ? 3000f : 0) - (it.Count && it.Kind == Kind.Button ? 9000f - FromField(it) * 1.5f : 0) - (it.First ? 20000f : 0) + (w is IInspectPane && (it.Gizmo || it.Rect.width < 20) ? 4000f : 0) + (w is Page_SelectStartingSite ? -it.Rect.x - 40f * it.Rect.y + 40f * Mathf.Abs(it.Rect.x - 0.586f * Split.FullW) : 0); // not into a text field, and on the planet to "Next"
            // What has been scrolled away is followed by its neighbour in the same list, not by something beside the list.
            bool here = Focus != null && Mathf.Abs(it.Clip.x - focusClip.x) + Mathf.Abs(it.Clip.y - focusClip.y) + Mathf.Abs(it.Clip.xMax - focusClip.xMax) + Mathf.Abs(it.Clip.yMax - focusClip.yMax) < 4f;
            if (Focus != null && !here) s += 1e8f;
            if (focusId != 0 && it.Id == focusId && Focus != null) s = -1;
            if (open is { } o && o.Contains(it.Rect.center / Prefs.UIScale)) s -= it.Rect.x + 1; // before the other tabs
            if (s < score) { score = s; best = i; same = here; }
        }
        if (Scrolling && Focus != null && !same && focusClip.Contains(player.Pointer.Pos)) return; // a gap in the list: go on
        if (best >= 0) Put(Items[best]); else Focus = null;
        Nudge();
        PassOn();
    }

    private void Put(in Item it) {
        bool same = Focus is { } f && (f.center - it.Rect.center).sqrMagnitude < 1f && it.Kind == FocusKind;
        Focus = it.Rect; focusClip = it.Clip; FocusKind = it.Kind; focusId = it.Id; focusView = it.View; focusUpright = it.Upright; focusCount = it.Count && it.Kind == Kind.Button; value = it.Value; step = it.Step;
        if (!same) pushed = -1;
        if (it.Kind == Kind.Slider && it.Id == 0) { if (!same) player.Pointer.Pos = new Vector2(Mathf.Lerp(it.Rect.xMin + 6, it.Rect.xMax - 6, it.Value), it.Rect.center.y); }
        else player.Pointer.Pos = Spot(it);
    }

    /// Where to press it. In the middle of an entry there can be a small button of its own, such as the one with information about a plant.
    private Vector2 Spot(in Item it) {
        var at = it.Rect.center;
        foreach (var o in Items) {
            if (o.Window != it.Window || o.Soft || !o.Rect.Contains(at) || o.Rect.width > it.Rect.width * 0.7f || !it.Rect.Contains(o.Rect.center)) continue;
            float left = o.Rect.xMin - it.Rect.xMin, right = it.Rect.xMax - o.Rect.xMax;
            return new Vector2(left >= right ? it.Rect.xMin + left / 2 : o.Rect.xMax + right / 2, at.y);
        }
        return at;
    }

    /// Some sliders have only a few values, and one step of the pointer still rounds to the same one. Then it goes on until the
    /// value changes, or the bar ends: one push always does something.
    private void Nudge() {
        if (push == 0) return;
        if (Focus is not { } f || FocusKind != Kind.Slider || focusId != 0 || value != pushed) { push = 0; return; }
        if (--pushWait > 0) return; // the slider has to be drawn with the click, and its value told
        float left = f.xMin + 6, right = f.xMax - 6, x = player.Pointer.Pos.x;
        if (pushes-- <= 0 || (push > 0 ? x >= right : x <= left)) { push = 0; return; }
        player.Pointer.Pos = new Vector2(Mathf.Clamp(x + push * step * (right - left), left, right), f.center.y);
        player.Pointer.TapSlider();
        pushWait = 4;
    }

    /// Left and right change a range. At an end that can't go further, the same push goes on to what is beside it, or there would
    /// be no way past a range. Only a push of its own does that, not one that is held.
    private void PassOn() {
        if (end.wait == 0 || --end.wait > 0) return; // the range has to be drawn again to show what came of the push
        if (Focus != null && FocusKind == Kind.End && focusId == end.id && value == end.value) Move(lastWindow, end.dir, past: true);
    }

    public void Move(Window w, Vector2 dir, bool past = false) {  // y down
        if (Focus is not { } from) return;
        end = default;
        untouched = false;
        bool gizmos = ForGizmos(w);
        if (Research.Go(player, w, dir)) return;
        if (FocusKind == Kind.Slider && focusId != 0) { // a plain one is told how far
            if ((focusUpright ? dir.y : dir.x) is not 0 and var by) { adjust = (focusId, (int) by); return; }
        } else if (FocusKind == Kind.Slider && dir.x != 0) {
            // From its value, or on from the pointer if the last push was too short for this slider.
            float at = pushed == value ? Mathf.InverseLerp(from.xMin + 6, from.xMax - 6, player.Pointer.Pos.x) : value;
            pushed = value;
            player.Pointer.Pos = new Vector2(Mathf.Lerp(from.xMin + 6, from.xMax - 6, at + dir.x * step), from.center.y);
            player.Pointer.TapSlider();
            push = (int) dir.x; pushWait = 4; pushes = 20;
            return;
        }
        if (FocusKind == Kind.End) {
            if (dir.x != 0 && !past) {
                adjust = (focusId, (int) dir.x);
                if (!player.Repeating) end = (focusId, dir, value, 4);
                return;
            }
            // The other end of the range is below this one, whatever it looks like.
            int other = Items.FindIndex(i => i.Kind == Kind.End && i.Visible && i.Id == (dir.y > 0 ? focusId + 1 : focusId - 1) && (focusId % 2 == 0) == dir.y > 0);
            if (dir.y != 0 && other >= 0) { Put(Items[other]); RimWorld.SoundDefOf.Mouseover_Standard.PlayOneShotOnCamera(); return; }
        }
        int best = !gizmos && NextCount(w, from, dir) is >= 0 and var count ? count : Next(w, from, dir, gizmos);
        if (focusCount && dir.x != 0 && best >= 0 && Mathf.Abs(Items[best].Rect.center.y - from.center.y) > from.height / 2) return; // the end of the row
        // Into a range from above at its lower end, from below at its upper one. From the left at its upper end and from the right
        // at its lower one: those are the far ones, and where they are at their limit the next push goes on past the range.
        if (best >= 0 && Items[best] is { Kind: Kind.End } handle && (dir.y != 0 ? (handle.Id % 2 == 1) == dir.y > 0 : (handle.Id % 2 == 1) != dir.x > 0)) {
            int other = Items.FindIndex(i => i.Kind == Kind.End && i.Id == (handle.Id ^ 1) && Mathf.Abs(i.Rect.y - handle.Rect.y) < (dir.y != 0 ? 300 : 2));
            if (other >= 0) best = other;
        }
        // A list may have more that isn't drawn yet. That comes before what is below or above the list.
        if (!gizmos && (best < 0 || dir.y != 0 && focusView != 0 && Items[best].View != focusView) && More(dir)) return;
        if (best < 0 && !gizmos && ToWindowBeside(w, from, dir)) return;
        if (best < 0) { if (dir.y != 0 && !gizmos && !Foreign.Is(w)) player.Pointer.Scroll = new Vector2(0, -dir.y * 2f); return; }
        if (Items[best].Visible) { Put(Items[best]); RimWorld.SoundDefOf.Mouseover_Standard.PlayOneShotOnCamera(); }
        else if (!Reveal(Items[best])) { scrollTarget = best; scrollTries = 60; ScrollOn(w, gizmos); }
    }

    /// From one row of a trade to the next, also when the same button isn't in both, and to the right on to the next such button.
    /// To the left it stops only where there is something to press. From there everything between can be read as well.
    private int NextCount(Window w, Rect from, Vector2 dir) {
        int at = Items.FindIndex(i => i.Count && i.Window == w && (i.Rect.center - from.center).sqrMagnitude < 2f);
        if (at < 0) return -1;
        int best = -1; float score = float.MaxValue;
        for (int i = 0; i < Items.Count; i++) {
            var it = Items[i];
            if (it.Window != w || !(it.Count || dir.x < 0 && !it.Soft)) continue;
            Vector2 d = it.Rect.center - from.center; float s;
            if (dir.x != 0) {
                if (d.x * dir.x < 3f || Mathf.Abs(d.y) > from.height / 2) continue;
                s = Mathf.Abs(d.x);
            } else {
                if (it.View != focusView || d.y * dir.y < 8f) continue;
                s = Mathf.Round(d.y * dir.y / 8f) * 1e4f + Mathf.Abs(d.x) + (it.Kind != Items[at].Kind ? 2000f : 0);
            }
            if (s < score) { score = s; best = i; }
        }
        return best;
    }

    private bool focusCount;

    /// "All of it" goes away when it has been pressed: then on in the same row, and not in the text field.
    private static float Beside(in Item it, Rect f) => Mathf.Abs(it.Rect.center.y - f.center.y) * 5000f + (it.Kind == Kind.Text ? 1e5f : 0);

    /// "One more" is next to the number, "all of it" is further away.
    private float FromField(in Item it) {
        float d = 300;
        foreach (var o in Items) if (o.Count && o.Kind == Kind.Text && o.Window == it.Window && Mathf.Abs(o.Rect.center.y - it.Rect.center.y) < 8) d = Mathf.Min(d, Mathf.Abs(o.Rect.center.x - it.Rect.center.x));
        return d * 3;
    }

    private Vector2 heldAt;
    private int asked, keyboardBefore; private float heldSince; private Window askedIn;

    /// Whether a text field has the keyboard since A was pressed, however it was made.
    internal bool WantsText(bool pressed) {
        if (pressed) { asked = 5; askedIn = lastWindow; keyboardBefore = GUIUtility.keyboardControl; return false; }
        if (asked == 0) return false;
        asked--;
        if (!UnityStubs.Internal.TextFocus.CapturesText || GUIUtility.keyboardControl == keyboardBefore) return false;
        asked = 0;
        return askedIn == lastWindow; // not when a window with a text field has opened
    }

    /// Holding A on "more" or "less" goes on, faster and faster.
    internal void HoldCount(bool a) {
        if (!a || Focus is not { } f || !Items.Exists(i => i.Count && i.Kind == Kind.Button && (i.Rect.center - f.center).sqrMagnitude < 2f)) { heldSince = 0; return; }
        float now = Time.unscaledTime;
        if (heldSince == 0) { heldSince = now; heldAt = f.center; countAt = now + 0.45f; return; }
        if (now < countAt || (f.center - heldAt).sqrMagnitude > 2f) return; // not on another button that has come instead
        countAt = now + Mathf.Lerp(0.12f, 0.03f, (now - heldSince) / 4f);
        again = true;
    }
    private float countAt; internal bool again;

    /// What is next to something in a direction, -1: nothing.
    public int Next(Window w, Rect from, Vector2 dir, bool gizmos) {
        int best = -1; float score = float.MaxValue;
        for (int i = 0; i < Items.Count; i++) {
            var it = Items[i];
            if (!Mine(it, w, gizmos)) continue;
            Vector2 d = it.Rect.center - from.center;
            float along = Vector2.Dot(d, dir), side = Mathf.Abs(dir.x != 0 ? d.y : d.x);
            if (along < 3f) continue;
            bool overlap = dir.x != 0 ? it.Rect.yMin < from.yMax - 2 && it.Rect.yMax > from.yMin + 2 : it.Rect.xMin < from.xMax - 2 && it.Rect.xMax > from.xMin + 2;
            if (dir.x != 0 && !overlap && side > along * 3f) continue; // that is above or below, not beside
            float s = along + (overlap ? side * 0.2f : side * 2.5f + 40f);
            if (s < score) { score = s; best = i; }
        }
        return best;
    }

    /// Scrolls the lists around something so that it can be seen, without the mouse wheel, which means zoom to some windows.
    private bool Reveal(in Item it) {
        const float margin = 6; var r = it.Rect; bool any = false;
        for (int id = it.View, n = 0; id != 0 && n < 8 && views.TryGetValue(id, out var v); id = v.Parent, n++) {
            var port = v.Inside; Vector2 by = default;
            if (r.yMax + margin > port.yMax) by.y = Mathf.Min(r.yMax + margin - port.yMax, r.yMin - port.yMin); else if (r.yMin - margin < port.yMin) by.y = r.yMin - margin - port.yMin;
            if (r.xMax > port.xMax) by.x = Mathf.Min(r.xMax + margin - port.xMax, r.xMin - port.xMin); else if (r.xMin < port.xMin) by.x = r.xMin - margin - port.xMin;
            if (ScrollBy(v, by / v.Scale) is not { } moved || moved == Vector2.zero) continue;
            r.position -= moved * v.Scale; any = true;
        }
        if (!any) return false;
        Focus = r; focusClip = it.Clip; FocusKind = it.Kind; focusId = it.Id; focusView = it.View; // Settle finds it there
        SoundDefOf.Mouseover_Standard.PlayOneShotOnCamera();
        return true;
    }

    /// Gives how far it went. The engine takes it when the list is drawn next.
    private static Vector2? ScrollBy(in View v, Vector2 by) {
        var to = new Vector2(Mathf.Clamp(v.At.x + by.x, 0, v.Max.x), Mathf.Clamp(v.At.y + by.y, 0, v.Max.y));
        if ((to - v.At).sqrMagnitude < 0.25f) return null;
        GUI._pendingScroll[v.Id] = to;
        return to - v.At;
    }

    /// On in the list, if there is more that way. The highlight stays where it is on the screen, and so gets to the next.
    private bool More(Vector2 dir) {
        for (int id = focusView, n = 0; id != 0 && n < 8 && views.TryGetValue(id, out var v); id = v.Parent, n++) {
            float room = dir.x > 0 ? v.Max.x - v.At.x : dir.x < 0 ? v.At.x : dir.y > 0 ? v.Max.y - v.At.y : v.At.y;
            if (room < 24) continue;
            float size = (dir.x != 0 ? Focus.Value.width : Focus.Value.height) / v.Scale;
            return ScrollBy(v, dir * Mathf.Clamp(size, 40, 120)) != null;
        }
        return false;
    }

    private bool ToWindowBeside(Window w, Rect from, Vector2 dir) {
        int best = -1; float score = float.MaxValue, s = Prefs.UIScale;
        for (int i = 0; i < Items.Count; i++) {
            var it = Items[i];
            if (it.Window == w || !it.Visible || it.Gizmo || !Beside(it.Window)) continue;
            Vector2 d = it.Rect.center - from.center; float along = Vector2.Dot(d, dir), side = Mathf.Abs(dir.x != 0 ? d.y : d.x);
            if (along < 3f || along + side * 0.7f >= score || Foreign.OwnerOf(player, Find.WindowStack.GetWindowAt(it.Rect.center / s)) != it.Window) continue;
            score = along + side * 0.7f; best = i;
        }
        if (best < 0) return false;
        places.AddOrUpdate(w, from);
        chosen = (Items[best].Window, Topmost(false));
        lastWindow = chosen.window; lastGizmos = false; scrollTarget = -1;
        Put(Items[best]); SoundDefOf.Mouseover_Standard.PlayOneShotOnCamera();
        return true;
    }

    /// Whether there is a list with more in it than can be seen: under a point, or anywhere.
    internal bool CanScroll(Vector2? at) { foreach (var v in views.Values) if ((v.Max.x > 1 || v.Max.y > 1) && (at is not { } a || v.Port.Contains(a))) return true; return false; }

    /// The middle of the largest list that has more below or above.
    internal Vector2? ListMiddle() {
        Vector2? at = null; float most = 0;
        foreach (var v in views.Values) if (v.Max.y > 1 && v.Port.width * v.Port.height > most) { most = v.Port.width * v.Port.height; at = v.Port.center; }
        return at;
    }

    /// Whether the highlight has nothing to go to.
    internal bool Nothing(Window w) { bool gizmos = ForGizmos(w); return !Items.Exists(i => i.Visible && Mine(i, w, gizmos)); }

    /// Back from the free cursor, to what is nearest.
    internal void FocusOn(Rect r) { FocusNear(r.center); Focus = r; }
    internal void FocusNear(Vector2 at) { Focus = new Rect(at.x - 10, at.y - 10, 20, 20); focusId = 0; focusClip = default; scrollTarget = -1; fresh = 0; lastWindow = Target(); lastGizmos = ForGizmos(lastWindow); }

    private void ScrollOn(Window w, bool gizmos) {
        if (scrollTarget >= Items.Count || scrollTries-- <= 0 || !Mine(Items[scrollTarget], w, gizmos)) { scrollTarget = -1; return; }
        var it = Items[scrollTarget];
        if (it.Visible) { scrollTarget = -1; Put(it); return; }
        player.Pointer.Pos = it.Clip.center;
        player.Pointer.Scroll = it.Rect.center.y > it.Clip.yMax ? new Vector2(0, -1f) : it.Rect.center.y < it.Clip.yMin ? new Vector2(0, 1f) : new Vector2(it.Rect.center.x > it.Clip.xMax ? -1f : 1f, 0);
    }

    /// The tabs inside of a window.
    public void InnerTab(int step) {
        int at = Tabs.FindIndex(t => t.Selected);
        if (at < 0 || Tabs.Count < 2) return;
        Tabs[(at + step + Tabs.Count) % Tabs.Count].clickedAction?.Invoke();
        Focus = null; SoundDefOf.RowTabSelect.PlayOneShotOnCamera();
    }

    public static List<MainButtonDef> MainTabs() => Wheels.MainButtons().FindAll(d => d.tabWindowClass != null);

    internal static bool Skipped(MainButtonDef d) => Array.IndexOf(Settings.Cur.tabsSkipped.Split('|'), d.defName) >= 0;

    /// Those of tabs that aren't there right now, such as of a mod that is off, are kept.
    internal static void Skip(MainButtonDef d, bool skip) {
        var all = new HashSet<string>(Settings.Cur.tabsSkipped.Split('|', StringSplitOptions.RemoveEmptyEntries));
        if (skip) all.Add(d.defName); else all.Remove(d.defName);
        Settings.Cur.tabsSkipped = string.Join("|", all);
    }

    /// Those that LB and RB go through from one of them, which is among them even if it was opened another way.
    public static List<MainButtonDef> Cycle(MainButtonDef from) => MainTabs().FindAll(d => d == from || !Skipped(d));

    /// To the neighbouring main tab. Other windows only have tabs inside.
    public void Tab(Window w, int step) {
        if (w is IInspectPane about) { PaneTab(about, step); return; }
        if (w is Page_SelectStartingSite) { if (Find.WindowStack.WindowOfType<RimWorld.Planet.WorldInspectPane>() is { } tile) PaneTab(tile, step); return; }
        if (w is not MainTabWindow tab) { InnerTab(step); return; }
        var defs = Cycle(tab.def);
        int i = defs.IndexOf(tab.def);
        if (i >= 0 && defs.Count > 1) Find.MainTabsRoot.SetCurrentTab(defs[(i + step + defs.Count) % defs.Count]);
    }

    public void Back(Window w) {
        if (w is IInspectPane pane) { pane.CloseOpenTab(); InInspect = false; return; }
        if (w is MainTabWindow_Architect a && a.selectedDesPanel != null) { a.selectedDesPanel = null; return; }
        if (w is MainTabWindow) { Find.MainTabsRoot.EscapeCurrentTab(); return; }
        if (w is FloatMenu) { Find.WindowStack.TryRemove(w); return; }
        // Some windows are only to be closed with their cross or button.
        if (w is { closeOnCancel: false } and ({ doCloseX: true } or { doCloseButton: true } or { closeOnClickedOutside: true }) && !OwnCancel(w)) { w.Close(); return; }
        player.Gui.Keys.Enqueue((KeyCode.Escape, '\0'));
    }

    // ---------------------------------------------------------------- the pane about the selection

    /// As they are on the screen, from left to right.
    public static List<InspectTabBase> PaneTabs(IInspectPane pane) {
        var tabs = new List<InspectTabBase>();
        if (pane.AnythingSelected && pane.CurTabs is { } all) foreach (var t in all) if (t.IsVisible && !t.Hidden) tabs.Insert(0, t);
        return tabs;
    }

    public static Rect? OpenTab(IInspectPane pane) {
        var tabs = PaneTabs(pane); int at = tabs.FindIndex(t => t.GetType() == pane.OpenTabType);
        if (at < 0) return null;
        // where they are drawn, for mods have other sizes
        float s = Prefs.UIScale, middle = (pane.PaneTopY - 15f) * s;
        var row = Split.Cur?.Nav.Items.FindAll(i => i.Window == pane && i.Tab && !i.Gizmo && Mathf.Abs(i.Rect.center.y - middle) < 4f * s && Mathf.Abs(i.Rect.height - 30f * s) < 4f * s);
        if (row != null && row.Count == tabs.Count) { row.Sort((a, b) => a.Rect.x.CompareTo(b.Rect.x)); var r = row[at].Rect; return new Rect(r.x / s, r.y / s, r.width / s, r.height / s); }
        return new Rect(InspectPaneUtility.PaneWidthFor(pane) - 72f * (tabs.Count - at), pane.PaneTopY - 30f, 72f, 30f);
    }

    /// Into the pane, with the tab that was looked at last, or the first.
    public void Inspect(IInspectPane pane) {
        if (pane == null) return;
        InInspect = true; fresh = 4;
        var tabs = PaneTabs(pane);
        if (tabs.Count > 0 && !tabs.Exists(t => t.GetType() == pane.OpenTabType)) OpenPaneTab(pane, tabs.Find(t => t.GetType() == lastTab) ?? tabs[^1]);
    }

    private void PaneTab(IInspectPane pane, int step) {
        var tabs = PaneTabs(pane);
        if (tabs.Count == 0) return;
        int at = tabs.FindIndex(t => t.GetType() == pane.OpenTabType);
        OpenPaneTab(pane, tabs[at < 0 ? tabs.Count - 1 : (at + step + tabs.Count) % tabs.Count]);
    }

    private void OpenPaneTab(IInspectPane pane, InspectTabBase tab) {
        tab.OnOpen(); pane.OpenTabType = lastTab = tab.GetType(); fresh = 4;
        SoundDefOf.TabOpen.PlayOneShotOnCamera();
    }

    /// Somebody else, and the same tab about them.
    public void NextPerson(IInspectPane pane) {
        if (pane.OpenTabType != null) lastTab = pane.OpenTabType;
        Pads.CycleColonist(1);
        Inspect(pane);
    }

    /// Where a tab can be scrolled when the highlight is outside of it.
    public Vector2? TabMiddle() {
        foreach (var w in Find.WindowStack.windows) if (w is ImmediateWindow && PartOf(w.ID) is IInspectPane) {
            var r = w.windowRect; float s = Prefs.UIScale;
            return Focus is { } f && r.Contains(f.center / s) ? null : r.center * s;
        }
        return null;
    }

    // ---------------------------------------------------------------- ranges

    /// One end of a range. Gives the steps that its player wants it to move.
    /// The value is how far along it is, not a number where it has no limit to stop at.
    internal static int End(int id, Rect handle, float value = float.NaN) {
        if (Split.Cur is not { Pad: not null } p) return 0;
        Record(handle, Kind.End, value, id: id);
        if (p.Nav.adjust.id != id || p.Nav.adjust.dir == 0) return 0;
        int dir = p.Nav.adjust.dir; p.Nav.adjust = default;
        SoundDefOf.DragSlider.PlayOneShotOnCamera();
        return dir;
    }

    /// A plain slider of the engine. Gives the steps that its player wants it to move.
    internal static int Push(Rect rect, bool upright) {
        if (Split.Cur is not { Pad: not null } p) return 0;
        var at = OnScreen(p, rect);
        int id = HashCode.Combine(Mathf.RoundToInt(at.x), Mathf.RoundToInt(at.y), Mathf.RoundToInt(at.width), Mathf.RoundToInt(at.height)) | 1;
        Record(rect, Kind.Slider, id: id, upright: upright);
        if (p.Nav.adjust.id != id || p.Nav.adjust.dir == 0) return 0;
        int dir = p.Nav.adjust.dir; p.Nav.adjust = default;
        SoundDefOf.DragSlider.PlayOneShotOnCamera();
        return dir;
    }

    internal static (int low, int high) Ends(Rect rect, int id, float low, float high) {
        float x = rect.x + 8, w = rect.width - 16, y = rect.yMax - 16; id = (id & 0x3fffffff) * 2;
        // at the very ends they stick out of the window
        return (End(id, new Rect(Mathf.Max(x + w * low - 16, rect.x + 1), y, 16, 16), low), End(id + 1, new Rect(Mathf.Min(x + w * high, rect.xMax - 17), y, 16, 16), high));
    }
}

/// What the game draws about a selection is a pane, a row of tabs, and windows without a name.
[HarmonyPatch]
internal static class Nav_Pane {
    // before mods that draw the tabs in their own way
    [HarmonyPrefix, HarmonyPriority(Priority.First), HarmonyPatch(typeof(InspectPaneUtility), "DoTabs")]
    private static void Tabs(IInspectPane pane) => Nav.Owner = pane as Window;
    [HarmonyFinalizer, HarmonyPatch(typeof(InspectPaneUtility), "DoTabs")]
    private static void TabsDone() => Nav.Owner = null;

    [HarmonyPrefix, HarmonyPatch(typeof(WindowStack), nameof(WindowStack.ImmediateWindow))]
    private static void Part(int ID) {
        if (Split.Cur is not { Pad: not null } p || Event.current.type != EventType.Repaint) return;
        var by = Nav.Owner ?? Foreign.OwnerOf(p, Find.WindowStack.currentlyDrawnWindow) ?? Foreign.Outside;
        if (by is not (null or ImmediateWindow)) p.Nav.Parts[-Math.Abs(ID)] = by;
    }
}

/// RimHUD has an introduction that has to be gone through. The highlight goes to where it goes on.
[HarmonyPatch]
internal static class Nav_First {
    private static readonly System.Type type = AccessTools.TypeByName("RimHUD.Engine.Tutorial+Presentation+Stages");
    private static bool Prepare() => type != null;
    private static IEnumerable<System.Reflection.MethodBase> TargetMethods() {
        foreach (string name in new[] { "DoInspectPane", "DoDialogConfigEarly" })
            if (type != null && AccessTools.Method(type, name) is { } m) yield return m;
    }
    private static void Prefix(object[] __args) {
        Nav.InFirst++;
        if (__args.Length > 0 && __args[0] is Rect pane && !Mouse.IsOver(pane)) Nav.Record(pane, Nav.Kind.Button); // it waits for the mouse to be on the pane
    }
    private static void Finalizer() => Nav.InFirst--;
}

/// Messages lie on top of the windows and would take the press that is meant for what is under them, so they make way for the highlight.
[HarmonyPatch(typeof(Message), nameof(Message.Draw))]
internal static class Nav_Message {
    private static bool Prefix(Message __instance, int xOffset, int yOffset) =>
        !(Split.Cur is { Pad: not null, Free: false } p && p.Nav.Focus != null && __instance.CalculateRect(xOffset, yOffset).ExpandedBy(4).Contains(UI.MousePositionOnUIInverted) && p.Nav.Target() != null);
}

/// How many to trade or to take along.
[HarmonyPatch(typeof(TransferableUIUtility), nameof(TransferableUIUtility.DoCountAdjustInterface))]
internal static class Nav_Count {
    [HarmonyPriority(Priority.First)] private static void Prefix() => Nav.InCount++;
    private static void Finalizer() => Nav.InCount--;
}

/// Widgets that only look for the mouse button themselves.
[HarmonyPatch]
internal static class Nav_Widgets {
    [HarmonyPrefix, HarmonyPatch(typeof(Widgets), nameof(Widgets.FloatRange))]
    private static void Floats(Rect rect, int id, ref FloatRange range, float min, float max, float gap, float roundTo) {
        if (max <= min) return;
        var (low, high) = Nav.Ends(rect, id, Mathf.InverseLerp(min, max, range.min), Mathf.InverseLerp(min, max, range.max));
        float step = Mathf.Max(roundTo, (max - min) / 20f);
        if (low != 0) { range.min = Mathf.Clamp(range.min + low * step, min, max - gap); range.max = Mathf.Max(range.max, range.min + gap); }
        if (high != 0) { range.max = Mathf.Clamp(range.max + high * step, min + gap, max); range.min = Mathf.Min(range.min, range.max - gap); }
    }

    [HarmonyPrefix, HarmonyPatch(typeof(Widgets), nameof(Widgets.IntRange))]
    private static void Ints(Rect rect, int id, ref IntRange range, int min, int max, int minWidth) {
        if (max <= min) return;
        var (low, high) = Nav.Ends(rect, id, Mathf.InverseLerp(min, max, range.min), Mathf.InverseLerp(min, max, range.max));
        int step = Mathf.Max(1, (max - min) / 40);
        if (low != 0) { range.min = Mathf.Clamp(range.min + low * step, min, max - minWidth); range.max = Mathf.Max(range.max, range.min + minWidth); }
        if (high != 0) { range.max = Mathf.Clamp(range.max + high * step, min + minWidth, max); range.min = Mathf.Min(range.min, range.max - minWidth); }
    }

    [HarmonyPrefix, HarmonyPatch(typeof(Widgets), nameof(Widgets.QualityRange))]
    private static void Qualities(Rect rect, int id, ref QualityRange range) {
        int top = QualityUtility.QualityCount - 1;
        var (low, high) = Nav.Ends(rect, id, (float) (int) range.min / top, (float) (int) range.max / top);
        if (low != 0) { range.min = (QualityCategory) Mathf.Clamp((int) range.min + low, 0, top); if (range.max < range.min) range.max = range.min; }
        if (high != 0) { range.max = (QualityCategory) Mathf.Clamp((int) range.max + high, 0, top); if (range.min > range.max) range.min = range.max; }
    }

    /// Left and right turn the colour, and one further down make it stronger or weaker.
    [HarmonyPrefix, HarmonyPatch(typeof(Widgets), nameof(Widgets.HSVColorWheel))]
    private static void Colour(Rect rect, ref Color color) {
        const int id = 0x2c01 * 2;
        int hue = Nav.End(id, new Rect(rect.x, rect.y, rect.width, rect.height / 2)), strength = Nav.End(id + 1, new Rect(rect.x, rect.center.y, rect.width, rect.height / 2));
        if (hue == 0 && strength == 0) return;
        Color.RGBToHSV(color, out float h, out float s, out float v);
        color = Color.HSVToRGB(Mathf.Repeat(h + hue / 36f, 1f), Mathf.Clamp(s + strength * 0.05f, 0.01f, 1f), v);
    }

    [HarmonyPrefix, HarmonyPatch(typeof(Widgets), nameof(Widgets.DraggableBar))]
    private static void Bar(Rect barRect, float targetValue, int increments) => Nav.Record(barRect, Nav.Kind.Slider, targetValue, 1f / Mathf.Max(1, increments));

    [HarmonyPrefix, HarmonyPatch(typeof(AreaAllowedGUI), "DoAreaSelector")]
    private static void Area(Rect rect) => Nav.Record(rect.ContractedBy(1f), Nav.Kind.Button);

    [HarmonyPrefix, HarmonyPatch(typeof(DragAndDropWidget), nameof(DragAndDropWidget.Draggable))]
    private static void Portrait(Rect rect) => Nav.Record(rect, Nav.Kind.Button);

    // What a caravan carries: hold A, and move to somebody.
    [HarmonyPrefix, HarmonyPatch(typeof(RimWorld.Planet.WITab_Caravan_Gear), "DoInventoryRow", typeof(Rect), typeof(Thing))]
    private static void Carried(Rect rect) => Nav.Record(new Rect(rect.x, rect.y, rect.width - 24, rect.height), Nav.Kind.Button);
    [HarmonyPrefix, HarmonyPatch(typeof(RimWorld.Planet.WITab_Caravan_Gear), "DoEquippedGear")]
    private static void Worn(float curX) => Nav.Record(new Rect(curX, 4f, 32f, 32f), Nav.Kind.Button);
}

[HarmonyPatch]
internal static class Nav_Record {
    [HarmonyPrefix, HarmonyPatch(typeof(Widgets), nameof(Widgets.ButtonInvisible))]
    private static void Button(Rect butRect) => Nav.Record(butRect, Nav.Kind.Button);

    [HarmonyPrefix, HarmonyPatch(typeof(Widgets), nameof(Widgets.ButtonInvisibleDraggable))]
    private static void Draggable(Rect butRect) => Nav.Record(butRect, Nav.Kind.Button);

    [HarmonyPrefix, HarmonyPatch(typeof(Widgets), nameof(Widgets.TextField), typeof(Rect), typeof(string))]
    private static void Text(Rect rect) => Nav.Record(rect, Nav.Kind.Text);

    [HarmonyPrefix, HarmonyPatch(typeof(Widgets), nameof(Widgets.TextArea))]
    private static void Area(Rect rect, bool readOnly) { if (!readOnly) Nav.Record(rect, Nav.Kind.Text); }

    [HarmonyPrefix, HarmonyPatch(typeof(Widgets), nameof(Widgets.HorizontalSlider), typeof(Rect), typeof(float), typeof(float), typeof(float), typeof(bool), typeof(string), typeof(string), typeof(string), typeof(float))]
    private static void Slider(Rect rect, float value, float min, float max, bool middleAlignment, string label, float roundTo) {
        // The game draws one with a label, or in the middle, lower than where it is told to. A click above it does nothing.
        if (middleAlignment || !label.NullOrEmpty()) {
            rect.y += Mathf.Round((rect.height - 10f) / 2f) + (label.NullOrEmpty() ? 0f : 5f);
            rect.height = Mathf.Min(rect.height, 16f); // the bar itself, which some small windows only just have room for
        }
        Nav.Record(rect, Nav.Kind.Slider, Mathf.InverseLerp(min, max, value), roundTo > 0 && max > min ? Mathf.Clamp(roundTo / (max - min), 0.02f, 1f) : 0.05f);
    }

    /// Lists that are sorted by dragging only look for the mouse button themselves.
    [HarmonyPrefix, HarmonyPatch(typeof(ReorderableWidget), nameof(ReorderableWidget.Reorderable))]
    private static void Entry(Rect rect) => Nav.Record(rect, Nav.Kind.Button);

    [HarmonyPrefix, HarmonyPatch(typeof(WidgetsWork), nameof(WidgetsWork.DrawWorkBoxFor))]
    private static void Work(float x, float y) { if (Find.PlaySettings.useWorkPriorities) Nav.Record(new Rect(x, y, 25f, 25f), Nav.Kind.Cell); }

    [HarmonyPrefix, HarmonyPatch(typeof(PawnColumnWorker_Timetable), "DoTimeAssignment")]
    private static void Hour(Rect rect) => Nav.Record(rect, Nav.Kind.Cell);

    [HarmonyPrefix, HarmonyPatch(typeof(TabRecord), nameof(TabRecord.Draw))]
    private static void Tab(TabRecord __instance, Rect rect) => Nav.RecordTab(__instance, rect);

    /// Makes it plain which one is open.
    [HarmonyPostfix, HarmonyPatch(typeof(TabRecord), nameof(TabRecord.Draw))]
    private static void TabDrawn(TabRecord __instance, Rect rect) {
        if (Split.Cur is not { Pad: not null } p || !__instance.Selected || Event.current.type != EventType.Repaint) return;
        var before = GUI.color;
        GUI.color = p.Color with { a = 0.28f }; GUI.DrawTexture(new Rect(rect.x + 10, rect.y + 2, rect.width - 20, rect.height - 2), BaseContent.WhiteTex);
        GUI.color = p.Color; GUI.DrawTexture(new Rect(rect.x + 10, rect.y, rect.width - 20, 3), BaseContent.WhiteTex);
        GUI.color = before;
    }
}
