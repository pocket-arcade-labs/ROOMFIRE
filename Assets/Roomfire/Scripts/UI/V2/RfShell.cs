using System;
using System.Collections.Generic;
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
        /// <summary>Disabled with a reason: the reason goes in Sub.</summary>
        public bool Disabled;
        public bool Loading;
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

        public RfShell Shell { get; internal set; }

        protected internal virtual void OnEnter() { }
        protected internal virtual void OnExit() { }
        protected internal virtual void OnPrimary() { }
        /// <summary>Back on a screen with UiBackPolicy.Ask: confirm, then call Shell.Pop().</summary>
        protected internal virtual void OnAskBack() => Shell?.Pop();

        /// <summary>Call after the title or primary changed; labels crossfade over 120 ms.</summary>
        protected void RefreshChrome() => Shell?.RefreshChrome(this);
    }

    /// <summary>
    /// The v2 shell on ScreenFrame.uxml: backdrop, the one veil (scrim alpha tweened over 200 ms),
    /// the screen layer, persistent chrome (top band, primary) that never travels, the toast host
    /// and the overlay layer for dialogs and sheets. Navigation is Roomfire.Core.UiScreenStack: push
    /// travels +32 in / -16 out over 240 ms, pop reverses over 140 ms, and back goes overlay first,
    /// then Ask screens, then pops, and on Home passes to the system (predictive back).
    /// </summary>
    public sealed class RfShell
    {
        public const string FrameResource = "UI/v2/ScreenFrame";
        private readonly Dictionary<string, Func<RfScreen>> _factories = new Dictionary<string, Func<RfScreen>>();
        private readonly Dictionary<string, RfScreen> _live = new Dictionary<string, RfScreen>();
        private readonly List<VisualElement> _overlayViews = new List<VisualElement>();
        private RfScreen _current;
        private bool _bright;
        private float _light = 1f;
        private bool _increaseContrast;

        public VisualElement Root { get; }
        public RfBackdrop Backdrop { get; }
        public VisualElement Veil { get; }
        public VisualElement Screens { get; }
        public RfTopBand TopBand { get; }
        public RfButton PrimaryButton { get; }
        public RfToastHost Toasts { get; }
        public VisualElement Overlays { get; }
        public UiScreenStack Stack { get; } = new UiScreenStack();
        public RfScreen Current => _current;

        /// <summary>Binds to a cloned ScreenFrame.uxml (by element names) and applies the v2 theme to <paramref name="root"/>.</summary>
        public RfShell(VisualElement root)
        {
            Root = root;
            RfTheme.Apply(root);
            Backdrop = root.Q<RfBackdrop>("rf-backdrop");
            Veil = root.Q("rf-veil");
            Screens = root.Q("rf-screens");
            TopBand = root.Q<RfTopBand>("rf-topband");
            PrimaryButton = root.Q<RfButton>("rf-primary");
            Toasts = root.Q<RfToastHost>("rf-toasts");
            Overlays = root.Q("rf-overlays");
            if (Screens == null || TopBand == null || PrimaryButton == null || Veil == null)
                throw new InvalidOperationException("RfShell: the root is not a ScreenFrame.uxml");
            TopBand.navClicked += () => HandleBack();
            PrimaryButton.clicked += () => _current?.OnPrimary();
            Stack.Changed += OnChanged;
            root.RegisterCallback<GeometryChangedEvent>(_ => LayoutChrome());
            SetScrim(UiScrim.None);
            RfDom.Show(TopBand, false);
            RfDom.Show(PrimaryButton, false);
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

        public void Push(string id) => Stack.Push(Entry(id));
        public void Replace(string id) => Stack.Replace(Entry(id));
        public void Pop() => Stack.Pop();
        public void PopTo(string id) => Stack.PopTo(id);
        public void ResetTo(string id) => Stack.ResetTo(Entry(id));

        /// <summary>System back (Android back, predictive back, Escape). False means hand it to the system.</summary>
        public bool HandleBack()
        {
            var result = Stack.HandleBack(out _);
            switch (result)
            {
                case UiBackResult.ClosedOverlay:
                    CloseTopOverlayView();
                    UiFeedback.Play(UiCues.Back);
                    return true;
                case UiBackResult.Popped:
                    UiFeedback.Play(UiCues.Back);
                    return true;
                case UiBackResult.Ask:
                    _current?.OnAskBack();
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>Opens a dialog on the overlay layer (focus scrim, y +24, scale .98 to 1 over 200 ms).</summary>
        public void ShowDialog(string id, RfDialog dialog)
        {
            Stack.PushOverlay(id);
            _overlayViews.Add(dialog);
            Overlays.Add(dialog);
            dialog.pickingMode = PickingMode.Position;
            RfMotion.Show(dialog, RfMove.Fade);
            RfMotion.Show(dialog.Card, RfMove.Dialog);
            UiFeedback.Play(UiCues.Sheet);
        }

        /// <summary>Closes the top overlay (a dialog's own CANCEL or action calls this).</summary>
        public void CloseOverlay()
        {
            if (Stack.CloseOverlay()) CloseTopOverlayView();
        }

        private void CloseTopOverlayView()
        {
            if (_overlayViews.Count == 0) return;
            var v = _overlayViews[_overlayViews.Count - 1];
            _overlayViews.RemoveAt(_overlayViews.Count - 1);
            RfMotion.Hide(v, RfMove.Fade, () => v.RemoveFromHierarchy());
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
            bool bandWasShown = IsShown(TopBand);
            RfDom.Show(TopBand, band);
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
            bool primaryWasShown = IsShown(PrimaryButton);
            RfDom.Show(PrimaryButton, p != null);
            if (p != null)
            {
                PrimaryButton.Disabled = p.Disabled;
                PrimaryButton.Loading = p.Loading;
                bool same = PrimaryButton.Text == (p.Text ?? "") && PrimaryButton.Sub == (p.Sub ?? "") && PrimaryButton.IconName == p.Icon;
                if (!same) Crossfade(primaryWasShown ? PrimaryButton.Q(className: "rf-btn__row") : null, () =>
                {
                    PrimaryButton.Text = p.Text;
                    PrimaryButton.Sub = p.Sub;
                    PrimaryButton.IconName = p.Icon;
                });
            }
        }

        private static bool IsShown(VisualElement e) =>
            e.style.display.keyword == StyleKeyword.Null ? e.resolvedStyle.display != DisplayStyle.None : e.style.display.value != DisplayStyle.None;

        /// <summary>Label change on chrome that stays: fade out, apply, fade in (120 ms each). Null applies at once.</summary>
        private static void Crossfade(VisualElement e, Action apply)
        {
            if (e == null || e.panel == null) { apply(); return; }
            RfMotion.Hide(e, RfMove.Fade, () =>
            {
                apply();
                RfMotion.Show(e, RfMove.Fade);
            });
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
            var from = _current;
            var to = Get(c.To.Id);
            _current = to;
            bool back = c.Direction == UiNavDirection.Back;
            if (from != null && from != to)
            {
                from.OnExit();
                from.pickingMode = PickingMode.Ignore;
                RfMotion.Hide(from, back ? RfMove.PopOut : RfMove.PushOut, () =>
                {
                    if (!Stack.Contains(from.Id))
                    {
                        from.RemoveFromHierarchy();
                        _live.Remove(from.Id);
                    }
                });
            }
            if (to.parent != Screens) Screens.Add(to);
            to.BringToFront();
            RfMotion.Show(to, from == null ? RfMove.Fade : back ? RfMove.PopIn : RfMove.PushIn);
            to.OnEnter();
            SetScrim(c.ScrimTo);
            RefreshChrome(to);
        }

        private void SetScrim(UiScrim scrim)
        {
            float a = UiLegibility.ScrimAlpha(scrim, _light, _increaseContrast);
            Veil.style.backgroundColor = new Color(14f / 255f, 15f / 255f, 16f / 255f, a);
        }

        /// <summary>Places the persistent chrome on the fluid 12-column grid (spec 2.3) from the safe area.</summary>
        private void LayoutChrome()
        {
            var r = Root.layout;
            if (r.width <= 0f || r.height <= 0f) return;
            float sx = Screen.width > 0 ? r.width / Screen.width : 1f;
            float sy = Screen.height > 0 ? r.height / Screen.height : 1f;
            var safe = Screen.safeArea;
            float left = safe.xMin * sx, right = (Screen.width - safe.xMax) * sx, bottom = safe.yMin * sy;
            var g = new UiGrid(r.width, r.height, left, right, bottom);
            TopBand.style.left = g.Left;
            TopBand.style.width = g.ContentWidth;
            TopBand.style.top = UiGrid.TopBandTop;
            PrimaryButton.style.left = g.ColumnStart(10);
            PrimaryButton.style.width = g.SpanWidth(3);
            PrimaryButton.style.top = g.ActionBarTop;
        }
    }
}
