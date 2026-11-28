using System.Collections.Generic;
using UnityEngine;

namespace SuddenMageEncounter
{
    /// <summary>
    /// Server: getting a body out of the voxels it ended up inside (a pine tree grown round it, a fly trap's mouth poked
    /// through a wall): the nearest place it fits, searched outward cell by cell.
    /// </summary>
    public static partial class SpellServer
    {
        const float UnstickRadius = 0.3f;

        /// <summary>A body standing with its feet here, this tall: no voxel in its way?</summary>
        static bool BodyFits(VoxelWorld w, Vector3 feet, float height)
        {
            float r = UnstickRadius;
            var lo = w.CellOf(feet + new Vector3(-r, 0.02f, -r));
            var hi = w.CellOf(feet + new Vector3(r, height, r));
            for (int x = lo.x; x <= hi.x; x++)
            for (int y = lo.y; y <= hi.y; y++)
            for (int z = lo.z; z <= hi.z; z++)
                if (w.IsSolid(x, y, z)) return false;
            return true;
        }

        static readonly Queue<(Vector3Int c, int d)> _fitQueue = new();
        static readonly HashSet<Vector3Int> _fitSeen = new();
        static readonly Vector3Int[] _fitSteps = { Vector3Int.up, Vector3Int.left, Vector3Int.right, new(0, 0, 1), new(0, 0, -1), Vector3Int.down };

        /// <summary>
        /// The nearest place (feet) to <paramref name="feet"/> where a body this tall fits and <paramref name="ok"/> agrees,
        /// no further than <paramref name="reach"/> m. False: nowhere (left where it is).
        /// </summary>
        static bool NearestFit(VoxelWorld w, Vector3 feet, float height, float reach, System.Func<Vector3, bool> ok, out Vector3 at)
        {
            at = feet;
            if (BodyFits(w, feet, height) && (ok == null || ok(feet))) return true;
            var start = w.CellOf(feet);
            Vector3 inCell = feet - w.CellMin(start); // (kept: moved a whole number of cells)
            int most = Mathf.CeilToInt(reach / VoxelWorld.Size);
            _fitQueue.Clear(); _fitSeen.Clear();
            _fitQueue.Enqueue((start, 0)); _fitSeen.Add(start);
            int foundAt = -1;
            float best = float.MaxValue;
            while (_fitQueue.Count > 0)
            {
                var (c, d) = _fitQueue.Dequeue();
                if (foundAt >= 0 && d > foundAt + 1) break; // (one ring further, for the truly nearest of them)
                Vector3 p = w.CellMin(c) + inCell;
                if (d > 0 && BodyFits(w, p, height) && (ok == null || ok(p)))
                {
                    float gap = (p - feet).sqrMagnitude;
                    if (gap < best) { best = gap; at = p; }
                    if (foundAt < 0) foundAt = d;
                    continue;
                }
                if (d >= most) continue;
                foreach (var s in _fitSteps)
                {
                    var n = c + s;
                    if (_fitSeen.Add(n)) _fitQueue.Enqueue((n, d + 1));
                }
            }
            return foundAt >= 0;
        }

        /// <summary>A body inside voxels (or, with <paramref name="ok"/>, somewhere it shouldn't be): put where it nearest fits.</summary>
        static void Unstick(Combatant o, float reach, System.Func<Vector3, bool> ok = null)
        {
            var w = VoxelWorld.Current;
            if (w == null || o == null || !o.IsAlive) return;
            Vector3 feet = o.FeetPosition;
            float height = 1.9f * o.transform.localScale.y;
            if (BodyFits(w, feet, height) && (ok == null || ok(feet))) return;
            if (!NearestFit(w, feet, height, reach, ok, out var at)) return;
            o.ServerPlace(at + (o.transform.position - feet) + Vector3.up * 0.05f, o.ViewYaw);
        }
    }
}
