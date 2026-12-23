using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using UnityEditor.Android;
using UnityEngine;

namespace Roomfire.EditorTools
{
    /// <summary>
    /// Android closes an app's screen and opens it anew when a setting of the phone changes that the app does not say it
    /// takes itself, and with that a Unity game is over. Unity names the old settings (turning, size, language, night
    /// mode). These came later: the phone's own colours, which follow its wallpaper, bold text, the screen's colour mode
    /// and the form of address (DECISIONS 178).
    /// </summary>
    public sealed class AndroidSettingChanges : IPostGenerateGradleAndroidProject
    {
        private const string Android = "http://schemas.android.com/apk/res/android";
        private static readonly string[] Later = { "assetsPaths", "fontWeightAdjustment", "colorMode", "grammaticalGender" };

        public int callbackOrder => 100;

        public void OnPostGenerateGradleAndroidProject(string path)
        {
            string file = Path.Combine(path, "src", "main", "AndroidManifest.xml");
            var manifest = new XmlDocument();
            manifest.Load(file);
            int found = 0;
            foreach (XmlElement activity in manifest.GetElementsByTagName("activity"))
            {
                string now = activity.GetAttribute("configChanges", Android);
                if (now.Length == 0) continue;
                activity.SetAttribute("configChanges", Android, With(now));
                Debug.Log("[ROOMFIRE] " + activity.GetAttribute("name", Android) + " takes these changes itself: " + With(now));
                found++;
            }
            if (found == 0) throw new UnityEditor.Build.BuildFailedException("no activity in " + file + " names the changes it takes itself");
            manifest.Save(file);
        }

        /// <summary>What it takes itself already, and the later ones.</summary>
        public static string With(string now) => string.Join("|", ((IEnumerable<string>)now.Split('|')).Union(Later));
    }
}
