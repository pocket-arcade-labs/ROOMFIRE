using NUnit.Framework;
using Roomfire.CameraRig;
using Unity.Collections;
using UnityEngine;

namespace Roomfire.Tests.Art
{
    /// <summary>
    /// A wall is as wide as it reaches sideways and as high as it reaches up, however the phone lays its own rectangle round
    /// what it found: on its end or aslant (ARKit since iOS 16, ARCore).
    /// </summary>
    public sealed class SimulatedRoomWallTests
    {
        private static readonly Vector3 Middle = new Vector3(0.4f, 1.2f, 3f), Player = new Vector3(0f, 1.5f, 0f);
        private const float Wide = 3.6f, High = 2.2f;

        [TestCase(0f)]
        [TestCase(90f)]
        [TestCase(-90f)]
        [TestCase(180f)]
        [TestCase(20f)]
        public void ByItsOutline(float turned)
        {
            var turn = Quaternion.AngleAxis(turned, Vector3.back) * Quaternion.LookRotation(Vector3.up, Vector3.back);
            // The phone's own zero point is somewhere on the wall, not in its middle.
            Vector3 at = Middle + new Vector3(-0.7f, 0.3f, 0f);
            using (var outline = new NativeArray<Vector2>(4, Allocator.Persistent))
            {
                var corners = outline;
                for (int i = 0; i < 4; i++)
                {
                    var corner = Middle + new Vector3((i == 0 || i == 3 ? -Wide : Wide) * 0.5f, (i < 2 ? -High : High) * 0.5f, 0f);
                    var p = Quaternion.Inverse(turn) * (corner - at);
                    corners[i] = new Vector2(p.x, p.z);
                }
                Check(RoomScanner.Measure(at, turn, Player, outline, Vector2.one * 9f, Vector2.one * 9f));
            }
        }

        [TestCase(0f, Wide, High)]
        [TestCase(90f, High, Wide)]
        public void ByItsRectangleWhileThereIsNoOutline(float turned, float first, float second)
        {
            var turn = Quaternion.AngleAxis(turned, Vector3.back) * Quaternion.LookRotation(Vector3.up, Vector3.back);
            Check(RoomScanner.Measure(Middle, turn, Player, default, Vector2.zero, new Vector2(first, second)));
        }

        /// <summary>A phone may say that a wall faces away from the player: they see it from this side.</summary>
        [Test]
        public void FromTheSideThePlayerIsOn()
        {
            Check(RoomScanner.Measure(Middle, Quaternion.LookRotation(Vector3.up, Vector3.forward), Player, default, Vector2.zero, new Vector2(Wide, High)));
        }

        private static void Check(RoomWall wall)
        {
            Assert.AreEqual(Wide, wall.HalfWidth * 2f, 0.001f, "its width");
            Assert.AreEqual(High, wall.HalfHeight * 2f, 0.001f, "its height");
            Assert.Less(Vector3.Distance(Middle, wall.Center), 0.001f, "its middle is at " + wall.Center);
            Assert.Less(Vector3.Angle(Vector3.back, wall.Normal), 0.1f, "it faces " + wall.Normal);
            Assert.AreEqual(0f, wall.Right.y, 0.001f, "its width is not level");
            Assert.AreEqual(1f, wall.Right.magnitude, 0.001f);
        }
    }
}
