using System.Collections.Generic;
using UnityEngine;

namespace SuddenMageEncounter
{
    /// <summary>
    /// Server-only spell logic: turns validated casts into world ops (<see cref="WorldNet"/>), flies thrown rocks,
    /// decides what they hit, and deals damage / knockback. Clients only ever see the results.
    /// </summary>
    public static partial class SpellServer
    {
        class PendingWall { public int id; public double mergeAt; }
        class PendingFold
        {
            public int id; public double crushAt; public Bounds crush; public PlayerController caster; public Vector3 along;
            public Vector3[] hinge, outward; public double swept;
            public readonly HashSet<Combatant> hit = new(); // struck by a closing slab already (once per cast)
        }
        /// <summary>A flying lump of ground: a thrown rock, or summoned ground blown off by Shove.</summary>
        class RockState
        {
            public int id; public PlayerController caster; public double start;
            public bool launched; public Vector3 lastPos; public double lastTime; public int wraps;
            public float damage = SpellPlans.RockDamage, radius = SpellPlans.RockRadius;
            public int envR4 = 7;
            public int lastGust;
            /// <summary>Never hits this body (the one stuck on the front of the chariot that knocked it loose).</summary>
            public Combatant ignore;
        }

        class GustState
        {
            public int id; public PlayerController caster; public Vector3 origin, dir; public double start; public readonly HashSet<Combatant> hit = new();
            public CardId card = CardId.Shove;
            public float life = SpellPlans.GustLife;                 // how long it blows (Tug: until it reaches the caster)
            public float knock = SpellPlans.GustKnockForward, up = SpellPlans.GustKnockUp, ragdoll = SpellPlans.GustRagdoll;
        }
        class TornadoState
        {
            public int id; public PlayerController caster; public Vector3 origin, dir; public double start;
            public readonly Dictionary<Combatant, double> captured = new(), lastLump = new();
            public readonly HashSet<Combatant> flung = new(); // thrown out already (never caught again by this one)
            public bool all; // sweeps up its caster too (Wheel of Fortune's)
            public double nextGouge;
        }
        class DashState { public PlayerController caster; public Vector3 dir; public double until; public readonly HashSet<Combatant> hit = new(); }
        class VolleyState { public int id; public PlayerController caster; public ulong target; public double start; public bool launched; public readonly HashSet<(int, int)> redirected = new(); }
        class BarrierState { public PlayerController caster; public double start; public readonly HashSet<Combatant> hit = new(); }
        class SiphonState { public PlayerController caster; public double start; public bool gold; /* Wheel of Fortune's 6 */ }

        static readonly List<PendingWall> Walls = new();
        static readonly List<PendingFold> Folds = new();
        static readonly List<RockState> Rocks = new();
        static readonly List<GustState> Gusts = new();
        static readonly List<TornadoState> Tornados = new();
        static readonly List<DashState> Dashes = new();
        static readonly List<VolleyState> Volleys = new();
        static readonly List<BarrierState> Barriers = new();
        static readonly List<SiphonState> Siphons = new();
        static readonly RaycastHit[] Hits = new RaycastHit[32];

        public static void Reset()
        {
            Walls.Clear();
            Folds.Clear();
            Rocks.Clear();
            Gusts.Clear();
            Tornados.Clear();
            Dashes.Clear();
            Volleys.Clear();
            Barriers.Clear();
            Siphons.Clear();
            ResetShields();
            ResetFlame();
            ResetWater();
            ResetArcane();
            ResetBlade();
            ResetWeapon();
            ResetForce();
            ResetTarot2();
            ResetGround();
            ResetArcana();
            ResetNecro();
            ResetBreath();
            ResetTarot3();
            ResetGuns();
            ResetBombs();
            ResetHex();
            ResetBotany();
            ResetGale();
            ResetArms();
            ResetTrue();
            ResetPantheon();
            ResetMeta();
            ResetHazards();
        }

        // ------------------------------------------------------------------ barriers

        static Vector3 BarrierCenter(BarrierState b) => b.caster.transform.position + Vector3.up * 0.1f;
        static bool BarrierActive(BarrierState b, double now) =>
            b.caster != null && b.caster.IsAlive && now >= b.start + SpellPlans.BarrierWindup && now <= b.start + SpellPlans.BarrierWindup + SpellPlans.BarrierTime;

        /// <summary>Is this combatant inside its own active barrier or bubble (immune to being thrown or crushed)?</summary>
        public static bool Shielded(Combatant c)
        {
            double now = WorldNet.Now;
            foreach (var b in Barriers) if (b.caster == c && BarrierActive(b, now)) return true;
            return Bubbled(c) || Invulnerable(c);
        }

        /// <summary>Is the point inside an active barrier that doesn't belong to <paramref name="owner"/>?</summary>
        static bool BarrierBlocks(ulong owner, Vector3 p, float pad)
        {
            double now = WorldNet.Now;
            foreach (var b in Barriers)
            {
                if (!BarrierActive(b, now) || b.caster.NetworkObjectId == owner) continue;
                float r = SpellPlans.BarrierRadius + pad;
                if ((p - BarrierCenter(b)).sqrMagnitude < r * r) return true;
            }
            return false;
        }

        /// <summary>Drops cells that would appear inside an active barrier.</summary>
        static void StripBarrierCells(List<Vector3Int> cells, List<ushort> values)
        {
            var w = VoxelWorld.Current;
            double now = WorldNet.Now;
            foreach (var b in Barriers)
            {
                if (!BarrierActive(b, now) && now > b.start + SpellPlans.BarrierWindup) continue;
                Vector3 c = BarrierCenter(b);
                float r2 = SpellPlans.BarrierRadius * SpellPlans.BarrierRadius;
                for (int i = cells.Count - 1; i >= 0; i--)
                    if ((w.CellCenter(cells[i]) - c).sqrMagnitude < r2) { cells.RemoveAt(i); values.RemoveAt(i); }
            }
        }

        static void TickBarriers(double now)
        {
            var w = VoxelWorld.Current;
            for (int i = Barriers.Count - 1; i >= 0; i--)
            {
                var b = Barriers[i];
                if (b.caster == null || now > b.start + SpellPlans.BarrierWindup + SpellPlans.BarrierTime) { Barriers.RemoveAt(i); continue; }
                if (!BarrierActive(b, now)) continue;
                Vector3 c = BarrierCenter(b);
                float r = SpellPlans.BarrierRadius;
                // summoned ground inside the bubble: vaporised
                if (w != null && w.SummonedCount > 0)
                    WorldNet.ServerVaporize(w.SummonedWhere(p => (p - c).sqrMagnitude < r * r));
                // anyone touching it gets thrown off
                foreach (var o in Combatant.Registry.ToArray())
                {
                    if (o == null || o == b.caster || !o.IsAlive || b.hit.Contains(o)) continue;
                    Vector3 d = o.transform.position - c;
                    if (d.magnitude > r + 0.45f) continue;
                    b.hit.Add(o);
                    Vector3 away = new Vector3(d.x, 0f, d.z).normalized;
                    if (away.sqrMagnitude < 0.01f) away = Vector3.forward;
                    Hit(o, b.caster, SpellPlans.BarrierDamage, o.transform.position, away * 12f + Vector3.up * 4f, 1f);
                }
            }
        }

        // ------------------------------------------------------------------ Shove

        static void TickGusts(double now)
        {
            var w = VoxelWorld.Current;
            for (int i = Gusts.Count - 1; i >= 0; i--)
            {
                var g = Gusts[i];
                if (now - g.start > g.life || g.caster == null) { Gusts.RemoveAt(i); continue; }
                Vector3 center = SpellPlans.GustCenter(g.origin, g.dir, g.start, now);
                Quaternion rot = Quaternion.LookRotation(g.dir);
                Quaternion inv = Quaternion.Inverse(rot);
                Vector3 h = SpellPlans.GustHalfSize;
                bool Inside(Vector3 p, float pad)
                {
                    Vector3 l = inv * (p - center);
                    return Mathf.Abs(l.x) <= h.x + pad && Mathf.Abs(l.y) <= h.y + pad && Mathf.Abs(l.z) <= h.z + pad;
                }

                // people: thrown, no damage
                foreach (var c in Combatant.Registry.ToArray())
                {
                    if (c == null || c == g.caster || !c.IsAlive || g.hit.Contains(c)) continue;
                    if (!Inside(c.transform.position, 0.45f) && !Inside(c.transform.position + Vector3.up * 0.7f, 0.45f)) continue;
                    g.hit.Add(c);
                    // (a Tug: stopped by a shield held out towards whoever is pulling)
                    Hit(c, g.caster, 0f, c.transform.position, g.dir * g.knock + Vector3.up * g.up, g.ragdoll,
                        from: g.card == CardId.Tug ? g.caster.transform.position : null, card: g.card);
                }

                // summoned ground: blown loose and sent flying
                if (w != null && w.SummonedCount > 0)
                {
                    for (int k = 0; k < 4; k++)
                    {
                        var cells = w.SummonedWhere(p => Inside(p, 0.1f));
                        if (cells.Count == 0) break;
                        var piece = w.SummonedPiece(cells[0], SpellPlans.PushMaxCells);
                        Vector3 pivot = Vector3.zero;
                        foreach (var pc in piece) pivot += w.CellCenter(pc.cell);
                        pivot /= piece.Count;
                        int id = WorldNet.ServerPushBody(g.caster.NetworkObjectId, piece, pivot, g.dir * SpellPlans.PushSpeed + Vector3.up * 3f);
                        if (id == 0) break;
                        float size = Mathf.Pow(piece.Count, 1f / 3f) * VoxelWorld.Size;
                        Rocks.Add(new RockState
                        {
                            id = id, caster = g.caster, start = now, launched = true, lastPos = pivot, lastTime = now,
                            damage = SpellPlans.LumpDamage(piece.Count), radius = Mathf.Clamp(size * 0.45f, 0.3f, 1.1f), envR4 = 8, lastGust = g.id,
                        });
                    }
                }

                // projectiles (anyone's, your own too): turned around
                var net = WorldNet.Instance;
                if (net == null) continue;
                foreach (var rock in Rocks)
                {
                    if (!rock.launched || rock.lastGust == g.id) continue;
                    if (!net.Rocks.TryGetValue(rock.id, out var fx)) continue;
                    Vector3 pos = WorldNet.RockPosition(fx, now);
                    if (!Inside(pos, rock.radius)) continue;
                    float speed = Mathf.Max(SpellPlans.RockSpeed * 0.8f, WorldNet.RockVelocity(fx, now).magnitude);
                    WorldNet.ServerRockLaunch(rock.id, pos, g.dir * speed + Vector3.up * 2f);
                    rock.caster = g.caster;
                    rock.lastGust = g.id;
                    rock.lastPos = pos;
                    rock.lastTime = now;
                }
                foreach (var v in Volleys)
                {
                    if (!net.Missiles.TryGetValue(v.id, out var mfx) || !mfx.launched) continue;
                    for (int m = 0; m < mfx.m.Length; m++)
                    {
                        var ms = mfx.m[m];
                        if (!ms.alive || v.redirected.Contains((g.id, m)) || !Inside(ms.pos, 0.2f)) continue;
                        v.redirected.Add((g.id, m));
                        WorldNet.ServerMissileRedirect(v.id, m, ms.pos, g.dir, g.caster.NetworkObjectId);
                    }
                }
                RedirectFireballs(g, now);
                RedirectStars(g, net, Inside);
                RedirectCoconuts(g, Inside);
                RedirectBombs(g, net, now, Inside);
            }
        }

        // ------------------------------------------------------------------ Tornado

        static readonly List<Combatant> _flingNow = new();

        static void TickTornados(WorldNet net, double now)
        {
            for (int i = Tornados.Count - 1; i >= 0; i--)
            {
                var t = Tornados[i];
                Vector3 b = SpellPlans.TornadoBase(t.origin, t.dir, t.start, now);
                if (now - t.start > SpellPlans.TornadoLife)
                {
                    // it blows itself out: everyone it carried is flung clear
                    foreach (var kv in t.captured)
                    {
                        var c = kv.Key;
                        if (c == null || !c.IsAlive || t.flung.Contains(c)) continue;
                        c.ServerCredit(t.caster);
                        c.ServerKnock(SpellPlans.TornadoFling(c.transform.position, b, t.dir), 1f);
                    }
                    Tornados.RemoveAt(i);
                    continue;
                }
                // tear up the ground under it as it goes (the rubble flies up and gets sucked into the funnel)
                var w = VoxelWorld.Current;
                if (w != null && now >= t.nextGouge && now - t.start > SpellPlans.TornadoForm * 0.4f)
                {
                    t.nextGouge = now + SpellPlans.TornadoGougeEvery;
                    Vector2 off = Random.insideUnitCircle * SpellPlans.TornadoRadius * 0.75f;
                    var c0 = w.CellOf(b + new Vector3(off.x, 0f, off.y));
                    int top = w.TopSolid(c0.x, c0.z, c0.y - 8, c0.y + 6);
                    if (top != int.MinValue)
                        WorldNet.ServerRemoveSphere(new Vector3Int(c0.x, top, c0.z), SpellPlans.TornadoGouge4, 2f, Vector3.up * 7f);
                }

                // sweep up anyone in its path
                foreach (var c in Combatant.Registry.ToArray())
                {
                    if (c == null || c == t.caster && !t.all || !c.IsAlive || t.captured.ContainsKey(c) || Shielded(c)) continue;
                    Vector3 rel = c.transform.position - b;
                    if (rel.y < -1.5f || rel.y > SpellPlans.TornadoHeight || new Vector2(rel.x, rel.z).magnitude > SpellPlans.TornadoRadius) continue;
                    if (ParryCatch(c, t.caster, c.transform.position)) continue; // Parry: not swept up
                    t.captured[c] = now;
                    t.lastLump[c] = now;
                    float phase = Mathf.Atan2(rel.z, rel.x);
                    // an arcane shield held towards it soaks up its damage first; they're still swept up and thrown
                    bool guard = Guards(c, t.caster, b + Vector3.up * 1f);
                    c.ServerApplyDamage(SpellPlans.TornadoDamage, t.caster != null ? t.caster.OwnerClientId : Combatant.NoAttacker, c.transform.position, Vector3.up, -1, 0f, DeathCause.Spell, guarded: guard, by: t.caster);
                    if (c.IsAlive) c.ServerCarry(t.origin, t.dir, t.start, now, phase);
                }
                // held a second at most, or held back by a wall (never dragged through one): flung out
                foreach (var kv in t.captured)
                {
                    var c = kv.Key;
                    if (c == null || !c.IsAlive || t.flung.Contains(c)) continue;
                    double held = now - kv.Value;
                    Vector3 path = SpellPlans.TornadoCarry(t.origin, t.dir, t.start, kv.Value, now, 0f);
                    // (the phase only turns it about the axis, so compare distance from the axis and height)
                    Vector3 rel = c.transform.position - b, want = path - b;
                    float off = Mathf.Abs(new Vector2(rel.x, rel.z).magnitude - new Vector2(want.x, want.z).magnitude) + Mathf.Abs(rel.y - want.y);
                    // the owner's position reaches us late, and the tornado moves on meanwhile: some slack
                    if (held < SpellPlans.TornadoHold && (held < 0.25 || off < SpellPlans.TornadoSlip + 1.5f)) continue;
                    _flingNow.Add(c);
                }
                foreach (var c in _flingNow)
                {
                    t.flung.Add(c);
                    c.ServerCredit(t.caster);
                    c.ServerKnock(SpellPlans.TornadoFling(c.transform.position, b, t.dir), 1f);
                }
                _flingNow.Clear();
                // rubble spinning in it keeps hitting the people it carries
                int lump = net.Tornados.TryGetValue(t.id, out var fx) && fx.view != null ? fx.view.CarriedMaxCells : 0;
                if (lump > 0)
                    foreach (var c in new List<Combatant>(t.captured.Keys))
                    {
                        if (c == null || !c.IsAlive || t.flung.Contains(c) || now - t.lastLump[c] < 1.0) continue;
                        t.lastLump[c] = now;
                        c.ServerApplyDamage(SpellPlans.LumpDamage(lump), t.caster != null ? t.caster.OwnerClientId : Combatant.NoAttacker, c.transform.position, Vector3.up, -1, 0f, DeathCause.Spell);
                    }
            }
        }

        // ------------------------------------------------------------------ Nomadic Dash

        static void TickDashes(double now)
        {
            for (int i = Dashes.Count - 1; i >= 0; i--)
            {
                var d = Dashes[i];
                if (d.caster == null || !d.caster.IsAlive || now > d.until) { Dashes.RemoveAt(i); continue; }
                foreach (var c in Combatant.Registry.ToArray())
                {
                    if (c == null || c == d.caster || !c.IsAlive || d.hit.Contains(c)) continue;
                    if ((c.transform.position - d.caster.transform.position).magnitude > 1.4f) continue;
                    d.hit.Add(c);
                    Hit(c, d.caster, 0f, c.transform.position, d.dir * SpellPlans.DashKnockForward + Vector3.up * SpellPlans.DashKnockUp, 1f, from: d.caster.transform.position, card: CardId.NomadicDash);
                }
            }
        }

        // ------------------------------------------------------------------ Mana Missiles

        static void TickVolleys(WorldNet net, double now)
        {
            for (int i = Volleys.Count - 1; i >= 0; i--)
            {
                var v = Volleys[i];
                if (!net.Missiles.TryGetValue(v.id, out var fx)) { Volleys.RemoveAt(i); continue; }
                if (!v.launched)
                {
                    if (v.caster == null || !v.caster.IsAlive) { Volleys.RemoveAt(i); continue; } // the orb fizzles with its caster
                    if (now < v.start + SpellPlans.MissileCharge) continue;
                    v.launched = true;
                    Vector3 origin = SpellVisuals.RightHand(v.caster) + v.caster.transform.forward * 0.15f;
                    var target = WorldNet.FindCombatant(v.target);
                    Vector3 to = target != null ? (target.transform.position + Vector3.up * 0.3f - origin) : v.caster.transform.forward;
                    to = to.sqrMagnitude > 1e-4f ? to.normalized : Vector3.forward;
                    // burst out evenly round the compass from a random start (each nudged, tilted up a little),
                    // so they never bunch up and each swings in on the target from its own side
                    var dirs = new Vector3[SpellPlans.MissileCount];
                    float start = Random.Range(0f, 360f);
                    for (int k = 0; k < dirs.Length; k++)
                    {
                        float heading = start + 360f * k / dirs.Length + Random.Range(-SpellPlans.MissileScatterJitter, SpellPlans.MissileScatterJitter);
                        float lift = Random.Range(0f, SpellPlans.MissileScatterLift);
                        dirs[k] = Quaternion.Euler(-lift, heading, 0f) * Vector3.forward;
                    }
                    WorldNet.ServerMissileLaunch(v.id, origin, dirs);
                    continue;
                }
                bool any = false;
                for (int m = 0; m < fx.m.Length; m++)
                {
                    var ms = fx.m[m];
                    if (!ms.alive) continue;
                    any = true;
                    if (BarrierBlocks(ms.owner, ms.pos, SpellPlans.MissileRadius))
                    {
                        ms.alive = false;
                        WorldNet.ServerMissileImpact(v.id, m, ms.pos, default, 0, true);
                        continue;
                    }
                    if (MissileThroughPortal(v.id, m, ms)) continue;
                    var bubble = BubbleBlocking(ms.owner, ms.pos, SpellPlans.MissileRadius);
                    if (bubble != null)
                    {
                        ms.alive = false;
                        HurtBubble(bubble, SpellPlans.MissileDamage, ms.pos);
                        WorldNet.ServerMissileImpact(v.id, m, ms.pos, default, 0, false);
                        continue;
                    }
                    if (ms.age > SpellPlans.MissileLife)
                    {
                        ms.alive = false;
                        WorldNet.ServerMissileImpact(v.id, m, ms.pos, default, 0, false);
                        continue;
                    }
                    Vector3 step = ms.pos - ms.prev;
                    float dist = step.magnitude;
                    if (dist < 1e-5f) continue;
                    if (!SweepMissile(ms, ms.prev, step / dist, dist, out var hit, out var victim)) continue;
                    ms.alive = false;
                    if (victim != null)
                    {
                        var attacker = WorldNet.FindCaster(ms.owner);
                        Hit(victim, attacker, SpellPlans.MissileDamage, hit.point, ms.dir * 6f + Vector3.up * 3f, 0.6f, from: hit.point - ms.dir);
                    }
                    // a tiny explosion: blows out whatever voxels are right there (a person's feet, a wall, the floor)
                    var w = VoxelWorld.Current;
                    Vector3 into = victim != null ? hit.point : hit.point - hit.normal * 0.1f;
                    WorldNet.ServerMissileImpact(v.id, m, hit.point, w != null ? w.CellOf(into) : default, w != null ? SpellPlans.MissileBlast4 : 0, false);
                }
                if (!any) Volleys.RemoveAt(i);
            }
        }

        static bool SweepMissile(WorldNet.Missile ms, Vector3 from, Vector3 dir, float dist, out RaycastHit best, out Combatant victim)
        {
            best = default;
            victim = null;
            int mask = Layers.EnvironmentMask | (1 << Layers.Hitbox);
            int n = Physics.SphereCastNonAlloc(from, SpellPlans.MissileRadius, dir, Hits, dist, mask, QueryTriggerInteraction.Collide);
            float bestDist = float.MaxValue;
            bool found = false;
            for (int k = 0; k < n; k++)
            {
                var h = Hits[k];
                if (h.collider == null) continue;
                Combatant owner = null;
                if (h.collider.isTrigger)
                {
                    var hb = h.collider.GetComponent<Hitbox>();
                    if (hb == null || hb.Owner == null || !hb.Owner.IsAlive || hb.Owner.NetworkObjectId == ms.owner || Folded(hb.Owner)) continue;
                    owner = hb.Owner;
                }
                float d = h.distance;
                if (d <= 0f && h.point == Vector3.zero) h.point = from;
                if (d < bestDist) { bestDist = d; best = h; victim = owner; found = true; }
            }
            return found;
        }

        // ------------------------------------------------------------------ Mana Siphon

        static void TickSiphons(double now)
        {
            for (int i = Siphons.Count - 1; i >= 0; i--)
            {
                if (i >= Siphons.Count) continue; // (someone struck by the last one was charging too)
                var s = Siphons[i];
                var me = s.caster;
                float t = (float)(now - s.start);
                if (me == null || !me.IsAlive || t > SpellPlans.SiphonTime) { Siphons.RemoveAt(i); continue; }
                if (t < SpellPlans.SiphonArm) continue;
                // the way the charge is actually going (it steers behind the mouse), else where they're looking
                Vector3 vel = me.ViewVelocity;
                vel.y = 0f;
                Vector3 fwd = vel.magnitude > 5f ? vel.normalized : Quaternion.Euler(0, me.ViewYaw, 0) * Vector3.forward;
                Vector3 right = new(fwd.z, 0f, -fwd.x);
                // a wide slab in front: from just behind the chest out to the reach, wider than it is deep
                var struck = new List<Combatant>();
                foreach (var o in Combatant.Registry)
                {
                    if (o == null || o == me || !o.IsAlive) continue;
                    Vector3 rel = o.transform.position - me.transform.position;
                    float along = Vector3.Dot(rel, fwd);
                    if (along < -0.4f || along > SpellPlans.SiphonReach) continue;
                    if (Mathf.Abs(Vector3.Dot(rel, right)) > SpellPlans.SiphonHalfWidth || Mathf.Abs(rel.y) > SpellPlans.SiphonHalfHeight) continue;
                    struck.Add(o);
                }
                if (struck.Count == 0) continue;
                if (s.gold)
                {
                    // the golden one: no mana taken, thrown as hard as anything can be
                    foreach (var o in struck)
                    {
                        Vector3 off = o.transform.position - me.transform.position;
                        off.y = 0f;
                        off = off.sqrMagnitude > 0.01f ? off.normalized : fwd;
                        Hit(o, me, SpellPlans.GoldDamage, o.transform.position, off * SpellPlans.GoldKnock + Vector3.up * SpellPlans.GoldKnockUp, SpellPlans.GoldRagdoll);
                        WorldNet.ServerWheelBlast(3, o.transform.position + Vector3.up * 0.3f, 0f);
                    }
                    var gst = me.Status.Value;
                    gst.GoldUntil = now + SpellPlans.GoldAfter;
                    me.Status.Value = gst;
                    me.ServerSiphonPunched();
                    Siphons.Remove(s);
                    continue;
                }

                // the punch lands
                float gained = 0f;
                foreach (var o in struck)
                {
                    if (o is PlayerController victim && !Invulnerable(victim))
                    {
                        float m = victim.ManaNow;
                        float take = Mathf.Min(SpellPlans.SiphonDrain, m);
                        victim.Mana.Value = victim.Mana.Value.With(now, m - take);
                        gained += take;
                    }
                    else if (o is TestDummy dummy) gained += dummy.ServerDrainMana(SpellPlans.SiphonDrain); // refills to 5 on its own
                    Vector3 away = o.transform.position - me.transform.position;
                    away.y = 0f;
                    away = away.sqrMagnitude > 0.01f ? away.normalized : fwd;
                    Hit(o, me, SpellPlans.SiphonDamage, o.transform.position, away * 11f + Vector3.up * 7f, 1f);
                }
                if (gained > 0f) me.Mana.Value = me.Mana.Value.With(now, Mathf.Min(me.Mana.Value.Limit, me.ManaNow + gained));
                me.ServerSiphonPunched();
                Siphons.Remove(s);
            }
        }

        // ================================================================== Flame cards, Judgment, Platform

        class FireballState
        {
            public int id; public Combatant caster; public double start; public bool launched; public Vector3 lastPos; public int lastGust, wraps;
            /// <summary>Necromatic Blast's ball: flies (and is turned, caught, blocked, sent through portals) as a fireball, but isn't fire.</summary>
            public bool necro;
            /// <summary>A map hazard's meteor: a big fireball nobody threw (SpellServer.Hazards).</summary>
            public bool meteor;
            /// <summary>A meteor's size (and its blast's), against an ordinary one's.</summary>
            public float size = 1f;
            public float Radius => meteor ? SpellPlans.MeteorRadius * size : necro ? SpellPlans.NecroRadius : SpellPlans.FireballRadius;
            public float Charge => necro ? SpellPlans.NecroCharge : SpellPlans.FireballCharge;
            public float Speed => necro ? SpellPlans.NecroSpeed : meteor ? SpellPlans.MeteorSpeed : SpellPlans.FireballSpeed;
            public float Range => necro ? Cards.MaxRange : meteor ? 120f : SpellPlans.FireballRange;
        }
        class HellfireState
        {
            public int id; public PlayerController caster; public double start;
            public readonly List<Vector3> points = new();
            public double riseAt = -1;
            public readonly HashSet<Combatant> hit = new();
            public readonly HashSet<int> lit = new();
        }
        class EscapeState { public PlayerController caster; public double at; public float held, yaw; public Vector3 spot; }
        class JudgmentState
        {
            public int id; public byte kind; public PlayerController caster; public Vector3 center; public double start, nextLayer;
            public readonly Dictionary<Combatant, float> owed = new();
            public bool loose;  // Wheel of Fortune's: nobody's casting it (knocking them down doesn't stop it)
            public bool slammed; // Judgement's
        }

        static readonly List<FireballState> FireballsS = new();
        static readonly List<HellfireState> HellfiresS = new();
        static readonly List<EscapeState> Escapes = new();
        static readonly List<JudgmentState> JudgmentsS = new();
        static readonly HashSet<int> FlamingRocks = new();

        static void ResetFlame()
        {
            FireballsS.Clear();
            HellfiresS.Clear();
            Escapes.Clear();
            JudgmentsS.Clear();
            FlamingRocks.Clear();
            ResetTarot();
        }

        static void TickFlame(WorldNet net, double now, float dt)
        {
            foreach (var c in Combatant.Registry.ToArray()) if (c != null) c.ServerTickBurn(now, dt);
            TickFireballs(net, now);
            TickHellfires(now);
            TickEscapes(now);
            TickJudgments(now, dt);
            TickTarot(now);
        }

        // ---------------- burn helper ----------------

        /// <param name="from">Where it comes from: the arcane shield takes it (all at once) if it's held out that way.</param>
        /// <param name="striker">Whose body did it, if not the attacker's own (an attack dummy's fireball).</param>
        static void Burn(Combatant c, PlayerController attacker, Vector3? from = null, Combatant striker = null)
        {
            // Parry: the fire's first touch is a blow like any other (turned aside: not set alight; the hit itself is then deflected)
            if (ParryCatch(c, striker != null ? striker : attacker, c.transform.position)) return;
            float share = from.HasValue ? ShieldBurn(c, attacker, striker != null ? striker : attacker, from.Value) : 1f;
            if (share > 0f) c.ServerBurn(attacker != null ? attacker.OwnerClientId : Combatant.NoAttacker, share);
        }

        /// <summary>Blows out a crater (rubble flung up), then blackens what's left round it.</summary>
        static void Scorch(Vector3 point, int crater4, int singe4, float push)
        {
            MeltIceNear(point, singe4 / 16f + SpellPlans.IceMeltReach); // ice near the blast crumbles
            var w = VoxelWorld.Current;
            if (w == null) return;
            var cell = w.CellOf(point);
            if (crater4 > 0)
            {
                // scorch the whole crater first, so the rubble it throws out flies black too
                WorldNet.ServerSinge(cell, crater4 + 2, true);
                WorldNet.ServerRemoveSphere(cell, crater4, push, Vector3.up * 6f);
            }
            if (singe4 > 0) WorldNet.ServerSinge(cell, singe4);
        }

        // ---------------- Ball of Flame ----------------

        /// <summary>The caster's owner says "throw it now" (aimed along <paramref name="dir"/>).</summary>
        public static void LaunchFireball(PlayerController caster, int id, Vector3 dir)
        {
            var f = FireballsS.Find(x => x.id == id);
            if (f == null || f.launched || f.caster != caster) return;
            if (WorldNet.Now < f.start + f.Charge - 0.1) return;
            DoLaunchFireball(f, dir);
        }

        static void DoLaunchFireball(FireballState f, Vector3 dir)
        {
            var net = WorldNet.Instance;
            if (net == null || !net.Fireballs.TryGetValue(f.id, out var fx)) return;
            if (dir.sqrMagnitude < 1e-4f) dir = Vector3.forward;
            Vector3 origin = WorldNet.FireballPosition(fx, WorldNet.Now);
            WorldNet.ServerFireballLaunch(f.id, origin, dir.normalized * f.Speed, f.caster.NetworkObjectId);
            f.launched = true;
            f.lastPos = origin;
        }

        /// <summary>An attack dummy starts a Ball of Flame.</summary>
        public static void DummyFireball(TestDummy dummy)
        {
            int id = WorldNet.ServerFireball(dummy.NetworkObjectId);
            if (id != 0) FireballsS.Add(new FireballState { id = id, caster = dummy, start = WorldNet.Now });
        }

        /// <summary>
        /// From the ball over its hand to whatever is straight ahead of its chest (as a player's goes to what's under the
        /// centre dot), so it doesn't pass over the head of someone standing in front of it.
        /// </summary>
        static Vector3 DummyAim(TestDummy dummy, Vector3 ball)
        {
            Vector3 fwd = Quaternion.Euler(0f, dummy.ViewYaw, 0f) * Vector3.forward, chest = dummy.transform.position + Vector3.up * 0.3f;
            float far = SpellPlans.FireballRange;
            if (SweepBall(dummy.NetworkObjectId, chest, fwd, far, 0.4f, out var hit, out _, false)) far = Mathf.Max(1f, hit.distance + 0.4f);
            return chest + fwd * far - ball;
        }

        static void TickFireballs(WorldNet net, double now)
        {
            for (int i = FireballsS.Count - 1; i >= 0; i--)
            {
                var f = FireballsS[i];
                if (!net.Fireballs.TryGetValue(f.id, out var fx)) { FireballsS.RemoveAt(i); continue; }
                if (!f.launched)
                {
                    var dummy = f.caster as TestDummy; // (an attack dummy: thrown straight ahead the moment it's ready)
                    if (f.caster == null || !f.caster.IsAlive || dummy != null && !dummy.CanThrow)
                    {
                        WorldNet.ServerFireballEnd(f.id, WorldNet.FireballPosition(fx, now), true);
                        FireballsS.RemoveAt(i);
                        continue;
                    }
                    // the owner never threw it: it goes where they're facing
                    if (now > f.start + f.Charge + (dummy != null ? 0f : 0.4f))
                        DoLaunchFireball(f, dummy != null ? DummyAim(dummy, WorldNet.FireballPosition(fx, now)) : Quaternion.Euler(f.caster.ViewPitch, f.caster.ViewYaw, 0) * Vector3.forward);
                    continue;
                }
                Vector3 pos = WorldNet.FireballPosition(fx, now);
                // through a linked portal: it carries on out of the other one
                if (FireballThroughPortal(f, fx, pos)) continue;
                // water puts it out (the water isn't harmed)
                if (f.necro)
                {
                    // (not fire: only a bubble stops it)
                    var bubble = BubbleBlocking(fx.owner, pos, f.Radius);
                    if (bubble != null)
                    {
                        HurtBubble(bubble, SpellPlans.NecroDamage, pos);
                        WorldNet.ServerFireballEnd(f.id, pos, false);
                        FireballsS.RemoveAt(i);
                        continue;
                    }
                }
                else if (WaterAlong(f.lastPos, pos, f.Radius, out var wet))
                {
                    WorldNet.ServerFireballEnd(f.id, wet, false);
                    WorldNet.ServerQuench(wet, 1f);
                    FireballsS.RemoveAt(i);
                    continue;
                }
                if (f.meteor && LavaFlood.InAny(pos, f.Radius))
                {
                    ExplodeFireball(f, fx, pos, null);
                    FireballsS.RemoveAt(i);
                    continue;
                }
                if (BarrierBlocks(fx.owner, pos, f.Radius))
                {
                    WorldNet.ServerFireballEnd(f.id, pos, true);
                    FireballsS.RemoveAt(i);
                    continue;
                }
                Vector3 step = pos - f.lastPos;
                float dist = step.magnitude;
                if (dist > 1e-4f && SweepBall(fx.owner, f.lastPos, step / dist, dist, f.Radius, out var hit, out var victim))
                {
                    ExplodeFireball(f, fx, hit.point - (step / dist) * 0.05f, victim);
                    FireballsS.RemoveAt(i);
                    continue;
                }
                f.lastPos = pos;
                if ((pos - fx.origin).magnitude > f.Range || now - fx.launchTime > (f.meteor ? 5.0 : 3.0))
                {
                    if (f.necro) { WorldNet.ServerFireballEnd(f.id, pos, false); FireballsS.RemoveAt(i); continue; } // it just comes apart
                    ExplodeFireball(f, fx, pos, null); // out of range: goes off in the air
                    FireballsS.RemoveAt(i);
                }
            }
        }

        static void ExplodeFireball(FireballState f, WorldNet.FireballFx fx, Vector3 point, Combatant direct)
        {
            if (f.necro) { LandNecro(f, fx, point, direct); return; }
            if (f.meteor) { LandMeteor(f, fx, point); return; }
            var owner = WorldNet.FindCaster(fx.owner);
            Combatant thrower = owner != null ? owner : WorldNet.FindCombatant(fx.owner); // (an attack dummy)
            Vector3 behind = point - fx.velocity.normalized; // (whoever it hits: the way it came, not where on them it burst)
            if (direct != null && direct.IsAlive
                && direct.ServerApplyDamage(SpellPlans.FireballHitDamage, owner != null ? owner.OwnerClientId : Combatant.NoAttacker, point, fx.velocity.normalized, -1, 17f, DeathCause.Spell, // killed by it: thrown like the blast would have
                    guarded: Guards(direct, thrower, behind), by: thrower)) Rebuke(thrower, direct);
            // the blast: everyone close (the thrower too) is set alight and thrown hard
            foreach (var c in Combatant.Registry.ToArray())
            {
                if (c == null || !c.IsAlive || Shielded(c)) continue;
                Vector3 d = c.transform.position - point;
                if (d.magnitude > SpellPlans.FireballBlast + 0.5f) continue;
                Vector3 from = c == direct ? behind : point;
                Burn(c, owner, from, thrower);
                Vector3 away = d.sqrMagnitude > 0.01f ? d.normalized : Vector3.up;
                Hit(c, owner, 0f, c.transform.position, away * 15f + Vector3.up * 8f, 1.2f, from: from, card: CardId.BallOfFlame, striker: thrower);
            }
            Scorch(point, SpellPlans.FireballCrater4, SpellPlans.FireballSinge4, 9f);
            WorldNet.ServerFlameBurst(point, 1.2f);
            FlameSetsOff(point, SpellPlans.FireballBlast);
            WorldNet.ServerFireballEnd(f.id, point, false);
        }

        /// <summary>A ball sweep against the world and bodies (not <paramref name="owner"/>'s).</summary>
        static bool SweepBall(ulong owner, Vector3 from, Vector3 dir, float dist, float radius, out RaycastHit best, out Combatant victim, bool shot = true)
        {
            best = default;
            victim = null;
            if (shot) ShotPastFlowers(owner, from, from + dir * dist, radius); // (a set-down Sunflower it goes through wilts)
            int mask = Layers.EnvironmentMask | (1 << Layers.Hitbox);
            int n = Physics.SphereCastNonAlloc(from, radius, dir, Hits, dist, mask, QueryTriggerInteraction.Collide);
            float bestDist = float.MaxValue;
            bool found = false;
            for (int k = 0; k < n; k++)
            {
                var h = Hits[k];
                if (h.collider == null) continue;
                Combatant who = null;
                if (h.collider.isTrigger)
                {
                    var hb = h.collider.GetComponent<Hitbox>();
                    if (hb == null || hb.Owner == null || !hb.Owner.IsAlive || hb.Owner.NetworkObjectId == owner || Folded(hb.Owner)) continue;
                    who = hb.Owner;
                }
                if (h.distance <= 0f && h.point == Vector3.zero) h.point = from;
                if (h.distance < bestDist) { bestDist = h.distance; best = h; victim = who; found = true; }
            }
            return found;
        }

        // ---------------- Hellfire Wall ----------------

        /// <summary>The caster's owner extends the line along the ground.</summary>
        public static void HellfirePoint(PlayerController caster, int id, Vector3 p)
        {
            var h = HellfiresS.Find(x => x.id == id);
            if (h == null || h.caster != caster || h.riseAt >= 0) return;
            if (WorldNet.Now > h.start + SpellPlans.HellfireDraw + 0.4) return;
            Vector3 last = h.points.Count > 0 ? h.points[^1] : caster.FeetPosition;
            if ((p - last).magnitude > 6f || (p - caster.FeetPosition).magnitude > SpellPlans.HellfireLineSpeed * SpellPlans.HellfireDraw + 6f) return;
            h.points.Add(p);
            WorldNet.ServerHellfirePoint(id, p);
        }

        static void TickHellfires(double now)
        {
            var net = WorldNet.Instance;
            for (int i = HellfiresS.Count - 1; i >= 0; i--)
            {
                var h = HellfiresS[i];
                if (h.riseAt < 0)
                {
                    if (now >= h.start + SpellPlans.HellfireDraw + 0.05)
                    {
                        if (h.points.Count < 2) { HellfiresS.RemoveAt(i); continue; }
                        h.riseAt = now;
                        WorldNet.ServerHellfireRise(h.id);
                    }
                    continue;
                }
                float t = (float)(now - h.riseAt);
                if (t > SpellPlans.HellfireRise + SpellPlans.HellfireStand) { HellfiresS.RemoveAt(i); continue; }
                float lit = Mathf.Clamp01(t / SpellPlans.HellfireRise); // how far along the wall has risen
                // touching water anywhere puts the whole wall out
                if (WallInWater(h, lit))
                {
                    HellfiresS.RemoveAt(i);
                    WorldNet.ServerHellfireQuench(h.id);
                    continue;
                }
                // anyone stepping in: 15 now and a burn (no ragdoll), once per wall
                foreach (var c in Combatant.Registry.ToArray())
                {
                    if (c == null || !c.IsAlive || h.hit.Contains(c) || Shielded(c)) continue;
                    if (!InWall(h, c.FeetPosition, lit, 0.4f)) continue;
                    h.hit.Add(c);
                    Vector3 from = WallSide(h, c);
                    Hit(c, h.caster, SpellPlans.HellfireDamage, c.transform.position, Vector3.zero, 0f, from: from);
                    for (int b = 0; b < SpellPlans.HellfireBurns; b++) Burn(c, h.caster, from);
                }
                // flying ground going through it catches fire
                if (net == null) continue;
                foreach (var rock in Rocks)
                {
                    if (!rock.launched || FlamingRocks.Contains(rock.id) || !net.Rocks.TryGetValue(rock.id, out var fx)) continue;
                    Vector3 p = WorldNet.RockPosition(fx, now);
                    if (!InWall(h, p + Vector3.down * 0.5f, lit, rock.radius)) continue;
                    FlamingRocks.Add(rock.id);
                    WorldNet.ServerRockIgnite(rock.id);
                }
            }
        }

        /// <summary>Which side of someone a hellfire wall is on (they're walking into it; or the nearest of it).</summary>
        static Vector3 WallSide(HellfireState h, Combatant c)
        {
            Vector3 p = c.transform.position, v = c.ViewVelocity;
            v.y = 0f;
            if (v.magnitude > 1.5f) return p + v.normalized * 2f;
            Vector3 best = p + ViewDir(c);
            float near = float.MaxValue;
            for (int k = 1; k < h.points.Count; k++)
            {
                Vector3 a = h.points[k - 1], ab = h.points[k] - a;
                Vector3 on = a + ab * (ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude) : 0f);
                on.y = p.y;
                float d = (on - p).sqrMagnitude;
                if (d < near && d > 0.01f) { near = d; best = on; }
            }
            return best;
        }

        /// <summary>Is a point (feet) inside the risen part of a hellfire wall?</summary>
        static bool InWall(HellfireState h, Vector3 feet, float lit, float pad)
        {
            float total = 0f;
            for (int k = 1; k < h.points.Count; k++) total += Vector3.Distance(h.points[k - 1], h.points[k]);
            float along = 0f;
            for (int k = 1; k < h.points.Count; k++)
            {
                Vector3 a = h.points[k - 1], b = h.points[k];
                float seg = Vector3.Distance(a, b);
                if (total > 0f && along / total > lit) break;
                along += seg;
                Vector2 a2 = new(a.x, a.z), b2 = new(b.x, b.z), p2 = new(feet.x, feet.z);
                Vector2 ab = b2 - a2;
                float u = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector2.Dot(p2 - a2, ab) / ab.sqrMagnitude) : 0f;
                if ((p2 - (a2 + ab * u)).magnitude > SpellPlans.HellfireThick * 0.5f + pad) continue;
                float ground = Mathf.Lerp(a.y, b.y, u);
                if (feet.y > ground - 0.6f && feet.y < ground + SpellPlans.HellfireHeight) return true;
            }
            return false;
        }

        // ---------------- Explosive Escape ----------------

        static void TickEscapes(double now)
        {
            for (int i = Escapes.Count - 1; i >= 0; i--)
            {
                var e = Escapes[i];
                if (now < e.at) continue;
                Escapes.RemoveAt(i);
                var me = e.caster;
                if (me == null || !me.IsAlive) continue;
                Vector3 fwd = Quaternion.Euler(0, e.yaw, 0) * Vector3.forward;
                Vector3 point = e.spot;
                float size = SpellPlans.EscapeSize(e.held), blast = SpellPlans.EscapeBlast * size;
                // set off in water: it fizzles out in a puff of steam
                if (InWater(point, 0.4f))
                {
                    WorldNet.ServerQuench(point, 1.2f * size);
                    continue;
                }
                foreach (var c in Combatant.Registry.ToArray())
                {
                    if (c == null || c == me || !c.IsAlive || Shielded(c)) continue;
                    Vector3 d = c.transform.position - point;
                    // any part of the body inside the blast (exactly as big as it's drawn, and as the outline showed)
                    Vector3 feet = c.FeetPosition, ab = Vector3.up * 1.9f * c.transform.localScale.y;
                    float u = Mathf.Clamp01(Vector3.Dot(point - feet, ab) / ab.sqrMagnitude);
                    if ((point - (feet + ab * u)).magnitude > blast) continue;
                    // charged: more burns at once (1, 2 from a second, 3 at full), and thrown harder
                    int burns = SpellPlans.EscapeBurns(e.held);
                    for (int b = 0; b < burns; b++) Burn(c, me, me.transform.position);
                    float k = SpellPlans.EscapeHitScale(e.held);
                    Vector3 away = new Vector3(d.x, 0f, d.z).sqrMagnitude > 0.01f ? new Vector3(d.x, 0f, d.z).normalized : fwd;
                    Hit(c, me, 0f, c.transform.position, (away * SpellPlans.EscapeHitKnock + Vector3.up * SpellPlans.EscapeHitKnockUp) * k,
                        SpellPlans.EscapeHitRagdoll * Mathf.Lerp(1f, 1.5f, k - 1f), from: me.transform.position, card: CardId.ExplosiveEscape);
                }
                // the ground in front is blasted out and flung, and scorched round it
                Scorch(SpellPlans.EscapeCraterCentre(point), Mathf.RoundToInt(SpellPlans.EscapeCrater4 * size), Mathf.RoundToInt(SpellPlans.EscapeSinge4 * size), 10f);
                WorldNet.ServerFlameBurst(point, blast / SpellPlans.FlameBurstReach); // (its tongues reach exactly the blast's edge)
                FlameSetsOff(point, blast);
            }
        }

        // ---------------- Arcane Judgment, Judgement ----------------

        /// <summary>A circle (Arcane Judgment's, or Judgement's own: smaller, mahogany) starts being written.</summary>
        static bool CastJudgment(PlayerController caster, byte kind, Vector3 center, double now)
        {
            int id = WorldNet.ServerJudgment(caster.NetworkObjectId, center, kind);
            JudgmentsS.Add(new JudgmentState { id = id, kind = kind, caster = caster, center = center, start = now, nextLayer = now + SpellPlans.JudgmentStartOf(kind) });
            return true;
        }

        /// <summary>One of Wheel of Fortune's Arcane Judgments.</summary>
        static void LooseJudgment(PlayerController by, Vector3 center, double now)
        {
            int id = WorldNet.ServerJudgment(ulong.MaxValue, center, SpellPlans.ArcaneCircle);
            JudgmentsS.Add(new JudgmentState { id = id, caster = by, center = center, start = now, loose = true, nextLayer = now + SpellPlans.JudgmentStartOf(SpellPlans.ArcaneCircle) });
        }

        /// <summary>
        /// Judgement's circle is written: everything from 5 m over it to 0.5 m under it comes down. Every breakable voxel goes;
        /// everyone in it (its caster too) takes 25 and is slammed into the floor.
        /// </summary>
        static void SlamJudgement(JudgmentState j)
        {
            var w = VoxelWorld.Current;
            if (w != null) WorldNet.ServerJudgementSlam(w.CellOf(j.center + Vector3.down * 0.1f));
            foreach (var o in Combatant.Registry.ToArray())
            {
                if (o == null || !o.IsAlive || Folded(o) || Shielded(o)) continue;
                Vector3 d = o.transform.position - j.center;
                if (d.y < -SpellPlans.TarotJudgmentDown || d.y > SpellPlans.TarotJudgmentUp + 0.6f || new Vector2(d.x, d.z).magnitude > SpellPlans.TarotJudgmentRadius + 0.2f) continue;
                Hit(o, j.caster, SpellPlans.TarotJudgmentDamage, o.transform.position, Vector3.down * SpellPlans.TarotJudgmentSlam, SpellPlans.TarotJudgmentRagdoll);
            }
        }

        static void TickJudgments(double now, float dt)
        {
            var w = VoxelWorld.Current;
            for (int i = JudgmentsS.Count - 1; i >= 0; i--)
            {
                if (i >= JudgmentsS.Count) continue; // (someone caught in the last one was writing their own)
                var j = JudgmentsS[i];
                float t = (float)(now - j.start);
                if (j.kind == SpellPlans.TarotCircle && !j.slammed && t >= SpellPlans.JudgmentStartOf(j.kind))
                {
                    j.slammed = true;
                    SlamJudgement(j);
                }
                if (t > SpellPlans.JudgmentEndOf(j.kind)) { JudgmentsS.Remove(j); continue; }
                if (j.kind == SpellPlans.TarotCircle) continue;
                if (t < SpellPlans.JudgmentStartOf(j.kind)) continue;
                float radius = SpellPlans.JudgmentRadiusOf(j.kind);
                Vector3 center = j.center;
                // the beam eats down through the ground, a layer at a time
                if (w != null && now >= j.nextLayer)
                {
                    var c = w.CellOf(center);
                    int r = Mathf.RoundToInt(radius / VoxelWorld.Size);
                    j.nextLayer += SpellPlans.JudgmentLayerEvery;
                    WorldNet.ServerJudgmentErase(c, r, c.y - 80, c.y + 160);
                }
                // anyone in the beam, at any height: 50 a second (no ragdoll)
                foreach (var o in Combatant.Registry.ToArray())
                {
                    if (o == null || !o.IsAlive) continue;
                    Vector3 d = o.transform.position - center;
                    if (new Vector2(d.x, d.z).magnitude > radius) continue;
                    j.owed.TryGetValue(o, out float owed);
                    owed += SpellPlans.JudgmentDps * dt;
                    if (owed >= 5f)
                    {
                        o.ServerApplyDamage(owed, j.caster != null ? j.caster.OwnerClientId : Combatant.NoAttacker, o.transform.position, Vector3.down, -1, 0f, DeathCause.Spell);
                        owed = 0f;
                    }
                    j.owed[o] = owed;
                }
            }
        }

        // ---------------- Summon Platform ----------------

        static void KnockUpFromPlatform(PlayerController caster, SpellPlans.WallPlan plan)
        {
            float half = SpellPlans.PlatformSize * VoxelWorld.Size * 0.5f + 0.35f;
            foreach (var c in Combatant.Registry.ToArray())
            {
                if (c == null || !c.IsAlive || c == caster || Shielded(c)) continue;
                Vector3 feet = c.FeetPosition;
                Vector3 d = feet - plan.center;
                if (Mathf.Abs(d.x) > half || Mathf.Abs(d.z) > half) continue;
                if (feet.y < plan.groundY - 0.6f || feet.y > plan.groundY + 2.2f) continue;
                Vector3 away = new Vector3(d.x, 0f, d.z).sqrMagnitude > 0.01f ? new Vector3(d.x, 0f, d.z).normalized : Vector3.forward;
                Hit(c, caster, 10f, feet, Vector3.up * 13f + away * 6f, 0.9f);
            }
            // the caster rides it up (their own client already jumped them; this keeps the server's view in step)
        }

        // ---------------- gusts turn fireballs too ----------------

        /// <summary>
        /// Gusts (Shove, Tug) turn fireballs — your own too. Both move fast (26 and 28 m/s), so instead of one check per
        /// frame they're compared at several moments since the last frame, or they'd pass straight through each other.
        /// </summary>
        static void RedirectFireballs(GustState g, double now)
        {
            var net = WorldNet.Instance;
            if (net == null) return;
            Quaternion inv = Quaternion.Inverse(Quaternion.LookRotation(g.dir));
            double dt = Mathf.Max(Time.deltaTime, 1f / 60f);
            foreach (var f in FireballsS)
            {
                if (!f.launched || f.lastGust == g.id || !net.Fireballs.TryGetValue(f.id, out var fx)) continue;
                Vector3 h = SpellPlans.GustHalfSize + Vector3.one * (f.Radius + 0.2f);
                for (int k = 0; k <= 6; k++)
                {
                    double t = now - dt * (k / 6.0);
                    if (t < g.start || t < fx.launchTime) break;
                    Vector3 pos = WorldNet.FireballPosition(fx, t);
                    Vector3 l = inv * (pos - SpellPlans.GustCenter(g.origin, g.dir, g.start, t));
                    if (Mathf.Abs(l.x) > h.x || Mathf.Abs(l.y) > h.y || Mathf.Abs(l.z) > h.z) continue;
                    Vector3 here = WorldNet.FireballPosition(fx, now);
                    f.lastGust = g.id;
                    f.lastPos = here;
                    WorldNet.ServerFireballLaunch(f.id, here, g.dir * f.Speed, g.caster.NetworkObjectId);
                    break;
                }
            }
        }

        /// <summary>Combo break: whatever is holding this body down lets go (a tornado spinning them, an Attraction ball dragging them).</summary>
        public static void ReleaseFromCarry(Combatant c)
        {
            foreach (var t in Tornados) if (t.captured.ContainsKey(c)) t.flung.Add(c);
            foreach (var f in ForcesS) if (f.held.Remove(c)) f.released.Add(c);
            FreeFromTrap(c); // (a fly trap's mouth too)
        }

        /// <summary>A caster got thrown or hurt: whatever they were doing with their body stops.</summary>
        public static void OnInterrupted(PlayerController pc, bool knocked)
        {
            if (knocked) pc.ServerLowerShield(true);
            InterruptArcane(pc, knocked);
            InterruptBlade(pc, knocked);
            InterruptWeapon(pc, knocked);
            InterruptForce(pc, knocked);
            InterruptTarot2(pc, knocked);
            InterruptArcana(pc, knocked);
            InterruptBreath(pc, knocked);
            InterruptTarot3(pc, knocked);
            InterruptBotany(pc, knocked);
            InterruptGale(pc, knocked);
            InterruptArms(pc, knocked);
            InterruptTrue(pc, knocked);
            InterruptHands(pc, knocked);
            if (knocked) { FizzleGuns(pc); FreeGrasp(pc); }
            Dashes.RemoveAll(d => d.caster == pc);
            if (knocked) Siphons.RemoveAll(s => s.caster == pc);
            DispelMagician(pc); // (hurt or knocked down)
            CancelDomainStartup(pc);
            if (knocked) Fizzle(pc);
        }

        /// <summary>
        /// Knocked down mid-cast: whatever the caster hadn't finished casting (see <see cref="Cards.CastTime"/>) never
        /// happens. Spells already out of their hands (a thrown rock, a risen wall, a formed domain...) carry on.
        /// </summary>
        static void Fizzle(PlayerController pc)
        {
            double now = WorldNet.Now;
            var net = WorldNet.Instance;
            bool shown = pc.ServerCasting; // something on screen the clients have to cancel
            pc.ServerEndCast();

            // a rock still being gathered or held just drops
            for (int i = Rocks.Count - 1; i >= 0; i--)
            {
                var r = Rocks[i];
                if (r.caster != pc || r.launched) continue;
                if (net != null && net.Rocks.TryGetValue(r.id, out var fx)) Impact(r, fx.body ? fx.body.Center : fx.home, null, 0, null);
                Rocks.RemoveAt(i);
            }
            // the missile orb in your hand, a barrier that hasn't gone up, a circle being drawn: gone
            shown |= Volleys.RemoveAll(v => v.caster == pc && !v.launched) > 0;
            shown |= Barriers.RemoveAll(b => b.caster == pc && now < b.start + SpellPlans.BarrierWindup) > 0;
            shown |= JudgmentsS.RemoveAll(j => j.caster == pc && !j.loose && now < j.start + SpellPlans.JudgmentDrawOf(j.kind)) > 0;
            shown |= HellfiresS.RemoveAll(h => h.caster == pc && h.riseAt < 0) > 0;
            Escapes.RemoveAll(e => e.caster == pc);
            FizzleGround(pc, now);
            FizzleArcana(pc);
            FizzleTarot3(pc, now);
            FizzleBombs(pc);
            FizzlePantheon(pc);
            FizzleMeta(pc);
            shown |= FizzleNecro(pc, now);
            shown |= FizzleHex(pc);
            PendingWaves.RemoveAll(p => p.caster == pc);
            // a fireball still forming fizzles
            for (int i = FireballsS.Count - 1; i >= 0; i--)
            {
                var f = FireballsS[i];
                if (f.caster != pc || f.launched) continue;
                Vector3 at = net != null && net.Fireballs.TryGetValue(f.id, out var fx) ? WorldNet.FireballPosition(fx, now) : pc.transform.position;
                WorldNet.ServerFireballEnd(f.id, at, true);
                FireballsS.RemoveAt(i);
            }
            // a domain whose hands never met, a bubble that never formed, an orb still in the caster's hands
            foreach (var d in Domains.ToArray()) if (d.caster == pc && !d.formed && now < d.formAt) End(d);
            foreach (var b in BubblesS.ToArray()) if (b.caster == pc && now < b.start + SpellPlans.BubbleWindup) EndBubble(b, true);
            for (int i = OrbsS.Count - 1; i >= 0; i--)
            {
                var o = OrbsS[i];
                if (o.caster != pc || now >= o.start + Cards.CastTime(CardId.WaterOfLife)) continue;
                OrbsS.RemoveAt(i);
                WorldNet.ServerOrbEnd(o.id, 0, 0);
            }
            if (shown) WorldNet.ServerFizzle(pc.NetworkObjectId);
        }

        // ------------------------------------------------------------------ casting

        /// <summary>Carries out a cast that already passed the cost / cooldown checks. False = nothing happened (no cost).</summary>
        /// <param name="target">A point for ground spells; a direction for Shove / Nomadic Dash.</param>
        /// <param name="targetId">The enemy Mana Missiles lock on to.</param>
        public static bool Cast(PlayerController caster, CardId card, Vector3 target, float yaw, ulong targetId)
        {
            var world = VoxelWorld.Current;
            if (world == null) return false;
            Vector3 feet = caster.FeetPosition;
            double now = WorldNet.Now;
            bool groundTargeted = card == CardId.SummonWall || card == CardId.FoldingHands || card == CardId.Tornado || card == CardId.ArcaneJudgment || card == CardId.Judgement || card == CardId.TheTower;
            // never further than the max range (plus a little slack for lag)
            if (groundTargeted && (target - feet).magnitude > Cards.MaxRange + 1.5f) return false;

            switch (card)
            {
                case CardId.Shove:
                {
                    Vector3 dir = target.sqrMagnitude > 1e-4f ? target.normalized : Quaternion.Euler(0, yaw, 0) * Vector3.forward;
                    Vector3 origin = caster.transform.position + Vector3.up * 0.4f + dir * (SpellPlans.GustHalfSize.z + 0.6f);
                    int id = WorldNet.ServerGust(caster.NetworkObjectId, origin, dir, SpellPlans.GustLife);
                    Gusts.Add(new GustState { id = id, caster = caster, origin = origin, dir = dir, start = now });
                    return true;
                }
                case CardId.Tornado:
                {
                    Vector3 flat = target - feet;
                    flat.y = 0f;
                    if (flat.magnitude > SpellPlans.TornadoRange + 1f) return false; // a little slack for lag
                    Vector3 dir = Quaternion.Euler(0, yaw, 0) * Vector3.forward;
                    int id = WorldNet.ServerTornado(caster.NetworkObjectId, target, dir);
                    Tornados.Add(new TornadoState { id = id, caster = caster, origin = target, dir = dir, start = now });
                    return true;
                }
                case CardId.NomadicDash:
                {
                    Vector3 dir = new(target.x, 0f, target.z);
                    if (dir.sqrMagnitude < 1e-4f) dir = Quaternion.Euler(0, yaw, 0) * Vector3.forward;
                    Dashes.RemoveAll(d => d.caster == caster);
                    Dashes.Add(new DashState { caster = caster, dir = dir.normalized, until = now + SpellPlans.DashTime + 0.1 });
                    return true;
                }
                case CardId.ManaMissiles:
                {
                    var t = WorldNet.FindCombatant(targetId);
                    if (t == null || t == caster || !t.IsAlive) return false;
                    if ((t.transform.position - caster.transform.position).magnitude > SpellPlans.MissileTargetRange + 5f) return false;
                    int id = WorldNet.ServerMissileVolley(caster.NetworkObjectId, targetId);
                    Volleys.Add(new VolleyState { id = id, caster = caster, target = targetId, start = now });
                    return true;
                }
                case CardId.MagicalBarrier:
                {
                    WorldNet.ServerBarrier(caster.NetworkObjectId);
                    Barriers.Add(new BarrierState { caster = caster, start = now });
                    return true;
                }
                case CardId.ManaSiphon:
                {
                    Siphons.RemoveAll(s => s.caster == caster);
                    Siphons.Add(new SiphonState { caster = caster, start = now });
                    return true;
                }
                case CardId.TheMagician:
                case CardId.TheHighPriestess:
                case CardId.TheEmpress:
                case CardId.TheEmperor:
                    return CastTarot(caster, card, now);
                case CardId.WaterOfLife:
                case CardId.BubbleAway:
                case CardId.Tsunami:
                    return CastWater(caster, card, target, yaw, targetId, now);
                case CardId.WarpSelf:
                case CardId.WarpSpace:
                case CardId.ArcaneSwiftness:
                    return CastArcane(caster, card, target, yaw, targetId, now);
                case CardId.Severance:
                case CardId.FlowingCut:
                    return CastBlade(caster, card, target, targetId, now);
                case CardId.HammerSpin:
                case CardId.Wolfgang:
                case CardId.HeavenlySlash:
                case CardId.Parry:
                    return CastArms(caster, card, target, yaw, targetId, now);
                case CardId.RisingHammer:
                case CardId.DescendingHammer:
                    return CastWeapon(caster, card, now);
                case CardId.Rachmaninoff:
                case CardId.Sebastian:
                case CardId.UndyingGrasp:
                    return CastGuns(caster, card, target, now);
                case CardId.RockSwarm:
                case CardId.IceSpike:
                    return CastGround(caster, card, yaw, world, now);
                case CardId.Attraction:
                case CardId.Repulsion:
                    return CastForce(caster, card, now);
                case CardId.TheHierophant:
                case CardId.TheLovers:
                case CardId.TheChariot:
                    return CastTarot2(caster, card, target, yaw, targetId, now);
                case CardId.TheHermit:
                case CardId.WheelOfFortune:
                case CardId.Justice:
                case CardId.TheHangedMan:
                case CardId.Death:
                case CardId.TheDevil:
                case CardId.Strength:
                case CardId.TheTower:
                    return CastArcana(caster, card, target, yaw, targetId, world, now);
                case CardId.UndeadServitude:
                case CardId.InfectiousBite:
                case CardId.Skinwalker:
                case CardId.SummonHorde:
                    return CastNecro(caster, card, target, yaw, targetId, world, now);
                case CardId.FlameThrower:
                case CardId.IcyBreath:
                case CardId.GrappleHook:
                    return CastBreath(caster, card, target, now);
                case CardId.RemoteFlameBomb:
                case CardId.RemoteDetonation:
                case CardId.FlameBombToss:
                    return CastBombs(caster, card, target, yaw, targetId, now);
                case CardId.ShatterHex:
                case CardId.StasisHex:
                case CardId.MindHex:
                case CardId.SmallifyHex:
                    return CastHex(caster, card, targetId, now);
                case CardId.Sunflower:
                case CardId.Cactus:
                case CardId.FlyTrap:
                case CardId.PineTree:
                case CardId.Coconut:
                    return CastBotany(caster, card, now);
                case CardId.Zeus:
                case CardId.Demeter:
                case CardId.Apollo:
                case CardId.Ares:
                    return CastPantheon(caster, card, yaw, now);
                case CardId.PowerUp:
                case CardId.FinalForm:
                case CardId.CheckPoint:
                case CardId.AoE:
                case CardId.DoT:
                    return CastMeta(caster, card, targetId, now);
                case CardId.SeismicStomp:
                case CardId.FlurryOfBlows:
                case CardId.KnuckleDown:
                case CardId.SecondWind:
                case CardId.LDPB:
                    return CastHands(caster, card, target, targetId, now);
                case CardId.Hammerang:
                    return CastRang(caster, now);
                case CardId.TrueBlade:
                    return CastTrue(caster, target, targetId, now);
                case CardId.CompressedShot:
                case CardId.Ephemerate:
                case CardId.CloudStep:
                case CardId.Submerge:
                case CardId.BubbleBomb:
                    return CastGale(caster, card, target, yaw, targetId, now);
                case CardId.NecromaticBlast:
                {
                    // (torn out of the ground as Rock Barrage's is)
                    Vector3 fwd = Quaternion.Euler(0, caster.ViewYaw, 0) * Vector3.forward;
                    if (!SpellPlans.PlanRock(world, caster.transform.position, feet, fwd, target, out var center)) return false;
                    int id = WorldNet.ServerNecroBall(caster.NetworkObjectId, center, SpellPlans.RockRadius4);
                    if (id == 0) return false;
                    FireballsS.Add(new FireballState { id = id, caster = caster, start = now, necro = true });
                    return true;
                }
                case CardId.BallOfFlame:
                {
                    int id = WorldNet.ServerFireball(caster.NetworkObjectId);
                    FireballsS.Add(new FireballState { id = id, caster = caster, start = now });
                    return true;
                }
                case CardId.HellfireWall:
                {
                    int id = WorldNet.ServerHellfire(caster.NetworkObjectId);
                    HellfiresS.Add(new HellfireState { id = id, caster = caster, start = now });
                    return true;
                }
                case CardId.ExplosiveEscape:
                {
                    // held this long first (the owner says; never more than it can be)
                    float held = Mathf.Clamp(targetId / 1000f, 0f, SpellPlans.EscapeChargeMax);
                    // where it goes off: fixed when let go (the spot the owner was shown), if it's believable
                    Vector3 spot = SpellPlans.EscapeSpot(caster.transform.position, yaw);
                    if ((target - spot).magnitude < 2.5f) spot = target;
                    Escapes.Add(new EscapeState { caster = caster, at = now + SpellPlans.EscapeDelay, held = held, spot = spot, yaw = yaw });
                    return true;
                }
                case CardId.ArcaneJudgment:
                    return CastJudgment(caster, SpellPlans.ArcaneCircle, target, now);
                case CardId.Judgement:
                    return CastJudgment(caster, SpellPlans.TarotCircle, target, now);
                case CardId.TheStar:
                case CardId.TheMoon:
                case CardId.TheSun:
                case CardId.TheWorld:
                    return CastTarot3(caster, card, targetId, now);
                case CardId.Tug:
                {
                    // from the cursor (or 15 m out) back towards the caster, stopping when it reaches them
                    Vector3 chest = caster.transform.position + Vector3.up * 0.4f;
                    Vector3 from = target;
                    if ((from - chest).magnitude > SpellPlans.TugRange + 1f) from = chest + (from - chest).normalized * SpellPlans.TugRange;
                    Vector3 toMe = chest - from;
                    float dist = toMe.magnitude;
                    if (dist < 1.5f) return false;
                    Vector3 dir = toMe / dist;
                    float life = Mathf.Max(0.05f, (dist - 1f) / SpellPlans.GustSpeed);
                    int id = WorldNet.ServerGust(caster.NetworkObjectId, from, dir, life);
                    Gusts.Add(new GustState
                    {
                        id = id, caster = caster, origin = from, dir = dir, start = now, life = life,
                        card = CardId.Tug, knock = SpellPlans.TugPull, up = SpellPlans.TugUp, ragdoll = SpellPlans.TugRagdoll,
                    });
                    return true;
                }
                case CardId.SummonPlatform:
                {
                    var plan = SpellPlans.PlanPlatform(world, feet);
                    if (!plan.valid) return false;
                    StripBarrierCells(plan.cells, plan.values);
                    int id = WorldNet.ServerWall(plan, SpellPlans.PlatformHeight + 1);
                    Walls.Add(new PendingWall { id = id, mergeAt = WorldNet.Now + SpellPlans.WallRise + 0.05 });
                    KnockUpFromPlatform(caster, plan);
                    return true;
                }
                case CardId.SummonWall:
                {
                    var plan = SpellPlans.PlanWall(world, target, yaw, caster.IsFinal ? SpellPlans.FinalWallScale : 1); // (Final Form: twice the size)
                    if (!plan.valid) return false;
                    // nothing gets summoned inside someone's barrier
                    StripBarrierCells(plan.cells, plan.values);
                    int id = WorldNet.ServerWall(plan);
                    Walls.Add(new PendingWall { id = id, mergeAt = WorldNet.Now + SpellPlans.WallRise + 0.05 });
                    KnockUpFromWall(caster, plan);
                    return true;
                }
                case CardId.RockBarrage:
                {
                    Vector3 fwd = Quaternion.Euler(0, caster.ViewYaw, 0) * Vector3.forward;
                    if (!SpellPlans.PlanRock(world, caster.transform.position, feet, fwd, target, out var center)) return false;
                    int id = WorldNet.ServerRockGather(caster.NetworkObjectId, center, SpellPlans.RockRadius4);
                    if (id == 0) return false;
                    var rock = new RockState { id = id, caster = caster, start = WorldNet.Now };
                    Rocks.Add(rock);
                    return true;
                }
                case CardId.FoldingHands:
                {
                    var plan = SpellPlans.PlanFold(world, target, yaw);
                    if (!plan.valid) return false;
                    int id = WorldNet.ServerFold(plan);
                    Folds.Add(new PendingFold
                    {
                        id = id, crushAt = WorldNet.Now + SpellPlans.FoldBuckle + SpellPlans.FoldClose, crush = plan.crush, caster = caster,
                        along = plan.alongX ? Vector3.right : Vector3.forward,
                        hinge = (Vector3[])plan.hinge.Clone(), outward = (Vector3[])plan.outward.Clone(), swept = WorldNet.Now,
                    });
                    return true;
                }
            }
            return false;
        }

        static void KnockUpFromWall(PlayerController caster, SpellPlans.WallPlan plan)
        {
            Quaternion rot = Quaternion.Euler(0, plan.yaw, 0);
            Vector3 right = rot * Vector3.right, fwd = rot * Vector3.forward;
            float halfL = SpellPlans.WallLength * VoxelWorld.Size * 0.5f + 0.35f;
            float halfT = SpellPlans.WallThick * VoxelWorld.Size * 0.5f + 0.45f;
            foreach (var c in Combatant.Registry.ToArray())
            {
                if (c == null || !c.IsAlive || Shielded(c)) continue;
                Vector3 feet = c.FeetPosition;
                Vector3 d = feet - plan.center;
                float u = Vector3.Dot(d, right), v = Vector3.Dot(d, fwd);
                if (Mathf.Abs(u) > halfL || Mathf.Abs(v) > halfT) continue;
                if (feet.y < plan.groundY - 0.6f || feet.y > plan.groundY + 2.2f) continue;
                Vector3 away = (v >= 0f ? fwd : -fwd);
                // your own wall just carries you up onto it: no damage, no ragdoll
                if (c == caster) caster.ServerKnock(Vector3.up * 11f, 0f);
                else Hit(c, caster, 10f, feet, Vector3.up * 12f + away * 6f, 0.9f);
            }
        }

        // ------------------------------------------------------------------ rocks

        /// <summary>The caster's owner says "throw it now" (aimed along <paramref name="dir"/>).</summary>
        public static void Launch(PlayerController caster, int id, Vector3 dir)
        {
            var rock = Rocks.Find(r => r.id == id);
            if (rock == null || rock.launched || rock.caster != caster) return;
            if (WorldNet.Now < rock.start + SpellPlans.RockGather + 0.15) return;
            DoLaunch(rock, dir);
        }

        static void DoLaunch(RockState rock, Vector3 dir)
        {
            var net = WorldNet.Instance;
            if (net == null || !net.Rocks.TryGetValue(rock.id, out var fx)) return;
            if (dir.sqrMagnitude < 1e-4f) dir = Vector3.forward;
            dir.Normalize();
            double now = WorldNet.Now;
            Vector3 origin = WorldNet.RockPosition(fx, now);
            WorldNet.ServerRockLaunch(rock.id, origin, dir * SpellPlans.RockSpeed);
            rock.launched = true;
            rock.lastPos = origin;
            rock.lastTime = now;
        }

        static void TickRocks(WorldNet net, double now)
        {
            for (int i = Rocks.Count - 1; i >= 0; i--)
            {
                var rock = Rocks[i];
                if (!net.Rocks.TryGetValue(rock.id, out var fx)) { Rocks.RemoveAt(i); continue; }
                if (!rock.launched)
                {
                    // the caster never threw it (lag, disconnect, died): it goes where they're facing
                    bool casterGone = rock.caster == null || !rock.caster.IsAlive;
                    if (casterGone || now > rock.start + SpellPlans.RockGather + SpellPlans.RockHold + 1.2)
                    {
                        if (casterGone) { Impact(rock, fx.body ? fx.body.Center : fx.home, null, 0, null); Rocks.RemoveAt(i); continue; }
                        DoLaunch(rock, Quaternion.Euler(rock.caster.ViewPitch, rock.caster.ViewYaw, 0) * Vector3.forward);
                    }
                    continue;
                }

                Vector3 pos = WorldNet.RockPosition(fx, now);
                if (RockThroughPortal(rock, fx, pos, now)) continue;
                ulong thrower = rock.caster != null ? rock.caster.NetworkObjectId : ulong.MaxValue;
                // burning ground flying through water stops burning
                if (FlamingRocks.Contains(rock.id) && InWater(pos, rock.radius))
                {
                    FlamingRocks.Remove(rock.id);
                    WorldNet.ServerRockDouse(rock.id);
                }
                // an enemy barrier: gone
                if (BarrierBlocks(thrower, pos, rock.radius))
                {
                    WorldNet.ServerRockImpact(rock.id, pos, default, 0, true);
                    Rocks.RemoveAt(i);
                    continue;
                }
                // someone's bubble: it breaks on it, and the bubble takes the hit
                var bubble = BubbleBlocking(thrower, pos, rock.radius);
                if (bubble != null)
                {
                    HurtBubble(bubble, rock.damage, pos);
                    WorldNet.ServerRockImpact(rock.id, pos, default, 0);
                    Rocks.RemoveAt(i);
                    continue;
                }
                Vector3 step = pos - rock.lastPos;
                float dist = step.magnitude;
                if (dist > 1e-4f && SweepRock(rock, rock.lastPos, step / dist, dist, out var hit, out var victim))
                {
                    if (victim != null)
                    {
                        Vector3 v = WorldNet.RockVelocity(fx, now);
                        Hit(victim, rock.caster, rock.damage, hit.point, (v.normalized * 9f + Vector3.up * 4f) * SpellPlans.RockKnockback, 0.8f);
                        if (FlamingRocks.Contains(rock.id) && victim.IsAlive) Burn(victim, rock.caster, hit.point - v.normalized); // set alight by a hellfire wall
                        Impact(rock, hit.point, null, 0, null);
                    }
                    else Impact(rock, hit.point, hit.normal, rock.envR4, hit.collider);
                    Rocks.RemoveAt(i);
                    continue;
                }
                rock.lastPos = pos;
                rock.lastTime = now;
                bool tooFar = (pos - fx.origin).magnitude > Cards.MaxRange + (rock.lastGust != 0 ? 10f : 0f);
                bool tooLow = pos.y < Practice.KillYAt(pos);
                if (tooFar || tooLow || now - fx.launchTime > 4.0)
                {
                    // out of range: it crumbles in the air
                    Impact(rock, pos, null, 0, null);
                    Rocks.RemoveAt(i);
                }
            }
        }

        static bool SweepRock(RockState rock, Vector3 from, Vector3 dir, float dist, out RaycastHit best, out Combatant victim)
        {
            best = default;
            victim = null;
            float bestDist = float.MaxValue;
            bool found = false;
            // the world at the rock's true size; people with a little leeway, so near misses still connect
            for (int pass = 0; pass < 2; pass++)
            {
                bool people = pass == 1;
                int n = people
                    ? Physics.SphereCastNonAlloc(from, rock.radius + SpellPlans.RockHitLeeway, dir, Hits, dist, 1 << Layers.Hitbox, QueryTriggerInteraction.Collide)
                    : Physics.SphereCastNonAlloc(from, rock.radius, dir, Hits, dist, Layers.EnvironmentMask, QueryTriggerInteraction.Collide);
                for (int k = 0; k < n; k++)
                {
                    var h = Hits[k];
                    if (h.collider == null) continue;
                    Combatant owner = null;
                    if (h.collider.isTrigger)
                    {
                        var hb = h.collider.GetComponent<Hitbox>();
                        if (hb == null || hb.Owner == null || !hb.Owner.IsAlive || Folded(hb.Owner)) continue;
                        owner = hb.Owner;
                        if (owner == rock.caster) continue;
                        if (owner == rock.ignore) continue;
                    }
                    float d = h.distance;
                    if (d <= 0f && h.point == Vector3.zero) { h.point = from; d = 0f; } // started inside something
                    if (d < bestDist)
                    {
                        bestDist = d;
                        best = h;
                        victim = owner;
                        found = true;
                    }
                }
            }
            return found;
        }

        static void Impact(RockState rock, Vector3 point, Vector3? normal, int r4, Collider col)
        {
            var world = VoxelWorld.Current;
            Vector3Int cell = default;
            if (col != null && col.GetComponentInParent<PortalView>() != null) r4 = 0; // a portal's bedrock: nothing breaks
            if (world != null)
            {
                Vector3 inside = normal.HasValue ? point - normal.Value * 0.12f : point;
                cell = world.CellOf(inside);
            }
            WorldNet.ServerRockImpact(rock.id, point, cell, world != null ? r4 : 0);
        }

        // ------------------------------------------------------------------ ragdolls crashing through walls

        /// <summary>A ragdolled player's owner reports smashing into voxels at speed.</summary>
        public static void Crash(PlayerController pc, Vector3 point, Vector3 velocity)
        {
            var world = VoxelWorld.Current;
            if (world == null || !pc.IsAlive || !pc.ServerMayCrash) return;
            float speed = velocity.magnitude;
            if (speed < PlayerMotor.CrashSpeed - 0.5f || speed > 80f) return;
            if ((point - pc.transform.position).magnitude > 3f) return;
            int r4 = CrashRadius4(speed);
            WorldNet.ServerRemoveSphere(world.CellOf(point), r4, speed * 0.25f, velocity * 0.3f);
        }

        public static int CrashRadius4(float speed) => Mathf.Clamp(Mathf.RoundToInt(6f + (speed - PlayerMotor.CrashSpeed) * 0.5f), 6, 11);

        // ------------------------------------------------------------------ tick

        public static void Tick(WorldNet net)
        {
            double now = WorldNet.Now;
            for (int i = Walls.Count - 1; i >= 0; i--)
            {
                if (now < Walls[i].mergeAt) continue;
                WorldNet.ServerMerge(Walls[i].id);
                Walls.RemoveAt(i);
            }
            for (int i = Folds.Count - 1; i >= 0; i--)
            {
                var f = Folds[i];
                SweepFold(f, now);
                if (now < f.crushAt) continue;
                // slammed shut on someone: the slabs break on them; on nothing: they set into walls
                if (Crush(f)) WorldNet.ServerShatter(f.id);
                else WorldNet.ServerMerge(f.id);
                Folds.RemoveAt(i);
            }
            TickHierophants(net, now); // before anything flies on this frame (it needs where they were)
            TickBombs(net, now); // (as do these)
            TickBarriers(now);
            TickGusts(now);
            TickRocks(net, now);
            TickTornados(net, now);
            TickDashes(now);
            TickVolleys(net, now);
            TickSiphons(now);
            TickWater(net, now, Time.deltaTime);
            TickArcane(now);
            TickBlade(now);
            TickWeapon(now);
            TickForce(now, Time.deltaTime);
            TickFlame(net, now, Time.deltaTime);
            TickTarot2(now, Time.deltaTime);
            TickGround(net, now);
            TickArcana(now, Time.deltaTime);
            TickNecro(now);
            TickBreath(now);
            TickTarot3(net, now, Time.deltaTime);
            TickGuns(net, now);
            TickHex(now);
            TickBotany(now, Time.deltaTime);
            TickGale(now);
            TickArms(now);
            TickTrue(now);
            TickPantheon(now);
            TickMeta(now, Time.deltaTime);
            TickHazards(now, Time.deltaTime);
            TickShields(now); // last: whoever was thrown back by one
        }

        /// <summary>
        /// While the slabs swing shut, anyone they touch (standing on one, or in the way of one) is struck: the fold's damage,
        /// flung in towards the middle, once per cast. Checked at several moments per frame: the slabs' far edges move fast.
        /// </summary>
        static void SweepFold(PendingFold f, double now)
        {
            double closeFrom = f.crushAt - SpellPlans.FoldClose;
            double from = System.Math.Max(f.swept, closeFrom);
            f.swept = now;
            if (now < closeFrom || f.hinge == null) return;
            double to = System.Math.Min(now, f.crushAt);
            if (to < from) return;
            float S = VoxelWorld.Size, len = SpellPlans.FoldLength * S, width = SpellPlans.FoldWidth * S, thick = SpellPlans.FoldThick * S;
            const float pad = 0.35f;
            Vector3 axisA = f.along;
            for (int k = 0; k <= 4; k++)
            {
                float t = (float)(from + (to - from) * k / 4.0 - (f.crushAt - SpellPlans.FoldBuckle - SpellPlans.FoldClose));
                float u = Mathf.Clamp01((t - SpellPlans.FoldBuckle) / SpellPlans.FoldClose);
                for (int s = 0; s < 2; s++)
                {
                    // the same swing the slab is drawn with (WorldNet.AnimateFold)
                    Quaternion rot = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(f.outward[s], Vector3.up), 0.04f + 0.96f * u * u);
                    Quaternion inv = Quaternion.Inverse(rot);
                    foreach (var c in Combatant.Registry.ToArray())
                    {
                        if (c == null || c == f.caster || !c.IsAlive || f.hit.Contains(c) || Shielded(c)) continue;
                        bool touched = false;
                        Vector3 feet = c.FeetPosition;
                        for (int q = 0; q < 3 && !touched; q++)
                        {
                            Vector3 p = feet + Vector3.up * (q == 0 ? 0.15f : q == 1 ? 0.95f : 1.75f);
                            Vector3 l = inv * (p - f.hinge[s]);
                            float a = Vector3.Dot(l, axisA), o = Vector3.Dot(l, f.outward[s]);
                            touched = Mathf.Abs(a) <= len * 0.5f + pad && o >= -pad && o <= width + pad && l.y >= -pad && l.y <= thick + pad;
                        }
                        if (!touched) continue;
                        f.hit.Add(c);
                        Hit(c, f.caster, SpellPlans.FoldDamage, c.transform.position, Vector3.up * 7f - f.outward[s] * 6f, SpellPlans.FoldRagdoll);
                    }
                }
            }
        }

        /// <summary>Damages and floors everyone caught between the slabs. True if it caught anyone.</summary>
        static bool Crush(PendingFold f)
        {
            var box = f.crush;
            box.Expand(0.2f);
            bool any = false;
            foreach (var c in Combatant.Registry.ToArray())
            {
                if (c == null || !c.IsAlive) continue;
                Vector3 p = c.transform.position;
                if (!box.Contains(p) && !box.Contains(c.FeetPosition + Vector3.up * 0.2f) && !box.Contains(p + Vector3.up * 0.8f)) continue;
                if (Shielded(c)) { any = true; continue; } // the slabs break on the barrier instead
                if (f.hit.Contains(c)) { any = true; continue; } // already struck by a slab as it swung shut
                // crumpled where they stand (the slabs break on them rather than throwing them)
                Hit(c, f.caster, SpellPlans.FoldDamage, p, Vector3.zero, SpellPlans.FoldRagdoll);
                any = true;
            }
            return any;
        }

        // ------------------------------------------------------------------ room to stand up

        /// <summary>The cells a standing body (feet at <paramref name="feet"/>) occupies.</summary>
        public static void StandBox(VoxelWorld w, Vector3 feet, out Vector3Int min, out Vector3Int max)
        {
            min = w.CellOf(feet + new Vector3(-0.4f, 0.05f, -0.4f));
            max = w.CellOf(feet + new Vector3(0.4f, 1.95f, 0.4f));
        }

        /// <summary>Server: break whatever is in the way of someone standing up here.</summary>
        public static void ClearStandSpace(Vector3 feet)
        {
            var w = VoxelWorld.Current;
            if (w == null) return;
            StandBox(w, feet, out var min, out var max);
            WorldNet.ServerRemoveBox(min, max, 2f);
        }

        /// <summary>A knocked-down player's owner needs room to get up.</summary>
        public static void ClearStandSpaceFor(PlayerController pc, Vector3 feet)
        {
            if (!pc.IsAlive || !pc.ServerMayCrash || (feet - pc.FeetPosition).magnitude > 3f) return;
            ClearStandSpace(feet);
        }

        // ------------------------------------------------------------------ damage

        /// <param name="cutNormal">Non-zero: a killing hit cuts the body in half along this plane through <paramref name="point"/> (Blade).</param>
        /// <param name="bore">Non-zero: a killing hit bores a round hole (radius: its length) along this axis through <paramref name="point"/>.</param>
        /// <param name="from">Where it comes from, for the arcane shield (if not simply against the knock).</param>
        /// <param name="card">What cast it: a throw without damage costs the shield by its mana.</param>
        /// <param name="striker">Whose body did it, if not the attacker's own (an Undead's bite).</param>
        /// <returns>Their arcane shield stopped it.</returns>
        public static bool Hit(Combatant victim, PlayerController attacker, float damage, Vector3 point, Vector3 knock, float ragdoll, Vector3 cutNormal = default, Vector3 bore = default,
            Vector3? from = null, CardId card = CardId.None, Combatant striker = null)
        {
            if (victim == null || !victim.IsAlive) return false;
            if (Combatant.Allies(attacker, victim)) return false; // a necromancer and their Undead never hurt or throw each other
            if (Combatant.RaisedAgainst(attacker, victim)) return false; // (nor do the Undead their master's teammates)
            if (damage > 0f && Parries(victim, attacker, striker, point)) return true; // Parry: turned aside (and paid back)
            Combatant by = striker != null ? striker : attacker;
            Vector3 src = from ?? SourceOf(victim, by, point, knock);
            bool throws = ragdoll > 0f || knock.sqrMagnitude > 0f;
            if (damage <= 0f && throws && ShieldStops(victim, by, src, card)) return true;
            ulong who = attacker != null ? attacker.OwnerClientId : Combatant.NoAttacker;
            if (damage > 0f) NoteBladeHit(victim, attacker); // (a blade's: its kill counts towards finding True Blade)
            Vector3 dir = knock.sqrMagnitude > 0.01f ? knock.normalized : Vector3.up;
            // (if it kills, the body is thrown by the same knock as a ragdoll)
            if (damage > 0f && victim.ServerApplyDamage(damage, who, point, dir, -1, knock.magnitude, DeathCause.Spell, cutNormal, bore, guarded: Guards(victim, by, src), by: by))
            {
                Rebuke(by, victim);
                return true;
            }
            victim.ServerCredit(attacker); // knocked off a ledge or into lava by this: still their kill
            if (victim.IsAlive && throws) victim.ServerKnock(knock, ragdoll);
            return false;
        }
    }
}
