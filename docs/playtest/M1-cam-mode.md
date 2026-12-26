# Play-test checklist: Milestone 1 (Cam Mode)

Run on at least two real devices, one per platform: iPhone 12 (or the oldest
iPhone available) and Pixel 6 (or a comparable ARCore device). Use a lit room
and a dim room. Record the device, OS version, build number and the result of
each line (pass / fail + note). Attach clips to the milestone PR.

| Device | OS | Build | Tester | Date |
|---|---|---|---|---|
| | | | | |

## Launch and permissions
- [ ] First launch shows the safety notice before anything else. Its button stays off
      until you choose whether matches are recorded; nothing is chosen for you. The
      next launch shows it again with your answer still picked.
- [ ] Android: the notice carries Google's line about ARCore, and its link opens the
      Google Privacy Policy. iPhone: no such line.
- [ ] Settings > Privacy and licences opens with the privacy policy.
- [ ] Camera permission prompt shows the spec text exactly; denying it shows a
      way back to Settings and does not crash.
- [ ] App runs in landscape only: it never turns to portrait, and turning the
      phone over flips it between landscape left and right (DECISIONS 85).
- [ ] On both landscape sides the notch / Dynamic Island / punch-hole camera
      and the home indicator do not cover any control or readout.
- [ ] A swipe up from the bottom edge near FIRE or RELOAD goes to the game
      first (iOS shows the home indicator, a second swipe leaves).

## Camera and tracking
- [ ] Back camera feed fills the screen with no stretching.
- [ ] Walking around the room: no drift on the view model and no stutter.
- [ ] Virtual lighting follows the room: turn a lamp on/off and the weapon's
      shading changes within about 1 s.
- [ ] Weapon reflections pick up the room's colours (environment probes).
- [ ] The weapon reads as dark metal by day and by lamplight, facing a window and away from
      it: its edges and rounded parts catch light. Neither a black cut-out nor grey plastic.

## Weapon feel
- [ ] Idle sway follows phone rotation, max about 4°, settles when still.
- [ ] Recoil kicks up and back and recovers; full-auto climbs and recovers.
- [ ] Muzzle flash visible for one frame per shot, lights the hands.
- [ ] Shells eject to the right, bounce on nothing (no room mesh in M1) and
      disappear after 2.5 s; no hitch after 200 shots (pool reuse).
- [ ] Each shot has a distinct sound with slight pitch variation; dry-fire
      clicks when empty; reload has mag-out / mag-in sounds.
- [ ] A shot is heard with the press, not after it, and nothing crackles, also at the
      end of ten minutes on a warm phone that films. Crackling: note the "Sound:" line of
      the start-up report (DECISIONS 199).
- [ ] Haptics: a sharp tick per shot, a softer one on reload; none when the
      system haptics setting is off (iOS).
- [ ] AIM zooms to 1.5× in about 0.18 s and tightens the crosshair.
- [ ] RELOAD with a full magazine does nothing; with a partial one it refills.

## HUD
- [ ] FIRE works while another finger holds AIM (multi-touch).
- [ ] AIM and the red button answer each touch once, also when the thumb rolls or slides a little.
- [ ] CAM MODE in the virtual room (SOLO IN on the home screen): it opens without the camera, and a clip of it is filmed,
      kept and shared like one of your own room.
- [ ] Ammo counter matches shots fired; low-ammo colour at ≤ 25%.
- [ ] Reload progress bar matches the reload time.
- [ ] Text is Saira only; icons are crisp line icons; no glow, gradients or emoji.

## Clips
- [ ] REC starts recording: indicator turns on, seconds count up.
- [ ] Recording stops automatically at 60 s.
- [ ] On stop the share sheet opens; the clip plays in Photos / Gallery.
- [ ] Android's back button or gesture: during play it opens the pause sheet and closes it again; on the
      share screen it closes that. An accidental swipe from the edge while shooting does neither.
- [ ] Clip is 16:9, 1920×1080 (1280×720 on low-memory devices), 30 fps, with
      game audio in sync (fire a burst and check the flashes against the sound).
- [ ] Watermark is top-left, about 8% of the frame's height, inside the safe
      zone, readable on a white wall and on a dark floor.
- [ ] Colours and brightness match the screen (no green/purple tint, no washed-out or crushed blacks): film a
      lamp and a dark corner and hold the clip beside the screen.
- [ ] The clip shows the room, the weapon and the crosshair, and none of the buttons.
- [ ] Clip is upright (not mirrored or upside down).
- [ ] Sharing to TikTok, Instagram and WhatsApp accepts the file.
- [ ] Backgrounding the app while recording saves what was recorded.
- [ ] Turning the phone over while recording does not flip the screen or the
      clip (the side is held until REC stops); it flips again after.
- [ ] Share screen, VERTICAL 9:16: the 9:16 version is made with a progress
      line, plays upright, keeps the audio in sync and has its own watermark
      top-left inside the TikTok safe zone. TikTok and Reels always get it.
- [ ] Recap: VERTICAL 9:16 re-renders the recap with tall cards; LANDSCAPE
      16:9 goes back to the first file without rendering again.

## Landscape (DECISIONS 85), on one iPhone and one Android phone
- [ ] Both landscape sides: HUD, menus, lobby, origin marker, scan, pause sheet,
      results and share screen fit the screen with nothing cut off or covered.
- [ ] Hip pose: weapon lower right, muzzle towards the centre, not covering the
      crosshair; with hands (item 9) the forearm leaves the frame at the edge.
- [ ] AIM: the sights sit exactly on the crosshair for all six weapons.
- [ ] Gyro sway: tilt and pan the phone on both sides; the weapon lags the
      same way on both, and flipping sides causes no jump or spin.
- [ ] Multiplayer: shots on a player hit on both landscape sides (body mask
      upright on ARKit and on ML Kit), and the shared origin lines up.
- [ ] Origin marker: the square is in the middle of the host's screen; joiners
      line up the same whichever way up the host holds the phone (one or
      two cm can remain, DECISIONS 150).
- [ ] iPad or a foldable's inner screen (if tested): the hip weapon stays on
      screen, moved in towards the centre.

## Performance
- [ ] 60 fps while idle and while firing full-auto (frame-time overlay or
      Xcode / Android GPU Inspector); never below 30.
- [ ] While recording: never below 30 fps.
- [ ] 10 minutes of continuous play: no thermal warning, frame rate holds.
- [ ] No GC spikes in the profiler during firing (zero per-frame allocations).
