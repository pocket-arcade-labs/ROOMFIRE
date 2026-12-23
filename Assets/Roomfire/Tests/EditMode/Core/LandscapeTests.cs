using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class RecordingFormatTests
    {
        [Test]
        public void RecordsSixteenByNineAndExportsNineBySixteen()
        {
            RecordingFormat.OutputSize(ClipAspect.Landscape, true, out int w, out int h);
            Assert.That((w, h), Is.EqualTo((1920, 1080)));
            RecordingFormat.OutputSize(ClipAspect.Landscape, false, out w, out h);
            Assert.That((w, h), Is.EqualTo((1280, 720)));
            RecordingFormat.OutputSize(ClipAspect.Vertical, true, out w, out h);
            Assert.That((w, h), Is.EqualTo((1080, 1920)));
            RecordingFormat.OutputSize(ClipAspect.Vertical, false, out w, out h);
            Assert.That((w, h), Is.EqualTo((720, 1280)));
        }

        [TestCase(2340, 1080, true, 1920, 888)]
        [TestCase(2400, 1080, true, 1920, 864)]
        [TestCase(2532, 1170, true, 1920, 888)]
        [TestCase(2340, 1080, false, 1280, 592)]
        [TestCase(1920, 1080, true, 1920, 1080)]
        [TestCase(1334, 750, true, 1920, 1080)]  // almost 16:9
        [TestCase(2360, 1640, true, 1552, 1080)] // a tablet: less wide than a video
        [TestCase(2560, 1600, false, 1152, 720)]
        public void AVideoOfTheWholeScreenHasItsShape(int screenW, int screenH, bool big, int w, int h)
        {
            RecordingFormat.ScreenSize(screenW, screenH, big, out int width, out int height);
            Assert.That((width, height), Is.EqualTo((w, h)));
            // What the blocks take off at the edges is less than the HUD's own margin there (27 of 1080).
            RecordingFormat.CentreCrop(screenW, screenH, width, height, out float keepW, out float keepH);
            Assert.That((1f - keepW) * screenW, Is.LessThan(screenH * 20f / 1080f));
            Assert.That((1f - keepH) * screenH, Is.LessThan(screenH * 20f / 1080f));
        }

        [Test]
        public void SoundThatNeverCameIsSilenceAndNotAShift()
        {
            // Ten seconds of stereo at 48 kHz, all but the last blocks: nothing is missing.
            Assert.That(RecordingFormat.MissingSound(10.0, 48000, 2, 960_000), Is.EqualTo(0));
            Assert.That(RecordingFormat.MissingSound(10.0, 48000, 2, 960_000 - 2 * 9_600), Is.EqualTo(0));
            // Mixed ahead of time, as where there is no sound card.
            Assert.That(RecordingFormat.MissingSound(10.0, 48000, 2, 2_000_000), Is.EqualTo(0));
            // Two seconds held up: all of them, in whole pairs of left and right.
            Assert.That(RecordingFormat.MissingSound(10.0, 48000, 2, 960_000 - 192_001), Is.EqualTo(192_000));
            Assert.That(RecordingFormat.MissingSound(10.0, 48000, 1, 480_000 - 96_001), Is.EqualTo(96_001));
        }

        [Test]
        public void BitrateFollowsPixelCountNotWidth()
        {
            // The old width test gave a 1280 x 720 frame the full-HD rate.
            Assert.That(RecordingFormat.VideoBitrate(1280, 720), Is.EqualTo(6_000_000));
            Assert.That(RecordingFormat.VideoBitrate(720, 1280), Is.EqualTo(6_000_000));
            Assert.That(RecordingFormat.VideoBitrate(1920, 1080), Is.EqualTo(10_000_000));
            Assert.That(RecordingFormat.VideoBitrate(1080, 1920), Is.EqualTo(10_000_000));
            Assert.That(RecordingFormat.VideoBitrate(1280, 592), Is.EqualTo(6_000_000));
            Assert.That(RecordingFormat.VideoBitrate(1920, 888), Is.EqualTo(8_720_000).Within(1_000)); // a phone's whole screen
        }

        [Test]
        public void WatermarkIsTheSamePixelSizeInBothShapes()
        {
            var wide = RecordingFormat.WatermarkRect(true, true, 0.08f, 0.5f, 1920, 1080);
            var tall = RecordingFormat.WatermarkRect(true, true, 0.08f, 0.5f, 1080, 1920);
            Assert.That(wide.W * 1920, Is.EqualTo(86.4f).Within(0.01f));
            Assert.That(tall.W * 1080, Is.EqualTo(86.4f).Within(0.01f));
            Assert.That(wide.H * 1080, Is.EqualTo(43.2f).Within(0.01f));
            Assert.That(tall.H * 1920, Is.EqualTo(43.2f).Within(0.01f));
        }

        [Test]
        public void WatermarkStaysInsideEachShapesSafeZone()
        {
            foreach (var (fw, fh) in new[] { (1920, 1080), (1080, 1920), (1280, 720) })
            {
                RecordingFormat.SafeZone(fw, fh, out float l, out float t, out float r, out float b);
                foreach (bool left in new[] { true, false })
                foreach (bool top in new[] { true, false })
                {
                    var rect = RecordingFormat.WatermarkRect(left, top, 0.16f, 0.6f, fw, fh);
                    Assert.That(rect.X, Is.GreaterThanOrEqualTo(l - 1e-5f));
                    Assert.That(rect.Y, Is.GreaterThanOrEqualTo(t - 1e-5f));
                    Assert.That(rect.X + rect.W, Is.LessThanOrEqualTo(r + 1e-5f));
                    Assert.That(rect.Y + rect.H, Is.LessThanOrEqualTo(b + 1e-5f));
                }
            }
            // The tall frame keeps the TikTok / Reels zone of a 1080 x 1920 video.
            RecordingFormat.SafeZone(1080, 1920, out float tl, out float tt, out float tr, out float tb);
            Assert.That(tl * 1080, Is.EqualTo(64f).Within(1e-3f));
            Assert.That((1f - tr) * 1080, Is.EqualTo(160f).Within(1e-3f));
            Assert.That(tt * 1920, Is.EqualTo(180f).Within(1e-3f));
            Assert.That((1f - tb) * 1920, Is.EqualTo(440f).Within(1e-3f));
        }

        [Test]
        public void OnTheWholeScreenTheWatermarkIsClearOfTheHud()
        {
            foreach (var (fw, fh) in new[] { (1920, 888), (1920, 1080), (1552, 1080), (1280, 592) })
                foreach (bool left in new[] { true, false })
                {
                    var r = RecordingFormat.WatermarkRect(left, left, 0.16f, 0.7f, fw, fh, hud: true);
                    Assert.That(r.X, Is.EqualTo(0.04f));
                    Assert.That(r.Y, Is.EqualTo(RecordingFormat.HudFreeTop));
                    Assert.That(r.Y + r.H, Is.LessThan(RecordingFormat.HudFreeBottom));
                    Assert.That(r.X + r.W, Is.LessThan(0.2f)); // the score begins at 0.3
                }
        }

        [Test]
        public void WideWatermarkFallsOutsideTheVerticalCut()
        {
            // The 9:16 cut burns its own mark: the 16:9 file's corner mark must not show in the crop.
            RecordingFormat.CentreCrop(1920, 1080, 1080, 1920, out float keepW, out float keepH);
            Assert.That(keepW, Is.EqualTo(0.3164f).Within(1e-3f));
            Assert.That(keepH, Is.EqualTo(1f));
            float cropLeft = (1f - keepW) / 2f, cropRight = 1f - cropLeft;
            foreach (bool left in new[] { true, false })
            {
                var r = RecordingFormat.WatermarkRect(left, true, 0.16f, 0.6f, 1920, 1080);
                Assert.That(r.X + r.W <= cropLeft || r.X >= cropRight, Is.True);
            }
        }
    }

    public class BodyMaskMapTests
    {
        // A 400 x 200 sensor-shaped mask (landscape); points an eighth in from the corners.
        private static (int, int) At(int turn, float aspect, float vx, float vy, int w = 400, int h = 200)
        {
            Assert.That(BodyMaskMap.Pixel(w, h, turn, aspect, vx, vy, out int px, out int py), Is.True);
            return (px, py);
        }

        [Test]
        public void LandscapeLeftReadsTheStencilAsItIs()
        {
            int turn = BodyMaskMap.StencilTurn(DisplayTurn.LandscapeLeft);
            Assert.That(turn, Is.EqualTo(0));
            // Screen 2:1 like the image: no crop, top-left origin in the mask.
            Assert.That(At(turn, 2f, 0.125f, 0.875f), Is.EqualTo((50, 25)));
            Assert.That(At(turn, 2f, 0.875f, 0.125f), Is.EqualTo((350, 175)));
            Assert.That(At(turn, 2f, 0.5f, 0.5f), Is.EqualTo((200, 100)));
        }

        [Test]
        public void LandscapeRightTurnsTheStencilHalfWay()
        {
            int turn = BodyMaskMap.StencilTurn(DisplayTurn.LandscapeRight);
            Assert.That(turn, Is.EqualTo(180));
            // The screen's top left is the sensor image's bottom right.
            Assert.That(At(turn, 2f, 0.125f, 0.875f), Is.EqualTo((350, 175)));
            Assert.That(At(turn, 2f, 0.875f, 0.125f), Is.EqualTo((50, 25)));
        }

        [Test]
        public void PortraitStaysAsBefore()
        {
            // The old portrait mapping: upright x against sensor y, upright y along sensor x.
            int turn = BodyMaskMap.StencilTurn(DisplayTurn.Portrait);
            Assert.That(At(turn, 0.5f, 0.125f, 0.875f), Is.EqualTo((50, 175)));
        }

        [Test]
        public void WiderScreenCropsTopAndBottom()
        {
            // A 19.5:9 screen over a 4:3 image shows the full width and the middle of the height.
            float aspect = 19.5f / 9f, image = 4f / 3f;
            Assert.That(BodyMaskMap.Pixel(400, 300, 0, aspect, 0.5f, 0.999f, out _, out int py), Is.True);
            float shown = image / aspect;
            Assert.That(py, Is.EqualTo((int)((0.5f - 0.499f * shown) * 300)).Within(1));
        }

        [Test]
        public void MlKitRotationPerSide()
        {
            Assert.That(BodyMaskMap.SensorRotation(90, DisplayTurn.Portrait), Is.EqualTo(90));
            Assert.That(BodyMaskMap.SensorRotation(90, DisplayTurn.LandscapeLeft), Is.EqualTo(0));
            Assert.That(BodyMaskMap.SensorRotation(90, DisplayTurn.LandscapeRight), Is.EqualTo(180));
            Assert.That(BodyMaskMap.SensorRotation(270, DisplayTurn.LandscapeLeft), Is.EqualTo(180));
        }

        [Test]
        public void OutsideTheImageIsAMiss()
        {
            Assert.That(BodyMaskMap.Pixel(400, 200, 0, 2f, 1.2f, 0.5f, out _, out _), Is.False);
            Assert.That(BodyMaskMap.Pixel(0, 200, 0, 2f, 0.5f, 0.5f, out _, out _), Is.False);
        }
    }
}
