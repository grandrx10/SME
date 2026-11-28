using System.Collections.Generic;
using UnityEngine;

namespace SuddenMageEncounter
{
    /// <summary>
    /// Server rules for the Pine Tree (a Botany pot): carried in both arms for 6 s (no other card meanwhile), then the pot
    /// drops straight down (knocked down or killed while carrying it: at once). Where it lands, a voxel pine tree (the
    /// user's model, 8 m tall) bursts up out of the ground in 0.6 s: everything breakable where it will stand is smashed
    /// out, and anyone in its way is carried up on it. An enemy it hits takes 30, thrown up and ragdolled (once). Then it's
    /// ground like any other.
    /// </summary>
    public static partial class SpellServer
    {
        class PineState
        {
            public int id; public PlayerController caster; public Vector3Int baseCell; public Vector3 foot; public double start;
            public readonly HashSet<Combatant> hit = new();
            public readonly Dictionary<Combatant, double> nextLift = new();
        }

        static readonly List<PineState> PinesS = new();
        /// <summary>The tree's columns (offsets from its base cell): the lowest and highest cell in each.</summary>
        static Dictionary<Vector2Int, (int lo, int hi)> _pineColumns;

        static Dictionary<Vector2Int, (int lo, int hi)> PineColumns()
        {
            if (_pineColumns != null) return _pineColumns;
            _pineColumns = new Dictionary<Vector2Int, (int, int)>();
            foreach (var (o, _) in PotModel.PineVoxels())
            {
                var k = new Vector2Int(o.x, o.z);
                _pineColumns[k] = _pineColumns.TryGetValue(k, out var c) ? (Mathf.Min(c.lo, o.y), Mathf.Max(c.hi, o.y)) : (o.y, o.y);
            }
            return _pineColumns;
        }

        /// <summary>
        /// Carried: time's up, the pot drops straight down. Dropped early (knocked down): it tumbles about like anything
        /// else, and waits out its time. Either way, once its time's up and it lies still on the ground, the tree comes up
        /// there (always straight up, however the pot lies).
        /// </summary>
        static void PineTick(PotState p, WorldNet.PotFx fx, double now, float t)
        {
            if (p.phase == WorldNet.PotHeld)
            {
                if (t >= SpellPlans.PineDropAt) DropPine(p, fx, now, false);
                return;
            }
            if (p.body == null || p.popped) return;
            if (now > p.fallUntil) { EndPot(p); return; } // (fell off the map, or never came to rest)
            if (t < SpellPlans.PineDropAt || now - p.droppedAt < 0.08) return;
            // landed: (nearly) still, with ground right under it
            if (p.body.linearVelocity.magnitude > 0.6f) return;
            Vector3 at = p.body.worldCenterOfMass;
            if (!Physics.Raycast(at + Vector3.up * 0.3f, Vector3.down, out var ground, 2f, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore)) return;
            LandPine(p, ground.point, now);
        }

        /// <summary>
        /// Let go of. Its time up: the pot falls straight down, upright. Knocked out of the hands early: it falls out
        /// the way the carrier was going, tumbling and rolling (real physics), and waits on the ground for its time.
        /// </summary>
        static void DropPine(PotState p, WorldNet.PotFx fx, double now, bool knocked)
        {
            if (p.phase != WorldNet.PotHeld) return;
            if (knocked)
            {
                Vector3 v = p.caster != null ? p.caster.ViewVelocity : Vector3.zero;
                StartBody(p, fx, now, v, Vector3.Cross(Vector3.up, new Vector3(v.x, 0f, v.z)) * 1.5f);
            }
            else SetDown(p, fx, now);
            double due = System.Math.Max(now, p.start + SpellPlans.PineDropAt);
            p.fallUntil = due + SpellPlans.PineFallMax; // (gone if it hasn't come to rest on the ground by then)
            p.until = p.fallUntil + 1.0;
            p.droppedAt = now;
        }

        /// <summary>The pot touched down: it's gone, and the tree bursts up out of the ground there.</summary>
        static void LandPine(PotState p, Vector3 ground, double now)
        {
            p.popped = true;
            var w = VoxelWorld.Current;
            var caster = p.caster;
            EndPot(p);
            if (w == null || caster == null) return;
            var baseCell = w.CellOf(ground + Vector3.up * (VoxelWorld.Size * 0.5f));
            int id = WorldNet.ServerPineRise(caster.NetworkObjectId, baseCell, now);
            if (id == 0) return;
            PinesS.Add(new PineState
            {
                id = id, caster = caster, baseCell = baseCell, start = now,
                foot = w.CellMin(baseCell) + new Vector3(0.5f, 0f, 0.5f) * VoxelWorld.Size,
            });
        }

        /// <summary>The rising trees: anyone in their way is carried up; an enemy is hit (once). Risen: they become ground.</summary>
        static void TickPines(double now)
        {
            if (PinesS.Count == 0) return;
            var cols = PineColumns();
            var w = VoxelWorld.Current;
            for (int i = PinesS.Count - 1; i >= 0; i--)
            {
                var s = PinesS[i];
                float t = (float)(now - s.start);
                float sunk = SpellPlans.PineSunk(t);
                if (w != null)
                {
                    foreach (var o in Combatant.Registry.ToArray())
                    {
                        if (o == null || !o.IsAlive || Folded(o)) continue;
                        if (!InRisingPine(o, s, cols, w, sunk, out float top)) continue;
                        bool enemy = o != s.caster && !Combatant.Allies(s.caster, o);
                        if (enemy)
                        {
                            // thrown out and up off the tree, ragdolled (once; after that it's left to fly)
                            if (!s.hit.Add(o)) continue;
                            Vector3 away = o.transform.position - s.foot;
                            away.y = 0f;
                            away = away.sqrMagnitude > 0.01f ? away.normalized : Quaternion.Euler(0f, o.ViewYaw + 180f, 0f) * Vector3.forward;
                            Hit(o, s.caster, SpellPlans.PineDamage, o.transform.position, away * SpellPlans.PineKnock + Vector3.up * SpellPlans.PineKnockUp,
                                SpellPlans.PineRagdoll, from: s.foot);
                            continue;
                        }
                        // carried up on it (a nudge at a time; the moving tree itself shoves them too)
                        if (s.nextLift.TryGetValue(o, out double next) && now < next) continue;
                        s.nextLift[o] = now + 0.1;
                        if (o.FeetPosition.y < top) o.ServerKnock(Vector3.up * SpellPlans.PineLift, 0f);
                    }
                }
                if (t < SpellPlans.PineRise) continue;
                PinesS.RemoveAt(i);
                WorldNet.ServerPineSettle(s.id, true);
                // anyone it grew round (between its voxels) is put where they nearest fit
                if (w != null)
                    foreach (var o in Combatant.Registry.ToArray())
                        if (o != null && o.IsAlive && InPineCells(o, s, cols, w)) Unstick(o, 8f);
            }
        }

        /// <summary>Is any of this body inside the settled tree's voxels?</summary>
        static bool InPineCells(Combatant o, PineState s, Dictionary<Vector2Int, (int lo, int hi)> cols, VoxelWorld w)
        {
            float r = 0.3f;
            Vector3 feet = o.FeetPosition;
            var lo = w.CellOf(feet + new Vector3(-r, 0.02f, -r));
            var hi = w.CellOf(feet + new Vector3(r, 1.9f * o.transform.localScale.y, r));
            for (int x = lo.x; x <= hi.x; x++)
            for (int z = lo.z; z <= hi.z; z++)
            {
                if (!cols.TryGetValue(new Vector2Int(x - s.baseCell.x, z - s.baseCell.z), out var col)) continue;
                for (int y = Mathf.Max(lo.y, s.baseCell.y + col.lo); y <= Mathf.Min(hi.y, s.baseCell.y + col.hi); y++)
                    if (w.IsSolid(x, y, z)) return true;
            }
            return false;
        }

        /// <summary>Is any of this body inside the rising tree right now (sunk this far below where it ends up)? And how high it reaches there.</summary>
        static bool InRisingPine(Combatant o, PineState s, Dictionary<Vector2Int, (int lo, int hi)> cols, VoxelWorld w, float sunk, out float top)
        {
            top = float.MinValue;
            float S = VoxelWorld.Size, r = 0.3f;
            Vector3 feet = o.FeetPosition;
            float head = feet.y + 1.9f * o.transform.localScale.y;
            bool any = false;
            for (int k = 0; k < 5; k++)
            {
                Vector3 p = k == 0 ? feet : feet + Quaternion.Euler(0f, k * 90f, 0f) * Vector3.forward * r;
                var c = w.CellOf(p);
                if (!cols.TryGetValue(new Vector2Int(c.x - s.baseCell.x, c.z - s.baseCell.z), out var col)) continue;
                float lo = s.foot.y + col.lo * S - sunk, hi = s.foot.y + (col.hi + 1) * S - sunk;
                if (feet.y > hi + 0.1f || head < lo) continue;
                any = true;
                top = Mathf.Max(top, hi);
            }
            return any;
        }

        /// <summary>A practice chamber is being reset: its rising trees just go.</summary>
        static void ClearPines(PlayerController pc, System.Func<Vector3, bool> inside)
        {
            for (int i = PinesS.Count - 1; i >= 0; i--)
            {
                var s = PinesS[i];
                if (s.caster != pc && !inside(s.foot)) continue;
                PinesS.RemoveAt(i);
                WorldNet.ServerPineSettle(s.id, false);
            }
        }
    }
}
