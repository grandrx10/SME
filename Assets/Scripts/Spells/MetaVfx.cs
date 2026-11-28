using System.Collections.Generic;
using UnityEngine;

namespace SuddenMageEncounter
{
    /// <summary>Looks for the Meta cards: everything turquoise, glowing, inked.</summary>
    public static class MetaVfx
    {
        static Color T => SpellPlans.MetaTurquoise;

        /// <summary>AoE: a turquoise ring racing out to exactly its reach, flat on the ground and at chest height.</summary>
        public static void Pulse(Vector3 feet)
        {
            ColorRing.Create(feet + Vector3.up * 0.08f, 0.3f, SpellPlans.PulseRadius, SpellPlans.PulseTime, 0.2f, T);
            ColorRing.Create(feet + Vector3.up * 1.1f, 0.3f, SpellPlans.PulseRadius, SpellPlans.PulseTime * 1.15f, 0.12f, T);
            EnergyBurst.Create(feet + Vector3.up * 0.9f, new EnergyBurst.Settings
            {
                flashSize = 1.1f, flashTime = 0.14f, sparkCount = 12, sparkSize = 0.22f, sparkSpeed = new Vector2(6f, 12f), sparkLife = 0.25f, colour = T,
            });
            CameraRig.ShakeFrom(feet, 0.25f, 0.15f);
        }

        /// <summary>Check Point: someone popped back onto their marker.</summary>
        public static void Return(Vector3 at)
        {
            EnergyBurst.Create(at + Vector3.up * 0.9f, new EnergyBurst.Settings
            {
                flashSize = 1.4f, flashTime = 0.18f, sparkCount = 14, sparkSize = 0.2f, sparkSpeed = new Vector2(3f, 8f), sparkLife = 0.35f, colour = T,
            });
            ColorRing.Create(at + Vector3.up * 0.06f, 0.2f, 1.6f, 0.35f, 0.14f, T);
        }

        /// <summary>Final Form: the change.</summary>
        public static void FinalBurst(Combatant c)
        {
            Vector3 p = c.transform.position;
            EnergyBurst.Create(p + Vector3.up * 0.4f, new EnergyBurst.Settings
            {
                flashSize = 3f, flashTime = 0.3f, sparkCount = 26, sparkSize = 0.35f, sparkSpeed = new Vector2(6f, 14f), sparkLife = 0.5f, colour = T,
            });
            ColorRing.Create(c.FeetPosition + Vector3.up * 0.06f, 0.4f, 4f, 0.45f, 0.25f, T);
            CameraRig.ShakeFrom(p, 0.6f, 0.4f);
        }
    }

    /// <summary>A flat inked ring spreading out over the ground (any colour), thinning to nothing as it goes.</summary>
    public class ColorRing : MonoBehaviour
    {
        ToonLine _line;
        readonly List<Vector3> _pts = new();
        float _age, _r0, _r1, _life, _w;

        public static void Create(Vector3 at, float from, float to, float life, float width, Color colour)
        {
            if (Debris.Suppressed) return;
            var go = new GameObject("Ring") { layer = Layers.Fx };
            go.transform.position = at;
            var r = go.AddComponent<ColorRing>();
            r._r0 = from; r._r1 = to; r._life = life; r._w = width;
            r._line = new ToonLine(go.transform, width, colour);
            r.LateUpdate();
        }

        void LateUpdate()
        {
            _age += Time.deltaTime;
            float u = _age / _life;
            if (u >= 1f) { Destroy(gameObject); return; }
            float e = 1f - (1f - u) * (1f - u);
            Swoosh.Arc(_pts, transform.position, Mathf.Lerp(_r0, _r1, e), 0f, Mathf.PI * 2f, 48);
            _line.SetWidth(_w * (1f - u * u));
            _line.Set(_pts);
        }

        void OnDestroy() => _line?.Destroy();
    }

    /// <summary>
    /// Check Point's spot: no object, just a turquoise ring on the ground there, closing in as its 7 s run out (a small
    /// burst when it's set). Gone: the ring's gone.
    /// </summary>
    public class MarkView : MonoBehaviour
    {
        WorldNet.MarkFx _fx;
        ToonLine _clock;
        readonly List<Vector3> _pts = new();

        public static MarkView Create(WorldNet.MarkFx fx)
        {
            var go = new GameObject("CheckPoint") { layer = Layers.Fx };
            go.transform.position = fx.at;
            var v = go.AddComponent<MarkView>();
            v._fx = fx;
            v._clock = new ToonLine(go.transform, 0.07f, SpellPlans.MetaTurquoise);
            EnergyBurst.Create(fx.at + Vector3.up * 0.2f, EnergyBurst.Small);
            v.LateUpdate();
            return v;
        }

        void LateUpdate()
        {
            double now = WorldNet.Now;
            float t = (float)(now - _fx.start);
            float left = 1f - Mathf.Clamp01(t / SpellPlans.MarkTime);
            Swoosh.Arc(_pts, transform.position + Vector3.up * 0.05f, 0.3f + 0.7f * left, 0f, Mathf.PI * 2f, 36);
            _clock.SetWidth(_fx.ended >= 0 ? 0f : 0.07f * Mathf.Clamp01(t / 0.15f));
            _clock.Set(_pts);
        }

        void OnDestroy() => _clock?.Destroy();
    }

    /// <summary>DoT's orb: a turquoise ball with a trail, homing in (drawn a moment behind the server's).</summary>
    public class DotOrbView : MonoBehaviour
    {
        WorldNet.DotOrbFx _fx;
        Transform _ball;
        TrailRenderer _trail;
        bool _burst;

        public static DotOrbView Create(WorldNet.DotOrbFx fx)
        {
            var go = new GameObject("DotOrb") { layer = Layers.Fx };
            go.transform.position = fx.pos;
            var v = go.AddComponent<DotOrbView>();
            v._fx = fx;
            v._ball = Glow.Piece(go.transform, Glow.SphereMesh, SpellPlans.MetaTurquoise, "Ball");
            v._ball.localScale = Glow.SphereScale(SpellPlans.DotOrbRadius / ForceView.OutlineGrow);
            v._trail = Glow.Trail(go.transform, SpellPlans.MetaTurquoise, 0.25f, SpellPlans.DotOrbRadius * 1.2f);
            return v;
        }

        void LateUpdate()
        {
            transform.position = Vector3.Lerp(transform.position, _fx.pos, 1f - Mathf.Exp(-25f * Time.deltaTime));
            if (_fx.ended < 0) { _ball.localScale = Glow.SphereScale(SpellPlans.DotOrbRadius / ForceView.OutlineGrow) * (1f + 0.12f * Mathf.Sin(Time.time * 18f)); return; }
            if (!_burst)
            {
                _burst = true;
                transform.position = _fx.pos;
                EnergyBurst.Create(_fx.pos, _fx.hit ? EnergyBurst.Impact : EnergyBurst.Small);
                if (_trail != null) { Glow.DropTrail(_trail); _trail = null; }
            }
            float u = Mathf.Clamp01((float)(WorldNet.Now - _fx.ended) / 0.15f);
            _ball.localScale = Glow.SphereScale(SpellPlans.DotOrbRadius / ForceView.OutlineGrow) * (1f - u);
        }
    }

    /// <summary>
    /// Per-body looks of the Meta and Hands states, for everyone, from the replicated BodyStatus: Power-Up's turquoise
    /// streaks off the hands; DoT's dashed turquoise ring turning round the body (as the card's sketch); Final Form's
    /// glowing horns and wings (and its dark skin); Second Wind's little green motes rising. One watcher for all.
    /// </summary>
    public class MetaBodyFx : MonoBehaviour
    {
        class Look
        {
            public TrailRenderer left, right; public Transform lh, rh;
            public Transform ring; public Transform form; public Transform wingL, wingR;
            public bool wasPower, wasFinal; public float nextMote;
        }

        readonly Dictionary<Combatant, Look> _looks = new();
        static readonly Color Heal = new(0.5f, 3f, 0.8f, 1f);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var go = new GameObject("MetaBodyFx") { hideFlags = HideFlags.HideInHierarchy };
            DontDestroyOnLoad(go);
            go.AddComponent<MetaBodyFx>();
        }

        void LateUpdate()
        {
            double now = WorldNet.Now;
            foreach (var c in Combatant.Registry)
            {
                if (c == null || !c.IsSpawned) continue;
                var st = c.Status.Value;
                bool alive = c.IsAlive && !WorldNet.HiddenFromMe(c, now) && c.Visible;
                bool power = alive && st.Power(now), dot = alive && st.Dot(now), final = alive && st.Final, wind = alive && st.Winded(now);
                if (!power && !dot && !final && !wind && !_looks.ContainsKey(c)) continue;
                if (!_looks.TryGetValue(c, out var l)) _looks[c] = l = new Look();
                Power(c, l, power);
                Dot(c, l, dot, now);
                Final(c, l, final);
                if (wind && Time.time >= l.nextMote)
                {
                    l.nextMote = Time.time + 0.35f;
                    EnergyBurst.Create(c.transform.position + Vector3.up * 0.2f + Random.insideUnitSphere * 0.3f, new EnergyBurst.Settings
                    {
                        flashSize = 0.18f, flashTime = 0.12f, sparkCount = 3, sparkSize = 0.08f, sparkSpeed = new Vector2(0.6f, 1.6f), sparkLife = 0.5f, colour = Heal,
                    });
                }
            }
            // bodies gone: their looks too
            if (_looks.Count > 0)
            {
                var gone = new List<Combatant>();
                foreach (var kv in _looks) if (kv.Key == null) gone.Add(kv.Key);
                foreach (var g in gone) _looks.Remove(g);
            }
        }

        void Power(Combatant c, Look l, bool on)
        {
            if (on && !l.wasPower) EnergyBurst.Create(c.transform.position + Vector3.up * 0.2f, new EnergyBurst.Settings
            {
                flashSize = 1.3f, flashTime = 0.16f, sparkCount = 12, sparkSize = 0.2f, sparkSpeed = new Vector2(4f, 9f), sparkLife = 0.3f, colour = SpellPlans.MetaTurquoise,
            });
            l.wasPower = on;
            // one turquoise streak following the body while it lasts
            if (on)
            {
                if (l.rh == null)
                {
                    l.rh = new GameObject("PowerTrail") { layer = Layers.Fx }.transform;
                    l.right = Glow.Trail(l.rh, SpellPlans.MetaTurquoise, 0.3f, 0.35f);
                }
                l.rh.position = c.transform.position + Vector3.up * 0.15f;
            }
            else if (l.rh != null)
            {
                if (l.right != null) Glow.DropTrail(l.right);
                Destroy(l.rh.gameObject, 0.5f);
                l.rh = null;
            }
        }

        void Dot(Combatant c, Look l, bool on, double now)
        {
            if (!on)
            {
                if (l.ring != null) { Destroy(l.ring.gameObject); l.ring = null; }
                return;
            }
            if (l.ring == null)
            {
                l.ring = new GameObject("DotRing") { layer = Layers.Fx }.transform;
                const int Dashes = 12;
                for (int k = 0; k < Dashes; k++)
                {
                    var d = Glow.Piece(l.ring, Glow.CubeMesh, SpellPlans.MetaTurquoise, "Dash");
                    float a = k * 360f / Dashes;
                    d.localRotation = Quaternion.Euler(0f, a, 0f);
                    d.localPosition = d.localRotation * Vector3.forward * 0.85f;
                    d.localScale = new Vector3(0.26f, 0.05f, 0.05f);
                }
            }
            // turning round the body, the dashes thinning as its time runs out
            float left = Mathf.Clamp01((float)(c.Status.Value.DotUntil - now) / SpellPlans.DotTime);
            l.ring.position = c.transform.position + Vector3.up * (0.1f + 0.08f * Mathf.Sin(Time.time * 3f));
            l.ring.rotation = Quaternion.Euler(0f, Time.time * 70f, 0f);
            l.ring.localScale = Vector3.one * (0.6f + 0.4f * left);
        }

        void Final(Combatant c, Look l, bool on)
        {
            if (on != l.wasFinal && c is PlayerController pc) pc.RefreshColor(); // (its skin dark, or its own again)
            if (on && !l.wasFinal) MetaVfx.FinalBurst(c);
            l.wasFinal = on;
            if (!on)
            {
                if (l.form != null) { Destroy(l.form.gameObject); l.form = null; }
                return;
            }
            if (l.form == null) l.form = BuildForm(l);
            float grow = SpellPlans.BodyGrow(c) * SpellPlans.SmallScale(c);
            l.form.SetPositionAndRotation(c.transform.position, Quaternion.Euler(0f, c.ViewYaw, 0f));
            l.form.localScale = Vector3.one * grow;
            // the wings beat slowly
            float flap = Mathf.Sin(Time.time * 3.2f) * 14f;
            l.wingR.localRotation = Quaternion.Euler(0f, -25f + flap, 0f);
            l.wingL.localRotation = Quaternion.Euler(0f, 25f - flap, 0f);
        }

        /// <summary>Two horns on the head and two bat wings on the back (the sketch), turquoise pieces with ink.</summary>
        static Transform BuildForm(Look l)
        {
            var root = new GameObject("FinalForm") { layer = Layers.Fx }.transform;
            var t = SpellPlans.MetaTurquoise;
            for (int s = -1; s <= 1; s += 2)
            {
                var horn = Glow.Piece(root, Glow.PrismMesh, t, "Horn");
                horn.localPosition = new Vector3(0.11f * s, 0.86f, 0.02f);
                horn.localRotation = Quaternion.Euler(-70f, 25f * s, 0f) ;
                horn.localScale = new Vector3(0.16f, 0.16f, 0.36f);
            }
            for (int s = -1; s <= 1; s += 2)
            {
                var wing = new GameObject(s > 0 ? "WingR" : "WingL") { layer = Layers.Fx }.transform;
                wing.SetParent(root, false);
                wing.localPosition = new Vector3(0.12f * s, 0.42f, -0.2f);
                // three long spines fanned out, like the sketch's pointed wing
                for (int k = 0; k < 3; k++)
                {
                    var spine = Glow.Piece(wing, Glow.PrismMesh, t, "Spine");
                    float up = 35f - k * 28f;
                    spine.localRotation = Quaternion.Euler(-up, 90f * s, 0f);
                    float len = 0.95f - k * 0.18f;
                    spine.localPosition = spine.localRotation * Vector3.forward * (len * 0.5f);
                    spine.localScale = new Vector3(0.2f, 0.05f, len);
                }
                if (s > 0) l.wingR = wing; else l.wingL = wing;
            }
            return root;
        }
    }
}
