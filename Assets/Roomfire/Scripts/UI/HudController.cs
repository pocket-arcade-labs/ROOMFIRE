using System;
using Roomfire.Core;
using Roomfire.UI.V2;
using Roomfire.Weapons;
using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI
{
    public enum UiScreen
    {
        Safety,
        Menu,
        Hud,
        /// <summary>Nothing from this document; another overlay (multiplayer) owns the screen.</summary>
        None,
    }

    /// <summary>
    /// Owns the single UI Toolkit document: safety notice, main menu and the in-game HUD.
    /// Text is only rewritten when a value changes, and numbers come from a pre-built string
    /// table, so the HUD allocates nothing per frame.
    /// </summary>
    public sealed class HudController : MonoBehaviour
    {
        private static readonly string[] Numbers = BuildNumbers(999);
        /// <summary>Menu logo width in panel units (#brand in Hud.uss).</summary>
        private const float BrandWidth = 600f;

        private UIDocument _doc;
        private SafeArea _safe;
        private VisualElement _hud, _menu, _safety, _toast, _ammoRoot, _reloadBar, _reloadFill, _recordRoot, _matchRec;
        private bool _shownMatchRec;
        private Label _ammoMag, _ammoReserve, _ammoPrompt, _weaponName, _recordTime, _modeLabel, _toastText, _menuNote;
        private VisualElement _btnFire, _btnAim, _btnReload, _btnMenu;
        private Crosshair _crosshair;
        private bool _shownCrosshair = true;
        private float _hitFlashAt = float.NegativeInfinity;
        private WeaponController _weapon;
        private PlayerInputState _input;
        private Camera _worldCamera;

        private int _shownMag = -1, _shownReserve = -1, _shownRecordSeconds = -1;
        private bool _shownLow, _shownRecording, _shownReloading, _shownReloadUseful = true;
        private AmmoPrompt _shownPrompt;
        private float _toastUntil;
        private int _firePointer = -1;
        private bool _fireTapped;
        // Only in a virtual room (MoveByFinger).
        private MoveStick _stick;
        private bool _walks, _shownStick;
        private int _turnPointer = -1;
        private Vector2 _turnAt, _fireAt;

        /// <summary>
        /// Once a frame: FIRE is held, or was pressed since the last time. On a slow phone a quick tap comes and goes
        /// within one frame.
        /// </summary>
        public bool TakeFire()
        {
            if (_firePointer >= 0 && RfFinger.IsGone(_firePointer)) ReleaseFire(_firePointer);
            bool fire = _firePointer >= 0 || _fireTapped;
            _fireTapped = false;
            return fire;
        }

        /// <summary>Once a frame: how the move stick stands, right and ahead, at most 1 long. Nothing where there is none.</summary>
        public Vector2 TakeWalk()
        {
            if (_stick == null) return Vector2.zero;
            if (_stick.Thumb >= 0 && RfFinger.IsGone(_stick.Thumb)) Release(_stick.Thumb);
            if (_turnPointer >= 0 && RfFinger.IsGone(_turnPointer)) Release(_turnPointer);
            return _stick.Walk;
        }

        /// <summary>A finger (or the mouse) is on the screen that turns the player when it is drawn over it, FIRE's included.</summary>
        public bool Aims => _walks && (_turnPointer >= 0 || _firePointer >= 0);

        /// <summary>The play screen is there.</summary>
        public bool Playing => _hud != null && !_hud.ClassListContains("rf-hidden");

        /// <summary>Root of the HUD document (the boot overlay watches it lay out), or null before Init.</summary>
        public VisualElement Root => _doc != null ? _doc.rootVisualElement : null;
        public event Action<UiScreen> ScreenShown;
        public event Action CamModeRequested;
        public event Action PveRequested;
        public event Action MpRequested;
        /// <summary>The in-match MENU button: opens the pause sheet, never leaves by itself.</summary>
        public event Action MenuRequested;
        public event Action RecordToggled;

        public void Init(GameConfig config, PlayerInputState input, Camera worldCamera)
        {
            _input = input;
            _worldCamera = worldCamera;
            _doc = UiDocuments.Add(this, config.PanelSettings, 0, null);
            if (config.HudLayout == null) throw new InvalidOperationException("GameConfig has no HUD layout (Hud.uxml).");
            _doc.visualTreeAsset = config.HudLayout;
            var root = _doc.rootVisualElement;
            foreach (var s in config.Styles) if (s != null) root.styleSheets.Add(s);
            _safe = SafeArea.Attach(_doc);
            ColorScheme.Attach(root);

            _hud = root.Q("hud");
            _menu = root.Q("menu");
            _safety = root.Q("safety");
            _toast = root.Q("toast");
            _toastText = root.Q<Label>("toast-text");
            _ammoRoot = root.Q("right-cluster");
            _ammoMag = root.Q<Label>("ammo-mag");
            _ammoReserve = root.Q<Label>("ammo-reserve");
            _ammoPrompt = root.Q<Label>("ammo-prompt");
            _weaponName = root.Q<Label>("weapon-name");
            _reloadBar = root.Q("reload-bar");
            _reloadFill = root.Q("reload-fill");
            _recordRoot = root.Q("record");
            _matchRec = root.Q("match-rec");
            _recordTime = root.Q<Label>("record-time");
            _modeLabel = root.Q<Label>("mode-label");
            _menuNote = root.Q<Label>("menu-note");

            // The way out of the safety notice and the menu first: if anything below throws, the
            // notice that the boot shows still leads somewhere (DECISIONS 81).
            root.Q<Button>("safety-ok").clicked += () => Show(UiScreen.Menu);
            root.Q<Button>("menu-cam").clicked += () => CamModeRequested?.Invoke();
            var pve = root.Q<Button>("menu-pve");
            var mp = root.Q<Button>("menu-mp");
            pve.clicked += () => PveRequested?.Invoke();
            mp.clicked += () => MpRequested?.Invoke();
            _menuNote.text = "";

            // Cosmetic parts are each on their own: a failure is logged (the boot overlay shows it)
            // and the HUD carries on without them.
            try
            {
                // Menu brand: the logo resampled to the device's real pixel size.
                var brand = root.Q("brand");
                var logo = Roomfire.Recording.LogoRasterizer.Render(Mathf.RoundToInt(BrandWidth * UiScale.Of(UnityEngine.Screen.width, UnityEngine.Screen.height)));
                brand.style.backgroundImage = new StyleBackground(logo);
                brand.style.height = BrandWidth * logo.height / logo.width;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
            _crosshair = root.Q<Crosshair>("crosshair");
            _btnFire = root.Q("btn-fire");
            _btnAim = root.Q("btn-aim");
            _btnReload = root.Q("btn-reload");
            _btnMenu = root.Q("btn-menu");
            // The crosshair marks where the camera ray goes: the screen centre, not the safe area's.
            try
            {
                _safe.Changed += CentreCrosshair;
                CentreCrosshair();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }

            // FIRE is a hold button with multi-touch: track the pointer that pressed it.
            _btnFire.RegisterCallback<PointerDownEvent>(e =>
            {
                if (_firePointer != e.pointerId) _fireTapped = true;
                _firePointer = e.pointerId;
                _btnFire.CapturePointer(e.pointerId);
                _btnFire.AddToClassList("rf-button--pressed");
            });
            _btnFire.RegisterCallback<PointerUpEvent>(e => ReleaseFire(e.pointerId));
            _btnFire.RegisterCallback<PointerCancelEvent>(e => ReleaseFire(e.pointerId));
            _btnFire.RegisterCallback<PointerCaptureOutEvent>(e => ReleaseFire(e.pointerId));

            Tap(_btnAim, () => _input.ToggleAim());
            // RELOAD with a full magazine (when a reload would do nothing) inspects the weapon instead,
            // the usual touch-shooter gesture; the weapon ignores it while aiming (DECISIONS 88).
            Tap(_btnReload, () =>
            {
                if (_weapon != null && !_weapon.IsReloading && _weapon.AmmoInMag >= _weapon.Stats.MagazineSize) _input.QueueInspect();
                else _input.QueueReload();
            });
            Tap(_btnMenu, () => MenuRequested?.Invoke());
            Tap(_recordRoot, () => RecordToggled?.Invoke());
        }

        private void CentreCrosshair()
        {
            if (_crosshair == null) return;
            var offset = _safe.CentreOffset;
            _crosshair.style.marginLeft = offset.x;
            _crosshair.style.marginTop = offset.y;
        }

        /// <summary>
        /// In a virtual room the fingers do what the phone's own way through the room does elsewhere. One that comes down at the
        /// left walks (<see cref="TakeWalk"/>). Any other one turns the player when it is drawn over the screen, whether it came
        /// down on an empty part of it or on FIRE, AIM or RELOAD; <paramref name="turn"/> gets how far it went, in panel units.
        /// Both at once is how it is played. A mouse only turns: there are keys to walk with. <see cref="Walks"/> switches all of it.
        /// </summary>
        public void MoveByFinger(Action<Vector2> turn)
        {
            _stick = new MoveStick(_hud.Q("stick"), _hud.Q("stick-knob"));
            _walks = true;
            _hud.RegisterCallback<PointerDownEvent>(e =>
            {
                int id = e.pointerId;
                if (!_walks || id == _stick.Thumb || id == _turnPointer || OnControl(e.target as VisualElement)) return;
                if (_stick.Thumb < 0 && id != PointerId.mousePointerId && ForTheLeftThumb(e.position)) _stick.Down(id, e.position);
                else if (_turnPointer < 0)
                {
                    _turnPointer = id;
                    _turnAt = e.position;
                }
                else return;
                _hud.CapturePointer(id);
            });
            void Drawn(int id, Vector2 at)
            {
                if (id != _turnPointer) return;
                turn(at - _turnAt);
                _turnAt = at;
            }
            _hud.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (e.pointerId == _stick.Thumb) _stick.Move(e.position);
                Drawn(e.pointerId, e.position);
            });
            _hud.RegisterCallback<PointerUpEvent>(e => Release(e.pointerId));
            _hud.RegisterCallback<PointerCancelEvent>(e => Release(e.pointerId));
            _hud.RegisterCallback<PointerCaptureOutEvent>(e => { if (e.target == _hud) Release(e.pointerId); });

            // The thumb that pressed one of these goes on turning without being lifted, as the one on FIRE does.
            foreach (var button in new[] { _btnAim, _btnReload })
            {
                button.RegisterCallback<PointerDownEvent>(e =>
                {
                    if (!_walks || _turnPointer >= 0) return;
                    _turnPointer = e.pointerId;
                    _turnAt = e.position;
                    button.CapturePointer(e.pointerId);
                });
                button.RegisterCallback<PointerMoveEvent>(e => Drawn(e.pointerId, e.position));
                button.RegisterCallback<PointerUpEvent>(e => Release(e.pointerId));
                button.RegisterCallback<PointerCancelEvent>(e => Release(e.pointerId));
                button.RegisterCallback<PointerCaptureOutEvent>(e => Release(e.pointerId));
            }

            var finger = new RfFinger();
            _btnFire.RegisterCallback<PointerDownEvent>(e => { if (!finger.IsSame(e.pointerId)) _fireAt = e.position; });
            _btnFire.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (!_walks || e.pointerId != _firePointer) return;
                turn((Vector2)e.position - _fireAt);
                _fireAt = e.position;
                e.StopPropagation();
            });
        }

        /// <summary>The fingers move the player now, and the stick is there. Off in the player's own room, where the phone's way does.</summary>
        public bool Walks
        {
            get => _walks;
            set
            {
                if (_stick == null || value == _walks) return;
                LetGo();
                _walks = value;
            }
        }

        /// <summary>As far over the screen as a left thumb goes, below the plates at the top.</summary>
        private bool ForTheLeftThumb(Vector2 at)
        {
            Rect all = _hud.worldBound;
            return at.x < all.x + all.width * 0.4f && at.y > all.y + all.height * 0.25f;
        }

        /// <summary>The finger neither walks nor turns the player any more.</summary>
        private void Release(int finger)
        {
            if (_stick == null || finger < 0) return;
            if (finger == _stick.Thumb) _stick.Up();
            else if (finger == _turnPointer) _turnPointer = -1;
            else return;
            if (_hud.panel?.GetCapturingElement(finger) is VisualElement by && (by == _hud || by == _btnAim || by == _btnReload)) by.ReleasePointer(finger);
        }

        private bool OnControl(VisualElement el)
        {
            for (; el != null && el != _hud; el = el.parent)
                if (el == _btnFire || el == _btnAim || el == _btnReload || el == _btnMenu || el == _recordRoot) return true;
            return false;
        }

        /// <summary>Lets go of FIRE and of the player's steps and turns: a sheet opened over the HUD while fingers were on it.</summary>
        public void LetGo()
        {
            CancelFire();
            if (_stick == null) return;
            Release(_stick.Thumb);
            Release(_turnPointer);
        }

        private void CancelFire()
        {
            ReleaseFire(_firePointer);
            _fireTapped = false;
        }

        private void ReleaseFire(int pointerId)
        {
            if (_firePointer < 0 || pointerId != _firePointer) return;
            if (_btnFire.HasPointerCapture(pointerId)) _btnFire.ReleasePointer(pointerId);
            _firePointer = -1;
            _btnFire.RemoveFromClassList("rf-button--pressed");
        }

        /// <summary>A button of the play screen: it acts as the finger comes down, once for each finger.</summary>
        private static void Tap(VisualElement el, Action onTap)
        {
            var finger = new RfFinger();
            el.RegisterCallback<PointerDownEvent>(e =>
            {
                if (finger.IsSame(e.pointerId)) return;
                el.AddToClassList("rf-button--pressed");
                onTap();
            });
            el.RegisterCallback<PointerUpEvent>(_ => el.RemoveFromClassList("rf-button--pressed"));
            el.RegisterCallback<PointerLeaveEvent>(_ => el.RemoveFromClassList("rf-button--pressed"));
            el.RegisterCallback<PointerCancelEvent>(_ => el.RemoveFromClassList("rf-button--pressed"));
        }

        /// <summary>The v2 menus, or null when they did not start: the notice and menu in this document show then.</summary>
        public MenuView MenuView { get; set; }

        public void Show(UiScreen s)
        {
            bool v2 = MenuView != null && (s == UiScreen.Safety || s == UiScreen.Menu)
                && MenuView.TryShow(s == UiScreen.Safety ? RfMenu.Safety : RfMenu.Home);
            if (s == UiScreen.Hud && MenuView != null) MenuView.Hide();
            Set(_safety, !v2 && s == UiScreen.Safety);
            Set(_menu, !v2 && s == UiScreen.Menu);
            Set(_hud, s == UiScreen.Hud);
            _safe.SetBackdrop(!v2 && (s == UiScreen.Safety || s == UiScreen.Menu) ? SafeArea.Backdrop : null);
            // In play a toast is one line (Hud.uss); menu notes may wrap.
            _toast.EnableInClassList("rf-toast--line", s == UiScreen.Hud);
            if (s != UiScreen.Hud) LetGo();
            ScreenShown?.Invoke(s);
        }

        public void SetModeLabel(string text) => _modeLabel.text = text;

        /// <summary>The player is down (spec §5.5) or still scans the room: no crosshair, no weapon and none of its buttons.</summary>
        public void SetOut(bool on)
        {
            _hud.EnableInClassList("rf-out", on);
            if (!on) return;
            CancelFire();
            _input.Aiming = false;
        }

        /// <summary>Cam Mode REC button; hidden in modes that record the whole match themselves.</summary>
        public void SetRecordButtonVisible(bool visible) => _recordRoot.EnableInClassList("rf-hidden", !visible);

        /// <summary>The mark beside the mode's name for as long as a match is being recorded (DECISIONS 143).</summary>
        public void SetMatchRecording(bool on)
        {
            if (on == _shownMatchRec) return;
            _shownMatchRec = on;
            Set(_matchRec, on);
        }

        public void BindWeapon(WeaponController weapon)
        {
            if (_weapon != null)
            {
                _weapon.Fired -= OnFired;
                _weapon.AimChanged -= OnAimChanged;
                _weapon.Equipped -= OnEquipped;
            }
            _weapon = weapon;
            _weapon.Fired += OnFired;
            _weapon.AimChanged += OnAimChanged;
            _weapon.Equipped += OnEquipped;
            OnEquipped(weapon.Definition);
        }

        private void OnEquipped(WeaponDefinition def)
        {
            _weaponName.text = def.DisplayName.ToUpperInvariant();
            _shownMag = _shownReserve = -1;
            ShowAmmoPrompt(AmmoPrompt.None);
        }

        public void ShowToast(string text, float seconds = 2.5f)
        {
            if (MenuView != null && MenuView.Showing)
            {
                MenuView.Menu.Toast(text);
                return;
            }
            _toastText.text = text;
            Set(_toast, true);
            _toastUntil = Time.unscaledTime + seconds;
        }

        public void SetRecording(bool recording, float seconds)
        {
            if (recording != _shownRecording)
            {
                _shownRecording = recording;
                _recordRoot.EnableInClassList("rf-recording", recording);
                if (!recording)
                {
                    _recordTime.text = "REC";
                    _shownRecordSeconds = -1;
                }
            }
            if (!recording) return;
            int secs = Mathf.FloorToInt(seconds);
            if (secs == _shownRecordSeconds) return;
            _shownRecordSeconds = secs;
            _recordTime.text = Numbers[Mathf.Min(secs, Numbers.Length - 1)] + " s";
        }

        private void OnFired(ShotEvent e)
        {
            if (!e.Hit || e.HitCollider == null) return;
            int layer = e.HitCollider.gameObject.layer;
            if (layer == Layers.Room || layer == Layers.Enemy) return; // a drone's is PveHud's, which hears what the armour did
            // With reduce flashing the white hit cross starts at most three times a second, as the muzzle
            // flash and the damage edge do: a stream of hits keeps one cross fading.
            float now = Time.unscaledTime;
            if (!DamageFeedback.CanRestartFlash(now - _hitFlashAt, AccessibilitySettings.ReduceFlashing)) return;
            _hitFlashAt = now;
            _crosshair.FlashHit(1f);
        }

        private void OnAimChanged(bool aiming) => _btnAim.EnableInClassList("rf-button--active", aiming);

        // An exception here would repeat every frame: it switches this off once and is listed on the boot overlay.
        private void Update()
        {
            try { UpdateFrame(); }
            catch (System.Exception e) { BootDiagnostics.FrameFault(this, "HudController.Update", e); }
        }

        private void UpdateFrame()
        {
            if (_doc != null) UiDocuments.Fit(_doc.panelSettings);
            if (_toast != null && _toastUntil > 0f && Time.unscaledTime > _toastUntil)
            {
                _toastUntil = 0f;
                Set(_toast, false);
            }
            bool stick = _walks && (_shownStick || MoveStick.Wanted);
            if (stick != _shownStick)
            {
                _shownStick = stick;
                _hud.EnableInClassList("rf-walks", stick);
            }
            if (_weapon == null || !Playing) return;

            // No crosshair while the weapon is locked: the countdown stands there, and a player who is down can't fire.
            if (_weapon.enabled != _shownCrosshair)
            {
                _shownCrosshair = _weapon.enabled;
                Set(_crosshair, _shownCrosshair);
            }

            int mag = _weapon.AmmoInMag;
            if (mag != _shownMag)
            {
                _shownMag = mag;
                _ammoMag.text = Numbers[Mathf.Clamp(mag, 0, Numbers.Length - 1)];
                bool low = AmmoReadout.IsLow(mag, _weapon.Stats.MagazineSize);
                if (low != _shownLow)
                {
                    _shownLow = low;
                    _ammoRoot.EnableInClassList("rf-ammo-low", low);
                }
            }
            int reserve = _weapon.InfiniteReserve ? -2 : _weapon.AmmoReserve;
            if (reserve != _shownReserve)
            {
                _shownReserve = reserve;
                _ammoReserve.text = reserve == -2 ? "/ INF" : "/ " + Numbers[Mathf.Clamp(reserve, 0, Numbers.Length - 1)];
            }

            UpdateAmmoCues(mag);
            bool reloading = _weapon.IsReloading;
            if (reloading) _reloadFill.style.width = Length.Percent(_weapon.ReloadProgress * 100f);
            if (reloading != _shownReloading)
            {
                _shownReloading = reloading;
                _reloadBar.EnableInClassList("rf-hidden", !reloading);
            }

            // Spread cone to pixels: tan(spread) / tan(halfFov) * half screen height in panel units.
            float halfFov = _worldCamera.fieldOfView * 0.5f * Mathf.Deg2Rad;
            float panelHalfH = _doc.rootVisualElement.layout.height * 0.5f;
            float gap = Mathf.Tan(_weapon.CurrentSpread * Mathf.Deg2Rad) / Mathf.Tan(halfFov) * panelHalfH;
            _crosshair.SetGap(Mathf.Clamp(gap + 6f, 6f, 120f));
            _crosshair.TickHitFlash(Time.deltaTime);
        }

        /// <summary>
        /// The crosshair as it stands, for recordings that leave the HUD out: from its middle to its ticks in the panel's
        /// units (less than 0 while there is none), such a unit in heights of the screen, and how bright its hit mark is.
        /// </summary>
        public void ReadCrosshair(out float gap, out float unit, out float hit)
        {
            float high = _doc.rootVisualElement.layout.height;
            bool shown = high > 0f && _shownCrosshair && !_hud.ClassListContains("rf-hidden") && !_hud.ClassListContains("rf-out");
            gap = shown ? _crosshair.Gap : -1f;
            unit = shown ? 1f / high : 0f;
            hit = _crosshair.HitFlash;
        }

        /// <summary>Low-ammo prompt under the crosshair, and RELOAD dimmed while it would do nothing.</summary>
        private void UpdateAmmoCues(int mag)
        {
            int size = _weapon.Stats.MagazineSize;
            bool canReload = _weapon.InfiniteReserve || _weapon.AmmoReserve > 0;
            ShowAmmoPrompt(AmmoReadout.Prompt(mag, size, _weapon.IsReloading, canReload));
            bool useful = AmmoReadout.ReloadUseful(mag, size, canReload);
            if (useful == _shownReloadUseful) return;
            _shownReloadUseful = useful;
            _btnReload.EnableInClassList("rf-button--idle", !useful);
        }

        private void ShowAmmoPrompt(AmmoPrompt prompt)
        {
            if (prompt == _shownPrompt) return;
            _shownPrompt = prompt;
            _ammoPrompt.text = AmmoReadout.Text(prompt);
            _ammoPrompt.EnableInClassList("rf-ammo-prompt--empty", prompt != AmmoPrompt.Low);
            Set(_ammoPrompt, prompt != AmmoPrompt.None);
        }

        private static void Set(VisualElement el, bool visible) => el.EnableInClassList("rf-hidden", !visible);

        private static string[] BuildNumbers(int max)
        {
            var arr = new string[max + 1];
            for (int i = 0; i <= max; i++) arr[i] = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return arr;
        }
    }
}
