using System;

namespace Roomfire.Core
{
    /// <summary>
    /// Help for a thumb that aims (DECISIONS 209). In the virtual room a finger on the glass turns the view, which is blunt
    /// next to a phone that is itself the sight. There, and only there, the view turns slower while the crosshair is on a
    /// drone, and goes a part of the way with one that moves. It never goes to a drone by itself and never fires, and a
    /// quick swipe is not held up.
    /// </summary>
    public static class AimHelp
    {
        /// <summary>Beside a drone's outline the help is gone after so many degrees.</summary>
        public const float Rim = 3f;
        /// <summary>
        /// On a drone: what is left of the finger's turn, and the share of the drone's way the view goes along. Together
        /// a finger that keeps up with a drone moves about as fast as without help, and its slips count half.
        /// </summary>
        public const float Slow = 0.55f, Along = 0.5f;
        /// <summary>The view follows a drone's way up to this speed (degrees a second): one at the player's feet flits round them.</summary>
        public const float Fastest = 60f;
        /// <summary>A finger that turns the view up to this fast aims, and from this fast on it is on its way elsewhere (degrees a second).</summary>
        private const float Aims = 90f, Swipes = 240f;

        /// <summary>The player's own choice in the settings: slow, normal, fast.</summary>
        public static float Speed(int choice) => choice <= 0 ? 0.65f : choice == 1 ? 1f : 1.5f;

        /// <summary>How far a drone of this radius reaches to each side of its middle, in degrees.</summary>
        public static float Half(float radius, float distance) =>
            distance <= radius ? 90f : (float)(Math.Asin(radius / distance) * (180.0 / Math.PI));

        /// <summary>1 with the crosshair on the drone, 0 from <see cref="Rim"/> beside it on.</summary>
        public static float On(float fromMiddle, float half) => Math.Min(1f, Math.Max(0f, 1f - (fromMiddle - half) / Rim));

        /// <summary>The part of a finger's turn that counts, at so many degrees a second.</summary>
        public static float Turn(float on, float speed)
        {
            float aims = Math.Min(1f, Math.Max(0f, (Swipes - speed) / (Swipes - Aims)));
            return 1f - (1f - Slow) * on * aims;
        }

        /// <summary>How far the view goes along with a drone that went <paramref name="way"/> degrees in this time (s).</summary>
        public static float Follow(float on, float way, float seconds)
        {
            float most = Fastest * seconds;
            return Along * on * Math.Min(most, Math.Max(-most, way));
        }
    }
}
