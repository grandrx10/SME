using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace SuddenMageEncounter
{
    /// <summary>
    /// The op stream's part for True Blade: its invisible cuts in flight (and where they end), level 9's glint, and level
    /// 13's vaporised ground (every peer works out the same cells from one centre cell). Its domain is a
    /// <see cref="DomainFx"/> (kinds <see cref="TrueDomainKind"/> and <see cref="TrueCrownKind"/>).
    /// </summary>
    public partial class WorldNet
    {
        public const byte TrueDomainKind = 2, TrueCrownKind = 3;

        /// <summary>A True Blade cut: kind (<see cref="SpellPlans.TrueCutOf"/>), from <see cref="origin"/> turned <see cref="rot"/> (flying along its z), from <see cref="start"/>.</summary>
        public class TrueCutFx
        {
            public int id; public ulong caster; public byte kind; public Vector3 origin; public Quaternion rot; public double start, ended = -1;
            public TrueCutView view;
        }

        public readonly Dictionary<int, TrueCutFx> TrueCuts = new();

        enum TrueOp : byte { Cut = 171, CutEnd = 172, Glint = 173, Vaporise = 174, Carve = 175 }

        static FastBufferWriter NewOp(TrueOp op, int size) => NewOp((Op)(byte)op, size);

        // ------------------------------------------------------------------ server API

        public static int ServerTrueCut(ulong caster, byte kind, Vector3 origin, Quaternion rot, double start)
        {
            var i = Instance;
            if (i == null || !IsServer) return 0;
            int id = i._nextId++;
            var w = NewOp(TrueOp.Cut, 64);
            w.WriteValueSafe(id); w.WriteValueSafe(caster); w.WriteValueSafe(kind); w.WriteValueSafe(origin); w.WriteValueSafe(rot); w.WriteValueSafe(start);
            i.Broadcast(Finish(ref w));
            return id;
        }

        /// <summary>A cut spent on something it couldn't get through (or blocked): it shrinks away there.</summary>
        public static void ServerTrueCutEnd(int id)
        {
            var i = Instance;
            if (i == null || !IsServer) return;
            var w = NewOp(TrueOp.CutEnd, 16);
            w.WriteValueSafe(id); w.WriteValueSafe(Now);
            i.Broadcast(Finish(ref w));
        }

        /// <summary>A cut carves these cells away, flinging them on along <paramref name="dir"/>; its flash lies along <paramref name="across"/> (as the cut is turned).</summary>
        public static void ServerTrueCarve(List<Vector3Int> cells, Vector3 dir, Vector3 across)
        {
            var i = Instance;
            if (i == null || !IsServer || cells.Count == 0) return;
            var w = NewOp(TrueOp.Carve, 32 + cells.Count * 6);
            WriteCells(ref w, cells);
            w.WriteValueSafe(dir); w.WriteValueSafe(across);
            i.Broadcast(Finish(ref w));
        }

        /// <summary>Level 9: the raised hand starts to glint (for <see cref="SpellPlans.TrueGlint"/>, unless the pose drops).</summary>
        public static void ServerTrueGlint(ulong caster)
        {
            var i = Instance;
            if (i == null || !IsServer) return;
            var w = NewOp(TrueOp.Glint, 20);
            w.WriteValueSafe(caster); w.WriteValueSafe(Now);
            i.Broadcast(Finish(ref w));
        }

        /// <summary>Level 13: everything breakable within <paramref name="r4"/> of the centre cell and not below <paramref name="floorY"/> is vaporised.</summary>
        public static void ServerTrueVaporise(Vector3Int center, int r4, int floorY)
        {
            var i = Instance;
            if (i == null || !IsServer) return;
            var w = NewOp(TrueOp.Vaporise, 24);
            WriteCell(ref w, center); w.WriteValueSafe((short)r4); w.WriteValueSafe(floorY);
            i.Broadcast(Finish(ref w));
        }

        /// <summary>The cells level 13 vaporises (integer maths only, the same on every peer).</summary>
        public static List<Vector3Int> TrueDomeCells(VoxelWorld world, Vector3Int center, int r4, int floorY)
        {
            var list = new List<Vector3Int>();
            int r = (r4 + 3) / 4;
            int lim = r4 * r4;
            for (int dx = -r; dx <= r; dx++)
            for (int dy = Mathf.Max(-r, floorY - center.y); dy <= r; dy++)
            for (int dz = -r; dz <= r; dz++)
            {
                if ((dx * dx + dy * dy + dz * dz) * 16 > lim) continue;
                var p = new Vector3Int(center.x + dx, center.y + dy, center.z + dz);
                ushort v = world.Get(p);
                if (v == 0 || world.IsIndestructible(v)) continue;
                list.Add(p);
            }
            return list;
        }

        // ------------------------------------------------------------------ applying

        bool ApplyTrue(Op opRaw, ref FastBufferReader r, VoxelWorld world, List<VoxelWorld.RemovedCell> removed, List<List<VoxelWorld.RemovedCell>> islands)
        {
            switch ((TrueOp)(byte)opRaw)
            {
                case TrueOp.Cut:
                {
                    var fx = new TrueCutFx();
                    r.ReadValueSafe(out fx.id); r.ReadValueSafe(out fx.caster); r.ReadValueSafe(out fx.kind); r.ReadValueSafe(out fx.origin);
                    r.ReadValueSafe(out fx.rot); r.ReadValueSafe(out fx.start);
                    TrueCuts[fx.id] = fx;
                    if (!Debris.Suppressed) fx.view = TrueCutView.Create(fx);
                    return true;
                }
                case TrueOp.CutEnd:
                {
                    r.ReadValueSafe(out int id); r.ReadValueSafe(out double t);
                    if (TrueCuts.TryGetValue(id, out var fx) && fx.ended < 0) fx.ended = t;
                    return true;
                }
                case TrueOp.Glint:
                {
                    r.ReadValueSafe(out ulong caster); r.ReadValueSafe(out double t);
                    if (!Debris.Suppressed) TrueBladeVfx.Glint(caster, t);
                    return true;
                }
                case TrueOp.Carve:
                {
                    var cells = ReadCells(ref r);
                    r.ReadValueSafe(out Vector3 dir); r.ReadValueSafe(out Vector3 across);
                    world.RemoveCells(cells, removed, true, islands);
                    if (removed.Count > 0 && !Debris.Suppressed)
                    {
                        Vector3 mid = Vector3.zero;
                        foreach (var rc in removed) mid += world.CellCenter(rc.cell);
                        mid /= removed.Count;
                        Debris.Spawn(world, removed, mid - dir * 0.8f, 8f, dir * 14f + Vector3.up * 6f, 2, null, 40);
                        SlashFx.Create(mid, across.sqrMagnitude > 1e-4f ? across.normalized : Vector3.right, 0.8f);
                    }
                    foreach (var island in islands)
                    {
                        Vector3 mid = Vector3.zero;
                        foreach (var rc in island) mid += world.CellCenter(rc.cell);
                        mid /= Mathf.Max(1, island.Count);
                        Debris.Spawn(world, island, mid, 2.5f, dir * 9f + Vector3.up * 3.5f, 4);
                    }
                    islands.Clear();
                    return true;
                }
                case TrueOp.Vaporise:
                {
                    var c = ReadCell(ref r);
                    r.ReadValueSafe(out short r4); r.ReadValueSafe(out int floorY);
                    world.RemoveCells(TrueDomeCells(world, c, r4, floorY), removed, true, islands);
                    if (!Debris.Suppressed) TrueBladeVfx.Vaporised(world, removed, world.CellCenter(c), r4 / 4f * VoxelWorld.Size);
                    return true;
                }
            }
            return false;
        }

        void ClearTrue()
        {
            foreach (var c in TrueCuts.Values) if (c.view) Destroy(c.view.gameObject);
            TrueCuts.Clear();
        }

        void AnimateTrue(double now)
        {
            // finished cuts are forgotten (their views shrink themselves away)
            List<int> done = null;
            foreach (var c in TrueCuts.Values)
                if (now - c.start > 3.0 || c.ended >= 0 && now - c.ended > 1.0) (done ??= new List<int>()).Add(c.id);
            if (done != null) foreach (int id in done) TrueCuts.Remove(id);
        }
    }
}
