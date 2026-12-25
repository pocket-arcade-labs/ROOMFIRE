using System;
using System.Collections.Generic;
using Roomfire.Audio;
using Roomfire.CameraRig;
using Roomfire.Core;
using Roomfire.Effects;
using Roomfire.Recording;
using Roomfire.UI;
using Roomfire.UI.V2;
using Roomfire.Weapons;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Roomfire.Multiplayer
{
    /// <summary>
    /// Same-room multiplayer flow (spec §5): host or join, QR join link, shared origin from the
    /// host's screen marker, the match itself, death (greyscale, kill-cam, walk back to base) and
    /// results. Owns the <see cref="NetSession"/>, <see cref="OriginMarker"/> and the current
    /// <see cref="NetMatch"/>; <see cref="MpHud"/> is the view.
    /// </summary>
    public sealed class MpFlow : MonoBehaviour
    {
        private enum State { Off, Home, HostLobby, HostCode, HostMarker, HostBases, ScanQr, Connecting, ScanOrigin, ClientWait, Match, Over }

        /// <summary>The name the player gave last, for the videos of Defend the Room, too.</summary>
        internal const string NamePref = "rf.mp.name";
        private const string WeaponPref = "rf.mp.weapon";
        private const string XpPref = "rf.xp";
        private const int MaxSentries = 4;
        private const float ConnectTimeout = 10f;
        private const int RingPoints = 48;

        /// <summary>Modes offered in the lobby, in cycle order.</summary>
        private static readonly GameModeKind[] Modes =
        {
            GameModeKind.TeamDeathmatch, GameModeKind.FreeForAll, GameModeKind.Domination, GameModeKind.CaptureTheFlag,
            GameModeKind.KillConfirmed, GameModeKind.SearchAndDestroy, GameModeKind.GunGame,
        };
        private const float ObjectiveTextInterval = 0.25f;

        public bool IsActive => _state != State.Off;
        /// <summary>A match is on screen (not lobby, results or a mid-match re-anchor).</summary>
        public bool InMatch => _state == State.Match;
        /// <summary>A code, the scan or another screen of its own is over the match.</summary>
        public bool CoversMatch => IsActive && _hud.Current != MpHud.Screen.Match;
        /// <summary>The phone's back button on a view that is no menu.</summary>
        public void Back() => _hud.Back();
        /// <summary>This phone hosts the room: leaving closes it for everyone.</summary>
        public bool IsHost => _session.IsHost;
        /// <summary>This phone hosts a match that a friend can still come into: there is a seat, and the mode has respawns.</summary>
        public bool LetsFriendsIn => InMatch && IsHost && !_session.MatchLocked && _session.Players.Count < NetSession.MaxPlayers;
        public event Action ExitRequested;
        /// <summary>The match needs the weapon HUD (true) or the overlay only (false).</summary>
        public event Action<bool, string> WeaponHudRequested;
        /// <summary>The local player is down (true) or back up: the weapon's HUD goes with it.</summary>
        public event Action<bool> OutChanged;

        private GameConfig _config;
        private ArRig _rig;
        private WeaponRig _weapon;
        private ImpactFx _fx;
        private MpHud _hud;
        private PostMatchFlow _postMatch;
        private HitConfirmAudio _confirmAudio;
        private bool _recording;
        private NetSession _session;
        private OriginMarker _marker;
        private OriginHold _hold;
        private NetMatch _match;
        private QrScanner _qr;
        private State _state;
        private int _modeIndex;
        private float _connectStarted;
        /// <summary>What the rig holds now: Cam Mode and Defend the Room equip the loadout too, so it is read, not tracked.</summary>
        private int EquippedId => _weapon.Controller.Definition != null ? _weapon.Controller.Definition.Id : 0;
        private MatchRules _rules;
        private GameModeKind _rulesMode = (GameModeKind)255;
        private readonly List<MpRosterEntry> _roster = new List<MpRosterEntry>(NetSession.MaxPlayers);

        // Local health shown between snapshots: damage events arrive before the next snapshot.
        private float _hp = 100f, _hpAt;
        // When the local player last landed a confirmed hit on each player: an enemy plate shows the name briefly.
        private readonly float[] _hitAt = new float[NetSession.MaxPlayers];
        private LifeState _shownLife = LifeState.Alive;
        private KillEvent _lastDeath;
        private bool _haveLastDeath;
        // Re-anchoring from the pause sheet: the match runs on while the origin is scanned or shown.
        private bool _reanchoring;
        // The host refills ammo on every spawn: after each death, and for everyone when an S&D round starts.
        private int _ammoDeaths, _ammoRound;
        // The countdown: the next number to sound (3, 2, 1, 0 for GO, then None), and what ends the match.
        private int _countCue;
        private double _countTo; // the GO that is counted down to: a match has one, or one for each round
        private bool _counting, _sayGoal;
        private string _countGoal;

        private Volume _greyscale;
        private UniversalAdditionalCameraData _cameraData, _viewModelData;
        private LineRenderer _ringA, _ringB;
        private OutView _out;
        // Out for the round: the teammate being watched, and what the card says of them.
        private int _watched = Watching.Nobody, _inPlay, _saidWatched = Watching.Nobody, _saidHealth, _saidWeapon;
        private ObjectiveVisuals _objectives;
        private int _weaponId;
        // Killstreak marks: Room Scan reveals enemies, a Sentry Drop is a turret in the room.
        private LineRenderer[] _scanLines;
        private readonly SentryView[] _sentries = new SentryView[MaxSentries];
        private float _scanUntil;
        private Team _scanTeam;
        private int _scanOwner = -1;
        // Preset the room lines were last coloured for; a change from the pause sheet recolours them.
        private ColorPreset _linePreset;
        private float _nextObjectiveText;
        private readonly Vector3[] _ringScratch = new Vector3[RingPoints];
        private readonly Vector3[] _lineScratch = new Vector3[2];

        public void Init(GameConfig config, ArRig rig, WeaponRig weapon, MpHud hud, PostMatchFlow postMatch, ImpactFx fx)
        {
            _fx = fx;
            _postMatch = postMatch;
            _config = config;
            _rig = rig;
            _weapon = weapon;
            _hud = hud;
            _confirmAudio = HitConfirmAudio.Create(transform);

            var sessionGo = new GameObject("NetSession");
            sessionGo.transform.SetParent(transform, false);
            _session = sessionGo.AddComponent<NetSession>();
            _session.PlayerJoined += OnPlayerJoined;
            _session.PlayerLeft += OnPlayerLeft;
            _session.Joined += OnJoined;
            _session.Ended += OnSessionEnded;
            _session.Received += OnMessage;
            // Room sounds (the countdown, the result) start on the host's clock.
            var session = _session;
            UiFeedback.HostNow = () => session != null && session.IsActive ? session.Now : double.NaN;

            // On a child of this mode's GameObject, not the rig: if this Init throws, the boot stage
            // destroys that GameObject and the marker with it.
            var markerGo = new GameObject("OriginMarker");
            markerGo.transform.SetParent(transform, false);
            _marker = markerGo.AddComponent<OriginMarker>();
            _marker.Init(rig);
            _hold = markerGo.AddComponent<OriginHold>();
            _hold.Init(rig);
            _marker.Anchored += OnAnchored;
            _marker.Failed += msg => { if (_state == State.ScanOrigin) _hud.SetScanText(msg); };

            _hud.HostRequested += OnHost;
            _hud.JoinRequested += OnJoin;
            _hud.BackRequested += () => Exit();
            _hud.ModeStepRequested += StepMode;
            _hud.ShowCodeRequested += OnShowCode;
            _hud.ShowMarkerRequested += OnShowMarker;
            _hud.MarkerDoneRequested += () =>
            {
                if (_state == State.HostCode)
                {
                    if (!_reanchoring) ShowLobby();
                    else if (_newcomer) ShowSyncCode(); // whoever just came in needs that next
                    else ResumeMatch();
                    return;
                }
                if (_state != State.HostMarker) return;
                if (_marker.MarkerLost) { _marker.MarkerLost = false; SendOrigin(-1); } // no longer what a guest waits for
                if (_reanchoring) ResumeMatch();
                else ShowLobby();
            };
            _hud.BasesRequested += OnPlaceBases;
            _hud.BaseRequested += OnBase;
            _hud.BaseBackRequested += OnBaseBack;
            _hud.StartRequested += OnStart;
            _hud.CloseRequested += () => LeaveToHome("");
            _hud.ScanCancelRequested += () =>
            {
                if (_reanchoring) ResumeMatch(); // keep the origin it had
                else if (_state == State.ScanOrigin && SharedOrigin.Anchored)
                {
                    _marker.StopScan(); // it only scanned once more, and was in the room before
                    ComeIn(_marker.Outdated ? "The host started afresh. Scan the sync code again." : "Waiting for the host to start.");
                }
                else LeaveToHome("");
            };
            _hud.RescanRequested += () => { if (_state == State.ClientWait) BeginOriginScan(); };
            _hud.LeaveRequested += () => LeaveToHome("");
            _hud.AgainRequested += OnAgain;
            _hud.RecapRequested += () => _postMatch.OpenRecap();

            _cameraData = rig.WorldCamera.GetComponent<UniversalAdditionalCameraData>();
            if (rig.ViewModelCamera != null) _viewModelData = rig.ViewModelCamera.GetComponent<UniversalAdditionalCameraData>();
            _greyscale = CreateGreyscale(transform);
            _ringA = CreateLine("BaseAlpha", transform, ColorOf(Team.Alpha), 0.03f, RingPoints, true);
            _ringB = CreateLine("BaseBravo", transform, ColorOf(Team.Bravo), 0.03f, RingPoints, true);
            _out = OutView.Create(transform);
            _objectives = ObjectiveVisuals.Create(transform, fx);
            _scanLines = new LineRenderer[NetSession.MaxPlayers];
            for (int i = 0; i < _scanLines.Length; i++)
                _scanLines[i] = CreateLine("ScanMark" + i, transform, ColorScheme.EnemyColor, 0.04f, 2, false);
            _weaponId = PlayerPrefs.GetInt(WeaponPref, config.DefaultWeaponId);
            if (!WeaponCatalog.IsValid(_weaponId)) _weaponId = WeaponCatalog.CorvinRifle;
            _hud.WeaponStepRequested += StepWeapon;
            _hud.WeaponPicked += PickWeapon;
            _hud.ModePicked += k => StepMode(System.Array.IndexOf(Modes, k) - _modeIndex);
            _hud.StreakRequested += k => { if (_match != null && _state == State.Match) _match.UseStreak(k); };
            _hud.InteractHeld += held => { if (_match != null) _match.SetInteract(held); };
            _hud.WatchNextRequested += () => _watched = Watching.Next(_inPlay, _watched);
            ShowWorldMarks(false);
        }

        // ------------------------------------------------------------------ enter / exit

        public void Enter()
        {
            enabled = true; // back on after a fault switched it off; a repeat fault exits again
            BodyCheckSetup.SetActive(true);
            _state = State.Home;
            _hud.SetLevel("LEVEL " + Progression.LevelForXp(LoadXp()));
            _hud.SetWeapon(WeaponName(_weaponId), ClassName(_weaponId));
            _hud.ShowHome(PlayerPrefs.GetString(NamePref, NetSession.NoName));
            // the loadout the next match equips: its art loads now, in the background (DECISIONS 119)
            _weapon.Preload(_config.GetWeapon(_weaponId));
        }

        private void StepWeapon(int delta)
        {
            int n = WeaponCatalog.MorrowLmg - WeaponCatalog.WaspSidearm + 1;
            PickWeapon(WeaponCatalog.WaspSidearm + ((_weaponId - WeaponCatalog.WaspSidearm + delta) % n + n) % n);
        }

        /// <summary>The loadout, in every mode; kept on this phone.</summary>
        private void PickWeapon(int id)
        {
            if (!WeaponCatalog.IsValid(id)) return;
            _weaponId = id;
            KeepWeapon(id);
            _hud.SetWeapon(WeaponName(_weaponId), ClassName(_weaponId));
            if (_match != null) _match.SetLoadout(_weaponId);
            _weapon.Preload(_config.GetWeapon(_weaponId));
        }

        private static string WeaponName(int id) =>
            id > 0 && id < WeaponCatalog.DisplayNames.Length ? WeaponCatalog.DisplayNames[id].ToUpperInvariant() : "";

        private static string ClassName(int id)
        {
            switch (WeaponCatalog.Get(id).Class)
            {
                case WeaponClass.Sidearm: return "SIDEARM";
                case WeaponClass.Smg: return "SMG";
                case WeaponClass.AssaultRifle: return "ASSAULT RIFLE";
                case WeaponClass.Shotgun: return "SHOTGUN";
                case WeaponClass.Marksman: return "MARKSMAN RIFLE";
                case WeaponClass.Lmg: return "LMG";
                default: return "";
            }
        }

        private static long LoadXp() => long.TryParse(PlayerPrefs.GetString(XpPref, "0"), out var v) ? v : 0L;

        /// <summary>Leaves the room and hides the overlay. <paramref name="notify"/> raises <see cref="ExitRequested"/>.</summary>
        public void Exit(bool notify = true)
        {
            if (_state == State.Off) return;
            if (_state == State.Home) TakeName(); // typed, and then neither hosted nor joined
            Teardown();
            _hud.Show(MpHud.Screen.None);
            _state = State.Off;
            BodyCheckSetup.SetActive(false);
            if (notify) ExitRequested?.Invoke();
        }

        /// <summary>Pause sheet LEAVE: out of the room, back to the multiplayer home screen.</summary>
        public void LeaveMatch() => LeaveToHome("");

        private void LeaveToHome(string note)
        {
            Teardown();
            _state = State.Home;
            _hud.ShowHome(PlayerPrefs.GetString(NamePref, NetSession.NoName), note);
        }

        private bool _tearingDown;

        private void Teardown()
        {
            if (_tearingDown) return;
            _tearingDown = true;
            _roomGone = false;
            _marker.Forget();
            _qr = null;
            if (_recording) { _postMatch.Cancel(); _recording = false; }
            if (_match != null) { Destroy(_match.gameObject); _match = null; }
            _session.Leave();
            SharedOrigin.Reset();
            SetOut(false);
            ShowWorldMarks(false);
            ClearStreakMarks();
            _haveLastDeath = false;
            _shownLife = LifeState.Alive;
            _reanchoring = false;
            _weapon.Controller.InfiniteReserve = true;
            _weapon.Controller.CatalogStats = false;
            if (EquippedId != _weaponId) Equip(_weaponId);
            _weapon.Controller.ShooterId = 0;
            WeaponHudRequested?.Invoke(false, null);
            _tearingDown = false;
        }

        private string TakeName()
        {
            string name = UiText.CleanName(_hud.PlayerName ?? "").ToUpperInvariant();
            if (name.Length == 0) name = NetSession.NoName;
            PlayerPrefs.SetString(NamePref, name);
            return name;
        }

        private PlayerFlags LocalFlags()
        {
            var f = PlayerFlags.None;
            if (BodyCheck.Current.Available) f |= PlayerFlags.BodyCheck;
            return f;
        }

        // ------------------------------------------------------------------ host

        private void OnHost()
        {
            if (_state != State.Home) return;
            string hostName = TakeName();
            if (!_session.Host(hostName, LocalFlags()))
            {
                _hud.SetHomeNote("Join a Wi-Fi network, or turn on this phone's hotspot and connect your friend's phone to it. Then try again.");
                return;
            }
            _match = NetMatch.Create(transform, _session, _rig.WorldCamera, _weapon.Controller);
            HookMatch();
            _hud.SetBasesPlaced(false);
            DrawJoinCode();
            _hud.ShowLobby(_joinCode, _session.HostInfo.Code);
            _state = State.HostLobby;
            _modeIndex = 0;
            StepMode(0);
            RefreshRoster();
        }

        private void ShowLobby()
        {
            _hud.Show(MpHud.Screen.Lobby);
            _state = State.HostLobby;
            RefreshRoster();
        }

        private void StepMode(int delta)
        {
            _modeIndex = (_modeIndex + delta + Modes.Length) % Modes.Length;
            _hud.SetMode(ModeName(Modes[_modeIndex]), Modes[_modeIndex]);
        }

        private Texture2D _joinCode, _joinCodeLarge;
        private const float LargeCodeMeters = 0.055f;

        private void DrawJoinCode()
        {
            if (_joinCode != null) Destroy(_joinCode);
            if (_joinCodeLarge != null) Destroy(_joinCodeLarge);
            string link = _session.HostInfo.ToString();
            _joinCode = QrCodec.Encode(link);
            _joinCodeLarge = QrCodec.Encode(link, 0);
#if ROOMFIRE_BOOT_DIAGNOSTICS
            Debug.Log("[ROOMFIRE] Join code " + link); // for the phone that has no camera to read it with
#endif
        }

        /// <summary>
        /// The join code as large as the screen, which a camera reads from across a table. In a match it is for a friend
        /// who comes late, or comes back after their game closed (DECISIONS 147).
        /// </summary>
        private void OnShowCode()
        {
            bool late = _state == State.Match && _session.IsHost;
            if (_state != State.HostLobby && !late) return;
            if (late)
            {
                _reanchoring = true;
                WeaponHudRequested?.Invoke(false, null);
            }
            _newcomer = false;
            _session.FollowAddress();
            DrawJoinCode();
            _hud.ShowCode(_joinCodeLarge, LargeCodeMeters, "qr", "SCAN TO JOIN", "In ROOMFIRE: Play with friends, then Join a room.");
            _state = State.HostCode;
            RefreshRoster();
        }

        /// <summary>Someone came into the room while the match ran and its join code was on the screen.</summary>
        private bool _newcomer;

        private const float AddressSeconds = 2f;
        private float _nextAddress;

        /// <summary>A join code is on the screen: it names the address this phone has now, whatever network it was on before.</summary>
        private void TickJoinCode()
        {
            if (Time.unscaledTime < _nextAddress) return;
            _nextAddress = Time.unscaledTime + AddressSeconds;
            if (!_session.FollowAddress()) return;
            DrawJoinCode();
            _hud.SetJoinCode(_joinCode);
            if (_state == State.HostCode) _hud.SetCode(_joinCodeLarge);
        }

        private void OnShowMarker()
        {
            if (_state == State.HostLobby) ShowSyncCode();
        }

        private void ShowSyncCode()
        {
            _marker.AnchorAsHostScreen(_rig.WorldCamera.transform, MpHud.MarkerFromLens());
            _marker.MarkerLost = _hold.Lost;
            _afresh = false;
            SendOrigin(-1);
            _hud.ShowCode(OriginMarker.Texture, OriginMarker.ScreenWidthMeters, "sync", "HOLD THIS PHONE STILL", _markerText = MarkerText);
            _state = State.HostMarker;
        }

        /// <summary>This phone went on without its old place in the room while the code was up, so nobody is locked to it any more.</summary>
        private bool _afresh;
        private string _markerText;

        private string MarkerText =>
            _marker.MarkerLost ? _rig.Trouble == RoomTrouble.Dark ? RoomWords.TooDark
                : "This phone has lost the room. Hold it in front of you: its camera has to see the room, not a table, a hand or you."
            : _afresh ? _reanchoring
                ? "Everyone has to scan again: MENU, SCAN SYNC CODE AGAIN, then the camera at this square from about 30 cm, until it locks."
                : "Everyone scans once more, also who was locked: beside you, camera at this square from about 30 cm, until it locks."
            : _reanchoring ? "Beside you, camera at this square from about 30 cm, until it locks. Whoever already plays taps MENU, SCAN SYNC CODE AGAIN first."
            : "Hold it in front of you, as in a match. Friends come beside you and point their camera at this square, from about 30 cm, until it locks.";

        private float _nextMarker;

        /// <summary>The sync code is up and the phone is in a hand: friends hear where the screen is as it turns to them.</summary>
        private void TickMarker()
        {
            if (Time.unscaledTime < _nextMarker) return;
            _nextMarker = Time.unscaledTime + 0.1f;
            bool news = false;
            // It has looked for the room, and for its place in it, long enough: it goes on from where it believes it is,
            // and everyone else follows by scanning once more.
            if (_rig.Sense.ForLong) _rig.GiveUpOldRoom();
            if (_hold.SpotGone)
            {
                _hold.Renew();
                _afresh = news = true;
            }
            if (_marker.MarkerLost != _hold.Lost)
            {
                news = true;
                _marker.MarkerLost = _hold.Lost;
            }
            string say = MarkerText;
            if (say != _markerText) _hud.SetCodeText(_markerText = say);
            // Without a view of the room the last place it knew stands.
            if (_rig.SeesRoom) news |= _marker.AnchorAsHostScreen(_rig.WorldCamera.transform, MpHud.MarkerFromLens());
            if (news) SendOrigin(-1);
        }

        /// <summary>Host: tells clients where the marker is in shared space. <paramref name="to"/> &lt; 0 = everyone.</summary>
        private void SendOrigin(int to)
        {
            if (!_session.IsHost || !SharedOrigin.Anchored) return;
            var w = _session.Begin(NetMsg.Origin);
            w.Vec(SharedOrigin.ToV3(_marker.MarkerSharedPosition));
            w.F32(_marker.MarkerSharedYaw);
            w.Vec(SharedOrigin.ToV3(_marker.MarkerLean));
            w.U8((byte)(_marker.MarkerLost ? 1 : 0));
            w.U8((byte)_hold.Turn);
            if (to < 0) _session.SendToAll(w, true, except: _session.LocalPlayerId);
            else _session.SendTo(to, w, true);
        }

        // The base that stands while the other is placed, and what is known about where the camera points.
        private bool _haveBase;
        private Vector3 _base;
        private BasePlacement.Verdict _baseVerdict;
        private float _ahead, _nextAhead;

        /// <summary>
        /// The host points at the floor and puts the two bases down (spec §5.5, DECISIONS 144). They are in shared
        /// space, so the sync code comes first; they stay for every match in this room until the host moves them.
        /// </summary>
        private void OnPlaceBases()
        {
            if (_state != State.HostLobby || _match == null || !SharedOrigin.Anchored) return;
            // a test build on a virtual phone has no floor to point at: the match puts them itself, at both phones' feet
            if (_rig.GoesWithout) { _hud.SetBasesPlaced(true); return; }
            _state = State.HostBases;
            _haveBase = false;
            bool teams = RulesFor(Modes[_modeIndex]).Teams;
            ColorScheme.Viewer = teams ? Team.Alpha : Team.None; // the host is always on Alpha
            ColourRings(teams);
            AskBase();
        }

        private void AskBase()
        {
            _ringA.enabled = _haveBase;
            _ringB.enabled = false;
            _nextAhead = 0f;
            _baseVerdict = AimBase(out _);
            ShowBase();
        }

        private void ShowBase()
        {
            string key = RulesFor(Modes[_modeIndex]).Teams ? (_haveBase ? "bases.other" : "bases.own") : (_haveBase ? "bases.second" : "bases.first");
            _hud.ShowBases(RfStrings.Get(key), RfStrings.Get(_haveBase ? "bases.text_second" : "bases.text"), WhyNot(_baseVerdict));
        }

        private static string WhyNot(BasePlacement.Verdict v)
        {
            switch (v)
            {
                case BasePlacement.Verdict.NoFloor: return RfStrings.Get("bases.no_floor");
                case BasePlacement.Verdict.TooFar: return RfStrings.Get("bases.too_far");
                case BasePlacement.Verdict.TooClose: return RfStrings.Get("bases.too_close");
                default: return null;
            }
        }

        /// <summary>The circle lies on the floor where the camera points: wide where a base fits, thin where it does not.</summary>
        private void TickBases()
        {
            var verdict = AimBase(out var at);
            var ring = _haveBase ? _ringB : _ringA;
            ring.enabled = verdict != BasePlacement.Verdict.NoFloor;
            if (ring.enabled) DrawRing(ring, at, at.y, verdict == BasePlacement.Verdict.Fits);
            if (verdict == _baseVerdict) return;
            _baseVerdict = verdict;
            ShowBase();
        }

        private BasePlacement.Verdict AimBase(out Vector3 at)
        {
            float? found = FoundFloor();
            if (Time.unscaledTime >= _nextAhead)
            {
                _nextAhead = Time.unscaledTime + 0.1f;
                // Against a guessed floor the real one would read as something in the way.
                _ahead = found.HasValue ? _fx.Ahead() : 0f;
            }
            var cam = _rig.WorldCamera.transform;
            var eye = SharedOrigin.ToShared(cam.position);
            var verdict = BasePlacement.Aim(SharedOrigin.ToV3(eye), SharedOrigin.ToV3(SharedOrigin.DirToShared(cam.forward)),
                found ?? eye.y - NetMatch.DeviceHeightGuess, _ahead, _haveBase, SharedOrigin.ToV3(_base), out var spot);
            at = SharedOrigin.ToVector3(spot);
            return verdict;
        }

        /// <summary>The floor's height in shared space, once the phone has found it.</summary>
        private float? FoundFloor() => _fx != null && _fx.FloorFound ? SharedOrigin.ToShared(new Vector3(0f, _fx.FloorY, 0f)).y : (float?)null;

        private void OnBase()
        {
            if (_state != State.HostBases || AimBase(out var at) != BasePlacement.Verdict.Fits) return;
            if (!_haveBase)
            {
                _haveBase = true;
                _base = at;
                DrawRing(_ringA, at, at.y, true);
                AskBase();
                return;
            }
            _match.SetBases(_base, at);
            _hud.SetBasesPlaced(true);
            LeaveBases();
        }

        /// <summary>Back takes the first base up again; from there it leads to the lobby, and the bases stay as they were.</summary>
        private void OnBaseBack()
        {
            if (_state != State.HostBases) return;
            if (!_haveBase) { LeaveBases(); return; }
            _haveBase = false;
            AskBase();
        }

        private void LeaveBases()
        {
            _ringA.enabled = _ringB.enabled = false;
            ShowLobby();
        }

        private void OnStart()
        {
            if (_state != State.HostLobby || _match == null) return;
            if (!SharedOrigin.Anchored)
            {
                _hud.SetLobbyNote("Tap SHOW SYNC CODE first so everyone shares the room.");
                return;
            }
            if (_session.Players.Count < 2 && _rig.IsAr)
            {
                _hud.SetLobbyNote("Waiting for at least one friend to join.");
                return;
            }
            _match.HostStart(Modes[_modeIndex], FoundFloor());
            EnterMatch();
        }

        /// <summary>
        /// BACK TO ROOM on the results: the host returns to the lobby, a client to the waiting
        /// screen; both can change weapon there before the next match.
        /// </summary>
        private void OnAgain()
        {
            if (_state != State.Over) return;
            if (_roomGone) { LeaveToHome(""); return; }
            WeaponHudRequested?.Invoke(false, null);
            _weapon.Preload(_config.GetWeapon(_weaponId)); // Gun Game leaves its last weapon in the hands
            if (_session.IsHost)
            {
                _session.MatchLocked = false;
                ShowLobby();
                return;
            }
            if (_marker.Outdated) BeginOriginScan();
            else ComeIn("Waiting for the host to start the next match.");
        }

        // ------------------------------------------------------------------ client

        /// <summary>A guest who is locked to the room: into the match that runs, or wait for the next.</summary>
        private void ComeIn(string wait)
        {
            if (_match != null && (_match.Phase == MatchPhase.Running || _match.Phase == MatchPhase.RoundOver)) { EnterMatch(); return; }
            _state = State.ClientWait;
            _hud.ShowWait(wait);
            RefreshRoster();
        }

        private void OnJoin()
        {
            if (_state != State.Home) return;
            TakeName();
            if (!_rig.IsAr || _rig.CameraManager == null)
            {
                _hud.SetHomeNote("Joining scans the host's QR code with the camera. Use a phone.");
                return;
            }
            _qr = new QrScanner(_rig.CameraManager);
            _hud.ShowScan("SCAN THE HOST'S QR CODE", "On the host's phone: PLAY WITH FRIENDS, HOST A ROOM, then ENLARGE.");
            _scanStarted = Time.unscaledTime;
            _state = State.ScanQr;
        }

        private void OnJoined()
        {
            if (_state != State.Connecting) return;
            _match = NetMatch.Create(transform, _session, _rig.WorldCamera, _weapon.Controller);
            HookMatch();
            RefreshRoster();
            BeginOriginScan();
        }

        private void BeginOriginScan()
        {
            _state = State.ScanOrigin;
            _scanStarted = Time.unscaledTime;
            _hud.ShowScan("POINT AT THE HOST'S SCREEN", _scanText = FindIt);
            _marker.BeginScan();
        }

        private const string FindIt = "Ask the host to tap SHOW SYNC CODE. Stand beside the host, and hold your phone about 30 cm from it until it locks.";
        /// <summary>After so long without a code, the scan says what else to try.</summary>
        private const float ScanHelpSeconds = 8f;
        private float _scanStarted;
        private string _scanText;

        private void TickOrigin()
        {
            if (!_marker.IsScanning) return; // it has said why
            _rig.GiveUpOldRoom(); // after a call in the middle of it
            string say = _rig.Trouble == RoomTrouble.Dark ? RoomWords.TooDark
                : _marker.MarkerLost ? "The host's phone has lost the room. The host has to hold it so that its camera sees the room."
                : _marker.InSight ? "There it is. Both phones still."
                : Time.unscaledTime - _scanStarted < ScanHelpSeconds ? FindIt
                : "Not found yet. Go closer, and tilt a phone if a lamp mirrors in the host's screen.";
            if (say != _scanText) _hud.SetScanText(_scanText = say);
        }

        private void OnAnchored()
        {
            if (_session.IsHost || _state != State.ScanOrigin) return;
            if (_reanchoring)
            {
                ResumeMatch();
                return;
            }
            UiFeedback.Play(UiCues.Synced);
            ComeIn("Locked to the room. Waiting for the host to start.");
        }

        /// <summary>The room is gone behind the results: they stay, and what comes after them is the way home.</summary>
        private bool _roomGone;

        private void OnSessionEnded(string reason)
        {
            if (_state == State.Off || _tearingDown) return;
            string why = Explain(reason);
            // The results and the recap are on this phone, so whoever looks at them keeps them. A match that was going
            // on ends here as it stands: its recap would go with the room.
            if ((_state == State.Match || _reanchoring) && _match != null && _match.Elapsed > 0f) OnMatchEnded(_match.Standing());
            if (_state != State.Over) { LeaveToHome(why); return; }
            _roomGone = true;
            _hud.SetRoomGone();
            _hud.Say(why);
        }

        private const string NotReached = "Could not reach the room. Use the same Wi-Fi, or one phone's hotspot, and no VPN. "
            + "On an iPhone, allow ROOMFIRE in Settings > Privacy & Security > Local Network. "
            + "If the host changed networks, close the room and host again.";

        /// <summary>The session's few words for why, as a sentence that says what to do about it.</summary>
        private string Explain(string reason)
        {
            switch (reason)
            {
                case RoomEnd.HostLeft: return "The host closed the room.";
                case RoomEnd.Lost:
                    return _state == State.Connecting ? NotReached : "The connection to the room is gone. Check that both phones are on the same Wi-Fi.";
                case RoomEnd.WrongCode: return "That is the code of an older room. Scan the one the host's screen shows now.";
                case RoomEnd.Full: return "The room is full: " + NetSession.MaxPlayers + " can play.";
                case RoomEnd.InMatch: return "They are playing Search and Destroy. Scan again when that match is over.";
                case RoomEnd.OtherVersion: return "The host's phone has another version of ROOMFIRE. Install the same one on both.";
                case RoomEnd.CameBack: return "You came back into the room on another connection.";
                default: return "The host's phone did not understand the request. Scan the code again.";
            }
        }

        private void OnMessage(int from, NetMsg msg, ref ByteReader r)
        {
            if (msg != NetMsg.Origin || _session.IsHost) return;
            bool was = _marker.Outdated;
            var at = SharedOrigin.ToVector3(r.Vec());
            _marker.MarkerAt(at, r.F32(), SharedOrigin.ToVector3(r.Vec()), r.U8() != 0, r.U8());
            // The host's phone started afresh: whoever waits for the match is taken to the scan, and need not find it.
            if (_marker.Outdated && !was && _state == State.ClientWait) BeginOriginScan();
        }

        // ------------------------------------------------------------------ roster

        private void OnPlayerJoined(int id, string name)
        {
            if (_session.IsHost && id != _session.LocalPlayerId && SharedOrigin.Anchored) SendOrigin(id);
            if (_session.IsHost && id != _session.LocalPlayerId) UiFeedback.Play(UiCues.LobbyJoin);
            _newcomer |= _state == State.HostCode && _reanchoring;
            if (_state == State.Match) _hud.PushFeed(name + " JOINED", false);
            RefreshRoster();
        }

        private void OnPlayerLeft(int id, string name)
        {
            if (_session.IsHost) UiFeedback.Play(UiCues.LobbyLeave);
            if (_state == State.Match) _hud.PushFeed(name + " LEFT", false);
            _lastToLeave = name;
            RefreshRoster();
        }

        /// <summary>Who left the room last: when that empties a side, the match ends, and the results say why.</summary>
        private string _lastToLeave;

        private void RefreshRoster()
        {
            BuildRoster(false);
            _hud.SetRoster(_roster);
            if (_state == State.HostLobby || _state == State.HostCode || _state == State.HostMarker)
            {
                int n = _session.Players.Count;
                _hud.SetStart(SharedOrigin.Anchored, n < 2 && _rig.IsAr ? "Waiting for a friend" : null);
                _hud.SetLobbyNote(n < 2 ? "On a friend's phone: Play with friends, then Join a room."
                                        : n + " in the room. Everyone scans the sync code once.");
                if (_state == State.HostCode && n > 1 && (!_reanchoring || _newcomer))
                    _hud.SetCodeText(n + (_reanchoring ? " in the room. When all are in, tap DONE: the sync code comes next." : " in the room. When all are in, tap DONE."));
            }
        }

        public static void KeepWeapon(int id) => PlayerPrefs.SetInt(WeaponPref, id);

        /// <summary>The loadout weapon saved on this phone.</summary>
        public static int SavedWeapon(int fallback)
        {
            int id = PlayerPrefs.GetInt(WeaponPref, fallback);
            return WeaponCatalog.IsValid(id) ? id : fallback;
        }

        /// <summary>The saved name, level and weapon, for the menus' Home.</summary>
        public static void FillProfile(Roomfire.UI.V2.RfMenuState s, int defaultWeapon)
        {
            s.PlayerName = PlayerPrefs.GetString(NamePref, NetSession.NoName);
            s.WeaponId = SavedWeapon(defaultWeapon);
            s.Level = Progression.LevelForXp(LoadXp(), out long into);
            s.LevelProgress = s.Level >= Progression.MaxLevel ? 1f : (float)into / Progression.XpToAdvance(s.Level);
        }

        private void BuildRoster(bool sortByScore)
        {
            _roster.Clear();
            foreach (var id in _session.Players)
            {
                var e = new MpRosterEntry { Name = _session.NameOf(id), IsLocal = id == _session.LocalPlayerId, IsHost = id == 0 };
                if (_match != null && _match.Views.TryGetValue(id, out var v))
                {
                    e.Team = v.Team; e.Kills = v.Kills; e.Deaths = v.Deaths; e.Score = v.Score;
                }
                _roster.Add(e);
            }
            if (sortByScore) _roster.Sort((a, b) => b.Score != a.Score ? b.Score.CompareTo(a.Score) : b.Kills.CompareTo(a.Kills));
        }

        // ------------------------------------------------------------------ match

        private void HookMatch()
        {
            _match.StreakUsed += OnStreak;
            _match.SetLoadout(_weaponId);
            _match.KillReported += OnKill;
            _match.LocalDamaged += OnLocalDamaged;
            _match.HitConfirmed += OnHitConfirmed;
            _confirmAudio.SetPitch(HitConfirm.CuePitch(_session.LocalPlayerId));
            _match.PhaseChanged += OnPhase;
            _match.MatchEnded += OnMatchEnded;
        }

        /// <summary>
        /// The host says the local player took damage: health, an arc toward the attacker's synced
        /// position (an edge flash alone for their own damage or an attacker not being tracked) and
        /// a damage haptic. The haptic fires on any screen of a running match, so a player who is
        /// re-anchoring still feels the hit; the arcs and flash belong to the match screen.
        /// </summary>
        private void OnLocalDamaged(int attacker, float hp)
        {
            float damage = Mathf.Max(0f, _hp - hp);
            float now = Time.unscaledTime;
            _hp = hp;
            _hpAt = now;
            if (damage <= 0f) return;
            Hear(hp <= 0f ? "death" : "hurt");
            Haptics.Pulse(DamageFeedback.HapticIntensity(damage), DamageFeedback.HapticSharpness);
            if (_state != State.Match) return;
            int turret = TurretOnMe(attacker, damage, hp);
            if (turret >= 0) _hud.Damage.Show(NetSession.MaxPlayers + turret, _sentries[turret].transform.position + Vector3.up * 0.4f, damage, now);
            else if (attacker != _session.LocalPlayerId && _match.Remotes.TryGetValue(attacker, out var rp) && rp.Tracked)
                _hud.Damage.Show(attacker, rp.DevicePosition, damage, now);
            else _hud.Damage.Flash(damage, now);
        }

        /// <summary>
        /// The turret this damage came from, or -1. The host names only its owner, so it is told by its aim and
        /// by how much one of its rounds takes: the arc must point at the turret, not at a friend elsewhere.
        /// </summary>
        private int TurretOnMe(int attacker, float damage, float hp)
        {
            if (hp <= 0f ? damage > Sentry.Damage + 1f : Mathf.Abs(damage - Sentry.Damage) > 1f) return -1;
            for (int i = 0; i < MaxSentries; i++)
                if (_sentries[i] != null && _sentries[i].AtMe && _sentries[i].Owner == attacker) return i;
            return -1;
        }

        private void Hear(string sound)
        {
            if (_fx != null) _fx.Sounds.Here(sound);
        }

        /// <summary>The hit-confirm trio: marker, sound and haptic land together on the host's word.</summary>
        private void OnHitConfirmed(int victim, HitConfirmKind kind)
        {
            if (victim >= 0 && victim < _hitAt.Length && kind != HitConfirmKind.Blocked) _hitAt[victim] = Time.unscaledTime;
            _hud.ShowHitmarker(kind);
            _confirmAudio.Play(kind);
            if (!HitConfirm.WantsHaptic(kind, _weapon.Controller.Stats.FireMode)) return;
            if (kind == HitConfirmKind.Elimination) Haptics.Pulse(HitConfirm.EliminationHapticIntensity, HitConfirm.EliminationHapticSharpness);
            else Haptics.Pulse(HitConfirm.HitHapticIntensity, HitConfirm.HitHapticSharpness);
        }

        private void OnPhase(MatchPhase phase)
        {
            if (phase != MatchPhase.Running || _session.IsHost) return;
            if (_state == State.ClientWait || _state == State.Over) EnterMatch();
        }

        private void EnterMatch()
        {
            _state = State.Match;
            _hp = 100f;
            _shownLife = LifeState.Alive;
            _haveLastDeath = false;
            _reanchoring = false;
            for (int i = 0; i < _hitAt.Length; i++) _hitAt[i] = float.NegativeInfinity;
            // The host counts a finite reserve from the catalog; the client's counter has to run dry with it.
            _weapon.Controller.InfiniteReserve = false;
            _weapon.Controller.CatalogStats = true;
            _weapon.Controller.Refill();
            _ammoDeaths = _match.Local.Deaths;
            _ammoRound = _match.Objectives.Round;
            _countTo = 0.0;
            _countGoal = UiText.Caps(RfMenuModes.Goal(_match.Mode));
            // The things that stand in the room load now, under the countdown, not at their first moment.
            if (_match.IsObjectiveMode) _objectives.Prepare();
            if (_sentries[0] == null) _sentries[0] = SentryView.Create(transform, _fx);
            PreloadNext(_match.Local.WeaponId);
            ShowMatchUi();
            if (_recording) _postMatch.Cancel();
            _postMatch.Begin(RecordingSettings.MatchOptions);
            _recording = true;
        }

        /// <summary>Gun Game hands over the next weapon in the middle of a fight, so it loads ahead of time, in the background.</summary>
        private void PreloadNext(int weapon)
        {
            if (_match.Mode != GameModeKind.GunGame) return;
            int next = System.Array.IndexOf(WeaponCatalog.GunGameLadder, weapon) + 1;
            if (next < WeaponCatalog.GunGameLadder.Length) _weapon.Preload(_config.GetWeapon(WeaponCatalog.GunGameLadder[next]));
        }

        private void ShowMatchUi()
        {
            var mode = _match.Mode;
            var rules = RulesFor(mode);
            _hud.Show(MpHud.Screen.Match);
            _counting = _sayGoal = false; // the goal line is written again if the countdown still runs
            _news.Reset();
            _notice = null;
            ApplyViewer(rules);
            SetOut(false); // a player who is down is shown so again on the next frame
            _shownLife = LifeState.Alive;
            ShowWorldMarks(true);
            WeaponHudRequested?.Invoke(true, ModeName(mode));
        }

        /// <summary>
        /// Pause sheet RE-ANCHOR (spec §5.1): a client scans the host's origin marker again; the host
        /// shows its marker so friends can. The match keeps running and keeps recording meanwhile.
        /// </summary>
        public void Reanchor()
        {
            if (_state != State.Match) return;
            _reanchoring = true;
            WeaponHudRequested?.Invoke(false, null);
            if (_session.IsHost) ShowSyncCode();
            else BeginOriginScan();
        }

        /// <summary>Back from a re-anchor (locked, done or cancelled) to the running match.</summary>
        private void ResumeMatch()
        {
            _reanchoring = false;
            _marker.StopScan();
            // A round intermission (RoundOver) is still the match: only a finished match has left it.
            if (_match == null || _match.Phase == MatchPhase.Ended) return;
            _state = State.Match;
            // Re-shows the death panel if the player is down; the match HUD hid it.
            _shownLife = LifeState.Alive;
            ShowMatchUi();
        }

        /// <summary>
        /// Team colours follow the local player's side (ally and enemy, not Alpha and Bravo): the
        /// score plates, the base rings and every line <see cref="ColorOf"/> colours. Re-applied when
        /// the local team arrives or changes, or the colour preset changes.
        /// </summary>
        private void ApplyViewer(MatchRules rules)
        {
            ColorScheme.Viewer = rules.Teams ? _match.Local.Team : Team.None;
            _linePreset = ColorScheme.Preset;
            _hud.SetMatchHeader(ModeTag(_match.Mode), rules.Teams, ColorScheme.Viewer, rules.Teams ? "ALPHA" : "YOU", rules.Teams ? "BRAVO" : "RIVAL");
            ColourRings(rules.Teams);
        }

        private void ColourRings(bool teams)
        {
            _ringA.startColor = _ringA.endColor = ColorOf(teams ? Team.Alpha : Team.None);
            _ringB.startColor = _ringB.endColor = ColorOf(teams ? Team.Bravo : Team.None);
        }

        private MatchRules RulesFor(GameModeKind mode)
        {
            if (mode != _rulesMode) { _rules = MatchRules.For(mode); _rulesMode = mode; }
            return _rules;
        }

        private void OnKill(KillEvent k)
        {
#if ROOMFIRE_BOOT_DIAGNOSTICS
            Debug.Log("[ROOMFIRE] Down: " + k.VictimId + " by " + k.KillerId + ", " + KillerWeapon(k)); // the same on every phone
#endif
            if (_state != State.Match) return;
            string killer = k.KillerId == k.VictimId || k.KillerId >= NetSession.MaxPlayers ? "" : _session.NameOf(k.KillerId);
            bool mine = k.KillerId == _session.LocalPlayerId || k.VictimId == _session.LocalPlayerId;
            _hud.PushFeed(killer.Length == 0 ? _session.NameOf(k.VictimId) + " IS DOWN"
                                             : killer + " [" + KillerWeapon(k) + "] " + _session.NameOf(k.VictimId), mine);
            if (k.VictimId == _session.LocalPlayerId) RememberDeath(k);
            else ShowDown(k);
            if (_recording && k.KillerId == _session.LocalPlayerId && k.VictimId != k.KillerId) _postMatch.Mark(MomentKind.Kill);
        }

        /// <summary>A player who goes down loses a plate of armour, seen on every phone but their own.</summary>
        private void ShowDown(KillEvent k)
        {
            if (_fx == null || !_match.Remotes.TryGetValue(k.VictimId, out var victim) || !victim.Tracked) return;
            Vector3 chest = Vector3.Lerp(victim.BodyBottom, victim.HeadTop, 0.74f);
            Vector3 from = k.KillerId != _session.LocalPlayerId && _match.Remotes.TryGetValue(k.KillerId, out var killer) && killer.Tracked
                ? killer.DevicePosition : _rig.WorldCamera.transform.position;
            _fx.Down(chest, victim.DeviceForward, (chest - from).normalized, _fx.FloorY);
        }

        private void OnMatchEnded(MatchResult res)
        {
            if (_match == null) return;
            if (_session.IsHost) _session.MatchLocked = false;
            // Whoever comes into the room after a match hears that it is over, and has no part in its results.
            if (_state != State.Match && !_reanchoring) return;
            if (!_session.IsHost)
                Debug.Log("[ROOMFIRE] Hits confirmed by the host: " + NetMatch.Waits + "; the network takes "
                    + (_session.Clock.RoundTrip * 1000.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " ms there and back");
            if (_reanchoring)
            {
                _reanchoring = false;
                _marker.StopScan();
            }
            SetOut(false);
            ShowWorldMarks(false);
            ClearStreakMarks();
            WeaponHudRequested?.Invoke(false, null);

            var rules = RulesFor(_match.Mode);
            var me = _match.Local;
            string title;
            if (res.Draw) title = "DRAW";
            else if (rules.Teams) title = me.Team == res.WinningTeam ? "VICTORY" : "DEFEAT";
            else title = res.WinningPlayerId == _session.LocalPlayerId ? "VICTORY" : _session.NameOf(res.WinningPlayerId) + " WINS";
            string mvp = res.MvpId < NetSession.MaxPlayers ? "MVP   " + _session.NameOf(res.MvpId) : "";
            // XP and level (kept on this phone).
            int xp = Progression.MatchXp(me.Score, title == "VICTORY", true);
            long total = LoadXp();
            int before = Progression.LevelForXp(total);
            total += xp;
            PlayerPrefs.SetString(XpPref, total.ToString(System.Globalization.CultureInfo.InvariantCulture));
            PlayerPrefs.Save();
            int after = Progression.LevelForXp(total, out long into);
            float levelProgress = after >= Progression.MaxLevel ? 1f : (float)into / Progression.XpToAdvance(after);
            string xpLine = "+" + xp + " XP   LEVEL " + after + (after > before ? "   LEVEL UP" : "");

            bool recapComing = false;
            if (_recording)
            {
                _recording = false;
                var outcome = res.Draw ? MatchOutcome.Draw : title == "VICTORY" ? MatchOutcome.Victory : MatchOutcome.Defeat;
                var recap = new RecapData
                {
                    PlayerName = _session.NameOf(_session.LocalPlayerId),
                    ModeName = ModeNames.Of(_match.Mode),
                    Outcome = outcome,
                    Kills = me.Kills,
                    Deaths = me.Deaths,
                    Accuracy = me.ShotsFired > 0 ? Mathf.Clamp01((float)me.ShotsHit / me.ShotsFired) : 0f,
                    IsMvp = res.MvpId == _session.LocalPlayerId,
                };
                recapComing = _postMatch.Finish(() => recap, false);
            }

            UiFeedback.PlayAt(UiCues.ResultBanner, _match.StartsAt + _match.Elapsed + MatchCountdown.CueLead, res.Draw ? UiSounds.Drawn : title == "VICTORY" ? UiSounds.Won : UiSounds.Lost);
            BuildRoster(true);
            _hud.ShowOver(title, mvp, xpLine, levelProgress, _roster, recapComing);
            _state = State.Over;
            if (NobodyAgainst(me.Team, rules)) _hud.Say(_lastToLeave + " left. The match ended with the score as it was.");
        }

        private bool NobodyAgainst(Team mine, MatchRules rules)
        {
            foreach (var kv in _match.Views)
                if (kv.Key != _session.LocalPlayerId && (!rules.Teams || kv.Value.Team != mine)) return false;
            return _lastToLeave != null;
        }

        // An exception here would repeat every frame: it switches this off once and is listed on the boot overlay.
        private void Update()
        {
            try { UpdateFrame(); }
            catch (System.Exception e) { Fault("MpFlow.Update", e); }
        }

        private void UpdateFrame()
        {
            if (_match != null) _match.Lost = _hold.Lost || _marker.Outdated;
            switch (_state)
            {
                case State.ScanQr:
                    TickQr();
                    break;
                case State.Connecting:
                    // An iPhone asks about the local network now; the time to read that does not count.
                    if (!Application.isFocused) _connectStarted += Time.unscaledDeltaTime;
                    if (Time.unscaledTime - _connectStarted > ConnectTimeout)
                        LeaveToHome(NotReached);
                    break;
                case State.ScanOrigin:
                    TickOrigin();
                    break;
                case State.HostLobby:
                case State.HostCode:
                    TickJoinCode();
                    break;
                case State.HostMarker:
                    TickMarker();
                    break;
                case State.HostBases:
                    TickBases();
                    break;
                case State.Match:
                    BodyCheckSetup.Tick();
                    TickMatch();
                    break;
            }
        }

        /// <summary>
        /// Plates and arcs run after every Update, so they use this frame's remote poses (placed in
        /// NetMatch.Update) and this frame's camera pose, whatever order the scripts update in.
        /// </summary>
        // An exception here would repeat every frame: it switches this off once and is listed on the boot overlay.
        private void LateUpdate()
        {
            try { LateUpdateFrame(); }
            catch (System.Exception e) { Fault("MpFlow.LateUpdate", e); }
        }

        /// <summary>
        /// Raised after a per-frame exception switched this mode off: the root takes the player
        /// back to the menu with a notice, so a broken match never just freezes (DECISIONS 84).
        /// </summary>
        public event System.Action Faulted;

        private void Fault(string where, System.Exception e)
        {
            BootDiagnostics.FrameFault(this, where, e);
            Faulted?.Invoke();
        }

        private void LateUpdateFrame()
        {
            if (_state != State.Match || _match == null) return;
            UpdateTags(_match.Local, RulesFor(_match.Mode));
            MarkTheWay(_match.Local);
        }

        private void TickQr()
        {
            var text = _qr?.Tick() ?? (_rig.GoesWithout ? StartedWith.JoinCode : null);
            if (text == null)
            {
                if (Time.unscaledTime - _scanStarted < ScanHelpSeconds) return;
                _scanStarted = float.PositiveInfinity; // said once
                _hud.SetScanText("Not read yet? Hold your phone about 30 cm from the large code, and the host's phone still.");
                return;
            }
            if (JoinInfo.IsOlder(text)) { LeaveToHome(Explain(RoomEnd.OtherVersion)); return; }
            if (!JoinInfo.TryParse(text, out var info))
            {
                _hud.SetScanText("That code is not a ROOMFIRE room. Scan the code on the host's screen.");
                return;
            }
            _qr = null;
            if (info.Version != JoinInfo.ProtocolVersion) { LeaveToHome(Explain(RoomEnd.OtherVersion)); return; }
            string joinName = TakeName();
            if (!_session.Connect(info, joinName, LocalFlags()))
            {
                LeaveToHome("Could not start the connection. Try again.");
                return;
            }
            _connectStarted = Time.unscaledTime;
            _state = State.Connecting;
            _hud.SetScanText("Joining room " + info.Code + "...");
        }

        private void TickMatch()
        {
            if (_match == null) return;
            var rules = RulesFor(_match.Mode);
            var me = _match.Local;
            if ((rules.Teams && me.Team != ColorScheme.Viewer) || ColorScheme.Preset != _linePreset) ApplyViewer(rules);

            if (Time.unscaledTime - _hpAt > 0.3f) _hp = me.Health;
            int clock = _match.Mode == GameModeKind.SearchAndDestroy ? Mathf.CeilToInt(_match.Objectives.RoundSecondsLeft)
                      : rules.TimeLimitSeconds > 0 ? Mathf.Max(0, Mathf.CeilToInt((float)rules.TimeLimitSeconds - _match.Elapsed)) : -1;
            int a, b;
            if (rules.Teams) { a = _match.ScoreAlpha; b = _match.ScoreBravo; }
            else
            {
                a = me.Kills; b = 0;
                for (int id = 0; id < NetSession.MaxPlayers; id++) // not foreach: through the interface that would allocate in every frame
                    if (id != _session.LocalPlayerId && _match.Views.TryGetValue(id, out var v) && v.Kills > b) b = v.Kills;
            }
            UpdateCountdown();
            if (_counting && rules.TimeLimitSeconds > 0) clock = (int)rules.TimeLimitSeconds;
            _hud.SetMatch(a, b, clock, me.Life == LifeState.Alive ? _hp : 0f, me.Protected && me.Life == LifeState.Alive && !_counting);
            _hud.SetStreaks(me.Life == LifeState.Alive ? me.StreakMask : 0, me.Overcharged);
            UpdateStreakMarks(me);

            if (me.WeaponId > 0 && me.WeaponId != EquippedId)
            {
                Equip(me.WeaponId);
                PreloadNext(me.WeaponId);
            }
            // Round 0 is "no round yet" (set at match start): the first round number to arrive is
            // adopted without a refill, so only a real round change refills, as on the host.
            int round = _match.Objectives.Round;
            if (_ammoRound <= 0) _ammoRound = round;
            if (me.Life == LifeState.Alive && (me.Deaths != _ammoDeaths || round != _ammoRound))
            {
                _ammoDeaths = me.Deaths;
                _ammoRound = round;
                _weapon.Controller.Refill();
            }

            UpdateLife(me, rules);
            string notice = Notice();
            if (notice != _notice)
            {
                _notice = notice;
                _hud.SetObjective(notice);
                _nextObjectiveText = 0f;
            }
            if (_match.IsObjectiveMode)
            {
                if (_sayGoal) _objectives.Draw(_match); // there to be seen while the line under the score still says the goal
                else UpdateObjectives(me);
            }
            UpdateRings(me.Life == LifeState.WalkingBack || _match.Phase == MatchPhase.RoundOver ? me.Team : (Team)255);
        }

        /// <summary>
        /// 3, 2, 1, GO on the host's clock: the numbers are drawn from the time left and their sounds handed to
        /// the audio clock ahead, so every phone in the room shows and plays them together. The line under the
        /// score says what ends the match meanwhile; before a later round it already says who attacks.
        /// </summary>
        private void UpdateCountdown()
        {
            double now = _session.Now, start = _match.LiveFrom;
            if (start != _countTo)
            {
                _countTo = start;
                _countCue = MatchCountdown.From;
            }
            int step = MatchCountdown.Step(now, start);
            _hud.SetCountdown(step, step == MatchCountdown.None ? 0f : (float)MatchCountdown.SinceStep(now, start, step));
            // A phone that comes in late sounds only what is still ahead.
            while (_countCue >= MatchCountdown.Go && now > start - _countCue) _countCue--;
            if (MatchCountdown.CueDue(now, start, _countCue))
            {
                UiFeedback.PlayAt(UiCues.Countdown, start - _countCue, _countCue);
                _countCue--;
            }
            bool counting = now < start;
            if (counting != _counting)
            {
                _counting = counting;
                _sayGoal = counting && _match.Objectives.Round <= 1;
                _hud.SetObjective(_sayGoal ? _countGoal : null);
                _nextObjectiveText = 0f;
            }
        }

        /// <summary>How big and strong the mark of a place is that can wait, 0 to 1; what cannot has the biggest, in the danger colour.</summary>
        private const float CanWait = 0.35f;
        private readonly Goal[] _goals = new Goal[Goals.Most];
        /// <summary>Keys of the marks for whom a Room Scan finds, clear of those of <see cref="Goals"/>.</summary>
        private const int ScanKey = 1 << 17;

        /// <summary>
        /// Which way to turn for the places of the match that want this player (<see cref="Goals"/>) and are not in
        /// the picture; between two rounds that is their own ring. A Room Scan points at everybody it finds: it is over
        /// before they have looked all round the room. None while the phone does not know where in the room it is.
        /// </summary>
        private void MarkTheWay(in NetPlayerView me)
        {
            var ways = _hud.Ways;
            var camera = _rig.WorldCamera;
            ways.Begin(camera);
            bool between = _match.Phase == MatchPhase.RoundOver;
            if ((between || _match.Phase == MatchPhase.Running) && _notice == null)
            {
                var feet = SharedOrigin.ToV3(SharedOrigin.ToShared(camera.transform.position));
                int n = Goals.For(_match.Objectives, _match.Layout, _session.LocalPlayerId, me.Team, between ? LifeState.WalkingBack : me.Life, feet, _goals);
                for (int i = 0; i < n; i++)
                    ways.Point(_goals[i].Key, SharedOrigin.ToWorld(new Vector3(_goals[i].Pos.X, _match.FloorY + Goals.Height, _goals[i].Pos.Z)),
                               _goals[i].Urgent ? 1f : CanWait);
                if (me.Life == LifeState.Alive && ScanIsFor(me))
                    for (int id = 0; id < NetSession.MaxPlayers; id++)
                        if (ScanFinds(id, out var rp)) ways.Point(ScanKey + id, rp.DevicePosition, 1f);
            }
            ways.End(Time.deltaTime);
        }

        /// <summary>
        /// Friend-or-foe plates and damage arcs, every frame of the match screen (late update). Only players whose
        /// pose is fresh and who are in play get a plate; arcs keep pointing at the attacker's
        /// latest synced position. Ids are walked by number so nothing is enumerated or allocated.
        /// </summary>
        private void UpdateTags(in NetPlayerView me, MatchRules rules)
        {
            var camera = _rig.WorldCamera;
            float now = Time.unscaledTime;
            var tags = _hud.Tags;
            tags.Begin();
            for (int id = 0; id < NetSession.MaxPlayers; id++)
            {
                if (!_match.Remotes.TryGetValue(id, out var rp) || !rp.Tracked) continue;
                _hud.Damage.SetSource(id, rp.DevicePosition);
                if (!_match.Views.TryGetValue(id, out var v) || !FoeTags.Tagged(v.Life)) continue;
                var side = FoeTags.SideOf(v.Team, me.Team, rules.Teams);
                tags.Place(id, rp.HeadTop, rp.BodyBottom, side, _session.NameOf(id), FoeTags.ShowsName(side, now - _hitAt[id]));
            }
            tags.End(camera, Time.unscaledDeltaTime);
            _hud.Damage.Tick(camera.transform, now);
        }

        private void UpdateLife(in NetPlayerView me, MatchRules rules)
        {
            if (me.Life != _shownLife)
            {
                var was = _shownLife;
                _shownLife = me.Life;
                if (me.Life == LifeState.Alive)
                {
                    SetOut(false);
                    _haveLastDeath = false;
                    _out.Forget();
                    Hear("respawn");
                }
                else
                {
                    if (was == LifeState.Alive) SetOut(true);
                    _hud.ShowDead(rules.RespawnEnabled ? "ELIMINATED" : "OUT THIS ROUND", KilledBy(),
                                  me.Life == LifeState.KillCam ? KillCamHint()
                                  : me.Life == LifeState.Spectating ? ""
                                  : rules.Teams ? "WALK BACK TO YOUR BASE RING AND HOLD STILL" : "WALK TO EITHER BASE RING AND HOLD STILL",
                                  rules.RespawnEnabled);
                    _saidWatched = Watching.Nobody - 1; // the card has nothing on a teammate yet
                }
            }

            if (me.Life == LifeState.KillCam) _out.ShowShot(_rig.WorldCamera.transform);
            else if (me.Life == LifeState.Spectating) UpdateWatch(me);
            else if (me.Life == LifeState.WalkingBack) _out.Hide();
            if (me.Life == LifeState.WalkingBack) _hud.SetHold(me.Hold);
            else _hud.SetHold(0f);
        }

        /// <summary>Down, or back up: the picture goes grey, the weapon sinks out of view and its buttons go (spec §5.5).</summary>
        private void SetOut(bool on)
        {
            SetGreyscale(on);
            _weapon.Motion.Stowed = on;
            OutChanged?.Invoke(on);
            if (on) return;
            _hud.HideDead();
            _out.Hide();
            _watched = Watching.Nobody;
        }

        /// <summary>The local player went down: who did it, with what, and the walk that led there, for the kill-cam.</summary>
        private void RememberDeath(KillEvent k)
        {
            _lastDeath = k;
            _haveLastDeath = true;
            _out.Forget();
            if (k.KillerId != k.VictimId && _match.Remotes.TryGetValue(k.KillerId, out var killer))
            {
                if (k.WeaponId > 0) _out.Remember(killer, _match.FloorY);
                for (int i = 0; i < MaxSentries && k.WeaponId <= 0; i++)
                    if (_sentries[i] != null && !_sentries[i].IsIdle && _sentries[i].Owner == k.KillerId)
                        _out.Remember(_sentries[i].MuzzleAt, _sentries[i].transform.position);
            }
            if (_shownLife == LifeState.Alive) return;
            _hud.SetDeadBy(KilledBy());
            if (_shownLife == LifeState.KillCam) _hud.SetDeadHint(KillCamHint());
        }

        private string KillCamHint() => !_out.Known ? "" : _lastDeath.WeaponId > 0 ? "THEIR LAST 3 SECONDS ARE DRAWN IN THE ROOM" : "THE LINE POINTS TO THE TURRET";

        /// <summary>What a player was taken out with: a weapon, or a turret (which has no number among the weapons).</summary>
        private static string KillerWeapon(in KillEvent k) =>
            k.WeaponId > 0 && k.WeaponId < WeaponCatalog.DisplayNames.Length ? WeaponCatalog.DisplayNames[k.WeaponId].ToUpperInvariant() : "SENTRY";

        private string KilledBy()
        {
            if (!_haveLastDeath || _lastDeath.KillerId == _lastDeath.VictimId || _lastDeath.KillerId >= NetSession.MaxPlayers) return "";
            string by = "BY " + _session.NameOf(_lastDeath.KillerId) + " \u00B7 " + KillerWeapon(_lastDeath);
            return _lastDeath.WeaponId > 0 ? by + " \u00B7 " + Mathf.RoundToInt(_lastDeath.Distance) + " M" : by;
        }

        /// <summary>
        /// Out for the round: the teammate being watched is marked in the room, and the card says who it is, their
        /// health and weapon. No picture leaves a phone, so what is shared of their view is where they stand and aim.
        /// Once the round is over there is nobody to watch, but a way back to go.
        /// </summary>
        private void UpdateWatch(in NetPlayerView me)
        {
            bool over = _match.Phase == MatchPhase.RoundOver;
            _inPlay = 0;
            for (int id = 0; id < NetSession.MaxPlayers && !over; id++)
                if (_match.Remotes.ContainsKey(id) && _match.Views.TryGetValue(id, out var v) && v.Team == me.Team && v.Life == LifeState.Alive)
                    _inPlay |= 1 << id;
            _watched = Watching.Keep(_inPlay, _watched);
            _hud.SetWatchNext(Watching.Several(_inPlay));
            if (_watched == Watching.Nobody)
            {
                _out.Hide();
                _hud.SetDeadHint(over ? "THE NEXT ROUND STARTS WHEN EVERYBODY IS BACK IN THEIR RING"
                                      : "YOUR TEAM IS OUT. THE ROUND IS NOT OVER YET");
                _saidWatched = _watched;
                return;
            }
            _out.Watch(_match.Remotes[_watched]);
            var mate = _match.Views[_watched];
            int health = Mathf.CeilToInt(mate.Health);
            if (_saidWatched == _watched && _saidHealth == health && _saidWeapon == mate.WeaponId) return;
            _saidWatched = _watched;
            _saidHealth = health;
            _saidWeapon = mate.WeaponId;
            _hud.SetDeadHint("WATCHING " + _session.NameOf(_watched) + " \u00B7 " + health + " HP \u00B7 " + WeaponName(mate.WeaponId));
        }

        private readonly MatchNews _news = new MatchNews();

        private void UpdateObjectives(in NetPlayerView me)
        {
            _objectives.Draw(_match);
            var o = _match.Objectives;
            if (_counting) _news.Reset();
            else
            {
                V3? feet = null;
                if (me.Life == LifeState.Alive) feet = SharedOrigin.ToV3(SharedOrigin.ToShared(_rig.WorldCamera.transform.position));
                int news = _news.Next(o, _match.ScoreAlpha, _match.ScoreBravo, me.Team, feet);
                if (news != MatchNews.None) UiFeedback.Play(news > 0 ? UiCues.NewsGood : UiCues.NewsBad);
            }

            // S&D hold button: attackers plant on a site, defenders defuse the planted one.
            bool show = false;
            string label = null;
            float progress = 0f;
            if (_match.Mode == GameModeKind.SearchAndDestroy && me.Life == LifeState.Alive && _match.IsLive)
            {
                var sites = _match.Layout.SitesFor(o.Attacking);
                bool attacking = me.Team == o.Attacking;
                for (int s = 0; s < sites.Length; s++)
                {
                    if (!StandsIn(sites[s], _match.Layout.SiteSize)) continue;
                    if (attacking && !o.Planted) { show = true; label = "HOLD TO PLANT"; progress = o.PlantSite == s ? o.PlantProgress : 0f; }
                    else if (!attacking && o.Planted && o.PlantSite == s) { show = true; label = "HOLD TO DEFUSE"; progress = o.DefuseProgress; }
                }
            }
            _hud.SetInteract(show, label, progress);
            if (!show) _match.SetInteract(false);

            if (Time.unscaledTime < _nextObjectiveText) return;
            _nextObjectiveText = Time.unscaledTime + ObjectiveTextInterval;
            _hud.SetObjective(_notice ?? ObjectiveText(me));
        }

        /// <summary>This phone is within <paramref name="radius"/> of a place in shared space.</summary>
        private bool StandsIn(V3 place, float radius)
        {
            var feet = SharedOrigin.ToShared(_rig.WorldCamera.transform.position);
            float dx = feet.x - place.X, dz = feet.z - place.Z;
            return dx * dx + dz * dz <= radius * radius;
        }

        // The host's word decides every hit, so say why nothing happens. After half a minute the transport ends the session.
        private const double HostSilentSeconds = 1.5;
        private const string NoHost = "NO CONNECTION TO THE HOST", NoRoom = "LOST THE ROOM. LOOK AROUND SLOWLY",
            NoRoomHost = "STILL LOST. TAP MENU, SHOW SYNC CODE", NoRoomGuest = "STILL LOST. TAP MENU, SCAN SYNC CODE AGAIN",
            OldOrigin = "SYNC LOST. TAP MENU, SCAN SYNC CODE AGAIN", NoLight = "TOO DARK FOR THE CAMERA. TURN ON A LIGHT";
        private string _notice;

        /// <summary>Why nothing the player does counts right now, in place of the objective; null when it does.</summary>
        private string Notice()
        {
            if (_counting) return null;
            if (_session.HostSilence > HostSilentSeconds) return NoHost;
            if (_marker.Outdated) return OldOrigin;
            if (!_hold.Lost) return null;
            if (_rig.Trouble == RoomTrouble.Dark) return NoLight; // no other phone or code helps with that
            return !_hold.LostForLong ? NoRoom : _session.IsHost ? NoRoomHost : NoRoomGuest;
        }

        private static readonly string[] ZoneLetters = { "A", "B", "C" };

        /// <summary>One status line for the objective (built 4 times a second at most).</summary>
        private string ObjectiveText(in NetPlayerView me)
        {
            var o = _match.Objectives;
            switch (_match.Mode)
            {
                case GameModeKind.Domination:
                {
                    var sb = new System.Text.StringBuilder(64);
                    for (int z = 0; z < 3; z++)
                    {
                        if (z > 0) sb.Append("   ");
                        sb.Append(ZoneLetters[z]).Append(' ').Append(TeamWord(o.ZoneOwner[z], "OPEN"));
                        if (o.ZoneProgress[z] > 0.01f && o.ZoneClaimant[z] != Team.None)
                            sb.Append(" (").Append(TeamWord(o.ZoneClaimant[z], "")).Append(' ')
                              .Append(Mathf.RoundToInt(o.ZoneProgress[z] * 100f)).Append("%)");
                    }
                    return sb.ToString();
                }
                case GameModeKind.CaptureTheFlag:
                {
                    var own = me.Team == Team.Bravo ? 2 : 1;
                    var enemy = 3 - own;
                    return "YOUR FLAG " + FlagWord(o, own) + "   ENEMY FLAG " + FlagWord(o, enemy);
                }
                case GameModeKind.KillConfirmed:
                    return o.Tags.Count == 0 ? "PICK UP TAGS: ENEMY TAGS SCORE, YOUR TEAM'S DENY"
                                             : o.Tags.Count + (o.Tags.Count == 1 ? " TAG ON THE FLOOR" : " TAGS ON THE FLOOR");
                case GameModeKind.SearchAndDestroy:
                {
                    if (_match.Phase == MatchPhase.RoundOver)
                        return "ROUND " + Mathf.Max(1, o.Round) + (_news.Point > 0 ? " WON. " : _news.Point < 0 ? " LOST. " : " IS OVER. ") +
                            (StandsIn(_match.Layout.BaseOf(me.Team), ObjectiveLayout.BaseRadius) ? "WAIT HERE FOR THE OTHERS" : "WALK BACK TO YOUR BASE RING");
                    string role = me.Team == o.Attacking ? "ATTACK: PLANT AT A OR B" : "DEFEND A AND B";
                    if (o.Planted) role = "BOMB PLANTED AT " + (o.PlantSite == 1 ? "B" : "A") + (me.Team == o.Attacking ? ": PROTECT IT" : ": DEFUSE IT");
                    return "ROUND " + Mathf.Max(1, o.Round) + "   " + role;
                }
            }
            return null;
        }

        private static string TeamWord(Team t, string none) => t == Team.Alpha ? "ALPHA" : t == Team.Bravo ? "BRAVO" : none;

        private string FlagWord(ObjectiveState o, int t)
        {
            switch (o.Flag[t])
            {
                case FlagState.Carried:
                    if (o.FlagCarrier[t] != _session.LocalPlayerId) return "TAKEN BY " + _session.NameOf(o.FlagCarrier[t]);
                    return o.Flag[3 - t] == FlagState.AtBase ? "WITH YOU: GET HOME" : "WITH YOU"; // it counts only with their own flag there
                case FlagState.Dropped: return "DROPPED";
                default: return "HOME";
            }
        }

        // ------------------------------------------------------------------ killstreaks

        private void OnStreak(int player, Killstreak kind, Vector3 sharedPos)
        {
            if (_match == null) return;
            string name = _session.NameOf(player);
            bool mine = player == _session.LocalPlayerId;
            switch (kind)
            {
                case Killstreak.RoomScan:
                    _hud.PushFeed(name + " CALLED ROOM SCAN", mine);
                    _match.Views.TryGetValue(player, out var v);
                    _scanOwner = player;
                    _scanTeam = v.Team;
                    _scanUntil = Time.unscaledTime + Killstreaks.RoomScanSeconds;
                    break;
                case Killstreak.Overcharge:
                    _hud.PushFeed(name + " CALLED OVERCHARGE", mine);
                    break;
                case Killstreak.SentryDrop:
                    _hud.PushFeed(name + " CALLED A SENTRY", mine);
                    DropSentry(player, sharedPos);
                    break;
            }
        }

        /// <summary>A turret comes down where the host said, facing the way its owner looks; your side's light is one colour, any other's the other.</summary>
        private void DropSentry(int player, Vector3 sharedPos)
        {
            _match.Views.TryGetValue(player, out var owner);
            bool teams = RulesFor(_match.Mode).Teams;
            bool ally = player == _session.LocalPlayerId || (teams && owner.Team == _match.Local.Team && owner.Team != Team.None);
            Vector3 ahead = _rig.WorldCamera.transform.forward;
            if (player != _session.LocalPlayerId && _match.Remotes.TryGetValue(player, out var rp)) ahead = rp.DeviceForward;
            float yaw = SharedOrigin.SharedYaw(ahead.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(ahead) : Quaternion.identity);
            for (int i = 0; i < MaxSentries; i++)
            {
                if (_sentries[i] == null) _sentries[i] = SentryView.Create(transform, _fx);
                if (_sentries[i] == null) return; // no art, no turret to see: its shots still count
                if (!_sentries[i].IsIdle) continue;
                _sentries[i].Deploy(player, teams ? owner.Team : Team.None, SharedOrigin.ToV3(sharedPos), yaw, ally, ally ? ColorScheme.AllyColor : ColorScheme.EnemyColor);
                return;
            }
        }

        /// <summary>Whom a turret looks at: the nearest it may hurt, as the host reckons it (<see cref="Sentry.Tick"/>).</summary>
        private void AimSentry(SentryView s, in NetPlayerView me)
        {
            bool teams = RulesFor(_match.Mode).Teams, found = false, atMe = false;
            float best = Sentry.Range * Sentry.Range;
            Vector3 at = default;
            if (s.Owner != _session.LocalPlayerId && me.Life == LifeState.Alive && !me.Protected && !(teams && me.Team == s.Team))
            {
                var eye = _rig.WorldCamera.transform;
                if (Sentry.Nearer(s.Place, SharedOrigin.ToV3(SharedOrigin.ToShared(eye.position)), ref best))
                {
                    found = atMe = true;
                    at = eye.position + eye.right * 0.16f - Vector3.up * 0.14f; // past the phone, so its rounds are seen to go by
                }
            }
            for (int id = 0; id < NetSession.MaxPlayers; id++)
            {
                if (id == s.Owner || !_match.Remotes.TryGetValue(id, out var rp) || !rp.Tracked) continue;
                if (!_match.Views.TryGetValue(id, out var v) || v.Life != LifeState.Alive || v.Protected || (teams && v.Team == s.Team)) continue;
                if (!Sentry.Nearer(s.Place, SharedOrigin.ToV3(SharedOrigin.ToShared(rp.DevicePosition)), ref best)) continue;
                found = true;
                atMe = false;
                at = Vector3.Lerp(rp.BodyBottom, rp.HeadTop, 0.7f);
            }
            s.Look(found, at, atMe);
        }

        /// <summary>A Room Scan is on, and it is this player's own or one of their side's.</summary>
        private bool ScanIsFor(in NetPlayerView me) => Time.unscaledTime < _scanUntil &&
            (_scanOwner == _session.LocalPlayerId || (RulesFor(_match.Mode).Teams && _scanTeam == me.Team && me.Team != Team.None));

        /// <summary>Whether it finds the player with this id: in play, somewhere this phone knows, and against whoever called it.</summary>
        private bool ScanFinds(int id, out RemotePlayer rp) =>
            _match.Remotes.TryGetValue(id, out rp) && rp.Tracked && _match.Views.TryGetValue(id, out var v) && v.Life == LifeState.Alive &&
            id != _scanOwner && !(RulesFor(_match.Mode).Teams && v.Team == _scanTeam);

        private void UpdateStreakMarks(in NetPlayerView me)
        {
            // Room Scan: the activator's side sees every enemy as a post in the enemy colour for a few seconds.
            int n = 0;
            if (ScanIsFor(me))
            {
                for (int id = 0; id < NetSession.MaxPlayers && n < _scanLines.Length; id++)
                {
                    if (!ScanFinds(id, out var rp)) continue;
                    var p = rp.DevicePosition;
                    var floor = SharedOrigin.ToWorld(new Vector3(0f, _match.FloorY, 0f)).y;
                    _lineScratch[0] = new Vector3(p.x, floor, p.z);
                    _lineScratch[1] = new Vector3(p.x, p.y + 0.4f, p.z);
                    _scanLines[n].SetPositions(_lineScratch);
                    _scanLines[n].startColor = _scanLines[n].endColor = ColorScheme.EnemyColor;
                    _scanLines[n].enabled = true;
                    n++;
                }
            }
            for (int i = n; i < _scanLines.Length; i++) if (_scanLines[i].enabled) _scanLines[i].enabled = false;

            for (int i = 0; i < MaxSentries; i++)
                if (_sentries[i] != null && !_sentries[i].IsIdle) AimSentry(_sentries[i], me);
        }

        private void ClearStreakMarks()
        {
            _scanUntil = 0f;
            _scanOwner = -1;
            for (int i = 0; i < _scanLines.Length; i++) _scanLines[i].enabled = false;
            for (int i = 0; i < MaxSentries; i++) if (_sentries[i] != null) _sentries[i].Remove();
        }

        private void UpdateRings(Team highlight)
        {
            float floor = _match.FloorY;
            DrawRing(_ringA, _match.BaseAlpha, floor, highlight == Team.Alpha || highlight == Team.None);
            DrawRing(_ringB, _match.BaseBravo, floor, highlight == Team.Bravo || highlight == Team.None);
        }

        private void DrawRing(LineRenderer ring, Vector3 sharedCenter, float floor, bool strong)
        {
            float r = NetMatch.BaseRadius;
            for (int i = 0; i < RingPoints; i++)
            {
                float t = i * (Mathf.PI * 2f / RingPoints);
                var p = new Vector3(sharedCenter.x + Mathf.Cos(t) * r, floor + 0.01f, sharedCenter.z + Mathf.Sin(t) * r);
                _ringScratch[i] = SharedOrigin.ToWorld(p);
            }
            ring.SetPositions(_ringScratch);
            ring.widthMultiplier = strong ? 0.05f : 0.03f;
        }

        private void Equip(int id)
        {
            var def = _config.GetWeapon(id);
            if (def == null) return;
            _weapon.Equip(def);
        }

        // ------------------------------------------------------------------ world marks and grading

        private void ShowWorldMarks(bool on)
        {
            _ringA.enabled = on;
            _ringB.enabled = on;
            if (!on)
            {
                _objectives.HideAll();
                _hud.SetObjective(null);
                _hud.SetInteract(false, null, 0f);
            }
        }

        private void SetGreyscale(bool on)
        {
            _greyscale.weight = on ? 1f : 0f;
            // Post-processing costs frame time, so it runs only while the player is dead.
            if (_cameraData != null) _cameraData.renderPostProcessing = on;
            if (_viewModelData != null) _viewModelData.renderPostProcessing = on;
        }

        private static Volume CreateGreyscale(Transform parent)
        {
            var go = new GameObject("DeathGrade");
            go.transform.SetParent(parent, false);
            var volume = go.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 100f;
            volume.weight = 0f;
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            var grade = profile.Add<ColorAdjustments>(true);
            grade.saturation.Override(-100f);
            grade.contrast.Override(12f);
            grade.postExposure.Override(-0.35f);
            volume.sharedProfile = profile;
            return volume;
        }

        internal static LineRenderer CreateLine(string name, Transform parent, Color color, float width, int points, bool loop)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var line = go.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.loop = loop;
            line.positionCount = points;
            line.widthMultiplier = width;
            line.numCapVertices = 2;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.material = RuntimeMaterials.Transparent(name, Texture2D.whiteTexture, Color.white, false);
            line.startColor = line.endColor = color;
            line.enabled = false;
            return line;
        }

        /// <summary>Room-line colour of <paramref name="team"/>: ally or enemy to the local player, or neutral.</summary>
        internal static Color ColorOf(Team team) => ColorScheme.TeamColor(team);

        // ------------------------------------------------------------------ names

        public static string ModeName(GameModeKind m)
        {
            switch (m)
            {
                case GameModeKind.TeamDeathmatch: return "TEAM DEATHMATCH";
                case GameModeKind.FreeForAll: return "FREE FOR ALL";
                case GameModeKind.Domination: return "DOMINATION";
                case GameModeKind.CaptureTheFlag: return "CAPTURE THE FLAG";
                case GameModeKind.KillConfirmed: return "KILL CONFIRMED";
                case GameModeKind.SearchAndDestroy: return "SEARCH AND DESTROY";
                case GameModeKind.GunGame: return "GUN GAME";
                default: return "MATCH";
            }
        }

        private static string ModeTag(GameModeKind m)
        {
            switch (m)
            {
                case GameModeKind.TeamDeathmatch: return "TDM";
                case GameModeKind.FreeForAll: return "FFA";
                case GameModeKind.Domination: return "DOM";
                case GameModeKind.CaptureTheFlag: return "CTF";
                case GameModeKind.KillConfirmed: return "KC";
                case GameModeKind.SearchAndDestroy: return "S&D";
                case GameModeKind.GunGame: return "GUN";
                default: return "";
            }
        }
    }
}
