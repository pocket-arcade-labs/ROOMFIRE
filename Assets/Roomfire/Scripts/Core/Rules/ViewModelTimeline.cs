using System;

namespace Roomfire.Core
{
    /// <summary>
    /// The channels of a reload at one instant, each 0..1 unless noted. The weapon's view model reads
    /// them (Roomfire.Weapons.WeaponAnimator) and turns them into offsets, part motion and hand blends.
    /// </summary>
    public struct ReloadPose
    {
        /// <summary>How far the weapon is into its reload hold (dip and roll).</summary>
        public float Weapon;
        /// <summary>
        /// Signed tip, about -1..1: down with a jolt as the magazine leaves and held down while it is out
        /// (weapons without moving parts), up in a jolt as the new one seats.
        /// </summary>
        public float Kick;
        /// <summary>Support hand from its handguard pose to its magazine pose.</summary>
        public float HandToMagazine;
        /// <summary>Support hand on to its charging-handle pose (applied after <see cref="HandToMagazine"/>).</summary>
        public float HandToCharge;
        /// <summary>
        /// Weapons without moving parts: the support hand off the handguard for the whole reload (from the
        /// first moment to the last, so its forearm never shows its cut end in the view, DECISIONS 108). It
        /// closes on the magazine when the weapon has a magazine hand pose, else it drops out of view.
        /// </summary>
        public float HandAway;
        /// <summary>Magazine along its slide axis, 0 seated, 1 at the end of its travel.</summary>
        public float MagazineSlide;
        /// <summary>Magazine (and the hand holding it) carried away out of view and back with the new one.</summary>
        public float MagazineAway;
        /// <summary>Magazine release button pressed.</summary>
        public float MagRelease;
        /// <summary>Charging handle pulled back.</summary>
        public float Charge;
        /// <summary>Pump action racked: the forend from home (0) to fully back (1), as an empty reload ends.</summary>
        public float Pump;
        /// <summary>Bolt carrier back: held open by the bolt catch or pulled by the charging handle.</summary>
        public float BoltOpen;
        /// <summary>Bolt catch up (holding the bolt open).</summary>
        public float BoltCatch;
        /// <summary>A belt-fed gun's feed cover, 0 shut, 1 fully up.</summary>
        public float Cover;
        /// <summary>Support hand on to the feed cover (applied after <see cref="HandToMagazine"/>, as the charging handle's is).</summary>
        public float HandToCover;
    }

    /// <summary>The weapon's inspect turn at one instant. Both hands stay on the weapon throughout.</summary>
    public struct InspectPose
    {
        /// <summary>0..1 into the turn that shows the weapon's side.</summary>
        public float Turn;
        /// <summary>Small signed hand wobble while the weapon is held turned, about -1..1.</summary>
        public float Wobble;
    }

    /// <summary>
    /// Engine-free timelines for the procedural first-person animation (DECISIONS 88): reload, fire
    /// cycle, trigger, inspect, breathing and the aim transition. Pure functions of time, no state and
    /// no allocations, so they are unit tested here and mirrored by tools/art/blender/fp_preview.py
    /// (--anim) for review renders. Times are fractions of the reload (0..1) or seconds.
    /// </summary>
    public static class ViewModelTimeline
    {
        /// <summary>Fraction of the bolt cycle spent travelling back; the rest is the return stroke.</summary>
        public const float BoltBackShare = 0.35f;
        /// <summary>Longest bolt cycle in seconds; faster weapons use 80% of their shot interval.</summary>
        public const float MaxBoltCycle = 0.075f;
        /// <summary>Seconds the trigger stays fully squeezed after a shot, then the seconds it takes to come back.</summary>
        public const float TriggerHold = 0.05f, TriggerRelease = 0.09f;

        // Reload phases with moving parts (fractions of the reload). Empty: drop, new magazine, charge.
        public const float MagReleaseAt = 0.15f;
        public const float MagOutStart = 0.18f, MagOutEnd = 0.27f;
        public const float AwayStart = 0.26f, AwayOut = 0.36f, AwayBack = 0.40f, AwayEnd = 0.50f;
        public const float MagInStart = 0.50f, MagSeated = 0.58f;
        public const float ChargeHandStart = 0.62f, ChargeHandOn = 0.70f;
        public const float ChargePullStart = 0.71f, ChargePulled = 0.76f, ChargeRelease = 0.78f, ChargeHome = 0.80f;
        public const float ChargeHandOff = 0.84f, ChargeHandHome = 0.94f;
        // A belt-fed gun's reload (fractions of it): cocked first if it ran dry, cover up, the old belt off to the
        // left, a full one hung and laid in, cover shut.
        public const float BeltCockStart = 0.03f, BeltCocked = 0.07f;
        public const float CoverHandStart = 0.02f, CoverHandOn = 0.11f, CoverLift = 0.12f, CoverUp = 0.21f;
        public const float BeltHandOn = 0.31f, BeltOutStart = 0.33f, BeltOutEnd = 0.41f;
        public const float BeltAwayStart = 0.40f, BeltAwayOut = 0.48f, BeltAwayBack = 0.52f, BeltAwayEnd = 0.60f;
        public const float BeltInStart = 0.60f, BeltSeated = 0.68f;
        public const float CoverHandBack = 0.765f, CoverDrop = 0.775f, CoverShut = 0.835f;
        public const float CoverHandOff = 0.855f, BeltHandHome = 0.97f;
        // The pump, in seconds after a shot, on the strokes heard in the shotgun's shot (tools/audio/weapons.py):
        // back, the hull thrown at the end of the stroke, home. Inside the 0.75 s between two shots.
        public const float PumpBackStart = 0.26f, PumpBack = 0.39f, PumpForwardStart = 0.44f, PumpHome = 0.55f;
        public const float PumpEject = 0.37f;
        /// <summary>
        /// Fraction of an empty pump gun's reload when it is racked (the sound starts there): the shells are in
        /// by <see cref="PumpShellsEnd"/> and the hand is back on the forend.
        /// </summary>
        public const float ReloadPumpAt = 0.76f, PumpShellsEnd = 0.58f;

        /// <summary>The weapon rolls back from its reload hold between these (moving parts).</summary>
        public const float PartsLowerStart = 0.66f, PartsLowerEnd = 0.84f;

        /// <summary>0 below 0, 1 above 1, smoothstep between.</summary>
        public static float Smooth01(float x)
        {
            if (x <= 0f) return 0f;
            if (x >= 1f) return 1f;
            return x * x * (3f - 2f * x);
        }

        /// <summary>Eases from 0 at <paramref name="a"/> to 1 at <paramref name="b"/>.</summary>
        public static float Ramp(float t, float a, float b) => b <= a ? (t >= b ? 1f : 0f) : Smooth01((t - a) / (b - a));

        /// <summary>Up from a to b, held, down from c to d.</summary>
        public static float Window(float t, float a, float b, float c, float d) => Ramp(t, a, b) * (1f - Ramp(t, c, d));

        /// <summary>A short bump centred on c, 1 at c and 0 beyond ±width.</summary>
        public static float Spike(float t, float c, float width)
        {
            float x = 1f - Math.Abs(t - c) / width;
            return x <= 0f ? 0f : x * x;
        }

        /// <summary>
        /// Reload channels at fraction <paramref name="t"/> (0..1) of the reload. <paramref name="parts"/>:
        /// the weapon has a moving magazine, bolt and charging handle (CorvinAR7) and the hand changes the
        /// magazine on screen; otherwise the weapon dips and rolls and the support hand goes to the magazine
        /// (or leaves the view to fetch one) as the reload starts and comes back as it ends.
        /// <paramref name="empty"/>: the magazine was empty, so the bolt is locked back and is released
        /// with the charging handle. <paramref name="pump"/>: a pump gun, which ends an empty reload with one
        /// stroke of its forend. <paramref name="belt"/>: a belt-fed gun with a feed cover that opens. Outside
        /// 0..1 every channel is 0 (the weapon at rest).
        /// </summary>
        public static ReloadPose Reload(float t, bool parts, bool empty, bool pump = false, bool belt = false)
        {
            var p = new ReloadPose();
            if (t <= 0f || t >= 1f) return p;
            if (pump && empty)
            {
                // As below, but the shells are in sooner: the weapon rolls back, the hand takes the forend and
                // racks the first shell into the chamber.
                p.Weapon = Ramp(t, 0.06f, 0.24f) * (1f - Ramp(t, 0.54f, 0.72f));
                p.HandAway = Window(t, 0f, 0.16f, 0.61f, 0.745f);
                p.Pump = Window(t, ReloadPumpAt - 0.012f, ReloadPumpAt + 0.028f, ReloadPumpAt + 0.046f, ReloadPumpAt + 0.082f);
                p.Kick = Spike(t, 0.27f, 0.06f) * -0.5f - 0.6f * Window(t, 0.27f, 0.35f, 0.50f, 0.58f)
                         + 0.6f * Spike(t, ReloadPumpAt + 0.09f, 0.05f);
                return p;
            }
            if (!parts)
            {
                // The hand leaves before the weapon rolls far and is back on the handguard only after the
                // weapon has rolled back, so the support forearm never swings its cut end into the view.
                p.Weapon = Ramp(t, 0.06f, 0.24f) * (1f - Ramp(t, 0.76f, 0.94f));
                p.HandAway = Window(t, 0f, 0.16f, 0.84f, 1f);
                // The magazine out: the muzzle dips and stays down while it is changed, then comes up as
                // the new one seats; held still, the frames from 0.3 to 0.75 were all the same. 0.6 of the
                // kick: the full kick brought the MorrowM60R's support sleeve end to 21 px outside the frame.
                p.Kick = Spike(t, 0.30f, 0.06f) * -0.5f - 0.6f * Window(t, 0.30f, 0.38f, 0.56f, 0.64f) + Spike(t, 0.64f, 0.06f);
                return p;
            }

            if (belt)
            {
                // The hand lifts the cover by its free end, goes to the bandoleer, takes it off with its belt,
                // brings a full one, and comes back to shut the cover. The cover stays up while the belt moves.
                // An open-bolt gun that ran dry has its bolt forward; it is cocked before the cover is lifted.
                p.Weapon = Ramp(t, 0f, 0.12f) * (1f - Ramp(t, CoverShut, BeltHandHome));
                p.HandToCover = Window(t, CoverHandStart, CoverHandOn, CoverUp, BeltHandOn)
                                + Window(t, BeltSeated, CoverHandBack, CoverHandOff, BeltHandHome);
                p.HandToMagazine = Window(t, CoverHandOn, CoverUp, CoverHandBack, CoverShut);
                p.Cover = Window(t, CoverLift, CoverUp, CoverDrop, CoverShut);
                p.MagazineSlide = Ramp(t, BeltOutStart, BeltOutEnd) * (1f - Ramp(t, BeltInStart, BeltSeated));
                p.MagazineAway = Window(t, BeltAwayStart, BeltAwayOut, BeltAwayBack, BeltAwayEnd);
                p.Kick = Spike(t, CoverUp, 0.04f) * -0.3f + Spike(t, BeltOutStart + 0.02f, 0.05f) * -0.5f
                         + Spike(t, BeltSeated, 0.05f) * 0.7f + Spike(t, CoverShut, 0.05f) * 0.9f;
                if (empty) p.BoltOpen = 1f - Ramp(t, BeltCockStart, BeltCocked);
                return p;
            }

            // The weapon rolls back while the hand is still on the magazine (or the charging handle), not
            // after: rolled, the support forearm's end is outside the frame; DECISIONS 108.
            p.Weapon = Ramp(t, 0f, 0.14f) * (1f - Ramp(t, PartsLowerStart, PartsLowerEnd));
            p.MagRelease = Window(t, MagReleaseAt, MagReleaseAt + 0.03f, MagOutStart + 0.04f, MagOutStart + 0.07f);
            p.MagazineSlide = Ramp(t, MagOutStart, MagOutEnd) * (1f - Ramp(t, MagInStart, MagSeated));
            p.MagazineAway = Window(t, AwayStart, AwayOut, AwayBack, AwayEnd);
            p.Kick = Spike(t, MagOutStart + 0.02f, 0.05f) * -0.5f + Spike(t, MagSeated, 0.05f);
            if (empty)
            {
                p.HandToMagazine = Ramp(t, 0.02f, 0.15f) * (1f - Ramp(t, ChargeHandOn, ChargeHandOff));
                p.HandToCharge = Window(t, ChargeHandStart, ChargeHandOn, ChargeHandOff, ChargeHandHome);
                p.Charge = Window(t, ChargePullStart, ChargePulled, ChargeRelease, ChargeHome);
                p.BoltCatch = 1f - Ramp(t, ChargePulled, ChargeRelease);
                // Locked back until the handle is let go; the handle drags it the last bit back.
                float held = 1f - Ramp(t, ChargeRelease, ChargeHome);
                p.BoltOpen = Math.Max(held, p.Charge);
                p.Kick += Spike(t, ChargeHome, 0.04f) * 0.6f;
            }
            else
            {
                // On the magazine until the weapon has rolled back, then forward to the handguard: leaving
                // it mid-roll, the hand floated open beside the gun (review round 3).
                p.HandToMagazine = Ramp(t, 0.02f, 0.15f) * (1f - Ramp(t, PartsLowerEnd, ChargeHandHome));
            }
            return p;
        }

        /// <summary>
        /// Bolt carrier travel (0 forward, 1 fully back) <paramref name="sinceShot"/> seconds after a shot,
        /// for a cycle of <paramref name="cycle"/> seconds: a fast stroke back, then the return.
        /// </summary>
        public static float BoltCycle(float sinceShot, float cycle)
        {
            if (cycle <= 0f || sinceShot < 0f || sinceShot >= cycle) return 0f;
            float x = sinceShot / cycle;
            return x < BoltBackShare ? Smooth01(x / BoltBackShare) : 1f - Smooth01((x - BoltBackShare) / (1f - BoltBackShare));
        }

        /// <summary>
        /// The forend of a pump gun (0 home, 1 fully back) <paramref name="sinceShot"/> seconds after a shot,
        /// quicker in proportion on a weapon that fires faster than the stroke allows.
        /// </summary>
        public static float PumpStroke(float sinceShot, float secondsBetweenShots)
        {
            float x = sinceShot / PumpPace(secondsBetweenShots);
            return Window(x, PumpBackStart, PumpBack, PumpForwardStart, PumpHome);
        }

        /// <summary>Scale on the pump's seconds that keeps it home before the next shot (1 = as designed).</summary>
        public static float PumpPace(float secondsBetweenShots) => Math.Min(1f, Math.Max(0.1f, secondsBetweenShots) / (PumpHome + 0.05f));

        /// <summary>The bolt cycle length for a weapon that fires every <paramref name="secondsBetweenShots"/>.</summary>
        public static float BoltCycleSeconds(float secondsBetweenShots) => Math.Min(MaxBoltCycle, Math.Max(0.02f, secondsBetweenShots * 0.8f));

        /// <summary>Trigger squeeze (0 rest, 1 pulled) <paramref name="sinceShot"/> seconds after a shot.</summary>
        public static float TriggerSqueeze(float sinceShot)
        {
            if (sinceShot < 0f) return 0f;
            if (sinceShot <= TriggerHold) return 1f;
            return 1f - Smooth01((sinceShot - TriggerHold) / TriggerRelease);
        }

        /// <summary>
        /// Inspect at fraction <paramref name="t"/> (0..1): turn out, hold with a little wobble, turn back,
        /// with both hands on the weapon (DECISIONS 111; the support hand let go in 108 and the gun floated).
        /// </summary>
        public static InspectPose Inspect(float t)
        {
            var p = new InspectPose();
            if (t <= 0f || t >= 1f) return p;
            p.Turn = Ramp(t, 0f, 0.28f) * (1f - Ramp(t, 0.72f, 1f));
            p.Wobble = (float)Math.Sin(t * Math.PI * 3.0) * Window(t, 0.2f, 0.35f, 0.6f, 0.75f);
            return p;
        }

        /// <summary>Breathing, -1..1, a slow uneven rhythm (about 15 breaths a minute).</summary>
        public static float Breath(float time)
        {
            double a = time * 1.6;
            return (float)(Math.Sin(a) * 0.8 + Math.Sin(a * 0.5 + 1.3) * 0.2);
        }

        /// <summary>Bump that peaks half way through the aim transition (0 at hip and at full aim).</summary>
        public static float AimTransition(float aimBlend)
        {
            if (aimBlend <= 0f || aimBlend >= 1f) return 0f;
            return (float)Math.Sin(aimBlend * Math.PI);
        }
    }
}
