using System.Collections.Generic;
using UnityEngine;

namespace SuddenMageEncounter
{
    /// <summary>
    /// Server rules for the Meta cards (turquoise).
    ///  - Power-Up: for 3 s, 1.5x as fast, jumping 1.5x as high, and hurt 15% less by other players (BodyStatus.PowerUntil).
    ///  - Final Form: 0.8 s on both knees (knocked down meanwhile: the mana's gone for nothing). All the caster's mana is
    ///    spent; they become a form with 6 life for each mana (BodyStatus.FinalMax), no mana, and three free cards with 3 s
    ///    cooldowns: Infectious Bite (twice as fast, heals 4, nobody turns), Summon Wall (twice the size) and Judgement.
    ///    Not having hurt anyone (a player or a dummy) for 5 s, it takes 4 a second until it does. It ends with the body.
    ///  - Check Point: a turquoise marker on the ground; cast again within 7 s to be back on it at once; at 7 s you're taken
    ///    back anyway (not while The World has you: then it just goes).
    ///  - AoE: a 4 m pulse round the caster: 8 to every enemy, shoved a little (no ragdoll).
    ///  - DoT: a homing orb at the enemy picked (nearest the centre dot); it hits: 2 a second for 4 s, back to 4 s whenever
    ///    they're hurt by anything else. Someone already burning can't be picked.
    /// </summary>
    public static partial class SpellServer
    {
        class FinalCall { public PlayerController caster; public double start; public int spent; }
        class MarkState { public int id; public PlayerController caster; public Vector3 at; public double until; }
        class DotOrbState { public int id; public PlayerController caster; public Combatant target; public Vector3 pos; public double start, nextSend; }

        static readonly List<FinalCall> FinalCallsS = new();
        static readonly List<MarkState> MarksS = new();
        static readonly List<DotOrbState> DotOrbsS = new();
        static readonly Dictionary<Combatant, double> _dotNext = new();
        static readonly Dictionary<PlayerController, double> _finalDealt = new(), _finalNextBurn = new();
        static bool _metaHooked, _dotTicking;

        static void ResetMeta()
        {
            FinalCallsS.Clear();
            MarksS.Clear();
            DotOrbsS.Clear();
            _dotNext.Clear();
            _finalDealt.Clear();
            _finalNextBurn.Clear();
            ResetHands();
        }

        /// <summary>(Once:) every bit of damage that lands is told here: DoT's reset, Final Form's "has hurt someone".</summary>
        static void HookMeta()
        {
            Combatant.DamageScale ??= ScaleDamage; // (Power-Up's guard)
            if (_metaHooked) return;
            _metaHooked = true;
            Combatant.Damaged += OnMetaDamaged;
        }

        static void OnMetaDamaged(Combatant victim, ulong attacker, float dmg)
        {
            if (victim == null || dmg <= 0f) return;
            double now = WorldNet.Now;
            // DoT: hurt by anything else, it's back to its full time
            if (!_dotTicking && victim.IsSpawned && victim.Status.Value.Dot(now))
            {
                var st = victim.Status.Value;
                st.DotUntil = now + SpellPlans.DotTime;
                victim.Status.Value = st;
            }
            // Final Form: hurting another player keeps the form fed
            var src = PlayerController.ServerFind(attacker);
            if (src != null && src != victim && src.IsSpawned && src.Status.Value.Final) _finalDealt[src] = now; // (anyone: a dummy counts too)
        }

        static bool CastMeta(PlayerController caster, CardId card, ulong targetId, double now)
        {
            HookMeta();
            switch (card)
            {
                case CardId.PowerUp:
                {
                    var st = caster.Status.Value;
                    st.PowerUntil = now + SpellPlans.PowerTime;
                    caster.Status.Value = st;
                    return true;
                }
                case CardId.FinalForm:
                {
                    if (caster.Status.Value.Final) return false;
                    int spent = Mathf.FloorToInt(caster.Mana.Value.At(now) + 0.001f);
                    if (spent < 1) return false;
                    // every bit of mana goes into it now
                    var m = caster.Mana.Value.With(now, 0f);
                    caster.Mana.Value = m;
                    FinalCallsS.RemoveAll(f => f.caster == caster);
                    FinalCallsS.Add(new FinalCall { caster = caster, start = now, spent = spent });
                    return true;
                }
                case CardId.CheckPoint:
                {
                    foreach (var old in MarksS.ToArray()) if (old.caster == caster) EndMark(old, false);
                    Vector3 at = caster.FeetPosition;
                    if (Physics.Raycast(at + Vector3.up * 0.6f, Vector3.down, out var g, 3f, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore)) at = g.point;
                    int id = WorldNet.ServerMark(caster.NetworkObjectId, at);
                    if (id == 0) return false;
                    MarksS.Add(new MarkState { id = id, caster = caster, at = at, until = now + SpellPlans.MarkTime });
                    return true;
                }
                case CardId.AoE:
                {
                    Vector3 c = caster.transform.position;
                    WorldNet.ServerPulse(caster.FeetPosition);
                    foreach (var o in Combatant.Registry.ToArray())
                    {
                        if (o == null || o == caster || !o.IsAlive || Folded(o) || Combatant.Allies(caster, o)) continue;
                        Vector3 feet = o.FeetPosition, top = feet + Vector3.up * 1.9f * o.transform.localScale.y;
                        if (SegmentGap(c, c, feet, top) > SpellPlans.PulseRadius + 0.3f) continue;
                        Vector3 away = o.transform.position - c;
                        away.y = 0f;
                        away = away.sqrMagnitude > 0.01f ? away.normalized : Quaternion.Euler(0f, caster.ViewYaw, 0f) * Vector3.forward;
                        Hit(o, caster, SpellPlans.PulseDamage, o.transform.position, away * SpellPlans.PulseKnock + Vector3.up * SpellPlans.PulseKnockUp, 0f, from: c);
                    }
                    return true;
                }
                case CardId.DoT:
                {
                    var t = WorldNet.FindCombatant(targetId);
                    if (t == null || t == caster || !t.IsAlive || Combatant.Allies(caster, t) || t.Status.Value.Dot(now)) return false;
                    if ((t.transform.position - caster.transform.position).magnitude > SpellPlans.DotReach + 5f) return false;
                    Vector3 from = caster.transform.position + Vector3.up * 0.4f + Quaternion.Euler(0f, caster.ViewYaw, 0f) * Vector3.forward * 0.6f;
                    int id = WorldNet.ServerDotOrb(caster.NetworkObjectId, t.NetworkObjectId, from);
                    if (id == 0) return false;
                    DotOrbsS.Add(new DotOrbState { id = id, caster = caster, target = t, pos = from, start = now, nextSend = now });
                    return true;
                }
            }
            return false;
        }

        /// <summary>Knocked down mid-cast: Final Form's kneel is lost (the mana with it).</summary>
        static void FizzleMeta(PlayerController pc) => FinalCallsS.RemoveAll(f => f.caster == pc);

        static void ClearMeta(PlayerController pc, System.Func<Vector3, bool> inside)
        {
            FinalCallsS.RemoveAll(f => f.caster == pc);
            foreach (var m in MarksS.ToArray()) if (m.caster == pc || inside(m.at)) EndMark(m, false);
            foreach (var o in DotOrbsS.ToArray()) if (o.caster == pc || inside(o.pos)) EndDotOrb(o, false);
            ClearHands(pc, inside);
        }

        /// <summary>Check Point pressed again: back on the marker now.</summary>
        static void ReturnToMark(PlayerController pc)
        {
            foreach (var m in MarksS.ToArray()) if (m.caster == pc) EndMark(m, true);
        }

        static void EndMark(MarkState m, bool takeBack)
        {
            if (!MarksS.Remove(m)) return;
            var me = m.caster;
            double now = WorldNet.Now;
            // (The World has them: the marker just goes)
            bool took = takeBack && me != null && me.IsAlive && !me.Status.Value.Taken(now);
            if (took) me.ServerPlace(m.at + Vector3.up * 1f, me.ViewYaw);
            WorldNet.ServerMarkEnd(m.id, took);
        }

        static void EndDotOrb(DotOrbState o, bool hit)
        {
            if (!DotOrbsS.Remove(o)) return;
            WorldNet.ServerDotEnd(o.id, o.pos, hit);
        }

        static void TickMeta(double now, float dt)
        {
            // Final Form: the kneel done, the form
            for (int i = FinalCallsS.Count - 1; i >= 0; i--)
            {
                var f = FinalCallsS[i];
                var me = f.caster;
                if (me == null || !me.IsAlive) { FinalCallsS.RemoveAt(i); continue; }
                if (now < f.start + SpellPlans.FinalKneel) continue;
                FinalCallsS.RemoveAt(i);
                var st = me.Status.Value;
                st.FinalMax = f.spent * SpellPlans.FinalLifePerMana;
                me.Status.Value = st;
                me.Health.Value = st.FinalMax;
                me.Mana.Value = me.Mana.Value.With(now, 0f);
                RefreshFlow(me);
                _finalDealt[me] = now;
                _finalNextBurn[me] = now + SpellPlans.FinalIdle;
                WorldNet.ServerFinal(me.NetworkObjectId);
            }
            // ...not fed (no other player hurt for a while): it burns away
            foreach (var c in Combatant.Registry.ToArray())
            {
                if (c is not PlayerController pc || !pc.IsAlive || !pc.Status.Value.Final) continue;
                _finalDealt.TryGetValue(pc, out double dealt);
                if (now < dealt + SpellPlans.FinalIdle) { _finalNextBurn[pc] = dealt + SpellPlans.FinalIdle; continue; }
                _finalNextBurn.TryGetValue(pc, out double next);
                if (now < next) continue;
                _finalNextBurn[pc] = now + 1.0;
                pc.ServerApplyDamage(SpellPlans.FinalBurn, Combatant.NoAttacker, pc.transform.position, Vector3.up, -1, 0f, DeathCause.Spell);
            }

            // Check Point: time's up, taken back
            for (int i = MarksS.Count - 1; i >= 0; i--)
            {
                if (i >= MarksS.Count) continue;
                var m = MarksS[i];
                if (m.caster == null || !m.caster.IsAlive) { EndMark(m, false); continue; }
                if (now >= m.until) EndMark(m, true);
            }

            // DoT's orbs: homing in
            for (int i = DotOrbsS.Count - 1; i >= 0; i--)
            {
                if (i >= DotOrbsS.Count) continue;
                var o = DotOrbsS[i];
                var t = o.target;
                if (t == null || !t.IsAlive || now > o.start + SpellPlans.DotOrbLife) { EndDotOrb(o, false); continue; }
                Vector3 aim = t.transform.position + Vector3.up * 0.3f * t.transform.localScale.y;
                Vector3 to = aim - o.pos;
                float step = SpellPlans.DotOrbSpeed * dt;
                Vector3 next = to.magnitude <= step ? aim : o.pos + to.normalized * step;
                ulong owner = o.caster != null ? o.caster.NetworkObjectId : ulong.MaxValue;
                float R = SpellPlans.DotOrbRadius;
                if (BarrierBlocks(owner, next, R)) { EndDotOrb(o, false); continue; }
                var bubble = BubbleBlocking(owner, next, R);
                if (bubble != null) { HurtBubble(bubble, SpellPlans.DotDamage, next); EndDotOrb(o, false); continue; }
                if (Physics.Linecast(o.pos, next, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore)) { EndDotOrb(o, false); continue; }
                o.pos = next;
                Vector3 feet = t.FeetPosition, top = feet + Vector3.up * 1.9f * t.transform.localScale.y;
                if (SegmentGap(next, next, feet, top) <= R + 0.35f)
                {
                    // it lands: burning (unless something takes it for them)
                    if (!Folded(t) && !Shielded(t) && !ShieldStops(t, o.caster, next, CardId.DoT))
                    {
                        var st = t.Status.Value;
                        st.DotUntil = now + SpellPlans.DotTime;
                        st.DotBy = owner;
                        t.Status.Value = st;
                        _dotNext[t] = now + 1.0;
                    }
                    EndDotOrb(o, true);
                    continue;
                }
                if (now >= o.nextSend) { o.nextSend = now + 1.0 / 20.0; WorldNet.ServerDotMove(o.id, o.pos); }
            }

            // DoT: 2 a second while it burns (not itself a reason to start over)
            foreach (var c in Combatant.Registry.ToArray())
            {
                if (c == null || !c.IsAlive || !c.IsSpawned || !c.Status.Value.Dot(now)) continue;
                _dotNext.TryGetValue(c, out double next);
                if (next <= 0) { _dotNext[c] = now + 1.0; continue; }
                if (now < next) continue;
                _dotNext[c] = now + 1.0;
                var by = WorldNet.FindCaster(c.Status.Value.DotBy);
                _dotTicking = true;
                c.ServerApplyDamage(SpellPlans.DotDamage, by != null ? by.OwnerClientId : Combatant.NoAttacker, c.transform.position, Vector3.up, -1, 0f, DeathCause.Spell, by: by);
                _dotTicking = false;
            }
            if (_dotNext.Count > 64) _dotNext.Clear();

            TickHands(now, dt);
        }

        /// <summary>Power-Up's guard: hurt this much less by other players while it lasts.</summary>
        public static float PowerGuard(Combatant victim, Combatant source) =>
            victim != null && source is PlayerController && source != victim && victim.IsSpawned && victim.Status.Value.Power(WorldNet.Now) ? SpellPlans.PowerGuard : 1f;
    }
}
