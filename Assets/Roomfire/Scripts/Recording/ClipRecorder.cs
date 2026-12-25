using System;
using System.Collections;
using System.IO;
using Roomfire.CameraRig;
using Roomfire.Core;
using Roomfire.UI;
using Roomfire.UI.V2;
using Unity.Collections;
using UnityEngine;

namespace Roomfire.Recording
{
    /// <summary>
    /// Cam Mode clip recorder: the REC button starts a 16:9 recording of what the player sees, without the
    /// buttons (max 60 s), stop opens the share sheet. Video is captured at end of frame at 30 fps,
    /// watermarked on the GPU and encoded natively; game audio comes from the AudioTap and is also
    /// kept beside the clip (<see cref="PcmSidecar"/>) for its other versions. The
    /// screen holds its landscape side while recording, so a clip never turns over.
    /// </summary>
    public sealed class ClipRecorder : MonoBehaviour
    {
        public const float MaxSeconds = 60f;
        public const int Fps = 30;

        private ArRig _rig;
        private HudController _hud;
        private AudioTap _audio;
        private FrameCompositor _compositor;
        private CleanView _view;
        private ClipExport _export;
        private PcmSidecar.Writer _sidecar;
        private float[] _audioChunk;
        private readonly WaitForEndOfFrame _endOfFrame = new WaitForEndOfFrame();
        private Coroutine _loop;
        private double _startTime;
        private double _nextFrameTime;
        private string _path;
        private bool _finishing;

        public bool IsRecording { get; private set; }
        public string LastClipPath { get; private set; }
        /// <summary>The last frame that went into a clip, as it was drawn; null before the first.</summary>
        public RenderTexture LastFrame => _compositor?.Composite;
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
            _export = ClipExport.Create(transform);
            PruneOldClips();
        }

        /// <summary>
        /// Clips, their audio sidecars (about 11 MB a minute) and other versions live in the cache only
        /// until they are shared or saved; whatever an earlier run of the app left there is removed.
        /// </summary>
        private static void PruneOldClips()
        {
            var dir = Path.Combine(Application.temporaryCachePath, "clips");
            if (!Directory.Exists(dir)) return;
            var launched = DateTime.UtcNow - TimeSpan.FromSeconds(Time.realtimeSinceStartupAsDouble);
            try
            {
                foreach (var file in Directory.GetFiles(dir))
                {
                    try { if (File.GetLastWriteTimeUtc(file) < launched) File.Delete(file); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            catch (IOException) { }
        }

        public void Toggle()
        {
            if (IsRecording) Stop();
            else StartRecording();
        }

        /// <summary>Phones with room for full HD frames; the rest record 720p.</summary>
        public static bool BigFrames => SystemInfo.graphicsMemorySize >= 2048 || SystemInfo.systemMemorySize >= 4096;

        /// <summary>Recording size: 1920x1080 on capable phones, 1280x720 when memory is small (16:9, the landscape screen).</summary>
        public static void OutputSize(out int width, out int height) => OutputSize(ClipAspect.Landscape, out width, out height);

        public static void OutputSize(ClipAspect aspect, out int width, out int height) =>
            RecordingFormat.OutputSize(aspect, BigFrames, out width, out height);

        /// <summary>Recording size for the whole screen, buttons and all.</summary>
        public static void ScreenSize(out int width, out int height) =>
            RecordingFormat.ScreenSize(Screen.width, Screen.height, BigFrames, out width, out height);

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
            if (RecordingRoom.IsShort(PhoneStorage.Free))
            {
                _hud.ShowToast("Storage is low: no room for a clip", 4f);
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
                VideoBitrate = RecordingFormat.VideoBitrate(w, h),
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
            try { _sidecar = new PcmSidecar.Writer(_path, _audio.SampleRate, _audio.Channels); }
            catch (IOException e) { Debug.LogWarning("[ROOMFIRE] No audio sidecar, so no other versions: " + e.Message); _sidecar = null; }
            _view = new CleanView(_rig, _hud);
            _audio.Arm();
            ScreenOrientationPolicy.Hold();
            _startTime = Time.realtimeSinceStartupAsDouble;
            _nextFrameTime = _startTime;
            IsRecording = true;
            UiFeedback.Play(UiCues.RecStart);
            _hud.SetRecording(true, 0f);
            _loop = StartCoroutine(CaptureLoop());
        }

        private IEnumerator CaptureLoop()
        {
            while (IsRecording)
            {
                yield return _endOfFrame;
                Capture();
            }
        }

        /// <summary>At the end of a frame: its picture goes into the clip, once the next one is due.</summary>
        public void Capture()
        {
            if (!IsRecording) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (!_view.Take(_compositor, (long)((now - _startTime) * 1_000_000.0))) return;
            _nextFrameTime = Math.Max(_nextFrameTime + 1.0 / Fps, now - 0.5 / Fps);
            _view.Next(_nextFrameTime);
        }

        private void OnFrame(NativeArray<byte> nv12, long pts)
        {
            if (IsRecording || _finishing) ClipEncoder.PushVideo(nv12, pts);
        }

        private void Update()
        {
            if (IsRecording)
            {
                DrainAudio();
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
            _view.Dispose();
            _audio.Disarm();
            DrainAudio();
            _sidecar?.Dispose();
            _sidecar = null;
            ScreenOrientationPolicy.Release();
            ClipEncoder.End();
            _hud.SetRecording(false, 0f);
        }

        private void DrainAudio()
        {
            int n;
            for (int left = _audio.Due(); (n = _audio.Drain(_audioChunk, left)) > 0; left -= n)
            {
                ClipEncoder.PushAudio(0, _audioChunk, n);
                _sidecar?.Write(_audioChunk, n);
            }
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
            // The sound beside the clip runs from the press of the button, the clip itself from its first picture.
            ClipEncoder.SegmentSpan(0, out long first, out _);
            if (ShareScreen != null) ShareScreen.ShowVideo(_path, null, _export.For(_path, Math.Max(0, first) / 1e6), LastFrame);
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
