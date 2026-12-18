using UnityEngine;

namespace Roomfire
{
    /// <summary>
    /// The player's comfort and accessibility choices, kept in PlayerPrefs. Read where they apply; the
    /// settings screen that offers them comes with the UI redesign, until then they are set from code
    /// (a dev build or a test) and default off.
    /// </summary>
    public static class AccessibilitySettings
    {
        private const string ReduceFlashingPref = "rf.a11y.reduceflashing";
        private static int _reduceFlashing = -1;

        /// <summary>Clears the cache at play start, so nothing carries over when domain reload is off.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _reduceFlashing = -1;

        /// <summary>
        /// Reduce flashing: no muzzle light and no glow round the flash (Roomfire.Core.MuzzleFlash), only
        /// the small burst and flames at the muzzle. Automatic fire flashes 10-14.2 times a second (600-850
        /// rounds a minute); anything else that flashes a large part of the screen or the room with the
        /// shots (a light pulse on the camera feed) must read this too. Off by default.
        /// </summary>
        public static bool ReduceFlashing
        {
            get
            {
                if (_reduceFlashing < 0) _reduceFlashing = PlayerPrefs.GetInt(ReduceFlashingPref, 0) == 1 ? 1 : 0;
                return _reduceFlashing == 1;
            }
            set
            {
                _reduceFlashing = value ? 1 : 0;
                PlayerPrefs.SetInt(ReduceFlashingPref, _reduceFlashing);
                PlayerPrefs.Save();
            }
        }
    }
}
