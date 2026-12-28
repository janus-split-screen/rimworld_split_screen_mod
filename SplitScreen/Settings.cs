using UnityEngine;
using Verse;

namespace SplitScreen;

public class Settings : ModSettings {
    public static Settings Cur = new();

    public CameraMode cameras = CameraMode.Split;
    public string seats = "";        // who sits where: what they play with, in the order of the places
    public float cursorSpeed = 1f, panSpeed = 1.3f, zoomSpeed = 1.6f;
    public bool mouseWithFirst = true; // the first controller to join is player 1, who also has the mouse and keyboard
    public bool hints = true;        // which buttons do what, at the bottom, instead of the tabs for the mouse
    public bool settle = true;       // the cursor settles on people and animals
    public bool thisMapOnly = false; // LB and RB pass over the colonists on other maps
    public bool background = false;  // controllers also work while another window has the focus

    public bool warnSteamInput = true; // say so when Steam Input leaves no controller to read

    public string wheelOrder = "", wheelHidden = ""; // the menu wheel, as its player has arranged it

    public override void ExposeData() {
        Scribe_Values.Look(ref cameras, "cameras", CameraMode.Split);
        Scribe_Values.Look(ref seats, "seats", "");
        Scribe_Values.Look(ref cursorSpeed, "cursorSpeed", 1f);
        Scribe_Values.Look(ref panSpeed, "panSpeed", 1.3f);
        Scribe_Values.Look(ref zoomSpeed, "zoomSpeed", 1.6f);
        Scribe_Values.Look(ref mouseWithFirst, "mouseWithFirst", true);
        Scribe_Values.Look(ref hints, "hints", true);
        Scribe_Values.Look(ref settle, "settle", true);
        Scribe_Values.Look(ref thisMapOnly, "thisMapOnly");
        Scribe_Values.Look(ref background, "background");
        Scribe_Values.Look(ref warnSteamInput, "warnSteamInput", true);
        Scribe_Values.Look(ref wheelOrder, "wheelOrder", "");
        Scribe_Values.Look(ref wheelHidden, "wheelHidden", "");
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

    public override string SettingsCategory() => "Controllers / Split Screen";

    public override void DoSettingsWindowContents(Rect r) {
        var s = Settings.Cur; var l = new Listing_Standard();
        l.ColumnWidth = (r.width - Listing.ColumnSpacing) / 2f;
        l.Begin(r);
        l.Label("Press Start on a controller during a game to play with it. Every further controller is another player. To stop, open the menu wheel with Start.");
        l.Gap();
        l.Label("With several players, cameras of those who look at the same place:");
        if (l.RadioButton("Join when close, part when apart", s.cameras == CameraMode.Auto)) s.cameras = CameraMode.Auto;
        if (l.RadioButton("Always split", s.cameras == CameraMode.Split)) s.cameras = CameraMode.Split;
        if (l.RadioButton("Always together", s.cameras == CameraMode.Together)) s.cameras = CameraMode.Together;
        l.Gap();
        l.Label("The first controller that joins:");
        if (l.RadioButton("is player 1, who can also use the mouse and keyboard", s.mouseWithFirst) && !s.mouseWithFirst) { s.mouseWithFirst = true; Session.ApplyMouse(); }
        if (l.RadioButton("is player 2, player 1 has the mouse and keyboard", !s.mouseWithFirst) && s.mouseWithFirst) { s.mouseWithFirst = false; Session.ApplyMouse(); }
        l.Gap();
        l.Label("Cursor speed: " + s.cursorSpeed.ToString("0.0")); s.cursorSpeed = l.Slider(s.cursorSpeed, 0.4f, 2.5f);
        l.Label("View speed: " + s.panSpeed.ToString("0.0")); s.panSpeed = l.Slider(s.panSpeed, 0.4f, 3f);
        l.Label("Zoom speed: " + s.zoomSpeed.ToString("0.0")); s.zoomSpeed = l.Slider(s.zoomSpeed, 0.5f, 4f);
        l.CheckboxLabeled("Show what the controller buttons do, instead of the tabs at the bottom", ref s.hints);
        l.CheckboxLabeled("The cursor settles on people and animals", ref s.settle);
        l.CheckboxLabeled("LB and RB only go through the colonists on the map you are looking at", ref s.thisMapOnly);
        l.CheckboxLabeled("Controllers also work while another window has the focus", ref s.background);
        l.NewColumn();
        DoPlayers(l);
        if (l.ButtonText("Controller buttons...")) Find.WindowStack.Add(new Buttons.Window());
        if (Verse.Current.ProgramState == ProgramState.Playing && l.ButtonText("Arrange the menu wheel...")) Find.WindowStack.Add(new WheelWindow());
        l.End();
    }

    /// Anybody can be taken out here, also somebody whose controller is gone and who can't do it themselves.
    private static void DoPlayers(Listing_Standard l) {
        if (Split.Players.Count == 0) return;
        l.Label("Players:");
        foreach (var p in Split.Players) {
            var row = l.GetRect(30f);
            string with = p.Own == null ? "mouse and keyboard" : p.Lost ? "controller is gone" : "controller";
            Widgets.Label(new Rect(row.x, row.y + 4f, row.width - 110f, row.height), p.Name.Colorize(p.Color) + ": " + with);
            if (Widgets.ButtonText(new Rect(row.xMax - 100f, row.y, 100f, row.height), "Remove")) Session.Leave(p);
            l.Gap(l.verticalSpacing);
        }
        l.Gap();
    }
}
