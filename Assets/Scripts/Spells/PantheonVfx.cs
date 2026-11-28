using System.Collections.Generic;
using UnityEngine;

namespace SuddenMageEncounter
{
    // ====================================================================== the Chromatist's music notes

    /// <summary>
    /// The music notes from The Last Chromatist (the user's own ProBuilder models, Resources/VFX/NoteSingle and Note),
    /// rebuilt once as plain meshes, each piece a glowing shape with an ink hull, 1 m tall and centred.
    /// </summary>
    public static class NoteModel
    {
        static readonly GameObject[] Templates = new GameObject[2];

        /// <summary>A fresh note (<paramref name="pair"/>: the beamed double note), tinted <paramref name="colour"/>, 1 m tall.</summary>
        public static GameObject Spawn(bool pair, Color colour)
        {
            var t = Template(pair ? 1 : 0, pair ? "VFX/Note" : "VFX/NoteSingle");
            var go = Object.Instantiate(t);
            go.name = pair ? "Note" : "NoteSingle";
            go.SetActive(true);
            _ink ??= new MaterialPropertyBlock();
            foreach (var r in go.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (r.sharedMaterial == Glow.Shared) Glow.Tint(r, colour);
                else if (r.sharedMaterial == Glow.Hull)
                {
                    r.GetPropertyBlock(_ink);
                    _ink.SetFloat("_Width", InkWidth);
                    r.SetPropertyBlock(_ink);
                }
            }
            return go;
        }

        static GameObject Template(int k, string path)
        {
            if (Templates[k] != null) return Templates[k];
            var root = new GameObject(path + " (template)") { layer = Layers.Fx, hideFlags = HideFlags.HideAndDontSave };
            root.SetActive(false);
            Object.DontDestroyOnLoad(root);
            Templates[k] = root;
            var prefab = Resources.Load<GameObject>(path);
            if (prefab == null)
            {
                Debug.LogWarning($"[SME] Resources/{path} is missing: no music notes.");
                return root;
            }
            // instantiated (active) so ProBuilder builds the meshes, copied out, then thrown away
            var src = Object.Instantiate(prefab);
            Matrix4x4 toRoot = src.transform.worldToLocalMatrix;
            var parts = new List<(Mesh mesh, Matrix4x4 m)>();
            Bounds all = default;
            bool any = false;
            foreach (var mf in src.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                var m = toRoot * mf.transform.localToWorldMatrix;
                // each piece centred on its own middle (the ink hull swells out from the mesh's origin)
                var mesh = Object.Instantiate(mf.sharedMesh);
                var v = mesh.vertices;
                Vector3 mid = mesh.bounds.center;
                for (int i = 0; i < v.Length; i++) v[i] -= mid;
                mesh.vertices = v;
                mesh.RecalculateBounds();
                m = m * Matrix4x4.Translate(mid);
                parts.Add((mesh, m));
                foreach (var c in Corners(mesh.bounds))
                {
                    var p = m.MultiplyPoint3x4(c);
                    if (!any) { all = new Bounds(p, Vector3.zero); any = true; }
                    else all.Encapsulate(p);
                }
            }
            Object.Destroy(src);
            if (!any) return root;
            // 1 m tall, its middle on the origin
            float s = 1f / Mathf.Max(0.01f, all.size.y);
            var norm = Matrix4x4.Scale(Vector3.one * s) * Matrix4x4.Translate(-all.center);
            foreach (var (mesh, m) in parts)
            {
                // its turn and size baked into the mesh: the ink hull swells by a share of the piece's scale, and these
                // pieces are tiny meshes that the prefab blew up (a thick, clumsy outline)
                var mm = norm * m;
                var v = mesh.vertices;
                for (int i = 0; i < v.Length; i++) v[i] = mm.MultiplyVector(v[i]);
                mesh.vertices = v;
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                var piece = Glow.Piece(root.transform, mesh, SpellPlans.SongGold, "Piece");
                piece.localPosition = mm.GetColumn(3);
            }
            return root;
        }

        /// <summary>The ink round a note: a fine line (a share of the note's own size).</summary>
        const float InkWidth = 0.03f;
        static MaterialPropertyBlock _ink;

        static IEnumerable<Vector3> Corners(Bounds b)
        {
            for (int i = 0; i < 8; i++)
                yield return b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
        }
    }

    /// <summary>
    /// One note in the air, moving as the Chromatist's do (SoundNote): drifting, bobbing and rocking side to side, always
    /// facing the camera, then popping (a swell, then shrinking to nothing).
    /// </summary>
    public class NoteFx : MonoBehaviour
    {
        Vector3 _pos, _vel;
        float _age, _life, _size, _phase;
        const float BobHeight = 0.12f, BobRate = 2.5f, Rock = 15f, Pop = 0.18f;
        static readonly Quaternion ModelTurn = Quaternion.Euler(0f, 90f, 0f); // the model turned a quarter round (about up) to face the camera

        public static void Create(Vector3 at, Vector3 vel, float size, float life, Color colour)
        {
            if (Debris.Suppressed) return;
            var go = NoteModel.Spawn(Random.value < 0.5f, colour);
            var n = go.AddComponent<NoteFx>();
            n._pos = at; n._vel = vel; n._size = size; n._life = life; n._phase = Random.value * Mathf.PI * 2f;
            n.LateUpdate();
        }

        void LateUpdate()
        {
            _age += Time.deltaTime;
            if (_age >= _life + Pop) { Destroy(gameObject); return; }
            _pos += _vel * Time.deltaTime;
            _vel *= Mathf.Exp(-1.2f * Time.deltaTime);
            float bob = Mathf.Sin(_phase + _age * BobRate * Mathf.PI * 2f);
            float rock = Mathf.Sin(_phase + _age * BobRate * Mathf.PI) * Rock;
            var cam = Camera.main;
            Quaternion facing = cam != null ? cam.transform.rotation : Quaternion.identity;
            facing *= Quaternion.Euler(0f, 0f, rock) * ModelTurn; // (as the Chromatist's modelRotation)
            // springs in, then the pop: a swell, then gone
            float s = Mathf.Clamp01(_age / 0.12f);
            if (_age > _life)
            {
                float t = (_age - _life) / Pop;
                s = t < 0.3f ? Mathf.Lerp(1f, 1.35f, t / 0.3f) : Mathf.Lerp(1.35f, 0f, (t - 0.3f) / 0.7f);
            }
            transform.SetPositionAndRotation(_pos + Vector3.up * (bob * BobHeight), facing);
            transform.localScale = Vector3.one * (_size * Mathf.Max(0.001f, s));
        }
    }

    // ====================================================================== Zeus

    /// <summary>
    /// Zeus: yellow rune circles written onto the ground one after another round the caster; each, once written, is struck
    /// by a jagged inked bolt from the sky and bursts. The circle then shrinks away.
    /// </summary>
    public class ZeusView : MonoBehaviour
    {
        WorldNet.ZeusFx _fx;
        RuneDrawing[] _circles;

        public static ZeusView Create(WorldNet.ZeusFx fx)
        {
            var go = new GameObject("Zeus") { layer = Layers.Fx };
            var v = go.AddComponent<ZeusView>();
            v._fx = fx;
            v._circles = new RuneDrawing[fx.spots.Length];
            for (int k = 0; k < fx.spots.Length; k++)
            {
                var c = new GameObject("Circle") { layer = Layers.Fx };
                c.transform.SetParent(go.transform, false);
                c.transform.position = fx.spots[k] + Vector3.up * 0.07f;
                var d = new RuneDrawing(c);
                d.AddRune(JudgmentView.CircleStrokes(), SpellPlans.ZeusCircleRadius * 2f, 0.07f);
                d.Progress = 0f;
                d.SetColour(SpellPlans.ZeusYellow);
                c.SetActive(false);
                v._circles[k] = d;
            }
            v.LateUpdate();
            return v;
        }

        void LateUpdate()
        {
            float t = (float)(WorldNet.Now - _fx.start);
            for (int k = 0; k < _circles.Length; k++)
            {
                var d = _circles[k];
                float since = t - k * SpellPlans.ZeusGap;
                bool on = since >= 0f;
                if (d.Host.gameObject.activeSelf != on) d.Host.gameObject.SetActive(on);
                if (!on) continue;
                d.Progress = since / SpellPlans.ZeusDraw;
                // struck: it shrinks away
                float after = since - SpellPlans.ZeusDraw;
                float s = after <= 0f ? 1f : Mathf.Clamp01(1f - after / 0.3f);
                if (s <= 0f) { d.Host.gameObject.SetActive(false); continue; }
                d.Host.localScale = Vector3.one * s;
            }
        }

        /// <summary>The bolt strikes here: a jagged line down from the sky, the explosion, the shake.</summary>
        public static void Strike(Vector3 at)
        {
            if (Debris.Suppressed) return;
            var go = new GameObject("ZeusBolt") { layer = Layers.Fx };
            go.AddComponent<BoltFx>().Init(at);
            EnergyBurst.Create(at + Vector3.up * 0.2f, new EnergyBurst.Settings
            {
                flashSize = SpellPlans.ZeusBlast * 2f / ForceView.OutlineGrow, flashTime = 0.22f,
                sparkCount = 16, sparkSize = 0.32f, sparkSpeed = new Vector2(5f, 11f), sparkLife = 0.35f, colour = SpellPlans.ZeusYellow,
            });
            CameraRig.ShakeFrom(at, 0.55f, 0.3f);
        }
    }

    /// <summary>A lightning bolt: a jagged inked line from the sky down to a point, with a couple of forks; it flickers once, then thins away.</summary>
    public class BoltFx : MonoBehaviour
    {
        Vector3 _at;
        float _age;
        bool _flicked;
        readonly List<(LineRenderer core, LineRenderer edge)> _lines = new();
        readonly List<float> _widths = new();
        const float Life = 0.28f, Width = 0.3f;

        public void Init(Vector3 at)
        {
            _at = at;
            Build();
        }

        void Build()
        {
            foreach (var l in _lines) { Destroy(l.core.gameObject); Destroy(l.edge.gameObject); }
            _lines.Clear(); _widths.Clear();
            Vector3 top = _at + Vector3.up * SpellPlans.ZeusSky + new Vector3(Random.Range(-2.5f, 2.5f), 0f, Random.Range(-2.5f, 2.5f));
            var main = Jagged(top, _at, 14, 0.9f);
            Add(main, Width);
            // a couple of forks off it, partway down
            for (int f = 0; f < 2; f++)
            {
                int from = Random.Range(3, main.Count - 4);
                Vector3 a = main[from];
                Vector3 b = a + new Vector3(Random.Range(-1f, 1f), -Random.Range(0.6f, 1f), Random.Range(-1f, 1f)).normalized * Random.Range(2.5f, 5f);
                Add(Jagged(a, b, 5, 0.5f), Width * 0.5f);
            }
        }

        static List<Vector3> Jagged(Vector3 a, Vector3 b, int n, float jitter)
        {
            var pts = new List<Vector3>(n + 1);
            for (int i = 0; i <= n; i++)
            {
                float u = i / (float)n;
                Vector3 p = Vector3.Lerp(a, b, u);
                if (i > 0 && i < n) p += new Vector3(Random.Range(-1f, 1f), Random.Range(-0.3f, 0.3f), Random.Range(-1f, 1f)) * jitter;
                pts.Add(p);
            }
            return pts;
        }

        void Add(List<Vector3> pts, float width)
        {
            var l = ArcanaVfx.Line(transform, SpellPlans.ZeusCore, width);
            ArcanaVfx.SetLine(l, pts);
            _lines.Add(l);
            _widths.Add(width);
        }

        void LateUpdate()
        {
            _age += Time.deltaTime;
            if (_age >= Life) { Destroy(gameObject); return; }
            // the arc jumps once
            if (!_flicked && _age > 0.08f) { _flicked = true; Build(); }
            float s = 1f - Mathf.Clamp01(_age / Life);
            s = Mathf.Sqrt(s);
            for (int i = 0; i < _lines.Count; i++)
            {
                _lines[i].core.widthMultiplier = _widths[i] * s;
                _lines[i].edge.widthMultiplier = _widths[i] * s + Glow.OutlineExtra;
            }
        }
    }

    // ====================================================================== Demeter

    /// <summary>
    /// Demeter's wheat: on each voxel the field found, a clump of stalks, each a solid thin stem (straw) with a fat ear on
    /// top (gold), and each with its own ink shell round it (the back faces of a slightly bigger copy, so a stalk in front
    /// hides the outline of one behind it, as a hull does). Springs up, sways, and shrinks away at the end (a clump whose
    /// voxel is broken goes at once).
    /// </summary>
    public class WheatView : MonoBehaviour
    {
        WorldNet.WheatFx _fx;
        readonly List<(Transform t, WorldNet.WheatPatch p, float phase)> _clumps = new();
        static Mesh[] _glow, _ink;
        static MaterialPropertyBlock _tint;
        static readonly int ColorId = Shader.PropertyToID("_BaseColor");

        public static WheatView Create(WorldNet.WheatFx fx)
        {
            BuildMeshes();
            _tint ??= new MaterialPropertyBlock();
            var go = new GameObject("Wheat") { layer = Layers.Fx };
            var v = go.AddComponent<WheatView>();
            v._fx = fx;
            int k = 0;
            foreach (var p in fx.patches)
            {
                int variant = k++ % _glow.Length;
                var c = new GameObject("Clump") { layer = Layers.Fx };
                c.transform.SetParent(go.transform, false);
                c.transform.position = p.foot;
                c.AddComponent<MeshFilter>().sharedMesh = _glow[variant];
                var r = c.AddComponent<MeshRenderer>();
                r.sharedMaterials = new[] { Glow.Shared, Glow.Shared };
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                // stems straw, ears gold
                _tint.Clear(); _tint.SetColor(ColorId, SpellPlans.WheatStraw); r.SetPropertyBlock(_tint, 0);
                _tint.Clear(); _tint.SetColor(ColorId, SpellPlans.WheatHead); r.SetPropertyBlock(_tint, 1);
                var o = new GameObject("Outline") { layer = Layers.Fx };
                o.transform.SetParent(c.transform, false);
                o.AddComponent<MeshFilter>().sharedMesh = _ink[variant];
                var or = o.AddComponent<MeshRenderer>();
                or.sharedMaterial = JudgmentView.InkMaterial; // (back faces only: a shell round each stalk)
                or.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                or.receiveShadows = false;
                Glow.Tint(or, Glow.Ink);
                v._clumps.Add((c.transform, p, Random.value * 6.28f));
            }
            v.LateUpdate();
            return v;
        }

        void LateUpdate()
        {
            double now = WorldNet.Now;
            float t = (float)(now - _fx.start);
            float grow = Mathf.Clamp01(t / SpellPlans.WheatGrow);
            grow = 1f - (1f - grow) * (1f - grow);
            float end = Mathf.Clamp01((float)(now - _fx.Until) / SpellPlans.WheatGrow);
            foreach (var (tr, p, phase) in _clumps)
            {
                float s = grow * (1f - end);
                if (p.goneAt >= 0) s *= Mathf.Clamp01(1f - (float)(now - p.goneAt) / SpellPlans.WheatGrow);
                bool on = s > 0.001f;
                if (tr.gameObject.activeSelf != on) tr.gameObject.SetActive(on);
                if (!on) continue;
                tr.localScale = Vector3.one * s;
                tr.rotation = Quaternion.Euler(Mathf.Sin(t * 1.7f + phase) * 4f, p.yaw, Mathf.Sin(t * 1.3f + phase * 1.3f) * 4f);
            }
        }

        // ---------------- the stalks

        const int Sides = 5;
        const float InkWidth = 0.014f;
        // a stalk's profile up its length: (height as a share of the stalk, radius m). The stem, then the ear.
        static readonly (float y, float r)[] Profile =
        {
            (0f, 0.017f), (0.68f, 0.013f),                                                 // stem
            (0.68f, 0.012f), (0.73f, 0.034f), (0.83f, 0.046f), (0.93f, 0.032f), (1f, 0f), // ear
        };
        const int StemRings = 2;

        static void BuildMeshes()
        {
            if (_glow != null) return;
            _glow = new Mesh[3];
            _ink = new Mesh[3];
            var rng = new System.Random(1234);
            for (int k = 0; k < 3; k++)
            {
                var stalks = new List<(Vector3 foot, Vector3 lean, float h, float turn)>();
                for (int i = 0; i < SpellPlans.WheatStalks; i++)
                {
                    float a = (float)rng.NextDouble() * Mathf.PI * 2f, d = (float)rng.NextDouble() * 0.24f;
                    Vector3 foot = new(Mathf.Cos(a) * d, 0f, Mathf.Sin(a) * d);
                    // leaning out a little from the clump's middle, as wheat does
                    Vector3 lean = new Vector3(foot.x * 0.6f + ((float)rng.NextDouble() - 0.5f) * 0.25f, 1f, foot.z * 0.6f + ((float)rng.NextDouble() - 0.5f) * 0.25f).normalized;
                    stalks.Add((foot, lean, SpellPlans.WheatHeight * (0.82f + 0.18f * (float)rng.NextDouble()), (float)rng.NextDouble() * 360f));
                }
                _glow[k] = Clump(stalks, 0f);
                _ink[k] = Clump(stalks, InkWidth);
            }
        }

        /// <summary>
        /// The stalks as lathed shapes round their own lines, closed, faces outward (stems submesh 0, ears 1). With
        /// <paramref name="grow"/> &gt; 0: the ink shell, that much fatter all round and longer at both ends, one submesh.
        /// </summary>
        static Mesh Clump(List<(Vector3 foot, Vector3 lean, float h, float turn)> stalks, float grow)
        {
            var v = new List<Vector3>();
            var stem = new List<int>();
            var ear = grow > 0f ? stem : new List<int>();
            foreach (var (foot, lean, h, turn) in stalks)
            {
                Vector3 a = Quaternion.AngleAxis(turn, lean) * Vector3.Cross(lean, Vector3.forward).normalized;
                Vector3 b = Vector3.Cross(lean, a);
                Vector3 droop = a * 0.05f; // (the ear bends over a little at the top)
                int start = v.Count;
                for (int j = 0; j < Profile.Length; j++)
                {
                    var (y, r) = Profile[j];
                    float len = y * h + (j == 0 ? -grow : j == Profile.Length - 1 ? grow * 1.5f : 0f);
                    Vector3 c = foot + lean * len + droop * Mathf.Max(0f, (y - 0.68f) / 0.32f);
                    for (int s = 0; s < Sides; s++)
                    {
                        float ang = s * Mathf.PI * 2f / Sides;
                        v.Add(c + (a * Mathf.Cos(ang) + b * Mathf.Sin(ang)) * (r + grow));
                    }
                }
                for (int j = 0; j < Profile.Length - 1; j++)
                {
                    if (j == StemRings - 1) continue; // (the stem's top ring to the ear's bottom one: a seam, no faces)
                    var into = j < StemRings ? stem : ear;
                    for (int s = 0; s < Sides; s++)
                    {
                        int s2 = (s + 1) % Sides;
                        int p0 = start + j * Sides + s, p1 = start + j * Sides + s2, q0 = p0 + Sides, q1 = p1 + Sides;
                        into.Add(p0); into.Add(p1); into.Add(q0);
                        into.Add(p1); into.Add(q1); into.Add(q0);
                    }
                }
                // closed: the stem's foot (facing down), its top (up, inside the ear), the ear's bottom (down)
                int foot0 = start, stemTop = start + (StemRings - 1) * Sides, earBottom = start + StemRings * Sides;
                for (int s = 1; s < Sides - 1; s++)
                {
                    stem.Add(foot0); stem.Add(foot0 + s + 1); stem.Add(foot0 + s);
                    stem.Add(stemTop); stem.Add(stemTop + s); stem.Add(stemTop + s + 1);
                    ear.Add(earBottom); ear.Add(earBottom + s + 1); ear.Add(earBottom + s);
                }
            }
            var m = new Mesh { name = grow > 0f ? "Wheat Ink" : "Wheat" };
            m.SetVertices(v);
            m.subMeshCount = grow > 0f ? 1 : 2;
            m.SetTriangles(stem, 0);
            if (grow <= 0f) m.SetTriangles(ear, 1);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }
    }

    // ====================================================================== Apollo

    /// <summary>
    /// Apollo's song: a golden musical staff lying along its path (seven lines side by side, as wide as what it hits),
    /// with a crest rising out of it that rolls forward along the ground (a gentle slope up behind, a steep fall in
    /// front), the Chromatist's notes springing up off the crest as it goes. Once it's gone its distance, it all thins away.
    /// </summary>
    public class SongView : MonoBehaviour
    {
        WorldNet.SongFx _fx;
        readonly (LineRenderer core, LineRenderer edge)[] _staff = new (LineRenderer, LineRenderer)[7];
        readonly List<Vector3> _pts = new();
        float _noteIn;
        const int Along = 40;
        const float Line = 0.07f;
        const float CrestHeight = 1.3f, CrestBack = 1.8f, CrestFront = 0.8f, Ahead = 1.5f;

        public static SongView Create(WorldNet.SongFx fx)
        {
            SongAura.Ensure();
            var go = new GameObject("Song") { layer = Layers.Fx };
            var v = go.AddComponent<SongView>();
            v._fx = fx;
            for (int i = 0; i < v._staff.Length; i++) v._staff[i] = ArcanaVfx.Line(go.transform, SpellPlans.SongGold, Line);
            v.LateUpdate();
            return v;
        }

        /// <summary>How high the crest lifts the staff at <paramref name="x"/> m past its top (behind it: negative).</summary>
        static float Crest(float x) => CrestHeight * Mathf.Exp(-(x * x) / (x < 0f ? CrestBack * CrestBack : CrestFront * CrestFront));

        static float Ground(Vector3 p) =>
            Physics.Raycast(p + Vector3.up * 3f, Vector3.down, out var hit, 7f, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore) ? hit.point.y : p.y;

        void LateUpdate()
        {
            float t = (float)(WorldNet.Now - _fx.start);
            float front = SpellPlans.SongFront(t);
            float end = Mathf.Clamp01((t - SpellPlans.SongTime) / 0.3f);
            float w = Line * (1f - end) * Mathf.Clamp01(t / 0.08f);
            // the crest sinks back into the staff once it's gone its distance
            float lift = 1f - end;
            Vector3 side = Vector3.Cross(Vector3.up, _fx.dir);
            float half = SpellPlans.SongWidth * 0.5f;
            float reach = Mathf.Min(front + Ahead, SpellPlans.SongRange);
            for (int line = 0; line < _staff.Length; line++)
            {
                float lat = Mathf.Lerp(-half, half, line / (float)(_staff.Length - 1));
                _pts.Clear();
                for (int i = 0; i <= Along; i++)
                {
                    float d = reach * i / Along;
                    Vector3 p = _fx.origin + _fx.dir * d + side * lat;
                    p.y = Ground(p) + SpellPlans.SongLift + Crest(d - front) * lift;
                    _pts.Add(p);
                }
                ArcanaVfx.SetLine(_staff[line], _pts);
                _staff[line].core.widthMultiplier = w;
                _staff[line].edge.widthMultiplier = w > 0f ? w + Glow.OutlineExtra : 0f;
            }
            // notes spring up off the crest as it rolls
            if (t < SpellPlans.SongTime)
            {
                _noteIn -= Time.deltaTime;
                while (_noteIn <= 0f)
                {
                    _noteIn += 0.03f;
                    float d = Mathf.Max(0f, front + Random.Range(-1.2f, 0.3f));
                    Vector3 p = _fx.origin + _fx.dir * d + side * Random.Range(-half, half);
                    p.y = Ground(p) + SpellPlans.SongLift + Crest(d - front) + Random.Range(0f, 0.3f);
                    NoteFx.Create(p, Vector3.up * Random.Range(1.2f, 2.4f) + _fx.dir * Random.Range(1f, 3f), Random.Range(0.35f, 0.5f), Random.Range(0.5f, 0.8f), SpellPlans.SongGold);
                }
            }
            if (end >= 1f) gameObject.SetActive(false);
        }
    }

    /// <summary>Notes rising off anyone running faster with Apollo's song (one watcher for everyone; not off someone hidden from you in wheat).</summary>
    public class SongAura : MonoBehaviour
    {
        static SongAura _one;
        readonly Dictionary<Combatant, float> _next = new();

        public static void Ensure()
        {
            if (_one != null) return;
            _one = new GameObject("SongAura") { layer = Layers.Fx }.AddComponent<SongAura>();
        }

        void LateUpdate()
        {
            double now = WorldNet.Now;
            foreach (var c in Combatant.Registry)
            {
                if (c == null || !c.IsSpawned || !c.IsAlive || !c.Status.Value.Song(now) || WorldNet.HiddenFromMe(c, now)) continue;
                _next.TryGetValue(c, out float at);
                if (Time.time < at) continue;
                _next[c] = Time.time + 0.22f;
                Vector3 p = c.transform.position + Vector3.up * 0.2f + Random.insideUnitSphere * 0.35f;
                NoteFx.Create(p, Vector3.up * 1.4f - c.ViewVelocity * 0.3f, 0.28f, 0.55f, SpellPlans.SongGold);
            }
        }
    }
}
