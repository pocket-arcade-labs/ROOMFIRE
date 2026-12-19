using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Roomfire.Core;
using UnityEngine.UIElements;

namespace Roomfire.UI.V2
{
    public enum RfMove { PushIn, PushOut, PopIn, PopOut, Sheet, Dialog, Join, Leave, Fade }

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
        private static readonly string[] Kinds = { "push-in", "push-out", "pop-in", "pop-out", "sheet", "dialog", "join", "leave", "fade" };
        private static readonly string[] Exits = { "push-in", "push-out", "pop-in", "pop-out", "sheet-out", "dialog-out", "leave", "leave", "fade" };
        private static readonly string[] AllClasses =
            { "rf-m--push-in", "rf-m--push-out", "rf-m--pop-in", "rf-m--pop-out", "rf-m--sheet", "rf-m--sheet-out",
              "rf-m--dialog", "rf-m--dialog-out", "rf-m--join", "rf-m--leave", "rf-m--fade" };
        private static readonly EventCallback<PointerDownEvent> BlockDown = evt => evt.StopImmediatePropagation();
        private static readonly EventCallback<PointerUpEvent> BlockUp = evt => evt.StopImmediatePropagation();
        private static readonly EventCallback<ClickEvent> BlockClick = evt => evt.StopImmediatePropagation();
        private static readonly EventCallback<NavigationSubmitEvent> BlockSubmit = evt => evt.StopImmediatePropagation();
        private static readonly StylePropertyName Opacity = new StylePropertyName("opacity");
        private static readonly StyleList<TimeValue> Instant =
            new StyleList<TimeValue>(new List<TimeValue> { new TimeValue(0, TimeUnit.Millisecond) });

        public static string ClassOf(RfMove m) => "rf-m--" + Kinds[(int)m];
        public static string ExitClassOf(RfMove m) => "rf-m--" + Exits[(int)m];

        /// <summary>How long the enter's travel runs, without its start delay (Show adds the push and pop delays).</summary>
        public static int DurationOf(RfMove m, bool reduced)
        {
            int ms;
            switch (m)
            {
                case RfMove.PushIn: ms = UiMotionSpec.PushInTravel; break;
                case RfMove.PushOut: ms = UiMotionSpec.PushIn; break;
                case RfMove.PopIn: ms = UiMotionSpec.PopInTravel; break;
                case RfMove.PopOut: ms = UiMotionSpec.Pop; break;
                case RfMove.Sheet: ms = UiMotionSpec.SheetIn; break;
                case RfMove.Dialog: ms = UiMotionSpec.DialogIn; break;
                case RfMove.Join: case RfMove.Leave: ms = UiMotionSpec.LobbyJoin; break;
                default: ms = UiMotionSpec.LabelCrossfade; break;
            }
            return UiMotionSpec.Duration(ms, reduced);
        }

        /// <summary>How long the exit's opacity runs (the element is gone when it is transparent).</summary>
        public static int ExitDurationOf(RfMove m, bool reduced)
        {
            int ms;
            switch (m)
            {
                case RfMove.PushIn: case RfMove.PushOut: ms = reduced ? UiMotionSpec.ReducedOut : UiMotionSpec.PushOutFade; break;
                case RfMove.PopIn: case RfMove.PopOut: ms = reduced ? UiMotionSpec.ReducedOut : UiMotionSpec.PopOutFade; break;
                case RfMove.Sheet: ms = UiMotionSpec.SheetOut; break;
                case RfMove.Dialog: ms = UiMotionSpec.DialogOut; break;
                case RfMove.Join: case RfMove.Leave: ms = UiMotionSpec.LobbyJoin; break;
                default: ms = UiMotionSpec.LabelCrossfade; break;
            }
            return UiMotionSpec.Duration(ms, reduced);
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
                e.AddToClassList("rf-m--inert");
                e.RegisterCallback(BlockDown, TrickleDown.TrickleDown);
                e.RegisterCallback(BlockUp, TrickleDown.TrickleDown);
                e.RegisterCallback(BlockClick, TrickleDown.TrickleDown);
                e.RegisterCallback(BlockSubmit, TrickleDown.TrickleDown);
            }
            else
            {
                e.RemoveFromClassList("rf-m--inert");
                e.UnregisterCallback(BlockDown, TrickleDown.TrickleDown);
                e.UnregisterCallback(BlockUp, TrickleDown.TrickleDown);
                e.UnregisterCallback(BlockClick, TrickleDown.TrickleDown);
                e.UnregisterCallback(BlockSubmit, TrickleDown.TrickleDown);
            }
        }

        /// <summary>
        /// Shows <paramref name="e"/> with an entrance; <paramref name="done"/> runs once it is at rest.
        /// With <paramref name="inertUntilDone"/> it takes no presses until then (a screen arriving).
        /// </summary>
        public static void Show(VisualElement e, RfMove move, Action done = null, int delayMs = 0, bool inertUntilDone = false)
        {
            int g = Bump(e);
            ClearMoves(e);
            SetInert(e, inertUntilDone);
            // Away at once: duration and delay both 0 (a delay alone still makes a transition).
            e.style.transitionDuration = Instant;
            e.style.transitionDelay = Instant;
            e.AddToClassList(ClassOf(move));
            e.AddToClassList("rf-m--off");
            e.style.display = DisplayStyle.Flex;
            var delay = delayMs > 0
                ? new StyleList<TimeValue>(new List<TimeValue> { new TimeValue(delayMs, TimeUnit.Millisecond) })
                : new StyleList<TimeValue>(StyleKeyword.Null);
            if (e.panel == null)
            {
                e.style.transitionDuration = new StyleList<TimeValue>(StyleKeyword.Null);
                e.style.transitionDelay = delay;
                e.RemoveFromClassList("rf-m--off");
                SetInert(e, false);
                done?.Invoke();
                return;
            }
            bool reduced = RfTheme.ReduceMotion(e);
            int total = DurationOf(move, reduced) + delayMs;
            if (move == RfMove.PushIn || move == RfMove.PopIn)
                total += reduced ? UiMotionSpec.ReducedOut : move == RfMove.PushIn ? UiMotionSpec.PushInDelay : UiMotionSpec.PopInDelay;
            Start(e, () =>
            {
                if (Generation(e) != g) return;
                e.style.transitionDuration = new StyleList<TimeValue>(StyleKeyword.Null);
                e.style.transitionDelay = delay;
                e.RemoveFromClassList("rf-m--off");
                Await(e, g, total, () =>
                {
                    if (delayMs > 0) e.style.transitionDelay = new StyleList<TimeValue>(StyleKeyword.Null);
                    // At rest the move's class goes too (it only set transitions), so the element's own
                    // transitions (the press family) apply again.
                    ClearMoves(e);
                    SetInert(e, false);
                    done?.Invoke();
                });
            });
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

        /// <summary>
        /// A change in place as a true 120 ms crossfade (spec 4): a ghost copy of the old labels and icons
        /// sits exactly over them and fades out while the new ones fade in, so nothing goes blank (the
        /// primary's label, a status tag, a merged toast). <paramref name="apply"/> makes the change; an
        /// element it hides stays hidden. Null, or no panel, applies at once.
        /// </summary>
        public static void Crossfade(VisualElement e, Action apply, VisualElement also = null)
        {
            if (e == null || e.panel == null) { apply(); return; }
            var ghosts = new List<VisualElement>();
            foreach (var src in also == null ? new[] { e } : new[] { e, also })
            {
                if (src.resolvedStyle.display == DisplayStyle.None || src.parent == null) continue;
                var g = Ghost(src);
                g.style.position = Position.Absolute;
                // From world space, so a pressed (scaled) or translated button still gets its ghost exactly
                // over the old labels; absolute offsets start inside the parent's border.
                var at = src.parent.WorldToLocal(src.worldBound.position);
                g.style.left = at.x - src.parent.resolvedStyle.borderLeftWidth;
                g.style.top = at.y - src.parent.resolvedStyle.borderTopWidth;
                g.style.width = src.layout.width;
                g.style.height = src.layout.height;
                g.style.marginLeft = g.style.marginTop = g.style.marginRight = g.style.marginBottom = 0;
                g.pickingMode = PickingMode.Ignore;
                src.parent.Add(g);
                ghosts.Add(g);
            }
            apply();
            foreach (var g in ghosts)
            {
                var gg = g;
                Hide(gg, RfMove.Fade, () => gg.RemoveFromHierarchy());
            }
            if (e.style.display != DisplayStyle.None) Show(e, RfMove.Fade);
            if (also != null && also.style.display != DisplayStyle.None) Show(also, RfMove.Fade);
        }

        // A static copy of a subtree's labels and icons with the same classes (no handlers).
        private static VisualElement Ghost(VisualElement src)
        {
            VisualElement copy;
            if (src is Label l) copy = new Label(l.text);
            else if (src is RfIcon i) copy = new RfIcon(i.Icon, i.Size);
            else copy = new VisualElement();
            foreach (var c in src.GetClasses()) copy.AddToClassList(c);
            copy.RemoveFromClassList("rf-m--off");
            copy.style.display = src.resolvedStyle.display;
            if (!(src is RfIcon))
                foreach (var child in src.Children()) copy.Add(Ghost(child));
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
