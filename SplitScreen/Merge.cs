using HarmonyLib;
using UnityEngine;
using Verse;

namespace SplitScreen;

public enum CameraMode { Auto, Split, Together }

/// Joins the players' views into one picture while they look at the same place, and parts them again. Every player has a place
/// that they want to look at. While joined, all show their slice of one view around the middle of those places.
public static class Merge {
    public static CameraMode Mode { get => Settings.Cur.cameras; set => Settings.Cur.cameras = value; }
    public static bool On { get; private set; }         // joined, or on the way there
    public static float Progress { get; private set; } = 1; // of the last change, 0..1
    /// The pictures line up, so the screen is one map.
    public static bool Whole => On && Progress >= 1;
    public static float Divider => On ? 1 - Progress : 1;

    private const float JoinBelow = 0.33f, PartAbove = 0.5f, JoinWait = 0.5f, Duration = 0.4f; // the first two in screens
    private static float near, joinBelow = JoinBelow;
    private static int updated;
    private static bool parted;

    public static void Reset() { On = false; Progress = 1; near = 0; updated = 0; foreach (var p in Split.Players) p.HasPlace = false; }

    public static void NextMode(Player p) {
        Mode = (CameraMode) (((int) Mode + 1) % 3);
        near = JoinWait; joinBelow = JoinBelow;
        SplitScreenMod.Save();
        Shared.Toast(p, Mode switch { CameraMode.Auto => "set cameras: join when close", CameraMode.Split => "set cameras: always split", _ => "set cameras: always together" });
    }

    private static float PerPixel(Player p) => 2f * p.Driver.rootSize / p.Region.height;
    /// From the middle of the screen to the middle of the player's part, on the map.
    private static Vector3 Offset(Player p, float per) => new((p.Region.center.x - Split.FullW / 2f) * per, 0, -(p.Region.center.y - Split.FullH / 2f) * per);

    // ---------------------------------------------------------------- around CameraDriver.Update

    /// The game moves the player's wish, not what they see.
    public static void Before(Player p) {
        var d = p.Driver;
        if (!p.HasPlace) { p.HasPlace = true; p.Shown = p.Place = d.rootPos; }
        p.Place += d.rootPos - p.Shown; // what moved it since: a jump, a controller
        p.PlaceBefore = p.Place; p.SizeBefore = d.rootSize;
        d.rootPos = p.Place;
    }

    public static void After(Player p) {
        p.Place = p.Driver.rootPos;
        p.Driver.rootPos = p.Shown;
        if (++updated < Split.Players.Count) return;
        updated = 0;
        Step();
    }

    /// A jump names a place, which is what the player wants to see, wherever their slice is.
    public static void Jumped(Player p) { if (p.HasPlace) p.Shown = p.Place = p.Driver.rootPos; }

    private static void Step() {
        var all = Split.Players; var first = all[0];
        bool sameMap = true;
        Player mover = null; float most = 1e-4f;
        foreach (var p in all) {
            sameMap &= p.Map == first.Map;
            float m = (p.Place - p.PlaceBefore).sqrMagnitude; if (m > most) { most = m; mover = p; }
        }
        if (On) ShareZoom();
        float per = PerPixel(first), low = per, high = per;
        foreach (var p in all) { low = Mathf.Min(low, PerPixel(p)); high = Mathf.Max(high, PerPixel(p)); }
        if (!On) per = Mathf.Sqrt(low * high);
        float apart = 0;
        foreach (var a in all) foreach (var b in all) apart = Mathf.Max(apart, Apart(a, b, per));

        // After parting they have to come closer again, or be well apart first, so that the views don't flap.
        if (!On && parted) { parted = false; joinBelow = Mathf.Clamp(apart - 0.12f, 0.04f, JoinBelow); }
        else if (!On && apart > 0.45f) joinBelow = JoinBelow;

        bool want = sameMap && Mode != CameraMode.Split && (Mode == CameraMode.Together || (On ? apart < PartAbove : apart < joinBelow && high / low < 1.35f));
        near = want && !On ? near + Time.unscaledDeltaTime : 0;
        if (On && !want) Change(false);
        else if (!On && want && (near >= JoinWait || Mode == CameraMode.Together)) { Change(true); foreach (var p in all) SetSize(p, per); }

        if (On && Mode == CameraMode.Together) {
            // Whoever moves takes the others along.
            mover ??= first;
            foreach (var p in all) {
                var d = p.Place - mover.Place; float mx = PartAbove * Split.FullW * per, mz = PartAbove * Split.FullH * per;
                p.Place = mover.Place + new Vector3(Mathf.Clamp(d.x, -mx, mx), 0, Mathf.Clamp(d.z, -mz, mz));
            }
        }
        Progress = Mathf.Min(1, Progress + Time.unscaledDeltaTime / Duration);
        float t = Mathf.SmoothStep(0, 1, Progress);
        Vector3 middle = default;
        foreach (var p in all) middle += p.Place / all.Count;
        foreach (var p in all) {
            var d = p.Driver;
            Vector3 cursor = Shared.WorldCursor(p);
            float size = d.rootSize;
            Vector3 at = On ? middle + Offset(p, PerPixel(p)) : p.Place;
            if (Progress < 1) { at = Vector3.Lerp(p.From, at, t); d.rootSize = Mathf.Lerp(p.FromSize, size, t); }
            d.rootPos = at;
            d.ApplyPositionToGameObject();
            p.Shown = d.rootPos;
            if (Progress < 1 && p.Pad != null && p.Mode == PadMode.Map) { // the cursor stays at its place on the map
                float q = PerPixel(p);
                p.Pointer.Pos = p.Region.size / 2f + new Vector2(cursor.x - at.x, at.z - cursor.z) / q;
            }
            if (Progress < 1) d.rootSize = size;
        }
        CameraDriver.lastViewRectGetFrame = -1;
        Current.SubcameraDriver.UpdatePositions(first.Camera);
    }

    private static float Apart(Player a, Player b, float per) {
        var d = a.Place - b.Place;
        return Mathf.Max(Mathf.Abs(d.x) / (Split.FullW * per), Mathf.Abs(d.z) / (Split.FullH * per));
    }

    private static void Change(bool on) {
        On = on; Progress = 0; near = 0; parted = !on;
        foreach (var p in Split.Players) {
            p.From = p.Shown; p.FromSize = p.Driver.rootSize;
            if (on || p.Pad == null) continue;
            // The player's own view has to show what their cursor is at.
            var c = Shared.WorldCursor(p); float per = PerPixel(p), mx = p.Region.width * 0.3f * per, mz = p.Region.height * 0.3f * per;
            p.Place = new Vector3(Mathf.Clamp(p.Place.x, c.x - mx, c.x + mx), p.Place.y, Mathf.Clamp(p.Place.z, c.z - mz, c.z + mz));
        }
    }

    /// While joined, whoever zooms does it for all, around their own pointer.
    private static void ShareZoom() {
        Player zoomer = null; float most = 1e-5f;
        foreach (var p in Split.Players) { float r = Mathf.Abs(p.Driver.rootSize / p.SizeBefore - 1); if (r > most) { most = r; zoomer = p; } }
        if (zoomer == null) return;
        float now = PerPixel(zoomer), before = 2f * zoomer.SizeBefore / zoomer.Region.height;
        foreach (var p in Split.Players) if (p != zoomer) {
            p.Driver.rootSize = now * p.Region.height / 2f;
            p.Driver.desiredSize = zoomer.Driver.desiredSize * p.Region.height / zoomer.Region.height;
        }
        if (!Prefs.ZoomToMouse) return;
        var cursor = zoomer.Pointer.Pos - zoomer.Region.size / 2f;
        var own = new Vector3(cursor.x, 0, -cursor.y) * (before - now);
        var whole = own + Offset(zoomer, before - now);
        foreach (var p in Split.Players) p.Place += p == zoomer ? whole - own : whole;
    }

    private static void SetSize(Player p, float per) { p.Driver.rootSize = p.Driver.desiredSize = per * p.Region.height / 2f; }

    /// The part of the map on the whole screen, for what a player draws outside of their own part.
    public static void ShowWholeRect() {
        var first = Split.Players[0]; float per = PerPixel(first);
        Vector3 c = first.Shown - Offset(first, per); float w = Split.FullW * per / 2, h = Split.FullH * per / 2;
        CameraDriver.lastViewRect = new CellRect { minX = Mathf.FloorToInt(c.x - w - 1), maxX = Mathf.CeilToInt(c.x + w), minZ = Mathf.FloorToInt(c.z - h - 1), maxZ = Mathf.CeilToInt(c.z + h) };
        CameraDriver.lastViewRectGetFrame = Time.frameCount;
    }

    /// Another player's window is under this player's pointer.
    public static bool OverOthersWindow(Player p) {
        if (!Whole) return false;
        Vector2 at = p.Region.position + p.Pointer.Pos;
        foreach (var o in Split.Players) if (o != p && o.Region.Contains(at) && o.Ui.windows.GetWindowAt((at - o.Region.position) / (Prefs.UIScale / p.Scale * o.Scale)) != null) return true;
        return false;
    }
}

[HarmonyPatch(typeof(CameraDriver), nameof(CameraDriver.JumpToCurrentMapLoc), typeof(Vector3))]
internal static class Merge_Jump {
    private static void Postfix(CameraDriver __instance) { if (Split.Active && Split.OwnerOf(__instance) is { } p) Merge.Jumped(p); }
}

/// Pushing the mouse against the screen's edge moves the view; while joined, the edge is that of the whole screen.
[HarmonyPatch(typeof(CameraDriver), nameof(CameraDriver.CalculateCurInputDollyVect))]
internal static class Merge_EdgeScroll {
    private static void Prefix(out (int w, int h) __state) {
        __state = (UI.screenWidth, UI.screenHeight);
        if (!Merge.Whole || Split.Cur == null) return;
        UI.screenWidth = Mathf.RoundToInt(Split.FullW / Prefs.UIScale); UI.screenHeight = Mathf.RoundToInt(Split.FullH / Prefs.UIScale);
        Inputs.OnWhole = true;
    }
    private static void Finalizer((int w, int h) __state) { (UI.screenWidth, UI.screenHeight) = __state; Inputs.OnWhole = false; }
}
