using UnityEngine;
using UnityEngine.InputSystem;

namespace Roomfire.CameraRig
{
    /// <summary>
    /// Desktop stand-in for AR tracking: hold right mouse to look, WASD to walk at 1.4 m/s
    /// (room walking pace), Q/E to crouch/stand. Eye height starts at 1.6 m.
    /// </summary>
    public sealed class EditorLookCamera : MonoBehaviour
    {
        private const float Sensitivity = 0.12f;
        private const float WalkSpeed = 1.4f;
        private float _yaw;
        private float _pitch;

        private void Start()
        {
            transform.localPosition = new Vector3(0f, 1.6f, 0f);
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
            transform.localRotation = Quaternion.Euler(_pitch, _yaw, 0f);

            if (kb == null) return;
            Vector3 move = Vector3.zero;
            if (kb.wKey.isPressed) move += Vector3.forward;
            if (kb.sKey.isPressed) move += Vector3.back;
            if (kb.aKey.isPressed) move += Vector3.left;
            if (kb.dKey.isPressed) move += Vector3.right;
            move = Quaternion.Euler(0f, _yaw, 0f) * move;
            if (kb.qKey.isPressed) move += Vector3.down;
            if (kb.eKey.isPressed) move += Vector3.up;
            transform.localPosition += move * (WalkSpeed * Time.deltaTime);
        }
    }
}
