using System;
using System.Globalization;
using Roomfire.CameraRig;
using UnityEngine;
using UnityEngine.Scripting;

namespace Roomfire
{
    /// <summary>
    /// The game in a browser (DECISIONS 168): what the page round it (tools/web) says to it, with
    /// <c>game.SendMessage("BrowserPage", ...)</c>. There is no AR there, so the modes that need nothing else
    /// are played in a photographed room (<see cref="PhotoRoom"/>), or in the player's own where the page may read the
    /// phone's camera (<see cref="PageCamera"/>).
    /// </summary>
    public sealed class BrowserPage : MonoBehaviour
    {
        /// <summary>The page finds the object by this name.</summary>
        public const string ObjectName = "BrowserPage";

        public static bool Is => Application.platform == RuntimePlatform.WebGLPlayer;

        private ArRig _rig;
        private Action<bool> _camera;
        private bool _there;
        private float _nextLook;

        /// <param name="camera">Is told when the page has got the phone's camera, and when it has lost it.</param>
        public static void Create(ArRig rig, Action<bool> camera)
        {
            // On its own at the top of the scene, where a page's messages are sure to find it.
            var go = new GameObject(ObjectName);
            DontDestroyOnLoad(go);
            var page = go.AddComponent<BrowserPage>();
            page._rig = rig;
            page._camera = camera;
        }

        // Asked and not told: at the start the page cannot know when somebody listens.
        private void Update()
        {
            if (Time.unscaledTime < _nextLook) return;
            _nextLook = Time.unscaledTime + 0.5f;
            if (PageCamera.There == _there) return;
            _there = !_there;
            _camera(_there);
        }

        /// <summary>How the phone is held, "x y z w" in the game's axes, as often as its sensors say; nothing: turned by finger alone.</summary>
        [Preserve]
        public void Hold(string turn)
        {
            if (_rig == null || _rig.Look == null) return;
            var parts = (turn ?? "").Split(' ');
            var n = new float[4];
            bool whole = parts.Length == 4;
            for (int i = 0; i < 4 && whole; i++)
                whole = float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out n[i]) && Mathf.Abs(n[i]) <= 1.01f;
            _rig.Look.Hold(whole ? new Quaternion(n[0], n[1], n[2], n[3]).normalized : (Quaternion?)null);
        }
    }
}
