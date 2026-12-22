using UnityEngine;

namespace Roomfire.Enemies
{
    /// <summary>
    /// A leg of two bones (thigh, shank) posed to reach a point, bending to one side. Built from where its
    /// joints are at rest, it gives the turn of each bone from that rest pose, so parts modelled in place
    /// need no bone axes of their own.
    /// </summary>
    public readonly struct Limb
    {
        public readonly Vector3 Hip, Knee, Foot;
        private readonly float _upper, _lower;
        private readonly Quaternion _upperRest, _lowerRest;

        public Limb(Vector3 hip, Vector3 knee, Vector3 foot)
        {
            Hip = hip;
            Knee = knee;
            Foot = foot;
            _upper = (knee - hip).magnitude;
            _lower = (foot - knee).magnitude;
            Vector3 axis = Vector3.Cross(knee - hip, foot - knee);
            _upperRest = Quaternion.Inverse(Quaternion.LookRotation(knee - hip, axis));
            _lowerRest = Quaternion.Inverse(Quaternion.LookRotation(foot - knee, axis));
        }

        /// <summary>
        /// Reaches from <paramref name="hip"/> to <paramref name="target"/> with the knee on the
        /// <paramref name="toward"/> side; a target out of reach is met as far as the leg goes.
        /// </summary>
        public void Reach(Vector3 hip, Vector3 target, Vector3 toward, out Vector3 knee, out Vector3 foot, out Quaternion upper, out Quaternion lower)
        {
            Vector3 d = target - hip;
            float span = d.magnitude;
            Vector3 dir = span > 1e-5f ? d / span : (Foot - Hip).normalized;
            span = Mathf.Clamp(span, Mathf.Abs(_upper - _lower) * 1.02f + 1e-4f, (_upper + _lower) * 0.999f);
            Vector3 side = toward - dir * Vector3.Dot(toward, dir);
            if (side.sqrMagnitude < 1e-8f) side = Vector3.Cross(dir, Vector3.right);
            side.Normalize();
            float along = (_upper * _upper + span * span - _lower * _lower) / (2f * span);
            float off = Mathf.Sqrt(Mathf.Max(0f, _upper * _upper - along * along));
            knee = hip + dir * along + side * off;
            foot = hip + dir * span;
            Vector3 axis = Vector3.Cross(knee - hip, foot - knee);
            upper = Quaternion.LookRotation(knee - hip, axis) * _upperRest;
            lower = Quaternion.LookRotation(foot - knee, axis) * _lowerRest;
        }
    }

    /// <summary>
    /// Where a walking machine puts its feet. A foot on the ground stays where it is while the body moves
    /// over it; on its turn it swings to where it will be needed half a stance ahead. The cycle runs on
    /// distance covered, so feet never slide, and a machine that stops with a foot out of place takes the
    /// step that puts it right.
    /// </summary>
    public sealed class Gait
    {
        private struct Foot { public Vector3 Rest, Planted, From, Now; public float Offset, Lift; public bool Swinging, Landed; }

        private readonly Foot[] _feet;
        private readonly float _stride, _swing, _lift, _reach, _settleRate;

        /// <summary>Position in the cycle (0..1).</summary>
        public float Phase { get; private set; }
        /// <summary>0 standing, 1 walking: fades the sway of the body in and out.</summary>
        public float Moving { get; private set; }

        /// <param name="feet">Soles at rest in the body's space, on the floor.</param>
        /// <param name="offsets">Each foot's place in the cycle (0..1).</param>
        /// <param name="stride">Distance covered in one full cycle (m).</param>
        /// <param name="swing">Share of the cycle a foot is in the air.</param>
        /// <param name="lift">Height a swinging foot reaches (m).</param>
        /// <param name="turnRadius">Distance of the feet from the turning axis (m), for steps taken while turning on the spot.</param>
        /// <param name="settleRate">Cycles per second while putting a foot right at a standstill.</param>
        public Gait(Vector3[] feet, float[] offsets, float stride, float swing, float lift, float turnRadius, float settleRate)
        {
            _feet = new Foot[feet.Length];
            for (int i = 0; i < feet.Length; i++) _feet[i] = new Foot { Rest = feet[i], Offset = offsets[i] };
            _stride = stride;
            _swing = swing;
            _lift = lift;
            _reach = turnRadius;
            _settleRate = settleRate;
        }

        public Vector3 this[int foot] => _feet[foot].Now;
        /// <summary>0..1 through its swing, or -1 on the ground.</summary>
        public float Swing(int foot) => _feet[foot].Swinging ? Mathf.Repeat(Phase + _feet[foot].Offset, 1f) / _swing : -1f;
        /// <summary>This foot came down in the last step.</summary>
        public bool Landed(int foot) => _feet[foot].Landed;

        /// <summary>Puts every foot under the body (a machine that has just appeared).</summary>
        public void Reset(Vector3 position, Quaternion rotation, float floorY)
        {
            for (int i = 0; i < _feet.Length; i++)
            {
                ref var f = ref _feet[i];
                f.Planted = Home(in f, position, rotation, floorY);
                f.Now = f.From = f.Planted;
                f.Swinging = f.Landed = false;
            }
            Moving = 0f;
        }

        /// <param name="velocity">The body's velocity (m/s).</param>
        /// <param name="turn">Its turning rate (rad/s).</param>
        public void Step(float dt, Vector3 position, Quaternion rotation, Vector3 velocity, float turn, float floorY)
        {
            velocity.y = 0f;
            float speed = velocity.magnitude;
            float ground = speed + Mathf.Abs(turn) * _reach;        // how fast the feet are being left behind
            float worst = 0f;
            for (int i = 0; i < _feet.Length; i++)
            {
                Vector3 off = Home(in _feet[i], position, rotation, floorY) - _feet[i].Planted;
                worst = Mathf.Max(worst, off.magnitude);
            }
            bool walking = ground > 0.04f * _stride;
            bool swinging = false;
            for (int i = 0; i < _feet.Length; i++) swinging |= _feet[i].Swinging;
            float rate = walking ? ground / _stride : 0f;
            if (swinging || worst > _stride * 0.16f) rate = Mathf.Max(rate, _settleRate);
            Phase = Mathf.Repeat(Phase + rate * dt, 1f);
            Moving = Mathf.MoveTowards(Moving, walking ? 1f : 0f, dt * 4f);

            Vector3 lead = ground > 1e-4f ? velocity * (_stride / ground) : Vector3.zero;
            for (int i = 0; i < _feet.Length; i++)
            {
                ref var f = ref _feet[i];
                float u = Mathf.Repeat(Phase + f.Offset, 1f);
                f.Landed = false;
                if (u >= _swing || rate <= 0f) // a machine that stands still starts no step
                {
                    f.Landed = f.Swinging;
                    f.Swinging = false;
                    f.Now = f.Planted;
                    continue;
                }
                if (!f.Swinging) { f.Swinging = true; f.From = f.Planted; }
                // Where the hip will be when it lands, and half the stance beyond that.
                f.Planted = Home(in f, position, rotation, floorY) + lead * ((_swing - u) * Mathf.Min(1f, ground / (rate * _stride)) + (1f - _swing) * 0.5f);
                float s = u / _swing;
                f.Now = Vector3.Lerp(f.From, f.Planted, s * s * (3f - 2f * s));
                f.Now.y = floorY + Mathf.Sin(s * Mathf.PI) * _lift;
            }
        }

        private static Vector3 Home(in Foot f, Vector3 position, Quaternion rotation, float floorY)
        {
            Vector3 h = position + rotation * f.Rest;
            h.y = floorY;
            return h;
        }
    }

    /// <summary>A value on a spring: knocked, it swings back and settles.</summary>
    public struct Spring
    {
        public Vector3 Value, Velocity;

        /// <param name="rate">Natural frequency (rad/s).</param>
        /// <param name="damping">1 returns without overshoot.</param>
        public void Tick(float dt, float rate, float damping)
        {
            // Semi-implicit steps no longer than 1/120 s: stable at any frame rate the game runs at.
            int n = Mathf.Clamp(Mathf.CeilToInt(dt * 120f), 1, 12);
            float h = Mathf.Min(dt, 0.1f) / n;
            for (int i = 0; i < n; i++)
            {
                Velocity += (-rate * rate * Value - 2f * damping * rate * Velocity) * h;
                Value += Velocity * h;
            }
        }
    }
}
