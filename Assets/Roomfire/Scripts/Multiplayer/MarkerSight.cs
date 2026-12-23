using System;
using System.Threading.Tasks;
using Roomfire.CameraRig;
using Roomfire.Core;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.ARFoundation;

namespace Roomfire.Multiplayer
{
    /// <summary>
    /// Finds the sync code in the camera's picture with <see cref="MarkerFinder"/>, about ten times a second on a worker
    /// thread, and says where in the room it is. It runs beside the phone's own image tracking, which on Android sees a
    /// square of this size only from close up (DECISIONS 150). Nothing is stored or sent.
    /// </summary>
    public sealed class MarkerSight
    {
        private const float Interval = 0.07f;
        /// <summary>Per second. A phone that moves faster blurs its picture, and is no longer where the picture was taken.</summary>
        private const float FastMetres = 0.4f, FastDegrees = 50f;

        private readonly ArRig _rig;
        private readonly double _side;
        private readonly MarkerFinder _finder = new MarkerFinder();
        private byte[] _luma = Array.Empty<byte>();
        private Task<MarkerPose?> _task;
        private Pose _last, _taken;
        private float _lastAt, _next;
        private int _turn;
        private bool _on, _old;

        /// <summary>Pictures are read half a turn from how the phone's screen says they lie: for a phone whose camera is mounted the other way.</summary>
        public bool UpsideDown { get; set; }

        public MarkerSight(ArRig rig, float sideMeters)
        {
            _rig = rig;
            _side = sideMeters;
        }

        public bool On
        {
            get => _on;
            set
            {
                if (_on == value) return;
                _on = value;
                _old = _task != null; // a picture from an earlier scan
                // When the camera draws, its place is that of the picture behind it; in Update it is still the last one's.
                if (value) RenderPipelineManager.beginCameraRendering += Take;
                else RenderPipelineManager.beginCameraRendering -= Take;
            }
        }

        private void Take(ScriptableRenderContext _, Camera camera)
        {
            if (camera != _rig.WorldCamera) return;
            try { Take(camera.transform); }
            catch (Exception e) { GiveUp(e); }
        }

        private void GiveUp(Exception e)
        {
            Debug.LogWarning("[ROOMFIRE] The sync code is left to the phone's own image tracking: " + e);
            On = false;
        }

        private void Take(Transform camera)
        {
            var here = new Pose(camera.position, camera.rotation);
            float now = Time.unscaledTime, dt = now - _lastAt;
            bool calm = dt > 0f && dt < 0.5f && (here.position - _last.position).magnitude < FastMetres * dt
                && Quaternion.Angle(here.rotation, _last.rotation) < FastDegrees * dt;
            _last = here;
            _lastAt = now;
            if (!calm || _task != null || now < _next || ARSession.state != ARSessionState.SessionTracking) return;
            if (!_rig.CameraManager.TryGetIntrinsics(out var lens) || lens.resolution.x <= 0) return;
            if (!CameraLuma.TryGet(_rig.CameraManager, ref _luma, out int w, out int h)) return;
            _next = now + Interval;
            _taken = here;
            _turn = (BodyMaskMap.StencilTurn(BodyMask.Display) + (UpsideDown ? 180 : 0)) % 360;
            // The lens data may be for a picture of another size, and of a wider one that lacks its top and bottom.
            double scale = (double)w / lens.resolution.x;
            double fx = lens.focalLength.x * scale, fy = lens.focalLength.y * scale;
            double cx = lens.principalPoint.x * scale, cy = h * 0.5 + (lens.principalPoint.y - lens.resolution.y * 0.5) * scale;
            var luma = _luma;
            _task = Task.Run(() => Look(luma, w, h, fx, fy, cx, cy));
        }

        private MarkerPose? Look(byte[] luma, int w, int h, double fx, double fy, double cx, double cy)
        {
            if (!_finder.Find(luma, w, h)) return null;
            if (!MarkerPose.Solve(_finder.X, _finder.Y, fx, fy, cx, cy, _side, out var pose) || !pose.Sure) return null;
            return pose;
        }

        /// <summary>True once for each picture that showed it; then where its middle is, and the ways to its right-hand edge and its top.</summary>
        public bool TryTake(out Vector3 position, out Vector3 right, out Vector3 up)
        {
            position = right = up = default;
            if (_task == null || !_task.IsCompleted) return false;
            var done = _task;
            _task = null;
            if (done.IsFaulted) { GiveUp(done.Exception.InnerException); return false; }
            bool old = _old;
            _old = false;
            if (old || !done.Result.HasValue) return false;
            Place(done.Result.Value, _taken, _turn, out position, out right, out up);
            return true;
        }

        /// <summary>
        /// From the picture (x right, y down, z ahead) to the room. <paramref name="turn"/>: the picture's clockwise turn,
        /// in degrees, that makes it upright on the screen, which is how the camera of the scene is turned.
        /// </summary>
        public static void Place(in MarkerPose p, Pose camera, int turn, out Vector3 position, out Vector3 right, out Vector3 up)
        {
            position = camera.position + camera.rotation * Upright(p.Tx, p.Ty, p.Tz, turn);
            right = camera.rotation * Upright(p.Rx, p.Ry, p.Rz, turn);
            up = camera.rotation * -Upright(p.Dx, p.Dy, p.Dz, turn);
        }

        private static Vector3 Upright(double x, double y, double z, int turn)
        {
            switch (turn)
            {
                case 90: return new Vector3((float)-y, (float)-x, (float)z);
                case 180: return new Vector3((float)-x, (float)y, (float)z);
                case 270: return new Vector3((float)y, (float)x, (float)z);
                default: return new Vector3((float)x, (float)-y, (float)z);
            }
        }
    }
}
