using System;

namespace Roomfire.Core
{
    /// <summary>
    /// The 3, 2, 1 before a match. START sets a start time a little ahead on the host clock and sends it to
    /// every phone; each counts down to that moment by itself, so the room starts together. Until then the
    /// match is running but not live (<see cref="Match.IsLive"/>): nobody can fire or score.
    /// </summary>
    public static class MatchCountdown
    {
        /// <summary>From START to GO: the three numbers, and half a second for the start time to reach every phone.</summary>
        public const double Seconds = 3.5;
        /// <summary>How long GO stays on the screen.</summary>
        public const double GoSeconds = 0.8;
        /// <summary>A number's sound goes to the audio clock this long before its moment (cue sheet: at least 250 ms).</summary>
        public const double CueLead = 0.3;
        public const int From = 3, Go = 0, None = -1;

        /// <summary>What shows at <paramref name="now"/>: 3, 2, 1, <see cref="Go"/>, or <see cref="None"/>.</summary>
        public static int Step(double now, double start)
        {
            double left = start - now;
            if (left > From) return None;
            if (left > 0.0) return (int)Math.Ceiling(left);
            return left > -GoSeconds ? Go : None;
        }

        /// <summary>Seconds since the step that shows began.</summary>
        public static double SinceStep(double now, double start, int step) => now - (start - step);

        /// <summary>Whether the sound of step <paramref name="next"/> has to be handed over by now.</summary>
        public static bool CueDue(double now, double start, int next) => next >= Go && now >= start - next - CueLead;
    }
}
