using UnityEngine.InputSystem;

namespace Roomfire.Weapons
{
    /// <summary>
    /// Shared control state. The touch HUD writes it; in the editor the mouse and keyboard also
    /// drive it (left mouse or space = FIRE, right-click hold looks, F = AIM, R = RELOAD, V = inspect; on the phone
    /// RELOAD with a full magazine inspects). In the browser version the keys do the same and the mouse is a finger.
    /// </summary>
    public sealed class PlayerInputState
    {
        public bool FireHeld;
        public bool Aiming;
        private bool _reloadQueued;
        private bool _aimToggleQueued;
        private bool _inspectQueued;

        public void QueueReload() => _reloadQueued = true;
        public void ToggleAim() => _aimToggleQueued = true;
        public void QueueInspect() => _inspectQueued = true;

        public bool ConsumeInspect()
        {
            bool r = _inspectQueued;
            _inspectQueued = false;
            return r;
        }

        public bool ConsumeReload()
        {
            bool r = _reloadQueued;
            _reloadQueued = false;
            return r;
        }

        /// <summary>Call once per frame before weapons read the state.</summary>
        /// <param name="covered">A sheet or the results are over the play screen: no key or mouse button reaches the weapon.</param>
        public void Poll(bool hudFireHeld, bool covered)
        {
            bool fire = hudFireHeld;
#if UNITY_EDITOR || UNITY_STANDALONE
            var mouse = Mouse.current;
            if (mouse != null && !covered && mouse.leftButton.isPressed) fire = true;
#endif
#if UNITY_EDITOR || UNITY_STANDALONE || UNITY_WEBGL
            var kb = Keyboard.current;
            if (kb != null && !covered)
            {
                if (kb.spaceKey.isPressed) fire = true;
                if (kb.rKey.wasPressedThisFrame) _reloadQueued = true;
                if (kb.fKey.wasPressedThisFrame) _aimToggleQueued = true;
                if (kb.vKey.wasPressedThisFrame) _inspectQueued = true;
            }
#endif
            FireHeld = fire;
            if (_aimToggleQueued)
            {
                Aiming = !Aiming;
                _aimToggleQueued = false;
            }
        }
    }
}
