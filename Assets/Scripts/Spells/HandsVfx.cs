using UnityEngine;

namespace SuddenMageEncounter
{
    /// <summary>Looks for the Hands cards (warm orange) and Seismic Stomp (ground brown).</summary>
    public static class HandsVfx
    {
        /// <summary>Ground: light brown.</summary>
        public static readonly Color Ground = new(1.7f, 1.2f, 0.7f, 1f);
        static Color O => SpellPlans.HandsOrange;

        /// <summary>A punch landing (the knockdown one bigger, with a little shake).</summary>
        public static void Punch(Vector3 at, Vector3 dir, bool big)
        {
            EnergyBurst.Create(at, new EnergyBurst.Settings
            {
                flashSize = big ? 0.9f : 0.5f, flashTime = 0.1f, sparkCount = big ? 10 : 5, sparkSize = 0.14f,
                sparkSpeed = new Vector2(3f, big ? 9f : 6f), sparkLife = 0.2f, colour = O,
            });
            ImpactStar.Create(at, dir, big ? 0.9f : 0.55f, O);
            if (big) CameraRig.ShakeFrom(at, 0.25f, 0.15f);
        }

        /// <summary>Knuckle Down's fist hits the ground.</summary>
        public static void Knuckle(Vector3 at, float charge)
        {
            EnergyBurst.Create(at + Vector3.up * 0.2f, new EnergyBurst.Settings
            {
                flashSize = 0.8f + 0.9f * charge, flashTime = 0.16f, sparkCount = 8 + (int)(10 * charge), sparkSize = 0.2f,
                sparkSpeed = new Vector2(4f, 10f), sparkLife = 0.3f, colour = O,
            });
            ColorRing.Create(at + Vector3.up * 0.06f, 0.2f, Mathf.Lerp(SpellPlans.KnuckleMinCrater, SpellPlans.KnuckleMaxCrater, charge) + 0.6f, 0.3f, 0.16f, Ground);
            CameraRig.ShakeFrom(at, 0.3f + 0.4f * charge, 0.25f);
        }

        /// <summary>A flung chunk breaks.</summary>
        public static void ChunkBreak(Vector3 at) => EnergyBurst.Create(at, new EnergyBurst.Settings
        {
            flashSize = 0.35f, flashTime = 0.08f, sparkCount = 4, sparkSize = 0.1f, sparkSpeed = new Vector2(2f, 5f), sparkLife = 0.2f, colour = Ground,
        });

        /// <summary>Seismic Stomp (or L.D.P.B.'s landing): rings out to exactly its reach, a burst, a shake (all bigger the harder).</summary>
        public static void Stomp(Vector3 at, float power)
        {
            ColorRing.Create(at + Vector3.up * 0.06f, 0.3f, SpellPlans.StompRadius, 0.3f, 0.12f + 0.16f * power, Ground);
            ColorRing.Create(at + Vector3.up * 0.06f, 0.2f, SpellPlans.StompRadius * 0.6f, 0.22f, 0.1f + 0.1f * power, O);
            EnergyBurst.Create(at + Vector3.up * 0.2f, new EnergyBurst.Settings
            {
                flashSize = 0.8f + 1.4f * power, flashTime = 0.18f, sparkCount = 8 + (int)(14 * power), sparkSize = 0.24f,
                sparkSpeed = new Vector2(4f, 12f), sparkLife = 0.35f, colour = Ground,
            });
            WindPuff.Create(at + Vector3.up * 0.15f, 1f + 1.5f * power, 6, 0.4f, true);
            CameraRig.ShakeFrom(at, 0.3f + 0.6f * power, 0.3f);
        }

        /// <summary>L.D.P.B.: the eyes glint at the top of the rise.</summary>
        public static void Glint(Combatant c)
        {
            Vector3 eyes = c.transform.position + Vector3.up * (0.78f * SpellPlans.BodyGrow(c)) + Quaternion.Euler(0f, c.ViewYaw, 0f) * Vector3.forward * 0.14f;
            ImpactStar.Create(eyes, Vector3.up, 0.5f, new Color(5f, 5f, 4.6f, 1f));
        }
    }

    /// <summary>A four-pointed cartoon star (two thin crossed spikes, inked) that pops out and shrinks away.</summary>
    public class ImpactStar : MonoBehaviour
    {
        float _age, _size;
        const float Life = 0.22f;

        public static void Create(Vector3 at, Vector3 dir, float size, Color colour)
        {
            if (Debris.Suppressed) return;
            var go = new GameObject("Star") { layer = Layers.Fx };
            go.transform.position = at;
            var cam = Camera.main;
            go.transform.rotation = cam != null ? cam.transform.rotation * Quaternion.Euler(0f, 0f, Random.Range(0f, 45f)) : Quaternion.identity;
            var s = go.AddComponent<ImpactStar>();
            s._size = size;
            for (int k = 0; k < 2; k++)
            {
                var p = Glow.Piece(go.transform, Glow.PrismMesh, colour, "Spike");
                p.localRotation = Quaternion.Euler(0f, 90f, k * 90f) ;
                p.localScale = new Vector3(0.22f, 0.22f, 1f);
            }
            go.transform.localScale = Vector3.zero;
        }

        void LateUpdate()
        {
            _age += Time.deltaTime;
            float u = _age / Life;
            if (u >= 1f) { Destroy(gameObject); return; }
            float s = u < 0.3f ? u / 0.3f : 1f - (u - 0.3f) / 0.7f;
            transform.localScale = Vector3.one * (_size * s);
            var cam = Camera.main;
            if (cam != null) transform.rotation = cam.transform.rotation;
        }
    }

    /// <summary>
    /// A chunk of ground Knuckle Down flung: built just as broken ground's debris is (the world's own voxel mesh and
    /// materials, the colour of the ground it came from), a block 3 voxels a side, tumbling along its path.
    /// </summary>
    public class ChunkView : MonoBehaviour
    {
        WorldNet.ChunkFx _fx;
        Vector3 _spin;
        Mesh _mesh;

        public static ChunkView Create(WorldNet.ChunkFx fx, VoxelWorld world)
        {
            var go = new GameObject("Chunk") { layer = Layers.Fx };
            var v = go.AddComponent<ChunkView>();
            v._fx = fx;
            if (world != null && fx.value != 0)
            {
                int n = SpellPlans.KnuckleChunkCells;
                var cells = new System.Collections.Generic.List<VoxelWorld.RemovedCell>(n * n * n);
                for (int x = 0; x < n; x++) for (int y = 0; y < n; y++) for (int z = 0; z < n; z++)
                    cells.Add(new VoxelWorld.RemovedCell { cell = new Vector3Int(x, y, z), value = fx.value });
                v._mesh = new Mesh { name = "Chunk" };
                VoxelMesher.BuildCells(v._mesh, cells, Vector3Int.zero, world.ColorOf, VoxelWorld.Size, out _, out _);
                var block = new GameObject("Block") { layer = Layers.Fx };
                block.transform.SetParent(go.transform, false);
                block.transform.localPosition = -Vector3.one * (n * VoxelWorld.Size * 0.5f); // (centred on its middle)
                block.AddComponent<MeshFilter>().sharedMesh = v._mesh;
                var mr = block.AddComponent<MeshRenderer>();
                mr.sharedMaterials = world.RenderMaterials;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            v._spin = Random.onUnitSphere * Random.Range(240f, 540f);
            v.LateUpdate();
            return v;
        }

        void LateUpdate()
        {
            double now = WorldNet.Now;
            transform.position = WorldNet.ChunkPosition(_fx, now);
            transform.rotation = Quaternion.Euler(_spin * (float)(now - _fx.start));
            float s = 1f;
            if (_fx.ended >= 0) s = 1f - Mathf.Clamp01((float)(now - _fx.ended) / 0.12f);
            transform.localScale = Vector3.one * Mathf.Max(0.001f, s);
        }

        void OnDestroy() { if (_mesh != null) Destroy(_mesh); }
    }
}
