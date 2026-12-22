using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Roomfire.CameraRig;
using Roomfire.Core;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace Roomfire.Recording
{
    public enum HudCapture { Full, Clean }
    public enum CreatorAudio { Game, Mic, Both }

    [Serializable]
    public struct MatchRecorderOptions
    {
        /// <summary>Keep the whole match (creator mode) instead of only the footage around moments.</summary>
        public bool CreatorMode;
        public HudCapture Hud;
        public CreatorAudio Audio;

        public static MatchRecorderOptions Highlights => new MatchRecorderOptions { CreatorMode = false, Hud = HudCapture.Full, Audio = CreatorAudio.Game };
    }

    public sealed class RecordedSegment
    {
        public int Index;
        public string Path;
        public double Start; // seconds on the recording clock
        public double End;
        public bool Deleted;
    }

    /// <summary>What a finished match recording leaves behind for the recap and creator export.</summary>
    public sealed class MatchRecording
    {
        public string Directory;
        public readonly List<RecordedSegment> Segments = new List<RecordedSegment>();
        public readonly List<Moment> Moments = new List<Moment>();
        public string GameAudioPath;   // 16-bit PCM, interleaved, recording clock from 0
        public int SampleRate;
        public int Channels;
        public bool CreatorMode;
        public bool WatermarkBurned;    // segments already carry the watermark (creator mode)
        public string CreatorVideoPath; // whole match (creator mode), after concatenation
        public string MarkersPath;      // JSON sidecar with kill markers

        public List<TimeRange> Footage()
        {
            var list = new List<TimeRange>();
            foreach (var s in Segments)
                if (!s.Deleted && s.End > s.Start) list.Add(new TimeRange(s.Start, s.End));
            // Adjacent segments form one continuous range.
            var merged = new List<TimeRange>();
            foreach (var r in list)
            {
                if (merged.Count > 0 && r.Start - merged[merged.Count - 1].End < 0.1)
                    merged[merged.Count - 1] = new TimeRange(merged[merged.Count - 1].Start, r.End);
                else merged.Add(r);
            }
            return merged;
        }
    }

    /// <summary>
    /// Records a match from the player's point of view (spec §11). The encoder writes ~10 s segment
    /// files; in highlight mode, segments with no marked moment nearby are deleted as soon as they
    /// close, so storage stays bounded (this is the "ring buffer of compressed frames": only footage
    /// that can appear in the recap is kept). Creator mode keeps everything and adds a mic track,
    /// clean-HUD capture and a markers sidecar. Game audio is also written as raw PCM for the recap mix.
    /// Frames are dropped, never queued, when the encoder is behind, so gameplay stays above 30 fps.
    /// </summary>
    public sealed class MatchRecorder : MonoBehaviour
    {
        public const int Fps = 30;
        public const float SegmentSeconds = 10f;
        public const double KeepMargin = 1.0;

        private ArRig _rig;
        private AudioTap _audio;
        private MicTap _mic;
        private FrameCompositor _compositor;
        private RTHandle _clean;
        private Texture2D _crosshair;
        private float[] _chunk;
        private byte[] _pcmBytes;
        private FileStream _pcm;
        private readonly WaitForEndOfFrame _endOfFrame = new WaitForEndOfFrame();
        private double _startTime, _nextFrameTime;
        private MatchRecording _rec;
        private MatchRecorderOptions _options;
        private string _prefix;
        private int _micTrack = -1;
        private bool _gameToTrack0 = true;

        public bool IsRecording { get; private set; }
        public bool IsFinishing { get; private set; }
        public double Now => IsRecording ? Time.realtimeSinceStartupAsDouble - _startTime : 0;
        public event Action<MatchRecording> Finished;

        public void Init(ArRig rig)
        {
            _rig = rig;
            var go = rig.WorldCamera.gameObject;
            if (go.GetComponent<AudioListener>() == null) go.AddComponent<AudioListener>();
            _audio = go.GetComponent<AudioTap>();
            if (_audio == null) _audio = go.AddComponent<AudioTap>();
            PruneOldMatches(0);
        }

        /// <summary>
        /// A match's footage and its recap stay in the cache only until they are shared or saved (DECISIONS 143).
        /// What an earlier run of the app left there goes when the app starts; during a run the last match stays
        /// while the next one is recorded, because another app may still be reading the video it was sent.
        /// </summary>
        private static void PruneOldMatches(int keep)
        {
            try
            {
                var old = Directory.GetDirectories(Application.temporaryCachePath, "match_*");
                Array.Sort(old, StringComparer.Ordinal); // named by the time they began
                for (int i = 0; i < old.Length - keep; i++)
                {
                    try { Directory.Delete(old[i], true); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public void Begin(MatchRecorderOptions options)
        {
            if (IsRecording || IsFinishing) return;
            StartCoroutine(BeginRoutine(options));
        }

        private IEnumerator BeginRoutine(MatchRecorderOptions options)
        {
            _options = options;
            bool wantMic = options.CreatorMode && options.Audio != CreatorAudio.Game;
            if (wantMic)
            {
                bool granted = false;
                yield return MicTap.RequestPermission(g => granted = g);
                if (!granted) { wantMic = false; _options.Audio = CreatorAudio.Game; }
            }

            ClipRecorder.OutputSize(out int w, out int h);
            _compositor?.Dispose();
            _compositor = new FrameCompositor(w, h, RecordingSettings.Watermark);
            // Highlight-only segments are intermediate files (never exported, deleted after the recap):
            // the recap burns the watermark. Creator-mode segments become an export themselves.
            _compositor.BurnWatermark = options.CreatorMode;
            _compositor.FrameReady += OnFrame;

            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            _rec = new MatchRecording
            {
                Directory = Path.Combine(Application.temporaryCachePath, "match_" + stamp),
                SampleRate = _audio.SampleRate,
                Channels = _audio.Channels,
                CreatorMode = options.CreatorMode,
                WatermarkBurned = options.CreatorMode,
            };
            PruneOldMatches(1);
            Directory.CreateDirectory(_rec.Directory);
            _prefix = Path.Combine(_rec.Directory, "seg");
            _rec.GameAudioPath = Path.Combine(_rec.Directory, "game.pcm");
            _pcm = new FileStream(_rec.GameAudioPath, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 16);

            _chunk = new float[_audio.SampleRate * _audio.Channels / 2];
            _pcmBytes = new byte[_chunk.Length * 2];

            // Track layout: game only -> [game]; mic only -> [mic]; both -> [game, mic].
            int tracks = 1;
            _gameToTrack0 = true;
            _micTrack = -1;
            if (wantMic)
            {
                _mic = new MicTap();
                if (_mic.Start(_audio.SampleRate, _audio.Channels))
                {
                    if (_options.Audio == CreatorAudio.Mic) { _gameToTrack0 = false; _micTrack = 0; }
                    else { tracks = 2; _micTrack = 1; }
                }
                else { _mic.Dispose(); _mic = null; }
            }

            if (options.Hud == HudCapture.Clean && options.CreatorMode)
            {
                _clean = RTHandles.Alloc(UnityEngine.Screen.width, UnityEngine.Screen.height, GraphicsFormat.R8G8B8A8_SRGB, name: "CleanCapture");
                CleanCaptureFeature.Target = _clean;
                CleanCaptureFeature.Source = _rig.ViewModelCamera;
                _crosshair = CrosshairOverlay.Create(w, h);
                _compositor.SetOverlay(_crosshair);
            }

            var config = new EncoderConfig
            {
                Width = w,
                Height = h,
                Fps = Fps,
                VideoBitrate = RecordingFormat.VideoBitrate(w, h),
                PreferHevc = options.CreatorMode, // creator files stay on device; share clips stay H.264
                AudioSampleRate = _audio.SampleRate,
                AudioChannels = _audio.Channels,
                AudioBitrate = 128_000,
                AudioTracks = tracks,
                SegmentSeconds = SegmentSeconds,
                Realtime = true,
            };
            if (!ClipEncoder.Begin(_prefix, config))
            {
                Debug.LogWarning("[ROOMFIRE] Match recording unavailable on this device.");
                Cleanup();
                yield break;
            }
            _audio.Arm();
            _startTime = _nextFrameTime = Time.realtimeSinceStartupAsDouble;
            IsRecording = true;
            ScreenOrientationPolicy.Hold(); // the match is one file: the screen keeps its side until it ends
            StartCoroutine(CaptureLoop());
        }

        /// <summary>Marks a moment at the current recording time (kills, streaks, objectives).</summary>
        public void Mark(MomentKind kind)
        {
            if (IsRecording) _rec.Moments.Add(new Moment(Now, kind));
        }

        /// <summary>Re-labels the latest kill as the match's final kill (called at match end).</summary>
        public void MarkLastKillFinal()
        {
            if (_rec == null) return;
            for (int i = _rec.Moments.Count - 1; i >= 0; i--)
                if (_rec.Moments[i].Kind == MomentKind.Kill)
                {
                    var m = _rec.Moments[i];
                    m.Kind = MomentKind.FinalKill;
                    _rec.Moments[i] = m;
                    return;
                }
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
                long pts = (long)((now - _startTime) * 1_000_000.0);
                if (_clean != null)
                {
                    if (CleanCaptureFeature.LastCopiedFrame != Time.frameCount) continue;
                    _compositor.Submit(_clean.rt, false, pts);
                }
                else _compositor.CaptureScreen(pts);
            }
        }

        private void OnFrame(NativeArray<byte> nv12, long pts)
        {
            if (IsRecording || IsFinishing) ClipEncoder.PushVideo(nv12, pts);
        }

        private void Update()
        {
            if (!IsRecording) return;
            DrainAudio();
            TrackSegments(false);
        }

        private void DrainAudio()
        {
            int n;
            while ((n = _audio.Drain(_chunk)) > 0)
            {
                if (_gameToTrack0) ClipEncoder.PushAudio(0, _chunk, n);
                WritePcm(_chunk, n);
            }
            if (_mic != null)
                while ((n = _mic.Drain(_chunk)) > 0) ClipEncoder.PushAudio(_micTrack, _chunk, n);
        }

        private void WritePcm(float[] samples, int n)
        {
            for (int i = 0; i < n; i++)
            {
                short v = (short)(Mathf.Clamp(samples[i], -1f, 1f) * 32767f);
                _pcmBytes[2 * i] = (byte)v;
                _pcmBytes[2 * i + 1] = (byte)(v >> 8);
            }
            _pcm.Write(_pcmBytes, 0, n * 2);
        }

        /// <summary>Learns segment spans from the encoder and, in highlight mode, deletes footage no moment needs.</summary>
        private void TrackSegments(bool final)
        {
            int count = ClipEncoder.SegmentCount;
            for (int i = 0; i < count; i++)
            {
                RecordedSegment seg = i < _rec.Segments.Count ? _rec.Segments[i] : null;
                if (seg == null)
                {
                    seg = new RecordedSegment { Index = i, Path = ClipEncoder.SegmentPath(_prefix, i), Start = -1, End = -1 };
                    _rec.Segments.Add(seg);
                }
                if (seg.End >= 0 || seg.Deleted) continue;
                ClipEncoder.SegmentSpan(i, out long s, out long e);
                if (s >= 0) seg.Start = s / 1e6;
                if (e < 0) continue; // still open
                seg.End = e / 1e6;
                if (!_rec.CreatorMode && !final && !NeededByAnyMoment(seg, Now)) Delete(seg);
            }
        }

        private bool NeededByAnyMoment(RecordedSegment seg, double now)
        {
            // A moment can still land after this segment closed; its pre-roll could reach back into it.
            if (now - seg.End < RecapPlanner.PreRoll + KeepMargin) return true;
            foreach (var m in _rec.Moments)
                if (m.Time + RecapPlanner.PostRoll + KeepMargin >= seg.Start &&
                    m.Time - RecapPlanner.PreRoll - KeepMargin - RecapPlanner.MinMoments <= seg.End)
                    return true;
            return false;
        }

        private static void Delete(RecordedSegment seg)
        {
            try { File.Delete(seg.Path); } catch (IOException) { }
            seg.Deleted = true;
        }

        public void End()
        {
            if (!IsRecording) return;
            IsRecording = false;
            IsFinishing = true;
            ScreenOrientationPolicy.Release();
            _compositor.Flush();
            _audio.Disarm();
            DrainAudio();
            ClipEncoder.End();
            StartCoroutine(FinishRoutine());
        }

        private IEnumerator FinishRoutine()
        {
            while (ClipEncoder.State == EncoderState.Finishing || ClipEncoder.State == EncoderState.Recording) yield return null;
            bool ok = ClipEncoder.State == EncoderState.Done;
            _pcm.Flush();
            _pcm.Dispose();
            _pcm = null;
            if (ok)
            {
                TrackSegments(true);
                // Final pass: drop segments that no moment (and not the match ending) needs.
                if (!_rec.CreatorMode)
                {
                    double end = _rec.Segments.Count > 0 ? _rec.Segments[_rec.Segments.Count - 1].End : 0;
                    foreach (var seg in _rec.Segments)
                        if (!seg.Deleted && end - seg.End > RecapPlanner.MinMoments && !NeededByAnyMoment(seg, double.MaxValue))
                            Delete(seg);
                }
                WriteMarkers();
                if (_rec.CreatorMode) yield return ConcatCreatorFile();
            }
            Cleanup();
            IsFinishing = false;
            if (ok) Finished?.Invoke(_rec);
        }

        private IEnumerator ConcatCreatorFile()
        {
            var paths = new List<string>();
            foreach (var s in _rec.Segments) if (!s.Deleted && File.Exists(s.Path)) paths.Add(s.Path);
            if (paths.Count == 0) yield break;
            _rec.CreatorVideoPath = Path.Combine(_rec.Directory, "ROOMFIRE_match.mp4");
            ClipEncoder.Concat(paths.ToArray(), _rec.CreatorVideoPath);
            yield return null;
            while (ClipEncoder.ConcatState == EncoderState.Recording) yield return null;
            if (ClipEncoder.ConcatState != EncoderState.Done) _rec.CreatorVideoPath = null;
            else WriteChapters();
        }

        /// <summary>When the first recorded frame was taken, on the recording clock.</summary>
        private double Origin()
        {
            double origin = double.MaxValue;
            foreach (var s in _rec.Segments) if (!s.Deleted && s.Start >= 0) origin = Math.Min(origin, s.Start);
            return origin == double.MaxValue ? 0 : origin;
        }

        /// <summary>The same moments as chapters inside the whole match's file, for players and editors that show them.</summary>
        private void WriteChapters()
        {
            double origin = Origin();
            var list = new List<Mp4Chapters.Chapter> { new Mp4Chapters.Chapter { Time = 0, Title = "Start" } };
            int kills = 0;
            foreach (var m in _rec.Moments)
            {
                string title = m.Kind == MomentKind.Kill ? "Kill " + (++kills).ToString(CultureInfo.InvariantCulture)
                    : m.Kind == MomentKind.FinalKill ? "Final kill" : m.Kind == MomentKind.KillstreakEarned ? "Killstreak" : "Objective";
                list.Add(new Mp4Chapters.Chapter { Time = m.Time - origin, Title = title });
            }
            try { Mp4Chapters.Write(_rec.CreatorVideoPath, list); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Debug.LogWarning("[ROOMFIRE] No chapters in the match video: " + e.Message); }
        }

        /// <summary>JSON sidecar of kill markers for editing apps (times relative to the first recorded frame).</summary>
        private void WriteMarkers()
        {
            double origin = Origin();
            var sb = new StringBuilder();
            sb.Append("{\n  \"app\": \"ROOMFIRE\",\n  \"version\": 1,\n  \"markers\": [");
            for (int i = 0; i < _rec.Moments.Count; i++)
            {
                var m = _rec.Moments[i];
                sb.Append(i == 0 ? "\n" : ",\n");
                sb.Append("    { \"time\": ").Append((m.Time - origin).ToString("0.000", CultureInfo.InvariantCulture))
                  .Append(", \"kind\": \"").Append(m.Kind.ToString()).Append("\" }");
            }
            sb.Append("\n  ]\n}\n");
            string path = Path.Combine(_rec.Directory, "ROOMFIRE_match.markers.json");
            try { File.WriteAllText(path, sb.ToString()); _rec.MarkersPath = path; }
            catch (IOException e) { Debug.LogWarning("[ROOMFIRE] No markers beside the match video: " + e.Message); } // a full disk must not lose the recap
        }

        private void Cleanup()
        {
            _mic?.Dispose();
            _mic = null;
            CleanCaptureFeature.Source = null;
            CleanCaptureFeature.Target = null;
            if (_clean != null) { RTHandles.Release(_clean); _clean = null; }
            if (_crosshair != null) { Destroy(_crosshair); _crosshair = null; }
            _compositor?.Dispose();
            _compositor = null;
            _pcm?.Dispose();
            _pcm = null;
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused && IsRecording) End();
        }

        private void OnDestroy()
        {
            if (IsRecording) End();
            Cleanup();
        }
    }
}
