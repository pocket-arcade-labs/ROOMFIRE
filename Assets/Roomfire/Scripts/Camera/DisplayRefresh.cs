using System;
using Roomfire.Core;
using UnityEngine;

namespace Roomfire.CameraRig
{
    /// <summary>
    /// Android: asks the display for a refresh rate the game's frame rate divides evenly
    /// (ArFrameRules.PickRefresh). Unity rounds Application.targetFrameRate down to a rate that divides
    /// the display's current one, so a 60 fps game on a 90 Hz panel ran at 45. The window's
    /// preferredDisplayModeId is set to a mode of the same size at that rate, on the UI thread; the
    /// system may still decide otherwise, so the export header logs the panel's rates
    /// (<see cref="Modes"/>) and the request (<see cref="Requested"/>), and refreshHz what it got. Does
    /// nothing elsewhere.
    /// </summary>
    public static class DisplayRefresh
    {
        /// <summary>The display's modes as "WxH@Hz" (Android; empty before a request or elsewhere).</summary>
        public static string Modes { get; private set; } = "";
        /// <summary>What was asked for: "none" (the current rate works), a mode, or why nothing was.</summary>
        public static string Requested { get; private set; } = "";

        public static void Request(int targetFps)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                // Managed by the runtime: not disposed here.
                var activity = UnityEngine.Android.AndroidApplication.currentActivity;
                if (activity == null) return;
                activity.Call("runOnUiThread", new AndroidJavaRunnable(() => Apply(activity, targetFps)));
            }
            catch (Exception e)
            {
                Requested = "failed: " + e.Message;
                Debug.LogWarning("[ROOMFIRE] Display refresh request failed: " + e.Message);
            }
#endif
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        private static void Apply(AndroidJavaObject activity, int targetFps)
        {
            try
            {
                using (var window = activity.Call<AndroidJavaObject>("getWindow"))
                using (var manager = activity.Call<AndroidJavaObject>("getWindowManager"))
                using (var display = manager.Call<AndroidJavaObject>("getDefaultDisplay"))
                using (var mode = display.Call<AndroidJavaObject>("getMode"))
                {
                    int w = mode.Call<int>("getPhysicalWidth"), h = mode.Call<int>("getPhysicalHeight");
                    float current = mode.Call<float>("getRefreshRate");
                    var modes = display.Call<AndroidJavaObject[]>("getSupportedModes");
                    var inv = System.Globalization.CultureInfo.InvariantCulture;
                    var rates = new float[modes.Length];
                    var ids = new int[modes.Length];
                    var text = new System.Text.StringBuilder();
                    for (int i = 0; i < modes.Length; i++)
                    {
                        int mw = modes[i].Call<int>("getPhysicalWidth"), mh = modes[i].Call<int>("getPhysicalHeight");
                        float hz = modes[i].Call<float>("getRefreshRate");
                        ids[i] = modes[i].Call<int>("getModeId");
                        rates[i] = mw == w && mh == h ? hz : 0f;       // only modes of the current size
                        if (text.Length > 0) text.Append(", ");
                        text.Append(mw).Append('x').Append(mh).Append('@').Append(hz.ToString("0.##", inv));
                        modes[i].Dispose();
                    }
                    Modes = text.ToString();
                    float pick = ArFrameRules.PickRefresh(current, rates, targetFps);
                    if (pick <= 0f)
                    {
                        Requested = "none (" + current.ToString("0.##", inv) + " Hz for " + targetFps + " fps)";
                        return;
                    }
                    int id = ids[Array.IndexOf(rates, pick)];
                    using (var attrs = window.Call<AndroidJavaObject>("getAttributes"))
                    {
                        attrs.Set("preferredDisplayModeId", id);
                        window.Call("setAttributes", attrs);
                    }
                    Requested = "mode " + id + " " + w + "x" + h + "@" + pick.ToString("0.##", inv) + " (was " +
                                current.ToString("0.##", inv) + " Hz, " + targetFps + " fps)";
                    Debug.Log("[ROOMFIRE] Display refresh: " + Requested + "; modes " + Modes);
                }
            }
            catch (Exception e)
            {
                Requested = "failed: " + e.Message;
                Debug.LogWarning("[ROOMFIRE] Display refresh request failed: " + e.Message);
            }
        }
#endif
    }
}
