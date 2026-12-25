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
        private bool _on, _disabled;
        public event Action<bool> changed;
        /// <summary>Disabled always says why (spec 3R): the control dims, and a tap toasts <see cref="DisabledReason"/>.</summary>
        [UxmlAttribute("disabled")] public bool Disabled { get => _disabled; set { _disabled = value; RfDom.SetClass(this, "rf-off", value); Explain(); } }
        /// <summary>Why it is disabled ("Only the host changes this").</summary>
        [UxmlAttribute("disabled-reason")] public string DisabledReason { get => _disabledReason; set { _disabledReason = value; Explain(); } }
        private string _disabledReason;
        private readonly RfReasonLine _reason = new RfReasonLine();
        private void Explain() { RfListRow.Notify(this); _reason.Sync(this, _disabled, _disabledReason); }

        [UxmlAttribute("on")] public bool On { get => _on; set { _on = value; RfDom.SetClass(this, "rf-toggle--on", value); } }
        /// <summary>What a screen reader says for it (the row's label); kept for the accessibility pass (spec 7).</summary>
        [UxmlAttribute("a11y-label")] public string AccessibleName { get; set; }

        public RfToggle()
        {
            AddToClassList("rf-toggle");
            RfDom.El(this, "rf-toggle__knob").pickingMode = PickingMode.Ignore;
            RfDom.Hit(this, 96f, 52f);
            RfPress.Attach(this, () => _disabled, Flip, () => null).ExplainWhenDisabled(() => _disabled, () => DisabledReason);
            _reason.Follow(this, () => Explain());
        }

        /// <summary>Turns it over with the on or off cue (Android TOGGLE_ON / TOGGLE_OFF haptics); a disabled toggle explains instead.</summary>
        public void Flip()
        {
            if (_disabled) { Reject(); return; }
            On = !_on;
            UiFeedback.Play(_on ? UiCues.ToggleOn : UiCues.ToggleOff);
            changed?.Invoke(_on);
        }

        // A row tap on a disabled toggle: the same answer as a tap on the toggle.
        internal void Reject()
        {
            UiFeedback.PlayFrom(UiCues.Reject, this);
            if (!string.IsNullOrEmpty(DisabledReason)) RfShell.Of(this)?.ShowReason(DisabledReason);
        }
    }

    /// <summary>Segmented control, 96 tall: the current item is s3 with a 4u ink underline.</summary>
    [UxmlElement]
    public partial class RfSegmented : VisualElement
    {
        private readonly List<VisualElement> _items = new List<VisualElement>();
        private string _options = "";
        // Nothing is preselected (-1) unless the caller says so: consent choices are a forced choice.
        private int _selected = -1;
        private bool _disabled, _sizeSamples;
        public event Action<int> changed;
        /// <summary>Disabled always says why (spec 3R): the control dims, and a tap toasts <see cref="DisabledReason"/>.</summary>
        [UxmlAttribute("disabled")] public bool Disabled { get => _disabled; set { _disabled = value; RfDom.SetClass(this, "rf-off", value); Explain(); } }
        /// <summary>Why it is disabled ("Only the host changes this").</summary>
        [UxmlAttribute("disabled-reason")] public string DisabledReason { get => _disabledReason; set { _disabledReason = value; Explain(); } }
        private string _disabledReason;
        private readonly RfReasonLine _reason = new RfReasonLine();
        private void Explain() { RfListRow.Notify(this); _reason.Sync(this, _disabled, _disabledReason); }
        /// <summary>
        /// TEXT SIZE's own control: the items are samples ("Aa"), drawn at 32, 38 and 45 whatever the
        /// current size, and not capitalised.
        /// </summary>
        [UxmlAttribute("size-samples")] public bool SizeSamples { get => _sizeSamples; set { _sizeSamples = value; Options = _options; } }
        /// <summary>What a screen reader says for each item, "|"-separated ("Default|Large|Largest"); kept for the accessibility pass.</summary>
        [UxmlAttribute("a11y-labels")] public string AccessibleNames { get; set; }
        /// <summary>
        /// An icon before each item's word, "|"-separated (consent: face|faceblur, the same marks the seat shows),
        /// so the choice reads as what it will look like.
        /// </summary>
        [UxmlAttribute("icons")] public string Icons { get => _icons; set { _icons = value; Options = _options; } }
        private string _icons;
        /// <summary>
        /// The items name the phone's physical sides (FIRE HAND: Left|Right), so right to left keeps their
        /// order: LEFT stays on the left (.rf-seg--physical). Reading-order choices mirror as usual.
        /// </summary>
        [UxmlAttribute("physical")] public bool Physical { get => _physical; set { _physical = value; RfDom.SetClass(this, "rf-seg--physical", value); } }
        private bool _physical;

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
                var icons = string.IsNullOrEmpty(_icons) ? null : _icons.Split('|');
                for (int k = 0; k < parts.Length; k++)
                {
                    int index = k;
                    var item = RfDom.El(this, k == 0 ? "rf-seg__item rf-seg__item--first" : "rf-seg__item");
                    if (icons != null && k < icons.Length && RfIcon.Has(icons[k]))
                    {
                        RfDom.SetClass(item, "rf-seg__item--icon", true);
                        RfDom.Icon(item, icons[k], 0, "rf-seg__icon rf-ic-32");
                    }
                    if (_sizeSamples) RfDom.Text(item, parts[k], "rf-seg__text rf-t-label rf-seg__text--s" + Math.Min(k, 2));
                    else RfDom.Caps(item, parts[k], "rf-seg__text rf-t-label");
                    RfDom.El(item, "rf-seg__under").pickingMode = PickingMode.Ignore;
                    RfDom.HitBand(item, "rf-seg__hit");
                    // A selection control has one voice: the select cue on a change, no press click before it.
                    RfPress.Attach(item, () => _disabled, () => Select(index, true), () => null)
                        .ExplainWhenDisabled(() => _disabled, () => DisabledReason);
                    _items.Add(item);
                }
                Select(_selected, false);
            }
        }

        [UxmlAttribute("selected")] public int Selected { get => _selected; set => Select(value, false); }

        public RfSegmented()
        {
            AddToClassList("rf-seg");
            _reason.Follow(this, () => Explain());
        }

        /// <summary>Selects an item; with notify (a tap) the select cue and changed fire only on a change.</summary>
        public void Select(int index, bool notify)
        {
            bool moved = index != _selected;
            int direction = System.Math.Sign(index - _selected);
            _selected = index;
            for (int k = 0; k < _items.Count; k++) RfDom.SetClass(_items[k], "rf-seg__item--on", k == index);
            if (!notify || !moved) return;
            UiFeedback.PlaySelect(direction);
            changed?.Invoke(index);
        }
    }

    /// <summary>Vertical tabs, 128 rows: the current tab is s3 with a 6u ink rail.</summary>
    [UxmlElement]
    public partial class RfTabList : VisualElement
    {
        private readonly List<VisualElement> _tabs = new List<VisualElement>();
        private string _tabsSpec = "";
        private int _selected;
        private bool _disabled;
        public event Action<int> changed;
        /// <summary>Disabled always says why (spec 3R): the control dims, and a tap toasts <see cref="DisabledReason"/>.</summary>
        [UxmlAttribute("disabled")] public bool Disabled { get => _disabled; set { _disabled = value; RfDom.SetClass(this, "rf-off", value); Explain(); } }
        /// <summary>Why it is disabled ("Only the host changes this"): a reason line under the list says it.</summary>
        [UxmlAttribute("disabled-reason")] public string DisabledReason { get => _disabledReason; set { _disabledReason = value; Explain(); } }
        private string _disabledReason;
        private readonly RfReasonLine _reason = new RfReasonLine();
        private void Explain() => _reason.Sync(this, _disabled, _disabledReason);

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
                    RfDom.Icon(tab, bits.Length > 1 ? bits[1] : null, 0, "rf-ic-40");
                    RfDom.Caps(tab, bits[0], "rf-tab__text rf-t-label");
                    RfPress.Attach(tab, () => _disabled, () => Select(index, true), () => null)
                        .ExplainWhenDisabled(() => _disabled, () => DisabledReason);
                    _tabs.Add(tab);
                }
                Select(_selected, false);
            }
        }

        [UxmlAttribute("selected")] public int Selected { get => _selected; set => Select(value, false); }

        public RfTabList() { AddToClassList("rf-tabs"); _reason.Follow(this, () => Explain()); }

        public void Select(int index, bool notify)
        {
            bool moved = index != _selected;
            int direction = System.Math.Sign(index - _selected);
            _selected = index;
            for (int k = 0; k < _tabs.Count; k++)
            {
                RfDom.SetClass(_tabs[k], "rf-tab--on", k == index);
                RfDom.Show(_tabs[k][0], k == index);
            }
            if (!notify || !moved) return;
            UiFeedback.PlaySelect(direction);
            changed?.Invoke(index);
        }
    }

    /// <summary>
    /// Horizontal tabs in the top band (armoury: WEAPON, FINISH, STREAKS): 96 tall, 32/700 caps, the
    /// current tab s3 with a 4u ink underline inset 20. Each tab's hit area reaches 128 tall.
    /// </summary>
    [UxmlElement]
    public partial class RfBandTabs : VisualElement
    {
        private readonly List<VisualElement> _tabs = new List<VisualElement>();
        private string _spec = "";
        private int _selected;
        private bool _disabled;
        public event Action<int> changed;
        /// <summary>Disabled always says why (spec 3R): the control dims, and a tap toasts <see cref="DisabledReason"/>.</summary>
        [UxmlAttribute("disabled")] public bool Disabled { get => _disabled; set { _disabled = value; RfDom.SetClass(this, "rf-off", value); } }
        /// <summary>Why it is disabled ("Only the host changes this").</summary>
        [UxmlAttribute("disabled-reason")] public string DisabledReason { get; set; }

        [UxmlAttribute("tabs")]
        public string Tabs
        {
            get => _spec;
            set
            {
                _spec = value ?? "";
                Clear();
                _tabs.Clear();
                var parts = _spec.Split('|');
                for (int k = 0; k < parts.Length; k++)
                {
                    int index = k;
                    var tab = RfDom.El(this, "rf-btab");
                    RfDom.Caps(tab, parts[k], "rf-btab__text rf-t-label");
                    RfDom.El(tab, "rf-btab__under").pickingMode = PickingMode.Ignore;
                    RfDom.HitBand(tab, "rf-btab__hit");
                    RfPress.Attach(tab, () => _disabled, () => Select(index, true), () => null)
                        .ExplainWhenDisabled(() => _disabled, () => DisabledReason);
                    _tabs.Add(tab);
                }
                Select(_selected, false);
            }
        }

        [UxmlAttribute("selected")] public int Selected { get => _selected; set => Select(value, false); }

        public RfBandTabs() { AddToClassList("rf-btabs"); }

        public void Select(int index, bool notify)
        {
            bool moved = index != _selected;
            int direction = System.Math.Sign(index - _selected);
            _selected = index;
            for (int k = 0; k < _tabs.Count; k++) RfDom.SetClass(_tabs[k], "rf-btab--on", k == index);
            if (!notify || !moved) return;
            UiFeedback.PlaySelect(direction);
            changed?.Invoke(index);
        }
    }

    /// <summary>
    /// Slider, 96 tall (128 hit): 6u track, ink fill, 24x48 thumb, ticks, an optional readout. A drag
    /// starts only once the finger has moved sideways more than it moved up or down, so a list scrolls
    /// through it; a tap without a drag sets the value on release. With steps it snaps (10 for the
    /// audio sliders). Haptics: Selection at each 10% tick and at the ends, with 2% hysteresis.
    /// Under .rtl the track mirrors and the pointer is read from the right.
    /// </summary>
    [UxmlElement]
    public partial class RfSlider : VisualElement
    {
        private const float DragSlop = 12f;
        private const float TickHysteresis = 0.02f;
        private readonly VisualElement _area, _fill, _thumb, _ticks;
        private readonly Label _readout;
        private float _value;
        private int _tickCount, _steps, _lastTick = int.MinValue;
        private bool _showReadout, _tracking, _dragging, _disabled;
        private Vector2 _start;
        private int _pointer = -1;
        public event Action<float> changed;
        /// <summary>Disabled always says why (spec 3R): the control dims, and a tap toasts <see cref="DisabledReason"/>.</summary>
        [UxmlAttribute("disabled")] public bool Disabled { get => _disabled; set { _disabled = value; RfDom.SetClass(this, "rf-off", value); Explain(); } }
        /// <summary>Why it is disabled ("Only the host changes this").</summary>
        [UxmlAttribute("disabled-reason")] public string DisabledReason { get => _disabledReason; set { _disabledReason = value; Explain(); } }
        private string _disabledReason;
        private readonly RfReasonLine _reason = new RfReasonLine();
        private void Explain() { RfListRow.Notify(this); _reason.Sync(this, _disabled, _disabledReason); }

        [UxmlAttribute("value")] public float Value { get => _value; set { _value = Snap(Mathf.Clamp01(value)); Layout(); } }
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
                    t.pickingMode = PickingMode.Ignore;
                    t.style.left = Length.Percent(value == 1 ? 50f : 100f * k / (value - 1));
                }
            }
        }
        /// <summary>Snap to this many equal steps (0: continuous).</summary>
        [UxmlAttribute("steps")] public int Steps { get => _steps; set { _steps = Math.Max(0, value); Value = _value; } }
        /// <summary>Shows the value as a percentage at the end of the row.</summary>
        [UxmlAttribute("readout")] public bool Readout { get => _showReadout; set { _showReadout = value; RfDom.Show(_readout, value); Layout(); } }
        /// <summary>Formats the readout; default whole percent.</summary>
        public Func<float, string> FormatReadout { get; set; } = v => Mathf.RoundToInt(v * 100f) + "%";

        public RfSlider()
        {
            AddToClassList("rf-slider");
            _area = RfDom.El(this, "rf-slider__area");
            RfDom.El(_area, "rf-slider__track");
            _fill = RfDom.El(_area, "rf-slider__fill");
            _ticks = RfDom.El(_area, "rf-slider__ticks");
            _thumb = RfDom.El(_area, "rf-slider__thumb");
            foreach (var c in _area.Children()) c.pickingMode = PickingMode.Ignore;
            _area.pickingMode = PickingMode.Ignore;
            RfDom.HitBand(this, "rf-slider__hit");
            _readout = RfDom.Text(this, "", "rf-slider__readout rf-t-data");
            RfDom.Show(_readout, false);
            focusable = true;
            RegisterCallback<PointerDownEvent>(OnDown);
            RegisterCallback<PointerMoveEvent>(OnMove);
            RegisterCallback<PointerUpEvent>(OnUp);
            RegisterCallback<PointerCaptureOutEvent>(_ => { _tracking = _dragging = false; _pointer = -1; });
            _reason.Follow(this, () => Explain());
            Layout();
        }

        private float Snap(float v) => _steps > 0 ? Mathf.Round(v * _steps) / _steps : v;

        private void OnDown(PointerDownEvent e)
        {
            if (e.button != 0) return;
            _tracking = true;
            _dragging = false;
            _pointer = e.pointerId;
            _start = e.position;
        }

        private void OnMove(PointerMoveEvent e)
        {
            if (!_tracking || e.pointerId != _pointer) return;
            Vector2 d = (Vector2)e.position - _start;
            if (!_dragging)
            {
                if (d.sqrMagnitude < DragSlop * DragSlop) return;
                if (Mathf.Abs(d.y) > Mathf.Abs(d.x)) { _tracking = false; return; } // a scroll, not a drag
                _dragging = true;
                if (_disabled) return;
                this.CapturePointer(e.pointerId);
            }
            SetFromWorld(e.position.x);
        }

        private void OnUp(PointerUpEvent e)
        {
            if (!_tracking || e.pointerId != _pointer) return;
            if (_disabled)
            {
                // A tap on a disabled slider explains; a drag over it (a scroll) says nothing.
                _tracking = false;
                _pointer = -1;
                if (_dragging) return;
                UiFeedback.PlayFrom(UiCues.Reject, this);
                if (!string.IsNullOrEmpty(DisabledReason)) RfShell.Of(this)?.ShowReason(DisabledReason);
                return;
            }
            if (!_dragging) SetFromWorld(e.position.x);
            _tracking = _dragging = false;
            if (this.HasPointerCapture(e.pointerId)) this.ReleasePointer(e.pointerId);
            _pointer = -1;
        }

        private void SetFromWorld(float worldX)
        {
            var r = _area.worldBound;
            if (r.width <= 0f) return;
            float t = (worldX - r.x) / r.width;
            if (RfTheme.Rtl(this)) t = 1f - t;
            float v = Snap(Mathf.Clamp01(t));
            if (Mathf.Approximately(v, _value)) return;
            int direction = v > _value ? 1 : -1;
            _value = v;
            Layout();
            TickHaptic(direction);
            changed?.Invoke(_value);
        }

        // Selection at 10% ticks and the ends, once per crossing: the finger must move 2% past a tick
        // before the same tick can fire again.
        private void TickHaptic(int direction)
        {
            int nearest = Mathf.RoundToInt(_value * 10f);
            if (Mathf.Abs(_value * 10f - nearest) > TickHysteresis * 10f) return;
            if (nearest == _lastTick) return;
            _lastTick = nearest;
            UiFeedback.PlaySelect(direction);
        }

        private void Layout()
        {
            _fill.style.scale = new Scale(new Vector3(_value, 1f, 1f));
            _thumb.style.left = Length.Percent(_value * 100f);
            if (_showReadout) _readout.text = FormatReadout(_value);
            if (_lastTick != int.MinValue && Mathf.Abs(_value * 10f - _lastTick) > TickHysteresis * 10f) _lastTick = int.MinValue;
        }
    }

    /// <summary>
    /// Field, 96 tall (128 hit), 40/700, with a message line under it. An error shows on the field
    /// itself (the warn glyph in danger at its trailing end; danger is never a fill or a frame, and the
    /// ink frame means focus) and as one line of body copy in ink under it; or a character counter. The hint shows while it is empty. Tapping anywhere on the
    /// hit area focuses the input. Names (<see cref="NameField"/>): what the fonts can't draw is dropped
    /// as it is typed and the field says why; no autocorrect, and the OS input bar is hidden because the
    /// field itself shows the text.
    /// </summary>
    [UxmlElement]
    public partial class RfField : VisualElement
    {
        private readonly VisualElement _box, _msg;
        private readonly TextField _input;
        private readonly Label _hint, _error, _count;
        private readonly RfIcon _errorIcon;
        private TouchScreenKeyboard _keys; // the phone's keyboard, from when it comes until the next one
        private bool _showCount;

        [UxmlAttribute("value")] public string Value { get => _input.value; set { _input.SetValueWithoutNotify(value ?? ""); Refresh(); } }
        [UxmlAttribute("hint")] public string Hint { get => _hint.text; set => _hint.text = value ?? ""; }
        [UxmlAttribute("max-length")] public int MaxLength { get => _input.maxLength; set { _input.maxLength = value; Refresh(); } }
        /// <summary>Shows "n/max" under the field (YOUR NAME: 12).</summary>
        [UxmlAttribute("counter")] public bool Counter { get => _showCount; set { _showCount = value; Refresh(); } }
        /// <summary>An error under the field; empty clears it.</summary>
        [UxmlAttribute("error")] public string Error { get => _error.text; set { _error.text = value ?? ""; Refresh(); } }
        /// <summary>A player name: typing keeps only what UiNameCharset allows, at most 12, and shows the reason for anything dropped.</summary>
        [UxmlAttribute("name-field")] public bool NameField { get; set; }
        /// <summary>Shows the focused state without a keyboard (the component gallery).</summary>
        [UxmlAttribute("focused")] public bool Focused { set => RfDom.SetClass(_box, "rf-field--focus", value); get => _box.ClassListContains("rf-field--focus"); }
        public TextField Input => _input;

        public RfField()
        {
            AddToClassList("rf-fieldc");
            _box = RfDom.El(this, "rf-field");
            _input = new TextField();
            _input.AddToClassList("rf-field__input");
            _input.AddToClassList("rf-t-field");
            _input.keyboardType = TouchScreenKeyboardType.Default;
            _input.autoCorrection = false;
            _input.hideMobileInput = true;
            _box.Add(_input);
            _hint = RfDom.Text(_box, "", "rf-field__hint rf-t-field");
            // The field itself shows the error: the warn glyph in danger at its trailing end (danger is an
            // icon, never a fill or a frame); the reason is one body line under it.
            _errorIcon = RfDom.Icon(_box, "warn", 0, "rf-field__erricon rf-ic-32");
            var hit = RfDom.HitBand(_box, "rf-field__hit");
            hit.RegisterCallback<PointerDownEvent>(e =>
            {
                _input.Focus();
                _input.focusController.IgnoreEvent(e); // or the engine gives the focus to what the finger is on: this band, which takes none
            });
            _hit = hit;
            _msg = RfDom.El(this, "rf-field__msg");
            _error = RfDom.Text(_msg, "", "rf-field__error rf-t-body");
            _count = RfDom.Text(_msg, "", "rf-field__count rf-t-data");
            _input.RegisterValueChangedCallback(e =>
            {
                // Android's Back closes the keyboard, and the engine puts the old text back then. What was typed stays.
                string kept = _keys?.status == TouchScreenKeyboard.Status.Canceled ? e.previousValue : e.newValue;
                if (NameField)
                {
                    kept = UiText.FilterName(kept, out string problem);
                    _error.text = problem == null ? "" : RfStrings.Get(UiText.NameProblemKey(problem));
                }
                if (kept != e.newValue)
                {
                    _input.SetValueWithoutNotify(kept);
                    if (_input.touchScreenKeyboard != null) _input.touchScreenKeyboard.text = kept; // it has a text of its own
                }
                Refresh();
            });
            _input.RegisterCallback<FocusInEvent>(_ => { _keys = _input.touchScreenKeyboard; _box.AddToClassList("rf-field--focus"); RfDom.Show(_hit, false); });
            // The engine asks for the keyboard when the field gets the focus, and never again while it has it. A phone that was
            // too slow with its keyboard, or has put it away, left a marked field that no press could be typed in.
            _input.RegisterCallback<PointerDownEvent>(_ => AskAgain(), TrickleDown.TrickleDown);
            _input.RegisterCallback<FocusOutEvent>(_ => { _box.RemoveFromClassList("rf-field--focus"); RfDom.Show(_hit, true); });
            Refresh();
        }

        private readonly VisualElement _hit;

        /// <summary>A press on the field that has the focus already asks the phone for its keyboard once more (a test listens here).</summary>
        public static Action AskAgain { get; set; } = AskThePhone;

        private static void AskThePhone()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
            using var keyboard = new AndroidJavaClass("com.pocketarcade.roomfire.RoomfireKeyboard");
            keyboard.CallStatic("ask", activity);
#endif
        }

        private void Refresh()
        {
            RfDom.Show(_hint, string.IsNullOrEmpty(_input.value));
            bool err = !string.IsNullOrEmpty(_error.text);
            bool count = _showCount && _input.maxLength > 0;
            RfDom.SetClass(_box, "rf-field--error", err);
            RfDom.SetClass(this, "rf-fieldc--error", err);
            RfDom.Show(_errorIcon, err);
            RfDom.Show(_error, err);
            RfDom.Show(_count, count);
            if (count) _count.text = (_input.value?.Length ?? 0) + "/" + _input.maxLength;
            RfDom.Show(_msg, err || count);
        }
    }

    /// <summary>
    /// A disabled control always says why without a tap (spec P2, 2.5): in a list row the row's description
    /// line gives the reason (<see cref="RfListRow"/>); a toggle, segmented control, slider, tab list or value
    /// stepper standing on its own gets a reason line right under it instead (a lock glyph and the reason in body copy), as a
    /// disabled button's sub-line does. The line is the control's next sibling in its parent (or its plate's,
    /// when the control sits alone on a plate): the control keeps its own tree (a row of items, a track) and
    /// its frame, and the line never reads as part of it.
    /// It is placed when the control is on a panel and hidden when the control leaves it.
    /// </summary>
    internal sealed class RfReasonLine
    {
        public const string UssClass = "rf-reason";
        private VisualElement _line;
        private Label _text;

        /// <summary>The reason line now drawn for the control, if any (tests).</summary>
        public VisualElement Line => _line;

        /// <summary>Syncs on attach (UXML sets attributes before the control has a parent) and hides on detach.</summary>
        public void Follow(VisualElement control, Action sync)
        {
            control.RegisterCallback<AttachToPanelEvent>(_ => sync());
            control.RegisterCallback<DetachFromPanelEvent>(_ => { if (_line != null) RfDom.Show(_line, false); });
        }

        public void Sync(VisualElement control, bool disabled, string reason)
        {
            var p = control.hierarchy.parent;
            bool show = disabled && !string.IsNullOrEmpty(reason) && p != null && control.panel != null
                        && control.GetFirstAncestorOfType<RfListRow>() == null;
            if (!show)
            {
                if (_line != null) RfDom.Show(_line, false);
                return;
            }
            if (_line == null)
            {
                _line = new VisualElement { pickingMode = PickingMode.Ignore };
                _line.AddToClassList(UssClass);
                RfDom.Icon(_line, "lock", 0, "rf-reason__icon rf-ic-32").pickingMode = PickingMode.Ignore;
                _text = RfDom.Text(_line, "", "rf-reason__text rf-t-body");
            }
            // A control framed on its own plate (a slider on a plate) takes the line under the plate, where a
            // bare control's goes: the choices page drew the slider's reason inside its plate and the segmented
            // control's under it.
            var anchor = control;
            if (p.ClassListContains("rf-plate") && p.hierarchy.parent != null && Alone(p, control))
            {
                anchor = p;
                p = p.hierarchy.parent;
            }
            int at = p.hierarchy.IndexOf(anchor) + 1;
            if (_line.hierarchy.parent != p || p.hierarchy.IndexOf(_line) != at)
            {
                _line.RemoveFromHierarchy();
                p.hierarchy.Insert(p.hierarchy.IndexOf(anchor) + 1, _line);
            }
            _text.text = UiText.Keep(reason);
            RfDom.Direct(_text);
            RfDom.Show(_line, true);
        }

        /// <summary>True when <paramref name="control"/> is the plate's only child (its reason line aside).</summary>
        private bool Alone(VisualElement plate, VisualElement control)
        {
            foreach (var c in plate.hierarchy.Children())
                if (c != control && c != _line) return false;
            return true;
        }
    }

    /// <summary>
    /// List row: at least 128, a 32 caps label and an optional 32 description on the left, the control
    /// on the right. While the control is disabled, the description line gives its reason, in ink after a
    /// lock (as <c>RfReasonLine</c> under a control on its own), so it reads as a reason, not a description. A field's
    /// label block lines up with the field's top, not the centre of field and message together. A row with a toggle toggles as a whole (with the toggle's own cue). A wide row (a
    /// segmented control, a slider) puts its control under the text at LARGE and LARGEST text size when the two
    /// do not fit side by side.
    /// </summary>
    [UxmlElement]
    public partial class RfListRow : VisualElement
    {
        private readonly Label _name, _desc;
        private readonly VisualElement _ctl, _descRow, _lock;
        private bool _wide;

        public override VisualElement contentContainer => _ctl;

        [UxmlAttribute("label")] public string RowName { get => _name.text; set => _name.text = UiText.Caps(value); }
        [UxmlAttribute("desc")] public string Description { get => _descText; set { _descText = value ?? ""; RefreshReason(); } }
        private string _descText = "";
        private bool _showingReason;

        /// <summary>True while the description line says why the row's control is disabled.</summary>
        public bool ShowsReason => _showingReason;

        /// <summary>A control in a row changed its disabled state or reason: the row's description follows.</summary>
        internal static void Notify(VisualElement control) => control.GetFirstAncestorOfType<RfListRow>()?.RefreshReason();

        // While its control is disabled, the row says why in its description line (ink, so it reads as the
        // answer, not as a dimmed hint): a dimmed control never looks broken and never needs a tap to explain.
        private void RefreshReason()
        {
            string reason = null;
            var t = _ctl?.Q<RfToggle>();
            var g = _ctl?.Q<RfSegmented>();
            var sl = _ctl?.Q<RfSlider>();
            if (t != null && t.Disabled) reason = t.DisabledReason;
            else if (g != null && g.Disabled) reason = g.DisabledReason;
            else if (sl != null && sl.Disabled) reason = sl.DisabledReason;
            _showingReason = !string.IsNullOrEmpty(reason);
            string text = _showingReason ? reason : _descText;
            _desc.text = UiText.Keep(text ?? "");
            RfDom.Show(_descRow, !string.IsNullOrEmpty(text));
            RfDom.Show(_lock, _showingReason);
            RfDom.SetClass(this, "rf-lrow--reason", _showingReason);
            if (_ctl != null) RfDom.SetClass(this, "rf-lrow--top", _ctl.Q<RfField>() != null);
        }
        /// <summary>A wide control (segmented, slider): its column is 400 at DEFAULT, <see cref="WideColumn"/> at
        /// LARGE and LARGEST, and it stacks under the text only when the text does not fit beside that column
        /// (<c>rf-lrow--stack</c>).</summary>
        [UxmlAttribute("wide")] public bool Wide { get => _wide; set { _wide = value; RfDom.SetClass(this, "rf-lrow--wide", value); FitWide(); } }

        /// <summary>A wide row's control column beside its text at LARGE and LARGEST (Tokens.uss --rf-ctl-w-l).</summary>
        public static float WideColumn(bool largest) => largest ? 560f : 480f;
        /// <summary>The gap between a row's text and its control (.rf-lrow__ctl's leading margin).</summary>
        public const float ControlGap = 32f;

        /// <summary>True while the row's control sits under its text.</summary>
        public bool Stacked => ClassListContains("rf-lrow--stack");

        private bool _needsStack;

        // At LARGE and LARGEST a wide row stacks its control under its text only when the text does not fit
        // beside the control column: its name on one line and its description in at most two (settings at LARGE
        // had stacked rows whose text and control fit with 230 to spare in a 1500 column, two rows of five in
        // view). The rows of one list go together: if one must stack, its wide siblings stack with it, so the
        // controls keep one column. Measured on the row's width and the text's own wrap, neither of which moves
        // with the stacking.
        private void FitWide()
        {
            bool need = false;
            if (_wide && TextSize(out bool largest))
            {
                float row = contentRect.width;
                if (float.IsNaN(row) || row <= 0f) return;
                float col = row - ControlGap - WideColumn(largest);
                need = col <= 0f || OneLine(_name) > col + 0.5f;
                if (!need && _descRow.resolvedStyle.display != DisplayStyle.None && !string.IsNullOrEmpty(_desc.text))
                {
                    float lockW = _lock.resolvedStyle.display != DisplayStyle.None
                        ? _lock.layout.width + _lock.resolvedStyle.marginLeft + _lock.resolvedStyle.marginRight : 0f;
                    need = Lines(_desc, col - (float.IsNaN(lockW) ? 0f : lockW)) > 2;
                }
            }
            _needsStack = need;
            var p = hierarchy.parent;
            bool stack = need;
            if (p != null)
                foreach (var c in p.hierarchy.Children())
                    if (c is RfListRow r && r._wide && r._needsStack) stack = true;
            if (p == null) { Stack(stack); return; }
            foreach (var c in p.hierarchy.Children())
                if (c is RfListRow r && r._wide) r.Stack(stack);
        }

        private void Stack(bool on)
        {
            if (on != Stacked) RfDom.SetClass(this, "rf-lrow--stack", on);
        }

        private static float OneLine(Label l)
        {
            if (string.IsNullOrEmpty(l.text)) return 0f;
            var st = l.resolvedStyle;
            return l.MeasureTextSize(l.text, 0f, MeasureMode.Undefined, 0f, MeasureMode.Undefined).x
                   + st.paddingLeft + st.paddingRight;
        }

        private static int Lines(Label l, float width)
        {
            if (width <= 0f) return int.MaxValue;
            var st = l.resolvedStyle;
            float inner = width - st.paddingLeft - st.paddingRight;
            float one = l.MeasureTextSize("Ag", 0f, MeasureMode.Undefined, 0f, MeasureMode.Undefined).y;
            float h = l.MeasureTextSize(l.text, inner, MeasureMode.Exactly, 0f, MeasureMode.Undefined).y;
            return one > 0f ? Mathf.RoundToInt(h / one) : 1;
        }

        private bool TextSize(out bool largest)
        {
            largest = false;
            for (VisualElement e = this; e != null; e = e.hierarchy.parent)
            {
                if (e.ClassListContains("rf-text--xl")) { largest = true; return true; }
                if (e.ClassListContains("rf-text--l")) return true;
            }
            return false;
        }

        public RfListRow()
        {
            AddToClassList("rf-lrow");
            var text = new VisualElement();
            text.AddToClassList("rf-lrow__text");
            text.pickingMode = PickingMode.Ignore;
            hierarchy.Add(text);
            _name = RfDom.Text(text, "", "rf-lrow__name rf-t-label");
            _descRow = RfDom.El(text, "rf-lrow__descrow");
            _descRow.pickingMode = PickingMode.Ignore;
            _lock = RfDom.Icon(_descRow, "lock", 0, "rf-lrow__lock rf-ic-32");
            _lock.pickingMode = PickingMode.Ignore;
            _desc = RfDom.Text(_descRow, "", "rf-lrow__desc rf-t-body");
            _ctl = new VisualElement();
            _ctl.AddToClassList("rf-lrow__ctl");
            hierarchy.Add(_ctl);
            Description = null;
            // A row with a toggle is one big switch: press feedback on the row, the toggle's cue on release.
            // Only toggle rows take presses, so a slider or segmented control in a row keeps its pointer.
            // Checked on attach and on every layout, so a toggle added in code after attaching is wired too.
            RegisterCallback<AttachToPanelEvent>(_ => { WireToggle(); RefreshReason(); });
            RegisterCallback<GeometryChangedEvent>(_ => { WireToggle(); RefreshReason(); FitWide(); });
        }

        private bool _pressWired, _pressOnCtl;

        private void WireToggle()
        {
            if (_pressWired || _ctl.Q<RfToggle>() == null) return;
            _pressWired = true;
            AddToClassList("rf-lrow--toggle");
            RegisterCallback<PointerDownEvent>(e => _pressOnCtl = _ctl.Contains(e.target as VisualElement), TrickleDown.TrickleDown);
            RfPress.Attach(this, () => _ctl.Q<RfToggle>()?.Disabled == true, () => { if (!_pressOnCtl) _ctl.Q<RfToggle>()?.Flip(); }, () => null)
                .ExplainWhenDisabled(() => !_pressOnCtl && _ctl.Q<RfToggle>()?.Disabled == true, () => _ctl.Q<RfToggle>()?.DisabledReason);
        }
    }
}
