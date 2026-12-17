using UnityEngine;
#if UNITY_IOS && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace Roomfire.Recording
{
    /// <summary>
    /// Hands a finished clip to the OS. iOS: UIActivityViewController (covers TikTok, Instagram,
    /// WhatsApp and Save Video when those apps are installed). Android: the clip is first published
    /// to Movies/ROOMFIRE through MediaStore, then shared as that content:// URI with ACTION_SEND.
    /// Dedicated per-app buttons arrive with the recap share screen (spec section 11).
    /// </summary>
    public static class ShareService
    {
        public static void Share(string path)
        {
#if UNITY_IOS && !UNITY_EDITOR
            RoomfireShare_Present(path);
#elif UNITY_ANDROID && !UNITY_EDITOR
            using var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity = unity.GetStatic<AndroidJavaObject>("currentActivity");
            using var cls = new AndroidJavaClass("com.pocketarcade.roomfire.RoomfireShare");
            cls.CallStatic("share", activity, path);
#else
            Debug.Log("[ROOMFIRE] Share: " + path);
#endif
        }

        public static void SaveToGallery(string path)
        {
#if UNITY_IOS && !UNITY_EDITOR
            RoomfireShare_SaveToPhotos(path);
#elif UNITY_ANDROID && !UNITY_EDITOR
            using var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity = unity.GetStatic<AndroidJavaObject>("currentActivity");
            using var cls = new AndroidJavaClass("com.pocketarcade.roomfire.RoomfireShare");
            cls.CallStatic("saveToGallery", activity, path);
#else
            Debug.Log("[ROOMFIRE] Save to gallery: " + path);
#endif
        }

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] private static extern void RoomfireShare_Present(string path);
        [DllImport("__Internal")] private static extern void RoomfireShare_SaveToPhotos(string path);
#endif
    }
}
