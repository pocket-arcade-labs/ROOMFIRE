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
  to show it, and again to hide it. A panel on the left shows the latest
  second: frames per second and the longest frame, CPU and GPU time in ms,
  the camera's frame rate, every light value the phone reported (lumens,
  brightness, colour temperature, main light), the level the game picked
  from them and what it applied to the weapon.
- **EXPORT** writes `roomfire-telemetry-<date>-<time>.json` and opens the
  share sheet: AirDrop, Mail or Files on an iPhone; on Android the file is
  also saved in `Download/ROOMFIRE`. **CLEAR** empties the log, **CLOSE**
  hides the panel.
- For a light check, play a few minutes in the room, switch a lamp off and
  on, then export. For a performance check, play a full Defend the Room
  wave or a match first.

The file is one JSON object: `"format": "roomfire-telemetry/1"`; header
fields (device, OS, GPU and graphics API, memory, screen, shading tier and
what decided it, the camera configuration before and after the game picked
one, whether the frame rate follows the camera, which light values the
phone's AR reports, the AR state, and the units); `columns`, the names of
the values in each sample; and `samples`, one array a second, oldest first,
with `null` where the phone reported nothing.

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
