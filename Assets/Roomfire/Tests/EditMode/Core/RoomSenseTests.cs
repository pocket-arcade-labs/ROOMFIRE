using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class RoomSenseTests
    {
        [Test]
        public void AQuickTurnDoesNotLoseTheRoom()
        {
            var s = new RoomSense();
            s.Tick(true, false, 10.0);
            s.Tick(false, false, 10.1);
            s.Tick(false, false, 10.1 + RoomSense.GraceSeconds - 0.05);
            Assert.IsFalse(s.Lost);
            s.Tick(true, false, 11.0);
            s.Tick(false, false, 11.1);
            Assert.IsFalse(s.Lost, "the time of the last turn still counts");
            s.Tick(false, false, 11.1 + RoomSense.GraceSeconds + 0.01);
            Assert.IsTrue(s.Lost);
        }

        [Test]
        public void ASecondLookForTheRoomBeginsLikeTheFirst()
        {
            var s = new RoomSense();
            s.Tick(true, false, 10.0);
            s.Tick(false, true, 20.0);
            Assert.IsTrue(s.Lost);
            s.Forget();
            Assert.IsFalse(s.Found || s.Lost || s.ForLong);
            s.Tick(false, false, 100.0);
            Assert.IsFalse(s.Lost, "the time of the first look still counts");
            s.Tick(true, false, 101.0);
            Assert.IsTrue(s.Found);
        }

        [Test]
        public void AfterACallNothingIsKnownUntilTheRoomIs()
        {
            var s = new RoomSense();
            s.Tick(true, false, 10.0);
            s.Tick(false, true, 40.0);
            Assert.IsTrue(s.Lost, "where it was before the call");
            s.Tick(false, false, 40.1);
            Assert.IsTrue(s.Lost, "another reason, and still not in the room");
            s.Tick(true, false, 41.0);
            Assert.IsFalse(s.Lost);
        }

        [Test]
        public void LookingAroundHasItsTime()
        {
            var s = new RoomSense();
            Assert.IsFalse(s.Found);
            s.Tick(false, true, 0.0);
            Assert.IsFalse(s.ForLong);
            s.Tick(false, true, RoomSense.LongSeconds);
            Assert.IsTrue(s.ForLong);
            Assert.IsFalse(s.Found, "there was no room to lose yet");
            s.Tick(true, false, RoomSense.LongSeconds + 0.1);
            Assert.IsTrue(s.Found);
            Assert.IsFalse(s.ForLong);
        }
    }
}
