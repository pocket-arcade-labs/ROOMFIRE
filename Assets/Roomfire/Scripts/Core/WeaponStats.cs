using System;

namespace Roomfire.Core
{
    /// <summary>
    /// Engine-free weapon numbers. The Unity-side WeaponDefinition ScriptableObject
    /// holds one of these, so host validation and client presentation read the same data.
    /// </summary>
    [Serializable]
    public struct WeaponStats
    {
        public int Id;
        public WeaponClass Class;
        public FireMode FireMode;

        /// <summary>Damage of one pellet at full strength.</summary>
        public float Damage;
        /// <summary>Pellets per shot (1 for everything but shotguns).</summary>
        public int Pellets;
        public float RoundsPerMinute;
        public int MagazineSize;
        public int ReserveAmmo;
        public float ReloadSeconds;

        /// <summary>Full damage up to this distance in metres.</summary>
        public float FalloffStart;
        /// <summary>Damage reaches <see cref="MinDamageMultiplier"/> at this distance.</summary>
        public float FalloffEnd;
        public float MinDamageMultiplier;
        /// <summary>Shots beyond this distance do nothing. Rooms are small; this mostly catches cheats.</summary>
        public float MaxRange;

        /// <summary>Spread cone half-angle in degrees.</summary>
        public float HipSpread;
        public float AimSpread;

        public float SecondsBetweenShots => RoundsPerMinute > 0f ? 60f / RoundsPerMinute : float.MaxValue;
        public float MaxShotDamage => Damage * Math.Max(1, Pellets);
    }

    public static class DamageModel
    {
        /// <summary>
        /// Damage of one pellet at <paramref name="distance"/> metres, with a linear
        /// falloff between FalloffStart and FalloffEnd, clamped at MinDamageMultiplier.
        /// </summary>
        public static float PelletDamage(in WeaponStats w, float distance, float multiplier = 1f)
        {
            if (distance < 0f) distance = 0f;
            if (w.MaxRange > 0f && distance > w.MaxRange) return 0f;
            return w.Damage * FalloffMultiplier(in w, distance) * multiplier;
        }

        public static float FalloffMultiplier(in WeaponStats w, float distance)
        {
            if (distance <= w.FalloffStart) return 1f;
            if (w.FalloffEnd <= w.FalloffStart || distance >= w.FalloffEnd) return w.MinDamageMultiplier;
            float t = (distance - w.FalloffStart) / (w.FalloffEnd - w.FalloffStart);
            return 1f + (w.MinDamageMultiplier - 1f) * t;
        }

        /// <summary>Damage of a whole shot where <paramref name="pelletsHit"/> pellets hit.</summary>
        public static float ShotDamage(in WeaponStats w, float distance, int pelletsHit, float multiplier = 1f)
        {
            int pellets = Math.Max(1, w.Pellets);
            if (pelletsHit < 0) pelletsHit = 0;
            if (pelletsHit > pellets) pelletsHit = pellets;
            return PelletDamage(in w, distance, multiplier) * pelletsHit;
        }

        /// <summary>Front-armor reduction used by PvE enemies such as the Breacher.</summary>
        public static float ApplyArmor(float damage, float armorReduction)
        {
            if (armorReduction <= 0f) return damage;
            if (armorReduction >= 1f) return 0f;
            return damage * (1f - armorReduction);
        }
    }
}
