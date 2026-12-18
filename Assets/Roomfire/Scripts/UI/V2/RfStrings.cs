using Roomfire.Core;
using UnityEngine;

namespace Roomfire.UI.V2
{
    /// <summary>
    /// The UI string table in use: Resources/UI/v2/Strings/&lt;language&gt;.txt over the English table
    /// (UiStringTable). English is the only language in v1; Use("he") loads Hebrew with English
    /// under it, and the caller sets the .rtl root class from <see cref="RightToLeft"/>
    /// (RfTheme.SetRtl).
    /// </summary>
    public static class RfStrings
    {
        public const string ResourcesDir = "UI/v2/Strings/";
        private static UiStringTable _english, _current;

        public static UiStringTable Current => _current ?? (_current = English);
        public static bool RightToLeft => Current.RightToLeft;

        private static UiStringTable English => _english ?? (_english = Load(UiLanguage.English, null));

        /// <summary>Switches language; a missing table leaves English.</summary>
        public static void Use(string language)
        {
            _current = string.IsNullOrEmpty(language) || language == UiLanguage.English ? English : Load(language, English);
        }

        public static string Get(string key) => Current.Get(key);
        public static string Format(string key, params object[] args) => Current.Format(key, args);
        /// <summary>A count with the language's plural rule: looks up key + ".one", ".two" or ".other".</summary>
        public static string Plural(string key, int n, params object[] more) => Current.Plural(key, n, more);

        private static UiStringTable Load(string language, UiStringTable fallback)
        {
            var asset = Resources.Load<TextAsset>(ResourcesDir + language);
            if (asset == null)
            {
                Debug.LogWarning("RfStrings: no string table " + ResourcesDir + language);
                return fallback ?? UiStringTable.Parse(language, "", null);
            }
            var problems = new System.Collections.Generic.List<string>();
            var table = UiStringTable.Parse(language, asset.text, fallback, problems);
            foreach (var p in problems) Debug.LogWarning("RfStrings " + language + ": " + p);
            return table;
        }
    }
}
