using System.Collections.Generic;
using Roomfire.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI.V2
{
    /// <summary>The notice before anything else: it leads to Home and has no way back.</summary>
    /// <remarks>
    /// Also where the player says whether matches are recorded (a forced choice, nothing picked for them) and,
    /// off iPhones, where Google asks for its line on ARCore to stand (DECISIONS 143).
    /// </remarks>
    public sealed class RfSafetyScreen : RfMenuScreen
    {
        public const string GooglePrivacy = "https://policies.google.com/privacy";
        private readonly RfSegmented _record;
        private readonly ScrollView _list;
        private readonly RfListRow _question;

        public override string Id => RfMenu.Safety;
        public override string Title => RfStrings.Get("safety.title");
        public override string Eyebrow => RfStrings.Get("safety.eyebrow");
        public override RfNav Nav => RfNav.None;
        public override UiBackPolicy Back => UiBackPolicy.PassToSystem;
        public override RfPrimary Primary => new RfPrimary
        {
            Text = RfStrings.Get("safety.action"),
            Disabled = State.RecordMatches < 0,
            DisabledReason = RfStrings.Get("safety.record_first"),
        };

        public RfSafetyScreen(RfMenu menu) : base(menu)
        {
            var list = _list = Scroller(Body, "rf-menu-settings");
            var plate = RfDom.El(list, "rf-plate rf-menu-safety");
            Line(plate, "clearfloor", RfStrings.Get("safety.floor"), RfStrings.Get("safety.floor_text"));
            Line(plate, "friends", RfStrings.Get("safety.friends"), RfStrings.Get("safety.friends_text"));
            Line(plate, "nostranger", RfStrings.Get("safety.aim"), RfStrings.Get("safety.aim_text"));
            Line(plate, "ondevice", RfStrings.Get("safety.camera"), RfStrings.Get("safety.camera_text"));

            _record = new RfSegmented { Options = RfStrings.Get("safety.record_options") };
            _record.changed += i => { State.RecordMatches = i == 0 ? 1 : 0; Menu.ChangeSettings(); RefreshChrome(); };
            _question = new RfListRow { RowName = RfStrings.Get("safety.record"), Description = RfStrings.Get("safety.record_text"), Wide = true };
            _question.AddToClassList("rf-menu-safety__record");
            _question.Add(_record);
            list.Add(_question);

            if (Application.platform == RuntimePlatform.IPhonePlayer || Application.platform == RuntimePlatform.WebGLPlayer) return;
            var note = RfDom.El(list, "rf-menu-safety__note");
            RfDom.Text(note, UiText.Keep(RfStrings.Get("safety.arcore")), "rf-t-body rf-menu-grow");
            var open = new RfButton(RfStrings.Get("safety.arcore_open"), RfButtonVariant.Tertiary) { Inline = true };
            open.clicked += () => Application.OpenURL(GooglePrivacy);
            note.Add(open);
        }

        protected override void Draw()
        {
            _record.Selected = State.RecordMatches < 0 ? -1 : 1 - State.RecordMatches;
            RfDom.Show(_question, !State.NoVideo);
        }

        private static void Line(VisualElement parent, string icon, string head, string text)
        {
            var row = RfDom.El(parent, "rf-menu-safety__row");
            RfDom.Icon(row, icon, 0, "rf-ic-40 rf-menu-safety__icon");
            var col = RfDom.El(row, "rf-menu-grow");
            RfDom.Caps(col, head, "rf-t-label");
            RfDom.Text(col, UiText.Keep(text), "rf-t-body rf-menu-gap8");
        }

        protected internal override void OnPrimary() => Menu.Raise("safety");

        // At the largest text the question stands below the notices, out of view.
        protected internal override void OnPrimaryRefused() => _list.ScrollTo(_question);
    }

    /// <summary>Home: the player, their weapon and the three ways to play.</summary>
    public sealed class RfHomeScreen : RfMenuScreen
    {
        private readonly VisualElement _logo, _weapon;
        private readonly RfLevelBadge _level;
        private readonly RfBar _xp;
        private readonly Label _name, _weaponName, _class;
        private readonly RfButton _pve;
        private readonly VisualElement _room;
        private readonly RfSegmented _where;

        public override string Id => RfMenu.Home;
        public override RfNav Nav => RfNav.None;
        public override UiBackPolicy Back => UiBackPolicy.PassToSystem;

        public RfHomeScreen(RfMenu menu) : base(menu)
        {
            var top = RfDom.El(Body, "rf-menu-home__top");
            _logo = RfDom.El(top, "rf-menu-home__logo");
            var me = RfDom.El(top, "rf-menu-home__me");
            _level = new RfLevelBadge();
            me.Add(_level);
            var col = RfDom.El(me, "rf-menu-home__mecol");
            _name = RfDom.Text(col, "", "rf-t-name");
            _xp = new RfBar();
            _xp.AddToClassList("rf-menu-gap8");
            col.Add(_xp);
            var settings = new RfIconButton("settings", true) { AccessibleName = RfStrings.Get("settings.title") };
            settings.clicked += () => Shell.Push(RfMenu.Settings);
            top.Add(settings);

            var main = RfDom.El(Body, "rf-menu-home__main");
            var kit = RfDom.El(main, "rf-plate rf-menu-home__kit");
            var hd = RfDom.El(kit, "rf-menu-home__kithd");
            var names = RfDom.El(hd, "rf-menu-grow");
            _class = RfDom.Text(names, "", "rf-t-eyebrow");
            _weaponName = RfDom.Text(names, "", "rf-t-title");
            Button(hd, RfStrings.Get("home.change_weapon"), "swap", () => Shell.Push(RfMenu.Armoury)).Inline = true;
            _weapon = RfDom.El(kit, "rf-menu-render");

            var ways = RfDom.El(main, "rf-menu-home__ways");
            var friends = Button(ways, RfStrings.Get("home.friends"), "friends", () => Menu.Raise("friends"), "rf-menu-way", RfButtonVariant.Primary);
            friends.Sub = RfStrings.Get("home.friends_sub");
            // Over the two modes that it is for.
            _room = RfDom.El(ways, "rf-menu-home__room");
            RfDom.Caps(_room, RfStrings.Get("home.solo_in"), "rf-t-eyebrow rf-menu-home__in");
            _where = new RfSegmented { Options = RfStrings.Get("home.solo_rooms") };
            _where.changed += i => { State.VirtualRoom = i == 1; Menu.ChangeSettings(); };
            _room.Add(_where);
            _pve = Button(ways, RfStrings.Get("home.pve"), "defend", () => Menu.Raise("pve"), "rf-menu-way");
            var cam = Button(ways, RfStrings.Get("home.cam"), "camera", () => Menu.Raise("cam"), "rf-menu-way rf-menu-last");
            cam.Sub = RfStrings.Get("home.cam_sub");
        }

        protected override void Draw()
        {
            _logo.style.backgroundImage = State.Logo;
            _level.Level = State.Level;
            _name.text = UiText.NameAlone(State.PlayerName);
            _xp.Value = State.LevelProgress;
            _class.text = UiText.Caps(ClassName(State.WeaponId));
            _weaponName.text = UiText.Caps(WeaponName(State.WeaponId));
            _weapon.style.backgroundImage = WeaponImage(State.WeaponId);
            _pve.Sub = State.BestWave > 0 ? RfStrings.Format("home.pve_best", State.BestWave) : RfStrings.Get("home.pve_sub");
            _where.Selected = State.VirtualRoom ? 1 : 0;
            RfDom.Show(_room, !State.NoRoomChoice);
        }
    }

    /// <summary>Play with friends: the player's name, then host or join.</summary>
    public sealed class RfFriendsScreen : RfMenuScreen
    {
        private readonly RfField _name;
        private readonly RfNoticePlate _note;

        public override string Id => RfMenu.Friends;
        public override string Title => RfStrings.Get("friends.title");
        public override UiBackPolicy Back => UiBackPolicy.Ask;

        public RfFriendsScreen(RfMenu menu) : base(menu)
        {
            var plate = RfDom.El(Body, "rf-plate rf-menu-friends__name");
            var row = new RfListRow { RowName = RfStrings.Get("friends.name"), Description = RfStrings.Get("friends.name_text"), Wide = true };
            _name = new RfField { NameField = true, MaxLength = 12 };
            _name.Input.RegisterValueChangedCallback(_ => State.PlayerName = _name.Value); // not the event's: the field drops what can not be drawn
            row.Add(_name);
            plate.Add(row);
            var ways = RfDom.El(Body, "rf-menu-friends__ways");
            Way(ways, "host", "friends.host", RfStrings.Get("friends.host_text"), "host", RfButtonVariant.Primary);
            Way(ways, "scan", "friends.join", RfStrings.Get("friends.join_text"), "join", RfButtonVariant.Secondary);
            _note = new RfNoticePlate { IconName = "warn" };
            _note.AddToClassList("rf-menu-friends__note");
            Body.Add(_note);
        }

        private void Way(VisualElement parent, string icon, string key, string text, string raise, RfButtonVariant variant)
        {
            var card = RfDom.El(parent, "rf-plate rf-menu-friends__way");
            RfDom.Text(card, UiText.Keep(text), "rf-t-body rf-menu-grow");
            Button(card, RfStrings.Get(key), icon, () => Menu.Raise(raise), "rf-menu-gap24", variant);
        }

        protected override void Draw()
        {
            if (_name.Value != State.PlayerName) _name.Value = State.PlayerName;
            _note.Text = State.FriendsNote;
            RfDom.Show(_note, !string.IsNullOrEmpty(State.FriendsNote));
        }

        protected internal override void OnAskBack() => Menu.Back(Id);
    }

    /// <summary>The camera looks for the host's code: the room stays in view, only a thin veil over it.</summary>
    public sealed class RfScanScreen : RfMenuScreen
    {
        private readonly RfNoticePlate _text;

        public override string Id => RfMenu.Scan;
        public override string Title => State.ScanTitle;
        public override UiScrim Scrim => UiScrim.None;
        public override RfNav Nav => RfNav.Close;
        public override UiBackPolicy Back => UiBackPolicy.Ask;

        public RfScanScreen(RfMenu menu) : base(menu)
        {
            var mid = RfDom.El(Body, "rf-menu-scan");
            mid.Add(new RfIcon("scanret", 360) { StrokeWidth = 6f });
            _text = new RfNoticePlate { IconName = "scan" };
            Body.Add(_text);
        }

        protected override void Draw() => _text.Text = State.ScanText;
        protected internal override void OnAskBack() => Menu.Back(Id);
    }

    /// <summary>
    /// The host points at the floor and puts a base there, then the other one (DECISIONS 144). The room stays in
    /// view: the game draws the circle on the floor, this says whose it is and why it cannot stand there.
    /// </summary>
    public sealed class RfBasesScreen : RfMenuScreen
    {
        private readonly RfNoticePlate _text;

        public override string Id => RfMenu.Bases;
        public override string Title => State.BaseTitle;
        public override UiScrim Scrim => UiScrim.None;
        public override UiBackPolicy Back => UiBackPolicy.Ask;
        public override RfPrimary Primary => new RfPrimary
        {
            Text = RfStrings.Get("bases.place"), Disabled = State.BaseBlocked != null, DisabledReason = State.BaseBlocked,
        };

        public RfBasesScreen(RfMenu menu) : base(menu, true)
        {
            _text = new RfNoticePlate { IconName = "clearfloor" };
            _text.AddToClassList("rf-menu-grow");
            Bar.Add(_text);
        }

        protected override void Draw() => _text.Text = State.BaseText;
        protected internal override void OnPrimary() => Menu.Raise("base");
        protected internal override void OnAskBack() => Menu.Back(Id);
    }

    /// <summary>
    /// The room before a match, for the host and for guests: who is here, the code to join, the mode and
    /// your weapon. The host's primary is the next thing to do: show the sync code, then start.
    /// </summary>
    public sealed class RfLobbyScreen : RfMenuScreen
    {
        private readonly VisualElement _join, _qr, _players, _modeBox, _weapon, _thumb;
        private readonly Label _count, _modeName, _modeGoal, _weaponName, _weaponClass;
        private readonly RfIcon _modeIcon;
        private readonly RfNoticePlate _note;
        private readonly RfButton _sync, _rescan, _bases;

        public override string Id => RfMenu.Lobby;
        public override string Title => RfStrings.Get(State.IsHost ? "lobby.title_host" : "lobby.title_guest");
        public override string Eyebrow => State.IsHost && State.RoomCode.Length > 0 ? RfStrings.Format("lobby.room", State.RoomCode) : null;
        public override UiBackPolicy Back => UiBackPolicy.Ask;

        public override RfPrimary Primary
        {
            get
            {
                if (!State.IsHost) return null;
                if (!State.MarkerShown) return Step("lobby.show_sync", "sync");
                if (!State.BasesPlaced) return Step("lobby.place_bases", "clearfloor");
                return new RfPrimary { Text = RfStrings.Get("lobby.start"), Disabled = State.StartBlocked != null, DisabledReason = State.StartBlocked };
            }
        }

        // At LARGEST the words alone fill the button; a second line would take its height from the room above.
        private RfPrimary Step(string key, string icon) => State.TextSize == UiTextSize.Largest
            ? new RfPrimary { Text = RfStrings.Get(key) }
            : new RfPrimary { Text = RfStrings.Get(key), Sub = RfStrings.Get(key + "_sub"), Icon = icon };

        public RfLobbyScreen(RfMenu menu) : base(menu, true)
        {
            var cols = RfDom.El(Body, "rf-menu-lobby");
            _join = RfDom.El(cols, "rf-plate rf-menu-lobby__join");
            _qr = RfDom.El(RfDom.El(_join, "rf-menu-lobby__paper"), "rf-menu-lobby__qr");
            RfDom.Caps(_join, RfStrings.Get("lobby.join"), "rf-t-label rf-menu-lobby__how");
            Button(_join, RfStrings.Get("lobby.enlarge"), "qr", () => Menu.Raise("code"), "rf-menu-foot").Inline = true;

            var room = RfDom.El(cols, "rf-plate rf-menu-lobby__room");
            var hd = RfDom.El(room, "rf-menu-row rf-menu-lobby__hd");
            RfDom.Caps(hd, RfStrings.Get("lobby.players"), "rf-t-label rf-menu-grow");
            _count = RfDom.Text(hd, "", "rf-t-data");
            _players = RfDom.El(room, "rf-menu-lobby__players");

            var side = RfDom.El(cols, "rf-menu-lobby__side");
            _modeBox = RfDom.El(side, "rf-plate rf-menu-lobby__card");
            var mt = RfDom.El(_modeBox, "rf-menu-row");
            _modeIcon = RfDom.Icon(mt, "tdm", 64, "rf-menu-lobby__modeicon");
            var mn = RfDom.El(mt, "rf-menu-grow");
            _modeName = RfDom.Text(mn, "", "rf-t-ctitle");
            _modeGoal = RfDom.Text(mn, "", "rf-t-body rf-menu-gap8 rf-menu-lobby__goal");
            Button(_modeBox, RfStrings.Get("lobby.change_mode"), "swap", () => Shell.Push(RfMenu.Modes), "rf-menu-foot").Inline = true;
            var wb = RfDom.El(side, "rf-plate rf-menu-lobby__card rf-menu-last");
            var wt = RfDom.El(wb, "rf-menu-row");
            var wn = RfDom.El(wt, "rf-menu-grow");
            _weaponClass = RfDom.Text(wn, "", "rf-t-eyebrow");
            _weaponName = RfDom.Text(wn, "", "rf-t-ctitle");
            // The host's card shares the column with the mode: its picture sits beside the name.
            _thumb = RfDom.El(wt, "rf-menu-lobby__thumb");
            _weapon = RfDom.El(wb, "rf-menu-render");
            Button(wb, RfStrings.Get("lobby.change_weapon"), "swap", () => Shell.Push(RfMenu.Armoury), "rf-menu-foot").Inline = true;

            _note = new RfNoticePlate { IconName = "info" };
            _note.AddToClassList("rf-menu-grow");
            Bar.Add(_note);
            _bases = Button(Bar, RfStrings.Get("lobby.move_bases"), "clearfloor", () => Menu.Raise("bases"), "rf-menu-bar__btn");
            _sync = Button(Bar, RfStrings.Get("lobby.sync_again"), "sync", () => Menu.Raise("marker"), "rf-menu-bar__btn");
            _rescan = Button(Bar, RfStrings.Get("lobby.rescan"), "scan", () => Menu.Raise("rescan"), "rf-menu-bar__btn");
        }

        protected override void Draw()
        {
            bool host = State.IsHost;
            RfDom.Show(_join, host);
            RfDom.Show(_modeBox, host);
            RfDom.Show(_sync, host && State.MarkerShown);
            RfDom.Show(_bases, host && State.MarkerShown && State.BasesPlaced);
            RfDom.Show(_rescan, !host);
            _qr.style.backgroundImage = State.JoinQr;
            _count.text = State.Players.Count + "/8";
            _modeIcon.Icon = RfMenuModes.Icon(State.Mode);
            _modeName.text = UiText.Keep(UiText.Caps(RfMenuModes.Name(State.Mode)));
            _modeGoal.text = RfMenuModes.Goal(State.Mode);
            _weaponClass.text = UiText.Caps(ClassName(State.WeaponId));
            _weaponName.text = UiText.Caps(WeaponName(State.WeaponId));
            RfDom.Show(_thumb, host);
            RfDom.Show(_weapon, !host);
            _thumb.style.backgroundImage = WeaponImage(State.WeaponId);
            _weapon.style.backgroundImage = WeaponImage(State.WeaponId);
            _note.Text = State.RoomNote;
            _players.Clear();
            foreach (var p in State.Players)
            {
                var row = RfDom.El(_players, "rf-menu-player");
                RfDom.SetClass(row, "rf-menu-player--you", p.IsLocal);
                RfDom.Text(row, UiText.NameAlone(p.Name), "rf-t-name rf-menu-player__name");
                if (p.IsHost)
                {
                    var tag = new RfTag { Text = RfStrings.Get("seat.status.host") };
                    tag.AddToClassList("rf-menu-player__host");
                    row.Add(tag);
                }
                if (p.IsLocal) row.Add(new RfTag { Text = RfStrings.Get("lobby.you"), Variant = RfTagVariant.Ink });
            }
        }

        protected internal override void OnPrimary() => Menu.Raise(!State.MarkerShown ? "marker" : !State.BasesPlaced ? "bases" : "start");
        protected internal override void OnAskBack() => Menu.AskLeaveRoom();
    }

    /// <summary>The seven modes: a tap reads one and shows how it is played, the primary takes it.</summary>
    public sealed class RfModesScreen : RfMenuScreen
    {
        private readonly List<RfModeCard> _cards = new List<RfModeCard>();
        private readonly Label _name, _goal, _about;
        private readonly RfModePlan _plan;
        private readonly VisualElement _ladder;
        private GameModeKind _picked;

        public override string Id => RfMenu.Modes;
        public override string Title => RfStrings.Get("modes.title");
        public override RfPrimary Primary => new RfPrimary { Text = RfStrings.Get("modes.use") };

        public RfModesScreen(RfMenu menu) : base(menu)
        {
            _picked = State.Mode;
            var cols = RfDom.El(Body, "rf-menu-cols");
            var grid = RfDom.El(Scroller(cols, "rf-menu-modes__grid").contentContainer, "rf-menu-wrap");
            foreach (var m in RfMenuModes.All)
            {
                var mode = m;
                var c = new RfModeCard { IconName = RfMenuModes.Icon(m), ModeName = RfMenuModes.Name(m), Rule = RfMenuModes.Goal(m) };
                c.clicked += () => { _picked = mode; Redraw(); };
                grid.Add(c);
                _cards.Add(c);
            }
            var d = RfDom.El(cols, "rf-plate rf-menu-detail rf-menu-grow");
            _name = RfDom.Text(d, "", "rf-t-title");
            _goal = RfDom.Text(d, "", "rf-t-label rf-menu-gap24");
            _about = RfDom.Text(d, "", "rf-t-body rf-menu-gap24 rf-menu-modes__about");
            d.Add(_plan = new RfModePlan());
            // Gun Game is its weapons, one after the other.
            _ladder = RfDom.El(d, "rf-menu-ladder");
            for (int i = 0; i < WeaponCatalog.GunGameLadder.Length; i++)
            {
                int id = WeaponCatalog.GunGameLadder[i];
                var rung = RfDom.El(_ladder, "rf-menu-ladder__rung");
                var gun = RfDom.El(rung, "rf-menu-ladder__gun");
                gun.style.backgroundImage = WeaponImage(id);
                if (id == WeaponCatalog.WaspSidearm) gun.style.width = Length.Percent(50f); // beside the long guns, as in the armoury
                RfDom.Text(rung, (i + 1).ToString(), "rf-t-label rf-menu-ladder__n");
            }
        }

        protected override void Draw()
        {
            bool guns = _picked == GameModeKind.GunGame;
            _plan.Mode = _picked;
            RfDom.Show(_plan, !guns);
            RfDom.Show(_ladder, guns);
            for (int i = 0; i < _cards.Count; i++)
            {
                _cards[i].Picked = RfMenuModes.All[i] == _picked;
                _cards[i].Current = RfMenuModes.All[i] == State.Mode;
            }
            _name.text = UiText.Keep(UiText.Caps(RfMenuModes.Name(_picked)));
            _goal.text = UiText.Caps(RfMenuModes.Goal(_picked));
            _about.text = UiText.Keep(RfMenuModes.About(_picked));
        }

        protected internal override void OnPrimary()
        {
            Menu.Pick(_picked);
            Shell.Pop();
        }
    }

    /// <summary>The six weapons with their real numbers, each bar ticked at the equipped weapon's value.</summary>
    public sealed class RfArmouryScreen : RfMenuScreen
    {
        private readonly List<RfWeaponCard> _cards = new List<RfWeaponCard>();
        private readonly Label _name, _class;
        private readonly VisualElement _image;
        private readonly RfStatBar[] _stats = new RfStatBar[5];
        private int _picked;

        public override string Id => RfMenu.Armoury;
        public override string Title => RfStrings.Get("armoury.title");
        public override string Eyebrow => RfStrings.Get("armoury.eyebrow");
        public override RfPrimary Primary => new RfPrimary
        {
            Text = RfStrings.Get("armoury.equip"),
            Disabled = _picked == State.WeaponId,
            DisabledReason = RfStrings.Get("armoury.equipped"),
        };

        public RfArmouryScreen(RfMenu menu) : base(menu)
        {
            _picked = State.WeaponId;
            var cols = RfDom.El(Body, "rf-menu-cols");
            var grid = RfDom.El(Scroller(cols, "rf-menu-armoury__grid").contentContainer, "rf-menu-wrap");
            for (int id = WeaponCatalog.WaspSidearm; id <= WeaponCatalog.MorrowLmg; id++)
            {
                int weapon = id;
                var c = new RfWeaponCard { WeaponClass = ClassName(id), WeaponName = WeaponName(id), Render = WeaponImage(id), Length = id == WeaponCatalog.WaspSidearm ? 0.5f : 1f };
                c.clicked += () => { _picked = weapon; Redraw(); };
                grid.Add(c);
                _cards.Add(c);
            }
            var mid = RfDom.El(cols, "rf-plate rf-menu-detail rf-menu-grow");
            _class = RfDom.Text(mid, "", "rf-t-eyebrow");
            _name = RfDom.Text(mid, "", "rf-t-title");
            _image = RfDom.El(mid, "rf-menu-render");
            var side = RfDom.El(cols, "rf-plate rf-menu-detail rf-menu-armoury__stats");
            string[] names =
            {
                RfStrings.Get("armoury.damage"), RfStrings.Get("armoury.rate"), RfStrings.Get("armoury.magazine"),
                RfStrings.Get("armoury.reload"), RfStrings.Get("armoury.range"),
            };
            string[] units = { null, RfStrings.Get("armoury.rpm"), null, RfStrings.Get("armoury.seconds"), RfStrings.Get("armoury.metres") };
            for (int i = 0; i < _stats.Length; i++) side.Add(_stats[i] = new RfStatBar { StatName = names[i], Unit = units[i] });
        }

        // Longer is better on every bar, so reload counts down from the slowest.
        private static float Value(in WeaponStats w, int stat)
        {
            switch (stat)
            {
                case 0: return w.MaxShotDamage;
                case 1: return w.RoundsPerMinute;
                case 2: return w.MagazineSize;
                case 3: return w.ReloadSeconds;
                default: return w.FalloffStart;
            }
        }

        private static float Fill(float value, int stat)
        {
            switch (stat)
            {
                case 0: return value / 110f;
                case 1: return value / 900f;
                case 2: return value / 80f;
                case 3: return 1f - value / 5.5f;
                default: return value / 16f;
            }
        }

        protected override void Draw()
        {
            for (int i = 0; i < _cards.Count; i++)
            {
                _cards[i].Picked = i + 1 == _picked;
                _cards[i].Equipped = i + 1 == State.WeaponId;
            }
            _class.text = UiText.Caps(ClassName(_picked));
            _name.text = UiText.Caps(WeaponName(_picked));
            _image.style.backgroundImage = WeaponImage(_picked);
            var w = WeaponCatalog.Get(_picked);
            var mine = WeaponCatalog.Get(State.WeaponId);
            for (int i = 0; i < _stats.Length; i++)
            {
                float v = Value(in w, i), own = Value(in mine, i);
                _stats[i].ValueText = Number(v);
                _stats[i].Delta = Mathf.Abs(v - own) < 0.05f ? "" : (v > own ? "+" : "-") + Number(Mathf.Abs(v - own));
                _stats[i].Fill = Fill(v, i);
                _stats[i].Tick = Fill(own, i);
            }
        }

        private static string Number(float v) => v.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);

        protected internal override void OnPrimary()
        {
            Menu.Pick(_picked);
            Shell.Pop();
        }
    }

    /// <summary>Settings that change something today; each saves as it changes.</summary>
    public sealed class RfSettingsScreen : RfMenuScreen
    {
        private readonly RfSlider _volume;
        private readonly RfSegmented _text, _palette, _turn, _screen, _sound;
        private readonly RfToggle _flash, _motion, _haptics, _help, _record, _full;
        private readonly RfListRow _recordRow, _fullRow, _screenRow, _soundRow;

        public override string Id => RfMenu.Settings;
        public override string Title => RfStrings.Get("settings.title");
        public override string Eyebrow => RfStrings.Get("settings.eyebrow");

        public RfSettingsScreen(RfMenu menu) : base(menu)
        {
            var list = Scroller(Body, "rf-menu-settings");
            _volume = new RfSlider { Steps = 10, Readout = true };
            _volume.changed += v => { State.Volume = v; Menu.ChangeSettings(); };
            Row(list, "settings.volume", RfStrings.Get("settings.volume_text"), _volume, true);
            _palette = new RfSegmented { Options = RfStrings.Get("settings.palette_options") };
            _palette.changed += i => { State.Palette = i; Menu.ChangeSettings(); };
            Row(list, "settings.palette", RfStrings.Get("settings.palette_text"), _palette, true).AddToClassList("rf-menu-settings__four");
            _text = new RfSegmented { Options = "Aa|Aa|Aa", SizeSamples = true };
            _text.changed += i => { State.TextSize = (UiTextSize)i; Menu.ChangeSettings(); };
            Row(list, "settings.text", RfStrings.Get("settings.text_text"), _text, true);
            _flash = new RfToggle();
            _flash.changed += on => { State.ReduceFlashing = on; Menu.ChangeSettings(); };
            Row(list, "settings.flash", RfStrings.Get("settings.flash_text"), _flash, false);
            _haptics = new RfToggle();
            _haptics.changed += on => { State.Haptics = on; Menu.ChangeSettings(); };
            Row(list, "settings.haptics", RfStrings.Get("settings.haptics_text"), _haptics, false);
            _motion = new RfToggle();
            _motion.changed += on => { State.ReduceMotion = on; Menu.ChangeSettings(); };
            Row(list, "settings.motion", RfStrings.Get("settings.motion_text"), _motion, false);
            _turn = new RfSegmented { Options = RfStrings.Get("settings.turn_options") };
            _turn.changed += i => { State.TurnSpeed = i; Menu.ChangeSettings(); };
            Row(list, "settings.turn", RfStrings.Get("settings.turn_text"), _turn, true).AddToClassList("rf-menu-settings__some");
            _help = new RfToggle();
            _help.changed += on => { State.AimHelp = on; Menu.ChangeSettings(); };
            Row(list, "settings.help", RfStrings.Get("settings.help_text"), _help, false);
            _record = new RfToggle();
            _record.changed += on => { State.RecordMatches = on ? 1 : 0; Menu.ChangeSettings(); Draw(); };
            _recordRow = Row(list, "settings.record", RfStrings.Get("settings.record_text"), _record, false);
            _full = new RfToggle { DisabledReason = RfStrings.Get("settings.full_first") };
            _full.changed += on => { State.FullMatch = on; Menu.ChangeSettings(); Draw(); };
            _fullRow = Row(list, "settings.full", RfStrings.Get("settings.full_text"), _full, false);
            _screen = new RfSegmented { Options = RfStrings.Get("settings.screen_options") };
            _screen.changed += i => { State.FullMatchScreen = i; Menu.ChangeSettings(); };
            _screenRow = Row(list, "settings.screen", RfStrings.Get("settings.screen_text"), _screen, true);
            _screenRow.AddToClassList("rf-menu-settings__some");
            _sound = new RfSegmented { Options = RfStrings.Get("settings.sound_options") };
            _sound.changed += i => { State.FullMatchSound = i; Menu.ChangeSettings(); };
            _soundRow = Row(list, "settings.sound", RfStrings.Get("settings.sound_text"), _sound, true);
            _soundRow.AddToClassList("rf-menu-settings__some");
            var lic = new RfButton(RfStrings.Get("settings.open")) { Inline = true };
            lic.clicked += () => Shell.Push(RfMenu.Licences);
            Row(list, "settings.licences", RfStrings.Format("settings.version", Application.version), lic, false);
        }

        private static RfListRow Row(VisualElement list, string key, string text, VisualElement control, bool wide)
        {
            var r = new RfListRow { RowName = RfStrings.Get(key), Description = text, Wide = wide };
            r.Add(control);
            list.Add(r);
            return r;
        }

        protected override void Draw()
        {
            _volume.Value = State.Volume;
            _palette.Selected = State.Palette;
            _text.Selected = (int)State.TextSize;
            _flash.On = State.ReduceFlashing;
            _haptics.On = State.Haptics;
            _motion.On = State.ReduceMotion;
            _turn.Selected = State.TurnSpeed;
            _help.On = State.AimHelp;
            _record.On = State.RecordMatches == 1;
            _full.On = State.FullMatch;
            _full.Disabled = !_record.On;
            _screen.Selected = State.FullMatchScreen;
            _sound.Selected = State.FullMatchSound;
            RfDom.Show(_recordRow, !State.NoVideo);
            RfDom.Show(_fullRow, !State.NoVideo);
            RfDom.Show(_screenRow, _record.On && _full.On);
            RfDom.Show(_soundRow, _record.On && _full.On);
        }
    }

    /// <summary>The privacy policy and the licences that must travel with the app.</summary>
    public sealed class RfLicencesScreen : RfMenuScreen
    {
        public override string Id => RfMenu.Licences;
        public override string Title => RfStrings.Get("settings.licences");

        public RfLicencesScreen(RfMenu menu) : base(menu)
        {
            var plate = RfDom.El(Body, "rf-plate rf-menu-detail rf-menu-grow");
            plate.Add(new RfLicences());
        }
    }

    /// <summary>In-match menu. Leaving asks first and says what it costs.</summary>
    public sealed class RfPauseScreen : RfMenuScreen
    {
        private readonly RfButton _join, _sync;

        public override string Id => RfMenu.Pause;
        public override string Title => RfStrings.Get("pause.title");
        public override string Eyebrow => State.PauseNote;
        public override UiScrim Scrim => UiScrim.Focus;
        public override RfNav Nav => RfNav.Close;
        public override UiBackPolicy Back => UiBackPolicy.Ask;
        public override RfPrimary Primary => new RfPrimary { Text = RfStrings.Get("pause.resume"), Icon = "play" };

        public RfPauseScreen(RfMenu menu) : base(menu)
        {
            var col = RfDom.El(Body, "rf-menu-pause");
            _join = Button(col, RfStrings.Get("pause.join_code"), "qr", () => Menu.Raise("code"), "rf-menu-way");
            _sync = Button(col, "", "sync", () => Menu.Raise("reanchor"), "rf-menu-way");
            Button(col, RfStrings.Get("settings.title"), "settings", () => Shell.Push(RfMenu.Settings), "rf-menu-way");
            Button(col, RfStrings.Get("pause.leave"), "exit", AskLeave, "rf-menu-way rf-menu-last");
        }

        protected override void Draw()
        {
            RfDom.Show(_join, State.PauseJoinCode);
            RfDom.Show(_sync, !string.IsNullOrEmpty(State.ReanchorLabel));
            _sync.Text = State.ReanchorLabel ?? "";
        }

        private void AskLeave()
        {
            var d = new RfDialog { Title = State.LeaveTitle, Body = State.LeaveText ?? "", Action = RfStrings.Get("pause.leave"), CloseOnConfirm = true };
            d.confirmed += () => Menu.Raise("leave-match");
            Shell.ShowDialog("leave-match", d);
        }

        protected internal override void OnPrimary() => Menu.Raise("resume");
        protected internal override void OnAskBack() => Menu.Raise("resume");
    }

    /// <summary>The match is over: the board, the MVP and what it was worth.</summary>
    public sealed class RfResultsScreen : RfMenuScreen
    {
        private readonly VisualElement _rows, _mvpPlate, _xpPlate;
        private readonly Label _title, _mvp, _xp;
        private readonly RfBar _bar;
        private readonly RfButton _recap, _leave;

        public override string Id => RfMenu.Results;
        public override bool Unasked => true;
        public override RfNav Nav => RfNav.None;
        public override UiBackPolicy Back => UiBackPolicy.Ask;
        public override RfPrimary Primary => new RfPrimary { Text = RfStrings.Get(State.RoomGone ? "results.done" : "results.again") };

        public RfResultsScreen(RfMenu menu) : base(menu, true)
        {
            _title = RfDom.Text(Body, "", "rf-t-display rf-menu-results__title");
            var cols = RfDom.El(Body, "rf-menu-cols");
            var board = RfDom.El(cols, "rf-plate rf-menu-results__board");
            Cells(RfDom.El(board, "rf-menu-result rf-menu-result--head"), RfStrings.Get("results.player"), RfStrings.Get("results.kills"),
                RfStrings.Get("results.deaths"), RfStrings.Get("results.score"), "rf-t-eyebrow");
            _rows = Scroller(board, "rf-menu-results__rows").contentContainer;
            var side = RfDom.El(cols, "rf-menu-results__side");
            _mvpPlate = RfDom.El(side, "rf-plate rf-menu-detail");
            RfDom.Caps(_mvpPlate, RfStrings.Get("plate.mvp"), "rf-t-eyebrow");
            _mvp = RfDom.Text(_mvpPlate, "", "rf-t-title");
            _xpPlate = RfDom.El(side, "rf-plate rf-menu-detail");
            _xp = RfDom.Text(_xpPlate, "", "rf-t-label rf-menu-results__xp");
            _bar = new RfBar();
            _bar.AddToClassList("rf-menu-gap24");
            _xpPlate.Add(_bar);
            _leave = Button(Bar, RfStrings.Get("results.leave"), "exit", () => Menu.AskLeaveRoom(), "rf-menu-bar__btn");
            _recap = Button(Bar, RfStrings.Get("results.recap"), "clips", () => Menu.Raise("recap"), "rf-menu-bar__btn");
            Button(Bar, RfStrings.Get("home.change_weapon"), "swap", () => Shell.Push(RfMenu.Armoury), "rf-menu-bar__btn");
        }

        private static void Cells(VisualElement row, string name, string k, string d, string score, string type)
        {
            RfDom.Text(row, name, type + " rf-menu-result__name");
            RfDom.Text(row, k, type + " rf-menu-result__num");
            RfDom.Text(row, d, type + " rf-menu-result__num");
            RfDom.Text(row, score, type + " rf-menu-result__num rf-menu-result__num--wide");
        }

        protected override void Draw()
        {
            _title.text = UiText.Caps(State.ResultTitle);
            _mvp.text = State.ResultMvp;
            bool any = !string.IsNullOrEmpty(State.ResultMvp); // nobody is when nobody scored
            RfDom.Show(_mvpPlate, any);
            RfDom.SetClass(_xpPlate, "rf-menu-gap24", any);
            _xp.text = State.ResultXp;
            _bar.Value = State.LevelProgress;
            RfDom.Show(_recap, State.HasRecap);
            RfDom.Show(_leave, !State.RoomGone);
            _rows.Clear();
            var viewer = State.Viewer;
            foreach (var p in State.Players)
            {
                var row = RfDom.El(_rows, "rf-menu-result");
                RfDom.SetClass(row, "rf-menu-player--you", p.IsLocal);
                var side = Side(p.Team, viewer);
                // Shape says the side, colour repeats it.
                var mark = RfDom.Icon(row, side == RfTeam.Ally ? "ally" : side == RfTeam.Enemy ? "enemy" : null, 0, "rf-mark rf-menu-result__mark");
                RfDom.SetClass(mark, "rf-mark--ally", side == RfTeam.Ally);
                RfDom.SetClass(mark, "rf-mark--enemy", side == RfTeam.Enemy);
                Cells(row, UiText.NameAlone(p.Name), p.Kills.ToString(), p.Deaths.ToString(), Mathf.Max(0, p.Score).ToString(), "rf-t-data");
            }
        }

        protected internal override void OnPrimary() => Menu.Raise("again");

        protected internal override void OnAskBack()
        {
            if (State.RoomGone) Menu.Raise("again");
            else Menu.AskLeaveRoom();
        }
    }
}
