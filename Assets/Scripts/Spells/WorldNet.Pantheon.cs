using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace SuddenMageEncounter
{
    /// <summary>
    /// The op stream's part for the Pantheon cards: Zeus's circles and each bolt that strikes one (breaking voxels), Demeter's
    /// wheat field (built alike on every peer from the voxels under it, each clump gone once its own voxel is), Apollo's wave.
    /// </summary>
    public partial class WorldNet
    {
        public class ZeusFx
        {
            public int id; public ulong caster; public double start; public Vector3[] spots;
            public readonly bool[] struck = new bool[SpellPlans.ZeusCircles];
            public ZeusView view;
        }

        public class WheatPatch { public Vector3Int ground; public Vector3 foot; public float yaw; public double goneAt = -1; }

        public class WheatFx
        {
            public int id; public ulong caster; public Vector3 center; public double start;
            public int group; // (joined fields share one: see GroupWheat)
            public readonly List<WheatPatch> patches = new();
            public WheatView view;
            public double Until => start + SpellPlans.WheatTime;
        }

        public class SongFx
        {
            public int id; public ulong caster; public Vector3 origin, dir; public double start;
            public SongView view;
        }

        public readonly Dictionary<int, ZeusFx> Zeuses = new();
        public readonly Dictionary<int, WheatFx> Wheats = new();
        public readonly Dictionary<int, SongFx> Songs = new();

        enum PantheonOp : byte { Zeus = 176, ZeusStrike = 177, Wheat = 178, Song = 179 }

        static FastBufferWriter NewOp(PantheonOp op, int size) => NewOp((Op)(byte)op, size);

        // ------------------------------------------------------------------ server API

        /// <summary>Zeus's circles appear round its caster at these spots (one after another from <paramref name="start"/>).</summary>
        public static int ServerZeus(ulong caster, List<Vector3> spots, double start)
        {
            var i = Instance;
            if (i == null || !IsServer) return 0;
            int id = i._nextId++;
            var w = NewOp(PantheonOp.Zeus, 32 + spots.Count * 12);
            w.WriteValueSafe(id); w.WriteValueSafe(caster); w.WriteValueSafe(start); w.WriteValueSafe((byte)spots.Count);
            foreach (var s in spots) w.WriteValueSafe(s);
            i.Broadcast(Finish(ref w));
            return id;
        }

        /// <summary>The bolt strikes circle <paramref name="k"/>: the voxels round <paramref name="cell"/> are blown out.</summary>
        public static void ServerZeusStrike(int id, int k, Vector3 at, Vector3Int cell, int r4)
        {
            var i = Instance;
            if (i == null || !IsServer) return;
            var w = NewOp(PantheonOp.ZeusStrike, 32);
            w.WriteValueSafe(id); w.WriteValueSafe((byte)k); w.WriteValueSafe(at); WriteCell(ref w, cell); w.WriteValueSafe((byte)Mathf.Clamp(r4, 1, 255));
            i.Broadcast(Finish(ref w));
        }

        /// <summary>Demeter's wheat springs up round <paramref name="center"/> (the caster's feet).</summary>
        public static int ServerWheat(ulong caster, Vector3 center, double start)
        {
            var i = Instance;
            if (i == null || !IsServer) return 0;
            int id = i._nextId++;
            var w = NewOp(PantheonOp.Wheat, 40);
            w.WriteValueSafe(id); w.WriteValueSafe(caster); w.WriteValueSafe(center); w.WriteValueSafe(start);
            i.Broadcast(Finish(ref w));
            return id;
        }

        /// <summary>Apollo's wave sets off from <paramref name="origin"/> (the caster's feet) along <paramref name="dir"/> (level).</summary>
        public static int ServerSong(ulong caster, Vector3 origin, Vector3 dir, double start)
        {
            var i = Instance;
            if (i == null || !IsServer) return 0;
            int id = i._nextId++;
            var w = NewOp(PantheonOp.Song, 52);
            w.WriteValueSafe(id); w.WriteValueSafe(caster); w.WriteValueSafe(origin); w.WriteValueSafe(dir); w.WriteValueSafe(start);
            i.Broadcast(Finish(ref w));
            return id;
        }

        // ------------------------------------------------------------------ queries (every peer)

        /// <summary>Is this body standing in a wheat field right now (among stalks that are up)?</summary>
        public static bool InWheat(Combatant c, double now) => WheatAt(c, now) != null;

        /// <summary>The wheat field this body is standing in (among stalks that are up), or null.</summary>
        public static WheatFx WheatAt(Combatant c, double now)
        {
            var i = Instance;
            if (i == null || c == null || i.Wheats.Count == 0) return null;
            Vector3 feet = c.FeetPosition;
            float near = SpellPlans.WheatSpacing * 0.85f;
            foreach (var f in i.Wheats.Values)
            {
                if (now < f.start + SpellPlans.WheatGrow * 0.5 || now >= f.Until) continue;
                Vector3 d = feet - f.center;
                if (new Vector2(d.x, d.z).magnitude > SpellPlans.WheatRadius + near) continue;
                foreach (var p in f.patches)
                {
                    if (p.goneAt >= 0) continue;
                    Vector3 e = feet - p.foot;
                    if (e.y < -0.6f || e.y > 1.2f || new Vector2(e.x, e.z).sqrMagnitude > near * near) continue;
                    return f;
                }
            }
            return null;
        }

        /// <summary>
        /// Should this body be hidden on this screen? It's in wheat, and whoever's watching isn't in the same field (or one
        /// joined to it): those in the wheat see each other.
        /// </summary>
        public static bool HiddenFromMe(Combatant c, double now)
        {
            var f = WheatAt(c, now);
            if (f == null) return false;
            var me = PlayerController.Local;
            if (me == null || me == c) return false;
            var mine = me.IsAlive ? WheatAt(me, now) : null;
            return mine == null || mine.group != f.group;
        }

        /// <summary>Fields that touch or overlap are one: each gets the lowest id of those it's joined to (every frame, every peer).</summary>
        void GroupWheat(double now)
        {
            foreach (var f in Wheats.Values) f.group = f.id;
            float join = SpellPlans.WheatRadius * 2f + SpellPlans.WheatSpacing;
            bool changed = true;
            for (int pass = 0; changed && pass < 32; pass++)
            {
                changed = false;
                foreach (var a in Wheats.Values)
                foreach (var b in Wheats.Values)
                {
                    if (a == b || a.group <= b.group || now >= a.Until || now >= b.Until) continue;
                    Vector3 d = a.center - b.center;
                    if (Mathf.Abs(d.y) > 3f || new Vector2(d.x, d.z).magnitude > join) continue;
                    a.group = b.group;
                    changed = true;
                }
            }
        }

        /// <summary>The wheat clumps of a field: one every <see cref="SpellPlans.WheatSpacing"/> within its radius, each on the top voxel under it.</summary>
        static void PlantWheat(WheatFx fx, VoxelWorld world)
        {
            float S = SpellPlans.WheatSpacing, R = SpellPlans.WheatRadius;
            int n = Mathf.CeilToInt(R / S);
            for (int x = -n; x <= n; x++)
            for (int z = -n; z <= n; z++)
            {
                // a little jitter (the same on every peer: from the field's id and the spot)
                uint h = (uint)(fx.id * 73856093) ^ (uint)((x + 64) * 19349663) ^ (uint)((z + 64) * 83492791);
                float jx = ((h & 255) / 255f - 0.5f) * S * 0.6f, jz = (((h >> 8) & 255) / 255f - 0.5f) * S * 0.6f;
                Vector3 p = fx.center + new Vector3(x * S + jx, 0f, z * S + jz);
                if (new Vector2(p.x - fx.center.x, p.z - fx.center.z).magnitude > R) continue;
                // the top of the ground there: the first solid cell under air, from a little above the feet down
                var c = world.CellOf(p + Vector3.up * 1.5f);
                int bottom = world.CellOf(p + Vector3.down * 2.5f).y;
                bool air = !world.IsSolid(c);
                for (int y = c.y - 1; y >= bottom; y--)
                {
                    var cell = new Vector3Int(c.x, y, c.z);
                    bool solid = world.IsSolid(cell);
                    if (solid && air)
                    {
                        fx.patches.Add(new WheatPatch
                        {
                            ground = cell, yaw = ((h >> 16) & 255) / 255f * 360f,
                            foot = new Vector3(p.x, world.CellMin(cell).y + VoxelWorld.Size, p.z),
                        });
                        break;
                    }
                    air = !solid;
                }
            }
        }

        // ------------------------------------------------------------------ apply (every peer)

        bool ApplyPantheon(Op opRaw, ref FastBufferReader r, VoxelWorld world, List<VoxelWorld.RemovedCell> removed, List<List<VoxelWorld.RemovedCell>> islands)
        {
            switch ((PantheonOp)(byte)opRaw)
            {
                case PantheonOp.Zeus:
                {
                    var fx = new ZeusFx();
                    r.ReadValueSafe(out fx.id); r.ReadValueSafe(out fx.caster); r.ReadValueSafe(out fx.start); r.ReadValueSafe(out byte n);
                    fx.spots = new Vector3[n];
                    for (int k = 0; k < n; k++) r.ReadValueSafe(out fx.spots[k]);
                    Zeuses[fx.id] = fx;
                    if (!Debris.Suppressed) fx.view = ZeusView.Create(fx);
                    return true;
                }
                case PantheonOp.ZeusStrike:
                {
                    r.ReadValueSafe(out int id); r.ReadValueSafe(out byte k); r.ReadValueSafe(out Vector3 at);
                    var cell = ReadCell(ref r);
                    r.ReadValueSafe(out byte r4);
                    world.RemoveSphere(cell, r4, removed, islands);
                    if (Zeuses.TryGetValue(id, out var fx) && k < fx.struck.Length) fx.struck[k] = true;
                    if (!Debris.Suppressed)
                    {
                        if (removed.Count > 0) Debris.Spawn(world, removed, at, 7f, Vector3.up * 5f, 2, null, 60);
                        ZeusView.Strike(at);
                    }
                    // whatever it cut off falls
                    foreach (var island in islands)
                    {
                        if (island.Count == 0) continue;
                        Vector3 m = Vector3.zero;
                        foreach (var rc in island) m += world.CellCenter(rc.cell);
                        Debris.Spawn(world, island, m / island.Count, 2f, Vector3.zero, 4);
                    }
                    return true;
                }
                case PantheonOp.Wheat:
                {
                    var fx = new WheatFx();
                    r.ReadValueSafe(out fx.id); r.ReadValueSafe(out fx.caster); r.ReadValueSafe(out fx.center); r.ReadValueSafe(out fx.start);
                    PlantWheat(fx, world);
                    Wheats[fx.id] = fx;
                    if (!Debris.Suppressed) fx.view = WheatView.Create(fx);
                    return true;
                }
                case PantheonOp.Song:
                {
                    var fx = new SongFx();
                    r.ReadValueSafe(out fx.id); r.ReadValueSafe(out fx.caster); r.ReadValueSafe(out fx.origin); r.ReadValueSafe(out fx.dir); r.ReadValueSafe(out fx.start);
                    Songs[fx.id] = fx;
                    if (!Debris.Suppressed) fx.view = SongView.Create(fx);
                    return true;
                }
            }
            return false;
        }

        void AnimatePantheon(double now)
        {
            if (Zeuses.Count + Wheats.Count + Songs.Count == 0) return;
            GroupWheat(now);
            // a wheat clump whose voxel is gone goes with it
            var world = VoxelWorld.Current;
            foreach (var f in Wheats.Values)
                if (world != null)
                    foreach (var p in f.patches)
                        if (p.goneAt < 0 && !world.IsSolid(p.ground)) p.goneAt = now;
            _done.Clear();
            foreach (var z in Zeuses.Values) if (now > z.start + SpellPlans.ZeusStrikeAt(SpellPlans.ZeusCircles - 1) + 2.0) _done.Add(z.id);
            foreach (var id in _done) { if (Zeuses[id].view != null) Destroy(Zeuses[id].view.gameObject); Zeuses.Remove(id); }
            _done.Clear();
            foreach (var f in Wheats.Values) if (now > f.Until + SpellPlans.WheatGrow + 0.5) _done.Add(f.id);
            foreach (var id in _done) { if (Wheats[id].view != null) Destroy(Wheats[id].view.gameObject); Wheats.Remove(id); }
            _done.Clear();
            foreach (var s in Songs.Values) if (now > s.start + SpellPlans.SongTime + 2.0) _done.Add(s.id);
            foreach (var id in _done) { if (Songs[id].view != null) Destroy(Songs[id].view.gameObject); Songs.Remove(id); }
        }

        void ClearPantheon()
        {
            foreach (var z in Zeuses.Values) if (z.view != null) Destroy(z.view.gameObject);
            foreach (var f in Wheats.Values) if (f.view != null) Destroy(f.view.gameObject);
            foreach (var s in Songs.Values) if (s.view != null) Destroy(s.view.gameObject);
            Zeuses.Clear(); Wheats.Clear(); Songs.Clear();
        }

        void ClearPantheonIn(float minX, float maxX)
        {
            _done.Clear();
            foreach (var f in Wheats.Values) if (f.center.x >= minX && f.center.x <= maxX) _done.Add(f.id);
            foreach (var id in _done) { if (Wheats[id].view != null) Destroy(Wheats[id].view.gameObject); Wheats.Remove(id); }
            _done.Clear();
            foreach (var s in Songs.Values) if (s.origin.x >= minX && s.origin.x <= maxX) _done.Add(s.id);
            foreach (var id in _done) { if (Songs[id].view != null) Destroy(Songs[id].view.gameObject); Songs.Remove(id); }
            _done.Clear();
            foreach (var z in Zeuses.Values) if (z.spots.Length > 0 && z.spots[0].x >= minX && z.spots[0].x <= maxX) _done.Add(z.id);
            foreach (var id in _done) { if (Zeuses[id].view != null) Destroy(Zeuses[id].view.gameObject); Zeuses.Remove(id); }
        }
    }
}
