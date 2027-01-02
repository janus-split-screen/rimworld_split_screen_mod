using System;
using System.Collections.Generic;
using Brutal.ImGuiApi;
using RimWorldWaylith.Imgui;
using RimWorldWaylith.Rendering;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityStubs.Gui;
using UnityStubs.Internal;
using Verse;
using Waylith.UnityCompat;

namespace SplitScreen;

/// Runs the game's interface for one player: the events of their devices, then layout and drawing, in their part of the screen.
/// Takes the place of the engine's ImguiDispatch. Patching that one doesn't work reliably, because the engine's own small
/// methods have already been compiled into their callers when mods load.
public sealed class PlayerGui {
    private static readonly List<char> typed = new();
    private static bool hooked;
    private readonly Player player;
    private readonly Event ev = new();
    private readonly Dictionary<object, int> idSlots = new();
    private Vector2 lastPos, delta;
    private readonly float[] clickTime = new float[7];
    private readonly Vector2[] clickPos = new Vector2[7];
    private readonly int[] clicks = new int[7];
    /// Keys a controller presses for its player, given to the interface as key events once.
    public readonly Queue<(KeyCode key, char c)> Keys = new();

    public PlayerGui(Player p) => player = p;

    private static ImGuiGuiBackend B => (ImGuiGuiBackend) GuiBackend.Current;

    public void Input(ImGuiHost host) {
        var ptr = player.Pointer;
        using (host.Activate()) {
            B.BeginInputPhase();
            try {
                var mods = Mods();
                delta = ptr.Pos - lastPos;
                lastPos = ptr.Pos;
                for (int i = 0; i < 7; i++) if (ptr.Down[i]) { CountClick(i); Pass(EventType.MouseDown, mods, i); }
                if (ptr.Drag && ptr.Down[0]) Pass(EventType.MouseDrag, mods, 0);
                ptr.Drag = false; // not for a later press, if this one was lost in a button that was held
                if (delta != Vector2.zero) for (int i = 0; i < 7; i++) if (ptr.Held[i] && !ptr.Down[i]) Pass(EventType.MouseDrag, mods, i);
                for (int i = 0; i < 7; i++) if (ptr.Up[i]) { Pass(EventType.MouseUp, mods, i); if (i == 0) GUIUtility.hotControl = 0; }
                while (Keys.Count > 0) { var (k, c) = Keys.Dequeue(); Key(k, c, mods, EventType.KeyDown); if (k != KeyCode.None) Key(k, '\0', mods, EventType.KeyUp); }
                if (player.Pad == null) Keyboard(mods);
                if (ptr.Scroll != Vector2.zero) {
                    Vector2 s = ptr.Scroll;
                    if ((mods & EventModifiers.Shift) != 0 && s.x == 0) s = new(s.y, 0);
                    Pass(EventType.ScrollWheel, mods, 0, scroll: new Vector2(-s.x, -s.y) * 3f);
                }
            } finally { B.EndInputPhase(); }
        }
    }

    public void Draw() {
        UnityBuiltinGlobals.PublishScreen();
        var mods = Mods();
        Run(EventType.Layout, mods, false);
        player.Nav.BeginPass(); player.CommandsBuilding.Clear();
        Run(EventType.Repaint, mods, true);
        player.Nav.EndPass(); (player.Commands, player.CommandsBuilding) = (player.CommandsBuilding, player.Commands);
    }

    private void CountClick(int b) {
        bool again = Time.unscaledTime - clickTime[b] < 0.4f && (clickPos[b] - player.Pointer.Pos).sqrMagnitude < 100f;
        clicks[b] = again ? clicks[b] + 1 : 1;
        clickTime[b] = Time.unscaledTime; clickPos[b] = player.Pointer.Pos;
    }

    private void Keyboard(EventModifiers mods) {
        foreach (char c in typed.ToArray()) Key(KeyCode.None, c, mods, EventType.KeyDown);
        typed.Clear();
        Inputs.Real = true; // asks the real keyboard
        var down = new List<KeyCode>(); var up = new List<KeyCode>();
        try {
            foreach (var k in ImguiDispatch.ControlKeys) if (RawKeys.GetKeyDownOrRepeat(k)) down.Add(k);
            foreach (var k in ImguiDispatch.ModifierKeys) if (RawKeys.GetKeyDown(k)) down.Add(k);
            if ((mods & EventModifiers.Control) != 0)
                foreach (var k in ImguiDispatch.EditShortcutKeys) if (RawKeys.GetKeyDownOrRepeat(k) && TextFocus.Consumes(k)) down.Add(k);
            if (!TextFocus.CapturesText)
                foreach (var k in ImguiDispatch.GameKeys) if (RawKeys.GetKeyDownOrRepeat(k) && !TextFocus.Consumes(k)) down.Add(k);
            foreach (var set in new[] { ImguiDispatch.ControlKeys, ImguiDispatch.GameKeys, ImguiDispatch.ModifierKeys })
                foreach (var k in set) if (RawKeys.GetKeyUp(k)) up.Add(k);
        } finally { Inputs.Real = false; }
        foreach (var k in down) Key(k, '\0', mods, EventType.KeyDown);
        foreach (var k in up) Key(k, '\0', mods, EventType.KeyUp);
    }

    private void Key(KeyCode k, char c, EventModifiers mods, EventType type) => Pass(type, mods, 0, k, c);

    private void Pass(EventType type, EventModifiers mods, int button, KeyCode key = KeyCode.None, char c = '\0', Vector2? scroll = null) {
        Run(EventType.Layout, mods, false);
        Run(type, mods, false, button, key, c, scroll);
    }

    private void Run(EventType type, EventModifiers mods, bool drawing, int button = 0, KeyCode key = KeyCode.None, char c = '\0', Vector2? scroll = null) {
        ev.type = type; ev.rawType = type;
        ev.button = button; ev.keyCode = key; ev.character = c; ev.modifiers = mods;
        ev.clickCount = type == EventType.MouseDown ? clicks[button] : 0;
        ev.delta = scroll ?? delta;
        ev.mousePosition = default;
        ev.shift = (mods & EventModifiers.Shift) != 0; ev.alt = (mods & EventModifiers.Alt) != 0;
        Event.current = ev;

        var b = B;
        GUI.matrix = Matrix4x4.identity;
        GUI.tooltip = "";
        GUIUtility.ResetControlIds();
        GUIUtility.ResetGlobalState();
        var r = player.Region;
        b.BeginPass(drawing, r.position + player.Pointer.Pos);
        b.translate = new(r.x, r.y);
        b.UpdateEventMouse();
        if (drawing) b.drawList.PushClipRect(Merge.Whole ? default : new Brutal.Numerics.float2(r.x, r.y), Merge.Whole ? new Brutal.Numerics.float2(Split.FullW, Split.FullH) : new Brutal.Numerics.float2(r.xMax, r.yMax), true);
        bool hidden = false;
        try {
            GUI.DispatchInputToWindows();
            if ((b.InlineControlsObscured || type == EventType.MouseDown && Merge.OverOthersWindow(player)) && type is EventType.MouseDown or EventType.MouseUp or EventType.MouseDrag or EventType.ScrollWheel) {
                hidden = true;
                ev.type = EventType.Used;
            }
            UnityRuntime.Current.World.DispatchOnGUI(type == EventType.Repaint, BeginBehaviour, _ => GUILayoutUtility.EndBehaviourGUI());
            GUI.ProcessPendingWindows();
            if (drawing) Overlay.Draw(player);
        } catch (Exception e) {
            GUI.ClearPendingWindows();
            Log.ErrorOnce("[SplitScreen] interface of player " + (player.Index + 1) + ": " + e, 7431000 + player.Index);
        } finally {
            if (hidden && ev.rawType != EventType.Used) ev.type = ev.rawType;
            b.EndPass();
            if (drawing) b.drawList.PopClipRect();
        }
    }

    private void BeginBehaviour(object behaviour) {
        GUI.matrix = Matrix4x4.identity;
        B.BalanceGroups();
        if (!idSlots.TryGetValue(behaviour, out int slot)) idSlots.Add(behaviour, slot = idSlots.Count + 1);
        GUIUtility.ResetControlIds(1000 + slot % 20000 * 100000);
        GUILayoutUtility.BeginBehaviourGUI(((UnityEngine.Object) behaviour).GetInstanceID());
    }

    private EventModifiers Mods() {
        if (player.Pad != null) return player.Pointer.Mods;
        Inputs.Real = true;
        try { return ImguiDispatch.ReadModifiers(); } finally { Inputs.Real = false; }
    }

    /// The engine's own dispatcher would get the typed characters otherwise.
    public static void HookText() {
        if (hooked || UnityEngine.InputSystem.Keyboard.current is not { } k) return;
        k.onTextInput += c => { if (Split.Active) typed.Add(c); };
        hooked = true;
    }
}
