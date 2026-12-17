# Play-test checklist — §11 Video & sharing

Run on at least two real devices (one iPhone 12 or newer, one Pixel 6 class),
in a normally lit room. Record device, OS version and build number.

## Recording during play
- [ ] Highlights mode: 10-min match holds ≥ 30 fps (frame-time overlay) and the
      device does not throttle; storage used by the match folder stays small.
- [ ] Creator mode, HUD Full: full match file plays end to end, watermark top-left.
- [ ] Creator mode, HUD Clean: only weapon, crosshair and hit FX visible.
- [ ] Audio Game / Mic / Both: Both gives two audio tracks (check in VLC).
- [ ] `ROOMFIRE_match.markers.json` lists every kill at the right time.

## Recap
- [ ] Results show at match end; WATCH RECAP opens the share screen with a moving
      progress bar, or the finished video.
- [ ] PLAY AGAIN or BACK TO ROOM while the recap is still building: the next
      match records normally (its recap is its own, not the last match's) and
      play does not stutter from encoding.
- [ ] Cam Mode REC while a recap is still building says so and records nothing.
- [ ] Recap is 1080x1920, 19–34 s, intro → highlights → stats → outro.
- [ ] Cuts land on beats; the final kill is included; no frozen frames.
- [ ] Stats card matches the scoreboard (kills, K/D, accuracy, MVP badge).
- [ ] Watermark appears exactly once on every frame (not doubled in creator mode).

## Sharing
- [ ] Preview loops with sound.
- [ ] Buttons for apps that are not installed are hidden; MORE always works.
- [ ] TikTok, Reels, Stories, WhatsApp each open with the video attached.
- [ ] SAVE puts the file in Photos / Movies/ROOMFIRE; SAVE FULL MATCH in creator mode.
- [ ] Cam Mode REC clip also opens the share screen.

## Known issues
- Pausing Defend the Room (MENU) freezes the game, but the match recording runs
  on real time: the recap can include the frozen scene, and moment times count
  the pause. Cam Mode also keeps recording while the pause sheet is open.
  Check on device how it looks before deciding whether recording should pause.
