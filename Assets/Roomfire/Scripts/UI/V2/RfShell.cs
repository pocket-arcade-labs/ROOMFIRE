using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Roomfire.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI.V2
{
    /// <summary>What a screen puts in the persistent primary (bottom right, cols 10 to 12).</summary>
    public sealed class RfPrimary
    {
        public string Text;
        public string Sub;
        public string Icon;
        /// <summary>Disabled with a reason: the reason shows as the sub-line and toasts on a tap.</summary>
        public bool Disabled;
        public string DisabledReason;
        /// <summary>Waiting on the network: the label holds for 400 ms, then a 3-segment meter (spec 3R).</summary>
        public bool Loading;
        /// <summary>0 to 1: the accent underline (recap building, scoreboard countdown); below 0 none.</summary>
        public float Progress = -1f;
        /// <summary>A live primary (START while friends sync) changes its sub-line without a crossfade.</summary>
        public bool Live;
    }

    /// <summary>
    /// A v2 screen. The shell owns the persistent chrome (top band with back or close, the primary)
    /// and the veil; the screen says what goes in them and fills its own content.
    /// </summary>
    public abstract class RfScreen : VisualElement
    {
        protected RfScreen()
        {
            AddToClassList("rf-screen");
            pickingMode = PickingMode.Ignore;
        }

        public abstract string Id { get; }
        public virtual UiScrim Scrim => UiScrim.Room;
        public virtual UiBackPolicy Back => UiBackPolicy.Pop;
        public virtual RfNav Nav => RfNav.Back;
        public virtual string Eyebrow => null;
        /// <summary>Null hides the top band (home, intro, MVP).</summary>
        public virtual string Title => null;
        /// <summary>Null hides the primary.</summary>
        public virtual RfPrimary Primary => null;
        /// <summary>
        /// A match screen: iOS defers the bottom-edge gesture and hides the home indicator only while an
        /// immersive screen is on top (HIG); menus leave both to the system.
        /// </summary>
        public virtual bool Immersive => false;

        public RfShell Shell { get; internal set; }

        protected internal virtual void OnEnter() { }
        protected internal virtual void OnExit() { }
        protected internal virtual void OnPrimary() { }
        /// <summary>Back on a screen with UiBackPolicy.Ask: confirm, then call Shell.Pop().</summary>
        protected internal virtual void OnAskBack() => Shell?.Pop();

        /// <summary>Call after the title or primary changed; labels crossfade over 120 ms.</summary>
        protected void RefreshChrome() => Shell?.RefreshChrome(this);
    }

    /// <summary>Where the persistent chrome ends, in panel units: content and toasts keep clear of it.</summary>
    public readonly struct RfChromeInsets : IEquatable<RfChromeInsets>
    {
        /// <summary>Bottom edge of the top band (or of the top safe margin when the band is hidden).</summary>
        public readonly float Top;
        /// <summary>Top edge of the action bar, measured from the panel's bottom.</summary>
        public readonly float Bottom;

        public RfChromeInsets(float top, float bottom)
        {
            Top = top;
            Bottom = bottom;
        }

        public bool Equals(RfChromeInsets o) => Mathf.Abs(Top - o.Top) < 0.5f && Mathf.Abs(Bottom - o.Bottom) < 0.5f;
        public override bool Equals(object obj) => obj is RfChromeInsets o && Equals(o);
        public override int GetHashCode() => Mathf.RoundToInt(Top) * 7919 + Mathf.RoundToInt(Bottom);
    }

    /// <summary>
    /// The v2 shell on ScreenFrame.uxml: backdrop, the one veil (scrim alpha tweened over 200 ms; focus
    /// .72 under any open overlay), the screen layer, persistent chrome (top band, primary) that never
    /// travels, the toast host and the overlay layer for dialogs and sheets. Navigation is
    /// Roomfire.Core.UiScreenStack: push travels +32 in / -16 out over 240 ms, pop reverses over 140 ms,
    /// and back goes overlay first, then Ask screens, then pops, and on Home passes to the system.
    /// <list type="bullet">
    /// <item>Overlay views follow UiScreenStack.Overlays by id: a screen change that drops the overlays
    /// also removes their views, so no orphan dialog can block the screen.</item>
    /// <item>Navigation from code is never dropped. Push, Replace, Pop and PopTo run at once, interrupting
    /// a change that is still travelling; asked for from inside a change (a screen's OnEnter), they wait
    /// in a UiNavQueue and run as soon as it returns. Each says what it did (UiNavResult).</item>
    /// <item>Input lock: for UiMotionSpec.NavInputLock (160 ms) after a change starts, rf-chrome and the
    /// screens are inert and system back is consumed, so a double tap can't fire twice. The lock sits on
    /// those ancestors, above every control's own press handling.</item>
    /// <item>The top band and the primary fade over 120 ms when a screen adds or drops them.</item>
    /// <item>ui.back plays once, from here, when back actually moved something.</item>
    /// <item>The chrome follows the safe area and panel size (polled every 100 ms: rotation and notch
    /// changes do not always resize the panel); <see cref="GridChanged"/> tells screens.</item>
    /// </list>
    /// </summary>
    public sealed class RfShell
    {
        public const string FrameResource = "UI/v2/ScreenFrame";
        private readonly Dictionary<string, Func<RfScreen>> _factories = new Dictionary<string, Func<RfScreen>>();
        private readonly Dictionary<string, RfScreen> _live = new Dictionary<string, RfScreen>();
        private readonly Dictionary<string, OverlayView> _overlayViews = new Dictionary<string, OverlayView>();
        private readonly List<string> _drop = new List<string>();
        private RfScreen _current;
        private bool _bright;
        private float _light = 1f;
        private bool _increaseContrast;
        private bool _busy;
        private int _nav;
        private Rect _lastSafe;
        private Vector2 _lastPanel, _lastScreen;
        private float _veilAlpha = -1f;
        private float _lift;
        private bool _rtl;
        private bool _bandOn, _primaryOn;
        private readonly UiNavQueue _queue = new UiNavQueue();
        private int _changing;
        private bool _draining;
        private static readonly ConditionalWeakTable<VisualElement, RfShell> Shells = new ConditionalWeakTable<VisualElement, RfShell>();

        private sealed class OverlayView
        {
            public VisualElement Layer;
            public VisualElement Card;
            public RfMove Move;
            public RfDialog Dialog;
            /// <summary>Set once this opening has been shown; a new opening of the same id is a new view.</summary>
            public bool Shown;
        }

        public VisualElement Root { get; }
        public RfBackdrop Backdrop { get; }
        public VisualElement Veil { get; }
        public VisualElement Screens { get; }
        /// <summary>The persistent chrome layer (top band, primary); the input lock sits on it.</summary>
        public VisualElement Chrome { get; }
        public RfTopBand TopBand { get; }
        public RfButton PrimaryButton { get; }
        public RfToastHost Toasts { get; }
        public VisualElement Overlays { get; }
        public UiScreenStack Stack { get; } = new UiScreenStack();
        public RfScreen Current => _current;
        /// <summary>True during the input lock after a screen change starts (taps and back are refused).</summary>
        public bool IsBusy => _busy;
        /// <summary>Navigation waiting for the change being applied to return.</summary>
        public int PendingNavigation => _queue.Count;
        /// <summary>Where the chrome ends now; <see cref="ChromeInsetsChanged"/> fires when it moves.</summary>
        public RfChromeInsets ChromeInsets { get; private set; }
        /// <summary>Fires when the top band or action bar moved (band shown or hidden, safe area, text size).</summary>
        public event Action<RfChromeInsets> ChromeInsetsChanged;
        /// <summary>The fluid grid for the current panel and safe area (spec 2.3).</summary>
        public UiGrid Grid { get; private set; }
        /// <summary>Fires when the panel size or safe area changed the grid.</summary>
        public event Action<UiGrid> GridChanged;
        /// <summary>
        /// Escape and the Android back button call <see cref="HandleBack"/>; when it hands back to the
        /// system at the root, Android sends the app to the background (never Application.Quit).
        /// Turn off when something else owns back (the match HUD).
        /// </summary>
        public bool RouteSystemBack { get; set; } = true;

        /// <summary>Binds to a cloned ScreenFrame.uxml (by element names) and applies the v2 theme to <paramref name="root"/>.</summary>
        public RfShell(VisualElement root)
        {
            Root = root;
            RfTheme.Apply(root);
            Backdrop = root.Q<RfBackdrop>("rf-backdrop");
            Veil = root.Q("rf-veil");
            Screens = root.Q("rf-screens");
            Chrome = root.Q("rf-chrome");
            TopBand = root.Q<RfTopBand>("rf-topband");
            PrimaryButton = root.Q<RfButton>("rf-primary");
            Toasts = root.Q<RfToastHost>("rf-toasts");
            Overlays = root.Q("rf-overlays");
            if (Screens == null || Chrome == null || TopBand == null || PrimaryButton == null || Veil == null || Overlays == null)
                throw new InvalidOperationException("RfShell: the root is not a ScreenFrame.uxml");
            Shells.AddOrUpdate(root, this);
            TopBand.navClicked += () => HandleBack();
            PrimaryButton.clicked += () =>
            {
                if (IsBusy || Stack.OverlayCount > 0) return;
                _current?.OnPrimary();
            };
            Stack.Changed += OnChanged;
            Stack.OverlaysChanged += SyncOverlays;
            Overlays.pickingMode = PickingMode.Ignore;
            root.RegisterCallback<GeometryChangedEvent>(_ => LayoutChrome(false));
            TopBand.RegisterCallback<GeometryChangedEvent>(_ => UpdateInsets());
            // Polled, not only on geometry: a 180° flip swaps the safe insets without resizing the panel.
            root.schedule.Execute(() => { LayoutChrome(false); AvoidKeyboard(); }).Every(100);
            root.schedule.Execute(PollBack).Every(0);
            // Deferred moment haptics (UiCueGate) go out as soon as the rate limit allows.
            root.schedule.Execute(UiFeedback.Pump).Every(16);
            SetScrim(UiScrim.None);
            RfDom.Show(TopBand, false);
            RfDom.Show(PrimaryButton, false);
        }

        // The reason toast's wording follows the language in use (built per call: a language switch applies at once).
        private static UiToastKind ReasonKind => new UiToastKind("toast.reason", RfStrings.Get("toast.reason"), subjectsAreNames: false);

        /// <summary>The shell whose frame holds <paramref name="e"/>, or null (a gallery page, a test panel).</summary>
        public static RfShell Of(VisualElement e)
        {
            for (var x = e; x != null; x = x.parent)
                if (Shells.TryGetValue(x, out var shell)) return shell;
            return null;
        }

        /// <summary>A disabled control's reason, as a toast (a repeat only keeps the same toast up).</summary>
        public void ShowReason(string reason)
        {
            if (Toasts != null && !string.IsNullOrEmpty(reason)) Toasts.Post(ReasonKind, detail: null, subject: reason);
        }

        /// <summary>Clones ScreenFrame.uxml from Resources into <paramref name="host"/> and binds a shell to it.</summary>
        public static RfShell Create(VisualElement host)
        {
            var tree = Resources.Load<VisualTreeAsset>(FrameResource);
            if (tree == null) throw new InvalidOperationException("RfShell: missing " + FrameResource);
            var root = tree.Instantiate();
            root.style.flexGrow = 1;
            root.pickingMode = PickingMode.Ignore;
            host.Add(root);
            return new RfShell(root);
        }

        public void Register(string id, Func<RfScreen> factory) => _factories[id] = factory;

        public UiNavResult Push(string id) => Nav(new UiNavRequest(UiNavOp.Push, id));
        public UiNavResult Replace(string id) => Nav(new UiNavRequest(UiNavOp.Replace, id));
        public UiNavResult Pop() => Nav(new UiNavRequest(UiNavOp.Pop));
        public UiNavResult PopTo(string id) => Nav(new UiNavRequest(UiNavOp.PopTo, id));

        /// <summary>Always runs at once, even mid-change, and drops queued navigation: leaving a room or a fatal error must not wait.</summary>
        public UiNavResult ResetTo(string id)
        {
            _queue.Clear();
            return Stack.ResetTo(Entry(id)).Changed ? UiNavResult.Moved : UiNavResult.NoChange;
        }

        private UiNavResult Nav(UiNavRequest r)
        {
            if (_changing > 0) return _queue.Add(r) ? UiNavResult.Queued : UiNavResult.NoChange;
            return UiNavQueue.Apply(Stack, r, Entry);
        }

        // Runs what was asked for during a change, in order, once the outermost change returned.
        private void Drain()
        {
            if (_draining || _changing > 0 || _queue.Count == 0) return;
            _draining = true;
            try
            {
                while (_queue.TryTake(out var r)) UiNavQueue.Apply(Stack, r, Entry);
            }
            finally
            {
                _draining = false;
            }
        }

        /// <summary>
        /// System back (Android back, predictive back, Escape). False means hand it to the system.
        /// While a screen is travelling, back is consumed and does nothing.
        /// </summary>
        public bool HandleBack()
        {
            if (IsBusy) return true;
            string topOverlay = Stack.TopOverlay;
            OverlayView top = null;
            if (topOverlay != null) _overlayViews.TryGetValue(topOverlay, out top);
            var result = Stack.HandleBack(out _);
            switch (result)
            {
                case UiBackResult.ClosedOverlay:
                    // Back is the dialog's CANCEL: its cancelled handler runs, the same as a tap on it.
                    top?.Dialog?.NotifyClosedByBack();
                    // A sheet plays ui.sheet.close on its way out (SyncOverlays); one cue, not two.
                    if (top == null || top.Move != RfMove.Sheet) UiFeedback.Play(UiCues.Back);
                    return true;
                case UiBackResult.Popped:
                    UiFeedback.Play(UiCues.Back);
                    return true;
                case UiBackResult.Ask:
                    _current?.OnAskBack();
                    return true;
                case UiBackResult.AskOverlay:
                    top?.Dialog?.RequestBack();
                    return true;
                case UiBackResult.Ignored:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Opens a dialog on the overlay layer (y +24, scale .98 to 1 over 200 ms, on the focus veil).
        /// One per id: asking again for an open id does nothing and returns false.
        /// </summary>
        public bool ShowDialog(string id, RfDialog dialog, UiBackPolicy back = UiBackPolicy.Pop)
        {
            if (Stack.HasOverlay(id)) return false;
            _overlayViews[id] = new OverlayView { Layer = dialog, Card = dialog.Card, Move = RfMove.Dialog, Dialog = dialog };
            dialog.Close = () => CloseOverlay(id);
            Stack.PushOverlay(id, back);
            UiFeedback.Play(UiCues.Sheet);
            return true;
        }

        /// <summary>Opens a sheet (the pause sheet) on the overlay layer: from x +48 over 220 ms; ui.sheet.close on its way out.</summary>
        public bool ShowSheet(string id, VisualElement sheet, UiBackPolicy back = UiBackPolicy.Pop)
        {
            if (Stack.HasOverlay(id)) return false;
            var layer = new VisualElement { name = "rf-sheet-layer" };
            layer.AddToClassList("rf-sheet-layer");
            layer.focusable = true;
            layer.Add(sheet);
            _overlayViews[id] = new OverlayView { Layer = layer, Card = sheet, Move = RfMove.Sheet };
            Stack.PushOverlay(id, back);
            UiFeedback.Play(UiCues.Sheet);
            return true;
        }

        /// <summary>Closes an overlay by id, or the top one (a dialog's own CANCEL or action calls this).</summary>
        public void CloseOverlay(string id = null) => Stack.CloseOverlay(id);

        // Views follow the stack's overlay list: new ids appear, ids that left disappear. A view shows once
        // per opening, whatever its layer's parent: a dialog reopened during its own 140 ms exit is still
        // in the tree, and showing it again cancels the exit's removal.
        private void SyncOverlays()
        {
            _drop.Clear();
            foreach (var kv in _overlayViews)
                if (!Stack.HasOverlay(kv.Key)) _drop.Add(kv.Key);
            foreach (var id in _drop)
            {
                var v = _overlayViews[id];
                _overlayViews.Remove(id);
                if (v.Move == RfMove.Sheet) UiFeedback.Play(UiCues.SheetClose);
                RfMotion.Hide(v.Card, v.Move);
                RfMotion.Hide(v.Layer, RfMove.Fade, () => v.Layer.RemoveFromHierarchy());
            }
            foreach (var id in Stack.Overlays)
            {
                if (!_overlayViews.TryGetValue(id, out var v)) continue;
                if (!v.Shown)
                {
                    v.Shown = true;
                    if (v.Layer.parent != Overlays) Overlays.Add(v.Layer);
                    v.Layer.pickingMode = PickingMode.Position;
                    RfMotion.Show(v.Layer, RfMove.Fade);
                    RfMotion.Show(v.Card, v.Move);
                }
                v.Layer.BringToFront();
            }
            string top = Stack.TopOverlay;
            if (top != null && _overlayViews.TryGetValue(top, out var t)) t.Layer.Focus();
            SetScrim(Stack.Scrim);
        }

        /// <summary>
        /// AR light estimate (LightMath: 1 = nominal). The room scrim rises from .42 to .65 and plates go
        /// to .92 in bright rooms, with hysteresis; Increase Contrast forces both.
        /// </summary>
        public void SetLight(float level, bool increaseContrast = false)
        {
            _light = level;
            _increaseContrast = increaseContrast;
            _bright = UiLegibility.BrightPlates(_bright, level, increaseContrast);
            RfTheme.SetBright(Root, _bright);
            SetScrim(Stack.Scrim);
        }

        public void RefreshChrome(RfScreen s)
        {
            if (s != _current) return;
            bool band = s.Title != null;
            bool bandWasShown = _bandOn;
            FadeChrome(TopBand, ref _bandOn, band);
            if (band)
            {
                TopBand.Nav = s.Nav;
                bool same = TopBand.Eyebrow == UiText.Caps(s.Eyebrow ?? "") && TopBand.Title == UiText.Caps(s.Title);
                if (!same) Crossfade(bandWasShown ? TopBand.Q(className: "rf-topband__titles") : null, () =>
                {
                    TopBand.Eyebrow = s.Eyebrow;
                    TopBand.Title = s.Title;
                });
            }
            var p = s.Primary;
            bool primaryWasShown = _primaryOn;
            FadeChrome(PrimaryButton, ref _primaryOn, p != null);
            if (p != null)
            {
                PrimaryButton.Disabled = p.Disabled;
                PrimaryButton.DisabledReason = p.DisabledReason;
                PrimaryButton.Loading = p.Loading;
                PrimaryButton.Progress = p.Progress;
                bool same = PrimaryButton.Text == (p.Text ?? "") && PrimaryButton.IconName == p.Icon;
                bool subOnly = same && PrimaryButton.Sub != (p.Sub ?? "");
                if (subOnly && p.Live) PrimaryButton.Sub = p.Sub;
                else if (!same || subOnly) Crossfade(primaryWasShown ? PrimaryButton.Q(className: "rf-btn__row") : null, () =>
                {
                    PrimaryButton.Text = p.Text;
                    PrimaryButton.Sub = p.Sub;
                    PrimaryButton.IconName = p.Icon;
                }, primaryWasShown ? PrimaryButton.Q(className: "rf-btn__sub") : null);
            }
        }

        // The top band and the primary fade over 120 ms (UiMotionSpec.ChromeFade) when a screen adds or
        // drops them, instead of cutting; the target state is tracked, so a hide still fading out is
        // turned round by the next show.
        private void FadeChrome(VisualElement e, ref bool on, bool want)
        {
            if (on == want) return;
            on = want;
            if (want) RfMotion.Show(e, RfMove.Fade);
            else RfMotion.Hide(e, RfMove.Fade);
            UpdateInsets();
        }

        /// <summary>
        /// Label change on chrome that stays: a true 120 ms crossfade. A ghost copy of the old labels sits
        /// exactly over them and fades out while the new ones fade in, so the button never goes blank.
        /// Null applies at once.
        /// </summary>
        private static void Crossfade(VisualElement e, Action apply, VisualElement also = null)
        {
            if (e == null || e.panel == null) { apply(); return; }
            var ghosts = new List<VisualElement>();
            foreach (var src in also == null ? new[] { e } : new[] { e, also })
            {
                if (src.resolvedStyle.display == DisplayStyle.None || src.parent == null) continue;
                var g = Ghost(src);
                g.style.position = Position.Absolute;
                // From world space, so a pressed (scaled) or translated button still gets its ghost exactly
                // over the old labels; absolute offsets start inside the parent's border.
                var at = src.parent.WorldToLocal(src.worldBound.position);
                g.style.left = at.x - src.parent.resolvedStyle.borderLeftWidth;
                g.style.top = at.y - src.parent.resolvedStyle.borderTopWidth;
                g.style.width = src.layout.width;
                g.style.height = src.layout.height;
                g.style.marginLeft = g.style.marginTop = g.style.marginRight = g.style.marginBottom = 0;
                g.pickingMode = PickingMode.Ignore;
                src.parent.Add(g);
                ghosts.Add(g);
            }
            apply();
            foreach (var g in ghosts)
            {
                var gg = g;
                RfMotion.Hide(gg, RfMove.Fade, () => gg.RemoveFromHierarchy());
            }
            RfMotion.Show(e, RfMove.Fade);
            if (also != null) RfMotion.Show(also, RfMove.Fade);
        }

        // A static copy of a subtree's labels and icons with the same classes (no handlers).
        private static VisualElement Ghost(VisualElement src)
        {
            VisualElement copy;
            if (src is Label l) copy = new Label(l.text);
            else if (src is RfIcon i) copy = new RfIcon(i.Icon, i.Size);
            else copy = new VisualElement();
            foreach (var c in src.GetClasses()) copy.AddToClassList(c);
            copy.RemoveFromClassList("rf-m--off");
            copy.style.display = src.resolvedStyle.display;
            if (!(src is RfIcon))
                foreach (var child in src.Children()) copy.Add(Ghost(child));
            return copy;
        }

        private UiScreenEntry Entry(string id)
        {
            var s = Get(id);
            return new UiScreenEntry(id, s.Scrim, s.Back);
        }

        private RfScreen Get(string id)
        {
            if (_live.TryGetValue(id, out var s)) return s;
            if (!_factories.TryGetValue(id, out var f)) throw new ArgumentException("RfShell: no screen registered as " + id);
            s = f();
            s.Shell = this;
            _live[id] = s;
            return s;
        }

        private void OnChanged(UiNavChange c)
        {
            if (!c.Changed) return;
            _changing++;
            try { Apply(c); }
            finally { _changing--; }
            Drain();
        }

        private void Apply(UiNavChange c)
        {
            var from = _current;
            var to = Get(c.To.Id);
            _current = to;
            bool back = c.Direction == UiNavDirection.Back;
            // The lock belongs to the latest change: a change that interrupts another takes it over, so a
            // superseded change whose timer still runs cannot unlock early or leave it stuck.
            int nav = ++_nav;
            Lock(true);
            Root.schedule.Execute(() => { if (nav == _nav) Lock(false); }).ExecuteLater(UiMotionSpec.NavInputLock);
            if (from != null && from != to)
            {
                from.OnExit();
                from.pickingMode = PickingMode.Ignore;
                RfMotion.Hide(from, back ? RfMove.PopOut : RfMove.PushOut, () =>
                {
                    if (!Stack.Contains(from.Id)) Drop(from);
                });
            }
            if (to.parent != Screens) Screens.Add(to);
            to.BringToFront();
            RfMotion.Show(to, from == null ? RfMove.Fade : back ? RfMove.PopIn : RfMove.PushIn);
            ApplySystemGestures(to.Immersive);
            to.OnEnter();
            SetScrim(Stack.Scrim);
            RefreshChrome(to);
            // Screens that left the stack without travelling (ResetTo from deep in a flow) go now.
            _drop.Clear();
            foreach (var kv in _live)
                if (kv.Value != to && kv.Value != from && !Stack.Contains(kv.Key)) _drop.Add(kv.Key);
            foreach (var id in _drop) Drop(_live[id]);
        }

        private void Drop(RfScreen s)
        {
            if (s == _current) return;
            s.RemoveFromHierarchy();
            if (_live.TryGetValue(s.Id, out var live) && live == s) _live.Remove(s.Id);
        }

        // Input lock on the layers, never on a control: a control's own trickle-down press handler would run
        // before a block registered after it on the same element.
        private void Lock(bool on)
        {
            _busy = on;
            RfMotion.SetInert(Chrome, on);
            RfMotion.SetInert(Screens, on);
        }

        private void SetScrim(UiScrim scrim)
        {
            float a = UiLegibility.ScrimAlpha(scrim, _light, _increaseContrast);
            // A deadband: SetLight runs every AR frame, and each new value would restart the 200 ms tween.
            if (Mathf.Abs(a - _veilAlpha) < 0.005f) return;
            _veilAlpha = a;
            Veil.style.backgroundColor = new Color(14f / 255f, 15f / 255f, 16f / 255f, a);
        }

        private void PollBack()
        {
            if (!RouteSystemBack) return;
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb == null || !kb.escapeKey.wasPressedThisFrame) return;
            if (HandleBack()) return;
#if UNITY_ANDROID && !UNITY_EDITOR
            using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
                activity.Call<bool>("moveTaskToBack", true);
#endif
        }

        /// <summary>iOS system gestures follow the top screen (see <see cref="RfScreen.Immersive"/>).</summary>
        public static void ApplySystemGestures(bool immersive)
        {
#if UNITY_IOS && !UNITY_EDITOR
            UnityEngine.iOS.Device.deferSystemGesturesMode = immersive
                ? UnityEngine.iOS.SystemGestureDeferMode.BottomEdge
                : UnityEngine.iOS.SystemGestureDeferMode.None;
            UnityEngine.iOS.Device.hideHomeButton = immersive;
#endif
        }

        // The landscape keyboard covers over half the screen: lift the screen (or the overlay) holding
        // the focused field so the field sits 24 above the keyboard, and drop it when the keyboard goes.
        private void AvoidKeyboard()
        {
            float lift = 0f;
            VisualElement layer = null;
            var focused = Root.panel?.focusController?.focusedElement as VisualElement;
            var field = focused?.GetFirstOfType<TextField>();
            if (field != null && TouchScreenKeyboard.isSupported && TouchScreenKeyboard.visible && Screen.height > 0)
            {
                layer = Overlays.Contains(field) ? Overlays : Screens.Contains(field) ? Screens : null;
                float keyTop = Root.layout.height - TouchScreenKeyboard.area.height * (Root.layout.height / Screen.height);
                float bottom = field.worldBound.yMax + _lift - Root.worldBound.yMin;
                lift = Mathf.Max(0f, bottom + 24f - keyTop);
            }
            if (Mathf.Abs(lift - _lift) < 1f) return;
            _lift = lift;
            foreach (var l in new[] { Screens, Overlays })
                l.style.translate = new Translate(0, l == layer ? -lift : 0f);
        }

        /// <summary>Places the persistent chrome on the fluid 12-column grid (spec 2.3) from the safe area.</summary>
        private void LayoutChrome(bool force)
        {
            var r = Root.layout;
            if (r.width <= 0f || r.height <= 0f) return;
            var safe = Screen.safeArea;
            var panel = new Vector2(r.width, r.height);
            var screen = new Vector2(Screen.width, Screen.height);
            bool rtl = RfTheme.Rtl(Root);
            if (!force && safe == _lastSafe && panel == _lastPanel && screen == _lastScreen && rtl == _rtl) return;
            _lastSafe = safe;
            _lastPanel = panel;
            _lastScreen = screen;
            _rtl = rtl;
            float sx = Screen.width > 0 ? r.width / Screen.width : 1f;
            float sy = Screen.height > 0 ? r.height / Screen.height : 1f;
            float left = safe.xMin * sx, right = (Screen.width - safe.xMax) * sx, bottom = safe.yMin * sy;
            float top = Mathf.Max(0f, (Screen.height - safe.yMax) * sy);
            var g = new UiGrid(r.width, r.height, left, right, bottom);
            Grid = g;
            TopBand.style.left = g.Left;
            TopBand.style.width = g.ContentWidth;
            TopBand.style.top = UiGrid.TopBandTop + top;
            // The primary sits at the reading end of the action bar: columns 10 to 12, mirrored to 1 to 3 in RTL.
            PrimaryButton.style.left = g.ColumnStart(rtl ? 1 : 10);
            PrimaryButton.style.width = g.SpanWidth(3);
            // Anchored by its bottom edge: a primary that wraps at LARGEST text grows up, never off screen.
            PrimaryButton.style.top = StyleKeyword.Auto;
            PrimaryButton.style.bottom = g.Height - g.ActionBarTop - UiGrid.ActionBarHeight;
            _safeTop = top;
            GridChanged?.Invoke(g);
            UpdateInsets();
        }

        private float _safeTop;

        // Toasts hang 24 below the top band's real bottom edge (it grows at LARGEST text), or below the top
        // margin when the screen has no band; screens hear the same edges through ChromeInsetsChanged.
        private void UpdateInsets()
        {
            if (Grid.Height <= 0f) return;
            float bandTop = UiGrid.TopBandTop + _safeTop;
            float bandH = TopBand.layout.height > 0f ? TopBand.layout.height : UiGrid.TopBandHeight;
            float top = _bandOn ? bandTop + bandH : bandTop;
            float bottom = _primaryOn ? Grid.Height - Grid.ActionBarTop : Mathf.Max(Grid.BottomInset, 0f);
            var insets = new RfChromeInsets(top, bottom);
            if (Toasts != null) Toasts.style.top = top + 24f;
            if (insets.Equals(ChromeInsets)) return;
            ChromeInsets = insets;
            ChromeInsetsChanged?.Invoke(insets);
        }
    }
}
