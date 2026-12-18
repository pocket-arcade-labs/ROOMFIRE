using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using Roomfire.UI.V2;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Roomfire.Tests.UiV2
{
    /// <summary>
    /// The real-render half of the UI v2 review loop. Renders every page of Resources/UI/v2/Gallery.uxml
    /// with UI Toolkit into a RenderTexture at the two reference phones (2340x1080 and 1334x750, the same
    /// panel maths as the game: 1920x1080 reference, match 0.5), and prints each PNG as base64 to the
    /// player log in chunks between unique markers, plus one tree dump in the uxml_preview format.
    /// CI keeps the log in the job output; tools/ui/fetch_snapshots.py decodes it:
    ///
    ///   RFSNAP1 BEGIN gallery_lobby_2340x1080.png 123456 81234
    ///   RFSNAP1 0001 iVBORw0KGgo...   (8000 base64 characters per line)
    ///   RFSNAP1 END gallery_lobby_2340x1080.png
    ///
    /// The numbers after the file name are the base64 length and the PNG byte count, so a truncated log
    /// is caught. The 2340x1080 phone is also rendered at LARGE and LARGEST text and in RTL
    /// (gallery_lobby_2340x1080_xl.png). The test fails only if the gallery can't load, renders nothing
    /// at all, or a page stops advancing frames (a watchdog, not the 15-minute timeout).
    /// </summary>
    public sealed class UiV2SnapshotTests : IPrebuildSetup
    {
        public const string Marker = "RFSNAP1";
        public const int ChunkChars = 8000;
        public static readonly Vector2Int[] Sizes = { new Vector2Int(2340, 1080), new Vector2Int(1334, 750) };
        private static readonly Color Room = new Color32(0x17, 0x17, 0x18, 0xFF);
        /// <summary>Most realtime one page may take before the test gives up on the renderer.</summary>
        public const float PageWatchdogSeconds = 20f;

        /// <summary>Root-class variants rendered at the first size only (suffix, how to apply it).</summary>
        private static readonly (string Suffix, Action<VisualElement> Apply)[] Variants =
        {
            ("", _ => { }),
            ("_l", g => RfTheme.SetTextSize(g, Roomfire.Core.UiTextSize.Large)),
            ("_xl", g => RfTheme.SetTextSize(g, Roomfire.Core.UiTextSize.Largest)),
            ("_rtl", g => RfTheme.SetRtl(g, true)),
        };

        /// <summary>Builds the v2 font assets in the editor first, if they are missing (reflection: the editor assembly is not referenced).</summary>
        public void Setup()
        {
#if UNITY_EDITOR
            var t = Type.GetType("Roomfire.EditorTools.UiV2FontSetup, Roomfire.Editor");
            var build = t?.GetMethod("Build", new[] { typeof(bool) });
            if (build == null) { Debug.LogWarning("UiV2SnapshotTests: UiV2FontSetup not found; rendering from the TTFs."); return; }
            try { build.Invoke(null, new object[] { false }); }
            catch (Exception e) { Debug.LogWarning("UiV2SnapshotTests: font assets not built (" + (e.InnerException ?? e).Message + "); rendering from the TTFs."); }
#endif
        }

        [UnityTest, Timeout(900000)]
        public IEnumerator GalleryPagesRenderToTheLog()
        {
            var tree = Resources.Load<VisualTreeAsset>("UI/v2/Gallery");
            Assert.IsNotNull(tree, "Resources/UI/v2/Gallery.uxml is missing");
            var stack = Application.GetStackTraceLogType(LogType.Log);
            Application.SetStackTraceLogType(LogType.Log, StackTraceLogType.None);
            var rendered = new List<string>();
            try
            {
                bool dumped = false;
                for (int si = 0; si < Sizes.Length; si++)
                {
                    var size = Sizes[si];
                    int variants = si == 0 ? Variants.Length : 1;
                    for (int vi = 0; vi < variants; vi++)
                    {
                        var shot = new Shot(size, tree);
                        yield return shot.Open();
                        Variants[vi].Apply(shot.Gallery);
                        if (!dumped)
                        {
                            Print("gallery_tree.txt", Encoding.UTF8.GetBytes(Dump(shot.Gallery)));
                            dumped = true;
                        }
                        foreach (var page in shot.Pages)
                        {
                            yield return shot.Show(page);
                            var png = shot.Capture(out bool blank);
                            string file = "gallery_" + page.name.Replace("page-", "") + "_" + size.x + "x" + size.y + Variants[vi].Suffix + ".png";
                            Print(file, png);
                            if (!blank) rendered.Add(file);
                        }
                        shot.Close();
                    }
                }
            }
            finally
            {
                Application.SetStackTraceLogType(LogType.Log, stack);
            }
            Debug.Log(Marker + " DONE " + rendered.Count + " rendered");
            Assert.IsNotEmpty(rendered, "every gallery page came out as the clear colour: UI Toolkit drew nothing");
        }

        /// <summary>One panel rendering into a RenderTexture of the phone's size.</summary>
        private sealed class Shot
        {
            private readonly Vector2Int _size;
            private readonly VisualTreeAsset _tree;
            private RenderTexture _rt;
            private PanelSettings _panel;
            private GameObject _go;

            public VisualElement Gallery { get; private set; }
            public List<VisualElement> Pages { get; } = new List<VisualElement>();

            public Shot(Vector2Int size, VisualTreeAsset tree)
            {
                _size = size;
                _tree = tree;
            }

            public IEnumerator Open()
            {
                // sRGB target: in a linear project the hardware encodes on write, so the bytes read back are
                // the sRGB values a phone screen shows; in gamma the flag is ignored.
                _rt = new RenderTexture(_size.x, _size.y, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = "UiV2Snapshot" };
                _rt.Create();
                _panel = ScriptableObject.CreateInstance<PanelSettings>();
                _panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                _panel.referenceResolution = new Vector2Int(1920, 1080);
                _panel.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
                _panel.match = 0.5f;
                _panel.themeStyleSheet = Resources.Load<ThemeStyleSheet>("UI/RoomfireTheme");
                var text = Resources.Load<PanelTextSettings>("UI/v2/Generated/RfPanelText");
                if (text != null) _panel.textSettings = text;
                _panel.targetTexture = _rt;
                _panel.clearColor = true;
                _panel.colorClearValue = Room;

                _go = new GameObject("UiV2Snapshot");
                var doc = _go.AddComponent<UIDocument>();
                doc.panelSettings = _panel;
                doc.visualTreeAsset = _tree;
                yield return null;
                Gallery = doc.rootVisualElement.Q("rf-gallery");
                Assert.IsNotNull(Gallery, "Gallery.uxml has no rf-gallery root");
                // The generated font definitions go on the gallery root, below the sheets the UXML attaches
                // to the document root, so they take precedence exactly as RfTheme orders them in the game.
                var fonts = Resources.Load<StyleSheet>(RfTheme.GeneratedFonts);
                if (fonts != null) Gallery.styleSheets.Add(fonts);
                Gallery.Query(className: "rf-gal-page").ForEach(Pages.Add);
                yield return null;
                float panelHeight = doc.rootVisualElement.layout.height;
                float scale = panelHeight > 0f ? _size.y / panelHeight : 1f;
                string hair = RfTheme.HairlineClass(scale);
                foreach (var c in new[] { "rf-dpr--s", "rf-dpr--m", "rf-dpr--l" })
                    Gallery.EnableInClassList(c, c == hair);
            }

            public IEnumerator Show(VisualElement page)
            {
                foreach (var p in Pages) p.EnableInClassList("rf-gal-page--hidden", p != page);
                Gallery.MarkDirtyRepaint();
                // Layout, then a repaint into the texture; the later frames also let dynamic font atlases
                // settle. Plain frames, not WaitForEndOfFrame, which never comes back in some batch modes.
                float until = Time.realtimeSinceStartup + PageWatchdogSeconds;
                int start = Time.frameCount;
                while (Time.frameCount < start + 5)
                {
                    if (Time.realtimeSinceStartup > until)
                        Assert.Fail("UiV2SnapshotTests: " + page.name + " did not render within " + PageWatchdogSeconds + " s");
                    yield return null;
                }
            }

            public byte[] Capture(out bool blank)
            {
                var prev = RenderTexture.active;
                RenderTexture.active = _rt;
                var tex = new Texture2D(_size.x, _size.y, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, _size.x, _size.y), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;
                blank = IsBlank(tex);
                var png = tex.EncodeToPNG();
                Object.Destroy(tex);
                return png;
            }

            private static bool IsBlank(Texture2D tex)
            {
                var px = tex.GetPixels32();
                var first = px[0];
                for (int k = 0; k < px.Length; k += 97)
                {
                    var p = px[k];
                    if (Math.Abs(p.r - first.r) > 2 || Math.Abs(p.g - first.g) > 2 || Math.Abs(p.b - first.b) > 2) return false;
                }
                return true;
            }

            public void Close()
            {
                Object.Destroy(_go);
                _panel.targetTexture = null;
                Object.Destroy(_panel);
                _rt.Release();
                Object.Destroy(_rt);
            }
        }

        /// <summary>Prints a file to the log as base64 lines between BEGIN and END markers.</summary>
        public static void Print(string file, byte[] data)
        {
            string b64 = Convert.ToBase64String(data);
            Debug.Log(Marker + " BEGIN " + file + " " + b64.Length + " " + data.Length);
            int n = 0;
            for (int at = 0; at < b64.Length; at += ChunkChars)
                Debug.Log(Marker + " " + (++n).ToString("D4") + " " + b64.Substring(at, Math.Min(ChunkChars, b64.Length - at)));
            Debug.Log(Marker + " END " + file);
        }

        /// <summary>
        /// The element tree in tools/ui/uxml_preview.py --dump-tree format: type and classes, " [hidden]"
        /// for an inline display:none, a label's text in JSON quotes; a TextField's insides are skipped.
        /// </summary>
        public static string Dump(VisualElement root)
        {
            var sb = new StringBuilder();
            DumpInto(root, 0, sb);
            return sb.ToString();
        }

        private static void DumpInto(VisualElement e, int depth, StringBuilder sb)
        {
            sb.Append(' ', depth * 2).Append(e.GetType().Name);
            foreach (var c in e.GetClasses()) sb.Append('.').Append(c);
            if (e.style.display.keyword == StyleKeyword.Undefined && e.style.display.value == DisplayStyle.None) sb.Append(" [hidden]");
            if (e is TextElement te && !string.IsNullOrEmpty(te.text)) sb.Append(' ').Append(Json(te.text));
            sb.Append('\n');
            if (e is TextField) return;
            foreach (var child in e.Children()) DumpInto(child, depth + 1, sb);
        }

        private static string Json(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    default:
                        if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.Append('"').ToString();
        }
    }
}
