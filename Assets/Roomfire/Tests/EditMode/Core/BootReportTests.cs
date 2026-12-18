using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class BootReportTests
    {
        [Test]
        public void PanelShowsUntilTheUiIsUpThenHides()
        {
            var r = new BootReport();
            Assert.That(r.PanelVisible, Is.True);
            r.BeginStage("ui");
            Assert.That(r.Stage, Is.EqualTo("ui"));
            r.SetUiReady();
            Assert.That(r.PanelVisible, Is.False);
            Assert.That(r.Stage, Is.EqualTo("ready"));
        }

        [Test]
        public void ABootErrorKeepsThePanelUpAfterTheUi()
        {
            var r = new BootReport();
            r.BeginStage("weapon");
            r.FailStage("weapon", "NullReferenceException");
            r.SetUiReady();
            Assert.That(r.PanelVisible, Is.True);
            Assert.That(r.FailedStages, Is.EqualTo(1));
            StringAssert.Contains("Failed stages: weapon", r.Text);
            StringAssert.Contains("weapon: NullReferenceException", r.Text);
        }

        [Test]
        public void ErrorsAfterBootAreKeptButDoNotCoverTheGame()
        {
            var r = new BootReport();
            r.SetUiReady();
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
            Assert.That(BootReport.ArNotice(ArStatus.SessionTracking, CameraAccess.Granted, true, 100f), Is.Null);
            // Initializing means frames arrive (low light, featureless wall): the camera image shows.
            Assert.That(BootReport.ArNotice(ArStatus.SessionInitializing, CameraAccess.Granted, true, 100f), Is.Null);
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
