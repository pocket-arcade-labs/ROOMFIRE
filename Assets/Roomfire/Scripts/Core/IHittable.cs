using UnityEngine;

namespace Roomfire
{
    /// <summary>Shot data handed to whatever a hitscan ray hits.</summary>
    public struct HitInfo
    {
        public int WeaponId;
        public int ShooterId;
        public Vector3 Point;
        public Vector3 Normal;
        public Vector3 Direction;
        public float Distance;
        public float Damage;
        public int Pellets;
    }

    /// <summary>Anything a weapon can hit: PvE enemies, remote player capsules, room surfaces.</summary>
    public interface IHittable
    {
        /// <summary>Surface type, for impact effects and sounds.</summary>
        SurfaceKind Surface { get; }
        void OnHit(in HitInfo hit);
    }

    public enum SurfaceKind : byte
    {
        Room = 0,
        Metal = 1,
        Shield = 2,
    }
}
