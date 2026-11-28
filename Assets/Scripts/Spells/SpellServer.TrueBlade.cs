using System.Collections.Generic;
using UnityEngine;

namespace SuddenMageEncounter
{
    /// <summary>
    /// Server rules for True Blade (secret, Blade). Its level is its cost (<see cref="PlayerController.TrueLevel"/>, back to
    /// 1 at each spawn); a cast that lands on an enemy raises it once (<see cref="SpellPlans.TrueNext"/>).
    ///  1 one invisible cut ahead (5) · 2 two crossed (5 each) · 3 one stood on end (15) · 4 a 10 m blink, three slashes on
    ///  everyone on the way · 5 a rush; the first one met is lifted by the head, slashed five times, flung · 6 six cuts at the
    ///  aim, any roll · 7 a leap; landing, four 10 m cuts down through the spot (35, once each) · 8 a leap and a slow float,
    ///  sixteen small cuts rained at the aim · 9 the hand glints 1.5 s, then a great cut, 40 m, growing (55) · 10 a white
    ///  ring (after 0.8 s clasped): everyone in it slashed every 0.2 s · 13 the same, half again as big, the ground in it
    ///  (not below the caster's feet) vaporised.
    /// </summary>
    public static partial class SpellServer
    {
        /// <summary>One cast: it evolves the card once, the first time any of it lands on an enemy.</summary>
        class TrueCast { public PlayerController caster; public int level; public bool evolved; }

        class TrueFlight
        {
            public int id; public PlayerController caster; public TrueCast cast; public byte kind; public SpellPlans.TrueCut k;
            public Vector3 origin, dir; public Quaternion rot; public double start;
            public float swept, carved; public int depth;
            public HashSet<Combatant> hit = new();
        }

        /// <summary>A level with steps on a timer (1-4, 6, 8, 9): <see cref="done"/> counts what's gone out.</summary>
        class TrueTimed { public PlayerController caster; public TrueCast cast; public double start; public int done; public Vector3 from, to; }

        class TrueRushState { public PlayerController caster; public TrueCast cast; public double start; }
        class TrueGrabState { public PlayerController caster; public Combatant victim; public TrueCast cast; public double start; public int strikes; }
        class TrueLeapState { public PlayerController caster; public TrueCast cast; public double start; }
        class TrueDomainState
        {
            public int id; public PlayerController caster; public TrueCast cast; public bool crowned, formed;
            public Vector3 center; public double formAt, endAt;
            public readonly Dictionary<Combatant, double> next = new();
        }

        static readonly List<TrueFlight> TrueFlights = new();
        static readonly List<TrueTimed> TrueTimers = new();
        static readonly List<TrueRushState> TrueRushes = new();
        static readonly List<TrueGrabState> TrueGrabs = new();
        static readonly List<TrueLeapState> TrueLeaps = new();
        static readonly List<TrueDomainState> TrueDomains = new();

        /// <summary>A blade is landing the blow being dealt right now (its kills count towards finding True Blade).</summary>
        static bool BladeStriking;
        /// <summary>The last blade blow on each body, and by whom.</summary>
        static readonly Dictionary<Combatant, (PlayerController by, double at)> LastBladeHit = new();

        static void ResetTrue()
        {
            TrueFlights.Clear();
            TrueTimers.Clear();
            TrueRushes.Clear();
            foreach (var g in TrueGrabs) LetGo(g);
            TrueGrabs.Clear();
            TrueLeaps.Clear();
            foreach (var d in TrueDomains) WorldNet.ServerDomainEnd(d.id);
            TrueDomains.Clear();
            LastBladeHit.Clear();
            BladeStriking = false;
        }

        /// <summary>
        /// <paramref name="victim"/> (a player, in the match) was killed by <paramref name="killer"/>: was it a blade's kill
        /// (a blade's blow just landed on them)?
        /// </summary>
        public static bool BladeKill(Combatant victim, PlayerController killer)
        {
            if (victim == null || killer == null || !LastBladeHit.TryGetValue(victim, out var b)) return false;
            LastBladeHit.Remove(victim);
            return b.by == killer && WorldNet.Now - b.at < 4.0;
        }

        static void NoteBladeHit(Combatant victim, PlayerController attacker)
        {
            if (BladeStriking && attacker != null && victim != null) LastBladeHit[victim] = (attacker, WorldNet.Now);
        }

        // ------------------------------------------------------------------ casting

        static bool CastTrue(PlayerController caster, Vector3 target, ulong extra, double now)
        {
            int level = caster.TrueLevel.Value;
            if ((int)extra != level || !SpellPlans.TrueLevelValid(level)) return false; // (the owner's screen was behind: refused, nothing paid)
            var cast = new TrueCast { caster = caster, level = level };
            CastTimeOverride = SpellPlans.TrueCastTime(level);
            Forget(caster);
            switch (level)
            {
                case 4:
                {
                    Vector3 from = caster.FeetPosition;
                    Vector3 flat = target - from;
                    if (float.IsNaN(flat.x + flat.y + flat.z) || Mathf.Abs(flat.y) > 1.5f) return false;
                    flat.y = 0f;
                    if (flat.magnitude > SpellPlans.TrueBlinkDistance + 2f) return false;
                    Vector3 to = new(target.x, from.y, target.z);
                    // everything breakable on the way and where it lands is cut away now, before the blink (0.3 s off)
                    var cells = SpellPlans.FlowCutCells(VoxelWorld.Current, from, to);
                    if (cells.Count > 0) WorldNet.ServerBladeCut(cells, flat.sqrMagnitude > 1e-4f ? flat.normalized : TrueFlatAim(caster));
                    TrueTimers.Add(new TrueTimed { caster = caster, cast = cast, start = now, from = from, to = to });
                    return true;
                }
                case 5:
                    TrueRushes.Add(new TrueRushState { caster = caster, cast = cast, start = now + SpellPlans.TrueWindup });
                    return true;
                case 7:
                    TrueLeaps.Add(new TrueLeapState { caster = caster, cast = cast, start = now });
                    return true;
                case 9:
                    WorldNet.ServerTrueGlint(caster.NetworkObjectId);
                    TrueTimers.Add(new TrueTimed { caster = caster, cast = cast, start = now });
                    return true;
                case 10:
                case 13:
                {
                    bool crowned = level == 13;
                    var d = new TrueDomainState { caster = caster, cast = cast, crowned = crowned, center = caster.FeetPosition, formAt = now + SpellPlans.TrueDomainDelay };
                    d.endAt = d.formAt + SpellPlans.TrueDomainTime;
                    d.id = WorldNet.ServerDomain(crowned ? WorldNet.TrueCrownKind : WorldNet.TrueDomainKind, caster.NetworkObjectId, d.center, d.formAt);
                    TrueDomains.Add(d);
                    return true;
                }
                default: // 1, 2, 3, 6, 8
                    TrueTimers.Add(new TrueTimed { caster = caster, cast = cast, start = now });
                    return true;
            }
        }

        /// <summary>Anything of this caster's still waiting to happen is dropped (a new cast replaces it).</summary>
        static void Forget(PlayerController pc)
        {
            TrueTimers.RemoveAll(t => t.caster == pc);
            TrueRushes.RemoveAll(r => r.caster == pc);
            TrueLeaps.RemoveAll(l => l.caster == pc);
        }

        /// <summary>Hurt or thrown: what hasn't happened yet doesn't (a formed ring carries on; ragdolled, so does nothing else).</summary>
        static void InterruptTrue(PlayerController pc, bool knocked)
        {
            // the hold is let go of on any interruption: no follow-up
            for (int i = TrueGrabs.Count - 1; i >= 0; i--)
                if (TrueGrabs[i].caster == pc) { LetGo(TrueGrabs[i]); TrueGrabs.RemoveAt(i); }
            // the clasp before the ring
            for (int i = TrueDomains.Count - 1; i >= 0; i--)
            {
                var d = TrueDomains[i];
                if (d.caster != pc || d.formed) continue;
                WorldNet.ServerDomainEnd(d.id);
                TrueDomains.RemoveAt(i);
            }
            if (!knocked) return;
            Forget(pc);
        }

        /// <summary>Did this land (it hurt an enemy)? Then the card evolves, once per cast.</summary>
        static void TrueStrike(TrueCast cast, Combatant victim, float damage, Vector3 point, Vector3 knock, float ragdoll, Vector3 cut = default, Vector3? from = null)
        {
            if (victim == null || !victim.IsAlive) return;
            float before = victim.Health.Value;
            BladeStriking = true;
            Hit(victim, cast.caster, damage, point, knock, ragdoll, cut, from: from);
            BladeStriking = false;
            TrueLanded(cast, victim, before);
        }

        static void TrueLanded(TrueCast cast, Combatant victim, float healthBefore)
        {
            if (cast == null || cast.evolved || cast.caster == null || !cast.caster.IsSpawned || victim == null) return;
            if (Combatant.Allies(cast.caster, victim)) return;
            if (victim.Health.Value >= healthBefore - 0.01f && victim.IsAlive) return;
            cast.evolved = true;
            var pc = cast.caster;
            int next = SpellPlans.TrueNext(pc.TrueLevel.Value, pc.ManaCap);
            if (next != pc.TrueLevel.Value) pc.TrueLevel.Value = (byte)next;
        }

        // ------------------------------------------------------------------ every frame

        static void TickTrue(double now)
        {
            TickTrueTimers(now);
            TickTrueRushes(now);
            TickTrueGrabs(now);
            TickTrueFlights(now);
            TickTrueDomains(now);
            TrueLeaps.RemoveAll(l => l.caster == null || !l.caster.IsAlive || now > l.start + SpellPlans.HammerCrouch + 8.0);
            if (LastBladeHit.Count > 64)
            {
                var old = new List<Combatant>();
                foreach (var kv in LastBladeHit) if (kv.Key == null || now - kv.Value.at > 5.0) old.Add(kv.Key);
                foreach (var c in old) LastBladeHit.Remove(c);
            }
        }

        static Vector3 TrueFlatAim(PlayerController me) => Quaternion.Euler(0f, me.ViewYaw, 0f) * Vector3.forward;

        /// <summary>Where the right hand sends a cut from (out in front of the chest).</summary>
        static Vector3 TrueHand(PlayerController me) => me.transform.position + Vector3.up * 0.4f + TrueFlatAim(me) * 0.6f;

        static void TickTrueTimers(double now)
        {
            for (int i = TrueTimers.Count - 1; i >= 0; i--)
            {
                var s = TrueTimers[i];
                var me = s.caster;
                if (me == null || !me.IsAlive) { TrueTimers.RemoveAt(i); continue; }
                float t = (float)(now - s.start);
                bool over = false;
                switch (s.cast.level)
                {
                    case 1:
                    case 2:
                    case 3:
                    {
                        if (t < SpellPlans.TrueWindup) continue;
                        // from the hand, at whatever the centre dot is on
                        Vector3 o = TrueHand(me);
                        Vector3 fwd = SpellPlans.AimPoint(me) - o;
                        if (fwd.sqrMagnitude < 0.04f) fwd = Quaternion.Euler(me.ViewPitch, me.ViewYaw, 0f) * Vector3.forward;
                        if (s.cast.level == 1) Launch(s.cast, SpellPlans.TrueCutSmall, o, fwd, Random.Range(-SpellPlans.SeveranceTilt, SpellPlans.SeveranceTilt), now);
                        else if (s.cast.level == 2)
                        {
                            Launch(s.cast, SpellPlans.TrueCutSmall, o, fwd, 45f, now);
                            Launch(s.cast, SpellPlans.TrueCutSmall, o, fwd, -45f, now);
                        }
                        else Launch(s.cast, SpellPlans.TrueCutTall, o, fwd, 90f, now);
                        over = true;
                        break;
                    }
                    case 4:
                    {
                        if (s.done == 0 && t >= SpellPlans.TrueWindup)
                        {
                            // the blink: speed lines from where they stood to where they are
                            s.done = 1;
                            WorldNet.ServerFlowCut(me.NetworkObjectId, s.from, s.to);
                        }
                        if (t < SpellPlans.TrueWindup + SpellPlans.TrueBlinkTime) continue;
                        Vector3 along = s.to - s.from;
                        along.y = 0f;
                        along = along.sqrMagnitude > 1e-4f ? along.normalized : TrueFlatAim(me);
                        foreach (var c in Combatant.Registry.ToArray())
                        {
                            if (c == null || c == me || !c.IsAlive || Folded(c) || Combatant.Allies(me, c)) continue;
                            if (!NearPath(s.from, s.to, c.FeetPosition, SpellPlans.TrueBlinkHalfWidth)) continue;
                            Vector3 knock = along * SpellPlans.TrueBlinkKnock + Vector3.up * SpellPlans.TrueBlinkKnockUp;
                            StartFlurry(c, me, SpellPlans.TrueBlinkDamage, 0.0, knock, SpellPlans.TrueBlinkRagdoll, s.from, SpellPlans.FlurryStrikes, s.cast);
                        }
                        SlashProjectiles(s.from + Vector3.up, s.to + Vector3.up, SpellPlans.TrueBlinkHalfWidth, me);
                        over = true;
                        break;
                    }
                    case 6:
                    {
                        int due = Mathf.Min(SpellPlans.TrueBarrage, Mathf.FloorToInt((t - SpellPlans.TrueWindup) / SpellPlans.TrueBarrageGap) + 1);
                        while (s.done < due)
                        {
                            s.done++;
                            Vector3 o = TrueHand(me);
                            Launch(s.cast, SpellPlans.TrueCutBarrage, o, SpellPlans.AimPoint(me) - o, Random.Range(-SpellPlans.TrueBarrageRoll, SpellPlans.TrueBarrageRoll), now);
                        }
                        over = s.done >= SpellPlans.TrueBarrage;
                        break;
                    }
                    case 8:
                    {
                        int due = Mathf.Min(SpellPlans.TrueRainCuts, Mathf.FloorToInt((t - SpellPlans.TrueRainStart) / SpellPlans.TrueRainGap) + 1);
                        while (s.done < due)
                        {
                            s.done++;
                            Vector3 o = TrueHand(me) + Vector3.down * 0.3f;
                            Launch(s.cast, SpellPlans.TrueCutRain, o, SpellPlans.AimPoint(me) - o, Random.Range(0f, 360f), now);
                        }
                        over = s.done >= SpellPlans.TrueRainCuts;
                        break;
                    }
                    case 9:
                    {
                        if (t < SpellPlans.TrueGlint) continue;
                        Vector3 o = TrueHand(me) + Vector3.up * 0.2f;
                        Launch(s.cast, SpellPlans.TrueCutGreat, o, SpellPlans.AimPoint(me) - o, Random.Range(-10f, 10f), now);
                        over = true;
                        break;
                    }
                    default:
                        over = true;
                        break;
                }
                if (over) TrueTimers.RemoveAt(i);
            }
        }

        // ------------------------------------------------------------------ 5: the rush and the hold

        static void TickTrueRushes(double now)
        {
            for (int i = TrueRushes.Count - 1; i >= 0; i--)
            {
                var r = TrueRushes[i];
                var me = r.caster;
                if (me == null || !me.IsAlive) { TrueRushes.RemoveAt(i); continue; }
                float t = (float)(now - r.start);
                if (t < 0f) continue;
                Vector3 vel = me.ViewVelocity;
                vel.y = 0f;
                Vector3 fwd = vel.magnitude > 5f ? vel.normalized : TrueFlatAim(me);
                Combatant first = null;
                float best = float.MaxValue;
                if (t >= 0.05f)
                    foreach (var o in InReach(me, fwd))
                    {
                        if (Combatant.Allies(me, o) || Combatant.RaisedAgainst(me, o) || o.Status.Value.Eaten(now)) continue;
                        float d = (o.transform.position - me.transform.position).sqrMagnitude;
                        if (d < best) { best = d; first = o; }
                    }
                if (first == null)
                {
                    if (t > SpellPlans.TrueRushTime + 0.1f) TrueRushes.RemoveAt(i);
                    continue;
                }
                TrueRushes.RemoveAt(i);
                Grab(r.cast, first, now);
            }
        }

        static void Grab(TrueCast cast, Combatant o, double now)
        {
            var me = cast.caster;
            Vector3 hand = SpellVisuals.RightHand(me);
            if (ParryCatch(o, me, hand)) return; // Parry: never taken hold of
            if (ShieldStops(o, me, me.transform.position, CardId.TrueBlade)) return;
            if (Unmovable(o) || Hanging(o) || StasisHolds(o)) { TrueStrike(cast, o, SpellPlans.TrueGrabDamage, o.transform.position, Vector3.zero, 0f); return; }
            // whatever had hold of them lets go; whatever they were doing stops
            ReleaseFromCarry(o);
            FreeGrasp(o);
            PopBubble(o);
            EndHang(o);
            if (o is PlayerController opc) OnInterrupted(opc, true);
            var st = o.Status.Value;
            st.GrabBy = me.NetworkObjectId;
            st.GrabUntil = now + SpellPlans.TrueGrabTime + 0.1;
            o.Status.Value = st;
            o.ServerCredit(me);
            QuietKnock = true; // (being held never counts towards a combo break)
            o.ServerKnock(Vector3.zero, SpellPlans.TrueGrabTime + 0.3f); // limp, hanging from the hand by the head
            QuietKnock = false;
            me.ServerTrueGrab();
            TrueGrabs.Add(new TrueGrabState { caster = me, victim = o, cast = cast, start = now });
        }

        static void LetGo(TrueGrabState g)
        {
            var o = g.victim;
            if (o == null || !o.IsSpawned) return;
            var st = o.Status.Value;
            if (st.GrabBy != (g.caster != null ? g.caster.NetworkObjectId : 0) || st.GrabUntil <= 0) return;
            st.GrabUntil = 0;
            st.GrabBy = 0;
            o.Status.Value = st;
        }

        static void TickTrueGrabs(double now)
        {
            for (int i = TrueGrabs.Count - 1; i >= 0; i--)
            {
                var g = TrueGrabs[i];
                var me = g.caster;
                if (me == null || !me.IsAlive || me.IsRagdolled || g.victim == null || !g.victim.IsAlive)
                {
                    LetGo(g);
                    TrueGrabs.RemoveAt(i);
                    continue;
                }
                float t = (float)(now - g.start);
                int due = Mathf.Min(SpellPlans.TrueGrabStrikes, Mathf.FloorToInt((t - SpellPlans.TrueGrabRaise) / (SpellPlans.TrueGrabSlashes / SpellPlans.TrueGrabStrikes)));
                while (g.strikes < due && g.victim.IsAlive)
                {
                    g.strikes++;
                    bool last = g.strikes >= SpellPlans.TrueGrabStrikes;
                    Vector3 point = g.victim.transform.position + Vector3.up * 0.25f + Random.insideUnitSphere * 0.25f;
                    Vector3 dir = Random.onUnitSphere;
                    WorldNet.ServerSlash(point, dir, 1.1f);
                    Vector3 cut = Vector3.ProjectOnPlane(Vector3.up, dir);
                    if (cut.sqrMagnitude < 1e-4f) cut = Vector3.right;
                    if (last)
                    {
                        LetGo(g); // (let go first: the throw has to move them)
                        Vector3 knock = TrueFlatAim(me) * SpellPlans.TrueGrabKnock + Vector3.up * SpellPlans.TrueGrabKnockUp;
                        TrueStrike(g.cast, g.victim, SpellPlans.TrueGrabDamage, point, knock, SpellPlans.TrueGrabRagdoll, cut.normalized, me.transform.position);
                    }
                    else TrueStrike(g.cast, g.victim, SpellPlans.TrueGrabDamage, point, Vector3.zero, 0f, cut.normalized, me.transform.position);
                }
                if (g.strikes >= SpellPlans.TrueGrabStrikes || !g.victim.IsAlive) { LetGo(g); TrueGrabs.RemoveAt(i); }
            }
        }

        /// <summary>Held up by the head by someone's True Blade.</summary>
        public static bool TrueHeld(Combatant c, double now) => c != null && c.IsSpawned && now < c.Status.Value.GrabUntil;

        // ------------------------------------------------------------------ 7: the landing

        /// <summary>The owner says their leap came down (Descending Hammer's leap): level 7's cuts, if it was ours. True: it was.</summary>
        static bool TrueLand(PlayerController caster, Vector3 point)
        {
            double now = WorldNet.Now;
            var leap = TrueLeaps.Find(l => l.caster == caster);
            if (leap == null) return false;
            TrueLeaps.Remove(leap);
            if (now < leap.start + SpellPlans.HammerCrouch - 0.15) return true;
            if (float.IsNaN(point.x + point.y + point.z) || (point - caster.FeetPosition).magnitude > 3f + SpellPlans.LeapForward * 0.3f) point = caster.FeetPosition;
            var k = SpellPlans.TrueCutOf(SpellPlans.TrueCutStar);
            var hit = new HashSet<Combatant>(); // (no one is cut by more than one of them)
            float yaw = caster.ViewYaw + Random.Range(0f, 45f);
            Vector3 top = point + Vector3.up * 3.5f; // (from over the head, down through the ground below)
            for (int i = 0; i < SpellPlans.TrueStarCuts; i++)
                Launch(leap.cast, SpellPlans.TrueCutStar, top, SpellPlans.TrueStarRotation(yaw, i), now, hit);
            CameraShakeNote(point);
            return true;
        }

        static void CameraShakeNote(Vector3 point) => WorldNet.ServerSlash(point + Vector3.up * 0.3f, Vector3.right, 3f);

        // ------------------------------------------------------------------ the cuts in flight

        static void Launch(TrueCast cast, byte kind, Vector3 origin, Vector3 dir, float roll, double now) =>
            Launch(cast, kind, origin, SpellPlans.TrueRotation(dir, roll), now, null);

        static void Launch(TrueCast cast, byte kind, Vector3 origin, Quaternion rot, double now, HashSet<Combatant> shared)
        {
            var me = cast.caster;
            int id = WorldNet.ServerTrueCut(me.NetworkObjectId, kind, origin, rot, now);
            var f = new TrueFlight
            {
                id = id, caster = me, cast = cast, kind = kind, k = SpellPlans.TrueCutOf(kind),
                origin = origin, rot = rot, dir = rot * Vector3.forward, start = now,
            };
            if (shared != null) f.hit = shared;
            TrueFlights.Add(f);
        }

        static void EndTrueFlight(int index, TrueFlight f)
        {
            TrueFlights.RemoveAt(index);
            WorldNet.ServerTrueCutEnd(f.id);
        }

        static void TickTrueFlights(double now)
        {
            var world = VoxelWorld.Current;
            for (int i = TrueFlights.Count - 1; i >= 0; i--)
            {
                var f = TrueFlights[i];
                float t = (float)(now - f.start);
                if (t < 0f) continue;
                float front = Mathf.Min(f.k.speed * t, f.k.range);
                Vector3 center = f.origin + f.dir * front;
                ulong owner = f.caster != null ? f.caster.NetworkObjectId : ulong.MaxValue;
                if (f.caster == null) { EndTrueFlight(i, f); continue; }

                if (BarrierBlocks(owner, center, 0.5f)) { EndTrueFlight(i, f); continue; }
                var bubble = BubbleBlocking(owner, center, 0.5f);
                if (bubble != null)
                {
                    HurtBubble(bubble, f.k.damage, center);
                    EndTrueFlight(i, f);
                    continue;
                }

                // voxels, layer by layer along its path: it cuts through everything breakable and goes on through the rest
                if (world != null)
                {
                    var cut = new List<Vector3Int>();
                    while (f.carved + VoxelWorld.Size <= front + 1e-3f)
                    {
                        f.carved += VoxelWorld.Size;
                        cut.AddRange(TrueLayer(world, f, f.carved, out _));
                    }
                    if (cut.Count > 0) WorldNet.ServerTrueCarve(cut, f.dir, f.rot * Vector3.right); // (its flashes lie the way the cut does)
                }
                float reach = front;

                foreach (var c in Combatant.Registry.ToArray())
                {
                    if (c == null || c == f.caster || !c.IsAlive || f.hit.Contains(c) || Folded(c)) continue;
                    Vector3 p = c.transform.position;
                    bool touch = SpellPlans.TrueTouches(f.k, f.origin, f.rot, f.swept, reach, p, 0.4f)
                              || SpellPlans.TrueTouches(f.k, f.origin, f.rot, f.swept, reach, p + Vector3.up * 0.65f, 0.35f)
                              || SpellPlans.TrueTouches(f.k, f.origin, f.rot, f.swept, reach, c.FeetPosition + Vector3.up * 0.3f, 0.35f);
                    if (!touch) continue;
                    f.hit.Add(c);
                    Vector3 away = c.transform.position - f.origin;
                    away.y = 0f;
                    Vector3 flat = new(f.dir.x, 0f, f.dir.z);
                    if (flat.sqrMagnitude < 0.01f) flat = away; // (straight down: thrown out from the middle)
                    flat = flat.sqrMagnitude > 0.01f ? flat.normalized : Vector3.forward;
                    if (away.sqrMagnitude > 0.01f) flat = Vector3.Lerp(flat, away.normalized, 0.4f).normalized;
                    Vector3 knock = f.k.knockOut > 0f || f.k.knockUp > 0f ? flat * f.k.knockOut + Vector3.up * f.k.knockUp : Vector3.zero;
                    Vector3 point = c.transform.position + Vector3.up * 0.25f;
                    WorldNet.ServerSlash(point, f.rot * Vector3.right, f.kind == SpellPlans.TrueCutGreat ? 2.5f : 1.1f);
                    Vector3 cutPlane = f.rot * Vector3.up;
                    TrueStrike(f.cast, c, f.k.damage, point, knock, f.k.ragdoll, cutPlane, f.origin);
                }
                f.swept = reach;

                if (front >= f.k.range) TrueFlights.RemoveAt(i);
            }
        }

        /// <summary>The voxels a cut's band covers with its middle <paramref name="d"/> metres along (a curved sheet one cell deep).</summary>
        static List<Vector3Int> TrueLayer(VoxelWorld world, TrueFlight f, float d, out bool hard)
        {
            hard = false;
            var set = new HashSet<Vector3Int>();
            var list = new List<Vector3Int>();
            float sc = SpellPlans.TrueScale(f.k, d);
            int across = Mathf.CeilToInt(f.k.half * sc * 2f / (VoxelWorld.Size * 0.7f));
            int rows = Mathf.Max(1, Mathf.CeilToInt(f.k.thick * sc / (VoxelWorld.Size * 0.7f)));
            for (int a = 0; a <= across; a++)
            {
                float s = -1f + 2f * a / across;
                for (int j = -rows; j <= rows; j++)
                {
                    Vector3 local = SpellPlans.TrueArc(f.k, s) * sc + new Vector3(0f, j * f.k.thick * sc * 0.8f / rows, d);
                    var cell = world.CellOf(f.origin + f.rot * local);
                    if (!set.Add(cell)) continue;
                    ushort v = world.Get(cell);
                    if (v == 0) continue;
                    if (world.IsIndestructible(v)) { hard = true; continue; }
                    list.Add(cell);
                }
            }
            return list;
        }

        // ------------------------------------------------------------------ 10, 13: the ring

        static void TickTrueDomains(double now)
        {
            for (int i = TrueDomains.Count - 1; i >= 0; i--)
            {
                var d = TrueDomains[i];
                var me = d.caster;
                if (me == null || !me.IsAlive || now >= d.endAt)
                {
                    WorldNet.ServerDomainEnd(d.id);
                    TrueDomains.RemoveAt(i);
                    continue;
                }
                d.center = me.FeetPosition; // (it goes where its caster goes)
                if (now < d.formAt) continue;
                float radius = SpellPlans.TrueDomainRadiusOf(d.crowned);
                if (!d.formed)
                {
                    d.formed = true;
                    var world = VoxelWorld.Current;
                    if (d.crowned && world != null)
                    {
                        // everything breakable in it is gone, but not the ground under the caster's feet
                        var c = world.CellOf(d.center + Vector3.up * 0.05f);
                        WorldNet.ServerTrueVaporise(c, SpellPlans.R4(radius), c.y);
                    }
                }
                foreach (var c in Combatant.Registry.ToArray())
                {
                    if (c == null || c == me || !c.IsAlive || Folded(c) || Combatant.Allies(me, c)) continue;
                    Vector3 rel = c.FeetPosition - d.center;
                    float up = rel.y;
                    rel.y = 0f;
                    if (rel.magnitude > radius || up < -2.5f || up > radius) { d.next.Remove(c); continue; }
                    if (d.next.TryGetValue(c, out double at) && now < at) continue;
                    d.next[c] = now + SpellPlans.TrueDomainGap;
                    Vector3 point = c.transform.position + Vector3.up * 0.25f + Random.insideUnitSphere * 0.3f;
                    Vector3 dir = Random.onUnitSphere;
                    WorldNet.ServerSlash(point, dir, 1.2f);
                    Vector3 out1 = rel.sqrMagnitude > 0.01f ? rel.normalized : Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * Vector3.forward;
                    // 10 only cuts; 13 throws and ragdolls too
                    Vector3 knock = d.crowned ? out1 * SpellPlans.TrueDomainKnock + Vector3.up * SpellPlans.TrueDomainKnockUp : Vector3.zero;
                    Vector3 cut = Vector3.ProjectOnPlane(Vector3.up, dir);
                    if (cut.sqrMagnitude < 1e-4f) cut = Vector3.right;
                    TrueStrike(d.cast, c, SpellPlans.TrueDomainDamage, point, knock, d.crowned ? SpellPlans.TrueDomainRagdoll : 0f, cut.normalized, d.center);
                }
            }
        }

        /// <summary>Practice reset: this player's True Blade is over.</summary>
        static void ClearTrue(PlayerController pc)
        {
            Forget(pc);
            for (int i = TrueGrabs.Count - 1; i >= 0; i--) if (TrueGrabs[i].caster == pc || TrueGrabs[i].victim == pc) { LetGo(TrueGrabs[i]); TrueGrabs.RemoveAt(i); }
            TrueFlights.RemoveAll(f => f.caster == pc);
            for (int i = TrueDomains.Count - 1; i >= 0; i--)
                if (TrueDomains[i].caster == pc) { WorldNet.ServerDomainEnd(TrueDomains[i].id); TrueDomains.RemoveAt(i); }
        }
    }
}
