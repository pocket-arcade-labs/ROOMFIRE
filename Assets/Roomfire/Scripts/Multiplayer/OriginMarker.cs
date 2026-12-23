using System;
using Roomfire.CameraRig;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace Roomfire.Multiplayer
{
    /// <summary>
    /// Shared origin by image tracking (spec §5.1.3). The host shows the origin marker on its
    /// screen at a fixed physical size and anchors its own origin to its screen; every client
    /// scans it and anchors to the tracked image. Both use the marker's outward normal (toward
    /// the viewer) as the shared forward, so all devices agree on position and heading.
    /// The marker is generated (deterministic high-contrast blocks), so there is no asset to ship
    /// and every build produces the identical image.
    /// </summary>
    public sealed class OriginMarker : MonoBehaviour
    {
        /// <summary>Physical width of the marker on the host's screen.</summary>
        public const float ScreenWidthMeters = 0.05f;
        private const int Size = 512;
        private const string ImageName = "roomfire-origin";
        /// <summary>Samples averaged before anchoring, so one noisy frame never sets the origin.</summary>
        private const int StableSamples = 12;

        public event Action Anchored;
        public event Action<string> Failed;
        public bool IsScanning { get; private set; }
        /// <summary>Where the marker sits in shared space. Zero for the first showing; the host sends where it goes from there.</summary>
        public Vector3 MarkerSharedPosition { get; private set; }
        public float MarkerSharedYaw { get; private set; }

        private ArRig _rig;
        private ARTrackedImageManager _images;
        private Vector3 _sumPos, _sumFwd;
        private int _samples;

        private static Texture2D _texture;

        /// <summary>The marker image, readable (needed by the runtime reference library).</summary>
        public static Texture2D Texture
        {
            get
            {
                if (_texture == null) _texture = Generate();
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
        }

        /// <summary>
        /// Host: the first showing makes this phone's screen (facing out toward the players) the origin.
        /// From then on the origin stays, and this records where the screen is in shared space: the phone is in
        /// a hand and turns towards each friend who scans it. True when it moved, so they have to hear of it.
        /// </summary>
        /// <param name="markerOffsetMeters">Where the marker's centre is on the glass relative to the
        /// screen centre (x right, y up), from <c>MpHud.MarkerCentreOffsetMeters</c>. The marker is
        /// centred on the screen in landscape, so what is left uncorrected is the lens's own offset
        /// from the screen centre (about 1-6 cm, per model; decision 89).</param>
        public bool AnchorAsHostScreen(Transform camera, Vector2 markerOffsetMeters = default)
        {
            var markerPosition = camera.position + camera.right * markerOffsetMeters.x + camera.up * markerOffsetMeters.y;
            var rot = Quaternion.LookRotation(Heading(camera.right, -camera.forward));
            if (!SharedOrigin.Anchored)
            {
                SharedOrigin.Anchor(markerPosition, rot);
                MarkerSharedPosition = Vector3.zero;
                MarkerSharedYaw = 0f;
                return true;
            }
            var at = SharedOrigin.ToShared(markerPosition);
            float yaw = SharedOrigin.SharedYaw(rot);
            if ((at - MarkerSharedPosition).sqrMagnitude < MovedMeters * MovedMeters
                && Mathf.Abs(Mathf.DeltaAngle(yaw, MarkerSharedYaw)) < MovedDegrees) return false;
            MarkerSharedPosition = at;
            MarkerSharedYaw = yaw;
            return true;
        }

        private const float MovedMeters = 0.01f, MovedDegrees = 0.5f;

        /// <summary>Client: where the host's screen is in shared space. What was measured before it moved counts for nothing.</summary>
        public void MarkerAt(Vector3 shared, float yaw)
        {
            MarkerSharedPosition = shared;
            MarkerSharedYaw = yaw;
            StartSamples();
        }

        private void StartSamples() { _samples = 0; _sumPos = Vector3.zero; _sumFwd = Vector3.zero; }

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
                Anchored?.Invoke();
                return;
            }
            _ = SetupAndScanAsync();
        }

        public void StopScan()
        {
            IsScanning = false;
            if (_images != null) _images.enabled = false;
        }

        private async Awaitable SetupAndScanAsync()
        {
            try
            {
                while (ARSession.state < ARSessionState.Ready)
                {
                    // Unsupported is below Ready too: without this the scan waited forever, silently.
                    if (ARSession.state == ARSessionState.Unsupported)
                    {
                        Failed?.Invoke("AR IS NOT RUNNING ON THIS PHONE, SO THE MARKER CANNOT BE SEEN");
                        return;
                    }
                    await Awaitable.NextFrameAsync(destroyCancellationToken);
                }
                if (!(_images.referenceLibrary is MutableRuntimeReferenceImageLibrary))
                {
                    var result = await _images.TryCreateRuntimeLibraryAsync(null);
                    if (!result.status.IsSuccess() || !(result.value is MutableRuntimeReferenceImageLibrary lib))
                    {
                        Failed?.Invoke("THIS PHONE CANNOT TRACK THE ORIGIN MARKER");
                        return;
                    }
                    var job = lib.ScheduleAddImageWithValidationJob(Texture, ImageName, ScreenWidthMeters);
                    while (job.status.IsPending()) await Awaitable.NextFrameAsync(destroyCancellationToken);
                    if (job.status.IsError())
                    {
                        Failed?.Invoke("ORIGIN MARKER REJECTED: " + job.status);
                        return;
                    }
                    if (!_images.TrySetReferenceLibrary(lib).IsSuccess())
                    {
                        Failed?.Invoke("THIS PHONE CANNOT TRACK THE ORIGIN MARKER");
                        return;
                    }
                }
            }
            catch (OperationCanceledException) { return; }
            _rig.GiveUpOldRoom();
            StartSamples();
            IsScanning = true;
            _images.enabled = true;
        }

        private void OnTrackablesChanged(ARTrackablesChangedEventArgs<ARTrackedImage> args)
        {
            if (!IsScanning) return;
            foreach (var img in args.added) Consider(img);
            foreach (var img in args.updated) Consider(img);
        }

        private void Consider(ARTrackedImage img)
        {
            if (img.trackingState != TrackingState.Tracking || img.referenceImage.name != ImageName) return;
            var t = img.transform; // x its right-hand edge, y out of the picture, z its top
            var fwd = Heading(t.right, t.up);
            _sumPos += t.position;
            _sumFwd += fwd;
            if (++_samples < StableSamples) return;
            var pos = _sumPos / _samples;
            var heading = _sumFwd.sqrMagnitude > 1e-4f ? _sumFwd.normalized : fwd;
            SharedOrigin.AnchorFromMarker(pos, Quaternion.LookRotation(heading), MarkerSharedPosition, MarkerSharedYaw);
            StopScan();
            Anchored?.Invoke();
        }

        /// <summary>
        /// Deterministic marker: a thick border around non-repeating black/white blocks of mixed
        /// sizes. Corners at many scales give ARKit and ARCore plenty of distinct features.
        /// </summary>
        private static Texture2D Generate()
        {
            var px = new Color32[Size * Size];
            var white = new Color32(255, 255, 255, 255);
            var black = new Color32(14, 15, 16, 255);
            for (int i = 0; i < px.Length; i++) px[i] = white;
            var rng = new System.Random(0x0F1E); // fixed seed: identical on every device and build
            const int border = 40, inner = 56;
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                    if (x < border || y < border || x >= Size - border || y >= Size - border) px[y * Size + x] = black;
            // 7x7 grid of cells, each split at random into 1, 2x2 or 3x3 sub-blocks with random fill.
            const int cells = 7;
            int span = (Size - 2 * inner) / cells;
            for (int cy = 0; cy < cells; cy++)
                for (int cx = 0; cx < cells; cx++)
                {
                    int div = 1 + rng.Next(3);
                    int sub = span / div;
                    for (int sy = 0; sy < div; sy++)
                        for (int sx = 0; sx < div; sx++)
                        {
                            if (rng.Next(100) < 48) continue;
                            int x0 = inner + cx * span + sx * sub, y0 = inner + cy * span + sy * sub;
                            for (int y = y0; y < y0 + sub; y++)
                                for (int x = x0; x < x0 + sub; x++) px[y * Size + x] = black;
                        }
                }
            // One asymmetric corner notch so the image has a unique orientation.
            for (int y = Size - border; y < Size; y++)
                for (int x = 0; x < border * 2; x++) px[y * Size + x] = white;
            var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { name = "OriginMarker", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            tex.SetPixels32(px);
            tex.Apply(false, false); // stays readable for the reference library
            return tex;
        }
    }
}
