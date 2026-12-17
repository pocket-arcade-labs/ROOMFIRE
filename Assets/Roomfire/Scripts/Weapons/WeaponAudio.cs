using Roomfire.Core;
using UnityEngine;

namespace Roomfire.Weapons
{
    /// <summary>
    /// Pooled 2D voices for weapon sounds. Shot clips rotate through variations with ±4% pitch.
    /// When a definition has no clips, a placeholder is synthesized once per weapon class
    /// (flagged PLACEHOLDER_ART like the meshes) so feel can be tuned before recorded audio lands.
    /// </summary>
    public sealed class WeaponAudio : MonoBehaviour
    {
        private AudioSource[] _voices;
        private int _next;
        private WeaponController _weapon;
        private AudioClip[] _shots;
        private AudioClip _tail, _magOut, _magIn, _bolt, _dry;
        private int _lastShot = -1;
        private System.Random _rng = new System.Random(5);

        public void Init(WeaponController weapon, int voices)
        {
            _weapon = weapon;
            _voices = new AudioSource[voices];
            for (int i = 0; i < voices; i++)
            {
                var s = gameObject.AddComponent<AudioSource>();
                s.playOnAwake = false;
                s.spatialBlend = 0f;
                s.priority = 32;
                _voices[i] = s;
            }
            Bind(weapon.Definition);
            weapon.Fired += _ => PlayShot();
            weapon.DryFired += () => Play(_dry, 0.8f, 1f);
            weapon.MagOut += () => Play(_magOut, 0.7f, 1f);
            weapon.ReloadFinished += () => { Play(_magIn, 0.75f, 1f); Play(_bolt, 0.6f, 1f); };
        }

        public void Bind(WeaponDefinition def)
        {
            var cls = def.Stats.Class;
            _shots = def.ShotClips != null && def.ShotClips.Length > 0 ? def.ShotClips : PlaceholderSynth.Shots(cls);
            _tail = def.TailClip != null ? def.TailClip : PlaceholderSynth.Tail(cls);
            _magOut = def.MagOutClip != null ? def.MagOutClip : PlaceholderSynth.Click("magout", 0.05f, 1800f);
            _magIn = def.MagInClip != null ? def.MagInClip : PlaceholderSynth.Click("magin", 0.07f, 1200f);
            _bolt = def.BoltClip != null ? def.BoltClip : PlaceholderSynth.Click("bolt", 0.09f, 900f);
            _dry = def.DryFireClip != null ? def.DryFireClip : PlaceholderSynth.Click("dry", 0.03f, 2600f);
        }

        private void PlayShot()
        {
            int i = _rng.Next(_shots.Length);
            if (i == _lastShot && _shots.Length > 1) i = (i + 1) % _shots.Length;
            _lastShot = i;
            float pitch = 1f + ((float)_rng.NextDouble() * 2f - 1f) * 0.04f;
            Play(_shots[i], 1f, pitch);
            Play(_tail, 0.55f, pitch);
        }

        private void Play(AudioClip clip, float volume, float pitch)
        {
            if (clip == null) return;
            var v = _voices[_next];
            _next = (_next + 1) % _voices.Length;
            v.pitch = pitch;
            v.PlayOneShot(clip, volume);
        }
    }

    /// <summary>Generates simple placeholder weapon sounds once and caches them.</summary>
    public static class PlaceholderSynth
    {
        private const int Rate = 48000;
        private static readonly AudioClip[][] _shots = new AudioClip[6][];
        private static readonly AudioClip[] _tails = new AudioClip[6];
        private static readonly System.Collections.Generic.Dictionary<string, AudioClip> _clicks =
            new System.Collections.Generic.Dictionary<string, AudioClip>();

        public static AudioClip[] Shots(WeaponClass c)
        {
            int k = (int)c;
            if (_shots[k] != null) return _shots[k];
            var arr = new AudioClip[3];
            float body = c == WeaponClass.Shotgun ? 70f : c == WeaponClass.Sidearm ? 140f : c == WeaponClass.Marksman ? 85f : 110f;
            float len = c == WeaponClass.Shotgun || c == WeaponClass.Marksman ? 0.22f : 0.14f;
            for (int v = 0; v < arr.Length; v++) arr[v] = Shot("PLACEHOLDER_ART_shot_" + c + v, len, body, 1000 + v * 17 + k);
            _shots[k] = arr;
            return arr;
        }

        public static AudioClip Tail(WeaponClass c)
        {
            int k = (int)c;
            if (_tails[k] != null) return _tails[k];
            int n = (int)(Rate * 0.6f);
            var d = new float[n];
            var rng = new System.Random(77 + k);
            float lp = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / Rate;
                float noise = (float)(rng.NextDouble() * 2 - 1);
                lp += (noise - lp) * 0.04f; // room-ish low-passed decay
                d[i] = lp * Mathf.Exp(-t * 7f) * 0.6f;
            }
            _tails[k] = Make("PLACEHOLDER_ART_tail_" + c, d);
            return _tails[k];
        }

        public static AudioClip Click(string id, float len, float freq)
        {
            if (_clicks.TryGetValue(id, out var c)) return c;
            int n = (int)(Rate * len);
            var d = new float[n];
            var rng = new System.Random(id.GetHashCode());
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / Rate;
                float env = Mathf.Exp(-t * 90f) + 0.4f * Mathf.Exp(-Mathf.Abs(t - len * 0.5f) * 400f);
                d[i] = (Mathf.Sin(2f * Mathf.PI * freq * t) * 0.5f + (float)(rng.NextDouble() * 2 - 1) * 0.5f) * env * 0.5f;
            }
            c = Make("PLACEHOLDER_ART_" + id, d);
            _clicks[id] = c;
            return c;
        }

        private static AudioClip Shot(string name, float len, float body, int seed)
        {
            int n = (int)(Rate * len);
            var d = new float[n];
            var rng = new System.Random(seed);
            float hp = 0f, prev = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / Rate;
                float noise = (float)(rng.NextDouble() * 2 - 1);
                hp = 0.92f * (hp + noise - prev); // crack: high-passed noise
                prev = noise;
                float crack = hp * Mathf.Exp(-t * 55f);
                float thump = Mathf.Sin(2f * Mathf.PI * body * t * (1f - t * 2f)) * Mathf.Exp(-t * 22f);
                d[i] = Mathf.Clamp(crack * 0.7f + thump * 0.9f, -1f, 1f);
            }
            return Make(name, d);
        }

        private static AudioClip Make(string name, float[] data)
        {
            var clip = AudioClip.Create(name, data.Length, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
