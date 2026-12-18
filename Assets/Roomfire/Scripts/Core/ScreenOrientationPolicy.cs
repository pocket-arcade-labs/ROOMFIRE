using UnityEngine;

namespace Roomfire
{
    /// <summary>
    /// The game runs in landscape only, either way up (DECISIONS 85). ProjectSetup writes the same
    /// rule into the player settings and BootBuildCheck refuses a build that breaks it; this applies
    /// it at runtime too, so a hand-edited ProjectSettings cannot bring portrait back. While a clip
    /// or match is being recorded the screen is held on the side it is on, so a file never turns
    /// over half way through.
    /// </summary>
    public static class ScreenOrientationPolicy
    {
        private static int _holds;

        // Play mode without a domain reload keeps statics: start each run with no holds.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetHolds() => _holds = 0;

        public static bool IsLandscape(ScreenOrientation o) =>
            o == ScreenOrientation.LandscapeLeft || o == ScreenOrientation.LandscapeRight;

        /// <summary>Landscape left and right, autorotating between them; never portrait.</summary>
        public static void ApplyLandscape()
        {
            Screen.autorotateToPortrait = false;
            Screen.autorotateToPortraitUpsideDown = false;
            Screen.autorotateToLandscapeLeft = true;
            Screen.autorotateToLandscapeRight = true;
            Screen.orientation = ScreenOrientation.AutoRotation;
        }

        /// <summary>Holds the current landscape side until the matching <see cref="Release"/>.</summary>
        public static void Hold()
        {
            if (_holds++ > 0) return;
            var current = Screen.orientation;
            if (IsLandscape(current)) Screen.orientation = current;
        }

        public static void Release()
        {
            if (_holds == 0 || --_holds > 0) return;
            ApplyLandscape();
        }
    }
}
