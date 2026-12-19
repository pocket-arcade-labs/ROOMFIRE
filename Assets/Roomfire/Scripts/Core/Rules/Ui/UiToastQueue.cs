using System;
using System.Collections.Generic;

namespace Roomfire.Core
{
    /// <summary>
    /// Wording of one kind of toast, keyed so same-kind toasts coalesce (UI v2 spec 2.5):
    /// one subject "{0} joined", two "{0} and {1} joined", more "{0} and {1} others joined".
    /// Without a subject the toast is just <see cref="Single"/>.
    /// </summary>
    public sealed class UiToastKind
    {
        public readonly string Key;
        public readonly string Single;
        public readonly string Pair;
        public readonly string Many;
        /// <summary>Errors and warnings get the warning sound and haptic once (spec 3R).</summary>
        public readonly bool IsWarning;
        /// <summary>A fixed duration in seconds (the 5 s UNDO toast), or 0 for the length rule.</summary>
        public readonly double FixedSeconds;
        /// <summary>The subjects are player names (joined, left): the host cleans, capitalises and isolates them. A reason toast's subject is copy.</summary>
        public readonly bool SubjectsAreNames;

        /// <summary>
        /// The answer to the player's own tap on a disabled control (the reason it is disabled). It is
        /// feedback to a direct touch, so it never waits: it replaces whatever is on screen at once and
        /// can never be dropped by a burst (see <see cref="UiToastQueue.Post"/>).
        /// </summary>
        public readonly bool IsReason;

        public UiToastKind(string key, string single, string pair = null, string many = null, bool isWarning = false, double fixedSeconds = 0, bool subjectsAreNames = true, bool isReason = false)
        {
            if (string.IsNullOrEmpty(key)) throw new ArgumentException("A toast kind needs a key.", nameof(key));
            Key = key;
            Single = single ?? "";
            Pair = pair;
            Many = many;
            IsWarning = isWarning;
            FixedSeconds = fixedSeconds;
            SubjectsAreNames = subjectsAreNames;
            IsReason = isReason;
        }

        /// <summary>Same-kind toasts merge only when the wording can name more than one subject.</summary>
        public bool Coalesces => Pair != null || Many != null;

        public string Format(IReadOnlyList<string> subjects)
        {
            int n = subjects == null ? 0 : subjects.Count;
            if (n == 0) return Single;
            if (n == 1) return string.Format(Single, subjects[0]);
            if (n == 2 && Pair != null) return string.Format(Pair, subjects[0], subjects[1]);
            if (Many != null) return string.Format(Many, subjects[0], n - 1);
            return string.Format(Pair ?? Single, subjects[0], subjects[1]);
        }
    }

    /// <summary>One toast: its kind, the subjects merged into it and its line of text.</summary>
    public sealed class UiToast
    {
        private readonly List<string> _subjects = new List<string>();

        internal UiToast(int id, UiToastKind kind, string subject, string detail)
        {
            Id = id;
            Kind = kind;
            Detail = detail;
            if (!string.IsNullOrEmpty(subject)) _subjects.Add(subject);
            Refresh();
        }

        public int Id { get; }
        public UiToastKind Kind { get; }
        /// <summary>Optional second line ("Effects lowered. Take a break soon.").</summary>
        public string Detail { get; }
        public IReadOnlyList<string> Subjects => _subjects;
        /// <summary>The line of text, formatted once per change (not every tick).</summary>
        public string Text { get; private set; }
        /// <summary>Seconds on screen: the kind's fixed time, or the length rule over both lines.</summary>
        public double Duration { get; private set; }
        /// <summary>When it was shown (or last re-shown by a merge), on the queue's clock; NaN while waiting.</summary>
        public double ShownAt { get; internal set; } = double.NaN;
        /// <summary>When it first came on screen; merges never move this. NaN while waiting.</summary>
        public double FirstShownAt { get; internal set; } = double.NaN;
        public bool IsShowing => !double.IsNaN(ShownAt);
        public bool IsWarning => Kind.IsWarning;

        /// <summary>When a warning posted behind this plain toast cuts it short; +inf otherwise.</summary>
        public double CutAt { get; internal set; } = double.PositiveInfinity;

        /// <summary>
        /// When it leaves: its time from the last merge or repeat, but never later than
        /// <see cref="UiToastQueue.MaxTotalSeconds"/> after it first showed, so a join burst cannot pin it,
        /// and never later than <see cref="CutAt"/>.
        /// </summary>
        public double EndsAt => Math.Min(Math.Min(ShownAt + Duration, FirstShownAt + UiToastQueue.MaxTotalSeconds), CutAt);

        /// <summary>True if posting (kind, subject, detail) would say exactly what this toast says.</summary>
        internal bool Says(UiToastKind kind, string subject, string detail)
        {
            if (kind.Key != Kind.Key || detail != Detail) return false;
            if (string.IsNullOrEmpty(subject)) return _subjects.Count == 0;
            return Kind.Coalesces ? _subjects.Contains(subject) : _subjects.Count == 1 && _subjects[0] == subject;
        }

        internal bool Merge(string subject)
        {
            if (string.IsNullOrEmpty(subject) || _subjects.Contains(subject)) return false;
            _subjects.Add(subject);
            Refresh();
            return true;
        }

        private void Refresh()
        {
            Text = Kind.Format(_subjects);
            Duration = Kind.FixedSeconds > 0 ? Kind.FixedSeconds : UiToastQueue.DurationFor(Text.Length + (Detail?.Length ?? 0));
        }
    }

    /// <summary>What a toast queue call changed, for the view.</summary>
    public enum UiToastChange
    {
        None,
        /// <summary>A new toast is on screen.</summary>
        Shown,
        /// <summary>The toast on screen merged another subject; its text changed and its time restarted.</summary>
        Updated,
        /// <summary>The toast on screen timed out or was dismissed and nothing replaced it.</summary>
        Hidden,
    }

    /// <summary>
    /// Toasts one at a time, top centre under the top band (UI v2 spec 2.5). Duration is
    /// 2.5 s + 60 ms per character, capped at 6 s. A toast of the same kind as one on screen or
    /// waiting merges into it ("DANA and 2 others joined") instead of queueing, and a merge into the
    /// toast on screen restarts its time, up to 8 s in all from when it first showed. A repeat of the
    /// toast on screen (the same reason tapped again) only restarts its time, within the same 8 s; a
    /// repeat of a waiting toast is ignored, so repeated taps never build a backlog. Warnings wait
    /// ahead of plain toasts and are the last to be dropped when a burst overflows the queue, and a
    /// warning cuts the plain toast on screen short once it has been up <see cref="PreemptAfterSeconds"/>.
    /// A reason (<see cref="UiToastKind.IsReason"/>: why the control the player just tapped is disabled)
    /// shows at once, in place of whatever is on screen; the toast it displaced comes back after it,
    /// unless it was a reason or had already been readable for <see cref="PreemptAfterSeconds"/> (a
    /// warning always comes back). Nothing ever waits behind a reason or drops one.
    /// Time is passed in (seconds on any monotonic clock), so the rules are tested without a frame loop.
    /// </summary>
    public sealed class UiToastQueue
    {
        public const double BaseSeconds = 2.5;
        public const double SecondsPerCharacter = 0.06;
        public const double MaxSeconds = 6.0;
        /// <summary>A toast that keeps merging still leaves this long after it first showed.</summary>
        public const double MaxTotalSeconds = 8.0;
        /// <summary>Waiting toasts beyond this drop the oldest waiting one, so a burst never builds a backlog.</summary>
        public const int MaxWaiting = 4;
        /// <summary>A warning replaces the plain toast on screen once that has been readable this long.</summary>
        public const double PreemptAfterSeconds = 1.0;

        private readonly List<UiToast> _waiting = new List<UiToast>();
        private int _nextId = 1;

        public UiToast Current { get; private set; }
        public int WaitingCount => _waiting.Count;
        /// <summary>True while a toast is on screen or waiting; the view can stop its clock when false.</summary>
        public bool IsBusy => Current != null || _waiting.Count > 0;

        /// <summary>Fires on every change the view must draw.</summary>
        public event Action<UiToastChange, UiToast> Changed;

        public static double DurationFor(int characters)
        {
            double s = BaseSeconds + SecondsPerCharacter * Math.Max(0, characters);
            return Math.Min(s, MaxSeconds);
        }

        /// <summary>Adds a toast at time <paramref name="now"/>. Returns the toast it ended up in.</summary>
        public UiToast Post(UiToastKind kind, double now, string subject = null, string detail = null)
        {
            if (kind == null) throw new ArgumentNullException(nameof(kind));
            if (Current != null && Current.Says(kind, subject, detail))
            {
                // A repeat: the same words stay up a little longer (EndsAt still caps it); no redraw.
                Current.ShownAt = now;
                return Current;
            }
            foreach (var w in _waiting)
                if (w.Says(kind, subject, detail)) return w;
            if (kind.Coalesces)
            {
                if (Current != null && Current.Kind.Key == kind.Key && detail == Current.Detail)
                {
                    if (Current.Merge(subject))
                    {
                        Current.ShownAt = now;
                        Raise(UiToastChange.Updated, Current);
                    }
                    return Current;
                }
                foreach (var w in _waiting)
                {
                    if (w.Kind.Key == kind.Key && detail == w.Detail)
                    {
                        w.Merge(subject);
                        return w;
                    }
                }
            }
            var toast = new UiToast(_nextId++, kind, subject, detail);
            if (kind.IsReason && Current != null)
            {
                var gone = Current;
                Current = null;
                bool back = !gone.Kind.IsReason && (gone.IsWarning || now - gone.FirstShownAt < PreemptAfterSeconds);
                if (back)
                {
                    gone.ShownAt = gone.FirstShownAt = double.NaN;
                    gone.CutAt = double.PositiveInfinity;
                    Enqueue(gone, front: true);
                }
                Show(toast, now);
                return toast;
            }
            if (Current == null)
            {
                Show(toast, now);
            }
            else
            {
                Enqueue(toast);
                if (toast.IsWarning && !Current.IsWarning)
                {
                    Current.CutAt = Math.Max(now, Current.FirstShownAt + PreemptAfterSeconds);
                    if (now >= Current.EndsAt) Advance(now);
                }
            }
            return toast;
        }

        /// <summary>Advances time: the toast on screen leaves when its time is up and the next one shows.</summary>
        public UiToastChange Tick(double now)
        {
            if (Current == null || now < Current.EndsAt) return UiToastChange.None;
            return Advance(now);
        }

        /// <summary>Removes the toast on screen now (a tap on it, or the screen that posted it left).</summary>
        public UiToastChange Dismiss(double now) => Current == null ? UiToastChange.None : Advance(now);

        /// <summary>Drops everything, on screen and waiting.</summary>
        public void Clear()
        {
            _waiting.Clear();
            if (Current == null) return;
            var gone = Current;
            Current = null;
            Raise(UiToastChange.Hidden, gone);
        }

        private UiToastChange Advance(double now)
        {
            var gone = Current;
            Current = null;
            if (_waiting.Count > 0)
            {
                var next = _waiting[0];
                _waiting.RemoveAt(0);
                Show(next, now);
                return UiToastChange.Shown;
            }
            Raise(UiToastChange.Hidden, gone);
            return UiToastChange.Hidden;
        }

        // Warnings go after the last waiting warning (ahead of every plain toast); plain toasts go last, or
        // first among the plain ones when a reason displaced them (front). Over MaxWaiting, the oldest
        // plain toast is dropped; only a queue of warnings drops a warning.
        private void Enqueue(UiToast toast, bool front = false)
        {
            int at = _waiting.Count;
            if (toast.IsWarning || front)
            {
                at = 0;
                while (at < _waiting.Count && _waiting[at].IsWarning && !(front && toast.IsWarning)) at++;
            }
            _waiting.Insert(at, toast);
            if (_waiting.Count <= MaxWaiting) return;
            int drop = -1;
            for (int i = 0; i < _waiting.Count; i++)
                if (!_waiting[i].IsWarning) { drop = i; break; }
            _waiting.RemoveAt(drop >= 0 ? drop : 0);
        }

        private void Show(UiToast toast, double now)
        {
            Current = toast;
            toast.ShownAt = now;
            toast.FirstShownAt = now;
            Raise(UiToastChange.Shown, toast);
        }

        private void Raise(UiToastChange change, UiToast toast) => Changed?.Invoke(change, toast);
    }
}
