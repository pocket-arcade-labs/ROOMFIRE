using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Roomfire.Core;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace Roomfire.Recording
{
    /// <summary>One of the files a finished video can be sent as.</summary>
    public readonly struct ClipVersion
    {
        public readonly ClipAspect Aspect;
        public readonly bool BlurFaces;

        public ClipVersion(ClipAspect aspect, bool blurFaces) { Aspect = aspect; BlurFaces = blurFaces; }

        /// <summary>The video as it was made: 16:9, nothing blurred.</summary>
        public bool IsOriginal => Aspect == ClipAspect.Landscape && !BlurFaces;
    }

    /// <summary>
    /// The other versions of a finished 16:9 video, made on request: 9:16 for TikTok, Reels and Stories
    /// (spec §11.1), and either shape with the faces in it blurred (spec §8). Exactly one of done or failed
    /// is called, unless <see cref="Cancel"/> comes first.
    /// </summary>
    public interface IClipVersions
    {
        void Make(ClipVersion version, Action<float> progress, Action<string> done, Action<string> failed);
        void Cancel();
        /// <summary>How many faces the last version with blurred faces covers; -1 if it was made earlier.</summary>
        int FacesFound { get; }
    }

    /// <summary>
    /// The sound of a finished video, kept beside it as 16-bit PCM so its other versions can be encoded
    /// with the same sound (Unity cannot read audio back out of an MP4 offline). Header: "RFP1",
    /// sample rate (int32), channels (int16); then interleaved samples.
    /// </summary>
    public static class PcmSidecar
    {
        private static readonly byte[] Magic = { (byte)'R', (byte)'F', (byte)'P', (byte)'1' };

        public static string PathFor(string videoPath) => videoPath + ".pcm";

        /// <summary>Writes one. A full disk ends the sidecar and removes it, never the recording it belongs to.</summary>
        public sealed class Writer : IDisposable
        {
            private readonly string _path;
            private FileStream _file;
            private byte[] _bytes = new byte[0];

            public Writer(string videoPath, int sampleRate, int channels)
            {
                _path = PathFor(videoPath);
                _file = new FileStream(_path, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 16);
                _file.Write(Magic, 0, 4);
                _file.Write(BitConverter.GetBytes(sampleRate), 0, 4);
                _file.Write(BitConverter.GetBytes((short)channels), 0, 2);
            }

            public void Write(float[] samples, int count)
            {
                if (_file == null) return;
                if (_bytes.Length < count * 2) _bytes = new byte[count * 2];
                for (int i = 0; i < count; i++)
                {
                    short v = (short)Mathf.Clamp(Mathf.RoundToInt(samples[i] * 32767f), -32768, 32767);
                    _bytes[i * 2] = (byte)v;
                    _bytes[i * 2 + 1] = (byte)(v >> 8);
                }
                try { _file.Write(_bytes, 0, count * 2); }
                catch (IOException) { Drop(); }
            }

            public void Dispose()
            {
                try { _file?.Dispose(); }
                catch (IOException) { Drop(); }
                _file = null;
            }

            private void Drop()
            {
                var file = _file;
                _file = null;
                try { file.Dispose(); } catch (IOException) { }
                try { File.Delete(_path); } catch (IOException) { }
            }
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

            /// <summary>Leaves out so many seconds of what follows.</summary>
            public void Skip(double seconds) => _file.Seek((long)(seconds * SampleRate) * Channels * 2, SeekOrigin.Current);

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
    /// Makes another version of a finished video: reads it picture by picture (<see cref="VideoReader"/>),
    /// crops each frame to the new shape, blurs the faces in it if asked, and encodes it again with the sound
    /// from its <see cref="PcmSidecar"/>. A 9:16 cut keeps the middle 31.6% of the width (the crosshair and
    /// the aimed weapon stay, the hip weapon and the HUD's corner controls are cut) and gets the watermark
    /// again in the vertical safe zone, as the crop cuts away the 16:9 file's own; a version in the same shape
    /// keeps the mark it has. For faces, the phone's detector (<see cref="FaceFinder"/>) looks at every third
    /// frame while the last few wait in a queue, so a face is covered from before it was found
    /// (<see cref="FaceTracks"/>). The result is kept beside the video, so a second request is instant.
    /// The encoder is shared, so an export waits for it and gives up after a few seconds.
    /// </summary>
    public sealed class ClipExport : MonoBehaviour
    {
        private const float EncoderWait = 5f;
        /// <summary>The detector sees one frame in three; a frame leaves the queue when what is in the next ones is known.</summary>
        private const int LookEvery = 3, Queue = 8, Ahead = 7;
        /// <summary>The size of the picture it sees: a face five metres away is still some thirty pixels wide.</summary>
        private const int LookLong = 1280, LookShort = 720;

        private Coroutine _routine;
        /// <summary>Starts the export in progress over, and the same while the app is away from one it cut short.</summary>
        private Action _again, _resume;
        /// <summary>The files that were made whole: one that was given up half way may still be in its place.</summary>
        private readonly HashSet<string> _made = new HashSet<string>();
        private VideoReader _reader;
        private FrameCompositor _compositor;
        private PcmSidecar.Reader _pcm;
        private long _pushed;
        private double _deliveredSeconds;
        private bool _encoding;
        private string _output;
        private float[] _audio;

        private IFaceFinder _finder;
        private FaceTracks _faces;
        private RenderTexture _look;
        private RenderTexture[] _queue;
        private readonly long[] _queuePts = new long[Queue];
        private readonly FrameRect[] _found = new FrameRect[32], _covers = new FrameRect[FrameCompositor.MaxBlurRects];
        private bool _looking, _finding;
        private int _lookAt, _blind;
        private double _lookTime;
        private float _lookUntil;

        /// <summary>How many faces the last export covered; -1 if it had been made earlier.</summary>
        public int FacesFound { get; private set; } = -1;

        public static string OutputPathFor(string videoPath, ClipAspect shape, ClipVersion version) =>
            Path.Combine(Path.GetDirectoryName(videoPath) ?? "", Path.GetFileNameWithoutExtension(videoPath)
                + (version.Aspect != shape ? "_9x16" : "") + (version.BlurFaces ? "_faces" : "") + ".mp4");

        public static ClipExport Create(Transform parent)
        {
            var go = new GameObject("ClipExport");
            go.transform.SetParent(parent, false);
            return go.AddComponent<ClipExport>();
        }

        /// <summary>The versions of one 16:9 clip, for the share screen; null when it has no sidecar to take its sound from.</summary>
        /// <param name="begins">Where in that sound the clip begins (s).</param>
        public IClipVersions For(string videoPath, double begins = 0) =>
            File.Exists(PcmSidecar.PathFor(videoPath)) ? new Versions(this, videoPath, begins) : null;

        private sealed class Versions : IClipVersions
        {
            private readonly ClipExport _owner;
            private readonly string _path;
            private readonly double _begins;
            public Versions(ClipExport owner, string path, double begins) { _owner = owner; _path = path; _begins = begins; }
            public int FacesFound => _owner.FacesFound;
            public void Cancel() => _owner.Cancel();
            public void Make(ClipVersion version, Action<float> progress, Action<string> done, Action<string> failed) =>
                _owner.Run(_path, ClipAspect.Landscape, version, progress, done, failed, _begins);
        }

        /// <param name="shape">The source's own shape.</param>
        /// <param name="begins">Where in the sound of its sidecar the source begins (s).</param>
        public void Run(string source, ClipAspect shape, ClipVersion version, Action<float> progress, Action<string> done, Action<string> failed, double begins = 0)
        {
            Cancel();
            _again = () => Run(source, shape, version, progress, done, failed, begins);
            FacesFound = -1;
            _output = OutputPathFor(source, shape, version);
            if (_made.Contains(_output) && File.Exists(_output)) done?.Invoke(_output);
            else _routine = StartCoroutine(Routine(source, shape, version, progress, done, failed, begins));
        }

        /// <summary>Stops an export in progress without calling back; a half-written file is removed.</summary>
        public void Cancel()
        {
            _resume = null;
            if (_routine == null) return;
            StopAllCoroutines();
            _routine = null;
            if (_encoding && ClipEncoder.State == EncoderState.Recording) ClipEncoder.End();
            Cleanup(true);
        }

        /// <summary>As the recap does (<see cref="RecapRenderer"/>): cut short by the app going away, it starts over when the app is back.</summary>
        private void OnApplicationPause(bool paused)
        {
            if (paused && _routine != null)
            {
                var again = _again;
                Cancel();
                _resume = again;
            }
            else if (!paused && _resume != null) _resume();
        }

        private IEnumerator Routine(string source, ClipAspect shape, ClipVersion version, Action<float> progress, Action<string> done, Action<string> failed, double begins)
        {
            yield return null; // so that _routine is set before anything can end
            string sorry = version.BlurFaces ? "Faces could not be blurred on this phone" : "The 9:16 cut could not be made on this phone";
            _pcm = PcmSidecar.Reader.Open(source);
            if (_pcm == null) { Fail(failed, "This clip has no sound track to cut with"); yield break; }
            _pcm.Skip(begins);

            float until = Time.realtimeSinceStartup + EncoderWait;
            while (ClipEncoder.IsBusy)
            {
                if (Time.realtimeSinceStartup > until) { Fail(failed, "The recorder is busy; try again in a moment"); yield break; }
                yield return null;
            }

            _reader = new VideoReader(source);
            yield return _reader.Opening();
            if (_reader.State != VideoReader.Ready) { Fail(failed, "The clip could not be opened"); yield break; }

            ClipRecorder.OutputSize(version.Aspect, out int w, out int h);
            _compositor = new FrameCompositor(w, h, RecordingSettings.Watermark) { BurnWatermark = version.Aspect != shape };
            _compositor.FrameReady += OnFrame;
            _deliveredSeconds = 0;
            _audio = new float[_pcm.SampleRate * _pcm.Channels / 10];
            if (version.BlurFaces && !OpenFaces(w, h)) { Fail(failed, sorry); yield break; }

            var config = new EncoderConfig
            {
                Width = w,
                Height = h,
                Fps = ClipRecorder.Fps,
                VideoBitrate = RecordingFormat.VideoBitrate(w, h),
                PreferHevc = false, // share targets: H.264 (decision 13)
                AudioSampleRate = _pcm.SampleRate,
                AudioChannels = _pcm.Channels,
                AudioBitrate = 128_000,
                AudioTracks = 1,
                SegmentSeconds = 0f,
                Realtime = false,
            };
            if (!ClipEncoder.Begin(_output, config)) { Fail(failed, sorry); yield break; }
            _encoding = true;

            // The clip is variable frame rate: the recorder stamps real time and skips frames when the
            // game runs slow. So take its pictures in order and stamp each with its own time (not
            // index / rate), and feed the real-time audio up to that time.
            int count = 0, read = 0, sent = 0;
            bool more = true;
            while (more || sent < read)
            {
                if (more)
                {
                    yield return _reader.Next();
                    more = _reader.State == VideoReader.Ready;
                    if (more) count++;
                }
                long pts = (long)Math.Round(_reader.Time * 1e6);
                if (_faces == null)
                {
                    if (!more) break;
                    yield return Send(_reader.Picture, pts);
                    if (ClipEncoder.State == EncoderState.Failed) { Fail(failed, sorry); yield break; }
                }
                else
                {
                    if (more)
                    {
                        _compositor.Crop(_reader.Picture, false, _queue[read % Queue]);
                        _queuePts[read % Queue] = pts;
                        if (read % LookEvery == 0)
                        {
                            while (_looking) yield return null;
                            Look(_queue[read % Queue], read, pts);
                        }
                        read++;
                    }
                    while (sent < read && (!more || read - sent == Queue))
                    {
                        while (_looking && (!more || _lookAt < sent + Ahead)) yield return null;
                        // One look that failed lies between two that did not. More, and faces would go bare.
                        if (_blind > 1) { Fail(failed, sorry); yield break; }
                        int slot = sent % Queue;
                        _compositor.SetBlurs(_covers, _faces.At(_queuePts[slot] / 1e6, _covers));
                        yield return Send(_queue[slot], _queuePts[slot]);
                        if (ClipEncoder.State == EncoderState.Failed) { Fail(failed, sorry); yield break; }
                        sent++;
                    }
                }
                progress?.Invoke(0.95f * Mathf.Clamp01((float)(_reader.Time / Math.Max(1e-3, _reader.Length))));
            }

            _compositor.Flush();
            PushAudioUpTo(double.MaxValue);
            ClipEncoder.End();
            while (ClipEncoder.State == EncoderState.Finishing || ClipEncoder.State == EncoderState.Recording) yield return null;
            _encoding = false;
            bool ok = ClipEncoder.State == EncoderState.Done && _reader.State == VideoReader.End && count > 0; // half a video is none
            Debug.Log($"[ROOMFIRE] Video {Path.GetFileName(_output)}: {count} pictures up to {_reader.Time:0.00} of {_reader.Length:0.00} s, {(ok ? "whole" : "given up")}");
            if (_faces != null) FacesFound = _faces.Count;
            _routine = null;
            Cleanup(!ok);
            if (ok)
            {
                _made.Add(_output);
                progress?.Invoke(1f);
                done?.Invoke(_output);
            }
            else failed?.Invoke(sorry);
        }

        private IEnumerator Send(Texture frame, long pts)
        {
            while (!_compositor.CanSubmit || !ClipEncoder.CanAcceptVideo)
            {
                if (ClipEncoder.State == EncoderState.Failed) yield break;
                PushAudioUpTo(_deliveredSeconds);
                if (!ClipEncoder.CanAcceptVideo && ClipEncoder.WantsAudio) PushAudioUpTo(_pushed / (double)(_pcm.SampleRate * _pcm.Channels) + 0.5);
                yield return null;
            }
            _compositor.Submit(frame, false, pts);
            PushAudioUpTo(_deliveredSeconds);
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
                if (n <= 0) { ClipEncoder.EndAudio(); return; }
                ClipEncoder.PushAudio(0, _audio, n);
                _pushed += n;
            }
        }

        // ---- Faces

        private bool OpenFaces(int w, int h)
        {
            _finder = FaceFinder.Open();
            if (_finder == null) return false;
            _faces = new FaceTracks((float)w / h);
            _blind = 0;
            _look = Frame("ClipLook", w > h ? LookLong : LookShort, w > h ? LookShort : LookLong);
            _queue = new RenderTexture[Queue];
            for (int i = 0; i < Queue; i++) _queue[i] = Frame("ClipQueue", w, h);
            return true;
        }

        internal static RenderTexture Frame(string name, int w, int h)
        {
            var rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = name, wrapMode = TextureWrapMode.Clamp };
            rt.Create();
            return rt;
        }

        /// <summary>Shows a frame to the detector; Update takes what it found.</summary>
        private void Look(RenderTexture frame, int index, long pts)
        {
            _looking = true;
            _lookAt = index;
            _lookTime = pts / 1e6;
            _lookUntil = Time.realtimeSinceStartup + 15f; // the first look loads the detector
            _compositor.Crop(frame, true, _look); // its top row first in memory, as the detectors read it
            var finder = _finder;
            AsyncGPUReadback.Request(_look, 0, TextureFormat.RGBA32, request =>
            {
                if (_finder == null || _finder != finder) return; // cancelled meanwhile
                if (!request.hasError && _finder.Start(request.GetData<byte>(), request.width, request.height)) { _finding = true; return; }
                _blind++;
                _looking = false;
            });
        }

        private void Update()
        {
            if (!_looking) return;
            int n = _finding ? _finder.Poll(_found) : FaceFinder.Working;
            if (n == FaceFinder.Working && Time.realtimeSinceStartup < _lookUntil) return;
            if (n < 0) _blind++;
            else
            {
                _blind = 0;
                _faces.Add(_lookTime, _found, n);
            }
            _finding = _looking = false;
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
            _encoding = _looking = _finding = false;
            _pushed = 0;
            if (_finder != null) { _finder.Dispose(); _finder = null; }
            _faces = null;
            if (_compositor != null) { _compositor.Dispose(); _compositor = null; }
            if (_look != null) { _look.Release(); Destroy(_look); _look = null; }
            if (_queue != null) foreach (var rt in _queue) if (rt != null) { rt.Release(); Destroy(rt); }
            _queue = null;
            if (_reader != null) { _reader.Dispose(); _reader = null; }
            if (_pcm != null) { _pcm.Dispose(); _pcm = null; }
            if (removeOutput && !string.IsNullOrEmpty(_output))
            {
                try { if (File.Exists(_output)) File.Delete(_output); } catch (IOException) { }
            }
        }

        private void OnDestroy() => Cancel();
    }
}
