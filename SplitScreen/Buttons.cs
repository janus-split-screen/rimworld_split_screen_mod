using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Verse;
using Verse.Sound;
using RimWorld;
using HarmonyLib;

namespace SplitScreen;

/// Which button does what. Every button has the place of one button in the standard layout; changing one swaps two.
public static class Buttons {
    private static readonly (Btn does, string name, string what)[] all = {
        (Btn.A, "A", "Select, place, choose"), (Btn.B, "B", "Back"), (Btn.X, "X", "Order, right mouse button"), (Btn.Y, "Y", "Action wheel"),
        (Btn.LB, "LB", "Previous colonist or tab, rotate"), (Btn.RB, "RB", "Next colonist or tab, rotate"), (Btn.Select, "Select", "Go-to wheel"), (Btn.Start, "Start", "Menu wheel, join"),
        (Btn.LS, "Left stick click", "Hold: queue orders, select more"), (Btn.RS, "Right stick click", "Centre on the selection, free cursor in windows"),
        (Btn.Up, "D-pad up", "Draft, hold: take control, up"), (Btn.Down, "D-pad down", "Pause, down"), (Btn.Left, "D-pad left", "Previous thing, rotate, left"), (Btn.Right, "D-pad right", "Next thing, rotate, right"),
    };
    private static readonly Dictionary<Btn, Btn> by = new(); // button pressed -> button of the standard layout, only the changed ones

    // Waiting for the button that is to do something
    private static Btn? waiting; private static float waitUntil;
    private static readonly HashSet<IPad> letGo = new(), swallow = new();

    internal static bool Waiting => waiting != null;
    private static void Wait(Btn does) { waiting = does; waitUntil = Time.unscaledTime + 6; letGo.Clear(); }

    /// While the window waits, buttons do nothing else. The one that opened it has to be let go first.
    private static bool Catch(IPad pad, Btn pressed) {
        if (swallow.Contains(pad)) { if (pressed == 0) swallow.Remove(pad); return true; }
        if (waiting is not { } does) return false;
        if (Time.unscaledTime > waitUntil) { waiting = null; return false; }
        if (pressed == 0) { letGo.Add(pad); return true; }
        if (!letGo.Contains(pad)) return true;
        foreach (var (b, _, _) in all) if ((pressed & b) != 0) { Set(does, b); break; }
        waiting = null; swallow.Add(pad);
        SoundDefOf.Click.PlayOneShotOnCamera();
        return true;
    }

    public static Btn Map(IPad pad, Btn pressed) => Catch(pad, pressed) ? 0 : Map(pressed);

    public static Btn Map(Btn pressed) {
        if (by.Count == 0 || pressed == 0) return pressed;
        Btn r = 0;
        foreach (var (b, _, _) in all) if ((pressed & b) != 0) r |= by.TryGetValue(b, out var to) ? to : b;
        return r;
    }

    /// The button to press for this, on the controller itself.
    public static Btn Physical(Btn does) => For(does);

    private static Btn For(Btn does) { foreach (var (from, to) in by) if (to == does) return from; return does; }

    private static void Set(Btn does, Btn pressed) {
        Btn old = For(does), other = by.TryGetValue(pressed, out var o) ? o : pressed;
        by[pressed] = does; by[old] = other;
        foreach (var same in by.Where(k => k.Key == k.Value).Select(k => k.Key).ToList()) by.Remove(same);
    }

    public static string Text {
        get => string.Join(",", by.Select(k => k.Key + ">" + k.Value));
        set {
            by.Clear();
            foreach (var part in (value ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)) {
                var x = part.Split('>');
                if (x.Length == 2 && Enum.TryParse(x[0], out Btn from) && Enum.TryParse(x[1], out Btn to)) by[from] = to;
            }
            // Only a swap of the same buttons can be used: otherwise something could not be reached any more.
            if (!by.Keys.OrderBy(b => b).SequenceEqual(by.Values.OrderBy(b => b))) by.Clear();
        }
    }

    public sealed class Window : Verse.Window {
        public Window() { doCloseX = true; doCloseButton = true; absorbInputAroundWindow = true; closeOnClickedOutside = true; forcePause = true; }
        public override Vector2 InitialSize => new(560, 700);

        public override void DoWindowContents(Rect r) {
            var l = new Listing_Standard();
            l.Begin(new Rect(r.x, r.y, r.width, r.height - CloseButSize.y - 10));
            l.Label("Choose what to change, then press the button for it on the controller. The two change places.");
            l.Gap(6);
            foreach (var (does, _, what) in all)
                if (l.ButtonTextLabeled(what, waiting == does ? "Press a button..." : Name(For(does)))) { if (Devices.Pads.Count > 0) Wait(does); else Find.WindowStack.Add(new FloatMenu(all.Select(b => new FloatMenuOption(b.name, () => Set(does, b.does))).ToList())); }
            l.Gap();
            if (l.ButtonText("Standard layout")) by.Clear();
            l.End();
        }

        private static string Name(Btn b) => all.First(x => x.does == b).name;
        public override void PreClose() { base.PreClose(); waiting = null; SplitScreenMod.Save(); }
    }
}

/// In the game's options, below the button for the keyboard.
[HarmonyPatch]
internal static class Buttons_InOptions {
    private static bool open;
    [HarmonyPrefix, HarmonyPatch(typeof(Dialog_Options), "DoControlsOptions")] private static void Begin() => open = true;
    [HarmonyFinalizer, HarmonyPatch(typeof(Dialog_Options), "DoControlsOptions")] private static void End() => open = false;
    [HarmonyPostfix, HarmonyPatch(typeof(Listing_Standard), nameof(Listing_Standard.ButtonTextLabeledPct))]
    private static void Below(Listing_Standard __instance, string label) {
        if (!open || label != "KeyboardConfig".Translate()) return;
        open = false;
        if (__instance.ButtonTextLabeledPct("Controller buttons", "ModifyConfig".Translate(), 0.6f, TextAnchor.MiddleLeft)) Find.WindowStack.Add(new Buttons.Window());
    }
}
