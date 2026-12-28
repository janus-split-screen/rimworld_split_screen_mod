using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI;

namespace SplitScreen;

/// Windows that the game opens by itself, while its time runs and it is nobody's turn. Without this they are laid out
/// for the whole screen, and the player who gets them sees only a part.
public static class Asks {
    private static readonly ConditionalWeakTable<LordJob_Ritual, Player> starters = new();
    internal static Player For;      // whose doing the current event is

    internal static void Started(LordJob_Ritual job) { if (Split.Cur != null && Split.Cur != Whole.P) starters.AddOrUpdate(job, Split.Cur); }
    internal static Player StarterOf(LordJob_Ritual job) => starters.TryGetValue(job, out var p) ? p : null;

    // Orders that only lead to a window when somebody has got there: a job, or what a caravan does when it arrives.
    private static readonly ConditionalWeakTable<object, Player> givers = new();

    internal static void Ordered(object order) {
        if (order == null) return;
        var p = Split.Cur == Whole.P ? Split.Players.Find(q => q.Own != null && q.Own == Whole.Device) : Split.Cur;
        if (p != null) givers.AddOrUpdate(order, p); else givers.Remove(order); // the game uses its jobs again
    }

    internal static Player GiverOf(object order) => order != null && givers.TryGetValue(order, out var p) ? p : null;

    /// Who answers: the one who caused it, or else who did something last.
    public static Player Who() => For != null && Split.Players.Contains(For) ? For : Split.Players.OrderByDescending(p => p.ActedAt).First();

    /// The other player that everybody waits for, if this one can't do anything about it.
    public static Player WaitingFor(Player p) {
        static bool Stops(Player q) => q.Ui != null && q.Ui.windows.windows.Any(w => w.forcePause);
        return Stops(p) ? null : Split.Players.Find(q => q != p && Stops(q));
    }
}

[HarmonyPatch(typeof(WindowStack), nameof(WindowStack.Add))]
internal static class Asks_Add {
    private static bool Prefix(Window window) {
        if (!Split.Active || Split.Cur != null) return true;
        var p = Asks.Who();
        using (Split.Enter(p)) p.Ui.windows.Add(window);
        return false;
    }
}

[HarmonyPatch]
internal static class Asks_RitualStarts {
    private static IEnumerable<MethodBase> TargetMethods() => AccessTools.GetDeclaredConstructors(typeof(LordJob_Ritual), false).Where(c => c.GetParameters().Length > 0);
    private static void Postfix(LordJob_Ritual __instance) => Asks.Started(__instance);
}

[HarmonyPatch(typeof(LordJob_Ritual), nameof(LordJob_Ritual.ApplyOutcome))]
internal static class Asks_RitualEnds {
    private static void Prefix(LordJob_Ritual __instance, out Player __state) { __state = Asks.For; Asks.For = Asks.StarterOf(__instance); }
    private static void Finalizer(Player __state) => Asks.For = __state;
}

[HarmonyPatch(typeof(Pawn_JobTracker), nameof(Pawn_JobTracker.TryTakeOrderedJob))]
internal static class Asks_JobOrdered {
    private static void Prefix(Pawn_JobTracker __instance, Job job) {
        Asks.Ordered(job);
        if (__instance.curJob is { } now && now != job && job != null && Split.Cur != null && now.JobIsSameAs(__instance.pawn, job)) Asks.Ordered(now); // it just goes on with that one
    }
}

/// A trader, the comms console, a styling station: the window is for the one who sent the colonist there.
[HarmonyPatch(typeof(JobDriver), "TryActuallyStartNextToil")]
internal static class Asks_JobArrives {
    private static void Prefix(JobDriver __instance, out Player __state) { __state = Asks.For; if (__instance.job is { playerForced: true } j && Asks.GiverOf(j) is { } p) Asks.For = p; }
    private static void Finalizer(Player __state) => Asks.For = __state;
}

[HarmonyPatch(typeof(Caravan_PathFollower), nameof(Caravan_PathFollower.StartPath))]
internal static class Asks_CaravanSent {
    private static void Prefix(CaravanArrivalAction arrivalAction) { if (Split.Cur != null) Asks.Ordered(arrivalAction); }
}

[HarmonyPatch(typeof(Caravan_PathFollower), "PatherArrived")]
internal static class Asks_CaravanArrives {
    private static void Prefix(Caravan_PathFollower __instance, out Player __state) { __state = Asks.For; if (Asks.GiverOf(__instance.ArrivalAction) is { } p) Asks.For = p; }
    private static void Finalizer(Player __state) => Asks.For = __state;
}

[HarmonyPatch(typeof(CompLaunchable), nameof(CompLaunchable.TryLaunch))]
internal static class Asks_PodsSent {
    private static void Prefix(TransportersArrivalAction arrivalAction) { if (Split.Cur != null) Asks.Ordered(arrivalAction); }
}

[HarmonyPatch(typeof(TravellingTransporters), "DoArrivalAction")]
internal static class Asks_PodsArrive {
    private static void Prefix(TravellingTransporters __instance, out Player __state) { __state = Asks.For; if (Asks.GiverOf(__instance.arrivalAction) is { } p) Asks.For = p; }
    private static void Finalizer(Player __state) => Asks.For = __state;
}
