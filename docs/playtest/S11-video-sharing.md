# Play-test checklist — §11 Video & sharing

Run on at least two real devices (one iPhone 12 or newer, one Pixel 6 class),
in a normally lit room. Record device, OS version and build number.

## Recording during play
- [ ] "Don't record": no REC on the screen, no WATCH RECAP after the match, and the
      app's storage does not grow. "Record": REC stands beside the mode's name from GO
      to the results.
- [ ] Settings > Keep the full match turns creator mode on; screen and sound for it
      appear under it. The phone asks for the microphone as soon as the voice is chosen;
      after a refusal the choice is back at GAME, and a line says what to allow.
- [ ] iPhone, with the voice: the game still plays through the loudspeaker, as loud as
      without it, not through the speaker at the ear.
- [ ] After three matches and a restart of the app its storage is back to where it was.
- [ ] Take a call, or lock the phone for 5 s, in the middle of a match: REC is back within
      a second or two, and the recap and the full match hold what was before and after.
- [ ] Connect earbuds in the middle of a filmed match, and put them away again: shots, hits and
      drones are heard in them, then from the phone, and the recap has its sound to the end.
- [ ] Full match with the voice: clap your hands in the picture at the start and at the end.
      Sound and picture fall together both times.
- [ ] The same on an iPhone: the match is as loud as without the voice, also after earbuds were in, and hits are felt.
- [ ] A phone with under 500 MB free: no REC in a match, and a line says why; under 300 MB no clip in Cam Mode either.
- [ ] A phone that falls below 300 MB in the middle of a match (keep the full match, fill the rest of the phone with
      videos first): REC goes off, a line says why, the match goes on to its results, and the recap holds what was filmed
      until then.
- [ ] Highlights mode: 10-min match holds ≥ 30 fps (frame-time overlay) and the
      device does not throttle; storage used by the match folder stays small.
- [ ] Creator mode, HUD Full: full match file plays end to end and shows the whole screen,
      FIRE and RELOAD included; watermark at the left below REC, clear of every text.
      The recap shows its footage whole too, between black bars.
- [ ] Creator mode, HUD Clean: only weapon, crosshair and hit FX visible.
- [ ] Audio Game / Mic / Both: Both gives two audio tracks (check in VLC).
- [ ] `ROOMFIRE_match.markers.json` lists every kill at the right time.
- [ ] The saved full match opens in Photos and in VLC; VLC lists each kill as a
      chapter, and jumping to one lands a moment before it.

## Recap
- [ ] Results show at match end; WATCH RECAP opens the share screen with a moving
      progress bar, or the finished video.
- [ ] PLAY AGAIN or BACK TO ROOM while the recap is still building: the next
      match records normally (its recap is its own, not the last match's) and
      play does not stutter from encoding.
- [ ] Cam Mode REC while a recap is still building says so and records nothing.
- [ ] Recap is 1920x1080 (16:9), 19–34 s, intro → highlights → stats → outro;
      VERTICAL gives a 1080x1920 version with tall cards.
- [ ] Cuts land on beats; the final kill is included; no frozen frames.
- [ ] Leave the app while the recap or a 9:16 version is being made: it goes on (from the
      start) when you are back.
- [ ] Android: the first second of the recap and of the 9:16 version is there, not black.
- [ ] Stats card matches the scoreboard (kills, K/D, accuracy, MVP badge).
- [ ] Watermark appears exactly once on every frame (not doubled in creator mode).

## Sharing
- [ ] Preview loops with sound.
- [ ] Buttons for apps that are not installed are hidden; MORE always works.
- [ ] TikTok, Reels, Stories, WhatsApp each open with the video attached.
- [ ] SAVE puts the file in Photos / Movies/ROOMFIRE; SAVE FULL MATCH in creator mode.
- [ ] iPhone, Photos not allowed: SAVE says so instead of "Saved", and REELS opens the
      share sheet.
- [ ] Cam Mode REC clip also opens the share screen.
- [ ] VERTICAL on a 60 s clip recorded while the game was busy (below 30 fps):
      sound and picture still match at the end of the 9:16 file.
- [ ] Android, Full HUD: a clip recorded on each landscape side comes out
      upright (Vulkan pre-transform is off, DECISIONS 89).
- [ ] On a 19.5:9 or 20:9 phone the 16:9 file is a centre crop of the
      view: a little of each side is cut (expected). Clips and recaps have no buttons in
      them, except the recap of a full match kept with Full HUD.
- [ ] A clip's 9:16 version and its copy with blurred faces: a shot is heard when it is seen.
- [ ] BLUR FACES on a clip and on a recap, 16:9 and 9:16, with two people
      moving, turning away and coming back: every face stays covered, sound
      and picture match, and nothing is sent before the preview was shown. How
      long does a 60 s clip take?
- [ ] Old clips, their `.pcm` sound files, `_9x16` and `_faces` files are gone
      from the app's cache after the app is restarted.

## Known issues
- The recording runs on while the menu or a code is open. The recap leaves that out (DECISIONS 158);
  the full match shows it as the screen did, and a clip in Cam Mode the room behind it.
