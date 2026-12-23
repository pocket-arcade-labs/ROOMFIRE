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
        /// The status slot (tag, or the compact meter and count while syncing) as one form: a change of form
        /// fades the whole slot through (spec 4; DECISIONS 107), so NEEDS SYNC to SYNCING to SYNCED never
        /// overprints the tag on the meter or cuts the meter out. A new count inside SYNCING is live data
        /// and updates in place. Off a panel, or with no change of form, <paramref name="apply"/> runs at once.
        /// </summary>
        public static void ChangeSlot(VisualElement slot, ref string shownForm, string form, Action apply)
        {
            bool fade = shownForm != null && shownForm != form && slot.panel != null;
            shownForm = form;
            if (fade) RfMotion.Crossfade(slot, apply);
            else apply();
        }

        /// <summary>The form a status shows in its slot: the tag's status, or "syncing" (meter and count).</summary>
        public static string FormOf(RfSeatStatus s) => s.ToString();

        /// <summary>
        /// A name alone in its label lays out in the name's own direction (UiText.FirstStrong, RfDom.Direct):
        /// UI Toolkit would treat it as an LTR paragraph, so a long Hebrew name ellipsised at its first letter.
        /// </summary>
        public static void SetName(Label label, string received)
        {
            label.text = UiText.NameAlone(received);
            RfDom.Direct(label);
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

        [UxmlAttribute("eyebrow")]
        public string Eyebrow
        {
            get => _eyebrowText;
            set
            {
                _eyebrowText = Line(value);
                _eyebrow.text = _eyebrowText;
                RfDom.Show(_eyebrow, !string.IsNullOrEmpty(value));
                FitEyebrow();
            }
        }
        private string _eyebrowText = "";
        [UxmlAttribute("title")] public string Title { get => _title.text; set => _title.text = Line(value); }

        private static string Line(string words) => UiText.Keep(UiText.Caps(words)) ?? "";

        /// <summary>Whether it says this already, as it writes it: in capitals, and with words that stay together joined.</summary>
        public bool Says(string eyebrow, string title) => _eyebrowText == Line(eyebrow) && _title.text == Line(title);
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
            _titles = titles;
            RegisterCallback<GeometryChangedEvent>(_ => FitWrap());
            _utils.RegisterCallback<GeometryChangedEvent>(_ => FitWrap());
            _eyebrow.RegisterCallback<GeometryChangedEvent>(_ => FitEyebrow());
        }

        /// <summary>The eyebrow's groups, split at its " · " separators.</summary>
        public static string[] Groups(string eyebrow) =>
            System.Text.RegularExpressions.Regex.Split(eyebrow ?? "", "[ \u00A0]\u00B7[ \u00A0]");

        /// <summary>
        /// An eyebrow of groups ("YOU ARE HOSTING · ROOM K7Q 2PX") that does not fit on one line breaks only
        /// between groups, and the dot goes at the break: a line never starts with "·" (as the dot bound
        /// forward did at LARGEST), and a group wraps inside itself only when it alone is wider than the
        /// line. The titles' width is a 360 basis that grows with the band, never the text's own, so
        /// the measure does not feed back into the width it is measured against.
        /// </summary>
        private void FitEyebrow()
        {
            var groups = Groups(_eyebrowText);
            string want = _eyebrowText;
            float width = _eyebrow.contentRect.width;
            if (groups.Length > 1 && !float.IsNaN(width) && width > 0f)
            {
                float one = _eyebrow.MeasureTextSize(_eyebrowText, 0f, MeasureMode.Undefined, 0f, MeasureMode.Undefined).x;
                if (one > width + 0.5f) want = string.Join("\n", groups);
            }
            if (_eyebrow.text != want) _eyebrow.text = want;
        }

        private readonly VisualElement _titles;

        /// <summary>
        /// The band wraps (USS flex-wrap) when its utilities can't sit beside a 360 title at LARGE and
        /// LARGEST: they keep their labels and take a second line at the band's end. Wrapped, they get 12
        /// of air under them (.rf-topband--wrapped), as the band's row has above them.
        /// </summary>
        public bool Wrapped { get; private set; }

        private void FitWrap()
        {
            bool wrapped = _utils.childCount > 0 && _utils.resolvedStyle.display != DisplayStyle.None
                           && _utils.layout.yMin >= _titles.layout.yMax - 1f;
            if (wrapped == Wrapped) return;
            Wrapped = wrapped;
            RfDom.SetClass(this, "rf-topband--wrapped", wrapped);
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
    /// Seat (spec 2.5): 120 tall, a fixed slot that never reflows. Name 34, one status tag (or the compact
    /// 12-segment meter and count while syncing), face glyph, REC dot, kit silhouette in a fixed 56x20 box
    /// at .55. Your seat has tight ink brackets. OPEN seats show a plus and "OPEN" in ink-2; a tap invites
    /// (host) or moves you to that team (client), unless the host locked teams: then the seat reads LOCKED
    /// and a tap says why (<see cref="LockedReason"/>). A filled seat takes taps only when it is
    /// <see cref="Interactive"/>.
    /// <para>The name comes first (DECISIONS 107: the seat is where friends find each other). The seat
    /// measures itself after layout and picks, in order: name and marks on line 1 with the tag and kit
    /// on line 2 (the mock); the name alone on line 1 with the face and REC marks moved to line 2 beside
    /// the tag; the name one step down (the label size, no tracking) beside the marks; the same alone on
    /// line 1. Only then does the name ellipsise. The kit shows only where it fits whole beside the tag
    /// (<c>rf-seat--no-kit</c> otherwise): it is hidden, never wrapped, clipped or shrunk.</para>
    /// </summary>
    [UxmlElement]
    public partial class RfSeat : VisualElement
    {
        private readonly VisualElement _filled, _open, _l1, _l2, _marks;
        private readonly Label _name, _count;
        private readonly RfIcon _face, _rec;
        private readonly RfTag _tag;
        private readonly RfMeter _meter;
        private readonly VisualElement _kit;
        private RfBrackets _brackets;
        private RfSeatStatus _status;
        private RfFace _faceState = RfFace.Shown;
        private bool _you, _isOpen, _recording, _locked, _interactive, _kitSet;
        private string _kitClass;
        private string _shownForm;
        private readonly Label _openText;
        private readonly RfIcon _openIcon;
        /// <summary>An OPEN seat was tapped: the host invites, a client moves to that team.</summary>
        public event Action openClicked;
        /// <summary>A filled seat was tapped (the host's seat sheet: move team, remove).</summary>
        public event Action seatClicked;

        /// <summary>
        /// The player's name as received: cleaned of what the fonts can't draw, capitalised, laid out in its
        /// own direction (a Hebrew name ellipsises at its end, the visual left).
        /// </summary>
        [UxmlAttribute("player")] public string Player { get => _name.text; set { RfStatus.SetName(_name, value); Fit(); } }
        /// <summary>
        /// The seat's status. A seat that comes to need the host (NEEDS SYNC, OFFLINE) scrolls itself into
        /// view when its team column scrolls (LARGE and LARGEST text), so it is never hidden below the fold.
        /// </summary>
        [UxmlAttribute("status")]
        public RfSeatStatus Status
        {
            get => _status;
            set
            {
                bool needs = value != _status && (value == RfSeatStatus.NeedsSync || value == RfSeatStatus.Reconnecting);
                _status = value;
                Refresh();
                if (needs && panel != null) schedule.Execute(() => GetFirstAncestorOfType<ScrollView>()?.ScrollTo(this));
            }
        }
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
                _kitSet = !string.IsNullOrEmpty(value);
                RfDom.Show(_kit, _kitSet);
                Fit();
            }
        }

        /// <summary>The kit silhouette (render alpha), fitted into the seat's fixed 56x20 box.</summary>
        public Texture2D Kit
        {
            set
            {
                _kit.style.backgroundImage = value;
                _kitSet = value != null;
                RfDom.Show(_kit, _kitSet);
                Fit();
            }
        }

        /// <summary>How the seat placed its contents on the last layout (tests and the gallery).</summary>
        public bool MarksOnStatusLine => _marks.parent == _l2;
        public bool NameStepped => _name.ClassListContains("rf-seat__name--fit");
        public bool KitShown => _kitSet && !ClassListContains("rf-seat--no-kit");

        public RfSeat()
        {
            AddToClassList("rf-seat");
            _filled = RfDom.El(this, "rf-seat__body");
            _filled.pickingMode = PickingMode.Ignore;
            _l1 = RfDom.El(_filled, "rf-seat__l1");
            _name = RfDom.Text(_l1, "", "rf-seat__name rf-t-name");
            _marks = RfDom.El(_l1, "rf-seat__marks");
            _face = RfDom.Icon(_marks, "face", 0, "rf-seat__face rf-ic-32");
            _rec = RfDom.Icon(_marks, "rec", 24, "rf-recdot");
            _l2 = RfDom.El(_filled, "rf-seat__l2");
            _tag = new RfTag();
            _l2.Add(_tag);
            _meter = new RfMeter { Compact = true };
            _meter.AddToClassList("rf-seat__meter");
            _l2.Add(_meter);
            _count = RfDom.Text(_l2, "", "rf-seat__count rf-t-data");
            _kit = RfDom.El(_l2, "rf-seat__kit");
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
            _filled.RegisterCallback<GeometryChangedEvent>(_ => Fit());
            Interactive = false;
            Refresh();
        }

        /// <summary>
        /// A friend joined into this seat: its contents scale .96 to 1 with a fade over 160 ms while the
        /// plate stays (an OPEN plate never blinks out); your own brackets snap.
        /// </summary>
        public void Join()
        {
            RfMotion.Show(_filled, RfMove.Join);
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
            // The status slot: the tag, or while syncing the meter and its count ("7/12"); a change of form
            // fades the whole slot through, a new count is live.
            bool syncing = _status == RfSeatStatus.Syncing;
            int sync = Mathf.Clamp(_meter.Value, 0, 12);
            RfStatus.ChangeSlot(_l2, ref _shownForm, RfStatus.FormOf(_status), () =>
            {
                RfStatus.Apply(_tag, syncing ? RfSeatStatus.None : _status, sync);
                RfDom.Show(_meter, syncing);
                RfDom.Show(_count, syncing);
                Fit();
            });
            if (syncing) _count.text = RfStrings.Format("seat.sync_count", sync);
            RfDom.SetClass(this, "rf-seat--warn", _status == RfSeatStatus.Reconnecting);
            RfDom.SetClass(this, "rf-seat--syncing", syncing);
            _face.Icon = _faceState == RfFace.Blurred ? "faceblur" : "face";
            RfDom.Show(_face, _faceState != RfFace.None);
            RfDom.Show(_rec, _recording);
            if (_you && _brackets == null) { _brackets = new RfBrackets(RfBrackets.Fit.Tight); Add(_brackets); }
            if (_brackets != null) RfDom.Show(_brackets, _you && !_isOpen);
            Fit();
        }

        // Widths as laid out at the role size; see the class summary for the order of choices.
        private void Fit()
        {
            if (_isOpen || _filled.panel == null) return;
            float inner = _filled.contentRect.width;
            if (inner <= 0f || float.IsNaN(inner)) return;
            float name = NameWidth(false), nameFit = NameWidth(true);
            float marks = _marks.resolvedStyle.display == DisplayStyle.None ? 0f : MarksWidth();
            float status = StatusWidth();
            bool lineTwoTakesMarks = status + marks <= inner + 0.5f;
            bool besideMarks = name <= inner - marks + 0.5f;
            bool down, onTwo;
            if (besideMarks) { down = false; onTwo = false; }
            else if (lineTwoTakesMarks && name <= inner + 0.5f) { down = false; onTwo = true; }
            else if (nameFit <= inner - marks + 0.5f) { down = true; onTwo = false; }
            else { down = true; onTwo = lineTwoTakesMarks; }
            RfDom.SetClass(_name, "rf-seat__name--fit", down);
            RfDom.SetClass(this, "rf-seat--marks2", onTwo);
            if (onTwo && _marks.parent != _l2) _l2.Add(_marks);
            else if (!onTwo && _marks.parent != _l1) _l1.Add(_marks);
            float kit = _kitSet ? KitWidth() : 0f;
            RfDom.SetClass(this, "rf-seat--no-kit", onTwo || !_kitSet || status + kit > inner + 0.5f);
        }

        // The name's width at the role size (34, tracking 1) or one step down (the label size, tracking 0),
        // from one measure at whatever it has now: glyph advances scale with the size, and so does the
        // tracking, which TextCore reads in hundredths of an em per letter (Type.uss).
        private float NameWidth(bool stepped)
        {
            string t = _name.text;
            if (string.IsNullOrEmpty(t)) return 0f;
            var st = _name.resolvedStyle;
            float size = st.fontSize, track = st.letterSpacing * size * 0.01f;
            if (size <= 0f) return 0f;
            float now = _name.MeasureTextSize(t, 0f, MeasureMode.Undefined, 0f, MeasureMode.Undefined).x;
            int n = t.Length;
            float glyphs = Mathf.Max(0f, now - n * track) / size;
            bool isStepped = NameStepped;
            float roleSize = isStepped ? size * RoleOverStep : size;
            float stepSize = isStepped ? size : size / RoleOverStep;
            return stepped ? glyphs * stepSize : glyphs * roleSize + n * RoleTracking * roleSize * 0.01f;
        }

        /// <summary>The name role over the label role (34 over 32): the step down keeps the ratio at every TEXT SIZE.</summary>
        public const float RoleOverStep = 34f / 32f;
        /// <summary>The name role's tracking (USS .rf-t-name letter-spacing), in hundredths of an em: 1 px at 34.</summary>
        public const float RoleTracking = 2.94f;

        private float MarksWidth()
        {
            // Both paddings: the 8 of air sits on the left, or on the right under .rtl.
            float w = _marks.resolvedStyle.paddingLeft + _marks.resolvedStyle.paddingRight;
            for (int k = 0; k < _marks.childCount; k++)
            {
                var c = _marks[k];
                if (c.resolvedStyle.display == DisplayStyle.None) continue;
                w += c.resolvedStyle.width + c.resolvedStyle.marginLeft + c.resolvedStyle.marginRight;
            }
            return w;
        }

        /// <summary>The kit's fixed box (USS .rf-seat__kit), a constant: a hidden kit has no layout width to read.</summary>
        public const float KitBox = 56f;

        private float KitWidth() => KitBox + _kit.resolvedStyle.marginLeft;

        // The status slot's own width: the tag's text, icon, padding and border, or the meter and its count.
        private float StatusWidth()
        {
            if (_status == RfSeatStatus.Syncing)
            {
                var cs = _count.resolvedStyle;
                return _meter.resolvedStyle.width + cs.marginLeft
                    + _count.MeasureTextSize(_count.text, 0f, MeasureMode.Undefined, 0f, MeasureMode.Undefined).x;
            }
            if (_tag.resolvedStyle.display == DisplayStyle.None) return 0f;
            return _tag.PreferredWidth();
        }
    }

    /// <summary>
    /// AR status plate (lobby only): 68 tall (the tag plus 16, so it grows with TEXT SIZE), team mark,
    /// name 34, status slot (the tag, or while syncing the compact meter and "7/12", as on the seat) and a
    /// 2u stem with a dark keyline to the head. A change of status fades the slot through, as on the seat.
    /// The MVP variant shows the ink MVP tag and an ink crown with a dark keyline floating under the
    /// plate, and no stem.
    /// </summary>
    [UxmlElement]
    public partial class RfArPlate : VisualElement
    {
        private readonly RfIcon _crown, _mark;
        private readonly Label _name;
        private readonly RfTag _tag, _mvpTag;
        private readonly RfMeter _meter;
        private readonly Label _count;
        private readonly VisualElement _stem, _slot;
        private RfTeam _team = RfTeam.Ally;
        private RfSeatStatus _status;
        private bool _mvp;
        private int _sync;
        private string _shownForm;
        private readonly VisualElement _plate;

        [UxmlAttribute("player")] public string Player { get => _name.text; set => RfStatus.SetName(_name, value); }
        [UxmlAttribute("team")] public RfTeam Team { get => _team; set { _team = value; Refresh(); } }
        [UxmlAttribute("status")] public RfSeatStatus Status { get => _status; set { _status = value; Refresh(); } }
        /// <summary>Sync samples (0 to 12) while Syncing: the compact meter and "7/12".</summary>
        [UxmlAttribute("sync")] public int Sync { get => _sync; set { _sync = value; Refresh(); } }
        [UxmlAttribute("mvp")] public bool Mvp { get => _mvp; set { _mvp = value; Refresh(); } }
        /// <summary>The MVP crown as mvp_v2 draws it: a 132 box, stroke 6, keyline 3.6 a side (13.2 in all).</summary>
        public const int CrownSize = 132;
        public const float CrownStroke = 6f;
        public const float CrownKeyline = 3.6f;

        [UxmlAttribute("stem")] public float Stem { get => _stem.resolvedStyle.height; set { _stem.style.height = value; RfDom.Show(_stem, value > 0f); } }

        public RfArPlate()
        {
            AddToClassList("rf-arplate");
            pickingMode = PickingMode.Ignore;
            // MVP (mvp_v2): the plate on top and a 132 ink crown (stroke 1.1 and keyline 2.4 on the 24
            // grid: 6 and 3.6 a side) floating 32 under it, no stem; the crown never sits between the
            // plate and the head.
            var plate = RfDom.El(this, "rf-arplate__plate");
            _plate = plate;
            _mark = RfDom.Icon(plate, null, 0, "rf-mark");
            _name = RfDom.Text(plate, "", "rf-arplate__name rf-t-name");
            _slot = RfDom.El(plate, "rf-arplate__slot");
            _tag = new RfTag();
            _slot.Add(_tag);
            _meter = new RfMeter { Compact = true };
            _meter.AddToClassList("rf-arplate__meter");
            _slot.Add(_meter);
            _count = RfDom.Text(_slot, "", "rf-arplate__count rf-t-data");
            _mvpTag = new RfTag(RfStrings.Get("plate.mvp"), RfTagVariant.Ink);
            _slot.Add(_mvpTag);
            _stem = RfDom.El(this, "rf-arplate__stem");
            _crown = RfDom.Icon(this, "crown", CrownSize, "rf-arplate__crown");
            _crown.StrokeWidth = CrownStroke;
            _crown.Keyline = CrownKeyline;
            Refresh();
        }

        private void Refresh()
        {
            _mark.Icon = RfStatus.MarkIcon(_team);
            RfDom.SetClass(_mark, "rf-mark--ally", _team == RfTeam.Ally);
            RfDom.SetClass(_mark, "rf-mark--enemy", _team == RfTeam.Enemy);
            bool syncing = !_mvp && _status == RfSeatStatus.Syncing;
            int sync = Mathf.Clamp(_sync, 0, 12);
            RfStatus.ChangeSlot(_slot, ref _shownForm, _mvp ? "mvp" : RfStatus.FormOf(_status), () =>
            {
                RfStatus.Apply(_tag, _mvp || syncing ? RfSeatStatus.None : _status, sync);
                RfDom.Show(_meter, syncing);
                RfDom.Show(_count, syncing);
                RfDom.Show(_mvpTag, _mvp);
            });
            _meter.Value = sync;
            if (syncing) _count.text = RfStrings.Format("seat.sync_count", sync);
            RfDom.Show(_crown, _mvp);
            RfDom.SetClass(this, "rf-arplate--mvp", _mvp);
            if (_mvp) RfDom.Show(_stem, false);
        }
    }

    /// <summary>
    /// Join progress: FOUND - JOINED - SYNCING (12-segment meter) - READY. Every step keeps its check slot
    /// and the meter is always there (empty before SYNCING, filling during it, full after), and the third
    /// step's label is as wide as its wider word (SYNCING or SYNCED), so a step changes colour and mark,
    /// never position, and the plate never changes width (right-anchored it had moved 14 units at READY).
    /// </summary>
    [UxmlElement]
    public partial class RfProgressStepper : VisualElement
    {
        private static readonly string[] Keys = { "join.step.found", "join.step.joined", "join.step.syncing", "join.step.ready" };
        private readonly VisualElement[] _steps = new VisualElement[4];
        private readonly RfIcon[] _checks = new RfIcon[4];
        private Label _syncText;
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
                var text = RfDom.Caps(_steps[k], RfStrings.Get(Keys[k]), "rf-pstep__text rf-t-label");
                if (k == 2) { _syncText = text; Add(_meter); }
            }
            _syncText.RegisterCallback<GeometryChangedEvent>(_ => FitSyncWidth());
            Refresh();
        }

        /// <summary>The third step's label width: its wider word, SYNCING or SYNCED, so it never moves.</summary>
        public float SyncLabelWidth => _syncText.layout.width;

        private void FitSyncWidth()
        {
            float w = 0f;
            foreach (var key in new[] { Keys[2], "join.step.synced" })
                w = Mathf.Max(w, _syncText.MeasureTextSize(UiText.Caps(RfStrings.Get(key)), 0f, MeasureMode.Undefined, 0f, MeasureMode.Undefined).x);
            if (w <= 0f || float.IsNaN(w)) return;
            var st = _syncText.resolvedStyle;
            w = Mathf.Ceil(w + st.paddingLeft + st.paddingRight + st.borderLeftWidth + st.borderRightWidth);
            var cur = _syncText.style.minWidth;
            if (cur.keyword == StyleKeyword.Undefined && Mathf.Abs(cur.value.value - w) < 0.5f) return;
            _syncText.style.minWidth = w;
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
            // done steps read in the past tense (FOUND, JOINED, SYNCED); the step under way in -ING
            _syncText.text = UiText.Caps(RfStrings.Get(_step > 2 ? "join.step.synced" : Keys[2]));
        }
    }
}
