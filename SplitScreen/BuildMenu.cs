using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

using static SplitScreen.Lang;

namespace SplitScreen;

/// With many things to build the architect's menu grows up to the top of the screen and past it. Here it stops where the options say, and scrolls.
[HarmonyPatch]
internal static class BuildMenu_Scroll {
    private const float Rows = 89f; // a command and the gap above it

    /// How tall each category was when last drawn, and how far each player has gone up in it.
    private sealed class Place { public float Height, Up; }
    private static readonly ConditionalWeakTable<ArchitectCategoryTab, ConditionalWeakTable<object, Place>> places = new();
    private static readonly object mouse = new();

    private static ArchitectCategoryTab drawing;

    private static readonly AccessTools.FieldRef<float> drawn = AccessTools.StaticFieldRefAccess<float>(AccessTools.Field(typeof(GizmoGridDrawer), "heightDrawn"));

    [HarmonyPrefix, HarmonyPatch(typeof(ArchitectCategoryTab), nameof(ArchitectCategoryTab.DesignationTabOnGUI))]
    private static void Open(ArchitectCategoryTab __instance) => drawing = __instance;

    [HarmonyFinalizer, HarmonyPatch(typeof(ArchitectCategoryTab), nameof(ArchitectCategoryTab.DesignationTabOnGUI))]
    private static void Close() => drawing = null;

    private struct State { public Place Place; public bool Scrolls; public float Max; public Rect Port; }

    [HarmonyPrefix, HarmonyPatch(typeof(GizmoGridDrawer), nameof(GizmoGridDrawer.DrawGizmoGrid))]
    private static void Before(ref IEnumerable<Gizmo> gizmos, float startX, Func<Gizmo, bool> lowlightFunc, out State __state) {
        __state = default;
        // What a search in the menu doesn't find is greyed out by the game. Those who want can have it gone.
        if (drawing != null && Settings.Cur.hideUnfound && lowlightFunc != null) gizmos = gizmos.Where(g => !lowlightFunc(g)).ToList();
        // On a layout pass the game draws nothing and measures nothing, and what was measured before has to stay.
        if (drawing is not { } tab || !Settings.Cur.scrollBuild || Event.current.type == EventType.Layout) return;
        var place = places.GetOrCreateValue(tab).GetOrCreateValue((object) Split.Cur ?? mouse);
        __state.Place = place;
        float bottom = UI.screenHeight - 35, most = Mathf.Max(Rows * 2 + 14, Mathf.Floor(UI.screenHeight * Settings.Cur.buildHeight));
        if (place.Height <= most) return;
        __state.Scrolls = true;
        __state.Max = place.Height - most;
        // The commands are drawn where they would be without all this; the view moves over them. It starts at the bottom, as the menu does.
        // As wide as the columns the game will fill, so that the bar stands beside them.
        float gap = GizmoGridDrawer.GizmoSpacing.x;
        float columns = Mathf.Max(1, Mathf.Floor((UI.screenWidth - 147 - startX + gap) / (75 + gap)));
        var port = new Rect(startX, bottom - most, columns * (75 + gap) + 18, most);
        __state.Port = port;
        var all = new Rect(startX, bottom - place.Height, port.width - 18, place.Height);
        var at = new Vector2(0, __state.Max - Mathf.Clamp(place.Up, 0, __state.Max));
        Widgets.BeginScrollView(port, ref at, all);
        place.Up = __state.Max - at.y;
    }

    [HarmonyFinalizer, HarmonyPatch(typeof(GizmoGridDrawer), nameof(GizmoGridDrawer.DrawGizmoGrid))]
    private static void After(State __state) {
        if (__state.Place is not { } place) return;
        if (__state.Scrolls) {
            Widgets.EndScrollView();
            // At either end the view lets the wheel through, and the map would zoom under the menu.
            if (Event.current.type == EventType.ScrollWheel && __state.Port.Contains(Event.current.mousePosition)) Event.current.Use();
        }
        place.Height = GizmoGridDrawer.HeightDrawnRecently - 35;
        // Others make room for what can be seen of it.
        if (__state.Scrolls) drawn() = place.Height - __state.Max + 35;
    }
}

/// While something is being placed the menu is out of the way, and with it what it says about the thing. Y brings that back.
internal static class BuildMenu_Options {
    public static Wheel For(Player p, Designator tool) {
        var items = new List<WheelItem> {
            new() { Label = T("Details"), Icon = TexButton.Info, Do = () => Info(tool) }
        };
        if (tool is Designator_Build { PlacingDef: ThingDef { MadeFromStuff: true } } stuffed)
            items.Add(new WheelItem { Label = T("ChangeMaterial"), Icon = stuffed.icon, IconColor = stuffed.IconDrawColor, Do = () => stuffed.ProcessInput(new Event()) });
        if (Pads.Building(p))
            items.Add(new WheelItem { Label = T("BuildElse"), Icon = MainButtonDefOf.Architect.Icon, Do = () => Find.DesignatorManager.Deselect() });
        return new Wheel { Title = tool.LabelCap, Items = items };
    }

    /// The game's own card for a thing or a floor, with all its numbers. Other tools only have a few words.
    private static void Info(Designator tool) {
        Window card = tool switch {
            Designator_Build { PlacingDef: ThingDef thing } build => new Dialog_InfoCard(thing, build.StuffDef),
            Designator_Install { PlacingDef: ThingDef thing } => new Dialog_InfoCard(thing),
            Designator_Place { PlacingDef: { } def } => new Dialog_InfoCard(def),
            _ => new Dialog_MessageBox(tool.Desc, "OK".Translate(), title: tool.LabelCap)
        };
        Find.WindowStack.Add(card);
        Find.DesignatorManager.Select(tool); // any dialog drops what is in hand: it stays there, to be placed once the card is closed
    }
}

/// After typing a search there is nothing else to do than to take one of the things found: the highlight goes there.
internal static class BuildMenu_Search {
    public static void Done(Player p) {
        if (p.Nav.Target() is not MainTabWindow_Architect menu || !menu.quickSearchWidget.filter.Active) return;
        if (menu.OpenTab() is not { AnySearchMatches: true } tab) return;
        menu.selectedDesPanel = tab;
        p.Nav.ToFound();
    }
}

/// In a quarter of the screen what is said about a thing reached up under the strip of tabs. It gets shorter instead.
[HarmonyPatch(typeof(ArchitectCategoryTab), nameof(ArchitectCategoryTab.InfoRect), MethodType.Getter)]
internal static class BuildMenu_Info {
    private static void Postfix(ref Rect __result) {
        if (Split.Cur is { Pad: not null } p && Hints.For(p) && __result.yMin < 36) __result.yMin = 36;
    }
}
