using System;
using Roomfire.Core;
using UnityEngine.UIElements;

namespace Roomfire.UI.V2
{
    /// <summary>
    /// Small builders for the v2 controls. Every control builds its tree from these, so the
    /// structure stays the plain VisualElement + Label + RfIcon form that tools/ui/uxml_preview.py
    /// mirrors for the HTML review renderer.
    /// </summary>
    public static class RfDom
    {
        public static VisualElement El(VisualElement parent, string classes)
        {
            var e = new VisualElement();
            AddClasses(e, classes);
            parent?.Add(e);
            return e;
        }

        public static Label Text(VisualElement parent, string text, string classes)
        {
            var l = new Label(text ?? string.Empty);
            AddClasses(l, classes);
            l.pickingMode = PickingMode.Ignore;
            FollowText(l);
            parent?.Add(l);
            return l;
        }

        /// <summary>
        /// A label's paragraph direction comes from its own text (UiText.FirstStrong, isolates skipped),
        /// as the browser's unicode-bidi: plaintext: Hebrew text lays out right to left, English left to
        /// right, and a label with no strong letter (a count, a time) inherits, which is LTR because the
        /// root never turns RTL (RfTheme.SetRtl mirrors the layout only). Under an RTL root UI Toolkit's
        /// standard generator drew "6/8" as "8/6", and the advanced one put English punctuation on the
        /// wrong end (".Flags sit").
        /// </summary>
        public static void Direct(Label l)
        {
            int dir = UiText.FirstStrong(l.text);
            l.languageDirection = dir < 0 ? LanguageDirection.RTL : dir > 0 ? LanguageDirection.LTR : LanguageDirection.Inherit;
        }

        /// <summary>Keeps <see cref="Direct"/> current: now, when the text changes, and when attached.</summary>
        public static void FollowText(Label l)
        {
            Direct(l);
            // A text change sends ChangeEvent only on a panel; one made before that is caught on attach.
            l.RegisterCallback(OnTextChange);
            l.RegisterCallback(OnAttach);
        }

        private static readonly EventCallback<ChangeEvent<string>> OnTextChange = e => { if (e.currentTarget is Label l && e.target == l) Direct(l); };
        private static readonly EventCallback<AttachToPanelEvent> OnAttach = e => { if (e.currentTarget is Label l) Direct(l); };

        /// <summary>A label whose text is capitalised at runtime (Latin only, UiText.Caps).</summary>
        public static Label Caps(VisualElement parent, string text, string classes) => Text(parent, UiText.Caps(text), classes);

        public static RfIcon Icon(VisualElement parent, string icon, int size, string classes = null)
        {
            var i = new RfIcon(icon, size);
            AddClasses(i, classes);
            parent?.Add(i);
            return i;
        }

        public static void AddClasses(VisualElement e, string classes)
        {
            if (string.IsNullOrEmpty(classes)) return;
            foreach (var c in classes.Split(' '))
                if (c.Length > 0) e.AddToClassList(c);
        }

        public static void SetClass(VisualElement e, string cls, bool on)
        {
            if (on) e.AddToClassList(cls);
            else e.RemoveFromClassList(cls);
        }

        /// <summary>Extends the hit area of a visual smaller than 128 to 128 (spec 2.3: hit floor).</summary>
        public static VisualElement Hit(VisualElement parent, float visual) => Hit(parent, visual, visual);

        /// <summary>A hit box centred on a <paramref name="width"/> x <paramref name="height"/> visual, at least 128 each way.</summary>
        public static VisualElement Hit(VisualElement parent, float width, float height)
        {
            var h = new VisualElement { pickingMode = PickingMode.Position };
            h.AddToClassList("rf-hit");
            float padX = Math.Max(0f, (UiText.HitFloor - width) * 0.5f);
            float padY = Math.Max(0f, (UiText.HitFloor - height) * 0.5f);
            h.style.left = -padX;
            h.style.top = -padY;
            h.style.width = width + 2f * padX;
            h.style.height = height + 2f * padY;
            parent.Add(h);
            return h;
        }

        /// <summary>
        /// A hit child with fixed outsets: the visual keeps its size while the pick box reaches the 128
        /// floor (segmented items, sliders, fields, seats). Picking stays on the child; the parent's
        /// handlers still run because pointer events bubble.
        /// </summary>
        public static VisualElement HitBand(VisualElement parent, string classes)
        {
            var h = El(parent, "rf-hitband " + classes);
            h.pickingMode = PickingMode.Position;
            return h;
        }

        /// <summary>
        /// Hides an element (inline display none), or lifts that again: showing clears the inline value
        /// rather than writing flex, so a USS rule that hides it still can (.rf-seat--no-kit hides the
        /// kit line; an inline flex beat it, and the status tags had no room).
        /// </summary>
        public static void Show(VisualElement e, bool on)
        {
            if (on) e.style.display = StyleKeyword.Null;
            else e.style.display = DisplayStyle.None;
        }

        /// <summary>False only when the element is hidden inline (Show(e, false)); a USS rule is not read.</summary>
        public static bool Shown(VisualElement e) => !(e.style.display.keyword == StyleKeyword.Undefined && e.style.display.value == DisplayStyle.None);

        /// <summary>Shows or hides an element but keeps its space (visibility), so nothing beside it moves.</summary>
        public static void Visible(VisualElement e, bool on) => e.style.visibility = on ? Visibility.Visible : Visibility.Hidden;
    }
}
