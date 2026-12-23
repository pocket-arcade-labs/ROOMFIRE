using System;
using System.Collections.Generic;

namespace Roomfire.Core
{
    /// <summary>The veil behind a screen (UI v2 spec 1, art direction): room .42 to .65, focus .72, solid .93.</summary>
    public enum UiScrim
    {
        None,
        Room,
        Focus,
        Solid,
    }

    /// <summary>Which way content travels on a change: forward pushes in from the right, back pops from the left.</summary>
    public enum UiNavDirection
    {
        None,
        Forward,
        Back,
    }

    /// <summary>What a screen does with the system back gesture (Android back, predictive back, Escape).</summary>
    public enum UiBackPolicy
    {
        /// <summary>Back pops this screen.</summary>
        Pop,
        /// <summary>The screen asks first (the lobby asks to close or leave the room) and pops itself if confirmed.</summary>
        Ask,
        /// <summary>Back is not ours: Home never intercepts it, so the system's back-to-home preview plays.</summary>
        PassToSystem,
        /// <summary>Back is swallowed: a blocking dialog (a required choice, a host that left) stays open.</summary>
        Ignore,
    }

    /// <summary>What a back press resolved to.</summary>
    public enum UiBackResult
    {
        /// <summary>The top overlay (dialog or sheet) was closed.</summary>
        ClosedOverlay,
        /// <summary>The top screen was popped.</summary>
        Popped,
        /// <summary>The top screen intercepts back and must ask (UiBackPolicy.Ask).</summary>
        Ask,
        /// <summary>Hand the gesture to the system.</summary>
        PassToSystem,
        /// <summary>The top overlay swallows back (UiBackPolicy.Ignore): nothing moves, nothing else gets it.</summary>
        Ignored,
        /// <summary>The top overlay intercepts back and must ask (UiBackPolicy.Ask on an overlay).</summary>
        AskOverlay,
    }

    /// <summary>One screen on the stack: its id, the scrim it sits on and its back policy.</summary>
    public readonly struct UiScreenEntry : IEquatable<UiScreenEntry>
    {
        public readonly string Id;
        public readonly UiScrim Scrim;
        public readonly UiBackPolicy Back;

        public UiScreenEntry(string id, UiScrim scrim, UiBackPolicy back = UiBackPolicy.Pop)
        {
            if (string.IsNullOrEmpty(id)) throw new ArgumentException("A screen needs an id.", nameof(id));
            Id = id;
            Scrim = scrim;
            Back = back;
        }

        public bool IsValid => Id != null;
        public bool Equals(UiScreenEntry other) => Id == other.Id && Scrim == other.Scrim && Back == other.Back;
        public override bool Equals(object obj) => obj is UiScreenEntry e && Equals(e);
        public override int GetHashCode() => (Id ?? "").GetHashCode() ^ ((int)Scrim << 4) ^ (int)Back;
        public override string ToString() => Id ?? "(none)";
    }

    /// <summary>A navigation step: the screen that leaves, the one that arrives and the direction of travel.</summary>
    public readonly struct UiNavChange
    {
        public readonly UiScreenEntry From;
        public readonly UiScreenEntry To;
        public readonly UiNavDirection Direction;

        public UiNavChange(UiScreenEntry from, UiScreenEntry to, UiNavDirection direction)
        {
            From = from;
            To = to;
            Direction = direction;
        }

        /// <summary>False when the request changed nothing (a double tap on the same push, back at the root).</summary>
        public bool Changed => Direction != UiNavDirection.None;
        public UiScrim ScrimFrom => From.IsValid ? From.Scrim : UiScrim.None;
        public UiScrim ScrimTo => To.IsValid ? To.Scrim : UiScrim.None;
        public static UiNavChange None(UiScreenEntry at) => new UiNavChange(at, at, UiNavDirection.None);
    }

    /// <summary>
    /// The screen router's back stack (UI v2 shell, spec 3 flow and 4 motion), engine-free so it is tested
    /// on plain .NET. Screens are pushed and popped; overlays (dialogs, the pause sheet, the seat sheet)
    /// sit above the top screen and are closed first by back. Rules:
    /// <list type="bullet">
    /// <item>An id is on the stack at most once: pushing a screen that is already below pops back to it
    /// (PLAY AGAIN returns to the same lobby, seats kept).</item>
    /// <item>Pushing the screen that is already on top is ignored (a double tap never stacks it twice).</item>
    /// <item>The root never pops: back at the root, or on a PassToSystem screen, goes to the system.</item>
    /// </list>
    /// </summary>
    public sealed class UiScreenStack
    {
        private readonly List<UiScreenEntry> _screens = new List<UiScreenEntry>();
        private readonly List<string> _overlays = new List<string>();
        private readonly List<UiBackPolicy> _overlayBack = new List<UiBackPolicy>();

        public int Count => _screens.Count;
        public bool IsEmpty => _screens.Count == 0;
        public UiScreenEntry Top => _screens.Count > 0 ? _screens[_screens.Count - 1] : default;
        public UiScreenEntry Root => _screens.Count > 0 ? _screens[0] : default;
        public int OverlayCount => _overlays.Count;
        public string TopOverlay => _overlays.Count > 0 ? _overlays[_overlays.Count - 1] : null;

        /// <summary>The open overlays, bottom first. The shell keeps one view per id in step with this list.</summary>
        public IReadOnlyList<string> Overlays => _overlays;

        /// <summary>
        /// The scrim the veil shows now: Focus (.72) while an overlay is open over a lighter screen, so a
        /// dialog always sits on the one focus veil; otherwise the top screen's.
        /// </summary>
        public UiScrim Scrim
        {
            get
            {
                var s = Top.IsValid ? Top.Scrim : UiScrim.None;
                return _overlays.Count > 0 && s != UiScrim.Solid ? UiScrim.Focus : s;
            }
        }

        /// <summary>Fires after every change that moved something.</summary>
        public event Action<UiNavChange> Changed;

        /// <summary>
        /// Fires whenever the overlay list changes, including when a screen change closes the overlays of the
        /// screen that left (the shell must drop their views, or an orphan dialog would block every tap).
        /// </summary>
        public event Action OverlaysChanged;

        public bool Contains(string id) => IndexOf(id) >= 0;

        public UiScreenEntry this[int index] => _screens[index];

        public int IndexOf(string id)
        {
            for (int i = 0; i < _screens.Count; i++)
                if (_screens[i].Id == id) return i;
            return -1;
        }

        /// <summary>Opens a screen on top. Overlays are closed, because they belong to the screen that leaves.</summary>
        public UiNavChange Push(UiScreenEntry entry)
        {
            Require(entry);
            var from = Top;
            if (from.IsValid && from.Id == entry.Id) return UiNavChange.None(from);
            int existing = IndexOf(entry.Id);
            if (existing >= 0) return PopToIndex(existing);
            bool closed = DropOverlays();
            _screens.Add(entry);
            return Emit(new UiNavChange(from, entry, UiNavDirection.Forward), closed);
        }

        /// <summary>Swaps the top screen without leaving a way back to it (primer to Play Safe, scan to lobby).</summary>
        public UiNavChange Replace(UiScreenEntry entry)
        {
            Require(entry);
            if (IsEmpty) return Push(entry);
            var from = Top;
            if (from.Id == entry.Id) return UiNavChange.None(from);
            int existing = IndexOf(entry.Id);
            if (existing >= 0) return PopToIndex(existing);
            bool closed = DropOverlays();
            _screens[_screens.Count - 1] = entry;
            return Emit(new UiNavChange(from, entry, UiNavDirection.Forward), closed);
        }

        /// <summary>Closes the top screen. The root never pops.</summary>
        public UiNavChange Pop()
        {
            if (_screens.Count <= 1) return UiNavChange.None(Top);
            return PopToIndex(_screens.Count - 2);
        }

        /// <summary>Pops back to the screen with this id; nothing happens when it is not on the stack.</summary>
        public UiNavChange PopTo(string id)
        {
            int i = IndexOf(id);
            return i < 0 ? UiNavChange.None(Top) : PopToIndex(i);
        }

        /// <summary>Clears everything and starts again from one root (leaving a room returns Home).</summary>
        public UiNavChange ResetTo(UiScreenEntry root)
        {
            Require(root);
            var from = Top;
            bool closed = DropOverlays();
            if (_screens.Count == 1 && from.Id == root.Id)
            {
                _screens[0] = root;
                if (closed) OverlaysChanged?.Invoke();
                return UiNavChange.None(from);
            }
            _screens.Clear();
            _screens.Add(root);
            return Emit(new UiNavChange(from, root, from.IsValid ? UiNavDirection.Back : UiNavDirection.Forward), closed);
        }

        /// <summary>Empties the stack: everything was put away. No screen follows, so only the overlays' list is told of.</summary>
        public void Clear()
        {
            bool closed = DropOverlays();
            _screens.Clear();
            if (closed) OverlaysChanged?.Invoke();
        }

        public bool HasOverlay(string id) => _overlays.IndexOf(id) >= 0;

        /// <summary>
        /// Opens a dialog or sheet over the top screen. An id is open at most once: opening it again brings
        /// it to the top (and takes the new back policy). Returns false when it was already the top one.
        /// </summary>
        public bool PushOverlay(string id, UiBackPolicy back = UiBackPolicy.Pop)
        {
            if (string.IsNullOrEmpty(id)) throw new ArgumentException("An overlay needs an id.", nameof(id));
            if (back == UiBackPolicy.PassToSystem) back = UiBackPolicy.Pop;
            int i = _overlays.IndexOf(id);
            if (i >= 0 && i == _overlays.Count - 1)
            {
                _overlayBack[i] = back;
                return false;
            }
            if (i >= 0)
            {
                _overlays.RemoveAt(i);
                _overlayBack.RemoveAt(i);
            }
            _overlays.Add(id);
            _overlayBack.Add(back);
            OverlaysChanged?.Invoke();
            return true;
        }

        /// <summary>Closes one overlay by id (or the top one with null). False when it was not open.</summary>
        public bool CloseOverlay(string id = null)
        {
            if (_overlays.Count == 0) return false;
            int i = id == null ? _overlays.Count - 1 : _overlays.IndexOf(id);
            if (i < 0) return false;
            _overlays.RemoveAt(i);
            _overlayBack.RemoveAt(i);
            OverlaysChanged?.Invoke();
            return true;
        }

        /// <summary>What back does now, without doing it.</summary>
        public UiBackResult PeekBack()
        {
            if (_overlays.Count > 0)
            {
                switch (_overlayBack[_overlayBack.Count - 1])
                {
                    case UiBackPolicy.Ignore: return UiBackResult.Ignored;
                    case UiBackPolicy.Ask: return UiBackResult.AskOverlay;
                    default: return UiBackResult.ClosedOverlay;
                }
            }
            if (_screens.Count == 0) return UiBackResult.PassToSystem;
            // A root with nothing under it still asks or swallows back: the game's flow resets the stack
            // to the lobby, and back there must not leave the app.
            if (_screens.Count == 1 && Top.Back == UiBackPolicy.Pop) return UiBackResult.PassToSystem;
            switch (Top.Back)
            {
                case UiBackPolicy.Ask: return UiBackResult.Ask;
                case UiBackPolicy.PassToSystem: return UiBackResult.PassToSystem;
                case UiBackPolicy.Ignore: return UiBackResult.Ignored;
                default: return UiBackResult.Popped;
            }
        }

        /// <summary>
        /// Handles a back press: closes the top overlay (unless it asks or ignores back), else pops the top
        /// screen, else reports Ask (the screen confirms, then calls <see cref="Pop"/>), Ignored or PassToSystem.
        /// </summary>
        public UiBackResult HandleBack(out UiNavChange change)
        {
            change = UiNavChange.None(Top);
            var result = PeekBack();
            if (result == UiBackResult.ClosedOverlay) CloseOverlay();
            else if (result == UiBackResult.Popped) change = Pop();
            return result;
        }

        private UiNavChange PopToIndex(int index)
        {
            var from = Top;
            if (index == _screens.Count - 1) return UiNavChange.None(from);
            bool closed = DropOverlays();
            _screens.RemoveRange(index + 1, _screens.Count - index - 1);
            return Emit(new UiNavChange(from, Top, UiNavDirection.Back), closed);
        }

        private bool DropOverlays()
        {
            if (_overlays.Count == 0) return false;
            _overlays.Clear();
            _overlayBack.Clear();
            return true;
        }

        // Overlays first: by the time Changed runs, the views of the screen that left are gone.
        private UiNavChange Emit(UiNavChange change, bool overlaysClosed = false)
        {
            if (overlaysClosed) OverlaysChanged?.Invoke();
            if (change.Changed) Changed?.Invoke(change);
            return change;
        }

        private static void Require(UiScreenEntry entry)
        {
            if (!entry.IsValid) throw new ArgumentException("A screen entry needs an id.", nameof(entry));
        }
    }
}
