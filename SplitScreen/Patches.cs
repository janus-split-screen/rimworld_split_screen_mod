using System;
using System.Collections.Generic;
using Brutal.ImGuiApi;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using RimWorldWaylith;
using RimWorldWaylith.Imgui;
using RimWorldWaylith.Rendering;
using UnityEngine;
using Verse;
using Waylith.Rendering;

namespace SplitScreen;

[StaticConstructorOnStartup]
public static class Startup {
    static Startup() {
        StaticSwap.Setup();
        Leaks.Setup();
        var h = new Harmony("amonkeyboss.splitscreen");
        h.PatchAll(typeof(Startup).Assembly);
        Recompile(h);
        LongEventHandler.ExecuteWhenFinished(() => Foreign_Patches.Find(h));
        LongEventHandler.ExecuteWhenFinished(() => { if (Settings.Cur.english) SplitScreenMod.ApplyKeyNames(); });
        Log.Message("[SplitScreen] ready");
    }

    /// The engine is compiled with its small methods built into their callers, and by the time mods load, busy callers are past
    /// noticing patches. An empty patch makes them be compiled again, now with calls to the patched methods.
    private static void Recompile(Harmony h) {
        var empty = new HarmonyMethod(typeof(Startup), nameof(Nothing));
        void Do(Type t, params string[] names) {
            foreach (var m in AccessTools.GetDeclaredMethods(t))
                if (Array.IndexOf(names, m.Name) >= 0 && !m.IsGenericMethod && m.HasMethodBody()) h.Patch(m, prefix: empty);
        }
        Do(typeof(GUI), "set_matrix", "RunPendingWindows", "RunPendingWindow", "DispatchInputToWindows", "ProcessPendingWindows", "BeginGroup", "EndGroup", "BeginScrollView", "EndScrollView", "BeginClip", "EndClip");
        Do(typeof(GUIUtility), "ScreenToGUIPoint", "GUIToScreenPoint", "GUIToScreenRect", "ScaleAroundPivot", "RotateAroundPivot");
        Do(typeof(UI), "ApplyUIScale", "GUIToScreenPoint", "GUIToScreenRect", "RotateAroundPivot", "get_MousePositionOnUI", "get_MousePositionOnUIInverted", "get_MousePosUIInvertedUseEventIfCan", "MapToUIPosition", "UIToMapPosition");
        Do(typeof(KeyBindingDef), "get_IsDown", "get_JustPressed", "get_IsDownEvent", "get_KeyDownEvent");
        Do(typeof(Mouse), "IsOver", "IsInputBlockedNow");
        Do(typeof(UnityGUIBugsFixer), "OnGUI", "MouseDrag", "IsLeftMouseButtonPressed");
    }

    private static void Nothing() { }
}

// -------------------------------------------------------------------- the frame, once per player

[HarmonyPatch(typeof(ImguiDispatch), nameof(ImguiDispatch.DispatchInput))]
internal static class Frame_Input {
    private static bool Prefix(ImguiDispatch __instance, ImGuiHost host) {
        if (__instance != Bootstrap._imguiDispatch) return true;
        Split.BeginFrame();
        if (Whole.On) {
            __instance._typedChars.Clear();
            using (Split.Enter(Whole.P)) {
                try { Pads.Drive(Whole.P, Whole.P.Pad.Read()); Whole.P.Gui.Input(host); } catch (Exception e) { Log.ErrorOnce("[SplitScreen] input: " + e, 7431099); }
            }
            return false;
        }
        if (!Split.Active) return true;
        __instance._typedChars.Clear();
        PlayerGui.HookText();
        Inputs.Read();
        foreach (var p in Split.Players)
            using (Split.Enter(p)) {
                try { p.Gui.Input(host); if (Array.IndexOf(p.Pointer.Down, true) >= 0) p.ActedAt = Time.unscaledTime; } catch (Exception e) { Log.ErrorOnce("[SplitScreen] input of player " + (p.Index + 1) + ": " + e, 7431100 + p.Index); }
            }
        return false;
    }
}

[HarmonyPatch(typeof(ImguiDispatch), nameof(ImguiDispatch.Draw))]
internal static class Frame_Draw {
    private static bool Prefix(ImguiDispatch __instance, ImGuiHost host) {
        if (__instance != Bootstrap._imguiDispatch || !Split.Active && !Whole.On) return true;
        var backend = __instance.backend;
        backend.BeginFrame();
        try {
            if (Whole.On) using (Split.Enter(Whole.P)) Whole.P.Gui.Draw();
            else foreach (var p in Split.Players) using (Split.Enter(p)) p.Gui.Draw();
        } catch (Exception e) { Log.ErrorOnce("[SplitScreen] drawing the interface: " + e, 7431001); }
        finally { backend.EndFrame(); }
        return false;
    }
}

/// Player 1's windows don't get the size of the whole screen for a single frame. Some mods load something anew for every new size, with a
/// loading screen, which would go on forever. After their prefixes, so that they see that nothing has changed.
[HarmonyPatch(typeof(WindowStack), "AdjustWindowsIfResolutionChanged")]
internal static class Frame_NoNewSize {
    [HarmonyPriority(Priority.Last)]
    private static bool Prefix() => !Split.Between;
}

/// A smaller scale, the planet for everybody, a player who joins: that isn't a new resolution. The windows are told, but other mods,
/// which may close their window and make its contents anew, only hear of it when the screen itself has changed.
[HarmonyPatch(typeof(WindowStack), "AdjustWindowsIfResolutionChanged")]
internal static class Frame_OwnNewSize {
    private sealed class Seen { public Vector3 Screen; }
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<WindowStack, Seen> seen = new();

    [HarmonyPriority(Priority.First)]
    private static void Prefix(WindowStack __instance) {
        if (Split.Between) return;
        var now = new Vector3(Split.FullW, Split.FullH, Prefs.UIScale / (Split.Cur?.Scale ?? 1));
        bool known = seen.TryGetValue(__instance, out var last);
        if (!known) seen.Add(__instance, last = new Seen { Screen = now });
        bool same = last.Screen == now;
        last.Screen = now;
        var size = new IntVec2(UI.screenWidth, UI.screenHeight);
        if (!same) Split.ForgetPlaces();
        if (!same || Split.Players.Count == 0 || size == __instance.prevResolution) return;
        __instance.prevResolution = size;
        foreach (var w in __instance.windows.ToArray()) Split.Place(w);
        if (Verse.Current.ProgramState == ProgramState.Playing) Find.ColonistBar.MarkColonistsDirty();
    }
}

[HarmonyPatch(typeof(WindowStack), nameof(WindowStack.Add))]
internal static class Frame_FitEarly {
    [HarmonyPriority(Priority.Last)]
    private static void Prefix(Window window, bool __runOriginal, out (Player, float?) __state) => __state = (Split.Cur, __runOriginal ? Split.FitEarly(window) : null);
    private static void Postfix(Window window, bool __runOriginal) { if (__runOriginal && Split.Cur != null) Split.Placed(window); }
    private static void Finalizer((Player p, float? scale) __state) { if (__state.scale is { } s) Split.SetScale(__state.p, s); }
}

[HarmonyPatch(typeof(UIRoot_Play), nameof(UIRoot_Play.UIRootUpdate))]
internal static class Frame_UiUpdate {
    private static bool Prefix() {
        if (!Split.Active || Split.Cur != null) return true;
        foreach (var p in Split.Players)
            using (Split.Enter(p)) {
                // On a joined picture everybody sees what the others select and plan, also across the line between them.
                if (Merge.Whole) { DrawTags.Mark((Player) null); Merge.ShowWholeRect(); }
                p.Ui.UIRootUpdate();
            }
        return false;
    }
}

/// The arrows to what somebody points at in a message, letter or alert: in their own view, from where they look.
[HarmonyPatch(typeof(TargetHighlighter), nameof(TargetHighlighter.TargetHighlighterUpdate))]
internal static class Frame_Arrows {
    private static bool Prefix() {
        if (!Split.Active || Split.Cur != null) return true;
        foreach (var p in Split.Players) using (Split.Enter(p)) TargetHighlighter.TargetHighlighterUpdate();
        return false;
    }
}

/// The letters belong to everybody, but which one somebody points at doesn't.
[HarmonyPatch(typeof(LetterStack), nameof(LetterStack.Notify_LetterMouseover))]
internal static class Letter_Under {
    private static bool Prefix(Letter let) {
        if (!Split.Active || Split.Cur is not { } p) return true;
        p.LetterUnder = let;
        return false;
    }
}

[HarmonyPatch(typeof(LetterStack), nameof(LetterStack.LetterStackUpdate))]
internal static class Letter_Arrows {
    private static void Prefix(LetterStack __instance) {
        foreach (var p in Split.Players) {
            var let = p.LetterUnder; p.LetterUnder = null;
            if (let == null || !Split.Active || !__instance.LettersListForReading.Contains(let)) continue;
            using (Split.Enter(p)) let.lookTargets.TryHighlight();
        }
    }
}

/// The other players' cursors are marks on the map, so they are drawn before everything that can be open over it.
[HarmonyPatch(typeof(MapInterface), nameof(MapInterface.MapInterfaceOnGUI_BeforeMainTabs))]
internal static class Draw_Others {
    private static void Prefix() {
        if (Event.current.type == EventType.Repaint && Split.Active && !Whole.On && !Merge.Whole && Split.Cur is { Driver: not null } p && p != Whole.P) Overlay.Others(p);
    }
}

/// The mouse and keyboard player has a key for the cameras. It can be changed in the game's key options.
[HarmonyPatch(typeof(UIRoot_Play), nameof(UIRoot_Play.UIRootOnGUI))]
internal static class Key_Cameras {
    private static KeyBindingDef key;

    private static void Postfix() {
        if (!Split.Active || Whole.On || (Split.Cur ?? Split.Players[0]) is not { Pad: null } p || Event.current.type != EventType.KeyDown) return;
        key ??= DefDatabase<KeyBindingDef>.GetNamedSilentFail("SplitScreen_Cameras");
        if (key is not { KeyDownEvent: true }) return;
        Merge.NextMode(p);
        Event.current.Use();
    }
}

[HarmonyPatch]
internal static class Frame_Cameras {
    private static IEnumerable<System.Reflection.MethodBase> TargetMethods() => new[] { AccessTools.Method(typeof(CameraDriver), nameof(CameraDriver.Update)), AccessTools.Method(typeof(CameraDriver), nameof(CameraDriver.OnPreCull)) };

    private static bool Prefix(CameraDriver __instance, ref Split.Scope? __state, System.Reflection.MethodBase __originalMethod) {
        __state = null;
        if (Verse.Current.Game is { } game && game.currentMapIndex >= game.maps.Count) return false; // its map has just gone, and the game would crash
        var p = Split.OwnerOf(__instance);
        if (p == null) return true;
        if (!Split.Active) return p.Index == 0;
        if (Split.Cur != p) __state = Split.Enter(p);
        if (__originalMethod.Name == nameof(CameraDriver.Update)) Merge.Before(p);
        return true;
    }

    private static void Postfix(CameraDriver __instance, System.Reflection.MethodBase __originalMethod) {
        if (Split.Active && __originalMethod.Name == nameof(CameraDriver.Update) && Split.OwnerOf(__instance) is { } p) Merge.After(p);
    }

    private static void Finalizer(ref Split.Scope? __state) { __state?.Dispose(); __state = null; }
}

/// The map is updated once, and drawn once for everybody who looks at it.
[HarmonyPatch(typeof(Map), nameof(Map.MapUpdate))]
internal static class Frame_Map {
    private static bool Prefix(Map __instance) {
        if (!Split.Active || Split.Cur != null) return true;
        bool updated = false;
        foreach (var p in Split.Players) {
            if (p.Map != __instance) continue;
            using (Split.Enter(p)) {
                if (!updated) __instance.MapUpdate(); else Draw(__instance);
                updated = true;
            }
        }
        return !updated;
    }

    /// The drawing part of Map.MapUpdate.
    private static void Draw(Map map) {
        GlobalRendererUtility.UpdateGlobalShadersParams();
        PlantFallColors.SetFallShaderGlobals(map);
        map.waterInfo.SetTextures();
        map.mapDrawer.MapMeshDrawerUpdate_First();
        map.mapDrawer.DrawMapMesh();
        map.dynamicDrawManager.DrawDynamicThings();
        map.gameConditionManager.GameConditionManagerDraw(map);
        MapEdgeClipDrawer.DrawClippers(map);
        map.designationManager.DrawDesignations();
        map.overlayDrawer.DrawAllOverlays();
        map.temporaryThingDrawer.Draw();
        map.flecks.FleckManagerDraw();
        map.areaManager.AreaManagerUpdate(); // which only draws
    }
}

/// The parts that mods add to a map run once, but what they draw is for everybody who looks at it, wherever they look.
[HarmonyPatch(typeof(MapComponentUtility), nameof(MapComponentUtility.MapComponentUpdate))]
internal static class Frame_MapParts {
    private static void Prefix(Map map, out bool __state) {
        __state = Split.Active && Split.Cur != null;
        if (!__state) return;
        CellRect all = default; bool any = false;
        var me = Split.Cur;
        foreach (var p in Split.Players) {
            if (p.Map != map) continue;
            using (Split.Enter(p)) {
                var r = Find.CameraDriver.CurrentViewRect;
                all = !any ? r : CellRect.FromLimits(Mathf.Min(all.minX, r.minX), Mathf.Min(all.minZ, r.minZ), Mathf.Max(all.maxX, r.maxX), Mathf.Max(all.maxZ, r.maxZ));
                any = true;
            }
        }
        Split.ForgetView();
        if (any) { CameraDriver.lastViewRect = all; CameraDriver.lastViewRectGetFrame = Time.frameCount; }
        DrawTags.Mark(map);
    }
    private static void Finalizer(bool __state) { if (!__state) return; Split.ForgetView(); DrawTags.Mark(Split.Cur); }
}

/// Signs over things, such as the question mark over a trader, are asked for by the interface, and forgotten as soon as they are drawn
/// once. So whoever comes next on the same map gets them again.
[HarmonyPatch(typeof(OverlayDrawer), nameof(OverlayDrawer.DrawAllOverlays))]
internal static class Frame_Signs {
    private sealed class Asked { public int Frame = -1; public readonly List<KeyValuePair<Thing, OverlayTypes>> List = new(); }
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<OverlayDrawer, Asked> asked = new();

    private static void Prefix(OverlayDrawer __instance) {
        if (!Split.Active || Split.Cur == null) return;
        var a = asked.GetOrCreateValue(__instance); var now = __instance.overlaysToDraw;
        if (a.Frame != Time.frameCount) { a.Frame = Time.frameCount; a.List.Clear(); a.List.AddRange(now); return; }
        foreach (var (thing, what) in a.List) now[thing] = now.TryGetValue(thing, out var had) ? had | what : what;
    }
}

/// Coloured cells, such as the areas for roofs, are asked for in one place and drawn in another, so they remember who asked.
[HarmonyPatch(typeof(CellBoolDrawer))]
internal static class Frame_Cells {
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CellBoolDrawer, HashSet<Player>> asked = new();

    [HarmonyPrefix, HarmonyPatch(nameof(CellBoolDrawer.MarkForDraw))]
    private static bool Mark(CellBoolDrawer __instance) {
        if (!Split.Active || Split.Cur is not { } p) return true;
        asked.GetOrCreateValue(__instance).Add(p);
        return false;
    }

    [HarmonyPrefix, HarmonyPatch(nameof(CellBoolDrawer.CellBoolDrawerUpdate))]
    private static void Draw(CellBoolDrawer __instance, ref bool ___wantDraw) {
        if (Split.Active && Split.Cur is { } p) ___wantDraw = asked.TryGetValue(__instance, out var who) && who.Remove(p);
    }
}

/// What disappears is taken out of the selection of everybody, not only of the one whose turn it is.
[HarmonyPatch]
internal static class Frame_Gone {
    private static void Gone(object o) {
        if (!Split.Active || Current.ProgramState != ProgramState.Playing) return;
        foreach (var p in Split.Players) {
            if (p.Ui?.mapUI?.selector is not { } s || !s.IsSelected(o)) continue;
            if (p == Split.Cur) { Take(o); continue; }
            using (Split.Enter(p)) Take(o);
        }
    }

    private static void Take(object o) { Find.Selector.Deselect(o); Find.MainButtonsRoot.tabs.Notify_SelectedObjectDespawned(); }

    [HarmonyPostfix, HarmonyPatch(typeof(Thing), nameof(Thing.DeSpawn))] private static void Despawned(Thing __instance) => Gone(__instance);
    [HarmonyPostfix, HarmonyPatch(typeof(Thing), nameof(Thing.Destroy))] private static void Destroyed(Thing __instance) => Gone(__instance);
    [HarmonyPostfix, HarmonyPatch(typeof(ZoneManager), nameof(ZoneManager.DeregisterZone))] private static void NoZone(Zone __0) => Gone(__0);
    [HarmonyPostfix, HarmonyPatch(typeof(PlanManager), nameof(PlanManager.DeregisterPlan))] private static void NoPlan(Plan __0) => Gone(__0);
}

/// Everybody's areas are on the one picture when the cameras are joined.
[HarmonyPatch(typeof(AreaManager), nameof(AreaManager.AreaManagerUpdate))]
internal static class Frame_AreasJoined {
    private static void Prefix() { if (Split.Active && Split.Cur != null && Merge.Whole) DrawTags.Mark((Player) null); }
    private static void Finalizer() { if (Split.Active && Split.Cur != null && Merge.Whole) DrawTags.Mark(Split.Cur); }
}

// -------------------------------------------------------------------- pictures

[HarmonyPatch(typeof(MapRenderFeature), nameof(MapRenderFeature.CaptureFrame))]
internal static class Draw_MainView {
    /// The players' own views take its place. It still counts as active, because effects ask it.
    private static bool Prefix(MapRenderFeature __instance, ref object __result) {
        if (!Split.Active) return true;
        __instance.isActive = !LongEventState.EventWithoutStandardWindowRunning && MapGenerator.mapBeingGenerated == null;
        __result = null;
        return false;
    }
}

/// Behind a map in space the planet is drawn, by all cameras that aren't the game's own for maps. The players' are for maps too.
[HarmonyPatch(typeof(WorldRenderFeature), nameof(WorldRenderFeature.CollectCameras))]
internal static class Draw_Planet {
    private static void Postfix(WorldRenderFeature __instance) => __instance.cameras.RemoveAll(c => Split.Players.Exists(p => p.Camera == c));
}

/// These belong to the whole screen, and would be made anew for every player's size.
[HarmonyPatch(typeof(SubcameraDriver), nameof(SubcameraDriver.UpdatePositions))]
internal static class Draw_Subcameras {
    private static bool Prefix() => Split.Cur == null || Split.Cur.Index == 0;
}

// -------------------------------------------------------------------- interface

[HarmonyPatch(typeof(ImGuiGuiBackend))]
internal static class Gui_Region {
    [HarmonyPrefix, HarmonyPatch(nameof(ImGuiGuiBackend.SetMatrix))]
    private static void Matrix(ref Matrix4x4 matrix) { matrix.m03 += Split.Origin.x; matrix.m13 += Split.Origin.y; }

    [HarmonyPostfix, HarmonyPatch(nameof(ImGuiGuiBackend.GuiToScreenPoint))]
    private static void ToScreen(ref Vector2 __result) => __result -= Split.Origin;

    [HarmonyPrefix, HarmonyPatch(nameof(ImGuiGuiBackend.ScreenToGuiPoint))]
    private static void ToGui(ref Vector2 screenPoint) => screenPoint += Split.Origin;

    /// What mods draw with GL is in pixels of the screen, past the matrix.
    [HarmonyPrefix, HarmonyPatch(nameof(ImGuiGuiBackend.DrawPrimitives))]
    private static void Direct(ReadOnlySpan<UnityStubs.Gui.GuiVertex> vertices, bool screenSpace) {
        if (!screenSpace || Split.Origin == Vector2.zero || UnityEngine.RenderTexture.active != null) return;
        foreach (ref readonly var v in vertices) System.Runtime.CompilerServices.Unsafe.AsRef(in v).position += Split.Origin; // GL's own list, emptied right after
    }
}

/// See Split.Fit.
[HarmonyPatch(typeof(Prefs), nameof(Prefs.UIScale), MethodType.Getter)]
internal static class Gui_Scale {
    private static void Postfix(ref float __result) { if (Split.Cur != null) __result *= Split.Cur.Scale; }
}

/// Tabs are objects of their definitions, so there is only one of each.
[HarmonyPatch(typeof(MainButtonDef), nameof(MainButtonDef.TabWindow), MethodType.Getter)]
internal static class Gui_Tabs {
    private static bool Prefix(MainButtonDef __instance, ref MainTabWindow __result) {
        if (Split.Cur is not { Index: > 0 } p || __instance.tabWindowClass == null) return true;
        if (!p.Tabs.TryGetValue(__instance, out __result) || __result.GetType() != __instance.tabWindowClass) { // some mods put another window in its place while the game runs
            __result = (MainTabWindow) Activator.CreateInstance(__instance.tabWindowClass);
            __result.def = __instance;
            p.Tabs[__instance] = __result;
        }
        return false;
    }
}

/// On another map the game closes the tabs and throws them away. For another player than the first that must be their own: throwing
/// away player 1's, which stay open on player 1's screen, left those impossible to close, with every try only making a sound.
[HarmonyPatch(typeof(MainButtonDef), nameof(MainButtonDef.Notify_SwitchedMap))]
internal static class Gui_TabsOnMap {
    private static bool Prefix(MainButtonDef __instance) {
        if (Split.Cur is not { Index: > 0 } p) return true;
        if (p.Tabs.Remove(__instance, out var w)) Find.WindowStack.TryRemove(w);
        return false;
    }
}

/// The picture of a landing or a start is everybody's, so it must not hang on the camera of the one who said yes.
[HarmonyPatch]
internal static class Frame_Gravship {
    private static IEnumerable<System.Reflection.MethodBase> TargetMethods() => new[] {
        AccessTools.Method(typeof(GravshipLandingMarker), nameof(GravshipLandingMarker.BeginLanding)), AccessTools.Method(typeof(WorldComponent_GravshipController), nameof(WorldComponent_GravshipController.InitiateTakeoff)) };
    private static void Prefix(out Split.Scope __state) => __state = Split.Enter(null);
    private static void Finalizer(Split.Scope __state) => __state.Dispose();
}

/// Every player has a row of colonists of their own, the game tells only one of them about changes.
[HarmonyPatch(typeof(ColonistBar), nameof(ColonistBar.MarkColonistsDirty))]
internal static class Gui_ColonistBar {
    private static void Postfix() { foreach (var p in Split.Players) if (p.Ui?.mapUI?.colonistBar is { } bar) bar.entriesDirty = true; }
}

[HarmonyPatch(typeof(Game), nameof(Game.DeinitAndRemoveMap))]
internal static class Frame_MapRemoved { private static void Postfix() => Split.MapRemoved(); }

/// One player's dialog pauses the game for everybody.
[HarmonyPatch(typeof(WindowStack), nameof(WindowStack.WindowsForcePause), MethodType.Getter)]
internal static class Gui_ForcePause {
    private static void Postfix(ref bool __result) {
        if (__result || !Split.Active) return;
        foreach (var p in Split.Players)
            foreach (var w in p.Ui.windows.windows) if (w.forcePause) { __result = true; return; }
    }
}

/// While something from the architect's menu is being placed with a controller, the menu would only cover the map. It comes back with B or Y.
[HarmonyPatch(typeof(MainTabWindow_Architect), nameof(MainTabWindow_Architect.ExtraOnGUI))]
internal static class Gui_ArchitectAway {
    private static bool Prefix(MainTabWindow_Architect __instance) {
        bool away = Split.Active && Split.Cur is { Pad: not null } p && p != Whole.P && Find.DesignatorManager.SelectedDesignator != null;
        // Off the screen rather than not drawn, so that it doesn't catch the cursor either.
        if (away) { __instance.windowRect.y = UI.screenHeight + 60; return false; }
        if (__instance.windowRect.y >= UI.screenHeight) __instance.SetInitialSizeAndPosition();
        return true;
    }
}

/// A thing is installed or moved to one place. The game takes the old plan away when the tool is picked, which isn't enough when two players
/// have it in hand for the same thing: the last one to place it decides.
[HarmonyPatch(typeof(Designator_Install), nameof(Designator_Install.DesignateSingleCell))]
internal static class Tool_InstallOnce {
    private static void Prefix(Designator_Install __instance) { if (Split.Active && __instance.MiniToInstallOrBuildingToReinstall is { } thing) InstallBlueprintUtility.CancelBlueprintsFor(thing); }
}
