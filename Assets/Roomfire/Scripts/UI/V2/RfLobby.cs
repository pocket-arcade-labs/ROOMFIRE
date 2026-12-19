using System;
using Roomfire.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI.V2
{
    public enum RfNav { None, Back, Close }
    public enum RfTeam { None, Ally, Enemy }
    public enum RfSeatStatus { None, NeedsSync, Syncing, Synced, AtBase, Reconnecting, Host }
    public enum RfFace { None, Shown, Blurred }

    internal static class RfStatus
    {
        /// <summary>
        /// The status vocabulary, the same tag on AR plate and roster. Syncing is never a tag on screen:
        /// seat and plate show the compact 12-segment meter and "7/12" (spec 2.5: the meter is the only
        /// sync-progress form); the "SYNCING 7/12" string stays for screen readers. Reconnecting
        /// (the room holds the seat while the phone comes back) reads OFFLINE in the warn tag: at the
        /// 32 floor RECONNECTING needs 291 with its icon and box, and it never fits a seat.
        /// </summary>
        public static void Apply(RfTag tag, RfSeatStatus s, int sync = 0)
        {
            switch (s)
            {
                case RfSeatStatus.NeedsSync: tag.Variant = RfTagVariant.Line; tag.Text = RfStrings.Get("seat.status.needs_sync"); break;
                case RfSeatStatus.Syncing: tag.Variant = RfTagVariant.Line; tag.Text = RfStrings.Format("seat.status.syncing", Mathf.Clamp(sync, 0, 12)); break;
                case RfSeatStatus.Synced: tag.Variant = RfTagVariant.Ok; tag.Text = RfStrings.Get("seat.status.synced"); break;
                case RfSeatStatus.AtBase: tag.Variant = RfTagVariant.Ok; tag.Text = RfStrings.Get("seat.status.at_base"); break;
                case RfSeatStatus.Reconnecting: tag.Variant = RfTagVariant.Warn; tag.Text = RfStrings.Get("seat.status.offline"); break;
                case RfSeatStatus.Host: tag.Variant = RfTagVariant.Line; tag.Text = RfStrings.Get("seat.status.host"); break;
            }
            RfDom.Show(tag, s != RfSeatStatus.None);
        }

        /// <summary>
        /// A status change on screen is a true 120 ms crossfade (spec 4): the old tag fades out over the
        /// new one, so the tag never goes blank or cuts. Off a panel, or with no change, it applies at once.
        /// </summary>
        public static void Change(RfTag tag, RfSeatStatus from, RfSeatStatus to, int sync)
        {
            if (from != to && tag.panel != null && from != RfSeatStatus.None) RfMotion.Crossfade(tag, () => Apply(tag, to, sync));
            else
            {
                Apply(tag, to, sync);
                if (from != to && to != RfSeatStatus.None && tag.panel != null) RfMotion.Show(tag, RfMove.Fade);
            }
        }

        public static string MarkIcon(RfTeam t) => t == RfTeam.Ally ? "ally" : t == RfTeam.Enemy ? "enemy" : null;
        public static string MarkClass(RfTeam t) => t == RfTeam.Ally ? "rf-mark rf-mark--ally" : "rf-mark rf-mark--enemy";
    }

    /// <summary>
    /// Top band: one s1 plate, always. Back or close at the left, then eyebrow 32 and title 40;
    /// utilities (tertiary inline buttons, INVITE as the one inline secondary) are its children.
    /// </summary>
    [UxmlElement]
    public partial class RfTopBand : VisualElement
    {
        private readonly RfIconButton _nav;
        private readonly Label _eyebrow, _title;
        private readonly VisualElement _utils;
        private RfNav _navKind = RfNav.Back;
        public event Action navClicked;

        public override VisualElement contentContainer => _utils;

        [UxmlAttribute("eyebrow")] public string Eyebrow { get => _eyebrow.text; set { _eyebrow.text = UiText.Caps(value); RfDom.Show(_eyebrow, !string.IsNullOrEmpty(value)); } }
        [UxmlAttribute("title")] public string Title { get => _title.text; set => _title.text = UiText.Caps(value); }
        [UxmlAttribute("nav")]
        public RfNav Nav
        {
            get => _navKind;
            set
            {
                _navKind = value;
                _nav.IconName = value == RfNav.Close ? "close" : "back";
                _nav.AccessibleName = RfStrings.Get(value == RfNav.Close ? "common.close" : "common.back");
                RfDom.Show(_nav, value != RfNav.None);
                RfDom.SetClass(this, "rf-topband--no-nav", value == RfNav.None);
            }
        }

        public RfTopBand()
        {
            AddToClassList("rf-topband");
            _nav = new RfIconButton("back");
            _nav.clicked += () => navClicked?.Invoke();
            hierarchy.Add(_nav);
            var titles = new VisualElement();
            titles.AddToClassList("rf-topband__titles");
            hierarchy.Add(titles);
            _eyebrow = RfDom.Text(titles, "", "rf-topband__eyebrow rf-t-eyebrow");
            _title = RfDom.Text(titles, "", "rf-topband__title rf-t-ctitle");
            _utils = new VisualElement();
            _utils.AddToClassList("rf-topband__utils");
            hierarchy.Add(_utils);
            Nav = RfNav.Back;
            Eyebrow = null;
        }
    }

    /// <summary>Lobby team column head: mark, team name, count; ally rail solid 8u, enemy a 2u outline box.</summary>
    [UxmlElement]
    public partial class RfTeamHeader : VisualElement
    {
        private readonly RfIcon _mark;
        private readonly Label _name, _count;
        private RfTeam _team;

        [UxmlAttribute("team")]
        public RfTeam Team
        {
            get => _team;
            set
            {
                _team = value;
                _mark.Icon = RfStatus.MarkIcon(value);
                RfDom.SetClass(_mark, "rf-mark--ally", value == RfTeam.Ally);
                RfDom.SetClass(_mark, "rf-mark--enemy", value == RfTeam.Enemy);
                RfDom.SetClass(this, "rf-thd--ally", value == RfTeam.Ally);
                RfDom.SetClass(this, "rf-thd--enemy", value == RfTeam.Enemy);
            }
        }
        [UxmlAttribute("team-name")] public string TeamName { get => _name.text; set => _name.text = UiText.Caps(value); }
        [UxmlAttribute("count")] public string Count { get => _count.text; set => _count.text = value ?? ""; }

        public RfTeamHeader()
        {
            AddToClassList("rf-thd");
            _mark = RfDom.Icon(this, null, 0, "rf-mark");
            _name = RfDom.Text(this, "", "rf-thd__name rf-t-label");
            _count = RfDom.Text(this, "", "rf-thd__count rf-t-data");
            RfDom.El(this, "rf-thd__u").pickingMode = PickingMode.Ignore;
            Team = RfTeam.Ally;
        }
    }

    /// <summary>
    /// Seat (spec 2.5): 120 tall, a fixed slot that never reflows. Name 34 (ellipsised: a 12-letter
    /// name can be wider than the seat; the AR plate shows it whole), one status tag (or the compact
    /// 12-segment meter and count while syncing), face glyph, REC dot, kit silhouette in a fixed 96x24
    /// box at .55 (hidden, never shrunk, when the tag leaves no room). Your seat has tight ink brackets.
    /// OPEN seats show a plus and "OPEN" in ink-2; a tap invites (host) or moves you to that team
    /// (client), unless the host locked teams: then the seat reads LOCKED and a tap says why
    /// (<see cref="LockedReason"/>). A filled seat takes taps only when it is <see cref="Interactive"/>.
    /// </summary>
    [UxmlElement]
    public partial class RfSeat : VisualElement
    {
        private readonly VisualElement _filled, _open;
        private readonly Label _name, _count;
        private readonly RfIcon _face, _rec;
        private readonly RfTag _tag;
        private readonly RfMeter _meter;
        private readonly VisualElement _kit;
        private RfBrackets _brackets;
        private RfSeatStatus _status;
        private RfFace _faceState = RfFace.Shown;
        private bool _you, _isOpen, _recording, _locked, _interactive;
        private string _kitClass;
        private RfSeatStatus _shownStatus;
        private readonly Label _openText;
        private readonly RfIcon _openIcon;
        /// <summary>An OPEN seat was tapped: the host invites, a client moves to that team.</summary>
        public event Action openClicked;
        /// <summary>A filled seat was tapped (the host's seat sheet: move team, remove).</summary>
        public event Action seatClicked;

        /// <summary>
        /// The player's name as received: cleaned of what the fonts can't draw, capitalised. Alone in its
        /// label, so no isolates: the name sets its own paragraph direction and a long Hebrew name keeps
        /// its start when it ellipsises.
        /// </summary>
        [UxmlAttribute("player")] public string Player { get => _name.text; set => _name.text = UiText.NameAlone(value); }
        [UxmlAttribute("status")] public RfSeatStatus Status { get => _status; set { _status = value; Refresh(); } }
        [UxmlAttribute("face")] public RfFace Face { get => _faceState; set { _faceState = value; Refresh(); } }
        /// <summary>Why a LOCKED seat can't be taken ("Host locked teams", "Mode takes 3 a side"): toasted on a tap.</summary>
        [UxmlAttribute("locked-reason")] public string LockedReason { get; set; }
        /// <summary>A filled seat answers taps only when the viewer can act on it (the host; your own seat). Default off.</summary>
        [UxmlAttribute("interactive")] public bool Interactive { get => _interactive; set { _interactive = value; RfDom.SetClass(this, "rf-seat--static", !value); } }
        [UxmlAttribute("rec")] public bool Recording { get => _recording; set { _recording = value; Refresh(); } }
        [UxmlAttribute("you")]
        public bool You
        {
            get => _you;
            set
            {
                bool snap = value && !_you && panel != null;
                _you = value;
                Refresh();
                if (snap && !_isOpen) _brackets.Snap();
            }
        }
        [UxmlAttribute("open")] public bool Open { get => _isOpen; set { _isOpen = value; Refresh(); } }
        /// <summary>Sync samples, 0 to 12, while Status is Syncing.</summary>
        [UxmlAttribute("sync")] public int Sync { get => _meter.Value; set { _meter.Value = value; Refresh(); } }
        /// <summary>An open seat the host has closed (mode limit): no invite, lock glyph, LOCKED.</summary>
        [UxmlAttribute("locked")] public bool Locked { get => _locked; set { _locked = value; Refresh(); } }
        /// <summary>A USS class that sets the kit silhouette (galleries and tests; the game sets <see cref="Kit"/>).</summary>
        [UxmlAttribute("kit")]
        public string KitClass
        {
            get => _kitClass;
            set
            {
                if (!string.IsNullOrEmpty(_kitClass)) _kit.RemoveFromClassList(_kitClass);
                _kitClass = value;
                if (!string.IsNullOrEmpty(value)) _kit.AddToClassList(value);
                RfDom.Show(_kit, !string.IsNullOrEmpty(value));
            }
        }

        /// <summary>The kit silhouette (render alpha), fitted into the seat's fixed 96x24 box.</summary>
        public Texture2D Kit
        {
            set
            {
                _kit.style.backgroundImage = value;
                RfDom.Show(_kit, value != null);
            }
        }

        public RfSeat()
        {
            AddToClassList("rf-seat");
            _filled = RfDom.El(this, "rf-seat__body");
            _filled.pickingMode = PickingMode.Ignore;
            var l1 = RfDom.El(_filled, "rf-seat__l1");
            _name = RfDom.Text(l1, "", "rf-seat__name rf-t-name");
            var marks = RfDom.El(l1, "rf-seat__marks");
            _face = RfDom.Icon(marks, "face", 0, "rf-seat__face rf-ic-32");
            _rec = RfDom.Icon(marks, "rec", 24, "rf-recdot");
            var l2 = RfDom.El(_filled, "rf-seat__l2");
            _tag = new RfTag();
            l2.Add(_tag);
            _meter = new RfMeter { Compact = true };
            _meter.AddToClassList("rf-seat__meter");
            l2.Add(_meter);
            _count = RfDom.Text(l2, "", "rf-seat__count rf-t-data");
            _kit = RfDom.El(l2, "rf-seat__kit");
            RfDom.Show(_kit, false);
            _open = RfDom.El(this, "rf-seat__open rf-row");
            _open.pickingMode = PickingMode.Ignore;
            _openIcon = RfDom.Icon(_open, "plus", 0, "rf-ic-32");
            _openText = RfDom.Caps(_open, RfStrings.Get("seat.open"), "rf-t-label");
            RfDom.HitBand(this, "rf-seat__hit");
            // A LOCKED seat says why on a tap; a filled seat the viewer can't act on takes no press at all
            // (no look, no cue): a dead tap must not look live.
            var press = RfPress.Attach(this, () => (_isOpen && _locked) || (!_isOpen && !_interactive), () =>
            {
                if (_isOpen) openClicked?.Invoke();
                else seatClicked?.Invoke();
            });
            press.RejectCue = () => _isOpen && _locked ? UiCues.Reject : null;
            press.Rejected = () =>
            {
                if (_isOpen && _locked && !string.IsNullOrEmpty(LockedReason)) RfShell.Of(this)?.ShowReason(LockedReason);
            };
            Interactive = false;
            Refresh();
        }

        /// <summary>A friend joined into this seat: scale .96 to 1 with a fade over 160 ms; your own brackets snap.</summary>
        public void Join()
        {
            RfMotion.Show(this, RfMove.Join);
            if (_you && !_isOpen) _brackets?.Snap();
        }

        /// <summary>A friend left: the seat fades over 160 ms, <paramref name="done"/> runs (set it OPEN there), and the slot fades back.</summary>
        public void Leave(Action done = null) => RfMotion.Hide(this, RfMove.Leave, () =>
        {
            done?.Invoke();
            RfMotion.Show(this, RfMove.Fade);
        });

        private void Refresh()
        {
            RfDom.SetClass(this, "rf-seat--open", _isOpen);
            RfDom.Show(_filled, !_isOpen);
            RfDom.Show(_open, _isOpen);
            RfDom.SetClass(this, "rf-seat--locked", _isOpen && _locked);
            _openIcon.Icon = _locked ? "lock" : "plus";
            _openText.text = UiText.Caps(RfStrings.Get(_locked ? "seat.locked" : "seat.open"));
            // A syncing seat shows the meter and its count ("7/12") where the tag would be.
            bool syncing = _status == RfSeatStatus.Syncing;
            var tagStatus = syncing ? RfSeatStatus.None : _status;
            RfStatus.Change(_tag, _shownStatus, tagStatus, _meter.Value);
            _shownStatus = tagStatus;
            RfDom.Show(_meter, syncing);
            RfDom.Show(_count, syncing);
            if (syncing) _count.text = RfStrings.Format("seat.sync_count", Mathf.Clamp(_meter.Value, 0, 12));
            // The kit shows only beside the short tags (HOST, SYNCED, AT BASE), as in the lobby mock.
            RfDom.SetClass(this, "rf-seat--no-kit", syncing || _status == RfSeatStatus.NeedsSync || _status == RfSeatStatus.Reconnecting);
            RfDom.SetClass(this, "rf-seat--warn", _status == RfSeatStatus.Reconnecting);
            RfDom.SetClass(this, "rf-seat--syncing", _status == RfSeatStatus.Syncing);
            _face.Icon = _faceState == RfFace.Blurred ? "faceblur" : "face";
            RfDom.Show(_face, _faceState != RfFace.None);
            RfDom.Show(_rec, _recording);
            if (_you && _brackets == null) { _brackets = new RfBrackets(RfBrackets.Fit.Tight); Add(_brackets); }
            if (_brackets != null) RfDom.Show(_brackets, _you && !_isOpen);
        }
    }

    /// <summary>
    /// AR status plate (lobby only): 68 tall (the tag plus 16, so it grows with TEXT SIZE), team mark,
    /// name 34, status tag (while syncing the compact meter and "7/12", as on the seat) and a 2u stem
    /// with a dark keyline to the head. The MVP variant shows the ink MVP tag and an ink crown with a
    /// dark keyline floating under the plate, and no stem.
    /// </summary>
    [UxmlElement]
    public partial class RfArPlate : VisualElement
    {
        private readonly RfIcon _crown, _mark;
        private readonly Label _name;
        private readonly RfTag _tag, _mvpTag;
        private readonly RfMeter _meter;
        private readonly Label _count;
        private readonly VisualElement _stem;
        private RfTeam _team = RfTeam.Ally;
        private RfSeatStatus _status;
        private bool _mvp;
        private int _sync;
        private RfSeatStatus _shownStatus;
        private readonly VisualElement _plate;

        [UxmlAttribute("player")] public string Player { get => _name.text; set => _name.text = UiText.NameAlone(value); }
        [UxmlAttribute("team")] public RfTeam Team { get => _team; set { _team = value; Refresh(); } }
        [UxmlAttribute("status")] public RfSeatStatus Status { get => _status; set { _status = value; Refresh(); } }
        /// <summary>Sync samples (0 to 12) while Syncing: the compact meter and "7/12".</summary>
        [UxmlAttribute("sync")] public int Sync { get => _sync; set { _sync = value; Refresh(); } }
        [UxmlAttribute("mvp")] public bool Mvp { get => _mvp; set { _mvp = value; Refresh(); } }
        [UxmlAttribute("stem")] public float Stem { get => _stem.resolvedStyle.height; set { _stem.style.height = value; RfDom.Show(_stem, value > 0f); } }

        public RfArPlate()
        {
            AddToClassList("rf-arplate");
            pickingMode = PickingMode.Ignore;
            // MVP (mvp_v2): the plate on top and a 112 ink crown with a dark keyline floating under it,
            // no stem; the crown never sits between the plate and the head.
            var plate = RfDom.El(this, "rf-arplate__plate");
            _plate = plate;
            _mark = RfDom.Icon(plate, null, 0, "rf-mark");
            _name = RfDom.Text(plate, "", "rf-arplate__name rf-t-name");
            _tag = new RfTag();
            plate.Add(_tag);
            _meter = new RfMeter { Compact = true };
            _meter.AddToClassList("rf-arplate__meter");
            plate.Add(_meter);
            _count = RfDom.Text(plate, "", "rf-arplate__count rf-t-data");
            _mvpTag = new RfTag(RfStrings.Get("plate.mvp"), RfTagVariant.Ink);
            plate.Add(_mvpTag);
            _stem = RfDom.El(this, "rf-arplate__stem");
            _crown = RfDom.Icon(this, "crown", 112, "rf-arplate__crown");
            _crown.Keyline = 3.5f;
            Refresh();
        }

        private void Refresh()
        {
            _mark.Icon = RfStatus.MarkIcon(_team);
            RfDom.SetClass(_mark, "rf-mark--ally", _team == RfTeam.Ally);
            RfDom.SetClass(_mark, "rf-mark--enemy", _team == RfTeam.Enemy);
            bool syncing = !_mvp && _status == RfSeatStatus.Syncing;
            var shown = _mvp || syncing ? RfSeatStatus.None : _status;
            RfStatus.Change(_tag, _shownStatus, shown, _sync);
            _shownStatus = shown;
            _meter.Value = Mathf.Clamp(_sync, 0, 12);
            RfDom.Show(_meter, syncing);
            RfDom.Show(_count, syncing);
            if (syncing) _count.text = RfStrings.Format("seat.sync_count", Mathf.Clamp(_sync, 0, 12));
            RfDom.Show(_mvpTag, _mvp);
            RfDom.Show(_crown, _mvp);
            RfDom.SetClass(this, "rf-arplate--mvp", _mvp);
            if (_mvp) RfDom.Show(_stem, false);
        }
    }

    /// <summary>
    /// Join progress: FOUND - JOINED - SYNCING (12-segment meter) - READY. Every step keeps its check slot
    /// and the meter is always there (empty before SYNCING, filling during it, full after), so a step
    /// changes colour and mark, never position.
    /// </summary>
    [UxmlElement]
    public partial class RfProgressStepper : VisualElement
    {
        private static readonly string[] Keys = { "join.step.found", "join.step.joined", "join.step.syncing", "join.step.ready" };
        private readonly VisualElement[] _steps = new VisualElement[4];
        private readonly RfIcon[] _checks = new RfIcon[4];
        private readonly RfMeter _meter;
        private int _step;

        /// <summary>Current step: 0 FOUND, 1 JOINED, 2 SYNCING, 3 READY; 4 means all done.</summary>
        [UxmlAttribute("step")] public int Step { get => _step; set { _step = value; Refresh(); } }
        [UxmlAttribute("sync")] public int Sync { get => _sync; set { _sync = value; Refresh(); } }
        private int _sync;

        public RfProgressStepper()
        {
            AddToClassList("rf-pstep");
            _meter = new RfMeter();
            _meter.AddToClassList("rf-pstep__meter");
            for (int k = 0; k < 4; k++)
            {
                if (k > 0) RfDom.El(this, "rf-pstep__sep");
                _steps[k] = RfDom.El(this, "rf-pstep__step");
                _checks[k] = RfDom.Icon(_steps[k], "check", 0, "rf-ic-32");
                RfDom.Caps(_steps[k], RfStrings.Get(Keys[k]), "rf-pstep__text rf-t-label");
                if (k == 2) Add(_meter);
            }
            Refresh();
        }

        private void Refresh()
        {
            for (int k = 0; k < 4; k++)
            {
                RfDom.SetClass(_steps[k], "rf-pstep__step--done", k < _step);
                RfDom.SetClass(_steps[k], "rf-pstep__step--now", k == _step);
                RfDom.SetClass(_steps[k], "rf-pstep__step--todo", k > _step);
                RfDom.Visible(_checks[k], k < _step);
            }
            _meter.Value = _step < 2 ? 0 : _step == 2 ? Mathf.Clamp(_sync, 0, 12) : 12;
        }
    }
}
