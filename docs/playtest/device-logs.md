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
- If AR cannot show your room (phone not supported, Google Play Services for AR
  missing, camera access off, or the camera never starting) a message card says
  so. Tap anywhere to close it.

## Performance and light log (no computer needed)

Every build keeps a log of how the game runs and what the AR light estimate
reports, one sample a second for the last 15 minutes.

- Hold **four fingers** on the screen for **1.5 seconds** (F10 in the editor)
  to show it, and again to hide it. During a fight four fingers are play, so
  there the hold only hides the panel; open it from the menu. A panel on the
  left shows the latest second: frames per second, hitches (frames longer
  than 1.5 frame times) and the longest frame, CPU and GPU time in ms, the
  camera's frame rate as configured and as actually delivered, the display's
  refresh rate, the battery and the phone's heat (thermal) state, every light
  value the phone reported (lumens, brightness, colour temperature, main
  light), the level the game picked from them and what it applied to the
  weapon.
- **EXPORT** writes `roomfire-telemetry-<date>-<time>.json` and opens the
  share sheet: AirDrop, Mail or Files on an iPhone; on Android the file is
  also saved in `Download/ROOMFIRE`. **CLEAR** empties the log, **CLOSE**
  hides the panel. **FLASH FULL / FLASH REDUCED** switches Reduce flashing
  (no muzzle light and no glow round the flash) for the check below; it
  stays as set.
- For a light check, play a few minutes in the room, switch a lamp off and
  on, then export. For a performance check, play a full Defend the Room
  wave or a match first.

The file is one JSON object: `"format": "roomfire-telemetry/2"`; header
fields (device, OS, GPU and graphics API, memory, screen and refresh rate,
shading tier and what decided it, render scale and MSAA, the camera
configuration before and after the game picked one, whether the frame rate
follows the camera, the hitch threshold in ms, the thermal scale of this
platform, reduce flashing, which light values the phone's AR reports, the AR
state, and the units); `columns`, the names of the values in each sample; and
`samples`, one array a second, oldest first, with `null` where the phone
reported nothing. Format 2 adds the columns `cameraFpsMeasured` (camera
frames the AR session delivered in that second), `hitches`, `refreshHz`,
`battery` (0-1) and `thermal` (Android 0 none to 6 shutdown, API 29 and
later; iPhone 0 nominal to 3 critical), and keeps the time in seconds with
one decimal however long the session.

## Phase A device check (build #11, internal)

Whoever holds the phone runs this once per platform and sends the exported
telemetry and a screen recording. The narrowest screen first: the 16:9
phones show least of the weapon.

1. **Barrel and muzzle at hip, all six weapons.** Look at the TallowDMR and
   the Bastion12 first: on 16:9 their bore is 15.4 and 16.3 degrees off the
   eye's ray (the gate's floor is 13), and the Bastion's barrel hides most of
   its own muzzle face (about 100 px of the last 15 mm show). The barrel must
   read as a barrel, and the tracer must leave the muzzle along it.
2. **Flash at the muzzle front at hip, and round the front sight when
   aiming**, on all six. Fire single shots and a burst.
3. **Reduce flashing**: switch FLASH REDUCED on the panel, fire a burst: only
   the small burst and flames at the muzzle, no light on the weapon and no
   glow. Switch it back.
4. **Light follows a lamp within about 1 s**: play in the room, switch a lamp
   off and on, export.
5. **Frame rate**: 58 fps or better over 30 s of fire, and a logged 10-minute
   soak (a full Defend the Room wave or a match), then export. In the export,
   compare `cameraFps` with `cameraFpsMeasured` and look at `hitches`,
   `thermal` and `refreshHz` (DECISIONS 105 says what to do when the soak
   fails).
6. **Android only**:
   - the camera configuration switch: three frames after the AR session
     starts the game picks a 60 fps camera configuration where the phone has
     one. The camera feed must not freeze, go black or change its framing
     there; the export header has the configuration before and after.
   - the light level in ARCore's ambient mode (a phone without Environmental
     HDR; the export header says which light values the phone reports): the
     level comes from the pixel intensity / 0.5 (`brightness` / 0.5). Check
     the weapon is neither black nor glowing in a dim room and under a lamp,
     and send the export (`brightness`, `source`, `level` columns).
7. **Drones on the floor**: the contact shadow under Skitters and Breachers
   reads as them standing on the floor, not floating.
8. **HUD on the notch side**: hold the phone with the notch (or camera
   hole) on each side in turn. Nothing of the HUD sits under the notch or
   the home indicator, the crosshair is on the screen's centre, and the
   weapon name and ammo count read on their dark plate over the weapon.
9. **Reload and hands**: reload each long gun with a round in the
   magazine: the gun comes up and turns, the gun hand stays on the grip
   and the other hand goes to the magazine and back, never off the screen.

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
