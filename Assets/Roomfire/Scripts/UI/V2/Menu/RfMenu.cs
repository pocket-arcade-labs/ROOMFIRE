using System;
using System.Collections.Generic;
using Roomfire.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI.V2
{
    /// <summary>One player as the lobby and the results show them.</summary>
    public struct RfMenuPlayer
    {
        public string Name;
        public Team Team;
        public bool IsLocal, IsHost, IsMvp;
        public int Kills, Deaths, Score;
    }

    /// <summary>What the menu screens draw. The game writes it, then calls <see cref="RfMenu.Refresh"/>.</summary>
    public sealed class RfMenuState
    {
        public Texture2D Logo;
        public string PlayerName = "";
        public int Level = 1, BestWave;
        public float LevelProgress;
        public int WeaponId = WeaponCatalog.CorvinRifle;

        // room
        public bool IsHost, MarkerShown;
        /// <summary>Why the host cannot start yet, or null when they can.</summary>
        public string StartBlocked;
        public GameModeKind Mode;
        public Texture2D JoinQr;
        public string RoomCode = "";
        public string FriendsNote = "", RoomNote = "";
        public string ScanTitle = "", ScanText = "";
        /// <summary>Placing the bases: whose it is, what to do, and why it cannot stand where the camera points (null when it can).</summary>
        public string BaseTitle = "", BaseText = "", BaseBlocked;
        /// <summary>The host has placed them in this room already.</summary>
        public bool BasesPlaced;
        public readonly List<RfMenuPlayer> Players = new List<RfMenuPlayer>(8);

        // results
        public string ResultTitle = "", ResultMvp = "", ResultXp = "";
        public bool HasRecap;
        /// <summary>The room closed behind the results.</summary>
        public bool RoomGone;

        // pause
        public string PauseNote, ReanchorLabel, LeaveTitle, LeaveText;
        /// <summary>The host's match still lets friends in, so the menu offers the join code.</summary>
        public bool PauseJoinCode;

        // settings
        public UiTextSize TextSize;
        public bool ReduceMotion, ReduceFlashing, Haptics = true;
        public float Volume = 1f;
        public int Palette;
        /// <summary>1 matches are recorded for a recap, 0 they are not, -1 the player has not been asked yet.</summary>
        public int RecordMatches = -1;
        /// <summary>No video can be made here (a browser): nothing is asked about it, and no setting speaks of it.</summary>
        public bool NoVideo;
        /// <summary>Keep the whole match as a video too (creator mode, spec 11.2).</summary>
        public bool FullMatch;
        /// <summary>What that video shows and sounds like: HudCapture and CreatorAudio by number.</summary>
        public int FullMatchScreen, FullMatchSound;
        /// <summary>The solo modes are played in the photographed room, without the camera (DECISIONS 206). Chosen on the home screen.</summary>
        public bool VirtualRoom;
        /// <summary>For the thumb that turns the player there: how far (slow, normal, fast), and whether the view helps it on a drone (DECISIONS 209).</summary>
        public int TurnSpeed = 1;
        public bool AimHelp = true;
        /// <summary>There is no camera to choose instead (a browser), so nothing is asked.</summary>
        public bool NoRoomChoice;

        /// <summary>The team this phone's player is on, so colours read as ally and enemy.</summary>
        public Team Viewer
        {
            get
            {
                for (int i = 0; i < Players.Count; i++) if (Players[i].IsLocal) return Players[i].Team;
                return Team.None;
            }
        }
    }

    /// <summary>
    /// The front end on <see cref="RfShell"/>: play safe, home, play with friends, scan, lobby, modes,
    /// armoury, settings, licences, pause and results. Views only: every choice leaves as an event and
    /// the game answers by changing <see cref="State"/>. The game's own flow owns where the player is, so
    /// back on its screens asks the game (<see cref="BackRequested"/>) instead of popping.
    /// </summary>
    public sealed class RfMenu
    {
        public const string Safety = "safety", Home = "home", Friends = "friends", Scan = "scan", Lobby = "lobby", Bases = "bases",
            Modes = "modes", Armoury = "armoury", Settings = "settings", Licences = "licences", Pause = "pause", Results = "results";
        /// <summary>The dialog of <see cref="SayNoAr"/>.</summary>
        public const string NoAr = "no-ar";

        private readonly VisualElement _host;
        public RfShell Shell { get; }
        public RfMenuState State { get; } = new RfMenuState();
        public bool Visible { get; private set; }
        /// <summary>The flow screen last shown (screens opened over it, such as settings, don't change it); null while hidden.</summary>
        public string Flow { get; private set; }
        /// <summary>The screen on top, or null while the menu is hidden.</summary>
        public string Current => Visible ? Shell.Current?.Id : null;
        /// <summary>The frame it was hidden in.</summary>
        private int _hidden;

        public event Action SafetyAccepted, CamRequested, PveRequested, FriendsRequested;
        public event Action HostRequested, JoinRequested, MarkerRequested, StartRequested, RescanRequested;
        /// <summary>The host: the join code as large as the screen.</summary>
        public event Action CodeRequested;
        /// <summary>The host: place the two bases (or place them anew); put one where the camera points.</summary>
        public event Action BasesRequested, BaseRequested;
        /// <summary>Leave the room: the host closes it, a guest walks out. Confirmed already.</summary>
        public event Action LeaveRoomRequested;
        public event Action AgainRequested, RecapRequested;
        public event Action ResumeRequested, ReanchorRequested, LeaveMatchRequested;
        public event Action<GameModeKind> ModePicked;
        public event Action<int> WeaponPicked;
        /// <summary>A setting changed; read them from <see cref="State"/>.</summary>
        public event Action SettingsChanged;
        /// <summary>Back on a screen the game's flow owns (its id): friends, scan, bases.</summary>
        public event Action<string> BackRequested;

        public RfMenu(VisualElement host)
        {
            _host = host;
            // Taken before the HUD under it, so a tap beside a button never fires the weapon.
            host.pickingMode = PickingMode.Position;
            Shell = RfShell.Create(host);
            var sheet = RfTheme.Sheet("UI/v2/Menu/Menu");
            if (sheet != null) Shell.Root.styleSheets.Add(sheet);
            else Debug.LogWarning("RfMenu: missing Resources/UI/v2/Menu/Menu.uss");
            Shell.Register(Safety, () => new RfSafetyScreen(this));
            Shell.Register(Home, () => new RfHomeScreen(this));
            Shell.Register(Friends, () => new RfFriendsScreen(this));
            Shell.Register(Scan, () => new RfScanScreen(this));
            Shell.Register(Lobby, () => new RfLobbyScreen(this));
            Shell.Register(Bases, () => new RfBasesScreen(this));
            Shell.Register(Modes, () => new RfModesScreen(this));
            Shell.Register(Armoury, () => new RfArmouryScreen(this));
            Shell.Register(Settings, () => new RfSettingsScreen(this));
            Shell.Register(Licences, () => new RfLicencesScreen(this));
            Shell.Register(Pause, () => new RfPauseScreen(this));
            Shell.Register(Results, () => new RfResultsScreen(this));
            Hide();
        }

        /// <summary>Goes to a screen of the game's flow. Whatever was opened over the last one is dropped.</summary>
        public void Show(string id)
        {
            // Back over the game after a while: the screen from before it must not be seen leaving. Hidden and shown in one
            // frame (LEAVE, then the home screen), the one still follows the other.
            if (!Visible && Time.frameCount != _hidden && Shell.Current != null && Shell.Current.Id != id) Shell.Blank();
            Visible = true;
            Flow = id;
            _host.style.display = DisplayStyle.Flex;
            Shell.RouteSystemBack = true;
            ApplySettings();
            Shell.CloseOverlay();
            Shell.ResetTo(id);
            Refresh();
        }

        public void Hide()
        {
            if (Visible) _hidden = Time.frameCount;
            Visible = false;
            Flow = null;
            _host.style.display = DisplayStyle.None;
            // The match owns back while the menu is away.
            Shell.RouteSystemBack = false;
        }

        /// <summary>Redraws the screen on top from <see cref="State"/>.</summary>
        public void Refresh() => (Shell.Current as RfMenuScreen)?.Redraw();

        /// <summary>One line over the current screen.</summary>
        public void Toast(string text) => Shell.ShowReason(text);

        internal void ApplySettings()
        {
            RfTheme.SetTextSize(Shell.Root, State.TextSize);
            RfTheme.SetReduceMotion(Shell.Root, State.ReduceMotion);
        }

        internal void ChangeSettings()
        {
            ApplySettings();
            SettingsChanged?.Invoke();
        }

        internal void Raise(string what)
        {
            switch (what)
            {
                case "safety": SafetyAccepted?.Invoke(); break;
                case "cam": CamRequested?.Invoke(); break;
                case "pve": PveRequested?.Invoke(); break;
                case "friends": FriendsRequested?.Invoke(); break;
                case "host": HostRequested?.Invoke(); break;
                case "join": JoinRequested?.Invoke(); break;
                case "code": CodeRequested?.Invoke(); break;
                case "marker": MarkerRequested?.Invoke(); break;
                case "start": StartRequested?.Invoke(); break;
                case "rescan": RescanRequested?.Invoke(); break;
                case "base": BaseRequested?.Invoke(); break;
                case "bases": BasesRequested?.Invoke(); break;
                case "leave-room": LeaveRoomRequested?.Invoke(); break;
                case "again": AgainRequested?.Invoke(); break;
                case "recap": RecapRequested?.Invoke(); break;
                case "resume": ResumeRequested?.Invoke(); break;
                case "reanchor": ReanchorRequested?.Invoke(); break;
                case "leave-match": LeaveMatchRequested?.Invoke(); break;
                default: throw new ArgumentException("RfMenu: no event " + what);
            }
        }

        internal void Back(string screen) => BackRequested?.Invoke(screen);
        internal void Pick(GameModeKind mode) { State.Mode = mode; ModePicked?.Invoke(mode); }
        internal void Pick(int weapon) { State.WeaponId = weapon; WeaponPicked?.Invoke(weapon); }

        /// <summary>Asks before the room is left; the host is told that it closes for everyone.</summary>
        internal void AskLeaveRoom()
        {
            var d = new RfDialog
            {
                Title = RfStrings.Get(State.IsHost ? "menu.leave.host_title" : "menu.leave.guest_title"),
                Body = RfStrings.Get(State.IsHost ? "menu.leave.host_body" : "menu.leave.guest_body"),
                Action = RfStrings.Get(State.IsHost ? "menu.leave.host_action" : "menu.leave.guest_action"),
                CloseOnConfirm = true,
            };
            d.confirmed += () => Raise("leave-room");
            Shell.ShowDialog("leave-room", d);
        }

        /// <summary>
        /// The mode that was opened cannot see the room: Google's AR service is missing (<paramref name="install"/>), or AR
        /// did not start for another reason. <paramref name="again"/> opens the mode once more, and Google offers its
        /// service once more; <paramref name="notNow"/> runs when the player turns that down.
        /// </summary>
        public void SayNoAr(bool install, Action again, Action notNow = null)
        {
            var d = new RfDialog
            {
                Title = RfStrings.Get(install ? "menu.ar.install_title" : "menu.ar.failed_title"),
                Body = RfStrings.Get(install ? "menu.ar.install_body" : "menu.ar.failed_body"),
                Action = RfStrings.Get(install ? "menu.ar.install_action" : "menu.ar.failed_action"),
                Cancel = RfStrings.Get("menu.ar.not_now"),
                ActionKind = RfActionKind.Primary,
                CloseOnConfirm = true,
            };
            d.confirmed += again;
            d.cancelled += notNow;
            Shell.ShowDialog(NoAr, d);
        }
    }

    /// <summary>
    /// A menu screen: a body between the top band and the bottom, and an optional bar on the primary's
    /// row, both on the shell's grid and moved with it (rotation, notch side, text size).
    /// </summary>
    public abstract class RfMenuScreen : RfScreen
    {
        private const float Gap = 24f;
        protected readonly RfMenu Menu;
        protected readonly VisualElement Body, Bar;
        private RfShell _bound;
        protected RfMenuState State => Menu.State;

        protected RfMenuScreen(RfMenu menu, bool bar = false)
        {
            Menu = menu;
            Body = RfDom.El(this, "rf-menu-body");
            Body.pickingMode = PickingMode.Ignore;
            if (bar)
            {
                Bar = RfDom.El(this, "rf-menu-bar");
                Bar.pickingMode = PickingMode.Ignore;
            }
        }

        public override UiScrim Scrim => UiScrim.Solid;

        protected internal override void OnEnter()
        {
            if (_bound == null && Shell != null)
            {
                _bound = Shell;
                Shell.GridChanged += _ => Place();
                Shell.ChromeInsetsChanged += _ => Place();
            }
            Place();
            Redraw();
        }

        /// <summary>Draws the state again, and the chrome with it.</summary>
        public void Redraw()
        {
            Draw();
            RefreshChrome();
        }

        protected virtual void Draw() { }

        private void Place()
        {
            // The insets are the top screen's: a screen that is leaving keeps the place it had.
            if (_bound == null || _bound.Current != this) return;
            var g = _bound.Grid;
            if (g.Height <= 0f) return;
            float barTop = g.Height - g.ActionBarTop;
            var insets = _bound.ChromeInsets;
            Body.style.left = g.Left;
            Body.style.width = g.ContentWidth;
            Body.style.top = insets.Top + (Title != null ? Gap : 0f);
            Body.style.bottom = Primary != null || Bar != null ? Mathf.Max(barTop, insets.Bottom) + Gap : g.BottomInset + UiGrid.EdgeMargin;
            if (Bar == null) return;
            Bar.style.left = g.Left;
            Bar.style.width = Primary != null ? g.SpanWidth(9) : g.ContentWidth;
            Bar.style.bottom = g.Height - g.ActionBarTop - UiGrid.ActionBarHeight;
        }

        protected static ScrollView Scroller(VisualElement parent, string classes)
        {
            var box = RfDom.El(parent, classes);
            var s = new ScrollView(ScrollViewMode.Vertical)
            {
                verticalScrollerVisibility = ScrollerVisibility.Hidden,
                horizontalScrollerVisibility = ScrollerVisibility.Hidden,
            };
            s.AddToClassList("rf-menu-scroll");
            box.Add(s);
            box.Add(new RfScrollClip());
            return s;
        }

        protected static RfButton Button(VisualElement parent, string text, string icon, Action press, string classes = null,
            RfButtonVariant variant = RfButtonVariant.Secondary)
        {
            var b = new RfButton(text, variant, icon);
            RfDom.AddClasses(b, classes);
            b.clicked += press;
            parent?.Add(b);
            return b;
        }

        protected static string WeaponName(int id) => WeaponCatalog.IsValid(id) ? WeaponCatalog.DisplayNames[id] : "";

        protected static string ClassName(int id)
        {
            switch (WeaponCatalog.Get(id).Class)
            {
                case WeaponClass.Sidearm: return RfStrings.Get("weapon.class.sidearm");
                case WeaponClass.Smg: return RfStrings.Get("weapon.class.smg");
                case WeaponClass.AssaultRifle: return RfStrings.Get("weapon.class.rifle");
                case WeaponClass.Shotgun: return RfStrings.Get("weapon.class.shotgun");
                case WeaponClass.Marksman: return RfStrings.Get("weapon.class.marksman");
                default: return RfStrings.Get("weapon.class.lmg");
            }
        }

        /// <summary>Side view of the weapon's own game model (Resources/UI/v2/Menu/weapon_N).</summary>
        protected static Texture2D WeaponImage(int id) => Resources.Load<Texture2D>("UI/v2/Menu/weapon_" + id);

        protected static RfTeam Side(Team team, Team viewer) =>
            team == Team.None || viewer == Team.None ? RfTeam.None : team == viewer ? RfTeam.Ally : RfTeam.Enemy;
    }
}
