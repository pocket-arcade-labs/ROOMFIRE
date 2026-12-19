using System;

namespace Roomfire.Core
{
    /// <summary>
    /// Motion timings of the UI v2 shell (spec 4), in milliseconds, in one place for the C# motion code and
    /// its tests (Motion.uss repeats the CSS-side numbers; UiMotionSpecTests keeps the two in step).
    /// Only opacity, translate and scale move; bars move by scale-x, never width.
    /// </summary>
    public static class UiMotionSpec
    {
        public const int Press = 70;
        public const int Release = 120;
        public const float PressScale = 0.97f;
        /// <summary>Only elements up to this wide scale on press; rows take the s2 fill instead.</summary>
        public const float PressScaleMaxWidth = 480f;
        /// <summary>Inside a ScrollView the pressed state waits this long, so a scroll is not a press.</summary>
        public const int ScrollPressDelay = 80;
        public const int ToggleKnob = 120;
        public const int SegmentUnderline = 140;
        /// <summary>A push ends this long after it starts (the leaving screen's travel; the arriving one's ends with it).</summary>
        public const int PushIn = 240;
        /// <summary>The arriving screen's travel and fade, after its <see cref="PushInDelay"/>: one decelerating move.</summary>
        public const int PushInTravel = PushIn - PushInDelay;
        public const float PushInFrom = 32f;
        public const float PushOutTo = -16f;
        /// <summary>The leaving screen fades out in this long (ease-in) while it travels, so the two never sit
        /// on top of each other at full strength; the arriving screen starts its fade <see cref="PushInDelay"/> late.</summary>
        public const int PushOutFade = 100;
        public const int PushInDelay = 40;
        public const int Pop = 140;
        /// <summary>Pop staggers its fades like the push: the leaving screen is transparent after this long,
        /// and the arriving one starts its fade <see cref="PopInDelay"/> late (ending at <see cref="Pop"/>).</summary>
        public const int PopOutFade = 60;
        public const int PopInDelay = 30;
        public const int PopInTravel = Pop - PopInDelay;
        /// <summary>The pause sheet and dialogs leave faster than they arrive, with ease-in.</summary>
        public const int SheetOut = 160;
        public const int DialogOut = 140;
        public const int LabelCrossfade = 120;
        public const int Veil = 200;
        /// <summary>
        /// After a screen change starts, the chrome and screens refuse taps this long: the two start ticks
        /// plus the primary's 120 ms label crossfade, so a double tap can't fire the old primary twice. It is
        /// not the whole travel; the arriving screen takes taps while it settles.
        /// </summary>
        public const int NavInputLock = 160;
        /// <summary>The top band and the primary fade in and out over this long when a screen adds or drops them.</summary>
        public const int ChromeFade = 120;
        public const int SheetIn = 220;
        public const float SheetFrom = 48f;
        public const int DialogIn = 200;
        public const float DialogFrom = 24f;
        public const float DialogScaleFrom = 0.98f;
        public const int Stagger = 35;
        public const int StaggerMaxItems = 8;
        public const int BracketSnap = 160;
        public const float BracketSnapFrom = 24f;
        public const int BracketTravel = 180;
        public const int LobbyJoin = 160;
        public const int StatusCrossfade = 120;
        /// <summary>Toasts enter (y -16 to 0 and a fade) and leave (back up, ease-in) on their own timings.</summary>
        public const int ToastIn = 200;
        public const int ToastOut = 140;
        /// <summary>A bar or progress underline eases to a new value (a stat change, a step of a known job).</summary>
        public const int BarFill = 240;
        /// <summary>An XP count-up runs this long (results); reduce motion jumps to the value.</summary>
        public const int XpCount = 600;
        /// <summary>A meter segment lights in this long (sync samples, origin progress).</summary>
        public const int MeterSegment = 80;
        public const int ReducedMotion = 120;
        /// <summary>Under reduce motion a leaving screen fades in this long, and the arriving one starts its 120 ms fade after it.</summary>
        public const int ReducedOut = 60;
        /// <summary>Every transition has a fallback timer this much longer than its duration (TransitionEnd is not guaranteed).</summary>
        public const int FallbackSlack = 50;
        /// <summary>Animated text updates at most this often (30 Hz).</summary>
        public const int TextUpdateInterval = 33;

        /// <summary>Delay of the i-th item of a staggered list; items past the cap arrive with the last.</summary>
        public static int StaggerDelay(int index, bool reducedMotion = false)
        {
            if (reducedMotion || index <= 0) return 0;
            return Math.Min(index, StaggerMaxItems - 1) * Stagger;
        }

        /// <summary>Duration a transition runs for: reduced motion turns every one into a 120 ms fade.</summary>
        public static int Duration(int normal, bool reducedMotion) => reducedMotion ? ReducedMotion : normal;

        /// <summary>When to finish a transition whose end event never came.</summary>
        public static int FallbackAfter(int duration) => duration + FallbackSlack;
    }

    /// <summary>Where an async action is on the wait ladder (spec 3R).</summary>
    public enum UiWaitStage
    {
        /// <summary>0-100 ms: the pressed state only.</summary>
        Pressed,
        /// <summary>Up to 400 ms: the label holds.</summary>
        Held,
        /// <summary>Over 400 ms: an inline 3-segment meter, width held.</summary>
        Meter,
        /// <summary>Over 3 s: a line says what is happening.</summary>
        Explain,
        /// <summary>Over 10 s: an error card with the fix and TRY AGAIN.</summary>
        Failed,
    }

    public static class UiWaitLadder
    {
        public const int PressedUntil = 100;
        public const int HeldUntil = 400;
        public const int ExplainAfter = 3000;
        public const int FailAfter = 10000;

        public static UiWaitStage Stage(double elapsedMs)
        {
            if (elapsedMs < PressedUntil) return UiWaitStage.Pressed;
            if (elapsedMs <= HeldUntil) return UiWaitStage.Held;
            if (elapsedMs <= ExplainAfter) return UiWaitStage.Meter;
            if (elapsedMs <= FailAfter) return UiWaitStage.Explain;
            return UiWaitStage.Failed;
        }

        /// <summary>Which of the loading meter's 3 segments is lit at a time (one step every 160 ms).</summary>
        public static int MeterSegment(double elapsedMs) => (int)(Math.Max(0.0, elapsedMs) / 160.0) % 3;
    }
}
