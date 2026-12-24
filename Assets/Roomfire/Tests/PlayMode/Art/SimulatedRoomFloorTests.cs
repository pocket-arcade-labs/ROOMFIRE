using NUnit.Framework;
using Roomfire.CameraRig;

namespace Roomfire.Tests.Art
{
    /// <summary>
    /// Which of the surfaces that look up is the floor. A bedroom shows more of its bed than of its floor at first, and the
    /// holes, the base rings and the drones' height all go by it.
    /// </summary>
    public sealed class SimulatedRoomFloorTests
    {
        private const float Eye = 1.45f;

        [TestCase("a bed three times as large", 1.1f, 0.5f, 3.2f)]
        [TestCase("a sofa", 0.55f, 0.45f, 1.1f)]
        [TestCase("a table", 0.55f, 0.75f, 2f)]
        [TestCase("a carpet that covers less", 2f, 0.05f, 1.5f)]
        [TestCase("what shines in it", 1.5f, -0.3f, 1.2f)]
        [TestCase("the floor downstairs", 1.5f, -2.7f, 12f)]
        public void IsNot(string what, float floorArea, float height, float area)
        {
            Assert.Greater(RoomScanner.FloorScore(Eye, floorArea), RoomScanner.FloorScore(Eye - height, area), what + " is taken for the floor");
        }

        [Test]
        public void AScrapIsNoFloor() => Assert.AreEqual(0f, RoomScanner.FloorScore(Eye, RoomScanner.MinFloorArea * 0.9f));
    }
}
