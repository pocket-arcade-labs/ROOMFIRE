using System;
using System.Collections;
using Roomfire.CameraRig;
using Roomfire.Core;
using Roomfire.UI;
using Roomfire.UI.V2;
using UnityEngine;

namespace Roomfire.Recording
{
    /// <summary>
    /// Match end → stop the match recording → render the recap offline → share screen on request.
    /// The game loop calls Begin when the match starts and Finish(data) when it ends; recap rendering
    /// only starts once gameplay has stopped, so it never costs gameplay frame rate (spec §11.4).
    /// The results come first: the recap builds behind them and the share screen opens only from
    /// WATCH RECAP (<see cref="OpenRecap"/>), showing progress, the video or the failure.
    /// Starting the next match abandons a recap that is still building: the match recorder, the
    /// renderer and Cam Mode share one native encoder, and the recap must not encode during play.
    /// When a call or the lock screen cuts a match's recording, it goes on as soon as the app is back.
    /// The recap is 16:9; the share screen asks for its other versions (<see cref="RecapVersions"/>).
    /// </summary>
    public sealed class PostMatchFlow : MonoBehaviour
    {
        private MatchRecorder _recorder;
        private RecapRenderer _renderer;
        private ShareScreen _share;
        private Func<RecapData> _data;
        private MatchRecording _recording;
        private RecapData _recapData;
        private ClipExport _export;
        private RecapVersions _versions;
        /// <summary>The match being played, when it is to be recorded.</summary>
        private MatchRecorderOptions? _live;
        /// <summary>Waits to record it: for the last one's files, or for its own from before an interruption.</summary>
        private Coroutine _beginning;

        public MatchRecorder Recorder => _recorder;

        public void Init(ArRig rig, HudController hud, ShareScreen share)
        {
            _share = share;
            _recorder = gameObject.AddComponent<MatchRecorder>();
            _recorder.Init(rig, hud);
            _renderer = RecapRenderer.Create(transform);
            _export = ClipExport.Create(transform);
            _recorder.Finished += OnRecordingFinished;
            _renderer.ProgressChanged += p =>
            {
                if (_renderer.Aspect == ClipAspect.Vertical) _versions?.Progress(p);
                else _share.SetProgress(p);
            };
            _renderer.Completed += path =>
            {
                if (_renderer.Aspect == ClipAspect.Vertical) { _versions?.Rendered(path); return; }
                UiFeedback.Play(UiCues.RecapReady);
                _versions = new RecapVersions(this);
                _share.SetVideo(path, _recording != null ? _recording.CreatorVideoPath : null, _versions);
            };
            _renderer.Failed += () =>
            {
                if (_renderer.Aspect == ClipAspect.Vertical) { _versions?.Fail("The 9:16 recap could not be made on this phone"); return; }
                // A creator-mode recording is still worth keeping even when the recap fails.
                if (_recording != null && !string.IsNullOrEmpty(_recording.CreatorVideoPath))
                    _share.SetVideo(_recording.CreatorVideoPath, null);
                else
                    _share.SetFailure("The recap could not be made on this phone");
            };
        }

        /// <summary>
        /// Starts recording a match; a share screen left open from the last one closes and a recap
        /// still building for it is abandoned. Recording starts once the encoder is free, which is
        /// at once unless the last recap or recording was still finishing. Nothing is recorded unless the
        /// player agreed to it (<see cref="RecordingSettings.RecordMatches"/>); the match then has no recap.
        /// </summary>
        public void Begin(MatchRecorderOptions options)
        {
            _share.Close();
            _data = null; // a recording still finishing must not start a recap mid-match
            _versions = null;
            _recording = null;
            _renderer.Cancel();
            _export.Cancel();
            StopWaiting();
            _live = RecordingSettings.RecordMatches ? options : (MatchRecorderOptions?)null;
            if (_live.HasValue) _beginning = StartCoroutine(BeginWhenFree(options, null));
        }

        private IEnumerator BeginWhenFree(MatchRecorderOptions options, MatchRecording cut)
        {
            do yield return null; // at least one frame, so that _beginning is set before it is cleared
            while (_recorder.IsFinishing || ClipEncoder.IsBusy);
            _beginning = null;
            _recorder.Begin(options, cut);
        }

        private void StopWaiting()
        {
            if (_beginning != null) StopCoroutine(_beginning);
            _beginning = null;
        }

        public void Mark(MomentKind kind) => _recorder.Mark(kind);

        /// <summary>
        /// Ends the match recording and starts building the recap without covering the results.
        /// Returns false when nothing was recorded, so the results offer no recap.
        /// </summary>
        public bool Finish(Func<RecapData> data, bool lastKillWasFinal)
        {
            // Cut just now: its files are still being closed. While one waits to begin, they are the last match's.
            bool closing = _recorder.IsFinishing && _beginning == null;
            StopWaiting();
            _live = null;
            _data = null;
            if (!_recorder.IsRecording && !closing && _recording == null)
            {
                _recorder.End();
                return false;
            }
            _data = data;
            _share.SetRendering();
            if (_recorder.IsRecording && lastKillWasFinal) _recorder.MarkLastKillFinal();
            _recorder.End();
            if (!_recorder.IsFinishing && _data != null) OnRecordingFinished(_recording); // the match ended before its recording could go on
            return true;
        }

        /// <summary>WATCH RECAP: opens the share screen in whatever state the recap has reached.</summary>
        public void OpenRecap() => _share.Open();

        /// <summary>Stops recording without a recap (player left mid-match).</summary>
        public void Cancel()
        {
            _data = null;
            _live = null;
            StopWaiting();
            _recorder.End();
        }

        private void OnRecordingFinished(MatchRecording rec)
        {
            if (_beginning != null) return; // the last match's, which the next one waited for
            _recording = rec;
            var data = _data;
            _data = null;
            if (data == null)
            {
                // The match is not over, so an interruption ended it, or a phone that is full.
                if (_live.HasValue && !_recorder.Stopped) _beginning = StartCoroutine(BeginWhenFree(_live.Value, rec));
                return;
            }
            if (rec == null)
            {
                _share.SetFailure("The recap could not be made on this phone");
                return;
            }
            _recapData = data();
            _renderer.Render(rec, _recapData, MusicTrack.Default());
        }

        /// <summary>
        /// The recap's other versions. 9:16 is the same recap rendered again for the tall frame; blurred faces
        /// are a copy of the recap in the shape asked for. Each is made once and kept beside the 16:9 one.
        /// </summary>
        private sealed class RecapVersions : IClipVersions
        {
            private readonly PostMatchFlow _flow;
            private ClipVersion _version;
            private Action<float> _progress;
            private Action<string> _done;
            private Action<string> _failed;
            /// <summary>The 9:16 recap, once it is whole: one that was given up half way is still in its place.</summary>
            private string _tall;

            public RecapVersions(PostMatchFlow flow) { _flow = flow; }

            public int FacesFound => _flow._export.FacesFound;

            public void Make(ClipVersion version, Action<float> progress, Action<string> done, Action<string> failed)
            {
                var rec = _flow._recording;
                if (rec == null || _flow._versions != this) { failed?.Invoke("This recap is gone"); return; }
                _version = version; _progress = progress; _done = done; _failed = failed;
                string path = RecapRenderer.OutputPathFor(rec, version.Aspect);
                if (version.Aspect == ClipAspect.Landscape || _tall != null) { Blur(path, 0f); return; }
                if (_flow._renderer.IsRendering || ClipEncoder.IsBusy) { Fail("The recorder is busy; try again in a moment"); return; }
                _flow._renderer.Render(rec, _flow._recapData, MusicTrack.Default(), version.Aspect);
            }

            /// <summary>The recap is there in the right shape: the faces in it are next, if that was asked.</summary>
            private void Blur(string path, float from)
            {
                if (!_version.BlurFaces) { Done(path); return; }
                _flow._export.Run(path, _version.Aspect, _version, p => _progress?.Invoke(from + (1f - from) * p), Done, Fail);
            }

            public void Rendered(string path)
            {
                _tall = path;
                Blur(path, 0.5f);
            }

            public void Progress(float p) => _progress?.Invoke(_version.BlurFaces ? 0.5f * p : p);

            public void Cancel()
            {
                if (_done == null) return;
                _progress = null; _done = null; _failed = null;
                _flow._export.Cancel();
                if (_flow._renderer.Aspect == ClipAspect.Vertical) _flow._renderer.Cancel();
            }

            private void Done(string path)
            {
                var done = _done;
                _progress = null; _done = null; _failed = null;
                done?.Invoke(path);
            }

            public void Fail(string message)
            {
                var failed = _failed;
                _progress = null; _done = null; _failed = null;
                failed?.Invoke(message);
            }
        }
    }
}
