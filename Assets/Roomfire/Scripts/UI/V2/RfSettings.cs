using System;
using System.Collections.Generic;
using Roomfire.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI.V2
{
    /// <summary>Toggle, 96x52: on is an ink track with a dark knob. In a list row the whole row toggles.</summary>
    [UxmlElement]
    public partial class RfToggle : VisualElement
    {
        private bool _on;
        public event Action<bool> changed;

        [UxmlAttribute("on")] public bool On { get => _on; set { _on = value; RfDom.SetClass(this, "rf-toggle--on", value); } }

        public RfToggle()
        {
            AddToClassList("rf-toggle");
            RfDom.El(this, "rf-toggle__knob").pickingMode = PickingMode.Ignore;
            RfDom.Hit(this, 96f);
            RfPress.Attach(this, null, Flip, () => UiCues.Select);
        }

        public void Flip()
        {
            On = !_on;
            changed?.Invoke(_on);
        }
    }

    /// <summary>Segmented control, 96 tall: the current item is s3 with a 4u ink underline.</summary>
    [UxmlElement]
    public partial class RfSegmented : VisualElement
    {
        private readonly List<VisualElement> _items = new List<VisualElement>();
        private string _options = "";
        private int _selected;
        public event Action<int> changed;

        /// <summary>Options separated by "|", in sentence case.</summary>
        [UxmlAttribute("options")]
        public string Options
        {
            get => _options;
            set
            {
                _options = value ?? "";
                Clear();
                _items.Clear();
                var parts = _options.Split('|');
                for (int k = 0; k < parts.Length; k++)
                {
                    int index = k;
                    var item = RfDom.El(this, k == 0 ? "rf-seg__item rf-seg__item--first" : "rf-seg__item");
                    RfDom.Caps(item, parts[k], "rf-seg__text rf-t-label");
                    RfDom.El(item, "rf-seg__under").pickingMode = PickingMode.Ignore;
                    RfPress.Attach(item, null, () => Select(index, true), () => UiCues.Select);
                    _items.Add(item);
                }
                Select(_selected, false);
            }
        }

        [UxmlAttribute("selected")] public int Selected { get => _selected; set => Select(value, false); }

        public RfSegmented() { AddToClassList("rf-seg"); }

        public void Select(int index, bool notify)
        {
            _selected = index;
            for (int k = 0; k < _items.Count; k++) RfDom.SetClass(_items[k], "rf-seg__item--on", k == index);
            if (notify) changed?.Invoke(index);
        }
    }

    /// <summary>Vertical tabs, 128 rows: the current tab is s3 with a 6u ink rail.</summary>
    [UxmlElement]
    public partial class RfTabList : VisualElement
    {
        private readonly List<VisualElement> _tabs = new List<VisualElement>();
        private string _tabsSpec = "";
        private int _selected;
        public event Action<int> changed;

        /// <summary>Tabs separated by "|", each "Label" or "Label:icon".</summary>
        [UxmlAttribute("tabs")]
        public string Tabs
        {
            get => _tabsSpec;
            set
            {
                _tabsSpec = value ?? "";
                Clear();
                _tabs.Clear();
                var parts = _tabsSpec.Split('|');
                for (int k = 0; k < parts.Length; k++)
                {
                    int index = k;
                    var bits = parts[k].Split(':');
                    var tab = RfDom.El(this, "rf-tab");
                    RfDom.El(tab, "rf-rail");
                    RfDom.Icon(tab, bits.Length > 1 ? bits[1] : null, 40);
                    RfDom.Caps(tab, bits[0], "rf-tab__text rf-t-label");
                    RfPress.Attach(tab, null, () => Select(index, true), () => UiCues.Select);
                    _tabs.Add(tab);
                }
                Select(_selected, false);
            }
        }

        [UxmlAttribute("selected")] public int Selected { get => _selected; set => Select(value, false); }

        public RfTabList() { AddToClassList("rf-tabs"); }

        public void Select(int index, bool notify)
        {
            _selected = index;
            for (int k = 0; k < _tabs.Count; k++)
            {
                RfDom.SetClass(_tabs[k], "rf-tab--on", k == index);
                RfDom.Show(_tabs[k].Q(className: "rf-rail"), k == index);
            }
            if (notify) changed?.Invoke(index);
        }
    }

    /// <summary>
    /// Slider, 96 tall: 6u track, ink fill, 24x48 ink thumb, ticks. Takes hits across the whole row.
    /// Selection haptics only at 10% steps and the ends.
    /// </summary>
    [UxmlElement]
    public partial class RfSlider : VisualElement
    {
        private readonly VisualElement _fill, _thumb, _ticks;
        private float _value;
        private int _tickCount;
        private int _lastDecile = -1;
        public event Action<float> changed;

        [UxmlAttribute("value")] public float Value { get => _value; set { _value = Mathf.Clamp01(value); Layout(); } }
        /// <summary>Number of ticks (0 for none), evenly spread including both ends.</summary>
        [UxmlAttribute("ticks")]
        public int Ticks
        {
            get => _tickCount;
            set
            {
                _tickCount = value;
                _ticks.Clear();
                for (int k = 0; k < value; k++)
                {
                    var t = RfDom.El(_ticks, "rf-slider__tick");
                    t.style.left = Length.Percent(value == 1 ? 50f : 100f * k / (value - 1));
                }
            }
        }

        public RfSlider()
        {
            AddToClassList("rf-slider");
            RfDom.El(this, "rf-slider__track");
            _fill = RfDom.El(this, "rf-slider__fill");
            _ticks = RfDom.El(this, "rf-slider__ticks");
            _thumb = RfDom.El(this, "rf-slider__thumb");
            foreach (var c in Children()) c.pickingMode = PickingMode.Ignore;
            RegisterCallback<PointerDownEvent>(e => { this.CapturePointer(e.pointerId); Drag(e.localPosition.x); });
            RegisterCallback<PointerMoveEvent>(e => { if (this.HasPointerCapture(e.pointerId)) Drag(e.localPosition.x); });
            RegisterCallback<PointerUpEvent>(e => this.ReleasePointer(e.pointerId));
            Layout();
        }

        private void Drag(float x)
        {
            float w = contentRect.width;
            if (w <= 0f) return;
            Value = x / w;
            int decile = Mathf.RoundToInt(_value * 10f);
            if (decile != _lastDecile) { _lastDecile = decile; UiFeedback.Play(UiCues.Select); }
            changed?.Invoke(_value);
        }

        private void Layout()
        {
            _fill.style.scale = new Scale(new Vector3(_value, 1f, 1f));
            _thumb.style.left = Length.Percent(_value * 100f);
        }
    }

    /// <summary>Field, 96 tall, 40/700. Wraps a TextField; the hint shows while it is empty.</summary>
    [UxmlElement]
    public partial class RfField : VisualElement
    {
        private readonly TextField _input;
        private readonly Label _hint;

        [UxmlAttribute("value")] public string Value { get => _input.value; set { _input.SetValueWithoutNotify(value ?? ""); RefreshHint(); } }
        [UxmlAttribute("hint")] public string Hint { get => _hint.text; set => _hint.text = value ?? ""; }
        [UxmlAttribute("max-length")] public int MaxLength { get => _input.maxLength; set => _input.maxLength = value; }
        public TextField Input => _input;

        public RfField()
        {
            AddToClassList("rf-field");
            _input = new TextField();
            _input.AddToClassList("rf-field__input");
            _input.AddToClassList("rf-t-field");
            Add(_input);
            _hint = RfDom.Text(this, "", "rf-field__hint rf-t-field");
            _hint.style.position = Position.Absolute;
            _hint.style.left = 24;
            _input.RegisterValueChangedCallback(_ => RefreshHint());
            _input.RegisterCallback<FocusInEvent>(_ => AddToClassList("rf-field--focus"));
            _input.RegisterCallback<FocusOutEvent>(_ => RemoveFromClassList("rf-field--focus"));
            RefreshHint();
        }

        private void RefreshHint() => RfDom.Show(_hint, string.IsNullOrEmpty(_input.value));
    }

    /// <summary>
    /// List row: at least 128, a 32 caps label and a 32 description, the control on the right
    /// (its children). A row holding a toggle toggles from anywhere on the row.
    /// </summary>
    [UxmlElement]
    public partial class RfListRow : VisualElement
    {
        private readonly Label _name, _desc;
        private readonly VisualElement _ctl;

        public override VisualElement contentContainer => _ctl;

        [UxmlAttribute("label")] public string RowName { get => _name.text; set => _name.text = UiText.Caps(value); }
        [UxmlAttribute("desc")] public string Description { get => _desc.text; set { _desc.text = value ?? ""; RfDom.Show(_desc, !string.IsNullOrEmpty(value)); } }
        /// <summary>Width of the control column; 0 sizes to the control.</summary>
        [UxmlAttribute("control-width")] public float ControlWidth { get => _ctl.resolvedStyle.width; set => _ctl.style.width = value > 0f ? value : StyleKeyword.Auto; }

        public RfListRow()
        {
            AddToClassList("rf-lrow");
            var text = new VisualElement();
            text.AddToClassList("rf-lrow__text");
            text.pickingMode = PickingMode.Ignore;
            hierarchy.Add(text);
            _name = RfDom.Text(text, "", "rf-lrow__name rf-t-label");
            _desc = RfDom.Text(text, "", "rf-lrow__desc rf-t-body");
            _ctl = new VisualElement();
            _ctl.AddToClassList("rf-lrow__ctl");
            hierarchy.Add(_ctl);
            Description = null;
            RegisterCallback<ClickEvent>(e =>
            {
                if (e.target != this) return;
                _ctl.Q<RfToggle>()?.Flip();
            });
        }
    }
}
