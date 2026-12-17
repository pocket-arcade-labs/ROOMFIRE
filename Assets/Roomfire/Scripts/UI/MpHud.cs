using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI
{
    /// <summary>One row of the lobby roster or the results board.</summary>
    public struct MpRosterEntry
    {
        public string Name;
        public Roomfire.Core.Team Team;
        public bool IsLocal;
        public int Kills, Deaths, Score;
    }

    /// <summary>
    /// Same-room multiplayer overlay (spec §5): home, host lobby with the join QR, the origin
    /// marker at a fixed physical size, client scanning, match HUD, death and results.
    /// The view only: <see cref="Roomfire.Multiplayer.MpFlow"/> decides what is shown.
    /// Match values are rewritten only when they change.
    /// </summary>
    public sealed class MpHud : MonoBehaviour
    {
        private const float HitmarkerSeconds = 0.18f;
        private const float FeedSeconds = 5f;
        private const int FeedLines = 3;
        private const float FallbackDpi = 460f;

        public enum Screen { None, Home, Lobby, Marker, Scan, Wait, Match, Over }

        private UIDocument _doc;
        private SafeArea _safe;
        private Button _overRecap;
        private VisualElement _root, _qr, _players, _waitPlayers, _markerImage, _board, _healthFill, _hitmarker, _holdFill, _dead;
        private VisualElement _home, _lobby, _marker, _scan, _wait, _match, _over;
        private Label _homeNote, _code, _mode, _lobbyNote, _scanTitle, _scanText, _waitText, _scoreA, _scoreB, _scoreALabel, _scoreBLabel;
        private Label _clock, _modeTag, _health, _protected, _deadTitle, _deadBy, _deadHint, _overTitle, _overMvp;
        private VisualElement _scoreABox, _scoreBBox, _interact, _interactFill;
        private Label _objective, _interactLabel, _level, _overXp, _overcharge, _lobbyWeapon, _lobbyClass, _waitWeapon, _waitClass;
        private VisualElement _overXpFill;
        private readonly Button[] _streaks = new Button[4];
        private int _shownStreakMask = -1;
        private bool _shownOvercharge;
        private int _interactPointer = -1;
        private bool _shownInteract;
        private Button _start;
        private TextField _name;
        private readonly Label[] _feed = new Label[FeedLines];
        private readonly float[] _feedUntil = new float[FeedLines];
        private float _hitUntil;
        private int _shownHealth = -1, _shownA = int.MinValue, _shownB = int.MinValue, _shownClock = -1;
        private bool _shownProtected, _shownTeams = true;
        private static string[] _clockText;

        public Screen Current { get; private set; }
        public string PlayerName => _name.value;

        public event Action HostRequested, JoinRequested, BackRequested;
        public event Action<int> ModeStepRequested;
        public event Action ShowMarkerRequested, MarkerDoneRequested, StartRequested, CloseRequested;
        /// <summary>The S&amp;D hold button was pressed (true) or released (false).</summary>
        public event Action<bool> InteractHeld;
        public event Action<int> WeaponStepRequested;
        public event Action<Roomfire.Core.Killstreak> StreakRequested;
        public event Action ScanCancelRequested, RescanRequested, LeaveRequested, AgainRequested;
        /// <summary>WATCH RECAP on the results screen.</summary>
        public event Action RecapRequested;

        public void Init(GameConfig config)
        {
            _doc = gameObject.AddComponent<UIDocument>();
            _doc.panelSettings = config.PanelSettings;
            _doc.sortingOrder = 6;
            _doc.visualTreeAsset = Resources.Load<VisualTreeAsset>("UI/MpHud");
            var root = _doc.rootVisualElement;
            foreach (var s in config.Styles) if (s != null) root.styleSheets.Add(s);
            var own = Resources.Load<StyleSheet>("UI/MpHud");
            if (own != null) root.styleSheets.Add(own);
            _safe = SafeArea.Attach(_doc);

            _root = root.Q("mp");
            _home = root.Q("mp-home");
            _lobby = root.Q("mp-lobby");
            _marker = root.Q("mp-marker");
            _scan = root.Q("mp-scan");
            _wait = root.Q("mp-wait");
            _match = root.Q("mp-match");
            _over = root.Q("mp-over");
            _dead = root.Q("mp-dead");

            _name = root.Q<TextField>("mp-name");
            _qr = root.Q("mp-qr");
            _players = root.Q("mp-players");
            _waitPlayers = root.Q("mp-wait-players");
            _markerImage = root.Q("mp-marker-image");
            _board = root.Q("mp-board");
            _healthFill = root.Q("mp-health-fill");
            _hitmarker = root.Q("mp-hitmarker");
            _safe.Changed += CentreHitmarker;
            CentreHitmarker();
            _holdFill = root.Q("mp-hold-fill");
            _scoreABox = root.Q("mp-score-a");
            _scoreBBox = root.Q("mp-score-b");
            _start = root.Q<Button>("mp-start");
            _homeNote = root.Q<Label>("mp-home-note");
            _code = root.Q<Label>("mp-code");
            _mode = root.Q<Label>("mp-mode");
            _lobbyNote = root.Q<Label>("mp-lobby-note");
            _scanTitle = root.Q<Label>("mp-scan-title");
            _scanText = root.Q<Label>("mp-scan-text");
            _waitText = root.Q<Label>("mp-wait-text");
            _scoreA = root.Q<Label>("mp-score-a-value");
            _scoreB = root.Q<Label>("mp-score-b-value");
            _scoreALabel = root.Q<Label>("mp-score-a-label");
            _scoreBLabel = root.Q<Label>("mp-score-b-label");
            _clock = root.Q<Label>("mp-clock");
            _modeTag = root.Q<Label>("mp-mode-tag");
            _health = root.Q<Label>("mp-health");
            _protected = root.Q<Label>("mp-protected");
            _deadTitle = root.Q<Label>("mp-dead-title");
            _deadBy = root.Q<Label>("mp-dead-by");
            _deadHint = root.Q<Label>("mp-dead-hint");
            _overTitle = root.Q<Label>("mp-over-title");
            _overMvp = root.Q<Label>("mp-over-mvp");
            for (int i = 0; i < FeedLines; i++) _feed[i] = root.Q<Label>("mp-feed-" + i);
            _objective = root.Q<Label>("mp-objective");
            _level = root.Q<Label>("mp-level");
            _overXp = root.Q<Label>("mp-over-xp");
            _overXpFill = root.Q("mp-over-xp-fill");
            _overcharge = root.Q<Label>("mp-overcharge");
            _lobbyWeapon = root.Q<Label>("mp-lobby-weapon");
            _lobbyClass = root.Q<Label>("mp-lobby-weapon-class");
            _waitWeapon = root.Q<Label>("mp-wait-weapon");
            _waitClass = root.Q<Label>("mp-wait-weapon-class");
            foreach (var n in new[] { "lobby", "wait" })
            {
                root.Q<Button>("mp-" + n + "-weapon-prev").clicked += () => WeaponStepRequested?.Invoke(-1);
                root.Q<Button>("mp-" + n + "-weapon-next").clicked += () => WeaponStepRequested?.Invoke(1);
            }
            for (int k = 1; k <= 3; k++)
            {
                var kind = (Roomfire.Core.Killstreak)k;
                _streaks[k] = root.Q<Button>("mp-streak-" + k);
                _streaks[k].clicked += () => StreakRequested?.Invoke(kind);
            }
            _interact = root.Q("mp-interact");
            _interactFill = root.Q("mp-interact-fill");
            _interactLabel = root.Q<Label>("mp-interact-label");
            _interact.RegisterCallback<PointerDownEvent>(e =>
            {
                _interactPointer = e.pointerId;
                _interact.CapturePointer(e.pointerId);
                _interact.AddToClassList("rf-mp__interact--pressed");
                InteractHeld?.Invoke(true);
            });
            _interact.RegisterCallback<PointerUpEvent>(e => ReleaseInteract(e.pointerId));
            _interact.RegisterCallback<PointerCancelEvent>(e => ReleaseInteract(e.pointerId));
            _interact.RegisterCallback<PointerCaptureOutEvent>(_ => ReleaseInteract(_interactPointer));

            root.Q<Button>("mp-host").clicked += () => HostRequested?.Invoke();
            root.Q<Button>("mp-join").clicked += () => JoinRequested?.Invoke();
            root.Q<Button>("mp-home-back").clicked += () => BackRequested?.Invoke();
            root.Q<Button>("mp-mode-prev").clicked += () => ModeStepRequested?.Invoke(-1);
            root.Q<Button>("mp-mode-next").clicked += () => ModeStepRequested?.Invoke(1);
            root.Q<Button>("mp-show-marker").clicked += () => ShowMarkerRequested?.Invoke();
            root.Q<Button>("mp-marker-done").clicked += () => MarkerDoneRequested?.Invoke();
            _start.clicked += () => StartRequested?.Invoke();
            root.Q<Button>("mp-close").clicked += () => CloseRequested?.Invoke();
            root.Q<Button>("mp-scan-cancel").clicked += () => ScanCancelRequested?.Invoke();
            root.Q<Button>("mp-rescan").clicked += () => RescanRequested?.Invoke();
            root.Q<Button>("mp-leave").clicked += () => LeaveRequested?.Invoke();
            root.Q<Button>("mp-over-lobby").clicked += () => AgainRequested?.Invoke();
            _overRecap = root.Q<Button>("mp-over-recap");
            _overRecap.clicked += () => RecapRequested?.Invoke();
            root.Q<Button>("mp-over-leave").clicked += () => LeaveRequested?.Invoke();

            Show(Screen.None);
        }

        // ------------------------------------------------------------------ screens

        public void Show(Screen s)
        {
            Current = s;
            Set(_home, s == Screen.Home);
            Set(_lobby, s == Screen.Lobby);
            Set(_marker, s == Screen.Marker);
            Set(_scan, s == Screen.Scan);
            Set(_wait, s == Screen.Wait);
            Set(_match, s == Screen.Match);
            Set(_over, s == Screen.Over);
            if (s != Screen.Match) Set(_dead, false);
            // Full-screen panels get a backdrop (which also takes touches); the match HUD and the
            // camera scan pass touches through.
            _root.pickingMode = PickingMode.Ignore;
            _safe.SetBackdrop(s == Screen.Marker ? SafeArea.BackdropLight
                : s == Screen.Home || s == Screen.Lobby || s == Screen.Wait || s == Screen.Over ? SafeArea.Backdrop
                : null);
            if (s == Screen.Match)
            {
                _shownStreakMask = -1;
                _shownOvercharge = true;
                SetStreaks(0, false);
                _shownHealth = _shownClock = -1;
                _shownA = _shownB = int.MinValue;
                for (int i = 0; i < FeedLines; i++) { _feed[i].text = ""; _feedUntil[i] = 0f; _feed[i].AddToClassList("rf-mp__feed-line--empty"); }
            }
        }

        /// <summary>The hit marker frames the crosshair, which sits on the screen centre, not the safe area's.</summary>
        private void CentreHitmarker()
        {
            var offset = _safe.CentreOffset;
            _hitmarker.style.translate = new Translate(offset.x, offset.y);
        }

        private static void Set(VisualElement e, bool on) => e.EnableInClassList("rf-hidden", !on);

        public void ShowHome(string name, string note = "")
        {
            _name.SetValueWithoutNotify(name);
            _homeNote.text = note;
            Show(Screen.Home);
        }

        public void ShowLobby(Texture2D qr, string code)
        {
            _qr.style.backgroundImage = new StyleBackground(qr);
            _code.text = "ROOM " + code;
            _lobbyNote.text = "";
            Show(Screen.Lobby);
        }

        public void SetHomeNote(string text) => _homeNote.text = text;
        public void SetLobbyNote(string text) => _lobbyNote.text = text;
        public void SetMode(string text) => _mode.text = text;
        public void SetStartEnabled(bool on) => _start.SetEnabled(on);

        public void SetRoster(IReadOnlyList<MpRosterEntry> players)
        {
            Fill(_players, players);
            Fill(_waitPlayers, players);
        }

        private static void Fill(VisualElement box, IReadOnlyList<MpRosterEntry> players)
        {
            box.Clear();
            for (int i = 0; i < players.Count; i++)
            {
                var p = players[i];
                var chip = new Label(p.IsLocal ? p.Name + " (YOU)" : p.Name);
                chip.AddToClassList("rf-mp__player");
                if (p.Team == Roomfire.Core.Team.Alpha) chip.AddToClassList("rf-mp__player--alpha");
                else if (p.Team == Roomfire.Core.Team.Bravo) chip.AddToClassList("rf-mp__player--bravo");
                box.Add(chip);
            }
        }

        /// <summary>Host: white screen with the origin marker drawn exactly <paramref name="widthMeters"/> wide.</summary>
        public void ShowMarker(Texture2D marker, float widthMeters)
        {
            Show(Screen.Marker);
            _markerImage.style.backgroundImage = new StyleBackground(marker);
            float dpi = UnityEngine.Screen.dpi > 50f ? UnityEngine.Screen.dpi : FallbackDpi;
            float pixels = widthMeters / 0.0254f * dpi;
            // Panel points per screen pixel, from the laid-out root (the panel scales to the reference width).
            float rootWidth = _doc.rootVisualElement.resolvedStyle.width;
            float pointsPerPixel = rootWidth > 1f && !float.IsNaN(rootWidth) ? rootWidth / Mathf.Max(1, UnityEngine.Screen.width) : 1f;
            float size = pixels * pointsPerPixel;
            _markerImage.style.width = size;
            _markerImage.style.height = size;
        }

        public void ShowScan(string title, string text)
        {
            _scanTitle.text = title;
            _scanText.text = text;
            Show(Screen.Scan);
        }

        public void SetScanText(string text) => _scanText.text = text;

        public void ShowWait(string text)
        {
            _waitText.text = text;
            Show(Screen.Wait);
        }

        public void SetWaitText(string text) => _waitText.text = text;

        // ------------------------------------------------------------------ match

        public void SetMatchHeader(string modeTag, bool teams, string labelA, string labelB)
        {
            _modeTag.text = modeTag;
            _scoreALabel.text = labelA;
            _scoreBLabel.text = labelB;
            if (teams != _shownTeams)
            {
                _shownTeams = teams;
                _scoreABox.EnableInClassList("rf-mp__score--alpha", teams);
                _scoreBBox.EnableInClassList("rf-mp__score--bravo", teams);
            }
        }

        /// <summary>Per-frame values. <paramref name="clockSeconds"/> &lt; 0 hides the clock.</summary>
        public void SetMatch(int scoreA, int scoreB, int clockSeconds, float health, bool isProtected)
        {
            if (scoreA != _shownA) { _shownA = scoreA; _scoreA.text = NumberText.Get(Mathf.Max(0, scoreA)); }
            if (scoreB != _shownB) { _shownB = scoreB; _scoreB.text = NumberText.Get(Mathf.Max(0, scoreB)); }
            if (clockSeconds != _shownClock)
            {
                _shownClock = clockSeconds;
                _clock.text = ClockText(clockSeconds);
            }
            int h = Mathf.CeilToInt(health);
            if (h != _shownHealth)
            {
                _shownHealth = h;
                _health.text = NumberText.Get(Mathf.Clamp(h, 0, 999));
                _healthFill.style.width = Length.Percent(Mathf.Clamp(h, 0, 100));
                _root.EnableInClassList("rf-mp--hurt", h < 35);
            }
            if (isProtected != _shownProtected)
            {
                _shownProtected = isProtected;
                _protected.EnableInClassList("rf-hidden", !isProtected);
            }
        }

        private static string ClockText(int s)
        {
            if (s < 0) return "--:--";
            if (_clockText == null)
            {
                _clockText = new string[3600];
                for (int i = 0; i < _clockText.Length; i++) _clockText[i] = (i / 60).ToString("00") + ":" + (i % 60).ToString("00");
            }
            return s < _clockText.Length ? _clockText[s] : "59:59";
        }

        private void ReleaseInteract(int pointerId)
        {
            if (_interactPointer < 0 || pointerId != _interactPointer) return;
            if (_interact.HasPointerCapture(pointerId)) _interact.ReleasePointer(pointerId);
            _interactPointer = -1;
            _interact.RemoveFromClassList("rf-mp__interact--pressed");
            InteractHeld?.Invoke(false);
        }

        /// <summary>Objective status line; null hides it. Callers pass a new string only when it changes.</summary>
        public void SetObjective(string text)
        {
            bool on = !string.IsNullOrEmpty(text);
            _objective.EnableInClassList("rf-hidden", !on);
            if (on && _objective.text != text) _objective.text = text;
        }

        /// <summary>S&amp;D hold button: shown with a label and progress, or hidden (which also releases it).</summary>
        public void SetInteract(bool visible, string label, float progress)
        {
            if (visible != _shownInteract)
            {
                _shownInteract = visible;
                _interact.EnableInClassList("rf-hidden", !visible);
                if (!visible) ReleaseInteract(_interactPointer);
            }
            if (!visible) return;
            if (_interactLabel.text != label) _interactLabel.text = label;
            _interactFill.style.width = Length.Percent(Mathf.Clamp01(progress) * 100f);
        }

        public void SetLevel(string text) => _level.text = text;

        public void SetWeapon(string name, string weaponClass)
        {
            _lobbyWeapon.text = _waitWeapon.text = name;
            _lobbyClass.text = _waitClass.text = weaponClass;
        }

        /// <summary>Earned killstreak buttons (bit per kind) and the Overcharge label.</summary>
        public void SetStreaks(int mask, bool overcharged)
        {
            if (mask != _shownStreakMask)
            {
                _shownStreakMask = mask;
                for (int k = 1; k <= 3; k++) _streaks[k].EnableInClassList("rf-hidden", (mask & (1 << k)) == 0);
            }
            if (overcharged != _shownOvercharge)
            {
                _shownOvercharge = overcharged;
                _overcharge.EnableInClassList("rf-hidden", !overcharged);
            }
        }

        public void PushFeed(string line)
        {
            for (int i = FeedLines - 1; i > 0; i--)
            {
                _feed[i].text = _feed[i - 1].text;
                _feedUntil[i] = _feedUntil[i - 1];
                _feed[i].EnableInClassList("rf-mp__feed-line--empty", _feedUntil[i] <= 0f);
            }
            _feed[0].text = line;
            _feedUntil[0] = Time.unscaledTime + FeedSeconds;
            _feed[0].RemoveFromClassList("rf-mp__feed-line--empty");
        }

        public void ShowHitmarker(bool kill)
        {
            _hitUntil = Time.unscaledTime + (kill ? HitmarkerSeconds * 2f : HitmarkerSeconds);
            _hitmarker.AddToClassList("rf-mp__hitmarker--on");
            _hitmarker.EnableInClassList("rf-mp__hitmarker--kill", kill);
        }

        public void ShowDead(string title, string by, string hint)
        {
            _deadTitle.text = title;
            _deadBy.text = by;
            _deadHint.text = hint;
            Set(_dead, true);
        }

        public void SetDeadHint(string hint) { if (_deadHint.text != hint) _deadHint.text = hint; }

        public void SetHold(float progress) => _holdFill.style.width = Length.Percent(Mathf.Clamp01(progress) * 100f);

        public void HideDead() => Set(_dead, false);

        // ------------------------------------------------------------------ results

        /// <summary>
        /// Results. BACK TO ROOM takes the host to the lobby and a client to the waiting screen, where
        /// both can change weapon; <paramref name="recap"/> shows WATCH RECAP (a recap is being built).
        /// </summary>
        public void ShowOver(string title, string mvp, string xp, float levelProgress, IReadOnlyList<MpRosterEntry> rows, bool recap)
        {
            _overTitle.text = title;
            _overMvp.text = mvp;
            _overXp.text = xp;
            _overXpFill.style.width = Length.Percent(Mathf.Clamp01(levelProgress) * 100f);
            _board.Clear();
            _board.Add(Row("PLAYER", "K", "D", "SCORE", false, Roomfire.Core.Team.None));
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                _board.Add(Row(r.Name, NumberText.Get(r.Kills), NumberText.Get(r.Deaths), NumberText.Get(Mathf.Max(0, r.Score)), r.IsLocal, r.Team));
            }
            _overRecap.EnableInClassList("rf-hidden", !recap);
            Show(Screen.Over);
        }

        private static VisualElement Row(string name, string k, string d, string score, bool me, Roomfire.Core.Team team)
        {
            var row = new VisualElement();
            row.AddToClassList("rf-mp__row");
            if (me) row.AddToClassList("rf-mp__row--me");
            if (team == Roomfire.Core.Team.Alpha) row.AddToClassList("rf-mp__row--alpha");
            else if (team == Roomfire.Core.Team.Bravo) row.AddToClassList("rf-mp__row--bravo");
            row.Add(Cell(name, true));
            row.Add(Cell(k, false));
            row.Add(Cell(d, false));
            row.Add(Cell(score, false));
            return row;
        }

        private static Label Cell(string text, bool name)
        {
            var l = new Label(text);
            l.AddToClassList("rf-mp__cell");
            if (name) l.AddToClassList("rf-mp__cell--name");
            return l;
        }

        private void Update()
        {
            float now = Time.unscaledTime;
            if (_hitUntil > 0f && now >= _hitUntil)
            {
                _hitUntil = 0f;
                _hitmarker.RemoveFromClassList("rf-mp__hitmarker--on");
            }
            for (int i = 0; i < FeedLines; i++)
            {
                if (_feedUntil[i] > 0f && now >= _feedUntil[i])
                {
                    _feedUntil[i] = 0f;
                    _feed[i].AddToClassList("rf-mp__feed-line--empty");
                }
            }
        }
    }
}
