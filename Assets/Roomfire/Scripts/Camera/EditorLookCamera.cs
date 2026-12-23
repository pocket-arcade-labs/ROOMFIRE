using UnityEngine;
using UnityEngine.InputSystem;

namespace Roomfire.CameraRig
{
    /// <summary>
    /// Stands in for AR tracking on a desktop and in the browser version (DECISIONS 168): hold right mouse to look,
    /// WASD to walk at 1.4 m/s (room walking pace), Q/E to crouch/stand. In the browser a finger turns the view
    /// (<see cref="Turn"/>), and so does the phone itself where the page may read its motion (<see cref="Hold"/>).
    /// </summary>
    public sealed class EditorLookCamera : MonoBehaviour
    {
        private const float Sensitivity = 0.12f;
        private const float WalkSpeed = 1.4f;
        private const float StandingEyes = 1.6f;
        /// <summary>In the browser the view starts tilted down as people hold a phone: most drones come over the floor (degrees).</summary>
        private const float HeldTilt = 15f;
        /// <summary>Degrees for a panel unit under the finger: half the screen turns the player by about 110.</summary>
        private const float FingerDegrees = 0.11f;
        private float _yaw;
        private float _pitch;
        private Quaternion? _held;

        private void Start()
        {
            bool photographed = PhotoRoom.Picture != null;
            transform.localPosition = new Vector3(0f, photographed ? PhotoRoom.LensHeight : StandingEyes, 0f);
            if (photographed) _pitch = HeldTilt;
        }

        /// <summary>A finger or the mouse was drawn over the screen so far, in panel units: the view goes the same way.</summary>
        public void Turn(Vector2 drawn)
        {
            _yaw += drawn.x * FingerDegrees;
            _pitch = Mathf.Clamp(_pitch + drawn.y * FingerDegrees, -85f, 85f);
        }

        /// <summary>How the phone is held; a finger then only turns the player on the spot. Null: the finger alone again.</summary>
        public void Hold(Quaternion? phone) => _held = phone;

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

            if (kb == null) return;
            Vector3 move = Vector3.zero;
            if (kb.wKey.isPressed) move += Vector3.forward;
            if (kb.sKey.isPressed) move += Vector3.back;
            if (kb.aKey.isPressed) move += Vector3.left;
            if (kb.dKey.isPressed) move += Vector3.right;
            move = Quaternion.Euler(0f, _yaw, 0f) * move;
            if (kb.qKey.isPressed) move += Vector3.down;
            if (kb.eKey.isPressed) move += Vector3.up;
            Vector3 to = transform.localPosition + move * (WalkSpeed * Time.deltaTime);
            transform.localPosition = PhotoRoom.Picture != null ? PhotoRoom.Within(to) : to;
        }
    }
}
