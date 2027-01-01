using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using RimWorld;
using Verse;

namespace SplitScreen;

/// Settings from outside, for launchers: --ss-players, --ss-pads, --ss-load, --ss-names, --ss-places, --ss-option. Also taken from environment
/// variables (SS_PLAYERS, ...) and from splitscreen-launch.txt in the save data folder (lines such as "players=2").
public static class Launch {
    private static readonly Dictionary<string, string> given = new(StringComparer.OrdinalIgnoreCase);
    private static readonly string[] known = { "players", "pads", "load", "names", "places", "option" };
    public static bool SetOptions { get; private set; }
    public static bool SetPlayers { get; private set; }
    private static string load;

    /// Stands in for a controller that isn't there yet.
    public sealed class Awaited(int number) : IPad {
        public readonly int Number = number;
        public string Name => "controller " + (Number + 1);
        public bool Connected => false;
        public PadState Read() => default;
    }

    public static void Read() {
        try {
            string file = Path.Combine(GenFilePaths.SaveDataFolderPath, "splitscreen-launch.txt");
            if (File.Exists(file)) foreach (var line in File.ReadAllLines(file)) if (line.IndexOf('=') is > 0 and var i) Give(line[..i].Trim(), line[(i + 1)..].Trim());
            foreach (var k in known) if (Environment.GetEnvironmentVariable("SS_" + k.ToUpperInvariant()) is { Length: > 0 } v) Give(k, v);
            var args = Environment.GetCommandLineArgs();
            for (int i = 1; i < args.Length; i++) {
                if (!args[i].StartsWith("--ss-", StringComparison.OrdinalIgnoreCase)) continue;
                string a = args[i][5..]; int eq = a.IndexOf('=');
                if (eq > 0) Give(a[..eq], a[(eq + 1)..]); else if (i + 1 < args.Length && !args[i + 1].StartsWith("-")) Give(a, args[++i]); else Bad(a, "", "needs a value");
            }
            if (given.Count == 0) return;
            Log.Message("[SplitScreen] launch settings: " + string.Join(", ", given.Select(g => g.Key + "=" + g.Value)));
            Session.Background = true;
            if (given.TryGetValue("option", out var options)) foreach (var o in options.Split(';')) Option(o);
            Players();
            given.TryGetValue("load", out load);
        } catch (Exception e) { Log.Error("[SplitScreen] launch settings: " + e); }
    }

    private static void Give(string key, string value) {
        if (!known.Contains(key, StringComparer.OrdinalIgnoreCase)) { Bad(key, value, "is not a setting. There are: " + string.Join(", ", known)); return; }
        given[key] = key.Equals("option", StringComparison.OrdinalIgnoreCase) && given.TryGetValue(key, out var old) ? old + ";" + value : value;
    }

    private static void Bad(string key, string value, string why) => Log.Warning($"[SplitScreen] launch setting {key} {value}: {why}");

    private static void Option(string o) {
        int i = o.IndexOf('=');
        var f = i > 0 ? typeof(Settings).GetFields().FirstOrDefault(x => !x.IsStatic && x.Name.Equals(o[..i].Trim(), StringComparison.OrdinalIgnoreCase)) : null;
        if (f == null) { Bad("option", o, "unknown option"); return; }
        string v = o[(i + 1)..].Trim();
        try {
            f.SetValue(Settings.Cur, f.FieldType.IsEnum ? Enum.Parse(f.FieldType, v, true) : f.FieldType == typeof(bool) ? v is "1" or "on" or "yes" || v is not ("0" or "off" or "no") && bool.Parse(v) : Convert.ChangeType(v, f.FieldType, CultureInfo.InvariantCulture));
            SetOptions = true;
        } catch (Exception) { Bad("option", o, "bad value"); }
    }

    private static void Players() {
        var pads = given.TryGetValue("pads", out var list) ? list.Split(',').Select(x => x.Trim()).ToList() : null;
        int n = pads?.Count ?? 0;
        if (given.TryGetValue("players", out var count)) { if (int.TryParse(count, out int c) && c is >= 1 and <= Session.MaxPlayers) n = c; else Bad("players", count, "must be 1 to " + Session.MaxPlayers); }
        if (n == 0) return;
        SetPlayers = true;
        if (pads == null) {
            // With a controller for everybody, nobody needs the keyboard.
            Devices.Rescan();
            pads = Devices.Pads.Count >= n ? new() : new() { "keyboard" };
        }
        for (int i = pads.Count, next = 0; i < n; i++) { while (pads.Contains(next.ToString())) next++; pads.Add(next.ToString()); }
        var names = given.TryGetValue("names", out var ns) ? ns.Split(',') : Array.Empty<string>();
        for (int i = 0; i < Math.Min(n, Session.MaxPlayers); i++) {
            IPad pad = null;
            if (!pads[i].Equals("keyboard", StringComparison.OrdinalIgnoreCase)) {
                if (!int.TryParse(pads[i], out int number) || number < 0) { Bad("pads", pads[i], "must be numbers from 0, or keyboard"); number = i; }
                pad = new Awaited(number);
            } else if (Split.Players.Exists(q => q.Own == null)) { Bad("pads", pads[i], "only one player can have the keyboard"); pad = new Awaited(i); }
            var p = Split.Add(pad);
            if (i < names.Length && names[i].Trim().Length > 0) p.Name = names[i].Trim();
            Log.Message($"[SplitScreen] player {i + 1}: {(p.name == null ? "" : p.name + ", ")}{pad?.Name ?? "mouse and keyboard"}");
        }
        if (given.TryGetValue("places", out var places)) {
            var order = places.Split(',').Select(x => int.TryParse(x.Trim(), out int v) ? v - 1 : -1).ToList();
            if (order.Count == Split.Players.Count && order.Distinct().Count() == order.Count && order.All(v => v >= 0 && v < order.Count)) { Split.Seats.Clear(); Split.Seats.AddRange(order.Select(v => Split.Players[v])); }
            else Bad("places", places, "must be the number of every player once, such as 2,1");
        }
    }

    private static void NewColony() {
        if (Find.WindowStack.WindowOfType<Dialog_MessageBox>() != null) load = "new"; // the game has something to say first
        else Find.WindowStack.Add(new Page_SelectScenario());
    }

    /// In the main menu, once.
    public static void Load() {
        if (load == null || Verse.Current.ProgramState != ProgramState.Entry || LongEventHandler.ShouldWaitForEvent || Find.UIRoot == null) return;
        string what = load; load = null;
        if (what.Equals("menu", StringComparison.OrdinalIgnoreCase)) return;
        if (what.Equals("new", StringComparison.OrdinalIgnoreCase)) { NewColony(); return; }
        var saves = GenFilePaths.AllSavedGameFiles.OrderByDescending(f => f.LastWriteTime).ToList();
        var save = what.Equals("last", StringComparison.OrdinalIgnoreCase) ? saves.FirstOrDefault()
            : saves.Find(f => Path.GetFileNameWithoutExtension(f.Name).Equals(what, StringComparison.OrdinalIgnoreCase))
              ?? (int.TryParse(what, out int n) && n >= 1 && n <= saves.Count ? saves[n - 1] : null);
        if (save == null && what.Equals("last", StringComparison.OrdinalIgnoreCase)) { NewColony(); return; } // the first time
        if (save == null) { Bad("load", what, "there is no such save"); return; }
        GameDataSaveLoader.LoadGame(save);
    }
}
