using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

using static SplitScreen.Lang;

namespace SplitScreen;

/// One person at the screen, with everything the game normally has exactly one of.
public class Player {
    public int Index;
    public Color Color;
    public IPad Own;                 // their controller, null: only mouse and keyboard
    public bool OnMouse;             // has a controller, but last used the mouse or keyboard
    /// What they play with right now. null: mouse and keyboard
    public IPad Pad { get => OnMouse ? null : Own; set { Own = value; OnMouse = false; } }
    public Rect Region;              // part of the screen in pixels, y down
    public UIRoot_Play Ui;           // windows, selection, designators, targeter, tabs
    public Camera Camera;
    public CameraDriver Driver;
    private Map map;                 // the map itself: its number changes when others go, and a launched gravship takes its map away
    public PlayerGui Gui;
    public readonly Pointer Pointer = new();
    public readonly Dictionary<MainButtonDef, MainTabWindow> Tabs = new();
    public object[] Statics;         // see StaticSwap
    public List<Brutal.Numerics.float4> WindowRects = new(), ObscuringRects = new();
    public ViewFeature View;
    public float Scale = 1;          // of the interface, less than 1 while a window wouldn't fit

    // Camera, see Merge
    public bool HasPlace;
    public Vector3 Place, PlaceBefore, Shown, From;
    public float SizeBefore, FromSize;

    // Controller players
    public readonly Nav Nav;
    public Wheel Wheel;
    public PadMode Mode;
    public Vector2? OnMap;           // where the cursor was before a window took the highlight
    public Btn Before;
    public bool HoldA, HoldX;        // the button is still down from something else, and does nothing until let go
    public Window LastTarget;
    public Window QueueMenu; public float QueuedAt = -9; // for orders after the present one, see Pads
    public Vector2 LastDir; public float RepeatAt;
    internal bool Repeating;          // the direction that acts now has been held since before
    public List<(Command cmd, string label)> Commands = new(), CommandsBuilding = new();
    public int CommandsFrame;
    public string Activate;          // the command that the wheel chose, see Wheel_Commands

    public Pawn Steered;             // the colonist that the sticks move, see Steer
    internal bool SteerDrafted, SteerWalks; internal float SteerNext; internal Vector3 SteerAhead;
    internal float PauseSince; internal int PauseFrame; internal bool PauseOnRelease; // the pause button, see Pause
    internal float UpSince = float.MaxValue; internal bool UpDrafted; // when the d-pad was pushed up, and whether the selected colonist was drafted before that

    public float ActedAt;            // when they last pressed something
    internal (ConceptDef chosen, ConceptDef under, bool all, Vector2 scroll) Lessons; // what they look at in the learning helper
    internal Letter LetterUnder;     // the letter that they point at
    public bool Lost;                // the controller is gone
    public bool Free;                // on a shared screen: the stick moves the cursor, not the highlight
    public Window FreeIn;            // the window in which the stick moves a cursor instead of the highlight, see Pads.Free
    internal bool FreeByItself; internal int EmptyFrames;
    public Typing Typing;
    internal string name;
    public string Name { get => name ?? T("Player", Index + 1); set => name = value; }

    public Player() => Nav = new Nav(this);

    /// What they play with, to find their place on the screen again next time.
    public string SeatKey => Own switch { null => "mouse", EvdevPad e => e.Key, XInputPad x => "xinput" + x.Slot, _ => Own.Name };
    internal Vector2 FitFor;         // the size that their windows were placed for

    public void DropView() { View?.Remove(); View = null; }

    /// Frees what was made for this player.
    public void Unbind() {
        DropView();
        if (Index > 0 && Camera != null) UnityEngine.Object.Destroy(Camera.gameObject);
        Ui = null; Camera = null; Driver = null; Tabs.Clear();
    }

    /// What they look at, null: their map is gone.
    public Map Map {
        get => this == Whole.P || Split.Holds(this) ? Find.CurrentMap : map != null && Verse.Current.Game is { } g && g.maps.Contains(map) ? map : null;
        set => map = value;
    }
}

/// What a player's mouse is doing: the real one, or the one a controller stands in for.
public class Pointer {
    public Vector2 Pos;              // in the player's region, pixels, y down
    public Vector2 Scroll;
    public bool Away;                // the mouse is outside this player's part, so it points at nothing
    public EventModifiers Mods;
    public readonly bool[] Held = new bool[7], Down = new bool[7], Up = new bool[7];

    private readonly bool[] tap = new bool[7];

    /// A short click, if the button isn't held anyway.
    public void Tap(int button) => tap[button] = true;

    /// A click that moves a slider. Linux builds of the game move one while the button is held, Windows builds only when the
    /// mouse is dragged, so this one is both.
    public void TapSlider() { Tap(0); Drag = true; }
    internal bool Drag;

    public void Set(int button, bool held) {
        if (tap[button]) { held = !Held[button]; tap[button] = false; }
        Down[button] = held && !Held[button];
        Up[button] = !held && Held[button];
        Held[button] = held;
    }
}

public interface IPad {
    string Name { get; }
    bool Connected { get; }
    PadState Read();
}

[Flags]
public enum Btn { A = 1, B = 2, X = 4, Y = 8, LB = 16, RB = 32, Select = 64, Start = 128, LS = 256, RS = 512, Up = 1024, Down = 2048, Left = 4096, Right = 8192, LT = 16384, RT = 32768 }

public struct PadState {
    public Vector2 Left, Right;      // y up
    public float LT, RT;
    public Btn Buttons;
}
