using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace SuddenMageEncounter
{
    /// <summary>
    /// The op stream's part for the Coconut's coconuts: shot out of the pot, then flying, bouncing and rolling as the
    /// server's physics has them (sent 30 times a second while moving, drawn a moment behind), until they break or go.
    /// </summary>
    public partial class WorldNet
    {
        public class CoconutFx
        {
            public int id; public ulong owner; public double start, ended = -1;
            public Vector3 origin, vel; public Quaternion rot = Quaternion.identity; public double t; public bool still;
            public bool broke; // (ended by breaking: someone was hit, or stepped on it)
            public readonly List<(double t, Vector3 p, Quaternion r)> snaps = new();
            public CoconutView view;
        }

        public readonly Dictionary<int, CoconutFx> Coconuts = new();

        enum CoconutOp : byte { Fly = 167, Move = 168, End = 169 }

        static FastBufferWriter NewOp(CoconutOp op, int size) => NewOp((Op)(byte)op, size);

        /// <summary>How far behind the server's physics a coconut is drawn.</summary>
        const double CoconutDelay = 0.07;

        /// <summary>Where a coconut is drawn right now, turned how.</summary>
        public static void CoconutPose(CoconutFx fx, double now, out Vector3 p, out Quaternion r)
        {
            p = fx.origin; r = fx.rot;
            if (fx.still) return;
            var s = fx.snaps;
            double at = now - CoconutDelay;
            if (s.Count > 0 && at <= s[0].t) { p = s[0].p; r = s[0].r; return; }
            for (int k = 1; k < s.Count; k++)
            {
                if (at > s[k].t) continue;
                float u = (float)((at - s[k - 1].t) / System.Math.Max(1e-4, s[k].t - s[k - 1].t));
                p = Vector3.LerpUnclamped(s[k - 1].p, s[k].p, u);
                r = Quaternion.Slerp(s[k - 1].r, s[k].r, u);
                return;
            }
            // past the last update: carried on briefly as it was going
            float dt = Mathf.Clamp((float)(at - fx.t), 0f, 0.1f);
            p = fx.origin + fx.vel * dt + Vector3.down * (0.5f * SpellPlans.CoconutGravity * dt * dt);
        }

        // ------------------------------------------------------------------ server API

        /// <summary>A coconut shoots out of <paramref name="owner"/>'s pot, from here, this fast.</summary>
        public static int ServerCoconut(ulong owner, Vector3 from, Vector3 vel, Quaternion rot)
        {
            var i = Instance;
            if (i == null || !IsServer) return 0;
            int id = i._nextId++;
            var w = NewOp(CoconutOp.Fly, 72);
            w.WriteValueSafe(id); w.WriteValueSafe(owner); w.WriteValueSafe(from); w.WriteValueSafe(vel); w.WriteValueSafe(rot); w.WriteValueSafe(Now);
            i.Broadcast(Finish(ref w));
            return id;
        }

        /// <summary>Where the server's physics has it now (<paramref name="still"/>: come to rest there).</summary>
        public static void ServerCoconutMove(int id, Vector3 pos, Quaternion rot, Vector3 vel, bool still)
        {
            var i = Instance;
            if (i == null || !IsServer) return;
            var w = NewOp(CoconutOp.Move, 64);
            w.WriteValueSafe(id); w.WriteValueSafe(pos); w.WriteValueSafe(rot); w.WriteValueSafe(vel); w.WriteValueSafe(still); w.WriteValueSafe(Now);
            i.Broadcast(Finish(ref w));
        }

        /// <summary>Gone at <paramref name="at"/>: <paramref name="broke"/> (it hit someone, or was stepped on) bursts; else it shrinks away.</summary>
        public static void ServerCoconutEnd(int id, Vector3 at, bool broke)
        {
            var i = Instance;
            if (i == null || !IsServer) return;
            var w = NewOp(CoconutOp.End, 32);
            w.WriteValueSafe(id); w.WriteValueSafe(at); w.WriteValueSafe(broke); w.WriteValueSafe(Now);
            i.Broadcast(Finish(ref w));
        }

        // ------------------------------------------------------------------ apply (every peer)

        bool ApplyCoconut(Op opRaw, ref FastBufferReader r)
        {
            switch ((CoconutOp)(byte)opRaw)
            {
                case CoconutOp.Fly:
                {
                    var fx = new CoconutFx();
                    r.ReadValueSafe(out fx.id); r.ReadValueSafe(out fx.owner); r.ReadValueSafe(out fx.origin); r.ReadValueSafe(out fx.vel);
                    r.ReadValueSafe(out fx.rot); r.ReadValueSafe(out fx.start);
                    fx.t = fx.start;
                    fx.snaps.Add((fx.start, fx.origin, fx.rot));
                    Coconuts[fx.id] = fx;
                    if (!Debris.Suppressed) fx.view = CoconutView.Create(fx);
                    return true;
                }
                case CoconutOp.Move:
                {
                    r.ReadValueSafe(out int id); r.ReadValueSafe(out Vector3 pos); r.ReadValueSafe(out Quaternion rot); r.ReadValueSafe(out Vector3 vel);
                    r.ReadValueSafe(out bool still); r.ReadValueSafe(out double t);
                    if (!Coconuts.TryGetValue(id, out var fx) || fx.ended >= 0) return true;
                    fx.origin = pos; fx.rot = rot; fx.vel = vel; fx.t = t;
                    fx.snaps.Add((t, pos, rot));
                    while (fx.snaps.Count > 8) fx.snaps.RemoveAt(0);
                    fx.still = false;
                    if (still) { fx.snaps.Clear(); fx.still = true; }
                    return true;
                }
                case CoconutOp.End:
                {
                    r.ReadValueSafe(out int id); r.ReadValueSafe(out Vector3 at); r.ReadValueSafe(out bool broke); r.ReadValueSafe(out double t);
                    if (!Coconuts.TryGetValue(id, out var fx) || fx.ended >= 0) return true;
                    if (!fx.still) CoconutPose(fx, t + CoconutDelay, out _, out fx.rot);
                    fx.origin = at; fx.still = true; fx.snaps.Clear();
                    fx.ended = t; fx.broke = broke;
                    return true;
                }
            }
            return false;
        }

        void AnimateCoconuts(double now)
        {
            if (Coconuts.Count == 0) return;
            _done.Clear();
            foreach (var c in Coconuts.Values) if (c.ended >= 0 && now - c.ended > 1.0) _done.Add(c.id);
            foreach (var id in _done) Coconuts.Remove(id);
        }

        void ClearCoconuts()
        {
            foreach (var c in Coconuts.Values) if (c.view != null) Destroy(c.view.gameObject);
            Coconuts.Clear();
        }
    }
}
