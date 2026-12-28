using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace SplitScreen;

public class WheelItem {
    public string Label, Note, Id;  // Id: to find it again in the arrangement of the menu wheel
    public bool Hidden;
    public Texture Icon;
    public Color IconColor = Color.white;
    public bool Disabled;
    public Action Do;
    public bool Stay;               // opens another wheel
}

/// Up to eight choices around a circle, more on further pages.
public sealed class Wheel {
    public const int PerPage = 8;
    public string Title;
    public List<WheelItem> Items;
    public int Page, Chosen = -1;
    public Btn Opener;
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
        if (p == Whole.P) return items.Count == 0 ? null : new Wheel { Title = "Actions", Items = items };
        if (p.Ui.mapUI.selector.SingleSelectedThing is Pawn who && Steer.Can(who))
            items.Add(p.Steered == who ? new WheelItem { Label = "Let go", Icon = TexButton.CloseXSmall, Do = () => Steer.Stop(p) } : new WheelItem { Label = "Take control", Icon = TexButton.Reveal, IconColor = p.Color, Do = () => Steer.Start(p, who) });
        if (p.Ui.mapUI.selector.NumSelected > 0)
            items.Add(new WheelItem { Label = "Details", Icon = TexButton.Info, Do = () => p.Nav.Inspect(p.Ui.windows.WindowOfType<MainTabWindow_Inspect>()) });
        return items.Count == 0 ? null : new Wheel { Title = p.Ui.mapUI.selector.NumSelected == 1 ? p.Ui.mapUI.selector.SingleSelectedObject is ISelectable and Thing t ? t.LabelShortCap : "Actions" : "Actions", Items = items };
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
            items.Add(new WheelItem { Id = "Speed" + s, Label = "Speed " + s, Icon = TexButton.SpeedButtonTextures[s], Do = () => Shared.SetSpeed(p, speed) });
        }
        if (Split.Players.Count > 1) items.Add(new WheelItem { Id = "Cameras", Label = "Cameras", Icon = TexButton.AutoHomeArea, Do = () => Merge.NextMode(p) });
        items.Insert(Mathf.Min(Wheel.PerPage, items.Count), new WheelItem { Id = "Options", Label = "Controller options", Icon = TexButton.OpenInspectSettings, Do = () => Find.WindowStack.Add(new Dialog_ModSettings(SplitScreenMod.Instance)) });
        if (Split.Players.Count > 1) {
            var me = p != Whole.P ? p : Split.Players.Find(q => q.Own == Whole.Device) ?? Split.Players[0];
            bool two = Split.Players.Count == 2;
            items.Insert(Mathf.Min(Wheel.PerPage, items.Count), new WheelItem { Id = "Places", Label = two ? "Swap sides" : "Change places", Icon = TexButton.NextBig, Stay = !two,
                Do = () => { if (two) Split.Swap(me, Split.Players.Find(q => q != me)); else p.Wheel = Places(me); } });
        }
        bool helper = Prefs.AdaptiveTrainingEnabled;
        items.Add(new WheelItem { Id = "Helper", Label = helper ? "Hide learning helper" : "Show learning helper", Icon = TexButton.Info, Do = () => { Prefs.AdaptiveTrainingEnabled = !helper; Prefs.Save(); } });
        if (p != Whole.P && Split.Players.Find(q => q.Own == null) is { } mouse)
            items.Add(new WheelItem { Id = "Mouse", Label = "Mouse: with player 1", Icon = TexButton.Reveal, Do = () => Session.Leave(mouse) });
        else if (p != Whole.P && Split.Players.Count < Session.MaxPlayers)
            items.Add(new WheelItem { Id = "Mouse", Label = "Mouse: own player", Icon = TexButton.Reveal, Do = () => Session.Joining.Add(null) });
        if (p != Whole.P)
        items.Add(new WheelItem { Id = "Leave", Label = Split.Players.Count > 1 ? "Leave the game" : "Put controller away", Icon = TexButton.CloseXSmall, Do = () => Session.Leave(p) });
        return new Wheel { Title = "Menu", Items = Arranged(items, all), Owner = p };
    }

    /// With whom to change places on the screen.
    private static Wheel Places(Player me) => new() { Title = "Change places with", Items = Split.Seats.Where(q => q != me).Select(q => new WheelItem { Label = q.Name, Icon = Overlay.Dot, IconColor = q.Color, Do = () => Split.Swap(me, q) }).ToList() };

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
        return new Wheel { Title = "Architect", Items = items };
    }

    public static Wheel GoTo(Player p) {
        var items = new List<WheelItem>();
        foreach (var other in Split.Players) {
            if (other == p || p == Whole.P) continue;
            var o = other;
            items.Add(new WheelItem { Label = o.Name, Icon = Overlay.Dot, IconColor = o.Color, Do = () => { if (o.Map is { } m) CameraJumper.TryJump(Shared.WorldCursor(o).ToIntVec3(), m); } });
        }
        var home = Find.CurrentMap is { IsPlayerHome: true } ? Find.CurrentMap : Find.AnyPlayerHomeMap;
        if (home != null) items.Add(new WheelItem { Label = "Home", Icon = TexButton.AutoHomeArea, Do = () => CameraJumper.TryJump(Shared.HomeCentre(home), home) });
        if (p != Whole.P) {
            p.Marks.RemoveAll(m => !Find.Maps.Contains(m.map));
            foreach (var mark in p.Marks) { var m = mark; items.Add(new WheelItem { Label = m.name, Icon = TexButton.Search, IconColor = p.Color, Do = () => CameraJumper.TryJump(m.at.ToIntVec3(), m.map) }); }
            items.Add(new WheelItem { Label = "Mark this place", Icon = TexButton.Plus, Do = () => {
                if (p.Marks.Count >= 3) p.Marks.RemoveAt(0);
                var at = Shared.WorldCursor(p); var room = at.ToIntVec3().InBounds(p.Map) ? at.ToIntVec3().GetRoom(p.Map) : null;
                p.Marks.Add((room is { PsychologicallyOutdoors: false } ? room.Role.LabelCap.ToString() : "Place " + at.ToIntVec3().x + ", " + at.ToIntVec3().z, p.Map, at));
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
        return new Wheel { Title = "Go to", Items = items };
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
    private static void Before(Command __instance, Rect butRect) {
        Nav.InGizmo++;
        if (Split.Cur is { Pad: not null } p && Event.current.type == EventType.Repaint) p.CommandsBuilding.Add((__instance, __instance.Label));
    }

    [HarmonyFinalizer, HarmonyPatch(typeof(Command), "GizmoOnGUIInt")]
    private static void After(Rect butRect) {
        Nav.InGizmo--;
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
        Widgets.Label(new Rect(r.x, r.y, r.width - 30, 48), "Eight entries are on each page of the wheel. In the wheel itself, press " + Hints.Name(player, Btn.Y) + " to do the same.");
        var list = new Rect(r.x, r.y + 54, r.width, r.height - 54 - CloseButSize.y - 50);
        var inner = new Rect(0, 0, list.width - 18, items.Count * 32);
        Widgets.BeginScrollView(list, ref scroll, inner);
        for (int i = 0; i < items.Count; i++) {
            var it = items[i]; var row = new Rect(0, i * 32, inner.width, 32);
            if (i / Wheel.PerPage % 2 == 1) Widgets.DrawLightHighlight(row);
            if (it.Icon != null) { GUI.color = it.IconColor; GUI.DrawTexture(new Rect(4, row.y + 4, 24, 24), it.Icon, ScaleMode.ScaleToFit); GUI.color = Color.white; }
            Text.Anchor = TextAnchor.MiddleLeft; Widgets.Label(new Rect(36, row.y, row.width - 180, 32), it.Label); Text.Anchor = TextAnchor.UpperLeft;
            if (i > 0 && Widgets.ButtonText(new Rect(row.xMax - 140, row.y + 2, 46, 28), "Up")) { (items[i - 1], items[i]) = (it, items[i - 1]); break; }
            if (i < items.Count - 1 && Widgets.ButtonText(new Rect(row.xMax - 90, row.y + 2, 54, 28), "Down")) { (items[i + 1], items[i]) = (it, items[i + 1]); break; }
            if (!Wheels.Locked(it.Id)) { bool show = !it.Hidden; Widgets.Checkbox(new Vector2(row.xMax - 28, row.y + 4), ref show); it.Hidden = !show; }
        }
        Widgets.EndScrollView();
        if (Widgets.ButtonText(new Rect(r.x, list.yMax + 8, 200, 32), "Standard arrangement")) { Settings.Cur.wheelOrder = Settings.Cur.wheelHidden = ""; items = Wheels.Main(player, true).Items; }
    }

    public override void PreClose() { base.PreClose(); Wheels.Keep(items); }
}
