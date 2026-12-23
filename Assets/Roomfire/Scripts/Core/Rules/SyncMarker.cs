using System;

namespace Roomfire.Core
{
    /// <summary>
    /// The square on the host's screen that gives every phone the same origin (spec §5.1.3): a closed black border round
    /// blocks of mixed sizes that repeat nowhere. The border is what <see cref="MarkerFinder"/> measures, the blocks
    /// say which way up it is, and their many corners are what ARKit and ARCore hold on to.
    /// </summary>
    public static class SyncMarker
    {
        /// <summary>Pixels to a side.</summary>
        public const int Size = 512;
        /// <summary>Where the blocks begin, inside the border and a thin white line.</summary>
        public const int Inner = 56;
        private const int Border = 40, Cells = 7;

        /// <summary>True where it is black, the bottom row first. The same on every phone and in every build.</summary>
        public static bool[] Draw()
        {
            var black = new bool[Size * Size];
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                    black[y * Size + x] = x < Border || y < Border || x >= Size - Border || y >= Size - Border;
            // 7x7 cells, each split at random into 1, 2x2 or 3x3 blocks, about half of them black.
            var rng = new Random(0x0F1E);
            const int span = (Size - 2 * Inner) / Cells;
            for (int cy = 0; cy < Cells; cy++)
                for (int cx = 0; cx < Cells; cx++)
                {
                    int div = 1 + rng.Next(3), sub = span / div;
                    for (int sy = 0; sy < div; sy++)
                        for (int sx = 0; sx < div; sx++)
                        {
                            if (rng.Next(100) < 48) continue;
                            int x0 = Inner + cx * span + sx * sub, y0 = Inner + cy * span + sy * sub;
                            for (int y = y0; y < y0 + sub; y++)
                                for (int x = x0; x < x0 + sub; x++) black[y * Size + x] = true;
                        }
                }
            return black;
        }
    }
}
