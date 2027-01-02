using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

using static SplitScreen.Lang;

namespace SplitScreen;

/// What a press on pause does when there are several who can press it.
public enum PauseMode { Every, Once, Hold }

/// Two players who both want to stop often press together, and the second press would let time run again.
public static class Pause {
    private const float Together = 1f, HoldTime = 0.5f;

    private static Player by, holder; // who last stopped or started time, and who keeps it stopped
    private static float at;
    private static Game game;

    /// A lock is against pressing pause at the same time as someone else, so it takes more than one player.
    private static bool Locks => Settings.Cur.pause == PauseMode.Hold && Split.Players.Count > 1;

    /// Somebody has locked the pause. The lock is only against other players' pause button: once time runs, by the speed buttons,
    /// the speed keys, the wheel or the game itself, it is gone.
    public static bool Held {
        get {
            if (holder == null) return false;
            if (game != Verse.Current.Game || !Stopped || !Locks || !Split.Players.Contains(holder) || holder.Lost) holder = null;
            return holder != null;
        }
    }

    /// A press right after another player's was for the same thing, and does nothing.
    private static bool Doubled(Player p) => Settings.Cur.pause != PauseMode.Every && by != null && by != p && Time.unscaledTime - at < Together && Split.Players.Contains(by);

    private static bool Stopped => Find.TickManager.CurTimeSpeed == TimeSpeed.Paused;

    private static void Note(Player p) { by = p; at = Time.unscaledTime; }

    /// Says who keeps the game paused, to somebody else who wants it to run.
    private static bool Refused(Player p) {
        if (!Held || holder == p) return false;
        Shared.Toast(holder, T("PauseHeld", holder.Name));
        SoundDefOf.ClickReject.PlayOneShotOnCamera();
        return true;
    }

    public static void Toggle(Player p) {
        var t = Find.TickManager;
        if (Refused(p)) return;
        if (t.ForcePaused) { Shared.Toast(p, T("CantUnpause", p.Name), alone: T("CantUnpauseAlone")); return; }
        bool letGo = Held;
        holder = null;
        if (!letGo && Doubled(p)) return;
        t.TogglePaused();
        Note(p);
        (t.Paused ? SoundDefOf.Clock_Stop : SoundDefOf.Clock_Normal).PlayOneShotOnCamera();
        Shared.Toast(p, T(t.Paused ? "PausedBy" : "UnpausedBy", p.Name), alone: T(t.Paused ? "Paused" : "Unpaused"));
    }

    private static void Hold(Player p) {
        if (Held) return;
        var t = Find.TickManager;
        if (!Stopped) { t.Pause(); SoundDefOf.Clock_Stop.PlayOneShotOnCamera(); }
        holder = p; game = Verse.Current.Game; Note(p);
        Shared.Toast(p, T("PauseHeld", p.Name));
    }

    /// The pause button of a controller, every frame on the map. Where it can be held, a press that would let time run waits for
    /// the button to come up, so that holding it doesn't start the game for a moment. Only a press that began on the map, and
    /// stayed there, counts as held: not one that is still down from a menu or a wheel.
    internal static void Button(Player p, Btn now, Btn pressed) {
        if (p.PauseFrame != Time.frameCount - 1) Disarm(p);
        p.PauseFrame = Time.frameCount;
        if ((pressed & Btn.Down) != 0) {
            Disarm(p);
            if (!Locks) { Toggle(p); return; }
            p.PauseSince = Time.unscaledTime;
            p.PauseOnRelease = Stopped;
            if (!p.PauseOnRelease) Toggle(p);
        } else if ((now & Btn.Down) == 0) {
            if (p.PauseOnRelease) Toggle(p);
            Disarm(p);
        } else if (Locks && Time.unscaledTime - p.PauseSince > HoldTime) {
            Disarm(p);
            Hold(p);
        }
    }

    private static void Disarm(Player p) { p.PauseSince = float.MaxValue; p.PauseOnRelease = false; }

    // ---------------------------------------------------------------- the time controls: the keyboard's pause key, which the game
    // reads itself, and beside them who has locked the pause

    private static Player Keyboard => Split.Players.Count == 0 ? null : Split.Players.Find(p => p.Own == null) ?? Split.Players[0];

    [HarmonyPatch(typeof(TimeControls), nameof(TimeControls.DoTimeControlsGUI))]
    private static class Gui_TimeControls {
        private static void Prefix(out bool __state) {
            __state = Stopped;
            if (Keyboard is not { } p || !KeyBindingDefOf.TogglePause.KeyDownEvent) return;
            if (Refused(p) || !Held && Doubled(p)) Event.current.Use();
        }

        private static void Postfix(Rect timerRect, bool __state) {
            if (__state != Stopped && Keyboard is { } p) Note(p);
            if (Held) Label(timerRect);
        }
    }

    private static void Label(Rect timer) {
        string text = T("PauseLockedBy", holder.Name, Hints.Name(holder, Btn.Down));
        var font = Text.Font; var anchor = Text.Anchor; var color = GUI.color;
        Text.Font = GameFont.Tiny; Text.Anchor = TextAnchor.MiddleCenter;
        float w = Mathf.Min(Text.CalcSize(text).x + 16, 360), h = Text.CalcHeight(text, w) + 4;
        var r = new Rect(timer.x - w - 8, timer.yMax - h, w, h);
        GUI.color = new Color(0.08f, 0.09f, 0.1f, 0.85f); GUI.DrawTexture(r, BaseContent.WhiteTex);
        GUI.color = holder.Color; Widgets.Label(r, text);
        Text.Font = font; Text.Anchor = anchor; GUI.color = color;
    }
}
