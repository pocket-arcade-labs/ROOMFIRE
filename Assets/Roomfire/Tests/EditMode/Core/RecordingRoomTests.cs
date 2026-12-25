using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    /// <summary>A phone that is nearly full films as long as there is room for what comes after the match.</summary>
    public class RecordingRoomTests
    {
        private const long Mega = 1_000_000;

        [Test]
        public void HighlightsAreFilmedWhileThereIsRoomForTheRecap()
        {
            Assert.IsTrue(RecordingRoom.CanBegin(500 * Mega));
            Assert.IsFalse(RecordingRoom.CanBegin(499 * Mega));
            Assert.IsFalse(RecordingRoom.IsShort(300 * Mega));
            Assert.IsTrue(RecordingRoom.IsShort(299 * Mega));
        }

        [Test]
        public void AWholeMatchIsNeededTwice()
        {
            // Ten minutes of full HD with two sounds.
            long whole = RecordingRoom.Bytes(600, 10_000_000 + 2 * 128_000);
            Assert.AreEqual(769, whole / Mega);
            // Two gigabytes free at the start: enough for all of it. One: it ends on the way, with room for its copy.
            Assert.IsFalse(RecordingRoom.IsShort(2000 * Mega - whole, whole));
            Assert.IsTrue(RecordingRoom.IsShort(1000 * Mega - whole, whole));
            Assert.IsFalse(RecordingRoom.IsShort(650 * Mega, 350 * Mega));
            Assert.IsTrue(RecordingRoom.IsShort(649 * Mega, 350 * Mega));
            // After a call it goes on only if there is room for what is there already.
            Assert.IsTrue(RecordingRoom.CanBegin(850 * Mega, 350 * Mega));
            Assert.IsFalse(RecordingRoom.CanBegin(849 * Mega, 350 * Mega));
        }

        [Test]
        public void APhoneThatDoesNotSayFilms()
        {
            Assert.IsTrue(RecordingRoom.CanBegin(-1, 500 * Mega));
            Assert.IsFalse(RecordingRoom.IsShort(-1, 500 * Mega));
            Assert.AreEqual(0, RecordingRoom.Bytes(0, 10_000_000));
        }
    }
}
