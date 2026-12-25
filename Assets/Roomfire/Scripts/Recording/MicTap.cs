using System;
using System.Collections;
using Roomfire.Core;
using UnityEngine;
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Android;
#endif

namespace Roomfire.Recording
{
    /// <summary>
    /// Microphone input for creator-mode commentary. Reads Unity's looping microphone clip into a
    /// preallocated buffer and up-mixes it to the encoder's channel count. Asked for only when the
    /// player turns on mic audio. While the microphone gives nothing (it takes a moment to begin, another app holds it,
    /// earbuds take its place) this gives silence and asks for it again: the voice stays with the picture, and a file waits
    /// for no track.
    /// None in a browser: Unity 6000.3 has no microphone there.
    /// </summary>
    public sealed class MicTap : IDisposable
    {
        public int SampleRate { get; private set; }
        public int Channels { get; private set; }

        public static IEnumerator RequestPermission(Action<bool> done)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (Permission.HasUserAuthorizedPermission(Permission.Microphone)) { done(true); yield break; }
            bool? result = null;
            var cb = new PermissionCallbacks();
            cb.PermissionGranted += _ => result = true;
            cb.PermissionDenied += _ => result = false;
            cb.PermissionDeniedAndDontAskAgain += _ => result = false;
            Permission.RequestUserPermission(Permission.Microphone, cb);
            while (result == null) yield return null;
            done(result.Value);
#elif UNITY_IOS && !UNITY_EDITOR
            if (!Application.HasUserAuthorization(UserAuthorization.Microphone))
                yield return Application.RequestUserAuthorization(UserAuthorization.Microphone);
            done(Application.HasUserAuthorization(UserAuthorization.Microphone));
#elif UNITY_WEBGL && !UNITY_EDITOR
            done(false);
            yield break;
#else
            done(Microphone.devices.Length > 0);
            yield break;
#endif
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        public bool Start(int sampleRate, int channels) => false;
        public void Arm() { }
        public int Due() => 0;
        public int Drain(float[] dst, int most) => 0;
        public void Dispose() { }
#else
        private const int ClipSeconds = 2;

        private readonly float[] _piece = new float[4096];
        private readonly Patience _patience = new Patience();
        private AudioClip _clip;
        private int _readPos;
        private SoundClock _clock;
        private double _since;
        private bool _heard;

        /// <summary>
        /// False on a phone without a microphone. One that does not begin yet, as when the player comes back from a call and
        /// the phone still holds it, is asked for again (DECISIONS 205).
        /// </summary>
        public bool Start(int sampleRate, int channels)
        {
            if (Microphone.devices.Length == 0) return false;
            SampleRate = sampleRate;
            Channels = channels;
            _clock = new SoundClock(sampleRate, channels);
            _patience.From(Time.realtimeSinceStartupAsDouble);
            Listen();
            return true;
        }

        private void Listen()
        {
            Dispose();
            _readPos = 0;
            _heard = false;
            if (Microphone.devices.Length == 0) return;
            _clip = Microphone.Start(null, true, ClipSeconds, SampleRate); // the phone's own choice of microphone; none if it does not begin
            StayLoud();
        }

        /// <summary>
        /// While its microphone is on, an iPhone plays through the small speaker at the ear, as in a call, and its buzzer is
        /// off (DECISIONS 197).
        /// </summary>
        private static void StayLoud()
        {
#if UNITY_IOS && !UNITY_EDITOR
            RoomfireDevice_LoudWhileListening();
#endif
        }

#if UNITY_IOS && !UNITY_EDITOR
        [System.Runtime.InteropServices.DllImport("__Internal")] private static extern void RoomfireDevice_LoudWhileListening();
#endif

        /// <summary>The recording begins now.</summary>
        public void Arm()
        {
            _readPos = (_readPos + Waiting()) % ClipFrames;
            _clock.Begin();
            _since = Time.realtimeSinceStartupAsDouble;
        }

        private int ClipFrames => _clip != null ? Mathf.Max(1, _clip.samples) : 1;

        private int Waiting() => _clip == null || !Microphone.IsRecording(null) ? 0
            : (Mathf.Max(0, Microphone.GetPosition(null)) - _readPos + ClipFrames) % ClipFrames;

        /// <summary>Samples to drain now, silence among them (see <see cref="SoundClock.Due"/>).</summary>
        public int Due()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            int waiting = Waiting();
            int due = _clock.Due(now - _since, (long)waiting * Channels, _heard ? RecordingFormat.SoundSlack : 0);
            if (waiting > 0)
            {
                if (!_heard) StayLoud();
                if (_patience.Tries > 0) Debug.Log("[ROOMFIRE] The microphone is heard, tries: " + (_patience.Tries + 1));
                _heard = true;
                _patience.From(now);
            }
            else if (_patience.IsOver(now)) Listen();
            return due;
        }

        /// <summary>Copies up to dst.Length samples (interleaved, encoder layout), and at most <paramref name="most"/>, into dst. Returns the count copied.</summary>
        public int Drain(float[] dst, int most)
        {
            int n = _clock.Silence(Math.Min(dst.Length, most));
            if (n > 0)
            {
                Array.Clear(dst, 0, n);
                return n;
            }
            int frames = Mathf.Min(Waiting(), Mathf.Min(Math.Min(dst.Length, most) / Channels, _piece.Length));
            if (frames <= 0) return 0;

            // GetData wraps around the looping clip, so one fixed-size read covers the wrap.
            _clip.GetData(_piece, _readPos);
            _readPos = (_readPos + frames) % ClipFrames;
            for (int f = 0; f < frames; f++)
                for (int c = 0; c < Channels; c++) dst[f * Channels + c] = _piece[f];
            _clock.Gave(frames * Channels);
            return frames * Channels;
        }

        public void Dispose()
        {
            if (_clip == null) return;
            Microphone.End(null);
            UnityEngine.Object.Destroy(_clip);
            _clip = null;
        }
#endif
    }
}
