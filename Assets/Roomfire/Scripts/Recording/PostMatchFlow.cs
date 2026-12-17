using System;
using System.Collections;
using Roomfire.CameraRig;
using Roomfire.Core;
using Roomfire.UI;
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
    /// </summary>
    public sealed class PostMatchFlow : MonoBehaviour
    {
        private MatchRecorder _recorder;
        private RecapRenderer _renderer;
        private ShareScreen _share;
        private Func<RecapData> _data;
        private MatchRecording _recording;
        private Coroutine _beginning;

        public MatchRecorder Recorder => _recorder;

        public void Init(ArRig rig, ShareScreen share)
        {
            _share = share;
            _recorder = gameObject.AddComponent<MatchRecorder>();
            _recorder.Init(rig);
            _renderer = RecapRenderer.Create(transform);
            _recorder.Finished += OnRecordingFinished;
            _renderer.ProgressChanged += p => _share.SetProgress(p);
            _renderer.Completed += path => _share.SetVideo(path, _recording != null ? _recording.CreatorVideoPath : null);
            _renderer.Failed += () =>
            {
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
        /// at once unless the last recap or recording was still finishing.
        /// </summary>
        public void Begin(MatchRecorderOptions options)
        {
            _share.Close();
            _data = null; // a recording still finishing must not start a recap mid-match
            _renderer.Cancel();
            if (_beginning != null) StopCoroutine(_beginning);
            _beginning = StartCoroutine(BeginWhenFree(options));
        }

        private IEnumerator BeginWhenFree(MatchRecorderOptions options)
        {
            while (_recorder.IsFinishing || ClipEncoder.IsBusy) yield return null;
            _beginning = null;
            _recorder.Begin(options);
        }

        public void Mark(MomentKind kind) => _recorder.Mark(kind);

        /// <summary>
        /// Ends the match recording and starts building the recap without covering the results.
        /// Returns false when nothing was recorded, so the results offer no recap.
        /// </summary>
        public bool Finish(Func<RecapData> data, bool lastKillWasFinal)
        {
            if (!_recorder.IsRecording)
            {
                _data = null;
                return false;
            }
            _data = data;
            if (lastKillWasFinal) _recorder.MarkLastKillFinal();
            _share.SetRendering();
            _recorder.End();
            return true;
        }

        /// <summary>WATCH RECAP: opens the share screen in whatever state the recap has reached.</summary>
        public void OpenRecap() => _share.Open();

        /// <summary>Stops recording without a recap (player left mid-match).</summary>
        public void Cancel()
        {
            _data = null;
            if (_beginning != null) { StopCoroutine(_beginning); _beginning = null; }
            if (_recorder.IsRecording) _recorder.End();
        }

        private void OnRecordingFinished(MatchRecording rec)
        {
            _recording = rec;
            var data = _data;
            _data = null;
            if (data == null) return;
            _renderer.Render(rec, data(), MusicTrack.Default());
        }
    }
}
