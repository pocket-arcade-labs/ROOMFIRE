using System;
using UnityEngine;

namespace Roomfire.Recording
{
    /// <summary>How much room the phone has where the videos are written.</summary>
    public static class PhoneStorage
    {
        /// <summary>Set by tests, which have no phone.</summary>
        public static Func<long> Stand;

        /// <summary>
        /// Free bytes; negative while that is not known, as in the editor. An iPhone counts beside the game: it says what it
        /// found the last time it was asked, and counts anew.
        /// </summary>
        public static long Free
        {
            get
            {
                if (Stand != null) return Stand();
#if UNITY_IOS && !UNITY_EDITOR
                return RoomfireDevice_FreeBytes();
#elif UNITY_ANDROID && !UNITY_EDITOR
                try
                {
                    if (_folder == null) _folder = new AndroidJavaObject("android.os.StatFs", Application.temporaryCachePath);
                    else _folder.Call("restat", Application.temporaryCachePath);
                    return _folder.Call<long>("getAvailableBytes");
                }
                catch (AndroidJavaException e)
                {
                    Debug.LogWarning("[ROOMFIRE] The phone does not say how much storage is free: " + e.Message);
                    return -1;
                }
#else
                return -1;
#endif
            }
        }

#if UNITY_IOS && !UNITY_EDITOR
        [System.Runtime.InteropServices.DllImport("__Internal")] private static extern long RoomfireDevice_FreeBytes();
#elif UNITY_ANDROID && !UNITY_EDITOR
        private static AndroidJavaObject _folder;
#endif
    }
}
