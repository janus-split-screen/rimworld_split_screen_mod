using HarmonyLib;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace SplitScreen;

/// The game has one pair of ears, at player 1's camera. So a sound on the map is heard by whoever is nearest to it: it is
/// put where it lies from those ears as it lies from that player's camera.
public static class Hearing {
    private static Player Nearest(Map map, Vector3 at) {
        if (!Split.Active || map == null) return null;
        Player best = null; float least = float.MaxValue;
        foreach (var p in Split.Players) {
            if (p.Camera == null || p.Map != map) continue;
            var d = p.Camera.transform.position - at;
            float far = d.x * d.x + d.z * d.z;
            if (far < least) { least = far; best = p; }
        }
        return best;
    }

    private static Vector3 Heard(Map map, Vector3 at) =>
        Nearest(map, at) is { } p ? at + (Split.Players[0].Camera.transform.position - p.Camera.transform.position) : at;

    private static float Far(Player p, Vector3 at) => (p.Driver.MapPosition - at.ToIntVec3()).LengthHorizontalSquared;

    [HarmonyPatch(typeof(SampleOneShot), nameof(SampleOneShot.TryMakeAndPlay))]
    internal static class OneShot {
        private static void Postfix(SubSoundDef def, SoundInfo info, SampleOneShot __result) {
            if (__result == null || def.onCamera) return;
            __result.source.transform.position = Heard(info.Maker.Map, info.Maker.Cell.ToVector3ShiftedWithAltitude(0f));
        }
    }

    // Those that go on move, and so do the players.
    [HarmonyPatch(typeof(Sample), nameof(Sample.Update))]
    internal static class Lasting {
        private static void Postfix(Sample __instance) {
            if (__instance is not SampleSustainer s || s.subDef.onCamera || s.source == null) return;
            var root = s.subSustainer.parent.worldRootObject;
            if (root != null) s.source.transform.position = Heard(s.Map, root.transform.position);
        }
    }

    /// Sounds of a map that only another player looks at.
    [HarmonyPatch(typeof(SoundDefHelper), nameof(SoundDefHelper.CorrectContextNow))]
    internal static class Elsewhere {
        private static void Postfix(SoundDef def, Map sourceMap, ref bool __result) {
            if (__result || !Split.Active || sourceMap == null || def.context == SoundContext.WorldOnly) return;
            foreach (var p in Split.Players) if (p.Map == sourceMap) { __result = true; return; }
        }
    }

    // Of too many sounds, those that are nearest to anybody are kept.
    [HarmonyPatch(typeof(SampleOneShotManager), nameof(SampleOneShotManager.CameraDistanceSquaredOf))]
    internal static class OneShotKept {
        private static bool Prefix(SoundInfo info, ref float __result) {
            var at = info.Maker.Cell.ToVector3Shifted();
            if (Nearest(info.Maker.Map, at) is not { } p) return true;
            __result = Far(p, at);
            return false;
        }
    }

    [HarmonyPatch(typeof(Sustainer), nameof(Sustainer.CameraDistanceSquared), MethodType.Getter)]
    internal static class LastingKept {
        private static bool Prefix(Sustainer __instance, ref float __result) {
            if (__instance.info.IsOnCamera || __instance.worldRootObject == null) return true;
            var at = __instance.worldRootObject.transform.position;
            if (Nearest(__instance.info.Maker.Map, at) is not { } p) return true;
            __result = Far(p, at);
            return false;
        }
    }

    /// Some sounds are quieter the further out one has zoomed.
    [HarmonyPatch(typeof(SoundParamSource_CameraAltitude), nameof(SoundParamSource_CameraAltitude.ValueFor))]
    internal static class Height {
        private static void Postfix(Sample samp, ref float __result) {
            if (samp.subDef.onCamera) return;
            var map = samp.Map;
            if (map != null && Nearest(map, samp.Info.Maker.Cell.ToVector3Shifted()) is { } p) __result = p.Camera.transform.position.y;
        }
    }
}
