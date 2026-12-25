using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.UIElements;

namespace Roomfire.UI.V2
{
    /// <summary>
    /// The finger behind a pointer of the screens, for a control that acts when a finger comes down. The input package
    /// tells the screens of that a second time when the finger first moves, and on glass every finger moves: without a
    /// question here AIM goes on and off again, and a stepper takes two steps (DECISIONS 197).
    /// </summary>
    public struct RfFinger
    {
        private double _began;

        /// <summary>True when this finger was answered before and has not left the glass since.</summary>
        public bool IsSame(int pointer)
        {
            double began = On(pointer)?.startTime.ReadValue() ?? 0;
            bool same = began > 0 && began == _began;
            _began = began;
            return same;
        }

        /// <summary>
        /// The finger is off the glass, whatever the screens heard: of many touches in one slow frame they can hear in the
        /// wrong order, of a finger going up before it came down. Never true of a mouse.
        /// </summary>
        public static bool IsGone(int pointer) => On(pointer)?.isInProgress == false;

        /// <summary>A finger is on the glass, whatever it is on.</summary>
        public static bool AnyOn
        {
            get
            {
                var glass = Touchscreen.current;
                for (int i = 0; glass != null && i < glass.touches.Count; i++)
                    if (glass.touches[i].isInProgress) return true;
                return false;
            }
        }

        private static TouchControl On(int pointer)
        {
            var glass = Touchscreen.current;
            int finger = pointer - PointerId.touchPointerIdBase;
            return glass != null && finger >= 0 && finger < glass.touches.Count ? glass.touches[finger] : null;
        }
    }
}
