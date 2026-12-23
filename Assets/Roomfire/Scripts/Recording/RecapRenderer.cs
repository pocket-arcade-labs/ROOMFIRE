using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Roomfire.Core;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Video;

namespace Roomfire.Recording
{
    /// <summary>
    /// Renders the per-player recap after the match (spec §11.1): intro card, beat-cut highlights,
    /// stats card, outro, mixed with the music bed. Runs offline (the match is over), one output
    /// frame per Unity frame with encoder backpressure, and reports progress for the progress bar.
    /// Every frame goes through the FrameCompositor, so the watermark is always burned in.
    /// The recap is 16:9 like the game; a 9:16 version is rendered again on request (the share
    /// screen's vertical targets): the same plan and mix, the footage centre-cropped and the cards
    /// laid out for the tall frame.
    /// </summary>
    public sealed class RecapRenderer : MonoBehaviour
    {
        public const int Fps = 30;
        private const float GameGain = 0.85f;
        private const float MusicUnderClips = 0.55f;
        private const float MusicOnCards = 0.85f;

        private enum Kind { Intro, Clip, Stats, Outro }

        private struct Section
        {
            public Kind Kind;
            public double Start, End; // recap time
            public RecapClip Clip;
        }

        private readonly List<Section> _sections = new List<Section>();
        private readonly WaitForEndOfFrame _endOfFrame = new WaitForEndOfFrame();
        private FrameCompositor _compositor;
        private RecapCards _cards;
        private VideoPlayer _player;
        private string _playerPath;
        /// <summary>A part of the match that has nothing more to give: it is not asked again for each of its pictures.</summary>
        private string _unreadable;
        /// <summary>The time in its file of the picture that the player has now (s), and whether that one still has to be kept.</summary>
        private double _nextTime;
        private bool _fresh, _frameArrived;
        /// <summary>The picture before that one: it is shown until the next is due.</summary>
        private RenderTexture _shown;
        private int _pictures, _jumps, _missed, _missedInARow;
        private float[] _mix;
        /// <summary>The recap's sound again, for its version with blurred faces.</summary>
        private PcmSidecar.Writer _sidecar;
        private int _channels, _sampleRate;
        private long _audioPushed; // samples (interleaved)
        private long _framesDelivered;
        private float[] _audioChunk;
        private Coroutine _routine;
        /// <summary>Starts the render in progress over.</summary>
        private Action _again;
        /// <summary>The same, while the app is away from a render it cut short.</summary>
        private Action _resume;

        public bool IsRendering { get; private set; }
        public float Progress { get; private set; }
        public string OutputPath { get; private set; }
        /// <summary>Shape of the render in progress or last finished.</summary>
        public ClipAspect Aspect { get; private set; }
        public event Action<float> ProgressChanged;
        public event Action<string> Completed;
        public event Action Failed;

        public static RecapRenderer Create(Transform parent)
        {
            var go = new GameObject("RecapRenderer");
            go.transform.SetParent(parent, false);
            return go.AddComponent<RecapRenderer>();
        }

        public void Render(MatchRecording rec, RecapData data, MusicTrack music, ClipAspect aspect = ClipAspect.Landscape)
        {
            Cancel();
            Aspect = aspect;
            _again = () => Render(rec, data, music, aspect);
            _routine = StartCoroutine(RenderRoutine(rec, data, music ?? MusicTrack.Default()));
        }

        /// <summary>Where a render of this shape is written.</summary>
        public static string OutputPathFor(MatchRecording rec, ClipAspect aspect) =>
            Path.Combine(rec.Directory, aspect == ClipAspect.Vertical ? "ROOMFIRE_recap_9x16.mp4" : "ROOMFIRE_recap.mp4");

        /// <summary>
        /// Abandons a render in progress without raising Completed or Failed: a new match is starting
        /// and the recap must not encode during gameplay (spec §11.4). The encoder is told to end; it
        /// is free again once <see cref="ClipEncoder.IsBusy"/> is false.
        /// </summary>
        public void Cancel()
        {
            _resume = null;
            if (_routine != null) StopCoroutine(_routine);
            _routine = null;
            if (!IsRendering) return;
            if (ClipEncoder.State == EncoderState.Recording) ClipEncoder.End();
            Cleanup();
        }

        /// <summary>
        /// Neither the encoder nor the video player is sure to live through the app going away (a call, the lock
        /// screen), and all the footage is still there: the render starts over when the app is back.
        /// </summary>
        private void OnApplicationPause(bool paused)
        {
            if (paused && IsRendering)
            {
                var again = _again;
                Cancel();
                _resume = again;
            }
            else if (!paused && _resume != null) _routine = StartCoroutine(ResumeWhenFree(_resume));
        }

        private IEnumerator ResumeWhenFree(Action again)
        {
            do yield return null; while (ClipEncoder.IsBusy);
            again();
        }

        private IEnumerator RenderRoutine(MatchRecording rec, RecapData data, MusicTrack music)
        {
            IsRendering = true;
            SetProgress(0f);
            var plan = RecapPlanner.Plan(rec.Moments, rec.Shown(), music.Bpm);
            BuildSections(plan);
            double total = plan.TotalSeconds;

            ClipRecorder.OutputSize(Aspect, out int w, out int h);
            _compositor = new FrameCompositor(w, h, RecordingSettings.Watermark);
            _compositor.FrameReady += OnFrame;
            _cards = RecapCards.Create(transform, w, h);
            _cards.SetData(data);
            SetupPlayer();
            _shown = ClipExport.Frame("RecapPicture", w, h);
            _pictures = _jumps = _missed = 0;
            double began = Time.realtimeSinceStartupAsDouble;

            _sampleRate = rec.SampleRate;
            _channels = rec.Channels;
            var track = music.Clip;
            if (track != null && track.loadState != AudioDataLoadState.Loaded)
            {
                track.LoadAudioData(); // in the background: it is imported not to load by itself
                while (track.loadState == AudioDataLoadState.Loading) yield return null;
            }
            _mix = BuildAudioMix(rec, music, total);
            if (track != null) track.UnloadAudioData();
            _audioChunk = new float[_sampleRate * _channels / 10];
            _audioPushed = 0;
            _framesDelivered = 0;

            OutputPath = OutputPathFor(rec, Aspect);
            var config = new EncoderConfig
            {
                Width = w,
                Height = h,
                Fps = Fps,
                VideoBitrate = RecordingFormat.VideoBitrate(w, h),
                PreferHevc = false, // share targets: H.264 (decision 13)
                AudioSampleRate = _sampleRate,
                AudioChannels = _channels,
                AudioBitrate = 160_000,
                AudioTracks = 1,
                SegmentSeconds = 0f,
                Realtime = false,
            };
            if (!ClipEncoder.Begin(OutputPath, config))
            {
                Finish(false);
                yield break;
            }
            try { _sidecar = new PcmSidecar.Writer(OutputPath, _sampleRate, _channels); }
            catch (IOException e) { Debug.LogWarning("[ROOMFIRE] No audio sidecar, so faces in the recap cannot be blurred: " + e.Message); }

            int totalFrames = Mathf.CeilToInt((float)(total * Fps));
            for (int f = 0; f < totalFrames; f++)
            {
                double t = f / (double)Fps;
                var sec = SectionAt(t);
                Texture source;
                if (sec.Kind == Kind.Clip)
                {
                    double s = sec.Clip.SourceStart + (t - sec.Start);
                    yield return FindPicture(rec, s);
                    source = _pictures > 0 ? _shown : _cards.Target; // nothing could be read so far: hold the card plate
                    _compositor.BurnWatermark = !rec.WatermarkBurned;
                }
                else
                {
                    var card = sec.Kind == Kind.Intro ? RecapCards.Card.Intro : sec.Kind == Kind.Stats ? RecapCards.Card.Stats : RecapCards.Card.Outro;
                    _cards.SetTime(card, (float)(t - sec.Start), (float)(sec.End - sec.Start));
                    yield return _endOfFrame; // let the panel repaint into its texture
                    source = _cards.Target;
                    _compositor.BurnWatermark = true;
                }

                while (!_compositor.CanSubmit || !ClipEncoder.CanAcceptVideo)
                {
                    if (ClipEncoder.State == EncoderState.Failed) { Finish(false); yield break; }
                    yield return null;
                }
                _compositor.Submit(source, false, (long)(t * 1_000_000.0));
                PushAudioUpTo(_framesDelivered / (double)Fps);
                SetProgress(0.95f * (f + 1) / totalFrames);
            }

            _compositor.Flush();
            PushAudioUpTo(total);
            ClipEncoder.End();
            while (ClipEncoder.State == EncoderState.Finishing || ClipEncoder.State == EncoderState.Recording) yield return null;
            Debug.Log($"[ROOMFIRE] Recap of {totalFrames} frames from {_pictures} pictures with {_jumps} jumps, {_missed} did not come; it took {Time.realtimeSinceStartupAsDouble - began:0} s");
            Finish(ClipEncoder.State == EncoderState.Done && (_pictures > 0 || plan.Clips.Count == 0)); // a recap that shows nothing of the match is none
        }

        private void BuildSections(RecapPlan plan)
        {
            _sections.Clear();
            double t = 0;
            void Add(Kind k, double len, RecapClip clip = default)
            {
                _sections.Add(new Section { Kind = k, Start = t, End = t + len, Clip = clip });
                t += len;
            }
            Add(Kind.Intro, plan.IntroSeconds);
            foreach (var c in plan.Clips) Add(Kind.Clip, c.Duration, c);
            Add(Kind.Stats, plan.StatsSeconds);
            Add(Kind.Outro, plan.OutroSeconds);
        }

        private Section SectionAt(double t)
        {
            for (int i = 0; i < _sections.Count; i++)
                if (t < _sections[i].End - 1e-9) return _sections[i];
            return _sections[_sections.Count - 1];
        }

        // ---- Video decode: one VideoPlayer, stepped frame by frame (offline, exact).

        private void SetupPlayer()
        {
            _player = gameObject.AddComponent<VideoPlayer>();
            _player.playOnAwake = false;
            _player.source = VideoSource.Url;
            _player.renderMode = VideoRenderMode.APIOnly;
            _player.audioOutputMode = VideoAudioOutputMode.None;
            _player.skipOnDrop = false;
            _player.waitForFirstFrame = true;
            _player.sendFrameReadyEvents = true;
            _player.frameReady += (p, idx) => { _nextTime = p.time; _fresh = _frameArrived = true; };
            _unreadable = null;
            _player.errorReceived += (p, message) => _unreadable = _playerPath;
        }

        /// <summary>A highlight that begins this much after the picture at hand (s) is jumped to, a nearer one walked to.</summary>
        private const double FarAhead = 1.0;

        /// <summary>
        /// Has <see cref="_shown"/> hold what was on the screen at a time of the match. The player goes on from picture
        /// to picture, and each stays until the next is due, as it did in the match: a phone that had a hard time filmed
        /// fewer than 30 a second, and unevenly. It jumps only to where a highlight begins; a jump costs it many steps.
        /// </summary>
        private IEnumerator FindPicture(MatchRecording rec, double sourceTime)
        {
            RecordedSegment seg = null;
            foreach (var s in rec.Segments)
                if (!s.Deleted && sourceTime >= s.Start - 1e-3 && sourceTime <= s.End + 0.05) { seg = s; break; }
            if (seg == null || seg.Path == _unreadable) yield break;

            double due = sourceTime - seg.Start + 0.5 / Fps;
            if (_playerPath != seg.Path)
            {
                _playerPath = seg.Path;
                _player.url = seg.Path;
                _player.Prepare();
                for (float waited = 0f; !_player.isPrepared && _unreadable != seg.Path && waited < RecordingFormat.OpenWait; waited += RecordingFormat.Waited(Time.unscaledDeltaTime)) yield return null;
                if (!_player.isPrepared) { _unreadable = seg.Path; _playerPath = null; yield break; }
                _player.Pause();
                _nextTime = double.NegativeInfinity;
                _missedInARow = 0;
            }

            if (due > _nextTime + FarAhead)
            {
                _jumps++;
                _nextTime = double.NegativeInfinity;
                _fresh = _frameArrived = false;
                if (due > 1.0 / Fps) _player.time = due - 0.5 / Fps;
                else _player.frame = 0; // sought as well, so that the first picture is never skipped
                yield return Arrival();
                if (!_frameArrived) yield break;
                Keep(); // also when it is a little late: the one before it is another highlight's
            }
            for (int still = 0; _nextTime <= due;)
            {
                if (_fresh) Keep();
                if (_nextTime > seg.End - seg.Start - 1.5 / Fps) break; // the file's last one
                double before = _nextTime;
                _frameArrived = false;
                _player.StepForward();
                yield return Arrival();
                if (!_frameArrived) yield break;
                if (_nextTime > before) still = 0;
                else if (++still == 3) { _unreadable = seg.Path; break; } // steps that lead nowhere
            }
        }

        /// <summary>Waits for the picture that the player was asked for. A file that owes three in a row is left alone.</summary>
        private IEnumerator Arrival()
        {
            for (float waited = 0f; !_frameArrived && waited < RecordingFormat.PictureWait; waited += RecordingFormat.Waited(Time.unscaledDeltaTime)) yield return null;
            if (_frameArrived) { _missedInARow = 0; yield break; }
            _missed++;
            if (++_missedInARow == 3) _unreadable = _playerPath;
        }

        /// <summary>The picture that the player has is the one to show from now on.</summary>
        private void Keep()
        {
            _fresh = false;
            if (_player.texture == null) return;
            _compositor.Crop(_player.texture, false, _shown);
            _pictures++;
        }

        private void OnFrame(NativeArray<byte> nv12, long pts)
        {
            ClipEncoder.PushVideo(nv12, pts);
            _framesDelivered++;
        }

        // ---- Audio: the whole mix is built up front (≈34 s), then fed in step with delivered video.

        private float[] BuildAudioMix(MatchRecording rec, MusicTrack music, double total)
        {
            int ch = rec.Channels, sr = rec.SampleRate;
            long frames = (long)Math.Ceiling(total * sr);
            var mix = new float[frames * ch];

            // Game audio under each highlight, 10 ms fades at the cuts.
            if (File.Exists(rec.GameAudioPath))
            {
                using var pcm = new FileStream(rec.GameAudioPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                var bytes = new byte[4096 * ch * 2];
                foreach (var sec in _sections)
                {
                    if (sec.Kind != Kind.Clip) continue;
                    long dst = (long)(sec.Start * sr);
                    long len = (long)((sec.End - sec.Start) * sr);
                    long src = (long)(sec.Clip.SourceStart * sr);
                    int fade = sr / 100;
                    long done = 0;
                    pcm.Position = Math.Min(src * ch * 2, pcm.Length);
                    while (done < len)
                    {
                        int want = (int)Math.Min(4096, len - done);
                        int read = pcm.Read(bytes, 0, want * ch * 2) / (ch * 2);
                        if (read <= 0) break;
                        for (int i = 0; i < read; i++)
                        {
                            long k = done + i;
                            float env = Mathf.Min(1f, Mathf.Min(k, len - 1 - k) / (float)fade);
                            for (int c = 0; c < ch; c++)
                            {
                                short v = (short)(bytes[(i * ch + c) * 2] | (bytes[(i * ch + c) * 2 + 1] << 8));
                                long o = (dst + k) * ch + c;
                                if (o < mix.Length) mix[o] += v / 32768f * GameGain * env;
                            }
                        }
                        done += read;
                    }
                }
            }

            // Music: a beat lands exactly where the intro ends, so every cut is on a beat.
            if (music.Clip != null && music.Clip.loadState == AudioDataLoadState.Loaded)
            {
                var clip = music.Clip;
                var src = new float[clip.samples * clip.channels];
                clip.GetData(src, 0);
                double beat = 60.0 / music.Bpm;
                double intro = RecapPlanner.IntroSeconds;
                double offset = music.FirstBeat + Math.Ceiling(intro / beat) * beat - intro;
                double fadeOutStart = total - 0.6;
                for (long i = 0; i < frames; i++)
                {
                    double t = i / (double)sr;
                    double pos = (offset + t) * clip.frequency;
                    long p0 = (long)pos;
                    if (p0 + 1 >= clip.samples) break;
                    float frac = (float)(pos - p0);
                    float gain = music.Volume * (SectionAt(t).Kind == Kind.Clip ? MusicUnderClips : MusicOnCards);
                    if (t > fadeOutStart) gain *= (float)Math.Max(0, (total - t) / 0.6);
                    for (int c = 0; c < ch; c++)
                    {
                        int sc = Math.Min(c, clip.channels - 1);
                        float a = src[p0 * clip.channels + sc], b = src[(p0 + 1) * clip.channels + sc];
                        mix[i * ch + c] += (a + (b - a) * frac) * gain;
                    }
                }
            }

            // Gentle limiter so stacked gunfire and music never clip.
            for (long i = 0; i < mix.Length; i++)
            {
                float x = mix[i];
                mix[i] = x / (1f + Mathf.Abs(x) * 0.35f);
            }
            return mix;
        }

        private void PushAudioUpTo(double seconds)
        {
            long target = Math.Min((long)(seconds * _sampleRate) * _channels, _mix.Length);
            while (_audioPushed < target)
            {
                int n = (int)Math.Min(_audioChunk.Length, target - _audioPushed);
                Array.Copy(_mix, _audioPushed, _audioChunk, 0, n);
                ClipEncoder.PushAudio(0, _audioChunk, n);
                _sidecar?.Write(_audioChunk, n);
                _audioPushed += n;
            }
        }

        private void SetProgress(float p)
        {
            Progress = p;
            ProgressChanged?.Invoke(p);
        }

        private void Finish(bool ok)
        {
            _routine = null;
            Cleanup();
            if (ok)
            {
                SetProgress(1f);
                Completed?.Invoke(OutputPath);
            }
            else Failed?.Invoke();
        }

        private void Cleanup()
        {
            _sidecar?.Dispose();
            _sidecar = null;
            if (_compositor != null) { _compositor.Dispose(); _compositor = null; }
            if (_cards != null) { Destroy(_cards.gameObject); _cards = null; }
            if (_player != null) { Destroy(_player); _player = null; _playerPath = null; }
            if (_shown != null) { _shown.Release(); Destroy(_shown); _shown = null; }
            _mix = null;
            IsRendering = false;
        }
    }
}
