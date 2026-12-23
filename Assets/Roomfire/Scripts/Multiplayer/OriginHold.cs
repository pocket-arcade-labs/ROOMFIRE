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
        private bool _wanted, _held, _busy;
        // This phone lost itself since the anchor was last seen. Only then does an anchor that is not seen say
        // something: one that is merely out of the camera's view need not be followed all the time.
        private bool _broken;
        private int _turn;
        private float _nextTry;
        private readonly RoomSense _spot = new RoomSense();

        public bool Lost => _rig.Sense.Lost || _spot.Lost;
        public bool LostForLong => _rig.Sense.ForLong || _spot.ForLong;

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
            _held = _broken = false;
            _turn++;
            _wanted = SharedOrigin.Anchored && _rig.Anchors != null;
            _nextTry = 0f;
            _spot.Tick(true, false, 0.0);
        }

        private void Remove(ARAnchor anchor)
        {
            if (anchor != null && _rig.Anchors.enabled) _rig.Anchors.TryRemoveAnchor(anchor);
        }

        private void Update()
        {
            if (!_wanted) return;
            _broken |= _rig.Sense.Lost;
            if (_anchor == null && !(_held && _broken))
            {
                // A phone that has not found itself in the room cannot remember a place in it yet.
                var system = _rig.Anchors.subsystem;
                if (_busy || _rig.Sense.Lost || Time.unscaledTime < _nextTry || system == null || !system.running) return;
                _nextTry = Time.unscaledTime + RetrySeconds;
                _ = Put(_turn);
                return;
            }
            // An anchor that was never seen says nothing either: the origin then stays where it was put.
            if (_anchor != null && _anchor.trackingState == TrackingState.Tracking)
            {
                _held = true;
                _broken = false;
                SharedOrigin.Follow(_anchor.transform.position, _anchor.transform.rotation);
            }
            _spot.Tick(!(_held && _broken), false, Time.realtimeSinceStartupAsDouble);
        }

        private async Awaitable Put(int turn)
        {
            _busy = true;
            try
            {
                var put = await _rig.Anchors.TryAddAnchorAsync(SharedOrigin.Here);
                if (!put.status.IsSuccess()) return;
                if (turn == _turn) _anchor = put.value;
                else Remove(put.value);
            }
            finally { _busy = false; }
        }
    }
}
