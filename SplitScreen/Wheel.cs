using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

using static SplitScreen.Lang;

namespace SplitScreen;

public class WheelItem {
    public string Label, Note, Id;  // Id: to find it again in the arrangement of the menu wheel
    public bool Hidden;
    public Texture Icon;
    public Color IconColor = Color.white;
    public bool Disabled;
    public Action Do;
    public Action Remove;           // with Y, for what the player has made themselves
    public bool Stay;               // opens another wheel
}

/// Up to eight choices around a circle, more on further pages.
public sealed class Wheel {
    public const int PerPage = 8;
    public string Title;
    public List<WheelItem> Items;
    public int Page, Chosen = -1;
    public Btn Opener;
    public bool Stays;              // letting go of the opener no longer chooses
    public float OpenedAt = Time.unscaledTime;
    /// The menu wheel can be arranged by its player: pick up a slice, point to where it goes, put it down.
    public Player Owner; public bool Arranging, Carrying;

    public void Arrange(bool on) {
        if (Owner == null) return;
        if (!on) Wheels.Keep(Items);
        var at = Current?.Id;
        Arranging = on; Carrying = false;
        Items = Wheels.Main(Owner, on).Items;
        int i = Items.FindIndex(x => x.Id == at);
        Page = i < 0 ? 0 : i / PerPage; Chosen = i < 0 ? -1 : i % PerPage;
        SoundDefOf.RowTabSelect.PlayOneShotOnCamera();
    }

    private void Carry(int to) {
        int from = Page * PerPage + Chosen;
        to = Mathf.Clamp(to, 0, Items.Count - 1);
        var it = Items[from]; Items.RemoveAt(from); Items.Insert(to, it);
        Page = to / PerPage; Chosen = to % PerPage;
    }

    public void Hide() {
        if (Current is not { } it) return;
        if (Wheels.Locked(it.Id)) { SoundDefOf.ClickReject.PlayOneShotOnCamera(); return; }
        it.Hidden = !it.Hidden;
        SoundDefOf.Click.PlayOneShotOnCamera();
    }

    public int Pages => Mathf.Max(1, (Items.Count + PerPage - 1) / PerPage);
    public int CountOnPage => Mathf.Min(PerPage, Items.Count - Page * PerPage);
    public WheelItem Current => Chosen >= 0 && Chosen < CountOnPage ? Items[Page * PerPage + Chosen] : null;

    /// Takes away what is pointed at. The others move up, so one of them must not be chosen just by letting go.
    public void Remove(Func<Wheel> again) {
        Current.Remove();
        Items = again().Items;
        Page = Mathf.Min(Page, Pages - 1); Chosen = -1; Stays = true;
        SoundDefOf.Click.PlayOneShotOnCamera();
    }

    public void Turn(int step) { if (Carrying && Pages > 1) { Carry((Page + step + Pages) % Pages * PerPage + Chosen); SoundDefOf.RowTabSelect.PlayOneShotOnCamera(); return; } if (Pages > 1) { Page = (Page + step + Pages) % Pages; if (Chosen >= CountOnPage) Chosen = -1; SoundDefOf.RowTabSelect.PlayOneShotOnCamera(); } }

    public void Point(Vector2 stick) {
        if (stick.magnitude < 0.55f || CountOnPage == 0) return;
        float angle = Mathf.Repeat(Mathf.Atan2(stick.x, stick.y) * Mathf.Rad2Deg, 360f), each = 360f / CountOnPage;
        int now = Mathf.RoundToInt(angle / each) % CountOnPage;
        // Stays on a slice until the stick is clearly in the next one.
        if (Chosen >= 0 && Chosen < CountOnPage && Mathf.Abs(Mathf.DeltaAngle(angle, Chosen * each)) < each * 0.6f) return;
        if (now != Chosen) { if (Carrying) Carry(Page * PerPage + now); else Chosen = now; SoundDefOf.Mouseover_Standard.PlayOneShotOnCamera(); }
    }
}

public static class Wheels {
    /// The commands that the game last drew for the player: of the selection, or of an architect category.
    public static Wheel Actions(Player p) {
        var items = new List<WheelItem>();
        foreach (var c in p.Commands) {
            string key = Key(c.cmd);
            items.Add(new WheelItem { Label = c.cmd.LabelCap.NullOrEmpty() ? c.cmd.Label : c.cmd.LabelCap, Icon = c.cmd.icon, IconColor = c.cmd.IconDrawColor, Disabled = c.cmd.Disabled, Note = c.cmd.Disabled ? c.cmd.disabledReason : null,
                Do = () => { p.Activate = key; p.Gui.Keys.Enqueue((KeyCode.None, '\0')); } });
        }
        if (p == Whole.P) return items.Count == 0 ? null : new Wheel { Title = T("Actions"), Items = items };
        if (p.Ui.mapUI.selector.SingleSelectedThing is Pawn who && Steer.Can(who))
            items.Add(p.Steered == who ? new WheelItem { Label = T("LetGo"), Icon = TexButton.CloseXSmall, Do = () => Steer.Stop(p) } : new WheelItem { Label = T("TakeControl"), Icon = TexButton.Reveal, IconColor = p.Color, Do = () => Steer.Start(p, who) });
        if (p.Ui.mapUI.selector.NumSelected > 0)
            items.Add(new WheelItem { Label = T("Details"), Icon = TexButton.Info, Do = () => Details(p) });
        return items.Count == 0 ? null : new Wheel { Title = p.Ui.mapUI.selector.NumSelected == 1 ? p.Ui.mapUI.selector.SingleSelectedObject is ISelectable and Thing t ? t.LabelShortCap : T("Actions") : T("Actions"), Items = items };
    }

    /// What a thing is, on its information card. Somebody's details are the tabs of the pane about them, and so is what is about
    /// several things or a zone: there the highlight goes into the pane.
    private static void Details(Player p) {
        switch (p.Ui.mapUI.selector.SingleSelectedThing) {
            case null or Pawn: p.Nav.Inspect(p.Ui.windows.WindowOfType<MainTabWindow_Inspect>()); break;
            case var t when t is IConstructible c && t.def.entityDefToBuild is { } built: // a blueprint or frame: about what it will be
                Find.WindowStack.Add(built is ThingDef def ? new Dialog_InfoCard(def, c.EntityToBuildStuff()) : new Dialog_InfoCard(built)); break;
            case var t: Find.WindowStack.Add(new Dialog_InfoCard(t)); break;
        }
    }

    public static string Key(Command c) => c.Label + "|" + (c.icon != null ? c.icon.name : "") + "|" + c.GetType().Name;

    public static List<MainButtonDef> MainButtons() =>
        DefDatabase<MainButtonDef>.AllDefsListForReading.Where(d => d.buttonVisible && d != MainButtonDefOf.Inspect && d.Worker.Visible && !d.Worker.Disabled).OrderBy(d => d.order).ToList();

    private static readonly string[] first = { "Architect", "Work", "Schedule", "Assign", "Research", "Quests", "World", "Menu" };

    /// What is needed to get to the options again, or out.
    internal static bool Locked(string id) => id is "Options" or "Leave" or "Menu";

    /// Remembers an arrangement, also for entries that aren't there right now.
    internal static void Keep(List<WheelItem> items) {
        var s = Settings.Cur; var ids = items.ConvertAll(i => i.Id);
        s.wheelOrder = string.Join("|", ids.Concat((s.wheelOrder ?? "").Split('|').Where(o => o.Length > 0 && !ids.Contains(o))));
        s.wheelHidden = string.Join("|", items.Where(i => i.Hidden).Select(i => i.Id).Concat((s.wheelHidden ?? "").Split('|').Where(o => o.Length > 0 && !ids.Contains(o))));
        SplitScreenMod.Save();
    }

    private static List<WheelItem> Arranged(List<WheelItem> items, bool all) {
        var order = (Settings.Cur.wheelOrder ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries); var hidden = (Settings.Cur.wheelHidden ?? "").Split('|');
        foreach (var i in items) i.Hidden = !Locked(i.Id) && Array.IndexOf(hidden, i.Id) >= 0;
        if (order.Length > 0) {
            var sorted = items.Where(i => Array.IndexOf(order, i.Id) >= 0).OrderBy(i => Array.IndexOf(order, i.Id)).ToList();
            // What is new, for example from another mod, comes after what it normally follows.
            for (int k = 0; k < items.Count; k++) if (!sorted.Contains(items[k])) sorted.Insert(k == 0 ? 0 : sorted.IndexOf(items[k - 1]) + 1, items[k]);
            items = sorted;
        }
        return all ? items : items.Where(i => !i.Hidden).ToList();
    }

    public static Wheel Main(Player p, bool all = false) {
        var items = new List<WheelItem>();
        foreach (var d in MainButtons().OrderBy(d => { int i = Array.IndexOf(first, d.defName); return i < 0 ? 100 + d.order : i; })) {
            var def = d;
            bool architect = def == MainButtonDefOf.Architect;
            items.Add(new WheelItem { Id = def.defName, Label = def.LabelCap, Icon = def.Icon, Stay = architect, Do = () => { if (architect) p.Wheel = Architect(p); else def.Worker.Activate(); } });
        }
        for (int s = 1; s <= 3; s++) {
            var speed = (TimeSpeed) s;
            items.Add(new WheelItem { Id = "Speed" + s, Label = T("Speed", s), Icon = TexButton.SpeedButtonTextures[s], Do = () => Shared.SetSpeed(p, speed) });
        }
        if (Split.Players.Count > 1) items.Add(new WheelItem { Id = "Cameras", Label = T("Cameras"), Icon = TexButton.AutoHomeArea, Do = () => Merge.NextMode(p) });
        items.Insert(Mathf.Min(Wheel.PerPage, items.Count), new WheelItem { Id = "Options", Label = T("Options"), Icon = TexButton.OpenInspectSettings, Do = () => Find.WindowStack.Add(new Dialog_ModSettings(SplitScreenMod.Instance)) });
        if (Split.Players.Count > 1) {
            var me = p != Whole.P ? p : Split.Players.Find(q => q.Own == Whole.Device) ?? Split.Players[0];
            bool two = Split.Players.Count == 2;
            items.Insert(Mathf.Min(Wheel.PerPage, items.Count), new WheelItem { Id = "Places", Label = T(two ? "SwapSides" : "ChangePlaces"), Icon = TexButton.NextBig, Stay = !two,
                Do = () => { if (two) Split.Swap(me, Split.Players.Find(q => q != me)); else p.Wheel = Places(me); } });
        }
        // The three speeds belong together, on the second page: what is put in before them must not push one off it.
        var speeds = items.FindAll(i => i.Id.StartsWith("Speed"));
        int last = Mathf.Min(Wheel.PerPage * 2, items.Count);
        items.RemoveAll(speeds.Contains);
        items.InsertRange(last - speeds.Count, speeds);
        bool helper = Prefs.AdaptiveTrainingEnabled;
        items.Add(new WheelItem { Id = "Helper", Label = T(helper ? "HideHelper" : "ShowHelper"), Icon = TexButton.Info, Do = () => { Prefs.AdaptiveTrainingEnabled = !helper; Prefs.Save(); } });
        if (p != Whole.P && Split.Players.Find(q => q.Own == null) is { } mouse)
            items.Add(new WheelItem { Id = "Mouse", Label = T("MouseWith1"), Icon = TexButton.Reveal, Do = () => Session.Leave(mouse) });
        else if (p != Whole.P && Split.Players.Count < Session.MaxPlayers)
            items.Add(new WheelItem { Id = "Mouse", Label = T("MouseOwn"), Icon = TexButton.Reveal, Do = () => Session.Joining.Add(null) });
        if (p != Whole.P)
        items.Add(new WheelItem { Id = "Leave", Label = T(Split.Players.Count > 1 ? "LeaveGame" : "PutPadAway"), Icon = TexButton.CloseXSmall, Do = () => Session.Leave(p) });
        return new Wheel { Title = T("Menu"), Items = Arranged(items, all), Owner = p };
    }

    /// With whom to change places on the screen.
    private static Wheel Places(Player me) => new() { Title = T("ChangePlacesWith"), Items = Split.Seats.Where(q => q != me).Select(q => new WheelItem { Label = q.Name, Icon = Overlay.Dot, IconColor = q.Color, Do = () => Split.Swap(me, q) }).ToList() };

    public static Wheel Architect(Player p) {
        var items = new List<WheelItem>();
        var tab = (MainTabWindow_Architect) MainButtonDefOf.Architect.TabWindow;
        foreach (var panel in tab.desPanelsCached) {
            if (!panel.Visible) continue;
            var it = panel;
            items.Add(new WheelItem { Label = it.def.LabelCap, Icon = it.def.ResolvedAllowedDesignators.FirstOrDefault(d => d is not Designator_Cancel and not Designator_Deconstruct && d.Visible)?.icon as Texture, Do = () => {
                Find.MainTabsRoot.SetCurrentTab(MainButtonDefOf.Architect);
                tab.selectedDesPanel = it;
            } });
        }
        return new Wheel { Title = MainButtonDefOf.Architect.LabelCap, Items = items };
    }

    public static Wheel GoTo(Player p) {
        var items = new List<WheelItem>();
        foreach (var other in Split.Players) {
            if (other == p || p == Whole.P) continue;
            var o = other;
            items.Add(new WheelItem { Label = o.Name, Icon = Overlay.Dot, IconColor = o.Color, Do = () => { if (o.Map is { } m) CameraJumper.TryJump(Shared.WorldCursor(o).ToIntVec3(), m); } });
        }
        var home = Find.CurrentMap is { IsPlayerHome: true } ? Find.CurrentMap : Find.AnyPlayerHomeMap;
        if (home != null) items.Add(new WheelItem { Label = T("Home"), Icon = TexButton.AutoHomeArea, Do = () => CameraJumper.TryJump(Shared.HomeCentre(home), home) });
        if (p != Whole.P) {
            foreach (var mark in SavedMarks.Of(p)) { var m = mark; items.Add(new WheelItem { Label = m.Name, Icon = TexButton.Search, IconColor = p.Color, Do = () => { CameraJumper.TryJump(m.At.ToIntVec3(), m.Map); Find.CameraDriver.JumpToCurrentMapLoc(m.At); }, Remove = () => SavedMarks.Remove(m) }); }
            items.Add(new WheelItem { Label = T("MarkPlace"), Icon = TexButton.Plus, Do = () => {
                var at = p.Driver.rootPos; at.y = 0; // the middle of their screen, so that going back shows the same
                var room = at.ToIntVec3().InBounds(p.Map) ? at.ToIntVec3().GetRoom(p.Map) : null;
                SavedMarks.Add(p, room is { PsychologicallyOutdoors: false } ? room.Role.LabelCap.ToString() : T("PlaceAt", at.ToIntVec3().x, at.ToIntVec3().z), at);
            } });
        }
        var letters = Find.LetterStack.LettersListForReading;
        for (int i = letters.Count - 1; i >= 0 && i >= letters.Count - 3; i--) {
            var l = letters[i];
            items.Add(new WheelItem { Label = l.Label.CapitalizeFirst(), Icon = l.def.Icon, IconColor = l.def.color, Do = l.OpenLetter });
        }
        foreach (var al in ((UIRoot_Play) Find.UIRoot).alerts.activeAlerts.Take(Wheel.PerPage - items.Count % Wheel.PerPage)) {
            var a = al;
            items.Add(new WheelItem { Label = a.GetLabel(), Icon = TexButton.Info, IconColor = a.Priority == AlertPriority.Critical ? ColorLibrary.RedReadable : Color.yellow, Do = a.OnClick });
        }
        while (items.Count % Wheel.PerPage != 0) items.Add(new WheelItem { Label = "", Disabled = true });
        foreach (var pawn in Find.ColonistBar.GetColonistsInOrder()) {
            var c = pawn;
            items.Add(new WheelItem { Label = c.LabelShortCap, Icon = PortraitsCache.Get(c, ColonistBarColonistDrawer.PawnTextureSize, Rot4.South, ColonistBarColonistDrawer.PawnTextureCameraOffset, 1.28205f), Do = () => CameraJumper.TryJumpAndSelect(c) });
        }
        return new Wheel { Title = T("GoTo"), Items = items };
    }
}

[HarmonyPatch]
internal static class Wheel_Commands {
    /// Nothing is pointed at while a wheel is open or the mouse is somewhere else.
    [HarmonyPrefix, HarmonyPatch(typeof(TooltipHandler), nameof(TooltipHandler.TipRegion), typeof(Rect), typeof(TipSignal))]
    private static bool Tips() => Split.Cur is not { } p || p.Wheel == null && !(p.Pad == null && p.Pointer.Away && !Merge.Whole);

    /// The game draws the commands of the selection and the architect's buildings with the same method.
    [HarmonyPrefix, HarmonyPatch(typeof(GizmoGridDrawer), nameof(GizmoGridDrawer.DrawGizmoGrid))]
    private static void Grid(ref Func<Gizmo, bool> customActivatorFunc) {
        if (Split.Cur is not { } p || p.Pad == null) return;
        if (Event.current.type == EventType.Repaint) p.CommandsFrame = Time.frameCount;
        if (p.Activate == null || Event.current.type is EventType.Layout or EventType.Repaint) return;
        var before = customActivatorFunc;
        customActivatorFunc = g => {
            if (before != null && before(g)) return true;
            if (p.Activate == null || g is not Command c || Wheels.Key(c) != p.Activate) return false;
            p.Activate = null;
            return true;
        };
    }

    [HarmonyPrefix, HarmonyPatch(typeof(Command), "GizmoOnGUIInt")]
    private static void Before(Command __instance, Rect butRect, GizmoRenderParms parms, out bool __state) {
        Nav.InGizmo++;
        __state = parms.highLight; // what a search has found
        if (__state) Nav.InFound++;
        if (Split.Cur is { Pad: not null } p && Event.current.type == EventType.Repaint) p.CommandsBuilding.Add((__instance, __instance.Label));
    }

    [HarmonyFinalizer, HarmonyPatch(typeof(Command), "GizmoOnGUIInt")]
    private static void After(Rect butRect, bool __state) {
        Nav.InGizmo--;
        if (__state) Nav.InFound--;
        if (Split.Cur is { Pad: not null, Mode: PadMode.Map, Wheel: null } p && Event.current.type == EventType.Repaint && p.CommandsBuilding.Count == 1 && p.Ui?.mapUI.designatorManager.SelectedDesignator == null)
            Hints.Glyph(p, Btn.Y, new Rect(butRect.x + 3, butRect.y + 3, 22, 22));
    }
}

/// The same arrangement for the mouse, or with the highlight.
public sealed class WheelWindow : Window {
    private readonly Player player = Split.Cur ?? (Split.Players.Count > 0 ? Split.Players[0] : Whole.P);
    private List<WheelItem> items; private Vector2 scroll;

    public WheelWindow() { doCloseButton = true; absorbInputAroundWindow = true; forcePause = true; items = Wheels.Main(player, true).Items; }
    public override Vector2 InitialSize => new(480, 640);

    public override void DoWindowContents(Rect r) {
        Text.Font = GameFont.Small;
        string intro = T("EightEntries", Hints.Name(player, Btn.Y)); float top = Text.CalcHeight(intro, r.width - 30) + 6;
        Widgets.Label(new Rect(r.x, r.y, r.width - 30, top), intro);
        var list = new Rect(r.x, r.y + top, r.width, r.height - top - CloseButSize.y - 50);
        string up = T("Up"), down = T("Down"); float wide = Mathf.Max(46, Mathf.Max(Text.CalcSize(up).x, Text.CalcSize(down).x) + 16);
        var inner = new Rect(0, 0, list.width - 18, items.Count * 32);
        Widgets.BeginScrollView(list, ref scroll, inner);
        for (int i = 0; i < items.Count; i++) {
            var it = items[i]; var row = new Rect(0, i * 32, inner.width, 32);
            if (i / Wheel.PerPage % 2 == 1) Widgets.DrawLightHighlight(row);
            if (it.Icon != null) { GUI.color = it.IconColor; GUI.DrawTexture(new Rect(4, row.y + 4, 24, 24), it.Icon, ScaleMode.ScaleToFit); GUI.color = Color.white; }
            Text.Anchor = TextAnchor.MiddleLeft; Widgets.Label(new Rect(36, row.y, row.width - 88 - 2 * wide, 32), it.Label); Text.Anchor = TextAnchor.UpperLeft;
            if (i > 0 && Widgets.ButtonText(new Rect(row.xMax - 44 - 2 * wide, row.y + 2, wide, 28), up)) { (items[i - 1], items[i]) = (it, items[i - 1]); break; }
            if (i < items.Count - 1 && Widgets.ButtonText(new Rect(row.xMax - 40 - wide, row.y + 2, wide, 28), down)) { (items[i + 1], items[i]) = (it, items[i + 1]); break; }
            if (!Wheels.Locked(it.Id)) { bool show = !it.Hidden; Widgets.Checkbox(new Vector2(row.xMax - 28, row.y + 4), ref show); it.Hidden = !show; }
        }
        Widgets.EndScrollView();
        if (Widgets.ButtonText(new Rect(r.x, list.yMax + 8, Mathf.Max(200, Text.CalcSize(T("StandardArrangement")).x + 24), 32), T("StandardArrangement"))) { Settings.Cur.wheelOrder = Settings.Cur.wheelHidden = ""; items = Wheels.Main(player, true).Items; }
    }

    public override void PreClose() { base.PreClose(); Wheels.Keep(items); }
}
