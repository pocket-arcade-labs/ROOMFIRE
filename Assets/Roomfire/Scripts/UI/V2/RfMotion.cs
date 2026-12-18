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
    /// .rf-m--kind and .rf-m--off, then drops .rf-m--off so it travels to rest; it hides by adding
    /// .rf-m--off. Each finishes on TransitionEndEvent or TransitionCancelEvent, or after
    /// duration + 50 ms, and a per-element generation counter stops a stale finish (a hide that
    /// lands after a newer show). A hiding element is inert at once: pointer presses stop at it
    /// during trickle-down, so the screen travelling out can't take a second tap. Reduce motion is
    /// handled in USS: opacity only, 120 ms.
    /// </summary>
    public static class RfMotion
    {
        private sealed class Gen { public int Value; }
        private static readonly ConditionalWeakTable<VisualElement, Gen> Gens = new ConditionalWeakTable<VisualElement, Gen>();
        private static readonly string[] Kinds = { "push-in", "push-out", "pop-in", "pop-out", "sheet", "dialog", "join", "leave", "fade" };
        private static readonly EventCallback<PointerDownEvent> BlockDown = evt => evt.StopImmediatePropagation();
        private static readonly EventCallback<PointerUpEvent> BlockUp = evt => evt.StopImmediatePropagation();

        public static string ClassOf(RfMove m) => "rf-m--" + Kinds[(int)m];

        public static int DurationOf(RfMove m, bool reduced)
        {
            int ms;
            switch (m)
            {
                case RfMove.PushIn: case RfMove.PushOut: ms = UiMotionSpec.PushIn; break;
                case RfMove.PopIn: case RfMove.PopOut: ms = UiMotionSpec.Pop; break;
                case RfMove.Sheet: ms = UiMotionSpec.SheetIn; break;
                case RfMove.Dialog: ms = UiMotionSpec.DialogIn; break;
                case RfMove.Join: case RfMove.Leave: ms = UiMotionSpec.LobbyJoin; break;
                default: ms = UiMotionSpec.LabelCrossfade; break;
            }
            return UiMotionSpec.Duration(ms, reduced);
        }

        public static int Generation(VisualElement e) => Gens.GetOrCreateValue(e).Value;

        private static int Bump(VisualElement e) => ++Gens.GetOrCreateValue(e).Value;

        private static void ClearMoves(VisualElement e)
        {
            foreach (var k in Kinds) e.RemoveFromClassList("rf-m--" + k);
        }

        /// <summary>True while <paramref name="e"/> is hiding or hidden by Hide (it takes no presses).</summary>
        public static bool IsInert(VisualElement e) => e.ClassListContains("rf-m--inert");

        private static void SetInert(VisualElement e, bool inert)
        {
            if (inert == IsInert(e)) return;
            if (inert)
            {
                e.AddToClassList("rf-m--inert");
                e.RegisterCallback(BlockDown, TrickleDown.TrickleDown);
                e.RegisterCallback(BlockUp, TrickleDown.TrickleDown);
            }
            else
            {
                e.RemoveFromClassList("rf-m--inert");
                e.UnregisterCallback(BlockDown, TrickleDown.TrickleDown);
                e.UnregisterCallback(BlockUp, TrickleDown.TrickleDown);
            }
        }

        /// <summary>Shows <paramref name="e"/> with an entrance; <paramref name="done"/> runs once it is at rest.</summary>
        public static void Show(VisualElement e, RfMove move, Action done = null, int delayMs = 0)
        {
            int g = Bump(e);
            ClearMoves(e);
            SetInert(e, false);
            e.AddToClassList(ClassOf(move));
            e.AddToClassList("rf-m--off");
            e.style.display = DisplayStyle.Flex;
            if (e.panel == null)
            {
                e.RemoveFromClassList("rf-m--off");
                done?.Invoke();
                return;
            }
            if (delayMs > 0) e.style.transitionDelay = new StyleList<TimeValue>(new List<TimeValue> { new TimeValue(delayMs, TimeUnit.Millisecond) });
            e.schedule.Execute(() =>
            {
                if (Generation(e) != g) return;
                e.RemoveFromClassList("rf-m--off");
                Await(e, g, DurationOf(move, RfTheme.ReduceMotion(e)) + delayMs, () =>
                {
                    if (delayMs > 0) e.style.transitionDelay = StyleKeyword.Null;
                    done?.Invoke();
                });
            }).ExecuteLater(16);
        }

        /// <summary>Hides <paramref name="e"/> with an exit, then sets display none and runs <paramref name="done"/>.</summary>
        public static void Hide(VisualElement e, RfMove move, Action done = null)
        {
            int g = Bump(e);
            ClearMoves(e);
            SetInert(e, true);
            e.AddToClassList(ClassOf(move));
            e.AddToClassList("rf-m--off");
            if (e.panel == null)
            {
                e.style.display = DisplayStyle.None;
                done?.Invoke();
                return;
            }
            Await(e, g, DurationOf(move, RfTheme.ReduceMotion(e)), () =>
            {
                e.style.display = DisplayStyle.None;
                done?.Invoke();
            });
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
            EventCallback<TransitionCancelEvent> onCancel = null;
            void Finish()
            {
                if (finished) return;
                finished = true;
                e.UnregisterCallback(onEnd);
                e.UnregisterCallback(onCancel);
                if (Generation(e) == g) finish?.Invoke();
            }
            onEnd = evt => { if (evt.target == e) Finish(); };
            onCancel = evt => { if (evt.target == e) Finish(); };
            e.RegisterCallback(onEnd);
            e.RegisterCallback(onCancel);
            e.schedule.Execute(Finish).ExecuteLater(UiMotionSpec.FallbackAfter(durationMs));
        }
    }
}
