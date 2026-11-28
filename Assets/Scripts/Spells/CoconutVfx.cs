using UnityEngine;

namespace SuddenMageEncounter
{
    /// <summary>
    /// A Coconut's coconut in flight, bouncing, rolling or lying about: the user's Coconut model at its own size (as big as
    /// it hits), turned as the server's physics has it. Broken (it hit someone, or was stepped on): a punchy pop and a jolt;
    /// else it shrinks away.
    /// </summary>
    public class CoconutView : MonoBehaviour
    {
        WorldNet.CoconutFx _fx;
        Transform _model;
        bool _burst;

        /// <summary>The burst when one breaks: coconut brown.</summary>
        static readonly Color Shell = new(1.6f, 0.85f, 0.35f, 1f);

        public static CoconutView Create(WorldNet.CoconutFx fx)
        {
            var go = new GameObject("Coconut " + fx.id) { layer = Layers.Fx };
            var v = go.AddComponent<CoconutView>();
            v._fx = fx;
            var model = PotModel.SpawnPlant(SpellPlans.PotCoconut);
            Layers.SetLayerRecursive(model, Layers.Fx);
            v._model = model.transform;
            v._model.SetParent(go.transform, false);
            // (the model's origin is its bottom middle: the ball's middle goes where the server's ball is)
            v._model.localScale = Vector3.one * SpellPlans.CoconutScale; // (as big as it grew in the pot: and as big as it hits)
            v._model.localPosition = -PotModel.PlantBounds(SpellPlans.PotCoconut).center * SpellPlans.CoconutScale;
            v.LateUpdate();
            return v;
        }

        void LateUpdate()
        {
            if (_fx == null || WorldNet.Instance == null) { Destroy(gameObject); return; }
            double now = WorldNet.Now;
            WorldNet.CoconutPose(_fx, now, out var p, out var r);
            transform.SetPositionAndRotation(p, r);
            float s = 1f;
            if (_fx.ended >= 0)
            {
                float e = (float)(now - _fx.ended);
                if (_fx.broke)
                {
                    if (!_burst)
                    {
                        _burst = true;
                        EnergyBurst.Create(p, new EnergyBurst.Settings
                        {
                            flashSize = SpellPlans.CoconutRadius * 3f, flashTime = 0.1f, sparkCount = 8, sparkSize = 0.18f,
                            sparkSpeed = new Vector2(4f, 8f), sparkLife = 0.3f, colour = Shell,
                        });
                        CameraRig.ShakeFrom(p, 0.25f, 0.15f);
                    }
                    s = e < 0.05f ? Mathf.Lerp(1f, 1.3f, e / 0.05f) : Mathf.Lerp(1.3f, 0f, (e - 0.05f) / 0.1f); // pops, then gone
                }
                else s = 1f - Mathf.Clamp01(e / 0.3f);
                if (s <= 0f) { Destroy(gameObject); return; }
            }
            transform.localScale = Vector3.one * s;
        }
    }

}
