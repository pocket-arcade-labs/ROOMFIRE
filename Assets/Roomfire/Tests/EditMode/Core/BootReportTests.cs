using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class BootReportTests
    {
        private static void Frames(BootReport r, int n)
        {
            for (int i = 0; i < n; i++) r.FrameRendered();
        }

        /// <summary>Layout plus enough rendered frames for the UI to count as on screen.</summary>
        private static void UiUp(BootReport r)
        {
            r.SetUiLaidOut();
            Frames(r, BootReport.UiReadyFrames);
        }

        [Test]
        public void PanelShowsUntilTheUiIsUpThenHides()
        {
            var r = new BootReport();
            Assert.That(r.PanelVisible, Is.True);
            r.BeginStage("ui");
            Assert.That(r.Stage, Is.EqualTo("ui"));
            UiUp(r);
            Assert.That(r.PanelVisible, Is.False);
            Assert.That(r.Stage, Is.EqualTo("ready"));
        }

        [Test]
        public void LayoutAloneIsNotOnScreen()
        {
            var r = new BootReport();
            Frames(r, 50); // frames before layout do not count
            r.SetUiLaidOut();
            Assert.That(r.UiReady, Is.False);
            Assert.That(r.PanelVisible, Is.True);
            Frames(r, BootReport.UiReadyFrames - 1);
            Assert.That(r.UiReady, Is.False);
            r.FrameRendered();
            Assert.That(r.UiReady, Is.True);
        }

        [Test]
        public void ARenderErrorAfterLayoutIsABootError()
        {
            // Release: a render exception between layout and the first drawn frames.
            var r = new BootReport();
            r.SetUiLaidOut();
            r.RecordError("RenderGraph execution failed", null, exception: true);
            Assert.That(r.BootError, Is.True);
            Frames(r, BootReport.UiReadyFrames);
            Assert.That(r.PanelVisible, Is.False);
            Assert.That(r.BannerVisible, Is.True);
            StringAssert.Contains("RenderGraph execution failed", r.Banner);
        }

        [Test]
        public void ExceptionsCountUntilTheSettleWindowEnds()
        {
            var r = new BootReport();
            UiUp(r);
            r.RecordError("plain error", null);
            Assert.That(r.BootError, Is.False);
            Frames(r, BootReport.SettleFrames);
            Assert.That(r.Settled, Is.True);
            r.RecordError("late exception", null, exception: true);
            Assert.That(r.BootError, Is.False);

            var early = new BootReport();
            UiUp(early);
            early.RecordError("early exception", null, exception: true);
            Assert.That(early.BootError, Is.True);
        }

        [Test]
        public void ReleaseIgnoresPlainErrorsVerboseShowsThem()
        {
            var release = new BootReport();
            release.RecordError("plugin warning logged as error", null);
            UiUp(release);
            Assert.That(release.BootError, Is.False);
            Assert.That(release.PanelVisible, Is.False);
            Assert.That(release.BannerVisible, Is.False);
            Assert.That(release.Banner, Is.Null);

            var dev = new BootReport();
            dev.SetVerbose(true);
            dev.RecordError("plugin warning logged as error", null);
            UiUp(dev);
            Assert.That(dev.BootError, Is.True);
            Assert.That(dev.PanelVisible, Is.True);
            Assert.That(dev.BannerVisible, Is.False);
        }

        [Test]
        public void ABootErrorKeepsThePanelUpAfterTheUi()
        {
            var r = new BootReport();
            r.BeginStage("weapon");
            r.SetVerbose(true);
            r.FailStage("weapon", "NullReferenceException");
            UiUp(r);
            Assert.That(r.PanelVisible, Is.True);
            Assert.That(r.FailedStages, Is.EqualTo(1));
            StringAssert.Contains("Failed stages (1): weapon", r.Text);
            StringAssert.Contains("[weapon] NullReferenceException", r.Text);
        }

        [Test]
        public void ErrorsAfterBootAreKeptButDoNotCoverTheGame()
        {
            var r = new BootReport();
            r.SetVerbose(true);
            UiUp(r);
            r.RecordError("late", "at A\nat B\nat C\nat D\nat E");
            Assert.That(r.PanelVisible, Is.False);
            Assert.That(r.ErrorCount, Is.EqualTo(1));
            Assert.That(r.FirstError, Is.EqualTo("late\nat A\nat B\nat C"));
            r.RecordError("second", null);
            Assert.That(r.FirstError, Does.StartWith("late"));
            Assert.That(r.ErrorCount, Is.EqualTo(2));
        }

        [Test]
        public void LongErrorsAreCut()
        {
            var r = new BootReport();
            r.RecordError(new string('x', 2000), null);
            Assert.That(r.FirstError.Length, Is.EqualTo(BootReport.MaxErrorLength + 3));
        }

        [Test]
        public void LongPressHidesAndBringsBack()
        {
            var r = new BootReport();
            r.BeginStage("x");
            r.FailStage("x", "boom");
            Assert.That(r.PanelVisible, Is.True);
            r.TogglePinned();
            Assert.That(r.PanelVisible, Is.False);
            r.TogglePinned();
            Assert.That(r.PanelVisible, Is.True);
            Assert.That(r.Pinned, Is.True);
        }

        [Test]
        public void LongPressHidesTheBanner()
        {
            var r = new BootReport();
            r.BeginStage("x");
            r.FailStage("x", "boom");
            UiUp(r);
            Assert.That(r.BannerVisible, Is.True);
            r.TogglePinned();
            Assert.That(r.BannerVisible, Is.False);
            Assert.That(r.PanelVisible, Is.False);
            r.TogglePinned();
            Assert.That(r.PanelVisible, Is.True);
        }

        [Test]
        public void ErrorsDoNotRecomputeTheNotice()
        {
            var r = new BootReport();
            r.RequestSession();
            r.SetSecondsWithoutFrames(BootReport.ArStartTimeout);
            string n = r.Notice;
            Assert.That(n, Does.Contain("no picture yet"));
            r.RecordError("spam", null);
            Assert.That(ReferenceEquals(n, r.Notice), Is.True);
        }

        [Test]
        public void AFrameEndsTheNoFramesNotice()
        {
            var r = new BootReport();
            r.SetAr(ArStatus.SessionTracking);
            r.RequestSession();
            r.SetSecondsWithoutFrames(BootReport.ArStartTimeout + 1f);
            // Tracking without a camera image is still a black room.
            Assert.That(r.Notice, Does.Contain("no picture yet"));
            r.SetFrameArrived();
            Assert.That(r.Notice, Is.Null);
            StringAssert.Contains("camera frames arriving", r.Text);
        }

        [Test]
        public void TextIsRebuiltOnlyOnChange()
        {
            var r = new BootReport();
            string a = r.Text;
            Assert.That(ReferenceEquals(a, r.Text), Is.True);
            r.SetAr(ArStatus.SessionTracking);
            Assert.That(ReferenceEquals(a, r.Text), Is.False);
            StringAssert.Contains("AR: tracking", r.Text);
            int v = r.Version;
            r.SetAr(ArStatus.SessionTracking);
            r.SetSecondsWithoutFrames(1f);
            r.SetSecondsWithoutFrames(2f);
            Assert.That(r.Version, Is.EqualTo(v));
        }

        [Test]
        public void NoNoticeWhileAllIsWell()
        {
            Assert.That(BootReport.ArNotice(ArStatus.None, CameraAccess.Unknown, false, 0f), Is.Null);
            Assert.That(BootReport.ArNotice(ArStatus.Ready, CameraAccess.Granted, false, 100f), Is.Null);
            // A session that does not start is told on the home screen, not by this card (DECISIONS 167).
            Assert.That(BootReport.ArNotice(ArStatus.NeedsInstall, CameraAccess.Unknown, false, 0f), Is.Null);
            Assert.That(BootReport.ArNotice(ArStatus.NeedsInstall, CameraAccess.Granted, true, 1f), Is.Null);
            Assert.That(BootReport.ArNotice(ArStatus.Unsupported, CameraAccess.Granted, false, 100f), Is.Null);
            // Frames arrived (the host passes 0): no notice, whatever the tracking state.
            Assert.That(BootReport.ArNotice(ArStatus.SessionTracking, CameraAccess.Granted, true, 0f), Is.Null);
            Assert.That(BootReport.ArNotice(ArStatus.SessionInitializing, CameraAccess.Granted, true, 0f), Is.Null);
        }

        [Test]
        public void NoticesForEveryWayARCanFail()
        {
            Assert.That(BootReport.ArNotice(ArStatus.Ready, CameraAccess.Denied, true, 0f), Does.Contain("Camera access is off"));
            // Denied before any camera mode: the menu says nothing yet.
            Assert.That(BootReport.ArNotice(ArStatus.Ready, CameraAccess.Denied, false, 0f), Is.Null);
            Assert.That(BootReport.ArNotice(ArStatus.Ready, CameraAccess.Granted, true, BootReport.ArStartTimeout - 0.1f), Is.Null);
            Assert.That(BootReport.ArNotice(ArStatus.Ready, CameraAccess.Granted, true, BootReport.ArStartTimeout), Does.Contain("no picture yet"));
            // Only a test build points a person to our own papers.
            Assert.That(BootReport.ArNotice(ArStatus.Ready, CameraAccess.Granted, true, BootReport.ArStartTimeout), Does.Not.Contain("docs/"));
            Assert.That(BootReport.ArNotice(ArStatus.Ready, CameraAccess.Granted, true, BootReport.ArStartTimeout, true), Does.Contain("state: ready"));
        }

        [Test]
        public void ATappedNoticeStaysAwayUntilItChanges()
        {
            var r = new BootReport();
            r.SetAr(ArStatus.Ready);
            r.SetSecondsWithoutFrames(BootReport.ArStartTimeout);
            Assert.That(r.Notice, Is.Null);
            r.RequestSession();
            Assert.That(r.Notice, Does.Contain("no picture yet"));
            r.DismissNotice();
            Assert.That(r.Notice, Is.Null);
            r.SetCamera(CameraAccess.Denied);
            Assert.That(r.Notice, Does.Contain("Camera access is off"));
        }

        [Test]
        public void ASessionThatDidNotStartLeavesNoNotice()
        {
            var r = new BootReport();
            r.SetAr(ArStatus.Ready);
            r.RequestSession();
            r.SetSecondsWithoutFrames(BootReport.ArStartTimeout);
            Assert.That(r.Notice, Is.Not.Null);
            r.DropSession();
            Assert.That(r.Notice, Is.Null);
            StringAssert.Contains("session not started", r.Text);
            // Asked for once more, the wait starts at zero.
            r.RequestSession();
            Assert.That(r.Notice, Is.Null);
        }

        // Build #9 on device: three stages failed and the overlay named them run together and showed
        // only the XR log line logged before any of them (DECISIONS 83).
        private const string Nre = "NullReferenceException: Object reference not set to an instance of an object";

        [Test]
        public void EachFailedStageShowsItsOwnError()
        {
            var r = new BootReport();
            r.SetVerbose(true);
            r.RecordError("Failed to load session subsystem.", "UnityEngine.XR.Management.XRManagerSettings:InitializeLoaderSync()");
            r.BeginStage("weapon");
            r.BeginStage("defend the room");
            r.RecordError("Can't add component 'UIDocument' to UI because such a component is already added to the game object!", null);
            r.FailStage("defend the room", Nre, "Roomfire.UI.PveHud.Init (Roomfire.GameConfig config)\nRoomfire.GameRoot.<Awake>b__1()\nRoomfire.GameRoot.Stage()\nRoomfire.GameRoot.Awake()");
            r.RecordError("[ROOMFIRE] Boot stage 'defend the room' failed", null); // the host's own log of it
            r.BeginStage("multiplayer");
            r.FailStage("multiplayer", "InvalidOperationException: MpHud needs its own GameObject", "Roomfire.UI.UiDocuments.Add ()");
            r.BeginStage("pause sheet");

            string text = r.Text;
            StringAssert.Contains("Failed stages (2): defend the room, multiplayer\n", text);
            StringAssert.Contains("[defend the room] " + Nre + "\nRoomfire.UI.PveHud.Init (Roomfire.GameConfig config)", text);
            StringAssert.Contains("logged before: Can't add component 'UIDocument'", text);
            StringAssert.Contains("[multiplayer] InvalidOperationException: MpHud needs its own GameObject", text);
            // Only the top three frames are kept.
            Assert.That(r.StageError("defend the room"), Does.Not.Contain("GameRoot.Awake"));
            Assert.That(r.StageError("weapon"), Is.Null);
            Assert.That(r.StageError("pause sheet"), Is.Null);
            // The stage's own failure log is not "logged before" it, and other stages log nothing.
            Assert.That(r.StageLog("multiplayer"), Is.Null);
            Assert.That(r.StageLog("weapon"), Is.Null);
            // The first error overall is still the first one logged.
            Assert.That(r.FirstError, Does.StartWith("Failed to load session subsystem."));
        }

        [Test]
        public void ManyFailedStagesStayReadable()
        {
            var r = new BootReport();
            for (int i = 0; i < BootReport.MaxDetailedStages + 2; i++)
            {
                r.BeginStage("s" + i);
                r.FailStage("s" + i, "E" + i);
            }
            StringAssert.Contains("[s" + (BootReport.MaxDetailedStages - 1) + "] E", r.Text);
            StringAssert.DoesNotContain("[s" + BootReport.MaxDetailedStages + "]", r.Text);
            StringAssert.Contains("more failed stages", r.Text);
        }

        [Test]
        public void AnErrorEveryFrameIsOneLineWithACount()
        {
            var r = new BootReport();
            r.SetVerbose(true);
            r.RecordError("first", null);
            for (int i = 0; i < 1500; i++)
            {
                r.RecordError(Nre, "Roomfire.UI.PveHud.Update ()\nUnityEngine.Debug:LogException", exception: true);
                r.RecordError(Nre, "Roomfire.UI.MpHud.Update ()\nUnityEngine.Debug:LogException", exception: true);
            }
            Assert.That(r.ErrorCount, Is.EqualTo(3001));
            // Same message from two places: two errors.
            Assert.That(r.CountOf(Nre, "Roomfire.UI.PveHud.Update ()"), Is.EqualTo(1500));
            Assert.That(r.CountOf(Nre, "Roomfire.UI.MpHud.Update ()"), Is.EqualTo(1500));
            Assert.That(r.MostRepeated(out int count), Does.Contain("PveHud.Update"));
            Assert.That(count, Is.EqualTo(1500));
            string text = r.Text;
            StringAssert.Contains("Errors logged: 3001. First:\nfirst\n", text);
            StringAssert.Contains("Most repeated (1500 times):\n" + Nre + "\nRoomfire.UI.PveHud.Update ()", text);
            StringAssert.Contains("Different errors: 3", text);
        }

        [Test]
        public void ARepeatedErrorReusesItsStoredText()
        {
            var r = new BootReport();
            r.RecordError(Nre, "A.Update ()");
            r.RecordError(Nre, "A.Update ()");
            string a = r.MostRepeated(out _);
            r.RecordError(Nre, "A.Update ()");
            Assert.That(ReferenceEquals(a, r.MostRepeated(out int count)), Is.True);
            Assert.That(count, Is.EqualTo(3));
            // A single error is not "repeated".
            var once = new BootReport();
            once.RecordError("x", null);
            Assert.That(once.MostRepeated(out int none), Is.Null);
            Assert.That(none, Is.EqualTo(0));
        }

        [Test]
        public void DistinctErrorsBeyondTheTableAreCountedAsOthers()
        {
            var r = new BootReport();
            for (int i = 0; i < BootReport.MaxDistinctErrors + 3; i++) r.RecordError("e" + i, null);
            Assert.That(r.OtherErrors, Is.EqualTo(3));
            Assert.That(r.ErrorCount, Is.EqualTo(BootReport.MaxDistinctErrors + 3));
            StringAssert.Contains("Different errors: " + (BootReport.MaxDistinctErrors + 1) + " or more", r.Text);
        }

        [Test]
        public void StoppedFrameUpdatesAreListed()
        {
            var r = new BootReport();
            r.RecordFrameFault("PveHud.Update");
            r.RecordFrameFault("MpHud.Update");
            Assert.That(r.FrameFaults, Is.EqualTo(2));
            Assert.That(r.BootError, Is.True);
            StringAssert.Contains("Stopped after an error (so it does not repeat every frame): PveHud.Update, MpHud.Update", r.Text);

            var late = new BootReport();
            UiUp(late);
            Frames(late, BootReport.SettleFrames);
            late.RecordFrameFault("MpFlow.LateUpdate");
            Assert.That(late.BootError, Is.False);
            StringAssert.Contains("MpFlow.LateUpdate", late.Text);
        }

        [Test]
        public void XrLineShowsWhenSet()
        {
            var r = new BootReport();
            StringAssert.DoesNotContain("XR:", r.Text);
            r.SetXr("ARKitLoader, session subsystem NO, camera subsystem NO");
            StringAssert.Contains("XR: ARKitLoader, session subsystem NO", r.Text);
        }

        [Test]
        public void TheGpuIsNamedOnceItDrew()
        {
            var r = new BootReport();
            StringAssert.DoesNotContain("Graphics:", r.Text);
            r.SetGraphics("Vulkan, Mali-G78, 4 samples a pixel, the screen's buffer 1");
            StringAssert.Contains("Graphics: Vulkan, Mali-G78", r.Text);
            r.SetSound(48000, 4, 512);
            StringAssert.Contains("Sound: 48000 Hz, 4 blocks of 512 (42 ms)", r.Text);
            r.SetStorage(3_214_999_999);
            StringAssert.Contains("Storage: 3214 MB free", r.Text);
            r.SetStorage(-1);
            StringAssert.Contains("Storage: not known", r.Text);
        }

        [Test]
        public void TheBannerNamesTheFirstFailedStage()
        {
            var r = new BootReport();
            r.RecordError("an earlier plain error", null);
            r.BeginStage("pause sheet");
            r.FailStage("pause sheet", Nre, "Roomfire.UI.PauseSheet.Init ()");
            UiUp(r);
            Assert.That(r.Banner, Does.Contain("pause sheet: NullReferenceException"));
        }

        [Test]
        public void AnErrorRepeatingEveryFrameDoesNotRebuildTheBanner()
        {
            var r = new BootReport();
            r.BeginStage("pause sheet");
            r.FailStage("pause sheet", Nre, "Roomfire.UI.PauseSheet.Init ()");
            UiUp(r);
            string first = r.Banner;
            for (int i = 0; i < 5; i++) r.RecordError(Nre, "Some.Update ()", exception: true);
            Assert.That(ReferenceEquals(first, r.Banner), Is.True);
            // A new failed stage is news: the banner is rebuilt (it still names the first one).
            r.BeginStage("multiplayer");
            r.FailStage("multiplayer", Nre, "Roomfire.Multiplayer.MpFlow.Init ()");
            Assert.That(ReferenceEquals(first, r.Banner), Is.False);
            Assert.That(r.Banner, Does.Contain("pause sheet"));
        }
    }
}
