using System.Collections.Generic;
using UnityEngine;

namespace SuddenMageEncounter
{
    /// <summary>
    /// Server rules for the Pantheon cards.
    ///  - Zeus: 0.5 s with the left hand raised (knocked down meanwhile: nothing). Then 5 yellow circles round the caster
    ///    (within 5 m, on the ground), 0.1 s apart, each written in 0.3 s: then lightning strikes it, an explosion: 15 to
    ///    anyone in it, thrown out and up, ragdolled; the voxels there are blown out. Once they're up, they carry on.
    ///  - Demeter: 0.3 s with both hands raised halfway, then a field of wheat round the caster (3 m, 10 s): anyone standing
    ///    in it can't be seen. Every peer works out who's in it (WorldNet.InWheat); a clump whose voxel is broken is gone.
    ///  - Apollo: 0.3 s crouched (rooted), then a wave of song rolls out along the aim (16 m, 3 m wide): an enemy it
    ///    reaches takes 17, thrown straight up and ragdolled; an ally it reaches (and its caster, at once) runs 1.5x as fast for 3 s.
    /// </summary>
    public static partial class SpellServer
    {
        class ZeusState
        {
            public int id; public PlayerController caster; public double start, circlesAt; public Vector3[] spots; public int struck;
        }
        class WheatCast { public PlayerController caster; public double start; }
        class SongState
        {
            public int id; public PlayerController caster; public double start, rollAt = -1; public Vector3 origin, dir;
            public readonly HashSet<Combatant> reached = new();
        }

        static readonly List<ZeusState> ZeusesS = new();
        static readonly List<WheatCast> WheatsS = new();
        static readonly List<SongState> SongsS = new();
        class AresCall { public PlayerController caster; public double start; }
        static readonly List<AresCall> AresCallsS = new();

        static void ResetPantheon()
        {
            ZeusesS.Clear();
            WheatsS.Clear();
            SongsS.Clear();
            AresCallsS.Clear();
        }

        static bool CastPantheon(PlayerController caster, CardId card, float yaw, double now)
        {
            switch (card)
            {
                case CardId.Zeus:
                    ZeusesS.Add(new ZeusState { caster = caster, start = now });
                    return true;
                case CardId.Demeter:
                    WheatsS.Add(new WheatCast { caster = caster, start = now });
                    return true;
                case CardId.Apollo:
                    SongsS.Add(new SongState { caster = caster, start = now, dir = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward });
                    return true;
                case CardId.Ares:
                    AresCallsS.Add(new AresCall { caster = caster, start = now });
                    return true;
            }
            return false;
        }

        /// <summary>Knocked out of the cast: whatever hadn't come out of their hands yet doesn't.</summary>
        static void FizzlePantheon(PlayerController pc)
        {
            ZeusesS.RemoveAll(z => z.caster == pc && z.id == 0);
            WheatsS.RemoveAll(w => w.caster == pc);
            SongsS.RemoveAll(s => s.caster == pc && s.rollAt < 0);
            AresCallsS.RemoveAll(a => a.caster == pc);
        }

        static void ClearPantheon(PlayerController pc, System.Func<Vector3, bool> inside)
        {
            ZeusesS.RemoveAll(z => z.caster == pc || z.spots != null && z.spots.Length > 0 && inside(z.spots[0]));
            WheatsS.RemoveAll(w => w.caster == pc);
            SongsS.RemoveAll(s => s.caster == pc || s.rollAt >= 0 && inside(s.origin));
            AresCallsS.RemoveAll(a => a.caster == pc);
            foreach (var d in TestDummy.AllAres.ToArray()) if (d != null && d.IsSpawned && (d.Summoner == pc || inside(d.transform.position))) d.NetworkObject.Despawn(true);
        }

        static void TickPantheon(double now)
        {
            TickZeus(now);
            for (int i = WheatsS.Count - 1; i >= 0; i--)
            {
                var w = WheatsS[i];
                if (w.caster == null || !w.caster.IsAlive) { WheatsS.RemoveAt(i); continue; }
                if (now < w.start + SpellPlans.WheatRaise) continue;
                WheatsS.RemoveAt(i);
                WorldNet.ServerWheat(w.caster.NetworkObjectId, w.caster.FeetPosition, now);
            }
            TickSongs(now);
            TickAresCalls(now);
        }

        // ------------------------------------------------------------------ Zeus

        static void TickZeus(double now)
        {
            for (int i = ZeusesS.Count - 1; i >= 0; i--)
            {
                var z = ZeusesS[i];
                if (z.id == 0)
                {
                    if (z.caster == null || !z.caster.IsAlive) { ZeusesS.RemoveAt(i); continue; }
                    if (now < z.start + SpellPlans.ZeusCast) continue;
                    z.spots = ZeusSpots(z.caster);
                    z.circlesAt = now;
                    z.id = WorldNet.ServerZeus(z.caster.NetworkObjectId, new List<Vector3>(z.spots), now);
                    if (z.id == 0) { ZeusesS.RemoveAt(i); continue; }
                }
                while (z.struck < z.spots.Length && now >= z.circlesAt + SpellPlans.ZeusStrikeAt(z.struck))
                    ZeusStrike(z, z.struck++);
                if (z.struck >= z.spots.Length) ZeusesS.RemoveAt(i);
            }
        }

        /// <summary>Where the circles go: spread round the caster (not on top of each other), each on the ground under it.</summary>
        static Vector3[] ZeusSpots(PlayerController caster)
        {
            Vector3 feet = caster.FeetPosition;
            var spots = new Vector3[SpellPlans.ZeusCircles];
            float apart = SpellPlans.ZeusCircleRadius * 1.6f;
            for (int k = 0; k < spots.Length; k++)
            {
                Vector3 best = feet;
                for (int tries = 0; tries < 24; tries++)
                {
                    Vector2 r = Random.insideUnitCircle * SpellPlans.ZeusSpread;
                    Vector3 p = feet + new Vector3(r.x, 0f, r.y);
                    bool clear = true;
                    for (int j = 0; j < k && clear; j++) clear = (new Vector2(spots[j].x - p.x, spots[j].z - p.z)).magnitude >= apart;
                    best = p;
                    if (clear) break;
                }
                // on the ground there (or level with the caster's feet, over a drop)
                if (Physics.Raycast(best + Vector3.up * 3f, Vector3.down, out var hit, 9f, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore))
                    best = hit.point;
                spots[k] = best;
            }
            return spots;
        }

        static void ZeusStrike(ZeusState z, int k)
        {
            Vector3 at = z.spots[k];
            var me = z.caster;
            float reach = SpellPlans.ZeusBlast;
            foreach (var o in Combatant.Registry.ToArray())
            {
                if (o == null || !o.IsAlive || o == me || Folded(o) || me != null && Combatant.Allies(me, o)) continue;
                Vector3 feet = o.FeetPosition, top = feet + Vector3.up * 1.9f * o.transform.localScale.y;
                if (SegmentGap(at, at, feet, top) > reach + 0.3f) continue;
                Vector3 away = o.transform.position - at;
                away.y = 0f;
                away = away.sqrMagnitude > 0.01f ? away.normalized : Vector3.zero;
                Hit(o, me, SpellPlans.ZeusDamage, o.transform.position, away * SpellPlans.ZeusKnock + Vector3.up * SpellPlans.ZeusKnockUp, SpellPlans.ZeusRagdoll, from: at);
            }
            var w = VoxelWorld.Current;
            if (w != null) WorldNet.ServerZeusStrike(z.id, k, at, w.CellOf(at), SpellPlans.R4(SpellPlans.ZeusCrater));
        }

        // ------------------------------------------------------------------ Apollo

        static void TickSongs(double now)
        {
            for (int i = SongsS.Count - 1; i >= 0; i--)
            {
                var s = SongsS[i];
                var me = s.caster;
                if (s.rollAt < 0)
                {
                    if (me == null || !me.IsAlive) { SongsS.RemoveAt(i); continue; }
                    if (now < s.start + SpellPlans.SongCrouch) continue;
                    s.origin = me.FeetPosition;
                    s.dir.y = 0f;
                    s.dir = s.dir.sqrMagnitude > 1e-4f ? s.dir.normalized : Quaternion.Euler(0f, me.ViewYaw, 0f) * Vector3.forward;
                    s.rollAt = now;
                    s.id = WorldNet.ServerSong(me.NetworkObjectId, s.origin, s.dir, now);
                    // its caster is in it from the start
                    s.reached.Add(me);
                    Quicken(me, now);
                }
                float front = SpellPlans.SongFront((float)(now - s.rollAt));
                Vector3 side = Vector3.Cross(Vector3.up, s.dir);
                foreach (var o in Combatant.Registry.ToArray())
                {
                    if (o == null || !o.IsAlive || Folded(o) || s.reached.Contains(o)) continue;
                    Vector3 d = o.FeetPosition - s.origin;
                    float along = Vector3.Dot(d, s.dir), across = Vector3.Dot(d, side);
                    if (along < -0.5f || along > front || Mathf.Abs(across) > SpellPlans.SongWidth * 0.5f + 0.3f) continue;
                    // (it rolls along the ground: anyone standing on it, or a little above)
                    float ground = SongGround(s.origin + s.dir * along);
                    if (o.FeetPosition.y < ground - 1.2f || o.FeetPosition.y > ground + 2.2f) continue;
                    s.reached.Add(o);
                    if (me != null && Combatant.Allies(me, o)) { Quicken(o, now); continue; }
                    bool blocked = Hit(o, me, SpellPlans.SongDamage, o.transform.position, Vector3.up * SpellPlans.SongKnockUp, SpellPlans.SongRagdoll, from: s.origin + s.dir * (along - 1f));
                    // thrown up spinning over and over (Wheel of Fortune's tumble: LiveRagdoll.Tumble)
                    if (!blocked && o.IsAlive && o.IsSpawned)
                    {
                        var st = o.Status.Value;
                        st.SpinUntil = System.Math.Max(st.SpinUntil, now + SpellPlans.SongRagdoll);
                        o.Status.Value = st;
                    }
                }
                if (now > s.rollAt + SpellPlans.SongTime) SongsS.RemoveAt(i);
            }
        }

        /// <summary>The ground's height under a point of the wave (its own height if there's none).</summary>
        static float SongGround(Vector3 p) =>
            Physics.Raycast(p + Vector3.up * 3f, Vector3.down, out var hit, 7f, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore) ? hit.point.y : p.y;

        /// <summary>Apollo's song: faster for a while.</summary>
        static void Quicken(Combatant o, double now)
        {
            if (o == null || !o.IsSpawned) return;
            var st = o.Status.Value;
            st.SongUntil = now + SpellPlans.SongBuff;
            o.Status.Value = st;
        }
    }
}
