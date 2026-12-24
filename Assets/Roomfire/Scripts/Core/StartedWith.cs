using UnityEngine;

namespace Roomfire
{
    /// <summary>
    /// What a test build was started with on one of the cloud's virtual phones (tools/ci/virtual_phone.py and
    /// virtual_iphone.py): extras on Android, variables on an iPhone. Such a phone has no AR and no camera, and the
    /// rest of the game can still be walked through there. A store build knows none of it.
    /// </summary>
    public static class StartedWith
    {
#if ROOMFIRE_BOOT_DIAGNOSTICS && UNITY_ANDROID && !UNITY_EDITOR
        /// <summary>Modes open without a room (<see cref="CameraRig.ArRig.GoWithout"/>), on Android once NOT NOW has been tapped.</summary>
        public static bool WithoutAr => Intent(intent => intent.Call<bool>("getBooleanExtra", "roomfire.without_ar", false));

        /// <summary>The join code that a camera would read off the host's screen, or null.</summary>
        public static string JoinCode => Intent(intent => intent.Call<string>("getStringExtra", "roomfire.join"));

        private static T Intent<T>(System.Func<AndroidJavaObject, T> read)
        {
            try
            {
                using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                using var intent = activity.Call<AndroidJavaObject>("getIntent");
                return read(intent);
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[ROOMFIRE] What the game was started with cannot be read: " + e.Message);
                return default;
            }
        }
#elif ROOMFIRE_BOOT_DIAGNOSTICS && UNITY_IOS && !UNITY_EDITOR
        public static bool WithoutAr => System.Environment.GetEnvironmentVariable("ROOMFIRE_WITHOUT_AR") == "1";
        public static string JoinCode => System.Environment.GetEnvironmentVariable("ROOMFIRE_JOIN");
#else
        public static bool WithoutAr => false;
        public static string JoinCode => null;
#endif
    }
}
