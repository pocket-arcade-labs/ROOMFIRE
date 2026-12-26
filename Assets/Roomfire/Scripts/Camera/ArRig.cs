using Roomfire.Core;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using UnityEngine.XR.Management;

namespace Roomfire.CameraRig
{
    /// <summary>
    /// Builds the AR session, XR Origin and back-camera rig in code (no prefab needed), plus the
    /// overlay camera that draws the first-person view model. In the editor without an XR loader, in the
    /// browser version, and in the app's virtual room (<see cref="UseVirtualRoom"/>) a look camera for
    /// mouse, keyboard and finger moves the view instead; the page round the browser version can hand over the
    /// phone's camera for it (<see cref="UsePageCamera"/>).
    /// </summary>
    public sealed class ArRig : MonoBehaviour
    {
        public Camera WorldCamera { get; private set; }
        public Camera ViewModelCamera { get; private set; }
        public ARSession Session { get; private set; }
        public ARCameraManager CameraManager { get; private set; }
        public XROrigin Origin { get; private set; }
        public Light MainLight { get; private set; }
        public bool IsAr { get; private set; }
        /// <summary>Turns and walks the view where no camera does: without AR, and in the virtual room. Null while the phone's camera has it.</summary>
        public EditorLookCamera Look => !IsAr || _virtual ? _look : null;
        /// <summary>
        /// The player is in the photographed room (<see cref="PhotoRoom"/>) and not in their own: where both can be had by
        /// choice, in a browser without a camera always. With AR this does not ask for the picture, which would load it into
        /// memory for nothing.
        /// </summary>
        public bool InVirtualRoom => HasOwnRoom ? _virtual : PhotoRoom.Picture != null;
        /// <summary>The player's own room can be shown: with AR, or by the camera of the page round the game.</summary>
        public bool HasOwnRoom => IsAr || Page != null;
        /// <summary>The phone's camera as the page round the browser version hands it over; null without one.</summary>
        public PageCamera Page { get; private set; }
        /// <summary>The page's camera shows the player's own room now. The phone turns the view there, and nobody can walk.</summary>
        public bool OnPage => Page != null && !_virtual;
        /// <summary>A foot of the player comes down where the look control walks them (<see cref="EditorLookCamera.Stepped"/>).</summary>
        public event System.Action<float> Stepped;
        /// <summary>The device telemetry log and overlay (DECISIONS 99); also on a desktop.</summary>
        public ArTelemetry Telemetry { get; private set; }
        /// <summary>A smaller picture on a slow or hot phone (DECISIONS 164).</summary>
        public PictureLoad Load { get; private set; }
        /// <summary>Camera configuration and frame-rate matching (DECISIONS 101); null without AR.</summary>
        public ArFrameRate FrameRate { get; private set; }

        /// <summary>
        /// Vertical field of view of the view model camera, fixed so weapons never distort with the
        /// device lens. The game is landscape (DECISIONS 85): 30 degrees top to bottom is 60 across a
        /// 19.5:9 phone and 51 across a 16:9 one, so the weapon keeps its place against the bottom
        /// edge on every phone. tools/art/blender/fp_camera.py renders with the same value
        /// (repo_checks.py keeps the two equal).
        /// </summary>
        public const float ViewModelFov = 30f;
        /// <summary>The photographed room's: nearer to a phone's lens held sideways (33 to 40) than Unity's 60, and still enough of the room.</summary>
        private const float PhotoFov = 45f;

        private EditorLookCamera _look;
        private TrackedPoseDriver _pose;
        private ArLightEstimator _estimator;
        private bool _virtual;
        // The next session begins anew: the phone may be in another place by the time the camera runs again.
        private bool _afresh;

        private GameObject _sessionGo;
        // AR components that need a running session; built disabled and enabled by StartSession, so
        // each fetches its subsystem from the loader that is up then, not from whatever existed at boot.
        private Behaviour[] _sessionParts = new Behaviour[0];

        /// <summary>Finds the real surface behind a point of the screen (SurfaceProbe) while <see cref="SetSurfaces"/> is on; null without AR.</summary>
        public ARRaycastManager Raycasts { get; private set; }
        private AROcclusionManager _depth;
        /// <summary>Remembers places of the real room; null without AR.</summary>
        public ARAnchorManager Anchors { get; private set; }

        /// <summary>Whether this phone knows where in the room it is. It never loses it without AR.</summary>
        public RoomSense Sense { get; } = new RoomSense();
        /// <summary>It knows this moment, not from a guess (<see cref="RoomSense.GraceSeconds"/>).</summary>
        public bool SeesRoom => !SessionStarted || ARSession.state == ARSessionState.SessionTracking;
        /// <summary>It has found the room and not lost it again: the ground a mode can start on.</summary>
        public bool KnowsRoom => !SessionStarted || (Sense.Found && !Sense.Lost);

        /// <summary>What keeps this phone from knowing where in the room it is, as far as it says.</summary>
        public RoomTrouble Trouble
        {
            get
            {
                if (SeesRoom) return RoomTrouble.None;
                switch (Why)
                {
                    case NotTrackingReason.InsufficientLight: return RoomTrouble.Dark;
                    case NotTrackingReason.ExcessiveMotion: return RoomTrouble.Fast;
                    case NotTrackingReason.InsufficientFeatures: return RoomTrouble.Plain;
                    case NotTrackingReason.CameraUnavailable: return RoomTrouble.NoCamera;
                    default: return RoomTrouble.Unknown;
                }
            }
        }

        /// <summary>
        /// The session that was asked for did not start: Google's AR service is missing and was not installed, or this phone
        /// cannot run AR. It is off again; <see cref="StartSession"/> tries anew.
        /// </summary>
        public event System.Action NoSession;

        private void Update()
        {
            if (!SessionStarted) return;
            if (!Session.enabled) // it switches itself off when it cannot start
            {
                StopSession();
                Roomfire.BootDiagnostics.SessionDropped();
                NoSession?.Invoke();
                return;
            }
            if (_afresh && Session.subsystem != null && Session.subsystem.running)
            {
                _afresh = false;
                Session.Reset();
            }
            var why = Why;
            Sense.Tick(ARSession.state == ARSessionState.SessionTracking,
                why == NotTrackingReason.Initializing || why == NotTrackingReason.Relocalizing || why == NotTrackingReason.CameraUnavailable,
                Time.realtimeSinceStartupAsDouble);
        }

        // Asked of the session itself: ARSession.notTrackingReason stands still while a phone goes from one reason to the next.
        private NotTrackingReason Why => Session.subsystem != null ? Session.subsystem.notTrackingReason : NotTrackingReason.None;

        // The old reason can stand for some frames after a reset.
        private const float ResetSeconds = 2f;
        private float _nextReset;

        /// <summary>
        /// For whoever is about to get a new origin anyway, or has looked for the old one long enough. An iPhone that does
        /// not recognise the room after a call looks for it for ever, as <c>RoomfireDevice.mm</c> asks it to, sees no marker
        /// meanwhile and never counts as knowing where it is; this starts it afresh. Anything that stood in the room is
        /// then elsewhere. True when it did.
        /// </summary>
        public bool GiveUpOldRoom()
        {
            if (!SessionStarted || Time.unscaledTime < _nextReset || Why != NotTrackingReason.Relocalizing) return false;
            _nextReset = Time.unscaledTime + ResetSeconds;
            Session.Reset();
            return true;
        }

        /// <summary>
        /// Looks for real surfaces, for the marks of shots. On Android that runs ARCore's depth map, which
        /// its raycasts need to find anything but scanned planes; it is never drawn. Costs power: on only in
        /// a camera mode.
        /// </summary>
        public void SetSurfaces(bool on)
        {
            if (Raycasts != null) Raycasts.enabled = on;
            if (_depth != null) _depth.enabled = on;
        }

        /// <summary>The AR session runs (camera mode entered with camera access).</summary>
        public bool SessionStarted => _sessionGo != null && _sessionGo.activeSelf;

        private void StopSession()
        {
            foreach (var part in _sessionParts)
                if (part != null) part.enabled = false;
            _sessionGo.SetActive(false);
        }

        /// <summary>A test build on a virtual phone, which cannot have AR, goes on without it (<see cref="StartedWith"/>).</summary>
        public bool GoesWithout { get; private set; }

        /// <summary>From here on such a phone stands still, and knows where.</summary>
        public void GoWithout()
        {
            GoesWithout = true;
            Sense.Tick(true, false, Time.realtimeSinceStartupAsDouble);
        }

        /// <summary>
        /// The app's virtual room (DECISIONS 206): the photographed one, for playing alone where there is no space, no light
        /// or no AR. The camera stops, the view is the look control's, and what stood in the real room is put away. Off:
        /// everything is the camera's again, which <see cref="StartSession"/> starts. In a browser the same choice is between
        /// that room and the picture of the page's camera.
        /// </summary>
        public void UseVirtualRoom(bool on)
        {
            if (!HasOwnRoom || on == _virtual) return;
            _virtual = on;
            if (!IsAr)
            {
                Page.enabled = !on;
                _look.OnTheSpot = !on;
                _look.Home();
                WorldCamera.fieldOfView = _look.Lens = on && PhotoRoom.Picture != null ? PhotoFov : 60f; // the page tells its lens's own
                if (on) _estimator.Rest();
                else _estimator.enabled = true;
                return;
            }
            if (on && SessionStarted)
            {
                StopSession();
                Roomfire.BootDiagnostics.SessionDropped();
                _afresh = true;
            }
            _pose.enabled = !on;
            _look.enabled = on;
            Origin.TrackablesParent.gameObject.SetActive(!on); // the found planes stop shots
            WorldCamera.fieldOfView = on ? _look.Lens = PhotoFov : 60f; // the camera has its lens's own from the first picture on
            if (on)
            {
                _look.Home(); // now: its Start comes a frame later, and the scanner measures the room from here
                _estimator.Rest();
                FrameRate.CameraStopped();
                Sense.Tick(true, false, Time.realtimeSinceStartupAsDouble);
                return;
            }
            WorldCamera.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            _estimator.enabled = true;
            if (!GoesWithout) Sense.Forget();
        }

        /// <summary>
        /// The page round the browser version has the phone's camera, or has it no longer (DECISIONS 218). Whoever is in the
        /// photographed room stays there until <see cref="UseVirtualRoom"/> takes them to their own.
        /// </summary>
        public void UsePageCamera(bool there)
        {
            if (IsAr || there == (Page != null)) return;
            if (!there)
            {
                UseVirtualRoom(true);
                Destroy(Page.gameObject);
                Page = null;
                _virtual = false;
                return;
            }
            if (_estimator == null)
            {
                _estimator = WorldCamera.gameObject.AddComponent<ArLightEstimator>();
                _estimator.Init(null, MainLight);
                _estimator.enabled = false;
            }
            Page = PageCamera.Create(this, _estimator);
            Page.enabled = false;
            _virtual = true;
        }

        /// <summary>
        /// Starts the AR session; call after camera access is granted. Idempotent while it runs. Where Google's AR
        /// service is missing or too old, Google's own window offers it first; refused, <see cref="NoSession"/> says so.
        /// </summary>
        public void StartSession()
        {
            if (_sessionGo == null || (_sessionGo.activeSelf && Session.enabled)) return;
            StopSession();
            Session.enabled = true;
            _sessionGo.SetActive(true);
            foreach (var part in _sessionParts)
                if (part != null) part.enabled = true;
            Roomfire.BootDiagnostics.SessionRequested(CameraManager);
        }

        public static ArRig Create(Transform parent)
        {
            var go = new GameObject("ArRig");
            go.transform.SetParent(parent, false);
            var rig = go.AddComponent<ArRig>();
            rig.Build();
            return rig;
        }

        private void Build()
        {
            IsAr = XRGeneralSettings.Instance != null
                   && XRGeneralSettings.Instance.Manager != null
                   && XRGeneralSettings.Instance.Manager.activeLoader != null;
#if !UNITY_EDITOR && !UNITY_WEBGL
            // On device a missing loader means XR init failed; still try AR so the session reports why.
            IsAr = true;
#endif
            MainLight = CreateMainLight(transform);

            if (IsAr)
            {
                // Built inactive: a running session makes iOS ask for the camera at launch, over a
                // blank screen and before the safety notice. StartSession runs it once the player
                // has entered a camera mode and granted access.
                _sessionGo = new GameObject("ARSession");
                _sessionGo.SetActive(false);
                _sessionGo.transform.SetParent(transform, false);
                Session = _sessionGo.AddComponent<ARSession>();
                _sessionGo.AddComponent<ARInputManager>();
            }

            var originGo = new GameObject("XROrigin");
            originGo.transform.SetParent(transform, false);
            originGo.SetActive(false);
            var offset = new GameObject("CameraOffset");
            offset.transform.SetParent(originGo.transform, false);

            var camGo = new GameObject("WorldCamera");
            camGo.tag = "MainCamera";
            camGo.transform.SetParent(offset.transform, false);
            WorldCamera = camGo.AddComponent<Camera>();
            WorldCamera.clearFlags = CameraClearFlags.SolidColor;
            WorldCamera.backgroundColor = new Color(0.12f, 0.12f, 0.13f, 1f);
            WorldCamera.nearClipPlane = 0.05f;
            WorldCamera.farClipPlane = 60f;
            WorldCamera.cullingMask = ~Layers.ViewModelMask & ~(1 << Layers.PlayerHitbox);
            camGo.AddComponent<AudioListener>();
            camGo.AddComponent<Roomfire.Audio.SoundLimiter>();
            var worldData = camGo.AddComponent<UniversalAdditionalCameraData>();
            worldData.renderType = CameraRenderType.Base;
            worldData.renderPostProcessing = false;
            // No main-light shadow pass until C1's shadow catcher gives shadows somewhere to land: the AR
            // planes are not drawn after the scan and the blob quads ground the enemies, so the pass
            // only shadowed enemies onto themselves (DECISIONS 105). The light keeps its soft shadows.
            worldData.renderShadows = false;

            if (IsAr)
            {
                CameraManager = camGo.AddComponent<ARCameraManager>();
                CameraManager.requestedFacingDirection = CameraFacingDirection.World;
                CameraManager.autoFocusRequested = true;
                // The picture first: a breach hides what is behind the wall with depth alone, and a picture drawn
                // after the opaques would leave the wall round it black (BreachMask.shader).
                CameraManager.requestedBackgroundRenderingMode = CameraBackgroundRenderingMode.BeforeOpaques;
                CameraManager.requestedLightEstimation =
                    LightEstimation.AmbientIntensity | LightEstimation.AmbientColor |
                    LightEstimation.AmbientSphericalHarmonics | LightEstimation.MainLightDirection |
                    LightEstimation.MainLightIntensity;
                var background = camGo.AddComponent<ARCameraBackground>();
                // camGo is under the inactive origin: disabled here, they do not start at boot.
                CameraManager.enabled = false;
                background.enabled = false;
                _sessionParts = new Behaviour[] { CameraManager, background, null, null };
                _pose = AddTrackedPoseDriver(camGo);
                _estimator = camGo.AddComponent<ArLightEstimator>();
                _estimator.Init(CameraManager, MainLight);
                // Matching off before the session starts; ArFrameRate decides once the camera reports its configurations.
                FrameRate = camGo.AddComponent<ArFrameRate>();
                FrameRate.Init(Session, CameraManager, Application.targetFrameRate > 0 ? Application.targetFrameRate : 60);
#if UNITY_ANDROID
                _depth = camGo.AddComponent<AROcclusionManager>();
                _depth.requestedEnvironmentDepthMode = EnvironmentDepthMode.Fastest;
                _depth.requestedOcclusionPreferenceMode = OcclusionPreferenceMode.NoOcclusion;
                _depth.enabled = false;
#endif
            }
            _look = camGo.AddComponent<EditorLookCamera>();
            _look.enabled = !IsAr;
            _look.Stepped += firm => Stepped?.Invoke(firm);
            if (InVirtualRoom) WorldCamera.fieldOfView = _look.Lens = PhotoFov;

            Origin = originGo.AddComponent<XROrigin>();
            Origin.Camera = WorldCamera;
            Origin.CameraFloorOffsetObject = offset;
            Origin.Origin = originGo;
            Origin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Device;

            if (IsAr)
            {
                var probes = originGo.AddComponent<AREnvironmentProbeManager>();
                probes.automaticPlacementRequested = true;
                probes.environmentTextureHDRRequested = true;
                probes.enabled = false;
                _sessionParts[2] = probes;
                _estimator.SetEnvironmentProbes(probes);
                Raycasts = originGo.AddComponent<ARRaycastManager>();
                Raycasts.enabled = false;
                Anchors = originGo.AddComponent<ARAnchorManager>();
                Anchors.enabled = false;
                _sessionParts[3] = Anchors;
            }

            ViewModelCamera = CreateViewModelCamera(camGo.transform, worldData);
            Telemetry = gameObject.AddComponent<ArTelemetry>();
            Telemetry.Init(_estimator, FrameRate, CameraManager);
            Load = gameObject.AddComponent<PictureLoad>();
            Load.Init(this);
            originGo.SetActive(true);
            // TrackablesParent exists once the origin has woken up.
            if (_estimator != null) _estimator.SetSessionSpace(Origin.TrackablesParent);
        }

        private static TrackedPoseDriver AddTrackedPoseDriver(GameObject camGo)
        {
            var tpd = camGo.AddComponent<TrackedPoseDriver>();
            var position = new InputAction("Position", binding: "<XRHMD>/centerEyePosition", expectedControlType: "Vector3");
            position.AddBinding("<HandheldARInputDevice>/devicePosition");
            var rotation = new InputAction("Rotation", binding: "<XRHMD>/centerEyeRotation", expectedControlType: "Quaternion");
            rotation.AddBinding("<HandheldARInputDevice>/deviceRotation");
            tpd.positionInput = new InputActionProperty(position);
            tpd.rotationInput = new InputActionProperty(rotation);
            tpd.trackingType = TrackedPoseDriver.TrackingType.RotationAndPosition;
            tpd.updateType = TrackedPoseDriver.UpdateType.UpdateAndBeforeRender;
            return tpd;
        }

        private static Camera CreateViewModelCamera(Transform worldCam, UniversalAdditionalCameraData baseData)
        {
            var go = new GameObject("ViewModelCamera");
            go.transform.SetParent(worldCam, false);
            var cam = go.AddComponent<Camera>();
            cam.cullingMask = Layers.ViewModelMask;
            cam.fieldOfView = ViewModelFov;
            cam.nearClipPlane = 0.01f;
            cam.farClipPlane = 3f;
            cam.clearFlags = CameraClearFlags.Depth;
            var data = go.AddComponent<UniversalAdditionalCameraData>();
            data.renderType = CameraRenderType.Overlay;
            data.renderShadows = false;
            data.renderPostProcessing = false;
            baseData.cameraStack.Add(cam);
            return cam;
        }

        private static Light CreateMainLight(Transform parent)
        {
            var go = new GameObject("MainLight");
            go.transform.SetParent(parent, false);
            // Until something is reported: the estimator's own guess for a normally lit room, white.
            go.transform.rotation = ArLightEstimator.RoomLightRotation;
            var l = go.AddComponent<Light>();
            l.type = LightType.Directional;
            l.intensity = LightMath.RoomLightPerLevel;
            l.color = Color.white;
            l.shadows = LightShadows.Soft;
            l.shadowStrength = 0.55f;
            RenderSettings.sun = l;
            SetupEnvironment();
            return l;
        }

        /// <summary>
        /// Neutral indoor defaults until (or unless) AR light estimation reports something: an
        /// interior ambient gradient instead of a flat grey, and the generated interior cubemap
        /// (tools/lighting) as the reflection, so metal never mirrors Unity's default blue sky.
        /// AR environment probes of the real room blend over it where they exist (probe blending is
        /// on in the URP asset). Camera post-processing stays off; glow lives on the weapon itself.
        /// </summary>
        private static void SetupEnvironment()
        {
            RenderSettings.skybox = null;
            RenderSettings.ambientMode = AmbientMode.Skybox;
            RenderSettings.ambientProbe = ArLightEstimator.InteriorAmbient(Color.white, 1f);

            var interior = Resources.Load<Cubemap>(RuntimeMaterials.InteriorCubemapResource);
            if (interior != null)
            {
                RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
                RenderSettings.customReflectionTexture = interior;
            }
            else
            {
                Debug.LogWarning("[ROOMFIRE] Interior reflection cubemap missing: Resources/" +
                                 RuntimeMaterials.InteriorCubemapResource + " (run tools/lighting/make_lighting_assets.py)");
            }
            RenderSettings.reflectionIntensity = 1f;
        }
    }
}
