using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;
using Verse.AI;

namespace SplitScreen;

public enum PadMode { Map, Window }

/// Turns a controller into what its player does.
public static class Pads {
    private const float Dead = 0.18f;

    public static void Drive(Player p, PadState s) {
        if (s.LT > 0.5f) s.Buttons |= Btn.LT;
        if (s.RT > 0.5f) s.Buttons |= Btn.RT;
        var pressed = s.Buttons & ~p.Before;
        var released = p.Before & ~s.Buttons;
        p.Before = s.Buttons;
        p.Pointer.Scroll = Vector2.zero;
        // The left stick held in is Shift: orders are queued, and more is added to the selection.
        // It lasts until the button pressed with it is up, as the game looks at it then.
        bool more = (s.Buttons & Btn.LS) != 0 || p.Pointer.Mods == EventModifiers.Shift && p.QueueMenu == null && (p.Pointer.Held[0] || p.Pointer.Held[1]);
        if (more && (s.Buttons & Btn.X) != 0) p.QueuedAt = Time.unscaledTime;
        p.Pointer.Mods = more || p.QueueMenu != null && p.QueueMenu == p.LastTarget ? EventModifiers.Shift : EventModifiers.None;
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);

        if (pressed != 0) p.ActedAt = Time.unscaledTime;
        if (p != Whole.P && (pressed != 0 || s.Left.magnitude > 0.5f)) Whole.Last = p.Pad;
        if (p.Wheel != null) { OnWheel(p, s, pressed, released); Buttons(p, false, false); return; }
        if (p.Typing != null) { if (!p.Typing.Drive(p, s, pressed)) { p.Typing = null; GUIUtility.keyboardControl = 0; BuildMenu_Search.Done(p); } Buttons(p, false, false); return; }
        if (p == Whole.P) { Whole.Drive(p, s, pressed, dt); if (p.Wheel != null) Buttons(p, false, false); return; }

        var target = p.Nav.Target();
        bool free = Free(p, target, pressed);
        var mode = target != null && !free ? PadMode.Window : PadMode.Map;
        // A press belongs to where it began: choosing in a menu must not also place something on the map.
        if (mode != p.Mode || target != p.LastTarget) { p.HoldA |= (p.Pointer.Held[0]); p.HoldX |= p.Pointer.Held[1]; }
        if (mode != p.Mode) {
            // Back from a menu, the cursor is where it was, not where the menu was.
            if (mode == PadMode.Window) p.OnMap = p.Pointer.Pos;
            else if (!free && p.OnMap is { } was && p.Region.width > was.x && p.Region.height > was.y) p.Pointer.Pos = was;
        }
        // The menu of a queued order: what is chosen there is queued as well, without holding on.
        if (target != p.LastTarget) p.QueueMenu = target is FloatMenu && Time.unscaledTime - p.QueuedAt < 0.5f ? target : null;
        p.Mode = mode; p.LastTarget = target;
        if ((s.Buttons & Btn.X) == 0) p.HoldX = false;
        if ((pressed & Btn.Start) != 0) { Open(p, Wheels.Main(p), Btn.Start); Buttons(p, false, false); return; }
        if ((pressed & Btn.Select) != 0) { Open(p, Wheels.GoTo(p), Btn.Select); Buttons(p, false, false); return; }
        if (free) OnFree(p, target, s, pressed, dt); else if (target != null) OnWindow(p, target, s, pressed, dt); else OnMap(p, s, pressed, dt);
    }

    // ---------------------------------------------------------------- the free cursor

    /// Whether the stick moves a cursor in this window instead of the highlight: when its player wants that, or when the highlight
    /// finds nothing there. Everything that a mouse can do is possible with it, whatever another mod has made.
    internal static bool Free(Player p, Window target, Btn pressed) {
        if (p.FreeIn != null && !Find.WindowStack.windows.Contains(p.FreeIn)) p.FreeIn = null;
        if (target == null) { p.EmptyFrames = 0; return false; }
        bool nothing = p.Nav.Nothing(target);
        p.EmptyFrames = nothing ? p.EmptyFrames + 1 : 0;
        if ((pressed & Btn.RS) != 0) {
            p.FreeByItself = false;
            if (p.FreeIn == target) { p.FreeIn = null; p.Nav.FocusNear(p.Pointer.Pos); } else p.FreeIn = target;
            SoundDefOf.Tick_Tiny.PlayOneShotOnCamera();
        }
        else if (p.FreeIn != target && p.EmptyFrames > 20) { p.FreeIn = target; p.FreeByItself = true; }
        else if (p.FreeIn == target && p.FreeByItself && !nothing) { p.FreeIn = null; p.FreeByItself = false; p.Nav.FocusNear(p.Pointer.Pos); }
        return p.FreeIn == target;
    }

    internal static void OnFree(Player p, Window w, PadState s, Btn pressed, float dt) {
        var ptr = p.Pointer; float ui = Prefs.UIScale;
        // Beside a window that leaves the map alone, the map can be used as always.
        if (p != Whole.P && Find.WindowStack.GetsInput(null) && Find.WindowStack.GetWindowAt(ptr.Pos / ui) == null) {
            // B closes the window all the same, unless there is something in hand to put away first.
            if ((pressed & Btn.B) != 0 && p.Steered == null && Find.DesignatorManager.SelectedDesignator == null && !Find.Targeter.IsTargeting) { p.Nav.Back(w); SoundDefOf.TabClose.PlayOneShotOnCamera(); pressed &= ~Btn.B; }
            OnMap(p, s, pressed, dt); return;
        }
        const Btn cross = Btn.Up | Btn.Down | Btn.Left | Btn.Right;
        if ((pressed & cross) != 0 && !p.Nav.Nothing(w)) { p.FreeIn = null; p.FreeByItself = false; p.Nav.FocusNear(ptr.Pos); p.Nav.Settle(w); Step(p, s); p.Mode = PadMode.Window; Buttons(p, false, false); return; }
        Research.Drive(p, w, ref s, ref pressed, dt);
        var stick = Shape(s.Left); var scroll = Shape(s.Right);
        ptr.Pos += new Vector2(stick.x, -stick.y) * (Settings.Cur.cursorSpeed * p.Region.height * dt);
        ptr.Pos = Vector2.Min(Vector2.Max(ptr.Pos, Vector2.one * 3), p.Region.size - Vector2.one * 3);
        if (scroll != Vector2.zero) ptr.Scroll = new Vector2(-scroll.x, scroll.y) * (14f * dt);
        if ((pressed & Btn.LB) != 0) p.Nav.Tab(w, -1);
        if ((pressed & Btn.RB) != 0) p.Nav.Tab(w, 1);
        if ((pressed & Btn.LT) != 0) p.Nav.InnerTab(-1);
        if ((pressed & Btn.RT) != 0) p.Nav.InnerTab(1);
        if ((pressed & Btn.B) != 0) { p.Nav.Back(w); SoundDefOf.TabClose.PlayOneShotOnCamera(); }
        Press(p, s);
        if ((pressed & Btn.A) != 0 && !p.HoldA && OnText(p) || p.Nav.WantsText((pressed & Btn.A) != 0 && !p.HoldA)) p.Typing = new Typing();
    }

    private static bool OnText(Player p) => p.Nav.Items.Exists(i => i.Kind == Nav.Kind.Text && i.Visible && i.Rect.Contains(p.Pointer.Pos));

    private static void Buttons(Player p, bool a, bool x) { p.Pointer.Set(0, a); p.Pointer.Set(1, x); }

    // ---------------------------------------------------------------- wheels

    public static void Open(Player p, Wheel w, Btn opener) {
        if (w == null) { SoundDefOf.ClickReject.PlayOneShotOnCamera(); return; }
        w.Opener = opener;
        p.Wheel = w;
        SoundDefOf.FloatMenu_Open.PlayOneShotOnCamera();
    }

    private static void OnWheel(Player p, PadState s, Btn pressed, Btn released) {
        var w = p.Wheel;
        Step(p, s); p.RepeatAt = Time.unscaledTime + 0.5f; // the stick that chose here must not move on in what opens
        w.Point(s.Left.magnitude > s.Right.magnitude ? s.Left : s.Right);
        if (w.Arranging) {
            if ((pressed & Btn.LB) != 0) w.Turn(-1);
            if ((pressed & Btn.RB) != 0) w.Turn(1);
            if ((pressed & Btn.A) != 0 && w.Current != null) { w.Carrying = !w.Carrying; (w.Carrying ? SoundDefOf.DragElement : SoundDefOf.DropElement).PlayOneShotOnCamera(); }
            else if ((pressed & Btn.X) != 0) w.Hide();
            else if ((pressed & (Btn.B | Btn.Y)) != 0) w.Arrange(false);
            else if ((pressed & Btn.Start) != 0) { w.Arrange(false); p.Wheel = null; }
            return;
        }
        if ((pressed & Btn.Y) != 0 && w.Owner != null) { w.Arrange(true); return; }
        if ((pressed & Btn.Y) != 0 && w.Current?.Remove != null) { w.Remove(() => Wheels.GoTo(p)); return; }
        if ((pressed & Btn.LB) != 0) w.Turn(-1);
        if ((pressed & Btn.RB) != 0) w.Turn(1);
        bool flick = !w.Stays && (released & w.Opener) != 0 && Time.unscaledTime - w.OpenedAt > 0.25f && w.Current != null;
        if ((pressed & Btn.A) != 0 || flick) {
            if (w.Current is not { Disabled: false } it) { SoundDefOf.ClickReject.PlayOneShotOnCamera(); return; }
            p.Wheel = null;
            it.Do?.Invoke();
            SoundDefOf.Click.PlayOneShotOnCamera();
            p.HoldA = true; // until it is let go, A is still the press that chose
        } else if ((pressed & (Btn.B | w.Opener)) != 0 || w.Opener == 0 && (pressed & Btn.Start) != 0) {
            p.Wheel = null;
            SoundDefOf.FloatMenu_Cancel.PlayOneShotOnCamera();
        }
    }

    // ---------------------------------------------------------------- map

    private static void OnMap(Player p, PadState s, Btn pressed, float dt) {
        var ptr = p.Pointer; var d = p.Driver; var sel = Find.Selector; var tool = Find.DesignatorManager.SelectedDesignator;
        p.Nav.InInspect = false;
        float h = p.Region.height, w = p.Region.width, ui = Prefs.UIScale;
        bool onPanel = OnPanel(ptr.Pos / ui, out bool scrolls);
        bool steers = Steer.Drive(p, s);
        if (steers) { s.Left = s.Right = default; onPanel = scrolls = false; }
        ptr.Pos += Shape(s.Left) is var stick ? new Vector2(stick.x, -stick.y) * (Settings.Cur.cursorSpeed * h * dt * (onPanel ? 1 : Friction(p, s.Left))) : default;
        Vector2 right = Shape(s.Right), pan = scrolls ? Vector2.zero : right * (Settings.Cur.panSpeed * 2f * d.rootSize * dt);
        if (scrolls && right != Vector2.zero) ptr.Scroll = new Vector2(-right.x, right.y) * (14f * dt);
        // The cursor gets everywhere, because the game has things to click all around. Pushing it against the edge takes the view along.
        // On a joined picture the cursor has the whole screen.
        float m = 3f, perPixel = 2f * d.rootSize / h, strip = Hints.For(p) ? 37f * ui : m;
        Vector2 min = Merge.On ? -p.Region.position : Vector2.zero, max = Merge.On ? min + new Vector2(Split.FullW, Split.FullH) : new Vector2(w, h);
        Vector2 inside = new(Mathf.Clamp(ptr.Pos.x, min.x + m, max.x - m), Mathf.Clamp(ptr.Pos.y, min.y + m, max.y - strip));
        if (Merge.Progress < 1 || steers) inside = ptr.Pos;
        Vector2 over = ptr.Pos - inside;
        ptr.Pos = inside;
        pan += new Vector2(over.x, -over.y) * perPixel;
        if (pan != Vector2.zero) { d.rootPos += new Vector3(pan.x, 0, pan.y); d.panner.JumpOnNextUpdate(); }
        float zoom = s.LT - s.RT;
        if (Mathf.Abs(zoom) > 0.05f) d.desiredSize = Mathf.Clamp(d.desiredSize * Mathf.Exp(zoom * Settings.Cur.zoomSpeed * dt), d.config.sizeRange.min, d.config.sizeRange.max);

        if ((pressed & Btn.B) != 0) {
            if (steers) Steer.Stop(p);
            else if (tool != null) { Find.DesignatorManager.Deselect(); SoundDefOf.CancelMode.PlayOneShotOnCamera(); }
            else if (Find.Targeter.IsTargeting) Find.Targeter.StopTargeting();
            else if (sel.NumSelected > 0) sel.ClearSelection();
        }
        if ((pressed & Btn.Y) != 0 && tool != null && p != Whole.P) { Open(p, BuildMenu_Options.For(p, tool), Btn.Y); Buttons(p, false, false); return; }
        if ((pressed & Btn.Y) != 0) { Open(p, Wheels.Actions(p), Btn.Y); Buttons(p, false, false); return; }
        bool turns = Turns(tool), shapes = Shapes(tool);
        if (!turns && !shapes) {
            if ((pressed & Btn.LB) != 0) { CycleColonist(-1); Centre(p); if (steers) Next(p); }
            if ((pressed & Btn.RB) != 0) { CycleColonist(1); Centre(p); if (steers) Next(p); }
        }
        if ((pressed & Btn.RS) != 0 && sel.FirstSelectedObject is Thing t) { CameraJumper.TryJump(t); Centre(p); }
        Pause.Button(p, s.Buttons, pressed);
        // Up drafts. Held, it takes control of the one who is selected.
        if ((pressed & Btn.Up) != 0) { p.UpSince = Time.unscaledTime; p.UpDrafted = sel.SingleSelectedThing is Pawn { Drafted: true }; if (steers) { p.SteerDrafted = true; Steer.Stop(p); p.UpSince = float.MaxValue; } else ToggleDraft(); }
        else if ((s.Buttons & Btn.Up) != 0 && Time.unscaledTime - p.UpSince > 0.4f) { p.UpSince = float.MaxValue; if (sel.SingleSelectedThing is Pawn who && Steer.Can(who)) { Steer.Start(p, who); if (p.Steered == who) p.SteerDrafted = !p.UpDrafted; } }
        // With something in hand that can be turned, LB and RB do the same as the d-pad.
        Btn back = Btn.Left, on = Btn.Right;
        if (turns || shapes) { back |= Btn.LB; on |= Btn.RB; }
        int side = (pressed & on) != 0 ? 1 : (pressed & back) != 0 ? -1 : 0;
        bool again = false;
        if (side != 0) {
            if (tool is Designator_MoveGravship { marker: not null } ship) { ship.marker.GravshipRotation = ship.marker.GravshipRotation.Rotated(side > 0 ? RotationDirection.Clockwise : RotationDirection.Counterclockwise); SoundDefOf.DragSlider.PlayOneShotOnCamera(); }
            else if (turns) ((Designator_Place) tool).HandleRotation(side > 0 ? RotationDirection.Clockwise : RotationDirection.Counterclockwise);
            else if (tool != null) { if (side > 0) Find.DesignatorManager.AdvanceDrawStyle(); else Find.DesignatorManager.PreviousDrawStyle(); }
            else if (side < 0 && sel.NumSelected > 0) { p.Nav.Inspect(p.Ui.windows.WindowOfType<MainTabWindow_Inspect>()); Buttons(p, false, false); return; }
            else again = true;
        }
        bool a = (s.Buttons & Btn.A) != 0;
        if (Merge.Progress < 1) { if ((pressed & Btn.A) != 0) p.HoldA = true; if ((pressed & Btn.X) != 0) p.HoldX = true; } // the cursor may be anywhere
        if (p.HoldA) { if (!a) p.HoldA = false; a = false; }
        if (again) ptr.Tap(0);
        if (steers) { Buttons(p, false, (s.Buttons & Btn.X) != 0 && !p.HoldX || a); return; } // A does what X does: selecting somebody else would end it
        Buttons(p, a, (s.Buttons & Btn.X) != 0 && !p.HoldX);
        if (onPanel && (pressed & Btn.A) != 0 && !p.HoldA && OnText(p)) p.Typing = new Typing();
    }

    /// The game's next and previous colonist, or if the option says so only those on the map that is looked at.
    internal static void CycleColonist(int step) {
        if (!Settings.Cur.thisMapOnly) { if (step > 0) ThingSelectionUtility.SelectNextColonist(); else ThingSelectionUtility.SelectPreviousColonist(); return; }
        var here = Find.ColonistBar.GetColonistsInOrder().FindAll(q => ThingSelectionUtility.SelectableByHotkey(q) && q.Map == Find.CurrentMap);
        if (here.Count == 0) return;
        int at = here.FindIndex(q => Find.Selector.IsSelected(q));
        CameraJumper.TryJumpAndSelect(here[at >= 0 ? GenMath.PositiveMod(at + step, here.Count) : step > 0 ? 0 : here.Count - 1]);
    }

    private static void Next(Player p) { if (Find.Selector.SingleSelectedThing is Pawn who && Steer.Can(who)) Steer.Start(p, who); else Steer.Stop(p); }

    /// Whether the tool in hand is from the architect's menu, which is still open and only out of sight.
    internal static bool Building(Player p) => p.Pad != null && p != Whole.P && Find.MainTabsRoot.OpenTab == MainButtonDefOf.Architect;

    /// Whether a tool is something to turn, or else something with more than one shape to draw.
    internal static bool Turns(Designator tool) => tool is Designator_MoveGravship { marker: not null } or Designator_Place { PlacingDef: ThingDef { rotatable: true } };
    internal static bool Shapes(Designator tool) => tool is { DrawStyleCategory: { } c } && !Turns(tool) && c.styles.Count > 1;

    /// Whether the cursor is on something of the interface rather than on the map. There it doesn't settle on people behind it.
    private static bool OnPanel(Vector2 at, out bool scrolls) {
        bool window = Find.WindowStack.GetWindowAt(at) != null;
        scrolls = window && Split.Cur.Nav.CanScroll(at * Prefs.UIScale);
        return window || Find.ColonistBar.ColonistOrCorpseAt(at) != null || Split.Cur.Nav.Items.Exists(i => i.Window == null && i.Rect.Contains(at * Prefs.UIScale));
    }

    private static void Centre(Player p) => p.Pointer.Pos = p.Region.size / 2f;

    /// Who has the game's button for it: colonists, mechanoids, and some of the undead.
    internal static bool Drafts(Pawn q) => q.drafter is { ShowDraftGizmo: true } && (q.IsColonistPlayerControlled || q.Spawned && q.IsColonyMech || q.IsColonySubhumanPlayerControlled);
    private static bool MayDraft(Pawn q) => !q.Downed && !q.Deathresting && (!q.IsColonyMech || MechanitorUtility.CanDraftMech(q));

    private static void ToggleDraft() {
        bool any = false, draft = false;
        string why = null;
        foreach (var o in Find.Selector.SelectedObjects) if (o is Pawn q && Drafts(q)) {
            if (q.Drafted) any = true;
            else if (MayDraft(q)) any = draft = true;
            else if (q.IsColonyMech && MechanitorUtility.CanDraftMech(q) is { Accepted: false } no && !no.Reason.NullOrEmpty()) why = no.Reason;
        }
        if (!any) { if (why != null) Messages.Message(why, MessageTypeDefOf.RejectInput, false); else SoundDefOf.ClickReject.PlayOneShotOnCamera(); return; }
        foreach (var o in Find.Selector.SelectedObjects) if (o is Pawn q && Drafts(q) && (draft ? !q.Drafted && MayDraft(q) : q.Drafted)) q.drafter.Drafted = draft;
        (draft ? SoundDefOf.DraftOn : SoundDefOf.DraftOff).PlayOneShotOnCamera();
    }

    // ---------------------------------------------------------------- windows

    public static void OnWindow(Player p, Window w, PadState s, Btn pressed, float dt) {
        var nav = p.Nav;
        Research.Drive(p, w, ref s, ref pressed, dt);
        nav.Scrolling = Shape(s.Right) != Vector2.zero;
        nav.Settle(w);
        if (w is Page_ConfigureStartingPawns people) Colonists(people, ref s, ref pressed);
        var dir = Step(p, s);
        if (dir != Vector2.zero) nav.Move(w, dir);
        Vector2 scroll = Shape(s.Right);
        if (scroll != Vector2.zero && w is IInspectPane && nav.TabMiddle() is { } middle) p.Pointer.Pos = middle;
        // Sideways is for the wide list, wherever the highlight is.
        if (Mathf.Abs(scroll.x) > Mathf.Abs(scroll.y) && nav.Wide is { } wide && !wide.Contains(p.Pointer.Pos)) p.Pointer.Pos = wide.center;
        // Up and down scrolls the window's list also when the highlight is beside it, such as on the buttons below a trade.
        if (Mathf.Abs(scroll.y) > Mathf.Abs(scroll.x) && w is not IInspectPane && !nav.CanScroll(p.Pointer.Pos) && nav.ListMiddle() is { } list) p.Pointer.Pos = list;
        // With nothing to scroll in it, the stick is for the map behind.
        if (scroll != Vector2.zero && p != Whole.P && p.Driver != null && !w.absorbInputAroundWindow && !Foreign.Is(w) && !nav.CanScroll(null)) {
            var by = scroll * (Settings.Cur.panSpeed * 2f * p.Driver.rootSize * dt);
            p.Driver.rootPos += new Vector3(by.x, 0, by.y); p.Driver.panner.JumpOnNextUpdate();
        }
        else if (scroll != Vector2.zero) p.Pointer.Scroll = new Vector2(-scroll.x, scroll.y) * (14f * dt);
        if ((pressed & Btn.LB) != 0) nav.Tab(w, -1);
        if ((pressed & Btn.RB) != 0) nav.Tab(w, 1);
        if ((pressed & Btn.LT) != 0) nav.InnerTab(-1);
        if ((pressed & Btn.RT) != 0) nav.InnerTab(1);
        if ((pressed & Btn.Y) != 0 && w is MainTabWindow && p != Whole.P && Wheels.Actions(p) is { } actions) { Open(p, actions, Btn.Y); Buttons(p, false, false); return; } // the same as on the map
        if ((pressed & Btn.LS) != 0 && w is MainTabWindow_Inspect about && Find.Selector.SingleSelectedThing is Pawn { IsColonist: true }) { nav.NextPerson(about); Buttons(p, false, false); return; }
        if ((pressed & Btn.B) != 0) { nav.Back(w); SoundDefOf.TabClose.PlayOneShotOnCamera(); }
        if (nav.Focus == null) { Buttons(p, false, false); return; }
        Press(p, s);
        nav.HoldCount((s.Buttons & Btn.A) != 0 && !p.HoldA);
        if (nav.again) { nav.again = false; p.Pointer.Set(0, false); } // let go for one frame, and pressed anew in the next
        if ((pressed & Btn.A) != 0 && nav.FocusKind == Nav.Kind.Text && !p.HoldA || nav.WantsText((pressed & Btn.A) != 0 && !p.HoldA)) p.Typing = new Typing();
    }

    /// Who comes along: buttons of their own, because the game wants people to be dragged.
    private static void Colonists(Page_ConfigureStartingPawns page, ref PadState s, ref Btn pressed) {
        var all = Find.GameInitData.startingAndOptionalPawns; int n = Find.GameInitData.startingPawnCount, at = page.curPawnIndex;
        if (all.Count == 0) return;
        int step = (pressed & Btn.RB) != 0 ? 1 : (pressed & Btn.LB) != 0 ? -1 : 0;
        if (step != 0) { page.curPawnIndex = (at + step + all.Count) % all.Count; SoundDefOf.Tick_Tiny.PlayOneShotOnCamera(); }
        if ((pressed & Btn.Y) != 0) { StartingPawnUtility.RandomizePawn(at); SoundDefOf.Tick_Tiny.PlayOneShotOnCamera(); }
        if ((pressed & Btn.X) != 0) {
            if (n >= all.Count) SoundDefOf.ClickReject.PlayOneShotOnCamera();
            else {
                // Changes places with the first who stays behind, or the last who comes along.
                int to = at < n ? n + 1 : n - 1;
                var who = all[at];
                all.Insert(to, who); all.RemoveAt(at < to ? at : at + 1);
                StartingPawnUtility.ReorderRequests(at, to);
                page.curPawnIndex = all.IndexOf(who);
                SoundDefOf.DropElement.PlayOneShotOnCamera();
            }
        }
        const Btn mine = Btn.X | Btn.Y | Btn.LB | Btn.RB;
        pressed &= ~mine; s.Buttons &= ~mine;
    }

    /// A and X as the mouse buttons, unless they are still down from something else.
    public static void Press(Player p, PadState s) {
        bool a = (s.Buttons & Btn.A) != 0, x = (s.Buttons & Btn.X) != 0;
        if (!a) p.HoldA = false;
        if (!x) p.HoldX = false;
        Buttons(p, a && !p.HoldA, x && !p.HoldX);
    }

    /// One step of the d-pad or the left stick, repeated while it is held. y down.
    public static Vector2 Step(Player p, PadState s) {
        Vector2 dir = Vector2.zero;
        if ((s.Buttons & Btn.Left) != 0) dir.x = -1; else if ((s.Buttons & Btn.Right) != 0) dir.x = 1;
        else if ((s.Buttons & Btn.Up) != 0) dir.y = -1; else if ((s.Buttons & Btn.Down) != 0) dir.y = 1;
        else if (s.Left.magnitude > 0.55f) dir = Mathf.Abs(s.Left.x) > Mathf.Abs(s.Left.y) ? new Vector2(Mathf.Sign(s.Left.x), 0) : new Vector2(0, -Mathf.Sign(s.Left.y));
        bool go = dir != Vector2.zero && (dir != p.LastDir || Time.unscaledTime >= p.RepeatAt);
        if (go) p.Repeating = dir == p.LastDir;
        if (go) p.RepeatAt = Time.unscaledTime + (dir != p.LastDir ? 0.32f : 0.09f);
        p.LastDir = dir;
        return go ? dir : Vector2.zero;
    }

    // ---------------------------------------------------------------- settling

    private static Pawn near;

    /// The cursor is slower over somebody, and comes to rest on them.
    private static float Friction(Player p, Vector2 stick) {
        near = null;
        if (!Settings.Cur.settle || Find.DesignatorManager.SelectedDesignator != null || Merge.Progress < 1) return 1;
        var at = Shared.WorldCursor(p); float per = 2f * p.Driver.rootSize / p.Region.height, best = Mathf.Max(0.8f, 22f * per); best *= best;
        foreach (var q in Find.CurrentMap.mapPawns.AllPawnsSpawned) {
            var d = q.DrawPos - at; d.y = 0;
            if (d.sqrMagnitude < best && !q.Position.Fogged(q.Map)) { best = d.sqrMagnitude; near = q; }
        }
        if (near == null) return 1;
        if (stick.magnitude > Dead) return 0.55f;
        var to = near.DrawPos - at;
        p.Pointer.Pos += new Vector2(to.x, -to.z) / per * (1 - Mathf.Exp(-12f * Mathf.Min(Time.unscaledDeltaTime, 0.1f)));
        return 1;
    }

    /// Round dead zone, then a curve that keeps small movements small.
    public static Vector2 Shape(Vector2 v) {
        float m = v.magnitude;
        if (m < Dead) return Vector2.zero;
        float t = Mathf.Min(1f, (m - Dead) / (0.97f - Dead));
        return v / m * (t * (0.35f + 0.65f * t));
    }
}
