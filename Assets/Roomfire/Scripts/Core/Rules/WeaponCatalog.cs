namespace Roomfire.Core
{
    /// <summary>
    /// Baseline stats for the six original weapon classes (spec §6). The editor setup
    /// copies these into WeaponDefinition assets; designers tune the assets, not this file.
    /// Names are original designs with no real manufacturer.
    /// </summary>
    public static class WeaponCatalog
    {
        public const int WaspSidearm = 1;
        public const int HaldenSmg = 2;
        public const int CorvinRifle = 3;
        public const int BastionShotgun = 4;
        public const int TallowMarksman = 5;
        public const int MorrowLmg = 6;

        public static readonly string[] DisplayNames =
        {
            "",
            "VK-9 Wasp",
            "Halden PDW-4",
            "Corvin LQ-37",
            "Bastion 12",
            "Tallow DMR",
            "Morrow WX-29",
        };

        public static WeaponStats Get(int id)
        {
            switch (id)
            {
                case WaspSidearm: return Make(id, WeaponClass.Sidearm, FireMode.Semi, 28f, 1, 400f, 15, 60, 1.4f, 6f, 15f, 0.6f, 1.6f, 0.6f);
                case HaldenSmg: return Make(id, WeaponClass.Smg, FireMode.Auto, 22f, 1, 850f, 30, 120, 1.9f, 4f, 10f, 0.55f, 2.4f, 1.0f);
                case CorvinRifle: return Make(id, WeaponClass.AssaultRifle, FireMode.Auto, 30f, 1, 700f, 30, 120, 2.2f, 8f, 20f, 0.7f, 2.0f, 0.5f);
                case BastionShotgun: return Make(id, WeaponClass.Shotgun, FireMode.Pump, 13f, 8, 80f, 6, 30, 3.2f, 2f, 6f, 0.25f, 5.5f, 4.0f);
                case TallowMarksman: return Make(id, WeaponClass.Marksman, FireMode.Semi, 70f, 1, 220f, 10, 40, 2.6f, 15f, 30f, 0.8f, 3.0f, 0.15f);
                case MorrowLmg: return Make(id, WeaponClass.Lmg, FireMode.Auto, 32f, 1, 600f, 75, 150, 4.8f, 10f, 20f, 0.7f, 3.2f, 1.2f);
                default: return default;
            }
        }

        public static bool IsValid(int id) => id >= WaspSidearm && id <= MorrowLmg;

        /// <summary>Gun Game ladder: finish the last rung to win.</summary>
        public static readonly int[] GunGameLadder =
        {
            CorvinRifle, HaldenSmg, MorrowLmg, BastionShotgun, TallowMarksman, WaspSidearm,
        };

        private static WeaponStats Make(int id, WeaponClass cls, FireMode mode, float dmg, int pellets, float rpm,
            int mag, int reserve, float reload, float fStart, float fEnd, float minMul, float hip, float aim)
        {
            return new WeaponStats
            {
                Id = id,
                Class = cls,
                FireMode = mode,
                Damage = dmg,
                Pellets = pellets,
                RoundsPerMinute = rpm,
                MagazineSize = mag,
                ReserveAmmo = reserve,
                ReloadSeconds = reload,
                FalloffStart = fStart,
                FalloffEnd = fEnd,
                MinDamageMultiplier = minMul,
                MaxRange = 40f,
                HipSpread = hip,
                AimSpread = aim,
            };
        }
    }
}
