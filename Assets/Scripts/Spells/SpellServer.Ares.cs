using System.Collections.Generic;
using UnityEngine;

namespace SuddenMageEncounter
{
    /// <summary>
    /// Server rules for Ares (Pantheon): 2 s on both knees (rooted; knocked down meanwhile: nothing). Then Ares (a
    /// <see cref="TestDummy"/> of his own kind, transformed as Strength does, 300 health) comes down out of the sky behind
    /// the caster, smashing through whatever's breakable on the way. Landing: an explosion that always takes half the
    /// caster's health and throws them hard; anyone else in it takes 20, thrown. From then on he's his own: he goes for
    /// the nearest player (the caster too), smashing through any wall he walks into, and takes turns at Descending Hammer,
    /// Hammer Spin (uncharged, half length and speed) and Flowing Cut (full charge) when they're in reach (TestDummy.Ares.cs).
    /// What he does is done here, as the players' versions are, on his behalf.
    /// </summary>
    public static partial class SpellServer
    {
        static void TickAresCalls(double now)
        {
            for (int i = AresCallsS.Count - 1; i >= 0; i--)
            {
                var a = AresCallsS[i];
                var me = a.caster;
                if (me == null || !me.IsAlive) { AresCallsS.RemoveAt(i); continue; }
                if (now < a.start + SpellPlans.AresKneel) continue;
                AresCallsS.RemoveAt(i);
                // behind them, on the ground there (or level with their feet, over a drop)
                Vector3 back = Quaternion.Euler(0f, me.ViewYaw, 0f) * Vector3.back;
                Vector3 land = me.FeetPosition + back * SpellPlans.AresBehind;
                if (Physics.Raycast(land + Vector3.up * 2.5f, Vector3.down, out var hit, 8f, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore))
                    land = hit.point;
                TestDummy.ServerSpawnAres(land, me.ViewYaw, me);
            }
        }

        static readonly List<Vector3Int> _aresCells = new();

        /// <summary>Ares going through: every breakable voxel within <paramref name="r"/> of the segment a → b is smashed out.</summary>
        public static void AresBreak(Vector3 a, Vector3 b, float r, Vector3 dir)
        {
            var w = VoxelWorld.Current;
            if (w == null) return;
            var lo = w.CellOf(Vector3.Min(a, b) - Vector3.one * r);
            var hi = w.CellOf(Vector3.Max(a, b) + Vector3.one * r);
            Vector3 seg = b - a;
            float len2 = Mathf.Max(1e-6f, seg.sqrMagnitude);
            _aresCells.Clear();
            for (int x = lo.x; x <= hi.x; x++)
            for (int y = lo.y; y <= hi.y; y++)
            for (int z = lo.z; z <= hi.z; z++)
            {
                var c = new Vector3Int(x, y, z);
                ushort v = w.Get(c);
                if (v == 0 || w.IsIndestructible(v)) continue;
                Vector3 p = w.CellCenter(c);
                float u = Mathf.Clamp01(Vector3.Dot(p - a, seg) / len2);
                if ((p - (a + seg * u)).sqrMagnitude > r * r) continue;
                _aresCells.Add(c);
            }
            if (_aresCells.Count > 0) WorldNet.ServerSpinSmash(new List<Vector3Int>(_aresCells), dir.sqrMagnitude > 1e-4f ? dir.normalized : Vector3.down);
        }

        /// <summary>Ares touched down out of the sky: the crater, and the explosion (half the caster's health, always).</summary>
        public static void AresLanded(TestDummy ares, PlayerController summoner, Vector3 point)
        {
            var w = VoxelWorld.Current;
            if (w != null) WorldNet.ServerHammerSlam(SpellPlans.CraterCells(w, point, Vector3.up), point, Vector3.up, SpellPlans.CraterRadius);
            foreach (var o in Combatant.Registry.ToArray())
            {
                if (o == null || o == ares || !o.IsAlive) continue;
                Vector3 away = o.transform.position - point;
                away.y = 0f;
                away = away.sqrMagnitude > 0.04f ? away.normalized : Quaternion.Euler(0f, o.ViewYaw, 0f) * Vector3.forward;
                if (o == summoner)
                {
                    // the price: it always lands, whatever they hold up (past shields and barriers)
                    float price = o.Health.Value * SpellPlans.AresSummonerShare;
                    Vector3 knock = away * SpellPlans.AresSummonerKnock + Vector3.up * SpellPlans.AresSummonerKnockUp;
                    if (price > 0f) o.ServerApplyDamage(price, Combatant.NoAttacker, o.transform.position, knock.normalized, -1, knock.magnitude, DeathCause.Spell, by: ares);
                    if (o.IsAlive) o.ServerKnock(knock, SpellPlans.AresSummonerRagdoll);
                    continue;
                }
                if (Folded(o) || (o.FeetPosition - point).magnitude > SpellPlans.AresBlast) continue;
                Hit(o, null, SpellPlans.AresBlastDamage, o.transform.position, away * SpellPlans.AresBlastKnock + Vector3.up * SpellPlans.AresBlastKnockUp,
                    SpellPlans.AresBlastRagdoll, from: point, striker: ares);
            }
        }

        /// <summary>Ares' Descending Hammer comes down at <paramref name="point"/>: the crater, and everyone round it, as a player's.</summary>
        public static void AresSlam(TestDummy ares, Vector3 point)
        {
            var w = VoxelWorld.Current;
            if (w != null) WorldNet.ServerHammerSlam(SpellPlans.CraterCells(w, point, Vector3.up), point, Vector3.up, SpellPlans.CraterRadius);
            Vector3 fwd = ares.transform.forward;
            foreach (var c in Combatant.Registry.ToArray())
            {
                if (c == null || c == ares || !c.IsAlive || Folded(c) || Shielded(c)) continue;
                float k = SpellPlans.SlamReach(point, c.FeetPosition);
                if (k > 1f) continue;
                Vector3 away = c.transform.position - point;
                away.y = 0f;
                away = away.sqrMagnitude > 0.04f ? away.normalized : fwd;
                Vector3 knock = away * Mathf.Lerp(SpellPlans.SlamKnockOutMax, SpellPlans.SlamKnockOutMin, k)
                              + Vector3.up * Mathf.Lerp(SpellPlans.SlamKnockUpMax, SpellPlans.SlamKnockUpMin, k);
                Hit(c, null, Mathf.Lerp(SpellPlans.SlamDamageMax, SpellPlans.SlamDamageMin, k), c.transform.position, knock,
                    Mathf.Lerp(SpellPlans.SlamRagdollMax, SpellPlans.SlamRagdollMin, k), striker: ares);
            }
        }

        /// <summary>Ares' Hammer Spin: no charge, half its full length at half the speed, straight along <paramref name="dir"/>. How long it takes.</summary>
        public static float AresSpin(TestDummy ares, Vector3 dir, out Vector3 from, out Vector3 to)
        {
            from = ares.FeetPosition;
            dir.y = 0f;
            dir = dir.sqrMagnitude > 1e-4f ? dir.normalized : ares.transform.forward;
            float len = SpellPlans.AresSpinRange;
            to = from + dir * len;
            float time = SpellPlans.SpinTime(len) / SpellPlans.AresSpinPace;
            SpinsS.RemoveAll(s => s.caster == ares);
            SpinsS.Add(new SpinState { caster = ares, from = from, to = to, dir = dir, start = WorldNet.Now, time = time, len = len, carved = -SpellPlans.SpinRadius });
            WorldNet.ServerSpinStart(ares.NetworkObjectId, time);
            return time;
        }

        /// <summary>Stopped short (knocked down mid-spin can't happen, but the edge of the arena can): the spin's over.</summary>
        public static void AresSpinEnd(TestDummy ares) => SpinsS.RemoveAll(s => s.caster == ares);

        /// <summary>Ares' Flowing Cut: full charge, its full length along <paramref name="yaw"/>. Where he arrives (feet).</summary>
        public static Vector3 AresFlow(TestDummy ares, float yaw)
        {
            var w = VoxelWorld.Current;
            Vector3 from = ares.FeetPosition;
            Vector3 to = w != null ? SpellPlans.FlowDestination(w, from, yaw, SpellPlans.AresFlowRange) : from;
            Vector3 flat = to - from;
            flat.y = 0f;
            Combatant.DamageScale ??= ScaleDamage; // (untouchable mid-teleport)
            if (w != null)
            {
                var cells = SpellPlans.FlowCutCells(w, from, to);
                if (cells.Count > 0) WorldNet.ServerBladeCut(cells, flat.sqrMagnitude > 1e-4f ? flat.normalized : ares.transform.forward);
            }
            WorldNet.ServerFlowCut(ares.NetworkObjectId, from, to);
            FlowsS.RemoveAll(f => f.caster == ares);
            int charges = SpellPlans.FlowMaxCharges;
            FlowsS.Add(new FlowState { caster = ares, from = from, to = to, start = WorldNet.Now, damage = SpellPlans.FlowDamage(charges), charges = charges });
            return to;
        }
    }
}
