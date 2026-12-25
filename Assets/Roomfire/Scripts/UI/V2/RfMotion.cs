using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Roomfire.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI.V2
{
    public enum RfMove { PushIn, PushOut, PopIn, PopOut, Sheet, Dialog, Join, Leave, Fade, TextOut, TextIn }

    /// <summary>
    /// Enter and exit transitions (spec 4) on the classes in Motion.uss. An element shows with
    /// .rf-m--kind and .rf-m--off, then drops .rf-m--off so it travels to rest; it hides with the
    /// kind's exit class (ease-in, faster: sheet 160, dialog 140) and .rf-m--off.
    /// <list type="bullet">
    /// <item>A show starts two scheduler ticks later, so the away state is resolved for one frame first
    /// and the transition really runs (one tick can land before styles resolve). A hide waits the same
    /// two ticks (it is inert at once), so an exit and an entrance asked for together (a push, a
    /// crossfade) start in the same frame: the leaving screen never runs ahead of the arriving one.</item>
    /// <item>The away state is applied with an inline transition-duration and -delay of 0. A transition
    /// starts whenever a value changes under a non-zero duration or delay, so without it an element already at
    /// rest (a seat that joins, a reused card) would start fading out on the move's own curve and
    /// then turn round two ticks later: a dip, not an entrance. Duration and delay come back in the
    /// same style pass that drops .rf-m--off.</item>
    /// <item>It finishes on the TransitionEndEvent for opacity, or after delay + duration + 50 ms.
    /// TransitionCancelEvent is not completion: Unity sends it whenever a running transition's
    /// property changes again (a show that interrupts a hide), and taking it as the end would run
    /// the old step's finish early. The fallback timer covers a cancelled transition.</item>
    /// <item>A per-element generation counter stops a stale finish (a hide that lands after a newer show).</item>
    /// <item>A show that interrupts a hide still running turns the element round from where it is (its
    /// current opacity and offset) instead of snapping it to the away state and starting over.</item>
    /// <item>Show reports when its transition really starts (<c>started</c>): cues tied to a move are
    /// played from there (plus UiCues.ContactMs), not from the call, which is two ticks earlier.</item>
    /// <item>A hiding element, and a showing one when asked, is inert: presses, clicks and submits stop
    /// at it during trickle-down, so a screen in motion can't take a tap. Controls also check
    /// <see cref="IsInertWithin"/> themselves, because a callback registered on the same element before
    /// the block would still run.</item>
    /// </list>
    /// Reduce motion is handled in USS: opacity only, 120 ms.
    /// </summary>
    public static class RfMotion
    {
        private sealed class Gen { public int Value; }
        private static readonly ConditionalWeakTable<VisualElement, Gen> Gens = new ConditionalWeakTable<VisualElement, Gen>();
        private static readonly string[] Kinds = { "push-in", "push-out", "pop-in", "pop-out", "sheet", "dialog", "join", "leave", "fade", "text-out", "text-in" };
        private static readonly string[] Exits = { "push-in", "push-out", "pop-in", "pop-out", "sheet-out", "dialog-out", "leave", "leave", "fade", "text-out", "text-out" };
        private static readonly string[] AllClasses =
            { "rf-m--push-in", "rf-m--push-out", "rf-m--pop-in", "rf-m--pop-out", "rf-m--sheet", "rf-m--sheet-out",
              "rf-m--dialog", "rf-m--dialog-out", "rf-m--join", "rf-m--leave", "rf-m--fade", "rf-m--text-out", "rf-m--text-in" };
        private static readonly string[] ExitClasses =
            { "rf-m--push-out", "rf-m--pop-out", "rf-m--sheet-out", "rf-m--dialog-out", "rf-m--leave", "rf-m--text-out" };
        private static readonly EventCallback<PointerDownEvent> BlockDown = evt => evt.StopImmediatePropagation();
        private static readonly EventCallback<ClickEvent> BlockClick = evt => evt.StopImmediatePropagation();
        private static readonly EventCallback<NavigationSubmitEvent> BlockSubmit = evt => evt.StopImmediatePropagation();
        private static readonly StylePropertyName Opacity = new StylePropertyName("opacity");
        /// <summary>As an inline transition-duration: a value set while it stands counts at once.</summary>
        internal static readonly StyleList<TimeValue> Instant =
            new StyleList<TimeValue>(new List<TimeValue> { new TimeValue(0, TimeUnit.Millisecond) });

        public static string ClassOf(RfMove m) => "rf-m--" + Kinds[(int)m];
        public static string ExitClassOf(RfMove m) => "rf-m--" + Exits[(int)m];

        /// <summary>How long an enter runs from its start to rest, delays included (push and pop: the whole shared-axis move).</summary>
        public static int DurationOf(RfMove m, bool reduced)
        {
            switch (m)
            {
                // Reduce motion: the arriving screen fades for 120 ms after the leaving one's 60 ms.
                case RfMove.PushIn: return reduced ? UiMotionSpec.ReducedOut + UiMotionSpec.ReducedMotion : UiMotionSpec.PushIn;
                case RfMove.PopIn: return reduced ? UiMotionSpec.ReducedOut + UiMotionSpec.ReducedMotion : UiMotionSpec.Pop;
                case RfMove.PushOut: return UiMotionSpec.Duration(UiMotionSpec.PushIn, reduced);
                case RfMove.PopOut: return UiMotionSpec.Duration(UiMotionSpec.Pop, reduced);
                case RfMove.Sheet: return UiMotionSpec.Duration(UiMotionSpec.SheetIn, reduced);
                case RfMove.Dialog: return UiMotionSpec.Duration(UiMotionSpec.DialogIn, reduced);
                case RfMove.Join: case RfMove.Leave: return UiMotionSpec.Duration(UiMotionSpec.LobbyJoin, reduced);
                // Text fades through on its own timings, reduce motion or not (it is opacity only already).
                case RfMove.TextIn: return UiMotionSpec.TextOut + UiMotionSpec.TextIn;
                case RfMove.TextOut: return UiMotionSpec.TextOut;
                default: return UiMotionSpec.Duration(UiMotionSpec.LabelCrossfade, reduced);
            }
        }

        /// <summary>How long the exit's opacity runs (the element is gone when it is transparent).</summary>
        public static int ExitDurationOf(RfMove m, bool reduced)
        {
            switch (m)
            {
                case RfMove.PushIn: case RfMove.PushOut: return reduced ? UiMotionSpec.ReducedOut : UiMotionSpec.PushOutFade;
                case RfMove.PopIn: case RfMove.PopOut: return reduced ? UiMotionSpec.ReducedOut : UiMotionSpec.PopOutFade;
                case RfMove.Sheet: return UiMotionSpec.Duration(UiMotionSpec.SheetOut, reduced);
                case RfMove.Dialog: return UiMotionSpec.Duration(UiMotionSpec.DialogOut, reduced);
                case RfMove.Join: case RfMove.Leave: return UiMotionSpec.Duration(UiMotionSpec.LobbyJoin, reduced);
                case RfMove.TextIn: case RfMove.TextOut: return UiMotionSpec.TextOut;
                default: return UiMotionSpec.Duration(UiMotionSpec.LabelCrossfade, reduced);
            }
        }

        public static int Generation(VisualElement e) => Gens.GetOrCreateValue(e).Value;

        private static int Bump(VisualElement e) => ++Gens.GetOrCreateValue(e).Value;

        private static void ClearMoves(VisualElement e)
        {
            foreach (var c in AllClasses) e.RemoveFromClassList(c);
        }

        /// <summary>True while <paramref name="e"/> takes no presses (hiding, or showing with inert).</summary>
        public static bool IsInert(VisualElement e) => e.ClassListContains("rf-m--inert");

        /// <summary>True if <paramref name="e"/> or any element above it is inert (the shell's nav lock sits on rf-chrome and rf-screens).</summary>
        public static bool IsInertWithin(VisualElement e)
        {
            for (var x = e; x != null; x = x.parent)
                if (IsInert(x)) return true;
            return false;
        }

        /// <summary>Makes <paramref name="e"/> and everything in it ignore presses (the shell's nav lock uses this too).</summary>
        public static void SetInert(VisualElement e, bool inert)
        {
            if (inert == IsInert(e)) return;
            if (inert)
            {
                // Down, click and submit stop here; up and cancel pass, so a press that began before the lock
                // still ends (a mouse would otherwise keep its capture and its pressed look).
                e.AddToClassList("rf-m--inert");
                e.RegisterCallback(BlockDown, TrickleDown.TrickleDown);
                e.RegisterCallback(BlockClick, TrickleDown.TrickleDown);
                e.RegisterCallback(BlockSubmit, TrickleDown.TrickleDown);
            }
            else
            {
                e.RemoveFromClassList("rf-m--inert");
                e.UnregisterCallback(BlockDown, TrickleDown.TrickleDown);
                e.UnregisterCallback(BlockClick, TrickleDown.TrickleDown);
                e.UnregisterCallback(BlockSubmit, TrickleDown.TrickleDown);
            }
        }

        /// <summary>
        /// Runs <paramref name="done"/> when results may take presses: a second after they came, and once no finger is on the
        /// glass. Whoever fired as the match ended does not mean the button that lies where FIRE was (DECISIONS 208).
        /// </summary>
        public static void OnceTheGlassIsClear(VisualElement e, Action done)
        {
            double most = Time.realtimeSinceStartupAsDouble + UiMotionSpec.UnaskedMost / 1000.0;
            IVisualElementScheduledItem look = null;
            look = e.schedule.Execute(() =>
            {
                if (RfFinger.AnyOn && Time.realtimeSinceStartupAsDouble < most) return;
                look.Pause();
                done();
            }).StartingIn(UiMotionSpec.UnaskedLock).Every(50);
        }

        /// <summary>
        /// Shows <paramref name="e"/> with an entrance; <paramref name="done"/> runs once it is at rest.
        /// With <paramref name="inertUntilDone"/> it takes no presses until then (a screen arriving, a
        /// dialog: a double tap on what opened it can't land on its buttons). <paramref name="started"/>
        /// runs on the tick the transition really starts (cues tied to the move play from there).
        /// </summary>
        public static void Show(VisualElement e, RfMove move, Action done = null, int delayMs = 0, bool inertUntilDone = false, Action started = null)
        {
            // Turning round: an element still fading out (a hide in progress) goes back to rest from where it
            // is, on the entrance's curve; snapping it to the away state first would blink it.
            bool turning = e.panel != null && IsLeaving(e) && e.resolvedStyle.display == DisplayStyle.Flex && e.resolvedStyle.opacity > 0.02f;
            int g = Bump(e);
            ClearMoves(e);
            SetInert(e, inertUntilDone);
            var delay = delayMs > 0
                ? new StyleList<TimeValue>(new List<TimeValue> { new TimeValue(delayMs, TimeUnit.Millisecond) })
                : new StyleList<TimeValue>(StyleKeyword.Null);
            bool reduced = e.panel != null && RfTheme.ReduceMotion(e);
            int total = DurationOf(move, reduced) + delayMs;
            if (turning)
            {
                e.RemoveFromClassList("rf-m--off");
                e.style.transitionDuration = new StyleList<TimeValue>(StyleKeyword.Null);
                e.style.transitionDelay = delay;
                e.AddToClassList(ClassOf(move));
                started?.Invoke();
                Await(e, g, total, () => Rest(e, delayMs, done));
                return;
            }
            // Away at once: duration and delay both 0 (a delay alone still makes a transition).
            e.style.transitionDuration = Instant;
            e.style.transitionDelay = Instant;
            e.AddToClassList(ClassOf(move));
            e.AddToClassList("rf-m--off");
            RfDom.Show(e, true);
            if (e.panel == null)
            {
                e.style.transitionDuration = new StyleList<TimeValue>(StyleKeyword.Null);
                e.style.transitionDelay = delay;
                e.RemoveFromClassList("rf-m--off");
                ClearMoves(e);
                SetInert(e, false);
                started?.Invoke();
                done?.Invoke();
                return;
            }
            Start(e, () =>
            {
                if (Generation(e) != g) return;
                e.style.transitionDuration = new StyleList<TimeValue>(StyleKeyword.Null);
                e.style.transitionDelay = delay;
                e.RemoveFromClassList("rf-m--off");
                started?.Invoke();
                Await(e, g, total, () => Rest(e, delayMs, done));
            });
        }

        private static bool IsLeaving(VisualElement e)
        {
            if (!e.ClassListContains("rf-m--off")) return false;
            foreach (var c in ExitClasses)
                if (e.ClassListContains(c)) return true;
            return false;
        }

        // At rest the move's class goes too (it only set transitions), so the element's own transitions
        // (the press family) apply again.
        private static void Rest(VisualElement e, int delayMs, Action done)
        {
            if (delayMs > 0) e.style.transitionDelay = new StyleList<TimeValue>(StyleKeyword.Null);
            ClearMoves(e);
            SetInert(e, false);
            done?.Invoke();
        }

        /// <summary>Runs <paramref name="a"/> on the tick motions asked for now start on (two scheduler ticks later).</summary>
        public static void OnStartTick(VisualElement e, Action a)
        {
            if (e.panel == null) { a(); return; }
            Start(e, a);
        }

        /// <summary>The tick every show and hide starts on: two scheduler ticks after the call.</summary>
        public const int StartTicks = 2;

        private static void Start(VisualElement e, Action start) => e.schedule.Execute(() => e.schedule.Execute(start));

        /// <summary>Hides <paramref name="e"/> with an exit, then sets display none and runs <paramref name="done"/>.</summary>
        public static void Hide(VisualElement e, RfMove move, Action done = null)
        {
            int g = Bump(e);
            SetInert(e, true);
            if (e.panel == null)
            {
                ClearMoves(e);
                e.AddToClassList(ExitClassOf(move));
                e.AddToClassList("rf-m--off");
                e.style.display = DisplayStyle.None;
                done?.Invoke();
                return;
            }
            int ms = ExitDurationOf(move, RfTheme.ReduceMotion(e));
            // Inert now; the exit itself starts on the same tick as any show asked for with it.
            Start(e, () =>
            {
                if (Generation(e) != g) return;
                ClearMoves(e);
                e.style.transitionDelay = new StyleList<TimeValue>(StyleKeyword.Null);
                e.style.transitionDuration = new StyleList<TimeValue>(StyleKeyword.Null);
                e.AddToClassList(ExitClassOf(move));
                e.AddToClassList("rf-m--off");
                Await(e, g, ms, () =>
                {
                    e.style.display = DisplayStyle.None;
                    done?.Invoke();
                });
            });
        }

        /// <summary>Hides <paramref name="e"/> at once, without an exit, and ends the move it is in.</summary>
        public static void Cut(VisualElement e)
        {
            Bump(e);
            ClearMoves(e);
            e.AddToClassList("rf-m--off");
            SetInert(e, true);
            e.style.display = DisplayStyle.None;
        }

        private static readonly ConditionalWeakTable<VisualElement, List<VisualElement>> Ghosts =
            new ConditionalWeakTable<VisualElement, List<VisualElement>>();

        /// <summary>
        /// A change in place (spec 4, amended in DECISIONS 107): the old words fade through to the new ones.
        /// A ghost copy of the old labels and icons sits exactly over them and fades out in 60 ms (ease-in);
        /// the new ones fade in over 80 ms once it is gone, so two strings are never drawn over each other
        /// (the primary's label, the top band's title, a status slot, a merged toast). A second change while
        /// the first is still fading keeps the oldest ghost when the new words were not seen yet, and
        /// otherwise replaces it, so at most two layers ever exist. <paramref name="apply"/> makes the
        /// change; an element it hides stays hidden. Null, or no panel, applies at once.
        /// </summary>
        public static void Crossfade(VisualElement e, Action apply, VisualElement also = null)
        {
            if (e == null || e.panel == null) { apply(); return; }
            foreach (var src in also == null ? new[] { e } : new[] { e, also })
            {
                // The element it really lies in: a control's own part has the control for a parent, and what is added to
                // that lands in its content container (the old title stood outside the band, at its end).
                var box = src.hierarchy.parent;
                if (src.resolvedStyle.display == DisplayStyle.None || box == null) continue;
                var live = Ghosts.GetOrCreateValue(src);
                live.RemoveAll(x => x.parent == null);
                // New words not yet seen (still waiting for the old to go): the ghost on screen is still right.
                if (live.Count > 0 && src.resolvedStyle.opacity < 0.5f) continue;
                foreach (var old in live) old.RemoveFromHierarchy();
                live.Clear();
                var g = Ghost(src);
                g.style.position = Position.Absolute;
                // From world space, so a pressed (scaled) or translated button still gets its ghost exactly
                // over the old labels; absolute offsets start inside the parent's border.
                var at = box.WorldToLocal(src.worldBound.position);
                g.style.left = at.x - box.resolvedStyle.borderLeftWidth;
                g.style.top = at.y - box.resolvedStyle.borderTopWidth;
                g.style.width = src.layout.width;
                g.style.height = src.layout.height;
                g.style.marginLeft = g.style.marginTop = g.style.marginRight = g.style.marginBottom = 0;
                g.pickingMode = PickingMode.Ignore;
                box.hierarchy.Add(g);
                live.Add(g);
                var gg = g;
                Hide(gg, RfMove.TextOut, () => gg.RemoveFromHierarchy());
            }
            apply();
            if (e.style.display != DisplayStyle.None) Show(e, RfMove.TextIn);
            if (also != null && also.style.display != DisplayStyle.None) Show(also, RfMove.TextIn);
        }

        // A static copy of a subtree's labels and icons with the same classes (no handlers).
        private static VisualElement Ghost(VisualElement src)
        {
            VisualElement copy;
            if (src is Label l) copy = new Label(l.text);
            else if (src is RfIcon i) copy = new RfIcon(i.Icon, i.Size);
            else copy = new VisualElement();
            foreach (var c in src.GetClasses()) copy.AddToClassList(c);
            foreach (var c in AllClasses) copy.RemoveFromClassList(c);
            copy.RemoveFromClassList("rf-m--off");
            copy.RemoveFromClassList("rf-m--inert");
            copy.style.display = src.resolvedStyle.display;
            if (src is Label sl) copy.languageDirection = sl.languageDirection;
            // The visual tree (hierarchy), not the content container: a control's own parts are copied too.
            if (!(src is RfIcon))
                for (int k = 0; k < src.hierarchy.childCount; k++) copy.hierarchy.Add(Ghost(src.hierarchy[k]));
            return copy;
        }


        /// <summary>List stagger: 35 ms per item, at most 8 items; none under reduce motion.</summary>
        public static void Stagger(IReadOnlyList<VisualElement> items, RfMove move)
        {
            for (int k = 0; k < items.Count; k++)
            {
                bool reduced = RfTheme.ReduceMotion(items[k]);
                Show(items[k], move, null, UiMotionSpec.StaggerDelay(k, reduced));
            }
        }

        private static void Await(VisualElement e, int g, int durationMs, Action finish)
        {
            bool finished = false;
            EventCallback<TransitionEndEvent> onEnd = null;
            void Finish()
            {
                if (finished) return;
                finished = true;
                e.UnregisterCallback(onEnd);
                if (Generation(e) == g) finish?.Invoke();
            }
            onEnd = evt =>
            {
                if (evt.target == e && evt.stylePropertyNames.Contains(Opacity)) Finish();
            };
            e.RegisterCallback(onEnd);
            e.schedule.Execute(Finish).ExecuteLater(UiMotionSpec.FallbackAfter(durationMs));
        }
    }
}
