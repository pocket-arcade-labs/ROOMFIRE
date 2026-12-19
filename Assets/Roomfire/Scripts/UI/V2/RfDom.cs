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
            parent?.Add(l);
            return l;
        }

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

        public static void Show(VisualElement e, bool on) => e.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;

        /// <summary>Shows or hides an element but keeps its space (visibility), so nothing beside it moves.</summary>
        public static void Visible(VisualElement e, bool on) => e.style.visibility = on ? Visibility.Visible : Visibility.Hidden;
    }
}
