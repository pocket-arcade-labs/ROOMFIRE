using UnityEngine;

namespace Roomfire.Enemies
{
    /// <summary>
    /// Shared hit sparks and destruction bursts (no blood or gore, store rating §8): two world-space
    /// particle systems driven with Emit(EmitParams), so effects never allocate or instantiate.
    /// </summary>
    public sealed class EnemyFx : MonoBehaviour
    {
        private ParticleSystem _sparks, _burst;
        private ParticleSystem.EmitParams _p;

        public static EnemyFx Create(Transform parent)
        {
            var go = new GameObject("EnemyFx");
            go.transform.SetParent(parent, false);
            var fx = go.AddComponent<EnemyFx>();
            var dot = DotTexture.Get();
            fx._sparks = MakeSystem(go.transform, "Sparks", RuntimeMaterials.Transparent("Sparks", dot, Color.white, true), 256, 0.35f, ParticleSystemRenderMode.Stretch);
            fx._burst = MakeSystem(go.transform, "Burst", RuntimeMaterials.Transparent("Burst", dot, Color.white, false), 256, 0.9f, ParticleSystemRenderMode.Billboard);
            return fx;
        }

        /// <summary>Metal sparks along the surface normal; brighter on a weak-point hit.</summary>
        public void Sparks(Vector3 point, Vector3 normal, bool weakPoint)
        {
            int n = weakPoint ? 10 : 5;
            for (int i = 0; i < n; i++)
            {
                _p.position = point + normal * 0.01f;
                _p.velocity = (normal + Random.insideUnitSphere * 0.8f).normalized * Random.Range(1.5f, 3.5f);
                _p.startSize = Random.Range(0.006f, 0.012f);
                _p.startLifetime = Random.Range(0.12f, 0.28f);
                _p.startColor = weakPoint ? new Color(1f, 0.6f, 0.25f) : new Color(1f, 0.85f, 0.6f);
                _sparks.Emit(_p, 1);
            }
        }

        /// <summary>Debris and dust puff when a drone is destroyed; <paramref name="scale"/> by size.</summary>
        public void Burst(Vector3 center, float scale)
        {
            int n = Mathf.RoundToInt(18 * scale);
            for (int i = 0; i < n; i++)
            {
                bool debris = (i & 1) == 0;
                _p.position = center + Random.insideUnitSphere * 0.1f * scale;
                _p.velocity = Random.insideUnitSphere * (debris ? 2.5f : 0.6f) * scale + Vector3.up * (debris ? 1.2f : 0.3f);
                _p.startSize = debris ? Random.Range(0.015f, 0.04f) * scale : Random.Range(0.12f, 0.25f) * scale;
                _p.startLifetime = debris ? Random.Range(0.5f, 0.9f) : Random.Range(0.6f, 1.1f);
                _p.startColor = debris ? new Color(0.16f, 0.16f, 0.17f, 1f) : new Color(0.55f, 0.53f, 0.5f, 0.35f);
                _burst.Emit(_p, 1);
            }
            for (int i = 0; i < 8; i++) Sparks(center, Random.onUnitSphere, true);
        }

        /// <summary>One puff behind a burning piece.</summary>
        public void Smoke(Vector3 point, Vector3 velocity)
        {
            _p.position = point;
            _p.velocity = velocity * 0.15f + Vector3.up * 0.25f + Random.insideUnitSphere * 0.08f;
            _p.startSize = Random.Range(0.06f, 0.11f);
            _p.startLifetime = Random.Range(0.6f, 1.1f);
            _p.startColor = new Color(0.12f, 0.12f, 0.12f, 0.22f);
            _burst.Emit(_p, 1);
        }

        private static ParticleSystem MakeSystem(Transform parent, string name, Material mat, int max, float gravity, ParticleSystemRenderMode mode)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.maxParticles = max;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.gravityModifier = gravity;
            var em = ps.emission;
            em.enabled = false;
            var shape = ps.shape;
            shape.enabled = false;
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = mat;
            r.renderMode = mode;
            if (mode == ParticleSystemRenderMode.Stretch) { r.velocityScale = 0.03f; r.lengthScale = 1f; }
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            ps.Play();
            return ps;
        }
    }

    /// <summary>Soft round dot, generated once.</summary>
    internal static class DotTexture
    {
        private static Texture2D _tex;

        public static Texture2D Get()
        {
            if (_tex != null) return _tex;
            const int n = 32;
            _tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "Dot", wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                a = a * a * (3f - 2f * a);
                px[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255));
            }
            _tex.SetPixels32(px);
            _tex.Apply(false, true);
            return _tex;
        }
    }
}
