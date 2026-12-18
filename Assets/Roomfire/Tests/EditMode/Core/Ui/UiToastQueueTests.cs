using System.Collections.Generic;
using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class UiToastQueueTests
    {
        private static readonly UiToastKind Joined = new UiToastKind("lobby.join", "{0} joined", "{0} and {1} joined", "{0} and {1} others joined");
        private static readonly UiToastKind Hot = new UiToastKind("thermal", "PHONE IS HOT", isWarning: true);
        private static readonly UiToastKind Undo = new UiToastKind("undo", "Tab reset", fixedSeconds: 5);

        [Test]
        public void DurationIsBasePlusSixtyMillisecondsACharacterCappedAtSix()
        {
            Assert.That(UiToastQueue.DurationFor(0), Is.EqualTo(2.5).Within(1e-9));
            Assert.That(UiToastQueue.DurationFor(10), Is.EqualTo(3.1).Within(1e-9));
            Assert.That(UiToastQueue.DurationFor(58), Is.EqualTo(5.98).Within(1e-9));
            Assert.That(UiToastQueue.DurationFor(59), Is.EqualTo(6.0).Within(1e-9));
            Assert.That(UiToastQueue.DurationFor(500), Is.EqualTo(6.0));
        }

        [Test]
        public void ToastDurationCountsBothLines()
        {
            var q = new UiToastQueue();
            var t = q.Post(Hot, 0, detail: "Effects lowered. Take a break soon.");
            Assert.That(t.Duration, Is.EqualTo(UiToastQueue.DurationFor("PHONE IS HOT".Length + "Effects lowered. Take a break soon.".Length)).Within(1e-9));
            Assert.That(q.Post(Undo, 0).Duration, Is.EqualTo(5.0));
        }

        [Test]
        public void SameKindCoalescesIntoTheToastOnScreen()
        {
            var q = new UiToastQueue();
            var changes = new List<UiToastChange>();
            q.Changed += (c, _) => changes.Add(c);
            var t = q.Post(Joined, 0.0, "DANA");
            Assert.That(t.Text, Is.EqualTo("DANA joined"));
            Assert.That(q.Post(Joined, 1.0, "NOA"), Is.SameAs(t));
            Assert.That(t.Text, Is.EqualTo("DANA and NOA joined"));
            q.Post(Joined, 1.5, "ITAI");
            Assert.That(t.Text, Is.EqualTo("DANA and 2 others joined"));
            Assert.That(changes, Is.EqualTo(new[] { UiToastChange.Shown, UiToastChange.Updated, UiToastChange.Updated }));
            Assert.That(q.WaitingCount, Is.EqualTo(0));
        }

        [Test]
        public void AMergeRestartsTheToastsTime()
        {
            var q = new UiToastQueue();
            var t = q.Post(Joined, 0.0, "DANA");
            double d1 = t.Duration;
            q.Post(Joined, d1 - 0.1, "NOA");
            Assert.That(q.Tick(d1 + 0.1), Is.EqualTo(UiToastChange.None), "merged at d1-0.1, so it is still up");
            Assert.That(q.Tick(d1 - 0.1 + t.Duration + 1e-6), Is.EqualTo(UiToastChange.Hidden));
            Assert.That(q.Current, Is.Null);
        }

        [Test]
        public void AJoinBurstCannotPinTheToast()
        {
            var q = new UiToastQueue();
            var t = q.Post(Joined, 0.0, "DANA");
            for (int i = 0; i < 20; i++) q.Post(Joined, 0.5 * (i + 1), "P" + i);
            Assert.That(t.FirstShownAt, Is.EqualTo(0));
            Assert.That(t.EndsAt, Is.EqualTo(UiToastQueue.MaxTotalSeconds).Within(1e-9));
            Assert.That(q.Tick(UiToastQueue.MaxTotalSeconds - 0.01), Is.EqualTo(UiToastChange.None));
            Assert.That(q.Tick(UiToastQueue.MaxTotalSeconds), Is.EqualTo(UiToastChange.Hidden));
        }

        [Test]
        public void TextAndDurationFollowEveryMerge()
        {
            var q = new UiToastQueue();
            var t = q.Post(Joined, 0.0, "DANA");
            double d1 = t.Duration;
            q.Post(Joined, 0.1, "NOA");
            Assert.That(t.Text, Is.EqualTo("DANA and NOA joined"));
            Assert.That(t.Duration, Is.EqualTo(UiToastQueue.DurationFor(t.Text.Length)).Within(1e-9));
            Assert.That(t.Duration, Is.GreaterThan(d1));
        }

        [Test]
        public void WarningsWaitAheadOfPlainToastsAndAreDroppedLast()
        {
            var q = new UiToastQueue();
            q.Post(Joined, 0, "DANA");
            for (int i = 0; i < 3; i++) q.Post(new UiToastKind("plain" + i, "plain " + i), 0);
            var warn = q.Post(Hot, 0.1);
            Assert.That(q.WaitingCount, Is.EqualTo(4));
            q.Post(new UiToastKind("plain9", "plain 9"), 0.2);
            Assert.That(q.WaitingCount, Is.EqualTo(UiToastQueue.MaxWaiting));
            Assert.That(q.Dismiss(1), Is.EqualTo(UiToastChange.Shown));
            Assert.That(q.Current, Is.SameAs(warn), "the warning jumped the plain toasts");
            Assert.That(q.Current.Text, Is.EqualTo("PHONE IS HOT"));
        }

        [Test]
        public void TheQueueSaysWhenItIsIdle()
        {
            var q = new UiToastQueue();
            Assert.That(q.IsBusy, Is.False);
            var t = q.Post(Hot, 0);
            Assert.That(q.IsBusy, Is.True);
            q.Tick(t.Duration);
            Assert.That(q.IsBusy, Is.False);
        }

        [Test]
        public void TheSameSubjectTwiceDoesNotCountButKeepsItUp()
        {
            var q = new UiToastQueue();
            var changes = new List<UiToastChange>();
            q.Changed += (c, _) => changes.Add(c);
            var t = q.Post(Joined, 0, "DANA");
            Assert.That(q.Post(Joined, 1, "DANA"), Is.SameAs(t));
            Assert.That(t.Text, Is.EqualTo("DANA joined"));
            Assert.That(t.ShownAt, Is.EqualTo(1), "a repeat restarts the time");
            Assert.That(changes, Is.EqualTo(new[] { UiToastChange.Shown }), "nothing to redraw");
        }

        private static readonly UiToastKind Reason = new UiToastKind("toast.reason", "{0}");

        [Test]
        public void ARepeatedReasonRefreshesTheToastOnScreenWithinTheTotalCap()
        {
            var q = new UiToastQueue();
            var t = q.Post(Reason, 0, "Needs 4 players");
            for (double now = 0.5; now < 20; now += 0.5)
                Assert.That(q.Post(Reason, now, "Needs 4 players"), Is.SameAs(t));
            Assert.That(q.WaitingCount, Is.EqualTo(0), "a tap burst queues nothing");
            Assert.That(t.EndsAt, Is.EqualTo(UiToastQueue.MaxTotalSeconds).Within(1e-9), "repeats never pin it past the cap");
            Assert.That(q.Tick(UiToastQueue.MaxTotalSeconds), Is.EqualTo(UiToastChange.Hidden));
        }

        [Test]
        public void ARepeatOfAWaitingToastIsIgnored()
        {
            var q = new UiToastQueue();
            q.Post(Joined, 0, "DANA");
            var w = q.Post(Reason, 0.1, "Only the host can start");
            Assert.That(q.Post(Reason, 0.2, "Only the host can start"), Is.SameAs(w));
            Assert.That(q.Post(Reason, 0.3, "Needs 4 players"), Is.Not.SameAs(w), "different words are a different toast");
            Assert.That(q.WaitingCount, Is.EqualTo(2));
        }

        [Test]
        public void AWarningCutsThePlainToastOnScreenAfterItsMinimum()
        {
            var q = new UiToastQueue();
            var plain = q.Post(Joined, 0, "DANA");
            var warn = q.Post(Hot, 0.2);
            Assert.That(q.Current, Is.SameAs(plain), "the plain toast stays readable for its minimum");
            Assert.That(q.Tick(UiToastQueue.PreemptAfterSeconds - 0.01), Is.EqualTo(UiToastChange.None));
            Assert.That(q.Tick(UiToastQueue.PreemptAfterSeconds), Is.EqualTo(UiToastChange.Shown));
            Assert.That(q.Current, Is.SameAs(warn));
            Assert.That(warn.EndsAt, Is.EqualTo(UiToastQueue.PreemptAfterSeconds + warn.Duration).Within(1e-9), "the warning gets its full time");
        }

        [Test]
        public void AWarningAfterTheMinimumShowsAtOnce()
        {
            var q = new UiToastQueue();
            q.Post(Joined, 0, "DANA");
            var warn = q.Post(Hot, 2.0);
            Assert.That(q.Current, Is.SameAs(warn));
            Assert.That(warn.ShownAt, Is.EqualTo(2.0));
        }

        [Test]
        public void AWarningNeverCutsAWarning()
        {
            var q = new UiToastQueue();
            var hot = q.Post(Hot, 0);
            q.Post(new UiToastKind("net", "CONNECTION LOST", isWarning: true), 3.0);
            Assert.That(q.Current, Is.SameAs(hot));
            Assert.That(hot.EndsAt, Is.EqualTo(hot.Duration).Within(1e-9));
        }

        [Test]
        public void DifferentKindsQueueOneAtATime()
        {
            var q = new UiToastQueue();
            var a = q.Post(Joined, 0, "DANA");
            var b = q.Post(Undo, 0.5);
            Assert.That(q.Current, Is.SameAs(a));
            Assert.That(q.WaitingCount, Is.EqualTo(1));
            Assert.That(b.IsShowing, Is.False);
            Assert.That(q.Tick(a.Duration), Is.EqualTo(UiToastChange.Shown));
            Assert.That(q.Current, Is.SameAs(b));
            Assert.That(b.ShownAt, Is.EqualTo(a.Duration));
        }

        [Test]
        public void AWaitingToastAlsoCoalesces()
        {
            var q = new UiToastQueue();
            q.Post(Hot, 0);
            var w = q.Post(Joined, 0.1, "DANA");
            q.Post(Joined, 0.2, "NOA");
            Assert.That(q.WaitingCount, Is.EqualTo(1));
            Assert.That(w.Text, Is.EqualTo("DANA and NOA joined"));
        }

        [Test]
        public void KindsWithoutPluralWordingNeverMerge()
        {
            var q = new UiToastQueue();
            var left = new UiToastKind("left", "{0} left");
            q.Post(left, 0, "DANA");
            q.Post(left, 0.1, "NOA");
            Assert.That(q.WaitingCount, Is.EqualTo(1));
        }

        [Test]
        public void ABurstNeverBuildsABacklog()
        {
            var q = new UiToastQueue();
            q.Post(Hot, 0);
            for (int i = 0; i < 10; i++) q.Post(new UiToastKind("k" + i, "toast " + i), 0);
            Assert.That(q.WaitingCount, Is.EqualTo(UiToastQueue.MaxWaiting));
        }

        [Test]
        public void DismissShowsTheNextAndClearEmpties()
        {
            var q = new UiToastQueue();
            q.Post(Hot, 0);
            q.Post(Joined, 0, "DANA");
            Assert.That(q.Dismiss(1), Is.EqualTo(UiToastChange.Shown));
            Assert.That(q.Current.Kind, Is.SameAs(Joined));
            q.Clear();
            Assert.That(q.Current, Is.Null);
            Assert.That(q.WaitingCount, Is.EqualTo(0));
            Assert.That(q.Dismiss(2), Is.EqualTo(UiToastChange.None));
        }
    }
}
