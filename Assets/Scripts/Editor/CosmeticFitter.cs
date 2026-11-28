using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SuddenMageEncounter.EditorTools
{
    /// <summary>
    /// The second way in for cosmetics: pieces already placed on a body in the scene. Every child of "New Cosmetics" named
    /// after a cosmetic (spaces don't matter: "Fish Shoes" is FishShoes) is carried over onto the player exactly where it
    /// sits on that object's "Normal person" body (the two bodies matched by their feet and height), hung off the bone
    /// nearest it (the head, chest or hips). Shoes and skates (both feet in one mesh) are cut in two down the middle, each
    /// half on its own foot (the right half as the prefab's "Pair": see <see cref="CosmeticPair"/>). Each one gets a stand
    /// under "Cosmetics" like the others: move it (or either shoe), save the scene, and that's where it goes.
    /// Running it again only makes what doesn't have a prefab yet.
    /// </summary>
    public static class CosmeticFitter
    {
        const string RootName = "New Cosmetics", BodyName = "Normal person";
        static readonly string[] Trunk = { "Bone.001", "Bone.003", "Bone" };
        static readonly HashSet<CosmeticId> Pairs = new() { CosmeticId.FishShoes, CosmeticId.Sneakers, CosmeticId.PeopleSkates };

        [MenuItem("Sudden Mage Encounter/Cosmetics/Fit New Cosmetics", priority = 61)]
        public static void Fit()
        {
            var root = GameObject.Find(RootName);
            if (root == null) { Debug.LogError("[SME] There's no '" + RootName + "' object in the open scene."); return; }
            var bodyT = root.transform.Find(BodyName);
            // (the body may be skinned, on its rig, or a plain mesh)
            var bodyR = bodyT != null ? bodyT.GetComponent<Renderer>() : null;
            var bodyMesh = bodyR is SkinnedMeshRenderer bs ? bs.sharedMesh : bodyR != null && bodyR.TryGetComponent<MeshFilter>(out var bf) ? bf.sharedMesh : null;
            if (bodyMesh == null) { Debug.LogError("[SME] '" + RootName + "' has no '" + BodyName + "' mesh to measure against."); return; }
            var player = AssetDatabase.LoadAssetAtPath<GameObject>(CosmeticConverter.PlayerPath);
            var model = player != null ? player.transform.Find("PlayerModel") : null;
            var playerSkin = model != null ? model.GetComponentInChildren<SkinnedMeshRenderer>(true) : null;
            if (playerSkin == null) { Debug.LogError("[SME] No PlayerModel body in " + CosmeticConverter.PlayerPath); return; }
            var standsRoot = GameObject.Find(CosmeticConverter.RootName);
            if (standsRoot == null) { Debug.LogError("[SME] There's no '" + CosmeticConverter.RootName + "' object (where the stands go)."); return; }
            foreach (var d in new[] { CosmeticConverter.MeshDir, CosmeticConverter.MatDir, CosmeticConverter.PrefabDir }) Directory.CreateDirectory(d);

            // the todo list, and the meshes made readable while they're copied
            var todo = new List<(Transform t, CosmeticId id)>();
            var skipped = new List<string>();
            foreach (Transform c in root.transform)
            {
                if (c == bodyT || c.GetComponentInChildren<MeshFilter>(true) == null) continue;
                if (!System.Enum.TryParse<CosmeticId>(c.name.Replace(" ", ""), true, out var id) || id == CosmeticId.None) { skipped.Add(c.name); continue; }
                todo.Add((c, id));
            }
            var readable = new List<ModelImporter>();
            var meshes = new List<Mesh> { bodyMesh, playerSkin.sharedMesh };
            foreach (var (t, _) in todo) foreach (var f in t.GetComponentsInChildren<MeshFilter>(true)) if (f.sharedMesh != null) meshes.Add(f.sharedMesh);
            foreach (var m in meshes)
            {
                var imp = AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(m)) as ModelImporter;
                if (imp == null || imp.isReadable || readable.Contains(imp)) continue;
                readable.Add(imp);
            }
            foreach (var imp in readable) { imp.isReadable = true; imp.SaveAndReimport(); }

            int made = 0, kept = 0;
            try
            {
                // the two bodies: the scene's (world space) and the player's (its prefab's space), each by its feet and height
                var av = new List<Vector3>();
                CosmeticConverter.Pose(bodyR, bodyMesh, av, new List<Vector3>());
                var a = Box(av);
                var pv = new List<Vector3>();
                CosmeticConverter.Pose(playerSkin, playerSkin.sharedMesh, pv, new List<Vector3>());
                var b = BoxOf(pv);
                Vector3 aFeet = new(a.center.x, a.min.y, a.center.z), bFeet = new(b.center.x, b.min.y, b.center.z);
                float k = b.size.y / Mathf.Max(1e-4f, a.size.y);

                foreach (var (t, id) in todo)
                {
                    string path = CosmeticConverter.PrefabDir + "/" + id + ".prefab";
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (prefab != null) { kept++; }
                    else
                    {
                        prefab = MakePrefab(t, id, model, p => bFeet + (p - aFeet) * k, path);
                        if (prefab == null) { Debug.LogWarning("[SME] Couldn't fit '" + t.name + "'."); continue; }
                        made++;
                    }
                    if (!HasStand(standsRoot.transform, id)) CosmeticConverter.MakeStand(standsRoot.transform, id, prefab, model, standsRoot.transform.childCount);
                }
            }
            finally
            {
                foreach (var imp in readable) { imp.isReadable = false; imp.SaveAndReimport(); }
            }
            CosmeticConverter.Arrange(standsRoot.transform);
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(standsRoot.scene);
            if (skipped.Count > 0) Debug.LogWarning("[SME] Under '" + RootName + "', not a cosmetic by name (Cosmetics.cs), left alone: " + string.Join(", ", skipped));
            Debug.Log("[SME] New cosmetics: " + made + " fitted, " + kept + " already had a prefab. Their stands are under '" + CosmeticConverter.RootName + "': move any of them (or either shoe) and save the scene to set its spot.");
        }

        static bool HasStand(Transform root, CosmeticId id)
        {
            foreach (var s in root.GetComponentsInChildren<CosmeticStand>(true))
                if (s.prefab != null && s.prefab.name == id.ToString()) return true;
            return false;
        }

        static List<Vector3> WorldVerts(MeshFilter f)
        {
            var list = new List<Vector3>();
            var m = f.transform.localToWorldMatrix;
            foreach (var v in f.sharedMesh.vertices) list.Add(m.MultiplyPoint3x4(v));
            return list;
        }

        static Bounds Box(List<Vector3> pts) => BoxOf(pts);

        static Bounds BoxOf(List<Vector3> pts)
        {
            var b = new Bounds(pts[0], Vector3.zero);
            foreach (var p in pts) b.Encapsulate(p);
            return b;
        }

        /// <summary>One piece (all its meshes), carried onto the player and hung off its nearest bone (a pair: cut in two).</summary>
        static GameObject MakePrefab(Transform piece, CosmeticId id, Transform model, System.Func<Vector3, Vector3> toPlayer, string path)
        {
            // every vertex in the player prefab's space, one submesh a material slot
            var verts = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var subs = new List<int[]>();
            var mats = new List<Material>();
            foreach (var f in piece.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = f.sharedMesh;
                if (mesh == null) continue;
                var r = f.GetComponent<MeshRenderer>();
                var own = r != null ? r.sharedMaterials : new Material[0];
                int at = verts.Count;
                var m = f.transform.localToWorldMatrix;
                var v = mesh.vertices;
                var n = mesh.normals;
                var uv = mesh.uv;
                for (int i = 0; i < v.Length; i++)
                {
                    verts.Add(toPlayer(m.MultiplyPoint3x4(v[i])));
                    normals.Add(i < n.Length ? m.inverse.transpose.MultiplyVector(n[i]).normalized : Vector3.up);
                    uvs.Add(i < uv.Length ? uv[i] : Vector2.zero);
                }
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    var tris = mesh.GetTriangles(s);
                    if (tris.Length == 0) continue;
                    for (int q = 0; q < tris.Length; q++) tris[q] += at;
                    subs.Add(tris);
                    mats.Add(Material(id, own.Length > 0 ? own[Mathf.Min(s, own.Length - 1)] : null));
                }
            }
            if (verts.Count == 0) return null;

            var go = new GameObject(id.ToString());
            if (!Pairs.Contains(id))
            {
                var bone = Nearest(model, Centre(verts, null), Trunk);
                var spot = go.AddComponent<CosmeticBody>();
                Build(go, id.ToString(), verts, normals, uvs, subs, mats, null, bone, out spot.position, out spot.rotation);
                spot.bone = bone.name;
            }
            else
            {
                // both feet in one mesh: cut down the middle of the body, each half on the foot it's nearest
                float mid = model.position.x; // (the body's middle line, in the prefab's space)
                bool Left(Vector3 p) => p.x < mid;
                var leftBone = Nearest(model, Centre(verts, Left), new[] { "Leg L.003", "Leg R.003" });
                var rightBone = Nearest(model, Centre(verts, p => !Left(p)), new[] { "Leg L.003", "Leg R.003" });
                var spot = go.AddComponent<CosmeticBody>();
                Build(go, id + "L", verts, normals, uvs, subs, mats, Left, leftBone, out spot.position, out spot.rotation);
                spot.bone = leftBone.name;
                var half = new GameObject(CosmeticPair.ChildName);
                half.transform.SetParent(go.transform, false);
                var spec = half.AddComponent<CosmeticPair>();
                Build(half, id + "R", verts, normals, uvs, subs, mats, p => !Left(p), rightBone, out spec.position, out spec.rotation);
                spec.bone = rightBone.name;
                // under the first half, where it is relative to it (for icons and previews, which don't hang it off its own foot)
                var w0 = Matrix4x4.TRS(leftBone.TransformPoint(spot.position), leftBone.rotation * spot.rotation, Vector3.one);
                var w1 = Matrix4x4.TRS(rightBone.TransformPoint(spec.position), rightBone.rotation * spec.rotation, Vector3.one);
                var rel = w0.inverse * w1;
                half.transform.localPosition = rel.GetColumn(3);
                half.transform.localRotation = rel.rotation;
            }
            var prefab = PrefabUtility.SaveAsPrefabAsset(go, path);
            Object.DestroyImmediate(go);
            return prefab;
        }

        /// <summary>A toon copy of a piece's own material (its colour and texture), named after the cosmetic (the model's own names are generic).</summary>
        static Material Material(CosmeticId id, Material own)
        {
            string name = id + "_" + (own != null ? own.name : "Plain").Replace('.', '_').Replace(' ', '_');
            string path = CosmeticConverter.MatDir + "/" + name + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m != null) return m;
            m = new Material(Shader.Find("SME/Toon")) { name = name };
            if (own != null)
            {
                m.SetColor("_BaseColor", own.HasProperty("_BaseColor") ? own.GetColor("_BaseColor") : own.HasProperty("_Color") ? own.GetColor("_Color") : Color.white);
                if (own.HasProperty("_BaseMap") && own.GetTexture("_BaseMap") != null) m.SetTexture("_BaseMap", own.GetTexture("_BaseMap"));
                else if (own.HasProperty("_MainTex") && own.GetTexture("_MainTex") != null) m.SetTexture("_BaseMap", own.GetTexture("_MainTex"));
            }
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        static Vector3 Centre(List<Vector3> verts, System.Func<Vector3, bool> keep)
        {
            Vector3 sum = Vector3.zero;
            int n = 0;
            foreach (var v in verts) if (keep == null || keep(v)) { sum += v; n++; }
            return n > 0 ? sum / n : Vector3.zero;
        }

        /// <summary>The bone (of these) whose own position is nearest <paramref name="p"/> (the prefab's space).</summary>
        static Transform Nearest(Transform model, Vector3 p, string[] names)
        {
            Transform best = null;
            float bestD = float.MaxValue;
            foreach (var n in names)
            {
                var t = CosmeticConverter.Find(model, n);
                if (t == null) continue;
                float d = (t.position - p).sqrMagnitude;
                if (d < bestD) { bestD = d; best = t; }
            }
            return best != null ? best : model;
        }

        /// <summary>
        /// The mesh of the vertices kept (all, or one half's triangles), in <paramref name="bone"/>'s own space, centred on
        /// its middle; that middle (and no turn) is where it goes on the bone. A plain mesh and renderer on <paramref name="on"/>.
        /// </summary>
        static void Build(GameObject on, string name, List<Vector3> verts, List<Vector3> normals, List<Vector2> uvs, List<int[]> subs, List<Material> mats,
            System.Func<Vector3, bool> keep, Transform bone, out Vector3 position, out Quaternion rotation)
        {
            var toBone = bone.worldToLocalMatrix;
            // which triangles stay (a half: those whose middle is on its side), and their vertices renumbered
            var map = new Dictionary<int, int>();
            var v = new List<Vector3>();
            var nn = new List<Vector3>();
            var uv = new List<Vector2>();
            var outSubs = new List<int[]>();
            var outMats = new List<Material>();
            for (int s = 0; s < subs.Count; s++)
            {
                var tris = new List<int>();
                var src = subs[s];
                for (int q = 0; q + 2 < src.Length; q += 3)
                {
                    if (keep != null && !keep((verts[src[q]] + verts[src[q + 1]] + verts[src[q + 2]]) / 3f)) continue;
                    for (int e = 0; e < 3; e++)
                    {
                        int i = src[q + e];
                        if (!map.TryGetValue(i, out int j))
                        {
                            j = v.Count;
                            map[i] = j;
                            v.Add(toBone.MultiplyPoint3x4(verts[i]));
                            nn.Add(toBone.MultiplyVector(normals[i]).normalized);
                            uv.Add(uvs[i]);
                        }
                        tris.Add(j);
                    }
                }
                if (tris.Count == 0) continue;
                outSubs.Add(tris.ToArray());
                outMats.Add(mats[s]);
            }
            // centred on its own middle (a turn or scale on its stand then pivots there)
            Vector3 c = v.Count > 0 ? BoxOf(v).center : Vector3.zero;
            for (int i = 0; i < v.Count; i++) v[i] -= c;
            position = c;
            rotation = Quaternion.identity;

            var mesh = new Mesh { name = name };
            mesh.indexFormat = v.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.SetVertices(v);
            mesh.SetNormals(nn);
            mesh.SetUVs(0, uv);
            mesh.subMeshCount = outSubs.Count;
            for (int s = 0; s < outSubs.Count; s++) mesh.SetTriangles(outSubs[s], s);
            mesh.RecalculateBounds();
            string meshPath = CosmeticConverter.MeshDir + "/" + name + ".asset";
            AssetDatabase.DeleteAsset(meshPath);
            AssetDatabase.CreateAsset(mesh, meshPath);
            on.AddComponent<MeshFilter>().sharedMesh = mesh;
            on.AddComponent<MeshRenderer>().sharedMaterials = outMats.ToArray();
        }
    }
}
