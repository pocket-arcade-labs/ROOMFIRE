using System;
using Roomfire.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI.V2
{
    /// <summary>
    /// Press handling shared by the v2 controls (spec 4 and 3R).
    /// <list type="bullet">
    /// <item>Press feedback starts on PointerDown: the rf-is-pressed class (70 ms in, 120 ms out and the
    /// .97 scale on every .rf-pressable up to 480 wide, in USS) and the down cue. Inside a ScrollView both
    /// wait 80 ms; a quicker tap still flashes them for 70 ms.</item>
    /// <item>Look and action agree: the action runs on release within the control plus 24 units of slop
    /// (Clickable inside, RfPress in the slop), with an optional long-press repeat; sliding past the
    /// slop, or a scroll view taking the pointer, cancels both.</item>
    /// <item>A press that starts blocked (disabled, loading) answers once, on release, with the reject
    /// cue (UiCueGate keeps repeats inside 1.5 s silent) and the control's reason hook, and never
    /// commits, even if the control was enabled before the finger lifted. A hold that started enabled
    /// and reaches a limit never rejects.</item>
    /// <item>A press commits only the action it began on: the control's <see cref="Identity"/> (a
    /// button's label and icon) is stamped at PointerDown, and a release on a different action (SHOW
    /// SYNC CODE turned into START MATCH under the finger) does nothing.</item>
    /// <item>The click cue (select, back) is the control's own, played only when something changed.</item>
    /// </list>
    /// </summary>
    internal sealed class RfPress
    {
        public const string PressedClass = "rf-is-pressed";
        /// <summary>A press survives the finger sliding this far outside the control (and its hit box).</summary>
        public const float Slop = 24f;

        private readonly VisualElement _e;
        private readonly Func<bool> _blocked;
        private readonly Action _onClick;
        private readonly Func<string> _downCue;
        private bool _down, _shown, _blockedAtDown, _repeated, _cancelled, _clickedThisPress, _releasing, _sawDown;
        private string _identityAtDown;
        private RfFinger _finger;
        private IVisualElementScheduledItem _delayed, _flash;

        /// <summary>Called when a blocked control is tapped (a disabled button's reason; see RfButton.Rejected).</summary>
        public Action Rejected;
        /// <summary>The cue a blocked tap plays: ui.reject by default; null for none (a loading button).</summary>
        public Func<string> RejectCue;
        /// <summary>What the control does now (a button: label and icon). A release on another action never commits.</summary>
        public Func<string> Identity;
        /// <summary>True while the control takes no press at all (no look, no cue, no action): the primary after its action changed.</summary>
        public Func<bool> Inert;

        private RfPress(VisualElement e, Func<bool> blocked, Action onClick, Func<string> downCue)
        {
            _e = e;
            _blocked = blocked;
            _onClick = onClick;
            _downCue = downCue;
        }

        /// <summary>
        /// Wires press feedback and the click (spec 4: press 70 ms to s2 and .97, release 120 ms).
        /// <paramref name="downCue"/> plays on press (null: ui.press; return null from it for none). With
        /// an interval, a long press repeats (stepper: 450 ms, then 110 ms).
        /// <list type="bullet">
        /// <item>The press, its look and its click are one decision: sliding out past the control plus
        /// <see cref="Slop"/>, or a scroll view taking the pointer, cancels all three; a release inside
        /// the slop still clicks.</item>
        /// <item>In a scroll view the pressed look waits 80 ms (a scroll is not a press); a tap quicker
        /// than that still flashes the pressed look for 70 ms and plays its cue.</item>
        /// <item>Nothing happens under an inert ancestor (the shell's input lock, a screen leaving).</item>
        /// </list>
        /// </summary>
        public static RfPress Attach(VisualElement e, Func<bool> blocked, Action onClick, Func<string> downCue = null, long delay = 0, long interval = 0)
        {
            var p = new RfPress(e, blocked, onClick, downCue);
            e.focusable = true;
            e.AddToClassList("rf-pressable");
            e.AddManipulator(interval > 0 ? new Clickable(p.Click, delay, interval) : new Clickable(p.Click));
            e.RegisterCallback<PointerDownEvent>(p.OnDown, TrickleDown.TrickleDown);
            e.RegisterCallback<PointerMoveEvent>(p.OnMove, TrickleDown.TrickleDown);
            e.RegisterCallback<PointerUpEvent>(p.OnUp, TrickleDown.TrickleDown);
            e.RegisterCallback<PointerUpEvent>(p.AfterUp);
            e.RegisterCallback<PointerCancelEvent>(_ => p.Cancel());
            // A scroll view taking the pointer mid-press cancels it; the Clickable letting go on release does not.
            e.RegisterCallback<PointerCaptureOutEvent>(_ => { if (p._down && !p._releasing) p.Cancel(); });
            e.RegisterCallback<DetachFromPanelEvent>(_ => p.Cancel());
            e.RegisterCallback<GeometryChangedEvent>(_ =>
                RfDom.SetClass(e, "rf-press-scale", e.layout.width <= UiMotionSpec.PressScaleMaxWidth));
            return p;
        }

        /// <summary>
        /// Disabled with a reason, the RfButton pattern for any control: a tap on it plays the reject cue
        /// once and toasts <paramref name="reason"/> through the shell the control is in.
        /// </summary>
        public void ExplainWhenDisabled(Func<bool> disabled, Func<string> reason)
        {
            RejectCue = () => disabled() ? UiCues.Reject : null;
            Rejected = () =>
            {
                if (!disabled()) return;
                string why = reason?.Invoke();
                if (!string.IsNullOrEmpty(why)) RfShell.Of(_e)?.ShowReason(why);
            };
        }

        private void OnDown(PointerDownEvent evt)
        {
            if (evt.button != 0) return;
            if (_finger.IsSame(evt.pointerId)) { evt.StopImmediatePropagation(); return; }
            if (RfMotion.IsInertWithin(_e) || (Inert != null && Inert())) { evt.StopImmediatePropagation(); _sawDown = false; return; }
            _flash?.Pause();
            _flash = null;
            Unpress();
            _down = true;
            _releasing = false;
            _repeated = false;
            _cancelled = false;
            _clickedThisPress = false;
            _sawDown = true;
            _identityAtDown = Identity?.Invoke();
            _blockedAtDown = _blocked != null && _blocked();
            if (_blockedAtDown) return;
            bool inScroll = _e.GetFirstAncestorOfType<ScrollView>() != null;
            _delayed?.Pause();
            if (inScroll && _e.panel != null)
                _delayed = _e.schedule.Execute(() => ShowPressed(true)).StartingIn(UiMotionSpec.ScrollPressDelay);
            else ShowPressed(true);
        }

        private void ShowPressed(bool cue)
        {
            _delayed = null;
            if (_shown) return;
            _shown = true;
            _e.AddToClassList(PressedClass);
            if (!cue) return;
            string c = _downCue != null ? _downCue() : UiCues.Press;
            if (c != null) UiFeedback.Play(c);
        }

        private void Unpress()
        {
            if (!_shown) return;
            _shown = false;
            _e.RemoveFromClassList(PressedClass);
        }

        // The control's own box grown by its hit children (inline buttons, seats), then by the slop.
        private bool InReach(Vector2 world)
        {
            var r = _e.worldBound;
            // Indexed: this runs on every PointerMove while a finger is down, and an enumerator would allocate.
            for (int k = 0; k < _e.hierarchy.childCount; k++)
            {
                var child = _e.hierarchy[k];
                if (child.pickingMode == PickingMode.Position && child.resolvedStyle.display != DisplayStyle.None)
                {
                    var c = child.worldBound;
                    r = Rect.MinMaxRect(Mathf.Min(r.xMin, c.xMin), Mathf.Min(r.yMin, c.yMin), Mathf.Max(r.xMax, c.xMax), Mathf.Max(r.yMax, c.yMax));
                }
            }
            return world.x >= r.xMin - Slop && world.x <= r.xMax + Slop && world.y >= r.yMin - Slop && world.y <= r.yMax + Slop;
        }

        private void OnMove(PointerMoveEvent evt)
        {
            if (!_down || _cancelled) return;
            if (!InReach(evt.position)) Cancel();
        }

        private void OnUp(PointerUpEvent evt)
        {
            if (!_down || evt.button != 0) return;
            _releasing = true;
            if (!_cancelled && !_blockedAtDown && !_shown)
            {
                // A tap quicker than the scroll delay: the look and the cue it would have had, for 70 ms.
                _delayed?.Pause();
                ShowPressed(true);
                _flash = _e.schedule.Execute(Unpress).StartingIn(UiMotionSpec.Press);
            }
            else
            {
                _delayed?.Pause();
                _delayed = null;
                Unpress();
            }
        }

        // After the Clickable had its turn: a release outside the hit box but inside the slop clicks too.
        private void AfterUp(PointerUpEvent evt)
        {
            if (!_down || evt.button != 0) return;
            _down = false;
            _releasing = false;
            if (!_cancelled && !_clickedThisPress && InReach(evt.position) && !InHitBox(evt.position)) Click();
            _sawDown = false;
        }

        private bool InHitBox(Vector2 world)
        {
            var under = _e.panel?.Pick(world);
            return under != null && (under == _e || _e.Contains(under));
        }

        private void Cancel()
        {
            _cancelled = true;
            _down = false;
            _delayed?.Pause();
            _delayed = null;
            Unpress();
        }

        private void Click()
        {
            if (_cancelled || RfMotion.IsInertWithin(_e) || (Inert != null && Inert())) return;
            _clickedThisPress = true;
            bool repeat = _repeated;
            _repeated = true;
            bool blockedNow = _blocked != null && _blocked();
            // A press that began blocked never commits: the player was reading why, not asking for it.
            if (_sawDown && _blockedAtDown)
            {
                // Once per press: the reason, if it is still blocked.
                if (blockedNow && !repeat)
                {
                    string cue = RejectCue != null ? RejectCue() : UiCues.Reject;
                    if (cue != null) UiFeedback.PlayFrom(cue, _e); // per control: a second control still answers
                    Rejected?.Invoke();
                }
                return;
            }
            // A held stepper that reaches its limit just stops.
            if (blockedNow) return;
            // The action changed under the finger: the press was for the old one.
            if (_sawDown && Identity != null && Identity() != _identityAtDown) return;
            _onClick?.Invoke();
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

        /// <summary>
        /// Four corners start 24 outside rest and travel in over 160 ms, ease-out-back, by translate only.
        /// They are hidden until the travel starts (the from state is never seen standing still), and the
        /// snap's cue lands at contact, 60 ms into the travel (UiCues.ContactMs), not when it was asked
        /// for. <paramref name="cue"/> is the moment's own cue (qr.found, origin.locked, level.up), or the
        /// plain bracket snap. Under reduce motion the corners fade in over 120 ms and the cue plays as
        /// the fade starts.
        /// </summary>
        public void Snap(string cue = UiCues.BracketSnap)
        {
            if (panel == null) { UiFeedback.Play(cue); return; }
            if (RfTheme.ReduceMotion(this)) { RfMotion.Show(this, RfMove.Fade, started: () => UiFeedback.Play(cue)); return; }
            AddToClassList("rf-br--from");
            RfMotion.OnStartTick(this, () =>
            {
                RemoveFromClassList("rf-br--from");
                int contact = UiCues.ContactMs(cue);
                if (contact <= 0) UiFeedback.Play(cue);
                else schedule.Execute(() => UiFeedback.Play(cue)).ExecuteLater(contact);
            });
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
        private string _subShort;
        private bool _subOneLine, _usingShort;
        private double _disarmedUntil;
        private string _iconName;
        private string _disabledReason;
        private RfButtonVariant _variant = RfButtonVariant.Secondary;
        private bool _inline, _disabled, _loading, _destructive, _alignStart, _pressed;
        private float _progress = -1f;
        private readonly RfPress _press;

        public event Action clicked;
        /// <summary>Pressed while disabled; the reason has been shown.</summary>
        public event Action refused;

        [UxmlAttribute("text")] public string Text { get => _text; set { _text = value ?? ""; Refresh(); } }
        [UxmlAttribute("sub")] public string Sub { get => _subText; set { _subText = value ?? ""; Refresh(); } }
        /// <summary>
        /// The sub-line's short form, shown when the sub-line doesn't fit its one line ("Waiting for 2" for
        /// "Waiting for Christopher, Maximilian"). Only with <see cref="SubOneLine"/>.
        /// </summary>
        [UxmlAttribute("sub-short")] public string SubShort { get => _subShort; set { _subShort = value; Refresh(); } }
        /// <summary>
        /// The sub-line never wraps (the persistent primary: label plus one sub-line, so it never grows over
        /// the content). Too long, it takes <see cref="SubShort"/>, and only then ellipsises.
        /// </summary>
        [UxmlAttribute("sub-one-line")] public bool SubOneLine { get => _subOneLine; set { _subOneLine = value; RfDom.SetClass(this, "rf-btn--sub1", value); Refresh(); } }
        [UxmlAttribute("icon")] public string IconName { get => _iconName; set { _iconName = value; Refresh(); } }
        [UxmlAttribute("variant")] public RfButtonVariant Variant { get => _variant; set { _variant = value; Refresh(); } }
        [UxmlAttribute("inline")] public bool Inline { get => _inline; set { _inline = value; Refresh(); } }
        /// <summary>Disabled always says why: give <see cref="DisabledReason"/> (it shows as the sub-line).</summary>
        [UxmlAttribute("disabled")] public bool Disabled { get => _disabled; set { _disabled = value; Refresh(); } }
        /// <summary>Why it is disabled ("Needs 2 more synced"); shown as the sub-line and toasted on a tap.</summary>
        [UxmlAttribute("disabled-reason")] public string DisabledReason { get => _disabledReason; set { _disabledReason = value; Refresh(); } }
        [UxmlAttribute("loading")] public bool Loading { get => _loading; set { _loading = value; Refresh(); } }
        /// <summary>
        /// 0 to 1 shows the progress underline; below 0 hides it. On a secondary it is accent (spec 2.5);
        /// on the persistent primary (STARTS IN) it is drawn in on-accent ink, since accent on accent can't show.
        /// </summary>
        [UxmlAttribute("progress")] public float Progress { get => _progress; set { _progress = value; Refresh(); } }
        /// <summary>
        /// Time-driven progress (STARTS IN, scoreboard auto-advance): the underline follows each update with no
        /// easing, so it never lags; the owner updates it at 30 Hz or less from a linear clock.
        /// </summary>
        [UxmlAttribute("progress-live")] public bool ProgressLive { get => _progressLive; set { _progressLive = value; RfDom.SetClass(this, "rf-btn--live", value); } }
        private bool _progressLive;
        [UxmlAttribute("destructive")] public bool Destructive { get => _destructive; set { _destructive = value; Refresh(); } }
        [UxmlAttribute("align-start")] public bool AlignStart { get => _alignStart; set { _alignStart = value; Refresh(); } }
        /// <summary>The icon after the label (MODE · CHANGE ›, a list's chevron): it points where the tap goes.</summary>
        [UxmlAttribute("icon-end")] public bool IconEnd { get => _iconEnd; set { _iconEnd = value; RfDom.SetClass(this, "rf-btn--icon-end", value); } }
        private bool _iconEnd;
        /// <summary>Shows the pressed state without a touch (the component gallery).</summary>
        [UxmlAttribute("pressed")] public bool Pressed { get => _pressed; set { _pressed = value; Refresh(); } }

        public RfButton() : this(null) { }

        public RfButton(string text, RfButtonVariant variant = RfButtonVariant.Secondary, string icon = null)
        {
            AddToClassList("rf-btn");
            // A loading button that is attached later (or re-attached) starts its wait ladder then.
            RegisterCallback<AttachToPanelEvent>(_ => { if (_loading && _loadingTick == null) Refresh(); });
            RegisterCallback<DetachFromPanelEvent>(_ => { _loadingTick?.Pause(); _loadingTick = null; });
            var row = RfDom.El(this, "rf-btn__row");
            row.pickingMode = PickingMode.Ignore;
            _icon = RfDom.Icon(row, null, 0, "rf-btn__icon rf-ic-40");
            _label = RfDom.Text(row, "", "rf-btn__label rf-t-label");
            _sub = RfDom.Text(this, "", "rf-btn__sub rf-t-label");
            _text = text ?? "";
            _variant = variant;
            _iconName = icon;
            _press = RfPress.Attach(this, () => _disabled || _loading, () => clicked?.Invoke(),
                () => _variant == RfButtonVariant.Primary ? UiCues.PressPrimary : UiCues.Press);
            _press.Identity = () => _text + "\u001F" + _iconName;
            _press.Inert = () => _disarmedUntil > 0 && Time.realtimeSinceStartupAsDouble < _disarmedUntil;
            _sub.RegisterCallback<GeometryChangedEvent>(_ => FitSub());
            RegisterCallback<GeometryChangedEvent>(_ => FitLabel());
            // A blocked action explains itself (spec 3R): the reason goes to the toast host of the shell this
            // button is in (none in the gallery). A tap while loading is silent: it is not a mistake.
            _press.Rejected = () =>
            {
                string why = Reason;
                if (_disabled && !string.IsNullOrEmpty(why)) RfShell.Of(this)?.ShowReason(why);
                if (_disabled) refused?.Invoke();
            };
            _press.RejectCue = () => _disabled ? UiCues.Reject : null;
            RegisterCallback<AttachToPanelEvent>(_ => WarnIfNoReason());
            Refresh();
        }

        private string Reason => !string.IsNullOrEmpty(_disabledReason) ? _disabledReason : (_disabled ? _subText : null);

        /// <summary>Takes no press (no look, no cue, no action) for <paramref name="ms"/>: the primary after its action changed.</summary>
        public void Disarm(int ms) => _disarmedUntil = Time.realtimeSinceStartupAsDouble + ms / 1000.0;

        /// <summary>True while <see cref="Disarm"/> holds.</summary>
        public bool Disarmed => _disarmedUntil > 0 && Time.realtimeSinceStartupAsDouble < _disarmedUntil;

        // One sub-line: the full text when it fits the line, else the short form (measured, as drawn).
        private void FitSub()
        {
            if (!_subOneLine || string.IsNullOrEmpty(_subShort) || _sub.panel == null) return;
            string full = UiText.Keep(UiText.Caps(CurrentSub()));
            float room = _sub.contentRect.width;
            if (room <= 0f || float.IsNaN(room)) return;
            bool shortNow = _sub.MeasureTextSize(full, 0f, MeasureMode.Undefined, 0f, MeasureMode.Undefined).x > room + 0.5f;
            if (shortNow == _usingShort) return;
            _usingShort = shortNow;
            _sub.text = UiText.Keep(UiText.Caps(shortNow ? _subShort : CurrentSub()));
        }

        private string CurrentSub() => _disabled && !string.IsNullOrEmpty(_disabledReason) ? _disabledReason : _subText;

        // A label that wraps beside its icon is as wide as its longest line, not the whole row: a wrapped
        // text box fills its line, so centred lines drifted away from the icon at LARGEST text ("->" at the
        // edge, "JOIN" / "NOA'S ROOM" in the middle). The lines are found as the generator breaks them
        // (greedy, at plain spaces), and the row (icon and label) centres as one block.
        private void FitLabel()
        {
            if (_label.panel == null) return;
            var ist = _icon.resolvedStyle;
            bool icon = ist.display != DisplayStyle.None;
            float room = contentRect.width;
            if (icon) room -= ist.width + ist.marginLeft + ist.marginRight;
            float target = -1f;
            string text = _label.text;
            if (icon && room > 0f && !float.IsNaN(room) && !string.IsNullOrEmpty(text) && Measure(text) > room + 0.5f)
            {
                float widest = 0f;
                string line = null;
                foreach (var w in text.Split(' '))
                {
                    string next = line == null ? w : line + " " + w;
                    if (line == null || Measure(next) <= room + 0.5f) { line = next; continue; }
                    widest = Mathf.Max(widest, Measure(line));
                    line = w;
                }
                widest = Mathf.Max(widest, Measure(line));
                // 4 of slack: the generator's own measure of a line may round up a little.
                target = Mathf.Ceil(widest) + 4f;
                if (target >= room) target = -1f;
            }
            if (Mathf.Abs(target - _labelFit) < 0.5f) return;
            _labelFit = target;
            if (target > 0f) _label.style.width = target;
            else _label.style.width = StyleKeyword.Null;
        }

        private float _labelFit = -1f;

        private float Measure(string t) => _label.MeasureTextSize(t, 0f, MeasureMode.Undefined, 0f, MeasureMode.Undefined).x;

        // Checked once the button is on a panel, after its attributes and setters all ran: a UXML button
        // sets disabled before its reason, and a warning per setter call was noise.
        private void WarnIfNoReason()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (_disabled && string.IsNullOrEmpty(Reason) && _text.Length > 0)
                Debug.LogWarning("RfButton \"" + _text + "\" is disabled without a reason (spec 3R: disabled always says why).");
#endif
        }

        private static readonly string[] VariantClasses = { "rf-btn--primary", "rf-btn--secondary", "rf-btn--tertiary", "rf-btn--paper" };

        private void Refresh()
        {
            for (int v = 0; v < VariantClasses.Length; v++)
                RfDom.SetClass(this, VariantClasses[v], v == (int)_variant);
            RfDom.SetClass(this, "rf-btn--inline", _inline);
            RfDom.SetClass(this, "rf-btn--disabled", _disabled);
            RfDom.SetClass(this, "rf-btn--loading", _loading);
            RfDom.SetClass(this, "rf-btn--destructive", _destructive);
            RfDom.SetClass(this, "rf-btn--start", _alignStart);
            RfDom.SetClass(this, "rf-pin-pressed", _pressed);
            string sub = CurrentSub();
            RfDom.SetClass(this, "rf-btn--two", sub.Length > 0);
            // typeset (UiText.Keep): a wrapped label never leaves one short word on its own line
            _label.text = UiText.Keep(UiText.Caps(_text));
            _usingShort = false;
            _sub.text = UiText.Keep(UiText.Caps(sub));
            FitSub();
            RfDom.Show(_sub, sub.Length > 0);
            string icon = _destructive ? "warn" : _iconName;
            _icon.Icon = icon;
            RfDom.SetClass(_icon, "rf-ic--dir", RfIcon.IsDirectional(icon));
            RfDom.Show(_icon, RfIcon.Has(icon));
            // The label's text or icon may have changed without the button's size: fit it once laid out.
            if (panel != null) schedule.Execute(FitLabel);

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
            // Wait ladder (spec 3R): up to 400 ms the label holds; after that the meter replaces it, width held.
            // Without a panel (the gallery's static state) the meter shows at once.
            // The label and the meter crossfade (USS, 120 ms): the meter stays in the tree while it fades.
            if (!_loading)
            {
                RfDom.SetClass(this, "rf-btn--metering", false);
                _loadingTick?.Pause();
                _loadingTick = null;
            }
            else if (_loadingTick == null)
            {
                if (panel == null)
                {
                    RfDom.SetClass(this, "rf-btn--metering", true);
                    RfDom.Show(_meter, true);
                }
                else
                {
                    RfDom.Show(_meter, true);
                    _loadingStart = Time.realtimeSinceStartup;
                    _loadingTick = schedule.Execute(() =>
                    {
                        if (!_loading) return;
                        double ms = (Time.realtimeSinceStartup - _loadingStart) * 1000.0;
                        bool meter = UiWaitLadder.Stage(ms) >= UiWaitStage.Meter;
                        RfDom.SetClass(this, "rf-btn--metering", meter);
                        _meterBar.Value = UiWaitLadder.MeterSegment(ms) + 1;
                    }).Every(UiMotionSpec.TextUpdateInterval);
                }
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
        /// <summary>Why it is disabled, toasted on a tap; null when the state speaks for itself (a stepper at its limit).</summary>
        [UxmlAttribute("disabled-reason")] public string DisabledReason { get; set; }

        [UxmlAttribute("icon")] public string IconName { get => _icon.Icon; set { _icon.Icon = value; RfDom.SetClass(_icon, "rf-ic--dir", RfIcon.IsDirectional(value)); } }
        [UxmlAttribute("secondary")] public bool Secondary { get => _secondary; set { _secondary = value; RfDom.SetClass(this, "rf-ibtn--sec", value); } }
        [UxmlAttribute("disabled")] public bool Disabled { get => _disabled; set { _disabled = value; RfDom.SetClass(this, "rf-ibtn--disabled", value); } }
        [UxmlAttribute("pressed")] public bool Pressed { get => _pressed; set { _pressed = value; RfDom.SetClass(this, "rf-pin-pressed", value); } }
        /// <summary>What a screen reader says for this icon-only control ("Back", "More time"); kept for the accessibility pass (spec 7).</summary>
        [UxmlAttribute("a11y-label")] public string AccessibleName { get; set; }

        public RfIconButton() : this(null) { }

        /// <summary>
        /// The press plays ui.press; back and close play nothing on press, because the shell plays
        /// ui.back once when the back actually moved something. A stepper's squares are selection
        /// controls (<paramref name="repeat"/>): one voice, the select its step plays.
        /// </summary>
        public RfIconButton(string icon, bool secondary = false, bool repeat = false)
        {
            AddToClassList("rf-ibtn");
            RfDom.Hit(this, 96f);
            _icon = RfDom.Icon(this, icon, 0, "rf-ic-40");
            RfDom.SetClass(_icon, "rf-ic--dir", RfIcon.IsDirectional(icon));
            Secondary = secondary;
            var press = RfPress.Attach(this, () => _disabled, () => clicked?.Invoke(),
                () => repeat || _icon.Icon == "back" || _icon.Icon == "close" ? null : UiCues.Press,
                repeat ? UiValueStepper.RepeatDelayMs : 0, repeat ? UiValueStepper.RepeatIntervalMs : 0);
            press.ExplainWhenDisabled(() => _disabled, () => DisabledReason);
            // Disabled with no reason is a stepper at its limit: reaching a limit is not a mistake, so the
            // tap answers with one soft tick (ui.press: a click, no haptic), never the reject warning.
            press.RejectCue = () => !_disabled ? null : string.IsNullOrEmpty(DisabledReason) ? UiCues.Press : UiCues.Reject;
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
            _icon = RfDom.Icon(this, null, 0, "rf-tag__icon rf-ic-32");
            _label = RfDom.Text(this, "", "rf-tag__text rf-t-label");
            _text = text ?? "";
            _variant = variant;
            Refresh();
        }

        private static readonly string[] VariantClasses = { "rf-tag--line", "rf-tag--ok", "rf-tag--ink", "rf-tag--warn" };

        /// <summary>The width the tag takes unsqueezed: its text, icon, padding and border, as styled where it sits.</summary>
        public float PreferredWidth()
        {
            var st = resolvedStyle;
            float w = st.paddingLeft + st.paddingRight + st.borderLeftWidth + st.borderRightWidth;
            if (_icon.resolvedStyle.display != DisplayStyle.None)
                w += _icon.resolvedStyle.width + _icon.resolvedStyle.marginLeft + _icon.resolvedStyle.marginRight;
            if (!string.IsNullOrEmpty(_label.text))
                w += _label.MeasureTextSize(_label.text, 0f, MeasureMode.Undefined, 0f, MeasureMode.Undefined).x
                     + _label.resolvedStyle.marginLeft + _label.resolvedStyle.marginRight;
            return w;
        }

        private void Refresh()
        {
            for (int v = 0; v < VariantClasses.Length; v++)
                RfDom.SetClass(this, VariantClasses[v], v == (int)_variant);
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
            for (int k = 0; k < childCount; k++) RfDom.SetClass(this[k], "rf-meter__seg--on", k < _value);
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
        /// <summary>Time-driven (a countdown, auto-advance): no easing; update it at 30 Hz or less from a linear clock.</summary>
        [UxmlAttribute("live")] public bool Live { get => _live; set { _live = value; RfDom.SetClass(this, "rf-bar--live", value); } }
        private bool _live;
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
        private bool _dirSet;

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
                _dirSet = value != RfDelta.None;
                SetDir(value);
            }
        }
        [UxmlAttribute("fill")] public float Fill { get => Bar.Value; set { Bar.Value = value; Derive(); } }
        [UxmlAttribute("tick")] public float Tick { get => Bar.Tick; set { Bar.Tick = value; Derive(); } }

        private void SetDir(RfDelta value)
        {
            _dir = value;
            _arrow.Icon = value == RfDelta.Up ? "up" : value == RfDelta.Down ? "down" : null;
            RfDom.Show(_deltaBox, value != RfDelta.None);
            // Longer is better on every stat bar, so up reads as better (ink) and down as worse (ink-2).
            RfDom.SetClass(this, "rf-stat--better", value == RfDelta.Up);
            RfDom.SetClass(this, "rf-stat--worse", value == RfDelta.Down);
        }

        // Without an explicit direction, the arrow follows the bar against the equipped weapon's tick.
        private void Derive()
        {
            if (_dirSet || _arrow == null) return;
            float t = Bar.Tick, f = Bar.Value;
            SetDir(t < 0f || Mathf.Abs(f - t) < 0.005f ? RfDelta.None : f > t ? RfDelta.Up : RfDelta.Down);
        }

        public RfStatBar()
        {
            AddToClassList("rf-stat");
            var hd = RfDom.El(this, "rf-stat__hd");
            _name = RfDom.Text(hd, "", "rf-stat__name rf-t-label");
            var v = RfDom.El(hd, "rf-stat__value");
            _value = RfDom.Text(v, "", "rf-t-data");
            _unit = RfDom.Text(v, "", "rf-t-unit");
            _deltaBox = RfDom.El(hd, "rf-stat__delta");
            _arrow = RfDom.Icon(_deltaBox, null, 0, "rf-ic-32");
            _delta = RfDom.Text(_deltaBox, "", "rf-t-data");
            Bar = new RfBar { Stat = true };
            Add(Bar);
            Unit = null;
            SetDir(RfDelta.None);
        }
    }
}
