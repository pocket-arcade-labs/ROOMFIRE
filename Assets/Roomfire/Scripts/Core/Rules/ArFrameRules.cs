namespace Roomfire.Core
{
    /// <summary>
    /// The camera frame rate and the game's frame rate (DECISIONS 101), engine-free so it is unit tested.
    /// <para>The AR camera configuration: ARCore starts most phones on a 30 fps camera. Where the phone
    /// offers a configuration at the game's target rate, the game switches to it, keeping the CPU image
    /// size it had (QR join and body segmentation read that image), else the smallest larger one, else
    /// the largest there is.</para>
    /// <para>ARSession.matchFrameRateRequested: when the camera runs at the target rate, the game
    /// matches it (Unity waits for each camera frame, so no frame is drawn twice and none is dropped);
    /// when it runs slower, the game does not match it, so it keeps drawing at its own target (the
    /// weapon, its recoil and the HUD stay at 60 fps while the room and its tracking update at the
    /// camera's 30).</para>
    /// </summary>
    public static class ArFrameRules
    {
        /// <summary>
        /// The configuration to switch to, or -1 to keep the current one. The arrays describe the
        /// configurations the camera offers (CPU image width and height, frames per second, 0 when not
        /// known); <paramref name="current"/> is the index of the one in use, or -1.
        /// </summary>
        public static int PickConfig(int[] width, int[] height, int[] fps, int current, int targetFps)
        {
            int n = fps == null ? 0 : fps.Length;
            if (width == null || height == null || width.Length != n || height.Length != n || n == 0) return -1;
            if (current >= 0 && current < n && fps[current] >= targetFps) return -1;
            long curPixels = current >= 0 && current < n ? (long)width[current] * height[current] : 0;

            int same = -1, larger = -1, largest = -1;
            long largerPixels = long.MaxValue, largestPixels = -1;
            for (int i = 0; i < n; i++)
            {
                if (fps[i] < targetFps) continue;
                long px = (long)width[i] * height[i];
                if (current >= 0 && current < n && width[i] == width[current] && height[i] == height[current] && same < 0) same = i;
                if (px >= curPixels && px < largerPixels) { larger = i; largerPixels = px; }
                if (px > largestPixels) { largest = i; largestPixels = px; }
            }
            return same >= 0 ? same : larger >= 0 ? larger : largest;
        }

        /// <summary>
        /// Whether the session should hold the game to the camera's rate: only when the camera keeps
        /// up with the target. <paramref name="cameraFps"/> 0 (not known) does not match.
        /// </summary>
        public static bool MatchCameraRate(int cameraFps, int targetFps) => cameraFps > 0 && cameraFps >= targetFps;
    }
}
