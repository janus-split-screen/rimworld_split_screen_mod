using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace SplitScreen;

/// [Og] Immersive Filter colours the picture by the weather and season of the map that is looked at. Every player's camera gets a filter of
/// its own, but each took the map that the game happened to hold, player 1's, and drew over everybody. So each one runs as its player.
[HarmonyPatch]
internal static class Draw_ImmersiveFilter {
    private static readonly System.Type type = AccessTools.TypeByName("Og_ImmersiveFilter.OgImmersiveFilter");
    private static readonly MethodInfo late = type == null ? null : AccessTools.Method(type, "LateUpdate");

    private static bool Prepare() => late != null;
    private static MethodBase TargetMethod() => late;

    private static bool Prefix(MonoBehaviour __instance, out Split.Scope? __state) {
        __state = null;
        var p = Split.Players.Find(q => q.Camera != null && q.Camera.gameObject == __instance.gameObject);
        if (p == null) return true;
        if (!Split.Active) return p.Index == 0; // one picture, one filter
        __state = Split.Enter(p);
        return true;
    }

    private static void Finalizer(Split.Scope? __state) => __state?.Dispose();
}
