# ROOMFIRE — Product & Technical Spec

> Status: v0.1, 2026-12-17. The repository had no spec when work started; this
> document was written from the project brief and is now the source of truth.
> Changes to it are logged in [DECISIONS.md](DECISIONS.md).

## 1. Pitch

ROOMFIRE is a mobile AR first-person shooter for iOS and Android. Friends stand
in the same real room, each holding a phone. The back camera is the world; the
phone is the gun. Everyone sees everyone else through their camera, and shots
are resolved against the real people in the room.

No servers, no accounts: one phone hosts over local Wi-Fi or a hotspot.

## 2. Platforms and quality bar

| Item | Target |
|---|---|
| Engine | Unity 6.3 LTS (6000.3.x), URP |
| AR | AR Foundation 6 (ARKit on iOS, ARCore on Android) |
| Minimum devices | iPhone 12 (A14), Pixel 6 (Tensor G1); iPhone only on iOS, no iPad layout (DECISIONS 93) |
| Languages | English in v1 with every UI string keyed and RTL rules in place; Hebrew in v1.1 (DECISIONS 93) |
| Orientation | Landscape only, either way up (autorotates between landscape left and right; DECISIONS 85) |
| Frame rate | 60 fps target, 30 fps floor |
| Thermal | Stable for a 10-minute match at 60 fps (no throttle to < 30 fps) |
| LAN hit latency | < 80 ms from trigger press on shooter to hit confirm on shooter |
| Players | Up to 8 per match |
| Network | Netcode for GameObjects, Unity Transport, host = server, LAN only |

Engineering rules:

- Code folders under `Assets/Roomfire/Scripts/`: `Core`, `Camera`, `Weapons`,
  `Enemies`, `Multiplayer`, `UI`, `Recording`.
- Tunables live in ScriptableObjects, not in code or scene fields.
- Pooled projectiles, decals, shells, VFX, audio sources and UI rows.
  No per-frame heap allocations in gameplay code (verified with the profiler's
  GC Alloc column on device).
- Rules (damage, scoring, respawn, modes, XP) live in `Roomfire.Core`, an
  assembly with no UnityEngine reference, so they are unit-tested on plain .NET
  in CI and reused unchanged by host and client.

## 3. Milestone 1 — Cam Mode (single player)

The player sees the back camera feed full-screen with a first-person weapon and
hands in the lower right of the frame.

- **Camera:** AR session with the back camera. World tracking on, so the weapon
  stays stable while the player walks.
- **Weapon presentation:** first-person rig (hands + weapon) parented to the AR
  camera. Gyro-driven sway (lag behind rotation, max 4°), walk bob from device
  translation, idle breathing.
- **Firing feel:** procedural recoil (kick back + pitch up + random yaw, spring
  return), muzzle flash (pooled sprite sheet + point light, 1 frame on / 2 off
  for automatics), shell ejection (pooled rigidbody casings, 3 s lifetime),
  camera shake on the overlay only, never on the AR feed.
- **Haptics:** per-shot transient haptic (iOS Core Haptics through a native
  plugin, Android `VibrationEffect`), stronger pulse on reload complete and
  empty click.
- **Audio:** per-weapon sound sets: shot (3+ variations, randomized pitch
  ±4%), tail, mechanical (mag out, mag in, bolt), dry fire. Pooled 2D sources.
- **HUD:** FIRE (right thumb, large), AIM (right, above FIRE), RELOAD (left
  thumb), ammo counter `mag / reserve`, crosshair that blooms with spread,
  record button. See §9 for UI rules.
- **Aim:** AIM toggles a 1.5× digital zoom on the overlay camera, tighter spread,
  weapon moves to centre sight line.
- **Clip recording:** 16:9 landscape capture (the game's own view) of camera
  feed + weapon + HUD-free composite, with an optional 9:16 centre-crop export
  on the share screen (DECISIONS 85), last 15 s ring buffer or manual start/stop, max 60 s, H.264 MP4,
  share via native share sheet. Recording consent: see §8.

## 4. Milestone 2 — PvE "Defend the Room"

- Plane detection (horizontal + vertical). Player scans the room until at least
  one floor plane and two wall planes are found, or 20 s pass.
- **Wall portals:** enemies emerge from portals anchored on detected vertical
  planes (fallback: floating portals at 3 m if no walls). Portal opens with a
  0.75 s telegraph.
- **Enemy types (original designs, drone/robot theme, no gore):**
  1. *Skitter* — small fast ground drone, 40 HP, rushes the player, 10 dmg on contact.
  2. *Warden* — hovering sentry, 120 HP, strafes, fires slow visible projectiles (dodgeable), 15 dmg.
  3. *Breacher* — heavy walker, 400 HP, slow, armored front (50% damage reduction), weak point on back, 35 dmg melee.
- **Waves:** wave N spawns `4 + 2N` enemies; Warden from wave 2, Breacher from
  wave 4; 8 s break between waves; endless with best-wave record.
- **Impact decals:** pooled, projected onto AR planes / enemy meshes, fade after
  8 s, cap 64.
- Player health 100, regen after 4 s without damage at 20 HP/s.

## 5. Milestone 3 — Same-room multiplayer (up to 8)

### 5.1 Join flow
1. Host taps *Host*; the app starts NGO host on the LAN and shows a QR code
   with `roomfire://join?ip=<ip>&port=<port>&code=<6 chars>&v=<protocol>`.
2. Clients scan the QR code with the in-app scanner (camera already running).
3. **Shared origin:** everyone points their phone at the *origin marker*
   (a printed image or the image shown on the host's screen); AR Foundation
   image tracking resolves a common coordinate frame. Re-anchoring is allowed
   at any time from the pause menu.

### 5.2 Sync
- Each client sends its own camera pose (position + rotation, in shared-origin
  space) at 30 Hz, unreliable sequenced; others interpolate with a 100 ms buffer.
- Player avatar = capsule (radius 0.25 m, height from device height + 0.25 m),
  invisible in-game; used for hit tests and spawn zones.

### 5.3 Hit resolution
1. Shooter's device raycasts its crosshair against the remote players' capsules
   (rewound to the shooter's render time, ≤ 150 ms lag compensation).
2. **On-device body confirmation:** the shooter's device runs on-device human
   body segmentation/pose (ARKit body detection / ML Kit pose, depending on
   platform) and checks that a human body overlaps the crosshair. This uses the
   body shape only. **Face recognition is never used.** No images leave the device.
3. Shooter sends `ShotClaim{target, weaponId, distance, bodyConfirmed, tick}`.
4. Host validates (target alive, not spawn-protected, fire rate, ammo, distance
   plausible vs. pose history, line within capsule tolerance) and applies
   damage. Host is authoritative for HP, kills, score.
5. If the body check is unavailable (device lacks support) the host accepts
   capsule-only hits with a tighter capsule (radius 0.2 m).

### 5.4 Modes
| Mode | Teams | Respawn | Win |
|---|---|---|---|
| Team Deathmatch | 2 | yes | first to 30 kills or most at 10:00 |
| Free-for-All | none | yes | first to 15 kills or most at 10:00 |
| Domination | 2 | yes | 3 zones, 1 pt/s per held zone, first to 200 |
| Capture the Flag | 2 | yes | first to 3 captures |
| Kill Confirmed | 2 | yes | kills only count when a dropped tag is collected; first to 30 |
| Search & Destroy | 2 | **no** (per round) | best of 7 rounds; plant/defuse charge |
| Gun Game | none | yes | first to finish the weapon ladder |

### 5.5 Death and respawn
- On death: screen goes greyscale, 3 s kill-cam (killer's name, weapon, distance,
  the killer's last 3 s of pose path drawn in the room), HUD hidden.
- **Walk-back respawn:** the dead player must physically walk to their team's
  base (a 1 m radius zone placed by the host during setup; FFA: any base) and
  hold inside it for **3 s** to respawn.
- No-respawn modes (S&D): dead players go to the spectator lobby (cycle through
  living teammates' feeds as pose views: where they stand and aim, drawn in the
  room, DECISIONS 145) until the round ends.
- **Spawn protection:** 3 s after respawn, or until the player fires,
  whichever comes first. Protected players take no damage.

## 6. Milestone 4 — Progression

- **Loadouts, 6 weapon classes (all original designs):**
  | Class | Example | Dmg | RPM | Mag | Range falloff |
  |---|---|---|---|---|---|
  | Sidearm | *VK-9 "Wasp"* | 28 | 400 semi | 15 | 6–15 m |
  | SMG | *Halden PDW-4* | 22 | 850 | 30 | 4–10 m |
  | Assault rifle | *Corvin LQ-37* | 30 | 700 | 30 | 8–20 m |
  | Shotgun | *Bastion 12* | 13 × 8 pellets | 80 pump | 6 | 2–6 m |
  | Marksman | *Tallow DMR* | 70 | 220 semi | 10 | 15–30 m |
  | LMG | *Morrow WX-29* | 32 | 600 | 75 | 10–20 m |
- **Scoring:** kill 100, assist 50, capture 200 (zone capture, flag capture,
  bomb plant/defuse), kill-confirm tag 50, deny 25.
- **Assist:** dealt ≥ 20 damage to the victim within the 10 s before death and
  is not the killer.
- **K/D** displayed with two decimals; deaths of 0 show kills as K/D.
- **Kill feed:** on the right under MENU (DECISIONS 85), the last 3, 5 s each.
- **Scoreboard + MVP:** end of match, team totals, per-player score/K/D/assists.
  MVP = highest score; ties → most kills → fewest deaths → earliest join.
- **XP/levels:** XP = match score + 500 win bonus + 100 completion bonus.
  Level n needs `1000 + 250·(n−1)` XP to advance; cap 50.
- **Killstreaks** (reset on death, kills only):
  - 3 — *Room Scan*: all enemies shown as outlines for 6 s.
  - 5 — *Overcharge*: +25% damage for 10 s.
  - 7 — *Sentry Drop*: a small turret placed on a detected floor plane, 30 s.

## 7. Art direction

Realistic, grounded military-tech. PBR with worn edges, scratches, grime and
believable scale. Lighting matches the camera feed: AR light estimation (main
light direction, intensity, colour, spherical harmonics), environment probes,
contact shadows on detected planes.

- All weapons are original designs with real-world proportions and working
  mechanics. No real manufacturer names, logos or trademarked silhouettes.
- First-person weapon LOD0 ≤ 15k tris. 2K–4K textures, consistent texel density.
  Rigged hands + weapon, animations: idle, fire, reload, inspect.
- Pipeline: concept and ortho sheets (Higgsfield) → Blender high/low poly, bake,
  LODs, turntable review → Unity import → **on-device review in real room
  lighting**. An asset is not done until that review passes.
- Any AI-generated reference with artifacts (warped text, broken hands,
  impossible mechanics) is rejected.

## 8. Privacy, safety, store

- All camera processing (tracking, body detection, recording) happens on device.
  No camera frames are sent over the network; only poses and game events.
- **Clips and faces:** recordings are not blurred automatically (owner's
  decision, 2026-12-17). The share screen can blur the faces in a video
  before it is shared or saved (off by default; DECISIONS 134). It runs on the
  device and finds faces without recognising anyone. It can miss a face, so
  the app asks the player to check the preview; whoever shares a clip stays
  responsible for it.
- **Recording a match:** the game asks before the first match, with nothing
  chosen in advance, and says that everyone in the room has to agree. Without a
  yes nothing is recorded and there is no recap. The screen shows REC while it
  records, Settings switches it off, and recordings are deleted at the latest
  when the game starts again (DECISIONS 143).
- Privacy policy: `Resources/UI/v2/Legal/Privacy.txt`, shown under Settings >
  Privacy and licences and, word for word, at the address the stores ask for.
- Safety notice before every session: play indoors with friends, clear the
  space, mind obstacles, stairs and windows, do not point phones at strangers.
  Off iPhones it carries Google's line about ARCore.
- Age rating: violence (fantasy/realistic), no blood. Hit feedback uses sparks
  and shield-flicker effects. Target 13+ (App Store; its tiers since 2025
  are 4+, 9+, 13+, 16+, 18+) / PEGI 12 / ESRB T (DECISIONS 93, 107). The
  answers for both stores' forms are in `docs/store/forms.md`.
- Camera permission text (iOS `NSCameraUsageDescription`, Android rationale):
  "ROOMFIRE uses the camera to show your room and the players in it. Everything
  is processed on your phone and never uploaded."

## 9. UI rules

- One type family (Inter, SIL OFL), weights 500/600/700 only.
- 8 pt grid, safe-area aware, thumb zones for the controls. Landscape layout:
  FIRE in the bottom-right corner with AIM above-left of it, RELOAD bottom-left,
  no move stick (you walk the real room; the virtual room of DECISIONS 206 has
  one). Menus use two columns.
- Line icons on a 24 px grid, 2 px stroke, square caps.
- No glow, no gradients, no emoji. Flat fills, 1 px hairlines, high contrast
  over a live camera feed (dark translucent plates at 60% opacity).

UI v2 (DECISIONS 93-97, `docs/design/README.md`) replaces the rules above
screen by screen as screens move to it; until a screen moves, the rules above
apply to it, and the in-match HUD keeps them until the HUD adopts the v2
tokens:

- Saira (four static instances: SemiCondensed 700/800, Medium 500,
  SemiExpanded 800) replaces Inter; Rubik Hebrew 500/700/800 is the fallback
  for player names.
- Panel units on a 1920x1080 reference (match 0.5): no information text under
  32, no touch target under 128, a fluid 12-column grid (32 gutters, columns
  108-140, margins of the safe inset + 32).
- RF Line v2 icons: 24 grid, 3-unit stroke, square caps, miter joins.
- Plates at .86 opacity, .92 in a bright room; hairlines are one device pixel.
- Brand fire #F05A28 only for the screen's single primary action and for
  progress. Ally blue with a solid chevron, enemy yellow with a hollow
  diamond, one palette for every colour-vision type.

## 10. Delivery

- Each milestone ends with a playable device build (TestFlight + Play Internal
  Testing), a CHANGELOG entry, and a play-test checklist run on 2+ real devices.
- One PR per milestone. CI (GameCI) runs EditMode/PlayMode tests and builds.

## 11. Video and sharing (added 2026-12-17, follows Milestone 1)

Builds on the Milestone 1 clip pipeline (§3). One capture path, three outputs.

### 11.1 Auto recap video (end of every match, per player)
- 16:9, 1920×1080, 30 or 60 fps, H.264; HEVC when the device encoder supports it.
  A 9:16, 1080×1920 version is rendered on request from the share screen
  (TikTok and Reels/Stories always get it; DECISIONS 85).
- Structure:
  1. 0.5 s intro card: player name, mode, result.
  2. 15–30 s best moments: streaks, kills, flag captures, final kill. Cuts land
     on beats of the music track.
  3. 1.5 s stats card: kills, K/D, accuracy, MVP badge.
  4. 2 s outro: animated ROOMFIRE icon + logo, slogan, "Play ROOMFIRE"
     (store badges added after launch).
- Share screen afterwards: preview + direct buttons for TikTok, Instagram
  Reels/Stories, WhatsApp, Save to Photos, and the system share sheet.

### 11.2 Creator mode (raw recording for self-editing)
- Optional full-match POV recording, not only highlights: Settings > Keep the
  full match, once matches are recorded.
- HUD toggle: **Full** (the whole screen, in its own shape within 1920×1080) or
  **Clean** (weapon, crosshair, hit FX only; 16:9).
- Audio: game, mic, or both; separate audio tracks where the encoder allows.
- Kill markers written to the file's metadata (MP4 chapter/timed-metadata
  track) and to a JSON sidecar, for fast editing.

### 11.3 Watermark (all exported video, recap and raw)
- ROOMFIRE logo, ~8% of the frame's short side, 70% opacity, inside the safe
  zones of the frame's shape (TikTok/Instagram zones for 9:16); default top-left,
  below the HUD's first line where a video shows the HUD.
- Pro users may move and resize it within the safe zones. Nobody can remove it.

### 11.4 Quality rules
- Encoding must never drop gameplay below 30 fps. During the match only the
  ring buffer of compressed frames and event markers is kept; the recap is
  rendered after the match, with a progress bar.
- Logo and outro assets: vector-clean, designed in Figma/Blender, polished
  motion, never AI-looking.
- Face blur is a switch on the share screen (§8), not applied while recording:
  a second copy is encoded with the faces covered, and the player sees it
  before it is sent.
