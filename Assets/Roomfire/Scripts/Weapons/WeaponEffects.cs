using Roomfire.Core;
using UnityEngine;

namespace Roomfire.Weapons
{
    /// <summary>
    /// Muzzle flash (pooled quads, glow card and light, on for the shot's frame and the next:
    /// Roomfire.Core.MuzzleFlash), tracer streaks and shell ejection (pooled rigidbody casings). All
    /// objects are created up front; nothing is instantiated while firing. Camera post-processing stays
    /// off (bloom would also bloom the camera feed), so the flash's bloom is faked by a larger, faint
    /// additive glow card. Runs after ViewModelMotion, so the flash and the tracer start from the muzzle
    /// where this frame's pose put it, whatever order the other scripts run in (DECISIONS 92). The
    /// flash's size is the class's (MuzzleFlash.Scale) times the definition's MuzzleFlashScale, capped by
    /// the screen's physical size (MuzzleFlash.PhysicalScale); while aiming a wider burst is also drawn at
    /// the muzzle's depth on the line of sight, behind the sights, so the flash shows round them while
    /// they stand dark in front of it (DECISIONS 105, 108, 111). With reduce flashing,
    /// MuzzleFlash.FlashGate holds one steady flash through a burst of fire.
    /// </summary>
    [DefaultExecutionOrder(100)]
    public sealed class WeaponEffects : MonoBehaviour
    {
        /// <summary>Glow card size relative to the burst, and its peak opacity, at the hip and aiming. 3.2
        /// made a 0.29 m card: wider than the whole portrait screen and half the landscape one at the
        /// muzzle's distance. Aimed it stays round the muzzle, under the point of aim (DECISIONS 108, 111).</summary>
        private const float GlowScale = 1.6f;
        private const float GlowAlpha = 0.25f;
        /// <summary>Burst size and how far ahead of the muzzle it sits (metres): centred on the
        /// muzzle, half of it was inside the barrel and the gun's own front end hid the rest.</summary>
        private const float BurstSize = 0.08f;
        private const float BurstAhead = 0.03f;
        /// <summary>Side flames, from the muzzle forward, in the bore's vertical and horizontal planes.</summary>
        private const float FlameLength = 0.16f;
        private const float FlameWidth = 0.06f;
        /// <summary>At the hip the glow is drawn this far from the eye (m), on its line to the burst and
        /// scaled to the same apparent size, so the weapon's own front end does not hide it; aiming, it
        /// moves back to the burst's depth with the pose (PinToEye).</summary>
        private const float GlowNear = 0.05f;
        /// <summary>The sight burst shows from this much of the aim blend up (it fades in with it).</summary>
        private const float SightBurstMinAim = 0.05f;
        /// <summary>Seconds a casing stays out. The pool (GameConfig.ShellPoolSize, 24) holds 1.7 s of the fastest
        /// fire (850 rounds a minute); at 2.5 s it took 35 and casings were recycled in mid-air. A casing leaves
        /// the view in about half a second and lands in under one.</summary>
        private const float ShellLifetime = 1.6f;
        /// <summary>Tracer streak (speed and length: MuzzleFlash): width (m), where it starts in front
        /// of the world camera (m, along its view axis), how far it flies on a miss, and the shortest
        /// path drawn (a hit closer than this to the start is inside the flash anyway).</summary>
        private const float TracerWidth = 0.01f;
        private const float TracerStartDepth = 0.5f;
        private const float TracerMaxRange = 40f;
        private const float TracerMinPath = 0.3f;
        private const int TracerPool = 4;

        private Transform _muzzle;
        private Transform _ejectionPort;
        private WeaponController _weapon;
        private Renderer[] _flashQuads;
        private Renderer _glowCard;
        private Renderer _sightBurst;
        private Material _glowMat, _sightBurstMat;
        private float _shotRoll;
        private float _sightAlpha = -1f;
        /// <summary>The burst's and flames' share of their size this frame (MuzzleFlash.AimedBurstShare when aimed).</summary>
        private float _quadShare = 1f;
        private Light _flashLight;
        private ViewModelMotion _motion;
        private MuzzleFlash.FlashGate _gate;
        private bool _flashShown;
        private int _flashIndex;
        private float _flashScale = 1f;
        private float _classScale = 1f;
        private float _screenScale = 1f;
        private float _sightDegrees;
        private WeaponClass _class;
        /// <summary>The front sight's tip in model space: where the line of sight crosses the muzzle's depth in the aim pose.</summary>
        private Vector3 _frontSight;

        private Rigidbody[] _shells;
        private float[] _shellDeath;
        private int _nextShell;
        private System.Random _rng = new System.Random(3);
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly Color FlashTint = new Color(1f, 0.78f, 0.45f, 1f);
        private static readonly Color GlowTint = new Color(1f, 0.72f, 0.42f, 1f);

        private Camera _worldCam;
        private Camera _viewCam;
        private LineRenderer[] _tracers;
        private GameObject _tracerRoot;
        private Vector3[] _tracerFrom, _tracerTo;
        private float[] _tracerBorn;
        private int[] _tracerBornFrame;
        private int _nextTracer;
        private bool _tracerPending;
        private Vector3 _pendingTo;

        public void Init(WeaponController weapon, Transform viewModelRoot, int shellPoolSize, Camera worldCamera = null)
        {
            _weapon = weapon;
            _worldCam = worldCamera;
            if (worldCamera != null)
                foreach (var c in worldCamera.GetComponentsInChildren<Camera>(true))
                    if (c != worldCamera && (c.cullingMask & Layers.ViewModelMask) != 0) _viewCam = c;
            _motion = GetComponent<ViewModelMotion>();
            var def = weapon.Definition;
            _muzzle = new GameObject("Muzzle").transform;
            _muzzle.SetParent(viewModelRoot, false);
            _muzzle.localPosition = def.MuzzleOffset;
            _ejectionPort = new GameObject("EjectionPort").transform;
            _ejectionPort.SetParent(viewModelRoot, false);
            _ejectionPort.localPosition = def.EjectionPortOffset;

            _screenScale = ScreenScale();
            _class = def.Stats.Class;
            _frontSight = FrontSight(def);
            BuildFlash(FlashScale(def));
            BuildShells(shellPoolSize, def.ShellSize);
            if (_worldCam != null && _viewCam != null) BuildTracers();
            weapon.Fired += OnFired;
        }

        public void Rebind(WeaponDefinition def)
        {
            _muzzle.localPosition = def.MuzzleOffset;
            _ejectionPort.localPosition = def.EjectionPortOffset;
            CancelInvoke();
            _class = def.Stats.Class;
            _frontSight = FrontSight(def);
            PlaceFlash(FlashScale(def));
            for (int i = 0; i < _shells.Length; i++) _shells[i].transform.localScale = ShellScale(def.ShellSize);
        }

        /// <summary>The class's flash size (MuzzleFlash.Scale) times the definition's own MuzzleFlashScale.</summary>
        private static float FlashScale(WeaponDefinition def) => MuzzleFlash.Scale(def.Stats.Class) * def.MuzzleFlashScale;

        /// <summary>
        /// The flash's cap for this screen (MuzzleFlash.PhysicalScale): its short side, in native pixels,
        /// and the panel's dpi (ScreenDensity: on Android the panel's own, not the density bucket). The
        /// view-model camera's 30 degrees span the screen's height in landscape. 1 in the editor and off
        /// mobile, where the game is only developed (the Game view's dpi is the monitor's or 0). Public
        /// for the telemetry export.
        /// </summary>
        public static float ScreenScale()
        {
#if UNITY_EDITOR
            return 1f;
#else
            if (!Application.isMobilePlatform) return 1f;
            return MuzzleFlash.PhysicalScale(ScreenShortSidePx(), ScreenDensity.Dpi);
#endif
        }

        /// <summary>The screen's short side in native pixels (Display.main's system size, else Screen's).</summary>
        public static float ScreenShortSidePx()
        {
            var d = Display.main;
            return d != null && d.systemWidth > 0 ? Mathf.Min(d.systemWidth, d.systemHeight) : Mathf.Min(Screen.width, Screen.height);
        }

        /// <summary>
        /// The front sight's tip in the weapon's model space: the point on the aim pose's line of sight (the
        /// view camera's axis) at the muzzle's depth. In any pose it moves with the weapon, so the sight
        /// burst rides the front sight between hip and aim instead of floating above the barrel.
        /// </summary>
        private static Vector3 FrontSight(WeaponDefinition def)
        {
            Quaternion q = Quaternion.Inverse(Quaternion.Euler(def.AimRotation));
            Vector3 eye = q * -def.AimPosition;
            Vector3 axis = q * Vector3.forward;
            float d = Mathf.Abs(axis.z) > 1e-4f ? (def.MuzzleOffset.z - eye.z) / axis.z : 0f;
            return eye + axis * d;
        }

        private void OnDestroy()
        {
            if (_weapon != null) _weapon.Fired -= OnFired;
            if (_tracerRoot != null) Destroy(_tracerRoot);
            if (_sightBurstMat != null) Destroy(_sightBurstMat);
        }

        /// <summary>The tracers live in the room, not under the weapon: a hidden weapon (death, menus) hides them too.</summary>
        private void OnDisable()
        {
            _tracerPending = false;
            if (_tracers != null)
                for (int i = 0; i < _tracers.Length; i++)
                    if (_tracers[i] != null) _tracers[i].enabled = false; // when the app closes they may go first
        }

        private void BuildFlash(float scale)
        {
            var tex = MuzzleFlashTexture.Get();
            var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            var mat = new Material(shader) { name = "MuzzleFlash" };
            mat.SetTexture("_BaseMap", tex);
            mat.SetColor("_BaseColor", FlashTint);
            mat.SetFloat("_Surface", 1f);        // transparent
            mat.SetFloat("_Blend", 2f);          // additive
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One);
            mat.SetInt("_ZWrite", 0);
            // The shot roll turns the side flames over, so draw both faces.
            mat.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = 3100;
            var flameMat = new Material(mat) { name = "MuzzleFlame" };
            flameMat.SetTexture("_BaseMap", MuzzleFlashTexture.GetFlame());

            _flashQuads = new Renderer[3];
            for (int i = 0; i < _flashQuads.Length; i++)
            {
                var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
                q.name = i == 0 ? "FlashBurst" : "FlashFlame";
                Destroy(q.GetComponent<Collider>());
                q.layer = Layers.ViewModel;
                q.transform.SetParent(_muzzle, false);
                // A burst facing back along the bore, and two side flames crossed in the bore's vertical
                // (Euler 0, 90, 0) and horizontal (Euler 90, 90, 0) planes; in both the quad's +x points
                // back along the bore, so the flame texture's hot end (u = 1) sits at the muzzle.
                // Euler(0, 90, 90), the old second petal, lies in the same vertical plane as
                // Euler(0, 90, 0): the cross was never there, and seen from above the flash vanished.
                q.transform.localRotation = i == 0 ? Quaternion.identity : Quaternion.Euler(i == 1 ? 0f : 90f, 90f, 0f);
                var r = q.GetComponent<MeshRenderer>();
                r.sharedMaterial = i == 0 ? mat : flameMat;
                Unlit(r);
                r.enabled = false;
                _flashQuads[i] = r;
            }

            // Aiming, the rear sight and the receiver stand between the eye and the muzzle: a wider burst at
            // the muzzle's depth on the line of sight (PinToEye), depth-tested like the rest of the flash,
            // shows round the sights; its own sprite keeps a dim core so the point of aim shows through the
            // aperture (GetSight).
            _sightBurstMat = new Material(mat) { name = "MuzzleSightBurst", renderQueue = mat.renderQueue + 1 };
            _sightBurstMat.SetTexture("_BaseMap", MuzzleFlashTexture.GetSight());
            var sight = GameObject.CreatePrimitive(PrimitiveType.Quad);
            sight.name = "FlashSightBurst";
            Destroy(sight.GetComponent<Collider>());
            sight.layer = Layers.ViewModel;
            sight.transform.SetParent(_muzzle, false);
            _sightBurst = sight.GetComponent<MeshRenderer>();
            _sightBurst.sharedMaterial = _sightBurstMat;
            Unlit(_sightBurst);
            _sightBurst.enabled = false;

            // Fake bloom: one soft radial card facing the camera (identity rotation under the muzzle,
            // whose only own rotation is a roll), drawn just before the petals.
            _glowMat = RuntimeMaterials.Transparent("MuzzleGlow", MuzzleFlashTexture.GetGlow(),
                new Color(GlowTint.r, GlowTint.g, GlowTint.b, GlowAlpha), additive: true, queueOffset: 99);
            var glow = GameObject.CreatePrimitive(PrimitiveType.Quad);
            glow.name = "FlashGlow";
            Destroy(glow.GetComponent<Collider>());
            glow.layer = Layers.ViewModel;
            glow.transform.SetParent(_muzzle, false);
            _glowCard = glow.GetComponent<MeshRenderer>();
            _glowCard.sharedMaterial = _glowMat;
            Unlit(_glowCard);
            _glowCard.enabled = false;

            var lightGo = new GameObject("FlashLight");
            lightGo.transform.SetParent(_muzzle, false);
            _flashLight = lightGo.AddComponent<Light>();
            _flashLight.type = LightType.Point;
            _flashLight.range = 2.5f;
            _flashLight.intensity = MuzzleFlash.LightIntensity(_weapon.Definition.Stats.Class);
            _flashLight.color = new Color(1f, 0.7f, 0.4f);
            _flashLight.shadows = LightShadows.None;
            // The weapon and hands only. In URP a light's culling mask picks the cameras that use it, not
            // the objects it lights: with the Enemy layer in it the world camera took the light too and lit
            // every lit surface it draws within range (the enemies today; a shadow-catching floor or lighter
            // enemy art would flash with every shot). Lighting enemies alone needs Rendering Layers.
            _flashLight.cullingMask = Layers.ViewModelMask;
            _flashLight.enabled = false;
            PlaceFlash(scale);
        }

        /// <summary>
        /// Sizes and places the flash under Muzzle (model axes: +z along the bore, away from the player):
        /// burst and glow a little ahead of the muzzle, flames from the muzzle forward, light ahead
        /// of the muzzle so it lights the front of the weapon and the support hand, not the receiver.
        /// <paramref name="classScale"/>: the weapon's flash size; the cards also take the screen's cap.
        /// </summary>
        private void PlaceFlash(float classScale)
        {
            _classScale = classScale;
            float scale = classScale * _screenScale;
            _flashScale = scale;
            _sightDegrees = MuzzleFlash.SightBurstDegrees(_class) * _screenScale;
            PlaceQuads();
            _glowCard.transform.localPosition = new Vector3(0f, 0f, BurstAhead * scale);
            _glowCard.transform.localScale = Vector3.one * BurstSize * GlowScale * scale;
            _flashLight.transform.localPosition = new Vector3(0f, 0f, 0.06f * classScale);
        }

        /// <summary>The burst and the two flames at <see cref="_quadShare"/> of the flash's size.</summary>
        private void PlaceQuads()
        {
            float scale = _flashScale * _quadShare;
            var burst = _flashQuads[0].transform;
            burst.localPosition = new Vector3(0f, 0f, BurstAhead * scale);
            burst.localScale = Vector3.one * BurstSize * scale;
            for (int i = 1; i < _flashQuads.Length; i++)
            {
                var t = _flashQuads[i].transform;
                t.localPosition = new Vector3(0f, 0f, 0.5f * FlameLength * scale);
                t.localScale = new Vector3(FlameLength, FlameWidth, 1f) * scale;
            }
        }

        /// <summary>A flash or tracer renderer: unlit and additive, so no shadows and no probe lookups.</summary>
        private static void Unlit(Renderer r)
        {
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        }

        private void BuildShells(int count, Vector3 size)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            var brass = new Material(shader) { name = "ShellBrass" };
            brass.SetColor("_BaseColor", new Color(0.72f, 0.55f, 0.28f));
            brass.SetFloat("_Metallic", 1f);
            brass.SetFloat("_Smoothness", 0.7f);

            var poolRoot = new GameObject("ShellPool").transform;
            _shells = new Rigidbody[count];
            _shellDeath = new float[count];
            for (int i = 0; i < count; i++)
            {
                var s = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                s.name = "Shell";
                s.layer = Layers.ViewModel;
                var col = s.GetComponent<Collider>();
                col.enabled = false; // casings fly free; no room collision in M1
                s.transform.SetParent(poolRoot, false);
                s.transform.localScale = ShellScale(size);
                var mr = s.GetComponent<MeshRenderer>();
                mr.sharedMaterial = brass;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                var rb = s.AddComponent<Rigidbody>();
                rb.mass = 0.01f;
                rb.linearDamping = 0.1f;
                rb.interpolation = RigidbodyInterpolation.Interpolate;
                s.SetActive(false);
                _shells[i] = rb;
            }
        }

        /// <summary>
        /// Scale for Unity's cylinder primitive (1 m across, 2 m tall along its local Y) that gives a
        /// casing of <paramref name="size"/>: diameter in x and y, length in z.
        /// </summary>
        private static Vector3 ShellScale(Vector3 size) => new Vector3(size.x, size.z * 0.5f, size.y);

        /// <summary>
        /// Fired from WeaponController's Update. Only records the shot: LateUpdate shows the flash
        /// (MuzzleFlash.Visible counts frames from this one) and launches the tracer from where the
        /// muzzle is once ViewModelMotion has posed the weapon for this frame.
        /// </summary>
        private void OnFired(ShotEvent e)
        {
            // A new shape and light only when the shot starts a flash: with reduce flashing a burst of
            // fire holds one flash, unchanged, so it does not flicker from shot to shot. The unscaled
            // clock: the pause sets the time scale to 0, and a held flash stayed on through it.
            bool onset = _gate.Shot(Time.unscaledTimeAsDouble, Time.frameCount, AccessibilitySettings.ReduceFlashing);
            if (onset)
            {
                float screen = ScreenScale();
                if (screen != _screenScale)
                {
                    _screenScale = screen;           // a foldable opened, the app moved to another display
                    PlaceFlash(_classScale);
                }
                _flashIndex = (_flashIndex + 1) % 4;
                float roll = _flashIndex * 37f + (float)_rng.NextDouble() * 40f;
                _shotRoll = roll;
                _muzzle.localRotation = Quaternion.Euler(0f, 0f, roll);
                _flashLight.intensity = MuzzleFlash.LightIntensity(_weapon.Definition.Stats.Class, _rng.NextDouble());
            }
            // The shotgun throws its hull when it is pumped, not when it fires (its shot's sound has the pump).
            if (_class == WeaponClass.Shotgun) Invoke(nameof(EjectShell), ViewModelTimeline.PumpEject * ViewModelTimeline.PumpPace(_weapon.Stats.SecondsBetweenShots));
            else EjectShell();
            // A tracer with every flash that starts: every shot by default, at most three a second with
            // reduce flashing (a bright streak with each of 10-14 shots a second is a flash of its own).
            if (_tracers != null && onset)
            {
                _tracerPending = true;
                _pendingTo = e.Hit ? e.HitPoint : e.Origin + e.Direction * TracerMaxRange;
            }
        }

        /// <summary>Shows or hides the flash for this frame; the light and glow stay off with reduce flashing.</summary>
        private void ShowFlash(bool on)
        {
            bool reduce = on && AccessibilitySettings.ReduceFlashing;
            bool aiming = on && _viewCam != null && AimBlend() >= SightBurstMinAim;
            SetFlashParts(on, reduce, aiming, _flashQuads, _sightBurst, _glowCard, _flashLight);
            _flashShown = on;
        }

        /// <summary>
        /// Which parts of a flash show: the burst and flames whenever it is on, the sight burst while
        /// aiming, the glow and the light only without reduce flashing (MuzzleFlash.GlowOn, LightOn). The
        /// one place WeaponEffects switches them, public so EditMode tests drive this code itself.
        /// </summary>
        public static void SetFlashParts(bool on, bool reduceFlashing, bool aiming, Renderer[] quads, Renderer sightBurst, Renderer glow, Light light)
        {
            for (int i = 0; i < quads.Length; i++) quads[i].enabled = on;
            if (sightBurst != null) sightBurst.enabled = on && aiming;
            if (glow != null) glow.enabled = on && MuzzleFlash.GlowOn(reduceFlashing);
            if (light != null) light.enabled = on && MuzzleFlash.LightOn(reduceFlashing);
        }

        private float AimBlend() => _motion != null ? _motion.AimBlend : (_weapon.IsAiming ? 1f : 0f);

        private void BuildTracers()
        {
            var mat = RuntimeMaterials.Transparent("Tracer", MuzzleFlashTexture.GetTracer(),
                new Color(1f, 0.8f, 0.5f, 0.9f), additive: true);
            _tracers = new LineRenderer[TracerPool];
            _tracerFrom = new Vector3[TracerPool];
            _tracerTo = new Vector3[TracerPool];
            _tracerBorn = new float[TracerPool];
            _tracerBornFrame = new int[TracerPool];
            _tracerRoot = new GameObject("TracerPool");
            for (int i = 0; i < TracerPool; i++)
            {
                var go = new GameObject("Tracer");   // world layer: drawn by the world camera, in the room
                go.transform.SetParent(_tracerRoot.transform, false);
                var l = go.AddComponent<LineRenderer>();
                l.sharedMaterial = mat;
                l.positionCount = 2;
                l.useWorldSpace = true;
                // Stretched texture: u 0 at the tail (position 0), 1 at the head (position 1).
                l.textureMode = LineTextureMode.Stretch;
                l.widthCurve = new AnimationCurve(new Keyframe(0f, TracerWidth * 0.3f), new Keyframe(1f, TracerWidth));
                Unlit(l);
                l.enabled = false;
                _tracers[i] = l;
            }
        }

        /// <summary>
        /// The shot is a hitscan ray from the world camera (WeaponController), but the eye has to see it
        /// leave the barrel: the streak starts where the muzzle is on screen (the view-model camera has
        /// its own field of view, so the muzzle's world position is not on the world camera's line of
        /// sight to it), unprojected through the world camera, and flies to the hit point. Called from
        /// LateUpdate on the shot's frame, after ViewModelMotion has posed the weapon.
        /// </summary>
        private void LaunchTracer(Vector3 to)
        {
            Vector3 vp = _viewCam.WorldToViewportPoint(_muzzle.position + _muzzle.forward * (BurstAhead * _flashScale));
            if (vp.z <= 0f) return;
            Vector3 from = _worldCam.ViewportToWorldPoint(new Vector3(vp.x, vp.y, TracerStartDepth));
            Vector3 path = to - from;
            if (path.sqrMagnitude < TracerMinPath * TracerMinPath || Vector3.Dot(path, _worldCam.transform.forward) <= 0f) return;
            int i = _nextTracer;
            _nextTracer = (_nextTracer + 1) % TracerPool;
            _tracerFrom[i] = from;
            _tracerTo[i] = to;
            _tracerBorn[i] = Time.time;
            _tracerBornFrame[i] = Time.frameCount;
            _tracers[i].enabled = true;
        }

        /// <summary>Places every live tracer along its path for this frame (MuzzleFlash.TracerSpan).</summary>
        private void UpdateTracers()
        {
            float now = Time.time;
            int frame = Time.frameCount;
            for (int i = 0; i < _tracers.Length; i++)
            {
                var l = _tracers[i];
                if (!l.enabled) continue;
                Vector3 path = _tracerTo[i] - _tracerFrom[i];
                float total = path.magnitude;
                if (!MuzzleFlash.TracerSpan(total, now - _tracerBorn[i], frame - _tracerBornFrame[i], out float tail, out float head))
                {
                    l.enabled = false;
                    continue;
                }
                Vector3 dir = path / total;
                l.SetPosition(0, _tracerFrom[i] + dir * tail);
                l.SetPosition(1, _tracerFrom[i] + dir * head);
            }
        }

        private void EjectShell()
        {
            var rb = _shells[_nextShell];
            _shellDeath[_nextShell] = Time.time + ShellLifetime;
            _nextShell = (_nextShell + 1) % _shells.Length;
            rb.gameObject.SetActive(true);
            // Casing axis (the cylinder's local Y) along the bore, as a casing leaves the port; the
            // spin below tumbles it once it is out.
            rb.transform.SetPositionAndRotation(_ejectionPort.position, _ejectionPort.rotation * Quaternion.Euler(90f, 0f, 0f));
            Vector3 right = _ejectionPort.right, up = _ejectionPort.up, back = -_ejectionPort.forward;
            float j = (float)_rng.NextDouble();
            rb.linearVelocity = right * (1.6f + j * 0.6f) + up * (1.2f + j * 0.5f) + back * 0.3f;
            rb.angularVelocity = new Vector3(18f + j * 10f, 4f, 25f);
        }

        private void LateUpdate()
        {
            bool on = _gate.Visible(Time.unscaledTimeAsDouble, Time.frameCount, AccessibilitySettings.ReduceFlashing);
            if (on || _flashShown) ShowFlash(on);
            if (on && _viewCam != null) PinToEye();
            if (_tracers == null) return;
            if (_tracerPending)
            {
                _tracerPending = false;
                LaunchTracer(_pendingTo);
            }
            UpdateTracers();
        }

        /// <summary>
        /// Aiming, the muzzle is on screen just under the crosshair, behind the rear sight and receiver
        /// (the sight line is 5-8 cm over the bore), which hide its burst: the "fires from the back" read.
        /// So a wider burst (MuzzleFlash.SightBurstDegrees, times the screen's cap, with the shot's roll)
        /// is drawn on the eye's line through the front sight's tip, at the muzzle burst's depth and
        /// depth-tested like the rest of the flash: the rear sight and receiver stand dark in front of it,
        /// its tongues show past their sides and top, and its dim core shows through the aperture round
        /// the front post. The muzzle's own burst and flames shrink to MuzzleFlash.AimedBurstShare as the
        /// sights come up (seen past the rear sight their hot cores lit the notch), and the glow goes from
        /// <see cref="GlowNear"/> in front of the eye (hip) back to the burst's own depth (aimed), round
        /// the muzzle. All on the pose's own eased aim blend; the front sight's tip moves with the weapon,
        /// so mid-aim the burst rides the gun. Pinned 5 cm from the eye instead (DECISIONS 108), the burst
        /// was painted over the rear sight (review round 3). No allocations.
        /// </summary>
        private void PinToEye()
        {
            var cam = _viewCam.transform;
            Vector3 eye = cam.position;
            Vector3 burst = _muzzle.TransformPoint(new Vector3(0f, 0f, BurstAhead * _flashScale));
            float aim = AimBlend();
            float ease = aim * aim * (3f - 2f * aim);           // ViewModelMotion's pose blend
            float share = 1f - (1f - MuzzleFlash.AimedBurstShare) * ease;
            if (share != _quadShare)
            {
                _quadShare = share;
                PlaceQuads();
            }
            Vector3 toBurst = burst - eye;
            float dist = toBurst.magnitude;
            if (dist < 1e-4f) return;
            Vector3 dirBurst = toBurst / dist;
            if (_glowCard.enabled)
            {
                float k = GlowNear / Mathf.Max(GlowNear, dist);
                k += (1f - k) * ease;
                var t = _glowCard.transform;
                t.SetPositionAndRotation(eye + dirBurst * (dist * k), cam.rotation);
                t.localScale = Vector3.one * (BurstSize * GlowScale * _flashScale * k);
            }
            if (_sightBurst.enabled)
            {
                Vector3 toPost = _muzzle.parent.TransformPoint(_frontSight) - eye;
                Vector3 dirPost = toPost.sqrMagnitude > 1e-8f ? toPost.normalized : dirBurst;
                var t = _sightBurst.transform;
                t.SetPositionAndRotation(eye + dirPost * dist, cam.rotation * Quaternion.Euler(0f, 0f, _shotRoll));
                t.localScale = Vector3.one * (2f * dist * Mathf.Tan(0.5f * _sightDegrees * Mathf.Deg2Rad));
                if (ease != _sightAlpha)
                {
                    _sightAlpha = ease;
                    var c = FlashTint;
                    c.a = ease;
                    _sightBurstMat.SetColor(BaseColorId, c);
                }
            }
        }

        private void Update()
        {
            float now = Time.time;
            for (int i = 0; i < _shells.Length; i++)
            {
                var rb = _shells[i];
                if (rb.gameObject.activeSelf && now >= _shellDeath[i]) rb.gameObject.SetActive(false);
            }
        }
    }

    /// <summary>Generates the muzzle flash sprites once: the burst (a soft core plus 5 uneven petals), the side flame, the aimed burst, the glow card's soft disc and the tracer streak.</summary>
    public static class MuzzleFlashTexture
    {
        private static Texture2D _tex;
        private static Texture2D _glow;
        private static Texture2D _flame;
        private static Texture2D _tracer;
        private static Texture2D _sight;

        /// <summary>Radial glow, alpha = (1 - r^2)^3 x e^(-3 r^2), white (the material tints it).</summary>
        public static Texture2D GetGlow()
        {
            if (_glow != null) return _glow;
            const int n = 64;
            _glow = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "MuzzleGlowProcedural", wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f;
                float r2 = Mathf.Min(1f, u * u + v * v);
                float k = 1f - r2;
                float a = k * k * k * Mathf.Exp(-3f * r2);
                px[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
            _glow.SetPixels32(px);
            _glow.Apply(false, true);
            return _glow;
        }

        /// <summary>
        /// Side flame seen across the bore: u = 1 at the muzzle, u = 0 at the far tip, v across. A bulb
        /// just ahead of the muzzle tapering forward, hottest and whitest at the muzzle, with a few
        /// uneven tongues so the per-shot roll does not repeat one shape.
        /// </summary>
        public static Texture2D GetFlame()
        {
            if (_flame != null) return _flame;
            const int w = 128, h = 32;
            _flame = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "MuzzleFlameProcedural", wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float t = 1f - (x + 0.5f) / w;              // 0 at the muzzle, 1 at the tip
                float v = (y + 0.5f) / h * 2f - 1f;
                float half = 0.18f + 0.82f * Mathf.Sin(Mathf.PI * Mathf.Min(1f, 0.15f + t * 1.25f));
                float tongues = 0.75f + 0.25f * Mathf.Sin(t * 23f + v * 5f) * Mathf.Sin(t * 9f - v * 3f);
                float across = Mathf.Exp(-3.5f * (v / Mathf.Max(0.05f, half)) * (v / Mathf.Max(0.05f, half)));
                float along = Mathf.Exp(-2.6f * t) * Mathf.Clamp01(t * 14f + 0.35f);
                float a = Mathf.Clamp01(along * across * tongues * 1.25f);
                float hot = Mathf.Clamp01(1f - t * 2.2f) * across;
                px[y * w + x] = new Color32(255, (byte)(190 + 65 * hot), (byte)(120 + 135 * hot), (byte)(a * 255f));
            }
            _flame.SetPixels32(px);
            _flame.Apply(false, true);
            return _flame;
        }

        /// <summary>
        /// Tracer streak along a LineRenderer (u 0 at the tail, 1 at the head, v across): faint at the
        /// tail, brightest just behind the head, a white-hot core down the middle. The glow disc fades
        /// at both ends, so a streak drawn with it started dark at the muzzle.
        /// </summary>
        public static Texture2D GetTracer()
        {
            if (_tracer != null) return _tracer;
            const int w = 64, h = 16;
            _tracer = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "TracerProcedural", wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float t = (x + 0.5f) / w;
                float s = (y + 0.5f) / h * 2f - 1f;
                float along = (0.15f + 0.85f * Mathf.Pow(t, 1.6f)) * Mathf.Clamp01((1f - t) / 0.08f);
                float across = Mathf.Exp(-s * s * 5f);
                float core = Mathf.Exp(-s * s * 30f) * t;
                float a = Mathf.Clamp01(along * across);
                px[y * w + x] = new Color32(255, (byte)(209 + 46 * core), (byte)(140 + 115 * core), (byte)(a * 255f));
            }
            _tracer.SetPixels32(px);
            _tracer.Apply(false, true);
            return _tracer;
        }

        /// <summary>
        /// The aimed burst, seen from the front (u, v across): a dim core out to <see cref="SightCore"/> of
        /// the half width (the aperture shows it round the front post, and the point of aim shows through
        /// it), a ragged ring of flame just outside it and eleven uneven tongues out to the edge, so the
        /// part that shows round the rear sight reads as flame and not as a star glint (DECISIONS 111;
        /// mirrored by the review's shot-frame emulator).
        /// </summary>
        public static Texture2D GetSight()
        {
            if (_sight != null) return _sight;
            const int n = 128;
            _sight = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "MuzzleSightProcedural", wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f;
                float r = Mathf.Sqrt(u * u + v * v);
                float a = Mathf.Atan2(v, u);
                float tongue = 0f;
                for (int i = 0; i < SightTongueAngle.Length; i++)
                {
                    float da = Mathf.DeltaAngle(SightTongueAngle[i] * Mathf.Rad2Deg, a * Mathf.Rad2Deg) * Mathf.Deg2Rad;
                    float len = SightTongueLength[i];
                    float s = Mathf.Min(1.5f, r / len);
                    float width = SightTongueWidth[i] * 1.3f * Mathf.Clamp(1.2f - s, 0.05f, 1.2f);
                    float along = Mathf.Clamp01((len - r) / (0.3f * len)) * Mathf.Clamp01((r - 0.8f * SightCore) / 0.12f);
                    float t = Mathf.Exp(-(da / width) * (da / width)) * along;
                    if (t > tongue) tongue = t;
                }
                float rag = 0.6f + 0.4f * Mathf.Sin(r * 23f + a * 5f) * Mathf.Sin(r * 9f - a * 3f);
                float r0 = SightCore + 0.12f + 0.03f * Mathf.Sin(a * 5f + 1f);
                float ring = Mathf.Exp(-((r - r0) / 0.12f) * ((r - r0) / 0.12f)) * (0.55f + 0.45f * Mathf.Cos(a * 3f + 0.7f));
                float core = 0.10f * Mathf.Clamp01(1f - r / SightCore);
                float val = Mathf.Clamp01(Mathf.Max(ring * 0.9f, tongue * rag * 0.95f) + core) * Mathf.Clamp01((1f - r) / 0.06f);
                float hot = Mathf.Clamp01(ring * 0.9f + tongue * Mathf.Clamp01(1f - r / 0.9f) * 0.9f);
                px[y * n + x] = new Color32(255, (byte)(190 + 65 * hot), (byte)(120 + 135 * hot), (byte)(val * 255f));
            }
            _sight.SetPixels32(px);
            _sight.Apply(false, true);
            return _sight;
        }

        /// <summary>The aimed burst's dim core, of its half width.</summary>
        private const float SightCore = 0.30f;
        /// <summary>The aimed burst's tongues: direction (radians; 0 and pi are the sides), reach (of the half width), half width at the root (radians).</summary>
        private static readonly float[] SightTongueAngle = { 0.00f, 0.55f, 1.22f, 1.62f, 2.10f, 2.70f, 3.20f, 3.80f, 4.45f, 5.05f, 5.70f };
        private static readonly float[] SightTongueLength = { 1.00f, 0.66f, 0.88f, 0.62f, 0.80f, 0.70f, 0.96f, 0.64f, 0.84f, 0.60f, 0.78f };
        private static readonly float[] SightTongueWidth = { 0.34f, 0.28f, 0.32f, 0.26f, 0.30f, 0.28f, 0.34f, 0.26f, 0.30f, 0.26f, 0.30f };

        public static Texture2D Get()
        {
            if (_tex != null) return _tex;
            const int n = 128;
            _tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "MuzzleFlashProcedural", wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            float[] petal = { 1f, 0.7f, 0.9f, 0.6f, 0.85f };
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f;
                float r = Mathf.Sqrt(u * u + v * v);
                float a = Mathf.Atan2(v, u);
                float k = (a / (Mathf.PI * 2f) + 0.5f) * 5f;
                int i0 = Mathf.FloorToInt(k) % 5;
                float lobe = Mathf.Pow(Mathf.Abs(Mathf.Cos((k - Mathf.Floor(k)) * Mathf.PI)), 6f) * petal[i0];
                float core = Mathf.Exp(-r * r * 18f);
                float rays = Mathf.Clamp01(lobe * (1f - r) * 1.4f);
                float val = Mathf.Clamp01(core + rays * 0.8f);
                byte b = (byte)(val * 255f);
                px[y * n + x] = new Color32(255, (byte)(200 + 55 * core), (byte)(140 + 115 * core), b);
            }
            _tex.SetPixels32(px);
            _tex.Apply(false, true);
            return _tex;
        }
    }
}
