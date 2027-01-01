using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

using static SplitScreen.Lang;

namespace SplitScreen;

/// What belongs to all players together.
public static class Shared {
    public static string ToastText; public static Color ToastColor; public static float ToastUntil;

    /// "alone" is what it says when there is only one player, who needs no name.
    public static void Toast(Player p, string text, float seconds = 2.5f, string alone = null) {
        ToastText = alone != null && Split.Players.Count == 1 ? alone : text; ToastColor = p.Color; ToastUntil = Time.unscaledTime + seconds;
    }

    public static void TogglePause(Player p) {
        var t = Find.TickManager;
        if (t.ForcePaused) { Toast(p, T("CantUnpause", p.Name), alone: T("CantUnpauseAlone")); return; }
        t.TogglePaused();
        (t.Paused ? SoundDefOf.Clock_Stop : SoundDefOf.Clock_Normal).PlayOneShotOnCamera();
        Toast(p, T(t.Paused ? "PausedBy" : "UnpausedBy", p.Name), alone: T(t.Paused ? "Paused" : "Unpaused"));
    }

    public static void SetSpeed(Player p, TimeSpeed s) { Find.TickManager.CurTimeSpeed = s; Toast(p, T("SpeedBy", p.Name, (int) s), alone: T("Speed", (int) s)); }

    /// Where a player's pointer is on their map.
    public static Vector3 WorldCursor(Player p) {
        var c = p.Driver.rootPos; float per = 2f * p.Driver.rootSize / p.Region.height;
        return new Vector3(c.x + (p.Pointer.Pos.x - p.Region.width / 2f) * per, 0, c.z - (p.Pointer.Pos.y - p.Region.height / 2f) * per);
    }

    public static IntVec3 HomeCentre(Map m) {
        var cells = m.areaManager.Home.ActiveCells.ToList();
        if (cells.Count > 0) return new IntVec3((int) cells.Average(c => c.x), 0, (int) cells.Average(c => c.z));
        var pawns = m.mapPawns.FreeColonistsSpawned;
        return pawns.Count > 0 ? pawns[0].Position : m.Center;
    }
}
