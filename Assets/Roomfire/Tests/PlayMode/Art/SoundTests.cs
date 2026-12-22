using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Roomfire.Audio;
using Roomfire.Core;
using Roomfire.Recording;
using UnityEngine;
using UnityEngine.TestTools;

namespace Roomfire.Tests.Art
{
    /// <summary>Every sound the game asks for by name is in the build, unpacks and is not silent (tools/audio/make.py writes them).</summary>
    public sealed class SoundTests
    {
        private static IEnumerable<string> Names()
        {
            foreach (WeaponClass c in Enum.GetValues(typeof(WeaponClass)))
                foreach (string what in new[] { "shot_", "magout_", "magin_", "boltback_", "bolthome_", "dry_" }) yield return what + c;
            foreach (EnemyKind k in Enum.GetValues(typeof(EnemyKind)))
            {
                yield return "wake_" + k;
                yield return "loop_" + k;
                if (k != EnemyKind.Warden) yield return "step_" + k;
            }
            foreach (string name in new[]
            {
                "pump", "coveropen", "covershut", "shellin", "casing", "shell", "plaster", "hard", "metal", "weak", "armour", "armourbreak", "ceramic", "scrapheavy",
                "scraplight", "burst", "wardenshot", "bite", "windup", "ram", "powerdown", "breakout",
                "sentrydrop", "chargebeep", "chargeblast", "hurt", "death", "respawn",
            }) yield return name;
            foreach (var cue in UiCues.All)
            {
                if (!cue.HasSound) continue;
                yield return UiSounds.ClipName(cue.Id, 1);
                yield return UiSounds.ClipName(cue.Id, 0);
                yield return UiSounds.ClipName(cue.Id, -1);
            }
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator EverySoundIsThere()
        {
            Assert.Greater(GameSounds.Warm(), 100, "the sounds are not in Resources/Audio");
            var bad = new List<string>();
            foreach (string name in Names())
            {
                foreach (var clip in GameSounds.Takes(name)) // a missing one logs an error, which fails the test
                {
                    yield return Loaded(clip);
                    float peak = Peak(clip);
                    if (peak < 0.03f || clip.length > 2.5f) bad.Add($"{clip.name}: peak {peak:0.000}, {clip.length:0.00} s, {clip.loadState}");
                }
            }
            Assert.IsEmpty(bad, string.Join("\n", bad));
            Assert.AreEqual(4, GameSounds.Takes("shot_AssaultRifle").Length, "takes of the rifle's shot");
        }

        [UnityTest, Timeout(60000)]
        public IEnumerator TheRecapHasMusicLongerThanAnyRecap()
        {
            var track = MusicTrack.Default();
            Assert.IsNotNull(track.Clip, "Resources/Music/Recap");
            Assert.Greater(track.Clip.length, 36f);
            track.Clip.LoadAudioData();
            yield return Loaded(track.Clip);
            Assert.Greater(Peak(track.Clip), 0.3f);
            track.Clip.UnloadAudioData();
        }

        private static IEnumerator Loaded(AudioClip clip)
        {
            float until = Time.realtimeSinceStartup + 20f; // by the clock: frames without anything to draw take no time
            while (clip.loadState == AudioDataLoadState.Loading && Time.realtimeSinceStartup < until) yield return null;
        }

        private static float Peak(AudioClip clip)
        {
            var data = new float[clip.samples * clip.channels];
            if (!clip.GetData(data, 0)) return 0f;
            float peak = 0f;
            foreach (float v in data) peak = Mathf.Max(peak, Mathf.Abs(v));
            return peak;
        }
    }
}
