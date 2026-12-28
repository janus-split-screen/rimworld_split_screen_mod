using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;
using Verse;

namespace SplitScreen;

/// Reads everybody's devices once a frame, and answers the game's questions about the mouse and keyboard for the current player.
public static class Inputs {
    internal static bool OnWhole; // asks for the mouse on the whole screen instead of the player's part
    internal static bool Real; // the real devices are being read

    public static void Read() {
        foreach (var p in Split.Players) {
            if (p.Own == null) { ReadMouse(p); continue; }
            var s = Session.Listening || p.Own is not (EvdevPad or XInputPad) ? p.Own.Read() : default;
            if (p == Session.MousePlayer) Choose(p, s); else p.OnMouse = false;
            if (p.OnMouse) { ReadMouse(p); continue; }
            using (Split.Enter(p)) {
                try { Pads.Drive(p, s); } catch (System.Exception e) { Log.ErrorOnce("[SplitScreen] controller of player " + (p.Index + 1) + ": " + e, 7431200 + p.Index); }
            }
        }
    }

    private static Vector3 idleAt; private static float movedAt; private static bool hidden;

    /// The arrow of the mouse isn't in the way of people who play with controllers. It is there again as soon as the mouse is moved.
    internal static void HideIdle() {
        bool pads = Whole.On || Split.Active && Split.Players.TrueForAll(p => p.Pad != null);
        Real = true;
        try { var m = Input.mousePosition; if ((m - idleAt).sqrMagnitude > 4f || Input.anyKeyDown) { idleAt = m; movedAt = Time.unscaledTime; } } finally { Real = false; }
        bool hide = pads && Time.unscaledTime - movedAt > 2f;
        if (hide == hidden) return;
        hidden = hide;
        if (hide) Cursor.SetCursor(Faint, Vector2.zero, CursorMode.Auto);
        else if (Prefs.CustomCursorEnabled) CustomCursor.Activate(); else CustomCursor.Deactivate();
    }

    internal static bool Hidden => hidden;

    /// Nobody can see this one. When a game really hides its cursor, gamescope, in which Janus runs it, shows the system's instead,
    /// and the same when nothing at all is in the picture.
    private static Texture2D faint;
    private static Texture2D Faint {
        get {
            if (faint != null) return faint;
            faint = new Texture2D(32, 32, TextureFormat.RGBA32, false) { name = "SplitScreen no cursor" };
            var all = new Color32[32 * 32]; System.Array.Fill(all, new Color32(0, 0, 0, 1));
            faint.SetPixels32(all); faint.Apply();
            return faint;
        }
    }

    private static Vector3 lastMouse = new(-1, -1);

    /// Somebody with a controller and the mouse plays with what they touched last.
    private static void Choose(Player p, PadState s) {
        bool pad = s.Buttons != 0 || s.Left.magnitude > 0.4f || s.Right.magnitude > 0.4f || s.LT > 0.4f || s.RT > 0.4f;
        bool mouse;
        Real = true;
        try {
            var m = Input.mousePosition;
            bool moved = m.x >= 0 && m.y >= 0 && (m - lastMouse).sqrMagnitude > 9f;
            mouse = moved && lastMouse.x >= 0 || Input.anyKeyDown || Input.mouseScrollDelta != Vector2.zero;
            if (moved || m.x < 0) lastMouse = m;
        } finally { Real = false; }
        if (pad && p.OnMouse) { p.OnMouse = false; p.Pointer.Away = false; p.Before = 0; }
        else if (mouse && !pad && !p.OnMouse) { p.OnMouse = true; p.Wheel = null; p.Typing = null; p.HoldA = p.HoldX = false; p.Before = 0; }
    }

    private static void ReadMouse(Player p) {
        Real = true;
        try {
            Vector3 m = Input.mousePosition;
            var at = new Vector2(m.x, Split.FullH - 1f - m.y) - p.Region.position;
            p.Pointer.Pos = Merge.Whole ? at : new Vector2(Mathf.Clamp(at.x, 0, p.Region.width - 1), Mathf.Clamp(at.y, 0, p.Region.height - 1));
            // In somebody else's part the mouse does nothing. Right past the edge it still pushes the view.
            var r = p.Region; float off = Mathf.Max(Mathf.Max(-at.x, at.x - r.width), Mathf.Max(-at.y, at.y - r.height));
            bool away = !Merge.Whole && off > 4;
            if (away && off > 40) p.Pointer.Pos = Vector2.Min(Vector2.Max(p.Pointer.Pos, new Vector2(30, 30)), r.size - new Vector2(30, 30));
            p.Pointer.Away = off > 0;
            p.Pointer.Scroll = away ? Vector2.zero : Input.mouseScrollDelta;
            for (int i = 0; i < 7; i++) {
                if (Input.GetMouseButtonDown(i)) Whole.Last = null;
                p.Pointer.Held[i] = Input.GetMouseButton(i); p.Pointer.Down[i] = !away && Input.GetMouseButtonDown(i); p.Pointer.Up[i] = Input.GetMouseButtonUp(i);
            }
        } finally { Real = false; }
    }

    internal static Pointer Virtual => Real || Split.Cur == null ? null : Split.Cur.Pointer;
    internal static bool NoKeyboard => !Real && Split.Cur?.Pad != null;
}

[HarmonyPatch(typeof(Input))]
internal static class Input_Patches {
    [HarmonyPrefix, HarmonyPatch(nameof(Input.mousePosition), MethodType.Getter)]
    private static bool Pos(ref Vector3 __result) {
        if (Inputs.Virtual is not { } v) return true;
        var r = Split.Cur.Region;
        __result = Inputs.OnWhole ? new Vector3(r.x + v.Pos.x, Split.FullH - 1f - r.y - v.Pos.y, 0f) : new Vector3(v.Pos.x, r.height - 1f - v.Pos.y, 0f);
        return false;
    }

    [HarmonyPrefix, HarmonyPatch(nameof(Input.mouseScrollDelta), MethodType.Getter)]
    private static bool Scroll(ref Vector2 __result) { if (Inputs.Virtual is not { } v) return true; __result = v.Scroll; return false; }

    [HarmonyPrefix, HarmonyPatch(nameof(Input.GetMouseButton), typeof(int))]
    private static bool Held(int button, ref bool __result) { if (Inputs.Virtual is not { } v) return true; __result = button < 7 && v.Held[button]; return false; }

    [HarmonyPrefix, HarmonyPatch(nameof(Input.GetMouseButtonDown), typeof(int))]
    private static bool Down(int button, ref bool __result) { if (Inputs.Virtual is not { } v) return true; __result = button < 7 && v.Down[button]; return false; }

    [HarmonyPrefix, HarmonyPatch(nameof(Input.GetMouseButtonUp), typeof(int))]
    private static bool Up(int button, ref bool __result) { if (Inputs.Virtual is not { } v) return true; __result = button < 7 && v.Up[button]; return false; }

}

/// Their Shift is the left stick, held in.
[HarmonyPatch(typeof(Input), nameof(Input.GetKey), typeof(KeyCode))]
internal static class Input_Shift {
    private static void Postfix(KeyCode key, ref bool __result) {
        if (!Inputs.NoKeyboard || Split.Cur.Pointer.Mods != EventModifiers.Shift || key == KeyCode.None) return;
        __result = key is KeyCode.LeftShift or KeyCode.RightShift
                   || RimWorld.KeyBindingDefOf.QueueOrder is { } q && (key == KeyPrefs.KeyPrefsData.GetBoundKeyCode(q, KeyPrefs.BindingSlot.A) || key == KeyPrefs.KeyPrefsData.GetBoundKeyCode(q, KeyPrefs.BindingSlot.B));
    }
}

/// Controller players have no keyboard.
[HarmonyPatch]
internal static class Input_Keys {
    // One method per patch attribute: of several on the same method, Harmony only uses the last.
    private static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods() {
        foreach (var n in new[] { nameof(Input.GetKey), nameof(Input.GetKeyDown), nameof(Input.GetKeyUp) }) yield return AccessTools.Method(typeof(Input), n, new[] { typeof(KeyCode) });
        foreach (var n in new[] { "GetKeyRaw", "GetKeyDownRaw", "GetKeyUpRaw", "GetKeyRepeatRaw" }) yield return AccessTools.Method(typeof(Input), n);
    }

    private static bool Prefix(ref bool __result) { if (!Inputs.NoKeyboard) return true; __result = false; return false; }
}

/// Wide lists such as the research tree turn the mouse wheel's up and down into sideways. A stick has a sideways of its own,
/// which the list itself understands.
[HarmonyPatch(typeof(Widgets), nameof(Widgets.ScrollHorizontal))]
internal static class Scroll_Sideways {
    private static bool Prefix(Rect outRect) { if (Split.Cur?.Pad == null) return true; Nav.RecordWide(outRect); return false; }
}

/// The game sets its cursor again with every change of its options. While it is hidden it stays so.
[HarmonyPatch]
internal static class Cursor_StaysHidden {
    private static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods() => new[] { AccessTools.Method(typeof(CustomCursor), nameof(CustomCursor.Activate)), AccessTools.Method(typeof(CustomCursor), nameof(CustomCursor.Deactivate)) };
    private static bool Prefix() => !Inputs.Hidden;
}
