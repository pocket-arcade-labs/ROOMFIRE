using System;
using Roomfire.CameraRig;
using Roomfire.Core;
using Roomfire.UI;
using UnityEngine;

namespace Roomfire.Recording
{
    /// <summary>
    /// Match end → stop the match recording → render the recap offline (progress bar) → share screen.
    /// The game loop calls Begin when the match starts and Finish(data) when it ends; recap rendering
    /// only starts once gameplay has stopped, so it never costs gameplay frame rate (spec §11.4).
    /// </summary>
    public sealed class PostMatchFlow : MonoBehaviour
    {
        private MatchRecorder _recorder;
        private RecapRenderer _renderer;
        private ShareScreen _share;
        private Func<RecapData> _data;
        private MatchRecording _recording;

        public MatchRecorder Recorder => _recorder;

        public void Init(ArRig rig, ShareScreen share)
        {
            _share = share;
            _recorder = gameObject.AddComponent<MatchRecorder>();
            _recorder.Init(rig);
            _renderer = RecapRenderer.Create(transform);
            _recorder.Finished += OnRecordingFinished;
            _renderer.ProgressChanged += p => _share.SetProgress(p);
            _renderer.Completed += path => _share.ShowVideo(path, _recording != null ? _recording.CreatorVideoPath : null);
            _renderer.Failed += () =>
            {
                // A creator-mode recording is still worth keeping even when the recap fails.
                if (_recording != null && !string.IsNullOrEmpty(_recording.CreatorVideoPath))
                    _share.ShowVideo(_recording.CreatorVideoPath, null);
                else
                    _share.ShowFailure("The recap could not be made on this phone");
            };
        }

        public void Begin(MatchRecorderOptions options) => _recorder.Begin(options);

        public void Mark(MomentKind kind) => _recorder.Mark(kind);

        /// <summary>Ends the match recording; the share screen opens straight away with progress.</summary>
        public void Finish(Func<RecapData> data, bool lastKillWasFinal)
        {
            _data = data;
            if (lastKillWasFinal) _recorder.MarkLastKillFinal();
            _share.ShowRendering();
            if (_recorder.IsRecording) _recorder.End();
            else _share.ShowFailure("Nothing was recorded this match");
        }

        /// <summary>Stops recording without a recap (player left mid-match).</summary>
        public void Cancel()
        {
            _data = null;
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
