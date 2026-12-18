using UnityEngine.InputSystem;

namespace Roomfire.Weapons
{
    /// <summary>
    /// Shared control state. The touch HUD writes it; in the editor the mouse and keyboard also
    /// drive it (left mouse = FIRE, right-click hold looks, F = AIM, R = RELOAD, V = inspect; on the phone RELOAD
    /// with a full magazine inspects).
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
        public void Poll(bool hudFireHeld)
        {
            bool fire = hudFireHeld;
#if UNITY_EDITOR || UNITY_STANDALONE
            var mouse = Mouse.current;
            var kb = Keyboard.current;
            if (mouse != null && mouse.leftButton.isPressed) fire = true;
            if (kb != null)
            {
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
