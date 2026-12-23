using Roomfire.CameraRig;
using Roomfire.Core;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace Roomfire.Multiplayer
{
    /// <summary>
    /// Keeps the shared origin on the spot of the real room where the sync code put it. ARKit and ARCore correct their
    /// coordinates while they learn a room, and a phone that was locked has to recognise it again; only an anchor goes
    /// along with that. It also says when this phone does not know where it is, so that it tells the others nothing.
    /// </summary>
    [DefaultExecutionOrder(-50)] // after the anchors of this frame, before whoever uses the origin
    public sealed class OriginHold : MonoBehaviour
    {
        private const float RetrySeconds = 0.5f;

        private ArRig _rig;
        private ARAnchor _anchor;
        private bool _wanted, _busy;
        private float _nextTry;
        private readonly SpotSense _spot = new SpotSense();

        public bool Lost => _rig.Sense.Lost || _spot.Lost;
        public bool LostForLong => _rig.Sense.ForLong || _spot.ForLong;
        /// <summary>This phone sees the room again, but the spot in it that everyone shares will not come back: it has to go on without (<see cref="Renew"/>).</summary>
        public bool SpotGone => _wanted && _spot.Gone;
        /// <summary>Which origin this is: it goes up with every <see cref="Renew"/>, so that a phone locked to an older one can tell.</summary>
        public int Turn { get; private set; }

        public void Init(ArRig rig)
        {
            _rig = rig;
            SharedOrigin.Changed += Renew;
        }

        private void OnDestroy() => SharedOrigin.Changed -= Renew;

        /// <summary>The origin was set, or this phone goes on from where it believes the origin is.</summary>
        public void Renew()
        {
            Remove(_anchor);
            _anchor = null;
            Turn++;
            _wanted = SharedOrigin.Anchored && _rig.Anchors != null;
            _nextTry = 0f;
            _spot.Renew();
        }

        private void OnApplicationPause(bool paused)
        {
            if (!paused) _spot.Return(Time.realtimeSinceStartupAsDouble);
        }

        private void Remove(ARAnchor anchor)
        {
            if (anchor != null && _rig.Anchors.enabled) _rig.Anchors.TryRemoveAnchor(anchor);
        }

        private void Update()
        {
            if (!_wanted) return;
            bool there = _anchor != null;
            // An anchor that was never seen says nothing: the origin then stays where it was put.
            if (_spot.Tick(_rig.Sense.Lost, there, there && _anchor.trackingState == TrackingState.Tracking, Time.realtimeSinceStartupAsDouble))
                SharedOrigin.Follow(_anchor.transform.position, _anchor.transform.rotation);
            if (there || _spot.Missing) return;
            // A phone that has not found itself in the room cannot remember a place in it yet.
            var system = _rig.Anchors.subsystem;
            if (_busy || _rig.Sense.Lost || Time.unscaledTime < _nextTry || system == null || !system.running) return;
            _nextTry = Time.unscaledTime + RetrySeconds;
            _ = Put(Turn);
        }

        private async Awaitable Put(int turn)
        {
            _busy = true;
            try
            {
                var put = await _rig.Anchors.TryAddAnchorAsync(SharedOrigin.Here);
                if (!put.status.IsSuccess()) return;
                if (turn == Turn) _anchor = put.value;
                else Remove(put.value);
            }
            finally { _busy = false; }
        }
    }
}
