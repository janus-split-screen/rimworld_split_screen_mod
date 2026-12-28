using System.Linq;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using RimWorldWaylith;
using RimWorldWaylith.Imgui;
using UnityEngine;
using Verse;
using Waylith.UnityCompat;

namespace SplitScreen;

/// Screens that all players share: the main menu, starting a colony and the planet. The controller that was used last has them,
/// until somebody touches the mouse or the keyboard.
public static class Whole {
    private sealed class AnyPad : IPad { public string Name => "any"; public bool Connected => true; public PadState Read() => state; }

    private static PadState state;
    private static IPad active;
    private static Vector3 mouse;
    private static bool wasSplit;
    private static Vector2? cursor;  // where it was on the planet before the highlight took over
    public static IPad Waiting;      // had the screen before a loading screen
    public static IPad Last;         // the device used last in split play, null: the mouse
    public static IPad Device => active;
    public static bool On { get; private set; }
    public static readonly Player P = Make();

    private static Player Make() { var p = new Player { Pad = new AnyPad(), Color = Color.white }; p.Gui = new PlayerGui(p); return p; }

    public static bool World => Find.World?.renderer != null && Find.World.renderer.wantedMode != WorldRenderMode.None;

    public static void Tick(bool possible) {
        if (!possible || LongEventHandler.ShouldWaitForEvent) {
            // The controller goes on after a loading screen, or is player 1 in the colony that it has started.
            if (On && (LongEventHandler.ShouldWaitForEvent || Verse.Current.ProgramState != ProgramState.Entry)) Waiting = active;
            On = false; wasSplit = Split.Active; return;
        }
        if (Waiting is { Connected: true }) Take(Waiting, Waiting.Read());
        Waiting = null;
        if (wasSplit && Last is { Connected: true }) Take(Last, Last.Read());
        wasSplit = false;
        Inputs.Real = true;
        try {
            var m = Input.mousePosition;
            if ((m - mouse).sqrMagnitude > 9f || Input.anyKeyDown) { On = false; mouse = m; }
        } finally { Inputs.Real = false; }
        if (Session.Listening || Split.Players.Any(p => p.Own is not (null or EvdevPad or XInputPad)))
            foreach (var pad in Split.Players.Count > 0 ? Split.Players.Where(p => p.Own != null).Select(p => p.Own) : Devices.Pads) {
                var s = pad.Read();
                if (s.Buttons == 0 && s.Left.magnitude < 0.4f && s.Right.magnitude < 0.4f && s.LT < 0.4f && s.RT < 0.4f) continue;
                Take(pad, s);
            }
        if (!On) return;
        state = active.Read();
        P.Color = Split.Players.Find(p => p.Own == active)?.Color ?? Split.Colors[0];
        P.Region = new Rect(0, 0, Split.FullW, Split.FullH);
    }

    private static void Take(IPad pad, PadState s) {
        if (!On) { P.Before = s.Buttons & ~(Btn.Up | Btn.Down | Btn.Left | Btn.Right); P.Wheel = null; P.Typing = null; P.Free = World; P.Pointer.Pos = new Vector2(Split.FullW, Split.FullH) / 2f; }
        On = true; active = pad;
    }

    public static void Drive(Player p, PadState s, Btn pressed, float dt) {
        bool world = World, playing = Verse.Current.ProgramState == ProgramState.Playing;
        if (playing && world && Find.TilePicker.Active && p.Nav.Target() == null) { // the buttons below "Choose where to land"
            if ((pressed & Btn.Start) != 0) { p.Gui.Keys.Enqueue((KeyCode.Return, '\0')); return; }
            if ((pressed & Btn.B) != 0) { if (Find.TilePicker.canCancel || Find.TilePicker.AllowEscape) Find.TilePicker.StopTargeting(); return; }
        }
        if (playing && (pressed & Btn.Start) != 0) { Pads.Open(p, Wheels.Main(p), Btn.Start); return; }
        if (playing && (pressed & Btn.Select) != 0) { Pads.Open(p, Wheels.GoTo(p), Btn.Select); return; }
        var target = p.Nav.Target();
        if (!playing && (pressed & Btn.Start) != 0) { // "Next" on the pages of a new colony
            if (target is Page page) { if (page.CanDoNext()) page.DoNext(); } else p.Gui.Keys.Enqueue((KeyCode.Return, '\0'));
            return;
        }
        bool menu = target != null || !playing, pane = target is WorldInspectPane;
        if (target != P.LastTarget) { P.LastTarget = target; P.Free = world && target is (null or Page_SelectStartingSite); } // the planet first, but a question before it
        if (!world) { p.Free = Pads.Free(p, target, pressed); p.Nav.InInspect = false; }
        else if (!menu || !pane && s.Left.magnitude > 0.3f) { if (!p.Free && cursor is { } at) p.Pointer.Pos = at; cursor = null; p.Free = true; }
        else if (p.Free && (pressed & (Btn.Up | Btn.Down | Btn.Left | Btn.Right)) != 0) { p.Free = false; cursor = p.Pointer.Pos; p.Nav.Focus = null; p.Nav.Settle(target); Pads.Step(p, s); p.Mode = PadMode.Window; return; } // the first press only goes to the buttons
        p.Mode = p.Free ? PadMode.Map : PadMode.Window;
        if (world) {
            var cam = Find.WorldCameraDriver;
            cam.desiredRotationRaw += Pads.Shape(s.Right) * (Mathf.Lerp(12f, 75f, cam.AltitudePercent) * dt);
            cam.desiredAltitude = Mathf.Clamp(cam.desiredAltitude * Mathf.Exp((s.LT - s.RT) * 1.4f * dt), WorldCameraDriver.MinAltitude, 1100f);
            s.Right = default;
        }
        if (!p.Free) { Pads.OnWindow(p, target, s, pressed, dt); return; }
        if (!world) { Pads.OnFree(p, target, s, pressed, dt); return; }
        p.Nav.InInspect = false;
        int tab = (pressed & Btn.RB) != 0 ? 1 : (pressed & Btn.LB) != 0 ? -1 : 0;
        if (Find.WindowStack.WindowOfType<WorldInspectPane>() is { AnythingSelected: true } about) { // the tabs about what is selected
            if (target == null && (tab != 0 || (pressed & Btn.Left) != 0)) { cursor = p.Pointer.Pos; p.Nav.Inspect(about); Pads.Step(p, s); return; }
            if (target != null && tab != 0) p.Nav.Tab(target, tab);
        }
        var stick = Pads.Shape(s.Left);
        p.Pointer.Pos += new Vector2(stick.x, -stick.y) * (Settings.Cur.cursorSpeed * Split.FullH * dt);
        p.Pointer.Pos = Vector2.Min(Vector2.Max(p.Pointer.Pos, Vector2.zero), p.Region.size - Vector2.one);
        if ((pressed & Btn.Y) != 0) { Pads.Open(p, Wheels.Actions(p), Btn.Y); return; }
        if ((pressed & Btn.B) != 0) {
            if (menu) p.Nav.Back(target);
            else if (Find.WorldTargeter.IsTargeting) Find.WorldTargeter.StopTargeting();
            else if (Find.WorldSelector.AnyObjectOrTileSelected) Find.WorldSelector.ClearSelection();
            else CameraJumper.TryHideWorld();
        }
        Pads.Press(p, s);
    }
}

[HarmonyPatch]
internal static class Whole_Update {
    private static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods() {
        yield return AccessTools.Method(typeof(UIRoot_Play), nameof(UIRoot.UIRootUpdate));
        if (AccessTools.DeclaredMethod(typeof(UIRoot_Entry), nameof(UIRoot.UIRootUpdate)) is { } m) yield return m;
    }
    private static void Prefix(out Split.Scope? __state) => __state = Whole.On && Split.Cur == null ? Split.Enter(Whole.P) : null;
    private static void Finalizer(Split.Scope? __state) => __state?.Dispose();
}
