using System;
using System.Collections.Generic;

namespace Roomfire.Core
{
    /// <summary>A navigation request the shell can hold for later.</summary>
    public enum UiNavOp
    {
        Push,
        Replace,
        Pop,
        PopTo,
    }

    /// <summary>What a navigation call did.</summary>
    public enum UiNavResult
    {
        /// <summary>Nothing moved: the screen is already on top, the root cannot pop, the id is not on the stack.</summary>
        NoChange,
        /// <summary>The stack changed now (a change that was travelling is interrupted and the new one lands).</summary>
        Moved,
        /// <summary>Asked while a change was being applied (a screen's OnEnter replacing itself); it runs as soon as that change returns.</summary>
        Queued,
    }

    public readonly struct UiNavRequest : IEquatable<UiNavRequest>
    {
        public readonly UiNavOp Op;
        public readonly string Id;

        public UiNavRequest(UiNavOp op, string id = null)
        {
            if ((op == UiNavOp.Push || op == UiNavOp.Replace || op == UiNavOp.PopTo) && string.IsNullOrEmpty(id))
                throw new ArgumentException(op + " needs a screen id.", nameof(id));
            Op = op;
            Id = op == UiNavOp.Pop ? null : id;
        }

        public bool Equals(UiNavRequest other) => Op == other.Op && Id == other.Id;
        public override bool Equals(object obj) => obj is UiNavRequest r && Equals(r);
        public override int GetHashCode() => ((int)Op << 24) ^ (Id ?? "").GetHashCode();
        public override string ToString() => Op + (Id == null ? "" : " " + Id);
    }

    /// <summary>
    /// Navigation asked for while the shell is in the middle of applying a change (UI v2 shell). Code never
    /// loses a request to the nav lock: a call made outside a change runs at once, interrupting any travel;
    /// a call made from inside one (a screen's OnEnter that replaces itself, a network event handled in
    /// OnExit) waits here, because changing the stack from inside its own Changed event would run the
    /// second change half-way through the first. Requests run in order as soon as the change returns.
    /// <list type="bullet">
    /// <item>The same request twice in a row is kept once (two handlers reacting to one event).</item>
    /// <item>At most <see cref="MaxPending"/> wait; past that the oldest goes (a loop never piles up work).</item>
    /// <item>ResetTo is never queued: it clears the queue and runs, because leaving a room must win.</item>
    /// </list>
    /// </summary>
    public sealed class UiNavQueue
    {
        public const int MaxPending = 8;
        private readonly List<UiNavRequest> _pending = new List<UiNavRequest>();

        public int Count => _pending.Count;
        public IReadOnlyList<UiNavRequest> Pending => _pending;

        /// <summary>Queues a request; false when it repeats the last one and was dropped.</summary>
        public bool Add(UiNavRequest request)
        {
            if (_pending.Count > 0 && _pending[_pending.Count - 1].Equals(request)) return false;
            _pending.Add(request);
            if (_pending.Count > MaxPending) _pending.RemoveAt(0);
            return true;
        }

        /// <summary>Takes the oldest request.</summary>
        public bool TryTake(out UiNavRequest request)
        {
            if (_pending.Count == 0)
            {
                request = default;
                return false;
            }
            request = _pending[0];
            _pending.RemoveAt(0);
            return true;
        }

        public void Clear() => _pending.Clear();

        /// <summary>Runs one request on <paramref name="stack"/>; <paramref name="entry"/> builds the entry for an id (Push, Replace).</summary>
        public static UiNavResult Apply(UiScreenStack stack, UiNavRequest request, Func<string, UiScreenEntry> entry)
        {
            if (stack == null) throw new ArgumentNullException(nameof(stack));
            UiNavChange c;
            switch (request.Op)
            {
                case UiNavOp.Push: c = stack.Push(entry(request.Id)); break;
                case UiNavOp.Replace: c = stack.Replace(entry(request.Id)); break;
                case UiNavOp.Pop: c = stack.Pop(); break;
                default: c = stack.PopTo(request.Id); break;
            }
            return c.Changed ? UiNavResult.Moved : UiNavResult.NoChange;
        }
    }
}
