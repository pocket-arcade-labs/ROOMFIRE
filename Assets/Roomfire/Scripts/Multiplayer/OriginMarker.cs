using System;
using Roomfire.CameraRig;
using Roomfire.Core;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace Roomfire.Multiplayer
{
    /// <summary>
    /// The shared origin (spec §5.1.3). The host shows the sync code (<see cref="SyncMarker"/>) on its
    /// screen at a fixed physical size and anchors its own origin to its screen; every client looks at
    /// it and anchors to where it is, by <see cref="MarkerSight"/> or by the phone's own image tracking,
    /// whichever is sure first. Both use the way the marker faces, toward the viewer, as the shared
    /// forward, so all devices agree on position and heading.
    /// </summary>
    public sealed class OriginMarker : MonoBehaviour
    {
        /// <summary>Physical width of the marker on the host's screen.</summary>
        public const float ScreenWidthMeters = 0.05f;
        private const string ImageName = "roomfire-origin";
        /// <summary>How far apart host and client may see it hang, and after how many looks that disagree the picture is read the other way up.</summary>
        private const float LeanDegrees = 15f;
        private const int LooksAgainst = 4;

        public event Action Anchored;
        public event Action<string> Failed;
        public bool IsScanning { get; private set; }
        /// <summary>The camera has the code in sight: now it takes a steady hand.</summary>
        public bool InSight => IsScanning && Time.unscaledTime - _lookedAt < 0.7f;
        /// <summary>Where the marker sits in shared space. Zero for the first showing; the host sends where it goes from there.</summary>
        public Vector3 MarkerSharedPosition { get; private set; }
        public float MarkerSharedYaw { get; private set; }
        /// <summary>How the marker hangs: how far up its right-hand edge, its top and the way it faces point. Zero until known.</summary>
        public Vector3 MarkerLean { get; private set; }
        /// <summary>The host's phone does not know where it is (its camera lies on a table, say), so nobody knows where its screen is and no look at it counts.</summary>
        public bool MarkerLost { get; set; }

        // Which origin the host's phone has (OriginHold.Turn), and which one this phone is locked to.
        private int _hostOrigin, _lockedOrigin;
        /// <summary>Client: the host's phone had to go on without the origin this phone is locked to, so only another look at the code brings the two together.</summary>
        public bool Outdated => SharedOrigin.Anchored && _lockedOrigin != _hostOrigin;

        /// <summary>The next room has a marker of its own.</summary>
        public void Forget()
        {
            StopScan();
            MarkerAt(Vector3.zero, 0f, Vector3.zero, false, 0);
            _lockedOrigin = 0;
        }

        private ArRig _rig;
        private ARTrackedImageManager _images;
        private MarkerSight _sight;
        // Several looks averaged before anchoring, so one noisy frame never sets the origin.
        private readonly OriginLooks _sighted = new OriginLooks(8), _tracked = new OriginLooks(12);
        private int _against;
        private float _lookedAt = float.NegativeInfinity;
        private bool _preparing;

        private static Texture2D _texture;

        /// <summary>The marker image, readable (needed by the runtime reference library).</summary>
        public static Texture2D Texture
        {
            get
            {
                if (_texture == null) _texture = Draw();
                return _texture;
            }
        }

        public void Init(ArRig rig)
        {
            _rig = rig;
            if (!rig.IsAr) return;
            var origin = rig.Origin.gameObject;
            bool wasActive = origin.activeSelf;
            origin.SetActive(false);
            _images = origin.AddComponent<ARTrackedImageManager>();
            _images.requestedMaxNumberOfMovingImages = 1;
            // Disabled before the origin wakes: image tracking starts only in a client's scan.
            _images.enabled = false;
            origin.SetActive(wasActive);
            _images.trackablesChanged.AddListener(OnTrackablesChanged);
            _sight = new MarkerSight(rig, ScreenWidthMeters);
        }

        private void OnDestroy() { if (_sight != null) _sight.On = false; }

        /// <summary>
        /// Host: the first showing makes this phone's screen (facing out toward the players) the origin.
        /// From then on the origin stays, and this records where the screen is in shared space: the phone is in
        /// a hand and turns towards each friend who scans it. True when it moved, so they have to hear of it.
        /// </summary>
        /// <param name="markerFromLens">Where the marker's centre is on the glass as seen from the lens (x right,
        /// y up, metres), from <c>MpHud.MarkerFromLens</c>.</param>
        public bool AnchorAsHostScreen(Transform camera, Vector2 markerFromLens = default)
        {
            var markerPosition = camera.position + camera.right * markerFromLens.x + camera.up * markerFromLens.y;
            var rot = Quaternion.LookRotation(Heading(camera.right, -camera.forward));
            var lean = new Vector3(camera.right.y, camera.up.y, -camera.forward.y);
            if (!SharedOrigin.Anchored)
            {
                SharedOrigin.Anchor(markerPosition, rot);
                MarkerSharedPosition = Vector3.zero;
                MarkerSharedYaw = 0f;
                MarkerLean = lean;
                return true;
            }
            var at = SharedOrigin.ToShared(markerPosition);
            float yaw = SharedOrigin.SharedYaw(rot);
            if ((at - MarkerSharedPosition).sqrMagnitude < MovedMeters * MovedMeters
                && Mathf.Abs(Mathf.DeltaAngle(yaw, MarkerSharedYaw)) < MovedDegrees
                && Vector3.Angle(lean, MarkerLean) < LeantDegrees) return false;
            MarkerSharedPosition = at;
            MarkerSharedYaw = yaw;
            MarkerLean = lean;
            return true;
        }

        private const float MovedMeters = 0.01f, MovedDegrees = 0.5f, LeantDegrees = 3f;

        /// <summary>Client: where the host's screen is in shared space and how it hangs, if the host's phone knows, and by which origin.</summary>
        public void MarkerAt(Vector3 shared, float yaw, Vector3 lean, bool lost, int origin)
        {
            MarkerSharedPosition = shared;
            MarkerSharedYaw = yaw;
            MarkerLean = lean;
            MarkerLost = lost;
            bool same = origin == _hostOrigin;
            _hostOrigin = origin;
            if (!lost && same) return;
            _sighted.Clear();
            _tracked.Clear();
        }

        /// <summary>
        /// The way the marker faces, level: a quarter turn from its right-hand edge. That edge is level however far
        /// the phone leans back, down to flat on a table, where the way the glass faces is straight up and says
        /// nothing. Host and client both use it, so they agree. A phone stood on its end has only the other way.
        /// </summary>
        public static Vector3 Heading(Vector3 right, Vector3 outward)
        {
            var f = Mathf.Abs(right.y) < 0.7f ? Vector3.Cross(Vector3.up, right) : outward;
            f.y = 0f;
            return f.sqrMagnitude > 1e-4f ? f.normalized : Vector3.forward;
        }

        /// <summary>Client: look for the marker until it is found and stable.</summary>
        public void BeginScan()
        {
            StopScan();
            if (!_rig.IsAr)
            {
                // Editor / no AR: the virtual room shares the session origin.
                SharedOrigin.Anchor(Vector3.zero, Quaternion.identity);
                _lockedOrigin = _hostOrigin;
                Anchored?.Invoke();
                return;
            }
            if (_rig.GoesWithout)
            {
                // A virtual phone sees no code. It stands before the host's, and the two look at each other.
                var eye = _rig.WorldCamera.transform;
                SharedOrigin.Anchor(eye.position + eye.forward * FaceToFaceMeters, eye.rotation);
                _lockedOrigin = _hostOrigin;
                Anchored?.Invoke();
                return;
            }
            _ = SetupAndScanAsync();
        }

        /// <summary>As far as the first match puts the two bases from each other, so each of them stands in their own.</summary>
        private const float FaceToFaceMeters = NetMatch.BasesApart;

        public void StopScan()
        {
            IsScanning = false;
            if (_images != null) _images.enabled = false;
            if (_sight != null) _sight.On = false;
        }

        private async Awaitable SetupAndScanAsync()
        {
            IsScanning = true;
            try
            {
                while (ARSession.state < ARSessionState.Ready)
                {
                    // Unsupported is below Ready too: without this the scan waited forever, silently.
                    if (ARSession.state == ARSessionState.Unsupported)
                    {
                        StopScan();
                        Failed?.Invoke("AR IS NOT RUNNING ON THIS PHONE, SO THE MARKER CANNOT BE SEEN");
                        return;
                    }
                    await Awaitable.NextFrameAsync(destroyCancellationToken);
                }
                if (!IsScanning) return;
                _rig.GiveUpOldRoom();
                _sighted.Clear();
                _tracked.Clear();
                _against = 0;
                _sight.On = true;
                if (_preparing) return; // for a scan that was given up; it goes on with this one
                _preparing = true;
                bool tracks = await PrepareImagesAsync();
                _preparing = false;
                if (IsScanning) _images.enabled = tracks;
            }
            catch (OperationCanceledException) { }
        }

        /// <summary>Hands the marker to the phone's own image tracking. Without that the scan goes on with <see cref="MarkerSight"/> alone.</summary>
        private async Awaitable<bool> PrepareImagesAsync()
        {
            if (_images.referenceLibrary is MutableRuntimeReferenceImageLibrary) return true;
            string why = null;
            try
            {
                var result = await _images.TryCreateRuntimeLibraryAsync(null);
                if (!result.status.IsSuccess() || !(result.value is MutableRuntimeReferenceImageLibrary lib)) why = "no library for images";
                else
                {
                    var job = lib.ScheduleAddImageWithValidationJob(Texture, ImageName, ScreenWidthMeters);
                    while (job.status.IsPending()) await Awaitable.NextFrameAsync(destroyCancellationToken);
                    if (job.status.IsError()) why = "the marker was refused, " + job.status;
                    else if (!_images.TrySetReferenceLibrary(lib).IsSuccess()) why = "the library was refused";
                }
            }
            catch (Exception e) when (!(e is OperationCanceledException)) { why = e.Message; }
            if (why != null) Debug.LogWarning("[ROOMFIRE] The phone's own image tracking does not look for the sync code: " + why);
            return why == null;
        }

        private void OnTrackablesChanged(ARTrackablesChangedEventArgs<ARTrackedImage> args)
        {
            if (!IsScanning) return;
            foreach (var img in args.added) Consider(img);
            foreach (var img in args.updated) Consider(img);
        }

        private void Consider(ARTrackedImage img)
        {
            if (!IsScanning || MarkerLost || img.trackingState != TrackingState.Tracking || img.referenceImage.name != ImageName) return;
            var t = img.transform; // x its right-hand edge, y out of the picture, z its top
            Look(_tracked, t.position, t.right, t.up);
        }

        private void Update()
        {
            if (!IsScanning || _sight == null || !_sight.TryTake(out var at, out var right, out var up) || MarkerLost) return;
            var outward = Vector3.Cross(up, right);
            // Both phones feel which way is down. If the code hangs another way here than the host's phone says, the host
            // has just turned it, or this phone's pictures lie half a turn from where its screen says.
            if (Vector3.Angle(new Vector3(right.y, up.y, outward.y), MarkerLean) > LeanDegrees)
            {
                if (++_against < LooksAgainst) return;
                _against = 0;
                _sighted.Clear();
                _sight.UpsideDown = !_sight.UpsideDown;
                return;
            }
            _against = 0;
            Look(_sighted, at, right, outward);
        }

        private void Look(OriginLooks looks, Vector3 at, Vector3 right, Vector3 outward)
        {
            _lookedAt = Time.unscaledTime;
            float yaw = Quaternion.LookRotation(Heading(right, outward)).eulerAngles.y;
            if (!looks.Add(SharedOrigin.ToV3(at), yaw, SharedOrigin.ToV3(MarkerSharedPosition), MarkerSharedYaw, out var origin, out float turn)) return;
            SharedOrigin.Anchor(SharedOrigin.ToVector3(origin), Quaternion.Euler(0f, turn, 0f));
            _lockedOrigin = _hostOrigin;
            Debug.Log("[ROOMFIRE] Sync code: " + (looks == _tracked ? "the phone's image tracking" : _sight.UpsideDown ? "own sight, upside down" : "own sight")
                + ", from " + Vector3.Distance(_rig.WorldCamera.transform.position, at).ToString("0.00") + " m");
            StopScan();
            Anchored?.Invoke();
        }

        private static Texture2D Draw()
        {
            const int size = SyncMarker.Size;
            var black = SyncMarker.Draw();
            var px = new Color32[black.Length];
            for (int i = 0; i < px.Length; i++) px[i] = black[i] ? new Color32(14, 15, 16, 255) : new Color32(255, 255, 255, 255);
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "OriginMarker", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            tex.SetPixels32(px);
            tex.Apply(false, false); // stays readable for the reference library
            return tex;
        }
    }
}
