using UnityEngine;
using UnityEngine.UI;

namespace SuddenMageEncounter
{
    /// <summary>
    /// Arcane Judgment: while the local player stands inside a circle, deep blue closes in from the edges of their screen
    /// (lightly while it's being written, hard once the beam is down). Stepping out, it draws back off the edges (it
    /// shrinks away, as <see cref="DeathGloom"/> does). <see cref="JudgmentView"/> calls <see cref="Hold"/> every frame.
    /// </summary>
    public class JudgmentGlare : MonoBehaviour
    {
        static JudgmentGlare _instance;
        RawImage _image;
        float _want, _held = -1f, _k;

        /// <summary>The local player is inside a circle this frame: 0..1 how strongly (0.4 while it's written, 1 in the beam).</summary>
        public static void Hold(float strength)
        {
            if (_instance == null)
            {
                var go = new GameObject("JudgmentGlare");
                DontDestroyOnLoad(go);
                var canvas = go.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 28990; // (under Death's gloom and Blind's white)
                _instance = go.AddComponent<JudgmentGlare>();
                var img = new GameObject("Edges").AddComponent<RawImage>();
                img.transform.SetParent(go.transform, false);
                img.raycastTarget = false;
                img.texture = MakeTexture();
                var rt = img.rectTransform;
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = Vector2.one;
                rt.offsetMin = rt.offsetMax = Vector2.zero;
                _instance._image = img;
            }
            var g = _instance;
            if (g._held != Time.frameCount) g._want = 0f;
            g._held = Time.frameCount;
            g._want = Mathf.Max(g._want, Mathf.Clamp01(strength));
            if (!g.gameObject.activeSelf) g.gameObject.SetActive(true);
        }

        /// <summary>A new round, or the player died: gone.</summary>
        public static void Clear()
        {
            if (_instance == null) return;
            _instance._k = _instance._want = 0f;
            _instance.gameObject.SetActive(false);
        }

        void LateUpdate()
        {
            // (held last frame or this one: still in it)
            float want = Time.frameCount - _held <= 1 ? _want : 0f;
            _k = Mathf.MoveTowards(_k, want, Time.deltaTime * (want > _k ? 6f : 4f));
            if (_k <= 0f && want <= 0f) { gameObject.SetActive(false); return; }
            float k = _k * _k * (3f - 2f * _k);
            float pulse = want >= 0.99f ? 0.03f * Mathf.Sin(Time.time * 18f) : 0f;
            float s = Mathf.Lerp(2.2f, 1f, k) + pulse; // closes in from past the edges
            _image.rectTransform.localScale = new Vector3(s, s, 1f);
        }

        /// <summary>Clear in the middle, deep arcane blue at the edges and corners, with a faint blue wash over everything.</summary>
        static Texture2D MakeTexture()
        {
            const int n = 128;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f;
                float d = Mathf.Sqrt(u * u + v * v) / 1.2f;
                float a = Mathf.Clamp01((d - 0.35f) / 0.55f);
                a = 0.16f + a * a * (3f - 2f * a) * 0.7f;
                px[y * n + x] = new Color32(20, 60, 255, (byte)(a * 255f));
            }
            tex.SetPixels32(px);
            tex.Apply();
            return tex;
        }
    }
}
