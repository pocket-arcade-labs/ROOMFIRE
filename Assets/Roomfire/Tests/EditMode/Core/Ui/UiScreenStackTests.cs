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
        public void ARootThatAsksKeepsBack()
        {
            // The game's flow resets the stack to the lobby: back there must ask, not leave the app.
            var s = new UiScreenStack();
            s.ResetTo(Lobby);
            Assert.That(s.HandleBack(out var c), Is.EqualTo(UiBackResult.Ask));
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
        public void ClosingOverlaysOnAScreenChangeIsAnnouncedBeforeTheChange()
        {
            var s = new UiScreenStack();
            s.Push(Home);
            var log = new List<string>();
            s.OverlaysChanged += () => log.Add("overlays:" + s.OverlayCount);
            s.Changed += c => log.Add("screen:" + c.To.Id);
            s.PushOverlay("dialog.quit");
            s.Push(Settings);
            Assert.That(log, Is.EqualTo(new[] { "overlays:1", "overlays:0", "screen:settings" }));
            log.Clear();
            s.PushOverlay("dialog.reset");
            s.ResetTo(Home);
            Assert.That(log, Is.EqualTo(new[] { "overlays:1", "overlays:0", "screen:home" }));
            log.Clear();
            s.PushOverlay("dialog.quit");
            s.ResetTo(Home);
            Assert.That(log, Is.EqualTo(new[] { "overlays:1", "overlays:0" }), "a reset that moves nothing still drops the overlay");
        }

        [Test]
        public void AnOverlayIsOpenOnceAndReopeningIsQuiet()
        {
            var s = new UiScreenStack();
            s.Push(Home);
            int fired = 0;
            s.OverlaysChanged += () => fired++;
            Assert.That(s.PushOverlay("dialog.quit"), Is.True);
            Assert.That(s.PushOverlay("dialog.quit"), Is.False);
            Assert.That(s.OverlayCount, Is.EqualTo(1));
            Assert.That(fired, Is.EqualTo(1));
            s.PushOverlay("sheet.seat");
            s.PushOverlay("dialog.quit");
            Assert.That(s.Overlays, Is.EqualTo(new[] { "sheet.seat", "dialog.quit" }));
            Assert.That(s.CloseOverlay("nope"), Is.False);
            Assert.That(fired, Is.EqualTo(3));
        }

        [Test]
        public void OverlaysCanAskOrSwallowBack()
        {
            var s = new UiScreenStack();
            s.Push(Home);
            s.Push(Lobby);
            s.PushOverlay("dialog.hostleft", UiBackPolicy.Ignore);
            Assert.That(s.HandleBack(out var c), Is.EqualTo(UiBackResult.Ignored));
            Assert.That(c.Changed, Is.False);
            Assert.That(s.TopOverlay, Is.EqualTo("dialog.hostleft"));
            s.CloseOverlay();
            s.PushOverlay("sheet.edit", UiBackPolicy.Ask);
            Assert.That(s.HandleBack(out _), Is.EqualTo(UiBackResult.AskOverlay));
            Assert.That(s.OverlayCount, Is.EqualTo(1));
        }

        [Test]
        public void AnOpenOverlaySitsOnTheFocusVeil()
        {
            var s = new UiScreenStack();
            s.Push(Home);
            Assert.That(s.Scrim, Is.EqualTo(UiScrim.Room));
            s.PushOverlay("dialog.quit");
            Assert.That(s.Scrim, Is.EqualTo(UiScrim.Focus));
            s.CloseOverlay();
            s.Replace(new UiScreenEntry("playsafe", UiScrim.Solid));
            s.PushOverlay("dialog.quit");
            Assert.That(s.Scrim, Is.EqualTo(UiScrim.Solid), "a solid screen stays solid");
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
        public void ClearingLeavesNothingToComeFrom()
        {
            var stack = new UiScreenStack();
            stack.ResetTo(new UiScreenEntry("home", UiScrim.Solid));
            stack.Push(new UiScreenEntry("settings", UiScrim.Solid));
            stack.PushOverlay("question");
            int overlays = 0;
            var changes = new List<UiNavChange>();
            stack.OverlaysChanged += () => overlays++;
            stack.Changed += changes.Add;
            stack.Clear();
            Assert.That((stack.Count, stack.OverlayCount, overlays, changes.Count), Is.EqualTo((0, 0, 1, 0)));
            // The same screen as before is a new one, and nothing leaves for it.
            stack.ResetTo(new UiScreenEntry("home", UiScrim.Solid));
            Assert.That(changes.Count, Is.EqualTo(1));
            Assert.That(changes[0].From.IsValid, Is.False);
            Assert.That(changes[0].Direction, Is.EqualTo(UiNavDirection.Forward));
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
