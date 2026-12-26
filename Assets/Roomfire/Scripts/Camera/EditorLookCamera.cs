using System;
using Roomfire.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Roomfire.CameraRig
{
    /// <summary>
    /// Stands in for AR tracking on a desktop, in the browser version and in the app's virtual room (DECISIONS 168, 204,
    /// 206): hold right mouse to look, WASD or the arrows to walk, Q/E to crouch/stand. On a phone a finger turns the view
    /// (<see cref="Turn"/>) and a thumb on the move stick walks (<see cref="Walk"/>); in a browser the phone itself turns it
    /// as well, where the page may read its motion (<see cref="Hold"/>). What a thumb needs beyond that, next to a phone that
    /// is itself the sight: <see cref="Help"/>, <see cref="Aim"/> and <see cref="TurnSpeed"/> (DECISIONS 209). In the player's own
    /// room, which such a page can show, the phone alone moves the view (<see cref="OnTheSpot"/>).
    /// </summary>
    public sealed class EditorLookCamera : MonoBehaviour
    {
        private const float Sensitivity = 0.12f;
        /// <summary>Quick steps (m/s), a little faster than a Skitter runs: one can get away from it for a moment.</summary>
        private const float WalkSpeed = 1.9f;
        /// <summary>A step is taken up and ended within about a tenth of a second.</summary>
        private const float Nimble = 14f;
        private const float StandingEyes = 1.6f;
        /// <summary>In the photographed room the view starts tilted down as people hold a phone: most drones come over the floor (degrees).</summary>
        private const float HeldTilt = 15f;
        /// <summary>Degrees for a panel unit under the finger: half the screen turns the player by about 110.</summary>
        private const float FingerDegrees = 0.11f;
        /// <summary>From one footfall to the next at an easy walk (m).</summary>
        public const float Stride = 0.75f;
        /// <summary>The view comes closer, and goes back, in about this time (s): the weapon's own way to the eye.</summary>
        private const float AimSeconds = 0.18f;
        /// <summary>A phone in both hands, from the middle of the body that turns with it (m).</summary>
        private const float Arm = 0.35f;

        /// <summary>A foot comes down: how firmly, up to 1 at full steps.</summary>
        public event Action<float> Stepped;
        /// <summary>How far a finger turns the player, against what it did before there was a choice (Settings).</summary>
        public float TurnSpeed { get; set; } = 1f;
        /// <summary>The view's own angle in this room, top to bottom (degrees), which aiming narrows.</summary>
        public float Lens { get; set; } = 60f;
        /// <summary>
        /// The player stands in their own room, seen through the page's camera (PageCamera, DECISIONS 218). How the phone turns is
        /// known there and how it moves is not: it goes round the player at the length of their arms, and nothing else walks.
        /// </summary>
        public bool OnTheSpot { get; set; }

        private Camera _camera;
        private Vector2 _drawn;
        private float _zoom = 1f, _aims, _shownAims, _walked;
        private Transform _drone;
        private float _on, _droneYaw, _dronePitch;
        private float _yaw;
        private float _pitch;
        private Quaternion? _held;
        private Vector2 _stick;
        private bool _free = true;
        private Vector3 _pace; // m/s

        private void Awake() => _camera = GetComponent<Camera>();

        private void Start() => Home();

        /// <summary>Back to where everybody starts, in the middle of the room. In their own, straight ahead is what they face now.</summary>
        public void Home()
        {
            bool photographed = PhotoRoom.Picture != null && !OnTheSpot;
            transform.localPosition = new Vector3(0f, photographed ? PhotoRoom.LensHeight : OnTheSpot ? RoomScanner.AssumedEyeHeight : StandingEyes, 0f);
            _yaw = 0f;
            if (OnTheSpot && _held.HasValue)
            {
                Vector3 facing = Ahead(_held.Value);
                _yaw = -Mathf.Atan2(facing.x, facing.z) * Mathf.Rad2Deg;
            }
            _pitch = photographed ? HeldTilt : 0f;
            _pace = Vector3.zero;
            _drawn = Vector2.zero;
            _drone = null;
            _on = _walked = _aims = 0f;
        }

        /// <summary>A finger or the mouse was drawn over the screen so far, in panel units: the view goes the same way.</summary>
        public void Turn(Vector2 drawn) => _drawn += drawn;

        /// <summary>
        /// Once a frame: the player looks over the sights, or not. The view comes closer by half of what the weapon's sights
        /// would do for an eye (<paramref name="zoom"/>): the photograph has no more to show. A finger turns it as much slower.
        /// </summary>
        public void Aim(bool on, float zoom)
        {
            _aims = Mathf.MoveTowards(_aims, on ? 1f : 0f, Time.deltaTime / AimSeconds);
            if (on) _zoom = 1f + (zoom - 1f) * 0.5f;
            if (_aims == _shownAims) return; // the view angle is left alone where nobody aims
            _shownAims = _aims;
            _camera.fieldOfView = 2f * Mathf.Rad2Deg * Mathf.Atan(Mathf.Tan(Lens * 0.5f * Mathf.Deg2Rad) / Closer);
        }

        private float Closer => Mathf.Lerp(1f, _zoom, _aims * _aims * (3f - 2f * _aims));

        /// <summary>
        /// Once a frame: the drone the crosshair is on or beside, its radius (m), and whether a finger aims now. No drone, no
        /// help (<see cref="AimHelp"/>).
        /// </summary>
        public void Help(Transform drone, float radius, bool finger)
        {
            Vector3 way = drone != null ? drone.position - transform.position : Vector3.zero;
            float far = way.magnitude;
            if (far < 0.01f)
            {
                _drone = null;
                _on = 0f;
                return;
            }
            _on = AimHelp.On(Vector3.Angle(transform.forward, way), AimHelp.Half(radius, far));
            way = transform.parent.InverseTransformDirection(way);
            float yaw = Mathf.Atan2(way.x, way.z) * Mathf.Rad2Deg, pitch = -Mathf.Asin(Mathf.Clamp(way.y / far, -1f, 1f)) * Mathf.Rad2Deg;
            if (drone == _drone && finger)
            {
                _yaw += AimHelp.Follow(_on, Mathf.DeltaAngle(_droneYaw, yaw), Time.deltaTime);
                _pitch = Mathf.Clamp(_pitch + AimHelp.Follow(_on, pitch - _dronePitch, Time.deltaTime), -85f, 85f);
            }
            _drone = drone;
            _droneYaw = yaw;
            _dronePitch = pitch;
        }

        /// <summary>How the phone is held; a finger then only turns the player on the spot. Null: the finger alone again.</summary>
        public void Hold(Quaternion? phone) => _held = phone;

        /// <summary>
        /// Once a frame: where the move stick stands, right and ahead, at most 1 long, and whether anybody can walk now,
        /// by stick or by keys: not while something lies over the play screen.
        /// </summary>
        public void Walk(Vector2 stick, bool free)
        {
            _stick = stick;
            _free = free;
        }

        private void Update()
        {
            var mouse = Mouse.current;
            var kb = Keyboard.current;
            if (_drawn != Vector2.zero)
            {
                Vector2 turn = _drawn * (FingerDegrees * TurnSpeed / Closer);
                turn *= AimHelp.Turn(_on, turn.magnitude / Mathf.Max(Time.unscaledDeltaTime, 1e-3f));
                _yaw += turn.x;
                _pitch = Mathf.Clamp(_pitch + turn.y, -85f, 85f);
                _drawn = Vector2.zero;
            }
            if (mouse != null && mouse.rightButton.isPressed)
            {
                Vector2 d = mouse.delta.ReadValue();
                _yaw += d.x * Sensitivity;
                _pitch = Mathf.Clamp(_pitch - d.y * Sensitivity, -85f, 85f);
            }
            transform.localRotation = _held.HasValue
                ? Quaternion.Euler(0f, _yaw, 0f) * _held.Value
                : Quaternion.Euler(_pitch, _yaw, 0f);
            if (OnTheSpot)
            {
                transform.localPosition = new Vector3(0f, RoomScanner.AssumedEyeHeight, 0f) + Ahead(transform.localRotation) * Arm;
                return;
            }

            Vector2 step = _free ? _stick : Vector2.zero;
            float rise = 0f;
            if (_free && kb != null)
            {
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) step.y += 1f;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) step.y -= 1f;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) step.x += 1f;
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) step.x -= 1f;
                if (kb.eKey.isPressed) rise += 1f;
                if (kb.qKey.isPressed) rise -= 1f;
            }
            step = Vector2.ClampMagnitude(step, 1f);
            Vector3 want = Quaternion.LookRotation(Ahead(transform.localRotation)) * new Vector3(step.x, 0f, step.y) + Vector3.up * rise;
            _pace = Vector3.Lerp(_pace, want * WalkSpeed, Smooth.Factor(Nimble, Time.deltaTime));
            if (want == Vector3.zero && _pace.sqrMagnitude < 1e-4f)
            {
                _pace = Vector3.zero;
                _walked = 0f;
                return;
            }
            Vector3 from = transform.localPosition, to = from + _pace * Time.deltaTime;
            transform.localPosition = to = PhotoRoom.Picture != null ? PhotoRoom.Within(to) : to;
            _walked += new Vector2(to.x - from.x, to.z - from.z).magnitude;
            if (_walked < Stride) return;
            _walked %= Stride;
            Stepped?.Invoke(Mathf.Clamp01(_pace.magnitude / WalkSpeed));
        }

        /// <summary>
        /// The way the player looks, laid on the floor, however the phone is held. For one who looks straight down (or up)
        /// it is where the top of the view points (or its foot).
        /// </summary>
        private static Vector3 Ahead(Quaternion turn)
        {
            Vector3 way = turn * Vector3.forward;
            if (Mathf.Abs(way.y) > 0.95f) way = turn * (way.y < 0f ? Vector3.up : Vector3.down);
            way.y = 0f;
            return way.normalized;
        }
    }
}
