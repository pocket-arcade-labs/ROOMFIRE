using Roomfire.Core;
using UnityEngine;

namespace Roomfire.Weapons
{
    /// <summary>
    /// The sound third of the hit-confirm trio (see <see cref="HitConfirm"/>): a short tick on a hit,
    /// a falling two-note cue on an elimination and a dull knock when spawn protection blocked the
    /// shot. Played on a reserved 2D voice of top priority that weapon sounds never take, so a
    /// confirm is never dropped under automatic fire. Cues sit below the gun's level and are pitched
    /// per phone, because with several phones in one room every speaker is heard by everyone.
    /// The cues are synthesised once in code and shared.
    /// </summary>
    public sealed class HitConfirmAudio : MonoBehaviour
    {
        private const int Rate = 48000;
        private const float HitVolume = 0.45f;
        private const float EliminationVolume = 0.6f;
        private const float BlockedVolume = 0.5f;

        private static AudioClip _hit, _elimination, _blocked;
        private AudioSource _voice;

        public static HitConfirmAudio Create(Transform parent)
        {
            var go = new GameObject("HitConfirmAudio");
            go.transform.SetParent(parent, false);
            var a = go.AddComponent<HitConfirmAudio>();
            a._voice = go.AddComponent<AudioSource>();
            a._voice.playOnAwake = false;
            a._voice.spatialBlend = 0f;
            a._voice.priority = 0;
            if (_hit == null) MakeAll();
            return a;
        }

        private static void MakeAll()
        {
            _hit = Make(_hit, "rf_confirm_hit", HitTick());
            _elimination = Make(_elimination, "rf_confirm_elimination", EliminationCue());
            _blocked = Make(_blocked, "rf_confirm_blocked", BlockedKnock());
        }

        private void OnEnable() => AudioSettings.OnAudioConfigurationChanged += OutputChanged;
        private void OnDisable() => AudioSettings.OnAudioConfigurationChanged -= OutputChanged;

        /// <summary>
        /// Earbuds were connected or put away. The engine may start its whole sound anew for that; it loads its files
        /// again by itself, but not what was made in code.
        /// </summary>
        private static void OutputChanged(bool deviceWasChanged) => MakeAll();

        /// <summary>Sets this phone's cue pitch (<see cref="HitConfirm.CuePitch"/>).</summary>
        public void SetPitch(float pitch) => _voice.pitch = pitch;

        public void Play(HitConfirmKind kind)
        {
            switch (kind)
            {
                case HitConfirmKind.Hit: _voice.PlayOneShot(_hit, HitVolume); break;
                case HitConfirmKind.Elimination: _voice.PlayOneShot(_elimination, EliminationVolume); break;
                case HitConfirmKind.Blocked: _voice.PlayOneShot(_blocked, BlockedVolume); break;
            }
        }

        /// <summary>45 ms: two inharmonic high partials with a fast decay over a 3 ms noise click.</summary>
        private static float[] HitTick()
        {
            var d = new float[(int)(Rate * 0.045f)];
            var rng = new System.Random(311);
            float prev = 0f;
            for (int i = 0; i < d.Length; i++)
            {
                float t = (float)i / Rate;
                float tone = Mathf.Sin(2f * Mathf.PI * 3150f * t) + 0.6f * Mathf.Sin(2f * Mathf.PI * 4730f * t);
                float noise = (float)(rng.NextDouble() * 2 - 1);
                float click = (noise - prev) * Mathf.Exp(-t * 900f); // high-passed, ~3 ms
                prev = noise;
                d[i] = tone * Mathf.Exp(-t * 110f) * 0.6f + click * 0.35f;
            }
            return Finish(d);
        }

        /// <summary>About 200 ms: the hit click, then a bright note falling a fourth into a decaying one.</summary>
        private static float[] EliminationCue()
        {
            var d = new float[(int)(Rate * 0.2f)];
            var rng = new System.Random(733);
            float prev = 0f, phase = 0f;
            for (int i = 0; i < d.Length; i++)
            {
                float t = (float)i / Rate;
                bool first = t < 0.055f;
                float f = first ? 1880f : 1410f;
                phase += 2f * Mathf.PI * f / Rate;
                // A little third harmonic gives the note an edge that cuts through gunfire.
                float note = Mathf.Sin(phase) + 0.22f * Mathf.Sin(3f * phase);
                float env = first ? Mathf.Exp(-t * 18f) : Mathf.Exp(-(t - 0.055f) * 16f);
                float noise = (float)(rng.NextDouble() * 2 - 1);
                float click = (noise - prev) * Mathf.Exp(-t * 900f);
                prev = noise;
                d[i] = note * env * 0.55f + click * 0.3f;
            }
            return Finish(d);
        }

        /// <summary>70 ms: a low sine dropping from 190 to 130 Hz over muffled noise, a padded knock.</summary>
        private static float[] BlockedKnock()
        {
            var d = new float[(int)(Rate * 0.07f)];
            var rng = new System.Random(157);
            float lp = 0f, phase = 0f;
            for (int i = 0; i < d.Length; i++)
            {
                float t = (float)i / Rate;
                phase += 2f * Mathf.PI * Mathf.Lerp(190f, 130f, t / 0.07f) / Rate;
                float noise = (float)(rng.NextDouble() * 2 - 1);
                lp += (noise - lp) * 0.08f; // low-passed: no bright edge, unlike a hit
                d[i] = Mathf.Sin(phase) * Mathf.Exp(-t * 55f) * 0.8f + lp * Mathf.Exp(-t * 160f) * 1.5f;
            }
            return Finish(d);
        }

        /// <summary>Normalises to 0.9 peak with a 1 ms fade-in and 4 ms fade-out, so no cue clicks at its edges.</summary>
        private static float[] Finish(float[] d)
        {
            float peak = 1e-6f;
            for (int i = 0; i < d.Length; i++) peak = Mathf.Max(peak, Mathf.Abs(d[i]));
            int fadeIn = Rate / 1000, fadeOut = Rate / 250;
            for (int i = 0; i < d.Length; i++)
            {
                float g = 0.9f / peak;
                if (i < fadeIn) g *= (float)i / fadeIn;
                int fromEnd = d.Length - 1 - i;
                if (fromEnd < fadeOut) g *= (float)fromEnd / fadeOut;
                d[i] *= g;
            }
            return d;
        }

        private static AudioClip Make(AudioClip old, string name, float[] data)
        {
            if (old != null) Destroy(old);
            var clip = AudioClip.Create(name, data.Length, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
