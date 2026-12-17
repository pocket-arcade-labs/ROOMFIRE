using UnityEngine;

namespace Roomfire.Enemies
{
    /// <summary>
    /// Synthesised stand-ins for enemy and portal sounds, built once on first use. Named
    /// PLACEHOLDER_ART so the release check refuses them; EnemyDefinition clips override them.
    /// </summary>
    public static class EnemySounds
    {
        private const int Rate = 44100;
        private static AudioClip _spawn, _death, _bump, _shot, _windup, _portal;

        public static AudioClip Spawn => _spawn != null ? _spawn : _spawn = Sweep("Spawn", 0.35f, 180f, 520f, 0.25f, 0.4f);
        public static AudioClip Death => _death != null ? _death : _death = Noise("Death", 0.45f, 0.55f, 900f);
        public static AudioClip Bump => _bump != null ? _bump : _bump = Noise("Bump", 0.08f, 0.5f, 2500f);
        public static AudioClip Shot => _shot != null ? _shot : _shot = Sweep("Shot", 0.22f, 900f, 300f, 0.35f, 0.1f);
        public static AudioClip Windup => _windup != null ? _windup : _windup = Sweep("Windup", 0.7f, 90f, 260f, 0.4f, 0.3f);
        public static AudioClip Portal => _portal != null ? _portal : _portal = Sweep("Portal", 0.75f, 70f, 140f, 0.35f, 0.6f);

        private static AudioClip Sweep(string name, float seconds, float f0, float f1, float gain, float noise)
        {
            int n = (int)(seconds * Rate);
            var data = new float[n];
            double phase = 0;
            uint seed = 0x9E3779B9u;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / n;
                float f = Mathf.Lerp(f0, f1, t);
                phase += 2.0 * Mathf.PI * f / Rate;
                seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5;
                float nz = (seed / (float)uint.MaxValue) * 2f - 1f;
                float env = Mathf.Min(1f, t * 20f) * (1f - t) * (1f - t);
                data[i] = gain * env * ((float)System.Math.Sin(phase) * (1f - noise) + nz * noise * 0.5f);
            }
            var clip = AudioClip.Create("PLACEHOLDER_ART_" + name, n, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip Noise(string name, float seconds, float gain, float cutoff)
        {
            int n = (int)(seconds * Rate);
            var data = new float[n];
            uint seed = 0x1234567u;
            float lp = 0f, a = Mathf.Clamp01(2f * Mathf.PI * cutoff / Rate);
            for (int i = 0; i < n; i++)
            {
                seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5;
                float nz = (seed / (float)uint.MaxValue) * 2f - 1f;
                lp += a * (nz - lp);
                float t = (float)i / n;
                data[i] = gain * lp * (1f - t) * (1f - t) * 3f;
            }
            var clip = AudioClip.Create("PLACEHOLDER_ART_" + name, n, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
