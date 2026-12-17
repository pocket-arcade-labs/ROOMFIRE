using System;

namespace Roomfire.Core
{
    /// <summary>
    /// Friend-or-foe tags over the other players, engine-free so it is unit tested. Each tracked,
    /// living player gets a plate a little above the top of their hit capsule: an ally a downward
    /// chevron in the ally colour with the name over it, an enemy a diamond in the enemy colour with
    /// no name (it shows for <see cref="EnemyNameSeconds"/> after the local player's confirmed hit).
    /// Sides are per viewer; in free-for-all everyone else is an enemy. The plate fades out when the
    /// crosshair ray passes within about a metre of the player's body, so it never covers the person
    /// being aimed at, and it is hidden while the pose is stale or the player is out of play.
    /// Positions come only from the pose each phone shares; nothing reads the camera image.
    /// </summary>
    public static class FoeTags
    {
        /// <summary>The plate's tip sits this far (metres) above the top of the player's capsule.</summary>
        public const float HeadOffset = 0.15f;
        /// <summary>Fully shown when the crosshair ray is at least this far (metres) from the body.</summary>
        public const float AimFadeOuter = 1f;
        /// <summary>Gone when the crosshair ray is this close (metres) to the body or closer.</summary>
        public const float AimFadeInner = 0.6f;
        /// <summary>Opacity change per second as the crosshair comes near or moves away.</summary>
        public const float AimFadeRate = 6f;
        /// <summary>A pose older than this (seconds) counts as lost tracking: no plate.</summary>
        public const double StaleSeconds = 0.5;
        /// <summary>An enemy's name shows this long (seconds) after the local player's confirmed hit on them.</summary>
        public const float EnemyNameSeconds = 2.5f;
        /// <summary>Shape height in metres at the player's distance, before the clamp.</summary>
        public const float ShapeWorldSize = 0.1f;
        /// <summary>Shape height clamp in panel units: legible far away, small up close.</summary>
        public const float ShapeMin = 36f, ShapeMax = 64f;
        /// <summary>
        /// Smoothing sharpness (1/s) of the plate's world anchor against pose-sync jitter. Only the
        /// remote pose is smoothed: the anchor is projected through the current camera every frame,
        /// so the plate never trails the viewer's own phone movement.
        /// </summary>
        public const float PositionSharpness = 20f;
        /// <summary>A world-anchor jump of more than this many metres is taken at once instead of smoothed.</summary>
        public const float SnapMeters = 1f;

        /// <summary>
        /// How a player on <paramref name="team"/> looks to a viewer on <paramref name="viewer"/>:
        /// in a team mode by side (neutral while a team is unknown), without teams always an enemy.
        /// </summary>
        public static Allegiance SideOf(Team team, Team viewer, bool teams)
        {
            if (!teams) return Allegiance.Enemy;
            return TeamView.Of(team, viewer);
        }

        /// <summary>Only players in play are tagged: not in kill-cam, walking back or spectating.</summary>
        public static bool Tagged(LifeState life) => life == LifeState.Alive;

        /// <summary>A pose last received at <paramref name="latest"/> is too old at <paramref name="now"/> (same clock).</summary>
        public static bool IsStale(double latest, double now) => now - latest > StaleSeconds;

        /// <summary>
        /// Distance (metres) from the crosshair ray to the player's body axis, given the axis ends in
        /// camera space with the ray along +z: the 2D distance from the origin to the segment
        /// (<paramref name="ax"/>, <paramref name="ay"/>)-(<paramref name="bx"/>, <paramref name="by"/>).
        /// That is the true perpendicular distance at the player's own depth.
        /// </summary>
        public static float AimDistance(float ax, float ay, float bx, float by)
        {
            float dx = bx - ax, dy = by - ay;
            float len2 = dx * dx + dy * dy;
            float t = len2 > 1e-8f ? -(ax * dx + ay * dy) / len2 : 0f;
            t = Math.Max(0f, Math.Min(1f, t));
            float px = ax + dx * t, py = ay + dy * t;
            return (float)Math.Sqrt(px * px + py * py);
        }

        /// <summary>Target opacity for a crosshair ray <paramref name="aimDistance"/> metres from the body.</summary>
        public static float AimAlpha(float aimDistance)
        {
            float t = (aimDistance - AimFadeInner) / (AimFadeOuter - AimFadeInner);
            return Math.Max(0f, Math.Min(1f, t));
        }

        /// <summary>Moves an opacity toward <paramref name="target"/> at <see cref="AimFadeRate"/>.</summary>
        public static float StepAlpha(float current, float target, float dt)
        {
            float step = AimFadeRate * Math.Max(0f, dt);
            return current < target ? Math.Min(target, current + step) : Math.Max(target, current - step);
        }

        /// <summary>Shape height in panel units for a player where one metre spans <paramref name="unitsPerMeter"/> units.</summary>
        public static float ShapeSize(float unitsPerMeter)
        {
            float s = ShapeWorldSize * unitsPerMeter;
            return Math.Max(ShapeMin, Math.Min(ShapeMax, s));
        }

        /// <summary>
        /// Whether the name shows: always for an ally, for an enemy only within
        /// <see cref="EnemyNameSeconds"/> of the local player's last confirmed hit on them.
        /// </summary>
        public static bool ShowsName(Allegiance side, float secondsSinceHit)
        {
            if (side == Allegiance.Ally) return true;
            return side == Allegiance.Enemy && secondsSinceHit >= 0f && secondsSinceHit < EnemyNameSeconds;
        }

        /// <summary>
        /// Panel units per metre at camera depth <paramref name="depth"/> (metres) on a panel
        /// <paramref name="panelHeight"/> units tall, from the projection matrix's vertical scale
        /// <paramref name="projectionYScale"/> (m11, which is 1 / tan(vFOV/2)). AR drives the camera
        /// through its projection matrix, so this matches the projected position where the field
        /// of view property may not.
        /// </summary>
        public static float UnitsPerMeter(float panelHeight, float projectionYScale, float depth)
        {
            return depth > 1e-4f ? panelHeight * projectionYScale / (2f * depth) : 0f;
        }

        /// <summary>Whether a world-anchor move of (<paramref name="dx"/>, <paramref name="dy"/>, <paramref name="dz"/>) metres is a jump to snap rather than smooth.</summary>
        public static bool Snaps(float dx, float dy, float dz) => dx * dx + dy * dy + dz * dz > SnapMeters * SnapMeters;

        /// <summary>
        /// Frame-rate independent smoothing of one world-anchor coordinate toward <paramref name="target"/>;
        /// a jump that <see cref="Snaps"/> is the caller's cue to take the target at once.
        /// </summary>
        public static float SmoothToward(float current, float target, float dt)
        {
            float k = 1f - (float)Math.Exp(-PositionSharpness * Math.Max(0f, dt));
            return current + (target - current) * k;
        }
    }
}
