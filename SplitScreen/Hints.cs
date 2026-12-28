using System.Collections.Generic;
using System.Text.RegularExpressions;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace SplitScreen;

/// Tells controller players which button does what right now, and keeps the keyboard's shortcuts away from them.
public static class Hints {
    private static readonly List<(Btn[] b, string text)> list = new();
    private static void Add(string text, params Btn[] b) => list.Add((b, text));

    // ---------------------------------------------------------------- what can be done, the most important first

    private static void Collect(Player p) {
        list.Clear();
        if (p.Wheel is { } wheel) {
            if (wheel.Arranging) { Add(wheel.Carrying ? "Put down" : "Pick up", Btn.A); if (!wheel.Carrying) Add(wheel.Current?.Hidden == true ? "Show" : "Hide", Btn.X); Add("Page", Btn.LB, Btn.RB); Add("Done", Btn.B); return; }
            Add("Choose", Btn.A); Add("Close", Btn.B);
            if (wheel.Pages > 1) Add("More", Btn.LB, Btn.RB);
            if (wheel.Owner != null) Add("Arrange", Btn.Y);
            return;
        }
        if (p.Typing != null) { Add("Type", Btn.A); Add("Delete", Btn.X); Add("Space", Btn.Y); Add("Capitals", Btn.LB); Add("Done", Btn.B); return; }
        bool playing = Verse.Current.ProgramState == ProgramState.Playing;
        var window = p.Nav.Target();
        if (p == Whole.P && p.Free && playing && Find.TilePicker.Active) { Add("Choose place", Btn.A); Add("Next", Btn.Start); Add("Cancel", Btn.B); Add("Zoom", Btn.LT, Btn.RT); return; }
        if (p == Whole.P && p.Free) {
            Add(window is Page_SelectStartingSite ? "Choose place" : "Select", Btn.A);
            if (playing) { Add("Actions", Btn.Y); Add("Back", Btn.B); Add("Menu", Btn.Start); Add("Go to", Btn.Select); }
            else { Add("Next", Btn.Start); Add("Buttons", Btn.Up, Btn.Down); Add("Back", Btn.B); }
            Add("Zoom", Btn.LT, Btn.RT);
            return;
        }
        if (window != null && window == p.FreeIn) {
            Add("Press", Btn.A); Add("Right click", Btn.X); Add("Back", Btn.B);
            if (!p.Nav.Nothing(window)) Add("Highlight", Btn.RS);
            if (playing) Add("Menu", Btn.Start);
            return;
        }
        if (p.Mode == PadMode.Window) {
            switch (p.Nav.FocusKind) {
                case Nav.Kind.Slider or Nav.Kind.End: Add("Change", Btn.Left, Btn.Right); break;
                case Nav.Kind.Text: Add("Type", Btn.A); break;
                case Nav.Kind.Cell: if (window is MainTabWindow_Work) { if (Find.PlaySettings.useWorkPriorities) { Add("Raise priority", Btn.A); Add("Lower priority", Btn.X); } else Add("On, off", Btn.A); } else Add("Set", Btn.A); break;
                default: Add("Choose", Btn.A); break;
            }
            Research.Hints(p, window, (text, b) => list.Add((b, text)));
            if (window is Page_ConfigureStartingPawns page) {
                Add("Randomize", Btn.Y); Add(page.curPawnIndex < Find.GameInitData.startingPawnCount ? "Leave behind" : "Take along", Btn.X); Add("Person", Btn.LB, Btn.RB);
            }
            if (window is IInspectPane) { Add("Tabs", Btn.LB, Btn.RB); Add("Actions", Btn.Y); }
            if (window != null) { Add(window is Page ? "Previous page" : "Back", Btn.B); if (window is not FloatMenu) Add("Free cursor", Btn.RS); }
            if (window is IInspectPane && sel1(p)) Add("Next person", Btn.LS);
            if (!playing && window is Page) Add(window is Page_ConfigureStartingPawns ? "Start the game" : "Next", Btn.Start);
            if (p.Nav.Tabs.Count > 1 && window is not Page_ConfigureStartingPawns) { if (window is MainTabWindow or IInspectPane) Add("Pages in here", Btn.LT, Btn.RT); else Add("Pages", Btn.LB, Btn.RB); }
            if (playing) Add("Menu", Btn.Start);
            return;
        }
        if (p.Ui == null) return;
        var tool = p.Ui.mapUI.designatorManager.SelectedDesignator; var sel = p.Ui.mapUI.selector;
        if (p.Steered != null) { Add("Do, attack", Btn.X); Add("Let go", Btn.B); Add("Actions", Btn.Y); Add("Next person", Btn.LB, Btn.RB); }
        else if (p.Ui.mapUI.targeter.IsTargeting) { Add("Target", Btn.A); Add("Cancel", Btn.B); }
        else if (tool != null) {
            Add("Place, hold to drag", Btn.A);
            if (Pads.Turns(tool)) Add("Turn", Btn.LB, Btn.RB); else if (Pads.Shapes(tool)) Add("Shape", Btn.LB, Btn.RB);
            if (tool is Designator_Mine && VeinKey) Add("Hold: whole vein", Btn.LS);
            Add("Put away", Btn.B);
            if (Pads.Building(p)) Add("Build something else", Btn.Y);
        } else {
            bool ours = false, drafted = false;
            foreach (var o in sel.SelectedObjects) if (o is Pawn q && Pads.Drafts(q)) { ours = true; drafted |= q.Drafted; }
            bool more = p.Pointer.Mods == EventModifiers.Shift;
            Add(more ? "Select more" : "Select", Btn.A);
            if (ours) { Add(more ? "Queue order" : "Order", Btn.X); if (!more) Add("Hold to queue", Btn.LS); }
            if (p.Commands.Count > 0) Add("Actions", Btn.Y);
            if (ours) Add((drafted ? "Undraft" : "Draft") + (sel.SingleSelectedThing is Pawn who && Steer.Can(who) ? ", hold: take control" : ""), Btn.Up);
            if (sel.NumSelected > 0) { Add("Details", Btn.Left); Add("Deselect", Btn.B); }
        }
        Add("Menu", Btn.Start); Add("Go to", Btn.Select); if (p.Steered == null && !Pads.Turns(tool) && !Pads.Shapes(tool)) Add("Colonists", Btn.LB, Btn.RB);
        Add(Find.TickManager.Paused ? "Go on" : "Pause", Btn.Down);
        Add("Zoom", Btn.LT, Btn.RT);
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

    public static void Draw(Player p) {
        if (!For(p) || Event.current.type != EventType.Repaint) return;
        if (Verse.Current.ProgramState == ProgramState.Playing && (Verse.Current.Game?.World == null || p != Whole.P && !Find.Maps.Contains(p.Map))) return; // the last frame of a game that is being left
        if (p.Wheel == null && p.Mode == PadMode.Window && p.Nav.Target() is { } open) { if (open is IInspectPane about) PaneTabs(p, about); else if (open is MainTabWindow tab) Header(p, tab); }
        Collect(p);
        if (list.Count == 0) return;
        const float g = 22, gap = 18; float room = UI.screenWidth - 16, w = 0; int n = 0;
        Text.Font = GameFont.Small;
        foreach (var (b, text) in list) { float one = Width(b, text, g); if (w + one > room) break; w += one + gap; n++; }
        w -= gap;
        // Where the mouse has its tabs. Without those, only as wide as needed.
        bool bar = Verse.Current.ProgramState == ProgramState.Playing;
        var r = bar ? new Rect(0, UI.screenHeight - 35, UI.screenWidth, 35) : new Rect((UI.screenWidth - w) / 2 - 14, UI.screenHeight - (Whole.World ? 103 : 43), w + 28, 35); // over the planet, the page has its buttons there
        GUI.color = new Color(0.08f, 0.09f, 0.11f, 0.94f); GUI.DrawTexture(r, BaseContent.WhiteTex);
        GUI.color = p.Color with { a = 0.8f }; GUI.DrawTexture(new Rect(r.x, r.y, r.width, 2), BaseContent.WhiteTex);
        float x = bar ? (UI.screenWidth - w) / 2 : r.x + 14, y = r.y + (35 - g) / 2 + 1;
        for (int i = 0; i < n; i++) {
            var (b, text) = list[i];
            foreach (var one in b) { float bw = Wide(p, one) ? g * 1.6f : g; Glyph(p, one, new Rect(x, y, bw, g)); x += bw + 3; }
            GUI.color = new Color(0.92f, 0.92f, 0.92f); Text.Font = GameFont.Small; Text.Anchor = TextAnchor.MiddleLeft;
            float tw = Text.CalcSize(text).x;
            Widgets.Label(new Rect(x + 2, r.y + 2, tw + 8, 33), text);
            x += tw + 2 + gap;
        }
        GUI.color = Color.white; Text.Anchor = TextAnchor.UpperLeft;

        float Width(Btn[] b, string text, float size) { float s = Text.CalcSize(text).x + 2; foreach (var one in b) s += (Wide(p, one) ? size * 1.6f : size) + 3; return s; }
    }

    /// Above an open tab: which one it is, and what is left and right of it.
    private static void Header(Player p, MainTabWindow w) {
        var defs = Nav.MainTabs(); int at = defs.IndexOf(w.def);
        if (at < 0 || w.windowRect.y < 32) return; // no room above it
        const float h = 32, side = 46, pad = 12;
        float width = Mathf.Min(UI.screenWidth, 760);
        float top = w.windowRect.y;
        if (w is MainTabWindow_Architect { selectedDesPanel: not null }) { // what can be built stands above the window
            top = Mathf.Min(top, ArchitectCategoryTab.InfoRect.yMin);
            foreach (var i in p.Nav.Items) if (i.Gizmo) top = Mathf.Min(top, i.Rect.yMin / Prefs.UIScale);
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
                GUI.color = c; GUI.DrawTexture(r.ExpandedBy(2), Overlay.Dot);
                GUI.color = new Color(0.07f, 0.08f, 0.1f);
                if (!ps) { Widgets.Label(new Rect(r.x, r.y + 1, r.width, r.height), b.ToString()); break; }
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
                GUI.color = new Color(0.8f, 0.82f, 0.85f); GUI.DrawTexture(new Rect(r.x, r.y + 2, r.width, r.height - 4), BaseContent.WhiteTex);
                GUI.color = new Color(0.07f, 0.08f, 0.1f); Text.Font = GameFont.Tiny;
                Widgets.Label(new Rect(r.x - 6, r.y + 1, r.width + 12, r.height), Short(b, ps));
                break;
        }
        GUI.color = Color.white; Text.Font = GameFont.Small; Text.Anchor = TextAnchor.UpperLeft;
    }

    private static string Short(Btn b, bool ps) => b switch {
        Btn.LB => ps ? "L1" : "LB", Btn.RB => ps ? "R1" : "RB", Btn.LT => ps ? "L2" : "LT", Btn.RT => ps ? "R2" : "RT",
        Btn.LS => ps ? "L3" : "LS", Btn.RS => ps ? "R3" : "RS", Btn.Select => "Select", Btn.Start => "Start", _ => b.ToString() };

    internal static string Name(Player p, Btn does) {
        var b = Buttons.Physical(does);
        if (b is Btn.Up or Btn.Down or Btn.Left or Btn.Right) return "D-pad " + b.ToString().ToLowerInvariant();
        if (Symbols(p)) switch (b) { case Btn.A: return "Cross"; case Btn.B: return "Circle"; case Btn.X: return "Square"; case Btn.Y: return "Triangle"; }
        return Short(b, Symbols(p));
    }

    // ---------------------------------------------------------------- the game's own texts about keys

    internal static string Key(Player p, string key) => key switch {
        "TogglePause" => Name(p, Btn.Down), "MapZoom_In" => Name(p, Btn.RT), "MapZoom_Out" => Name(p, Btn.LT),
        "PreviousColonist" => Name(p, Btn.LB), "NextColonist" => Name(p, Btn.RB), "SelectNextInCell" => Name(p, Btn.Right),
        "Designator_RotateLeft" or "Designator_PreviousDrawStyle" => Name(p, Btn.LB), "Designator_RotateRight" or "Designator_NextDrawStyle" => Name(p, Btn.RB), // drawn over the arrows themselves
        "Accept" => Name(p, Btn.A), "Cancel" => Name(p, Btn.B), _ => "?" }; // the game leaves out lines about "?"

    internal static string Help(Player p, ConceptDef c) {
        string a = Name(p, Btn.A), x = Name(p, Btn.X), y = Name(p, Btn.Y);
        switch (c.defName) {
            case "CameraDolly": return $"Move the view with the right stick, or push the cursor against the edge with the left one.\n\nClick the right stick to go to what is selected.";
            case "CameraZoom": return $"Zoom in with {Name(p, Btn.RT)} and out with {Name(p, Btn.LT)}.";
            case "WorldCameraMovement": return $"Turn the planet with the right stick. Zoom in with {Name(p, Btn.RT)} and out with {Name(p, Btn.LT)}.";
            case "Pause": return $"Press {Name(p, Btn.Down)} to pause or go on.\n\nYou can give orders while paused.";
            case "TimeControls": return $"You can speed up time: press {Name(p, Btn.Start)} and choose a speed in the menu wheel.";
            case "Drafting": return $"To control colonists directly for combat, select them and press {Name(p, Btn.Up)} to draft them. Then press {x} where they should go, or on whom they should attack.\n\nDon't leave them drafted for long: they can't work, eat or sleep.";
            case "QueueOrders": return $"To give several orders that are done one after another, hold the left stick in ({Name(p, Btn.LS)}) while you press {x}.\n\nHolding it while you press {a} adds to the selection.";
            case "TileInspector": return null;
        }
        string t = c.helpTextController.NullOrEmpty() ? c.helpText : c.helpTextController;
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
