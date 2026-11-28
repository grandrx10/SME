using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace SuddenMageEncounter
{
    /// <summary>
    /// Ares (Pantheon): a dummy of his own kind, transformed as Strength does (for good), red, 300 health. He comes down out
    /// of the sky, then goes for the nearest player he can see (the one who called him too), smashing through any wall he
    /// walks into, and takes turns at Descending Hammer and Hammer Spin (uncharged, half its length, at a quarter of the speed) (Flowing Cut, full
    /// charge), each when they're in its reach. He can be hurt, thrown and ragdolled (a throw stops whatever he was doing).
    /// The rules of each move are SpellServer's (SpellServer.Ares.cs); here is only how his body moves through them.
    /// </summary>
    public partial class TestDummy
    {
        /// <summary>Server: every Ares there is.</summary>
        public static readonly List<TestDummy> AllAres = new();

        public bool IsAres => IsSpawned && _kind.Value == DummyKind.Ares;
        /// <summary>Server: who called him (he goes for them like anyone else).</summary>
        [System.NonSerialized] public PlayerController Summoner;

        readonly NetworkVariable<byte> _aresPose = new();
        readonly NetworkVariable<double> _aresPoseAt = new();

        enum AresMove : byte { None, Falling, Leap, Spin }
        AresMove _move;
        int _nextMove;
        double _moveAt, _restUntil;
        Vector3 _moveFrom, _moveTo, _moveDir;
        float _moveTime, _aresBreakAt;

        SpellPose AresPose => (SpellPose)_aresPose.Value;
        float AresPoseTime => (float)(WorldNet.Now - _aresPoseAt.Value);

        void SetAresPose(SpellPose p)
        {
            _aresPose.Value = (byte)p;
            _aresPoseAt.Value = WorldNet.Now;
        }

        /// <summary>
        /// Server: Ares comes down out of the sky onto <paramref name="land"/> (feet), facing <paramref name="yaw"/>, called by
        /// <paramref name="summoner"/>.
        /// </summary>
        public static TestDummy ServerSpawnAres(Vector3 land, float yaw, PlayerController summoner)
        {
            var prefab = Practice.DummyPrefab();
            if (prefab == null) { Debug.LogWarning("[SME] No TestDummy in the network prefab list: Ares has no body."); return null; }
            Vector3 hips = land + Vector3.up * (HipHeight0 + SpellPlans.AresSky);
            var go = Instantiate(prefab, hips, Quaternion.Euler(0f, yaw, 0f));
            var d = go.GetComponent<TestDummy>();
            d.PracticeSlot = Practice.SlotAt(land);
            d.Temporary = true;
            d.Summoner = summoner;
            go.GetComponent<NetworkObject>().Spawn(true);
            d._kind.Value = DummyKind.Ares;
            double now = WorldNet.Now;
            d.Status.Value = new BodyStatus { StrongFrom = now, StrongUntil = now + 1e7 }; // (transformed for good)
            d.ServerRevive();
            d._vel = Vector3.zero;
            d._ragdoll = d._carried = d._lunging = false;
            d._combo.Reset();
            d.transform.SetPositionAndRotation(hips, Quaternion.Euler(0f, yaw, 0f));
            d._netPos.Value = hips;
            d._netVel.Value = Vector3.down * SpellPlans.AresFall;
            d._netRagdoll.Value = false;
            d._move = AresMove.Falling;
            d._moveTo = land;
            d._nextMove = 0;
            d.SetAresPose(SpellPose.HammerLeap);
            AllAres.RemoveAll(a => a == null || !a.IsSpawned);
            AllAres.Add(d);
            return d;
        }

        void AresSetPos(Vector3 pos, Vector3 vel)
        {
            transform.position = pos;
            _vel = vel;
            if (_netPos.Value != pos) _netPos.Value = pos;
            if (_netVel.Value != vel) _netVel.Value = vel;
            if (_netRagdoll.Value != _ragdoll) _netRagdoll.Value = _ragdoll;
        }

        /// <summary>Server: in the middle of one of his moves (he moves himself). True: nothing else moves him this frame.</summary>
        bool AresMoving(float dt)
        {
            if (_move == AresMove.None) return false;
            double now = WorldNet.Now;
            Vector3 pos = transform.position;
            if (_move == AresMove.Falling)
            {
                // straight down out of the sky through anything breakable, onto the spot
                Vector3 next = pos + Vector3.down * (SpellPlans.AresFall * dt);
                float landHips = _moveTo.y + HipHeight;
                if (next.y <= landHips)
                {
                    next.y = landHips;
                    _move = AresMove.None;
                    _ragdoll = false;
                    AresSetPos(next, Vector3.zero);
                    _grounded = true;
                    SetAresPose(SpellPose.HammerSlam);
                    _restUntil = now + 1.0;
                    SpellServer.AresLanded(this, Summoner, _moveTo);
                    return true;
                }
                if (next.y - HipHeight > _moveTo.y + 0.4f) SpellServer.AresBreak(pos, next, SpellPlans.AresSmash, Vector3.down);
                _ragdoll = false;
                AresSetPos(next, Vector3.down * SpellPlans.AresFall);
                return true;
            }
            // thrown out of it: it's over
            if (_ragdoll)
            {
                if (_move == AresMove.Spin) SpellServer.AresSpinEnd(this);
                _move = AresMove.None;
                SetAresPose(SpellPose.None);
                _restUntil = now + SpellPlans.AresRest;
                return false;
            }
            float t = (float)(now - _moveAt);
            if (_move == AresMove.Leap)
            {
                if (t < SpellPlans.HammerCrouch) { AresSetPos(pos, Vector3.zero); return true; } // down on one knee
                float u = Mathf.Clamp01((t - SpellPlans.HammerCrouch) / _moveTime);
                Vector3 next = Vector3.Lerp(_moveFrom, _moveTo, u) + Vector3.up * (4f * SpellPlans.AresLeapUp * u * (1f - u));
                SpellServer.AresBreak(pos, next, 0.9f, next - pos); // (through anything breakable in the way)
                if (u >= 1f)
                {
                    _move = AresMove.None;
                    AresSetPos(next, Vector3.zero);
                    _grounded = true;
                    SetAresPose(SpellPose.HammerSlam);
                    SpellServer.AresSlam(this, next + Vector3.down * HipHeight);
                    _restUntil = now + SpellPlans.AresRest;
                    return true;
                }
                _grounded = false;
                AresSetPos(next, (next - pos) / Mathf.Max(dt, 1e-3f));
                return true;
            }
            // the spin: along its line at its pace, on the ground (stopped at the arena's edge)
            if (t >= _moveTime)
            {
                _move = AresMove.None;
                SetAresPose(SpellPose.None);
                _restUntil = now + SpellPlans.AresRest;
                return false;
            }
            {
                Vector3 flat = _moveFrom + _moveDir * (SpellPlans.SpinEase(t / _moveTime) * SpellPlans.AresSpinRange);
                Vector3 next = new(flat.x, pos.y, flat.z);
                if (ArenaLimits.Outside(next, 2f) || SpinStopped(pos, next))
                {
                    SpellServer.AresSpinEnd(this);
                    _move = AresMove.None;
                    SetAresPose(SpellPose.None);
                    _restUntil = now + SpellPlans.AresRest;
                    return false;
                }
                if (Physics.Raycast(next + Vector3.up * 1.2f, Vector3.down, out var g, HipHeight + 2.4f, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore))
                    next.y = g.point.y + HipHeight;
                _grounded = true;
                AresSetPos(next, (next - pos) / Mathf.Max(dt, 1e-3f));
                return true;
            }
        }

        /// <summary>The nearest player he can see (not hidden in wheat), in his own practice chamber if he's in one.</summary>
        PlayerController AresTarget(Vector3 pos)
        {
            PlayerController best = null;
            float bestD = float.MaxValue;
            double now = WorldNet.Now;
            foreach (var c in Registry)
            {
                if (c is not PlayerController pc || !pc.IsAlive || !pc.Visible || pc.InPracticeChamber != InPracticeChamber) continue;
                if (WorldNet.InWheat(pc, now)) continue;
                float d = (pc.transform.position - pos).magnitude;
                if (d < bestD) { bestD = d; best = pc; }
            }
            return best;
        }

        /// <summary>Server: on his feet: at the nearest player; the next of his moves as soon as they're in its reach.</summary>
        void AresThink(Vector3 pos)
        {
            var target = AresTarget(pos);
            if (target == null) { _vel.x = _vel.z = 0f; return; }
            Vector3 to = target.FeetPosition - (pos + Vector3.down * HipHeight);
            Vector3 flat = new(to.x, 0f, to.z);
            float dist = flat.magnitude;
            if (dist > 0.01f) transform.rotation = Quaternion.LookRotation(flat);
            double now = WorldNet.Now;
            if (now >= _restUntil && _grounded && AresPose != SpellPose.None && AresPoseTime > 0.6f) SetAresPose(SpellPose.None);
            if (now >= _restUntil && _grounded && TryAresMove(_nextMove, target, flat, dist, pos))
            {
                _nextMove = (_nextMove + 1) % 2; // (Descending Hammer and Hammer Spin, turn about: Flowing Cut is out of his moves)
                _vel.x = _vel.z = 0f;
                return;
            }
            MaybeHop(target.FeetPosition, pos);
            Vector3 walk = dist > 1.2f ? flat / dist * SpellPlans.AresWalk : Vector3.zero;
            _vel.x = walk.x;
            _vel.z = walk.z;
        }

        bool TryAresMove(int k, PlayerController target, Vector3 flat, float dist, Vector3 pos)
        {
            double now = WorldNet.Now;
            Vector3 dir = dist > 0.01f ? flat / dist : transform.forward;
            switch (k)
            {
                case 0: // Descending Hammer: a leap that comes down on them
                {
                    if (dist > SpellPlans.AresLeapRange) return false;
                    Vector3 feet = target.FeetPosition;
                    if (Physics.Raycast(feet + Vector3.up * 1f, Vector3.down, out var g, 6f, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore)) feet = g.point;
                    _move = AresMove.Leap;
                    _moveAt = now;
                    _moveFrom = pos;
                    _moveTo = feet + Vector3.up * HipHeight;
                    _moveTime = Mathf.Max(0.5f, dist / SpellPlans.AresLeapSpeed);
                    SetAresPose(SpellPose.HammerLeap);
                    return true;
                }
                case 1: // Hammer Spin: straight at them, its full length
                {
                    if (dist > SpellPlans.AresSpinRange) return false;
                    _moveTime = SpellServer.AresSpin(this, dir, out _moveFrom, out _);
                    _moveDir = dir;
                    _move = AresMove.Spin;
                    _moveAt = now;
                    SetAresPose(SpellPose.HammerSpin);
                    return true;
                }
                default: // Flowing Cut: through them, its full length
                {
                    if (dist > SpellPlans.AresFlowRange) return false;
                    float yaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
                    Vector3 arrive = SpellServer.AresFlow(this, yaw);
                    AresSetPos(arrive + Vector3.up * HipHeight, Vector3.zero);
                    SetAresPose(SpellPose.FlowStrike);
                    _restUntil = now + SpellPlans.AresRest;
                    return true;
                }
            }
        }

        /// <summary>
        /// Server: does something his spin can't smash stand in the way from <paramref name="pos"/> to <paramref name="next"/>
        /// (hips)? As a player's spin: what isn't voxels (or is unbreakable) stops it; breakable voxels in the hammer's sweep
        /// are smashed out as it comes (SpellServer.TickSpins), so they don't; anything else breakable that's in the way of
        /// the body (above or below the sweep, above a step) stops it too.
        /// </summary>
        bool SpinStopped(Vector3 pos, Vector3 next)
        {
            Vector3 step = next - pos;
            step.y = 0f;
            float dist = step.magnitude;
            if (dist < 1e-4f) return false;
            Vector3 feet = pos + Vector3.down * HipHeight;
            const float r = 0.35f;
            Vector3 low = feet + Vector3.up * (0.5f + r), high = feet + Vector3.up * (1.8f - r);
            int n = Physics.CapsuleCastNonAlloc(low, high, r, step / dist, _spinHits, dist + 0.05f, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore);
            var w = VoxelWorld.Current;
            for (int i = 0; i < n; i++)
            {
                var h = _spinHits[i];
                if (h.collider == null || h.distance <= 0f) continue; // (not what he starts out touching)
                if (w == null || !VoxelWorld.IsVoxelCollider(h.collider)) return true; // (not voxels at all: an ignored or solid piece of the arena)
                Vector3 at = h.point;
                var c = w.CellOf(at - h.normal * 0.05f);
                ushort v = w.Get(c);
                if (v == 0) continue; // (already smashed: its collider hasn't caught up)
                if (w.IsIndestructible(v)) return true;
                float up = w.CellCenter(c).y - _moveFrom.y;
                if (up < SpellPlans.SpinBandLow - 0.15f || up > SpellPlans.SpinBandHigh + 0.15f) return true; // (out of the hammer's sweep: it isn't smashed)
            }
            return false;
        }

        static readonly RaycastHit[] _spinHits = new RaycastHit[16];
        float _aresHopAt;

        /// <summary>Server: his target is up above him: now and then (at random) a hop up after them.</summary>
        void MaybeHop(Vector3 targetFeet, Vector3 pos)
        {
            if (!_grounded || Time.time < _aresHopAt) return;
            if (targetFeet.y - (pos.y - HipHeight) < SpellPlans.AresHopAbove) return;
            _aresHopAt = Time.time + Random.Range(SpellPlans.AresHopEvery * 0.4f, SpellPlans.AresHopEvery * 1.6f);
            if (Random.value > 0.55f) return;
            _vel.y = SpellPlans.AresHop;
            _grounded = false;
        }

        float _aresFlyBreakAt;

        /// <summary>Server: in the air (a hop): anything breakable in the way of his body, going on or up, is smashed out.</summary>
        void AresBreakFlying(Vector3 pos)
        {
            if (Time.time < _aresFlyBreakAt) return;
            Vector3 d = new(_vel.x, Mathf.Max(0f, _vel.y), _vel.z);
            if (d.sqrMagnitude < 0.5f) return;
            _aresFlyBreakAt = Time.time + 0.1f;
            d.Normalize();
            Vector3 feet = pos + Vector3.down * HipHeight;
            SpellServer.AresBreak(feet + d * 0.5f + Vector3.up * 0.4f, feet + d * 0.5f + Vector3.up * 2.5f, 0.75f, d);
        }

        /// <summary>Server: walking into a wall: it's smashed out of his way (true: wait for it to go).</summary>
        bool AresBreakAhead(Vector3 pos, Vector3 dir)
        {
            if (Time.time < _aresBreakAt) return false;
            _aresBreakAt = Time.time + 0.2f;
            Vector3 feet = pos + Vector3.down * HipHeight;
            Vector3 ahead = dir * 0.55f;
            SpellServer.AresBreak(feet + ahead + Vector3.up * 0.35f, feet + ahead + Vector3.up * 2.4f, 0.75f, dir);
            return true;
        }
    }
}
