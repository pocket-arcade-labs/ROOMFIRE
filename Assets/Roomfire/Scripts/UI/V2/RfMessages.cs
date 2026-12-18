using System;
using Roomfire.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI.V2
{
    /// <summary>Notice plate (action bar): info, base, hand, clearfloor or REC icon plus two body lines in ink.</summary>
    [UxmlElement]
    public partial class RfNoticePlate : VisualElement
    {
        private readonly RfIcon _icon;
        private readonly Label _text;

        [UxmlAttribute("icon")] public string IconName { get => _icon.Icon; set => _icon.Icon = value; }
        [UxmlAttribute("text")] public string Text { get => _text.text; set => _text.text = value ?? ""; }

        public RfNoticePlate()
        {
            AddToClassList("rf-notice");
            _icon = RfDom.Icon(this, "info", 40);
            _text = RfDom.Text(this, "", "rf-notice__text rf-t-body rf-t-body--ink");
        }
    }

    /// <summary>
    /// Toast host: a 96-tall plate at top centre under the top band, driven by Roomfire.Core.UiToastQueue
    /// (2.5 s + 60 ms per character, at most 6 s; same-type toasts coalesce: "DANA and 2 others joined").
    /// It never covers the primary.
    /// </summary>
    [UxmlElement]
    public partial class RfToastHost : VisualElement
    {
        private readonly VisualElement _toast;
        private readonly RfIcon _icon;
        private readonly Label _title, _detail;
        private int _generation;

        public UiToastQueue Queue { get; } = new UiToastQueue();
        public Func<double> Clock { get; set; } = () => Time.realtimeSinceStartupAsDouble;

        /// <summary>Gallery only: shows a fixed toast with this text.</summary>
        [UxmlAttribute("preview-text")] public string PreviewText { get => _title.text; set { if (!string.IsNullOrEmpty(value)) Fill(value, _detail.text, false, true); } }
        [UxmlAttribute("preview-detail")] public string PreviewDetail { get => _detail.text; set { if (!string.IsNullOrEmpty(value)) Fill(_title.text, value, false, true); } }

        public RfToastHost()
        {
            AddToClassList("rf-toasts");
            pickingMode = PickingMode.Ignore;
            _toast = RfDom.El(this, "rf-toast");
            _icon = RfDom.Icon(_toast, "info", 40, "rf-toast__icon");
            var text = RfDom.El(_toast, "rf-toast__text");
            _title = RfDom.Text(text, "", "rf-toast__title rf-t-label");
            _detail = RfDom.Text(text, "", "rf-toast__detail rf-t-body");
            RfDom.Show(_toast, false);
            _toast.RegisterCallback<ClickEvent>(_ => Queue.Dismiss(Clock()));
            Queue.Changed += OnChanged;
            schedule.Execute(() => Queue.Tick(Clock())).Every(100);
        }

        public UiToast Post(UiToastKind kind, string subject = null, string detail = null) => Queue.Post(kind, Clock(), subject, detail);

        private void Fill(string title, string detail, bool warn, bool show)
        {
            _title.text = UiText.Caps(title ?? "");
            _detail.text = detail ?? "";
            RfDom.Show(_detail, !string.IsNullOrEmpty(detail));
            _icon.Icon = warn ? "warn" : "info";
            RfDom.SetClass(_toast, "rf-toast--warn", warn);
            if (show) RfDom.Show(_toast, true);
        }

        private void OnChanged(UiToastChange change, UiToast toast)
        {
            int g = ++_generation;
            switch (change)
            {
                case UiToastChange.Shown:
                    Fill(toast.Text, toast.Detail, toast.Kind.IsWarning, true);
                    _toast.AddToClassList("rf-toast--from");
                    _toast.schedule.Execute(() => { if (g == _generation) _toast.RemoveFromClassList("rf-toast--from"); }).ExecuteLater(16);
                    UiFeedback.Play(UiCues.ToastIn);
                    break;
                case UiToastChange.Updated:
                    Fill(toast.Text, toast.Detail, toast.Kind.IsWarning, true);
                    break;
                case UiToastChange.Hidden:
                    _toast.AddToClassList("rf-toast--from");
                    _toast.schedule.Execute(() => { if (g == _generation) RfDom.Show(_toast, false); })
                        .ExecuteLater(UiMotionSpec.FallbackAfter(160));
                    break;
            }
        }
    }

    public enum RfActionKind { Primary, Secondary, Tertiary, Destructive }

    /// <summary>
    /// Dialog: 760 wide on the focus scrim, title 48, body 32. CANCEL is tertiary on the left, the
    /// action on the right. Only for irreversible actions; the destructive action is a secondary with
    /// the warn icon, never a danger fill.
    /// </summary>
    [UxmlElement]
    public partial class RfDialog : VisualElement
    {
        private readonly VisualElement _card;
        private readonly Label _title, _body;
        private readonly RfButton _cancel, _action;
        private RfActionKind _kind = RfActionKind.Destructive;
        public event Action confirmed;
        public event Action cancelled;

        [UxmlAttribute("title")] public string Title { get => _title.text; set => _title.text = UiText.Caps(value); }
        [UxmlAttribute("body")] public string Body { get => _body.text; set => _body.text = value ?? ""; }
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
            AddToClassList("rf-dialog-layer");
            _card = RfDom.El(this, "rf-dialog");
            _title = RfDom.Text(_card, "", "rf-dialog__title rf-t-title");
            _body = RfDom.Text(_card, "", "rf-dialog__body rf-t-body");
            var actions = RfDom.El(_card, "rf-dialog__actions");
            _cancel = new RfButton(RfStrings.Get("common.cancel"), RfButtonVariant.Tertiary);
            actions.Add(_cancel);
            RfDom.El(actions, "rf-dialog__spacer");
            _action = new RfButton(RfStrings.Get("common.confirm"), RfButtonVariant.Secondary);
            actions.Add(_action);
            _cancel.clicked += () => cancelled?.Invoke();
            _action.clicked += () => confirmed?.Invoke();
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
        [UxmlAttribute("title")] public string Title { get => _title.text; set => _title.text = UiText.Caps(value); }
        [UxmlAttribute("body")] public string Body { get => _body.text; set => _body.text = value ?? ""; }
        [UxmlAttribute("action")] public string Action { get => _action.Text; set => _action.Text = value; }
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
            _icon = RfDom.Icon(hd, null, 48);
            _kind = RfDom.Text(hd, "", "rf-ecard__kind rf-t-eyebrow");
            _title = RfDom.Text(this, "", "rf-ecard__title rf-t-ctitle");
            _body = RfDom.Text(this, "", "rf-ecard__body rf-t-body");
            var actions = RfDom.El(this, "rf-ecard__actions");
            _action = new RfButton("OK", RfButtonVariant.Primary) { Inline = true };
            actions.Add(_action);
            _action.clicked += () => clicked?.Invoke();
            _progress = RfDom.El(this, "rf-ecard__progress");
            Progress = -1f;
        }
    }
}
