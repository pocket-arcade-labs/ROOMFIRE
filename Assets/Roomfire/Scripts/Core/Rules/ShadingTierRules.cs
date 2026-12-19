using System;

namespace Roomfire.Core
{
    /// <summary>What the Auto shading tier based its choice on.</summary>
    public enum TierBasis : byte
    {
        /// <summary>The GPU name ("Apple A14 GPU", "Mali-G78", "Adreno (TM) 650", ...).</summary>
        Gpu = 0,
        /// <summary>An Apple device whose GPU name says nothing: the model identifier ("iPhone13,2").</summary>
        DeviceModel = 1,
        /// <summary>Neither is known: the device memory (<see cref="LightMath.HighTierMinMemoryMb"/>).</summary>
        Memory = 2,
    }

    /// <summary>
    /// The Auto rule for the weapon shading tier (DECISIONS 100): by GPU family, because memory says
    /// little about the GPU (an iPhone 12, A14 with 4 GB, has a stronger GPU than many 8 GB phones).
    /// High is Apple A14 and later and every M chip, iPhone 12 and later, iPad models from iPad13
    /// (A14 / M1) on; Mali-G77 and G78, Mali and Immortalis from G710 (Valhall 4th generation and
    /// later, Pixel 6 to 9); Adreno 640 and later; Samsung Xclipse; PowerVR D-Series (Pixel 10).
    /// Older or smaller families are Low; an unknown name falls back to the memory rule. Nothing here
    /// allocates beyond the call's own locals.
    /// Known gaps (Phase A review): Arm's 2025 names ("Mali-G1-Ultra") read as G1 and fall to Low unless
    /// the memory rule lifts them; Adreno numbers do not track speed across tiers, so the mid-range
    /// 710/720 count as High. Revisit with the device telemetry (its header logs the GPU and the tier).
    /// </summary>
    public static class ShadingTierRules
    {
        public const int AppleHighFromA = 14;
        public const int IphoneHighFromMajor = 13;
        public const int IpadHighFromMajor = 13;
        public const int AdrenoHighFrom = 640;
        public const int MaliHighFrom3Digit = 710;
        public const int MaliHighFrom2Digit = 77;

        /// <summary>
        /// True for the high tier. <paramref name="gpuName"/> is SystemInfo.graphicsDeviceName,
        /// <paramref name="deviceModel"/> SystemInfo.deviceModel, <paramref name="memoryMb"/>
        /// SystemInfo.systemMemorySize.
        /// </summary>
        public static bool PicksHigh(string gpuName, string deviceModel, int memoryMb, out TierBasis basis)
        {
            string gpu = gpuName ?? "";
            basis = TierBasis.Gpu;

            // Apple: "Apple A14 GPU", "Apple M1 GPU".
            int apple = IndexOf(gpu, "Apple ");
            if (apple >= 0)
            {
                int i = apple + 6;
                if (i < gpu.Length && gpu[i] == 'M' && i + 1 < gpu.Length && char.IsDigit(gpu[i + 1])) return true;
                if (i < gpu.Length && gpu[i] == 'A' && Number(gpu, i + 1, out int a)) return a >= AppleHighFromA;
            }

            // Mali-G78, Mali-G710, Immortalis-G715.
            if (IndexOf(gpu, "Immortalis") >= 0) return true;
            int mali = IndexOf(gpu, "Mali-G");
            if (mali >= 0 && Number(gpu, mali + 6, out int g, out int digits))
                return digits >= 3 ? g >= MaliHighFrom3Digit : g >= MaliHighFrom2Digit && g < 100;

            // Adreno (TM) 650, Adreno 642L.
            int adreno = IndexOf(gpu, "Adreno");
            if (adreno >= 0)
            {
                int i = adreno + 6;
                while (i < gpu.Length && !char.IsDigit(gpu[i])) i++;
                if (Number(gpu, i, out int n)) return n >= AdrenoHighFrom;
            }

            if (IndexOf(gpu, "Xclipse") >= 0) return true;
            if (IndexOf(gpu, "PowerVR") >= 0) return IndexOf(gpu, "D-Series") >= 0 || IndexOf(gpu, "DXT") >= 0;

            // An Apple device whose GPU name carries no family: its model identifier.
            string model = deviceModel ?? "";
            if (StartsWith(model, "iPhone") && Number(model, 6, out int phone))
            {
                basis = TierBasis.DeviceModel;
                return phone >= IphoneHighFromMajor;
            }
            if (StartsWith(model, "iPad") && Number(model, 4, out int pad))
            {
                basis = TierBasis.DeviceModel;
                return pad >= IpadHighFromMajor;
            }

            basis = TierBasis.Memory;
            return LightMath.AutoPicksHighTier(memoryMb);
        }

        private static int IndexOf(string s, string part) => s.IndexOf(part, StringComparison.OrdinalIgnoreCase);

        private static bool StartsWith(string s, string part) => s.StartsWith(part, StringComparison.Ordinal);

        private static bool Number(string s, int at, out int value) => Number(s, at, out value, out _);

        /// <summary>The decimal number starting at <paramref name="at"/> (at most 6 digits).</summary>
        private static bool Number(string s, int at, out int value, out int digits)
        {
            value = 0;
            digits = 0;
            for (int i = at; i < s.Length && digits < 6 && s[i] >= '0' && s[i] <= '9'; i++, digits++)
                value = value * 10 + (s[i] - '0');
            return digits > 0;
        }
    }
}
