using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace SplitScreen;

/// A place that a player wants to go back to.
public class PlaceMark : IExposable {
    public int Player;              // their number, from 0
    public string Name;
    public Map Map;
    public Vector3 At;

    public void ExposeData() {
        Scribe_Values.Look(ref Player, "player");
        Scribe_Values.Look(ref Name, "name");
        Scribe_References.Look(ref Map, "map");
        Scribe_Values.Look(ref At, "at");
    }
}

/// The marked places are saved with the colony, as one more entry among the game's own. Without the mod the game passes over it,
/// which it would not with a GameComponent: that gives an error when its mod is gone.
[HarmonyPatch(typeof(Game), "ExposeSmallComponents")]
public static class SavedMarks {
    private const int Most = 3;     // for each player
    private static readonly ConditionalWeakTable<Game, List<PlaceMark>> games = new();

    private static List<PlaceMark> All => games.GetOrCreateValue(Verse.Current.Game);

    /// A player's marks on maps that are still there, the oldest first.
    public static List<PlaceMark> Of(Player p) => All.FindAll(m => m.Player == p.Index && m.Map != null && Find.Maps.Contains(m.Map));

    public static void Add(Player p, string name, Vector3 at) {
        var mine = Of(p);
        if (mine.Count >= Most) All.Remove(mine[0]);
        All.Add(new PlaceMark { Player = p.Index, Name = name, Map = p.Map, At = at });
    }

    public static void Remove(PlaceMark mark) => All.Remove(mark);

    private static void Postfix(Game __instance) {
        if (Scribe.mode is not (LoadSaveMode.Saving or LoadSaveMode.LoadingVars)) return;
        var marks = games.GetOrCreateValue(__instance);
        var list = Scribe.mode == LoadSaveMode.Saving ? marks.FindAll(m => __instance.Maps.Contains(m.Map)) : null;
        if (list is { Count: 0 }) return; // nothing is written for who doesn't use it
        Scribe_Collections.Look(ref list, "splitScreenMarks", LookMode.Deep);
        if (Scribe.mode == LoadSaveMode.LoadingVars && list != null) { marks.Clear(); marks.AddRange(list); }
    }
}
