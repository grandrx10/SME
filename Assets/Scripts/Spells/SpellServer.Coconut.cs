using System.Collections.Generic;
using UnityEngine;

namespace SuddenMageEncounter
{
    /// <summary>
    /// Server rules for the Coconut (a Botany pot): held out, a coconut grows in the pot over 2 s (a tenth of its size to
    /// full); the pot is turned forward, and one shoots out along the aim, then another every 0.5 s (four in all, a
    /// new one growing between). Each is a real physics ball (gravity, bounces, rolls). Hitting an enemy before it's touched
    /// anything: 8, knocked back, ragdolled and dazed (1 s: smeared screen edges, 0.75x speed); then it bounces off.
    /// Once it has touched the ground it lies there (10 s): an enemy stepping on it is ragdolled and takes 5, and it breaks.
    /// Knocked down while holding the pot: no more come. Stopped by barriers and bubbles; The Hierophant sends one back, a
    /// gust turns it, a swarm rock flies at it.
    /// </summary>
    public static partial class SpellServer
    {
        class CoconutState
        {
            public int id; public PlayerController caster; public ulong owner; public Rigidbody body; public double start, landedAt = -1, nextSend;
            public bool touched, armed, resting; public Vector3 lastPos; public int lastGust;
            public bool smashed, smashDue; public Vector3 smashAt, smashDir; // (in flight, it breaks what it first hits)
        }

        /// <summary>Server: tells the coconut's state when its physics body touches something.</summary>
        class CoconutTouch : MonoBehaviour
        {
            public CoconutState s;
            void OnCollisionEnter(Collision c) => Touch(c);
            void OnCollisionStay(Collision c) => Touch(c);
            void Touch(Collision c)
            {
                if (s == null) return;
                // still in flight (not landed yet), hitting the world: it breaks some of what it hit
                if (!s.armed && !s.smashed && c.contactCount > 0 && VoxelWorld.IsVoxelCollider(c.collider))
                {
                    var k = c.GetContact(0);
                    s.smashed = s.smashDue = true;
                    s.smashAt = k.point;
                    s.smashDir = -k.normal;
                }
                s.touched = true;
                for (int i = 0; i < c.contactCount; i++)
                    if (c.GetContact(i).normal.y > 0.5f && !s.armed) { s.armed = true; s.landedAt = WorldNet.Now; }
            }
        }

        static readonly List<CoconutState> CoconutsS = new();
        static PhysicsMaterial _coconutBounce;

        static void ResetCoconuts()
        {
            foreach (var c in CoconutsS) if (c.body != null) Object.Destroy(c.body.gameObject);
            CoconutsS.Clear();
        }

        /// <summary>The pot in the hands: one shoots out when it's due.</summary>
        static void CoconutTick(PotState p, WorldNet.PotFx fx, double now, float t)
        {
            if (p.caster == null) return;
            bool held = p.phase == WorldNet.PotHeld;
            if (!held && p.body == null) return;
            while (p.shots < SpellPlans.CoconutShots && t >= SpellPlans.CoconutFirst + p.shots * SpellPlans.CoconutEvery)
            {
                p.shots++;
                if (held) ShootCoconut(p.caster, fx, now);
                else PopCoconut(p, now);
            }
        }

        static void ShootCoconut(PlayerController caster, WorldNet.PotFx fx, double now)
        {
            float R = SpellPlans.CoconutRadius;
            // out of the top of the turned pot, lobbed to come down on what the centre dot is on
            Vector3 pot = WorldNet.PotPosition(fx, now);
            Vector3 dir = SpellPlans.CoconutAim(caster, pot);
            Vector3 from = pot + dir * (PotModel.PlantOffset(SpellPlans.PotCoconut).y + R);
            dir = SpellPlans.CoconutAim(caster, from);
            if (Physics.CheckSphere(from, R, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore)) from = caster.transform.position + Vector3.up * 0.4f;
            LaunchCoconut(caster, from, dir, SpellPlans.CoconutSpeed, now);
        }

        /// <summary>A set-down pot: the coconut pops out of its top, upward (its up) and a random way off it.</summary>
        static void PopCoconut(PotState p, double now)
        {
            float R = SpellPlans.CoconutRadius;
            Vector3 up = p.body.rotation * Vector3.up;
            Vector3 side = Vector3.Cross(up, Random.onUnitSphere);
            if (side.sqrMagnitude < 1e-4f) side = p.body.rotation * Vector3.right;
            Vector3 dir = Quaternion.AngleAxis(Random.Range(SpellPlans.CoconutPopCone * 0.25f, SpellPlans.CoconutPopCone), side.normalized) * up;
            Vector3 from = p.body.position + up * (PotModel.PlantOffset(SpellPlans.PotCoconut).y + R);
            LaunchCoconut(p.caster, from, dir, SpellPlans.CoconutSpeed * SpellPlans.CoconutPopSpeed, now);
        }

        static void LaunchCoconut(PlayerController caster, Vector3 from, Vector3 dir, float speed, double now)
        {
            float R = SpellPlans.CoconutRadius;
            Vector3 vel = dir * speed;
            Quaternion rot = Quaternion.LookRotation(dir);

            var go = new GameObject("CoconutBody") { layer = Layers.Fx }; // (FX: hits the world, not bodies: those are swept for)
            go.transform.SetPositionAndRotation(from, rot);
            _coconutBounce ??= new PhysicsMaterial("CoconutBounce")
            {
                bounciness = SpellPlans.CoconutBounce, bounceCombine = PhysicsMaterialCombine.Maximum,
                dynamicFriction = 0.6f, staticFriction = 0.6f,
            };
            var col = go.AddComponent<SphereCollider>();
            col.radius = R;
            col.sharedMaterial = _coconutBounce;
            var rb = go.AddComponent<Rigidbody>();
            rb.mass = 1f;
            rb.linearDamping = 0.05f;
            rb.angularDamping = 0.6f;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rb.linearVelocity = vel;
            // spinning end over end as it flies (forward, as if rolling), with a little wobble of its own
            rb.maxAngularVelocity = 30f;
            Vector3 side = Vector3.Cross(Vector3.up, dir);
            if (side.sqrMagnitude < 1e-4f) side = Quaternion.Euler(0f, caster.ViewYaw, 0f) * Vector3.right;
            rb.angularVelocity = side.normalized * SpellPlans.CoconutSpin + Random.insideUnitSphere * (SpellPlans.CoconutSpin * 0.25f);
            go.AddComponent<ConstantForce>().force = Vector3.down * (rb.mass * Mathf.Max(0f, SpellPlans.CoconutGravity - Physics.gravity.magnitude));

            int id = WorldNet.ServerCoconut(caster.NetworkObjectId, from, vel, rot);
            if (id == 0) { Object.Destroy(go); return; }
            var s = new CoconutState { id = id, caster = caster, owner = caster.NetworkObjectId, body = rb, start = now, lastPos = from, nextSend = now };
            go.AddComponent<CoconutTouch>().s = s;
            CoconutsS.Add(s);
        }

        static void TickCoconuts(double now)
        {
            float R = SpellPlans.CoconutRadius;
            for (int i = CoconutsS.Count - 1; i >= 0; i--)
            {
                if (i >= CoconutsS.Count) continue;
                var s = CoconutsS[i];
                if (s.body == null) { CoconutsS.RemoveAt(i); WorldNet.ServerCoconutEnd(s.id, s.lastPos, false); continue; }
                Vector3 pos = s.body.position;
                if (s.smashDue) { s.smashDue = false; SmashCoconut(s); }
                if (!s.armed && now > s.start + SpellPlans.CoconutFlyMax || s.armed && now > s.landedAt + SpellPlans.CoconutLinger
                    || pos.y < Practice.KillYAt(pos) - 5f) { EndCoconut(s, pos, false); continue; }

                if (!s.touched && FlyCoconut(s, pos, R, now)) continue;
                if (s.armed && SteppedOn(s, pos, R)) continue;

                // told to everyone while it moves; once when it comes to rest
                bool moving = s.body.linearVelocity.sqrMagnitude > 0.01f || s.body.angularVelocity.sqrMagnitude > 0.05f;
                if (moving && now >= s.nextSend)
                {
                    s.nextSend = now + 1.0 / 30.0;
                    s.resting = false;
                    WorldNet.ServerCoconutMove(s.id, pos, s.body.rotation, s.body.linearVelocity, false);
                }
                else if (!moving && !s.resting)
                {
                    s.resting = true;
                    WorldNet.ServerCoconutMove(s.id, pos, s.body.rotation, Vector3.zero, true);
                }
                s.lastPos = pos;
            }
        }

        /// <summary>Not touched anything yet: blocked, or a direct hit on an enemy. True: it's gone.</summary>
        static bool FlyCoconut(CoconutState s, Vector3 pos, float R, double now)
        {
            if (BarrierBlocks(s.owner, pos, R)) { EndCoconut(s, pos, true); return true; }
            var bubble = BubbleBlocking(s.owner, pos, R);
            if (bubble != null) { HurtBubble(bubble, SpellPlans.CoconutDamage, pos); EndCoconut(s, pos, true); return true; }
            Vector3 step = pos - s.lastPos;
            float dist = step.magnitude;
            if (dist < 1e-4f) return false;
            Vector3 dir = step / dist;
            if (!SweepBall(s.owner, s.lastPos, dir, dist, R, out var hit, out var victim) || victim == null) return false;
            if (s.caster != null && (victim == s.caster || Combatant.Allies(s.caster, victim))) return false;
            Vector3 flat = new Vector3(dir.x, 0f, dir.z);
            flat = flat.sqrMagnitude > 0.01f ? flat.normalized : Vector3.forward;
            Hit(victim, s.caster, SpellPlans.CoconutDamage, hit.point, flat * SpellPlans.CoconutKnock + Vector3.up * SpellPlans.CoconutKnockUp,
                SpellPlans.CoconutRagdoll, from: s.lastPos);
            // it bounces off them
            s.touched = true;
            s.body.position = s.lastPos;
            s.body.linearVelocity = -flat * (SpellPlans.CoconutSpeed * 0.2f) + Vector3.up * 3f;
            return false;
        }

        /// <summary>Lying on the ground: an enemy stepping on it is ragdolled, hurt, and it breaks. True: it's gone.</summary>
        static bool SteppedOn(CoconutState s, Vector3 pos, float R)
        {
            foreach (var o in Combatant.Registry.ToArray())
            {
                if (o == null || !o.IsAlive || Folded(o) || o == s.caster || s.caster != null && Combatant.Allies(s.caster, o)) continue;
                Vector3 d = pos - o.FeetPosition;
                if (new Vector2(d.x, d.z).magnitude > R + 0.3f || d.y < -0.3f || d.y > R * 2f + 0.3f) continue;
                Hit(o, s.caster, SpellPlans.CoconutStepDamage, pos, Vector3.up * SpellPlans.CoconutStepUp, SpellPlans.CoconutStepRagdoll, from: pos);
                EndCoconut(s, pos, true);
                return true;
            }
            return false;
        }

        static readonly List<Vector3Int> _smashCells = new();

        /// <summary>In flight, it hit the world: what's breakable within a little ball where it struck is smashed out.</summary>
        static void SmashCoconut(CoconutState s)
        {
            var w = VoxelWorld.Current;
            if (w == null) return;
            float r = SpellPlans.CoconutSmash, S = VoxelWorld.Size;
            Vector3 mid = s.smashAt + s.smashDir * (r * 0.5f);
            var lo = w.CellOf(mid - Vector3.one * r);
            var hi = w.CellOf(mid + Vector3.one * r);
            _smashCells.Clear();
            for (int x = lo.x; x <= hi.x; x++)
            for (int y = lo.y; y <= hi.y; y++)
            for (int z = lo.z; z <= hi.z; z++)
            {
                var c = new Vector3Int(x, y, z);
                ushort v = w.Get(c);
                if (v == 0 || w.IsIndestructible(v) || (w.CellCenter(c) - mid).sqrMagnitude > (r + S * 0.25f) * (r + S * 0.25f)) continue;
                _smashCells.Add(c);
            }
            if (_smashCells.Count > 0) WorldNet.ServerSpinSmash(new List<Vector3Int>(_smashCells), s.smashDir);
        }

        static void EndCoconut(CoconutState s, Vector3 at, bool broke)
        {
            if (!CoconutsS.Remove(s)) return;
            if (s.body != null) Object.Destroy(s.body.gameObject);
            WorldNet.ServerCoconutEnd(s.id, at, broke);
        }

        /// <summary>A gust turns flying coconuts its way (as its caster's own).</summary>
        static void RedirectCoconuts(GustState g, System.Func<Vector3, float, bool> inside)
        {
            float R = SpellPlans.CoconutRadius;
            foreach (var s in CoconutsS)
            {
                if (s.touched || s.body == null || s.lastGust == g.id || !inside(s.body.position, R)) continue;
                s.lastGust = g.id;
                s.caster = g.caster;
                s.owner = g.caster.NetworkObjectId;
                s.body.linearVelocity = g.dir * SpellPlans.CoconutSpeed + Vector3.up * 2f;
            }
        }

        /// <summary>The Hierophant's wall sends flying coconuts back (as its caster's own).</summary>
        static void ReflectCoconuts(HierophantState h, ulong me)
        {
            float R = SpellPlans.CoconutRadius;
            foreach (var s in CoconutsS)
            {
                if (s.touched || s.body == null || s.owner == me) continue;
                if (!SpellPlans.HierophantTouch(s.lastPos, s.body.position, R, h.center, h.rot, out var at, out var n)) continue;
                Vector3 v = s.body.linearVelocity;
                if (Vector3.Dot(v, n) >= 0f) continue;
                s.owner = me;
                s.caster = h.caster;
                s.body.position = at + n * (R + 0.05f);
                s.body.linearVelocity = SpellPlans.Reflect(v, n);
                s.lastPos = s.body.position;
                WorldNet.ServerHierophantReflect(h.id, at);
            }
        }

        /// <summary>Flying coconuts, for Rock Swarm to fly at (or duck out of the way of).</summary>
        static void GatherCoconutShots(List<Shot> into)
        {
            foreach (var s in CoconutsS)
                if (!s.touched && s.body != null)
                    into.Add(new Shot { kind = ShotKind.Coconut, id = s.id, owner = s.owner, radius = SpellPlans.CoconutRadius });
        }

        static CoconutState FindCoconut(int id) => CoconutsS.Find(x => x.id == id);

        static Vector3 CoconutAt(int id, double t, double now)
        {
            var s = FindCoconut(id);
            if (s == null || s.body == null) return Vector3.positiveInfinity;
            float dt = (float)(t - now);
            return s.body.position + s.body.linearVelocity * dt + Vector3.down * (0.5f * SpellPlans.CoconutGravity * dt * dt);
        }

        /// <summary>A practice chamber is being reset: its coconuts (and this player's) go.</summary>
        static void ClearCoconuts(PlayerController pc, System.Func<Vector3, bool> inside)
        {
            foreach (var s in CoconutsS.ToArray())
                if (s.caster == pc || s.body != null && inside(s.body.position)) EndCoconut(s, s.body != null ? s.body.position : s.lastPos, false);
        }
    }
}
