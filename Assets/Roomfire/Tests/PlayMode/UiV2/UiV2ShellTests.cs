using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Roomfire.Core;
using Roomfire.UI.V2;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Roomfire.Tests.UiV2
{
    /// <summary>
    /// RfShell on a live UI Toolkit panel (rendering into a RenderTexture so no screen is needed):
    /// screens push and pop, a covered screen ends hidden and inert, back closes a dialog before it pops,
    /// Home hands back to the system, chrome follows the screen, the toast host coalesces, navigation
    /// from code is never dropped (a push mid-travel lands, a Replace from OnEnter runs after it), the
    /// input lock stops a real pointer press and its cue, an interrupting ResetTo lands and unlocks, a
    /// dialog reopened during its exit stays, back and CANCEL agree, and no dialog outlives its flow.
    /// The stack and toast rules themselves are covered in Roomfire.Core (UiScreenStackTests,
    /// UiToastQueueTests).
    /// </summary>
    public sealed class UiV2ShellTests
    {
        private sealed class TestScreen : RfScreen
        {
            private readonly string _id, _title;
            private readonly UiBackPolicy _back;
            private readonly RfPrimary _primary;
            public int Entered, Exited, Primaried;
            public System.Action EnterHook;

            public TestScreen(string id, string title, UiBackPolicy back = UiBackPolicy.Pop, RfPrimary primary = null)
            {
                _id = id;
                _title = title;
                _back = back;
                _primary = primary;
                Add(new RfButton("Inside " + id));
            }

            public override string Id => _id;
            public override string Title => _title;
            public override UiBackPolicy Back => _back;
            public override RfPrimary Primary => _primary;
            public override UiScrim Scrim => _id == "home" ? UiScrim.None : UiScrim.Room;
            protected override void OnEnter()
            {
                Entered++;
                EnterHook?.Invoke();
            }
            protected override void OnExit() => Exited++;
            protected override void OnPrimary() => Primaried++;
            /// <summary>The screen changed its primary (RfScreen.RefreshChrome).</summary>
            public void Changed() => RefreshChrome();
        }

        private RenderTexture _rt;
        private PanelSettings _panel;
        private GameObject _go;
        private RfShell _shell;
        private TestScreen _home, _lobby, _modes;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _rt = new RenderTexture(1334, 750, 24);
            _rt.Create();
            _panel = ScriptableObject.CreateInstance<PanelSettings>();
            _panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            _panel.referenceResolution = new Vector2Int(1920, 1080);
            _panel.match = 0.5f;
            _panel.themeStyleSheet = Resources.Load<ThemeStyleSheet>("UI/RoomfireTheme");
            _panel.targetTexture = _rt;
            _go = new GameObject("UiV2ShellTests");
            var doc = _go.AddComponent<UIDocument>();
            doc.panelSettings = _panel;
            yield return null;
            _shell = RfShell.Create(doc.rootVisualElement);
            _home = new TestScreen("home", null, UiBackPolicy.PassToSystem);
            _lobby = new TestScreen("lobby", "Noa's room", UiBackPolicy.Ask, new RfPrimary { Text = "Show sync code" });
            _modes = new TestScreen("modes", "Mode", UiBackPolicy.Pop, new RfPrimary { Text = "Use this mode" });
            _shell.Register("home", () => _home);
            _shell.Register("lobby", () => _lobby);
            _shell.Register("modes", () => _modes);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Object.Destroy(_go);
            _panel.targetTexture = null;
            Object.Destroy(_panel);
            _rt.Release();
            Object.Destroy(_rt);
            yield return null;
        }

        /// <summary>
        /// Waits past the longest transition (240 ms push) and its fallback, then two more frames: the
        /// panel's scheduler runs a timer on the first update after it is due. A cold first frame in CI must
        /// not use up the whole wait (the first test once saw the 160 ms nav lock still shut), so none counts
        /// for more than 50 ms.
        /// </summary>
        private static IEnumerator Settle()
        {
            for (float left = 0.5f; left > 0f; left -= Mathf.Min(Time.unscaledDeltaTime, 0.05f)) yield return null;
            yield return null;
            yield return null;
        }

        private static bool Hidden(VisualElement e) => e.resolvedStyle.display == DisplayStyle.None;

        /// <summary>Home, at rest: the shell is locked while the first screen fades in.</summary>
        private IEnumerator AtHome()
        {
            _shell.ResetTo("home");
            yield return Settle();
            Assert.IsFalse(_shell.IsBusy, "the nav lock opens once the first screen is at rest");
        }

        [UnityTest]
        public IEnumerator PushHidesTheCoveredScreenAndPopBringsItBack()
        {
            yield return AtHome();
            _shell.Push("lobby");
            yield return Settle();
            Assert.AreSame(_lobby, _shell.Current);
            Assert.IsTrue(Hidden(_home), "home stays under lobby, hidden");
            Assert.IsTrue(RfMotion.IsInert(_home), "a covered screen takes no taps");
            Assert.AreEqual(1, _home.Exited);

            _shell.Pop();
            yield return Settle();
            Assert.AreSame(_home, _shell.Current);
            Assert.IsFalse(Hidden(_home));
            Assert.IsFalse(RfMotion.IsInert(_home));
            Assert.AreEqual(2, _home.Entered);
            Assert.IsNull(_lobby.parent, "a popped screen leaves the tree");
        }

        [UnityTest]
        public IEnumerator BackClosesTheDialogFirstThenAsksThenPassesToTheSystem()
        {
            yield return AtHome();
            _shell.Push("lobby");
            yield return Settle();
            var dialog = new RfDialog { Title = "Close the room?" };
            _shell.ShowDialog("close-room", dialog);
            yield return Settle();
            Assert.AreEqual(1, _shell.Stack.OverlayCount);

            Assert.IsTrue(_shell.HandleBack(), "back closes the dialog");
            yield return Settle();
            Assert.AreEqual(0, _shell.Stack.OverlayCount);
            Assert.IsNull(dialog.parent, "the dialog view is removed");
            Assert.AreSame(_lobby, _shell.Current);

            // Lobby asks (UiBackPolicy.Ask): the default OnAskBack pops.
            Assert.IsTrue(_shell.HandleBack());
            yield return Settle();
            Assert.AreSame(_home, _shell.Current);

            Assert.IsFalse(_shell.HandleBack(), "Home hands back to the system (predictive back)");
        }

        [UnityTest]
        public IEnumerator ChromeFollowsTheScreen()
        {
            yield return AtHome();
            Assert.IsTrue(Hidden(_shell.TopBand), "home has no top band");
            Assert.IsTrue(Hidden(_shell.PrimaryButton), "home has no persistent primary");

            _shell.Push("modes");
            yield return Settle();
            Assert.IsFalse(Hidden(_shell.TopBand));
            Assert.AreEqual("MODE", _shell.TopBand.Title);
            Assert.IsFalse(Hidden(_shell.PrimaryButton));
            Assert.AreEqual("Use this mode", _shell.PrimaryButton.Text);
        }

        [UnityTest]
        public IEnumerator ToastHostCoalescesSameKindToasts()
        {
            double now = 100;
            var host = _shell.Toasts;
            host.Clock = () => now;
            var joined = new UiToastKind("joined", "{0} joined", "{0} and {1} joined", "{0} and {1} others joined");
            host.Post(joined, "Dana");
            host.Post(joined, "Gal");
            host.Post(joined, "Yoav");
            yield return null;
            Assert.AreEqual(0, host.Queue.WaitingCount, "three joins are one toast");
            Assert.AreEqual("DANA and 2 others joined", host.Queue.Current.Text, "names are composed in caps (DECISIONS 107)");
            var title = host.Q<Label>(className: "rf-toast__title");
            Assert.AreEqual("DANA AND 2 OTHERS JOINED", title.text.Replace('\u00A0', ' '), "typeset with no-break spaces (UiText.Keep)");
        }
        [UnityTest]
        public IEnumerator APushMidTravelIsNeverDropped()
        {
            yield return AtHome();
            Assert.AreEqual(UiNavResult.Moved, _shell.Push("lobby"));
            yield return null;
            Assert.IsTrue(_shell.IsBusy, "the input lock is on");
            Assert.AreEqual(UiNavResult.Moved, _shell.Push("modes"), "code asking mid-travel interrupts, it is not dropped");
            Assert.IsTrue(_shell.HandleBack(), "back during the input lock is consumed");
            yield return Settle();
            Assert.AreSame(_modes, _shell.Current);
            Assert.AreEqual(3, _shell.Stack.Count);
            Assert.IsFalse(Hidden(_modes));
            Assert.IsTrue(Hidden(_lobby), "the interrupted screen ends hidden under the new one");
            Assert.IsFalse(_shell.IsBusy);
            Assert.AreEqual(UiNavResult.NoChange, _shell.Push("modes"), "pushing the top again does nothing");
        }

        [UnityTest]
        public IEnumerator AReplaceFromOnEnterRunsOnceTheChangeReturns()
        {
            yield return AtHome();
            UiNavResult asked = UiNavResult.NoChange;
            _lobby.EnterHook = () =>
            {
                _lobby.EnterHook = null;
                asked = _shell.Replace("modes");
            };
            Assert.AreEqual(UiNavResult.Moved, _shell.Push("lobby"));
            Assert.AreEqual(UiNavResult.Queued, asked, "asked from inside the change: queued, not dropped");
            Assert.AreEqual(0, _shell.PendingNavigation, "and run as soon as the change returned");
            Assert.AreSame(_modes, _shell.Current);
            Assert.AreEqual(2, _shell.Stack.Count, "replace: home, modes");
            yield return Settle();
            Assert.IsNull(_lobby.parent, "the replaced screen leaves the tree");
            Assert.IsFalse(Hidden(_modes));
            Assert.IsFalse(_shell.IsBusy);
        }

        /// <summary>A press as the system sends it: down and up in the middle of it.</summary>
        public static void Tap(VisualElement target)
        {
            Send(target, EventType.MouseDown);
            Send(target, EventType.MouseUp);
        }

        /// <summary>Only the finger's coming down, or its going up.</summary>
        public static void Send(VisualElement target, EventType type)
        {
            var pos = target.worldBound.center;
            var e = new Event { type = type, mousePosition = pos, button = 0, clickCount = 1 };
            if (type == EventType.MouseDown)
                using (var evt = PointerDownEvent.GetPooled(e)) { evt.target = target; target.SendEvent(evt); }
            else
                using (var evt = PointerUpEvent.GetPooled(e)) { evt.target = target; target.SendEvent(evt); }
        }

        [UnityTest]
        public IEnumerator TheInputLockStopsAPrimaryPressAndItsCue()
        {
            var sound = new UiSoundPlaceholder();
            var keep = UiFeedback.Sound;
            UiFeedback.Sound = sound;
            try
            {
                yield return AtHome();
                _shell.Push("modes");
                yield return Settle();
                _shell.Push("lobby");
                Assert.IsTrue(_shell.IsBusy);
                int played = sound.Played;
                Send(_shell.PrimaryButton, EventType.MouseDown);
                Assert.IsFalse(_shell.PrimaryButton.ClassListContains("rf-is-pressed"), "no pressed look under the lock");
                Assert.AreEqual(played, sound.Played, "no press cue under the lock");
                Send(_shell.PrimaryButton, EventType.MouseUp);
                Assert.AreEqual(0, _modes.Primaried + _lobby.Primaried, "no primary action under the lock");

                yield return Settle();
                Assert.IsFalse(_shell.IsBusy);
                Send(_shell.PrimaryButton, EventType.MouseDown);
                Assert.IsTrue(_shell.PrimaryButton.ClassListContains("rf-is-pressed"), "after the lock the press shows");
                Assert.AreEqual(UiCues.PressPrimary, sound.Last);
                Send(_shell.PrimaryButton, EventType.MouseUp);
                Assert.AreEqual(1, _lobby.Primaried, "and the primary acts once");
            }
            finally
            {
                UiFeedback.Sound = keep;
            }
        }

        [UnityTest]
        public IEnumerator ADialogReopenedDuringItsExitStays()
        {
            yield return AtHome();
            var dialog = new RfDialog { Title = "Leave the room?" };
            Assert.IsTrue(_shell.ShowDialog("leave", dialog));
            yield return Settle();
            _shell.CloseOverlay("leave");
            yield return null;
            Assert.IsTrue(_shell.ShowDialog("leave", dialog), "the id is free again while the old view still fades");
            yield return Settle();
            Assert.AreSame(_shell.Overlays, dialog.parent, "the exit's removal was cancelled");
            Assert.IsFalse(Hidden(dialog));
            Assert.AreEqual(1f, dialog.resolvedStyle.opacity, 0.01f);
            Assert.IsTrue(_shell.HandleBack(), "and back still closes it");
            yield return Settle();
            Assert.IsNull(dialog.parent);
        }

        [UnityTest]
        public IEnumerator BackAndCancelAgree()
        {
            yield return AtHome();
            int byCancel = 0, byBack = 0;
            var a = new RfDialog { Title = "Reset tab?" };
            a.cancelled += () => byCancel++;
            _shell.ShowDialog("a", a);
            yield return Settle();
            a.Decline();
            yield return Settle();
            Assert.AreEqual(1, byCancel);
            Assert.AreEqual(0, _shell.Stack.OverlayCount, "CANCEL closes by default");

            var b = new RfDialog { Title = "Reset tab?" };
            b.cancelled += () => byBack++;
            _shell.ShowDialog("b", b);
            yield return Settle();
            Assert.IsTrue(_shell.HandleBack());
            yield return Settle();
            Assert.AreEqual(1, byBack, "back on a Pop dialog runs the same cancelled handler once");
            Assert.AreEqual(0, _shell.Stack.OverlayCount);
        }

        [UnityTest]
        public IEnumerator ChromeFadesInsteadOfCutting()
        {
            yield return AtHome();
            _shell.Push("modes");
            yield return null;
            yield return null;
            yield return null;
            float mid = _shell.TopBand.resolvedStyle.opacity;
            Assert.IsFalse(Hidden(_shell.TopBand), "the band is in the tree at once");
            Assert.Less(mid, 1f, "and fading in, not cut in");
            yield return Settle();
            Assert.AreEqual(1f, _shell.TopBand.resolvedStyle.opacity, 0.01f);
            Assert.Greater(_shell.ChromeInsets.Top, UiGrid.TopBandTop, "insets follow the band");
        }

        [UnityTest]
        public IEnumerator ResetToMidTravelLandsAndUnlocks()
        {
            yield return AtHome();
            _shell.Push("lobby");
            yield return null;
            Assert.IsTrue(_shell.IsBusy);
            _shell.ResetTo("home");
            yield return Settle();
            Assert.AreSame(_home, _shell.Current);
            Assert.IsFalse(_shell.IsBusy, "an interrupted change never leaves the UI locked");
            Assert.IsFalse(Hidden(_home));
            Assert.IsFalse(RfMotion.IsInert(_home));
            Assert.IsFalse(RfMotion.IsInert(_shell.Screens));
            Assert.IsNull(_lobby.parent, "the screen that left the stack leaves the tree");

            _shell.Push("modes");
            yield return Settle();
            Assert.AreSame(_modes, _shell.Current, "navigation works after the interrupt");
        }

        [UnityTest]
        public IEnumerator ResetToClosesAnOpenDialog()
        {
            yield return AtHome();
            _shell.Push("lobby");
            yield return Settle();
            var dialog = new RfDialog { Title = "Close the room?" };
            Assert.IsTrue(_shell.ShowDialog("close-room", dialog));
            Assert.IsFalse(_shell.ShowDialog("close-room", new RfDialog()), "one dialog per id");
            yield return Settle();
            Assert.AreEqual(1, _shell.Overlays.childCount);

            _shell.ResetTo("home");
            yield return Settle();
            Assert.AreEqual(0, _shell.Stack.OverlayCount);
            Assert.IsNull(dialog.parent, "no dialog outlives the flow that opened it");
            Assert.AreEqual(0, _shell.Overlays.childCount);
        }

        [UnityTest]
        public IEnumerator BackOnAnAskDialogAsksIt()
        {
            yield return AtHome();
            var dialog = new RfDialog { Title = "Leave the room?" };
            int cancelled = 0;
            dialog.cancelled += () => cancelled++;
            _shell.ShowDialog("leave", dialog, UiBackPolicy.Ask);
            yield return Settle();
            Assert.IsTrue(_shell.HandleBack());
            Assert.AreEqual(1, cancelled, "with no backRequested handler, back is the dialog's CANCEL");
            Assert.AreEqual(0, _shell.Stack.OverlayCount, "and CANCEL closes it");

            var keep = new RfDialog { Title = "Leave the room?" };
            int asked = 0;
            keep.backRequested += () => asked++;
            _shell.ShowDialog("leave2", keep, UiBackPolicy.Ask);
            yield return Settle();
            Assert.IsTrue(_shell.HandleBack());
            Assert.AreEqual(1, asked);
            Assert.AreEqual(1, _shell.Stack.OverlayCount, "a dialog that handles back decides itself");
        }

        [UnityTest]
        public IEnumerator TheToastHostTakesNoTaps()
        {
            yield return AtHome();
            Assert.AreEqual(PickingMode.Ignore, _shell.Toasts.pickingMode);
            var toast = _shell.Toasts.Q(className: "rf-toast");
            Assert.AreEqual(PickingMode.Ignore, toast.pickingMode, "toasts never block a tap on the screen under them");
        }
            private static IEnumerator Wait(float seconds)
        {
            float until = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < until) yield return null;
        }

        [UnityTest]
        public IEnumerator APressThatBeganOnAnotherActionNeverCommits()
        {
            yield return AtHome();
            _shell.Push("lobby");
            yield return Settle();
            var p = _lobby.Primary;
            Send(_shell.PrimaryButton, EventType.MouseDown);
            // The last friend syncs under the finger: SHOW SYNC CODE becomes START MATCH.
            p.Text = "Start match";
            _lobby.Changed();
            Send(_shell.PrimaryButton, EventType.MouseUp);
            Assert.AreEqual(0, _lobby.Primaried, "a press aimed at SHOW SYNC CODE never starts the match");
            p.Text = "Show sync code";
            _lobby.Changed();
        }

        [UnityTest]
        public IEnumerator ThePrimaryTakesNoPressRightAfterItsActionChanges()
        {
            yield return AtHome();
            _shell.Push("lobby");
            yield return Settle();
            var p = _lobby.Primary;
            p.Text = "Start match";
            _lobby.Changed();
            Assert.IsTrue(_shell.PrimaryButton.Disarmed);
            Send(_shell.PrimaryButton, EventType.MouseDown);
            Assert.IsFalse(_shell.PrimaryButton.ClassListContains("rf-is-pressed"), "no pressed look while disarmed");
            Send(_shell.PrimaryButton, EventType.MouseUp);
            Assert.AreEqual(0, _lobby.Primaried, "a second tap of a double tap lands on nothing");
            yield return Wait(UiMotionSpec.PrimaryArm / 1000f + 0.1f);
            Send(_shell.PrimaryButton, EventType.MouseDown);
            Send(_shell.PrimaryButton, EventType.MouseUp);
            Assert.AreEqual(1, _lobby.Primaried, "armed again after 350 ms");
            p.Text = "Show sync code";
            _lobby.Changed();
        }

        [UnityTest]
        public IEnumerator APressThatBeganBlockedNeverCommits()
        {
            yield return AtHome();
            _shell.Push("lobby");
            yield return Settle();
            var p = _lobby.Primary;
            p.Disabled = true;
            p.DisabledReason = "Need 1 more player";
            _lobby.Changed();
            Send(_shell.PrimaryButton, EventType.MouseDown);
            // The player is reading why; the last friend joins before the finger lifts.
            p.Disabled = false;
            _lobby.Changed();
            Send(_shell.PrimaryButton, EventType.MouseUp);
            Assert.AreEqual(0, _lobby.Primaried, "a press that began on a disabled START MATCH never starts it");
            Send(_shell.PrimaryButton, EventType.MouseDown);
            Send(_shell.PrimaryButton, EventType.MouseUp);
            Assert.AreEqual(1, _lobby.Primaried, "the next press does");
        }

        [UnityTest]
        public IEnumerator ADialogTakesNoTapUntilItHasArrived()
        {
            yield return AtHome();
            var dialog = new RfDialog { Title = "Close the room?" };
            int confirmed = 0;
            dialog.confirmed += () => confirmed++;
            _shell.ShowDialog("close-room", dialog);
            var action = dialog.Q<RfButton>(className: "rf-btn--destructive");
            Send(action, EventType.MouseDown);
            Send(action, EventType.MouseUp);
            Assert.AreEqual(0, confirmed, "the double tap that opened it can't confirm it");
            yield return Settle();
            Assert.IsFalse(RfMotion.IsInertWithin(action));
            Send(action, EventType.MouseDown);
            Send(action, EventType.MouseUp);
            Assert.AreEqual(1, confirmed);
        }

        [UnityTest]
        public IEnumerator AnOverlayDimsTheScreenAndItsChromeNotJustTheCamera()
        {
            yield return AtHome();
            _shell.Push("lobby");
            yield return Settle();
            float veil = _shell.Veil.resolvedStyle.backgroundColor.a;
            var dialog = new RfDialog { Title = "Close the room?" };
            _shell.ShowDialog("close-room", dialog);
            yield return Settle();
            Assert.AreEqual(veil, _shell.Veil.resolvedStyle.backgroundColor.a, 0.01f, "the veil keeps the screen's scrim");
            Assert.AreEqual(UiLegibility.FocusScrim, dialog.resolvedStyle.backgroundColor.a, 0.02f, "the dialog's layer is the focus scrim, above the screens and chrome");
            Assert.AreEqual(1f, dialog.resolvedStyle.opacity, 0.01f, "the layer's opacity never animates");
            Assert.Greater(_shell.Overlays.parent.IndexOf(_shell.Overlays), _shell.Overlays.parent.IndexOf(_shell.Chrome));
        }

        [UnityTest]
        public IEnumerator AToastStillTimesOutAfterTheHostIsReattached()
        {
            yield return AtHome();
            double now = 0;
            _shell.Toasts.Clock = () => now;
            _shell.Toasts.Post(new UiToastKind("note", "Phone is hot"));
            var parent = _shell.Toasts.parent;
            int at = parent.IndexOf(_shell.Toasts);
            _shell.Toasts.RemoveFromHierarchy();
            yield return null;
            parent.Insert(at, _shell.Toasts);
            now = 10;
            yield return Wait(0.3f);
            Assert.IsNull(_shell.Toasts.Queue.Current, "the clock runs again after a re-attach");
        }

        [UnityTest]
        public IEnumerator ASheetSitsOnThePrimarysColumnsInsideTheSafeArea()
        {
            yield return AtHome();
            var sheet = new VisualElement();
            sheet.Add(new Label("TEAM DEATHMATCH"));
            var gap = new VisualElement();
            gap.style.flexGrow = 1;
            sheet.Add(gap);
            var resume = new RfButton("Resume", RfButtonVariant.Primary);
            sheet.Add(resume);
            _shell.ShowSheet("pause", sheet);
            yield return Settle();
            var g = _shell.Grid;
            var wb = sheet.worldBound;
            var st = sheet.resolvedStyle;
            Assert.AreEqual(g.ColumnStart(10), wb.xMin + st.borderLeftWidth + st.paddingLeft, 1f, "its content starts on the primary's first column");
            Assert.AreEqual(g.Right, wb.xMax - st.borderRightWidth - st.paddingRight, 1f, "and ends on the grid's edge, inside the safe inset");
            Assert.AreEqual(g.Width, wb.xMax, 1f, "the sheet itself runs to the screen's edge");
            Assert.AreEqual(g.ActionBarTop + UiGrid.ActionBarHeight, resume.worldBound.yMax, 1f, "its last button sits where the primary does");
        }

        [UnityTest]
        public IEnumerator AListThatHidesRowsSaysSoAndItsEndStartsOnARow()
        {
            yield return AtHome();
            var box = new VisualElement();
            box.style.position = Position.Absolute;
            box.style.left = 0f;
            box.style.top = 0f;
            box.style.width = 600f;
            box.style.height = 500f;
            var sv = new ScrollView(ScrollViewMode.Vertical)
            {
                verticalScrollerVisibility = ScrollerVisibility.Hidden,
                horizontalScrollerVisibility = ScrollerVisibility.Hidden,
            };
            sv.style.flexGrow = 1f;
            var rows = new VisualElement[9];
            for (int k = 0; k < 9; k++)
            {
                var row = rows[k] = new VisualElement();
                row.AddToClassList("rf-lrow");
                row.style.height = k < 8 ? 150f : 100f;
                row.style.flexShrink = 0f;
                row.Add(new Label("Row " + k));
                sv.Add(row);
            }
            box.Add(sv);
            var clip = new RfScrollClip();
            box.Add(clip);
            _go.GetComponent<UIDocument>().rootVisualElement.Add(box);
            yield return Settle();
            Assert.IsTrue(clip.MoreBelow, "rows wait below");
            Assert.IsTrue(clip.CueShown, "and the MORE cue says so");
            // Layout snaps to the panel's pixels (1.44 units here), so edges are a unit or two off 150k.
            Assert.AreEqual(rows[2].layout.yMin, sv.contentViewport.layout.height, 2f, "two whole rows, never a third cut short, and the cue's band under them");
            Assert.IsFalse(clip.TopShown, "at the top nothing waits above");
            Assert.IsTrue(clip.HidesAtRest, "the rest view hides rows");
            // The end is seen in the whole view, the band to the natural bottom (500 in the box, less anything
            // the panel's theme puts around the viewport): the row across the band's foot at the end goes by,
            // and the end pads just enough to put the next row's edge 56 under the view's top (the band and 8).
            // In a 500 view: 1300 less 500 puts row 5 (750 to 900) across 848, a pad of 44.
            float natural = clip.Natural;
            Assert.Greater(natural, 300f, "the viewport's natural box");
            float content = rows[8].layout.yMax, max = content - natural, edge = max + RfScrollClip.TopBand;
            float next = content;
            foreach (var r in rows)
                if (r.layout.yMin < edge - 0.5f && r.layout.yMax > edge + 0.5f) next = r.layout.yMax;
                else if (r.layout.yMin >= edge - 0.5f) next = Mathf.Min(next, r.layout.yMin);
            Assert.AreEqual(Mathf.Max(0f, next - RfScrollClip.CueBand - max), clip.EndPad, 3f,
                $"the end pads to the first row edge under the band (natural {natural:0.0})");
            float end = sv.contentContainer.layout.height - sv.contentViewport.layout.height;
            sv.scrollOffset = new Vector2(0f, end);
            yield return null;
            yield return null;
            yield return null;
            Assert.IsTrue(clip.AtEnd, "scrolled to its end");
            Assert.AreEqual(0f, clip.Raised, 0.5f, "the end lets the clip go");
            Assert.AreEqual(clip.Natural, sv.contentViewport.layout.height, 2f, "so the view runs from the band to its natural bottom");
            float off = sv.scrollOffset.y;
            VisualElement first = null;
            foreach (var r in rows)
                if (r.layout.yMin - off >= RfScrollClip.TopBand - 2f) { first = r; break; }
            Assert.IsNotNull(first, "a row starts under the band");
            float under = first.layout.yMin - off;
            Assert.IsTrue(under <= RfScrollClip.CueBand + 3f,
                $"scrolled to its end, a row starts under the top band, within its air ({under:0.0} under the view's top)");
            Assert.LessOrEqual(rows[8].layout.yMax - off, sv.contentViewport.layout.height + 2f,
                "and the rows after it are in view whole, down to the view's natural bottom");
            Assert.Greater(sv.contentViewport.layout.height - (rows[8].layout.yMax - off), -2f, "the last row whole");
            Assert.Less(sv.contentViewport.layout.height - (rows[8].layout.yMax - off), 150f + 2f,
                "and no room left under it for another row: the end shows as many as fit");
            Assert.IsTrue(clip.TopShown, "and the top band says rows wait above");
            Assert.IsFalse(clip.CueShown, "nothing waits below the end");
            sv.scrollOffset = new Vector2(0f, 600f);
            yield return null;
            yield return null;
            yield return null;
            Assert.IsFalse(clip.AtEnd, "scrolled back up");
            Assert.Greater(clip.Raised, RfScrollClip.CueBand - 1f, "the clip and the cue's band come back");
            Assert.IsTrue(clip.CueShown, "and the MORE cue with them");
            box.RemoveFromHierarchy();
        }

        [UnityTest]
        public IEnumerator AListThatShowsAllAtRestDoesNotMoveAtItsEnd()
        {
            // modes at 1334 x 750 LARGE: every card row in view at rest and no MORE cue, yet the end had padded
            // a whole row and scrolled the first one (the selected mode) under the band into blank space; then it
            // moved 13, the foot of the cards' wrap (its last row's margins) taken for content.
            yield return AtHome();
            var box = new VisualElement();
            box.style.position = Position.Absolute;
            box.style.left = 0f;
            box.style.top = 0f;
            box.style.width = 600f;
            box.style.height = 500f;
            var sv = new ScrollView(ScrollViewMode.Vertical)
            {
                verticalScrollerVisibility = ScrollerVisibility.Hidden,
                horizontalScrollerVisibility = ScrollerVisibility.Hidden,
            };
            sv.style.flexGrow = 1f;
            sv.contentContainer.style.paddingBottom = 28f;
            // The rows sit in a wrap whose own box runs 12 past the last one (as a wrap's last row's margins
            // do), and the wrap has a trailing margin of its own.
            var wrap = new VisualElement();
            wrap.style.flexShrink = 0f;
            wrap.style.paddingBottom = 12f;
            wrap.style.marginBottom = 12f;
            var rows = new VisualElement[3];
            for (int k = 0; k < 3; k++)
            {
                var row = rows[k] = new VisualElement();
                row.AddToClassList("rf-mode");
                row.style.height = 100f;
                row.style.flexShrink = 0f;
                row.Add(new Label("Mode " + k));
                wrap.Add(row);
            }
            sv.Add(wrap);
            box.Add(sv);
            var clip = new RfScrollClip();
            box.Add(clip);
            _go.GetComponent<UIDocument>().rootVisualElement.Add(box);
            yield return Settle();
            // The rows end 8 above the view's natural bottom; the wrap's foot runs 4 past it, and the trailing
            // margin and the container's padding 44 (500 in the box, less anything the panel's theme puts around
            // the viewport).
            float h = Mathf.Floor((clip.Natural - 8f) / 3f);
            foreach (var r in rows) r.style.height = h;
            yield return Settle();
            Assert.Greater(sv.contentContainer.layout.height - sv.contentViewport.layout.height, RfScrollClip.MinHidden,
                "the margin and padding make it scrollable");
            Assert.Greater(wrap.layout.yMax, clip.Natural, "and the wrap's own box runs past the view");
            Assert.IsFalse(clip.HidesAtRest, "all three rows are in view at rest");
            Assert.IsFalse(clip.CueShown, "and no MORE cue says otherwise");
            Assert.AreEqual(0f, clip.EndPad, 0.5f, "a list that hides nothing takes no end padding");
            float end = sv.contentContainer.layout.height - sv.contentViewport.layout.height;
            sv.scrollOffset = new Vector2(0f, Mathf.Max(0f, end));
            yield return null;
            yield return null;
            Assert.AreEqual(0f, sv.scrollOffset.y, 0.5f,
                "its end is where it rests (the wrap's foot, the trailing margin and the padding are not scrolled into)");
            Assert.IsFalse(clip.TopShown, "no top band over the first row");
            Assert.GreaterOrEqual(rows[0].worldBound.yMin, sv.contentViewport.worldBound.yMin - 0.5f,
                "the first row stays in view, its top edge too");
            box.RemoveFromHierarchy();
        }

        [UnityTest]
        public IEnumerator AScrolledEndNeverStartsInsideACard()
        {
            // names-2 at LARGEST: the side column's sheet card, taller than the view under the band, was cut in
            // half at the end where the pad snapped to a line of its text (and a pad over half the view was dropped).
            yield return AtHome();
            var box = new VisualElement();
            box.style.position = Position.Absolute;
            box.style.left = 0f;
            box.style.top = 0f;
            box.style.width = 600f;
            box.style.height = 500f;
            var sv = new ScrollView(ScrollViewMode.Vertical) { verticalScrollerVisibility = ScrollerVisibility.Hidden };
            sv.style.flexGrow = 1f;
            var card = new VisualElement();
            card.AddToClassList("rf-ecard");
            card.style.flexShrink = 0f;
            card.style.height = 400f;
            card.style.paddingTop = 16f;
            for (int k = 0; k < 8; k++)
            {
                var line = new Label("Line " + k);
                line.style.height = 40f;
                line.style.marginTop = k == 0 ? 0f : 8f;
                line.style.paddingTop = line.style.paddingBottom = 0f;
                line.style.marginBottom = 0f;
                card.Add(line);
            }
            sv.Add(card);
            var after = new VisualElement();
            after.style.flexShrink = 0f;
            after.style.height = 200f;
            after.style.marginTop = 24f;
            // What follows runs to the content's end (blank under the last ink is not content: a list whose
            // ink all fits the view does not scroll).
            var button = new Label("Play again");
            button.style.height = 200f;
            button.style.paddingTop = button.style.paddingBottom = 0f;
            after.Add(button);
            sv.Add(after);
            box.Add(sv);
            var clip = new RfScrollClip();
            box.Add(clip);
            _go.GetComponent<UIDocument>().rootVisualElement.Add(box);
            yield return Settle();
            float end = sv.contentContainer.layout.height - sv.contentViewport.layout.height;
            Assert.Greater(end, RfScrollClip.MinHidden, "the column scrolls");
            sv.scrollOffset = new Vector2(0f, end);
            yield return null;
            yield return null;
            var vb = sv.contentViewport.worldBound;
            var cb = card.worldBound;
            float bandBottom = vb.yMin + (clip.TopShown ? RfScrollClip.TopBand : 0f);
            Assert.IsTrue(cb.yMax <= bandBottom + 2f || cb.yMin >= bandBottom - 2f,
                $"the card is whole or out of view at the end, never cut (card {cb.yMin - vb.yMin:0.0} to {cb.yMax - vb.yMin:0.0}, band to {bandBottom - vb.yMin:0.0})");
            Assert.LessOrEqual(button.worldBound.yMax, vb.yMax + 1f, "and what follows it is in view");
            box.RemoveFromHierarchy();
        }

        [UnityTest]
        public IEnumerator AStandaloneDisabledControlSaysWhyUnderIt()
        {
            // A disabled segmented control or slider outside a list row drew no reason (spec P2: a disabled
            // control always says why); in a row, the row's description says it and no second line is drawn.
            yield return AtHome();
            var root = _go.GetComponent<UIDocument>().rootVisualElement;
            var col = new VisualElement();
            col.style.position = Position.Absolute;
            col.style.width = 600f;
            var seg = new RfSegmented { Options = "Off|UI|All", Selected = 1, Disabled = true, DisabledReason = "This phone can't vibrate" };
            var slider = new RfSlider { Value = 0.6f, Disabled = true, DisabledReason = "Set by the host" };
            col.Add(seg);
            col.Add(slider);
            // A control alone on a plate (the gallery's slider sample) takes its line under the plate, as the
            // bare segmented control does, never inside it.
            var plate = new VisualElement();
            plate.AddToClassList("rf-plate");
            var plated = new RfSlider { Value = 0.3f, Disabled = true, DisabledReason = "Set by the room" };
            plate.Add(plated);
            col.Add(plate);
            var row = new RfListRow { RowName = "Haptics" };
            var inRow = new RfSegmented { Options = "Off|On", Selected = 0, Disabled = true, DisabledReason = "Only in Cam Mode" };
            row.Add(inRow);
            col.Add(row);
            root.Add(col);
            yield return Settle();
            AssertReasonAfter(col, seg, "This phone can't vibrate");
            AssertReasonAfter(col, slider, "Set by the host");
            AssertReasonAfter(col, plate, "Set by the room");
            Assert.IsNull(plate.Q(className: "rf-reason"), "under the plate, not inside it");
            Assert.IsNull(row.Q(className: "rf-reason"), "in a list row the row's description gives the reason, once");
            Assert.IsTrue(row.ShowsReason, "the row's description says why");
            var rowLock = row.Q(className: "rf-lrow__lock");
            Assert.IsNotNull(rowLock, "after a lock");
            Assert.AreEqual(DisplayStyle.Flex, rowLock.resolvedStyle.display, "drawn while the row gives a reason");
            inRow.Disabled = false;
            yield return null;
            Assert.IsFalse(row.ShowsReason, "enabled again, the row's description is its own");
            Assert.AreEqual(DisplayStyle.None, rowLock.resolvedStyle.display, "and the lock goes");
            seg.Disabled = false;
            yield return null;
            var line = col[col.IndexOf(seg) + 1];
            Assert.AreEqual(DisplayStyle.None, line.resolvedStyle.display, "enabled again, the reason line goes");
            col.RemoveFromHierarchy();
        }

        [UnityTest]
        public IEnumerator AWideRowKeepsItsControlBesideItsTextWhileTheTextFits()
        {
            // At LARGE settings stacked rows whose text and control fit side by side with 230 to spare (two
            // rows of five in view). A wide row stacks only when its name does not fit on one line beside the
            // control column, or its description takes more than two lines there, and a list's wide rows go
            // together, so their controls keep one column.
            yield return AtHome();
            var root = _shell.Root; // the themed root: the v2 sheets apply under it
            var col = new VisualElement();
            col.AddToClassList("rf-v2");
            col.AddToClassList("rf-text--xl");
            col.style.position = Position.Absolute;
            col.style.width = 1500f;
            var rows = new List<RfListRow>();
            foreach (var (name, desc) in new[] { ("Fire hand", "The fire button sits under this thumb."), ("Vibration", "Off, menus only, or menus and the match.") })
            {
                var r = new RfListRow { RowName = name, Description = desc, Wide = true };
                r.Add(new RfSegmented { Options = "Left|Right", Selected = 1 });
                rows.Add(r);
                col.Add(r);
            }
            root.Add(col);
            yield return Settle();
            foreach (var r in rows)
            {
                Assert.IsFalse(r.Stacked, r.RowName + ": its text fits beside the control");
                var ctl = r.Q(className: "rf-lrow__ctl");
                Assert.AreEqual(RfListRow.WideColumn(true), ctl.layout.width, 1f, "the LARGEST control column");
                Assert.Greater(ctl.worldBound.xMin, r.Q(className: "rf-lrow__text").worldBound.xMax - 1f, "beside its text");
            }
            var longDesc = string.Join(" ", System.Linq.Enumerable.Repeat("Says what this does in more words than the column holds.", 4));
            var wordy = new RfListRow { RowName = "Team markers", Description = longDesc, Wide = true };
            wordy.Add(new RfSegmented { Options = "Standard|Bold", Selected = 0 });
            col.Add(wordy);
            yield return Settle();
            Assert.IsTrue(wordy.Stacked, "a description of more than two lines beside the column stacks its row");
            foreach (var r in rows) Assert.IsTrue(r.Stacked, r.RowName + ": the list's wide rows stack together");
            wordy.Description = "Bigger marks.";
            yield return Settle();
            Assert.IsFalse(wordy.Stacked, "short again, the row goes back beside its control");
            foreach (var r in rows) Assert.IsFalse(r.Stacked, r.RowName + ": and so do its siblings");
            col.RemoveFromHierarchy();
        }

        [UnityTest]
        public IEnumerator TheJoinStepperKeepsItsWidthFromSyncingToReady()
        {
            // SYNCED is narrower than SYNCING: the READY plate was 14 units narrower and, right-anchored,
            // moved. The third step's label is as wide as its wider word in every state.
            yield return AtHome();
            var root = _shell.Root; // the themed root: the v2 sheets apply under it
            var col = new VisualElement();
            col.style.position = Position.Absolute;
            col.style.alignItems = Align.FlexStart;
            var steppers = new List<RfProgressStepper>();
            for (int step = 0; step <= 4; step++)
            {
                var p = new RfProgressStepper { Step = step, Sync = 6 };
                steppers.Add(p);
                col.Add(p);
            }
            root.Add(col);
            yield return Settle();
            for (int k = 1; k < steppers.Count; k++)
            {
                Assert.AreEqual(steppers[0].SyncLabelWidth, steppers[k].SyncLabelWidth, 0.5f, "step " + k + ": the third label keeps its width");
                Assert.AreEqual(steppers[0].layout.width, steppers[k].layout.width, 0.5f, "step " + k + ": and so does the stepper");
            }
            col.RemoveFromHierarchy();
        }

        private static void AssertReasonAfter(VisualElement parent, VisualElement control, string reason)
        {
            int at = parent.IndexOf(control) + 1;
            Assert.Less(at, parent.childCount, "a reason line follows the control");
            var line = parent[at];
            Assert.IsTrue(line.ClassListContains("rf-reason"), "the control's next sibling is its reason line");
            Assert.AreEqual(DisplayStyle.Flex, line.resolvedStyle.display, "and it is drawn");
            var text = line.Q<Label>(className: "rf-reason__text");
            Assert.IsNotNull(text, "with the reason in body copy");
            Assert.AreEqual(UiText.Keep(reason), text.text, "the reason as given");
            Assert.Greater(text.worldBound.height, 1f, "laid out, not empty");
        }

        [UnityTest]
        public IEnumerator TextUnderAFadeEndsWithItsTopEdgeBetweenTwoLines()
        {
            // The licences at LARGEST, scrolled to the end, showed the bottom half of a line under the top edge.
            var box = new VisualElement();
            box.style.position = Position.Absolute;
            box.style.left = 0f;
            box.style.top = 0f;
            box.style.width = 600f;
            box.style.height = 311f;
            var sv = new ScrollView(ScrollViewMode.Vertical) { verticalScrollerVisibility = ScrollerVisibility.Hidden };
            sv.style.flexGrow = 1f;
            // Sized here, not by a class: the shell's style sheets are not on this box.
            var labels = new Label[12];
            for (int k = 0; k < labels.Length; k++)
            {
                var l = labels[k] = new Label("Permission is hereby granted, free of charge, to any person obtaining a copy of this software, to deal in it without restriction " + k);
                l.style.fontSize = 28f;
                l.style.whiteSpace = WhiteSpace.Normal;
                l.style.marginBottom = 13f;
                sv.Add(l);
            }
            box.Add(sv);
            var fade = new RfScrollFade();
            box.Add(fade);
            _go.GetComponent<UIDocument>().rootVisualElement.Add(box);
            yield return Settle();
            Assert.IsTrue(fade.MoreBelow, "text waits below");
            float end = sv.contentContainer.layout.height - sv.contentViewport.layout.height;
            Assert.Greater(end, 0f, "the text is longer than the view");
            Assert.LessOrEqual(fade.EndPad, sv.contentViewport.layout.height * 0.5f + 0.5f, "the pad never takes more than half the view");
            float top = sv.contentContainer.worldBound.yMin;
            foreach (var l in labels)
            {
                float y0 = l.worldBound.yMin + l.resolvedStyle.paddingTop - top;
                float y1 = l.worldBound.yMax - l.resolvedStyle.paddingBottom - top;
                float one = l.MeasureTextSize("Hg", 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).y;
                int n = Mathf.Max(1, Mathf.RoundToInt((y1 - y0) / one));
                float h = (y1 - y0) / n;
                for (int k = 0; k < n; k++)
                {
                    float a = y0 + k * h, b = a + h;
                    Assert.IsFalse(a < end - 2f && b > end + 2f, $"the end's top edge ({end:0.0}) cuts a line ({a:0.0} to {b:0.0})");
                }
            }
            sv.scrollOffset = new Vector2(0f, end);
            yield return null;
            yield return null;
            Assert.IsFalse(fade.MoreBelow, "nothing waits below the end");
            box.RemoveFromHierarchy();
        }
    }
}
