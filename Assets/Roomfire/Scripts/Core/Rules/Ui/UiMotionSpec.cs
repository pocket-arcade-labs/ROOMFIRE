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
        /// <summary>
        /// A push: both screens travel on one decelerating curve for this long from the same frame (the
        /// shared axis: +32 in, -16 out), and their opacities fade through instead of crossing: the leaving
        /// screen is gone after <see cref="PushOutFade"/> (ease-in) and only then does the arriving one fade
        /// in (<see cref="PushInDelay"/>, then <see cref="PushInFade"/>, ease-out), so no frame at 30 or 60
        /// fps shows two screens of text over each other.
        /// </summary>
        public const int PushIn = 240;
        public const float PushInFrom = 32f;
        public const float PushOutTo = -16f;
        public const int PushOutFade = 90;
        public const int PushInDelay = PushOutFade;
        public const int PushInFade = PushIn - PushInDelay;
        /// <summary>
        /// A pop: the reverse travel, the same fade-through. 180 ms (spec 4 said 140; amended in DECISIONS
        /// 107): at the 30 fps floor a 140 ms pop had one blended frame, so the direction of back was never
        /// seen. The leaving screen is gone after <see cref="PopOutFade"/>, the arriving one fades in after it.
        /// </summary>
        public const int Pop = 180;
        public const int PopOutFade = 60;
        public const int PopInDelay = PopOutFade;
        public const int PopInFade = Pop - PopInDelay;
        /// <summary>
        /// Text that changes in place (the primary's label, the top band's title, a status, a merged toast)
        /// fades through: the old words out in this long (ease-in), then the new ones in over
        /// <see cref="TextIn"/> (ease-out), so two strings are never drawn over each other.
        /// </summary>
        public const int TextOut = 60;
        public const int TextIn = 80;
        /// <summary>
        /// After the persistent primary's action changes (its label or icon: SHOW SYNC CODE becomes START
        /// MATCH) it takes no press for this long, so a tap aimed at the old action never commits the new one.
        /// </summary>
        public const int PrimaryArm = 350;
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
        /// <summary>
        /// Results come on their own, over a game in which a finger fires or turns the player: they take no press this long,
        /// nor while a finger is on the glass, though not longer than <see cref="UnaskedMost"/>.
        /// </summary>
        public const int UnaskedLock = 1000;
        public const int UnaskedMost = 3000;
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
        /// <summary>
        /// The snap's corners (ease-out-back) first reach their rest position this long after they start
        /// moving: the moment of contact, where its tick and haptic land (UiCues.ContactMs).
        /// </summary>
        public const int BracketSnapContact = 60;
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
