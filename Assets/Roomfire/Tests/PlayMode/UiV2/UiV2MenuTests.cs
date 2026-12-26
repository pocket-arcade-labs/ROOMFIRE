using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Roomfire.Core;
using Roomfire.UI.V2;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Roomfire.Tests.UiV2
{
    /// <summary>
    /// The game's menu screens (RfMenu) as the game shows them: each opens, draws its state, is laid out
    /// without cut or overlapping controls at the two reference phones, and prints its picture to the log
    /// (menu_home_2340x1080.png, read with tools/ui/fetch_snapshots.py). Back on the screens the game's
    /// flow owns asks the game and moves nothing by itself.
    /// </summary>
    [PrebuildSetup(typeof(UiV2SnapshotTests))] // the game's letters, also when this runs by itself
    public sealed class UiV2MenuTests
    {
        private RenderTexture _rt;
        private PanelSettings _panel;
        private GameObject _go;
        private RfMenu _menu;

        /// <summary>The strip beside the camera hole of a Pixel 6 on its side, in pixels of <see cref="UiV2SnapshotTests.Sizes"/>[0].</summary>
        private const int Hole = 118;

        private IEnumerator Open(Vector2Int size, int hole = 0)
        {
            _rt = new RenderTexture(size.x, size.y, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            _rt.Create();
            _panel = UiV2TextTests.Panel(_rt);
            UiV2TextTests.Behind(_panel, new Color32(0x3A, 0x38, 0x35, 0xFF)); // a lit room behind the menus
            _go = new GameObject("UiV2MenuTests");
            var doc = _go.AddComponent<UIDocument>();
            doc.panelSettings = _panel;
            yield return null;
            _menu = new RfMenu(doc.rootVisualElement);
            float strip = Screen.width * (float)hole / size.x;
            if (hole > 0) _menu.Shell.SafeArea = new Rect(strip, 0f, Screen.width - strip, Screen.height);
            Fill(_menu.State);
        }

        private static void Fill(RfMenuState s)
        {
            s.PlayerName = "Noa";
            s.Level = 12;
            s.LevelProgress = 0.4f;
            s.BestWave = 9;
            s.IsHost = true;
            s.RoomCode = "K7Q2";
            s.RoomNote = "8 in the room. Everyone scans the sync code once.";
            s.JoinQr = Texture2D.grayTexture;
            s.ScanTitle = "POINT AT THE HOST'S SCREEN"; // the longest of what a scan says
            s.ScanText = "Ask the host to tap SHOW SYNC CODE. Stand beside the host, and hold your phone about 30 cm from it until it locks.";
            s.BaseTitle = RfStrings.Get("bases.own");
            s.BaseText = RfStrings.Get("bases.text");
            s.ResultTitle = "VICTORY";
            s.ResultMvp = "NOA";
            s.ResultXp = "+1240 XP   LEVEL 12";
            s.HasRecap = true;
            s.PauseNote = "The match keeps running while this is open.";
            s.FullMatch = true;
            s.ReanchorLabel = "SHOW SYNC CODE";
            s.PauseJoinCode = true;
            s.LeaveTitle = "LEAVE THE MATCH?";
            s.LeaveText = "You leave the room. The match goes on without you.";
            string[] names = { "Noa", "Itai", "Yoav", "Dana", "Maya", "Gal", "Christopher", "Maximilian" };
            for (int i = 0; i < names.Length; i++)
                s.Players.Add(new RfMenuPlayer
                {
                    Name = names[i], Team = i % 2 == 0 ? Team.Alpha : Team.Bravo, IsLocal = i == 0, IsHost = i == 0,
                    Kills = 14 - i, Deaths = 4 + i, Score = 1500 - i * 130,
                });
        }

        [TearDown]
        public void Close()
        {
            if (_go != null) Object.Destroy(_go);
            if (_panel != null) { _panel.targetTexture = null; Object.Destroy(_panel); }
            if (_rt != null) { _rt.Release(); Object.Destroy(_rt); }
        }

        private static IEnumerator Settle()
        {
            // past the screen change (motion and input lock), then a few drawn frames; one slow frame is not the whole wait
            for (float left = 0.7f; left > 0f; left -= Mathf.Min(Time.unscaledDeltaTime, 0.05f)) yield return null;
            for (int i = 0; i < 5; i++) yield return null;
        }

        [UnityTest, Timeout(2400000)] // two minutes, but Vulkan on a processor draws a screen in half a second
        public IEnumerator EveryScreenOpensAndFits()
        {
            string[] flow = { RfMenu.Safety, RfMenu.Home, RfMenu.Friends, RfMenu.Scan, RfMenu.Lobby, RfMenu.Bases, RfMenu.Pause, RfMenu.Results };
            var defects = new List<string>();
            bool draws = SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null;
            var stack = Application.GetStackTraceLogType(LogType.Log);
            Application.SetStackTraceLogType(LogType.Log, StackTraceLogType.None);
            try
            {
                foreach (var (size, text, hole, at) in new[]
                {
                    (UiV2SnapshotTests.Sizes[0], UiTextSize.Default, 0, ""), (UiV2SnapshotTests.Sizes[0], UiTextSize.Largest, 0, "_xl"),
                    (UiV2SnapshotTests.Sizes[1], UiTextSize.Default, 0, ""), (UiV2SnapshotTests.Sizes[1], UiTextSize.Largest, 0, "_xl"),
                    (UiV2SnapshotTests.Sizes[0], UiTextSize.Default, Hole, "_hole"),
                    (UiV2SnapshotTests.Shapes[0], UiTextSize.Largest, 0, "_xl"), (UiV2SnapshotTests.Shapes[1], UiTextSize.Largest, 0, "_xl"),
                })
                {
                    yield return Open(size, hole);
                    _menu.State.TextSize = text;
                    foreach (var id in flow)
                    {
                        _menu.Show(id);
                        yield return Settle();
                        Assert.AreEqual(id, _menu.Current);
                        Look(id + at, size, draws, defects);
                    }
                    // The host's next steps: the second base where it cannot stand, then a room that is ready.
                    _menu.State.BaseTitle = RfStrings.Get("bases.other");
                    _menu.State.BaseText = RfStrings.Get("bases.text_second");
                    _menu.State.BaseBlocked = RfStrings.Get("bases.too_close");
                    _menu.Show(RfMenu.Bases);
                    yield return Settle();
                    Look("bases_close" + at, size, draws, defects);
                    _menu.State.MarkerShown = _menu.State.BasesPlaced = true;
                    _menu.State.Mode = GameModeKind.SearchAndDestroy; // the longest name
                    _menu.Show(RfMenu.Lobby);
                    yield return Settle();
                    Look("lobby_ready" + at, size, draws, defects);
                    _menu.State.IsHost = false;
                    _menu.State.RecordMatches = 1;
                    _menu.Show(RfMenu.Lobby);
                    yield return Settle();
                    Look("guest" + at, size, draws, defects);
                    _menu.Show(RfMenu.Home);
                    yield return Settle();
                    foreach (bool install in new[] { true, false })
                    {
                        _menu.SayNoAr(install, () => { });
                        yield return Settle();
                        Look((install ? "no_ar" : "ar_failed") + at, size, draws, defects, _menu.Shell.Root.Q<RfDialog>());
                        _menu.Shell.CloseOverlay();
                        yield return Settle();
                    }
                    foreach (var id in new[] { RfMenu.Modes, RfMenu.Armoury, RfMenu.Settings, RfMenu.Licences })
                    {
                        _menu.Shell.Push(id);
                        yield return Settle();
                        Assert.AreEqual(id, _menu.Current);
                        Assert.AreEqual(RfMenu.Home, _menu.Flow, "a screen opened over Home leaves the flow where it was");
                        Look(id + at, size, draws, defects);
                        if (id == RfMenu.Settings)
                        {
                            // With matches recorded and the full match kept, the longest it gets: its middle and its lower end.
                            var list = _menu.Shell.Current.Q<ScrollView>();
                            list.ScrollTo(SettingsRow("settings.record"));
                            yield return Settle();
                            Look("settings_middle" + at, size, draws, defects, null, false);
                            list.scrollOffset = new Vector2(0f, 100000f);
                            yield return Settle();
                            Look("settings_end" + at, size, draws, defects);
                        }
                        _menu.Shell.Pop();
                        yield return Settle();
                    }
                    _menu.Hide();
                    Assert.IsNull(_menu.Current);
                    Close();
                    yield return null;
                }
            }
            finally
            {
                Application.SetStackTraceLogType(LogType.Log, stack);
            }
            Assert.IsEmpty(defects, "menu screens with defects:\n" + string.Join("\n", defects));
        }

        /// <summary>A list that is on its way (not at rest, not at its end) may show a part of a row at its edge.</summary>
        private void Look(string id, Vector2Int size, bool draws, List<string> defects, VisualElement over = null, bool rests = true)
        {
            string file = "menu_" + id + "_" + size.x + "x" + size.y + ".png";
            var screen = over ?? _menu.Shell.Current;
            if (rests)
                foreach (var d in UiV2SnapshotTests.CutItems(screen)) defects.Add(file + ": " + d);
            foreach (var d in UiV2SnapshotTests.OverlappingControls(screen)) defects.Add(file + ": " + d);
            foreach (var d in UiV2SnapshotTests.SpilledTexts(screen)) defects.Add(file + ": " + d);
            if (!draws) return;
            var prev = RenderTexture.active;
            RenderTexture.active = _rt;
            var tex = new Texture2D(size.x, size.y, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, size.x, size.y), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            UiV2SnapshotTests.Print(file, tex.EncodeToPNG());
            Object.Destroy(tex);
        }

        /// <summary>
        /// A tap on a mode shows how it is played under its words: the room from above, or Gun Game's six weapons. The
        /// picture stays inside the panel and where it was, from one mode to the next, in every shape of screen.
        /// </summary>
        [UnityTest, Timeout(1200000)]
        public IEnumerator EveryModeShowsHowItIsPlayed()
        {
            var defects = new List<string>();
            bool draws = SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null;
            var stack = Application.GetStackTraceLogType(LogType.Log);
            Application.SetStackTraceLogType(LogType.Log, StackTraceLogType.None);
            try
            {
                foreach (var size in new[] { UiV2SnapshotTests.Sizes[0], UiV2SnapshotTests.Sizes[1], UiV2SnapshotTests.Shapes[0], UiV2SnapshotTests.Shapes[1] })
                {
                    yield return Open(size);
                    _menu.State.Mode = GameModeKind.TeamDeathmatch;
                    _menu.Show(RfMenu.Modes);
                    yield return Settle();
                    var screen = _menu.Shell.Current;
                    var plan = screen.Q<RfModePlan>();
                    var ladder = screen.Q(className: "rf-menu-ladder");
                    var cards = screen.Query<RfModeCard>().ToList();
                    Assert.AreEqual(RfMenuModes.All.Length, cards.Count);
                    for (int i = 0; i < cards.Count; i++)
                    {
                        var mode = RfMenuModes.All[i];
                        UiV2ShellTests.Tap(cards[i]);
                        for (int f = 0; f < 5; f++) yield return null;
                        string at = mode + " at " + size.x + "x" + size.y;
                        Assert.IsTrue(cards[i].Picked, at);
                        var picture = mode == GameModeKind.GunGame ? ladder : plan;
                        Assert.AreEqual(mode == GameModeKind.GunGame, plan.resolvedStyle.display == DisplayStyle.None, at);
                        Assert.AreEqual(mode != GameModeKind.GunGame, ladder.resolvedStyle.display == DisplayStyle.None, at);
                        Rect box = picture.worldBound, panel = picture.parent.worldBound;
                        Debug.Log($"how it is played: {at}: {picture.contentRect.width:0} x {picture.contentRect.height:0} units");
                        if (picture == plan && !plan.Shows) defects.Add(at + ": no space for the picture");
                        if (box.xMin < panel.xMin || box.yMin < panel.yMin || box.xMax > panel.xMax || box.yMax > panel.yMax) defects.Add(at + ": the picture leaves its panel");
                        plan.Query<Label>().ForEach(l =>
                        {
                            if (picture == plan && l.resolvedStyle.display != DisplayStyle.None && !plan.worldBound.Contains(l.worldBound.center)) defects.Add(at + ": \"" + l.text + "\" is outside of the picture");
                        });
                        // Pictures: every mode on the long phone, the two that place most of their marks in the other shapes.
                        bool look = draws && (size == UiV2SnapshotTests.Sizes[0] || mode == GameModeKind.Domination || mode == GameModeKind.GunGame);
                        Look("mode_" + RfMenuModes.Icon(mode), size, look, defects);
                    }
                    Close();
                    yield return null;
                }
            }
            finally
            {
                Application.SetStackTraceLogType(LogType.Log, stack);
            }
            Assert.IsEmpty(defects, "modes without a good picture:\n" + string.Join("\n", defects));
        }

        [UnityTest]
        public IEnumerator ATitleFadesOnlyWhenItsWordsChangeAndWhereItStands()
        {
            yield return Open(UiV2SnapshotTests.Sizes[0]);
            _menu.Show(RfMenu.Safety);
            yield return Settle();
            var band = _menu.Shell.TopBand;
            List<VisualElement> Titles() => band.Query(className: "rf-topband__titles").ToList();
            _menu.Refresh();
            Assert.AreEqual(1, Titles().Count, "the same words again: nothing fades");
            _menu.Show(RfMenu.Friends);
            var both = Titles();
            Assert.AreEqual(2, both.Count, "the old title fades out");
            Assert.AreSame(both[0].hierarchy.parent, both[1].hierarchy.parent, "over the new one, not among the buttons at the band's end");
            Assert.AreEqual(both[0].layout.xMin, both[1].style.left.value.value, 4f); // less the band's border
            yield return Settle();
            Assert.AreEqual(1, Titles().Count);
        }

        /// <summary>
        /// The menus go away for a match with the home screen on top. The pause menu then came in behind it: the home
        /// screen was seen for a moment in the middle of the match, on its way out.
        /// </summary>
        [UnityTest]
        public IEnumerator AMenuOverTheGameDoesNotBeginWithTheScreenFromBeforeIt()
        {
            yield return Open(UiV2SnapshotTests.Sizes[0]);
            var shell = _menu.Shell;
            _menu.Show(RfMenu.Home);
            shell.Push(RfMenu.Settings);
            shell.ShowDialog("question", new RfDialog { Title = "Q", Action = "A" });
            yield return Settle();
            var before = shell.Current;
            var primary = shell.PrimaryButton;
            _menu.Hide();
            yield return Settle(); // the match
            _menu.Show(RfMenu.Pause);
            var pause = shell.Current;
            Assert.AreEqual(RfMenu.Pause, pause.Id);
            Assert.Less(shell.Veil.resolvedStyle.backgroundColor.a, 0.1f, "the veil of the screen from before hides the game");
            for (int i = 0; i < 3; i++)
            {
                Assert.IsNull(before.panel, "the settings are still there");
                Assert.AreEqual(1, shell.Screens.childCount);
                Assert.AreEqual(0, shell.Overlays.childCount);
                if (i == 1) // drawn once, and the fade begins a frame later
                {
                    Assert.Less(pause.resolvedStyle.opacity, 0.5f, "it does not fade in");
                    Assert.Less(shell.TopBand.resolvedStyle.opacity, 0.5f);
                }
                yield return null;
            }
            yield return Settle();
            void Whole(string id)
            {
                Assert.AreEqual(id, _menu.Current);
                Assert.AreEqual(1f, shell.Current.resolvedStyle.opacity, 0.01f);
                Assert.AreEqual(DisplayStyle.Flex, shell.Current.resolvedStyle.display);
                Assert.AreEqual(1, shell.Screens.childCount);
            }
            Whole(RfMenu.Pause);
            Assert.AreEqual(1f, shell.TopBand.resolvedStyle.opacity, 0.01f);
            Assert.AreEqual(1f, primary.resolvedStyle.opacity, 0.01f);
            Assert.IsTrue(shell.TopBand.Says(_menu.State.PauseNote, RfStrings.Get("pause.title")), shell.TopBand.Title);
            Assert.AreEqual(RfStrings.Get("pause.resume"), primary.Text);
            Assert.AreEqual(UiLegibility.ScrimAlpha(UiScrim.Focus, 1f), shell.Veil.resolvedStyle.backgroundColor.a, 0.02f);

            // A second time in the same match it is simply there again.
            _menu.Hide();
            yield return Settle();
            _menu.Show(RfMenu.Pause);
            Assert.AreSame(pause, shell.Current);
            yield return null;
            Whole(RfMenu.Pause);

            // Out of the match, in one frame: the pause menu leaves and the home screen follows, as between two screens.
            _menu.Hide();
            _menu.Show(RfMenu.Home);
            Assert.IsNotNull(pause.panel);
            Assert.IsTrue(RfMotion.IsInert(pause));
            yield return Settle();
            Whole(RfMenu.Home);
            Assert.IsNull(pause.panel);

            // A match with a pause, played to its end: the home screen has no bar above, and is where it was before.
            Rect Place() => shell.Current.Q(className: "rf-menu-body").worldBound;
            var place = Place();
            _menu.Hide();
            yield return Settle();
            _menu.Show(RfMenu.Pause);
            yield return Settle();
            Assert.Greater(Place().yMin, place.yMin + 20f, "the pause menu's bar takes no room");
            _menu.Hide();
            yield return Settle();
            _menu.Show(RfMenu.Home);
            yield return Settle();
            Whole(RfMenu.Home);
            Assert.AreEqual(place.yMin, Place().yMin, 0.5f, "it stands lower than before the match");
            Assert.AreEqual(place.yMax, Place().yMax, 0.5f);
        }

        /// <summary>
        /// For the eye: six moments of the first third of a second after each kind of change. Pictures at rest never
        /// show what happens between them (DECISIONS 162).
        /// </summary>
        [UnityTest, Timeout(300000)]
        public IEnumerator TheMenusInMotion()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) Assert.Ignore("nothing is drawn here");
            var size = new Vector2Int(1170, 540);
            yield return Open(size);
            _menu.Show(RfMenu.Safety);
            yield return Settle();
            yield return Strip("answer", size, () => _menu.Shell.Current.Q<RfSegmented>().Select(1, true));
            yield return Strip("to_home", size, () => _menu.Show(RfMenu.Home));
            yield return Strip("to_armoury", size, () => _menu.Shell.Push(RfMenu.Armoury));
            yield return Strip("back", size, () => _menu.Shell.Pop());
            yield return Strip("to_lobby", size, () => _menu.Show(RfMenu.Lobby));
            yield return Strip("a_player_leaves", size, () => { _menu.State.Players.RemoveAt(3); _menu.Refresh(); });
            yield return Strip("to_modes", size, () => _menu.Shell.Push(RfMenu.Modes));
            yield return Strip("a_line_over_it", size, () => _menu.Toast(RfStrings.Get("bases.too_close")));
            _menu.Hide();
            yield return Settle();
            yield return Strip("over_the_game", size, () => _menu.Show(RfMenu.Pause));
            yield return Strip("a_question", size, () => UiV2ShellTests.Tap(
                _menu.Shell.Current.Query<RfButton>().Where(b => b.Text == RfStrings.Get("pause.leave")).First()));
        }

        private IEnumerator Strip(string id, Vector2Int size, System.Action change)
        {
            const int Across = 3, Down = 2;
            const float Seconds = 0.36f;
            var frames = new List<Color32[]>();
            var tex = new Texture2D(size.x, size.y, TextureFormat.RGBA32, false);
            float start = Time.realtimeSinceStartup;
            change();
            while (Time.realtimeSinceStartup - start < Seconds || frames.Count < 2)
            {
                yield return null;
                var prev = RenderTexture.active;
                RenderTexture.active = _rt;
                tex.ReadPixels(new Rect(0, 0, size.x, size.y), 0, 0);
                RenderTexture.active = prev;
                frames.Add(tex.GetPixels32());
            }
            int w = size.x / 2, h = size.y / 2;
            var sheet = new Color32[w * Across * h * Down];
            for (int k = 0; k < Across * Down; k++)
            {
                var from = frames[k * (frames.Count - 1) / (Across * Down - 1)];
                int left = k % Across * w, bottom = (Down - 1 - k / Across) * h;
                for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    sheet[(bottom + y) * w * Across + left + x] = from[y * 2 * size.x + x * 2];
            }
            Object.Destroy(tex);
            var strip = new Texture2D(w * Across, h * Down, TextureFormat.RGBA32, false);
            strip.SetPixels32(sheet);
            var stack = Application.GetStackTraceLogType(LogType.Log);
            Application.SetStackTraceLogType(LogType.Log, StackTraceLogType.None);
            UiV2SnapshotTests.Print("motion_" + id + ".png", strip.EncodeToPNG());
            Application.SetStackTraceLogType(LogType.Log, stack);
            Object.Destroy(strip);
            yield return Settle();
        }

        [UnityTest]
        public IEnumerator RecordingIsAnsweredBeforeAnythingElse()
        {
            yield return Open(UiV2SnapshotTests.Sizes[0]);
            int saved = 0;
            _menu.SettingsChanged += () => saved++;
            _menu.Show(RfMenu.Safety);
            yield return Settle();
            var go = _menu.Shell.PrimaryButton;
            var answer = _menu.Shell.Current.Q<RfSegmented>();
            Assert.AreEqual(-1, answer.Selected, "nothing is chosen for the player");
            Assert.IsTrue(go.Disabled, "the way on waits for the answer");
            Assert.AreEqual(RfStrings.Get("safety.record_first"), go.DisabledReason);
            answer.Select(1, true);
            Assert.AreEqual(0, _menu.State.RecordMatches);
            Assert.AreEqual(1, saved, "the answer is kept at once");
            Assert.IsFalse(go.Disabled);
            answer.Select(0, true);
            Assert.AreEqual(1, _menu.State.RecordMatches);
            _menu.Show(RfMenu.Home);
            yield return Settle();
            _menu.Show(RfMenu.Safety);
            yield return Settle();
            Assert.AreEqual(0, _menu.Shell.Current.Q<RfSegmented>().Selected, "the next start shows the answer given");
            Assert.IsFalse(_menu.Shell.PrimaryButton.Disabled);
        }

        [UnityTest]
        public IEnumerator TheQuestionAboutRecordingIsInViewOrComesThere()
        {
            yield return Open(UiV2SnapshotTests.Sizes[0], Hole);
            _menu.Show(RfMenu.Safety);
            yield return Settle();
            Assert.Greater(_menu.Shell.Grid.Left, 130f, "the strip beside the hole stays free");
            var notices = _menu.Shell.Current.Query(className: "rf-menu-safety__row").ToList();
            Assert.AreEqual(notices[0].worldBound.yMin, notices[1].worldBound.yMin, 1f, "two notices in a row");
            Assert.IsTrue(QuestionInView(), "beside a camera hole");
            Close();
            yield return null;

            // The largest text pushes it out of view; the button that waits for the answer brings it back.
            yield return Open(UiV2SnapshotTests.Sizes[1]);
            _menu.State.TextSize = UiTextSize.Largest;
            _menu.Show(RfMenu.Safety);
            yield return Settle();
            Assert.IsFalse(QuestionInView(), "else this test shows nothing");
            UiV2ShellTests.Tap(_menu.Shell.PrimaryButton);
            yield return Settle();
            Assert.IsTrue(QuestionInView(), "after a press on the button that waits for it");
        }

        private bool QuestionInView()
        {
            var row = _menu.Shell.Current.Q<RfListRow>();
            var view = row.GetFirstAncestorOfType<ScrollView>().contentViewport.worldBound;
            return row.worldBound.yMin >= view.yMin - 1f && row.worldBound.yMax <= view.yMax + 1f;
        }

        [UnityTest]
        public IEnumerator TheFullMatchNeedsMatchesToBeRecorded()
        {
            yield return Open(UiV2SnapshotTests.Sizes[0]);
            _menu.State.RecordMatches = 0;
            _menu.State.FullMatch = false;
            _menu.Show(RfMenu.Home);
            yield return Settle();
            _menu.Shell.Push(RfMenu.Settings);
            yield return Settle();
            bool Shown(string key) => SettingsRow(key).resolvedStyle.display == DisplayStyle.Flex;
            RfToggle record = SettingsRow("settings.record").Q<RfToggle>(), full = SettingsRow("settings.full").Q<RfToggle>();
            Assert.IsTrue(full.Disabled, "no full match while none is recorded");
            Assert.IsFalse(Shown("settings.sound"));
            record.Flip();
            Assert.AreEqual(1, _menu.State.RecordMatches);
            Assert.IsFalse(full.Disabled);
            full.Flip();
            yield return null;
            yield return null;
            Assert.IsTrue(_menu.State.FullMatch);
            Assert.IsTrue(Shown("settings.screen") && Shown("settings.sound"));
            SettingsRow("settings.sound").Q<RfSegmented>().Select(2, true);
            Assert.AreEqual(2, _menu.State.FullMatchSound);
            record.Flip();
            yield return null;
            yield return null;
            Assert.IsTrue(full.Disabled);
            Assert.IsFalse(Shown("settings.screen"));
        }

        private RfListRow SettingsRow(string key) =>
            _menu.Shell.Current.Query<RfListRow>().Where(r => r.RowName == UiText.Caps(RfStrings.Get(key))).First();

        [UnityTest]
        public IEnumerator TheThumbThatTurnsThePlayerHasItsSettings()
        {
            yield return Open(UiV2SnapshotTests.Sizes[0]);
            int kept = 0;
            _menu.SettingsChanged += () => kept++;
            _menu.Show(RfMenu.Home);
            yield return Settle();
            _menu.Shell.Push(RfMenu.Settings);
            yield return Settle();
            var speed = SettingsRow("settings.turn").Q<RfSegmented>();
            var help = SettingsRow("settings.help").Q<RfToggle>();
            Assert.AreEqual(1, speed.Selected, "nobody chose a speed, and it is not the normal one");
            Assert.IsTrue(help.On, "the help is off until somebody finds it");
            speed.Select(2, true);
            Assert.AreEqual(2, _menu.State.TurnSpeed);
            help.Flip();
            Assert.IsFalse(_menu.State.AimHelp);
            Assert.AreEqual(2, kept, "the choices are not kept");
        }

        [UnityTest]
        public IEnumerator TheRoomForPlayingAloneIsChosenAtHome()
        {
            yield return Open(UiV2SnapshotTests.Sizes[0]);
            int kept = 0;
            _menu.SettingsChanged += () => kept++;
            _menu.Show(RfMenu.Home);
            yield return Settle();
            var rooms = _menu.Shell.Current.Q<RfSegmented>();
            Assert.AreEqual(0, rooms.Selected, "it is the player's own room as long as nobody chose");
            UiV2ShellTests.Tap(rooms.Query(className: "rf-seg__item").AtIndex(1));
            Assert.IsTrue(_menu.State.VirtualRoom);
            Assert.AreEqual(1, kept, "the choice is not kept");
            UiV2ShellTests.Tap(rooms.Query(className: "rf-seg__item").AtIndex(0));
            Assert.IsFalse(_menu.State.VirtualRoom);
            _menu.State.NoRoomChoice = true; // a browser
            _menu.Refresh();
            yield return Settle();
            Assert.AreEqual(DisplayStyle.None, rooms.parent.resolvedStyle.display, "a choice between one room");
        }

        [UnityTest]
        public IEnumerator TheHostsButtonLeadsFromTheCodeToTheBasesToTheMatch()
        {
            yield return Open(UiV2SnapshotTests.Sizes[0]);
            var asked = new List<string>();
            _menu.CodeRequested += () => asked.Add("large");
            _menu.MarkerRequested += () => asked.Add("code");
            _menu.BasesRequested += () => asked.Add("bases");
            _menu.BaseRequested += () => asked.Add("here");
            _menu.StartRequested += () => asked.Add("start");
            var go = _menu.Shell.PrimaryButton;
            _menu.Show(RfMenu.Lobby);
            yield return Settle();
            UiV2ShellTests.Tap(_menu.Shell.Current.Query<RfButton>().Where(b => b.Text == RfStrings.Get("lobby.enlarge")).First());
            CollectionAssert.AreEqual(new[] { "large" }, asked, "the join code as large as the screen");
            asked.Clear();
            UiV2ShellTests.Tap(go);
            _menu.State.MarkerShown = true;
            _menu.Refresh();
            yield return Settle(); // a button whose meaning changed waits a moment before it takes a press
            UiV2ShellTests.Tap(go);
            CollectionAssert.AreEqual(new[] { "code", "bases" }, asked);
            _menu.State.BaseBlocked = RfStrings.Get("bases.no_floor");
            _menu.Show(RfMenu.Bases);
            yield return Settle();
            UiV2ShellTests.Tap(go);
            Assert.AreEqual(2, asked.Count, "no base where the camera sees no floor");
            Assert.AreEqual(RfStrings.Get("bases.no_floor"), go.DisabledReason);
            _menu.State.BaseBlocked = null;
            _menu.Refresh();
            UiV2ShellTests.Tap(go);
            _menu.State.BasesPlaced = true;
            _menu.Show(RfMenu.Lobby);
            yield return Settle();
            UiV2ShellTests.Tap(go);
            CollectionAssert.AreEqual(new[] { "code", "bases", "here", "start" }, asked);
        }

        /// <summary>Whoever fires as the match ends has the finger where the results have BACK TO THE ROOM.</summary>
        [UnityTest]
        public IEnumerator TheResultsAreNotPressedAwayByWhoeverStillFires()
        {
            yield return Open(UiV2SnapshotTests.Sizes[0]);
            int on = 0;
            _menu.AgainRequested += () => on++;
            _menu.Show(RfMenu.Results);
            for (double end = Time.realtimeSinceStartupAsDouble + 0.7; Time.realtimeSinceStartupAsDouble < end; )
            {
                UiV2ShellTests.Tap(_menu.Shell.PrimaryButton);
                yield return null;
            }
            Assert.AreEqual(0, on, "a press in the first moment leaves the results");
            for (double end = Time.realtimeSinceStartupAsDouble + 10.0; _menu.Shell.IsBusy && Time.realtimeSinceStartupAsDouble < end; ) yield return null;
            UiV2ShellTests.Tap(_menu.Shell.PrimaryButton);
            Assert.AreEqual(1, on, "the results can not be left");
            // Back from the armoury they were asked for.
            _menu.Shell.Push(RfMenu.Armoury);
            yield return Settle();
            _menu.Shell.Pop();
            yield return Settle();
            Assert.IsFalse(_menu.Shell.IsBusy);
        }

        [UnityTest]
        public IEnumerator TheResultsStayWhenTheRoomCloses()
        {
            yield return Open(UiV2SnapshotTests.Sizes[0]);
            int on = 0, left = 0;
            _menu.AgainRequested += () => on++;
            _menu.LeaveRoomRequested += () => left++;
            _menu.State.HasRecap = true;
            _menu.Show(RfMenu.Results);
            yield return Settle();
            bool Offers(string key) => _menu.Shell.Current.Query<RfButton>().Where(b => b.resolvedStyle.display == DisplayStyle.Flex && b.Text == RfStrings.Get(key)).First() != null;
            Assert.IsTrue(Offers("results.leave") && Offers("results.recap"));
            _menu.State.RoomGone = true;
            _menu.Refresh();
            yield return Settle();
            Assert.AreEqual(RfMenu.Results, _menu.Current);
            Assert.IsFalse(Offers("results.leave"), "there is no room to leave");
            Assert.IsTrue(Offers("results.recap"), "the recap is lost with the room");
            Assert.AreEqual(RfStrings.Get("results.done"), _menu.Shell.PrimaryButton.Text);
            UiV2ShellTests.Tap(_menu.Shell.PrimaryButton);
            Assert.IsTrue(_menu.Shell.HandleBack());
            Assert.AreEqual(2, on);
            Assert.IsNull(_menu.Shell.Stack.TopOverlay, "nothing to ask about");
            Assert.AreEqual(0, left);
        }

        [UnityTest]
        public IEnumerator WithoutArTheModeIsOfferedAgain()
        {
            yield return Open(UiV2SnapshotTests.Sizes[0]);
            int again = 0, notNow = 0;
            _menu.Show(RfMenu.Home);
            _menu.SayNoAr(true, () => again++, () => notNow++); // at once, as the game does
            yield return Settle();
            Assert.AreEqual(RfMenu.NoAr, _menu.Shell.Stack.TopOverlay, "the home screen came and took the dialog away");
            var go = _menu.Shell.Root.Q<RfDialog>().Query<RfButton>().Where(b => b.Text == RfStrings.Get("menu.ar.install_action")).First();
            UiV2ShellTests.Tap(go);
            Assert.AreEqual(1, again);
            Assert.AreEqual(0, notNow);
            Assert.IsNull(_menu.Shell.Stack.TopOverlay);
            yield return Settle();
            _menu.SayNoAr(true, () => again++, () => notNow++);
            yield return Settle();
            Assert.IsTrue(_menu.Shell.HandleBack(), "back turns it down");
            Assert.AreEqual(1, again);
            Assert.AreEqual(1, notNow);
            Assert.IsNull(_menu.Shell.Stack.TopOverlay);
            Assert.AreEqual(RfMenu.Home, _menu.Current);
        }

        /// <summary>
        /// A finger on the name opens its field, for the phone's keyboard, and the next finger asks for that keyboard again. The
        /// game takes the name as the field shows it: without what the letters of the game can not draw.
        /// </summary>
        [UnityTest]
        public IEnumerator ANameIsTakenAsItsFieldShowsIt()
        {
            yield return Open(UiV2SnapshotTests.Sizes[0]);
            _menu.Show(RfMenu.Friends);
            yield return Settle();
            var field = _menu.Shell.Screens.Q<RfField>();
            var ask = RfField.AskAgain;
            int asked = 0;
            RfField.AskAgain = () => asked++;
            for (int fingers = 0; fingers < 3; fingers++)
            {
                UiV2ShellTests.Tap(field.panel.Pick(field.Input.worldBound.center));
                yield return null;
                Assert.IsTrue(field.focusController.focusedElement is VisualElement on && field.Contains(on), "a finger on the name does not open its field");
                Assert.AreEqual(fingers, asked, "the phone's keyboard is not asked for again by a finger on the open field");
            }
            RfField.AskAgain = ask;
            foreach (var (typed, taken, told) in new[] { ("Dana\uD83D\uDE00", "Dana", true), ("Dana B", "Dana B", false), ("Konstantinoss", "Konstantinos", true) })
            {
                field.Input.value = typed;
                yield return null;
                Assert.AreEqual(taken, field.Value);
                Assert.AreEqual(taken, _menu.State.PlayerName);
                Assert.AreEqual(told, field.Error.Length > 0, $"the reason under {typed}: {field.Error}");
            }
        }

        [UnityTest]
        public IEnumerator BackAsksTheGame()
        {
            yield return Open(UiV2SnapshotTests.Sizes[0]);
            var asked = new List<string>();
            int resumed = 0, left = 0;
            _menu.BackRequested += asked.Add;
            _menu.ResumeRequested += () => resumed++;
            _menu.LeaveRoomRequested += () => left++;
            foreach (var id in new[] { RfMenu.Friends, RfMenu.Scan, RfMenu.Bases })
            {
                _menu.Show(id);
                yield return Settle();
                Assert.IsTrue(_menu.Shell.HandleBack());
                Assert.AreEqual(id, _menu.Current);
            }
            CollectionAssert.AreEqual(new[] { RfMenu.Friends, RfMenu.Scan, RfMenu.Bases }, asked);
            _menu.Show(RfMenu.Pause);
            yield return Settle();
            _menu.Shell.HandleBack();
            Assert.AreEqual(1, resumed, "back on the pause screen resumes");
            _menu.Show(RfMenu.Lobby);
            yield return Settle();
            _menu.Shell.HandleBack();
            Assert.AreEqual("leave-room", _menu.Shell.Stack.TopOverlay, "leaving a room asks first");
            Assert.AreEqual(0, left);
            _menu.Show(RfMenu.Home);
            yield return Settle();
            Assert.IsNull(_menu.Shell.Stack.TopOverlay);
            Assert.IsFalse(_menu.Shell.HandleBack(), "Home leaves back to the system");
        }
    }
}
