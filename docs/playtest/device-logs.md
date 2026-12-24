# Getting device logs

When ROOMFIRE misbehaves on a phone, the log says why. Every ROOMFIRE line
starts with `[ROOMFIRE]`; errors and exceptions are what matter most.

## First, look at the phone itself

From this build on, a start that goes wrong shows a dark panel with white text
instead of a black screen. It lists the boot stage reached, the AR state, the
camera permission and the first error. Take a screenshot of it and send it.

- The panel hides itself once the game's own screens have been drawn.
- Test builds (from a `[device-build]` push) show the full panel for any
  start-up error. Store builds show a one-line banner at the top instead.
- Hold **three fingers** on the screen for **two seconds** to bring it back
  (or hide it again). This does not work during a fight, where three fingers
  are fire, aim and move; use it from the menu.
- If camera access is off, or the camera sends no picture, a message card says
  so. Tap anywhere to close it.
- If AR does not start at all (Google Play Services for AR missing, no internet
  to check for it, or a phone that cannot run AR), the game goes back to its home
  screen and says so there, with a button that tries again.

## Performance and light log (no computer needed)

Every build keeps a log of how the game runs and what the AR light estimate
reports, one sample a second for the last 15 minutes.

- Hold **four fingers** on the screen for **1.5 seconds** (F10 in the editor)
  to show it, and again to hide it. During a fight four fingers are play, so
  there the hold only hides the panel; open it from the menu. A panel on the
  left shows the latest second: frames per second, hitches (frames longer
  than 1.5 frame times), late frames (longer than 1.2 frame times: a missed
  display slot), the spread of frame times (sd, ms) and the longest frame,
  CPU and GPU time in ms, the
  camera's frame rate as configured and as actually delivered, the display's
  refresh rate, the battery and the phone's heat (thermal) state, every light
  value the phone reported (lumens, brightness, colour temperature, main
  light), the level the game picked from them and what it applied to the
  weapon. After a match, on every phone but the host's, also how long its
  shots waited for the host's word that they hit; the goal is under 80 ms.
- **EXPORT** writes `roomfire-telemetry-<date>-<time>.json` and opens the
  share sheet: AirDrop, Mail or Files on an iPhone; on Android the file is
  also saved in `Download/ROOMFIRE`. **CLEAR** empties the log, **CLOSE**
  hides the panel. **FLASH FULL / FLASH REDUCED** switches Reduce flashing
  (no muzzle light and no glow round the flash, and one steady flash through
  a burst instead of one per shot) for the check below; it stays as set.
- For a light check, play a few minutes in the room, switch a lamp off and
  on, then export. For a performance check, play a full Defend the Room
  wave or a match first.

The file is one JSON object: `"format": "roomfire-telemetry/3"`; header
fields (device, OS, GPU and graphics API, memory, screen and refresh rate,
shading tier and what decided it, render scale and MSAA, the camera
configuration before and after the game picked one, whether the frame rate
follows the camera, the hitch threshold in ms, the thermal scale of this
platform, the wait of the last match's hits for the host's word, reduce flashing, which light values the phone's AR reports, the AR
state, and the units); `columns`, the names of the values in each sample; and
`samples`, one array a second, oldest first, with `null` where the phone
reported nothing. Format 2 adds the columns `cameraFpsMeasured` (camera
frames the AR session delivered in that second), `hitches`, `refreshHz`,
`battery` (0-1) and `thermal` (Android 0 none to 6 shutdown, API 29 and
later; iPhone 0 nominal to 3 critical), and keeps the time in seconds with
one decimal however long the session. Format 3 adds `lateFrames` (frames
longer than the header's `lateMs`, 1.2 frame times) and `frameMsSd` (the
standard deviation of the second's frame times, ms), and counts a camera
image in `cameraFpsMeasured` once, however often the AR session hands it
over.

## Phase A device check (build #11, internal)

Whoever holds the phone runs this once per platform and sends the exported
telemetry and a screen recording. The narrowest screen first: the 16:9
phones show least of the weapon.

Build #11 is for this check only: it carries the three Phase A review
rounds (DECISIONS 105, 108 and 111), and the owner is not asked to install
it. The muzzle gate and the animation check passed on its tree before it
was built. The weapon models are still the old ones; Phase B replaces them.

Build #11 drew every weapon and the hands turned half round about the
vertical (DECISIONS 113): the barrels pointed back at the eye and the flash
started behind the butt. On build #11, items 1, 2 and 10 are
void and are run again on the first build with the turned-back import; in
items 3 and 4 only the flash's timing and size count, not where it sits;
and the parts of items 7 and 9 that look at the weapon (how bright it is,
the plates read over it) are checked again on that build too.

1. **Barrel and muzzle at hip, all six weapons.** Look at the TallowDMR and
   the Bastion12 first: on 16:9 their bore is 16.1 and 16.3 degrees off the
   eye's ray (the gate's floor is 13), and the Bastion's barrel hides most of
   its own muzzle face (about 100 px of the last 15 mm show). The barrel must
   read as a barrel, and the tracer must leave the muzzle along it. The
   TallowDMR's rear sight sits wholly inside the right edge and does not
   flicker against it as the gun sways.
2. **Flash at the muzzle front at hip, and behind the sights when
   aiming**, on all six. Fire single shots and a burst. Aimed, the burst is
   at the muzzle behind the sights: its tongues show round the rear sight's
   sides and top and the sights stay dark in front of it. Nothing bright
   may sit on the rear sight's face, the drum or the back of the receiver;
   if it does, say on which weapon. Aim at a target 5 to 8 m away (a drone,
   or a mark on the wall) and hold a 2 s burst: the target must stay
   readable through the aperture. Fire a few shots while the sights are
   still coming up too: on the frame or two before they cover the muzzle
   the flash can wash out the crosshair (DECISIONS 111); say if it is more
   than a blink.
3. **Reduce flashing**: switch FLASH REDUCED on the panel, fire a 2 s burst
   with an automatic weapon: one steady flash at the muzzle (and behind the
   sights when aiming) that comes on with the first shot and goes off when
   you stop, no flicker with the shots, no light on the weapon and no glow,
   and a tracer at most three times a second. A pump shotgun still flashes
   with every shot. Hit a drone with a burst: the crosshair's hit flash, and
   the red edge flash when you take hits, come back at most three times a
   second. Pause in the middle of a burst: the flash goes off. Switch it
   back.
4. **On a tablet, if there is one** (an iPad or an Android tablet; the build
   installs on them): hip and aimed bursts on the MorrowM60R and the
   HaldenPDW4. The flash must look no bigger than on a phone held as far
   away. Without a tablet, say so in the report: the flash on large screens
   is then checked only in emulation (DECISIONS 108). The export header's
   `flashCap` is the size applied (1 on a phone) and `panelDpi` the density
   it came from; on Android check `panelDpi` against the device's
   published ppi.
5. **Light follows a lamp within about 1 s**: play in the room, switch a lamp
   off and on, export.
6. **Frame rate**: 58 fps or better over 30 s of fire, and a logged 10-minute
   soak (a full Defend the Room wave or a match), then export. In the export,
   compare `cameraFps` with `cameraFpsMeasured` and look at `hitches`,
   `lateFrames`, `frameMsSd`, `thermal` and `refreshHz`. The header's
   `renderScaleChanges` says when the game drew a smaller picture and why
   (DECISIONS 164): none in 10 minutes is a pass at full size; a soak that
   ends at 58 fps with changes passes too, but say which phone, and whether
   the weapon looks soft. `rehearsal` says how long the effects took to be
   made ready when a mode began, and its longest picture (DECISIONS 165): that
   is what the first shot would have cost. Late frames in most seconds, or a spread
   over about 3 ms at a steady 60 fps, is judder. On the Pixel, `refreshHz`
   must read 60 or 120 in play: a 90 Hz panel cannot show 60 fps evenly.
   The game asks for a 60 Hz mode there: `displayModes` lists the panel's
   rates and `displayModeRequest` the one asked for (none when the current
   rate already fits). If `refreshHz` still reads 90, the system refused;
   say so.
7. **Android only**:
   - the camera configuration switch: three frames after the AR session
     starts the game picks a 60 fps camera configuration where the phone has
     one. The camera feed must not freeze, go black or change its framing
     there; the export header has the configuration before and after.
   - the light level in ARCore's ambient mode (a phone without Environmental
     HDR; the export header says which light values the phone reports): the
     level comes from the pixel intensity / 0.5 (`brightness` / 0.5). Check
     the weapon is neither black nor glowing in a dim room and under a lamp,
     and send the export (`brightness`, `source`, `level` columns).
8. **Drones on the floor**: the contact shadow under Skitters and Breachers
   reads as them standing on the floor, not floating.
9. **HUD on the notch side**: hold the phone with the notch (or camera
   hole) on each side in turn. Nothing of the HUD sits under the notch or
   the home indicator, the crosshair is on the screen's centre, and the
   weapon name and ammo count read on their dark plates over the weapon
   and against a white wall.
10. **Reload, inspect and hands**: reload each long gun with a round in the
    magazine: the gun comes up and turns, the gun hand stays on the grip
    and the other hand closes on the magazine (the shotgun's loading port,
    the machine gun's feed tray) and comes back. As the gun goes up and
    comes back down the hands can be under the screen's bottom edge for
    about 0.2 s (DECISIONS 111); a hand that travels away to a side is a
    fault. At no moment does the open end of a sleeve show inside the
    screen: the arms always run off its edge. The TallowDMR's support hand cups the
    magazine from under its floorplate; the CorvinAR7's stays on the new
    magazine until the rifle is back down; the others dip a little while
    the magazine is out. Tap RELOAD with a full magazine: both hands stay
    on the weapon while it turns (the long guns show their right side),
    and no hand lets go.

## Import orientation fix (build #11b, internal)

What was wrong: builds #10 and #11 drew all six weapons, and the hands,
turned half round (180 degrees) about the vertical. The barrel pointed back
at the player, the stock pointed away, and the flash and tracer started
past the stock, where the muzzle should have been. That is the build #10
report "the weapon fires from its back part and you can't see its barrel".

How it was found: by the EditMode tests that run Unity's own model import
against each weapon's rig file (WeaponSocketTests and WeaponRecoilTests).
They had 11 failures in CI on build #11's tree. No preview render could
show it, because every offline tool assumed the same wrong import.

What fixed it: DECISIONS 113. The import turns every model under Art/
back. In CI the 11 failures now pass, and new tests (FPHandsImportTests)
showed that the hands had been turned too and now import the right way
round.

Build #11b carries this fix and is for the device check only; the owner is
not asked to install it. On it, items 1, 2 and 10 of the Phase A check
above are run again, and so are the parts of items 7 and 9 that look at the
weapon.

## iPhone (needs a Mac with Xcode)

Either way works; the first is easiest when you build from Xcode anyway.

**Run from Xcode and read the debug area**

1. Connect the iPhone with a cable and unlock it.
2. Open the exported `Unity-iPhone.xcodeproj`, choose your iPhone as the run
   destination at the top, and press Run (the triangle).
3. Open the debug area: View > Debug Area > Activate Console (Shift-Cmd-C).
4. Reproduce the problem, then select all the text in the console and save it
   to a file (or copy and paste it into a message).

**Console for an installed app (no rebuild)**

1. Connect the iPhone and unlock it.
2. In Xcode: Window > Devices and Simulators, select the iPhone, click
   **Open Console**.
3. Click **Start** (top of the Console window), type `ROOMFIRE` in the search
   field, then launch ROOMFIRE on the phone.
4. Reproduce the problem, select the lines (Cmd-A) and copy them into a text
   file.

Crash reports: in Devices and Simulators, **View Device Logs** lists them; pick
the newest one for ROOMFIRE and export it.

## Android

1. On the phone: Settings > About phone, tap **Build number** seven times to
   enable Developer options, then Settings > System > Developer options >
   turn on **USB debugging**.
2. Install Android platform tools on the computer (they contain `adb`).
3. Connect the phone with a cable and accept the "Allow USB debugging" prompt.
4. Clear old logs, start capturing, then launch ROOMFIRE:

   ```
   adb logcat -c
   adb logcat -s Unity > roomfire-log.txt
   ```

5. Reproduce the problem, press Ctrl-C, and send `roomfire-log.txt`.

`-s Unity` keeps only the game's own lines. If the app closes by itself, also
capture everything for a crash: `adb logcat > roomfire-full.txt`
(the native crash is tagged `CRASH` or `DEBUG`).

## What to send

- The screenshot of the boot panel, if one showed.
- The log file, and the exported telemetry file for anything about frame
  rate, heat or how the weapon looks in your room's light.
- Phone model, system version, and which build (the GitHub run number) you
  installed.
