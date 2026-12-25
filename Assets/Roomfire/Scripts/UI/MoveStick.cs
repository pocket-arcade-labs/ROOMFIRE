using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Roomfire.UI
{
    /// <summary>
    /// The move stick, for the virtual room, which nobody can really walk through (in a browser and, by choice, in the app;
    /// DECISIONS 204, 206). Its ring rests in the left thumb's corner, comes under the thumb wherever that lands, and is drawn along
    /// when the thumb goes further than it reaches, so turning back works at once. The knob stays under the thumb: how far
    /// it stands from the ring's middle, and which way, is the walk.
    /// </summary>
    internal sealed class MoveStick
    {
        /// <summary>The thumb goes this far from the middle for full steps, and this far for none (panel units; 100 are 6 to 7 mm on a phone).</summary>
        private const float Reach = 112f, Rest = 16f;

        private readonly VisualElement _ring, _knob;
        private Vector2 _middle;

        /// <summary>The pointer of the thumb that is on it, or -1.</summary>
        public int Thumb { get; private set; } = -1;
        /// <summary>To the right and ahead, at most 1 long.</summary>
        public Vector2 Walk { get; private set; }

        public MoveStick(VisualElement ring, VisualElement knob)
        {
            _ring = ring;
            _knob = knob;
            _ring.RegisterCallback<GeometryChangedEvent>(_ => Place());
        }

        /// <summary>A phone needs it from the start; anything else as soon as a finger touches the glass.</summary>
        public static bool Wanted => Application.isMobilePlatform || (Touchscreen.current != null && Touchscreen.current.primaryTouch.press.isPressed);

        public void Down(int thumb, Vector2 at)
        {
            Thumb = thumb;
            _middle = at;
            _ring.AddToClassList("rf-stick--held");
            Move(at);
        }

        public void Move(Vector2 at)
        {
            Vector2 way = at - _middle;
            float far = way.magnitude;
            if (far > Reach)
            {
                way *= Reach / far;
                far = Reach;
                _middle = at - way;
            }
            Walk = far > Rest ? new Vector2(way.x, -way.y) * ((far - Rest) / (Reach - Rest) / far) : Vector2.zero;
            _knob.style.translate = new Translate(way.x, way.y);
            Place();
        }

        public void Up()
        {
            Thumb = -1;
            Walk = Vector2.zero;
            _ring.RemoveFromClassList("rf-stick--held");
            _knob.style.translate = new Translate(0f, 0f);
            Place();
        }

        /// <summary>The ring round its middle while a thumb is on it, else in its corner.</summary>
        private void Place()
        {
            if (float.IsNaN(_ring.layout.width) || _ring.parent == null) return;
            Vector2 by = Thumb >= 0 ? _middle - _ring.parent.LocalToWorld(_ring.layout.center) : Vector2.zero;
            _ring.style.translate = new Translate(by.x, by.y);
        }
    }
}
