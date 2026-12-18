namespace Roomfire.Core
{
    /// <summary>Screen orientations the body check knows, as Unity's ScreenOrientation names them.</summary>
    public enum DisplayTurn { Portrait, LandscapeLeft, PortraitUpsideDown, LandscapeRight }

    /// <summary>
    /// Maps a screen viewport point onto a body mask from the camera, engine-free so it is unit
    /// tested in both landscape sides. The camera image fills the screen (centre crop). A mask is
    /// given with the clockwise turn, in degrees, that makes it upright on the screen:
    /// ARKit's human stencil is in the sensor's own orientation, which is upright in Unity's
    /// LandscapeLeft (home side on the right), half a turn off in LandscapeRight and a quarter
    /// turn in portrait; ML Kit's mask comes back upright (it is told the rotation, see
    /// <see cref="SensorRotation"/>). Body shapes only: nothing here identifies anyone.
    /// </summary>
    public static class BodyMaskMap
    {
        /// <summary>Clockwise turn (degrees) that brings the back camera's sensor image upright on the screen.</summary>
        public static int StencilTurn(DisplayTurn display)
        {
            switch (display)
            {
                case DisplayTurn.Portrait: return 90;
                case DisplayTurn.PortraitUpsideDown: return 270;
                case DisplayTurn.LandscapeRight: return 180;
                default: return 0;
            }
        }

        /// <summary>
        /// Android's image rotation for ML Kit: the sensor's mounting (back camera, usually 90)
        /// less the display's own rotation (LandscapeLeft is Surface.ROTATION_90, LandscapeRight
        /// ROTATION_270): 0 in LandscapeLeft and 180 in LandscapeRight on a usual phone.
        /// </summary>
        public static int SensorRotation(int sensorOrientation, DisplayTurn display)
        {
            int displayDegrees = display == DisplayTurn.LandscapeLeft ? 90 : display == DisplayTurn.PortraitUpsideDown ? 180 : display == DisplayTurn.LandscapeRight ? 270 : 0;
            return ((sensorOrientation - displayDegrees) % 360 + 360) % 360;
        }

        /// <summary>
        /// The mask pixel under viewport point (vx, vy) (0..1, origin bottom left) on a screen of
        /// the given width / height, for a w x h mask that turns clockwise by turnCw (0, 90, 180,
        /// 270) to be upright. False when the point is outside the image.
        /// </summary>
        public static bool Pixel(int w, int h, int turnCw, float screenAspect, float vx, float vy, out int px, out int py)
        {
            px = py = 0;
            if (w <= 0 || h <= 0 || screenAspect <= 0f) return false;
            int turn = ((turnCw % 360) + 360) % 360;
            bool quarter = turn == 90 || turn == 270;
            // The upright image's width / height, and the share of it the screen shows.
            float imageAspect = quarter ? (float)h / w : (float)w / h;
            float fracX = 1f, fracY = 1f;
            if (screenAspect < imageAspect) fracX = screenAspect / imageAspect; // image wider: sides cropped
            else fracY = imageAspect / screenAspect;                          // image taller: top and bottom cropped
            // Upright image coordinates, origin top left, 0..1.
            float ux = 0.5f + (vx - 0.5f) * fracX;
            float uy = 0.5f + (0.5f - vy) * fracY;
            if (ux < 0f || ux > 1f || uy < 0f || uy > 1f) return false;
            // Back from upright to the mask's own coordinates (u, v), origin top left.
            float u, v;
            switch (turn)
            {
                case 90: u = uy; v = 1f - ux; break;        // upright = mask turned a quarter clockwise
                case 180: u = 1f - ux; v = 1f - uy; break;
                case 270: u = 1f - uy; v = ux; break;
                default: u = ux; v = uy; break;
            }
            px = Clamp((int)(u * w), w - 1);
            py = Clamp((int)(v * h), h - 1);
            return true;
        }

        private static int Clamp(int v, int max) => v < 0 ? 0 : v > max ? max : v;
    }
}
