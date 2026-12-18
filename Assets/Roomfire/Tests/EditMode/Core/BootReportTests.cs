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
            StringAssert.Contains("Failed stages: weapon", r.Text);
            StringAssert.Contains("weapon: NullReferenceException", r.Text);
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
            Assert.That(n, Does.Contain("no image"));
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
            Assert.That(r.Notice, Does.Contain("state: tracking"));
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
            // Frames arrived (the host passes 0): no notice, whatever the tracking state.
            Assert.That(BootReport.ArNotice(ArStatus.SessionTracking, CameraAccess.Granted, true, 0f), Is.Null);
            Assert.That(BootReport.ArNotice(ArStatus.SessionInitializing, CameraAccess.Granted, true, 0f), Is.Null);
        }

        [Test]
        public void NoticesForEveryWayARCanFail()
        {
            Assert.That(BootReport.ArNotice(ArStatus.Unsupported, CameraAccess.Unknown, false, 0f), Does.Contain("cannot run AR"));
            Assert.That(BootReport.ArNotice(ArStatus.NeedsInstall, CameraAccess.Unknown, false, 0f), Does.Contain("Google Play Services for AR"));
            Assert.That(BootReport.ArNotice(ArStatus.Ready, CameraAccess.Denied, true, 0f), Does.Contain("Camera access is off"));
            // Denied before any camera mode: the menu says nothing yet.
            Assert.That(BootReport.ArNotice(ArStatus.Ready, CameraAccess.Denied, false, 0f), Is.Null);
            Assert.That(BootReport.ArNotice(ArStatus.Ready, CameraAccess.Granted, true, BootReport.ArStartTimeout - 0.1f), Is.Null);
            Assert.That(BootReport.ArNotice(ArStatus.Ready, CameraAccess.Granted, true, BootReport.ArStartTimeout), Does.Contain("state: ready"));
        }

        [Test]
        public void ATappedNoticeStaysAwayUntilItChanges()
        {
            var r = new BootReport();
            r.SetAr(ArStatus.NeedsInstall);
            Assert.That(r.Notice, Is.Not.Null);
            r.DismissNotice();
            Assert.That(r.Notice, Is.Null);
            r.SetAr(ArStatus.Unsupported);
            Assert.That(r.Notice, Does.Contain("cannot run AR"));
        }
    }
}
