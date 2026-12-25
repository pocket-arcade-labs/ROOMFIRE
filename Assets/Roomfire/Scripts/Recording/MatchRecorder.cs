using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Roomfire.CameraRig;
using Roomfire.Core;
using Roomfire.UI;
using Unity.Collections;
using UnityEngine;

namespace Roomfire.Recording
{
    /// <summary>The screen as it is, or without its buttons and numbers (<see cref="CleanView"/>).</summary>
    public enum HudCapture { Full, Clean }
    public enum CreatorAudio { Game, Mic, Both }

    [Serializable]
    public struct MatchRecorderOptions
    {
        /// <summary>Keep the whole match (creator mode) instead of only the footage around moments.</summary>
        public bool CreatorMode;
        public HudCapture Hud;
        public CreatorAudio Audio;
    }

    public sealed class RecordedSegment
    {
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
        /// <summary>When the menu or a code was over the game.</summary>
        public readonly List<TimeRange> Covered = new List<TimeRange>();
        public string GameAudioPath;   // 16-bit PCM, interleaved, recording clock from 0
        public int SampleRate;
        public int Channels;
        public bool CreatorMode;
        public bool WatermarkBurned;    // segments already carry the watermark (creator mode)
        public bool WithHud;            // they show the whole screen, buttons and numbers too, in the screen's shape
        /// <summary>Of its pictures. The same again after an interruption, or its files could not be joined.</summary>
        public int Width, Height;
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

        /// <summary>The footage that shows the game: without what the menu or a code covered, unless nothing else is left.</summary>
        public List<TimeRange> Shown()
        {
            var all = Footage();
            var open = RecapPlanner.Without(all, Covered);
            return open.Count > 0 ? open : all;
        }
    }

    /// <summary>
    /// Records a match from the player's point of view (spec §11). The encoder writes ~10 s segment
    /// files; in highlight mode, segments with no marked moment nearby are deleted as soon as they
    /// close, so storage stays bounded (this is the "ring buffer of compressed frames": only footage
    /// that can appear in the recap is kept). Creator mode writes the match into one file and adds a mic track,
    /// clean-HUD capture and a markers sidecar. Game audio is also written as raw PCM for the recap mix.
    /// Frames are dropped, never queued, when the encoder is behind, so gameplay stays above 30 fps.
    /// An interruption (a call, the lock screen) ends a session; the next one goes on in the same recording.
    /// </summary>
    public sealed class MatchRecorder : MonoBehaviour
    {
        public const int Fps = 30;
        public const float SegmentSeconds = 10f;
        /// <summary>
        /// Creator mode writes on in one file (s). Its video is the whole match, and where two files are joined the picture
        /// and the sound stand still for a moment: the sound of the one ends later than its pictures (DECISIONS 176).
        /// </summary>
        private const float WholeMatch = 6 * 3600f;
        public const double KeepMargin = 1.0;
        /// <summary>What an interruption leaves on the recording clock: enough that no highlight runs across it (s).</summary>
        private const double Gap = 1.0;
        /// <summary>Seconds beside what the menu or a code covered that are left out with it: a picture may be a frame off.</summary>
        private const double CoverMargin = 0.1;
        /// <summary>Seconds from one look at the phone's free storage to the next.</summary>
        private const float StorageEvery = 5f;

        private ArRig _rig;
        private HudController _hud;
        private AudioTap _audio;
        private MicTap _mic;
        private FrameCompositor _compositor;
        /// <summary>Null while the screen is recorded as it is.</summary>
        private CleanView _view;
        private float[] _chunk;
        private byte[] _pcmBytes;
        private FileStream _pcm;
        private readonly WaitForEndOfFrame _endOfFrame = new WaitForEndOfFrame();
        private double _startTime, _nextFrameTime;
        /// <summary>Where this session starts on the recording clock and in the list of files.</summary>
        private double _base;
        /// <summary>Since when the menu or a code has been over the game; less than 0 while the game is seen.</summary>
        private double _coveredFrom = -1;
        private int _firstSegment;
        private Coroutine _starting;
        private MatchRecording _rec;
        private MatchRecorderOptions _options;
        private string _prefix;
        private int _micTrack = -1;
        private bool _gameToTrack0 = true;
        private long _bitrate;
        private float _nextStorageLook;

        /// <summary>Nothing more of this match is filmed: the phone is too full for it, or its encoder gave up.</summary>
        public bool Stopped { get; private set; }
        public bool IsRecording { get; private set; }
        public bool IsFinishing { get; private set; }
        public double Now => IsRecording ? _base + Time.realtimeSinceStartupAsDouble - _startTime : 0;
        /// <summary>Raised after every recording that began, also when an interruption ended it; null when nothing in it can be used.</summary>
        public event Action<MatchRecording> Finished;

        public void Init(ArRig rig, HudController hud)
        {
            _rig = rig;
            _hud = hud;
            var go = rig.WorldCamera.gameObject;
            if (go.GetComponent<AudioListener>() == null) go.AddComponent<AudioListener>();
            _audio = go.GetComponent<AudioTap>();
            if (_audio == null) _audio = go.AddComponent<AudioTap>();
            PruneOldMatches(0);
            _ = PhoneStorage.Free; // an iPhone has counted by the time the first match begins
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

        /// <param name="cut">What there is of this match from before an interruption: the recording goes on in it. Null for a new match.</param>
        public void Begin(MatchRecorderOptions options, MatchRecording cut = null)
        {
            if (IsRecording || IsFinishing) return;
            if (cut == null) Stopped = false;
            if (!RecordingRoom.CanBegin(PhoneStorage.Free, Whole(options, cut)))
            {
                Stop("Storage is low: not filming");
                return;
            }
            _starting = StartCoroutine(BeginRoutine(options, cut));
        }

        /// <summary>What the one video of the whole match has taken up to the end of <paramref name="rec"/>; 0 when there is none.</summary>
        private long Whole(MatchRecorderOptions options, MatchRecording rec)
        {
            double seconds = 0;
            if (options.CreatorMode && rec != null)
                foreach (var seg in rec.Segments) seconds = Math.Max(seconds, seg.End);
            return RecordingRoom.Bytes(seconds, _bitrate);
        }

        private void Stop(string why)
        {
            Stopped = true;
            Debug.LogWarning("[ROOMFIRE] " + why + ", with " + PhoneStorage.Free / 1_000_000 + " MB free.");
            _hud.ShowToast(why, 4f);
            if (IsRecording) End();
        }

        /// <summary>The recording's folder and its sound file, up to where this session starts. False when there is no room for them.</summary>
        private bool Open(MatchRecorderOptions options, MatchRecording cut)
        {
            _rec = cut ?? new MatchRecording
            {
                Directory = Path.Combine(Application.temporaryCachePath, "match_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture)),
                SampleRate = _audio.SampleRate,
                Channels = _audio.Channels,
                CreatorMode = options.CreatorMode,
                WatermarkBurned = options.CreatorMode,
                WithHud = options.Hud == HudCapture.Full,
            };
            _base = 0;
            foreach (var seg in _rec.Segments) _base = Math.Max(_base, seg.End + Gap);
            _firstSegment = _rec.Segments.Count;
            string session = _firstSegment.ToString(CultureInfo.InvariantCulture);
            _prefix = Path.Combine(_rec.Directory, !options.CreatorMode ? "seg" + session : _firstSegment > 0 ? "ROOMFIRE_match" + session : "ROOMFIRE_match");
            try
            {
                if (cut == null) PruneOldMatches(1);
                else if (cut.CreatorVideoPath != null && !cut.Segments.Exists(s => s.Path == cut.CreatorVideoPath)) File.Delete(cut.CreatorVideoPath); // joined again when the match is over
                _rec.CreatorVideoPath = null;
                Directory.CreateDirectory(_rec.Directory);
                _rec.GameAudioPath = Path.Combine(_rec.Directory, "game.pcm");
                _pcm = new FileStream(_rec.GameAudioPath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read, 1 << 16);
                _pcm.SetLength((long)(_base * _rec.SampleRate) * _rec.Channels * 2);
                _pcm.Seek(0, SeekOrigin.End);
                return true;
            }
            catch (IOException e)
            {
                Debug.LogWarning("[ROOMFIRE] No room to record the match: " + e.Message);
                return false;
            }
        }

        private IEnumerator BeginRoutine(MatchRecorderOptions options, MatchRecording cut)
        {
            _options = options;
            bool wantMic = options.CreatorMode && options.Audio != CreatorAudio.Game;
            if (wantMic)
            {
                bool granted = false;
                yield return MicTap.RequestPermission(g => granted = g);
                if (!granted) { wantMic = false; _options.Audio = CreatorAudio.Game; }
            }

            if (!Open(options, cut)) { Cleanup(); yield break; }

            if (_rec.Width == 0)
            {
                if (_rec.WithHud) ClipRecorder.ScreenSize(out _rec.Width, out _rec.Height);
                else ClipRecorder.OutputSize(out _rec.Width, out _rec.Height);
            }
            int w = _rec.Width, h = _rec.Height;
            var mark = RecordingSettings.Watermark;
            mark.WithHud = _rec.WithHud;
            _compositor?.Dispose();
            _compositor = new FrameCompositor(w, h, mark);
            // Highlight-only segments are intermediate files (never exported, deleted after the recap):
            // the recap burns the watermark. Creator-mode segments become an export themselves.
            _compositor.BurnWatermark = options.CreatorMode;
            _compositor.FrameReady += OnFrame;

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

            if (!_rec.WithHud) _view = new CleanView(_rig, _hud);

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
                SegmentSeconds = options.CreatorMode ? WholeMatch : SegmentSeconds,
                Realtime = true,
            };
            _bitrate = config.VideoBitrate + (long)config.AudioBitrate * tracks;
            if (!ClipEncoder.Begin(_prefix, config))
            {
                Debug.LogWarning("[ROOMFIRE] Match recording unavailable on this device.");
                Cleanup();
                yield break;
            }
            _audio.Arm();
            _mic?.Arm();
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

        /// <summary>The menu or a code is over the game, or no longer: the recap leaves out what they covered.</summary>
        public void Covered(bool on)
        {
            if (!IsRecording || on == _coveredFrom >= 0) return;
            if (on) { _coveredFrom = Math.Max(_base, Now - CoverMargin); return; }
            _rec.Covered.Add(new TimeRange(_coveredFrom, Now + CoverMargin));
            _coveredFrom = -1;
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
                long pts = (long)((now - _startTime) * 1_000_000.0);
                if (_view == null)
                {
                    if (now + 0.002 < _nextFrameTime) continue;
                    _compositor.CaptureScreen(pts);
                }
                else if (!_view.Take(_compositor, pts)) continue;
                _nextFrameTime = Math.Max(_nextFrameTime + 1.0 / Fps, now - 0.5 / Fps);
                _view?.Next(_nextFrameTime);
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
            if (ClipEncoder.State == EncoderState.Failed) { Stop("Filming stopped"); return; } // or REC would stay on for nothing
            if (Time.unscaledTime < _nextStorageLook) return;
            _nextStorageLook = Time.unscaledTime + StorageEvery;
            if (RecordingRoom.IsShort(PhoneStorage.Free, _options.CreatorMode ? RecordingRoom.Bytes(Now, _bitrate) : 0)) Stop("Storage is low: filming stopped");
        }

        private void DrainAudio()
        {
            int n;
            for (int left = _audio.Due(); (n = _audio.Drain(_chunk, left)) > 0; left -= n)
            {
                if (_gameToTrack0) ClipEncoder.PushAudio(0, _chunk, n);
                WritePcm(_chunk, n);
            }
            if (_mic != null)
                for (int left = _mic.Due(); (n = _mic.Drain(_chunk, left)) > 0; left -= n) ClipEncoder.PushAudio(_micTrack, _chunk, n);
        }

        private void WritePcm(float[] samples, int n)
        {
            if (_pcm == null) return;
            for (int i = 0; i < n; i++)
            {
                short v = (short)(Mathf.Clamp(samples[i], -1f, 1f) * 32767f);
                _pcmBytes[2 * i] = (byte)v;
                _pcmBytes[2 * i + 1] = (byte)(v >> 8);
            }
            try { _pcm.Write(_pcmBytes, 0, n * 2); }
            catch (IOException) { ClosePcm(); }
        }

        /// <summary>A full disk ends the recap's game sound there, never the match or its recording.</summary>
        private void ClosePcm()
        {
            var file = _pcm;
            _pcm = null;
            try { file?.Dispose(); }
            catch (IOException e) { Debug.LogWarning("[ROOMFIRE] The match's sound ends early: " + e.Message); }
        }

        /// <summary>Learns segment spans from the encoder and, in highlight mode, deletes footage no moment needs.</summary>
        private void TrackSegments(bool final)
        {
            int count = ClipEncoder.SegmentCount;
            while (_rec.Segments.Count < _firstSegment + count)
                _rec.Segments.Add(new RecordedSegment { Path = ClipEncoder.SegmentPath(_prefix, _rec.Segments.Count - _firstSegment), Start = -1, End = -1 });
            for (int i = _firstSegment; i < _rec.Segments.Count; i++)
            {
                var seg = _rec.Segments[i];
                if (seg.Deleted || seg.End >= 0) continue;
                ClipEncoder.SegmentSpan(i - _firstSegment, out long s, out long e);
                if (s >= 0) seg.Start = _base + s / 1e6;
                if (e >= 0) seg.End = _base + e / 1e6;
                else if (final) Delete(seg); // the encoder could not close it: the others are still good
            }
            if (_rec.CreatorMode || final) return;
            foreach (var seg in _rec.Segments)
                if (!seg.Deleted && seg.End >= 0 && !NeededByAnyMoment(seg, Now)) Delete(seg);
        }

        private bool NeededByAnyMoment(RecordedSegment seg, double now)
        {
            // A moment can still land after this segment closed; its pre-roll, or a short recap's longer one, could reach back into it.
            if (now - seg.End < RecapPlanner.PreRoll + KeepMargin + RecapPlanner.MinMoments) return true;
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
            if (!IsRecording)
            {
                // Still asking for the microphone: the match is over before its recording began.
                if (_starting != null && !IsFinishing) { StopCoroutine(_starting); Cleanup(); }
                _starting = null;
                return;
            }
            _starting = null;
            Covered(false);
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
            ClosePcm();
            TrackSegments(true);
            // Whatever the encoder says of the whole: every file it closed is good, and so is what was there before an interruption.
            bool ok = _rec.Footage().Count > 0;
            if (ok && _rec.CreatorMode)
            {
                WriteMarkers();
                yield return ConcatCreatorFile();
            }
            else if (ok)
            {
                // Final pass: drop segments that no moment (and not the match ending) needs.
                double end = 0;
                foreach (var seg in _rec.Segments) end = Math.Max(end, seg.End);
                foreach (var seg in _rec.Segments)
                    if (!seg.Deleted && end - seg.End > RecapPlanner.MinMoments && !NeededByAnyMoment(seg, double.MaxValue))
                        Delete(seg);
            }
            Cleanup();
            IsFinishing = false;
            Finished?.Invoke(ok ? _rec : null);
        }

        private IEnumerator ConcatCreatorFile()
        {
            var paths = new List<string>();
            foreach (var s in _rec.Segments) if (!s.Deleted && File.Exists(s.Path)) paths.Add(s.Path);
            if (paths.Count == 0) yield break;
            if (paths.Count == 1) // nothing interrupted the match
            {
                _rec.CreatorVideoPath = paths[0];
                WriteChapters();
                yield break;
            }
            _rec.CreatorVideoPath = Path.Combine(_rec.Directory, "ROOMFIRE_match.mp4");
            ClipEncoder.Concat(paths.ToArray(), _rec.CreatorVideoPath);
            yield return null;
            while (ClipEncoder.ConcatState == EncoderState.Recording) yield return null;
            if (ClipEncoder.ConcatState != EncoderState.Done) _rec.CreatorVideoPath = null;
            else WriteChapters();
        }

        /// <summary>Where a time on the recording clock is in the joined video, whose files follow each other without the gaps between them.</summary>
        private double InVideo(double t)
        {
            double before = 0;
            foreach (var s in _rec.Segments)
            {
                if (s.Deleted || s.End <= s.Start) continue;
                if (t <= s.End) return before + Math.Max(0, t - s.Start);
                before += s.End - s.Start + 1.0 / Fps; // its last frame stands for one more
            }
            return before;
        }

        /// <summary>The same moments as chapters inside the whole match's file, for players and editors that show them.</summary>
        private void WriteChapters()
        {
            var list = new List<Mp4Chapters.Chapter> { new Mp4Chapters.Chapter { Time = 0, Title = "Start" } };
            int kills = 0;
            foreach (var m in _rec.Moments)
            {
                string title = m.Kind == MomentKind.Kill ? "Kill " + (++kills).ToString(CultureInfo.InvariantCulture)
                    : m.Kind == MomentKind.FinalKill ? "Final kill" : m.Kind == MomentKind.KillstreakEarned ? "Killstreak" : "Objective";
                list.Add(new Mp4Chapters.Chapter { Time = InVideo(m.Time), Title = title });
            }
            try { Mp4Chapters.Write(_rec.CreatorVideoPath, list); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Debug.LogWarning("[ROOMFIRE] No chapters in the match video: " + e.Message); }
        }

        /// <summary>JSON sidecar of kill markers for editing apps (times in the whole match's video).</summary>
        private void WriteMarkers()
        {
            var sb = new StringBuilder();
            sb.Append("{\n  \"app\": \"ROOMFIRE\",\n  \"version\": 1,\n  \"markers\": [");
            for (int i = 0; i < _rec.Moments.Count; i++)
            {
                var m = _rec.Moments[i];
                sb.Append(i == 0 ? "\n" : ",\n");
                sb.Append("    { \"time\": ").Append(InVideo(m.Time).ToString("0.000", CultureInfo.InvariantCulture))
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
            _view?.Dispose();
            _view = null;
            _compositor?.Dispose();
            _compositor = null;
            ClosePcm();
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
