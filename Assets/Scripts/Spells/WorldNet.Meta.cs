using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace SuddenMageEncounter
{
    /// <summary>
    /// The op stream's part for the Meta and Hands cards and Seismic Stomp: AoE's pulse, Check Point's marker, DoT's homing
    /// orb, a punch landing, Knuckle Down's broken ground and the chunks it flings (flying a set path, ended by the server),
    /// the stomp's landing, L.D.P.B.'s glint and Final Form's change.
    /// </summary>
    public partial class WorldNet
    {
        public class MarkFx { public int id; public ulong owner; public Vector3 at; public double start, ended = -1; public MarkView view; }
        public class DotOrbFx
        {
            public int id; public ulong owner, target; public Vector3 pos; public double start, ended = -1; public bool hit;
            public DotOrbView view;
        }
        public class ChunkFx
        {
            public int id; public Vector3 from, vel; public ushort value; public double start, ended = -1; public Vector3 endAt;
            public ChunkView view;
        }

        public readonly Dictionary<int, MarkFx> Marks = new();
        public readonly Dictionary<int, DotOrbFx> DotOrbs = new();
        public readonly Dictionary<int, ChunkFx> Chunks = new();

        enum MetaOp : byte
        {
            Pulse = 180, Mark = 181, MarkEnd = 182, DotOrb = 183, DotMove = 184, DotEnd = 185,
            Punch = 186, Knuckle = 187, Chunk = 188, ChunkEnd = 189, Stomp = 190, Glint = 191, Final = 192,
        }

        static FastBufferWriter NewOp(MetaOp op, int size) => NewOp((Op)(byte)op, size);

        /// <summary>Where a flung chunk is (a set path: thrown, falling).</summary>
        public static Vector3 ChunkPosition(ChunkFx c, double now)
        {
            if (c.ended >= 0 && now >= c.ended) return c.endAt;
            float t = Mathf.Max(0f, (float)(now - c.start));
            return c.from + c.vel * t + Vector3.down * (0.5f * SpellPlans.ChunkGravity * t * t);
        }

        /// <summary>This player's Check Point marker still standing (null: none).</summary>
        public MarkFx OwnMark(ulong owner)
        {
            foreach (var m in Marks.Values) if (m.owner == owner && m.ended < 0) return m;
            return null;
        }

        // ------------------------------------------------------------------ server API

        delegate void MetaBody(ref FastBufferWriter w);

        static void Send(MetaOp op, int size, MetaBody body)
        {
            var i = Instance;
            if (i == null || !IsServer) return;
            var w = NewOp(op, size);
            body(ref w);
            i.Broadcast(Finish(ref w));
        }

        public static void ServerPulse(Vector3 at) => Send(MetaOp.Pulse, 16, (ref FastBufferWriter w) => w.WriteValueSafe(at));

        public static int ServerMark(ulong owner, Vector3 at)
        {
            var i = Instance;
            if (i == null || !IsServer) return 0;
            int id = i._nextId++;
            var w = NewOp(MetaOp.Mark, 40);
            w.WriteValueSafe(id); w.WriteValueSafe(owner); w.WriteValueSafe(at); w.WriteValueSafe(Now);
            i.Broadcast(Finish(ref w));
            return id;
        }

        /// <summary>The marker goes (<paramref name="took"/>: someone was taken back to it).</summary>
        public static void ServerMarkEnd(int id, bool took) => Send(MetaOp.MarkEnd, 16, (ref FastBufferWriter w) => { w.WriteValueSafe(id); w.WriteValueSafe(took); w.WriteValueSafe(Now); });

        public static int ServerDotOrb(ulong owner, ulong target, Vector3 at)
        {
            var i = Instance;
            if (i == null || !IsServer) return 0;
            int id = i._nextId++;
            var w = NewOp(MetaOp.DotOrb, 48);
            w.WriteValueSafe(id); w.WriteValueSafe(owner); w.WriteValueSafe(target); w.WriteValueSafe(at); w.WriteValueSafe(Now);
            i.Broadcast(Finish(ref w));
            return id;
        }

        public static void ServerDotMove(int id, Vector3 at) => Send(MetaOp.DotMove, 20, (ref FastBufferWriter w) => { w.WriteValueSafe(id); w.WriteValueSafe(at); });
        public static void ServerDotEnd(int id, Vector3 at, bool hit) => Send(MetaOp.DotEnd, 32, (ref FastBufferWriter w) => { w.WriteValueSafe(id); w.WriteValueSafe(at); w.WriteValueSafe(hit); w.WriteValueSafe(Now); });

        /// <summary>A punch lands at <paramref name="at"/>, going along <paramref name="dir"/> (<paramref name="big"/>: the one that knocks them down).</summary>
        public static void ServerPunch(Vector3 at, Vector3 dir, bool big) => Send(MetaOp.Punch, 32, (ref FastBufferWriter w) => { w.WriteValueSafe(at); w.WriteValueSafe(dir); w.WriteValueSafe(big); });

        /// <summary>Knuckle Down's fist hits the ground at <paramref name="at"/>: these cells are broken out.</summary>
        public static void ServerKnuckle(List<Vector3Int> cells, Vector3 at, Vector3 dir, float charge)
        {
            var i = Instance;
            if (i == null || !IsServer) return;
            var w = NewOp(MetaOp.Knuckle, 40 + cells.Count * 6);
            WriteCells(ref w, cells);
            w.WriteValueSafe(at); w.WriteValueSafe(dir); w.WriteValueSafe(charge);
            i.Broadcast(Finish(ref w));
        }

        public static int ServerChunk(Vector3 from, Vector3 vel, ushort value)
        {
            var i = Instance;
            if (i == null || !IsServer) return 0;
            int id = i._nextId++;
            var w = NewOp(MetaOp.Chunk, 48);
            w.WriteValueSafe(id); w.WriteValueSafe(from); w.WriteValueSafe(vel); w.WriteValueSafe(value); w.WriteValueSafe(Now);
            i.Broadcast(Finish(ref w));
            return id;
        }

        /// <summary>A chunk is gone at <paramref name="at"/>, breaking these cells (none: it shattered on a projectile, or in the air).</summary>
        public static void ServerChunkEnd(int id, Vector3 at, List<Vector3Int> cells)
        {
            var i = Instance;
            if (i == null || !IsServer) return;
            var w = NewOp(MetaOp.ChunkEnd, 32 + cells.Count * 6);
            w.WriteValueSafe(id); w.WriteValueSafe(at); w.WriteValueSafe(Now);
            WriteCells(ref w, cells);
            i.Broadcast(Finish(ref w));
        }

        /// <summary>A landing slam (Seismic Stomp, L.D.P.B.) at <paramref name="at"/>: these cells are broken out.</summary>
        public static void ServerStomp(Vector3 at, float power, List<Vector3Int> cells)
        {
            var i = Instance;
            if (i == null || !IsServer) return;
            var w = NewOp(MetaOp.Stomp, 24 + cells.Count * 6);
            w.WriteValueSafe(at); w.WriteValueSafe(power);
            WriteCells(ref w, cells);
            i.Broadcast(Finish(ref w));
        }
        public static void ServerGlint(ulong who) => Send(MetaOp.Glint, 12, (ref FastBufferWriter w) => w.WriteValueSafe(who));
        public static void ServerFinal(ulong who) => Send(MetaOp.Final, 12, (ref FastBufferWriter w) => w.WriteValueSafe(who));

        // ------------------------------------------------------------------ apply (every peer)

        bool ApplyMeta(Op opRaw, ref FastBufferReader r, VoxelWorld world, List<VoxelWorld.RemovedCell> removed, List<List<VoxelWorld.RemovedCell>> islands)
        {
            switch ((MetaOp)(byte)opRaw)
            {
                case MetaOp.Pulse:
                {
                    r.ReadValueSafe(out Vector3 at);
                    if (!Debris.Suppressed) MetaVfx.Pulse(at);
                    return true;
                }
                case MetaOp.Mark:
                {
                    var fx = new MarkFx();
                    r.ReadValueSafe(out fx.id); r.ReadValueSafe(out fx.owner); r.ReadValueSafe(out fx.at); r.ReadValueSafe(out fx.start);
                    Marks[fx.id] = fx;
                    if (!Debris.Suppressed) fx.view = MarkView.Create(fx);
                    return true;
                }
                case MetaOp.MarkEnd:
                {
                    r.ReadValueSafe(out int id); r.ReadValueSafe(out bool took); r.ReadValueSafe(out double t);
                    if (Marks.TryGetValue(id, out var fx) && fx.ended < 0)
                    {
                        fx.ended = t;
                        if (took && !Debris.Suppressed) MetaVfx.Return(fx.at);
                    }
                    return true;
                }
                case MetaOp.DotOrb:
                {
                    var fx = new DotOrbFx();
                    r.ReadValueSafe(out fx.id); r.ReadValueSafe(out fx.owner); r.ReadValueSafe(out fx.target); r.ReadValueSafe(out fx.pos); r.ReadValueSafe(out fx.start);
                    DotOrbs[fx.id] = fx;
                    if (!Debris.Suppressed) fx.view = DotOrbView.Create(fx);
                    return true;
                }
                case MetaOp.DotMove:
                {
                    r.ReadValueSafe(out int id); r.ReadValueSafe(out Vector3 at);
                    if (DotOrbs.TryGetValue(id, out var fx) && fx.ended < 0) fx.pos = at;
                    return true;
                }
                case MetaOp.DotEnd:
                {
                    r.ReadValueSafe(out int id); r.ReadValueSafe(out Vector3 at); r.ReadValueSafe(out bool hit); r.ReadValueSafe(out double t);
                    if (DotOrbs.TryGetValue(id, out var fx) && fx.ended < 0) { fx.pos = at; fx.ended = t; fx.hit = hit; }
                    return true;
                }
                case MetaOp.Punch:
                {
                    r.ReadValueSafe(out Vector3 at); r.ReadValueSafe(out Vector3 dir); r.ReadValueSafe(out bool big);
                    if (!Debris.Suppressed) HandsVfx.Punch(at, dir, big);
                    return true;
                }
                case MetaOp.Knuckle:
                {
                    var cells = ReadCells(ref r);
                    r.ReadValueSafe(out Vector3 at); r.ReadValueSafe(out Vector3 dir); r.ReadValueSafe(out float charge);
                    world.RemoveCells(cells, removed, true, islands);
                    Debris.Spawn(world, removed, at - dir * 0.4f, 4f + 5f * charge, dir * (4f + 6f * charge) + Vector3.up * 5f, 2, null, 40);
                    foreach (var island in islands)
                    {
                        if (island.Count == 0) continue;
                        Vector3 m = Vector3.zero;
                        foreach (var rc in island) m += world.CellCenter(rc.cell);
                        Debris.Spawn(world, island, m / island.Count, 2f, Vector3.zero, 4);
                    }
                    if (!Debris.Suppressed) HandsVfx.Knuckle(at, charge);
                    return true;
                }
                case MetaOp.Chunk:
                {
                    var fx = new ChunkFx();
                    r.ReadValueSafe(out fx.id); r.ReadValueSafe(out fx.from); r.ReadValueSafe(out fx.vel); r.ReadValueSafe(out fx.value); r.ReadValueSafe(out fx.start);
                    Chunks[fx.id] = fx;
                    if (!Debris.Suppressed) fx.view = ChunkView.Create(fx, world);
                    return true;
                }
                case MetaOp.ChunkEnd:
                {
                    r.ReadValueSafe(out int id); r.ReadValueSafe(out Vector3 at); r.ReadValueSafe(out double t);
                    var cells = ReadCells(ref r);
                    if (Chunks.TryGetValue(id, out var fx) && fx.ended < 0) { fx.ended = t; fx.endAt = at; }
                    world.RemoveCells(cells, removed, true, islands);
                    Debris.Spawn(world, removed, at, 3f, Vector3.up * 3f, 2, null, 12);
                    if (!Debris.Suppressed) HandsVfx.ChunkBreak(at);
                    return true;
                }
                case MetaOp.Stomp:
                {
                    r.ReadValueSafe(out Vector3 at); r.ReadValueSafe(out float power);
                    var cells = ReadCells(ref r);
                    world.RemoveCells(cells, removed, true, islands);
                    Debris.Spawn(world, removed, at + Vector3.down * 0.3f, 4f + 6f * power, Vector3.up * (4f + 5f * power), 2, null, 60);
                    foreach (var island in islands)
                    {
                        if (island.Count == 0) continue;
                        Vector3 m = Vector3.zero;
                        foreach (var rc in island) m += world.CellCenter(rc.cell);
                        Debris.Spawn(world, island, m / island.Count, 2f, Vector3.zero, 4);
                    }
                    if (!Debris.Suppressed) HandsVfx.Stomp(at, power);
                    return true;
                }
                case MetaOp.Glint:
                {
                    r.ReadValueSafe(out ulong who);
                    var c = FindCombatant(who);
                    if (c != null && !Debris.Suppressed) HandsVfx.Glint(c);
                    return true;
                }
                case MetaOp.Final:
                {
                    r.ReadValueSafe(out ulong who);
                    var c = FindCombatant(who);
                    if (c != null && !Debris.Suppressed) MetaVfx.FinalBurst(c);
                    return true;
                }
            }
            return false;
        }

        void AnimateMeta(double now)
        {
            if (Marks.Count + DotOrbs.Count + Chunks.Count == 0) return;
            _done.Clear();
            foreach (var m in Marks.Values) if (m.ended >= 0 && now > m.ended + 1.0) _done.Add(m.id);
            foreach (var id in _done) { if (Marks[id].view != null) Destroy(Marks[id].view.gameObject); Marks.Remove(id); }
            _done.Clear();
            foreach (var o in DotOrbs.Values) if (o.ended >= 0 && now > o.ended + 1.0) _done.Add(o.id);
            foreach (var id in _done) { if (DotOrbs[id].view != null) Destroy(DotOrbs[id].view.gameObject); DotOrbs.Remove(id); }
            _done.Clear();
            foreach (var c in Chunks.Values) if (c.ended >= 0 && now > c.ended + 0.5 || now > c.start + SpellPlans.KnuckleChunkLife + 1.0) _done.Add(c.id);
            foreach (var id in _done) { if (Chunks[id].view != null) Destroy(Chunks[id].view.gameObject); Chunks.Remove(id); }
        }

        void ClearMeta()
        {
            foreach (var m in Marks.Values) if (m.view != null) Destroy(m.view.gameObject);
            foreach (var o in DotOrbs.Values) if (o.view != null) Destroy(o.view.gameObject);
            foreach (var c in Chunks.Values) if (c.view != null) Destroy(c.view.gameObject);
            Marks.Clear(); DotOrbs.Clear(); Chunks.Clear();
        }
    }
}
