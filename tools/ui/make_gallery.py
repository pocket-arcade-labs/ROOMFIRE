#!/usr/bin/env python3
"""Write Assets/Roomfire/Resources/UI/v2/Gallery.uxml: every v2 component and state, one page per
group, laid out on the 12-column grid (1816 content width on both the 2340x1080 and the 1334x750
panel). Both renderers use it: the PlayMode snapshot test (real UI Toolkit) and
tools/ui/uxml_preview.py (HTML review). Text is in sentence case; the controls capitalise.

  python3 tools/ui/make_gallery.py           write
  python3 tools/ui/make_gallery.py --check   fail if Gallery.uxml is out of date
"""
import html
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import rfline  # noqa: E402

OUT = os.path.join(rfline.REPO, "Assets", "Roomfire", "Resources", "UI", "v2", "Gallery.uxml")


def w(span):
    """Width class for a span of k columns (154k - 32)."""
    return f"rf-w-{span}"


def band(n, total, title, utils="", eyebrow=None):
    """The page's top band. A page with its own eyebrow (the screen's real one, rf-gal-band--own) keeps it on
    a device too, where RfGalleryHost names the page and the variant in every other eyebrow."""
    if eyebrow:
        return (f'<rf:RfTopBand class="rf-gal-band rf-gal-band--own" nav="Back" eyebrow="{eyebrow}" title="{title}">'
                f"{utils}</rf:RfTopBand>")
    return (f'<rf:RfTopBand class="rf-gal-band" nav="Back" eyebrow="Component gallery · {n} of {total}" title="{title}">'
            f"{utils}</rf:RfTopBand>")


PAGES = []

FSI, PDI = "&#x2068;", "&#x2069;"  # first-strong isolate: how UiText.Name wraps a Hebrew name in a sentence
MAYA = FSI + "מאיה" + PDI


def page(name, title, body, utils="", cls="", overlay="", eyebrow=None):
    """A gallery page. <overlay> goes on top of the whole page, band included, as RfShell's overlay layer
    sits on top of the screens and the chrome."""
    PAGES.append((name, title, body, utils, cls, overlay, eyebrow))


def st(item, caption, cls=""):
    """A component with its state caption under it (PRESSED, LOADING, AT LIMIT...). The sample sits in
    rf-gal-st__s, which takes the cell's height above the caption: a row's samples share one centre line
    (and its buttons one height), and its captions one baseline."""
    return (f'<ui:VisualElement class="rf-gal-st {cls}"><ui:VisualElement class="rf-gal-st__s">{item}</ui:VisualElement>'
            f'<ui:Label class="rf-t-eyebrow rf-gal-st__cap" text="{caption}" /></ui:VisualElement>')


# 1. Actions: buttons and icon buttons in every state, each with its state caption. Tertiary and
# icon buttons are drawn on a plate, as in a band or bar: nothing sits on the camera bare (spec 2.2).
page("actions", "Actions", f"""
<ui:VisualElement class="rf-gal-row rf-gal-caps">
  {st(f'<rf:RfButton variant="Primary" icon="arrowr" text="Join NOA&apos;s room" />', "PRIMARY", w(3))}
  {st(f'<rf:RfButton variant="Primary" text="Play again" sub="Waiting for {MAYA}, Yoav" />', "SUB-LINE · HEBREW NAME", w(4))}
  {st('<rf:RfButton variant="Primary" text="Resume" pressed="true" />', "PRESSED", w(3) + " rf-gal-st--pressed")}
  {st('<rf:RfButton variant="Primary" text="Ready" loading="true" />', "LOADING", w(2))}
</ui:VisualElement>
<ui:VisualElement class="rf-gal-row rf-gal-caps">
  {st('<rf:RfButton variant="Secondary" text="Host a room" />', "SECONDARY", w(3))}
  {st('<rf:RfButton variant="Secondary" icon="clips" text="Recap" sub="Building 64%" progress="0.64" />', "PROGRESS", w(3))}
  {st('<rf:RfButton variant="Primary" text="Start match" disabled="true" disabled-reason="Need 1 more player" sub-short="1 more player" sub-one-line="true" />', "DISABLED · REASON", w(3))}
  {st('<ui:VisualElement class="rf-plate rf-gal-on"><rf:RfButton variant="Tertiary" icon="exit" text="Leave room" align-start="true" /></ui:VisualElement>', "TERTIARY", w(3))}
</ui:VisualElement>
<ui:VisualElement class="rf-gal-row rf-gal-caps rf-plate rf-gal-strip">
  {st('<rf:RfButton variant="Secondary" inline="true" icon="qr" text="Invite" />', "INLINE")}
  {st('<rf:RfButton variant="Tertiary" inline="true" icon="edit" text="Trim" />', "INLINE TERTIARY")}
  {st('<rf:RfIconButton icon="back" />', "BACK")}
  {st('<rf:RfIconButton icon="close" pressed="true" />', "PRESSED")}
  {st('<rf:RfIconButton icon="minus" secondary="true" />', "SECONDARY")}
  {st('<rf:RfIconButton icon="plus" secondary="true" disabled="true" />', "AT LIMIT")}
  {st('<ui:VisualElement class="rf-gal-paper"><rf:RfButton variant="Paper" inline="true" text="Done" /></ui:VisualElement>', "PAPER")}
</ui:VisualElement>
""", utils='<rf:RfButton variant="Tertiary" inline="true" icon="swap" text="Balance" /><rf:RfButton variant="Secondary" inline="true" icon="qr" text="Invite" />')

# 2. Tags, notices and toasts (info, warning with detail, a Hebrew name). Sync progress is never a
# tag: the compact meter and its count, as on a seat or a plate. The two level badges wrap together
# (23 alone on a line read as a stray number at 1334 x 750, LARGEST).
page("tags", "Tags, notices, toasts", f"""
<ui:VisualElement class="rf-gal-row rf-gal-wrap">
  <rf:RfTag variant="Line" text="Host" />
  <rf:RfTag variant="Line" text="Needs sync" />
  <rf:RfTag variant="Ok" text="Synced" />
  <rf:RfTag variant="Ok" text="At base" />
  <rf:RfTag variant="Ink" text="MVP" />
  <rf:RfTag variant="Warn" text="Offline" />
  <ui:VisualElement class="rf-row rf-gal-sync"><rf:RfMeter compact="true" value="7" /><ui:Label class="rf-t-data rf-gal-ml12" text="7/12" /></ui:VisualElement>
  <ui:VisualElement class="rf-row"><rf:RfLevelBadge level="7" /><rf:RfLevelBadge class="rf-gal-ml32" level="23" /></ui:VisualElement>
</ui:VisualElement>
<ui:VisualElement class="rf-gal-row rf-gal-top">
  <ui:VisualElement class="{w(6)}">
    <rf:RfNoticePlate icon="base" text="Flags sit on your two base rings, 4.2&#160;m apart.&#10;Kits carry over. Gun Game uses its own ladder." />
    <rf:RfNoticePlate class="rf-gal-mt" icon="hand" label="Keep still" text="Hold the phone steady while it syncs." />
  </ui:VisualElement>
  <ui:VisualElement class="{w(6)}">
    <rf:RfToastHost class="rf-gal-inline" preview-text="Dana and 2 others joined" />
    <rf:RfToastHost class="rf-gal-inline rf-gal-mt" preview-text="Phone is hot" preview-detail="Effects lowered. Take a break." preview-warn="true" />
    <rf:RfToastHost class="rf-gal-inline rf-gal-mt" preview-text="{MAYA} joined" />
  </ui:VisualElement>
</ui:VisualElement>
""")

# 3. Lobby components: team heads, seats in every status (with kit silhouettes), AR plates. The team
# columns take --rf-seat-w (cols 1-2, or 1-3 at LARGE and LARGEST); the room strip takes the rest.
page("lobby", "Lobby", f"""
<ui:VisualElement class="rf-gal-row rf-gal-top">
  <ui:VisualElement class="rf-gal-seats">
    <rf:RfTeamHeader team="Ally" team-name="Alpha" count="3/4" />
    <rf:RfSeat player="Noa" status="Host" rec="true" you="true" interactive="true" kit="rf-gal-kit--corvin" />
    <rf:RfSeat player="Itai" status="NeedsSync" rec="true" kit="rf-gal-kit--wasp" />
    <rf:RfSeat player="Yoav" status="Syncing" sync="7" rec="true" />
    <rf:RfSeat open="true" />
  </ui:VisualElement>
  <ui:VisualElement class="rf-gal-room">
    <rf:RfArPlate class="rf-gal-at" style="left: 10%; top: 40px;" player="Yoav" team="Ally" status="Syncing" sync="7" stem="64" />
    <rf:RfArPlate class="rf-gal-at" style="right: 4%; top: 150px;" player="Dana" team="Enemy" status="AtBase" stem="96" />
    <rf:RfArPlate class="rf-gal-at rf-gal-at--gal" player="Gal" team="Enemy" mvp="true" />
  </ui:VisualElement>
  <ui:VisualElement class="rf-gal-seats">
    <rf:RfTeamHeader team="Enemy" team-name="Bravo" count="3/4" />
    <rf:RfSeat player="Dana" status="Synced" rec="true" kit="rf-gal-kit--halden" />
    <rf:RfSeat player="מאיה" status="AtBase" face="Blurred" rec="true" kit="rf-gal-kit--bastion" />
    <rf:RfSeat player="Gal" status="Reconnecting" kit="rf-gal-kit--corvin" />
    <rf:RfSeat open="true" locked="true" locked-reason="Host locked teams" />
  </ui:VisualElement>
</ui:VisualElement>
""")


def team_column(team, name, count, rows):
    """A team column: its header pinned over the seats (it never scrolls away with them), the seats in a
    scroll view, and the RfScrollClip that keeps them whole and says what waits above and below."""
    seats = "\n".join(f"        {r}" for r in rows)
    return f"""    <ui:VisualElement class="rf-gal-team">
      <rf:RfTeamHeader team="{team}" team-name="{name}" count="{count}" />
      <ui:ScrollView class="rf-gal-teamscroll" mode="Vertical" horizontal-scroller-visibility="Hidden" vertical-scroller-visibility="Hidden">
{seats}
      </ui:ScrollView>
      <rf:RfScrollClip />
    </ui:VisualElement>"""


# 4. The lobby as a screen (lobby_v2), at every text size: top band with its utilities, the team
# columns, the AR plates, the mode and arena strips, the action bar with the persistent primary, and
# a notched iPhone's home-indicator inset (the bar's bottom 32 above it). The screen is laid out the
# way RfShell lays out a real one: content gets what the band and the bar leave, and the primary is
# chrome anchored by its bottom edge over a fixed 128 bar (one label and one sub-line: it never grows
# into the content). The gate fails anything that runs into the band, the bar, the primary or the inset,
# and any AR plate on a strip or a seat. The team columns and the strips scroll when they no longer fit
# (LARGE and LARGEST): a team's header stays pinned over its seats, RfScrollClip keeps seats whole, a
# MORE cue says what waits below and a top band what scrolled away above.
LOBBY_UTILS = ('<ui:VisualElement class="rf-row rf-gal-util"><rf:RfIcon icon="friends" size="40" /><ui:Label class="rf-t-data rf-gal-ml12" text="6/8" /></ui:VisualElement>'
               '<ui:VisualElement class="rf-gal-divider" />'
               '<rf:RfButton variant="Tertiary" inline="true" icon="swap" text="Balance" />'
               '<rf:RfButton variant="Tertiary" inline="true" icon="unlock" text="Lock teams" />'
               '<rf:RfButton variant="Secondary" inline="true" icon="qr" text="Invite" />')


def lobby_screen(primary='<rf:RfButton class="rf-w-3 rf-gal-primary rf-gal-chrome" variant="Primary" text="Show sync code" sub="Itai is waiting" sub-short="1 is waiting" sub-one-line="true" />'):
    return f"""
<ui:VisualElement class="rf-gal-screen">
  <ui:VisualElement class="rf-gal-screen__main">
{team_column("Ally", "Alpha", "3/4", [
    '<rf:RfSeat player="Noa" status="Host" rec="true" you="true" interactive="true" kit="rf-gal-kit--corvin" />',
    '<rf:RfSeat player="Itai" status="NeedsSync" rec="true" />',
    '<rf:RfSeat player="Yoav" status="Synced" rec="true" kit="rf-gal-kit--halden" />',
    '<rf:RfSeat open="true" />'])}
    <ui:VisualElement class="rf-gal-arena">
      <ui:VisualElement class="rf-gal-plates-area">
        <rf:RfArPlate class="rf-gal-at rf-gal-at--dana" player="Dana" team="Enemy" status="Synced" stem="64" />
        <rf:RfArPlate class="rf-gal-at rf-gal-at--yoav" player="Yoav" team="Ally" status="Synced" stem="64" />
      </ui:VisualElement>
      <ui:VisualElement class="rf-gal-stripsbox">
        <ui:ScrollView class="rf-gal-stripscroll" mode="Vertical" horizontal-scroller-visibility="Hidden" vertical-scroller-visibility="Hidden">
          <ui:VisualElement class="rf-gal-strips">
            <ui:VisualElement class="rf-plate rf-gal-strip-mode">
              <rf:RfIcon class="rf-gal-strip__icon" icon="tdm" size="64" />
              <ui:VisualElement class="rf-gal-strip__col">
                <ui:Label class="rf-t-eyebrow" text="MODE" />
                <ui:VisualElement class="rf-gal-strip__titlerow">
                  <ui:Label class="rf-t-ctitle" text="TEAM DEATHMATCH" />
                  <rf:RfButton class="rf-gal-strip__act" variant="Tertiary" inline="true" icon="next" icon-end="true" text="Change" />
                </ui:VisualElement>
                <ui:Label class="rf-t-body rf-gal-strip__rule" text="First team to &lt;b&gt;30&lt;/b&gt; downs · &lt;b&gt;6:00&lt;/b&gt;&#160;cap" />
              </ui:VisualElement>
            </ui:VisualElement>
            <ui:VisualElement class="rf-plate rf-gal-strip-arena">
              <ui:VisualElement class="rf-gal-basemap"><ui:VisualElement class="rf-gal-basemap__line" /><ui:VisualElement class="rf-gal-basemap__a" /><ui:VisualElement class="rf-gal-basemap__b" /></ui:VisualElement>
              <ui:VisualElement class="rf-gal-strip__col">
                <ui:Label class="rf-t-eyebrow" text="ARENA" />
                <ui:VisualElement class="rf-gal-strip__titlerow"><ui:Label class="rf-t-ctitle" text="BASES SET" /><rf:RfIcon class="rf-gal-edit" icon="edit" size="32" /></ui:VisualElement>
                <ui:Label class="rf-t-body rf-gal-strip__rule" text="&lt;b&gt;4.2&lt;/b&gt;&#160;m apart · fits&#160;&lt;b&gt;6&lt;/b&gt;" />
              </ui:VisualElement>
            </ui:VisualElement>
          </ui:VisualElement>
        </ui:ScrollView>
        <rf:RfScrollClip />
      </ui:VisualElement>
    </ui:VisualElement>
{team_column("Enemy", "Bravo", "3/4", [
    '<rf:RfSeat player="Dana" status="Synced" rec="true" kit="rf-gal-kit--halden" />',
    '<rf:RfSeat player="מאיה" status="Synced" face="Blurred" rec="true" kit="rf-gal-kit--bastion" />',
    '<rf:RfSeat player="Gal" status="Synced" kit="rf-gal-kit--corvin" />',
    '<rf:RfSeat open="true" />'])}
  </ui:VisualElement>
  <ui:VisualElement class="rf-gal-bar rf-gal-chrome">
    <ui:VisualElement class="rf-plate rf-gal-kitplate {w(3)}">
      <ui:VisualElement class="rf-gal-kitimg rf-gal-kit--corvin" />
      <ui:VisualElement class="rf-gal-strip__col">
        <ui:Label class="rf-t-eyebrow" text="YOUR KIT" />
        <ui:Label class="rf-t-label" text="CORVIN LQ-37" />
      </ui:VisualElement>
    </ui:VisualElement>
    <rf:RfNoticePlate class="{w(6)}" icon="rec" text="5 of 6 phones record their own view." icon2="faceblur" text2="1 face blurred in every clip." />
    {primary}
  </ui:VisualElement>
  <ui:VisualElement class="rf-gal-inset rf-gal-chrome"><ui:VisualElement class="rf-gal-inset__bar" /></ui:VisualElement>
</ui:VisualElement>
"""


# The band carries the screen's real eyebrow (lobby_v2): at LARGEST it wraps, the room code whole.
HOSTING = "You are hosting · room K7Q 2PX"
page("lobby-screen", "Noa's room", lobby_screen(), utils=LOBBY_UTILS, eyebrow=HOSTING)

# 5, 6. The same screen under a dialog and under the pause sheet, in RfShell's layer order: the overlay
# layer is the focus scrim over the screen's UI and its chrome (the veil under the screens only dims
# the camera), and only the card moves. The dead primary under it is dimmed with everything else.
page("lobby-dialog", "Noa's room", lobby_screen(), utils=LOBBY_UTILS, eyebrow=HOSTING, overlay="""
<rf:RfDialog class="rf-overlay--on" title="Close the room?" body="Everyone goes back home. Their kits and names stay." action="Close room" />
""")
# The pause sheet (pause_v2): the match keeps running, so it never says PAUSED. Its eyebrow breaks in the
# middle when it must (THE MATCH / KEEPS RUNNING, never THE MATCH KEEPS / RUNNING). It runs from the screen's
# reading edge to the primary's column (RfShell.ShowSheet frames it on the grid: the safe inset and the
# 32 margin outside its content, the top band's top and the action bar's bottom), so RESUME, the accent
# primary, sits where the persistent primary sat, under the thumb, and covers it whole.
page("lobby-sheet", "Noa's room", lobby_screen(), utils=LOBBY_UTILS, eyebrow=HOSTING, overlay="""
<ui:VisualElement class="rf-sheet-layer rf-overlay--on">
  <ui:VisualElement class="rf-plate rf-plate--solid rf-gal-pause">
    <ui:Label class="rf-t-eyebrow" text="THE MATCH KEEPS&#160;RUNNING" />
    <ui:Label class="rf-t-title rf-gal-pause__title" text="TEAM DEATHMATCH" />
    <ui:Label class="rf-t-body" text="4:12 left. You can still be hit. Stand still while you read." />
    <rf:RfButton class="rf-gal-pause__first" variant="Secondary" icon="settings" text="Settings" />
    <rf:RfButton class="rf-gal-mt" variant="Tertiary" icon="exit" text="Leave match" />
    <rf:RfButton class="rf-gal-pause__resume" variant="Primary" icon="play" text="Resume" />
  </ui:VisualElement>
</ui:VisualElement>
""")


def mode_page(name, title, guest):
    # A guest reads the host's values: read-only (full ink, no squares), one line saying who sets them.
    off = ' read-only="true"' if guest else ""
    auto = ('<ui:Label class="rf-t-data rf-gal-ro" text="ON" />' if guest else '<rf:RfToggle on="true" a11y-label="Auto" />')
    setby = ('<ui:VisualElement class="rf-row rf-gal-setby"><rf:RfIcon icon="host" size="32" />'
             '<ui:Label class="rf-t-body rf-gal-ml12" text="Set by NOA (host)" /></ui:VisualElement>') if guest else ""
    utils = ""
    page(name, title, f"""
<ui:VisualElement class="rf-gal-row rf-gal-top rf-gal-fill">
  <ui:VisualElement class="rf-gal-modesbox">
  <ui:ScrollView class="rf-gal-scroll" mode="Vertical" horizontal-scroller-visibility="Hidden" vertical-scroller-visibility="Hidden">
  <ui:VisualElement class="rf-gal-wrap">
    <rf:RfModeCard icon="tdm" mode="Team&#10;deathmatch" rule="First to 30" current="true" />
    <rf:RfModeCard icon="ffa" mode="Free&#10;for all" rule="First to 10" />
    <rf:RfModeCard icon="dom" mode="Domination" best-for="6" />
    <rf:RfModeCard icon="ctf" mode="Capture&#10;the flag" best-for="6" picked="true" />
    <rf:RfModeCard icon="kc" mode="Kill&#10;confirmed" rule="Collect tags" />
    <rf:RfModeCard icon="snd" mode="Search &amp;&#10;destroy" unavailable="Needs 8 players" />
    <rf:RfModeCard icon="gun" mode="Gun game" rule="Climb 6 guns" />
    <rf:RfModeCard icon="refresh" mode="Party mix" rule="Rotates modes" />
  </ui:VisualElement>
  </ui:ScrollView>
  <rf:RfScrollClip />
  </ui:VisualElement>
  <ui:VisualElement class="{w(4)} rf-gal-detailbox">
    <ui:ScrollView class="rf-plate rf-gal-detail rf-gal-fit" mode="Vertical" horizontal-scroller-visibility="Hidden" vertical-scroller-visibility="Hidden">
      <ui:Label class="rf-t-title" text="CAPTURE THE FLAG" />
      <ui:Label class="rf-t-body rf-t-body--ink rf-gal-para" text="Bring their flag to your base. Yours must be home to score." />
      {setby}
      <ui:VisualElement class="rf-gal-steppers">
        <rf:RfValueStepper label="Captures" min="1" max="10" value="10"{off} />
        <rf:RfValueStepper label="Time cap" min="120" max="900" step="60" value="480" format="MinutesSeconds"{off} />
        <rf:RfListRow label="Auto" desc="Set by player count" class="rf-gal-last">
          {auto}
        </rf:RfListRow>
      </ui:VisualElement>
    </ui:ScrollView>
    <rf:RfScrollClip />
  </ui:VisualElement>
</ui:VisualElement>
""", utils=utils)


# 5. Modes, the host's sheet: mode cards (current, best for, picked, unavailable) in a scroll view
# (they take a third row at LARGE and LARGEST), steppers (one at its limit), AUTO.
mode_page("modes", "Mode", guest=False)
# 6. The same sheet on a client's phone: the values are the host's, shown read-only (information, not
# dimmed controls), with one line saying who sets them.
mode_page("modes-guest", "Mode · a guest's view", guest=True)

# 7. Armoury: band tabs, weapon cards (dev placeholder renders at one scale: length against the
# longest), stat bars, bars and meters, each captioned.
page("armoury", "Armoury", f"""
<ui:VisualElement class="rf-gal-row rf-gal-top">
  <ui:VisualElement class="rf-gal-col rf-gal-weaponscol">
    <ui:VisualElement class="rf-gal-wrap rf-gal-weapons">
      <rf:RfWeaponCard weapon-class="Sidearm" weapon="VK-9 Wasp" image="UI/v2/Gallery/weapon_wasp" length="0.45" picked="true" />
      <rf:RfWeaponCard weapon-class="SMG" weapon="Halden PDW-4" image="UI/v2/Gallery/weapon_halden" length="0.7" />
      <rf:RfWeaponCard weapon-class="Assault rifle" weapon="Corvin LQ-37" image="UI/v2/Gallery/weapon_corvin" length="0.95" equipped="true" />
      <rf:RfWeaponCard weapon-class="Shotgun" weapon="Bastion 12" image="UI/v2/Gallery/weapon_bastion" length="1" />
    </ui:VisualElement>
    <ui:Label class="rf-t-eyebrow rf-gal-st__cap" text="DEV PLACEHOLDER RENDERS, NOT FINAL ART" />
  </ui:VisualElement>
  <ui:VisualElement class="{w(5)} rf-plate rf-gal-detail">
    <rf:RfStatBar stat="Damage" value="70" delta="+40" fill="0.67" tick="0.29" />
    <rf:RfStatBar stat="Fire rate" value="220" unit="rpm" delta="−480" fill="0.26" tick="0.82" />
    <rf:RfStatBar stat="Magazine" value="10" delta="−20" fill="0.13" tick="0.4" />
    <rf:RfStatBar stat="Reload speed" value="2.6" unit="s" delta="+0.4 slower" fill="0.54" tick="0.64" />
  </ui:VisualElement>
  <ui:VisualElement class="{w(3)} rf-gal-col rf-plate rf-gal-detail rf-gal-keep">
    <ui:VisualElement class="rf-gal-badge">
      <rf:RfLevelBadge level="24" large="true" />
    </ui:VisualElement>
    <ui:Label class="rf-t-eyebrow rf-gal-cap" text="XP TO LEVEL 25" />
    <rf:RfBar value="0.64" />
    <ui:Label class="rf-t-eyebrow rf-gal-cap" text="SYNC" />
    <rf:RfMeter value="8" />
    <ui:VisualElement class="rf-row rf-gal-cap rf-gal-pair">
      <ui:VisualElement class="rf-gal-col rf-gal-mr">
        <ui:Label class="rf-t-eyebrow rf-gal-capsm" text="SYNC · ROSTER" />
        <ui:VisualElement class="rf-row rf-gal-lvlrow"><rf:RfMeter compact="true" value="5" /><ui:Label class="rf-t-data rf-gal-ml12" text="5/12" /></ui:VisualElement>
      </ui:VisualElement>
      <ui:VisualElement class="rf-gal-col">
        <ui:Label class="rf-t-eyebrow rf-gal-capsm" text="LEVEL" />
        <rf:RfLevelBadge level="7" />
      </ui:VisualElement>
    </ui:VisualElement>
  </ui:VisualElement>
</ui:VisualElement>
""", utils='<rf:RfBandTabs tabs="Weapon|Finish|Streaks" selected="0" />')

# 8. Settings: vertical tabs and list rows with every control, in a scroll view. Controls share one
# column (one left edge); toggles sit at its end.
page("settings", "Settings", f"""
<ui:VisualElement class="rf-gal-row rf-gal-top rf-gal-fill">
  <rf:RfTabList class="{w(3)}" tabs="Controls:aim|Audio:volume|Accessibility:access|Privacy:privacy|About:info" selected="0" />
  <ui:VisualElement class="{w(9)} rf-gal-scrollbox">
    <ui:ScrollView class="rf-gal-scroll" mode="Vertical" horizontal-scroller-visibility="Hidden" vertical-scroller-visibility="Hidden">
      <rf:RfListRow label="Fire hand" desc="The fire button sits under this thumb." wide="true">
        <rf:RfSegmented options="Left|Right" selected="1" physical="true" />
      </rf:RfListRow>
      <rf:RfListRow label="Aim smoothing" desc="Steadies small hand shake." wide="true">
        <rf:RfSlider value="0.4" ticks="11" steps="10" readout="true" />
      </rf:RfListRow>
      <rf:RfListRow label="Vibration" desc="Off, menus only, or menus and the match." wide="true">
        <rf:RfSegmented options="Off|UI|All" selected="2" />
      </rf:RfListRow>
      <rf:RfListRow label="Reduce motion" desc="Fades instead of slides. No count-ups.">
        <rf:RfToggle a11y-label="Reduce motion" />
      </rf:RfListRow>
      <rf:RfListRow label="Team markers" desc="Bigger marks, thicker rails." wide="true" class="rf-gal-last">
        <rf:RfSegmented options="Standard|Bold" selected="0" />
      </rf:RfListRow>
    </ui:ScrollView>
    <rf:RfScrollClip />
  </ui:VisualElement>
</ui:VisualElement>
""", utils='<rf:RfButton variant="Tertiary" inline="true" icon="undo" text="Reset tab" /><rf:RfButton variant="Tertiary" inline="true" icon="info" text="About" />')

# 9. Field and choice states, unclipped: a name with a character the fonts can't draw (the field kept
# the rest and says why), TEXT SIZE's own control, the unanswered consent choices (nothing is
# preselected) with CONTINUE disabled until both are answered, and a disabled toggle row.
page("choices", "Fields and choices", f"""
<ui:VisualElement class="rf-gal-row rf-gal-top rf-gal-fill">
  <ui:ScrollView class="{w(8)} rf-gal-scroll" mode="Vertical" horizontal-scroller-visibility="Hidden" vertical-scroller-visibility="Hidden">
    <rf:RfListRow label="Your name" desc="Typed: NOA with a letter in Cyrillic." wide="true">
      <rf:RfField class="rf-grow" value="NOA" hint="Your name" max-length="12" error="Latin or Hebrew only" name-field="true" />
    </rf:RfListRow>
    <rf:RfListRow label="Your name" desc="Focused, with its counter." wide="true">
      <rf:RfField class="rf-grow" value="NOA" hint="Your name" max-length="12" counter="true" focused="true" name-field="true" />
    </rf:RfListRow>
    <rf:RfListRow label="Text size" desc="Larger text on every screen." wide="true">
      <rf:RfSegmented options="Aa|Aa|Aa" size-samples="true" a11y-labels="Default|Large|Largest" selected="0" />
    </rf:RfListRow>
    <rf:RfListRow label="Mic audio" desc="Records what the phone hears." class="rf-gal-last">
      <rf:RfToggle a11y-label="Mic audio" disabled="true" disabled-reason="Only in Cam Mode" />
    </rf:RfListRow>
  </ui:ScrollView>
  <rf:RfScrollClip />
  <ui:VisualElement class="{w(4)} rf-gal-col rf-gal-side">
    {st('<rf:RfButton variant="Primary" text="Continue" disabled="true" disabled-reason="Answer both first" />', "DISABLED UNTIL ANSWERED")}
    {st('<rf:RfSegmented options="Off|UI|All" selected="1" disabled="true" disabled-reason="This phone can&apos;t vibrate" />', "SEGMENTED · DISABLED", "rf-gal-mt")}
    {st('<ui:VisualElement class="rf-plate rf-gal-pad"><rf:RfSlider value="0.6" ticks="11" steps="10" readout="true" disabled="true" disabled-reason="Set by the host" /></ui:VisualElement>', "SLIDER · DISABLED", "rf-gal-mt")}
  </ui:VisualElement>
</ui:VisualElement>
""")

# 10. The consent choices (consent_v2), unanswered: nothing is preselected, and CONTINUE waits for both.
page("consent", "Consent choices", f"""
<ui:VisualElement class="rf-gal-row rf-gal-top">
  <ui:VisualElement class="{w(8)}">
    <rf:RfListRow label="Your face in other phones&apos; clips" desc="Blurred is blurred on every phone in this room." wide="true">
      <rf:RfSegmented options="Show|Blur" icons="face|faceblur" />
    </rf:RfListRow>
    <rf:RfListRow label="Record your view" desc="For your recap. Clips stay on your phone." wide="true" class="rf-gal-last">
      <rf:RfSegmented options="Yes|No" />
    </rf:RfListRow>
  </ui:VisualElement>
  <ui:VisualElement class="{w(4)} rf-gal-col">
    {st('<rf:RfButton variant="Primary" text="Continue" disabled="true" disabled-reason="Answer both first" />', "DISABLED UNTIL ANSWERED")}
  </ui:VisualElement>
</ui:VisualElement>
""")

# 10, 11. Errors: the error card in all five kinds (errors_v2), over two pages; a Hebrew name in a
# title. Cards in a row share one height, so their actions line up.
page("errors", "When something goes wrong", f"""
<ui:VisualElement class="rf-gal-row rf-gal-stretch">
  <rf:RfErrorCard icon="camera" kind="Full screen" title="Camera is off" body="ROOMFIRE can't see your room. Allow the camera in Settings." action="Open settings" />
  <rf:RfErrorCard icon="host" kind="Sheet" title="{MAYA}'s phone left" body="Holding the room for &lt;b&gt;0:38&lt;/b&gt;. Stay in place." action="Leave room" action-kind="Secondary" progress="0.84" />
  <rf:RfErrorCard icon="scanret" kind="Banner" title="Sync slipped" body="Shots may miss. Aim at any synced phone." action="Resync" />
  <rf:RfErrorCard icon="clips" kind="Empty" title="No clips yet" body="Turn on recording in Privacy, then play a match." action="Privacy" action-kind="Secondary" />
</ui:VisualElement>
""", utils="")

page("errors-2", "When something goes wrong", f"""
<ui:VisualElement class="rf-gal-row rf-gal-stretch">
  <rf:RfErrorCard icon="thermal" kind="Toast" title="Phone is hot" body="Effects lowered. Take a break." action="OK" action-kind="Tertiary" />
  <rf:RfErrorCard icon="battery" kind="Toast" title="Battery 12%" body="About 10 min of play left." action="OK" action-kind="Tertiary" />
  <rf:RfErrorCard icon="wifi" kind="Full screen" title="No local network" body="Phones can't find each other. Allow it in Settings." action="Open settings" />
  <rf:RfErrorCard icon="qr" kind="Sheet" title="Can't find the room" body="Join NOA's Wi-Fi, or type the room code." action="Type code" action-kind="Secondary" />
</ui:VisualElement>
""", utils="")

# 12. Dialog on the focus scrim; bright room plates (and a disabled button). LARGE, LARGEST, bright,
# RTL and room are whole-gallery variants in both renderers (and toggles on a device).
page("contrast", "Dialog, bright room", f"""
<ui:VisualElement class="rf-gal-row rf-gal-top">
  <ui:VisualElement class="{w(6)} rf-gal-dialog">
    <rf:RfDialog class="rf-overlay--on" title="Delete this clip?" body="It is only on this phone. You can't get it back." action="Delete clip" />
  </ui:VisualElement>
  <ui:VisualElement class="{w(4)} rf-gal-bright rf-bright">
    <rf:RfSeat player="Dana" status="Synced" rec="true" />
    <rf:RfSeat open="true" locked="true" />
    <rf:RfArPlate player="Yoav" team="Ally" status="Synced" stem="48" />
    <rf:RfButton class="rf-gal-mt" variant="Primary" text="Start match" disabled="true" disabled-reason="Need 1 more player" sub-short="1 more player" sub-one-line="true" />
  </ui:VisualElement>
</ui:VisualElement>
""")

# 13. Join steps: the progress stepper at each step (the 12-segment meter while syncing). A step
# changes colour and mark, never position.
page("join", "Join steps", f"""
<rf:RfProgressStepper class="rf-gal-pstep" step="0" />
<rf:RfProgressStepper class="rf-gal-pstep" step="1" />
<rf:RfProgressStepper class="rf-gal-pstep" step="2" sync="8" />
<rf:RfProgressStepper class="rf-gal-pstep" step="3" />
""")

# Names. Everyday 8 to 12 letter names, the widest Latin ones, Hebrew, Vietnamese stacked capitals,
# Romanian comma-below, in every seat state. The seat puts the name first (the marks move to line 2,
# then the name steps down a size); at DEFAULT a 12-letter name in typical letters shows whole beside a
# SYNCED, HOST, AT BASE or syncing status. Beside the wide NEEDS SYNC and OFFLINE tags, and for a run of
# W, it may still ellipsise (rf-gal-may-clip, captioned): the gate fails any other seat that does.
LONG = ("Konstantinos", "Bartholomews", "שמואליקובסקי", "WWWWWWWWWWWW")
HE = FSI + LONG[2] + PDI
MAY_CLIP = ' class="rf-gal-may-clip"'


def seat_col(rows):
    return '<ui:VisualElement class="rf-gal-seats rf-gal-seatcol">\n' + "\n".join("    " + r for r in rows) + "\n  </ui:VisualElement>"


page("names", "Names in seats", f"""
<ui:VisualElement class="rf-gal-row rf-gal-top">
  {seat_col([
    '<rf:RfSeat player="Jonathan" status="Host" rec="true" you="true" interactive="true" kit="rf-gal-kit--corvin" />',
    '<rf:RfSeat player="Alexander" status="Synced" rec="true" kit="rf-gal-kit--halden" />',
    '<rf:RfSeat player="Christopher" status="Synced" rec="true" face="Blurred" />',
    '<rf:RfSeat player="Gabriella" status="Syncing" sync="7" rec="true" />'])}
  {seat_col([
    '<rf:RfSeat player="Maximilian" status="AtBase" rec="true" kit="rf-gal-kit--bastion" />',
    '<rf:RfSeat player="Konstantinos" status="Synced" rec="true" />',
    '<rf:RfSeat player="אלכסנדרה" status="Synced" rec="true" kit="rf-gal-kit--wasp" />',
    f'<rf:RfSeat player="{LONG[2]}" status="Host" rec="true" />'])}
  {seat_col([
    '<rf:RfSeat player="Nguyễn Thành" status="Synced" rec="true" />',
    '<rf:RfSeat player="Ionuț Ștefan" status="AtBase" rec="true" />',
    '<rf:RfSeat player="Đặng Thị Ấn" status="Synced" face="Blurred" />',
    '<rf:RfSeat player="ÿvonne" status="Synced" rec="true" kit="rf-gal-kit--corvin" />'])}
  <ui:VisualElement class="rf-gal-col rf-gal-grow">
    {st(seat_col([
      f'<rf:RfSeat{MAY_CLIP} player="{LONG[1]}" status="NeedsSync" rec="true" />',
      f'<rf:RfSeat{MAY_CLIP} player="Christopher" status="Reconnecting" rec="true" />',
      f'<rf:RfSeat{MAY_CLIP} player="{LONG[3]}" status="Synced" rec="true" />']), "MAY ELLIPSISE: A WIDE TAG OR TWELVE WS")}
  </ui:VisualElement>
</ui:VisualElement>
""")

page("names-2", "Names on plates and in copy", f"""
<ui:VisualElement class="rf-gal-row rf-gal-top rf-gal-fill">
  <ui:ScrollView class="{w(8)} rf-gal-scroll" mode="Vertical" horizontal-scroller-visibility="Hidden" vertical-scroller-visibility="Hidden">
    <ui:VisualElement class="rf-gal-plates">
      <rf:RfArPlate player="{LONG[1]}" team="Ally" status="NeedsSync" stem="0" />
      <rf:RfArPlate player="{LONG[2]}" team="Enemy" status="AtBase" stem="0" />
      <rf:RfArPlate player="Nguyễn Thành" team="Ally" status="Syncing" sync="5" stem="0" />
      <rf:RfArPlate player="Ionuț Ștefan" team="Enemy" status="Synced" stem="0" />
      <rf:RfArPlate class="rf-gal-mvp" player="{LONG[3]}" team="Enemy" mvp="true" />
    </ui:VisualElement>
    <rf:RfToastHost class="rf-gal-inline" preview-text="{LONG[0]} and 2 others joined" />
    <rf:RfToastHost class="rf-gal-inline rf-gal-mt" preview-text="{HE} joined" />
  </ui:ScrollView>
  <rf:RfScrollClip />
  <ui:ScrollView class="{w(4)} rf-gal-scroll rf-gal-sidecol" mode="Vertical" horizontal-scroller-visibility="Hidden" vertical-scroller-visibility="Hidden">
    <rf:RfErrorCard icon="host" kind="Sheet" title="{{0}}'s phone left" title-name="{LONG[1]}" body="Holding the room for &lt;b&gt;0:38&lt;/b&gt;. Stay in place." action="Leave room" action-kind="Secondary" />
    {st(f'<rf:RfButton variant="Primary" text="Play again" sub="Waiting for {LONG[1]}, {HE}" sub-short="Waiting for 2" sub-one-line="true" />', "SUB-LINE AT THE CAP: ITS SHORT FORM", "rf-gal-mt " + w(3))}
  </ui:ScrollView>
  <rf:RfScrollClip />
</ui:VisualElement>
""")

# 15. Settings > About > Licences: every third-party font and library's full licence, in the app.
page("licences", "Licences", f"""
<ui:VisualElement class="rf-gal-row rf-gal-top rf-gal-fill">
  <rf:RfTabList class="{w(3)}" tabs="Controls:aim|Audio:volume|Accessibility:access|Privacy:privacy|About:info" selected="4" />
  <ui:VisualElement class="{w(9)} rf-plate rf-gal-licences">
    <rf:RfLicences />
  </ui:VisualElement>
</ui:VisualElement>
""")

# 16. Motion: on a device, RfGalleryHost runs a live RfShell in the stage below (push, pop, dialog,
# sheet, toast, bracket snap, seat join); the renderers show the controls at rest.
page("motion", "Motion", f"""
<ui:VisualElement class="rf-gal-row rf-gal-wrap" name="motion-controls">
  <rf:RfButton name="motion-push" variant="Secondary" inline="true" text="Push" />
  <rf:RfButton name="motion-pop" variant="Secondary" inline="true" text="Pop" />
  <rf:RfButton name="motion-dialog" variant="Secondary" inline="true" text="Dialog" />
  <rf:RfButton name="motion-sheet" variant="Secondary" inline="true" text="Sheet" />
  <rf:RfButton name="motion-toast" variant="Secondary" inline="true" text="Toast" />
  <rf:RfButton name="motion-snap" variant="Secondary" inline="true" text="Snap" />
  <rf:RfButton name="motion-join" variant="Secondary" inline="true" text="Join" />
</ui:VisualElement>
<ui:VisualElement name="motion-stage" class="rf-gal-stage">
  <rf:RfSeat name="motion-seat" class="rf-gal-stage__seat" player="Noa" status="Synced" you="true" interactive="true" />
</ui:VisualElement>
""")


def icons_page():
    glyphs = rfline.load_icons()
    cells = "\n".join(
        f'  <ui:VisualElement class="rf-gal-glyph"><rf:RfIcon icon="{n}" size="48" />'
        f'<ui:Label class="rf-t-body rf-gal-glyph__name rf-gal-ref" text="{n}" /></ui:VisualElement>'
        for n in sorted(glyphs))
    ramp = "\n".join(f'  <rf:RfIcon class="rf-gal-ramp" icon="settings" size="{s}" />' for s in rfline.SIZES)
    marks = ('  <rf:RfIcon class="rf-gal-ramp rf-mark rf-mark--ally" icon="ally" size="0" />\n'
             '  <rf:RfIcon class="rf-gal-ramp rf-mark rf-mark--enemy" icon="enemy" size="0" />\n'
             '  <ui:VisualElement class="rf-v2 rf-markers--bold rf-row">\n'
             '    <rf:RfIcon class="rf-gal-ramp rf-mark rf-mark--ally" icon="ally" size="0" />\n'
             '    <rf:RfIcon class="rf-gal-ramp rf-mark rf-mark--enemy" icon="enemy" size="0" />\n'
             '  </ui:VisualElement>\n'
             '  <rf:RfIcon class="rf-gal-ramp rf-recdot" icon="rec" size="0" />\n'
             '  <rf:RfIcon class="rf-gal-ramp" icon="crown" size="64" keyline="2.4" />')
    page("icons", f"RF Line v2 · {len(glyphs)} glyphs", f"""
<ui:VisualElement class="rf-gal-glyphs">
{cells}
</ui:VisualElement>
<ui:VisualElement class="rf-gal-row rf-gal-ramps">
{ramp}
{marks}
</ui:VisualElement>
""")


def build():
    icons_page()
    total = len(PAGES)
    out = [
        '<ui:UXML xmlns:ui="UnityEngine.UIElements" xmlns:rf="Roomfire.UI.V2">',
        "    <!-- Generated by tools/ui/make_gallery.py. Do not edit: change the script and rerun it. -->",
        '    <Style src="Tokens.uss" />',
        '    <Style src="Type.uss" />',
        '    <Style src="Components.uss" />',
        '    <Style src="Motion.uss" />',
        '    <Style src="Gallery.uss" />',
        '    <ui:VisualElement name="rf-gallery" class="rf-v2 rf-gal" picking-mode="Ignore">',
    ]
    for k, (name, title, body, utils, cls, overlay, eyebrow) in enumerate(PAGES, 1):
        out.append(f'        <ui:VisualElement name="page-{name}" class="rf-gal-page {cls}">')
        out.append("            " + band(k, total, title, utils, eyebrow))
        out.append('            <ui:VisualElement class="rf-gal-body">')
        for line in body.strip("\n").split("\n"):
            out.append("                " + line)
        out.append("            </ui:VisualElement>")
        for line in overlay.strip("\n").split("\n") if overlay.strip() else []:
            out.append("            " + line)
        out.append("        </ui:VisualElement>")
    out.append("    </ui:VisualElement>")
    out.append("</ui:UXML>")
    return "\n".join(out) + "\n"


LABEL_TEXT = re.compile(r'(<ui:Label\b[^>]*?\btext=")([^"]*)(")')


def _escape(t):
    return (t.replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;").replace('"', "&quot;")
            .replace("\u00a0", "&#160;").replace("\n", "&#10;"))


def typeset(xml):
    """Sets every plain label's copy as the controls set theirs at runtime (UiText.Keep, rfline.keep): a
    middle dot stays with the word before it, a number with its word, the last two short words together."""
    def one(m):
        raw = html.unescape(m.group(2))
        kept = rfline.keep(raw)
        return m.group(0) if kept == raw else m.group(1) + _escape(kept) + m.group(3)
    return LABEL_TEXT.sub(one, xml)


def lint(xml):
    """The copy lint: every plain label in Gallery.uxml is typeset (keep is idempotent on it)."""
    bad = []
    for m in LABEL_TEXT.finditer(xml):
        raw = html.unescape(m.group(2))
        if rfline.keep(raw) != raw:
            bad.append(raw.replace("\u00a0", "_"))
    return bad


# Copy a control typesets at runtime (UiText.Keep): an error card's body, whose line at LARGEST holds about 14
# characters. A no-break unit wider than that is cut inside a word by the text generator (DECISIONS 112), so
# such copy is rewritten, never left to the generator ("Aim at a synced phone." made "a synced phone.", 15).
ECARD_BODY = re.compile(r'<rf:RfErrorCard\b[^>]*?\bbody="([^"]*)"')
ECARD_LINE_CHARS = 14


def units_lint(xml):
    bad = []
    for m in ECARD_BODY.finditer(xml):
        kept = re.sub(r"<[^>]*>", "", rfline.keep(html.unescape(m.group(1))))
        for unit in re.split(r"[ \n]", kept):
            if len(unit) > ECARD_LINE_CHARS:
                bad.append((unit.replace("\u00a0", "_"), kept.replace("\u00a0", "_")))
    return bad


def main():
    text = typeset(build())
    old = open(OUT, encoding="utf-8").read() if os.path.exists(OUT) else None
    if "--check" in sys.argv:
        bad = lint(old or "")
        for b in bad:
            print("copy lint: a line may break badly in " + json_quote(b) + " (rfline.keep sets it; rerun make_gallery.py)")
        for unit, body in units_lint(old or ""):
            print("copy lint: " + json_quote(unit) + f" is one unit of more than {ECARD_LINE_CHARS} characters in the error card body "
                  + json_quote(body) + ": cut inside a word at LARGEST; rewrite the copy")
            bad.append(unit)
        if old != text:
            print("Gallery.uxml is out of date: run python3 tools/ui/make_gallery.py")
            return 1
        if bad:
            return 1
        print("Gallery.uxml up to date; copy typeset")
        return 0
    if old != text:
        with open(OUT, "w", encoding="utf-8", newline="\n") as f:
            f.write(text)
        print("wrote", os.path.relpath(OUT, rfline.REPO))
    print(len(PAGES), "pages")
    return 0


def json_quote(s):
    return '"' + s.replace('"', '\\"') + '"'


if __name__ == "__main__":
    sys.exit(main())
