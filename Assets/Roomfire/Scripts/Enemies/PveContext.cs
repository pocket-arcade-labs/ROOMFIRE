using System;
using System.Collections.Generic;
using Roomfire.CameraRig;
using Roomfire.Effects;
using UnityEngine;

namespace Roomfire.Enemies
{
    /// <summary>What enemies need from the run: where the player and floor are, shared FX/projectiles,
    /// and callbacks into the director. One instance per PvE session; no per-frame allocation.</summary>
    public sealed class PveContext
    {
        public Transform PlayerCamera;
        public float FloorY;
        public ImpactFx Fx;
        public ProjectilePool Projectiles;
        public DebrisField Debris;
        public readonly List<Enemy> Active = new List<Enemy>(16);
        /// <summary>The scanned walls; null when nothing scans.</summary>
        public List<RoomWall> Walls;

        public Action<Enemy, float, bool> OnHit;
        public Action<Enemy> OnKilled;
        public Action<float, Vector3> OnPlayerDamaged;

        public Vector3 PlayerHead => PlayerCamera.position;
        public Vector3 PlayerFeet { get { var p = PlayerCamera.position; p.y = FloorY; return p; } }

        public void Hit(Enemy e, float damage, bool lethal) => OnHit?.Invoke(e, damage, lethal);
        public void Killed(Enemy e) => OnKilled?.Invoke(e);
        public void DamagePlayer(float amount, Vector3 from) => OnPlayerDamaged?.Invoke(amount, from);

        /// <summary>As near to a goal as the scanned walls let a drone come from where the player stands, <paramref name="clear"/> metres in front of them.</summary>
        public Vector3 InRoom(Vector3 from, Vector3 goal, float clear)
        {
            if (Walls == null) return goal;
            foreach (var wall in Walls)
            {
                float here = Vector3.Dot(from - wall.Center, wall.Normal), there = Vector3.Dot(goal - wall.Center, wall.Normal);
                if (here <= clear || there >= clear) continue;
                Vector3 at = Vector3.Lerp(from, goal, (here - clear) / (here - there));
                if (Mathf.Abs(Vector3.Dot(at - wall.Center, wall.Right)) <= wall.HalfWidth) goal = at; // else the way goes past its side
            }
            return goal;
        }

        /// <summary>Push-apart velocity from overlapping enemies (n ≤ 10, so O(n²) is fine).</summary>
        public Vector3 Separation(Enemy self)
        {
            Vector3 push = Vector3.zero;
            Vector3 p = self.transform.position;
            for (int i = 0; i < Active.Count; i++)
            {
                var o = Active[i];
                if (o == self || !o.IsAlive) continue;
                Vector3 d = p - o.transform.position;
                d.y = 0f;
                float min = self.Radius + o.Radius + 0.05f;
                float sq = d.sqrMagnitude;
                if (sq >= min * min || sq < 1e-6f) continue;
                float dist = Mathf.Sqrt(sq);
                push += d / dist * ((min - dist) * 6f);
            }
            return push;
        }
    }
}
