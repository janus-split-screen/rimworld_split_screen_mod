using System;
using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using RimWorldWaylith;
using RimWorldWaylith.Imgui;
using UnityEngine;
using Verse;
using Waylith.Rendering;
using Waylith.UnityCompat;

using static SplitScreen.Lang;

namespace SplitScreen;

/// The players, their parts of the screen, and whose turn it is.
public static class Split {
    public static readonly List<Player> Players = new();
    public static readonly Color[] Colors = { new(0.35f, 0.75f, 1f), new(1f, 0.4f, 0.8f), new(0.5f, 0.95f, 0.4f), new(0.96f, 0.96f, 0.9f) }; // nothing like fire

    public static bool Active { get; private set; }      // more than one view this frame
    public static Player Cur { get; private set; }       // whose context the game's globals hold; null: the game's own
    public static int FullW, FullH;
    public static Vector2 Origin;                        // of the current region
    private static ImGuiGuiBackend backend;
    private static UIRoot boundTo;

    private static UnityScreenState ScreenState => UnityRuntime.Current.Screen;

    // ---------------------------------------------------------------- per frame

    /// Once a frame, before anything else uses the players.
    public static void BeginFrame() {
        if (Cur != null) { Log.Error("[SplitScreen] a player's context was left open"); Switch(null); }
        FullW = ScreenState.Width; FullH = ScreenState.Height;
        Session.Tick();
        bool can = !LongEventHandler.ShouldWaitForEvent && Splittable;
        DrawTags.Reset(); Leaks.Sweep();
        if (can) { Bind(); Follow(); Layout(); foreach (var p in Players) { ViewFeature.Ensure(p); Fit(p); } }
        // What is still pressed from a shared screen doesn't count again.
        if (can && !Active) foreach (var p in Players) if (p.Own != null) { var s = p.Own.Read(); p.Before = s.Buttons | (s.LT > 0.5f ? Btn.LT : 0) | (s.RT > 0.5f ? Btn.RT : 0); p.HoldA = p.HoldX = true; }
        Active = can;
        Whole.Tick(!can && !Cutscene && (Players.Count > 0 || Verse.Current.ProgramState == ProgramState.Entry));
        if (!can) foreach (var p in Players) p.View?.Remove();
        Inputs.HideIdle();
    }

    private static bool Splittable => (Players.Count > 1 || Players.Count == 1 && Players[0].Own != null) && Verse.Current.ProgramState == ProgramState.Playing && Verse.Current.Root_Play?.uiRoot is UIRoot_Play
                   && Find.CurrentMap != null && WorldRendererUtility.DrawingMap && !WorldRendererUtility.WorldSelected && !Cutscene;

    /// The last frame of a loading screen: the game draws its interface again, and the views are there from the next one on.
    internal static bool Between => !Active && Cur == null && Splittable;

    /// A gravship takes off or lands: one picture for everybody.
    private static bool Cutscene => ModsConfig.OdysseyActive && Verse.Current.ProgramState == ProgramState.Playing && (WorldComponent_GravshipController.CutsceneInProgress || WorldComponent_GravshipController.GravshipRenderInProgess);

    /// Ties the players to the running game, anew after every load.
    private static void Bind() {
        var root = Verse.Current.Root_Play;
        bool anew = boundTo != root.uiRoot;
        boundTo = root.uiRoot;
        backend = (ImGuiGuiBackend) UnityStubs.Gui.GuiBackend.Current;
        bool any = false;
        foreach (var p in Players) if (anew || p.Ui == null) { BindPlayer(p, root); any = true; }
        if (any) Merge.Reset();
    }

    private static void BindPlayer(Player p, Root_Play root) {
        p.Wheel = null; p.Nav.InInspect = false; p.LastTarget = null; p.Steered = null;
        p.Tabs.Clear();
        p.Statics = null;
        p.Map = Find.CurrentMap;
        p.Gui = new PlayerGui(p);
        if (p.Index == 0) {
            p.Ui = (UIRoot_Play) root.uiRoot;
            p.Camera = Verse.Current.cameraInt; p.Driver = Verse.Current.cameraDriverInt;
            return;
        }
        p.Ui = new UIRoot_Play();
        var main = Verse.Current.cameraInt;
        var go = new GameObject("SplitScreenCamera" + p.Index, typeof(Camera));
        go.transform.rotation = main.transform.rotation;
        var c = p.Camera = go.GetComponent<Camera>();
        c.orthographic = true; c.clearFlags = main.clearFlags; c.allowHDR = main.allowHDR; c.backgroundColor = main.backgroundColor; c.cullingMask = main.cullingMask;
        p.Driver = go.AddComponent<CameraDriver>();
        var d = Verse.Current.cameraDriverInt;
        p.Driver.config = d.config;
        p.Driver.SetRootPosAndSize(d.rootPos, d.rootSize);
    }

    public static Player Add(IPad pad) {
        var p = new Player { Index = Players.Count, Color = System.Array.Find(Colors, c => !Players.Exists(q => q.Color == c)), Pad = pad };
        Players.Add(p);
        Seats.Add(p);
        if (!Launch.SetPlayers) Remembered();
        return p;
    }

    /// The players by their place on the screen: from left to right, then from top to bottom.
    public static readonly List<Player> Seats = new();

    /// Those who have sat here before get their order back, within the places that they have now.
    private static void Remembered() {
        var order = (Settings.Cur.seats ?? "").Split('|');
        var known = Seats.FindAll(p => Array.IndexOf(order, p.SeatKey) >= 0);
        if (known.Count < 2 || known.Exists(p => known.Exists(q => q != p && q.SeatKey == p.SeatKey))) return; // can't be told apart
        var at = known.ConvertAll(p => Seats.IndexOf(p));
        known.Sort((a, b) => Array.IndexOf(order, a.SeatKey).CompareTo(Array.IndexOf(order, b.SeatKey)));
        for (int i = 0; i < at.Count; i++) Seats[at[i]] = known[i];
    }

    public static void Swap(Player a, Player b) {
        int i = Seats.IndexOf(a), j = Seats.IndexOf(b);
        if (i < 0 || j < 0 || i == j) return;
        (Seats[i], Seats[j]) = (b, a);
        Merge.Reset();
        Shared.Toast(a, T("ChangedWith", a.Name, b.Name));
        if (Launch.SetPlayers) return; // the launcher says who sits where
        var keys = Seats.ConvertAll(p => p.SeatKey);
        foreach (var old in (Settings.Cur.seats ?? "").Split('|')) if (old.Length > 0 && !keys.Contains(old) && keys.Count < 12) keys.Add(old);
        Settings.Cur.seats = string.Join("|", keys);
        SplitScreenMod.Save();
    }

    private static void Layout() {
        int n = Players.Count;
        Seats.RemoveAll(p => !Players.Contains(p));
        foreach (var p in Players) if (!Seats.Contains(p)) Seats.Add(p);
        if (n == 1) { var one = Players[0]; one.Region = new Rect(0, 0, FullW, FullH); if (one.Pointer.Pos == Vector2.zero) one.Pointer.Pos = one.Region.size / 2f; return; }
        int hw = FullW / 2, hh = FullH / 2;
        for (int i = 0; i < n; i++) {
            Rect r = n == 2 ? new Rect(i * hw, 0, i == 0 ? hw : FullW - hw, FullH)
                : n == 3 && i == 0 ? new Rect(0, 0, hw, FullH)
                : n == 3 ? new Rect(hw, (i - 1) * hh, FullW - hw, hh)
                : new Rect(i % 2 * hw, i / 2 * hh, hw, hh);
            var p = Seats[i];
            if (p.Region.width > 0 && p.Region.size != r.size && !Merge.On) p.Pointer.Pos *= r.size / p.Region.size; // stays at the same spot of a view that gets another size
            p.Region = r;
            if (p.Pointer.Pos == Vector2.zero) p.Pointer.Pos = r.size / 2f;
            if (!Merge.On) p.Pointer.Pos = Vector2.Min(Vector2.Max(p.Pointer.Pos, Vector2.zero), r.size - Vector2.one);
        }
    }

    /// Many windows are made for a whole screen. While one is open that is larger than the player's part, all is drawn smaller.
    private static void Fit(Player p) {
        using var _ = Enter(p);
        float s = Prefs.UIScale / p.Scale, w = p.Region.width / s, h = p.Region.height / s, fit = 1;
        foreach (var o in p.Ui.windows.windows) fit = Mathf.Min(fit, FitOf(o, w, h));
        if (Mathf.Abs(fit - p.Scale) < 0.01f && p.FitFor == p.Region.size) return;
        p.Scale = fit; p.FitFor = p.Region.size;
        SetUiSize();
        foreach (var o in p.Ui.windows.windows.ToArray()) if (o is not (ImmediateWindow or FloatMenu)) Place(o);
    }

    private sealed class Size { public IntVec2 Of; }
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Window, Size> placed = new();

    internal static void Placed(Window o) => placed.GetOrCreateValue(o).Of = new IntVec2(UI.screenWidth, UI.screenHeight);
    internal static void ForgetPlaces() => placed.Clear();

    /// Tells a window its new size, unless it has been placed for that one: some place themselves, and would be moved from there.
    internal static void Place(Window o) {
        if (placed.TryGetValue(o, out var s) && s.Of == new IntVec2(UI.screenWidth, UI.screenHeight)) return;
        o.Notify_ResolutionChanged();
        Placed(o);
    }

    private const float FullHeightNeeds = 700;

    private static float FitOf(Window o, float w, float h) {
        if (o is MainTabWindow_Inspect pane) return FitOfTab(pane, w, h);
        if (o is ImmediateWindow or FloatMenu or LudeonTK.EditWindow) return 1;
        // A dialog stands in the middle, so it needs the height of the button hints below it and, with that, above it.
        var need = o is MainTabWindow t ? t.RequestedTabSize + new Vector2(0, 35) : o.InitialSize + new Vector2(8, Hints.For(Cur) ? 72 : 8);
        // Some are as tall as the screen, whatever its size, such as trading. Drawing those smaller to make them fit would make them
        // taller again, down to the smallest scale. They do with the height that the game asks of a screen.
        if (o is not MainTabWindow && need.y >= UI.screenHeight) need.y = Mathf.Min(need.y, FullHeightNeeds);
        return Mathf.Clamp(Mathf.Min(w / need.x, h / need.y), 0.5f, 1);
    }

    /// The open tab of the pane stands on top of it, and in a quarter of the screen its upper part would be outside, such as the operations of a pawn.
    private static float FitOfTab(MainTabWindow_Inspect pane, float w, float h) {
        if (pane.OpenTabType == null || !pane.AnythingSelected || pane.CurTabs is not { } tabs) return 1;
        foreach (var t in tabs) {
            if (t.GetType() != pane.OpenTabType || !t.IsVisible) continue;
            float high = t.size.y + 34f + UI.screenHeight - pane.PaneTopY;
            return Mathf.Clamp(Mathf.Min(w / (t.size.x + 4f), h / high), 0.5f, 1);
        }
        return 1;
    }

    /// Windows often measure while they open. Then they already see the size that they are going to have. Returns the scale until now.
    internal static float? FitEarly(Window o) {
        if (!Active || Cur is not { } p || p == Whole.P) return null;
        float s = Prefs.UIScale / p.Scale, before = p.Scale, fit;
        try { fit = FitOf(o, p.Region.width / s, p.Region.height / s); } catch { return null; } // not known before it is open
        if (fit > before - 0.01f) return null;
        SetScale(p, fit);
        return before;
    }

    internal static void SetScale(Player p, float scale) { p.Scale = scale; if (Cur == p) SetUiSize(); }

    /// Whoever's map is gone goes where player 1 is: to the place where the gravship lands.
    private static void Follow() {
        var to = Find.CurrentMap; var d = Verse.Current.cameraDriverInt;
        foreach (var p in Players) {
            if (p.Ui == null || p.Map != null) continue;
            using (Enter(p)) { Verse.Current.Game.CurrentMap = to; p.Driver.SetRootPosAndSize(d.rootPos, d.rootSize); }
            p.HasPlace = false;
        }
    }

    /// A map went away in the middle of a frame. The rest of it is the game's own, if that leaves nothing to see.
    internal static void MapRemoved() { if (Active && Cur == null && (Find.CurrentMap == null || !WorldRendererUtility.DrawingMap)) Active = false; }

    /// Whether the game's globals are this player's right now, also outside of any context.
    internal static bool Holds(Player p) => Players.Count > 0 && p == (Cur == null || Cur == Whole.P ? Players[0] : Cur);

    private static void SetUiSize() { UI.screenWidth = Mathf.RoundToInt(ScreenState.Width / Prefs.UIScale); UI.screenHeight = Mathf.RoundToInt(ScreenState.Height / Prefs.UIScale); }

    // ---------------------------------------------------------------- contexts

    public struct Scope : IDisposable {
        internal Player Before;
        public void Dispose() => Switch(Before);
    }

    /// Makes the game's globals this player's until the scope ends. Scopes can be nested.
    public static Scope Enter(Player p) {
        var s = new Scope { Before = Cur };
        Switch(p);
        return s;
    }

    private static void Switch(Player to) {
        if (to == Cur) return;
        var game = Verse.Current.Game;
        // Outside of any context the globals are player 1's, except for the size of the screen.
        // So they are on a shared screen.
        static Player Base(Player p) => p == null || p == Whole.P ? Players.Count > 0 ? Players[0] : null : p;
        Player from = Base(Cur), next = Base(to);
        if (from != next) {
            from.Map = Find.CurrentMap;
            var map = next.Map;
            from.WindowRects = backend.windowRectsAccum; from.ObscuringRects = backend.obscuringWindowRects;
            StaticSwap.Save(from);
            Verse.Current.rootInt.uiRoot = next.Ui;
            Verse.Current.cameraInt = next.Camera;
            Verse.Current.cameraDriverInt = next.Driver;
            game.currentMapIndex = (sbyte) (map == null ? -1 : game.maps.IndexOf(map));
            backend.windowRectsAccum = next.WindowRects; backend.obscuringWindowRects = next.ObscuringRects;
            StaticSwap.Load(next);
        }
        Cur = to;
        int w = to == null ? FullW : (int) to.Region.width, h = to == null ? FullH : (int) to.Region.height;
        Origin = to?.Region.position ?? Vector2.zero;
        ScreenState.Width = w; ScreenState.Height = h;
        SetUiSize();
        ForgetView();
        DrawTags.Mark(to);
    }

    /// What the game works out once a frame from the view, which is another one now.
    internal static void ForgetView() {
        CameraDriver.lastViewRectGetFrame = -1;
        CellRenderer.lastCameraUpdateFrame = -1;
        SectionLayer_SunShadows.frame = -1;
        SilhouetteUtility.lastCachedAlphaFrame = -1;
    }

    public static Player OwnerOf(CameraDriver d) {
        foreach (var p in Players) if (p.Driver == d) return p;
        return null;
    }
}

/// Remembers whose context each draw was submitted in. Draws get rising order numbers, so ranges are enough.
public static class DrawTags {
    private static readonly List<(long order, byte players)> marks = new();
    private static readonly List<byte> tags = new();
    private const byte Everyone = 255; // otherwise a bit for each player

    private static bool resolved;

    public static void Reset() { marks.Clear(); resolved = false; }

    public static void Mark(Player p) => marks.Add((MeshDrawSubmission.nextSubmissionOrder, p == null || p.Index < 0 ? Everyone : (byte) (1 << p.Index)));

    /// For all who look at this map.
    public static void Mark(Map map) {
        int who = 0;
        foreach (var p in Split.Players) if (p.Map == map) who |= 1 << p.Index;
        marks.Add((MeshDrawSubmission.nextSubmissionOrder, (byte) who));
    }

    /// Call when the frame's commands have been sorted by their order.
    public static void Resolve() {
        if (resolved) return;
        resolved = true;
        tags.Clear();
        int m = -1;
        foreach (var c in MeshDrawSubmission.Commands) {
            while (m + 1 < marks.Count && marks[m + 1].order <= c.Order) m++;
            tags.Add(m < 0 ? Everyone : marks[m].players);
        }
    }

    public static bool IsFor(int command, int player) => command >= tags.Count || (tags[command] & 1 << player) != 0;
}
