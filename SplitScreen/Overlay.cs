using UnityEngine;
using Verse;

using static SplitScreen.Lang;

namespace SplitScreen;

/// What the mod draws over the game: cursors, the highlight, wheels, dividers and notices.
public static class Overlay {
    private static Texture2D dot, disc, cursor;
    private static readonly Texture2D[] wedges = new Texture2D[Wheel.PerPage + 1];
    public static Texture2D Dot => dot ??= Make(64, (r, _) => Edge(0.8f - r, 64));
    private static Texture2D Disc => disc ??= Make(512, (r, _) => Edge(0.99f - r, 512) * Edge(r - 0.36f, 512));
    private static Texture2D Cursor => cursor ??= Make(64, (r, a) => Mathf.Max(Edge(0.95f - r, 64) * Edge(r - 0.74f, 64) * (Mathf.Abs(Mathf.DeltaAngle(a % 90f, 45f)) < 27f ? 1 : 0), Edge(0.14f - r, 64)));

    internal static float Edge(float d, int size) => Mathf.Clamp01(d * size / 2f + 0.5f);

    /// White, with the alpha given by the distance from the middle (1 at the edge) and the angle (0 at the top, clockwise).
    internal static Texture2D Make(int size, System.Func<float, float, float> alpha) {
        var t = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "SplitScreen", wrapMode = TextureWrapMode.Clamp };
        var px = new Color[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++) {
                float dx = (x + 0.5f) / size * 2 - 1, dy = (y + 0.5f) / size * 2 - 1;
                px[y * size + x] = new Color(1, 1, 1, alpha(Mathf.Sqrt(dx * dx + dy * dy), Mathf.Repeat(Mathf.Atan2(dx, dy) * Mathf.Rad2Deg, 360f)));
            }
        t.SetPixels(px);
        t.Apply();
        return t;
    }

    private static Texture2D Wedge(int n) => wedges[n] ??= Make(512, (r, a) => Edge(0.98f - r, 512) * Edge(r - 0.37f, 512) * (n == 1 ? 1 : Edge((180f / n - 1f - Mathf.Abs(Mathf.DeltaAngle(a, 0))) / 57.3f * r, 512)));

    /// In a player's context, after their windows.
    public static void Draw(Player p) {
        UI.ApplyUIScale();
        float s = Prefs.UIScale;
        GUI.color = Color.white; Text.Font = GameFont.Small; Text.Anchor = TextAnchor.UpperLeft;
        if (p.Pad != null && p.Wheel == null) {
            if (p.Nav.Focus is { } f && p.Mode == PadMode.Window) {
                GUI.color = p.Color;
                Widgets.DrawBox(new Rect(f.x / s - 2, f.y / s - 2, f.width / s + 4, f.height / s + 4), 2);
            } else if (p.Mode == PadMode.Map && !Covered(p)) {
                var at = p.Pointer.Pos / s;
                GUI.color = new Color(0, 0, 0, 0.55f); GUI.DrawTexture(new Rect(at.x - 17, at.y - 17, 34, 34), Cursor);
                GUI.color = p.Color; GUI.DrawTexture(new Rect(at.x - 15, at.y - 15, 30, 30), Cursor);
            }
        }
        if (p.Wheel != null) DrawWheel(p, p.Wheel);
        Hints.Draw(p);
        // The divider: a line on every side that borders on another player.
        GUI.color = new Color(0.05f, 0.05f, 0.05f, Merge.Divider);
        float tall = UI.screenHeight - (p != Whole.P && Hints.Spanning ? 35 : 0); // a bar over both is not cut in two
        if (p.Region.x > 0) GUI.DrawTexture(new Rect(0, 0, 1, tall), BaseContent.WhiteTex);
        if (p.Region.xMax < Split.FullW) GUI.DrawTexture(new Rect(UI.screenWidth - 1, 0, 1, tall), BaseContent.WhiteTex);
        if (p.Region.y > 0) GUI.DrawTexture(new Rect(0, 0, UI.screenWidth, 1), BaseContent.WhiteTex);
        if (p.Region.yMax < Split.FullH) GUI.DrawTexture(new Rect(0, UI.screenHeight - 1, UI.screenWidth, 1), BaseContent.WhiteTex);
        if (Shared.ToastText != null && Time.unscaledTime < Shared.ToastUntil) {
            float a = Mathf.Clamp01((Shared.ToastUntil - Time.unscaledTime) * 2f), w = Text.CalcSize(Shared.ToastText).x + 24;
            var r = new Rect((UI.screenWidth - w) / 2, UI.screenHeight * 0.17f, w, 28);
            GUI.color = new Color(0.08f, 0.09f, 0.1f, 0.85f * a); GUI.DrawTexture(r, BaseContent.WhiteTex);
            GUI.color = Shared.ToastColor with { a = a }; Text.Anchor = TextAnchor.MiddleCenter; Widgets.Label(r, Shared.ToastText);
        }
        else if (p != Whole.P && Asks.WaitingFor(p) is { } busy) {
            string text = T("WaitingFor", busy.Name); float w = Text.CalcSize(text).x + 24;
            var r = new Rect((UI.screenWidth - w) / 2, UI.screenHeight * 0.17f, w, 28);
            GUI.color = new Color(0.08f, 0.09f, 0.1f, 0.85f); GUI.DrawTexture(r, BaseContent.WhiteTex);
            GUI.color = busy.Color; Text.Anchor = TextAnchor.MiddleCenter; Widgets.Label(r, text);
        }
        GUI.color = Color.white; Text.Anchor = TextAnchor.UpperLeft;
        p.Typing?.Draw(p); // over the notices, which would hide keys of it
    }

    /// On a joined picture a cursor can be where somebody else has a window open: then it is under it.
    private static bool Covered(Player p) {
        if (!Merge.Whole || p == Whole.P) return false;
        var at = p.Region.position + p.Pointer.Pos;
        foreach (var o in Split.Players) {
            if (o == p || o.Ui == null || !o.Region.Contains(at)) continue;
            var there = (at - o.Region.position) / (Prefs.UIScale / p.Scale * o.Scale);
            foreach (var w in o.Ui.windows.windows) if (w is not ImmediateWindow && w.windowRect.Contains(there)) return true;
        }
        return false;
    }

    private static Texture2D arrow;
    private static Texture2D Arrow => arrow ??= Make(64, (r, a) => { float x = Mathf.Sin(a / 57.3f) * r, y = Mathf.Cos(a / 57.3f) * r; return Edge(0.8f - y - 2f * Mathf.Abs(x), 64) * Edge(y + 0.4f + 0.5f * (0.6f - Mathf.Abs(x)), 64); });

    /// Whether a player's cursor is on their interface and not on the map.
    private static bool InMenu(Player p, Player o) =>
        o.Wheel != null || o.Typing != null || o.Pad != null && o.Mode == PadMode.Window || o.Ui != null && o.Ui.windows.GetWindowAt(o.Pointer.Pos / (Prefs.UIScale / p.Scale * o.Scale)) != null;

    /// Arrows at the edge towards the other players' cursors on the same map, or marks on them where they can be seen.
    internal static void Others(Player p) {
        float s = Prefs.UIScale, per = 2f * p.Driver.rootSize / p.Region.height;
        foreach (var o in Split.Players) {
            if (o == p || o.Map != p.Map) continue;
            bool busy = InMenu(p, o); // then the cursor is on no place of the map, but the arrow still leads to what they look at
            Vector3 d = (busy ? o.Driver.rootPos : Shared.WorldCursor(o)) - p.Driver.rootPos;
            var at = new Vector2(d.x, -d.z) / per / s; var half = new Vector2(UI.screenWidth, UI.screenHeight) / 2f;
            float over = Mathf.Max(Mathf.Abs(at.x) / (half.x - 22f), Mathf.Abs(at.y) / (half.y - 110f));
            GUI.color = o.Color with { a = 0.85f };
            if (over <= 1) { if (busy) continue; at += half; GUI.DrawTexture(new Rect(at.x - 5, at.y - 5, 10, 10), Dot); continue; }
            at = half + at / over;
            var before = GUI.matrix;
            UI.RotateAroundPivot(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, at);
            GUI.DrawTexture(new Rect(at.x - 13, at.y - 13, 26, 26), Arrow);
            GUI.matrix = before;
        }
        GUI.color = Color.white;
    }

    private static void DrawWheel(Player p, Wheel w) {
        float radius = Mathf.Min(Mathf.Min(UI.screenWidth, UI.screenHeight) * 0.42f, 250f);
        var c = new Vector2(UI.screenWidth / 2f, UI.screenHeight / 2f);
        var all = new Rect(c.x - radius, c.y - radius, radius * 2, radius * 2);
        GUI.color = new Color(0.08f, 0.09f, 0.11f, 0.9f);
        GUI.DrawTexture(all, Disc);
        GUI.DrawTexture(new Rect(c.x - radius * 0.35f, c.y - radius * 0.35f, radius * 0.7f, radius * 0.7f), Core);
        int n = w.CountOnPage;
        if (w.Current is { } cur) {
            GUI.color = cur.Disabled ? new Color(0.4f, 0.4f, 0.4f, 0.35f) : p.Color with { a = 0.55f };
            var before = GUI.matrix;
            UI.RotateAroundPivot(w.Chosen * 360f / n, c);
            GUI.DrawTexture(all, Wedge(n));
            GUI.matrix = before;
        }
        float icon = radius * 0.23f;
        for (int i = 0; i < n; i++) {
            var it = w.Items[w.Page * Wheel.PerPage + i];
            float a = i * 2f * Mathf.PI / n;
            var at = c + new Vector2(Mathf.Sin(a), -Mathf.Cos(a)) * (radius * 0.69f);
            float dim = it.Disabled ? 0.4f : it.Hidden ? 0.25f : 1f;
            if (it.Icon != null) {
                GUI.color = it.IconColor with { a = dim };
                GUI.DrawTexture(new Rect(at.x - icon / 2, at.y - icon * 0.8f, icon, icon), it.Icon, ScaleMode.ScaleToFit);
            }
            GUI.color = new Color(1, 1, 1, dim);
            Text.Font = GameFont.Tiny; Text.Anchor = it.Icon != null ? TextAnchor.UpperCenter : TextAnchor.MiddleCenter;
            float lw = radius * 0.5f;
            Widgets.Label(it.Icon != null ? new Rect(at.x - lw / 2, at.y + icon * 0.22f, lw, 34) : new Rect(at.x - lw / 2, at.y - 17, lw, 34), it.Label ?? "");
        }
        Text.Anchor = TextAnchor.MiddleCenter;
        float m = radius * 0.62f;
        Text.Font = GameFont.Small; GUI.color = p.Color;
        GUI.DrawTexture(new Rect(c.x - radius * 0.34f, c.y - radius * 0.34f, radius * 0.68f, radius * 0.68f), Ring2);
        GUI.color = Color.white;
        var middle = w.Current;
        Widgets.Label(new Rect(c.x - m / 2, c.y - m / 2, m, m * 0.72f), middle == null ? w.Arranging ? T("Arrange") : w.Title : middle.Label + (w.Carrying ? "\n" + T("Moving") : middle.Hidden ? "\n" + T("Hidden") : middle.Note.NullOrEmpty() ? "" : "\n" + middle.Note.Truncate(m)));
        if (w.Pages > 1) { Text.Font = GameFont.Tiny; GUI.color = new Color(1, 1, 1, 0.7f); Widgets.Label(new Rect(c.x - m / 2, c.y + m * 0.22f, m, 20), "LB  " + (w.Page + 1) + " / " + w.Pages + "  RB"); }
        Text.Font = GameFont.Small;
    }

    private static Texture2D core;
    private static Texture2D Core => core ??= Make(256, (r, _) => Edge(0.97f - r, 256));
    private static Texture2D ring2;
    private static Texture2D Ring2 => ring2 ??= Make(256, (r, _) => Edge(0.98f - r, 256) * Edge(r - 0.95f, 256));
}
