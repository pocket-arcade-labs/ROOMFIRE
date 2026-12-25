using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using Roomfire.UI.V2;
using UnityEngine;
using UnityEngine.Rendering;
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
    /// is caught. The 2340x1080 phone is also rendered at LARGE and LARGEST text, in RTL and in RTL at
    /// LARGE and LARGEST (gallery_lobby_2340x1080_xl_rtl.png), and the 1334x750 phone at LARGE, LARGEST
    /// and LARGEST in RTL, the tightest fits. At LARGE and LARGEST each page whose scroll views overflow is
    /// captured a second time scrolled to the end (gallery_modes_2340x1080_xl_end.png), so the rows below
    /// the fold, and the top edge at the end, are seen. Every capture is also checked, as uxml_preview's
    /// gate checks the preview: no item (card, seat, list row, stepper, toast, error card, AR plate) is cut
    /// by a scroll view's clip line or its RfScrollClip's top band (<see cref="CutItems"/>), no team header
    /// scrolls with its seats, a disabled control with a reason draws it, and no control overlaps a sibling
    /// control (<see cref="OverlappingControls"/>: Unity's lines run taller than the preview's, so a column
    /// the preview fits can overflow here and stack one button on the next). The end captures are also
    /// checked against the view at rest (<see cref="Ends"/>): a list with no MORE cue at rest does not move,
    /// and a list that hid content shows its end in the whole view. The test fails if any check
    /// does (after every PNG is printed), if the gallery can't load, renders nothing at all, or a page stops
    /// advancing frames (a watchdog, not the 15-minute timeout); without a graphics device it is inconclusive.
    /// </summary>
    public sealed class UiV2SnapshotTests : IPrebuildSetup
    {
        public const string Marker = "RFSNAP1";
        public const int ChunkChars = 8000;
        public static readonly Vector2Int[] Sizes = { new Vector2Int(2340, 1080), new Vector2Int(1334, 750) };
        /// <summary>The two ends of what screens are shaped like, in half the pixels: an unfolded phone and the longest one, 22:9, that folds in two.</summary>
        public static readonly Vector2Int[] Shapes = { new Vector2Int(1088, 906), new Vector2Int(1320, 540) };
        private static readonly Color Room = new Color32(0x17, 0x17, 0x18, 0xFF);
        /// <summary>Most realtime one page may take before the test gives up on the renderer.</summary>
        public const float PageWatchdogSeconds = 20f;

        /// <summary>Root-class variants (suffix, how to apply it).</summary>
        private static readonly (string Suffix, Action<VisualElement> Apply)[] Variants =
        {
            ("", _ => { }),
            ("_l", g => RfTheme.SetTextSize(g, Roomfire.Core.UiTextSize.Large)),
            ("_xl", g => RfTheme.SetTextSize(g, Roomfire.Core.UiTextSize.Largest)),
            ("_rtl", g => RfTheme.SetRtl(g, true)),
            ("_l_rtl", g => { RfTheme.SetTextSize(g, Roomfire.Core.UiTextSize.Large); RfTheme.SetRtl(g, true); }),
            ("_xl_rtl", g => { RfTheme.SetTextSize(g, Roomfire.Core.UiTextSize.Largest); RfTheme.SetRtl(g, true); }),
        };

        /// <summary>What is rendered: (size index, variant index, also scrolled to the end). Every variant
        /// on the wide phone; the default, LARGE, LARGEST and LARGEST in RTL on the small one; scrolled at
        /// LARGE and LARGEST (rows hide below the fold from LARGE on).</summary>
        private static readonly (int Size, int Variant, bool Scrolled)[] Plan =
        {
            (0, 0, false), (0, 1, true), (0, 2, true), (0, 3, false), (0, 4, false), (0, 5, true),
            (1, 0, false), (1, 1, true), (1, 2, true), (1, 5, false),
        };

        /// <summary>
        /// The builds' colour space (a bare project is Gamma, and see-through plates blend differently there), and the
        /// v2 font assets, if they are missing (reflection: the editor assembly is not referenced).
        /// </summary>
        public void Setup()
        {
#if UNITY_EDITOR
            UnityEditor.PlayerSettings.colorSpace = ColorSpace.Linear;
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
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                Assert.Inconclusive("no graphics device (-nographics): nothing to render");
            var tree = Resources.Load<VisualTreeAsset>("UI/v2/Gallery");
            Assert.IsNotNull(tree, "Resources/UI/v2/Gallery.uxml is missing");
            var stack = Application.GetStackTraceLogType(LogType.Log);
            Application.SetStackTraceLogType(LogType.Log, StackTraceLogType.None);
            var rendered = new List<string>();
            var defects = new List<string>();
            try
            {
                bool dumped = false;
                foreach (var (si, vi, scrolled) in Plan)
                {
                    var size = Sizes[si];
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
                            Check(page, file, defects);
                            if (!scrolled) continue;
                            var rest = RestStates(page);
                            if (!ScrollToEnd(page)) continue;
                            yield return shot.Settle(page.name);
                            png = shot.Capture(out blank);
                            file = file.Replace(".png", "_end.png");
                            Print(file, png);
                            if (!blank) rendered.Add(file);
                            Check(page, file, defects);
                            foreach (var d in Ends(page, rest)) defects.Add(file + ": " + d);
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
            Assert.IsEmpty(defects, "gallery captures with defects:\n" + string.Join("\n", defects));
        }

        /// <summary>The checks run on every capture; each defect is "file: what".</summary>
        public static void Check(VisualElement page, string file, List<string> defects)
        {
            foreach (var d in CutItems(page)) defects.Add(file + ": " + d);
            page.Query<RfTeamHeader>().ForEach(h =>
            {
                if (Shown(h) && h.GetFirstAncestorOfType<ScrollView>() != null)
                    defects.Add(file + ": a team header scrolls with its seats (it is pinned over them)");
            });
            foreach (var d in UnsaidReasons(page)) defects.Add(file + ": " + d);
            foreach (var d in OverlappingControls(page)) defects.Add(file + ": " + d);
        }

        /// <summary>Whether content waited below each scroll clip's view at rest (before the end capture).</summary>
        public static Dictionary<RfScrollClip, bool> RestStates(VisualElement page)
        {
            var rest = new Dictionary<RfScrollClip, bool>();
            page.Query<RfScrollClip>().ForEach(c => { if (c.Scroll != null && Shown(c.Scroll)) rest[c] = c.MoreBelow; });
            return rest;
        }

        /// <summary>
        /// The end captures: a list that showed all of it at rest (no MORE cue) moves at its end no further than
        /// its lowest item's or text's foot below the view (modes at 1334 x 750 LARGE had padded a whole row and
        /// scrolled the selected mode under the band into blank space, then moved 13 with every card in view, the
        /// foot of the cards' wrap taken for content), and a list that hid content at rest shows its end in the whole view, the band to the natural
        /// bottom, never in the rest view's clip with the cue's band left blank under it (the ends had shown one
        /// item fewer than fit and 200 to 600 units of blank).
        /// </summary>
        public static List<string> Ends(VisualElement page, Dictionary<RfScrollClip, bool> rest)
        {
            var found = new List<string>();
            foreach (var kv in rest)
            {
                var clip = kv.Key;
                var sv = clip.Scroll;
                if (sv == null || !Shown(sv)) continue;
                float off = sv.scrollOffset.y;
                if (!kv.Value)
                {
                    float allowed = Mathf.Max(0f, Foot(sv) - clip.Natural);
                    if (off > allowed + 1f || clip.TopShown)
                        found.Add($"{Name(sv)}: showed all of it at rest yet moved {off:0} at its end (its foot {allowed:0} below the view)"
                            + (clip.TopShown ? " under a top band" : ""));
                    continue;
                }
                if (!clip.HidesAtRest) continue;
                float scrollable = sv.contentContainer.layout.height - sv.contentViewport.layout.height;
                if (off < scrollable - 0.5f) continue;
                float view = sv.contentViewport.layout.height;
                if (!clip.AtEnd || clip.Raised > 0.5f || Mathf.Abs(view - clip.Natural) > 2f)
                    found.Add($"{Name(sv)}: its end keeps the rest clip ({view:0} of a {clip.Natural:0} view, {clip.Raised:0} blank under it)");
            }
            return found;
        }

        /// <summary>The lowest shown item's border box or text's foot in a scroll view's content, measured from the
        /// view's top at rest (not a wrap's own box, a trailing margin or the container's padding).</summary>
        public static float Foot(ScrollView sv)
        {
            var cc = sv.contentContainer;
            float top = cc.worldBound.yMin - cc.layout.yMin;
            float foot = 0f;
            cc.Query<VisualElement>().ForEach(e =>
            {
                if (e == cc) return;
                bool text = e is TextElement te && !string.IsNullOrEmpty(te.text);
                if (!text && !RfScrollClip.IsItem(e)) return;
                for (var p = e; p != null && p != cc; p = p.hierarchy.parent)
                {
                    var st = p.resolvedStyle;
                    if (st.display == DisplayStyle.None || st.visibility == Visibility.Hidden || st.opacity <= 0f) return;
                }
                foot = Mathf.Max(foot, e.worldBound.yMax - top);
            });
            return foot;
        }

        /// <summary>Controls (anything pressable) whose box overlaps a sibling control's box: two places to
        /// press in one spot, as when a column overflows and its last button lands on the one above.</summary>
        public static List<string> OverlappingControls(VisualElement page)
        {
            var found = new List<string>();
            page.Query<VisualElement>(className: "rf-pressable").ForEach(a =>
            {
                var p = a.hierarchy.parent;
                if (p == null || !Shown(a)) return;
                var ra = a.worldBound;
                for (int i = p.hierarchy.IndexOf(a) + 1; i < p.hierarchy.childCount; i++)
                {
                    var b = p.hierarchy[i];
                    if (!b.ClassListContains("rf-pressable") || !Shown(b)) continue;
                    var rb = b.worldBound;
                    float w = Mathf.Min(ra.xMax, rb.xMax) - Mathf.Max(ra.xMin, rb.xMin);
                    float h = Mathf.Min(ra.yMax, rb.yMax) - Mathf.Max(ra.yMin, rb.yMin);
                    if (w > 1f && h > 1f) found.Add($"{Name(a)} overlaps {Name(b)} ({w:0} x {h:0})");
                }
            });
            return found;
        }

        /// <summary>Texts drawn over a control, past the edge of their plate or past their own box, and words
        /// broken inside. A card too low for its words (the larger text sizes) shrinks the label's box and not
        /// its ink, so the boxes alone look fine. Where a text in a scroll view ends is left to <see cref="CutItems"/>.</summary>
        public static List<string> SpilledTexts(VisualElement page)
        {
            var found = new List<string>();
            var controls = new List<VisualElement>();
            page.Query<VisualElement>(className: "rf-pressable").ForEach(c => { if (Shown(c)) controls.Add(c); });
            page.Query<TextElement>().ForEach(t =>
            {
                if (string.IsNullOrEmpty(t.text) || !Shown(t) || t.contentRect.width < 1f) return;
                if (t.resolvedStyle.whiteSpace == WhiteSpace.Normal)
                    foreach (var word in t.text.Split(' ', '\u00A0', '\n'))
                    {
                        float wide = t.MeasureTextSize(word, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).x;
                        if (wide > t.contentRect.width + 1f) found.Add($"\"{word}\" is broken inside: {wide:0} wide in {t.contentRect.width:0}");
                    }
                if (t.GetFirstAncestorOfType<ScrollView>() != null) return;
                var ink = Ink(t);
                if (ink.height > t.contentRect.height + 8f) found.Add($"\"{t.text}\" needs {ink.height:0} and has {t.contentRect.height:0}");
                for (var p = t.hierarchy.parent; p != null && p != page; p = p.hierarchy.parent)
                {
                    if (!p.ClassListContains("rf-plate") && !p.ClassListContains("rf-notice") && !p.ClassListContains("rf-pressable")) continue;
                    float past = Mathf.Max(ink.yMax - p.worldBound.yMax, p.worldBound.yMin - ink.yMin);
                    if (past > 6f) found.Add($"\"{t.text}\" runs {past:0} past its {Name(p)}");
                    break;
                }
                foreach (var c in controls)
                {
                    if (c == t || c.FindCommonAncestor(t) == c) continue;
                    var r = c.worldBound;
                    float w = Mathf.Min(ink.xMax, r.xMax) - Mathf.Max(ink.xMin, r.xMin);
                    float h = Mathf.Min(ink.yMax, r.yMax) - Mathf.Max(ink.yMin, r.yMin);
                    if (w > 2f && h > 6f) found.Add($"\"{t.text}\" runs {h:0} into {Name(c)}");
                }
            });
            return found;
        }

        /// <summary>Where a text's lines are drawn: as tall as its words need at its width, wherever its box ends.</summary>
        private static Rect Ink(TextElement t)
        {
            var box = t.contentRect;
            // 1 wider: a box as wide as its text measures a hair short of it, and one line came back as two
            float h = t.MeasureTextSize(t.text, box.width + 1f, VisualElement.MeasureMode.Exactly, 0f, VisualElement.MeasureMode.Undefined).y;
            float y = box.y;
            switch (t.resolvedStyle.unityTextAlign)
            {
                case TextAnchor.MiddleLeft: case TextAnchor.MiddleCenter: case TextAnchor.MiddleRight: y = box.center.y - h * 0.5f; break;
                case TextAnchor.LowerLeft: case TextAnchor.LowerCenter: case TextAnchor.LowerRight: y = box.yMax - h; break;
            }
            return t.LocalToWorld(new Rect(box.x, y, box.width, h));
        }

        private static bool Shown(VisualElement e)
        {
            for (var p = e; p != null; p = p.hierarchy.parent)
                if (p.resolvedStyle.display == DisplayStyle.None) return false;
            return true;
        }

        /// <summary>
        /// Items cut by a scroll view's clip line or the top band its RfScrollClip draws while scrolled: an
        /// item in view is whole, shows at most 10 units of paint (the air under the band), or hides less
        /// than <see cref="RfScrollClip.MinHidden"/>. Its paint is its box when it has a plate (a background
        /// colour), else its ink (a list row's padding and hairline are blank). An item taller than the
        /// viewport less <see cref="RfScrollClip.CueBand"/> is cut on a line of its ink, by design.
        /// </summary>
        public static List<string> CutItems(VisualElement page)
        {
            var found = new List<string>();
            var clips = new Dictionary<ScrollView, RfScrollClip>();
            page.Query<RfScrollClip>().ForEach(c => { if (c.Scroll != null) clips[c.Scroll] = c; });
            page.Query<ScrollView>().ForEach(sv =>
            {
                if (!Shown(sv)) return;
                var vb = sv.contentViewport.worldBound;
                clips.TryGetValue(sv, out var clip);
                float top = vb.yMin + (clip != null && clip.TopShown ? RfScrollClip.TopBand : 0f);
                sv.contentContainer.Query<VisualElement>().ForEach(it =>
                {
                    if (!RfScrollClip.IsItem(it) || !Shown(it)) return;
                    for (var p = it.hierarchy.parent; p != null && p != sv.contentContainer; p = p.hierarchy.parent)
                        if (RfScrollClip.IsItem(p)) return;
                    var r = it.worldBound;
                    if (r.height > vb.height - RfScrollClip.CueBand + 0.5f) return;
                    float hidden = r.height - Mathf.Max(0f, Mathf.Min(r.yMax, vb.yMax) - Mathf.Max(r.yMin, top));
                    if (hidden < RfScrollClip.MinHidden) return;
                    float lo = float.PositiveInfinity, hi = float.NegativeInfinity;
                    if (it.resolvedStyle.backgroundColor.a > 0f) Extend(r, top, vb.yMax, ref lo, ref hi);
                    else
                        it.Query<VisualElement>().ForEach(e =>
                        {
                            if (e == it || !Shown(e)) return;
                            bool ink = e is TextElement te ? !string.IsNullOrEmpty(te.text) : e is RfIcon || Framed(e);
                            if (ink) Extend(e.worldBound, top, vb.yMax, ref lo, ref hi);
                        });
                    if (hi - lo > 10f)
                        found.Add($"{Name(it)} cut at the clip ({hi - lo:0} of its paint in view, {hidden:0} hidden)");
                });
            });
            return found;
        }

        private static readonly string[] Frames = { "rf-toggle", "rf-seg", "rf-field", "rf-slider", "rf-btn", "rf-ibtn", "rf-tag", "rf-plate" };

        private static bool Framed(VisualElement e)
        {
            foreach (var f in Frames) if (e.ClassListContains(f)) return true;
            return false;
        }

        private static void Extend(Rect r, float top, float bottom, ref float lo, ref float hi)
        {
            float a = Mathf.Max(r.yMin, top), b = Mathf.Min(r.yMax, bottom);
            if (b - a <= 0.5f) return;
            lo = Mathf.Min(lo, a);
            hi = Mathf.Max(hi, b);
        }

        private static string Name(VisualElement e)
        {
            string cls = null;
            foreach (var c in e.GetClasses()) if (c.StartsWith("rf-")) { cls = c; break; }
            var label = e.Q<Label>();
            return (cls ?? e.GetType().Name) + (label != null ? " \"" + label.text + "\"" : "");
        }

        /// <summary>Disabled controls with a reason that draw none: a standalone toggle, segmented control or
        /// slider has a reason line after it; in a list row, the row's description says it.</summary>
        public static List<string> UnsaidReasons(VisualElement page)
        {
            var found = new List<string>();
            void Look(VisualElement c, bool disabled, string reason)
            {
                if (!disabled || string.IsNullOrEmpty(reason) || !Shown(c)) return;
                var row = c.GetFirstAncestorOfType<RfListRow>();
                if (row != null)
                {
                    if (!row.ShowsReason) found.Add($"{Name(c)} in a list row: the row does not say \"{reason}\"");
                    return;
                }
                var p = c.hierarchy.parent;
                // A control alone on a plate has its line under the plate (RfReasonLine).
                if (p != null && p.ClassListContains("rf-plate") && p.hierarchy.parent != null && p.hierarchy.childCount == 1)
                {
                    c = p;
                    p = p.hierarchy.parent;
                }
                int at = p == null ? -1 : p.hierarchy.IndexOf(c) + 1;
                var line = at > 0 && at < p.hierarchy.childCount ? p.hierarchy[at] : null;
                var text = line != null && line.ClassListContains("rf-reason") && Shown(line) ? line.Q<Label>() : null;
                if (text == null || text.worldBound.height < 1f) found.Add($"{Name(c)} disabled without its reason \"{reason}\" drawn");
            }
            page.Query<RfToggle>().ForEach(t => Look(t, t.Disabled, t.DisabledReason));
            page.Query<RfSegmented>().ForEach(g => Look(g, g.Disabled, g.DisabledReason));
            page.Query<RfSlider>().ForEach(sl => Look(sl, sl.Disabled, sl.DisabledReason));
            return found;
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
                // the sRGB values a phone screen shows.
                _rt = new RenderTexture(_size.x, _size.y, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = "UiV2Snapshot" };
                _rt.Create();
                // The game's v2 panel (text settings, ICU data) when it was built; same maths otherwise.
                _panel = UiV2TextTests.Panel(_rt);
                UiV2TextTests.Behind(_panel, Room);

                _go = new GameObject("UiV2Snapshot");
                var doc = _go.AddComponent<UIDocument>();
                doc.panelSettings = _panel;
                doc.visualTreeAsset = _tree;
                yield return null;
                Gallery = doc.rootVisualElement.Q("rf-gallery");
                Assert.IsNotNull(Gallery, "Gallery.uxml has no rf-gallery root");
                // The generated font definitions go on the gallery root, below the sheets the UXML attaches
                // to the document root, so they take precedence exactly as RfTheme orders them in the game.
                var fonts = RfTheme.Sheet(RfTheme.GeneratedFonts);
                if (fonts != null) Gallery.styleSheets.Add(fonts);
                Gallery.Query(className: "rf-gal-page").ForEach(Pages.Add);
                yield return null;
                float panelHeight = doc.rootVisualElement.layout.height;
                float scale = panelHeight > 0f ? _size.y / panelHeight : 1f;
                string hair = RfTheme.HairlineClass(scale);
                foreach (var c in RfTheme.HairlineClasses)
                    Gallery.EnableInClassList(c, c == hair);
            }

            public IEnumerator Show(VisualElement page)
            {
                foreach (var p in Pages) p.EnableInClassList("rf-gal-page--hidden", p != page);
                return Settle(page.name);
            }

            /// <summary>Layout, then a repaint into the texture; the later frames also let dynamic font
            /// atlases settle. Plain frames, not WaitForEndOfFrame, which never comes back in some batch modes.</summary>
            public IEnumerator Settle(string name)
            {
                Gallery.MarkDirtyRepaint();
                float until = Time.realtimeSinceStartup + PageWatchdogSeconds;
                int start = Time.frameCount;
                while (Time.frameCount < start + 5)
                {
                    if (Time.realtimeSinceStartup > until)
                        Assert.Fail("UiV2SnapshotTests: " + name + " did not render within " + PageWatchdogSeconds + " s");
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

        /// <summary>Scrolls every shown scroll view on the page whose content runs past its viewport to the
        /// end; false if none does (nothing below the fold, no second capture).</summary>
        public static bool ScrollToEnd(VisualElement page)
        {
            bool moved = false;
            page.Query<ScrollView>().ForEach(sv =>
            {
                if (sv.resolvedStyle.display == DisplayStyle.None) return;
                float end = sv.contentContainer.layout.height - sv.contentViewport.layout.height;
                if (float.IsNaN(end) || end < 1f) return;
                sv.scrollOffset = new Vector2(sv.scrollOffset.x, end);
                moved = true;
            });
            return moved;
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
