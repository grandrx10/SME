using System.Collections.Generic;
using UnityEngine;

namespace SuddenMageEncounter
{
    /// <summary>
    /// A True Blade cut in flight: Severance's invisible crescent (only a ripple bending the scene behind it, SME/Distort),
    /// sized and turned as its kind is (<see cref="SpellPlans.TrueCutOf"/>), growing as it goes if it grows. It pops
    /// out, flies its range and shrinks away there, or where it was spent.
    /// </summary>
    public class TrueCutView : MonoBehaviour
    {
        static readonly int VisibleId = Shader.PropertyToID("_Visible");
        static Mesh _mesh;
        static Material _mat;

        WorldNet.TrueCutFx _fx;
        SpellPlans.TrueCut _k;
        Renderer _r;
        MaterialPropertyBlock _mpb;

        public static TrueCutView Create(WorldNet.TrueCutFx fx)
        {
            var go = new GameObject("TrueCut") { layer = Layers.Fx };
            go.AddComponent<MeshFilter>().sharedMesh = Crescent;
            var r = go.AddComponent<MeshRenderer>();
            _mat ??= new Material(Shader.Find("SME/Distort") ?? Shader.Find("Universal Render Pipeline/Unlit")) { name = "Distort" };
            r.sharedMaterial = _mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            var v = go.AddComponent<TrueCutView>();
            v._fx = fx;
            v._k = SpellPlans.TrueCutOf(fx.kind);
            v._r = r;
            v._mpb = new MaterialPropertyBlock();
            go.transform.rotation = fx.rot;
            go.transform.localScale = Vector3.zero;
            return v;
        }

        /// <summary>A crescent one unit across from its middle to each tip (Severance's curve), flat in its own XZ plane.</summary>
        static Mesh Crescent
        {
            get
            {
                if (_mesh != null) return _mesh;
                const int n = 28;
                float bow = SpellPlans.SeveranceBow / SpellPlans.SeveranceHalfWidth, thick = 0.9f / SpellPlans.SeveranceHalfWidth;
                var v = new List<Vector3>();
                var uv = new List<Vector2>();
                var t = new List<int>();
                for (int i = 0; i <= n; i++)
                {
                    float s = -1f + 2f * i / n;
                    Vector3 front = new(s, 0f, -bow * s * s);
                    Vector3 back = front - new Vector3(0f, 0f, thick * (1f - s * s));
                    v.Add(back); uv.Add(new Vector2((s + 1f) * 0.5f, 0f));
                    v.Add(front); uv.Add(new Vector2((s + 1f) * 0.5f, 1f));
                    if (i == 0) continue;
                    int k = v.Count - 4;
                    t.Add(k); t.Add(k + 1); t.Add(k + 2);
                    t.Add(k + 1); t.Add(k + 3); t.Add(k + 2);
                }
                _mesh = new Mesh { name = "TrueCrescent" };
                _mesh.SetVertices(v);
                _mesh.SetUVs(0, uv);
                _mesh.SetTriangles(t, 0);
                _mesh.RecalculateBounds();
                return _mesh;
            }
        }

        void LateUpdate()
        {
            double now = WorldNet.Now;
            float t = (float)(now - _fx.start);
            float life = _k.range / _k.speed;
            float end = _fx.ended >= 0 ? Mathf.Min(life, (float)(_fx.ended - _fx.start)) : life;
            if (t > end + 0.15f) { Destroy(gameObject); return; }
            if (t < 0f) { transform.localScale = Vector3.zero; return; }
            float along = _k.speed * Mathf.Min(t, end);
            transform.position = _fx.origin + _fx.rot * Vector3.forward * along;
            float grow = Mathf.Clamp01(t / 0.05f);
            float shrink = 1f - Mathf.Clamp01((t - end) / 0.15f);
            float s = grow * shrink;
            float size = _k.half * SpellPlans.TrueScale(_k, along) * s;
            transform.localScale = new Vector3(size, 1f, Mathf.Max(0.05f, size));
            _r.GetPropertyBlock(_mpb);
            _mpb.SetFloat(VisibleId, s);
            _r.SetPropertyBlock(_mpb);
        }
    }

    public static class TrueBladeVfx
    {
        /// <summary>Level 9: white light gathering on the raised right hand, brighter and brighter, until it points.</summary>
        public static void Glint(ulong caster, double start)
        {
            var c = WorldNet.FindCombatant(caster);
            if (c == null) return;
            float left = Mathf.Max(0.05f, SpellPlans.TrueGlint - (float)(WorldNet.Now - start));
            var charge = ArcaneCharge.Create(() => c != null ? SpellVisuals.RightHand(c) : Vector3.zero,
                () => c != null && c.IsAlive && c.ViewPose == SpellPose.TrueRaise, left, BladeVfx.White, false);
            var go = new GameObject("TrueGlint");
            go.AddComponent<GlintTimer>().Init(charge, left);
        }

        class GlintTimer : MonoBehaviour
        {
            ArcaneCharge _c;
            float _left;
            public void Init(ArcaneCharge c, float left) { _c = c; _left = left; }
            void Update()
            {
                _left -= Time.deltaTime;
                if (_c == null) { Destroy(gameObject); return; }
                if (_left > 0f) return;
                _c.Release();
                Destroy(gameObject);
            }
        }

        /// <summary>Level 13: the ground in the ring gone in a white flash: slashes all through it, the cells rising away.</summary>
        public static void Vaporised(VoxelWorld world, List<VoxelWorld.RemovedCell> removed, Vector3 center, float radius)
        {
            if (removed.Count > 0) VoidRise.Spawn(world, removed, BladeVfx.White, 1500);
            for (int i = 0; i < 18; i++)
            {
                Vector2 d = Random.insideUnitCircle * radius;
                Vector3 p = center + new Vector3(d.x, Random.Range(0.3f, radius * 0.5f), d.y);
                SlashFx.Create(p, Random.onUnitSphere, Random.Range(1.5f, 3f));
            }
            CameraRig.ShakeFrom(center, 0.5f, 0.35f);
        }
    }
}

namespace SuddenMageEncounter
{
    /// <summary>
    /// True Blade 7 and 8 in the air: inked wind lines streaming off the hands and the body's sides as it flies, a puff of
    /// wind now and then, a ring of it on leaving the ground and on the slam. Drawn from the replicated pose (everyone sees it).
    /// </summary>
    public class TrueBodyFx : MonoBehaviour
    {
        Combatant _c;
        Transform _root;
        readonly Transform[] _points = new Transform[4];
        readonly (UnityEngine.TrailRenderer core, UnityEngine.TrailRenderer edge)[] _trails = new (UnityEngine.TrailRenderer, UnityEngine.TrailRenderer)[4];
        float _puffOwed;
        SpellPose _lastPose;
        float _lastPoseTime;

        void Awake() => _c = GetComponent<Combatant>();

        void LateUpdate()
        {
            if (_c == null || !_c.IsSpawned || Debris.Suppressed) { Stop(); return; }
            var pose = _c.ViewPose;
            float t = _c.ViewPoseTime;
            // in the air on its way: 7 after the crouch (the leap), 8 after its crouch (the leap and the float)
            bool flying = _c.IsAlive && _c.Visible && (pose == SpellPose.TrueLeap && t > SpellPlans.HammerCrouch || pose == SpellPose.TrueFloat && t > SpellPlans.TrueWindup);
            bool leftGround = flying && (_lastPose != pose || _lastPoseTime <= (pose == SpellPose.TrueLeap ? SpellPlans.HammerCrouch : SpellPlans.TrueWindup));
            if (leftGround) WindPuff.Create(_c.FeetPosition, 1.1f, 10, 0.45f, true);
            if (pose == SpellPose.TrueSlam && _lastPose != SpellPose.TrueSlam && _c.IsAlive)
            {
                WindPuff.Create(_c.FeetPosition + Vector3.up * 0.2f, 2.2f, 14, 0.5f, true);
                CameraRig.ShakeFrom(_c.FeetPosition, 0.2f, 0.15f);
            }
            _lastPose = pose;
            _lastPoseTime = t;
            if (!flying) { Stop(); return; }
            if (_root == null) Begin();
            Vector3 body = _c.transform.position;
            Vector3 right = Quaternion.Euler(0f, _c.ViewYaw, 0f) * Vector3.right;
            _points[0].position = SpellVisuals.RightHand(_c);
            _points[1].position = SpellVisuals.LeftHand(_c);
            _points[2].position = body + right * 0.35f + Vector3.up * 0.2f;
            _points[3].position = body - right * 0.35f + Vector3.up * 0.2f;
            // the odd swirl of wind round the body as it goes
            _puffOwed += Time.deltaTime * 4f;
            while (_puffOwed >= 1f)
            {
                _puffOwed -= 1f;
                WindPuff.Create(body + Random.insideUnitSphere * 0.4f, 0.6f, 3, 0.35f);
            }
        }

        void Begin()
        {
            _root = new GameObject("TrueWind") { layer = Layers.Fx }.transform;
            for (int i = 0; i < _points.Length; i++)
            {
                _points[i] = new GameObject("Wind") { layer = Layers.Fx }.transform;
                _points[i].SetParent(_root, false);
                _points[i].position = _c.transform.position;
                _trails[i] = ToonLine.Trail(_points[i], i < 2 ? 0.07f : 0.1f, 0.28f);
            }
        }

        void Stop()
        {
            if (_root == null) return;
            foreach (var tr in _trails)
            {
                if (tr.core != null) Glow.DropTrail(tr.core);
                if (tr.edge != null) Glow.DropTrail(tr.edge);
            }
            Destroy(_root.gameObject, 0.5f);
            _root = null;
        }

        void OnDestroy() { if (_root != null) Destroy(_root.gameObject); }
    }
}
