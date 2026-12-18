using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    /// <summary>The Auto shading tier by GPU family (DECISIONS 100).</summary>
    public class ShadingTierRulesTests
    {
        private static bool High(string gpu, string model = "", int mb = 4000) => ShadingTierRules.PicksHigh(gpu, model, mb, out _);

        [Test]
        public void IphoneTwelveIsHighDespiteFourGigabytes()
        {
            Assert.That(ShadingTierRules.PicksHigh("Apple A14 GPU", "iPhone13,2", 3800, out var basis), Is.True);
            Assert.That(basis, Is.EqualTo(TierBasis.Gpu));
            Assert.That(High("Apple A15 GPU"), Is.True);
            Assert.That(High("Apple A17 Pro GPU"), Is.True);
            Assert.That(High("Apple M1 GPU"), Is.True);
            Assert.That(High("Apple A13 GPU", "iPhone12,1", 3800), Is.False);
            Assert.That(High("Apple A12 GPU", "iPhone11,8", 8000), Is.False);
        }

        [Test]
        public void AppleWithoutAFamilyUsesTheModel()
        {
            Assert.That(ShadingTierRules.PicksHigh("Apple GPU", "iPhone13,2", 3800, out var basis), Is.True);
            Assert.That(basis, Is.EqualTo(TierBasis.DeviceModel));
            Assert.That(High("Apple GPU", "iPhone12,8"), Is.False);   // iPhone SE 2nd generation, A13
            Assert.That(High("Apple GPU", "iPhone14,6"), Is.True);    // iPhone SE 3rd generation, A15
            Assert.That(High("Apple GPU", "iPad13,1"), Is.True);      // iPad Air 4, A14
            Assert.That(High("Apple GPU", "iPad12,1"), Is.False);     // iPad 9th generation, A13
        }

        [Test]
        public void AndroidFamilies()
        {
            Assert.That(High("Mali-G78", "Pixel 6", 8000), Is.True);          // Tensor G1
            Assert.That(High("Mali-G710"), Is.True);                          // Tensor G2
            Assert.That(High("Immortalis-G715"), Is.True);
            Assert.That(High("Mali-G77"), Is.True);
            Assert.That(High("Mali-G76", "", 8000), Is.False);
            Assert.That(High("Mali-G57", "", 8000), Is.False);
            Assert.That(High("Mali-G610", "", 8000), Is.False);
            Assert.That(High("Adreno (TM) 650", "", 3000), Is.True);
            Assert.That(High("Adreno (TM) 642L"), Is.True);
            Assert.That(High("Adreno (TM) 740"), Is.True);
            Assert.That(High("Adreno (TM) 618", "", 8000), Is.False);
            Assert.That(High("Xclipse 920"), Is.True);
            Assert.That(High("PowerVR D-Series DXT-48-1536"), Is.True);       // Tensor G5
            Assert.That(High("PowerVR Rogue GE8320", "", 8000), Is.False);
        }

        [Test]
        public void UnknownGpuFallsBackToMemory()
        {
            Assert.That(ShadingTierRules.PicksHigh("Some GPU", "Phone", 8000, out var basis), Is.True);
            Assert.That(basis, Is.EqualTo(TierBasis.Memory));
            Assert.That(High("Some GPU", "Phone", 3800), Is.False);
            Assert.That(High(null, null, 3800), Is.False);
        }
    }
}
