using System;
using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class SeenLightTests
    {
        /// <summary>A picture whose point at x, y (0 to 1, from the top left) has this colour.</summary>
        private static SeenLight Of(int width, int height, Func<float, float, (byte, byte, byte)> at)
        {
            var px = new byte[width * height * 4];
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int i = (y * width + x) * 4;
                (px[i], px[i + 1], px[i + 2]) = at((x + 0.5f) / width, (y + 0.5f) / height);
                px[i + 3] = 255;
            }
            var seen = new SeenLight();
            seen.Read(px, width, height);
            return seen;
        }

        [Test]
        public void AGreyRoomIsAsBrightAsItIsAndHasNoColour([Values(32, 64)] int width)
        {
            var seen = Of(width, width * 3 / 4, (x, y) => (128, 128, 128));
            Assert.That(seen.Brightness, Is.EqualTo(128f / 255f).Within(1e-3f));
            Assert.That(seen.CentreR, Is.EqualTo(0.2159f).Within(1e-3f));
            Assert.That(seen.CentreB, Is.EqualTo(seen.CentreR).Within(1e-6f));
            Assert.That(seen.LightR, Is.EqualTo(1f).Within(1e-3f));
            Assert.That(seen.LightB, Is.EqualTo(1f).Within(1e-3f));
            Assert.That(LightMath.LevelFromBrightness(seen.Brightness), Is.EqualTo(1f).Within(0.01f), "a normally lit room");
        }

        [Test]
        public void TheMiddleIsTheWallTheWeaponPointsAt([Values(32, 64)] int width)
        {
            // A blue picture on a pale wall, a tenth of the view wide.
            var seen = Of(width, width * 3 / 4, (x, y) => Math.Abs(x - 0.5f) < 0.08f && Math.Abs(y - 0.5f) < 0.11f ? ((byte)30, (byte)60, (byte)200) : ((byte)200, (byte)200, (byte)200));
            Assert.That(seen.CentreB, Is.GreaterThan(seen.CentreR * 10f));
            Assert.That(seen.LightB, Is.EqualTo(seen.LightR).Within(1e-3f), "a picture on the wall does not colour the light");
        }

        [Test]
        public void AWarmLampColoursTheLightAndDoesNotCountItself()
        {
            // Walls under a warm lamp; the lamp itself burns out to white in three hundredths of the picture.
            var seen = Of(32, 24, (x, y) => y < 0.1f && x > 0.4f && x < 0.7f ? ((byte)255, (byte)255, (byte)255) : y < 0.6f ? ((byte)210, (byte)180, (byte)140) : ((byte)90, (byte)70, (byte)50));
            Assert.That(seen.LightR, Is.EqualTo(1f).Within(1e-3f));
            Assert.That(seen.LightB, Is.InRange(0.3f, 0.6f));
            Assert.That(seen.White, Is.LessThan(0.6f), "the lamp is taken for a white wall");
        }

        [Test]
        public void ADarkRoomIsDark()
        {
            var seen = Of(32, 24, (x, y) => ((byte)(20 + 10 * x), (byte)22, (byte)20));
            Assert.That(seen.Brightness, Is.LessThan(0.1f));
            Assert.That(seen.White, Is.EqualTo(0.06f).Within(1e-6f));
            Assert.That(LightMath.LevelFromBrightness(seen.Brightness), Is.EqualTo(LightMath.MinLevel));
        }

        [Test]
        public void NothingToReadChangesNothing()
        {
            var seen = new SeenLight();
            seen.Read(null, 32, 24);
            seen.Read(new byte[16], 32, 24);
            Assert.That(seen.White, Is.EqualTo(0.62f));
        }
    }
}
