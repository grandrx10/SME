using System.Collections.Generic;
using UnityEngine;

namespace SuddenMageEncounter
{
    /// <summary>
    /// Server rules for the Hands cards and Seismic Stomp.
    ///  - Seismic Stomp: only from the air: driven down along the aim; landing (the owner says where), everyone within
    ///    3.5 m is hurt and thrown up, both scaling with how far the caster fell: 6 to 30.
    ///  - Flurry of Blows: held: a punch 3 times a second straight ahead (3 each); three on the same body inside 1.3 s
    ///    ragdolls it. The first second is paid on the cast, then 3 mana a second (nothing refills); out of mana, it stops.
    ///  - Knuckle Down: held to charge (full at 2 s), let go: the fist comes down in front: 6 to 20 to those there, the
    ///    ground there broken, and chunks of it flung forward (more with charge), each stopping an enemy projectile it meets
    ///    and breaking a little ground where it lands.
    ///  - Second Wind: arms crossed: a second later, 1 health a second instead of mana; cast again to uncross: a second
    ///    later, back to mana (BodyStatus.WindOn/WindAt).
    ///  - L.D.P.B.: the enemy nearest the centre dot, within reach (not one already ragdolled), is lifted over the
    ///    shoulders (they can't act: BodyStatus.CarryBy), the caster flies up, glints, and comes straight back down (the
    ///    owner says when it lands): 50, and thrown along the aim. Nobody in reach: the mana's gone, a grab at nothing.
    /// </summary>
    public static partial class SpellServer
    {
        class StompState { public PlayerController caster; public Vector3 from; public double start; }
        class BlowsState { public PlayerController caster; public double start, next; public int side; }
        class KnuckleState { public PlayerController caster; public double at; public float charge; public Vector3 dir; }
        class ChunkState { public int id; public PlayerController caster; public Vector3 from, vel, last; public double start; }
        class LdpbState { public PlayerController caster; public Combatant victim; public double start; }

        static readonly List<StompState> StompsS = new();
        static readonly List<BlowsState> BlowsS = new();
        static readonly List<KnuckleState> KnucklesS = new();
        static readonly List<ChunkState> ChunksS = new();
        static readonly List<LdpbState> LdpbsS = new();
        static readonly Dictionary<Combatant, List<double>> _punched = new();
        static readonly Dictionary<PlayerController, bool> _winded = new();
        static readonly Dictionary<PlayerController, float> _windHealed = new();

        static void ResetHands()
        {
            StompsS.Clear();
            BlowsS.Clear();
            KnucklesS.Clear();
            ChunksS.Clear();
            foreach (var l in LdpbsS.ToArray()) Release(l, false);
            LdpbsS.Clear();
            _punched.Clear();
            _winded.Clear();
            _windHealed.Clear();
        }

        static bool CastHands(PlayerController caster, CardId card, Vector3 target, ulong extra, double now)
        {
            switch (card)
            {
                case CardId.SeismicStomp:
                    StompsS.RemoveAll(s => s.caster == caster);
                    StompsS.Add(new StompState { caster = caster, from = caster.FeetPosition, start = now });
                    return true;
                case CardId.FlurryOfBlows:
                    if (BlowsS.Exists(f => f.caster == caster)) return false;
                    BlowsS.Add(new BlowsState { caster = caster, start = now, next = now + 0.15 });
                    return true;
                case CardId.KnuckleDown:
                {
                    float held = Mathf.Clamp(extra / 1000f, 0f, 30f);
                    Vector3 dir = Quaternion.Euler(0f, caster.ViewYaw, 0f) * Vector3.forward;
                    KnucklesS.RemoveAll(k => k.caster == caster);
                    KnucklesS.Add(new KnuckleState { caster = caster, at = now + SpellPlans.KnuckleSlamTime, charge = SpellPlans.KnuckleCharge(held), dir = dir });
                    return true;
                }
                case CardId.SecondWind:
                {
                    var st = caster.Status.Value;
                    bool on = st.WindOn ? false : true;
                    st.WindOn = on;
                    st.WindAt = now + SpellPlans.WindSwitch;
                    caster.Status.Value = st;
                    return true;
                }
                case CardId.LDPB:
                {
                    var t = WorldNet.FindCombatant(extra);
                    if (t == null || extra == 0) return true; // a grab at nothing: the mana's gone
                    if (t == caster || !t.IsAlive || Combatant.Allies(caster, t) || Folded(t) || Shielded(t) || Unmovable(t) || t.Hexed) return true;
                    bool limp = t is PlayerController tp ? tp.IsRagdolled : (t.ViewFlags & NetState.Ragdoll) != 0;
                    if (limp) return true;
                    if ((t.transform.position - caster.transform.position).magnitude > SpellPlans.LdpbReach + 2.2f) return true; // (a little slack for lag)
                    if (ShieldStops(t, caster, caster.transform.position, CardId.LDPB)) return true;
                    // lifted onto the caster's shoulders: whatever they were doing stops
                    if (t is PlayerController vp) OnInterrupted(vp, true);
                    var st = t.Status.Value;
                    st.CarryBy = caster.NetworkObjectId;
                    st.CarryUntil = now + SpellPlans.LdpbMaxTime;
                    t.Status.Value = st;
                    t.ServerCredit(caster);
                    LdpbsS.RemoveAll(l => l.caster == caster);
                    LdpbsS.Add(new LdpbState { caster = caster, victim = t, start = now });
                    return true;
                }
            }
            return false;
        }

        /// <summary>Flurry of Blows going: nothing else meanwhile.</summary>
        static bool Flurrying(PlayerController pc) => BlowsS.Exists(f => f.caster == pc);

        /// <summary>The owner let go of Flurry of Blows.</summary>
        public static void StopFlurry(PlayerController pc)
        {
            if (BlowsS.RemoveAll(f => f.caster == pc) > 0) RefreshFlow(pc);
        }

        /// <summary>Knocked down: the flurry stops, the punch down never lands, whoever's on the shoulders falls off.</summary>
        static void InterruptHands(PlayerController pc, bool knocked)
        {
            if (!knocked) return;
            StopFlurry(pc);
            KnucklesS.RemoveAll(k => k.caster == pc);
            StompsS.RemoveAll(s => s.caster == pc);
            foreach (var l in LdpbsS.ToArray()) if (l.caster == pc) Release(l, true);
        }

        static void ClearHands(PlayerController pc, System.Func<Vector3, bool> inside)
        {
            StopFlurry(pc);
            KnucklesS.RemoveAll(k => k.caster == pc);
            StompsS.RemoveAll(s => s.caster == pc);
            foreach (var c in ChunksS.ToArray()) if (c.caster == pc || inside(c.last)) EndChunk(c, c.last, false);
            foreach (var l in LdpbsS.ToArray()) if (l.caster == pc) Release(l, false);
        }

        /// <summary>Mana: Flurry of Blows (after its paid-for first second) drains; Second Wind stops it refilling.</summary>
        static byte HandsFlow(PlayerController pc, byte flow)
        {
            double now = WorldNet.Now;
            if (BlowsS.Exists(f => f.caster == pc && now >= f.start + 1.0)) return ManaState.Punching;
            if (pc.IsSpawned && pc.Status.Value.Winded(now)) return ManaState.Sunk;
            return flow;
        }

        static void TickHands(double now, float dt)
        {
            TickBlows(now);
            TickKnuckles(now);
            TickChunks(now, dt);
            // Second Wind: health instead of mana (the mana's way of going is looked at again whenever it switches)
            foreach (var c in Combatant.Registry.ToArray())
            {
                if (c is not PlayerController pc || !pc.IsSpawned) continue;
                bool w = pc.IsAlive && pc.Status.Value.Winded(now);
                _winded.TryGetValue(pc, out bool was);
                if (w != was) { _winded[pc] = w; RefreshFlow(pc); }
                if (!w) continue;
                _windHealed.TryGetValue(pc, out float owed);
                owed += SpellPlans.WindHeal * dt;
                if (owed >= 0.25f)
                {
                    pc.Health.Value = Mathf.Min(pc.MaxHealth, pc.Health.Value + owed);
                    owed = 0f;
                }
                _windHealed[pc] = owed;
            }
            // L.D.P.B.: dropped if anything goes wrong
            for (int i = LdpbsS.Count - 1; i >= 0; i--)
            {
                if (i >= LdpbsS.Count) continue;
                var l = LdpbsS[i];
                if (l.caster == null || !l.caster.IsAlive || l.victim == null || !l.victim.IsAlive || now > l.start + SpellPlans.LdpbMaxTime) Release(l, true);
            }
            StompsS.RemoveAll(s => s.caster == null || !s.caster.IsAlive || now > s.start + SpellPlans.StompMaxTime);
        }

        // ------------------------------------------------------------------ Seismic Stomp

        /// <summary>The caster's owner says the stomp came down at <paramref name="point"/>.</summary>
        public static void StompLand(PlayerController caster, Vector3 point)
        {
            var s = StompsS.Find(x => x.caster == caster);
            if (s == null) return;
            StompsS.Remove(s);
            if (float.IsNaN(point.x + point.y + point.z) || (point - caster.FeetPosition).magnitude > 4f) point = caster.FeetPosition;
            float power = SpellPlans.StompPower((point - s.from).magnitude);
            // the ground breaks where it lands, more the further it fell
            var w = VoxelWorld.Current;
            if (w != null) BallCells(w, point + Vector3.down * 0.25f, Mathf.Lerp(SpellPlans.StompMinCrater, SpellPlans.StompMaxCrater, power), _knuckleCells);
            else _knuckleCells.Clear();
            WorldNet.ServerStomp(point, power, new List<Vector3Int>(_knuckleCells));
            foreach (var o in Combatant.Registry.ToArray())
            {
                if (o == null || o == caster || !o.IsAlive || Folded(o) || Combatant.Allies(caster, o)) continue;
                Vector3 feet = o.FeetPosition, top = feet + Vector3.up * 1.9f * o.transform.localScale.y;
                if (SegmentGap(point, point, feet, top) > SpellPlans.StompRadius + 0.3f) continue;
                Vector3 away = o.transform.position - point;
                away.y = 0f;
                away = away.sqrMagnitude > 0.01f ? away.normalized : Vector3.zero;
                Hit(o, caster, Mathf.Lerp(SpellPlans.StompMinDamage, SpellPlans.StompMaxDamage, power), o.transform.position,
                    away * 2.5f + Vector3.up * Mathf.Lerp(SpellPlans.StompMinUp, SpellPlans.StompMaxUp, power), SpellPlans.StompRagdoll, from: point);
            }
        }

        // ------------------------------------------------------------------ Flurry of Blows

        static void TickBlows(double now)
        {
            for (int i = BlowsS.Count - 1; i >= 0; i--)
            {
                if (i >= BlowsS.Count) continue;
                var f = BlowsS[i];
                var me = f.caster;
                if (me == null || !me.IsAlive) { BlowsS.RemoveAt(i); continue; }
                // the paid-for second over: it starts to drain
                if (now >= f.start + 1.0 && me.Mana.Value.Flow != ManaState.Punching) RefreshFlow(me);
                if (now >= f.start + 1.0 && me.ManaNow <= 0.001f) { BlowsS.RemoveAt(i); RefreshFlow(me); continue; }
                if (now < f.next) continue;
                f.next = now + SpellPlans.FlurryEvery;
                f.side ^= 1;
                Punch(me);
            }
            if (_punched.Count > 64) _punched.Clear();
        }

        /// <summary>One punch straight ahead: whoever's there is hit; the third inside 1.3 s knocks them down.</summary>
        static void Punch(PlayerController me)
        {
            double now = WorldNet.Now;
            Vector3 fwd = Quaternion.Euler(0f, me.ViewYaw, 0f) * Vector3.forward;
            Vector3 hips = me.transform.position;
            foreach (var o in Combatant.Registry.ToArray())
            {
                if (o == null || o == me || !o.IsAlive || Folded(o) || Combatant.Allies(me, o)) continue;
                Vector3 d = o.transform.position - hips;
                if (Mathf.Abs(d.y) > 1.4f) continue;
                Vector3 flat = new(d.x, 0f, d.z);
                if (flat.magnitude > SpellPlans.FlurryReach + 0.35f || Vector3.Angle(fwd, flat) > SpellPlans.FlurryAngle) continue;
                if (!_punched.TryGetValue(o, out var times)) _punched[o] = times = new List<double>();
                times.RemoveAll(t => now - t > SpellPlans.FlurryComboTime);
                times.Add(now);
                bool down = times.Count >= SpellPlans.FlurryCombo;
                if (down) times.Clear();
                Vector3 at = o.transform.position + Vector3.up * 0.3f;
                WorldNet.ServerPunch(at - fwd * 0.3f, fwd, down);
                Vector3 knock = down ? fwd * SpellPlans.FlurryComboKnock + Vector3.up * SpellPlans.FlurryComboUp : fwd * SpellPlans.FlurryKnock;
                Hit(o, me, SpellPlans.FlurryDamage, at, knock, down ? SpellPlans.FlurryRagdoll : 0f, from: hips);
            }
        }

        // ------------------------------------------------------------------ Knuckle Down

        static readonly List<Vector3Int> _knuckleCells = new();

        static void TickKnuckles(double now)
        {
            var w = VoxelWorld.Current;
            for (int i = KnucklesS.Count - 1; i >= 0; i--)
            {
                var k = KnucklesS[i];
                var me = k.caster;
                if (me == null || !me.IsAlive) { KnucklesS.RemoveAt(i); continue; }
                if (now < k.at) continue;
                KnucklesS.RemoveAt(i);
                float c = k.charge;
                Vector3 fwd = k.dir;
                Vector3 hit = me.FeetPosition + fwd * SpellPlans.KnuckleAhead;
                if (Physics.Raycast(hit + Vector3.up * 1.2f, Vector3.down, out var g, 3f, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore)) hit = g.point;
                // those in front
                Vector3 side = Vector3.Cross(Vector3.up, fwd);
                foreach (var o in Combatant.Registry.ToArray())
                {
                    if (o == null || o == me || !o.IsAlive || Folded(o) || Combatant.Allies(me, o)) continue;
                    Vector3 d = o.FeetPosition - me.FeetPosition;
                    float along = Vector3.Dot(d, fwd), across = Vector3.Dot(d, side);
                    if (along < -0.3f || along > SpellPlans.KnuckleHitLength || Mathf.Abs(across) > SpellPlans.KnuckleHitWidth * 0.5f || Mathf.Abs(d.y) > 1.6f) continue;
                    Hit(o, me, Mathf.Lerp(SpellPlans.KnuckleMinDamage, SpellPlans.KnuckleMaxDamage, c), o.transform.position,
                        fwd * SpellPlans.KnuckleKnock * (0.5f + 0.5f * c) + Vector3.up * SpellPlans.KnuckleKnockUp, SpellPlans.KnuckleRagdoll * (0.5f + 0.5f * c), from: hit);
                }
                if (w == null) continue;
                // the ground there breaks...
                float r = Mathf.Lerp(SpellPlans.KnuckleMinCrater, SpellPlans.KnuckleMaxCrater, c);
                BallCells(w, hit, r, _knuckleCells);
                var values = new List<ushort>();
                foreach (var cell in _knuckleCells) values.Add(w.Get(cell));
                WorldNet.ServerKnuckle(new List<Vector3Int>(_knuckleCells), hit, fwd, c);
                // ...and chunks of it are flung forward
                int n = Mathf.RoundToInt(Mathf.Lerp(SpellPlans.KnuckleMinChunks, SpellPlans.KnuckleMaxChunks, c));
                for (int j = 0; j < n; j++)
                {
                    ushort v = values.Count > 0 ? values[Random.Range(0, values.Count)] : (ushort)0;
                    if (v == 0) v = w.Get(w.CellOf(hit + Vector3.down * 0.1f));
                    Vector3 dir = Quaternion.Euler(0f, Random.Range(-35f, 35f), 0f) * fwd;
                    Vector3 vel = dir * (SpellPlans.KnuckleChunkSpeed * Random.Range(0.6f, 1f) * (0.6f + 0.4f * c)) + Vector3.up * Random.Range(3f, 6.5f);
                    Vector3 from = hit + Vector3.up * 0.45f + dir * 0.3f;
                    int id = WorldNet.ServerChunk(from, vel, v);
                    if (id != 0) ChunksS.Add(new ChunkState { id = id, caster = me, from = from, vel = vel, last = from, start = now });
                }
            }
        }

        /// <summary>Every breakable voxel within <paramref name="r"/> of <paramref name="at"/>.</summary>
        static void BallCells(VoxelWorld w, Vector3 at, float r, List<Vector3Int> into)
        {
            into.Clear();
            var lo = w.CellOf(at - Vector3.one * r);
            var hi = w.CellOf(at + Vector3.one * r);
            for (int x = lo.x; x <= hi.x; x++)
            for (int y = lo.y; y <= hi.y; y++)
            for (int z = lo.z; z <= hi.z; z++)
            {
                var c = new Vector3Int(x, y, z);
                ushort v = w.Get(c);
                if (v == 0 || w.IsIndestructible(v) || (w.CellCenter(c) - at).sqrMagnitude > r * r) continue;
                into.Add(c);
            }
        }

        static readonly List<Vector3Int> _chunkCells = new();

        static void TickChunks(double now, float dt)
        {
            if (ChunksS.Count == 0) return;
            var net = WorldNet.Instance;
            if (net != null) GatherShots(net, now);
            float R = SpellPlans.KnuckleChunkRadius;
            for (int i = ChunksS.Count - 1; i >= 0; i--)
            {
                if (i >= ChunksS.Count) continue;
                var c = ChunksS[i];
                float t = (float)(now - c.start);
                Vector3 p = c.from + c.vel * t + Vector3.down * (0.5f * SpellPlans.ChunkGravity * t * t);
                if (t > SpellPlans.KnuckleChunkLife || p.y < Practice.KillYAt(p) - 5f) { EndChunk(c, p, false); continue; }
                // an enemy projectile it meets: both gone
                bool stopped = false;
                ulong me = c.caster != null ? c.caster.NetworkObjectId : ulong.MaxValue;
                if (net != null)
                    foreach (var s in Shots)
                    {
                        if (s.owner == me || !ShotLive(s, now, out var at)) continue;
                        if (SegmentGap(c.last, p, at, at) > R + s.radius) continue;
                        StopShot(s, at);
                        EndChunk(c, p, false);
                        stopped = true;
                        break;
                    }
                if (stopped) continue;
                // the ground: a little of it broken where it lands
                Vector3 step = p - c.last;
                float dist = step.magnitude;
                if (dist > 1e-4f && Physics.SphereCast(c.last, R, step / dist, out var hit, dist, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore))
                {
                    EndChunk(c, hit.point, true);
                    continue;
                }
                c.last = p;
            }
        }

        static void EndChunk(ChunkState c, Vector3 at, bool breaks)
        {
            if (!ChunksS.Remove(c)) return;
            var w = VoxelWorld.Current;
            if (breaks && w != null) BallCells(w, at, SpellPlans.KnuckleChunkBreak, _chunkCells);
            else _chunkCells.Clear();
            WorldNet.ServerChunkEnd(c.id, at, new List<Vector3Int>(_chunkCells));
        }

        // ------------------------------------------------------------------ L.D.P.B.

        /// <summary>The caster's owner says the dive came down at <paramref name="point"/>: the back is broken.</summary>
        public static void LdpbSlam(PlayerController caster, Vector3 point)
        {
            var l = LdpbsS.Find(x => x.caster == caster);
            if (l == null) return;
            if (float.IsNaN(point.x + point.y + point.z) || (point - caster.FeetPosition).magnitude > 5f) point = caster.FeetPosition;
            var v = l.victim;
            Release(l, false);
            WorldNet.ServerStomp(point, 1f, new List<Vector3Int>());
            // a blast at the feet: everyone else close by is hurt, thrown and knocked down
            foreach (var o in Combatant.Registry.ToArray())
            {
                if (o == null || o == caster || o == v || !o.IsAlive || Folded(o) || Combatant.Allies(caster, o)) continue;
                Vector3 feet = o.FeetPosition, top = feet + Vector3.up * 1.9f * o.transform.localScale.y;
                if (SegmentGap(point, point, feet, top) > SpellPlans.LdpbBlast + 0.3f) continue;
                Vector3 away = o.transform.position - point;
                away.y = 0f;
                away = away.sqrMagnitude > 0.01f ? away.normalized : Vector3.zero;
                Hit(o, caster, SpellPlans.LdpbBlastDamage, o.transform.position, away * SpellPlans.LdpbBlastKnock + Vector3.up * SpellPlans.LdpbBlastKnockUp,
                    SpellPlans.LdpbBlastRagdoll, from: point);
            }
            if (v == null || !v.IsAlive) return;
            Vector3 aim = ViewDir(caster);
            aim.y = 0f;
            aim = aim.sqrMagnitude > 1e-4f ? aim.normalized : Quaternion.Euler(0f, caster.ViewYaw, 0f) * Vector3.forward;
            v.ServerPlace(caster.transform.position + Vector3.up * 0.4f + aim * 0.6f, v.ViewYaw);
            // the back broken: an arcane shield can take it, but it takes all of the shield
            float before = v.Health.Value;
            bool blocked = Hit(v, caster, SpellPlans.LdpbDamage, v.transform.position, aim * SpellPlans.LdpbThrow + Vector3.up * SpellPlans.LdpbThrowUp, SpellPlans.LdpbRagdoll, from: point)
                && v.IsAlive && v.Health.Value >= before - 0.01f;
            if (blocked) v.ServerBreakShield();
        }

        /// <summary>The caster's owner says they're at the top: the eyes glint (everyone sees).</summary>
        public static void LdpbGlint(PlayerController caster)
        {
            if (LdpbsS.Exists(x => x.caster == caster)) WorldNet.ServerGlint(caster.NetworkObjectId);
        }

        /// <summary>Let go of whoever was on the shoulders (<paramref name="drop"/>: knocked off, a little shove).</summary>
        static void Release(LdpbState l, bool drop)
        {
            LdpbsS.Remove(l);
            var v = l.victim;
            if (v == null || !v.IsSpawned) return;
            var st = v.Status.Value;
            st.CarryUntil = 0;
            st.CarryBy = 0;
            v.Status.Value = st;
            if (drop && v.IsAlive) v.ServerKnock(Vector3.up * 3f, 0.6f);
        }
    }
}
