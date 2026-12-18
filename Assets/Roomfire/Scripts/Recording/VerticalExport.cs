using System;
using System.Collections;
using System.IO;
using Roomfire.Core;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Video;

namespace Roomfire.Recording
{
    /// <summary>
    /// A 9:16 version of a finished 16:9 video, made on request for TikTok, Reels and Stories
    /// (spec §11.1). Exactly one of done or failed is called, unless <see cref="Cancel"/> comes first.
    /// </summary>
    public interface IVerticalCut
    {
        void Make(Action<float> progress, Action<string> done, Action<string> failed);
        void Cancel();
    }

    /// <summary>
    /// The game audio of a clip, kept beside it as 16-bit PCM so the 9:16 cut can be re-encoded
    /// with the same sound (Unity cannot read audio back out of an MP4 offline). Header: "RFP1",
    /// sample rate (int32), channels (int16); then interleaved samples.
    /// </summary>
    public static class PcmSidecar
    {
        private static readonly byte[] Magic = { (byte)'R', (byte)'F', (byte)'P', (byte)'1' };

        public static string PathFor(string videoPath) => videoPath + ".pcm";

        public sealed class Writer : IDisposable
        {
            private readonly FileStream _file;
            private byte[] _bytes = new byte[0];

            public Writer(string videoPath, int sampleRate, int channels)
            {
                _file = new FileStream(PathFor(videoPath), FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 16);
                _file.Write(Magic, 0, 4);
                _file.Write(BitConverter.GetBytes(sampleRate), 0, 4);
                _file.Write(BitConverter.GetBytes((short)channels), 0, 2);
            }

            public void Write(float[] samples, int count)
            {
                if (_bytes.Length < count * 2) _bytes = new byte[count * 2];
                for (int i = 0; i < count; i++)
                {
                    short v = (short)Mathf.Clamp(Mathf.RoundToInt(samples[i] * 32767f), -32768, 32767);
                    _bytes[i * 2] = (byte)v;
                    _bytes[i * 2 + 1] = (byte)(v >> 8);
                }
                _file.Write(_bytes, 0, count * 2);
            }

            public void Dispose() => _file.Dispose();
        }

        public sealed class Reader : IDisposable
        {
            private readonly FileStream _file;
            private byte[] _bytes = new byte[0];
            public int SampleRate { get; }
            public int Channels { get; }

            private Reader(FileStream file, int rate, int channels) { _file = file; SampleRate = rate; Channels = channels; }

            public static Reader Open(string videoPath)
            {
                string path = PathFor(videoPath);
                if (!File.Exists(path)) return null;
                var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
                var head = new byte[10];
                if (file.Read(head, 0, 10) != 10 || head[0] != Magic[0] || head[1] != Magic[1] || head[2] != Magic[2] || head[3] != Magic[3])
                {
                    file.Dispose();
                    return null;
                }
                int rate = BitConverter.ToInt32(head, 4), channels = BitConverter.ToInt16(head, 8);
                if (rate <= 0 || channels <= 0) { file.Dispose(); return null; }
                return new Reader(file, rate, channels);
            }

            /// <summary>Reads up to count interleaved samples into dst; returns how many (0 at the end).</summary>
            public int Read(float[] dst, int count)
            {
                if (_bytes.Length < count * 2) _bytes = new byte[count * 2];
                int got = _file.Read(_bytes, 0, count * 2) / 2;
                for (int i = 0; i < got; i++) dst[i] = (short)(_bytes[i * 2] | (_bytes[i * 2 + 1] << 8)) / 32768f;
                return got;
            }

            public void Dispose() => _file.Dispose();
        }
    }

    /// <summary>
    /// Makes the 9:16 cut of a 16:9 Cam Mode clip: decodes it frame by frame (offline, as the recap
    /// does), centre-crops each frame to 9:16 in the FrameCompositor, burns the watermark again in
    /// the vertical safe zone (the 16:9 file's own mark sits in a corner the crop cuts away) and
    /// re-encodes with the clip's game audio from its <see cref="PcmSidecar"/>. The cut keeps the
    /// middle 31.6% of the width: the crosshair and the aimed weapon stay, the hip weapon and the
    /// HUD's corner controls are cut. The result is kept beside the clip, so a second request is
    /// instant. The encoder is shared, so a cut waits for it and gives up after a few seconds.
    /// </summary>
    public sealed class VerticalExport : MonoBehaviour
    {
        private const float EncoderWait = 5f;

        private Coroutine _routine;
        private VideoPlayer _player;
        private FrameCompositor _compositor;
        private PcmSidecar.Reader _pcm;
        private long _playerFrame = -1, _pushed;
        private double _frameTime, _deliveredSeconds;
        private bool _frameArrived, _encoding;
        private string _output;
        private float[] _audio;

        public bool IsRunning => _routine != null;

        public static string OutputPathFor(string videoPath) =>
            Path.Combine(Path.GetDirectoryName(videoPath) ?? "", Path.GetFileNameWithoutExtension(videoPath) + "_9x16.mp4");

        public static VerticalExport Create(Transform parent)
        {
            var go = new GameObject("VerticalExport");
            go.transform.SetParent(parent, false);
            return go.AddComponent<VerticalExport>();
        }

        /// <summary>The cut of one clip, for the share screen; null when the clip has no sidecar to cut with.</summary>
        public IVerticalCut For(string videoPath) =>
            File.Exists(PcmSidecar.PathFor(videoPath)) || File.Exists(OutputPathFor(videoPath)) ? new Cut(this, videoPath) : null;

        private sealed class Cut : IVerticalCut
        {
            private readonly VerticalExport _owner;
            private readonly string _path;
            public Cut(VerticalExport owner, string path) { _owner = owner; _path = path; }
            public void Make(Action<float> progress, Action<string> done, Action<string> failed) => _owner.Run(_path, progress, done, failed);
            public void Cancel() => _owner.Cancel();
        }

        public void Run(string source, Action<float> progress, Action<string> done, Action<string> failed)
        {
            Cancel();
            _routine = StartCoroutine(Routine(source, progress, done, failed));
        }

        /// <summary>Stops a cut in progress without calling back; a half-written file is removed.</summary>
        public void Cancel()
        {
            if (_routine == null) return;
            StopCoroutine(_routine);
            _routine = null;
            if (_encoding && ClipEncoder.State == EncoderState.Recording) ClipEncoder.End();
            Cleanup(true);
        }

        private IEnumerator Routine(string source, Action<float> progress, Action<string> done, Action<string> failed)
        {
            _output = OutputPathFor(source);
            if (File.Exists(_output))
            {
                _routine = null;
                done?.Invoke(_output);
                yield break;
            }
            _pcm = PcmSidecar.Reader.Open(source);
            if (_pcm == null) { Fail(failed, "This clip has no sound track to cut with"); yield break; }

            float until = Time.realtimeSinceStartup + EncoderWait;
            while (ClipEncoder.IsBusy)
            {
                if (Time.realtimeSinceStartup > until) { Fail(failed, "The recorder is busy; try again in a moment"); yield break; }
                yield return null;
            }

            _player = gameObject.AddComponent<VideoPlayer>();
            _player.playOnAwake = false;
            _player.source = VideoSource.Url;
            _player.renderMode = VideoRenderMode.APIOnly;
            _player.audioOutputMode = VideoAudioOutputMode.None;
            _player.skipOnDrop = false;
            _player.waitForFirstFrame = true;
            _player.sendFrameReadyEvents = true;
            _player.frameReady += (p, idx) => { _playerFrame = idx; _frameTime = p.time; _frameArrived = true; };
            _player.url = source;
            _player.Prepare();
            until = Time.realtimeSinceStartup + 5f;
            while (!_player.isPrepared && Time.realtimeSinceStartup < until) yield return null;
            if (!_player.isPrepared) { Fail(failed, "The clip could not be opened"); yield break; }
            _player.Pause();
            _playerFrame = -1;

            long frames = (long)_player.frameCount;
            double length = _player.length > 0 ? _player.length : frames / (double)ClipRecorder.Fps;
            double rate = _player.frameRate > 1 ? _player.frameRate : ClipRecorder.Fps;
            ClipRecorder.OutputSize(ClipAspect.Vertical, out int w, out int h);
            _compositor = new FrameCompositor(w, h, RecordingSettings.Watermark) { BurnWatermark = true };
            _compositor.FrameReady += OnFrame;
            _deliveredSeconds = 0;
            _audio = new float[_pcm.SampleRate * _pcm.Channels / 10];

            var config = new EncoderConfig
            {
                Width = w,
                Height = h,
                Fps = Mathf.RoundToInt((float)rate),
                VideoBitrate = RecordingFormat.VideoBitrate(w, h),
                PreferHevc = false, // share targets: H.264 (decision 13)
                AudioSampleRate = _pcm.SampleRate,
                AudioChannels = _pcm.Channels,
                AudioBitrate = 128_000,
                AudioTracks = 1,
                SegmentSeconds = 0f,
                Realtime = false,
            };
            if (!ClipEncoder.Begin(_output, config)) { Fail(failed, "The 9:16 cut could not be made on this phone"); yield break; }
            _encoding = true;

            // The clip is variable frame rate: the recorder stamps real time and skips frames when the
            // game runs slow. So step through the decoded frames in order and stamp each with its own
            // presentation time (not index / rate), and feed the real-time audio up to that time.
            // The first frame is sought explicitly, so frame 0 is never skipped.
            long lastPts = -1;
            for (long n = 0; n <= frames + 1; n++)
            {
                _frameArrived = false;
                if (n == 0) _player.frame = 0;
                else _player.StepForward();
                float deadline = Time.realtimeSinceStartup + 2f;
                while (!_frameArrived && Time.realtimeSinceStartup < deadline) yield return null;
                if (!_frameArrived) break; // past the last frame
                var tex = _player.texture;
                long pts = (long)(_frameTime * 1_000_000.0);
                if (tex != null && pts > lastPts)
                {
                    while (!_compositor.CanSubmit || !ClipEncoder.CanAcceptVideo)
                    {
                        if (ClipEncoder.State == EncoderState.Failed) { Fail(failed, "The 9:16 cut could not be made on this phone"); yield break; }
                        yield return null;
                    }
                    _compositor.Submit(tex, false, pts);
                    lastPts = pts;
                    PushAudioUpTo(_deliveredSeconds);
                }
                progress?.Invoke(0.95f * Mathf.Clamp01((float)(_frameTime / Math.Max(1e-3, length))));
                if (frames > 0 && _playerFrame >= frames - 1) break;
            }

            _compositor.Flush();
            PushAudioUpTo(double.MaxValue);
            ClipEncoder.End();
            while (ClipEncoder.State == EncoderState.Finishing || ClipEncoder.State == EncoderState.Recording) yield return null;
            _encoding = false;
            bool ok = ClipEncoder.State == EncoderState.Done;
            _routine = null;
            Cleanup(!ok);
            if (ok)
            {
                progress?.Invoke(1f);
                done?.Invoke(_output);
            }
            else failed?.Invoke("The 9:16 cut could not be made on this phone");
        }

        private void OnFrame(NativeArray<byte> nv12, long pts)
        {
            ClipEncoder.PushVideo(nv12, pts);
            _deliveredSeconds = pts / 1_000_000.0;
        }

        /// <summary>Feeds the sidecar's samples up to a time, in step with the delivered video.</summary>
        private void PushAudioUpTo(double seconds)
        {
            long target = seconds >= double.MaxValue ? long.MaxValue : (long)(seconds * _pcm.SampleRate) * _pcm.Channels;
            while (_pushed < target)
            {
                int want = (int)Math.Min(_audio.Length, target - _pushed);
                int n = _pcm.Read(_audio, want);
                if (n <= 0) return;
                ClipEncoder.PushAudio(0, _audio, n);
                _pushed += n;
            }
        }
        private void Fail(Action<string> failed, string message)
        {
            _routine = null;
            if (_encoding && ClipEncoder.State == EncoderState.Recording) ClipEncoder.End();
            Cleanup(true);
            failed?.Invoke(message);
        }

        private void Cleanup(bool removeOutput)
        {
            _encoding = false;
            _pushed = 0;
            if (_compositor != null) { _compositor.Dispose(); _compositor = null; }
            if (_player != null) { Destroy(_player); _player = null; }
            if (_pcm != null) { _pcm.Dispose(); _pcm = null; }
            if (removeOutput && !string.IsNullOrEmpty(_output))
            {
                try { if (File.Exists(_output)) File.Delete(_output); } catch (IOException) { }
            }
        }

        private void OnDestroy() => Cancel();
    }
}
