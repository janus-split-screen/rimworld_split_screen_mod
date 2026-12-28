using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace SplitScreen;

/// Who plays: joining, leaving, and controllers that get lost.
public static class Session {
    public const int MaxPlayers = 4;
    public static bool Background;   // also listen to controllers while another window has the focus
    private static readonly Dictionary<IPad, Btn> before = new();
    private static readonly List<Player> leaving = new();
    private static bool hinted;
    public static readonly List<IPad> Joining = new(); // from outside, taken in at the start of the next frame

    /// Once a frame, outside of all contexts.
    public static void Tick() {
        Devices.Poll();
        SteamCheck.Tick();
        leaving.Sort((a, b) => b.Index.CompareTo(a.Index)); // removing player 1 moves player 2 there
        foreach (var p in leaving) Remove(p);
        leaving.Clear();
        foreach (var pad in Joining) if (Split.Players.Count < MaxPlayers) { var n = Split.Add(pad); if (pad == null && n.Index > 0) Shared.Toast(n, "joined with mouse and keyboard"); }
        Joining.Clear();
        if (mouseFirst) MouseFirst();
        Launch.Load();
        foreach (var p in Split.Players) if (p.Own is Launch.Awaited w && w.Number < Devices.Pads.Count && !Split.Players.Exists(q => q.Own == Devices.Pads[w.Number])) {
            p.Pad = Devices.Pads[w.Number]; p.Lost = false;
            Log.Message("[SplitScreen] " + p.Name + " has " + p.Pad.Name);
        }
        bool playing = Verse.Current.ProgramState == ProgramState.Playing && Find.CurrentMap != null && !LongEventHandler.ShouldWaitForEvent;
        foreach (var p in Split.Players) {
            if (p.Own == null || p.Own.Connected == !p.Lost) continue;
            if (p.Lost) { p.Lost = false; continue; }
            if (!playing) continue;
            p.Lost = true;
            if (!Find.TickManager.Paused) Find.TickManager.Pause();
            Shared.Toast(p, p.Own is Launch.Awaited ? "has no controller yet. Plug one in, or press Start on a free one" : "lost their controller. Press Start on one to go on", 8,
                p.Own is Launch.Awaited ? "No controller yet. Plug one in, or press Start on a free one" : "The controller is gone. Press Start on one to go on");
        }
        if (playing && Whole.Waiting is { Connected: true } starter && Split.Players.Count == 0) { Join(starter, starter.Read().Buttons); hinted = true; }
        if (playing && Split.Active) Whole.Waiting = null;
        if (!playing) hinted = false;
        else if (!hinted && Devices.Pads.Exists(d => !Split.Players.Exists(p => p.Own == d))) {
            hinted = true;
            if (!Launch.SetPlayers) Messages.Message(Settings.Cur.mouseWithFirst ? "Press any button on a controller to play with it." : "Press Start on a controller to play with it.", MessageTypeDefOf.SilentInput, false);
        }
        foreach (var pad in Devices.Pads) {
            if (Split.Players.Exists(p => p.Own == pad)) continue;
            var back = Split.Players.Find(p => p.Lost && p.Own is EvdevPad a && pad is EvdevPad b && a.Key == b.Key);
            var now = Listening ? pad.Read().Buttons : 0;
            before.TryGetValue(pad, out var was);
            before[pad] = now;
            // Alone, any button will do: a new colony begins with a window, and who has only used the mouse so far presses A there.
            const Btn any = Btn.Start | Btn.A | Btn.B | Btn.X | Btn.Y | Btn.Up | Btn.Down | Btn.Left | Btn.Right;
            bool pressed = (now & ~was & (Split.Players.Count == 0 && Settings.Cur.mouseWithFirst ? any : Btn.Start)) != 0 && playing;
            if (back != null) Give(back, pad, now); else if (pressed) Join(pad, now);
        }
    }

    /// Who the mouse and keyboard belong to: somebody who has nothing else, otherwise player 1 has them besides the controller.
    public static Player MousePlayer => Split.Players.Find(p => p.Own == null) ?? (Split.Players.Count > 0 ? Split.Players[0] : null);

    public static bool Listening => Background || Settings.Cur.background || Application.isFocused;

    private static void Give(Player p, IPad pad, Btn held) { p.Pad = pad; p.Lost = false; p.Before = held; Shared.Toast(p, "is back", alone: "The controller is back"); }

    public static void Join(IPad pad, Btn held = 0) {
        var lost = Split.Players.Find(p => p.Lost);
        if (lost != null) { Give(lost, pad, held); return; }
        if (Split.Players.Count == 0 && !Settings.Cur.mouseWithFirst) Split.Add(null);
        if (Split.Players.Count >= MaxPlayers) return;
        var n = Split.Add(pad);
        n.Before = held;
        Shared.Toast(n, "joined", alone: "Playing with the controller");
        SoundDefOf.Tick_High.PlayOneShotOnCamera();
    }

    /// The option was changed while people play: it counts at once.
    public static void ApplyMouse() {
        var all = Split.Players; var mouse = all.Find(p => p.Own == null);
        if (all.Count == 0) return;
        if (Settings.Cur.mouseWithFirst) { if (mouse != null) Leave(mouse); return; }
        if (mouse != null) return;
        if (all.Count >= MaxPlayers) { Shared.Toast(all[0], "has the mouse too, because there are four controllers"); return; }
        mouseFirst = true;
    }
    private static bool mouseFirst;

    /// The mouse gets player 1's place, and who was there moves on to a new one.
    private static void MouseFirst() {
        mouseFirst = false;
        if (Split.Players.Count == 0 || Split.Players.Count >= MaxPlayers || Split.Players.Exists(p => p.Own == null)) return;
        var a = Split.Players[0]; Steer.Stop(a, false);
        var b = Split.Add(null);
        (b.Own, b.OnMouse, b.Color, a.Color, b.Before, b.name, a.name, b.Lost, a.Lost) = (a.Own, false, a.Color, b.Color, a.Before, a.name, null, a.Lost, false);
        a.Own = null; a.OnMouse = false; a.Wheel = null; a.Typing = null; a.HoldA = a.HoldX = false; a.Nav.InInspect = false;
        b.HoldA = b.HoldX = true;
        // Right after the mouse, on the screen too, so that taking it back puts everybody where they were.
        Split.Players.Remove(b); Split.Players.Insert(1, b);
        Split.Seats.Remove(b); Split.Seats.Insert(Split.Seats.IndexOf(a) + 1, b);
        for (int i = 0; i < Split.Players.Count; i++) { Split.Players[i].Index = i; Split.Players[i].DropView(); }
        Shared.Toast(a, "has the mouse and keyboard");
        Merge.Reset();
    }

    /// Takes effect at the start of the next frame.
    public static void Leave(Player p) { if (!leaving.Contains(p)) leaving.Add(p); }

    private static void Remove(Player p) {
        var all = Split.Players;
        if (!all.Contains(p)) return;
        Shared.Toast(p, "left");
        if (p.Index == 0 && all.Count > 1) {
            // Player 1's interface and camera are the game's own, so the next player moves in there.
            var n = all[1];
            Split.Seats.Remove(p);
            if (Split.Seats.IndexOf(n) is >= 0 and var seat) Split.Seats[seat] = p;
            (p.Own, p.OnMouse, p.Color, p.Lost, p.Before, p.name) = (n.Own, n.OnMouse, n.Color, n.Lost, n.Before, n.name);
            p.Wheel = null; p.Driver?.JumpToCurrentMapLoc(n.Driver.rootPos);
            p = n;
        }
        p.Unbind();
        all.Remove(p);
        for (int i = 0; i < all.Count; i++) { all[i].Index = i; all[i].DropView(); }
        if (all.Count == 1 && all[0].Own == null) { all[0].DropView(); all.Clear(); }
        Merge.Reset();
    }
}
