using UnityEngine;
#if UNITY_IOS && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace Roomfire.Recording
{
    public enum ShareTarget { System, Save, TikTok, InstagramReels, InstagramStories, WhatsApp }

    /// <summary>What became of a video on its way to the gallery (the native sides use these numbers).</summary>
    public enum SaveState { None = 0, Working = 1, Saved = 2, NotAllowed = 3, Failed = 4 }

    /// <summary>
    /// App ids the share targets need (Meta app id for Instagram Stories, TikTok client key for the
    /// Share Kit). They are written at build time from GitHub Secrets into Resources/Generated/ShareIds
    /// (git-ignored) by CiBuild, and are empty in local builds: the matching buttons then fall back.
    /// </summary>
    public static class ShareIds
    {
        private static bool _loaded;
        private static string _meta = "", _tiktok = "";

        public static string MetaAppId { get { Load(); return _meta; } }
        public static string TikTokClientKey { get { Load(); return _tiktok; } }

        private static void Load()
        {
            if (_loaded) return;
            _loaded = true;
            var asset = Resources.Load<TextAsset>("Generated/ShareIds");
            if (asset == null) return;
            foreach (var raw in asset.text.Split('\n'))
            {
                var line = raw.Trim();
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                var key = line.Substring(0, eq);
                var value = line.Substring(eq + 1);
                if (key == "meta_app_id") _meta = value;
                else if (key == "tiktok_client_key") _tiktok = value;
            }
        }
    }

    /// <summary>
    /// Hands a finished video to the OS or straight to an app. iOS: UIActivityViewController, Photos,
    /// Instagram's Stories pasteboard flow and its library composer for Reels. Android: the clip is
    /// published to Movies/ROOMFIRE through MediaStore, then sent to the target package (or the chooser).
    /// </summary>
    public static class ShareService
    {
        public static string Key(ShareTarget t)
        {
            switch (t)
            {
                case ShareTarget.TikTok: return "tiktok";
                case ShareTarget.InstagramReels: return "instagram_reels";
                case ShareTarget.InstagramStories: return "instagram_stories";
                case ShareTarget.WhatsApp: return "whatsapp";
                case ShareTarget.Save: return "save";
                default: return "system";
            }
        }

        /// <summary>Whether a direct button makes sense (the app is installed and configured).</summary>
        public static bool IsAvailable(ShareTarget t)
        {
            if (t == ShareTarget.System || t == ShareTarget.Save) return true;
            if (t == ShareTarget.InstagramStories && string.IsNullOrEmpty(ShareIds.MetaAppId)) return false;
#if UNITY_IOS && !UNITY_EDITOR
            return RoomfireShare_IsAvailable(Key(t)) != 0;
#elif UNITY_ANDROID && !UNITY_EDITOR
            using var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity = unity.GetStatic<AndroidJavaObject>("currentActivity");
            using var cls = new AndroidJavaClass("com.pocketarcade.roomfire.RoomfireShare");
            return cls.CallStatic<bool>("isAvailable", activity, Key(t));
#else
            return true;
#endif
        }

        public static void Share(string path, ShareTarget target)
        {
            switch (target)
            {
                case ShareTarget.System: Share(path); return;
                case ShareTarget.Save: SaveToGallery(path); return;
            }
#if UNITY_IOS && !UNITY_EDITOR
            RoomfireShare_To(path, Key(target), ShareIds.MetaAppId);
#elif UNITY_ANDROID && !UNITY_EDITOR
            using var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity = unity.GetStatic<AndroidJavaObject>("currentActivity");
            using var cls = new AndroidJavaClass("com.pocketarcade.roomfire.RoomfireShare");
            cls.CallStatic("shareTo", activity, path, Key(target), ShareIds.MetaAppId);
#else
            Debug.Log($"[ROOMFIRE] Share to {target}: {path}");
#endif
        }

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

        /// <summary>
        /// Shares a document such as the telemetry JSON (DECISIONS 99). iOS: the share sheet with the file
        /// (Mail, Files, AirDrop). Android: saved to Download/ROOMFIRE, then the system chooser.
        /// </summary>
        public static void ShareDocument(string path, string mime)
        {
#if UNITY_IOS && !UNITY_EDITOR
            RoomfireShare_Present(path);
#elif UNITY_ANDROID && !UNITY_EDITOR
            using var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity = unity.GetStatic<AndroidJavaObject>("currentActivity");
            using var cls = new AndroidJavaClass("com.pocketarcade.roomfire.RoomfireShare");
            cls.CallStatic("shareDocument", activity, path, mime);
#else
            Debug.Log("[ROOMFIRE] Share document (" + mime + "): " + path);
#endif
        }

        /// <summary>What became of the last video given to <see cref="SaveToGallery"/>, or to an app, which on Android goes through the gallery.</summary>
        public static SaveState Saving
        {
            get
            {
#if UNITY_IOS && !UNITY_EDITOR
                return (SaveState)RoomfireShare_SaveState();
#elif UNITY_ANDROID && !UNITY_EDITOR
                using var cls = new AndroidJavaClass("com.pocketarcade.roomfire.RoomfireShare");
                return (SaveState)cls.CallStatic<int>("saveState");
#else
                return SaveState.Saved;
#endif
            }
        }

        /// <summary>Starts to save a video; <see cref="Saving"/> tells how it went.</summary>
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
        [DllImport("__Internal")] private static extern int RoomfireShare_SaveState();
        [DllImport("__Internal")] private static extern int RoomfireShare_IsAvailable(string target);
        [DllImport("__Internal")] private static extern void RoomfireShare_To(string path, string target, string metaAppId);
#endif
    }
}
