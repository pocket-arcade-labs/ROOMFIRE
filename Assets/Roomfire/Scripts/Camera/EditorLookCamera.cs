using Roomfire.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Roomfire.CameraRig
{
    /// <summary>
    /// Stands in for AR tracking on a desktop, in the browser version and in the app's virtual room (DECISIONS 168, 204,
    /// 206): hold right mouse to look, WASD or the arrows to walk, Q/E to crouch/stand. On a phone a finger turns the view
    /// (<see cref="Turn"/>) and a thumb on the move stick walks (<see cref="Walk"/>); in a browser the phone itself turns it
    /// as well, where the page may read its motion (<see cref="Hold"/>).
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
        private float _yaw;
        private float _pitch;
        private Quaternion? _held;
        private Vector2 _stick;
        private bool _free = true;
        private Vector3 _pace; // m/s

        private void Start() => Home();

        /// <summary>Back to where everybody starts, in the middle of the room.</summary>
        public void Home()
        {
            bool photographed = PhotoRoom.Picture != null;
            transform.localPosition = new Vector3(0f, photographed ? PhotoRoom.LensHeight : StandingEyes, 0f);
            _yaw = 0f;
            _pitch = photographed ? HeldTilt : 0f;
            _pace = Vector3.zero;
        }

        /// <summary>A finger or the mouse was drawn over the screen so far, in panel units: the view goes the same way.</summary>
        public void Turn(Vector2 drawn)
        {
            _yaw += drawn.x * FingerDegrees;
            _pitch = Mathf.Clamp(_pitch + drawn.y * FingerDegrees, -85f, 85f);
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
            if (mouse != null && mouse.rightButton.isPressed)
            {
                Vector2 d = mouse.delta.ReadValue();
                _yaw += d.x * Sensitivity;
                _pitch = Mathf.Clamp(_pitch - d.y * Sensitivity, -85f, 85f);
            }
            transform.localRotation = _held.HasValue
                ? Quaternion.Euler(0f, _yaw, 0f) * _held.Value
                : Quaternion.Euler(_pitch, _yaw, 0f);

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
            Vector3 want = Quaternion.LookRotation(Ahead()) * new Vector3(step.x, 0f, step.y) + Vector3.up * rise;
            _pace = Vector3.Lerp(_pace, want * WalkSpeed, Smooth.Factor(Nimble, Time.deltaTime));
            if (want == Vector3.zero && _pace.sqrMagnitude < 1e-4f)
            {
                _pace = Vector3.zero;
                return;
            }
            Vector3 to = transform.localPosition + _pace * Time.deltaTime;
            transform.localPosition = PhotoRoom.Picture != null ? PhotoRoom.Within(to) : to;
        }

        /// <summary>
        /// The way the player looks, laid on the floor, however the phone is held. For one who looks straight down (or up)
        /// it is where the top of the view points (or its foot).
        /// </summary>
        private Vector3 Ahead()
        {
            Vector3 way = transform.localRotation * Vector3.forward;
            if (Mathf.Abs(way.y) > 0.95f) way = transform.localRotation * (way.y < 0f ? Vector3.up : Vector3.down);
            way.y = 0f;
            return way.normalized;
        }
    }
}
