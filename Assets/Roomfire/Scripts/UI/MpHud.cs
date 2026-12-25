using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using Roomfire.UI.V2;

namespace Roomfire.UI
{
    /// <summary>One row of the lobby roster or the results board.</summary>
    public struct MpRosterEntry
    {
        public string Name;
        public Roomfire.Core.Team Team;
        public bool IsLocal, IsHost;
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
        private const float FeedSeconds = 5f;
        /// <summary>A number of the countdown, from the moment it shows until it has faded (cue sheet, match.countdown).</summary>
        private const float CountSeconds = 0.9f;
        private const int FeedLines = 3;
        private const float FallbackDpi = 460f;

        public enum Screen { None, Home, Lobby, Marker, Scan, Wait, Match, Over, Bases }

        private UIDocument _doc;
        private SafeArea _safe;
        private Button _overRecap;
        private RfIcon _markerIcon;
        private Label _markerTitle, _markerText;
        private VisualElement _root, _qr, _players, _waitPlayers, _markerImage, _board, _healthFill, _holdFill, _holdTrack, _dead;
        private HitMarker _hitmarker;
        private PlayerTagLayer _tags;
        private DamageArcs _damage;
        private WayMarks _ways;
        private VisualElement _home, _lobby, _marker, _scan, _wait, _match, _over;
        private Label _homeNote, _code, _mode, _lobbyNote, _scanTitle, _scanText, _waitText, _scoreOwn, _scoreOther, _scoreOwnLabel, _scoreOtherLabel;
        private Label _clock, _modeTag, _health, _protected, _count, _deadTitle, _deadBy, _deadHint, _overTitle, _overMvp;
        private VisualElement _scoreOwnBox, _scoreOtherBox, _interact, _interactFill;
        private Label _objective, _interactLabel, _level, _overXp, _overcharge, _lobbyWeapon, _lobbyClass, _waitWeapon, _waitClass;
        private VisualElement _overXpFill;
        private readonly Button[] _streaks = new Button[4];
        private int _shownStreakMask = -1;
        private bool _shownOvercharge;
        private int _interactPointer = -1;
        private bool _shownInteract;
        private Button _start, _watchNext;
        private TextField _name;
        private readonly Label[] _feed = new Label[FeedLines];
        private readonly float[] _feedUntil = new float[FeedLines];
        private readonly bool[] _feedMine = new bool[FeedLines];
        private int _shownHealth = -1, _shownA = int.MinValue, _shownB = int.MinValue, _shownClock = -1;
        private bool _shownProtected;
        private int _shownCount = Roomfire.Core.MatchCountdown.None;
        /// <summary>The viewer is on Bravo: Bravo's score goes on the first (own) plate.</summary>
        private bool _bravoFirst;
        private static string[] _clockText;

        public Screen Current { get; private set; }
        /// <summary>Friend-or-foe plates over the other players; <see cref="Roomfire.Multiplayer.MpFlow"/> places them each frame.</summary>
        public PlayerTagLayer Tags => _tags;
        /// <summary>Damage arcs toward attackers and the edge flash; ticked by the flow with the camera.</summary>
        public DamageArcs Damage => _damage;
        /// <summary>Which way to turn for the places of the match that are out of the picture.</summary>
        public WayMarks Ways => _ways;
        public string PlayerName => _menu != null && _menu.Ready ? _menu.Menu.State.PlayerName : _name.value;

        private MenuView _menu;
        /// <summary>A mode was picked by name (v2 menus).</summary>
        public event Action<Roomfire.Core.GameModeKind> ModePicked;
        /// <summary>A weapon was picked by id (v2 menus).</summary>
        public event Action<int> WeaponPicked;

        /// <summary>
        /// Shows home, the lobby, scanning, the wait and the results on the v2 menus. The codes and the
        /// match stay here, and so do this document's own versions of the others, as the fallback.
        /// </summary>
        public void UseMenu(MenuView menu)
        {
            _menu = menu;
            var m = menu.Menu;
            m.HostRequested += () => HostRequested?.Invoke();
            m.JoinRequested += () => JoinRequested?.Invoke();
            m.MarkerRequested += () => ShowMarkerRequested?.Invoke();
            m.CodeRequested += () => ShowCodeRequested?.Invoke();
            m.StartRequested += () => StartRequested?.Invoke();
            m.RescanRequested += () => RescanRequested?.Invoke();
            m.BasesRequested += () => BasesRequested?.Invoke();
            m.BaseRequested += () => BaseRequested?.Invoke();
            m.LeaveRoomRequested += () => LeaveRequested?.Invoke();
            m.AgainRequested += () => AgainRequested?.Invoke();
            m.RecapRequested += () => RecapRequested?.Invoke();
            m.ModePicked += k => ModePicked?.Invoke(k);
            m.WeaponPicked += id => WeaponPicked?.Invoke(id);
            m.BackRequested += id =>
            {
                if (id == RfMenu.Scan) ScanCancelRequested?.Invoke();
                else if (id == RfMenu.Bases) BaseBackRequested?.Invoke();
                else BackRequested?.Invoke();
            };
        }

        /// <summary>The phone's back button on the only view here that is neither menu nor match, a code: as DONE.</summary>
        public void Back()
        {
            if (Current == Screen.Marker) MarkerDoneRequested?.Invoke();
        }

        private static string MenuScreen(Screen s)
        {
            switch (s)
            {
                case Screen.Home: return RfMenu.Friends;
                case Screen.Lobby:
                case Screen.Wait: return RfMenu.Lobby;
                case Screen.Scan: return RfMenu.Scan;
                case Screen.Bases: return RfMenu.Bases;
                case Screen.Over: return RfMenu.Results;
                default: return null;
            }
        }

        // The menus' copy of what the setters below wrote; drawn when one of these screens is up.
        private void Sync(Action<RfMenuState> write)
        {
            if (_menu == null || !_menu.Ready) return;
            write(_menu.Menu.State);
            if (_menu.Menu.Flow != null && _menu.Menu.Flow == MenuScreen(Current)) _menu.Menu.Refresh();
        }

        private static void Copy(RfMenuState s, IReadOnlyList<MpRosterEntry> rows)
        {
            s.Players.Clear();
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                s.Players.Add(new RfMenuPlayer { Name = r.Name, Team = r.Team, IsLocal = r.IsLocal, IsHost = r.IsHost, Kills = r.Kills, Deaths = r.Deaths, Score = r.Score });
            }
        }

        public event Action HostRequested, JoinRequested, BackRequested;
        public event Action<int> ModeStepRequested;
        public event Action ShowMarkerRequested, MarkerDoneRequested, StartRequested, CloseRequested;
        /// <summary>The host: the join code as large as the screen (v2 menus).</summary>
        public event Action ShowCodeRequested;
        /// <summary>The S&amp;D hold button was pressed (true) or released (false).</summary>
        public event Action<bool> InteractHeld;
        public event Action<int> WeaponStepRequested;
        /// <summary>Out for the round: on to the next teammate.</summary>
        public event Action WatchNextRequested;
        public event Action<Roomfire.Core.Killstreak> StreakRequested;
        public event Action ScanCancelRequested, RescanRequested, LeaveRequested, AgainRequested;
        /// <summary>The host (v2 menus): place the bases; put one where the camera points; back while placing.</summary>
        public event Action BasesRequested, BaseRequested, BaseBackRequested;
        /// <summary>WATCH RECAP on the results screen.</summary>
        public event Action RecapRequested;

        public void Init(GameConfig config)
        {
            enabled = false; // no Update until Init has finished: a half-built view would throw every frame
            _doc = UiDocuments.Add(this, config.PanelSettings, 6, "UI/MpHud");
            var root = _doc.rootVisualElement;
            foreach (var s in config.Styles) if (s != null) root.styleSheets.Add(s);
            var own = Roomfire.UI.V2.RfTheme.Sheet("UI/MpHud");
            if (own != null) root.styleSheets.Add(own);
            _safe = SafeArea.Attach(_doc);
            ColorScheme.Attach(root);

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
            _markerIcon = root.Q<RfIcon>("mp-marker-icon");
            _markerTitle = root.Q<Label>("mp-marker-title");
            _markerText = root.Q<Label>("mp-marker-text");
            _board = root.Q("mp-board");
            _healthFill = root.Q("mp-health-fill");
            _hitmarker = root.Q<HitMarker>("mp-hitmarker");
            _tags = root.Q<PlayerTagLayer>("mp-tags");
            _damage = root.Q<DamageArcs>("mp-damage");
            _ways = root.Q<WayMarks>("mp-ways");
            _holdFill = root.Q("mp-hold-fill");
            _holdTrack = root.Q("mp-hold-track");
            _watchNext = root.Q<Button>("mp-dead-next");
            _watchNext.clicked += () => WatchNextRequested?.Invoke();
            _scoreOwnBox = root.Q("mp-score-own");
            _scoreOtherBox = root.Q("mp-score-other");
            _start = root.Q<Button>("mp-start");
            _homeNote = root.Q<Label>("mp-home-note");
            _code = root.Q<Label>("mp-code");
            _mode = root.Q<Label>("mp-mode");
            _lobbyNote = root.Q<Label>("mp-lobby-note");
            _scanTitle = root.Q<Label>("mp-scan-title");
            _scanText = root.Q<Label>("mp-scan-text");
            _waitText = root.Q<Label>("mp-wait-text");
            _scoreOwn = root.Q<Label>("mp-score-own-value");
            _scoreOther = root.Q<Label>("mp-score-other-value");
            _scoreOwnLabel = root.Q<Label>("mp-score-own-label");
            _scoreOtherLabel = root.Q<Label>("mp-score-other-label");
            _clock = root.Q<Label>("mp-clock");
            _modeTag = root.Q<Label>("mp-mode-tag");
            _health = root.Q<Label>("mp-health");
            _protected = root.Q<Label>("mp-protected");
            _count = root.Q<Label>("mp-count");
            _safe.Changed += CentreOnCrosshair;
            CentreOnCrosshair();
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
            enabled = true;
        }

        // ------------------------------------------------------------------ screens

        public void Show(Screen s)
        {
            Current = s;
            string id = MenuScreen(s);
            bool v2 = false;
            if (_menu != null)
            {
                if (id != null)
                {
                    if (s == Screen.Lobby || s == Screen.Wait) _menu.Menu.State.IsHost = s == Screen.Lobby;
                    if (s == Screen.Scan) _menu.Menu.State.IsHost = false; // only guests scan
                    v2 = _menu.TryShow(id);
                }
                else if (s != Screen.None || (_menu.Menu.Flow != RfMenu.Home && _menu.Menu.Flow != RfMenu.Safety)) _menu.Hide();
            }
            Set(_home, !v2 && s == Screen.Home);
            Set(_lobby, !v2 && s == Screen.Lobby);
            Set(_marker, s == Screen.Marker);
            Set(_scan, !v2 && s == Screen.Scan);
            Set(_wait, !v2 && s == Screen.Wait);
            Set(_match, s == Screen.Match);
            Set(_over, !v2 && s == Screen.Over);
            if (s != Screen.Match)
            {
                Set(_dead, false);
                _hitmarker.Clear();
                _tags.HideAll();
                _damage.Clear();
                _ways.Clear();
            }
            // Full-screen panels get a backdrop (which also takes touches); the match HUD and the
            // camera scan pass touches through.
            _root.pickingMode = PickingMode.Ignore;
            Bright(s == Screen.Marker);
            _safe.SetBackdrop(s == Screen.Marker ? SafeArea.BackdropLight
                : !v2 && (s == Screen.Home || s == Screen.Lobby || s == Screen.Wait || s == Screen.Over) ? SafeArea.Backdrop
                : null);
            if (s == Screen.Match)
            {
                _shownStreakMask = -1;
                _shownOvercharge = true;
                SetStreaks(0, false);
                _shownHealth = _shownClock = -1;
                _shownA = _shownB = int.MinValue;
                for (int i = 0; i < FeedLines; i++)
                {
                    _feed[i].text = "";
                    _feedUntil[i] = 0f;
                    _feedMine[i] = false;
                    _feed[i].AddToClassList("rf-mp__feed-line--empty");
                    _feed[i].RemoveFromClassList("rf-mp__feed-line--mine");
                }
            }
        }

        /// <summary>
        /// The hit marker, the spawn-protection label and the damage arcs are placed from the
        /// crosshair, which sits on the screen centre, not the safe area's; so are the marks for what
        /// is out of the picture, and the damage flash reaches the screen edges.
        /// </summary>
        private void CentreOnCrosshair()
        {
            var offset = _safe.CentreOffset;
            _hitmarker.style.translate = new Translate(offset.x, offset.y);
            _protected.style.translate = new Translate(0f, offset.y);
            _count.style.translate = new Translate(offset.x, offset.y);
            _damage.SetInsets(_safe.Left, _safe.Top, _safe.Right, _safe.Bottom);
            _ways.SetInsets(_safe.Left, _safe.Top, _safe.Right, _safe.Bottom);
        }

        private static void Set(VisualElement e, bool on) => e.EnableInClassList("rf-hidden", !on);

        private bool _bright;
#if UNITY_IOS && !UNITY_EDITOR
        private float _brightnessBefore;
#endif

        /// <summary>A code for another phone's camera is shown as bright as the screen goes: a dimmed one can flicker in the picture.</summary>
        private void Bright(bool on)
        {
            if (_bright == on) return;
            _bright = on;
#if UNITY_IOS && !UNITY_EDITOR
            if (on) _brightnessBefore = UnityEngine.Screen.brightness;
            UnityEngine.Screen.brightness = on ? 1f : _brightnessBefore;
#elif UNITY_ANDROID && !UNITY_EDITOR
            // The window's own brightness; less than 0 is the player's setting again.
            using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
            activity.Call("runOnUiThread", new AndroidJavaRunnable(() =>
            {
                using (activity)
                using (var window = activity.Call<AndroidJavaObject>("getWindow"))
                using (var look = window.Call<AndroidJavaObject>("getAttributes"))
                {
                    look.Set("screenBrightness", on ? 1f : -1f);
                    window.Call("setAttributes", look);
                }
            }));
#endif
        }

        public void ShowHome(string name, string note = "")
        {
            _name.SetValueWithoutNotify(name);
            _homeNote.text = note;
            Sync(m => { m.PlayerName = name; m.FriendsNote = note; });
            Show(Screen.Home);
        }

        public void ShowLobby(Texture2D qr, string code)
        {
            _qr.style.backgroundImage = new StyleBackground(qr);
            _code.text = "ROOM " + code;
            _lobbyNote.text = "";
            Sync(m => { m.JoinQr = qr; m.RoomCode = code; m.RoomNote = ""; });
            Show(Screen.Lobby);
        }

        /// <summary>The lobby's join code, drawn anew because this phone's address changed.</summary>
        public void SetJoinCode(Texture2D qr)
        {
            _qr.style.backgroundImage = new StyleBackground(qr);
            Sync(m => m.JoinQr = qr);
        }

        public void SetHomeNote(string text)
        {
            _homeNote.text = text;
            Sync(m => m.FriendsNote = text);
        }
        public void SetLobbyNote(string text)
        {
            _lobbyNote.text = text;
            Sync(m => m.RoomNote = text);
        }

        /// <summary>Host: the sync code was shown once, and why the match cannot start yet (null when it can).</summary>
        public void SetStart(bool markerShown, string blocked) => Sync(m => { m.MarkerShown = markerShown; m.StartBlocked = blocked; });
        public void SetMode(string text, Roomfire.Core.GameModeKind mode)
        {
            _mode.text = text;
            Sync(m => m.Mode = mode);
        }
        public void SetStartEnabled(bool on) => _start.SetEnabled(on);

        public void SetRoster(IReadOnlyList<MpRosterEntry> players)
        {
            Fill(_players, players);
            Fill(_waitPlayers, players);
            Sync(m => Copy(m, players));
        }

        /// <summary>
        /// Roster chips: border in the ally or enemy colour as this phone sees it, and the fixed team
        /// name in the text so the colour is never the only cue.
        /// </summary>
        private static void Fill(VisualElement box, IReadOnlyList<MpRosterEntry> players)
        {
            box.Clear();
            var viewer = LocalTeam(players);
            for (int i = 0; i < players.Count; i++)
            {
                var p = players[i];
                string text = p.IsLocal ? p.Name + " (YOU)" : p.Name;
                if (p.Team != Roomfire.Core.Team.None) text += " \u00B7 " + TeamName(p.Team);
                var chip = new Label(text);
                chip.AddToClassList("rf-mp__player");
                var side = ColorScheme.Modifier(p.Team, viewer);
                if (side != null) chip.AddToClassList("rf-mp__player--" + side);
                box.Add(chip);
            }
        }

        private static Roomfire.Core.Team LocalTeam(IReadOnlyList<MpRosterEntry> players)
        {
            for (int i = 0; i < players.Count; i++) if (players[i].IsLocal) return players[i].Team;
            return Roomfire.Core.Team.None;
        }

        private static string TeamName(Roomfire.Core.Team team) => team == Roomfire.Core.Team.Bravo ? "BRAVO" : "ALPHA";

        /// <summary>Host: a code on a white screen, <paramref name="widthMeters"/> wide or as large as the screen lets it be.</summary>
        public void ShowCode(Texture2D code, float widthMeters, string icon, string title, string text)
        {
            Show(Screen.Marker);
            _markerImage.style.backgroundImage = new StyleBackground(code);
            _markerIcon.Icon = icon;
            _markerTitle.text = title;
            _markerText.text = text;
            float pixels = widthMeters / 0.0254f * Dpi;
            // Panel points per screen pixel, from the laid-out root (the panel scales to the reference width).
            float rootWidth = _doc.rootVisualElement.resolvedStyle.width;
            float pointsPerPixel = rootWidth > 1f && !float.IsNaN(rootWidth) ? rootWidth / Mathf.Max(1, UnityEngine.Screen.width) : 1f;
            float size = Mathf.Min(pixels, UnityEngine.Screen.height * LargestCode) * pointsPerPixel;
            _markerImage.style.width = size;
            _markerImage.style.height = size;
        }

        /// <summary>Another picture of the same size in the place of the code that is shown.</summary>
        public void SetCode(Texture2D code) => _markerImage.style.backgroundImage = new StyleBackground(code);

        /// <summary>A code takes at most this much of the screen's height: white has to stay round it.</summary>
        public const float LargestCode = 0.94f;

        public void SetCodeText(string text) => _markerText.text = text;

        /// <summary>The panel's own density where it is known: on Android Screen.dpi is a rounded class, and a code's size has to be right.</summary>
        private static float Dpi => ScreenDensity.Dpi > 50f ? ScreenDensity.Dpi : FallbackDpi;

        /// <summary>The main lens is about this far from the screen's top end, and this far from its middle line (metres).</summary>
        private const float LensFromEnd = 0.025f, LensFromMiddle = 0.015f;

        /// <summary>
        /// Where the marker's centre is on the glass as seen from the back camera's lens, in metres (x right, y up).
        /// The marker is centred in the safe area. The lens is near the phone's top end, which is on the left in
        /// LandscapeLeft and on the right in LandscapeRight, and on most models off the middle line towards the side
        /// that is up in LandscapeLeft. This is right to a centimetre or two; the models differ (DECISIONS 150).
        /// </summary>
        public static Vector2 MarkerFromLens()
        {
            float metres = 0.0254f / Dpi;
            float along = Mathf.Clamp(UnityEngine.Screen.width * metres * 0.5f - LensFromEnd, 0.02f, 0.06f);
            var lens = new Vector2(along, -LensFromMiddle) * (UnityEngine.Screen.orientation == ScreenOrientation.LandscapeRight ? 1f : -1f);
            var safe = UnityEngine.Screen.safeArea;
            if (safe.width < 1f || safe.height < 1f) return -lens;
            var marker = safe.center - new Vector2(UnityEngine.Screen.width, UnityEngine.Screen.height) * 0.5f;
            return marker * metres - lens;
        }

        public void ShowScan(string title, string text)
        {
            _scanTitle.text = title;
            _scanText.text = text;
            Sync(m => { m.ScanTitle = title; m.ScanText = text; });
            Show(Screen.Scan);
        }

        /// <summary>
        /// Host: a base goes where the camera points. <paramref name="title"/> says whose, <paramref name="text"/> what
        /// to do, <paramref name="blocked"/> why it cannot stand there (null when it can).
        /// </summary>
        public void ShowBases(string title, string text, string blocked)
        {
            Sync(m => { m.BaseTitle = title; m.BaseText = text; m.BaseBlocked = blocked; });
            if (Current != Screen.Bases) Show(Screen.Bases);
        }

        /// <summary>The lobby asks for the bases before the first match, and offers to move them once they stand.</summary>
        public void SetBasesPlaced(bool placed) => Sync(m => m.BasesPlaced = placed);

        public void SetScanText(string text)
        {
            _scanText.text = text;
            Sync(m => m.ScanText = text);
        }

        public void ShowWait(string text)
        {
            _waitText.text = text;
            Sync(m => m.RoomNote = text);
            Show(Screen.Wait);
        }

        public void SetWaitText(string text)
        {
            _waitText.text = text;
            Sync(m => m.RoomNote = text);
        }

        // ------------------------------------------------------------------ match

        /// <summary>
        /// Score plates. In team modes the first plate is the viewer's own team, in the ally colour,
        /// and the second the other team, in the enemy colour; each keeps its fixed name
        /// (<paramref name="labelA"/> for Alpha, <paramref name="labelB"/> for Bravo). Without teams
        /// the plates are uncoloured and read A then B.
        /// </summary>
        public void SetMatchHeader(string modeTag, bool teams, Roomfire.Core.Team viewer, string labelA, string labelB)
        {
            _modeTag.text = modeTag;
            _bravoFirst = teams && Roomfire.Core.TeamView.FirstPlate(viewer) == Roomfire.Core.Team.Bravo;
            _scoreOwnLabel.text = _bravoFirst ? labelB : labelA;
            _scoreOtherLabel.text = _bravoFirst ? labelA : labelB;
            bool sides = teams && viewer != Roomfire.Core.Team.None;
            _scoreOwnBox.EnableInClassList("rf-mp__score--ally", sides);
            _scoreOtherBox.EnableInClassList("rf-mp__score--enemy", sides);
            _shownA = _shownB = int.MinValue;
        }

        /// <summary>
        /// Per-frame values: <paramref name="scoreA"/> is Alpha's (or the viewer's own without teams),
        /// <paramref name="scoreB"/> Bravo's (or the best rival's); each lands on its team's plate.
        /// <paramref name="clockSeconds"/> &lt; 0 hides the clock.
        /// </summary>
        public void SetMatch(int scoreA, int scoreB, int clockSeconds, float health, bool isProtected)
        {
            var valueA = _bravoFirst ? _scoreOther : _scoreOwn;
            var valueB = _bravoFirst ? _scoreOwn : _scoreOther;
            if (scoreA != _shownA) { _shownA = scoreA; valueA.text = NumberText.Get(Mathf.Max(0, scoreA)); }
            if (scoreB != _shownB) { _shownB = scoreB; valueB.text = NumberText.Get(Mathf.Max(0, scoreB)); }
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

        /// <summary>
        /// The number of the countdown (3, 2, 1, 0 for GO; None hides it), <paramref name="seconds"/> after it
        /// began: it settles to 0.92 of its size and is gone before the next one. With reduced motion the
        /// numbers just change.
        /// </summary>
        public void SetCountdown(int step, float seconds)
        {
            if (step != _shownCount)
            {
                _shownCount = step;
                Set(_count, step >= 0);
                if (step >= 0) _count.text = step == Roomfire.Core.MatchCountdown.Go ? "GO" : NumberText.Get(step);
            }
            if (step < 0) return;
            bool still = _menu != null && _menu.Ready && _menu.Menu.State.ReduceMotion;
            float t = Mathf.Clamp01(seconds / CountSeconds), settle = 1f - (1f - t) * (1f - t) * (1f - t);
            _count.style.scale = new Scale(Vector2.one * (still ? 1f : Mathf.Lerp(1f, 0.92f, settle)));
            _count.style.opacity = still ? 1f : 1f - Mathf.InverseLerp(0.6f, 1f, t);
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

        /// <summary>
        /// Adds a kill-feed line on top. <paramref name="mine"/> (the local player killed, died or
        /// called a killstreak) rings the line in ink so it stands out among friends' lines.
        /// </summary>
        public void PushFeed(string line, bool mine)
        {
            for (int i = FeedLines - 1; i > 0; i--)
            {
                _feed[i].text = _feed[i - 1].text;
                _feedUntil[i] = _feedUntil[i - 1];
                _feedMine[i] = _feedMine[i - 1];
                _feed[i].EnableInClassList("rf-mp__feed-line--empty", _feedUntil[i] <= 0f);
                _feed[i].EnableInClassList("rf-mp__feed-line--mine", _feedMine[i]);
            }
            _feed[0].text = line;
            _feedUntil[0] = Time.unscaledTime + FeedSeconds;
            _feedMine[0] = mine;
            _feed[0].RemoveFromClassList("rf-mp__feed-line--empty");
            _feed[0].EnableInClassList("rf-mp__feed-line--mine", mine);
        }

        /// <summary>Restarts the hit marker in the state the host confirmed.</summary>
        public void ShowHitmarker(Roomfire.Core.HitConfirmKind kind) => _hitmarker.Show(kind, Time.unscaledTime);

        /// <summary>
        /// The card of a player who is down, in place of the health plate. <paramref name="canReturn"/>: they walk
        /// back in this mode, so the card has the bar that fills while they hold still in their ring.
        /// </summary>
        public void ShowDead(string title, string by, string hint, bool canReturn)
        {
            _deadTitle.text = title;
            _deadBy.text = by;
            _deadHint.text = hint;
            Set(_holdTrack, canReturn);
            Set(_watchNext, false);
            Set(_dead, true);
            _root.AddToClassList("rf-mp--out");
        }

        public void SetDeadHint(string hint) { if (_deadHint.text != hint) _deadHint.text = hint; }

        /// <summary>Who did it, when word of that comes after the card is up.</summary>
        public void SetDeadBy(string by) => _deadBy.text = by;

        /// <summary>Out for the round: there is another teammate to go on to.</summary>
        public void SetWatchNext(bool on) => Set(_watchNext, on);

        public void SetHold(float progress) => _holdFill.style.width = Length.Percent(Mathf.Clamp01(progress) * 100f);

        public void HideDead()
        {
            Set(_dead, false);
            _root.RemoveFromClassList("rf-mp--out");
        }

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
            _board.Add(Row("PLAYER", "K", "D", "SCORE", false, null));
            var viewer = LocalTeam(rows);
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                _board.Add(Row(r.Name, NumberText.Get(r.Kills), NumberText.Get(r.Deaths), NumberText.Get(Mathf.Max(0, r.Score)), r.IsLocal,
                               ColorScheme.Modifier(r.Team, viewer)));
            }
            _overRecap.EnableInClassList("rf-hidden", !recap);
            Sync(m =>
            {
                m.ResultTitle = title;
                m.ResultMvp = mvp.Replace("MVP", "").Trim();
                m.ResultXp = xp;
                m.LevelProgress = levelProgress;
                m.HasRecap = recap;
                m.RoomGone = false;
                Copy(m, rows);
            });
            Show(Screen.Over);
        }

        /// <summary>The room closed while the results are up: there is none to go back to, or to leave.</summary>
        public void SetRoomGone() => Sync(m => m.RoomGone = true);

        /// <summary>One line over the screen that shows, for a moment.</summary>
        public void Say(string text)
        {
            if (_menu != null && _menu.Ready) _menu.Menu.Toast(text);
        }

        /// <summary>One results row; <paramref name="side"/> is "ally", "enemy" or null (no team bar).</summary>
        private static VisualElement Row(string name, string k, string d, string score, bool me, string side)
        {
            var row = new VisualElement();
            row.AddToClassList("rf-mp__row");
            if (me) row.AddToClassList("rf-mp__row--me");
            if (side != null) row.AddToClassList("rf-mp__row--" + side);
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

        // An exception here would repeat every frame: it switches this off once and is listed on the boot overlay.
        private void Update()
        {
            try { UpdateFrame(); }
            catch (System.Exception e) { BootDiagnostics.FrameFault(this, "MpHud.Update", e); }
        }

        private void UpdateFrame()
        {
            float now = Time.unscaledTime;
            if (_interactPointer >= 0 && RfFinger.IsGone(_interactPointer)) ReleaseInteract(_interactPointer);
            _hitmarker.Tick(now);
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
