using System.Collections;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using SplitScreen;
using UnityEngine;
using Verse;

namespace SplitScreenHarness;

/// Shorthands for test snippets.
public static class Kit {
    public static Player P(int i) => Split.Players[i];
    public static TestPad Pad(int i) => (TestPad) Split.Players[i].Own;

    /// Closes what is open, pauses, and makes sure there are this many players: the first on mouse and keyboard, the others on test pads.
    public static IEnumerator Setup(int players, bool firstOnPad = false) {
        foreach (var w in Find.WindowStack.Windows.ToList()) if (w is not ImmediateWindow) w.Close(false);
        Find.TickManager.Pause();
        for (int i = Split.Players.Count; i < players; i++) Session.Joining.Add(i == 0 && !firstOnPad ? null : new TestPad());
        yield return Frames(3);
        foreach (var p in Split.Players) if (p.Own is TestPad t) { t.State = default; p.Wheel = null; p.Nav.InInspect = false; }
        yield return Frames(4);
    }

    public static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }

    public static IEnumerator Press(int player, Btn b, int frames = 3) {
        Pad(player).State.Buttons |= b; yield return Frames(frames);
        Pad(player).State.Buttons &= ~b; yield return Frames(4);
    }

    public static IEnumerator Left(int player, float x, float y, float seconds) {
        Pad(player).State.Left = new Vector2(x, y); yield return new WaitForSeconds(seconds);
        Pad(player).State.Left = default; yield return Frames(2);
    }

    /// Moves a controller player's cursor onto a place on the map.
    public static void Aim(int player, Vector3 at) {
        var p = P(player); float per = 2f * p.Driver.rootSize / p.Region.height;
        p.Driver.rootPos = new Vector3(at.x, p.Driver.rootPos.y, at.z);
        p.Pointer.Pos = p.Region.size / 2f;
    }

    // The real mouse and keyboard, at the point where the engine gets them from the window system. x and y on the whole screen, y down.
    public static void MouseTo(float x, float y) { var at = mouse = new Vector2(x, Split.FullH - 1 - y); Window.Add(() => UnityEngine.InputSystem.InputSystem.QueueMouseMove(at)); }
    public static void MouseButton(int b, bool down) { var at = mouse; Window.Add(() => UnityEngine.InputSystem.InputSystem.QueueMouseButton(b, down, at)); }
    public static void Wheel(float y) { var at = mouse; Window.Add(() => UnityEngine.InputSystem.InputSystem.QueueMouseScroll(new Vector2(0, y), at)); }
    /// Run where events of the window system come in: before the interface reads them, after the engine has cleared the last frame's.
    internal static readonly List<System.Action> Window = new();
    private static Vector2 mouse;

    public static IEnumerator Click(float x, float y, int button = 0) {
        MouseTo(x, y); yield return Frames(3); MouseButton(button, true); yield return Frames(2); MouseButton(button, false); yield return Frames(4);
    }

    public static IEnumerator KeyPress(UnityEngine.InputSystem.Key k, int frames = 2, char c = '\0') {
        Window.Add(() => { UnityEngine.InputSystem.InputSystem.QueueKeyChange(k, true); if (c != '\0') UnityEngine.InputSystem.InputSystem.QueueTextInput(c); });
        yield return Frames(frames); Window.Add(() => UnityEngine.InputSystem.InputSystem.QueueKeyChange(k, false)); yield return Frames(3);
    }

    /// Where a place on the map is on the whole screen, for a player.
    public static Vector2 OnScreen(int player, Vector3 at) {
        var p = P(player); float per = 2f * p.Driver.rootSize / p.Region.height;
        return p.Region.center + new Vector2(at.x - p.Driver.rootPos.x, p.Driver.rootPos.z - at.z) / per;
    }

    /// Plays at random on all test pads. Keeps away from what ends the game.
    public static IEnumerator Monkey(int seed, float seconds) {
        var rnd = new System.Random(seed);
        float until = Time.realtimeSinceStartup + seconds;
        Btn[] some = { Btn.A, Btn.A, Btn.A, Btn.X, Btn.X, Btn.Y, Btn.B, Btn.B, Btn.LB, Btn.RB, Btn.Up, Btn.Down, Btn.Left, Btn.Right, Btn.Start, Btn.Select, Btn.LS, Btn.RS };
        while (Time.realtimeSinceStartup < until) {
            if (Find.TickManager.Paused && !Find.TickManager.ForcePaused) Find.TickManager.CurTimeSpeed = TimeSpeed.Superfast;
            foreach (var p in Split.Players.ToList()) {
                if (p.Pad is not TestPad t) continue;
                Vector2 Stick() => rnd.Next(3) == 0 ? new Vector2((float) rnd.NextDouble() * 2 - 1, (float) rnd.NextDouble() * 2 - 1) : default;
                t.State = new PadState { Left = Stick(), Right = Stick(), LT = rnd.Next(12) == 0 ? 1 : 0, RT = rnd.Next(12) == 0 ? 1 : 0 };
                if (rnd.Next(2) == 0) t.State.Buttons = some[rnd.Next(some.Length)];
                var wheel = Whole.On ? Whole.P.Wheel : p.Wheel;
                if (wheel?.Current?.Label is "Leave the game" or "Put controller away" or "Menu") t.State = new PadState { Buttons = Btn.B };
                if (Split.Active && p.Ui != null && p.Ui.windows.Windows.Any(w => w is RimWorld.MainTabWindow_Menu or RimWorld.Dialog_Options or Page || w.GetType().Name.Contains("Save") || w.GetType().Name.Contains("Debug"))) t.State = new PadState { Buttons = rnd.Next(2) == 0 ? Btn.B : 0 };
            }
            yield return Frames(rnd.Next(2, 10));
        }
        foreach (var p in Split.Players) if (p.Pad is TestPad t) t.State = default;
    }

    /// Average and worst milliseconds per frame.
    public static IEnumerator Measure(float seconds, System.Action<string> done) {
        float start = Time.realtimeSinceStartup, last = start, worst = 0; int n = 0;
        while (Time.realtimeSinceStartup < start + seconds) { yield return null; float now = Time.realtimeSinceStartup; worst = Mathf.Max(worst, now - last); last = now; n++; }
        done(((last - start) * 1000 / n).ToString("0.0") + " ms, worst " + (worst * 1000).ToString("0"));
    }

    // Made up devices in $RWSS_FAKE_INPUT, for testing from the kernel's events on.
    private static readonly Dictionary<int, System.IO.FileStream> devices = new();

    public static void Ev(int device, int type, int code, int value) {
        if (!devices.TryGetValue(device, out var f))
            devices[device] = f = new System.IO.FileStream(Devices.DevRoot + "/event" + device, System.IO.FileMode.Open, System.IO.FileAccess.Write, System.IO.FileShare.ReadWrite, 1);
        var b = new byte[24];
        System.BitConverter.GetBytes((ushort) type).CopyTo(b, 16); System.BitConverter.GetBytes((ushort) code).CopyTo(b, 18); System.BitConverter.GetBytes(value).CopyTo(b, 20);
        f.Write(b, 0, 24); f.Flush();
    }

    /// Buttons by their kernel code; 1 to 4 for the d-pad's up, down, left, right.
    public static IEnumerator Key(int device, int code, int frames = 3) {
        void Set(int v) { if (code > 4) Ev(device, 1, code, v); else Ev(device, 3, code < 3 ? 0x11 : 0x10, v * (code % 2 == 1 ? -1 : 1)); }
        Set(1); yield return Frames(frames); Set(0); yield return Frames(5);
    }

    public static IEnumerator Shot(string path) {
        ScreenCapture.CaptureScreenshot(path);
        for (int i = 0; i < 100 && !System.IO.File.Exists(path); i++) yield return new WaitForSeconds(0.05f);
        yield return new WaitForSeconds(0.2f);
    }
}

[HarmonyLib.HarmonyPatch(typeof(RimWorldWaylith.Imgui.ImguiDispatch), "DispatchInput")]
internal static class Kit_Window {
    [HarmonyLib.HarmonyPriority(HarmonyLib.Priority.First)]
    private static void Prefix() { foreach (var a in Kit.Window) a(); Kit.Window.Clear(); }
}

/// Which sounds were played, to find those that repeat.
[HarmonyLib.HarmonyPatch(typeof(Verse.Sound.SoundStarter), nameof(Verse.Sound.SoundStarter.PlayOneShotOnCamera))]
public static class Kit_Sounds {
    public static readonly Dictionary<string, int> Played = new();
    private static void Prefix(SoundDef soundDef) { if (soundDef != null) Played[soundDef.defName] = Played.GetValueOrDefault(soundDef.defName) + 1; }
}
