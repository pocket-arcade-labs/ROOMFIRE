using System;
using Roomfire.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI.V2
{
    /// <summary>
    /// Mode card, 288x272: icon 64, name 40 on up to two lines, and a bottom line with the short rule
    /// or "BEST FOR n" in ok. Current mode: ink rail. Viewing: picked. Unavailable: dimmed, the
    /// reason on the bottom line.
    /// </summary>
    [UxmlElement]
    public partial class RfModeCard : VisualElement
    {
        private readonly RfIcon _icon;
        private readonly Label _name, _rule, _best;
        private readonly VisualElement _bestBox, _rail;
        private string _ruleText = "", _unavailable = "";
        private int _bestFor;
        private bool _current, _picked;
        public event Action clicked;

        [UxmlAttribute("icon")] public string IconName { get => _icon.Icon; set => _icon.Icon = value; }
        [UxmlAttribute("mode")] public string ModeName { get => _name.text; set => _name.text = UiText.Caps(value); }
        [UxmlAttribute("rule")] public string Rule { get => _ruleText; set { _ruleText = value ?? ""; Refresh(); } }
        [UxmlAttribute("best-for")] public int BestFor { get => _bestFor; set { _bestFor = value; Refresh(); } }
        [UxmlAttribute("current")] public bool Current { get => _current; set { _current = value; Refresh(); } }
        [UxmlAttribute("picked")] public bool Picked { get => _picked; set { _picked = value; Refresh(); } }
        [UxmlAttribute("unavailable")] public string Unavailable { get => _unavailable; set { _unavailable = value ?? ""; Refresh(); } }

        public RfModeCard()
        {
            AddToClassList("rf-mode");
            _rail = RfDom.El(this, "rf-rail");
            _icon = RfDom.Icon(this, null, 64, "rf-mode__icon");
            _name = RfDom.Text(this, "", "rf-mode__name rf-t-ctitle");
            var foot = RfDom.El(this, "rf-mode__foot");
            _rule = RfDom.Text(foot, "", "rf-mode__rule rf-t-body");
            _bestBox = RfDom.El(foot, "rf-mode__best");
            RfDom.Icon(_bestBox, "check", 0, "rf-ic-32");
            _best = RfDom.Text(_bestBox, "", "rf-t-label");
            RfPress.Attach(this, () => _unavailable.Length > 0, () =>
            {
                if (!_picked) UiFeedback.Play(UiCues.Select);
                clicked?.Invoke();
            });
            Refresh();
        }

        private void Refresh()
        {
            bool off = _unavailable.Length > 0;
            RfDom.SetClass(this, "rf-mode--unavailable", off);
            RfDom.SetClass(this, "rf-picked", _picked && !off);
            RfDom.Show(_rail, _current);
            bool best = !off && _bestFor > 0;
            _rule.text = off ? _unavailable : _ruleText;
            _best.text = UiText.Caps(RfStrings.Format("mode.best_for", _bestFor));
            RfDom.Show(_rule, !best);
            RfDom.Show(_bestBox, best);
        }
    }

    /// <summary>
    /// Weapon card: class eyebrow, render on the stage, name. Picked: s2 and a 2u ink inset. Equipped:
    /// 6u ink rail on the left edge. No locked state: weapons are never gated.
    /// </summary>
    [UxmlElement]
    public partial class RfWeaponCard : VisualElement
    {
        private readonly Label _class, _name;
        private readonly VisualElement _img, _rail;
        private string _image;
        private bool _picked, _equipped;
        public event Action clicked;

        [UxmlAttribute("weapon-class")] public string WeaponClass { get => _class.text; set => _class.text = UiText.Caps(value); }
        [UxmlAttribute("weapon")] public string WeaponName { get => _name.text; set => _name.text = UiText.Caps(value); }
        /// <summary>A Resources path to the side render.</summary>
        [UxmlAttribute("image")]
        public string Image
        {
            get => _image;
            set { _image = value; Render = string.IsNullOrEmpty(value) ? null : Resources.Load<Texture2D>(value); }
        }
        public Texture2D Render { set => _img.style.backgroundImage = value; }
        [UxmlAttribute("picked")] public bool Picked { get => _picked; set { _picked = value; RfDom.SetClass(this, "rf-picked", value); } }
        [UxmlAttribute("equipped")] public bool Equipped { get => _equipped; set { _equipped = value; RfDom.Show(_rail, value); } }

        public RfWeaponCard()
        {
            AddToClassList("rf-weapon");
            _rail = RfDom.El(this, "rf-rail");
            _class = RfDom.Text(this, "", "rf-weapon__class rf-t-eyebrow");
            _img = RfDom.El(this, "rf-weapon__img");
            _name = RfDom.Text(this, "", "rf-weapon__name rf-t-label");
            RfPress.Attach(this, null, () =>
            {
                if (!_picked) UiFeedback.Play(UiCues.Select);
                clicked?.Invoke();
            });
            Equipped = false;
        }
    }

    public enum RfValueFormat { Number, MinutesSeconds }

    /// <summary>
    /// Value stepper: 96 minus and plus squares in a 128 row with a 48 data value between them.
    /// A long press repeats; the ends disable at the limits; editing a value turns AUTO off
    /// (Roomfire.Core.UiValueStepper holds the rules).
    /// </summary>
    [UxmlElement]
    public partial class RfValueStepper : VisualElement
    {
        private readonly Label _name, _value;
        private readonly RfIconButton _minus, _plus;
        private UiValueStepper _model = new UiValueStepper(0, 10, 1, 0);
        private RfValueFormat _format;
        public event Action<UiValueStepper> changed;

        [UxmlAttribute("label")] public string StepName { get => _name.text; set => _name.text = UiText.Caps(value); }
        // Raw attribute values, so the order UXML applies them in cannot clamp the value early.
        private int _min, _max = 10, _step = 1, _raw;

        [UxmlAttribute("min")] public int Min { get => _min; set { _min = value; Rebuild(); } }
        [UxmlAttribute("max")] public int Max { get => _max; set { _max = value; Rebuild(); } }
        [UxmlAttribute("step")] public int Step { get => _step; set { _step = value; Rebuild(); } }
        [UxmlAttribute("value")] public int Value { get => _model.Value; set { _raw = value; Rebuild(); } }
        [UxmlAttribute("format")] public RfValueFormat Format { get => _format; set { _format = value; Refresh(); } }
        [UxmlAttribute("auto")] public bool Auto { get => _model.Auto; set { _model.SetAuto(value); Refresh(); } }

        public UiValueStepper Model => _model;

        public RfValueStepper()
        {
            AddToClassList("rf-stepper");
            _name = RfDom.Text(this, "", "rf-stepper__name rf-t-label");
            // The controls are one group, so at LARGEST text they wrap under the name together.
            var ctl = RfDom.El(this, "rf-stepper__ctl");
            _minus = new RfIconButton("minus", true, repeat: true);
            ctl.Add(_minus);
            _value = RfDom.Text(ctl, "", "rf-stepper__value rf-t-data rf-t-data--48");
            _plus = new RfIconButton("plus", true, repeat: true);
            ctl.Add(_plus);
            _minus.clicked += () => { if (_model.Decrement()) { _raw = _model.Value; Changed(); } };
            _plus.clicked += () => { if (_model.Increment()) { _raw = _model.Value; Changed(); } };
            Refresh();
        }

        public static string FormatValue(int v, RfValueFormat f) =>
            f == RfValueFormat.MinutesSeconds ? (v / 60) + ":" + (v % 60).ToString("00") : v.ToString();

        private void Rebuild()
        {
            bool auto = _model.Auto;
            _model = new UiValueStepper(_min, Math.Max(_min, _max), Math.Max(1, _step), _raw, auto, _raw);
            Refresh();
        }

        private void Changed()
        {
            UiFeedback.Play(UiCues.Select);
            Refresh();
            changed?.Invoke(_model);
        }

        private void Refresh()
        {
            _value.text = FormatValue(_model.Value, _format);
            _minus.Disabled = !_model.CanDecrement;
            _plus.Disabled = !_model.CanIncrement;
            RfDom.SetClass(this, "rf-stepper--auto", _model.Auto);
        }
    }
}
