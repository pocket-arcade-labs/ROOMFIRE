using System;
using System.Collections;
using UnityEngine;
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Android;
#endif

namespace Roomfire.CameraRig
{
    /// <summary>
    /// Asks for camera access when the player first enters a camera mode (not at launch, so the
    /// safety notice and the reason come first). Reports granted / denied; on denial the caller
    /// offers OpenSettings().
    /// </summary>
    public static class CameraPermission
    {
        public static bool Granted
        {
            get
            {
#if UNITY_ANDROID && !UNITY_EDITOR
                return Permission.HasUserAuthorizedPermission(Permission.Camera);
#elif UNITY_IOS && !UNITY_EDITOR
                return Application.HasUserAuthorization(UserAuthorization.WebCam);
#else
                return true;
#endif
            }
        }

        public static IEnumerator Request(Action<bool> done)
        {
            if (Granted)
            {
                done(true);
                yield break;
            }
#if UNITY_ANDROID && !UNITY_EDITOR
            bool? result = null;
            var callbacks = new PermissionCallbacks();
            callbacks.PermissionGranted += _ => result = true;
            callbacks.PermissionDenied += _ => result = false;
            callbacks.PermissionDeniedAndDontAskAgain += _ => result = false;
            Permission.RequestUserPermission(Permission.Camera, callbacks);
            while (result == null) yield return null;
            done(result.Value);
#elif UNITY_IOS && !UNITY_EDITOR
            yield return Application.RequestUserAuthorization(UserAuthorization.WebCam);
            done(Granted);
#else
            done(true);
#endif
        }

        public static void OpenSettings()
        {
#if UNITY_IOS && !UNITY_EDITOR
            Application.OpenURL("app-settings:");
#elif UNITY_ANDROID && !UNITY_EDITOR
            using var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity = unity.GetStatic<AndroidJavaObject>("currentActivity");
            using var uriClass = new AndroidJavaClass("android.net.Uri");
            using var uri = uriClass.CallStatic<AndroidJavaObject>("fromParts", "package", Application.identifier, null);
            using var intent = new AndroidJavaObject("android.content.Intent",
                "android.settings.APPLICATION_DETAILS_SETTINGS", uri);
            activity.Call("startActivity", intent);
#endif
        }
    }
}
