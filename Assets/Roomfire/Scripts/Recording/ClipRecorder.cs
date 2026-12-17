using System;
using System.Collections;
using System.IO;
using Roomfire.CameraRig;
using Roomfire.UI;
using Unity.Collections;
using UnityEngine;

namespace Roomfire.Recording
{
    /// <summary>
    /// Cam Mode clip recorder: the REC button starts a 9:16 recording of what the player sees
    /// (max 60 s), stop opens the share sheet. Video is captured at end of frame at 30 fps,
    /// watermarked on the GPU and encoded natively; game audio comes from the AudioTap.
    /// </summary>
    public sealed class ClipRecorder : MonoBehaviour
    {
        public const float MaxSeconds = 60f;
        public const int Fps = 30;

        private ArRig _rig;
        private HudController _hud;
        private AudioTap _audio;
        private FrameCompositor _compositor;
        private float[] _audioChunk;
        private readonly WaitForEndOfFrame _endOfFrame = new WaitForEndOfFrame();
        private Coroutine _loop;
        private double _startTime;
        private double _nextFrameTime;
        private string _path;
        private bool _finishing;

        public bool IsRecording { get; private set; }
        public string LastClipPath { get; private set; }
        public event Action<string> ClipSaved;
        /// <summary>Optional: finished clips open the share screen instead of the bare system sheet.</summary>
        public ShareScreen ShareScreen { get; set; }

        public void Init(ArRig rig, HudController hud)
        {
            _rig = rig;
            _hud = hud;
            var listenerGo = rig.WorldCamera.gameObject;
            if (listenerGo.GetComponent<AudioListener>() == null) listenerGo.AddComponent<AudioListener>();
            _audio = listenerGo.GetComponent<AudioTap>();
            if (_audio == null) _audio = listenerGo.AddComponent<AudioTap>();
        }

        public void Toggle()
        {
            if (IsRecording) Stop();
            else StartRecording();
        }

        public static void OutputSize(out int width, out int height)
        {
            // 1080x1920 on capable devices; drop to 720x1280 when the GPU memory is small.
            bool big = SystemInfo.graphicsMemorySize >= 2048 || SystemInfo.systemMemorySize >= 4096;
            width = big ? 1080 : 720;
            height = big ? 1920 : 1280;
        }

        private void StartRecording()
        {
            if (_finishing)
            {
                _hud.ShowToast("Saving the last clip");
                return;
            }
            if (ClipEncoder.IsBusy)
            {
                // The match recap shares the encoder and is still being made.
                _hud.ShowToast("Still making the recap");
                return;
            }
            OutputSize(out int w, out int h);
            if (_compositor == null || _compositor.Width != w)
            {
                _compositor?.Dispose();
                _compositor = new FrameCompositor(w, h, RecordingSettings.Watermark);
                _compositor.FrameReady += OnFrame;
            }
            if (_audioChunk == null) _audioChunk = new float[_audio.SampleRate * _audio.Channels / 2];

            var dir = Path.Combine(Application.temporaryCachePath, "clips");
            Directory.CreateDirectory(dir);
            _path = Path.Combine(dir, "ROOMFIRE_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".mp4");

            var config = new EncoderConfig
            {
                Width = w,
                Height = h,
                Fps = Fps,
                VideoBitrate = w >= 1080 ? 10_000_000 : 6_000_000,
                PreferHevc = false, // H.264 for share-target compatibility (decision 13)
                AudioSampleRate = _audio.SampleRate,
                AudioChannels = _audio.Channels,
                AudioBitrate = 128_000,
                AudioTracks = 1,
                Realtime = true,
            };
            if (!ClipEncoder.Begin(_path, config))
            {
                _hud.ShowToast("Recording is not available on this device");
                return;
            }
            _audio.Arm();
            _startTime = Time.realtimeSinceStartupAsDouble;
            _nextFrameTime = _startTime;
            IsRecording = true;
            _hud.SetRecording(true, 0f);
            _loop = StartCoroutine(CaptureLoop());
        }

        private IEnumerator CaptureLoop()
        {
            while (IsRecording)
            {
                yield return _endOfFrame;
                if (!IsRecording) break;
                double now = Time.realtimeSinceStartupAsDouble;
                if (now + 0.002 < _nextFrameTime) continue;
                _nextFrameTime = Math.Max(_nextFrameTime + 1.0 / Fps, now - 0.5 / Fps);
                _compositor.CaptureScreen((long)((now - _startTime) * 1_000_000.0));
            }
        }

        private void OnFrame(NativeArray<byte> nv12, long pts)
        {
            if (IsRecording || _finishing) ClipEncoder.PushVideo(nv12, pts);
        }

        private void Update()
        {
            if (IsRecording)
            {
                int n;
                while ((n = _audio.Drain(_audioChunk)) > 0) ClipEncoder.PushAudio(0, _audioChunk, n);
                float elapsed = (float)(Time.realtimeSinceStartupAsDouble - _startTime);
                _hud.SetRecording(true, elapsed);
                if (elapsed >= MaxSeconds) Stop();
            }
            else if (_finishing)
            {
                var state = ClipEncoder.State;
                if (state == EncoderState.Done) Finish(true);
                else if (state == EncoderState.Failed || state == EncoderState.Idle) Finish(false);
            }
        }

        private void Stop()
        {
            if (!IsRecording) return;
            IsRecording = false;
            _finishing = true;
            if (_loop != null) StopCoroutine(_loop);
            _compositor.Flush(); // deliver frames still in flight before closing the file
            _audio.Disarm();
            int n;
            while ((n = _audio.Drain(_audioChunk)) > 0) ClipEncoder.PushAudio(0, _audioChunk, n);
            ClipEncoder.End();
            _hud.SetRecording(false, 0f);
        }

        private void Finish(bool ok)
        {
            _finishing = false;
            if (!ok || !ClipEncoder.IsSupported)
            {
                _hud.ShowToast(ClipEncoder.IsSupported ? "Clip could not be saved" : "Clip recorded (editor: no file)");
                return;
            }
            LastClipPath = _path;
            ClipSaved?.Invoke(_path);
            if (ShareScreen != null) ShareScreen.ShowVideo(_path);
            else ShareService.Share(_path);
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused && IsRecording) Stop();
        }

        private void OnDestroy()
        {
            if (IsRecording) Stop();
            _compositor?.Dispose();
        }
    }
}
