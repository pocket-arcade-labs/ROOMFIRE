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
        /// Reduce flashing: no muzzle light and no glow round the flash, and the flash (the burst, the
        /// flames and the aimed sight burst) starts at most 3 times a second: a burst of automatic fire
        /// holds one steady flash, unchanged, until the shots stop (Roomfire.Core.MuzzleFlash.FlashGate,
        /// DECISIONS 108). Without it automatic fire flashes 10-14.2 times a second (600-850 rounds a
        /// minute), on an area held to a phone's size on any screen (MuzzleFlash.PhysicalScale). Anything
        /// else that flashes with the shots or the hits (a light pulse on the camera feed, a screen-edge
        /// flash) must read this too. Off by default.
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
