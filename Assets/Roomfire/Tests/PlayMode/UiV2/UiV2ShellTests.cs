using System.Collections;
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
    /// Home hands back to the system, chrome follows the screen, the toast host coalesces, the nav lock
    /// drops a double tap, an interrupting ResetTo lands and unlocks, and no dialog outlives its flow.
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
            protected override void OnEnter() => Entered++;
            protected override void OnExit() => Exited++;
            protected override void OnPrimary() => Primaried++;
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

        /// <summary>Waits past the longest transition (240 ms push) and its fallback.</summary>
        private static IEnumerator Settle()
        {
            float until = Time.realtimeSinceStartup + 0.5f;
            while (Time.realtimeSinceStartup < until) yield return null;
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
            Assert.AreEqual("Dana and 2 others joined", host.Queue.Current.Text);
            var title = host.Q<Label>(className: "rf-toast__title");
            Assert.AreEqual("DANA AND 2 OTHERS JOINED", title.text);
        }
        [UnityTest]
        public IEnumerator TheNavLockDropsASecondPushInTheSameFrame()
        {
            yield return AtHome();
            _shell.Push("lobby");
            _shell.Push("modes");
            Assert.IsTrue(_shell.IsBusy);
            Assert.IsTrue(_shell.HandleBack(), "back mid-travel is consumed");
            yield return Settle();
            Assert.AreSame(_lobby, _shell.Current, "a double tap moves one screen");
            Assert.AreEqual(2, _shell.Stack.Count);
            Assert.IsNull(_modes.parent);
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
            Assert.AreEqual(1, _shell.Stack.OverlayCount, "the dialog decides; back alone does not close it");
        }

        [UnityTest]
        public IEnumerator TheToastHostTakesNoTaps()
        {
            yield return AtHome();
            Assert.AreEqual(PickingMode.Ignore, _shell.Toasts.pickingMode);
            var toast = _shell.Toasts.Q(className: "rf-toast");
            Assert.AreEqual(PickingMode.Ignore, toast.pickingMode, "toasts never block a tap on the screen under them");
        }
    }
}
