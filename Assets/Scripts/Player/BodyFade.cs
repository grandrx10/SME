using System.Collections.Generic;
using UnityEngine;

namespace SuddenMageEncounter
{
    /// <summary>
    /// Thins a whole body out in a dither (as the held weapons do: SME/ToonFade), for someone slipping into or out of hiding
    /// in Demeter's wheat. Only while it's part way: fully seen it has its own materials back; fully gone the animator
    /// hides the model outright. Its hull outlines go once it's more than half gone.
    /// </summary>
    public class BodyFade
    {
        static readonly int FadeId = Shader.PropertyToID("_Fade");
        Renderer[] _renderers;
        Material[][] _own;
        bool _on;
        MaterialPropertyBlock _mpb;

        /// <summary><paramref name="seen"/>: 1 solid (its own look), 0 gone.</summary>
        public void Apply(Transform model, float seen)
        {
            if (model == null) return;
            if (seen >= 0.999f) { Restore(); return; }
            if (!_on)
            {
                _on = true;
                _renderers = model.GetComponentsInChildren<Renderer>(true);
                _own = new Material[_renderers.Length][];
                for (int i = 0; i < _renderers.Length; i++)
                {
                    var r = _renderers[i];
                    if (r == null) continue;
                    _own[i] = r.sharedMaterials;
                    if (IsOutline(r)) continue;
                    var faded = new Material[_own[i].Length];
                    for (int k = 0; k < faded.Length; k++) faded[k] = SwordModel.Fade(_own[i][k]);
                    r.sharedMaterials = faded;
                }
            }
            _mpb ??= new MaterialPropertyBlock();
            for (int i = 0; i < _renderers.Length; i++)
            {
                var r = _renderers[i];
                if (r == null) continue;
                if (IsOutline(r)) { r.enabled = seen > 0.5f; continue; }
                r.GetPropertyBlock(_mpb);
                _mpb.SetFloat(FadeId, seen);
                r.SetPropertyBlock(_mpb);
            }
        }

        void Restore()
        {
            if (!_on) return;
            _on = false;
            for (int i = 0; i < _renderers.Length; i++)
            {
                var r = _renderers[i];
                if (r == null || _own[i] == null) continue;
                if (IsOutline(r)) { r.enabled = true; continue; }
                r.sharedMaterials = _own[i];
            }
        }

        static bool IsOutline(Renderer r)
        {
            var m = r.sharedMaterial;
            return m != null && m.shader != null && m.shader.name.Contains("Outline");
        }
    }
}
