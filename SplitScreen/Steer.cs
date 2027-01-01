using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.Sound;

using static SplitScreen.Lang;

namespace SplitScreen;

/// Direct control of one colonist: the left stick walks them, the right stick points around them, and the view stays with them. It is made of
/// the game's own orders to drafted people, a few cells ahead at a time, so doors, terrain, stances and saves work as always.
public static class Steer {
    private const float Every = 0.12f;
    private const int Ahead = 5;

    public static bool Can(Pawn q) => q is { Spawned: true, Downed: false, Dead: false, IsColonistPlayerControlled: true, drafter: not null } && !q.InMentalState;

    public static void Start(Player p, Pawn q) {
        if (!Can(q)) { SoundDefOf.ClickReject.PlayOneShotOnCamera(); return; }
        if (Split.Players.Find(o => o != p && o.Steered == q) is { } other) { Shared.Toast(other, T("Controls", other.Name, q.LabelShortCap)); SoundDefOf.ClickReject.PlayOneShotOnCamera(); return; }
        if (p.Steered != null && p.Steered != q) Stop(p, false);
        p.Steered = q; p.SteerDrafted = !q.Drafted; p.SteerWalks = false; p.SteerAhead = q.Rotation.FacingCell.ToVector3();
        if (!q.Drafted) q.drafter.Drafted = true;
        Find.DesignatorManager.Deselect();
        if (Find.Selector.SingleSelectedThing != q) { Find.Selector.ClearSelection(); Find.Selector.Select(q, false); }
        SoundDefOf.DraftOn.PlayOneShotOnCamera();
    }

    /// Whoever was drafted for this goes back to work.
    public static void Stop(Player p, bool sound = true) {
        var q = p.Steered; p.Steered = null;
        if (q == null) return;
        if (p.SteerWalks) Halt(q);
        if (p.SteerDrafted && Can(q) && q.Drafted) { q.drafter.Drafted = false; if (sound) SoundDefOf.DraftOff.PlayOneShotOnCamera(); }
        p.Pointer.Pos = p.Region.size / 2f;
    }

    /// Instead of moving the cursor and the view. False: nobody is controlled (any more).
    internal static bool Drive(Player p, PadState s) {
        if (p.Steered is not { } q) return false;
        if (!Can(q) || !q.Drafted || q.Map != Find.CurrentMap || !Find.Selector.IsSelected(q) || Find.Selector.NumSelected > 1 || Find.DesignatorManager.SelectedDesignator != null) {
            p.SteerDrafted &= Can(q) && q.Drafted;
            Stop(p, false);
            return false;
        }
        var go = Pads.Shape(s.Left); var aim = Pads.Shape(s.Right);
        if (go != Vector2.zero) {
            p.SteerAhead = new Vector3(go.x, 0, go.y).normalized;
            if (Time.unscaledTime >= p.SteerNext) { p.SteerNext = Time.unscaledTime + Every; Walk(p, q, p.SteerAhead, s.Left.magnitude); }
        } else if (p.SteerWalks) { p.SteerWalks = false; Halt(q); }
        // The view follows, and the cursor is where the right stick points, or on what is right ahead.
        var d = p.Driver; float per = 2f * d.rootSize / p.Region.height; var at = q.DrawPos;
        var to = Vector3.Lerp(d.rootPos, new Vector3(at.x, d.rootPos.y, at.z), 1 - Mathf.Exp(-9f * Mathf.Min(Time.unscaledDeltaTime, 0.1f)));
        d.rootPos = to; d.panner.JumpOnNextUpdate();
        if (!Merge.On) {
            var on = p.Region.size / 2f + new Vector2(at.x - to.x, to.z - at.z) / per;
            var off = aim != Vector2.zero ? new Vector2(aim.x, -aim.y) * (0.44f * p.Region.height) : new Vector2(p.SteerAhead.x, -p.SteerAhead.z) * (1.1f / per);
            p.Pointer.Pos = Vector2.Min(Vector2.Max(on + off, Vector2.one * 3), p.Region.size - new Vector2(3, 40f * Prefs.UIScale));
        } else { var off = aim != Vector2.zero ? new Vector2(aim.x, -aim.y) * (0.3f * Split.FullH) : Vector2.zero; p.Pointer.Pos += (off + new Vector2(at.x - Shared.WorldCursor(p).x, Shared.WorldCursor(p).z - at.z) / per); }
        return true;
    }

    private static void Walk(Player p, Pawn q, Vector3 dir, float push) {
        var from = q.pather.Moving ? q.pather.nextCell : q.Position;
        var to = Far(q, from, dir);
        // Along a wall instead of stopping at it.
        if (to == from && Mathf.Abs(dir.x) > 0.25f) to = Far(q, from, new Vector3(Mathf.Sign(dir.x), 0, 0));
        if (to == from && Mathf.Abs(dir.z) > 0.25f) to = Far(q, from, new Vector3(0, 0, Mathf.Sign(dir.z)));
        if (to == from) return;
        p.SteerWalks = true;
        Go(q, to, push < 0.6f ? LocomotionUrgency.Walk : LocomotionUrgency.Sprint);
    }

    private static IntVec3 Far(Pawn q, IntVec3 from, Vector3 dir) {
        var best = from; var last = from;
        for (int i = 1; i <= Ahead; i++) {
            var c = new IntVec3(from.x + Mathf.RoundToInt(dir.x * i), 0, from.z + Mathf.RoundToInt(dir.z * i));
            if (c == last) continue;
            if (!Open(q, c) || c.x != last.x && c.z != last.z && (!Open(q, new IntVec3(c.x, 0, last.z)) || !Open(q, new IntVec3(last.x, 0, c.z)))) break; // not across the corner of a wall
            last = c;
            if (c.Standable(q.Map) && !PawnUtility.AnyPawnBlockingPathAt(c, q, actAsIfHadCollideWithPawnsJob: true)) best = c;
        }
        return best;
    }

    private static bool Open(Pawn q, IntVec3 c) => c.InBounds(q.Map) && !c.Fogged(q.Map) && c.Walkable(q.Map) && (c.GetDoor(q.Map) is not { } door || door.Open || door.PawnCanOpen(q) && !door.IsForbidden(q));

    private static void Go(Pawn q, IntVec3 to, LocomotionUrgency how) {
        if (q.CurJobDef == JobDefOf.Goto && q.CurJob.targetA.Cell == to && q.CurJob.locomotionUrgency == how) return;
        var job = JobMaker.MakeJob(JobDefOf.Goto, to);
        job.locomotionUrgency = how;
        q.jobs.TryTakeOrderedJob(job, JobTag.DraftedOrder);
    }

    private static void Halt(Pawn q) {
        if (!Can(q) || q.CurJobDef != JobDefOf.Goto) return;
        if (q.pather.Moving && q.pather.nextCell != q.Position && q.pather.nextCell.Standable(q.Map)) Go(q, q.pather.nextCell, q.CurJob.locomotionUrgency);
        else q.jobs.EndCurrentJob(JobCondition.InterruptForced);
    }
}
