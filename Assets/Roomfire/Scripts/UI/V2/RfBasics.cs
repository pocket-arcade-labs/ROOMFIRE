using System;
using Roomfire.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI.V2
{
    /// <summary>Press handling shared by the v2 controls: cue, press scale (only up to 480 wide), blocked taps.</summary>
    internal static class RfPress
    {
        /// <summary>With an interval, a long press repeats (value stepper: 450 ms, then every 110 ms).</summary>
        public static void Attach(VisualElement e, Func<bool> blocked, Action onClick, Func<string> cue, long delay = 0, long interval = 0)
        {
            e.focusable = true;
            void Act()
            {
                if (blocked != null && blocked())
                {
                    UiFeedback.Play(UiCues.Reject);
                    return;
                }
                UiFeedback.Play(cue != null ? cue() : UiCues.Press);
                onClick?.Invoke();
            }
            e.AddManipulator(interval > 0 ? new Clickable(Act, delay, interval) : new Clickable(Act));
            e.RegisterCallback<GeometryChangedEvent>(_ =>
                RfDom.SetClass(e, "rf-press-scale", e.layout.width <= UiMotionSpec.PressScaleMaxWidth));
        }
    }

    /// <summary>The signature brackets: "you" only, in ink. Snap() plays the bracket snap (spec 4).</summary>
    [UxmlElement]
    public partial class RfBrackets : VisualElement
    {
        public enum Fit { Normal, Tight, Out }
        private Fit _fit;

        [UxmlAttribute("fit")]
        public Fit Mode
        {
            get => _fit;
            set
            {
                _fit = value;
                RfDom.SetClass(this, "rf-br--tight", value == Fit.Tight);
                RfDom.SetClass(this, "rf-br--out", value == Fit.Out);
            }
        }

        public RfBrackets() : this(Fit.Normal) { }

        public RfBrackets(Fit fit)
        {
            AddToClassList("rf-br");
            pickingMode = PickingMode.Ignore;
            foreach (var c in new[] { "tl", "tr", "bl", "br" })
                RfDom.El(this, "rf-br__c rf-br__c--" + c).pickingMode = PickingMode.Ignore;
            Mode = fit;
        }

        /// <summary>Four corners start 24 outside rest and travel in over 160 ms, ease-out-back, by translate only.</summary>
        public void Snap()
        {
            if (RfTheme.ReduceMotion(this)) return;
            AddToClassList("rf-br--from");
            schedule.Execute(() =>
            {
                RemoveFromClassList("rf-br--from");
                UiFeedback.Play(UiCues.BracketSnap);
            }).ExecuteLater(16);
        }
    }

    public enum RfButtonVariant { Primary, Secondary, Tertiary, Paper }

    /// <summary>
    /// Button (spec 2.5): 128 tall in bars, 96 inline, optional 32/700 sub-line. Disabled always
    /// says why (the sub-line carries the reason) and still answers a tap with the reject cue.
    /// Loading holds the width and shows a 3-segment meter; progress puts a 6u accent underline
    /// inside a secondary. Destructive is a secondary with the warn icon, only inside a dialog.
    /// </summary>
    [UxmlElement]
    public partial class RfButton : VisualElement
    {
        private readonly RfIcon _icon;
        private readonly Label _label;
        private readonly Label _sub;
        private VisualElement _meter;
        private RfMeter _meterBar;
        private VisualElement _bar;
        private VisualElement _barFill;
        private VisualElement _hit;
        private IVisualElementScheduledItem _loadingTick;
        private float _loadingStart;

        private string _text = "";
        private string _subText = "";
        private string _iconName;
        private RfButtonVariant _variant = RfButtonVariant.Secondary;
        private bool _inline, _disabled, _loading, _destructive, _alignStart, _pressed;
        private float _progress = -1f;

        public event Action clicked;

        [UxmlAttribute("text")] public string Text { get => _text; set { _text = value ?? ""; Refresh(); } }
        [UxmlAttribute("sub")] public string Sub { get => _subText; set { _subText = value ?? ""; Refresh(); } }
        [UxmlAttribute("icon")] public string IconName { get => _iconName; set { _iconName = value; Refresh(); } }
        [UxmlAttribute("variant")] public RfButtonVariant Variant { get => _variant; set { _variant = value; Refresh(); } }
        [UxmlAttribute("inline")] public bool Inline { get => _inline; set { _inline = value; Refresh(); } }
        /// <summary>Disabled with a reason: set Sub to the reason.</summary>
        [UxmlAttribute("disabled")] public bool Disabled { get => _disabled; set { _disabled = value; Refresh(); } }
        [UxmlAttribute("loading")] public bool Loading { get => _loading; set { _loading = value; Refresh(); } }
        /// <summary>0 to 1 shows the progress underline; below 0 hides it.</summary>
        [UxmlAttribute("progress")] public float Progress { get => _progress; set { _progress = value; Refresh(); } }
        [UxmlAttribute("destructive")] public bool Destructive { get => _destructive; set { _destructive = value; Refresh(); } }
        [UxmlAttribute("align-start")] public bool AlignStart { get => _alignStart; set { _alignStart = value; Refresh(); } }
        /// <summary>Shows the pressed state without a touch (the component gallery).</summary>
        [UxmlAttribute("pressed")] public bool Pressed { get => _pressed; set { _pressed = value; Refresh(); } }

        public RfButton() : this(null) { }

        public RfButton(string text, RfButtonVariant variant = RfButtonVariant.Secondary, string icon = null)
        {
            AddToClassList("rf-btn");
            var row = RfDom.El(this, "rf-btn__row");
            row.pickingMode = PickingMode.Ignore;
            _icon = RfDom.Icon(row, null, 40, "rf-btn__icon");
            _label = RfDom.Text(row, "", "rf-btn__label rf-t-label");
            _sub = RfDom.Text(this, "", "rf-btn__sub rf-t-label");
            _text = text ?? "";
            _variant = variant;
            _iconName = icon;
            RfPress.Attach(this, () => _disabled || _loading, () => clicked?.Invoke(),
                () => _variant == RfButtonVariant.Primary ? UiCues.PressPrimary : UiCues.Press);
            Refresh();
        }

        private void Refresh()
        {
            foreach (RfButtonVariant v in Enum.GetValues(typeof(RfButtonVariant)))
                RfDom.SetClass(this, "rf-btn--" + v.ToString().ToLowerInvariant(), v == _variant);
            RfDom.SetClass(this, "rf-btn--inline", _inline);
            RfDom.SetClass(this, "rf-btn--disabled", _disabled);
            RfDom.SetClass(this, "rf-btn--loading", _loading);
            RfDom.SetClass(this, "rf-btn--destructive", _destructive);
            RfDom.SetClass(this, "rf-btn--start", _alignStart);
            RfDom.SetClass(this, "rf-is-pressed", _pressed);
            RfDom.SetClass(this, "rf-btn--two", _subText.Length > 0);
            _label.text = UiText.Caps(_text);
            _sub.text = UiText.Caps(_subText);
            RfDom.Show(_sub, _subText.Length > 0);
            string icon = _destructive ? "warn" : _iconName;
            _icon.Icon = icon;
            RfDom.Show(_icon, RfIcon.Has(icon));

            if (_inline && _hit == null)
            {
                _hit = RfDom.El(this, "rf-btn__hit");
                _hit.pickingMode = PickingMode.Position;
            }
            if (_hit != null) RfDom.Show(_hit, _inline);

            bool progress = _progress >= 0f;
            RfDom.SetClass(this, "rf-btn--progress", progress);
            if (progress && _bar == null)
            {
                _bar = RfDom.El(this, "rf-btn__bar");
                _barFill = RfDom.El(_bar, "rf-btn__bar-fill");
                _bar.pickingMode = _barFill.pickingMode = PickingMode.Ignore;
            }
            if (_bar != null)
            {
                RfDom.Show(_bar, progress);
                _barFill.style.scale = new Scale(new Vector3(Mathf.Clamp01(_progress), 1f, 1f));
            }

            if (_loading && _meter == null)
            {
                _meter = RfDom.El(this, "rf-btn__meter");
                _meter.pickingMode = PickingMode.Ignore;
                _meterBar = new RfMeter { Segments = 3, Value = 1 };
                _meter.Add(_meterBar);
            }
            if (_meter != null) RfDom.Show(_meter, _loading);
            if (_loading && _loadingTick == null && panel != null)
            {
                _loadingStart = Time.realtimeSinceStartup;
                _loadingTick = schedule.Execute(() =>
                {
                    if (!_loading) return;
                    _meterBar.Value = UiWaitLadder.MeterSegment((Time.realtimeSinceStartup - _loadingStart) * 1000.0) + 1;
                }).Every(80);
            }
            else if (!_loading && _loadingTick != null)
            {
                _loadingTick.Pause();
                _loadingTick = null;
            }
        }
    }

    /// <summary>Icon button: 96 visual in a 128 hit area. Secondary has the s1 plate and 2u inset.</summary>
    [UxmlElement]
    public partial class RfIconButton : VisualElement
    {
        private readonly RfIcon _icon;
        private bool _secondary, _disabled, _pressed;
        public event Action clicked;

        [UxmlAttribute("icon")] public string IconName { get => _icon.Icon; set => _icon.Icon = value; }
        [UxmlAttribute("secondary")] public bool Secondary { get => _secondary; set { _secondary = value; RfDom.SetClass(this, "rf-ibtn--sec", value); } }
        [UxmlAttribute("disabled")] public bool Disabled { get => _disabled; set { _disabled = value; RfDom.SetClass(this, "rf-ibtn--disabled", value); } }
        [UxmlAttribute("pressed")] public bool Pressed { get => _pressed; set { _pressed = value; RfDom.SetClass(this, "rf-is-pressed", value); } }

        public RfIconButton() : this(null) { }

        public RfIconButton(string icon, bool secondary = false, bool repeat = false)
        {
            AddToClassList("rf-ibtn");
            RfDom.Hit(this, 96f);
            _icon = RfDom.Icon(this, icon, 40);
            Secondary = secondary;
            RfPress.Attach(this, () => _disabled, () => clicked?.Invoke(),
                () => _icon.Icon == "back" || _icon.Icon == "close" ? UiCues.Back : UiCues.Press,
                repeat ? UiValueStepper.RepeatDelayMs : 0, repeat ? UiValueStepper.RepeatIntervalMs : 0);
        }
    }

    public enum RfTagVariant { Line, Ok, Ink, Warn }

    /// <summary>Status tag, 52 tall, 32/700: line, ok (icon and text, no box), ink, warn (warn icon).</summary>
    [UxmlElement]
    public partial class RfTag : VisualElement
    {
        private readonly RfIcon _icon;
        private readonly Label _label;
        private string _text = "";
        private string _iconName;
        private RfTagVariant _variant;

        [UxmlAttribute("text")] public string Text { get => _text; set { _text = value ?? ""; Refresh(); } }
        [UxmlAttribute("variant")] public RfTagVariant Variant { get => _variant; set { _variant = value; Refresh(); } }
        [UxmlAttribute("icon")] public string IconName { get => _iconName; set { _iconName = value; Refresh(); } }

        public RfTag() : this(null) { }

        public RfTag(string text, RfTagVariant variant = RfTagVariant.Line)
        {
            AddToClassList("rf-tag");
            pickingMode = PickingMode.Ignore;
            _icon = RfDom.Icon(this, null, 32, "rf-tag__icon");
            _label = RfDom.Text(this, "", "rf-tag__text rf-t-label");
            _text = text ?? "";
            _variant = variant;
            Refresh();
        }

        private void Refresh()
        {
            foreach (RfTagVariant v in Enum.GetValues(typeof(RfTagVariant)))
                RfDom.SetClass(this, "rf-tag--" + v.ToString().ToLowerInvariant(), v == _variant);
            string icon = _iconName ?? (_variant == RfTagVariant.Ok ? "check" : _variant == RfTagVariant.Warn ? "warn" : null);
            _icon.Icon = icon;
            RfDom.Show(_icon, RfIcon.Has(icon));
            _label.text = UiText.Caps(_text);
        }
    }

    /// <summary>Level badge: s3, no stroke. 64 (home, XP card) or 256 with brackets (level-up).</summary>
    [UxmlElement]
    public partial class RfLevelBadge : VisualElement
    {
        private readonly Label _label;
        private RfBrackets _brackets;
        private int _level = 1;
        private bool _large;

        [UxmlAttribute("level")] public int Level { get => _level; set { _level = value; _label.text = value.ToString(); } }
        [UxmlAttribute("large")]
        public bool Large
        {
            get => _large;
            set
            {
                _large = value;
                RfDom.SetClass(this, "rf-lvl--256", value);
                RfDom.SetClass(_label, "rf-t-data", !value);
                RfDom.SetClass(_label, "rf-t-hero", value);
                if (value && _brackets == null) { _brackets = new RfBrackets(RfBrackets.Fit.Out); Add(_brackets); }
                if (_brackets != null) RfDom.Show(_brackets, value);
            }
        }
        public RfBrackets Brackets => _brackets;

        public RfLevelBadge()
        {
            AddToClassList("rf-lvl");
            pickingMode = PickingMode.Ignore;
            _label = RfDom.Text(this, "1", "rf-lvl__text rf-t-data");
        }
    }

    /// <summary>
    /// The 12-segment meter: the ONLY sync-progress form, everywhere. Compact is 96 wide (rosters, seats).
    /// Also the 3-segment loading meter inside a button.
    /// </summary>
    [UxmlElement]
    public partial class RfMeter : VisualElement
    {
        private int _segments = 12;
        private int _value;
        private bool _compact;

        [UxmlAttribute("segments")] public int Segments { get => _segments; set { _segments = Math.Max(1, value); Build(); } }
        [UxmlAttribute("value")] public int Value { get => _value; set { _value = value; Paint(); } }
        [UxmlAttribute("compact")] public bool Compact { get => _compact; set { _compact = value; RfDom.SetClass(this, "rf-meter--compact", value); } }

        public RfMeter()
        {
            AddToClassList("rf-meter");
            pickingMode = PickingMode.Ignore;
            Build();
        }

        private void Build()
        {
            Clear();
            for (int k = 0; k < _segments; k++)
            {
                var s = RfDom.El(this, k == 0 ? "rf-meter__seg rf-meter__seg--first" : "rf-meter__seg");
                s.pickingMode = PickingMode.Ignore;
            }
            Paint();
        }

        private void Paint()
        {
            int k = 0;
            foreach (var s in Children()) RfDom.SetClass(s, "rf-meter__seg--on", k++ < _value);
        }
    }

    /// <summary>Meter bar: 8 tall; accent fill for progress, ink for stats. Animates scale-x, never width.</summary>
    [UxmlElement]
    public partial class RfBar : VisualElement
    {
        private readonly VisualElement _fill;
        private VisualElement _tick;
        private float _value, _tickAt = -1f;
        private bool _stat;

        [UxmlAttribute("value")] public float Value { get => _value; set { _value = value; _fill.style.scale = new Scale(new Vector3(Mathf.Clamp01(value), 1f, 1f)); } }
        [UxmlAttribute("stat")] public bool Stat { get => _stat; set { _stat = value; RfDom.SetClass(this, "rf-bar--stat", value); } }
        /// <summary>The equipped weapon's value, as a tick; below 0 hides it.</summary>
        [UxmlAttribute("tick")]
        public float Tick
        {
            get => _tickAt;
            set
            {
                _tickAt = value;
                if (value >= 0f && _tick == null) _tick = RfDom.El(this, "rf-bar__tick");
                if (_tick == null) return;
                RfDom.Show(_tick, value >= 0f);
                _tick.style.left = Length.Percent(Mathf.Clamp01(value) * 100f);
            }
        }

        public RfBar()
        {
            AddToClassList("rf-bar");
            pickingMode = PickingMode.Ignore;
            _fill = RfDom.El(this, "rf-bar__fill");
            Value = 0f;
        }
    }

    public enum RfDelta { None, Up, Down }

    /// <summary>Stat bar: label, value and unit, a delta arrow and value against the equipped weapon; longer is better.</summary>
    [UxmlElement]
    public partial class RfStatBar : VisualElement
    {
        private readonly Label _name, _value, _unit, _delta;
        private readonly RfIcon _arrow;
        private readonly VisualElement _deltaBox;
        private RfDelta _dir;

        public RfBar Bar { get; }

        [UxmlAttribute("stat")] public string StatName { get => _name.text; set => _name.text = UiText.Caps(value); }
        [UxmlAttribute("value")] public string ValueText { get => _value.text; set => _value.text = value ?? ""; }
        [UxmlAttribute("unit")] public string Unit { get => _unit.text; set { _unit.text = value ?? ""; RfDom.Show(_unit, !string.IsNullOrEmpty(value)); } }
        [UxmlAttribute("delta")] public string Delta { get => _delta.text; set => _delta.text = value ?? ""; }
        [UxmlAttribute("delta-dir")]
        public RfDelta DeltaDir
        {
            get => _dir;
            set
            {
                _dir = value;
                _arrow.Icon = value == RfDelta.Up ? "up" : value == RfDelta.Down ? "down" : null;
                RfDom.Show(_deltaBox, value != RfDelta.None);
            }
        }
        [UxmlAttribute("fill")] public float Fill { get => Bar.Value; set => Bar.Value = value; }
        [UxmlAttribute("tick")] public float Tick { get => Bar.Tick; set => Bar.Tick = value; }

        public RfStatBar()
        {
            AddToClassList("rf-stat");
            var hd = RfDom.El(this, "rf-stat__hd");
            _name = RfDom.Text(hd, "", "rf-stat__name rf-t-label");
            var v = RfDom.El(hd, "rf-stat__value");
            _value = RfDom.Text(v, "", "rf-t-data");
            _unit = RfDom.Text(v, "", "rf-t-unit");
            _deltaBox = RfDom.El(hd, "rf-stat__delta");
            _arrow = RfDom.Icon(_deltaBox, null, 32);
            _delta = RfDom.Text(_deltaBox, "", "rf-t-data");
            Bar = new RfBar { Stat = true };
            Add(Bar);
            Unit = null;
            DeltaDir = RfDelta.None;
        }
    }
}
