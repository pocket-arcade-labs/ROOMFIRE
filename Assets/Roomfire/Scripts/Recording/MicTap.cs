using System;
using System.Collections;
using UnityEngine;
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Android;
#endif

namespace Roomfire.Recording
{
    /// <summary>
    /// Microphone input for creator-mode commentary. Reads Unity's looping microphone clip into a
    /// preallocated buffer and up-mixes it to the encoder's channel count. Asked for only when the
    /// player turns on mic audio. None in a browser: Unity 6000.3 has no microphone there.
    /// </summary>
    public sealed class MicTap : IDisposable
    {
        private const int ClipSeconds = 2;
        private AudioClip _clip;
        private string _device;
        private int _readPos;

        public int SampleRate { get; private set; }
        public int Channels { get; private set; }
        public bool Running => _clip != null;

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
        public int Drain(float[] dst) => 0;
        public void Dispose() { }
#else
        public bool Start(int sampleRate, int channels)
        {
            if (Microphone.devices.Length == 0) return false;
            _device = null; // default device
            SampleRate = sampleRate;
            Channels = channels;
            _clip = Microphone.Start(_device, true, ClipSeconds, sampleRate);
            _readPos = 0;
            return _clip != null;
        }

        /// <summary>Copies new mic samples into dst (interleaved, encoder layout). Returns samples written.</summary>
        public int Drain(float[] dst)
        {
            if (_clip == null) return 0;
            int pos = Microphone.GetPosition(_device);
            if (pos < 0) return 0;
            int total = _clip.samples;
            int available = (pos - _readPos + total) % total;
            int maxFrames = dst.Length / Channels;
            int frames = Mathf.Min(available, maxFrames);
            if (frames <= 0) return 0;

            // GetData wraps around the looping clip, so one fixed-size read covers the wrap.
            frames = Mathf.Min(frames, _piece.Length);
            _clip.GetData(_piece, _readPos);
            _readPos = (_readPos + frames) % total;

            for (int f = 0; f < frames; f++)
                for (int c = 0; c < Channels; c++) dst[f * Channels + c] = _piece[f];
            return frames * Channels;
        }

        private readonly float[] _piece = new float[4096];

        public void Dispose()
        {
            if (_clip != null) Microphone.End(_device);
            _clip = null;
        }
#endif
    }
}
