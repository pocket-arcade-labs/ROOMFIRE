using Roomfire.Core;
using UnityEngine;

namespace Roomfire
{
    /// <summary>
    /// The screen panel's dots per inch, for what must not look bigger on a bigger screen (the muzzle
    /// flash's cap, MuzzleFlash.PhysicalScale). On Android, Screen.dpi is the density bucket (420 on a
    /// Pixel 6 whose panel is 411 ppi), so the panel's own xdpi and ydpi are read from DisplayMetrics and
    /// checked against the bucket (MuzzleFlash.PanelDpi); elsewhere Screen.dpi. Read once, on first use.
    /// </summary>
    public static class ScreenDensity
    {
        private static float _dpi = -1f;
        private static string _source = "";

        /// <summary>The panel's dpi; 0 when unknown.</summary>
        public static float Dpi
        {
            get
            {
                if (_dpi < 0f) Read();
                return _dpi;
            }
        }

        /// <summary>Where <see cref="Dpi"/> came from, for the telemetry export.</summary>
        public static string Source
        {
            get
            {
                if (_dpi < 0f) Read();
                return _source;
            }
        }

        private static void Read()
        {
            _dpi = Screen.dpi > 0f ? Screen.dpi : 0f;
            _source = "Screen.dpi " + Screen.dpi.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                // Managed by the runtime: not disposed here.
                var activity = UnityEngine.Android.AndroidApplication.currentActivity;
                if (activity == null) return;
                using (var res = activity.Call<AndroidJavaObject>("getResources"))
                using (var m = res.Call<AndroidJavaObject>("getDisplayMetrics"))
                {
                    float x = m.Get<float>("xdpi"), y = m.Get<float>("ydpi");
                    int bucket = m.Get<int>("densityDpi");
                    _dpi = MuzzleFlash.PanelDpi(x, y, bucket);
                    var inv = System.Globalization.CultureInfo.InvariantCulture;
                    _source = "DisplayMetrics xdpi " + x.ToString("0.#", inv) + " ydpi " + y.ToString("0.#", inv) +
                              " densityDpi " + bucket.ToString(inv);
                }
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[ROOMFIRE] DisplayMetrics not read, using Screen.dpi: " + e.Message);
            }
#endif
        }
    }
}
