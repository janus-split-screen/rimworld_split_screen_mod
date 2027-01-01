using System;
using Steamworks;
using UnityEngine;
using Verse;
using Verse.Steam;

using static SplitScreen.Lang;

namespace SplitScreen;

/// Steam Input can turn a controller into a keyboard and mouse, as the layout that RimWorld comes with does. Then there is
/// nothing to read, and the player is told what to change. That is when Steam has a controller and we see none.
public static class SteamCheck {
    private static float next = 5f; // Steam needs a moment to hand out its own gamepads
    private static int seen;
    private static bool done, started;

    public static void Tick() {
        if (done || Time.unscaledTime < next || LongEventHandler.ShouldWaitForEvent) return;
        next = Time.unscaledTime + 3f;
        if (!Settings.Cur.warnSteamInput) { done = true; return; }
        // With a controller to read, Steam isn't asked at all.
        if (Devices.Pads.Count > 0 || !Translating()) { seen = 0; return; }
        if (++seen < 2) return;
        done = true;
        Log.Warning("[SplitScreen] Steam Input has a controller, but there is no gamepad to read");
        Find.WindowStack.Add(new Dialog_MessageBox(
            T("SteamInput"),
            "OK".Translate(), null, T("DontShowAgain"), () => { Settings.Cur.warnSteamInput = false; SplitScreenMod.Save(); }));
    }

    private static bool Translating() {
        try {
            if (!SteamManager.Initialized) return false;
            if (!started) started = SteamInput.Init(false);
            if (!started) return false;
            SteamInput.RunFrame();
            return SteamInput.GetConnectedControllers(new InputHandle_t[Constants.STEAM_INPUT_MAX_COUNT]) > 0;
        } catch (Exception e) {
            done = true;
            Log.Message("[SplitScreen] Steam Input couldn't be asked: " + e.Message);
            return false;
        }
    }
}
