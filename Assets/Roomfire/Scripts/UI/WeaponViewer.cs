using System;
using System.Collections.Generic;
using Roomfire.Multiplayer;
using Roomfire.Weapons;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;

namespace Roomfire.UI
{
    /// <summary>
    /// The weapon viewer the lobby opens: one weapon on a plain backdrop, to turn, zoom, fire and reload.
    /// It runs the game's own <see cref="WeaponRig"/>, so recoil, reload, flash and sound are the ones in a
    /// match, on a stage far below the room with its own camera. The rig hangs from a "hand" camera that
    /// never renders, exactly as it hangs from the player's; the camera that does render either orbits the
    /// weapon's resting pose or, IN HAND, sits on the hand camera and shows the first-person view. Shots hit
    /// nothing (ray mask 0) and the weapon's numbers are only read. The rig exists while the viewer is open.
    /// </summary>
    public sealed class WeaponViewer : MonoBehaviour
    {
        /// <summary>Out of reach of the room's cameras (they see 60 m) without costing float precision.</summary>
        private static readonly Vector3 StagePosition = new Vector3(0f, -100f, 0f);
        private static readonly Color Backdrop = new Color(0.44f, 0.45f, 0.46f, 1f);
        /// <summary>From the weapon's right and a little ahead, muzzle to the right of the screen.</summary>
        public const float DefaultYaw = -112f, DefaultPitch = 10f;
        private const float MaxPitch = 80f, MinZoom = 0.7f, MaxZoom = 4f;
        private const float DegreesPerUnit = 0.25f;
        /// <summary>Share of the screen's width the weapon's length takes at zoom 1.</summary>
        private const float FitWidth = 0.62f;
        /// <summary>Share of the screen's height it may take at most: the space between the two bars.</summary>
        private const float FitHeight = 0.58f;
        private const float FillIntensity = 0.9f;

        private GameConfig _config;
        private VisualElement _root, _stage, _fire;
        private Label _name, _class, _ammo, _hint;
        private Button _hand;
        private GameObject _stageGo;
        private Camera _handCamera;
        private Light _fill;
        private PlayerInputState _input;
        private WeaponDefinition _pending;
        private Bounds _bounds;
        private float _yaw = DefaultYaw, _pitch = DefaultPitch, _zoom = 1f;
        private int _shownAmmo = -1, _shownMagazine = -1, _firePointer = -1;
        private readonly Dictionary<int, Vector2> _touches = new Dictionary<int, Vector2>(4);

        public bool IsOpen { get; private set; }
        public bool InHand { get; private set; }
        /// <summary>A weapon was picked and its art is still loading; the last one stays on screen.</summary>
        public bool Loading => _pending != null;
        public WeaponRig Rig { get; private set; }
        /// <summary>The camera that draws the viewer.</summary>
        public Camera Camera { get; private set; }

        public event Action BackRequested;
        public event Action<int> WeaponStepRequested;

        public void Init(GameConfig config)
        {
            enabled = false; // no Update until Init has finished
            _config = config;
            var doc = UiDocuments.Add(this, config.PanelSettings, 7, "UI/WeaponViewer"); // above the lobby (6), under the pause sheet (8)
            var root = doc.rootVisualElement;
            foreach (var s in config.Styles) if (s != null) root.styleSheets.Add(s);
            UiDocuments.AddOwnStyles(root, "UI/WeaponViewer");
            SafeArea.Attach(doc);
            ColorScheme.Attach(root);

            _root = root.Q("wv");
            _stage = root.Q("wv-stage");
            _fire = root.Q("wv-fire");
            _name = root.Q<Label>("wv-name");
            _class = root.Q<Label>("wv-class");
            _ammo = root.Q<Label>("wv-ammo");
            _hint = root.Q<Label>("wv-hint");
            _hand = root.Q<Button>("wv-hand");
            _hand.clicked += () => SetInHand(!InHand);
            root.Q<Button>("wv-back").clicked += () => BackRequested?.Invoke();
            root.Q<Button>("wv-prev").clicked += () => WeaponStepRequested?.Invoke(-1);
            root.Q<Button>("wv-next").clicked += () => WeaponStepRequested?.Invoke(1);
            root.Q<Button>("wv-reload").clicked += Reload;

            _fire.RegisterCallback<PointerDownEvent>(e =>
            {
                _firePointer = e.pointerId;
                _fire.CapturePointer(e.pointerId);
                SetFire(true);
            });
            _fire.RegisterCallback<PointerUpEvent>(e => ReleaseFire(e.pointerId));
            _fire.RegisterCallback<PointerCancelEvent>(e => ReleaseFire(e.pointerId));
            _fire.RegisterCallback<PointerCaptureOutEvent>(_ => ReleaseFire(_firePointer));

            _stage.RegisterCallback<PointerDownEvent>(e =>
            {
                _touches[e.pointerId] = e.position;
                _stage.CapturePointer(e.pointerId);
            });
            _stage.RegisterCallback<PointerMoveEvent>(e => Drag(e.pointerId, e.position));
            _stage.RegisterCallback<PointerUpEvent>(e => EndTouch(e.pointerId));
            _stage.RegisterCallback<PointerCancelEvent>(e => EndTouch(e.pointerId));
            _stage.RegisterCallback<PointerCaptureOutEvent>(e => _touches.Remove(e.pointerId));
            _stage.RegisterCallback<WheelEvent>(e => SetView(_yaw, _pitch, _zoom * Mathf.Exp(-0.08f * e.delta.y)));

            BuildStage();
            enabled = true;
        }

        private void BuildStage()
        {
            _stageGo = new GameObject("WeaponViewerStage");
            _stageGo.transform.SetParent(transform, false);
            _stageGo.transform.SetPositionAndRotation(StagePosition, Quaternion.identity);
            _stageGo.SetActive(false);

            var handGo = new GameObject("HandCamera");
            handGo.transform.SetParent(_stageGo.transform, false);
            _handCamera = handGo.AddComponent<Camera>();
            _handCamera.enabled = false; // a place to hang the rig and shoot from; it draws nothing
            _handCamera.cullingMask = 0;

            var viewGo = new GameObject("ViewerCamera");
            viewGo.transform.SetParent(handGo.transform, false);
            Camera = viewGo.AddComponent<Camera>();
            Camera.cullingMask = Layers.ViewModelMask;
            Camera.fieldOfView = CameraRig.ArRig.ViewModelFov;
            Camera.nearClipPlane = 0.01f;
            Camera.farClipPlane = 10f;
            Camera.clearFlags = CameraClearFlags.SolidColor;
            Camera.backgroundColor = Backdrop;
            Camera.depth = 10f; // over the room's camera
            var data = viewGo.AddComponent<UniversalAdditionalCameraData>();
            data.renderType = CameraRenderType.Base;
            data.renderShadows = false;
            data.renderPostProcessing = false;

            // The room's light may come from behind the weapon: a soft light beside the camera keeps the
            // side being looked at readable. Off IN HAND, which shows the weapon as the match does.
            var fillGo = new GameObject("FillLight");
            fillGo.transform.SetParent(viewGo.transform, false);
            fillGo.transform.localRotation = Quaternion.Euler(20f, 25f, 0f);
            _fill = fillGo.AddComponent<Light>();
            _fill.type = LightType.Directional;
            _fill.intensity = FillIntensity;
            _fill.shadows = LightShadows.None;
            _fill.cullingMask = Layers.ViewModelMask;
        }

        // ------------------------------------------------------------------ open, switch, close

        public void Open(int weaponId)
        {
            if (IsOpen) return;
            var def = _config.GetWeapon(weaponId);
            if (def == null) return;
            IsOpen = true;
            _stageGo.SetActive(true);
            _input = new PlayerInputState();
            Rig = WeaponRig.Create(_handCamera, _input, def, _config);
            Rig.Controller.SetRayMask(0); // nothing to hit: the shot is only shown
            _root.EnableInClassList("rf-hidden", false);
            SetView(DefaultYaw, DefaultPitch, 1f);
            SetInHand(false);
            SetLabels(weaponId);
            Measure();
            Place();
        }

        /// <summary>Switches to a weapon; it appears once its art is loaded (at once if it already is).</summary>
        public void Show(int weaponId)
        {
            if (!IsOpen) return;
            var def = _config.GetWeapon(weaponId);
            if (def == null) return;
            SetFire(false);
            SetLabels(weaponId);
            _pending = def;
            ViewModelArt.Preload(def);
        }

        public void Close()
        {
            if (!IsOpen) return;
            SetFire(false);
            IsOpen = false;
            _pending = null;
            _touches.Clear();
            _root.EnableInClassList("rf-hidden", true);
            Destroy(Rig.gameObject);
            Rig = null;
            _stageGo.SetActive(false);
        }

        private void SetLabels(int weaponId)
        {
            _name.text = MpFlow.WeaponName(weaponId);
            _class.text = MpFlow.ClassName(weaponId);
        }

        // ------------------------------------------------------------------ controls

        public void SetFire(bool on)
        {
            if (_input != null) _input.FireHeld = on;
            _fire.EnableInClassList("rf-wv__fire--pressed", on);
        }

        private void ReleaseFire(int pointer)
        {
            if (pointer != _firePointer || pointer < 0) return;
            _firePointer = -1;
            if (_fire.HasPointerCapture(pointer)) _fire.ReleasePointer(pointer);
            SetFire(false);
        }

        /// <summary>Plays the reload, with a full magazine too.</summary>
        public void Reload()
        {
            if (Rig != null) Rig.Controller.StartReload(true);
        }

        /// <summary>True: the first-person view of a match, hands included. False: the weapon from outside.</summary>
        public void SetInHand(bool on)
        {
            InHand = on;
            _hand.text = on ? "3D VIEW" : "IN HAND";
            _hint.text = on ? "AS YOU HOLD IT IN A MATCH." : "DRAG TO TURN. PINCH TO ZOOM.";
            _fill.enabled = !on;
            if (Rig != null) Rig.Hands.Hidden = !on;
        }

        /// <summary>Camera direction in the weapon's own axes (degrees) and zoom (1 fits the weapon).</summary>
        public void SetView(float yaw, float pitch, float zoom)
        {
            _yaw = Mathf.Repeat(yaw + 180f, 360f) - 180f;
            _pitch = Mathf.Clamp(pitch, -MaxPitch, MaxPitch);
            _zoom = Mathf.Clamp(zoom, MinZoom, MaxZoom);
        }

        private void Drag(int pointer, Vector2 to)
        {
            if (!_touches.TryGetValue(pointer, out var from)) return;
            _touches[pointer] = to;
            if (InHand) return;
            if (_touches.Count == 1)
            {
                Vector2 d = (to - from) * DegreesPerUnit;
                SetView(_yaw + d.x, _pitch + d.y, _zoom);
                return;
            }
            foreach (var kv in _touches)
            {
                if (kv.Key == pointer) continue;
                float was = Vector2.Distance(from, kv.Value), now = Vector2.Distance(to, kv.Value);
                if (was > 1f) SetView(_yaw, _pitch, _zoom * now / was);
                break;
            }
        }

        private void EndTouch(int pointer)
        {
            _touches.Remove(pointer);
            if (_stage.HasPointerCapture(pointer)) _stage.ReleasePointer(pointer);
        }

        // ------------------------------------------------------------------ each frame

        private void Update()
        {
            try { UpdateFrame(); }
            catch (Exception e) { BootDiagnostics.FrameFault(this, "WeaponViewer.Update", e); }
        }

        private void UpdateFrame()
        {
            if (!IsOpen)
            {
                ViewModelArt.Tick(); // the lobby's own rig is asleep, and closing released art
                return;
            }
            if (_pending != null && ViewModelArt.Ready(_pending))
            {
                var def = _pending;
                _pending = null;
                Rig.Equip(def);
                Measure();
            }
            Place();
            var w = Rig.Controller;
            if (w.AmmoInMag != _shownAmmo || w.Stats.MagazineSize != _shownMagazine)
            {
                _shownAmmo = w.AmmoInMag;
                _shownMagazine = w.Stats.MagazineSize;
                _ammo.text = _shownAmmo + " / " + _shownMagazine;
            }
        }

        /// <summary>The model's box in the rig's space, from its renderers at rest.</summary>
        private void Measure()
        {
            bool any = false;
            var toRig = Rig.transform.worldToLocalMatrix;
            foreach (var r in Rig.Model.GetComponentsInChildren<Renderer>())
            {
                var m = toRig * r.transform.localToWorldMatrix;
                var b = r.localBounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1));
                    var p = m.MultiplyPoint3x4(corner);
                    if (any) _bounds.Encapsulate(p);
                    else _bounds = new Bounds(p, Vector3.zero);
                    any = true;
                }
            }
        }

        /// <summary>
        /// Puts the camera round the pose the weapon rests in, not the one it has this frame, so recoil and
        /// the reload are seen moving the weapon.
        /// </summary>
        private void Place()
        {
            float aspect = Mathf.Max(0.1f, Camera.aspect);
            Rig.Motion.ViewAspect = aspect;
            var t = Camera.transform;
            if (InHand)
            {
                t.localPosition = Vector3.zero;
                t.localRotation = Quaternion.identity;
                return;
            }
            var def = Rig.Controller.Definition;
            Quaternion rest = Quaternion.Euler(def.HipRotation);
            Vector3 centre = ViewModelMotion.HipForAspect(def.HipPosition, aspect) + rest * _bounds.center;
            float halfHeight = Mathf.Tan(0.5f * Camera.fieldOfView * Mathf.Deg2Rad);
            float distance = 0.5f * Mathf.Max(_bounds.size.z / (FitWidth * halfHeight * aspect),
                                              _bounds.size.y / (FitHeight * halfHeight)) / _zoom;
            distance = Mathf.Max(distance, 0.12f);
            Quaternion look = rest * Quaternion.Euler(_pitch, _yaw, 0f);
            t.localPosition = centre - look * Vector3.forward * distance;
            t.localRotation = look;
        }
    }
}
