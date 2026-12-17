using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Roomfire.Weapons
{
    /// <summary>
    /// Low-latency haptics. iOS: Core Haptics transient events through RoomfireHaptics.mm.
    /// Android: VibrationEffect one-shots through raw JNI with cached method IDs and a reused
    /// argument array, so a shot costs no managed allocation.
    /// </summary>
    public static class Haptics
    {
        public static bool Enabled = true;

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] private static extern void RoomfireHaptics_Prepare();
        [DllImport("__Internal")] private static extern void RoomfireHaptics_Transient(float intensity, float sharpness);
#endif

#if UNITY_ANDROID && !UNITY_EDITOR
        private static IntPtr _helperClass;
        private static IntPtr _pulseMethod;
        private static readonly jvalue[] _args = new jvalue[2];
#endif

        public static void Prepare()
        {
#if UNITY_IOS && !UNITY_EDITOR
            RoomfireHaptics_Prepare();
#elif UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                IntPtr local = AndroidJNI.FindClass("com/pocketarcade/roomfire/RoomfireHaptics");
                _helperClass = AndroidJNI.NewGlobalRef(local);
                AndroidJNI.DeleteLocalRef(local);
                _pulseMethod = AndroidJNI.GetStaticMethodID(_helperClass, "pulse", "(II)V");
                using (var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = unity.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var helper = new AndroidJavaClass("com.pocketarcade.roomfire.RoomfireHaptics"))
                    helper.CallStatic("init", activity);
            }
            catch (Exception e)
            {
                Debug.LogWarning("Haptics unavailable: " + e.Message);
                _pulseMethod = IntPtr.Zero;
            }
#endif
        }

        /// <summary>One transient pulse. intensity and sharpness 0..1.</summary>
        public static void Pulse(float intensity, float sharpness)
        {
            if (!Enabled) return;
#if UNITY_IOS && !UNITY_EDITOR
            RoomfireHaptics_Transient(intensity, sharpness);
#elif UNITY_ANDROID && !UNITY_EDITOR
            if (_pulseMethod == IntPtr.Zero) return;
            // Sharper = shorter. 8..30 ms, amplitude 1..255.
            _args[0].i = Mathf.RoundToInt(Mathf.Lerp(30f, 8f, sharpness));
            _args[1].i = Mathf.Clamp(Mathf.RoundToInt(intensity * 255f), 1, 255);
            AndroidJNI.CallStaticVoidMethod(_helperClass, _pulseMethod, _args);
#endif
        }
    }
}
