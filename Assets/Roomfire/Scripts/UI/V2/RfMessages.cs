using System;
using Roomfire.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI.V2
{
    /// <summary>
    /// Notice plate (action bar): info, base, hand, clearfloor or REC icon plus two body lines in ink.
    /// With a label it leads with a 32/700 caps line (join: "KEEP STILL" over "Hold the phone on the
    /// marker"); compact is the 80-tall instruction plate with a 32 icon. With a second line
    /// (<see cref="Text2"/>), each line carries its own icon (lobby_v2: the REC dot beside "5 of 6 phones
    /// record", the face-blur glyph beside "1 face blurred"), so it is clear which mark goes with which line.
    /// </summary>
    [UxmlElement]
    public partial class RfNoticePlate : VisualElement
    {
        private readonly RfIcon _icon, _icon1, _icon2;
        private readonly Label _label, _text, _line1, _line2;
        private readonly VisualElement _col, _lines;
        private bool _compact;
        private string _text2, _icon2Name;

        /// <summary>A second line with its own icon (<see cref="Icon2"/>); the first line then takes <see cref="IconName"/>.</summary>
        [UxmlAttribute("text2")] public string Text2 { get => _text2; set { _text2 = value; RefreshLines(); } }
        [UxmlAttribute("icon2")] public string Icon2 { get => _icon2Name; set { _icon2Name = value; RefreshLines(); } }

        private void RefreshLines()
        {
            bool two = !string.IsNullOrEmpty(_text2);
            RfDom.Show(_lines, two);
            RfDom.Show(_icon, !two);
            RfDom.Show(_col, !two);
            RfDom.SetClass(this, "rf-notice--lines", two);
            if (!two) return;
            _icon1.Icon = _icon.Icon;
            RfDom.SetClass(_icon1, "rf-notice__icon--rec", _icon.Icon == "rec");
            _line1.text = _text.text;
            _icon2.Icon = _icon2Name;
            RfDom.SetClass(_icon2, "rf-notice__icon--rec", _icon2Name == "rec");
            _line2.text = UiText.Keep(_text2);
        }

        /// <summary>info, base, hand, clearfloor, or rec (the red REC dot, the one danger fill).</summary>
        [UxmlAttribute("icon")] public string IconName { get => _icon.Icon; set { _icon.Icon = value; RfDom.SetClass(_icon, "rf-notice__icon--rec", value == "rec"); RefreshLines(); } }
        [UxmlAttribute("label")] public string Label { get => _label.text; set { _label.text = UiText.Caps(value); RfDom.Show(_label, !string.IsNullOrEmpty(value)); } }
        [UxmlAttribute("text")] public string Text { get => _text.text; set { _text.text = UiText.Keep(value ?? ""); RfDom.Show(_text, !string.IsNullOrEmpty(value)); RefreshLines(); } }
        [UxmlAttribute("compact")]
        public bool Compact
        {
            get => _compact;
            set
            {
                _compact = value;
                RfDom.SetClass(this, "rf-notice--compact", value);
                RfDom.SetClass(_icon, "rf-ic-40", !value);
                RfDom.SetClass(_icon, "rf-ic-32", value);
            }
        }

        public RfNoticePlate()
        {
            AddToClassList("rf-notice");
            _icon = RfDom.Icon(this, "info", 0, "rf-notice__icon rf-ic-40");
            var col = RfDom.El(this, "rf-notice__col");
            _col = col;
            _label = RfDom.Text(col, "", "rf-notice__label rf-t-label");
            _text = RfDom.Text(col, "", "rf-notice__text rf-t-body rf-t-body--ink");
            _lines = RfDom.El(this, "rf-notice__lines");
            var r1 = RfDom.El(_lines, "rf-notice__line");
            _icon1 = RfDom.Icon(r1, null, 0, "rf-notice__lineicon rf-ic-32");
            _line1 = RfDom.Text(r1, "", "rf-notice__text rf-t-body rf-t-body--ink");
            var r2 = RfDom.El(_lines, "rf-notice__line");
            _icon2 = RfDom.Icon(r2, null, 0, "rf-notice__lineicon rf-ic-32");
            _line2 = RfDom.Text(r2, "", "rf-notice__text rf-t-body rf-t-body--ink");
            Label = null;
            RefreshLines();
        }
    }

    /// <summary>
    /// Toast host: a 96-tall plate at top centre under the top band, driven by Roomfire.Core.UiToastQueue
    /// (2.5 s + 60 ms per character, at most 6 s; merges at most 8 s in all; same-type toasts coalesce:
    /// "DANA and 2 others joined"). Toasts are read, not touched: they take no presses, so a tap meant for
    /// the screen under one is never eaten. Info toasts are silent; warnings play toast.warn once. A
    /// toast that replaces another waits for the first to leave (exit, then enter). The clock only runs
    /// while the queue has work.
    /// </summary>
    [UxmlElement]
    public partial class RfToastHost : VisualElement
    {
        private readonly VisualElement _toast, _text;
        private readonly RfIcon _icon;
        private readonly Label _title, _detail;
        private IVisualElementScheduledItem _tick;
        private int _generation;
        private bool _leaving;

        public UiToastQueue Queue { get; } = new UiToastQueue();
        public Func<double> Clock { get; set; } = () => Time.realtimeSinceStartupAsDouble;

        /// <summary>Gallery only: shows a fixed toast with this text.</summary>
        [UxmlAttribute("preview-text")] public string PreviewText { get => _title.text; set { if (!string.IsNullOrEmpty(value)) Fill(value, _detail.text, _toast.ClassListContains("rf-toast--warn"), true); } }
        [UxmlAttribute("preview-detail")] public string PreviewDetail { get => _detail.text; set { if (!string.IsNullOrEmpty(value)) Fill(_title.text, value, _toast.ClassListContains("rf-toast--warn"), true); } }
        [UxmlAttribute("preview-warn")] public bool PreviewWarn { get => _toast.ClassListContains("rf-toast--warn"); set => Fill(_title.text, _detail.text, value, _title.text.Length > 0); }

        public RfToastHost()
        {
            AddToClassList("rf-toasts");
            pickingMode = PickingMode.Ignore;
            _toast = RfDom.El(this, "rf-toast");
            _toast.pickingMode = PickingMode.Ignore;
            _icon = RfDom.Icon(_toast, "info", 0, "rf-toast__icon rf-ic-40");
            var text = RfDom.El(_toast, "rf-toast__text");
            text.pickingMode = PickingMode.Ignore;
            _text = text;
            _title = RfDom.Text(text, "", "rf-toast__title rf-t-label");
            _detail = RfDom.Text(text, "", "rf-toast__detail rf-t-body");
            RfDom.Show(_toast, false);
            Queue.Changed += OnChanged;
            RegisterCallback<DetachFromPanelEvent>(_ => { _tick?.Pause(); _tick = null; });
            // Re-attached (the shell's tree moved, or came back after the match HUD): the clock runs again,
            // so a toast that was up keeps its time instead of staying on screen.
            RegisterCallback<AttachToPanelEvent>(_ => Run());
        }

        /// <summary>
        /// Posts a toast. A name subject (joined, left) is cleaned, capitalised and isolated here
        /// (UiText.Name), so "מאיה joined" keeps its order whoever calls.
        /// </summary>
        public UiToast Post(UiToastKind kind, string subject = null, string detail = null)
        {
            if (kind != null && kind.SubjectsAreNames && !string.IsNullOrEmpty(subject)) subject = UiText.Name(UiText.CleanName(subject));
            var t = Queue.Post(kind, Clock(), subject, detail);
            Run();
            return t;
        }

        private void Run()
        {
            if (!Queue.IsBusy || panel == null) return;
            if (_tick == null) _tick = schedule.Execute(Tick).Every(100);
            else _tick.Resume();
        }

        private void Tick()
        {
            Queue.Tick(Clock());
            if (!Queue.IsBusy) _tick?.Pause();
        }

        private void Fill(string title, string detail, bool warn, bool show)
        {
            _title.text = UiText.Keep(UiText.Caps(title ?? ""));
            _detail.text = UiText.Keep(detail ?? "");
            RfDom.Show(_detail, !string.IsNullOrEmpty(detail));
            _icon.Icon = warn ? "warn" : "info";
            RfDom.SetClass(_toast, "rf-toast--warn", warn);
            if (show) RfDom.Show(_toast, true);
        }

        private void Enter(UiToast toast, int g)
        {
            _leaving = false;
            Fill(toast.Text, toast.Detail, toast.IsWarning, true);
            _toast.RemoveFromClassList("rf-toast--leave");
            _toast.AddToClassList("rf-toast--from");
            // Two ticks: the from state must be resolved once before it is removed, or nothing travels. The
            // cue plays on that tick, with the move it belongs to, not two ticks ahead of it.
            string cue = toast.IsWarning ? UiCues.ToastWarn : UiCues.ToastIn;
            RfMotion.OnStartTick(_toast, () =>
            {
                if (g != _generation) return;
                _toast.RemoveFromClassList("rf-toast--from");
                UiFeedback.Play(cue);
            });
        }

        private void OnChanged(UiToastChange change, UiToast toast)
        {
            int g = ++_generation;
            // The inline display, not resolvedStyle: two posts in one frame must see the first as shown.
            bool visible = RfDom.Shown(_toast) && !_leaving;
            switch (change)
            {
                case UiToastChange.Shown:
                    if (visible && panel != null)
                    {
                        // Exit, then enter: the next toast never swaps text under a toast on screen.
                        _leaving = true;
                        _toast.AddToClassList("rf-toast--leave");
                        _toast.schedule.Execute(() => { if (g == _generation) Enter(toast, g); })
                            .ExecuteLater(UiMotionSpec.FallbackAfter(UiMotionSpec.ToastOut));
                    }
                    else Enter(toast, g);
                    break;
                case UiToastChange.Updated:
                    // A merge ("DANA and 2 others joined") crossfades the words; the plate's width follows at
                    // once (a width tween would re-layout every frame).
                    if (visible && panel != null) RfMotion.Crossfade(_text, () => Fill(toast.Text, toast.Detail, toast.IsWarning, true));
                    else Fill(toast.Text, toast.Detail, toast.IsWarning, true);
                    break;
                case UiToastChange.Hidden:
                    _leaving = true;
                    _toast.AddToClassList("rf-toast--leave");
                    _toast.schedule.Execute(() => { if (g == _generation) { RfDom.Show(_toast, false); _leaving = false; } })
                        .ExecuteLater(UiMotionSpec.FallbackAfter(UiMotionSpec.ToastOut));
                    break;
            }
            Run();
        }
    }

    public enum RfActionKind { Primary, Secondary, Tertiary, Destructive }

    /// <summary>
    /// Dialog: 760 wide on the focus scrim, title 48, body 32. CANCEL is tertiary on the left, the
    /// action on the right. For irreversible actions, and for a mode that could not open (RfMenu.SayNoAr); the
    /// destructive action is a secondary with the warn icon, never a danger fill.
    /// </summary>
    [UxmlElement]
    public partial class RfDialog : VisualElement
    {
        private readonly VisualElement _card;
        private readonly Label _title, _body;
        private readonly RfButton _cancel, _action;
        private RfActionKind _kind = RfActionKind.Destructive;
        public event Action confirmed;
        /// <summary>
        /// The dialog was turned down: its CANCEL, or system back. Both run this once, and both close the
        /// dialog (unless <see cref="CloseOnCancel"/> is off), so back and CANCEL always agree.
        /// </summary>
        public event Action cancelled;
        /// <summary>System back while this dialog is on top and opened with UiBackPolicy.Ask; without a handler back is CANCEL.</summary>
        public event Action backRequested;
        /// <summary>CANCEL closes the dialog after <see cref="cancelled"/> runs (default on).</summary>
        public bool CloseOnCancel { get; set; } = true;
        /// <summary>
        /// The action closes the dialog after <see cref="confirmed"/> runs. Off by default: an action that
        /// navigates closes it anyway (overlays follow the stack), and one that waits on the network keeps it
        /// up while its button shows loading; turn it on for an action that is done at once.
        /// </summary>
        public bool CloseOnConfirm { get; set; }
        /// <summary>Set by the shell that shows it: closes this dialog's overlay.</summary>
        internal Action Close;

        /// <summary>What a tap on CANCEL does: <see cref="cancelled"/>, then closes.</summary>
        public void Decline()
        {
            cancelled?.Invoke();
            if (CloseOnCancel) Close?.Invoke();
        }

        internal void RequestBack()
        {
            if (backRequested != null) backRequested();
            else Decline();
        }

        // Back on a UiBackPolicy.Pop dialog: the stack already closed it; the CANCEL handler still runs.
        internal void NotifyClosedByBack() => cancelled?.Invoke();

        [UxmlAttribute("title")] public string Title { get => _title.text; set => _title.text = UiText.Keep(UiText.Caps(value)); }
        [UxmlAttribute("body")] public string Body { get => _body.text; set => _body.text = UiText.Keep(value ?? ""); }
        [UxmlAttribute("action")] public string Action { get => _action.Text; set => _action.Text = value; }
        [UxmlAttribute("cancel")] public string Cancel { get => _cancel.Text; set => _cancel.Text = value; }
        [UxmlAttribute("action-kind")]
        public RfActionKind ActionKind
        {
            get => _kind;
            set
            {
                _kind = value;
                _action.Variant = value == RfActionKind.Primary ? RfButtonVariant.Primary : RfButtonVariant.Secondary;
                _action.Destructive = value == RfActionKind.Destructive;
            }
        }
        public VisualElement Card => _card;

        public RfDialog()
        {
            // The layer is the focus scrim over the screen and its chrome (rf-overlay--on, added by the
            // shell as the card starts to move); only the card moves, and the layer's opacity never does.
            AddToClassList("rf-dialog-layer");
            focusable = true;
            _card = RfDom.El(this, "rf-dialog");
            _title = RfDom.Text(_card, "", "rf-dialog__title rf-t-title");
            _body = RfDom.Text(_card, "", "rf-dialog__body rf-t-body");
            var actions = RfDom.El(_card, "rf-dialog__actions");
            _cancel = new RfButton(RfStrings.Get("common.cancel"), RfButtonVariant.Tertiary);
            actions.Add(_cancel);
            RfDom.El(actions, "rf-dialog__spacer");
            _action = new RfButton(RfStrings.Get("common.confirm"), RfButtonVariant.Secondary);
            actions.Add(_action);
            _cancel.clicked += Decline;
            _action.clicked += () =>
            {
                confirmed?.Invoke();
                if (CloseOnConfirm) Close?.Invoke();
            };
            ActionKind = RfActionKind.Destructive;
        }
    }

    /// <summary>
    /// Error card: icon 48 and its kind (FULL SCREEN, SHEET, BANNER, EMPTY, TOAST), title 40 saying what
    /// happened, 32 body saying what to do, one action. An optional accent bar shows a countdown.
    /// </summary>
    [UxmlElement]
    public partial class RfErrorCard : VisualElement
    {
        private readonly RfIcon _icon;
        private readonly Label _kind, _title, _body;
        private readonly RfButton _action;
        private readonly VisualElement _progress;
        private RfActionKind _actionKind = RfActionKind.Primary;
        public event Action clicked;

        [UxmlAttribute("icon")] public string IconName { get => _icon.Icon; set => _icon.Icon = value; }
        [UxmlAttribute("kind")] public string Kind { get => _kind.text; set => _kind.text = UiText.Caps(value); }
        /// <summary>The title; "{0}" in it is <see cref="TitleName"/>, clipped to 10 letters (UiText.ClipName).</summary>
        [UxmlAttribute("title")] public string Title { get => _titleText; set { _titleText = value ?? ""; RefreshTitle(); } }
        /// <summary>A player name for the title's "{0}" ("{0}'s phone left"): never broken across lines, clipped instead.</summary>
        [UxmlAttribute("title-name")] public string TitleName { get => _titleName; set { _titleName = value; RefreshTitle(); } }
        private string _titleText = "", _titleName;
        [UxmlAttribute("body")] public string Body { get => _body.text; set => _body.text = UiText.Keep(value ?? ""); }
        [UxmlAttribute("action")] public string Action { get => _action.Text; set => _action.Text = value; }

        private int _nameBudget = UiText.TitleNameBudget;

        private void RefreshTitle()
        {
            string t = UiText.Keep(UiText.Caps(_titleText)); // typeset before the name goes in: the name is never joined
            if (_titleName != null && t.Contains("{0}")) t = t.Replace("{0}", UiText.ClipName(_titleName, _nameBudget));
            _title.text = t;
            FitTitle();
        }

        /// <summary>The fewest letters a clipped name in a title keeps, however narrow the card.</summary>
        public const int MinTitleName = 3;

        /// <summary>
        /// The name's word in the title ("BARTHOLOME…'S") must fit the title's line: a word wider than the
        /// line is broken inside it at LARGE and LARGEST. So the name keeps the most letters, up to 10, for
        /// which its word fits, measured as laid out; never fewer than 3.
        /// </summary>
        private void FitTitle()
        {
            if (_titleName == null || _title.panel == null) return;
            string caps = UiText.Keep(UiText.Caps(_titleText)); // a no-break space joins the name's word to the next
            int at = caps.IndexOf("{0}", StringComparison.Ordinal);
            if (at < 0) return;
            float line = _title.contentRect.width;
            if (line <= 0f || float.IsNaN(line)) return;
            int start = caps.LastIndexOf(' ', Math.Max(0, at - 1)) + 1;
            if (at == 0) start = 0;
            int end = caps.IndexOf(' ', at + 3);
            string before = caps.Substring(start, at - start);
            string after = end < 0 ? caps.Substring(at + 3) : caps.Substring(at + 3, end - at - 3);
            int budget = UiText.TitleNameBudget;
            for (; budget > MinTitleName; budget--)
            {
                string word = before + UiText.ClipName(_titleName, budget) + after;
                if (_title.MeasureTextSize(word, 0f, MeasureMode.Undefined, 0f, MeasureMode.Undefined).x <= line + 0.5f) break;
            }
            if (budget == _nameBudget) return;
            _nameBudget = budget;
            RefreshTitle();
        }

        [UxmlAttribute("action-kind")]
        public RfActionKind ActionKind
        {
            get => _actionKind;
            set
            {
                _actionKind = value;
                _action.Variant = value == RfActionKind.Primary ? RfButtonVariant.Primary
                    : value == RfActionKind.Tertiary ? RfButtonVariant.Tertiary : RfButtonVariant.Secondary;
                _action.AlignStart = value == RfActionKind.Tertiary;
            }
        }
        /// <summary>0 to 1 shows the accent countdown bar at the top; below 0 hides it.</summary>
        [UxmlAttribute("progress")]
        public float Progress
        {
            get => _progress.resolvedStyle.scale.value.x;
            set
            {
                RfDom.Show(_progress, value >= 0f);
                _progress.style.scale = new Scale(new Vector3(Mathf.Clamp01(value), 1f, 1f));
            }
        }

        public RfErrorCard()
        {
            AddToClassList("rf-ecard");
            var hd = RfDom.El(this, "rf-ecard__hd");
            _icon = RfDom.Icon(hd, null, 48, "rf-ecard__icon");
            _kind = RfDom.Text(hd, "", "rf-ecard__kind rf-t-eyebrow");
            _title = RfDom.Text(this, "", "rf-ecard__title rf-t-ctitle");
            _title.RegisterCallback<GeometryChangedEvent>(_ => FitTitle());
            _body = RfDom.Text(this, "", "rf-ecard__body rf-t-body");
            var actions = RfDom.El(this, "rf-ecard__actions");
            _action = new RfButton(RfStrings.Get("common.try_again"), RfButtonVariant.Primary) { Inline = true };
            actions.Add(_action);
            _action.clicked += () => clicked?.Invoke();
            _progress = RfDom.El(this, "rf-ecard__progress");
            Progress = -1f;
        }
    }
}
