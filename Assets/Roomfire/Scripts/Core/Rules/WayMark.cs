using System;

namespace Roomfire.Core
{
    /// <summary>
    /// Marks for what the camera does not show (a drone in Defend the Room), engine-free so it is unit tested: a
    /// chevron on an oval round the crosshair, on the side to which the player turns the phone to see it. Unlike
    /// the damage arcs (<see cref="DamageFeedback"/>), which say where a hit came from, it says which way to turn:
    /// something behind is at the left or the right, and what is at the bottom is on the floor ahead.
    /// </summary>
    public static class WayMark
    {
        /// <summary>The oval's half width and half height, as shares of the screen: clear of the buttons and the plates.</summary>
        public const float OvalX = 0.33f, OvalY = 0.31f;
        /// <summary>A mark comes and goes over this long (s).</summary>
        public const float InSeconds = 0.15f, OutSeconds = 0.12f;
        /// <summary>At this distance and nearer a mark is at its strongest, at the other at its faintest (m).</summary>
        public const float NearMeters = 0.9f, FarMeters = 3f;
        /// <summary>From here on a mark is in the danger colour: the drone is about to strike.</summary>
        public const float Strikes = 0.8f;
        /// <summary>Something behind keeps its side until it is this far round on the other (degrees from ahead).</summary>
        private const double KeepsSide = 160.0;
        private const double Degrees = 180.0 / Math.PI;

        /// <summary>
        /// How far to turn, in degrees to the right, from the heading (<paramref name="hx"/>, <paramref name="hz"/>)
        /// to face (<paramref name="x"/>, <paramref name="z"/>). <paramref name="last"/> is the answer before, 0 for
        /// none: right behind the player the shorter way changes sides all the time, and the mark must not.
        /// </summary>
        public static float Turn(float hx, float hz, float x, float z, float last)
        {
            double turn = (Math.Atan2(x, z) - Math.Atan2(hx, hz)) * Degrees;
            if (turn > 180.0) turn -= 360.0;
            else if (turn < -180.0) turn += 360.0;
            if (last > 0f && turn < -KeepsSide) turn += 360.0;
            else if (last < 0f && turn > KeepsSide) turn -= 360.0;
            return (float)turn;
        }

        /// <summary>Degrees above the horizon of a direction with height <paramref name="y"/> over a way of <paramref name="flat"/>.</summary>
        public static float Height(float flat, float y) => (float)(Math.Atan2(y, flat) * Degrees);

        /// <summary>
        /// Where the mark stands: degrees clockwise from the top of the screen, for <paramref name="turn"/> degrees
        /// to the right and <paramref name="up"/> degrees up, on a phone held <paramref name="lean"/> degrees
        /// clockwise of upright.
        /// </summary>
        public static float Angle(float turn, float up, float lean) => (float)(Math.Atan2(turn, up) * Degrees) - lean;

        /// <summary>0 far away to 1 beside the player.</summary>
        public static float Nearness(float meters) =>
            Math.Max(0f, Math.Min(1f, (FarMeters - meters) / (FarMeters - NearMeters)));
    }
}
