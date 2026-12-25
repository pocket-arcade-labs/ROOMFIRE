using NUnit.Framework;

namespace Roomfire.Core.Tests
{
    public class AimHelpTests
    {
        [Test]
        public void ADroneIsAsWideAsItLooks()
        {
            Assert.That(AimHelp.Half(0.16f, 3f), Is.EqualTo(3.06f).Within(0.01f));
            Assert.That(AimHelp.Half(0.16f, 1f), Is.GreaterThan(AimHelp.Half(0.16f, 2f)));
            Assert.That(AimHelp.Half(0.38f, 0.2f), Is.EqualTo(90f), "the player stands in it");
        }

        [Test]
        public void TheHelpEndsBesideTheDrone()
        {
            Assert.That(AimHelp.On(0f, 3f), Is.EqualTo(1f));
            Assert.That(AimHelp.On(3f, 3f), Is.EqualTo(1f), "on its edge");
            Assert.That(AimHelp.On(3f + AimHelp.Rim / 2f, 3f), Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(AimHelp.On(3f + AimHelp.Rim, 3f), Is.EqualTo(0f));
            Assert.That(AimHelp.On(80f, 3f), Is.EqualTo(0f));
        }

        [Test]
        public void AFingerThatAimsIsSlowedAndASwipeIsNot()
        {
            Assert.That(AimHelp.Turn(1f, 20f), Is.EqualTo(AimHelp.Slow).Within(1e-4f));
            Assert.That(AimHelp.Turn(0f, 20f), Is.EqualTo(1f), "beside a drone the finger is as quick as ever");
            Assert.That(AimHelp.Turn(1f, 400f), Is.EqualTo(1f), "a swipe across a drone is held up");
            float last = 0f;
            for (float speed = 0f; speed <= 400f; speed += 10f)
            {
                float turned = AimHelp.Turn(1f, speed) * speed;
                Assert.That(turned, Is.GreaterThanOrEqualTo(last), "a quicker finger turns less at " + speed);
                last = turned;
            }
        }

        [Test]
        public void TheViewGoesHalfOfTheWayAndNeverRaces()
        {
            Assert.That(AimHelp.Follow(1f, 0.5f, 1f / 60f), Is.EqualTo(0.25f).Within(1e-4f));
            Assert.That(AimHelp.Follow(1f, -0.5f, 1f / 60f), Is.EqualTo(-0.25f).Within(1e-4f));
            Assert.That(AimHelp.Follow(0f, 0.5f, 1f / 60f), Is.EqualTo(0f), "beside a drone the view stands");
            Assert.That(AimHelp.Follow(1f, 170f, 1f / 60f), Is.EqualTo(AimHelp.Along * AimHelp.Fastest / 60f).Within(1e-4f), "a drone at the feet drags the view round");
        }

        [Test]
        public void KeepingUpWithADroneTakesTheFingerNoFurtherThanBefore()
        {
            const float drone = 30f; // degrees a second across the view
            float finger = (drone - AimHelp.Follow(1f, drone, 1f)) / AimHelp.Turn(1f, drone);
            Assert.That(finger, Is.EqualTo(drone).Within(0.15f * drone));
        }

        [Test]
        public void TheThreeSpeedsOfTheSettings()
        {
            Assert.That(AimHelp.Speed(1), Is.EqualTo(1f), "the one it always was");
            Assert.That(AimHelp.Speed(0), Is.LessThan(1f));
            Assert.That(AimHelp.Speed(2), Is.GreaterThan(1f));
        }
    }
}
