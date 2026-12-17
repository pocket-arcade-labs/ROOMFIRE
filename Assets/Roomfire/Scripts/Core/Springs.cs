using UnityEngine;

namespace Roomfire
{
    /// <summary>Damped spring on a Vector3, integrated semi-implicitly. Struct: no allocations.</summary>
    public struct Spring3
    {
        public Vector3 Value;
        public Vector3 Velocity;

        /// <summary>Advance toward <paramref name="target"/>. Sub-steps keep stiff springs stable at low frame rates.</summary>
        public void Step(Vector3 target, float stiffness, float dampingRatio, float dt)
        {
            float damping = 2f * dampingRatio * Mathf.Sqrt(stiffness);
            int steps = Mathf.Clamp(Mathf.CeilToInt(dt / 0.008f), 1, 8);
            float h = dt / steps;
            for (int i = 0; i < steps; i++)
            {
                Vector3 accel = (target - Value) * stiffness - Velocity * damping;
                Velocity += accel * h;
                Value += Velocity * h;
            }
        }

        public void Impulse(Vector3 velocity) => Velocity += velocity;
    }

    /// <summary>Frame-rate independent exponential smoothing factor.</summary>
    public static class Smooth
    {
        public static float Factor(float sharpness, float dt) => 1f - Mathf.Exp(-sharpness * dt);
    }
}
