using UnityEngine;
using Verse;

using static SplitScreen.Lang;

namespace SplitScreen;

/// Where the button hints go: each player's under their own half, or across the whole screen.
public enum HintLayout { PerPlayer, Shared, Rows }

public class Settings : ModSettings {
    public static Settings Cur = new();

    public CameraMode cameras = CameraMode.Split;
    public string seats = "";        // who sits where: what they play with, in the order of the places
    public float cursorSpeed = 1f, panSpeed = 1.3f, zoomSpeed = 1.6f;
    public bool mouseWithFirst = true; // the first controller to join is player 1, who also has the mouse and keyboard
    public bool hints = true;        // which buttons do what, at the bottom, instead of the tabs for the mouse
    public HintLayout hintLayout = HintLayout.PerPlayer;
    public bool english = false;      // the mod's own text in English, whatever the game's language
    public bool scrollBuild = true;  // the architect's menu stops halfway up the screen and scrolls
    public float buildHeight = 0.5f; // how much of the screen's height that is
    public PauseMode pause = PauseMode.Once;
    public bool hideUnfound = true;  // a search in the architect's menu hides the rest instead of greying it out
    public bool settle = true;       // the cursor settles on people and animals
    public bool thisMapOnly = false; // LB and RB pass over the colonists on other maps
    public bool background = false;  // controllers also work while another window has the focus

    public bool warnSteamInput = true; // say so when Steam Input leaves no controller to read

    public string wheelOrder = "", wheelHidden = ""; // the menu wheel, as its player has arranged it
    public string tabsSkipped = "";                  // main tabs that LB and RB pass by, see TabsWindow

    public override void ExposeData() {
        Scribe_Values.Look(ref cameras, "cameras", CameraMode.Split);
        Scribe_Values.Look(ref seats, "seats", "");
        Scribe_Values.Look(ref cursorSpeed, "cursorSpeed", 1f);
        Scribe_Values.Look(ref panSpeed, "panSpeed", 1.3f);
        Scribe_Values.Look(ref zoomSpeed, "zoomSpeed", 1.6f);
        Scribe_Values.Look(ref mouseWithFirst, "mouseWithFirst", true);
        Scribe_Values.Look(ref hints, "hints", true);
        Scribe_Values.Look(ref hintLayout, "hintLayout", HintLayout.PerPlayer);
        Scribe_Values.Look(ref english, "english");
        Scribe_Values.Look(ref scrollBuild, "scrollBuild", true);
        Scribe_Values.Look(ref hideUnfound, "hideUnfound", true);
        Scribe_Values.Look(ref buildHeight, "buildHeight", 0.5f);
        Scribe_Values.Look(ref pause, "pause", PauseMode.Once);
        Scribe_Values.Look(ref settle, "settle", true);
        Scribe_Values.Look(ref thisMapOnly, "thisMapOnly");
        Scribe_Values.Look(ref background, "background");
        Scribe_Values.Look(ref warnSteamInput, "warnSteamInput", true);
        Scribe_Values.Look(ref wheelOrder, "wheelOrder", "");
        Scribe_Values.Look(ref wheelHidden, "wheelHidden", "");
        Scribe_Values.Look(ref tabsSkipped, "tabsSkipped", "");
        string buttons = Buttons.Text;
        Scribe_Values.Look(ref buttons, "buttons", "");
        if (Scribe.mode == LoadSaveMode.LoadingVars) Buttons.Text = buttons;
    }
}

public class SplitScreenMod : Mod {
    public static SplitScreenMod Instance;

    public SplitScreenMod(ModContentPack content) : base(content) { Instance = this; Settings.Cur = GetSettings<Settings>(); Launch.Read(); }

    /// What the launcher set is for this session only.
    public static void Save() { if (!Launch.SetOptions) Instance.WriteSettings(); }
    public override void WriteSettings() { if (!Launch.SetOptions) base.WriteSettings(); }

    public override string SettingsCategory() => T("ModName");

    public override void DoSettingsWindowContents(Rect r) {
        var s = Settings.Cur; var l = new Listing_Standard();
        l.ColumnWidth = (r.width - Listing.ColumnSpacing) / 2f;
        l.Begin(r);
        l.Label(T("Intro"));
        l.Gap();
        l.Label(T("CamerasIntro"));
        if (l.RadioButton(T("CamAuto"), s.cameras == CameraMode.Auto)) s.cameras = CameraMode.Auto;
        if (l.RadioButton(T("CamSplit"), s.cameras == CameraMode.Split)) s.cameras = CameraMode.Split;
        if (l.RadioButton(T("CamTogether"), s.cameras == CameraMode.Together)) s.cameras = CameraMode.Together;
        l.Gap();
        l.Label(T("FirstPad"));
        if (l.RadioButton(T("IsPlayer1"), s.mouseWithFirst) && !s.mouseWithFirst) { s.mouseWithFirst = true; Session.ApplyMouse(); }
        if (l.RadioButton(T("IsPlayer2"), !s.mouseWithFirst) && s.mouseWithFirst) { s.mouseWithFirst = false; Session.ApplyMouse(); }
        l.Gap();
        l.Label(T("CursorSpeed", s.cursorSpeed.ToString("0.0"))); s.cursorSpeed = l.Slider(s.cursorSpeed, 0.4f, 2.5f);
        l.Label(T("ViewSpeed", s.panSpeed.ToString("0.0"))); s.panSpeed = l.Slider(s.panSpeed, 0.4f, 3f);
        l.Label(T("ZoomSpeed", s.zoomSpeed.ToString("0.0"))); s.zoomSpeed = l.Slider(s.zoomSpeed, 0.5f, 4f);
        l.NewColumn();
        DoPlayers(l);
        l.CheckboxLabeled(T("Settle"), ref s.settle);
        l.CheckboxLabeled(T("ThisMap"), ref s.thisMapOnly);
        l.CheckboxLabeled(T("Background"), ref s.background);
        l.Gap();
        if (l.ButtonText(T("BuildMore"))) Find.WindowStack.Add(new BuildWindow());
        if (l.ButtonText(T("PauseMore"))) Find.WindowStack.Add(new PauseWindow());
        if (l.ButtonText(T("HintsMore"))) Find.WindowStack.Add(new HintsWindow());
        if (l.ButtonText(T("ControllerButtonsMore"))) Find.WindowStack.Add(new Buttons.Window());
        if (Verse.Current.ProgramState == ProgramState.Playing && l.ButtonText(T("ArrangeWheel"))) Find.WindowStack.Add(new WheelWindow());
        if (Verse.Current.ProgramState == ProgramState.Playing && l.ButtonText(T("TabsButton", Hints.Name(Split.Cur ?? Whole.P, Btn.LB), Hints.Name(Split.Cur ?? Whole.P, Btn.RB)))) Find.WindowStack.Add(new TabsWindow());
        l.Gap();
        bool was = s.english;
        l.CheckboxLabeled(T("EnglishText"), ref s.english);
        if (was != s.english) ApplyKeyNames();
        l.End();
    }

    private static string translatedKeyName;

    /// The one text of the mod's that the game shows by itself, in its list of keys. It comes from Defs/, not from Lang.
    public static void ApplyKeyNames() {
        if (DefDatabase<KeyBindingDef>.GetNamedSilentFail("SplitScreen_Cameras") is not { } key) return;
        translatedKeyName ??= key.label;
        key.label = Settings.Cur.english ? "split screen: cameras" : translatedKeyName; key.ClearCachedData();
    }

    /// Anybody can be taken out here, also somebody whose controller is gone and who can't do it themselves.
    private static void DoPlayers(Listing_Standard l) {
        if (Split.Players.Count == 0) return;
        l.Label(T("Players"));
        foreach (var p in Split.Players) {
            var row = l.GetRect(30f);
            string with = T(p.Own == null ? "WithMouse" : p.Lost ? "PadGone" : "WithPad");
            Widgets.Label(new Rect(row.x, row.y + 4f, row.width - 110f, row.height), p.Name.Colorize(p.Color) + ": " + with);
            if (Widgets.ButtonText(new Rect(row.xMax - 100f, row.y, 100f, row.height), T("Remove"))) Session.Leave(p);
            l.Gap(l.verticalSpacing);
        }
        l.Gap();
    }
}

/// Which main tabs LB and RB go through.
public sealed class TabsWindow : Window {
    private readonly Player player = Split.Cur ?? (Split.Players.Count > 0 ? Split.Players[0] : Whole.P);
    private Vector2 scroll;

    public TabsWindow() { doCloseX = true; doCloseButton = true; absorbInputAroundWindow = true; forcePause = true; }
    public override Vector2 InitialSize => new(480, 600);

    public override void DoWindowContents(Rect r) {
        Text.Font = GameFont.Small;
        string intro = T("TabsIntro", Hints.Name(player, Btn.LB), Hints.Name(player, Btn.RB)); float top = Text.CalcHeight(intro, r.width - 30) + 6;
        Widgets.Label(new Rect(r.x, r.y, r.width - 30, top), intro);
        var tabs = Nav.MainTabs();
        var list = new Rect(r.x, r.y + top, r.width, r.height - top - CloseButSize.y - 10);
        var inner = new Rect(0, 0, list.width - 18, tabs.Count * 32);
        Widgets.BeginScrollView(list, ref scroll, inner);
        for (int i = 0; i < tabs.Count; i++) {
            bool was = !Nav.Skipped(tabs[i]), on = was;
            Widgets.CheckboxLabeled(new Rect(4, i * 32 + 4, inner.width - 8, 24), tabs[i].LabelCap, ref on);
            if (on != was) Nav.Skip(tabs[i], !on);
        }
        Widgets.EndScrollView();
    }

    public override void PreClose() { base.PreClose(); SplitScreenMod.Save(); }
}

/// Everything about the architect's menu.
public sealed class BuildWindow : Window {
    public BuildWindow() { doCloseX = true; doCloseButton = true; absorbInputAroundWindow = true; closeOnClickedOutside = true; forcePause = true; }
    public override Vector2 InitialSize => new(560, 300);

    public override void DoWindowContents(Rect r) {
        var s = Settings.Cur; var l = new Listing_Standard();
        l.Begin(new Rect(r.x, r.y, r.width, r.height - CloseButSize.y - 10));
        l.CheckboxLabeled(T("ScrollBuild"), ref s.scrollBuild);
        if (s.scrollBuild) {
            l.Label(T("BuildHeight", Mathf.RoundToInt(s.buildHeight * 100)));
            s.buildHeight = Mathf.Round(l.Slider(s.buildHeight, 0.25f, 0.8f) * 20) / 20; // in fives
        }
        l.Gap();
        l.CheckboxLabeled(T("HideUnfound"), ref s.hideUnfound);
        l.End();
    }

    public override void PreClose() { base.PreClose(); SplitScreenMod.Save(); }
}

/// What the pause button does.
public sealed class PauseWindow : Window {
    public PauseWindow() { doCloseX = true; doCloseButton = true; absorbInputAroundWindow = true; closeOnClickedOutside = true; forcePause = true; }
    public override Vector2 InitialSize => new(560, 420);

    public override void DoWindowContents(Rect r) {
        var s = Settings.Cur; var l = new Listing_Standard();
        string down = Hints.Name(Split.Cur ?? Whole.P, Btn.Down);
        l.Begin(new Rect(r.x, r.y, r.width, r.height - CloseButSize.y - 10));
        l.Label(T("PauseIntro"));
        if (l.RadioButton(T("PauseEvery"), s.pause == PauseMode.Every)) s.pause = PauseMode.Every;
        if (l.RadioButton(T("PauseOnce"), s.pause == PauseMode.Once)) s.pause = PauseMode.Once;
        if (l.RadioButton(T("PauseHold", down), s.pause == PauseMode.Hold)) s.pause = PauseMode.Hold;
        l.Gap(); GUI.color = Color.gray; l.Label(T("PauseHoldNote", down)); GUI.color = Color.white;
        l.End();
    }

    public override void PreClose() { base.PreClose(); SplitScreenMod.Save(); }
}

/// Everything about the button hints.
public sealed class HintsWindow : Window {
    public HintsWindow() { doCloseX = true; doCloseButton = true; absorbInputAroundWindow = true; closeOnClickedOutside = true; forcePause = true; }
    public override Vector2 InitialSize => new(560, 330);

    public override void DoWindowContents(Rect r) {
        var s = Settings.Cur; var l = new Listing_Standard();
        l.Begin(new Rect(r.x, r.y, r.width, r.height - CloseButSize.y - 10));
        l.CheckboxLabeled(T("ShowHints"), ref s.hints);
        if (s.hints) {
            l.Gap();
            l.Label(T("HintsLayout"));
            if (l.RadioButton(T("HintsPerPlayer"), s.hintLayout == HintLayout.PerPlayer)) s.hintLayout = HintLayout.PerPlayer;
            if (l.RadioButton(T("HintsShared"), s.hintLayout == HintLayout.Shared)) s.hintLayout = HintLayout.Shared;
            if (l.RadioButton(T("HintsRows"), s.hintLayout == HintLayout.Rows)) s.hintLayout = HintLayout.Rows;
            if (s.hintLayout != HintLayout.PerPlayer) { l.Gap(4); GUI.color = Color.gray; l.Label(T("HintsSharedNote")); GUI.color = Color.white; }
        }
        l.End();
    }
}
