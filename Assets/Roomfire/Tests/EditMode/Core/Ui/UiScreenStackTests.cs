using System.Collections.Generic;
using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class UiScreenStackTests
    {
        private static readonly UiScreenEntry Home = new UiScreenEntry("home", UiScrim.Room, UiBackPolicy.PassToSystem);
        private static readonly UiScreenEntry Lobby = new UiScreenEntry("lobby", UiScrim.Room, UiBackPolicy.Ask);
        private static readonly UiScreenEntry Modes = new UiScreenEntry("modes", UiScrim.Focus);
        private static readonly UiScreenEntry Settings = new UiScreenEntry("settings", UiScrim.Solid);
        private static readonly UiScreenEntry Results = new UiScreenEntry("results", UiScrim.Focus);

        [Test]
        public void PushGoesForwardAndPopGoesBack()
        {
            var s = new UiScreenStack();
            var changes = new List<UiNavChange>();
            s.Changed += changes.Add;
            Assert.That(s.Push(Home).Direction, Is.EqualTo(UiNavDirection.Forward));
            var c = s.Push(Settings);
            Assert.That(c.Direction, Is.EqualTo(UiNavDirection.Forward));
            Assert.That(c.From.Id, Is.EqualTo("home"));
            Assert.That(c.ScrimFrom, Is.EqualTo(UiScrim.Room));
            Assert.That(c.ScrimTo, Is.EqualTo(UiScrim.Solid));
            Assert.That(s.Scrim, Is.EqualTo(UiScrim.Solid));
            c = s.Pop();
            Assert.That(c.Direction, Is.EqualTo(UiNavDirection.Back));
            Assert.That(c.To.Id, Is.EqualTo("home"));
            Assert.That(changes.Count, Is.EqualTo(3));
        }

        [Test]
        public void DoublePushOfTheTopScreenIsIgnored()
        {
            var s = new UiScreenStack();
            s.Push(Home);
            s.Push(Settings);
            Assert.That(s.Push(Settings).Changed, Is.False);
            Assert.That(s.Count, Is.EqualTo(2));
        }

        [Test]
        public void PushingAScreenBelowPopsBackToIt()
        {
            // PLAY AGAIN from results returns to the same lobby with its seats.
            var s = new UiScreenStack();
            s.Push(Home);
            s.Push(Lobby);
            s.Push(Results);
            var c = s.Push(Lobby);
            Assert.That(c.Direction, Is.EqualTo(UiNavDirection.Back));
            Assert.That(s.Count, Is.EqualTo(2));
            Assert.That(s.Top.Id, Is.EqualTo("lobby"));
        }

        [Test]
        public void TheRootNeverPops()
        {
            var s = new UiScreenStack();
            s.Push(Home);
            Assert.That(s.Pop().Changed, Is.False);
            Assert.That(s.Count, Is.EqualTo(1));
        }

        [Test]
        public void BackAtHomeGoesToTheSystem()
        {
            var s = new UiScreenStack();
            s.Push(Home);
            Assert.That(s.HandleBack(out var c), Is.EqualTo(UiBackResult.PassToSystem));
            Assert.That(c.Changed, Is.False);
        }

        [Test]
        public void BackInTheLobbyAsksInsteadOfPopping()
        {
            var s = new UiScreenStack();
            s.Push(Home);
            s.Push(Lobby);
            Assert.That(s.HandleBack(out var c), Is.EqualTo(UiBackResult.Ask));
            Assert.That(c.Changed, Is.False);
            Assert.That(s.Top.Id, Is.EqualTo("lobby"));
            // The screen confirms, then pops itself.
            Assert.That(s.Pop().To.Id, Is.EqualTo("home"));
        }

        [Test]
        public void BackClosesOverlaysBeforeScreens()
        {
            var s = new UiScreenStack();
            s.Push(Home);
            s.Push(Lobby);
            s.Push(Modes);
            s.PushOverlay("dialog.remove");
            s.PushOverlay("seat.sheet");
            Assert.That(s.HandleBack(out _), Is.EqualTo(UiBackResult.ClosedOverlay));
            Assert.That(s.TopOverlay, Is.EqualTo("dialog.remove"));
            Assert.That(s.HandleBack(out _), Is.EqualTo(UiBackResult.ClosedOverlay));
            Assert.That(s.OverlayCount, Is.EqualTo(0));
            Assert.That(s.HandleBack(out var c), Is.EqualTo(UiBackResult.Popped));
            Assert.That(c.To.Id, Is.EqualTo("lobby"));
        }

        [Test]
        public void AScreenChangeClosesTheOverlaysOfTheScreenThatLeft()
        {
            var s = new UiScreenStack();
            s.Push(Home);
            s.PushOverlay("toast.undo");
            s.Push(Settings);
            Assert.That(s.OverlayCount, Is.EqualTo(0));
        }

        [Test]
        public void ReplaceLeavesNoWayBack()
        {
            var s = new UiScreenStack();
            s.Push(new UiScreenEntry("primer", UiScrim.Solid));
            var c = s.Replace(new UiScreenEntry("playsafe", UiScrim.Solid));
            Assert.That(c.Direction, Is.EqualTo(UiNavDirection.Forward));
            Assert.That(s.Count, Is.EqualTo(1));
            s.Replace(Home);
            Assert.That(s.Root.Id, Is.EqualTo("home"));
            Assert.That(s.Count, Is.EqualTo(1));
        }

        [Test]
        public void ResetToReturnsHomeFromDeepInAFlow()
        {
            var s = new UiScreenStack();
            s.Push(Home);
            s.Push(Lobby);
            s.Push(Results);
            var c = s.ResetTo(Home);
            Assert.That(c.Direction, Is.EqualTo(UiNavDirection.Back));
            Assert.That(s.Count, Is.EqualTo(1));
            Assert.That(s.ResetTo(Home).Changed, Is.False);
        }

        [Test]
        public void PopToAnUnknownScreenDoesNothing()
        {
            var s = new UiScreenStack();
            s.Push(Home);
            s.Push(Settings);
            Assert.That(s.PopTo("lobby").Changed, Is.False);
            Assert.That(s.PopTo("home").To.Id, Is.EqualTo("home"));
        }

        [Test]
        public void AnEntryNeedsAnId()
        {
            Assert.Throws<System.ArgumentException>(() => new UiScreenEntry("", UiScrim.Room));
            Assert.Throws<System.ArgumentException>(() => new UiScreenStack().Push(default));
        }
    }
}
