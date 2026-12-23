namespace Roomfire.Core
{
    /// <summary>How hot the phone says it is, in the same words on both systems.</summary>
    public enum PhoneHeat : byte { Fine, Warm, Hot, Critical }

    /// <summary>
    /// Keeps the game playable on a phone that is too slow for it, or gets hot in a long match (DECISIONS 164).
    /// Once a second it says in how large a picture the room, the weapon and the drones are drawn and, close to
    /// overheating, that <see cref="CoolFps"/> pictures a second are enough. Buttons and texts keep the screen's size.
    ///
    /// Heat acts at once. Speed acts after some slow seconds in a row, and only where the size is what costs the time:
    /// not while the GPU has time left, and never again once the smallest picture was no faster. The way back is one
    /// step after a long calm, longer each time it was too early.
    /// </summary>
    public sealed class LoadGovernor
    {
        /// <summary>Pictures a second close to overheating.</summary>
        public const int CoolFps = 30;

        // Width and height as a share of the full ones, step by step. The last step also draws fewer pictures.
        private static readonly float[] Sizes = { 1f, 0.85f, 0.7f, 0.7f };
        private const int Smallest = 2, Coolest = 3;

        private const float SlowShare = 0.9f;  // of the pictures asked for
        private const float BusyShare = 0.7f;  // of a picture's time, for the GPU
        private const float FasterBy = 1.05f;
        private const int StartSeconds = 10, SettleSeconds = 2, SlowSeconds = 4, TrialSeconds = 240;
        public const int CalmSeconds = 120;
        private const int LongestCalm = 960;

        private int _wait = StartSeconds, _slow, _calm, _patience = CalmSeconds, _sinceUp = TrialSeconds;
        private float _sum, _before;
        private bool _sizeHelps = true;

        /// <summary>0 is everything, <see cref="Smallest"/> the smallest picture, <see cref="Coolest"/> also fewer of them.</summary>
        public int Step { get; private set; }
        public float Size => Sizes[Step];
        public bool FewerPictures => Step == Coolest;
        /// <summary>What the last change was for.</summary>
        public string Why { get; private set; } = "";

        /// <summary>
        /// One second gone: the heat, whether the game was being played, its pictures a second, the GPU's time for
        /// one in ms (0 or NaN where the phone does not say) and the pictures asked for. True when the step changed.
        /// </summary>
        public bool Second(PhoneHeat heat, bool playing, float fps, float gpuMs, float asked)
        {
            int least = (int)heat;
            if (_sinceUp < TrialSeconds) _sinceUp++;
            if (Step < least) return Down(least, "hot");

            if (!playing)
            {
                _wait = StartSeconds; // the room and its light are found first, and that is slow on any phone
                _slow = 0;
            }
            else if (_wait > 0) _wait--;
            else if (fps < SlowShare * asked) return Slow(least, fps, gpuMs, asked);
            else _slow = 0;

            if (Step <= least) _calm = 0;
            else if (++_calm >= _patience)
            {
                _sinceUp = 0;
                return Go(Step - 1, "calm");
            }
            return false;
        }

        private bool Slow(int least, float fps, float gpuMs, float asked)
        {
            _calm = 0;
            _sum = _slow == 0 ? fps : _sum + fps;
            if (++_slow < SlowSeconds) return false;
            _slow = 0;
            float mean = _sum / SlowSeconds;
            if (Step >= Smallest)
            {
                if (_before <= 0f || mean >= _before * FasterBy || least >= Smallest) return false;
                _sizeHelps = false;
                return Go(least, "no faster");
            }
            if (!_sizeHelps || (gpuMs > 0f && gpuMs < BusyShare * 1000f / asked)) return false;
            if (_before <= 0f) _before = mean;
            return Down(Step + 1, "slow");
        }

        private bool Down(int step, string why)
        {
            if (_sinceUp < TrialSeconds && _patience < LongestCalm) _patience *= 2; // it had gone back up too early
            _sinceUp = TrialSeconds;
            return Go(step, why);
        }

        private bool Go(int step, string why)
        {
            Step = step;
            Why = why;
            _wait = SettleSeconds;
            _slow = _calm = 0;
            if (step == 0) _before = 0f;
            return true;
        }

        /// <summary>Android's PowerManager: 2 moderate, 3 severe, 4 and more critical. Nothing told (NaN) is fine.</summary>
        public static PhoneHeat OnAndroid(float status) =>
            !(status >= 2f) ? PhoneHeat.Fine : status < 3f ? PhoneHeat.Warm : status < 4f ? PhoneHeat.Hot : PhoneHeat.Critical;

        /// <summary>An iPhone's NSProcessInfo: 1 fair, as in most games, 2 serious, 3 critical.</summary>
        public static PhoneHeat OnIphone(float state) =>
            !(state >= 2f) ? PhoneHeat.Fine : state < 3f ? PhoneHeat.Hot : PhoneHeat.Critical;
    }
}
