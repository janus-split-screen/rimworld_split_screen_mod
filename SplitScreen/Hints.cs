using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

using static SplitScreen.Lang;

namespace SplitScreen;

/// Tells controller players which button does what right now, and keeps the keyboard's shortcuts away from them.
public static class Hints {
    private static readonly List<(Btn[] b, string text)> list = new();
    private static void Add(string text, params Btn[] b) => list.Add((b, text));

    // ---------------------------------------------------------------- what can be done, the most important first

    private static void Collect(Player p) {
        list.Clear();
        if (p.Wheel is { } wheel) {
            if (wheel.Arranging) { Add(wheel.Carrying ? T("PutDown") : T("PickUp"), Btn.A); if (!wheel.Carrying) Add(wheel.Current?.Hidden == true ? T("Show") : T("Hide"), Btn.X); Add(T("Page"), Btn.LB, Btn.RB); Add(T("Done"), Btn.B); return; }
            Add(T("Choose"), Btn.A); Add(T("Close"), Btn.B);
            if (wheel.Pages > 1) Add(T("More"), Btn.LB, Btn.RB);
            if (wheel.Owner != null) Add(T("Arrange"), Btn.Y);
            if (wheel.Current?.Remove != null) Add(T("RemoveMark"), Btn.Y);
            return;
        }
        if (p.Typing != null) { Add(T("Type"), Btn.A); Add(T("Delete"), Btn.X); Add(T("Space"), Btn.Y); Add(p.Typing.ShiftName, Btn.LB); if (p.Typing.Pages > 1) Add(T("Letters"), Btn.RB); Add(T("Done"), Btn.B); return; }
        bool playing = Verse.Current.ProgramState == ProgramState.Playing;
        var window = p.Nav.Target();
        if (p == Whole.P && p.Free && playing && Find.TilePicker.Active) { Add(T("ChoosePlace"), Btn.A); Add(T("Next"), Btn.Start); Add(T("Cancel"), Btn.B); Add(T("Zoom"), Btn.LT, Btn.RT); return; }
        if (p == Whole.P && p.Free) {
            Add(window is Page_SelectStartingSite ? T("ChoosePlace") : T("Select"), Btn.A);
            if (playing) { Add(T("Actions"), Btn.Y); Add(T("Back"), Btn.B); Add(T("Menu"), Btn.Start); Add(T("GoTo"), Btn.Select); }
            else { Add(T("Next"), Btn.Start); Add(T("Buttons"), Btn.Up, Btn.Down); Add(T("Back"), Btn.B); }
            Add(T("Zoom"), Btn.LT, Btn.RT);
            return;
        }
        if (window != null && window == p.FreeIn) {
            Add(T("Press"), Btn.A); Add(T("RightClick"), Btn.X); Add(T("Back"), Btn.B);
            if (!p.Nav.Nothing(window)) Add(T("Highlight"), Btn.RS);
            if (playing) Add(T("Menu"), Btn.Start);
            return;
        }
        if (p.Mode == PadMode.Window) {
            switch (p.Nav.FocusKind) {
                case Nav.Kind.Slider or Nav.Kind.End: Add(T("Change"), Btn.Left, Btn.Right); break;
                case Nav.Kind.Text: Add(T("Type"), Btn.A); break;
                case Nav.Kind.Cell: if (window is MainTabWindow_Work) { if (Find.PlaySettings.useWorkPriorities) { Add(T("Raise"), Btn.A); Add(T("Lower"), Btn.X); } else Add(T("OnOff"), Btn.A); } else Add(T("Set"), Btn.A); break;
                default: Add(T("Choose"), Btn.A); break;
            }
            Research.Hints(p, window, (text, b) => list.Add((b, text)));
            if (window is Page_ConfigureStartingPawns page) {
                Add(T("Randomize"), Btn.Y); Add(page.curPawnIndex < Find.GameInitData.startingPawnCount ? T("LeaveBehind") : T("TakeAlong"), Btn.X); Add(T("Person"), Btn.LB, Btn.RB);
            }
            if (window is IInspectPane) { Add(T("Tabs"), Btn.LB, Btn.RB); Add(T("Actions"), Btn.Y); }
            if (window != null) { Add(window is Page ? T("PreviousPage") : T("Back"), Btn.B); if (window is not FloatMenu) Add(T("FreeCursor"), Btn.RS); }
            if (window is IInspectPane && sel1(p)) Add(T("NextPerson"), Btn.LS);
            if (!playing && window is Page) Add(window is Page_ConfigureStartingPawns ? T("StartGame") : T("Next"), Btn.Start);
            if (p.Nav.Tabs.Count > 1 && window is not Page_ConfigureStartingPawns) { if (window is MainTabWindow or IInspectPane) Add(T("PagesHere"), Btn.LT, Btn.RT); else Add(T("Pages"), Btn.LB, Btn.RB); }
            if (playing) Add(T("Menu"), Btn.Start);
            return;
        }
        if (p.Ui == null) return;
        var tool = p.Ui.mapUI.designatorManager.SelectedDesignator; var sel = p.Ui.mapUI.selector;
        if (p.Steered != null) { Add(T("DoAttack"), Btn.X); Add(T("LetGo"), Btn.B); Add(T("Actions"), Btn.Y); Add(T("NextPerson"), Btn.LB, Btn.RB); }
        else if (p.Ui.mapUI.targeter.IsTargeting) { Add(T("Target"), Btn.A); Add(T("Cancel"), Btn.B); }
        else if (tool != null) {
            Add(T("PlaceDrag"), Btn.A);
            if (Pads.Turns(tool)) Add(T("Turn"), Btn.LB, Btn.RB); else if (Pads.Shapes(tool)) Add(T("Shape"), Btn.LB, Btn.RB);
            if (tool is Designator_Mine && VeinKey) Add(T("WholeVein"), Btn.LS);
            Add(T("PutAway"), Btn.B);
            if (p != Whole.P) Add(T("ItemOptions"), Btn.Y);
        } else {
            bool ours = false, drafted = false;
            foreach (var o in sel.SelectedObjects) if (o is Pawn q && Pads.Drafts(q)) { ours = true; drafted |= q.Drafted; }
            bool more = p.Pointer.Mods == EventModifiers.Shift;
            Add(more ? T("SelectMore") : T("Select"), Btn.A);
            if (ours) { Add(more ? T("QueueOrder") : T("Order"), Btn.X); if (!more) Add(T("HoldQueue"), Btn.LS); }
            if (p.Commands.Count > 0) Add(T("Actions"), Btn.Y);
            if (ours) Add(sel.SingleSelectedThing is Pawn who && Steer.Can(who) ? T("HoldControl", T(drafted ? "Undraft" : "Draft")) : T(drafted ? "Undraft" : "Draft"), Btn.Up);
            if (sel.NumSelected > 0) { Add(T("Details"), Btn.Left); Add(T("Deselect"), Btn.B); }
        }
        Add(T("Menu"), Btn.Start); Add(T("GoTo"), Btn.Select); if (p.Steered == null && !Pads.Turns(tool) && !Pads.Shapes(tool)) Add(T("Colonists"), Btn.LB, Btn.RB);
        Add(Find.TickManager.Paused ? T("Resume") : T("Pause"), Btn.Down);
        Add(T("Zoom"), Btn.LT, Btn.RT);
    }

    /// Mine Sight marks a whole vein while a key is held, which is Shift unless somebody has changed it.
    private static bool VeinKey => vein ??= ModsConfig.IsActive("rabiosus.minesight");
    private static bool? vein;

    // ---------------------------------------------------------------- drawing, in a player's context

    private static bool sel1(Player p) => p.Ui?.mapUI.selector.SingleSelectedThing is Pawn { IsColonist: true };

    /// The tabs about the selection: which one is open, and how to get to the others.
    private static void PaneTabs(Player p, IInspectPane pane) {
        var tabs = Nav.PaneTabs(pane);
        if (tabs.Count == 0) return;
        float right = InspectPaneUtility.PaneWidthFor(pane), y = pane.PaneTopY - 30f;
        if (Nav.OpenTab(pane) is { } r) {
            GUI.color = p.Color with { a = 0.3f }; GUI.DrawTexture(r, BaseContent.WhiteTex);
            GUI.color = p.Color; GUI.DrawTexture(new Rect(r.x, r.y, r.width, 3), BaseContent.WhiteTex);
        }
        GUI.color = new Color(0.08f, 0.09f, 0.11f, 0.97f); GUI.DrawTexture(new Rect(right, y, 84, 30), BaseContent.WhiteTex);
        Glyph(p, Btn.LB, new Rect(right + 5, y + 4, 35, 22)); Glyph(p, Btn.RB, new Rect(right + 44, y + 4, 35, 22));
        GUI.color = Color.white; Text.Anchor = TextAnchor.UpperLeft;
    }

    public static bool For(Player p) => p?.Pad != null && Settings.Cur.hints;

    /// Letters and buttons of one size, and over how many lines.
    private readonly record struct Fit(int Font, float Glyph, float Gap, int Lines);
    // Smaller until it all fits: first on one line, then on two in the same height.
    private static readonly Fit[] fits = { new(14, 22, 18, 1), new(14, 22, 10, 1), new(12, 22, 10, 1), new(13, 16, 10, 2), new(12, 15, 8, 2), new(11, 14, 8, 2) };
    private static readonly Fit[] halves = { new(13, 16, 14, 1), new(12, 15, 10, 1), new(11, 14, 8, 1) }; // a line of half the height

    private const float Height = 35, Between = 30;

    /// What each player was last told, for the bars that show more than one player's.
    private static readonly Dictionary<Player, (int frame, List<(Btn[] b, string text)> list)> told = new();

    /// Whether the bar reaches over both players: it takes two of them next to each other.
    public static bool Spanning => Settings.Cur.hintLayout != HintLayout.PerPlayer && Verse.Current.ProgramState == ProgramState.Playing
        && Split.Players.Count == 2 && Split.Players[0].Region.y == Split.Players[1].Region.y && For(Split.Players[0]) && For(Split.Players[1]);

    public static void Draw(Player p) {
        if (!For(p) || Event.current.type != EventType.Repaint) return;
        if (Verse.Current.ProgramState == ProgramState.Playing && (Verse.Current.Game?.World == null || p != Whole.P && !Find.Maps.Contains(p.Map))) return; // the last frame of a game that is being left
        if (p.Wheel == null && p.Mode == PadMode.Window && p.Nav.Target() is { } open) { if (open is IInspectPane about) PaneTabs(p, about); else if (open is MainTabWindow tab) Header(p, tab); }
        Collect(p);
        told[p] = (Time.frameCount, new(list));
        if (Spanning && p != Whole.P) {
            Player one = Split.Players[0], two = Split.Players[1];
            if (told.TryGetValue(one, out var a) && told.TryGetValue(two, out var b) && Time.frameCount - a.frame < 3 && Time.frameCount - b.frame < 3) {
                float across = Split.FullW / Prefs.UIScale;
                var whole = new Rect(-p.Region.x / Prefs.UIScale, UI.screenHeight - Height, across, Height); // each draws their part of it
                if (Settings.Cur.hintLayout == HintLayout.Rows) Rows(whole, (one, a.list), (two, b.list));
                else Shared(whole, (one, a.list), (two, b.list));
                Done();
                return;
            }
        }
        if (list.Count == 0) return;
        var columns = new List<(Player who, List<(Btn[] b, string text)> items)> { (p, new(list)) };
        var fit = Choose(columns, UI.screenWidth - 16);
        float w = Total(columns, fit);
        // Where the mouse has its tabs. Without those, only as wide as needed.
        bool bar = Verse.Current.ProgramState == ProgramState.Playing;
        var r = bar ? new Rect(0, UI.screenHeight - Height, UI.screenWidth, Height) : new Rect((UI.screenWidth - w) / 2 - 14, UI.screenHeight - (Whole.World ? 103 : 43), w + 28, Height); // over the planet, the page has its buttons there
        Back(r);
        Top(r.x, r.y, r.width, p.Color);
        Columns(columns, fit, bar ? (UI.screenWidth - w) / 2 : r.x + 14, r.y);
        Done();
    }

    private static void Done() { GUI.color = Color.white; Text.Font = GameFont.Small; Text.Anchor = TextAnchor.UpperLeft; }

    private static void Back(Rect r) { GUI.color = new Color(0.08f, 0.09f, 0.11f, 0.94f); GUI.DrawTexture(r, BaseContent.WhiteTex); }
    private static void Top(float x, float y, float w, Color c) { GUI.color = c with { a = 0.8f }; GUI.DrawTexture(new Rect(x, y, w, 2), BaseContent.WhiteTex); }

    /// One bar for both: what they have in common stands once, in the middle.
    private static void Shared(Rect r, (Player who, List<(Btn[] b, string text)> items) one, (Player who, List<(Btn[] b, string text)> items) two) {
        static bool Same((Btn[] b, string text) x, (Btn[] b, string text) y) => x.text == y.text && x.b.SequenceEqual(y.b);
        var both = one.items.FindAll(x => two.items.Exists(y => Same(x, y)));
        var columns = new List<(Player who, List<(Btn[] b, string text)> items)> {
            (one.who, one.items.FindAll(x => !both.Exists(y => Same(x, y)))), (null, both), (two.who, two.items.FindAll(x => !both.Exists(y => Same(x, y)))) };
        columns.RemoveAll(c => c.items.Count == 0);
        var fit = Choose(columns, r.width - 16);
        float x = r.x + (r.width - Total(columns, fit)) / 2, from = r.x;
        Back(r);
        for (int i = 0; i < columns.Count; i++) {
            var (who, items) = columns[i];
            float w = Wide(who ?? one.who, items, fit), to = i == columns.Count - 1 ? r.xMax : x + w + Between / 2;
            Top(from, r.y, to - from, who?.Color ?? Color.gray);
            if (i > 0) { GUI.color = new Color(1, 1, 1, 0.3f); GUI.DrawTexture(new Rect(from, r.y + 7, 1, r.height - 12), BaseContent.WhiteTex); }
            Column(who ?? one.who, items, fit, x, r.y);
            x += w + Between; from = to;
        }
    }

    /// A line for each player, over the whole width.
    private static void Rows(Rect r, params (Player who, List<(Btn[] b, string text)> items)[] rows) {
        Back(r);
        float h = (r.height - 2) / rows.Length, name = 0;
        foreach (var (who, _) in rows) name = Mathf.Max(name, Style(13, TextAnchor.MiddleLeft).CalcSize(new GUIContent(who.Name)).x);
        for (int i = 0; i < rows.Length; i++) {
            var (who, all) = rows[i];
            float y = r.y + 2 + i * h, room = r.width - name - 32;
            var items = new List<(Btn[] b, string text)>(all); var fit = halves[0];
            foreach (var f in halves) { fit = f; if (Wide(who, items, f) <= room) break; }
            while (items.Count > 1 && Wide(who, items, fit) > room) items.RemoveAt(items.Count - 1);
            GUI.color = who.Color; GUI.Label(new Rect(r.x + 8, y, name + 4, h), who.Name, Style(13, TextAnchor.MiddleLeft));
            GUI.DrawTexture(new Rect(r.x, y, 4, h - 1), BaseContent.WhiteTex);
            Line(who, items, fit, r.x + name + 24 + (room - Wide(who, items, fit)) / 2, y, h);
        }
        Top(r.x, r.y, r.width, Color.gray);
    }

    private static readonly Dictionary<(int, TextAnchor), GUIStyle> styles = new();

    /// The game's small letters at any size.
    private static GUIStyle Style(int size, TextAnchor anchor) {
        if (!styles.TryGetValue((size, anchor), out var s))
            styles[(size, anchor)] = s = new GUIStyle(Text.fontStyles[1]) { fontSize = size, alignment = anchor, wordWrap = false, clipping = TextClipping.Overflow, contentOffset = Vector2.zero };
        return s;
    }

    private static float Across(Player who, Btn b, float glyph) => Wide(who, b) ? glyph * (glyph < 20 ? 1.8f : 1.6f) : glyph;

    private static float One(Player who, (Btn[] b, string text) item, Fit fit) {
        float w = Style(fit.Font, TextAnchor.MiddleLeft).CalcSize(new GUIContent(item.text)).x + 2;
        foreach (var b in item.b) w += Across(who, b, fit.Glyph) + 3;
        return w;
    }

    private static float Length(Player who, List<(Btn[] b, string text)> items, Fit fit, int from, int to) {
        float w = -fit.Gap;
        for (int i = from; i < to; i++) w += One(who, items[i], fit) + fit.Gap;
        return Mathf.Max(0, w);
    }

    /// Where the second line begins: wherever the longer of the two is shortest. The order stays.
    private static int Break(Player who, List<(Btn[] b, string text)> items, Fit fit) {
        if (fit.Lines == 1 || items.Count < 2) return items.Count;
        int best = items.Count; float least = float.MaxValue;
        for (int k = 1; k < items.Count; k++) {
            float w = Mathf.Max(Length(who, items, fit, 0, k), Length(who, items, fit, k, items.Count));
            if (w < least) { least = w; best = k; }
        }
        return best;
    }

    private static float Wide(Player who, List<(Btn[] b, string text)> items, Fit fit) {
        int k = Break(who, items, fit);
        return Mathf.Max(Length(who, items, fit, 0, k), Length(who, items, fit, k, items.Count));
    }

    private static float Total(List<(Player who, List<(Btn[] b, string text)> items)> columns, Fit fit) {
        float w = (columns.Count - 1) * Between;
        foreach (var (who, items) in columns) w += Wide(who ?? Split.Players[0], items, fit);
        return w;
    }

    /// The largest that fits. If nothing does, the least important ones go, off the longest part.
    private static Fit Choose(List<(Player who, List<(Btn[] b, string text)> items)> columns, float room) {
        foreach (var f in fits) if (Total(columns, f) <= room) return f;
        var fit = fits[fits.Length - 1];
        while (Total(columns, fit) > room) {
            var (who, items) = columns.OrderByDescending(c => c.items.Count).First();
            if (items.Count <= 1) break;
            items.RemoveAt(items.Count - 1);
        }
        return fit;
    }

    private static void Columns(List<(Player who, List<(Btn[] b, string text)> items)> columns, Fit fit, float x, float top) {
        foreach (var (who, items) in columns) { Column(who, items, fit, x, top); x += Wide(who, items, fit) + Between; }
    }

    /// One or two lines in the height of the bar, centred under each other.
    private static void Column(Player who, List<(Btn[] b, string text)> items, Fit fit, float x, float top) {
        int k = Break(who, items, fit);
        if (k == items.Count) { Line(who, items, fit, x + (Wide(who, items, fit) - Length(who, items, fit, 0, k)) / 2, top + 2, Height - 2); return; }
        float w = Wide(who, items, fit), h = (Height - 2) / 2;
        Line(who, items.GetRange(0, k), fit, x + (w - Length(who, items, fit, 0, k)) / 2, top + 2, h);
        Line(who, items.GetRange(k, items.Count - k), fit, x + (w - Length(who, items, fit, k, items.Count)) / 2, top + 2 + h, h);
    }

    private static void Line(Player who, List<(Btn[] b, string text)> items, Fit fit, float x, float y, float h) {
        var style = Style(fit.Font, TextAnchor.MiddleLeft);
        foreach (var (b, text) in items) {
            foreach (var one in b) { float bw = Across(who, one, fit.Glyph); Glyph(who, one, new Rect(x, y + (h - fit.Glyph) / 2, bw, fit.Glyph)); x += bw + 3; }
            GUI.color = new Color(0.92f, 0.92f, 0.92f);
            float tw = style.CalcSize(new GUIContent(text)).x;
            GUI.Label(new Rect(x + 2, y, tw + 8, h), text, style);
            x += tw + 2 + fit.Gap;
        }
        GUI.color = Color.white;
    }

    /// Above an open tab: which one it is, and what is left and right of it.
    private static void Header(Player p, MainTabWindow w) {
        var defs = Nav.Cycle(w.def); int at = defs.IndexOf(w.def);
        if (at < 0 || w.windowRect.y < 32) return; // no room above it
        const float h = 32, side = 46, pad = 12;
        float width = Mathf.Min(UI.screenWidth, 760);
        float top = w.windowRect.y;
        if (w is MainTabWindow_Architect { selectedDesPanel: not null }) { // what can be built stands above the window
            top = Mathf.Min(top, ArchitectCategoryTab.InfoRect.yMin);
            foreach (var i in p.Nav.Items) if (i.Gizmo) top = Mathf.Min(top, Mathf.Max(i.Rect.yMin, i.Clip.yMin) / Prefs.UIScale); // not what is scrolled away
            top -= 4;
        }
        var r = new Rect(0, Mathf.Max(0, top - h), width, h);
        if (w.Anchor == MainTabWindowAnchor.Right) r.x = UI.screenWidth - width;
        GUI.color = new Color(0.08f, 0.09f, 0.11f, 0.97f); GUI.DrawTexture(r, BaseContent.WhiteTex);
        Glyph(p, Btn.LB, new Rect(r.x + 6, r.y + 5, 35, 22)); Glyph(p, Btn.RB, new Rect(r.xMax - 41, r.y + 5, 35, 22));
        Text.Font = GameFont.Small; Text.Anchor = TextAnchor.MiddleCenter;
        float Size(int i) => Text.CalcSize(defs[i].LabelCap).x + pad * 2;
        float mid = r.center.x, own = Size(at), left = mid - own / 2, right = mid + own / 2;
        GUI.color = p.Color; GUI.DrawTexture(new Rect(left, r.y, own, h), BaseContent.WhiteTex);
        GUI.color = new Color(0.07f, 0.08f, 0.1f); Widgets.Label(new Rect(left, r.y, own, h), defs[at].LabelCap);
        GUI.color = new Color(1, 1, 1, 0.6f);
        for (int k = 1; k <= defs.Count / 2; k++) {
            int b = (at - k + defs.Count) % defs.Count, a = (at + k) % defs.Count;
            float bw = Size(b), aw = Size(a);
            if (left - bw < r.x + side) left = float.MinValue; else { left -= bw; Widgets.Label(new Rect(left, r.y, bw, h), defs[b].LabelCap); }
            if (a == b) break;
            if (right + aw > r.xMax - side) right = float.MaxValue; else { Widgets.Label(new Rect(right, r.y, aw, h), defs[a].LabelCap); right += aw; }
        }
        GUI.color = Color.white; Text.Anchor = TextAnchor.UpperLeft;
    }

    private static bool Symbols(Player p) => (p == Whole.P ? Whole.Device : p.Own) is EvdevPad { Symbols: true };
    private static bool Wide(Player p, Btn b) => Buttons.Physical(b) is not (Btn.A or Btn.B or Btn.X or Btn.Y or Btn.Up or Btn.Down or Btn.Left or Btn.Right);

    private static Texture2D plus, cross, circle, square, triangle;
    private static (float x, float y) At(float r, float a) => (Mathf.Sin(a * Mathf.Deg2Rad) * r, Mathf.Cos(a * Mathf.Deg2Rad) * r);

    /// The button that does this, as it looks on the player's controller.
    public static void Glyph(Player p, Btn does, Rect r) {
        var b = Buttons.Physical(does); bool ps = Symbols(p);
        Text.Anchor = TextAnchor.MiddleCenter; Text.Font = GameFont.Small;
        switch (b) {
            case Btn.A or Btn.B or Btn.X or Btn.Y:
                var c = ps ? b switch { Btn.A => new Color(0.55f, 0.7f, 0.95f), Btn.B => new Color(0.95f, 0.45f, 0.45f), Btn.X => new Color(0.9f, 0.6f, 0.85f), _ => new Color(0.4f, 0.85f, 0.7f) }
                           : b switch { Btn.A => new Color(0.45f, 0.8f, 0.35f), Btn.B => new Color(0.92f, 0.35f, 0.3f), Btn.X => new Color(0.35f, 0.6f, 0.95f), _ => new Color(0.95f, 0.78f, 0.25f) };
                bool small = r.height < 20;
                GUI.color = c; GUI.DrawTexture(r.ExpandedBy(small ? 1 : 2), Overlay.Dot);
                GUI.color = new Color(0.07f, 0.08f, 0.1f);
                if (!ps) {
                    if (small) GUI.Label(r, b.ToString(), Style((int) (r.height * 0.75f), TextAnchor.MiddleCenter));
                    else Widgets.Label(new Rect(r.x, r.y + 1, r.width, r.height), b.ToString());
                    break;
                }
                GUI.DrawTexture(r.ContractedBy(r.width * 0.2f), b switch {
                    Btn.A => cross ??= Overlay.Make(64, (d, a) => { var (x, y) = At(d, a); return Overlay.Edge(0.16f - Mathf.Abs(Mathf.Abs(x) - Mathf.Abs(y)) * 0.7f, 64) * Overlay.Edge(0.95f - d, 64); }),
                    Btn.B => circle ??= Overlay.Make(64, (d, _) => Overlay.Edge(0.16f - Mathf.Abs(d - 0.72f), 64)),
                    Btn.X => square ??= Overlay.Make(64, (d, a) => { var (x, y) = At(d, a); return Overlay.Edge(0.15f - Mathf.Abs(Mathf.Max(Mathf.Abs(x), Mathf.Abs(y)) - 0.65f), 64); }),
                    _ => triangle ??= Overlay.Make(64, (d, a) => { var (x, y) = At(d, a); return Overlay.Edge(0.15f - Mathf.Abs(Mathf.Max(-y - 0.1f, y * 0.5f + Mathf.Abs(x) * 0.87f - 0.1f) - 0.38f), 64); }) });
                break;
            case Btn.Up or Btn.Down or Btn.Left or Btn.Right:
                GUI.color = new Color(0.55f, 0.57f, 0.6f);
                GUI.DrawTexture(r, plus ??= Overlay.Make(64, (d, a) => { var (x, y) = At(d, a); x = Mathf.Abs(x); y = Mathf.Abs(y); return Overlay.Edge(0.94f - Mathf.Max(x, y), 64) * Overlay.Edge(0.33f - Mathf.Min(x, y), 64); }));
                GUI.color = Color.white; float u = r.width;
                GUI.DrawTexture(b switch { Btn.Up => new Rect(r.x + u * 0.36f, r.y + u * 0.05f, u * 0.28f, u * 0.32f), Btn.Down => new Rect(r.x + u * 0.36f, r.y + u * 0.63f, u * 0.28f, u * 0.32f),
                    Btn.Left => new Rect(r.x + u * 0.05f, r.y + u * 0.36f, u * 0.32f, u * 0.28f), _ => new Rect(r.x + u * 0.63f, r.y + u * 0.36f, u * 0.32f, u * 0.28f) }, BaseContent.WhiteTex);
                break;
            default:
                float inset = r.height < 20 ? 0.5f : 2;
                GUI.color = new Color(0.8f, 0.82f, 0.85f); GUI.DrawTexture(new Rect(r.x, r.y + inset, r.width, r.height - inset * 2), BaseContent.WhiteTex);
                GUI.color = new Color(0.07f, 0.08f, 0.1f); Text.Font = GameFont.Tiny;
                if (r.height < 20) GUI.Label(r, Short(b, ps), Style((int) (r.height * 0.65f), TextAnchor.MiddleCenter));
                else Widgets.Label(new Rect(r.x - 6, r.y + 1, r.width + 12, r.height), Short(b, ps));
                break;
        }
        GUI.color = Color.white; Text.Font = GameFont.Small; Text.Anchor = TextAnchor.UpperLeft;
    }

    private static string Short(Btn b, bool ps) => b switch {
        Btn.LB => ps ? "L1" : "LB", Btn.RB => ps ? "R1" : "RB", Btn.LT => ps ? "L2" : "LT", Btn.RT => ps ? "R2" : "RT",
        Btn.LS => ps ? "L3" : "LS", Btn.RS => ps ? "R3" : "RS", Btn.Select => "Select", Btn.Start => "Start", _ => b.ToString() };

    internal static string Name(Player p, Btn does) {
        var b = Buttons.Physical(does);
        if (b is Btn.Up or Btn.Down or Btn.Left or Btn.Right) return T("D" + b);
        if (Symbols(p)) switch (b) { case Btn.A: return T("Cross"); case Btn.B: return T("Circle"); case Btn.X: return T("Square"); case Btn.Y: return T("Triangle"); }
        return Short(b, Symbols(p));
    }

    // ---------------------------------------------------------------- the game's own texts about keys

    internal static string Key(Player p, string key) => key switch {
        "TogglePause" => Name(p, Btn.Down), "MapZoom_In" => Name(p, Btn.RT), "MapZoom_Out" => Name(p, Btn.LT),
        "PreviousColonist" => Name(p, Btn.LB), "NextColonist" => Name(p, Btn.RB), "SelectNextInCell" => Name(p, Btn.Right),
        "Designator_RotateLeft" or "Designator_PreviousDrawStyle" => Name(p, Btn.LB), "Designator_RotateRight" or "Designator_NextDrawStyle" => Name(p, Btn.RB), // drawn over the arrows themselves
        "Accept" => Name(p, Btn.A), "Cancel" => Name(p, Btn.B), _ => "?" }; // the game leaves out lines about "?"

    private static readonly HashSet<string> mouse = new() { "Rescuing", "Capturing", "InteractingWithTraders", "EquippingWeapons", "GroupGotoHereDragging", "OpeningComms", "SteamDeckControlsMainMenu",
        "DrugPolicies", "SetGrowingZonePlant", "Shelves", "FormCaravan", "InfoCard", "StorageTab", "ClickingMessages", "ShotAccuracyTooltip", "EditingMemes", "EditingPrecepts",
        "MeditationSchedule", "MeditationDesiredPsyfocus", "GenesAndXenotypes", "Mechanitors" };

    internal static string Help(Player p, ConceptDef c) {
        string a = Name(p, Btn.A), x = Name(p, Btn.X), y = Name(p, Btn.Y);
        switch (c.defName) {
            case "CameraDolly": return T("HelpDolly");
            case "CameraZoom": return T("HelpZoom", Name(p, Btn.RT), Name(p, Btn.LT));
            case "WorldCameraMovement": return T("HelpWorld", Name(p, Btn.RT), Name(p, Btn.LT));
            case "Pause": return T("HelpPause", Name(p, Btn.Down));
            case "TimeControls": return T("HelpTime", Name(p, Btn.Start));
            case "Drafting": return T("HelpDraft", Name(p, Btn.Up), x);
            case "QueueOrders": return T("HelpQueue", Name(p, Btn.LS), x, a);
            case "TileInspector": return null;
        }
        string t = c.helpTextController.NullOrEmpty() ? c.helpText : c.helpTextController;
        // The words for the mouse can only be replaced in English. Elsewhere a line says which buttons they stand for.
        if (LanguageDatabase.activeLanguage != LanguageDatabase.defaultLanguage) return mouse.Contains(c.defName) ? t + "\n\n" + T("HelpPad", a, x) : t;
        t = Regex.Replace(t, "press(ing)? the left trigger button", m => (m.Groups[1].Success ? "pressing " : "press ") + x);
        t = Regex.Replace(t, "[Hh]old the left trigger button", "Hold " + x);
        t = Regex.Replace(t, "([Rr])ight-click(ing)?( and)?( on)?", m => (m.Groups[1].Value == "R" ? "Press " : "press ") + x + m.Groups[3].Value + m.Groups[4].Value);
        t = Regex.Replace(t, "\\b([Cc])lick(ing)?\\b", m => (m.Groups[1].Value == "C" ? "Press " : "press ") + a);
        t = t.Replace("hitting the DRAFT button", "pressing " + Name(p, Btn.Up)).Replace("at the bottom of the screen", $"in the menu wheel ({Name(p, Btn.Start)})").Replace("rest the mouse over", "put the cursor on");
        return t;
    }
}

[HarmonyPatch]
internal static class Hints_Keys {
    private static Player Pad => Split.Cur is { Pad: not null } p ? p : null;

    /// The tabs at the bottom are for the mouse. A controller has the menu wheel.
    [HarmonyPrefix, HarmonyPatch(typeof(MainButtonsRoot), nameof(MainButtonsRoot.MainButtonsOnGUI))]
    private static bool Bar() => !Hints.For(Split.Cur);

    /// Letters on the commands.
    [HarmonyPrefix, HarmonyPatch(typeof(KeyBindingDef), nameof(KeyBindingDef.MainKey), MethodType.Getter)]
    private static bool Main(ref KeyCode __result) { if (Pad == null) return true; __result = KeyCode.None; return false; }

    [HarmonyPrefix, HarmonyPatch(typeof(KeyBindingDef), nameof(KeyBindingDef.MainKeyLabel), MethodType.Getter)]
    private static bool Label(KeyBindingDef __instance, ref string __result) { if (Pad is not { } p) return true; __result = Hints.Key(p, __instance.defName); return false; }

    /// Tooltips begin with "Hotkey: ..." and an empty line, or are nothing but that.
    [HarmonyPrefix, HarmonyPatch(typeof(TooltipHandler), nameof(TooltipHandler.TipRegion), typeof(Rect), typeof(TipSignal))]
    private static bool Tip(ref TipSignal tip) {
        if (Pad == null || tip.text == null || !tip.text.StartsWith("HotKeyTip".Translate() + ":")) return true;
        int end = tip.text.IndexOf('\n');
        if (end < 0) return false;
        tip.text = tip.text[end..].TrimStart('\n');
        return true;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(ConceptDef), nameof(ConceptDef.HelpTextAdjusted), MethodType.Getter)]
    private static bool Help(ConceptDef __instance, ref string __result) {
        if (Pad is not { } p) return true;
        __result = (Hints.Help(p, __instance) ?? __instance.helpText).AdjustedForKeys();
        return false;
    }
}

/// The learning helper is one for the game, but everybody reads in it for themselves.
[HarmonyPatch(typeof(LearningReadout), nameof(LearningReadout.LearningReadoutOnGUI))]
internal static class Hints_Lessons {
    private static Player last;
    private static void Prefix(LearningReadout __instance) {
        var r = __instance;
        if (!Split.Active || Split.Cur is not { } p || p == last) return;
        if (last != null) last.Lessons = (r.selectedConcept, r.mouseoverConcept, r.showAllMode, r.scrollPosition);
        (r.selectedConcept, r.mouseoverConcept, r.showAllMode, r.scrollPosition) = p.Lessons;
        last = p;
    }
}
