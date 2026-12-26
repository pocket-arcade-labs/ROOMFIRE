using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Roomfire.Core;
using Roomfire.UI;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Roomfire.Tests.UiV2
{
    /// <summary>
    /// The in-match screens (Hud, MpHud, PveHud, ShareScreen) drawn from their layouts with values in them,
    /// at the two reference phones: no plate, button or label runs over another or off the panel, and each
    /// prints its picture to the log (hud_match_2340x1080.png, read with tools/ui/fetch_snapshots.py).
    /// </summary>
    [PrebuildSetup(typeof(UiV2SnapshotTests))] // the game's letters, also when this runs by itself
    public sealed class HudSnapshotTests
    {
        private static readonly string[] Sheets = { "UI/Tokens", "UI/Hud", "UI/MpHud", "UI/PveHud", "UI/ShareScreen", "UI/v2/Generated/HudFonts" };
        private RenderTexture _rt;
        private PanelSettings _panel;
        private GameObject _go;
        private VisualElement _root;

        private IEnumerator Open(Vector2Int size)
        {
            _rt = new RenderTexture(size.x, size.y, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            _rt.Create();
            _panel = UiV2TextTests.Panel(_rt);
            UiV2TextTests.Behind(_panel, new Color32(0xB9, 0xB2, 0xA6, 0xFF)); // a lit wall behind the match
            _go = new GameObject("HudSnapshotTests");
            var doc = _go.AddComponent<UIDocument>();
            doc.panelSettings = _panel;
            yield return null;
            _root = doc.rootVisualElement;
            foreach (var s in Sheets)
            {
                var sheet = Roomfire.UI.V2.RfTheme.Sheet(s);
                if (sheet != null) _root.styleSheets.Add(sheet);
                else Assert.AreEqual(Sheets[Sheets.Length - 1], s, "a style sheet is missing"); // only the generated one may be
            }
        }

        [TearDown]
        public void Close()
        {
            if (_go != null) Object.Destroy(_go);
            if (_panel != null) { _panel.targetTexture = null; Object.Destroy(_panel); }
            if (_rt != null) { _rt.Release(); Object.Destroy(_rt); }
        }

        private void Layer(string tree, Color? veil = null)
        {
            var asset = Resources.Load<VisualTreeAsset>(tree);
            Assert.IsNotNull(asset, tree);
            var layer = asset.Instantiate();
            layer.style.position = Position.Absolute;
            layer.style.left = layer.style.top = layer.style.right = layer.style.bottom = 0f;
            if (veil.HasValue) layer.style.backgroundColor = veil.Value;
            _root.Add(layer);
        }

        private void Set(string name, bool on = true) => Find(name).EnableInClassList("rf-hidden", !on);
        private void Text(string name, string text) => _root.Q<Label>(name).text = text;
        private void Fill(string name, float percent) => Find(name).style.width = Length.Percent(percent);

        private VisualElement Find(string name)
        {
            var e = _root.Q(name);
            Assert.IsNotNull(e, name);
            return e;
        }

        /// <summary>A player who is down, as HudController.SetOut and MpHud.ShowDead put it.</summary>
        private void Out()
        {
            Set("mp-dead");
            Find("hud").AddToClassList("rf-out");
            Find("mp").AddToClassList("rf-mp--out");
        }

        /// <summary>The scan of the room as PveHud puts it, over the buttons that stay.</summary>
        private void Scan(ScanStep step)
        {
            bool trouble = step > ScanStep.Walls;
            Layer("UI/Hud");
            Layer("UI/PveHud");
            Set("hud");
            Set("record", false);
            Find("hud").AddToClassList("rf-out");
            Text("mode-label", "DEFEND THE ROOM");
            Set("pve-top", false);
            Set("pve-scan");
            Text("pve-scan-text", RoomWords.Of(step));
            Find("pve-scan").EnableInClassList("rf-pve__scan--trouble", trouble);
            Find("pve-scan-start").SetEnabled(!trouble);
            if (trouble) return;
            Text("pve-scan-floor", "FLOOR 1 / 1");
            Find("pve-scan-floor").AddToClassList("rf-pve__check--done");
            Text("pve-scan-walls", "WALLS 1 / 2");
            Fill("pve-scan-fill", 67f);
        }

        private void Match()
        {
            Layer("UI/Hud");
            Layer("UI/MpHud");
            Set("hud");
            Set("record", false);
            Set("match-rec");
            Set("mp-match");
            Text("mode-label", "TEAM DEATHMATCH");
            Text("weapon-name", "TALLOW DMR");
            Find("mp-score-own").AddToClassList("rf-mp__score--ally");
            Find("mp-score-other").AddToClassList("rf-mp__score--enemy");
            Text("mp-score-own-value", "18");
            Text("mp-score-other-value", "24");
            Text("mp-clock", "06:42");
            Text("mp-feed-0", "NOA [TALLOW DMR] ITAI");
            Text("mp-feed-1", "\u05DE\u05D0\u05D9\u05D4 [WASP VK-9] DANA"); // a Hebrew name
            Text("mp-feed-2", "GAL CALLED ROOM SCAN");
            Find("mp-feed-0").AddToClassList("rf-mp__feed-line--mine");
        }

        private void Build(string id)
        {
            var veil = new Color(17f / 255f, 18f / 255f, 20f / 255f, 0.99f); // --rf-plate-strong
            switch (id)
            {
                case "match": Match(); break;
                case "count":
                    Match();
                    Set("mp-count");
                    Set("mp-objective");
                    Set("mp-feed", false);
                    Set("crosshair", false);
                    Text("mp-objective", "FIRST TEAM TO 30");
                    Text("mp-score-own-value", "0");
                    Text("mp-score-other-value", "0");
                    Text("mp-clock", "10:00");
                    break;
                case "objective":
                    Match();
                    foreach (var n in new[] { "mp-interact", "mp-objective", "mp-streak-1", "mp-overcharge", "mp-protected", "ammo-prompt" }) Set(n);
                    Text("mp-mode-tag", "S&D");
                    Text("mp-objective", "PLANT AT A OR B");
                    Text("ammo-prompt", "LOW AMMO");
                    Text("ammo-mag", "3");
                    Set("reload-bar");
                    Fill("reload-fill", 60f);
                    Text("mp-health", "22");
                    Fill("mp-health-fill", 22f);
                    Fill("mp-interact-fill", 45f);
                    Find("mp").AddToClassList("rf-mp--hurt");
                    Find("right-cluster").AddToClassList("rf-ammo-low");
                    // One site to the left, and the other, where the charge is, behind on the right.
                    Ways("mp-ways", new[] { 0.35f, 1f }, new Vector3(-2.5f, Goals.Height, 0.5f), new Vector3(1.5f, Goals.Height, -2f));
                    break;
                case "dead":
                    Match();
                    Out();
                    Text("mp-dead-by", "BY CHRISTOPHER \u00B7 TALLOW DMR \u00B7 4 M");
                    Text("mp-dead-hint", "WALK BACK TO YOUR BASE RING AND HOLD STILL");
                    Fill("mp-hold-fill", 60f);
                    Ways("mp-ways", new[] { 0.35f }, new Vector3(2f, Goals.Height, -2.5f)); // the ring is behind them
                    break;
                case "out":
                    Match();
                    Out();
                    Set("mp-dead-next");
                    Set("mp-hold-track", false);
                    Text("mode-label", "SEARCH AND DESTROY"); // the longest name beside REC
                    Text("mp-mode-tag", "S&D");
                    Text("mp-dead-title", "OUT THIS ROUND");
                    Text("mp-dead-by", "BY CHRISTOPHER \u00B7 TALLOW DMR \u00B7 4 M");
                    Text("mp-dead-hint", "WATCHING MAXIMILIAN \u00B7 64 HP \u00B7 CORVIN LQ-37");
                    break;
                case "marker":
                    Layer("UI/MpHud", Color.white);
                    Set("mp-marker");
                    Find("mp-marker-image").style.width = Find("mp-marker-image").style.height = 780f; // 5 cm on a 460 dpi phone, at most
                    Find("mp-marker-image").style.backgroundColor = Color.black;
                    break;
                case "code":
                    Layer("UI/MpHud", Color.white);
                    Set("mp-marker");
                    float high = _root.resolvedStyle.height, wide = _root.resolvedStyle.width;
                    // MpHud.LargestCode, on a screen that is lower than 5.5 cm; an unfolded phone is twice as high.
                    Find("mp-marker-image").style.width = Find("mp-marker-image").style.height = high * (wide * 9f >= high * 16f ? 0.94f : 0.45f);
                    Find("mp-marker-image").style.backgroundColor = Color.black;
                    Text("mp-marker-title", "SCAN TO JOIN");
                    Text("mp-marker-text", "In ROOMFIRE: Play with friends, then Join a room.");
                    break;
                case "cam": Layer("UI/Hud"); Set("hud"); break;
                case "pve":
                    Layer("UI/Hud");
                    Layer("UI/PveHud");
                    Set("hud");
                    Set("record", false);
                    Set("match-rec");
                    Text("mode-label", "DEFEND THE ROOM");
                    Text("pve-wave", "WAVE 7");
                    Text("pve-left", "4 LEFT");
                    Text("pve-score", "2340");
                    // Four drones: behind on the right, at the left, at the feet, and one in the picture that has no mark.
                    Ways("pve-ways", null, new Vector3(1.2f, 0.1f, -1.8f), new Vector3(-1.5f, 0.1f, 0.4f), new Vector3(0.1f, 0.1f, 0.7f), new Vector3(0f, 1.2f, 3f));
                    ((HitMarker)Find("pve-hitmarker")).Show(HitConfirmKind.Blocked, 0f);
                    break;
                case "pvenews":
                    Layer("UI/Hud");
                    Layer("UI/PveHud");
                    Set("hud");
                    Set("record", false);
                    Set("match-rec");
                    Text("mode-label", "DEFEND THE ROOM");
                    Text("pve-wave", "NEXT WAVE");
                    Text("pve-left", "5");
                    Text("pve-score", "1450");
                    Text("pve-news-name", "BREACHER");
                    Text("pve-news-text", "Its front is armoured. Get behind it.");
                    Find("pve-news").RemoveFromClassList("rf-pve__news--out");
                    break;
                case "pvescan": Scan(ScanStep.Walls); break;
                case "pvescandark": Scan(ScanStep.Dark); break;
                case "pveover":
                    Layer("UI/PveHud", veil);
                    Set("pve-top", false);
                    Set("pve-over");
                    Set("pve-over-record");
                    Text("pve-over-score", "2340");
                    Text("pve-over-xp", "+2440 XP   LEVEL 3   LEVEL UP");
                    Find("pve-over-xp-fill").style.width = Length.Percent(30f);
                    break;
                case "share":
                    Layer("UI/ShareScreen", veil);
                    Find("share-rendering").style.display = DisplayStyle.None;
                    Find("share-blur").AddToClassList("rf-share__option--on");
                    Text("share-note", "Check the preview: a face can be missed");
                    break;
                case "sharefive": // as most phones have it: one app less, and no full match kept
                    Layer("UI/ShareScreen", veil);
                    Find("share-rendering").style.display = DisplayStyle.None;
                    Find("share-tiktok").style.display = DisplayStyle.None;
                    Find("share-raw").style.display = DisplayStyle.None;
                    break;
            }
        }

        /// <summary>
        /// Marks for what the camera does not show, seen from chest height, looking north: how near each is, 0 to 1, or
        /// by its distance if <paramref name="near"/> is null.
        /// </summary>
        private void Ways(string layer, float[] near, params Vector3[] at)
        {
            var eye = new GameObject("Eye").AddComponent<Camera>();
            eye.enabled = false;
            eye.transform.position = new Vector3(0f, 1.35f, 0f);
            var ways = Find(layer) as WayMarks;
            Assert.IsNotNull(ways, "the marks for what is out of the picture are not in the layout");
            ways.Begin(eye);
            for (int i = 0; i < at.Length; i++) ways.Point(i, at[i], near != null ? near[i] : WayMark.Nearness(new Vector2(at[i].x, at[i].z).magnitude));
            ways.End(1f);
            Object.DestroyImmediate(eye.gameObject);
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator EveryInMatchScreenFits()
        {
            var defects = new List<string>();
            bool draws = SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null;
            var stack = Application.GetStackTraceLogType(LogType.Log);
            Application.SetStackTraceLogType(LogType.Log, StackTraceLogType.None);
            try
            {
                foreach (var size in UiV2SnapshotTests.Sizes.Concat(UiV2SnapshotTests.Shapes))
                {
                    yield return Open(size);
                    foreach (var id in new[] { "match", "count", "objective", "dead", "out", "marker", "code", "cam", "pve", "pvenews", "pvescan", "pvescandark", "pveover", "share", "sharefive" })
                    {
                        _root.Clear();
                        Build(id);
                        for (int i = 0; i < 8; i++) yield return null;
                        string file = "hud_" + id + "_" + size.x + "x" + size.y + ".png";
                        Audit(file, defects);
                        if (draws) Print(file, size);
                    }
                    Close();
                    yield return null;
                }
            }
            finally
            {
                Application.SetStackTraceLogType(LogType.Log, stack);
            }
            Assert.IsEmpty(defects, "in-match screens with defects:\n" + string.Join("\n", defects));
        }

        // The parts that own a place on the screen: none may touch another or leave the panel.
        private static readonly string[] Parts =
        {
            "status", "record", "btn-menu", "btn-reload", "weapon-name", "ammo", "btn-aim", "btn-fire", "mp-score-own", "mp-score-other", "mp-feed",
            "mp-count", "mp-objective", "mp-interact", "share-close", "share-options", "share-targets", "share-raw", "share-note", "mp-marker-image", "mp-marker-done", "pve-top", "pve-news-plate", "pve-scan-words", "pve-scan-start", "pve-again", "pve-recap", "pve-menu",
        };

        private void Audit(string file, List<string> defects)
        {
            var boxes = new List<(string Name, Rect Rect)>();
            foreach (var n in Parts) Take(n, _root.Q(n), boxes);
            Take("health", _root.Q(className: "rf-mp__health"), boxes);
            Take("dead card", _root.Q(className: "rf-mp__dead-card"), boxes);
            TakeIn("marker text", _root.Q(className: "rf-mp__marker-side"), boxes);
            TakeIn("rewards", _root.Q("mp-streaks"), boxes);
            var title = _root.Q<Label>("mp-dead-title");
            if (title != null && title.worldBound.width >= 1f)
            {
                float wide = title.MeasureTextSize(title.text, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).x;
                if (wide > title.contentRect.width + 1f) defects.Add(file + ": the card's title is " + wide.ToString("0") + " wide in " + title.contentRect.width.ToString("0"));
            }
            var more = _root.Q("share-more");
            if (more != null)
            {
                float off = Mathf.Abs(more.worldBound.xMax - _root.Q("share-options").worldBound.xMax);
                if (off > 1.5f) defects.Add(file + ": the last row of share buttons ends " + off.ToString("0") + " beside the column's edge");
            }
            var panel = _root.worldBound;
            for (int i = 0; i < boxes.Count; i++)
            {
                var a = boxes[i].Rect;
                if (a.xMin < -0.5f || a.yMin < -0.5f || a.xMax > panel.width + 0.5f || a.yMax > panel.height + 0.5f)
                    defects.Add(file + ": " + boxes[i].Name + " leaves the panel " + a);
                for (int k = i + 1; k < boxes.Count; k++)
                {
                    var b = boxes[k].Rect;
                    float w = Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.xMin, b.xMin), h = Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.yMin, b.yMin);
                    if (w > 1f && h > 1f) defects.Add(file + ": " + boxes[i].Name + " over " + boxes[k].Name + " by " + w.ToString("0") + "x" + h.ToString("0"));
                }
            }
        }

        private static void Take(string name, VisualElement e, List<(string, Rect)> boxes)
        {
            if (e == null || e.worldBound.width < 1f || e.worldBound.height < 1f) return;
            for (var p = e; p != null; p = p.parent)
                if (p.resolvedStyle.display == DisplayStyle.None || p.resolvedStyle.opacity < 0.01f) return;
            boxes.Add((name, e.worldBound));
        }

        /// <summary>One box round what shows in a strip as high as the screen, which itself takes no place.</summary>
        private static void TakeIn(string name, VisualElement strip, List<(string, Rect)> boxes)
        {
            if (strip == null) return;
            var parts = new List<(string, Rect Box)>();
            foreach (var e in strip.Children()) Take(name, e, parts);
            if (parts.Count == 0) return;
            var all = parts[0].Box;
            foreach (var (_, box) in parts)
                all = Rect.MinMaxRect(Mathf.Min(all.xMin, box.xMin), Mathf.Min(all.yMin, box.yMin), Mathf.Max(all.xMax, box.xMax), Mathf.Max(all.yMax, box.yMax));
            boxes.Add((name, all));
        }

        private void Print(string file, Vector2Int size)
        {
            var prev = RenderTexture.active;
            RenderTexture.active = _rt;
            var tex = new Texture2D(size.x, size.y, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, size.x, size.y), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            UiV2SnapshotTests.Print(file, tex.EncodeToPNG());
            Object.Destroy(tex);
        }
    }
}
