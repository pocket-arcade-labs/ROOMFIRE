#!/usr/bin/env python3
"""Write Assets/Roomfire/Resources/UI/v2/Gallery.uxml: every v2 component and state, one page per
group, laid out on the 12-column grid (1816 content width on both the 2340x1080 and the 1334x750
panel). Both renderers use it: the PlayMode snapshot test (real UI Toolkit) and
tools/ui/uxml_preview.py (HTML review). Text is in sentence case; the controls capitalise.

  python3 tools/ui/make_gallery.py           write
  python3 tools/ui/make_gallery.py --check   fail if Gallery.uxml is out of date
"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import rfline  # noqa: E402

OUT = os.path.join(rfline.REPO, "Assets", "Roomfire", "Resources", "UI", "v2", "Gallery.uxml")


def w(span):
    """Width class for a span of k columns (154k - 32)."""
    return f"rf-w-{span}"


def band(n, total, title, utils=""):
    return (f'<rf:RfTopBand class="rf-gal-band" nav="Back" eyebrow="Component gallery · {n} of {total}" title="{title}">'
            f"{utils}</rf:RfTopBand>")


PAGES = []


def page(name, title, body, utils="", cls=""):
    PAGES.append((name, title, body, utils, cls))


# 1. Actions: buttons in every state, icon buttons, tags, level badges, notice plate, toast.
page("actions", "Actions", f"""
<ui:VisualElement class="rf-gal-row">
  <rf:RfButton class="{w(4)}" variant="Primary" icon="arrowr" text="Join Noa's room" />
  <rf:RfButton class="{w(3)}" variant="Primary" text="Play again" sub="Waiting for Gal, Yoav" />
  <rf:RfButton class="{w(3)}" variant="Primary" text="Resume" pressed="true" />
  <rf:RfButton class="{w(2)}" variant="Primary" text="Ready" loading="true" />
</ui:VisualElement>
<ui:VisualElement class="rf-gal-row">
  <rf:RfButton class="{w(3)}" variant="Secondary" text="Host a room" />
  <rf:RfButton class="{w(2)}" variant="Secondary" icon="clips" text="Recap" sub="Building 64%" progress="0.64" />
  <rf:RfButton class="{w(3)}" variant="Primary" text="Start" sub="Needs 2 more synced" disabled="true" />
  <rf:RfButton class="{w(2)}" variant="Tertiary" icon="exit" text="Leave room" align-start="true" />
  <rf:RfButton class="{w(2)}" variant="Secondary" icon="save" text="Save" pressed="true" />
</ui:VisualElement>
<ui:VisualElement class="rf-gal-row">
  <rf:RfButton variant="Secondary" inline="true" icon="qr" text="Invite" />
  <rf:RfButton variant="Tertiary" inline="true" icon="edit" text="Trim" />
  <rf:RfButton variant="Tertiary" inline="true" text="Balance" />
  <rf:RfIconButton icon="back" />
  <rf:RfIconButton icon="close" pressed="true" />
  <rf:RfIconButton icon="minus" secondary="true" />
  <rf:RfIconButton icon="plus" secondary="true" disabled="true" />
  <rf:RfIconButton icon="settings" />
  <ui:VisualElement class="rf-gal-paper">
    <rf:RfButton variant="Paper" inline="true" text="Done" />
  </ui:VisualElement>
</ui:VisualElement>
<ui:VisualElement class="rf-gal-row">
  <rf:RfTag variant="Line" text="Host" />
  <rf:RfTag variant="Ok" text="Synced" />
  <rf:RfTag variant="Ok" text="At base" />
  <rf:RfTag variant="Ink" text="MVP" />
  <rf:RfTag variant="Warn" text="Reconnecting" />
  <rf:RfTag variant="Line" text="Needs sync" />
  <rf:RfLevelBadge level="7" />
  <rf:RfLevelBadge level="23" />
</ui:VisualElement>
<ui:VisualElement class="rf-gal-row">
  <rf:RfNoticePlate class="{w(8)}" icon="base" text="Flags sit on your two base rings, 4.2 m apart.&#10;Kits carry over. Gun Game uses its own ladder." />
  <rf:RfToastHost class="{w(4)} rf-gal-inline" preview-text="Dana and 2 others joined" />
</ui:VisualElement>
""", utils='<rf:RfButton variant="Tertiary" inline="true" text="Balance" /><rf:RfButton variant="Secondary" inline="true" icon="qr" text="Invite" />')

# 2. Lobby: team heads, seats in every status, AR plates, the join progress stepper.
page("lobby", "Lobby", f"""
<ui:VisualElement class="rf-gal-row rf-gal-top">
  <ui:VisualElement class="{w(2)}">
    <rf:RfTeamHeader team="Ally" team-name="Alpha" count="3/4" />
    <rf:RfSeat player="Noa" status="Host" rec="true" you="true" />
    <rf:RfSeat player="Itai" status="NeedsSync" rec="true" />
    <rf:RfSeat player="Yoav" status="Syncing" sync="7" rec="true" />
    <rf:RfSeat open="true" />
  </ui:VisualElement>
  <ui:VisualElement class="{w(8)} rf-gal-room">
    <rf:RfArPlate class="rf-gal-at" style="left: 120px; top: 40px;" player="Yoav" team="Ally" status="Synced" stem="64" />
    <rf:RfArPlate class="rf-gal-at" style="left: 640px; top: 96px;" player="Dana" team="Enemy" status="AtBase" stem="96" />
    <rf:RfArPlate class="rf-gal-at" style="left: 330px; top: 300px;" player="Gal" team="Enemy" mvp="true" stem="48" />
    <rf:RfProgressStepper class="rf-gal-at" style="left: 0; top: 465px;" step="2" sync="8" />
  </ui:VisualElement>
  <ui:VisualElement class="{w(2)}">
    <rf:RfTeamHeader team="Enemy" team-name="Bravo" count="3/4" />
    <rf:RfSeat player="Dana" status="Synced" rec="true" />
    <rf:RfSeat player="מאיה" status="AtBase" face="Blurred" rec="true" />
    <rf:RfSeat player="Gal" status="Reconnecting" />
    <rf:RfSeat open="true" />
  </ui:VisualElement>
</ui:VisualElement>
""")

# 3. Modes: mode cards (current, best for, picked, unavailable), steppers with AUTO.
page("modes", "Mode", f"""
<ui:VisualElement class="rf-gal-row rf-gal-top">
  <ui:VisualElement class="rf-gal-wrap rf-gal-modes">
    <rf:RfModeCard icon="tdm" mode="Team&#10;deathmatch" rule="First to 30" current="true" />
    <rf:RfModeCard icon="ffa" mode="Free&#10;for all" rule="First to 10" />
    <rf:RfModeCard icon="dom" mode="Domination" best-for="6" />
    <rf:RfModeCard icon="ctf" mode="Capture&#10;the flag" best-for="6" picked="true" />
    <rf:RfModeCard icon="kc" mode="Kill&#10;confirmed" rule="Collect tags" />
    <rf:RfModeCard icon="snd" mode="Search &amp;&#10;destroy" unavailable="Needs 4 players" />
    <rf:RfModeCard icon="gun" mode="Gun game" rule="Climb 6 guns" />
    <rf:RfModeCard icon="refresh" mode="Party mix" rule="Rotates modes" />
  </ui:VisualElement>
  <ui:VisualElement class="{w(4)} rf-plate rf-gal-detail">
    <ui:Label class="rf-t-title" text="CAPTURE THE FLAG" />
    <ui:Label class="rf-t-body rf-t-body--ink rf-gal-para" text="Bring their flag to your base. Yours must be home to score." />
    <ui:VisualElement class="rf-gal-steppers">
      <rf:RfValueStepper label="Captures" min="1" max="10" value="3" />
      <rf:RfValueStepper label="Time cap" min="120" max="900" step="60" value="480" format="MinutesSeconds" />
      <rf:RfListRow label="Auto" desc="Set by player count" class="rf-gal-last">
        <rf:RfToggle on="true" />
      </rf:RfListRow>
    </ui:VisualElement>
  </ui:VisualElement>
</ui:VisualElement>
""", utils='<ui:Label class="rf-t-eyebrow rf-gal-util" text="ONLY THE HOST CHANGES THIS" />', )

# 4. Armoury: weapon cards (picked, equipped), stat bars, bars and meters, level badges.
page("armoury", "Armoury", f"""
<ui:VisualElement class="rf-gal-row rf-gal-top">
  <ui:VisualElement class="rf-gal-wrap rf-gal-weapons">
    <rf:RfWeaponCard weapon-class="Sidearm" weapon="VK-9 Wasp" picked="true" />
    <rf:RfWeaponCard weapon-class="SMG" weapon="Halden PDW-4" />
    <rf:RfWeaponCard weapon-class="Assault rifle" weapon="Corvin LQ-37" equipped="true" />
    <rf:RfWeaponCard weapon-class="Shotgun" weapon="Bastion 12" />
  </ui:VisualElement>
  <ui:VisualElement class="{w(5)} rf-plate rf-gal-detail">
    <rf:RfStatBar stat="Damage" value="70" delta="+40" delta-dir="Up" fill="0.67" tick="0.29" />
    <rf:RfStatBar stat="Fire rate" value="220" unit="rpm" delta="−480" delta-dir="Down" fill="0.26" tick="0.82" />
    <rf:RfStatBar stat="Magazine" value="10" delta="−20" delta-dir="Down" fill="0.13" tick="0.4" />
    <rf:RfStatBar stat="Reload speed" value="2.6" unit="s" delta="+0.4" delta-dir="Down" fill="0.54" tick="0.64" />
  </ui:VisualElement>
  <ui:VisualElement class="{w(3)} rf-gal-col">
    <ui:VisualElement class="rf-gal-badge">
      <rf:RfLevelBadge level="24" large="true" />
    </ui:VisualElement>
    <ui:Label class="rf-t-eyebrow rf-gal-cap" text="XP TO LEVEL 25" />
    <rf:RfBar value="0.64" />
    <ui:Label class="rf-t-eyebrow rf-gal-cap" text="SYNC" />
    <rf:RfMeter value="8" />
    <ui:VisualElement class="rf-row rf-gal-cap">
      <rf:RfMeter compact="true" value="5" />
      <rf:RfLevelBadge level="7" class="rf-gal-ml" />
    </ui:VisualElement>
  </ui:VisualElement>
</ui:VisualElement>
""")

# 5. Settings: vertical tabs and list rows with every control.
page("settings", "Settings", f"""
<ui:VisualElement class="rf-gal-row rf-gal-top">
  <rf:RfTabList class="{w(3)}" tabs="Controls:aim|Audio:volume|Accessibility:access|Privacy:privacy|About:info" selected="0" />
  <ui:VisualElement class="{w(9)}">
    <rf:RfListRow label="Fire hand" desc="The fire button sits under this thumb.">
      <rf:RfSegmented options="Left|Right" selected="1" />
    </rf:RfListRow>
    <rf:RfListRow label="Aim smoothing" desc="Steadies small hand shake." control-width="520">
      <rf:RfSlider value="0.4" ticks="11" />
    </rf:RfListRow>
    <rf:RfListRow label="Haptics" desc="Fire, hits and taps.">
      <rf:RfToggle on="true" />
    </rf:RfListRow>
    <rf:RfListRow label="Reduce motion" desc="Fades instead of slides. No count-ups.">
      <rf:RfToggle />
    </rf:RfListRow>
    <rf:RfListRow label="Player name" desc="Shown on your seat and plate." control-width="520">
      <rf:RfField class="rf-grow" value="NOA" hint="Your name" />
    </rf:RfListRow>
    <rf:RfListRow label="Text size" desc="Follows your phone; Largest is 1.4x." control-width="460">
      <rf:RfSegmented options="Default|Large|Largest" selected="0" />
    </rf:RfListRow>
  </ui:VisualElement>
</ui:VisualElement>
""", utils='<rf:RfButton variant="Tertiary" inline="true" text="Reset tab" />')

# 6. States: the error card in all five kinds (errors_v2).
page("states", "When something goes wrong", f"""
<ui:VisualElement class="rf-gal-row rf-gal-row--tight">
  <rf:RfErrorCard icon="camera" kind="Full screen" title="Camera is off" body="ROOMFIRE can't see your room. Allow the camera in Settings." action="Open settings" />
  <rf:RfErrorCard icon="host" kind="Sheet" title="Noa's phone left" body="Holding the room for 0:38. Stay in place." action="Leave room" action-kind="Secondary" progress="0.84" />
  <rf:RfErrorCard icon="scanret" kind="Banner · in match" title="Sync slipped" body="Shots may miss. Aim at a synced phone." action="Resync" />
  <rf:RfErrorCard icon="clips" kind="Empty" title="No clips yet" body="Turn on Record your view, then play a match." action="Privacy" action-kind="Secondary" />
</ui:VisualElement>
<ui:VisualElement class="rf-gal-row">
  <rf:RfErrorCard icon="thermal" kind="Toast · 6 s" title="Phone is hot" body="Effects lowered. Take a break soon." action="OK" action-kind="Tertiary" />
  <rf:RfErrorCard icon="battery" kind="Toast · 6 s" title="Battery 12%" body="About 10 min of play left." action="OK" action-kind="Tertiary" />
  <rf:RfErrorCard icon="wifi" kind="Full screen" title="No local network" body="Phones can't find each other. Allow it in Settings." action="Open settings" />
  <rf:RfErrorCard icon="qr" kind="Sheet" title="Can't find the room" body="Join Noa's Wi-Fi, or type the room code." action="Type code" action-kind="Secondary" />
</ui:VisualElement>
""", utils="")

# 7. Dialog on the focus scrim; bright room plates; LARGEST text; a Hebrew name.
page("contrast", "Dialog, bright room, largest text", f"""
<ui:VisualElement class="rf-gal-row rf-gal-top">
  <ui:VisualElement class="{w(6)} rf-gal-dialog">
    <rf:RfDialog title="Delete this clip?" body="It is only on this phone. You can't get it back." action="Delete clip" />
  </ui:VisualElement>
  <ui:VisualElement class="{w(3)} rf-gal-bright rf-v2 rf-bright">
    <rf:RfSeat player="Dana" status="Synced" rec="true" />
    <rf:RfArPlate player="Yoav" team="Ally" status="Synced" stem="0" />
    <rf:RfNoticePlate class="rf-gal-mt" icon="info" text="Plates rise to .92&#10;in a bright room." />
  </ui:VisualElement>
  <ui:VisualElement class="{w(3)} rf-v2 rf-text--xl rf-gal-xl">
    <rf:RfSeat player="Yoav" status="Synced" you="true" />
    <rf:RfTag variant="Ok" text="Synced" />
    <rf:RfButton class="rf-gal-mt" variant="Secondary" text="Change kit" />
  </ui:VisualElement>
</ui:VisualElement>
""")


def icons_page():
    glyphs = rfline.load_icons()
    cells = "\n".join(
        f'  <ui:VisualElement class="rf-gal-glyph"><rf:RfIcon icon="{n}" size="48" /></ui:VisualElement>'
        for n in sorted(glyphs))
    ramp = "\n".join(f'  <rf:RfIcon class="rf-gal-ramp" icon="settings" size="{s}" />' for s in rfline.SIZES)
    marks = ('  <rf:RfIcon class="rf-gal-ramp rf-mark rf-mark--ally" icon="ally" size="0" />\n'
             '  <rf:RfIcon class="rf-gal-ramp rf-mark rf-mark--enemy" icon="enemy" size="0" />\n'
             '  <ui:VisualElement class="rf-v2 rf-markers--bold rf-row">\n'
             '    <rf:RfIcon class="rf-gal-ramp rf-mark rf-mark--ally" icon="ally" size="0" />\n'
             '    <rf:RfIcon class="rf-gal-ramp rf-mark rf-mark--enemy" icon="enemy" size="0" />\n'
             '  </ui:VisualElement>\n'
             '  <rf:RfIcon class="rf-gal-ramp rf-recdot" icon="rec" size="0" />\n'
             '  <rf:RfIcon class="rf-gal-ramp rf-c-accent" icon="crown" size="64" keyline="2.4" />')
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
    for k, (name, title, body, utils, cls) in enumerate(PAGES, 1):
        out.append(f'        <ui:VisualElement name="page-{name}" class="rf-gal-page {cls}">')
        out.append("            " + band(k, total, title, utils))
        out.append('            <ui:VisualElement class="rf-gal-body">')
        for line in body.strip("\n").split("\n"):
            out.append("                " + line)
        out.append("            </ui:VisualElement>")
        out.append("        </ui:VisualElement>")
    out.append("    </ui:VisualElement>")
    out.append("</ui:UXML>")
    return "\n".join(out) + "\n"


def main():
    text = build()
    old = open(OUT, encoding="utf-8").read() if os.path.exists(OUT) else None
    if "--check" in sys.argv:
        if old != text:
            print("Gallery.uxml is out of date: run python3 tools/ui/make_gallery.py")
            return 1
        print("Gallery.uxml up to date")
        return 0
    if old != text:
        with open(OUT, "w", encoding="utf-8", newline="\n") as f:
            f.write(text)
        print("wrote", os.path.relpath(OUT, rfline.REPO))
    print(len(PAGES), "pages")
    return 0


if __name__ == "__main__":
    sys.exit(main())
