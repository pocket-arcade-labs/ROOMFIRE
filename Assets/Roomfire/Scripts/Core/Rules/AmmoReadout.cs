namespace Roomfire.Core
{
    /// <summary>The text prompt under the crosshair about the magazine.</summary>
    public enum AmmoPrompt : byte
    {
        /// <summary>No prompt: enough rounds left, or a reload is under way.</summary>
        None = 0,
        /// <summary>A quarter of the magazine or less is left.</summary>
        Low = 1,
        /// <summary>The magazine is empty and there are rounds to reload from.</summary>
        Reload = 2,
        /// <summary>The magazine is empty and nothing is left to reload from.</summary>
        NoAmmo = 3,
    }

    /// <summary>
    /// What the HUD says about ammunition, engine-free so it is unit tested. Low ammo is never shown
    /// by colour alone: the magazine count turns red and a text prompt appears under the crosshair.
    /// </summary>
    public static class AmmoReadout
    {
        /// <summary>True at a quarter of the magazine or less (at least the last round).</summary>
        public static bool IsLow(int inMag, int magazineSize) => inMag <= System.Math.Max(1, magazineSize / 4);

        /// <summary>The prompt for this magazine state; none while reloading, since the reload bar shows it.</summary>
        public static AmmoPrompt Prompt(int inMag, int magazineSize, bool reloading, bool canReload)
        {
            if (reloading) return AmmoPrompt.None;
            if (inMag <= 0) return canReload ? AmmoPrompt.Reload : AmmoPrompt.NoAmmo;
            return IsLow(inMag, magazineSize) ? AmmoPrompt.Low : AmmoPrompt.None;
        }

        /// <summary>Whether pressing RELOAD would do anything: false with a full magazine or nothing to reload from.</summary>
        public static bool ReloadUseful(int inMag, int magazineSize, bool canReload) => canReload && inMag < magazineSize;

        /// <summary>Prompt text, in capitals like every HUD label; empty for <see cref="AmmoPrompt.None"/>.</summary>
        public static string Text(AmmoPrompt prompt)
        {
            switch (prompt)
            {
                case AmmoPrompt.Low: return "LOW AMMO";
                case AmmoPrompt.Reload: return "RELOAD";
                case AmmoPrompt.NoAmmo: return "NO AMMO";
                default: return "";
            }
        }
    }
}
