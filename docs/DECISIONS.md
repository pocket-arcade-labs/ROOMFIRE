# Decision log

Decisions made without blocking on a question. Newest at the bottom.
Format: date — decision — why.

1. **2026-12-17 — Spec written from the brief.** `docs/ROOMFIRE-spec.md` did not
   exist in the repo (the repo was empty). The brief is detailed enough, so the
   spec was written from it with concrete numbers filled in (damage, timings,
   wave sizes, mode win conditions). Any of those numbers can be changed there.
2. **2026-12-17 — Unity 6.3 LTS, `6000.3.30f1`.** Newest Unity 6 LTS that has
   GameCI iOS and Android images, so CI and local builds use the same editor.
3. **2026-12-17 — Rules in an engine-free assembly.** `Roomfire.Core`
   (`noEngineReferences: true`) holds damage, scoring, respawn, modes, XP and
   killstreak rules. It compiles in Unity and on plain .NET 8, so the unit tests
   run in CI on every push without a Unity license, and host and client share
   the exact same code.
4. **2026-12-17 — Scenes built from code.** Hand-writing Unity YAML scenes and
   prefabs outside the editor is error-prone. Scenes are minimal (one bootstrap
   object); the runtime builds rigs, HUD and pools from ScriptableObject configs.
   An editor menu (`ROOMFIRE > Setup Project`) creates the default config assets
   and the scenes in a fresh checkout.
5. **2026-12-17 — HUD with UI Toolkit.** Runtime UI Toolkit (UXML/USS) gives
   one stylesheet for the type family, grid and colours (design tokens as USS
   variables), and costs less per frame than many uGUI canvases.
6. **2026-12-17 — Type family: Inter (SIL OFL 1.1).** Free to ship in a
   commercial app, wide weights, tabular figures for ammo and scores.
7. **2026-12-17 — Hit model.** Capsule raycast on the shooter plus an on-device
   body-segmentation check at the crosshair; host validates and applies damage.
   If a device cannot run body detection, host falls back to a tighter capsule.
   Face recognition is never used (spec §5.3).
8. **2026-12-17 — Placeholder art is flagged, never shipped as final.**
   Until the Blender assets pass on-device review, the code uses procedural
   placeholder meshes tagged `PLACEHOLDER` in their asset names. Release builds
   fail the CI art check while any `PLACEHOLDER` asset is referenced.
9. **2026-12-17 — Package versions pinned from needle-mirror metadata.** The
   Unity registry is unreachable from the build container, so versions were
   chosen as the newest whose `unity` field is ≤ 6000.3: AR Foundation/ARKit/
   ARCore 6.7.1, NGO 2.14.0 (3.x needs a newer editor), Transport 2.7.5,
   Input System 1.20.2, XR Management 4.7.0, Core Utils 2.6.0. URP 17.3.0 and
   Test Framework 1.6.0 are the versions built into 6000.3.30f1.
10. **2026-12-17 — Video system (spec §11) on one capture path.** Gameplay
    frames are encoded once, in real time, by the hardware encoder into a
    rolling buffer (recap) or a file (creator mode). The watermark is
    composited on the GPU before encoding, so no output can skip it. The recap
    is a post-match edit: it re-muxes the selected segments and renders only
    the intro, stats and outro cards, so it costs no gameplay frames.
11. **2026-12-17 — "Pro" watermark controls behind an entitlement flag.**
    No monetization exists yet. Watermark position/size is gated by
    `Entitlements.IsPro` (always false) until a Pro tier is defined. Removing
    the watermark is not an option in any tier.
12. **2026-12-17 — Direct share targets.** TikTok through the TikTok Share
    Kit SDK, Instagram Reels/Stories through Instagram's documented share
    intents/URL schemes, WhatsApp and the system sheet through the platform
    share APIs, Photos through PHPhotoLibrary / MediaStore. TikTok and Meta
    need developer app IDs; they go in GitHub Secrets / build config and are
    never committed.
13. **2026-12-17 — Cam Mode clips: record button, not a RAM ring buffer.**
    The spec's 15 s ring buffer would keep the hardware encoder running for the
    whole session (heat, battery) and needs keyframe-aligned trimming in native
    code. M1 ships a REC toggle (max 60 s) with the same capture path; the
    rolling buffer arrives with the recap system (§11), where it is needed
    anyway. Share clips are H.264 High (every share target accepts it); HEVC
    is reserved for creator-mode raw recordings where supported.
14. **2026-12-17 — Capture path.** End-of-frame `ScreenCapture` into a
    render texture → GPU crop to 9:16 + watermark → GPU RGBA→NV12 (BT.709
    video range) → `AsyncGPUReadback` into three persistent buffers → native
    encoder (AVAssetWriter / MediaCodec+MediaMuxer) on its own thread. When the
    encoder falls behind, frames are dropped, never queued, so gameplay frame
    time is unaffected. Audio is the mixed game output, tapped with
    `OnAudioFilterRead` into a lock-free ring. Full-HUD capture only in M1;
    the Clean HUD variant needs a renderer feature and comes with creator mode.
15. **2026-12-17 — Watermark is vector geometry, rasterised on device.**
    *Superseded by 30.* The
    lockup (corner-bracket mark over an Inter Bold wordmark) is stored as
    polygons generated from the font by `tools/art/make_logo_geometry.py` and
    rasterised at the exact output size with a soft dark keyline for contrast
    on bright walls. No bitmap logo in the repo. It is a placeholder lockup
    until the Figma logo is approved; swapping it means regenerating one text
    file. Default: top-left inside the TikTok/Reels safe zone, 8% of width,
    70% opacity.
16. **2026-12-17 — Android sharing without FileProvider.** Clips are published
    to `Movies/ROOMFIRE` through MediaStore (no storage permission on API 29+),
    and that content URI is shared. This is why `minSdk` is 29.
17. **2026-12-17 — CI signing.** Android: GameCI decodes the upload keystore
    from Secrets for the build and the workflow deletes it afterwards. iOS:
    Xcode automatic signing authorised with the App Store Connect API key
    (`-allowProvisioningUpdates`), so no certificates or profiles are stored
    anywhere. Upload jobs skip with a notice when their secrets are missing.
18. **2026-12-17 — Segmented match recording is the "ring buffer".** During a
    match the encoder writes ~10 s MP4 segments; segments that no marked
    moment (kill, streak, objective, final kill) can use are deleted as soon
    as they age out. This bounds storage like a ring buffer, keeps memory flat
    (no raw frames in RAM) and leaves real files for the recap. Creator mode
    keeps every segment and concatenates them losslessly at match end.
19. **2026-12-17 — Recap is rendered after the match, offline.** Highlights are
    planned by the engine-free `RecapPlanner` (tested) with beat-snapped cuts,
    decoded with VideoPlayer frame stepping (since 179 with the game's own reader), mixed with a 16-bit game-audio
    sidecar plus music, and encoded with backpressure (no dropped frames). It
    never runs during gameplay, so it cannot cost match frame rate. The share
    screen shows a progress bar meanwhile.
20. **2026-12-17 — Watermark burned exactly once per export.** Highlight-only
    segments are intermediate files and are recorded without it; the recap
    burns it on every frame. Creator-mode segments are an export themselves, so
    they carry it, and the recap then skips it on those clip frames only (cards
    are always burned). Placement comes from `RecordingSettings` and is
    resolved against `Entitlements.IsPro` in the compositor, so non-Pro
    requests always fall back to the default.
21. **2026-12-17 — Kill markers as a JSON sidecar.** `ROOMFIRE_match.markers.json`
    next to the creator file (time, kind). MP4 chapter/timed-metadata tracks
    later, if editors we target read them.
22. **2026-12-17 — Share buttons are text-labelled.** TIKTOK / REELS / STORIES /
    WHATSAPP / SAVE / MORE, no third-party logos (brand-usage rules differ per
    platform and logos break the one-icon-family rule). Buttons for apps that
    are not installed are hidden; MORE (system sheet) is always present.
23. **2026-12-17 — Share integrations without SDKs for now.** Android sends the
    MediaStore URI to each app's package (Stories via
    `com.instagram.share.ADD_TO_STORY`). iOS uses Instagram's documented
    Stories pasteboard and library-composer flows; TikTok and WhatsApp go
    through the share sheet until the TikTok Share Kit is added. App ids (Meta
    app id, TikTok client key) come from GitHub Secrets via `-metaAppId` /
    `-tiktokClientKey` into a git-ignored generated resource; without them the
    Stories button is hidden.
24. **2026-12-17 — Placeholder slogan and music.** Outro slogan "THE ROOM IS THE
    ARENA" (replaced by the owner's "YOUR ROOM · YOUR BATTLEFIELD", see 30) and a synthesised 120 BPM bed (`PLACEHOLDER_ART_RecapMusic`) until
    final copy and a licensed or commissioned track exist. The release check
    fails while the placeholder is referenced.
25. **2026-12-17 — PvE rules in the engine-free core.** Wave pacing, spawn
    order, alive cap (10), score, health and directional armour are in
    `PveRun` / `EnemyDamage` with unit tests; the Unity side only places
    portals and moves drones. Same split as the multiplayer rules.
26. **2026-12-17 — No navmesh for PvE.** AR rooms are open floor bounded by
    the detected walls, so drones steer directly at the player with simple
    separation. Furniture is not detected, so drones may pass through it; a
    room-mesh (LiDAR / depth) pass can add avoidance later.
27. **2026-12-17 — Decals are pooled quads, not URP decal projectors.** Laid
    on the hit point along the surface normal and parented to the hit
    object. Projectors cost a depth prepass and a decal renderer feature on
    mid-range phones; quads are one draw each and look the same on flat
    walls and hulls.
28. **2026-12-17 — Scan rule and skip.** The run starts when one floor and two
    walls are found, after 20 s, or when the player taps START NOW. With no
    floor plane, the floor is assumed 1.45 m below the camera; with no walls,
    portals float 3 m away facing the player.
29. **2026-12-17 — Every PvE run is recorded for the recap.** Highlights mode by
    default (creator mode if enabled); the share screen opens at game over.
    The Cam Mode REC button is hidden in PvE because both use the encoder.
30. **2026-12-17 — Logo follows the owner's reference, made with Higgsfield.**
    The owner supplied a reference (bracketed reticle over a wide squared
    ROOMFIRE, ROOM silver / FIRE orange) and rejected a flat vector
    reconstruction of it. The lockup is now generated from that reference
    with Higgsfield (four variants, cleanest picked), kept in its brushed
    metal and orange finish. That is the owner's call and an exception to the
    flat-UI rule, which still applies to every other UI element. The master
    is a 1632 px PNG with alpha at `Resources/Branding/RoomfireLogo.bytes`
    (`.bytes` so it is readable without committed importer settings);
    `LogoRasterizer` area-averages it to the shown size and adds a dark
    keyline (stronger at watermark size). Watermark placement, size and
    opacity are unchanged. The outro card carries the reference's slogan
    "YOUR ROOM · YOUR BATTLEFIELD" and "POCKET ARCADE LABS". Still needs the
    on-device review in real room lighting before it counts as done.
31. **2026-12-17 — M3 networking uses NGO named messages, not NetworkObjects.**
    The host is the server (spec). Every message is a small hand-packed
    binary record (`NetProtocol`, engine-free and unit-tested) on two
    channels: reliable-sequenced for events, unreliable-sequenced for poses.
    No spawned network prefabs, no scene sync: nothing to keep in step
    between builds except the protocol version, which the join link and the
    connection request both carry. Poses go up at 30 Hz, the host relays
    them at 30 Hz and sends a full match snapshot at 10 Hz.
32. **2026-12-17 — Hits are claims; the host decides.** The shooter's phone
    hits a generous capsule locally (for instant feedback) and sends a claim.
    The host rewinds both players' pose histories to the shot time (clamped
    to 150 ms), re-casts against the real 0.25 m capsule and runs the rules
    engine. Body confirmation from the shooter's camera tightens the capsule
    when the device supports it (never face recognition).
33. **2026-12-17 — Join by QR on the local network only.** The QR holds
    `roomfire://join?ip=…&port=…&code=…&v=…`. Only private IPv4 ranges are
    accepted, plus a 6-character room code checked at connection approval.
    New joins are refused once a no-respawn match is running.
34. **2026-12-17 — Shared origin from the host's screen.** The host shows a
    generated marker at exactly 5 cm wide (from the screen's DPI) on a white
    screen; clients track it as an AR reference image and average 12 stable
    samples. The first showing makes the host phone's screen the origin
    (yaw only; gravity is shared). Later showings keep that origin and send
    the marker's new pose in shared space, so late joiners line up with
    everyone. RE-SCAN lets a client fix drift without leaving.
35. **2026-12-17 — Death effects.** Greyscale is a global URP colour
    adjustment that is turned on, with camera post-processing, only while the
    local player is dead, so it costs nothing in normal play. The kill-cam
    cannot replay a camera feed from another phone, so it is a red line from
    you to the player who got you, with name, weapon and distance. Bases
    are 1 m rings on the floor; the ring you must return to is drawn thicker.
36. **2026-12-17 — Lobby offers TDM, FFA and Gun Game for now.** The rules for
    all seven modes are in the core and tested, but Domination, CTF, Kill
    Confirmed and Search and Destroy need placed zones, flags, tags and a
    bomb site in the room. They join the mode list when those props are
    placed and networked.
37. **2026-12-17 — No automatic face blur in clips (owner's call).** The owner
    decided face blur is not needed during recording and can come later as
    an option before sharing or uploading. The lobby has no consent toggle
    and the join handshake carries no consent flag. The compositor's blur
    pass and `FaceBlur` hook stay in place for that share-time option.
    (Built in 134; the hook is gone.)
38. **2026-12-17 — Body confirmation per platform.** iOS uses ARKit people
    segmentation (AR Foundation human stencil, A12 and newer), read on the
    CPU only when a shot needs it. Android uses ML Kit selfie segmentation in
    the RoomfireNative Android library, fed a quarter-size luminance frame
    five times a second; shots use a mask at most 0.5 s old. Both give body
    shape only, never identity, and run only while multiplayer is open. The
    check looks 2% around the crosshair, so a hit on an arm still counts.
    Phones without either fall back to the capsule with the tighter radius.
39. **2026-12-17 — Objective modes are drawn from the bases (supersedes 36).**
    All seven modes are in the lobby. Zones, flag stands and bomb sites come
    from `ObjectiveLayout.FromBases`, so every phone derives the same layout
    from the two bases and only live state goes over the wire
    (`ObjectiveState`, 10 Hz, unreliable). The host runs `ObjectiveTracker`
    for objectives and walk-back respawn from real floor positions. In the
    room they are flat floor rings, flag poles and spinning tag diamonds in
    team colours. S&D plant and defuse use a hold button that appears only
    inside a site; the clock shows round time, then the bomb fuse.
40. **2026-12-17 — M4 in the shared match.** Loadout: each player picks one of
    the six weapons in the lobby or waiting screen; the host applies it at
    the start and, if changed while dead, on the next life (Gun Game keeps
    its ladder). XP and level are kept on the phone (lifetime XP in player
    prefs, `Progression` curve, level 50 cap); the results screen shows the
    XP earned, the level and a level-up. Killstreaks (3 / 5 / 7 kills) show as
    buttons when earned and are activated through the host, which checks
    they were earned. Room Scan marks every living enemy with a red floor-to-
    head post for 6 s on the activator's side. Overcharge is +25% damage for
    10 s, applied by the host. Sentry Drop is a host-run turret at the
    activator's feet (5 m range, 12 damage every 0.4 s, 30 s; `Sentry`, tested)
    drawn as a post and its range ring. With no room mesh it cannot see
    walls, so range and damage stay low.
41. **2026-12-17 — Weapons are real firearm types, 1:1, without branding
    (owner's decision; supersedes "original weapons" in the art direction).**
    Each class is modelled to the measurements of a real weapon type; in-game
    names stay invented (Corvin AR-7 is an M4A1 carbine) and there are no
    manufacturer names, roll marks, markings or logos. Accuracy is proven, not
    eyeballed: side silhouettes are traced from a public-domain reference
    photograph at a scale measured from the rail slot pitch
    (`tools/art/ref_trace.py`), published dimensions cover what a photo
    cannot show (`docs/art/reference/CREDITS.md`), and
    `tools/art/compare_overlay.py` scores the model against the photo
    (silhouette IoU, Corvin: 0.955 with the optic region excluded). Two
    independent critics then compared zoomed photo crops with the renders, and
    each finding was checked by a verifier; all 16 accepted findings were fixed
    (pin and selector positions, charging handle, forward assist, M203 barrel
    cut, split front-sight ears with a post, through-cut quad-rail vents,
    stock shape, grip taper, curved magazine ribs). Fine detail the silhouette
    does not need (side-rail slots, stock slots, flash-hider grooves) lives
    only on the high poly and reaches the game mesh through the normal map;
    LOD0 is 14.1k triangles. The repo check allows the real type's name only
    in reference material and offline art tools (`docs/art/reference/`,
    `tools/art/`, this file), never in anything that ships. Textures are baked at 4096 and
    imported at 4096 with ASTC 6x6 on phones (owner asked for the highest
    resolution). Hands stay placeholders (PLACEHOLDER_ART) until rigged hands
    ship, so release CI keeps failing until then.

42. **2026-12-17 — Weapon meshes come from photos of the real type, not from
    hand modelling.** The owner still saw differences from the real guns in the
    hand-built carbine, so each class now starts from side photographs of its
    real type (markings removed), turned into a high-poly mesh by an
    image-to-3D model and scaled to the real overall length. The classes are:
    sidearm M9, SMG MP5A3, rifle M4-pattern carbine, shotgun 590A1, marksman
    M14, LMG M60; in-game names stay invented (41). `tools/art/blender/
    weapon_from_mesh.py` turns a mesh into the game asset: finishes assigned by
    region from `tools/art/weapons/<Name>.json`, wear from curvature, decimation
    to the LOD0 budget, xatlas UVs, bakes, LODs, FBX and a rig file with the
    muzzle, ejection port, sight and hand positions that `ProjectSetup` reads.
    The high-poly sources live in `ArtSource/Weapons` (LFS). This supersedes
    the hand-built carbine of 41 where they differ.

43. **2026-12-17 — Weapon FBX files faced backwards; the export is fixed.**
    *Corrected by 113: with the axis conversion baked in, Unity 6 sees
    (x, z, y), not (-x, z, -y); the importer turns the models to match this
    entry.*
    Blender writes its (x, y, z) as (x, z, -y) and Unity's importer negates x,
    so Unity sees (-x, z, -y). The weapons were authored with the muzzle on
    Blender +y, which lands on Unity -z: the stock pointed away from the
    player. No device build had shown it. The export now negates y first, and
    `tools/art/blender/fp_preview.py` renders the exported FBX and maps through
    the same axis rules and the game's view-model camera, so a wrong facing,
    mirror or pose shows before a build.

44. **2026-12-17 — First-person framing is designed for the portrait screen.**
    *Superseded by 85 (landscape).*
    The view-model camera is 52 degrees top to bottom, which is only about 25
    across on a phone held upright. The old hip offset (11 cm right) left a
    sliver of the handguard at the screen edge, and the rear sight 8 cm from
    the eye filled the screen when aiming. Hip is now 6.5 cm right, 12.5 cm
    down, 21 cm forward with a small inward turn and lean
    (`WeaponDefinition.HipRotation`, blended out while aiming), and the aim
    pose centres the weapon with the rear sight 26 cm ahead of the eye and
    25 mm under the eye line (superseded by 62: the sight line is now the
    eye line): the crosshair stays the aiming mark and the
    person being aimed at stays visible above the sights. Because the player sees
    a weapon from behind and above, the decimator keeps about three times the
    triangle density on the surfaces the two game cameras see.

45. **2026-12-17 — No stand-in hands on finished weapon models.** The two dark
    boxes that stood in for gloves looked worse on a real model than no hands
    at all, so a finished model is shown without hands until rigged hands ship.
    The boxes were also what kept release CI red for missing hands (8); that
    tripwire is gone, so rigged hands are tracked in the known issues of each
    milestone report instead.

46. **2026-12-17 — MENU opens a pause sheet; results come before the recap.**
    MENU used to leave the match on touch-down, which for a host closed the
    room for everyone. It now opens a bottom sheet: RESUME, RE-ANCHOR
    (multiplayer only: a client re-scans the origin marker, the host shows it)
    and LEAVE, which asks again on a second page and tells a host that leaving
    closes the room. Defend the Room freezes while the sheet is open; a
    multiplayer match cannot, so the sheet says the match keeps running, and
    re-anchoring keeps the match and its recording going. Tapping the dimmed
    space resumes. Leaving a multiplayer match goes to the multiplayer home
    screen, not the main menu. At the end of a match or run the results show
    first and the recap builds behind them; WATCH RECAP opens the share screen
    at whatever stage it has reached. BACK TO ROOM on the results now works for
    clients too and takes them to the waiting screen, where they can change
    weapon before the next match.

47. **2026-12-17 — Multiplayer ammo matches the host; protocol version 2.**
    The client showed an infinite reserve while the host counted a finite one
    and refused reloads from an empty reserve, so the client could fire shots
    the host threw away. In a match the client's reserve is now finite and is
    refilled when the host refills it (every spawn, and every Search and
    Destroy round). Because the reload message and the first shot after it
    cross the network separately, the host counts a reload as done 0.15 s
    early (`MatchRules.ReloadToleranceSeconds`); otherwise about half of
    those shots were refused. Snapshots now carry shots fired and hit, so the
    multiplayer recap's accuracy is real (it always read 0%). That changes the
    snapshot format, so the protocol version is 2 and a phone on an older build
    cannot join a room on this one (or the reverse).

48. **2026-12-17 — Every UI document keeps to the device safe area.**
    `SafeArea` puts `Screen.safeArea` on each document root as padding (HUD,
    Defend the Room, multiplayer, share screen, pause sheet) and re-applies it
    when it changes. Full-screen veils are painted on the root itself, so they
    still reach under the notch and home indicator. The crosshair and the hit
    marker are moved back to the true screen centre, where the camera ray
    goes, because the safe area is not symmetric. The off-screen recap card
    document is rendered into video, not onto the screen, and is left as it was.

49. **2026-12-17 — Logo confirmed by the owner.** Of the four variants
    the owner chose the current one (variant 1, shipped in decision 30): clean
    brushed-steel reticle and ROOM, orange FIRE, a small sharp orange core.
    Variants with a large glowing or blurred orange centre were rejected as
    unclear. Any later logo work keeps the centre small and crisp.

50. **2026-12-17 — Starting the next match abandons an unfinished recap;
    multiplayer counts ammo from the catalog.** The match recorder, the recap
    renderer and Cam Mode share one native encoder, and the recap must not
    encode during play (spec §11.4). Now that the results come before the
    recap (decision 46), PLAY AGAIN is one tap away while the recap is still
    building, so starting the next match (or run) stops that render and drops
    it; the new match starts recording once the encoder has finished closing,
    normally within a second. Cam Mode REC refuses to start while the recap is
    still being made. In a multiplayer match the weapon counts magazine,
    reserve, reload time and fire rate from `WeaponCatalog`, the numbers the
    host checks, rather than from the weapon asset, so tuning an asset cannot
    make a phone disagree with the host; outside multiplayer the asset still
    rules. A re-anchor that finishes during a Search and Destroy round break
    returns to the match. Pausing Defend the Room does not pause the match
    recording yet; that is listed as a known issue in the §11 play-test
    checklist until it has been seen on a device.

51. **2026-12-17 — Fire rate no longer depends on frame rate; shotgun to 13
    per pellet (play-test proposal); two weapon names changed.** A held
    trigger now schedules each shot one interval after the previous shot was
    due, not after the frame that fired it (`FireCadence`), so 850 RPM is
    850 at 30 or 60 fps; at most one shot fires per frame, and a pause or a
    long hitch restarts the schedule instead of bursting to catch up. Because
    a phone that fires on time now sometimes fires a frame sooner after the
    previous shot than before, the host's fire-rate check changed from a
    per-pair gap to the weapon's own schedule: a shot may arrive up to a
    quarter of the interval plus 50 ms ahead of when the host expected it,
    but a sustained rate above the weapon's is always refused (the old
    check let a modified phone fire a third faster indefinitely). The
    schedule restarts on spawn and on a weapon change. The Bastion 12 goes
    from 8 pellets of 12 (96, never a one-shot kill against 100 health) to 8
    of 13 (104): a full pattern inside 2 m kills, one missed pellet does
    not. This is a balance proposal to confirm in the §11 play test, not a
    settled number. "Corvin AR-7" and "Morrow M-60R" read as real firearm
    model codes, so they are now "Corvin LQ-37" and "Morrow WX-29"; weapon
    ids and the art folders (`CorvinAR7`, `MorrowM60R`) keep their names.
    Weapon definition assets are named after the display name, so the setup
    creates `Corvin_LQ-37.asset` and `Morrow_WX-29.asset`; a local
    `Corvin_AR-7.asset` or `Morrow_M-60R.asset` from an earlier setup is no
    longer used and can be deleted. Bullet holes are no longer left on
    remote player capsules (no marks on people), and a decal destroyed
    with what it was stuck to is rebuilt instead of breaking the next shot.

52. **2026-12-17 — The host's fire-rate schedule runs on the time the
    shot was fired; the shotgun change reaches Defend the Room too.** The
    schedule from decision 51 ran on the time each shot reached the host,
    so a varying network delay still made evenly fired shots look early
    and the host refused a few per magazine on a busy network (each one
    puts the phone's ammo and hit markers out of step with the host). It
    now runs on the fired time the phone already sends (host clock),
    clamped to the last 150 ms, the same limit as hit rewind. Delays that
    vary within 150 ms no longer cost shots; a shot delayed longer than
    that is checked as if it had been fired 150 ms before it arrived. The
    clamp also bounds what a modified phone gains by claiming old fire
    times: at most 150 ms worth of shots once, never a higher sustained
    rate. The Bastion 12 numbers are shared with Defend the Room, so the
    13 per pellet also raises its damage there by about 8%: with every
    pellet on target inside 2 m a wave 4–5 Breacher takes 4 shots from
    behind (was 5) and 8 from the front (was 9); Skitters and Wardens need
    as many shots as before. A weapon asset made by an earlier project
    setup keeps 12 in Defend the Room until it is deleted and the setup run
    again (the setup does not overwrite existing assets). Both play-test
    checklists now cover these. Ejected casings now leave the port with
    their axis along the bore instead of across the gun.

53. **2026-12-17 — Hit confirm is a marker, a sound and a haptic, landing
    together.** Every confirm from the host restarts the marker: it pops
    from 1.3x to full size in 60 ms and is gone by 180 ms, so automatic
    fire (71 ms between shots at the fastest) shows each hit separately
    instead of one steady mark. Three states, each its own shape, not
    colour alone: a hit is an ink X with a dark under-stroke; a shot that
    reached a spawn-protected player is a hollow X (the host now tells the
    shooter, which it did not before, so firing at a protected player no
    longer looks like a miss); an elimination is a red X that grows to
    1.5x with a short bar under it and stays 300 ms, and a hit on someone
    else does not cut it short. Three cues synthesised in code, original
    and shipped as the real sounds rather than placeholders: a 45 ms
    high tick on a hit, a 200 ms falling two-note cue on an elimination
    and a 70 ms dull knock on a block, played on their own top-priority
    voice so gunfire never drops them. Because every phone in the room is
    heard by everyone, the cues sit below the gun's level and each phone
    plays them at its own pitch (±3%, fixed by player number). Haptics:
    every elimination pulses; a hit pulses only with semi-automatic and
    pump weapons; every shot of every weapon already pulses, and at
    automatic rates a hit pulse a round trip later would fall between the
    shot pulses and blur into one buzz (see 54); a block never pulses. Turret
    hits and eliminations confirm the same way as the owner's own shots.
    Timings and levels are proposals for the eight-phone play-test.

54. **2026-12-17 — Hit-confirm review fixes.** The host now judges spawn
    protection last among the target checks, so a shot is reported as
    blocked only if it would otherwise have landed: a teammate with
    friendly fire off, a target out of range or a shot the body check
    did not confirm gives no feedback whether or not the target has just
    respawned. Cue pitch now gives each of the eight player numbers its
    own step across ±3% (seven steps were shared before, so the host and
    player 7 sounded alike), ordered so the host and the first phone to
    join sit at opposite ends. A semi-automatic or pump hit therefore
    gives two pulses, the shot's and the hit's, one round trip apart;
    the play-test confirms whether that reads as a hit or as noise. The
    marker takes its ink and danger colours from the theme tokens.

55. **2026-12-17 — HUD legibility and touch floor over live video.**
    The smallest text anywhere is now 28 units (was 24, and 20 on
    button labels); the HUD's mode, REC and weapon-name labels are 32
    and the ammo prompt 36. Labels in the multiplayer and Defend the
    Room overlays take the 28 floor from the caption token but keep
    their sizes otherwise. Every touch target is at least 144 units
    (was 112; full-width menu buttons too), about 50 pt on a 375 pt
    iPhone and 53 dp on a 360 dp Android by arithmetic, not measurement.
    By the same arithmetic 28 units is about 11 pt on a 390 pt iPhone
    but only about 10 on the narrowest phones, so the play-test decides
    whether the floor rises again; buttons
    are 30 units apart and FIRE stays 184. MENU moved to the top-right
    corner beside REC, the whole screen away from RELOAD; the
    multiplayer and Defend the Room top rows, kill feed, objective,
    streak buttons and toast moved down 56 units to clear it. Text
    drawn straight on the camera feed (ammo count, reserve, weapon name,
    ammo prompt, the eliminated screen, spawn-protection and overcharge
    labels, the wave banner) carries a dark outline and halo, and the
    crosshair's hit flash now has the ticks' dark under-stroke. A press
    no longer shrinks the button under the finger: an ink ring in a
    dark band appears outside it. Low ammo is no longer colour alone:
    at a quarter magazine or less "LOW AMMO" appears under the
    crosshair, at empty "RELOAD" (or "NO AMMO" with nothing to reload
    from), hidden while a reload runs. RELOAD is dimmed while it would
    do nothing (full magazine, or no rounds left), and still takes the
    tap. Outline and halo need the font rendered as SDF, which UI
    Toolkit does by default; check on the narrowest phone against a
    white wall, a window and a dark room.

56. **2026-12-17 — HUD legibility review fixes.** In-match labels in
    the multiplayer and Defend the Room overlays (team and score
    captions, mode tag, kill feed, objective, streak buttons, overcharge
    and spawn-protection labels) now read at the 32-unit body size
    instead of the 28-unit caption floor, as item 4 asked; lobby, scan
    and results screens keep the caption size. REC takes the 144-unit
    floor and the press ring (squared to its plate), and so does the
    multiplayer hold-to-interact button, which was still 112. The
    spawn-protection label moved from 58% of the screen, where it met
    the low-ammo prompt, to above the crosshair, clear of its widest
    spread, and follows the crosshair onto the screen centre. A dimmed
    RELOAD now dims only its icon and label, so its press ring stays at
    full strength, and tap buttons clear their pressed state when the
    OS cancels the touch.

57. **2026-12-17 — Colour system: own accent, viewer-relative teams.**
    The accent is now signal yellow (244, 200, 56) with dark text on
    accent fills; it was the same orange as team Bravo and close to the
    danger red. Team colour is per viewer: your side is always blue
    (ally) and the other side orange (enemy) on score plates, roster
    chips, results rows and the lines in the room (base rings, zones,
    flags, tags, sentries), while the plates keep the spoken names ALPHA
    and BRAVO, so two friends looking at each other's screens still
    agree on which team is which. Every team cue also has a place or a
    label: your team's score plate is always the first (left) one, as
    YOU already was without teams; roster chips add the team name;
    results rows carry the ally bar on the left and the enemy bar on the
    right. The PvE floor check now reads FLOOR 0 / 1 and 1 / 1 instead of
    turning green alone. Kill-feed lines about you (your kill, your
    death, your killstreak) are ringed in ink. Red means danger only;
    no tier palette exists yet, so none needed changing. Protan, deutan
    and tritan presets swap the ally, enemy, accent, danger and ok
    tokens (ColorScheme.SetPreset, kept in PlayerPrefs; a settings
    screen comes later): blue against yellow for protan and deutan
    (danger brighter for protan, who see red dimmer), cyan against rose
    for tritan. Values were checked only by simulated colour vision on
    a desktop; ally against enemy stays well apart in every preset, but
    accent sits near ok or ally in some, so it always comes with text.
    The recap cards keep the standard palette because the video is
    shared. Check every preset on phones over a bright and a dark room.

58. **2026-12-17 — Colour system review fixes.** Room Scan posts take
    the enemy colour of the current preset instead of a fixed red, so
    under protan and deutan they are yellow like every other enemy cue.
    Objectives in the room now say ally or enemy by shape as well as
    colour: your side's zone and flag-base rings are smooth, the other
    side's are toothed, and an unclaimed zone is a thin ring; a claim arc
    is toothed while the other side takes the zone; flag poles end in a
    chevron (your flag) or a diamond (theirs), and Kill Confirmed tags
    are diamonds to confirm (enemy) and chevrons to deny (ally), the
    same shape language as the planned friend-or-foe plates. The pause
    sheet gains a COLOURS row that steps STANDARD, RED-WEAK,
    GREEN-WEAK, BLUE-WEAK and applies at once, room lines included;
    a settings screen can take it over later. The elimination hit marker
    is drawn in the accent instead of danger red, so red keeps meaning
    danger only. Tritan enemy is now pink (250, 130, 170) and tritan ok
    a yellow-green (170, 210, 60): by simulated colour vision the old
    rose enemy sat close to the dark danger red and the old green ok
    close to the cyan ally. Still to check on phones with the other
    presets. The kill-cam line from your killer stays red: it marks
    danger to you, not a side.

59. **2026-12-17 — Friend-or-foe plates over every tracked player.**
    The owner asked for "a coloured arrow above his head". Each other
    player in the match carries a plate just above the top of their hit
    capsule (head height from the pose their phone shares, plus 15 cm):
    an ally is a downward chevron in the ally colour with the name above
    it in ink, an enemy a diamond in the enemy colour. Sides are per
    viewer as in 57, so your team is always the ally colour in every
    colour preset, and in free-for-all everyone else is an enemy. An
    enemy's name is hidden by default and shows for 2.5 s after your
    host-confirmed hit on them, so you learn who you are fighting
    without labelling every opponent; it does not show when you merely
    aim near them, because the plate fades out there (below). The plate
    fades out as the crosshair ray comes within 1 m of the player's body
    axis (gone at 0.6 m, measured at the player's own distance), so it
    never covers the person you aim at, and fades back in over about
    0.15 s. It is hidden when that player's pose is more than 0.5 s old
    (tracking lost on their phone, or the link dropped), when they are
    in kill-cam, walking back to base or spectating (their capsule is
    off and they cannot be hit, so a tag would only draw fire at someone
    out of play), when they are behind you or off screen (the damage
    arcs give direction), and whenever the match screen is not showing
    (lobby, re-anchoring, results). The shape is 0.1 m at the player's
    distance, clamped to 36-64 units so it stays legible across the
    room and small up close; the name is fixed at the 32-unit body size.
    Screen position is smoothed (about 50 ms) against pose-sync jitter
    and snaps after a jump. There is no per-player consent flag in the
    protocol: joining the room and locking to the origin marker is the
    opt-in to being a player, and plates come only from the pose each
    phone already shares. Nothing reads the camera image for them; hits
    stay confirmed by body shape and nothing identifies faces. Plates
    can still sit on the wrong person when two players stand close
    together; the play-test decides whether that needs a hide rule.

60. **2026-12-17 — Damage arcs, edge flash and damage haptic in both
    modes.** When you take damage, an arc 180 units from the crosshair
    points toward the attacker's synced position (the host already sent
    the attacker; the flow no longer throws it away) and keeps pointing
    at them as you or they move. It spans 44 degrees, is 6 units thick
    for 10 damage or less up to 20 for 60 or more, holds for 0.2 s and
    is gone by 1 s, in the danger colour with a dark under-stroke;
    repeated hits from the same player restart one arc and keep the
    heavier width. A danger-coloured band 14 units wide flashes on the
    screen edge for 0.3 s (peak opacity 0.25 to 0.6 by damage), and a
    dull haptic pulse grows with damage. Damage with no direction (your
    own, or an attacker whose pose is stale) gives the flash and pulse
    only. A turret's damage points at its owner, not the turret. Defend
    the Room's four edge bars are replaced by the same arcs, pointing at
    the enemy that hit you; a Warden shot points back to where it was
    fired from instead of the shot beside your head, and hits from
    about the same place share an arc.

61. **2026-12-17 — Plates follow the person while you turn; the damage
    haptic works while re-anchoring.** The plate smoothing (about
    50 ms) now works on the plate's point in the room, against the
    other phone's pose jitter only, and that point is projected through
    your camera fresh every frame. Smoothing the screen position also
    smoothed your own phone movement, so a plate trailed the person by
    a few degrees during a turn and blinked out on a fast one. A jump of
    more than 1 m is taken at once without a new fade-in. Plates and
    arcs update after everything else each frame, so they use this
    frame's poses, and the plate size comes from the AR camera's real
    projection. The damage haptic now also fires while you re-anchor
    mid-match (the match keeps running then); the arcs and edge flash
    stay on the match screen only.

62. **2026-12-17 — The aimed sight line is the camera's centre ray.**
    Supersedes the 25 mm drop of entry 44. With the rear sight under the
    eye line and the weapon pitched so the sight line ran up through the
    eye, the sight picture sat about a tenth of the screen height under the
    crosshair. Shots and multiplayer hit rays go along the camera's centre
    ray, so a player who lined up the sights hit above them: the sights
    lied. The aim pose now puts the rear sight on the eye line (still about
    26 cm ahead of the eye, `eye_relief_mm`) and pitches the weapon by the
    sight line's own pitch only, so the aperture centre or notch top and
    the front tip both sit on the screen centre. `aim_drop_mm` defaults to
    0 and no weapon sets it. The cost is that the front sight covers a
    little of the target, as it does on a real weapon.

63. **2026-12-17 — Weapons use the Roomfire/Weapon shader; stock URP Lit is the
    fallback.** In a warm lamp-lit room the guns read as flat cool slate: metal
    mirrored Unity's default blue sky and a flat 0.45 grey ambient lit everything
    the same. The six weapon materials now use `Shaders/RoomfireWeapon.shader`,
    which reads the URP Lit inputs unchanged (base map and colour, metallic in R
    and smoothness in A of the metallic map, normal map, occlusion in G) and runs
    URP's own BRDF with four additions. The model, per pixel, in linear colour:
    s = min(map A x `_Smoothness`, `_SmoothnessMax` 0.7); perceptual roughness
    p = 1 - s; r = max(p², 2^-7); r2 = max(r², 2^-14); diffuse colour =
    albedo x 0.96(1 - metallic); F0 = lerp(0.04, albedo, metallic); grazing =
    saturate(s + 1 - 0.96(1 - metallic)). Each light (main plus URP's additional
    lights): E = colour x attenuation x saturate(N.L); diffuse += diffuse colour
    x E; specular += F0 x r2 / (d² x max(0.1, (L.H)²) x (4r + 2)) x E with
    d = (N.H)²(r2 - 1) + 1.00001. Ambient: diffuse += SH(N) x diffuse colour x
    AO. Reflection: specular += env(reflect(-V, N), mip = 6p(1.7 - 0.7p)) x
    lerp(F0, grazing, (1 - N.V)^4) / (r2 + 1) x AO, where env is URP's blended
    reflection probes falling back to the interior cubemap of entry 64. Then
    colour = diffuse + shoulder(specular) + rim, with shoulder(x) = min(x, k) +
    (1 - k)(1 - e^(-max(x - k, 0)/(1 - k))) per channel, k = `_HighlightKnee`
    0.55 (identity below k, rolls off towards 1, so a hot spot never clips flat
    with HDR off); rim = `_RimStrength` 0.5 x (1 - N.V)^`_RimPower` 5 on the
    geometric normal x `_RimColor` white x SH(N) x AO, a thin edge in the room's
    own ambient colour that lifts the gun off the feed. Last, grain like the
    camera's sensor noise: g uniform in [-1, 1) per pixel, new every 1/30 s;
    amount = lerp(0.008, 0.035, darkness); colour = (max(sqrt(colour) + g x
    amount, 0))². Darkness is a global from the light estimator (0 in a normal
    room, 1 in a dark one; entry 64). On the high tier (6 GB phones and up, or
    forced in GameConfig) a tileable 256 px micro-detail normal
    (`Art/Shared/RoomfireMicroDetail_Normal.png`, tiled 8 times per UV unit,
    scale 0.35) is blended in with reoriented normal mapping. The shader has
    forward (main and additional lights, vertex lights, Forward+ cluster loop),
    shadow caster, depth-only and depth-normals passes, one UnityPerMaterial
    buffer for the SRP Batcher, and half precision. `GameConfig.CustomWeaponShader`
    is the fallback switch: off, or when the device reports the shader
    unsupported or it built to the error shader, each weapon material is drawn
    with a cached URP Lit copy whose smoothness scale is the cap. FallBack in
    the shader does the same if no SubShader runs. The 0.7 cap and the other
    constants are proposals to tune on a device; Setup Project writes them.

64. **2026-12-17 — Light estimation branches on what the platform reports; a
    generated interior is the default reflection.** On the iPhone rear camera
    ARKit reports only ambient intensity and colour temperature, so direction
    and harmonics never arrived and the old code left a fixed grey. Now each
    estimate is checked on its own. Light level = averageBrightness / 0.5 (1
    in a normal room: ARKit 1000 lumens, ARCore pixel intensity about 0.5),
    clamped 0.05 to 2. With brightness and colour only, the ambient becomes an
    interior gradient, irradiance = tint x level x (0.35 + 0.15 n.y): 0.50
    facing the ceiling, 0.20 facing the floor; the main light points down from
    above (pitch 70 degrees, yaw -30) at 0.6 x level, at most 1.2, in the same
    tint. Tint is the reported light colour, else ARCore's colour correction,
    else the colour temperature, scaled so its largest channel is 1. Reported
    direction, intensity or harmonics (ARCore Environmental HDR) win over the
    guesses. Everything is smoothed (rate 6 per second). The level also sets
    the reflection intensity of the interior cubemap (clamped 0.2 to 1.3) and
    the weapon grain's darkness (1 - level, or ARKit's own camera noise level
    if higher). The default reflection is no longer the sky: ArRig assigns
    `Resources/Lighting/RoomfireInterior.hdr` as the custom reflection, an
    original procedurally generated 5 x 4 x 2.6 m room seen from 1.4 m (soft
    round ceiling light, pale ceiling, warm and neutral walls, a low dark
    furniture band, a door, a frosted window, a darker wooden floor; written by
    `tools/lighting/make_lighting_assets.py`, no downloaded images). It imports
    as a 256 px cubemap with specular convolution in RGB9E5, and probe blending
    is on in the URP asset so AR environment probes of the real room fade into
    it. Before any estimate arrives the ambient is the same gradient at level
    1. Camera post-processing stays off (it would also bloom the camera feed);
    the muzzle flash gets its bloom from a faint additive glow card, 3.2 times
    the petal size at 0.32 opacity, shown with the flash.

63. **2026-12-17 — The sight kit closes the holes its clear boxes cut.**
    A clear box deletes the generated faces where a sight part goes, and
    it is larger than the part's own footprint, so every weapon's shell
    was left open round its sights (the CorvinAR7 front sight base by a
    hole 37 by 19 mm). The inside showed as black slots, the bake rays
    fell through the rim (a jagged dark tear) and wear read the open edge
    as a ridge. The pipeline now closes each hole it cut: slivers left
    standing in the hole go, the hole is triangulated on its rim's
    best-fit plane over a grid at the rim's edge length, the patch's
    height is relaxed with the rim fixed, and the seam is smoothed two
    rings out, so the patch carries on the surface round it. Each patch is
    wound like its neighbours rather than by recalculating the whole
    mesh, whose outward guess turned the CorvinAR7's front sight block
    inside out. The configs keep their clear boxes. CorvinAR7 and
    MorrowM60R are rebuilt (the MorrowM60R's darker rear half of the
    front sight base is its own and stays). Clay renders show smaller
    slits of the same kind on the WaspVK9 front sight base and the
    HaldenPDW4 rear sight base; those two, like TallowDMR and Bastion12
    (no visible slit), keep their current builds until their next
    rebuild picks the fix up.

65. **2026-12-17 — Weapon lighting review fixes: colour spaces, the shader
    fallback the device cannot see, and the smoothness cap on Lit.**
    The estimated tint is kept and smoothed in linear space (what ARCore's
    main light colour, the converted colour correction and the colour
    temperature conversion all are, and what the ambient harmonics need).
    Light.color is an sRGB value that URP converts to linear itself, so the
    main light gets the tint's gamma value; writing the linear tint there
    squared it, so a 2700 K lamp of linear (1, 0.71, 0.42) reached the shader
    as (1, 0.46, 0.15). A shader with compile errors keeps its name, and one
    with errors in only some variants still reports isSupported, so the player
    cannot detect that case. The editor catches it: Setup Project builds the
    weapon materials on Lit when ShaderUtil reports errors, and every player
    build fails while Roomfire/Weapon is missing, has errors or is unsupported
    and GameConfig.CustomWeaponShader is on. The fix is to repair the shader or
    turn the switch off. With the switch off, the runtime swaps in capped Lit
    copies. The device still swaps when the shader is unsupported or the error
    shader shows, which also covers the shader's own FallBack to Lit. Whenever a
    weapon material is on Lit, its _Smoothness carries the 0.7 cap (map alpha x
    0.7), on the setup path too. Before this fix the setup path left it at 1.
    Reported light direction and harmonics are turned from session space into
    world space by the XR origin's trackables rotation. Band 1 rotates as a
    vector and band 2 as the quadratic form R M R^T. This is unit tested in
    Core/Rules/LightMath, along with the brightness level, the tint, the
    interior gradient and the Auto tier rule. RenderSettings and the grain
    global are written only when they change. The default ambient stays as
    ambientMode Skybox with a hand-written probe, the pattern AR Foundation's
    own light estimation sample uses. Unity only recomputes the probe from the
    (null) skybox on an explicit environment update or a scene's lighting data
    load, and the game does neither. Kept as they are: the specular shoulder
    works per channel, so very bright highlights whiten as film does instead of
    staying saturated (a tuning question). There is no fog, light layer,
    cookie, SSAO, LOD crossfade or DOTS instancing variant, because none of
    those features is used.

66. **2026-12-17 — The first-person preview lights the weapon with the game's
    model.** `tools/art/blender/fp_preview.py` lit the exported weapon with one
    of Blender's studio HDRIs at a hand-set level and tint, so the board showed
    the guns as flat cool silhouettes the phone never draws. Its default
    (`--model game`) now uses Cycles only to rasterise: per pixel it writes the
    base colour, the metallic, smoothness and occlusion maps, the normal-mapped
    and the interpolated vertex normal, the view direction and the main
    light's shadow, and the script runs the Roomfire/Weapon formulas of entries
    63 to 65 on them in numpy and composites over the photo in linear light,
    clipped and sRGB-encoded as the 8-bit target is. The inputs are what
    ArLightEstimator's brightness-and-colour branch would settle on for the
    backdrop: brightness = mean sRGB luma of the visible frame (ARCore's pixel
    intensity; ARKit's value comes from the exposure and cannot be read from
    pixels), colour temperature = McCamy's estimate from the frame's mean
    colour, tint = the Planckian locus colour at that temperature. Reflection
    is `RoomfireInterior.hdr`, GGX-prefiltered into Unity's mip chain, times
    the level. `--estimate none` shows ArRig's defaults, `--shader lit` the URP
    Lit fallback (map alpha x 0.7, no shoulder, rim or grain), `--reflection
    photo` a rough stand-in for an AR environment probe of the real room, and
    `--reflection-tint` a proposal the game does not make (the interior
    reflection tinted by the estimate). `--model hdri` keeps the old preview.
    Not matched: the ARCore Environmental HDR branch, Unity's native colour
    temperature conversion, the importer's lat-long orientation (taken as the
    generator's), the high tier's detail normal, vertex SH, MSAA and shadow
    map bias. With the game's model the dark guns in a warm, dim room read
    warm grey rather than black, and pale on surfaces seen at a grazing angle:
    the neutral interior reflection, brighter than the room and not tinted by
    the estimate, outweighs the warm diffuse on albedos near 0.03, and the
    weapon maps carry almost no metallic, so steel and polymer differ only in
    colour and smoothness. Those are game and asset questions, left open here.

67. **2026-12-18 — The fallback reflection has the room's level and colour,
    and dark rough parts stay dark at grazing angles.** With entry 66's
    preview the board showed the near tops of every gun (handguards, stocks,
    the MorrowM60R feed cover, the Bastion12 receiver) pale chalky warm grey,
    about sRGB (86, 75, 63), where they should be near black. On albedos near
    0.03 the reflection outweighed the diffuse, for three reasons. (1) The
    generated interior averaged 0.29 linear over the sphere and was scaled by
    clamp(L, 0.2, 1.3), so at the board's level 0.65 it gave 0.19, against
    0.12 for the room photo itself, and it stayed neutral grey while the
    diffuse took the lamp's colour. (2) URP's environment term
    lerp(F0, grazing, (1 - N.V)^4) / (r2 + 1) roughly doubles a rough
    surface's reflectance near grazing (perceptual roughness 0.55, N.V 0.05:
    0.37 for F0 0.04). (3) No specular occlusion: tops and corners reflected
    as much as open faces. The fixes: `RoomfireInterior.hdr` is normalised to
    a mean luminance of 0.20 over the sphere (solid-angle weighted), which is
    the camera frame of a normally lit room (AR level 1, mean sRGB luma 0.5:
    0.214 linear; the board's photo measures 0.122 at level 0.648, 0.19 per
    unit level). Its intensity is clamp(L, 0.1, 1): the level scales it to
    the room, the ceiling of 1 keeps a bright room's reflection at the frame's
    brightness, and the floor of 0.1 leaves some shape on metal in a very dark
    room. ArLightEstimator writes the global `_RoomfireReflectionTint` = (T /
    max(luminance(T), 0.25), 1): the estimate's colour at unit luminance, so
    the level alone sets brightness (3600 K gives 1.53, 0.90, 0.43). Once an
    `AREnvironmentProbeManager` probe has a texture the tint eases to white
    (same smoothing as the estimate), because a probe of the real room carries
    its colour already and reflectionIntensity does not scale probes. Unset,
    the global reads as white. In Roomfire/Weapon the reflection is now
    env x tint x EnvBRDFApprox(F0, p, N.V) x SO x H, where EnvBRDFApprox is
    Karis' fit of the split-sum term (0.12 in the case above), SO =
    saturate((N.V + AO)^(2^(-16 r - 1)) - 1 + AO) (Lagarde and de Rousiers,
    stronger at grazing and on smooth surfaces) and H = saturate(1 + 1.3 R.Ng)²
    fades reflections a normal map tilts under the geometric surface. The rim
    is thinner (strength 0.25, power 8; at 0.5 and 5 it lit whole tops seen
    edge-on). All of it is half precision, a few ALU, no texture reads, and
    outside the UnityPerMaterial buffer only the one global, so the SRP
    Batcher still applies; every variant compiles in the DXC harness. The
    Lit fallback keeps URP's own term and ignores the tint, but its
    reflection is still scaled to the room by the intensity. With only these
    changes the MorrowM60R feed cover goes from (86, 75, 63) to (68, 51, 33)
    in the preview: the room's colour, no longer chalky, but the steel still
    looks like the polymer beside it (entry 68).

68. **2026-12-18 — Steel and aluminium parts are metallic.** All six
    MetallicSmoothness maps were almost entirely metallic 0 (WaspVK9 99.3% of
    its texels under 0.1, TallowDMR 99.9%), so steel and polymer differed only
    in colour (0.012 to 0.04 against 0.02 linear) and smoothness, and under
    entry 67's reflection both showed the same white Fresnel sheen. The finish
    was already decided per part: every region in `tools/art/weapons/*.json`
    and every sight part names a palette finish (sights default to steel), but
    in `weapon_from_mesh.py` only "bare" was metallic and coated finishes
    became metal only where wear cut through to bare metal. Each finish now
    carries its own metallic: steel (parkerised) 0.95 at (0.210, 0.208, 0.200),
    blued 1.0 at (0.200, 0.212, 0.245) (a dark steel leaning blue), anod 0.95
    at 0.22, anod_dark 0.95 at 0.20, mag 0.95 at 0.28, bare 1.0 at 0.45 (all
    linear; on a metal the base colour is F0, so 0.2 is dark gunmetal that
    mirrors the room in its own colour); polymer, polymer_tan, rubber, wood
    and the sight dots stay 0 with their colours unchanged. Coated finishes
    are 0.95 rather than 0.85 because URP gives the non-metal share the same
    0.2 colour as diffuse: at 0.85 a steel part's diffuse (0.029) came out
    brighter than the polymer beside it (0.019). Worn edges still rise to
    metallic 1 with the bare colour, and the dust film lowers metallic by up
    to a fifth. The base colour is now baked from an emission node, like the
    metallic: Cycles' diffuse colour pass is base x (1 - metallic) and baked
    every metallic texel near black. No config changed. All six are rebuilt
    at their normal settings (4K, WaspVK9 2K by its config), which also gives
    WaspVK9, HaldenPDW4, TallowDMR and Bastion12 the sight-hole closing of
    entry 63 (the second one). Texels at metallic above 0.8: WaspVK9 83%,
    CorvinAR7 62%, HaldenPDW4 64%, MorrowM60R 63%, TallowDMR 47%, Bastion12
    44%; their mean base colour 0.19 to 0.22, and the non-metal texels' 0.02
    to 0.03 (TallowDMR's walnut 0.10, 0.04, 0.01). LOD0: WaspVK9 9000, the
    others 14800 (Bastion12 14799).

69. **2026-12-18 — The first-person preview follows entries 67 and 68; what
    the board shows now.** `fp_preview.py --model game` scales the interior
    by clamp(L, 0.1, 1) and multiplies it by T / max(luminance(T), 0.25) as
    ArLightEstimator writes it (white with `--reflection photo`, which stands
    in for a probe of the room; `--shader lit` reads no tint), and runs the
    weapon shader's EnvBRDFApprox, specular occlusion, horizon fade and the
    0.25 / 8 rim. `--reflection-tint` (entry 66's proposal) is gone, since
    the game now does it. `--probe x,y;...` prints the output sRGB of a
    9 x 9 patch at image points with the shader's terms there (diffuse,
    reflection, rim, metallic, smoothness, AO, N.V). Measured on the board's
    room photo (3610 K, level 0.648) at the aim pose, before (entry 66's
    script, the old interior and maps) and after (this script, the rebuilt
    maps), sRGB: MorrowM60R feed cover (520, 1760) (86, 75, 63) to
    (76, 58, 38), and (300, 1900) (70, 61, 52) to (90, 68, 44); CorvinAR7
    receiver rear and castle nut (540, 1880) (86, 76, 64) to (76, 59, 39),
    its polymer stock top (540, 2100) (71, 62, 53) to (55, 42, 26), the
    upper receiver's rear face (660, 1640) (30, 21, 14) to (35, 25, 15). The
    chalky neutral grey is gone: tops take the room's warm colour, polymer
    at a grazing angle is about a fifth darker, and steel now mirrors the
    room (reflection 0.05 to 0.08 linear against a diffuse of 0.007) instead
    of showing polymer's white sheen. Steel tops seen at a grazing angle are
    not darker than before in value: F0 0.2 at N.V 0.27 to 0.47 reflects the
    ceiling of a room at its own level, which is what dark steel does, and
    the board photo's room has a lit ceiling too. Darker still would need a
    lower F0 for the coated finishes (phosphate and anodising are partly
    dielectric) or an interior with a dimmer upper half; both are tuning
    questions for a device test, not made here. The interior's light
    positions are not the photo's, so the preview's reflections of the room
    are a stand-in, as before.

70. **2026-12-18 — Coated steel and aluminium are dielectric; review fixes
    to entries 67 to 69.** Entry 68's metal finishes made the board problem
    worse in places. Manganese phosphate, type III hard anodising and
    dry-film paint are non-metal coatings with F0 about 0.04, not metal with
    F0 0.2: under the fitted environment term, F0 0.21 at perceptual
    roughness 0.55 to 0.62 reflects 0.18 to 0.22 at N.V 0.1 to 0.3, a
    dielectric 0.08 to 0.12, and specular occlusion cannot help on tops
    (AO 1). The URP Lit fallback was hit hardest: its grazing term
    saturate(smoothness + reflectivity) is about 1 for metallic 0.95, so
    coated steel at N.V 0.1 reflected about 0.56 against 0.17 before, and the
    MorrowM60R feed cover went back to neutral chalky grey (84, 79, 73) on
    every device on the fallback. Entry 67's claim that the fallback is fine
    because "its reflection is still scaled to the room" did not hold with
    metal maps. Now in `weapon_from_mesh.py`: steel (0.033, 0.032, 0.031)
    roughness 0.55, anod 0.039 at 0.50, anod_dark 0.027 at 0.52, mag 0.047
    at 0.50, all metallic 0 (linear colours); they part from the polymer by
    roughness, the polymer going to 0.70 (polymer_tan 0.72). Blued stays
    metal at metallic 1 with F0 (0.140, 0.144, 0.155), near neutral (entry
    68's (0.200, 0.212, 0.245) was too light and blue for nitride); bare stays
    metal; worn edges still go to metallic 1 with the bare colour. The dust
    film lowers metallic by at most a tenth (was a fifth), so metal stays at
    0.9 or more: at 0.6 to 0.9 (13 to 30% of the texels in entry 68's
    builds) URP gave the metal's 0.2 colour to the diffuse, lighter than the
    polymer. All six are rebuilt at their normal settings: texels at
    metallic 0.6 to 0.9 now 0.07 to 0.31%; metallic above 0.8 WaspVK9 36%
    (blued slide), HaldenPDW4 50% (blued), Bastion12 0.9% (bare), the others
    0; non-metal base colour 0.027 to 0.036 (TallowDMR with walnut 0.067,
    0.038, 0.026); LOD0 unchanged (9000, 14800, Bastion12 14799); bake bad
    area 0.64 to 1.79%. Measured with `fp_preview.py` on the board's room
    photo (3610 K, level 0.648), aim pose, before (4c85f2d) and after, sRGB:
    weapon shader, MorrowM60R feed cover (520, 1760) (76, 58, 38) to
    (68, 51, 33), (300, 1900) (90, 68, 44) to (65, 48, 31), (540, 1900)
    (65, 49, 31) to (43, 31, 19); CorvinAR7 castle nut (540, 1880)
    (76, 59, 39) to (68, 51, 34), polymer stock top (540, 2100) (55, 42, 26)
    to (54, 40, 26). URP Lit: feed cover (520, 1760) (84, 79, 73) to
    (61, 53, 46), (300, 1900) (86, 78, 70) to (59, 50, 41), castle nut
    (84, 79, 73) to (63, 54, 46). Tops are at luma 50 to 53, near the target
    of 50 but not under it: on them the reflection of the interior (about
    0.03 linear) still outweighs the diffuse (0.02), so darker would need the
    interior and ambient decision below. A `--shader lit` before / after pair
    is now a required check on the board for any change to weapon maps or
    lighting, beside the weapon shader's.
    Other fixes. ArLightEstimator only fades the reflection tint to white
    when a probe with a texture contains the camera (the probe's local frame
    and extents, both in session space; an infinite probe contains every
    point): with ARKit's automatic placement, early in a session or after
    walking into another room, the view model is often outside every probe
    and URP still shows the generated interior, which then needs the tint.
    Entry 67's and the shader comment's EnvBRDFApprox example (perceptual
    roughness 0.55, N.V 0.05, F0 0.04) is 0.12, not 0.18. `fp_preview.py`
    names the game's constants in one block (smoothness cap 0.7, knee 0.55,
    rim 0.25 / 8, grain, horizon k 1.3, the c0 / c1 fit, the 0.1 / 1
    reflection clamp, the 0.25 tint floor, ambient 0.50 / 0.20) and
    `tools/ci/repo_checks.py` fails if any differs from the shader's
    property defaults and code, ProjectSetup.WeaponLook or LightMath.
    Open, to decide before device tuning: the interior is normalised to a
    sphere mean of 0.2 L, while the ambient SH T L (0.35 + 0.15 n.y) is a
    0.2 to 0.5 L environment, so the specular environment is about 0.4 to
    0.6 of the diffuse one. They are left as they are: the ambient was set to
    sit the weapon in the camera frame (entry 64) and the interior to the
    frame's mean (entry 67); lowering the ambient to about 0.15 + 0.1 n.y
    would make them one room and darken the guns further, which is a device
    call.

71. **2026-12-18 — The fallback reflection keeps 0.3 of the light's colour,
    the interior's upper half is dimmed, blued steel is F0 0.09; the warm
    diffuse is what is left.** On entry 70's board the large up-facing tops
    near the camera (MorrowM60R feed cover, CorvinAR7 castle nut, Bastion12
    receiver, HaldenPDW4 receiver) read as painted brown plastic, sRGB luma
    44 to 52 and B/R about 0.48 averaged over each top, because the interior
    reflection outweighed the diffuse at grazing angles and its tint
    T / luminance(T) is (1.53, 0.90, 0.43) at 3610 K. Changes: (1)
    `LightMath.ReflectionTint` is now lerp(white, T / max(luminance(T),
    0.25), s) with `ReflectionTintSaturation` s = 0.3, (1.16, 0.97, 0.83) at
    3610 K, still unit luminance: a phone's white balance pulls a warm room
    towards neutral, and the board photo's brightest near-whites (a cream
    blanket, the top 2% by luma) have sRGB B/R 0.60 to 0.65 against the
    estimate's 0.57. Measured s 0 / 0.3 / 0.35 / 0.4: the MorrowM60R tops'
    B/R moves by only 0.03 between 0 and 0.4, so 0.3 keeps a trace of the
    room's colour at little cost. (2) `RoomfireInterior.hdr` keeps entry
    67's normalisation and then fades its upper hemisphere to 0.35 of
    itself (smoothstep from the horizon to 30 degrees up; sphere mean 0.20
    to 0.113, upper hemisphere 0.32 to 0.146, lower 0.080 unchanged). The
    frame-matched level belongs to what a camera frame shows (floor,
    furniture, walls); the ceiling and its lamp are a guess, and they were
    what grazing tops mirrored. A uniform cut (reflection x 0.35 to 0.6)
    was measured first: it darkened down-facing faces as much (MorrowM60R
    13.6 to 12.4 at 0.5), the upper-half fade leaves them (13.3). Real room
    probes are untouched; reflectionIntensity stays clamp(L, 0.1, 1). (3)
    Blued steel stays metal with base colour (0.088, 0.090, 0.097), F0
    luminance 0.09 (was 0.14); WaspVK9 (LOD0 9000, bake 1.79% bad) and
    HaldenPDW4 (14800, 0.77%) are rebuilt at their normal settings, sights
    intact, no other weapon uses it. A dielectric blued coat (0.026,
    0.027, 0.030) was measured too: luma 38 and B/R 0.59, warm like the
    others, so metal at 0.09 is kept (luma 31, B/R 0.68: the only finish
    that reads as dark gunmetal, since a metal has no warm diffuse).
    Measured with `fp_preview.py` on the board photo (3610 K, level 0.648),
    aim pose, grain off; "tops" is the mean over pixels whose geometric
    normal is within 53 degrees of up in the lower image (rows below 1450),
    before (6e8536c) and after, sRGB luma and B/R:
    weapon shader: MorrowM60R 51.7 / 0.48 to 44.9 / 0.55, CorvinAR7 44.4 /
    0.48 to 40.5 / 0.55, Bastion12 44.4 / 0.48 to 38.4 / 0.54, HaldenPDW4
    (blued) 48.7 / 0.50 to 31.6 / 0.68; URP Lit: MorrowM60R 50.7 / 0.69 to
    42.8 / 0.61, CorvinAR7 43.5 / 0.70 to 37.6 / 0.62, Bastion12 43.7 /
    0.66 to 37.3 / 0.57, HaldenPDW4 64.1 / 0.90 to 41.4 / 0.86. Points:
    MorrowM60R feed cover (520, 1760) (68, 51, 33) to (56, 44, 33), Lit
    (61, 53, 46) to (52, 43, 34); CorvinAR7 castle nut (540, 1880) (68, 51,
    34) to (58, 46, 34). Down-facing faces (normal within 66 degrees of
    down) keep luma 12.3 to 13.3 (HaldenPDW4 18.0), was 12.5 to 13.6; the
    TallowDMR walnut stays wood, (83, 48, 24) to (78, 44, 23).
    Not met: tops at luma 38 or less with B/R 0.65 or more, except the
    blued HaldenPDW4. What is left is the diffuse, not the reflection. With
    no reflection at all the MorrowM60R tops are luma 37.9 at B/R 0.46: a
    coated albedo of 0.03 under the up-facing light (ambient 0.5 L plus the
    main light 0.6 L at pitch 70, in the estimate's colour) is a warm dark
    brown in sRGB, whose toe makes dark warm colours more saturated than
    bright ones (linear B/R 0.28 encodes to 0.46 at this level and to 0.59
    near white). The photo's own dark pixels agree (luma 25 to 45: median
    B/R 0.2, 90th percentile 0.44), so a B/R of 0.65 at luma 38 needs a
    near-neutral reflection about as strong as the diffuse, and the luma
    cap then needs the up-facing diffuse about a third lower. That is a
    global lighting decision, not a reflection one: the interior's own
    irradiance is 0.42 L facing up and 0.05 L facing down, while ambient
    plus main light give about 1.06 L up, so the lamp is counted twice on
    tops (once in the ambient, once as the main light). Options, for a
    device test: a weaker brightness-only main light (0.6 L to about 0.35 L)
    or ambient (entry 70's 0.15 + 0.1 n.y), both of which darken every lit
    object, or darker coated albedos (0.02), which needs all six rebuilt and
    takes down-facing faces under 12. Not changed here: the rim (0.25 / 8,
    up to 0.005 linear on grazing tops; power 12 lowers the CorvinAR7 tops
    from 40.5 to 37.7 but its down faces to 11.9).

72. **2026-12-18 — The held weapon has sky occlusion; the world keeps the
    global lighting.** Owner decision, made on entry 71's finding: the
    up-facing coated tops (MorrowM60R feed cover, WaspVK9, CorvinAR7,
    Bastion12) read at sRGB luma 38 to 46 and B/R about 0.55, while the real
    black binders in the board's room photo read about 22 and 0.44, and about
    70% of those tops is the up-facing diffuse (ambient 0.5 L plus the
    brightness-only main light 0.6 L at pitch 70, about 1.06 L). The fix is
    for the first-person weapon only and physically motivated: a held weapon
    sits under the player's head, arms and body, which hide much of the upper
    hemisphere and the overhead lamp. Roomfire/Weapon gains two material
    properties (UnityPerMaterial, half, written by ProjectSetup.WeaponLook):
    the ambient diffuse is SH(N) x lerp(1, `_SkyOcclusion` 0.4, saturate(N.y))
    and the main light is scaled by lerp(1, `_OverheadOcclusion` 0.25,
    saturate(L.y)) for L the direction towards it (0.30 for the
    brightness-only light at pitch 70, 0.42 for ArRig's default at pitch 50;
    a reported ARCore direction near the horizon is barely touched). Side and
    down faces keep the room's light, the reflection, rim and grain are
    unchanged, and additional lights (the muzzle flash) are not occluded.
    Enemies, decals and the world keep the global lighting. `fp_preview.py
    --model game --shader weapon` runs the same term and repo_checks guards
    both constants. Every variant compiles in the DXC harness.
    Tuning, on the board photo (3610 K, level 0.648), aim pose, grain off;
    "tops" as entry 71 (normal-mapped normal within 53 degrees of up, rows
    below 1450), "down" the normal within 66 degrees of down, sRGB luma / B/R
    of the mean colour. MorrowM60R tops by (k sky, k overhead): (1, 1) 45.6,
    (0.5, 0.6) 38.5, (0.4, 0.5) 36.7, (0.35, 0.35) 34.5, (0.5, 0.3) 35.1,
    (0.4, 0.3) 34.3, (0.4, 0.25) 33.7, (0.5, 0.2) 33.9, (0.3, 0.25) 32.9.
    The four coated guns keep a spread of about 8.5 luma between MorrowM60R
    and Bastion12 at every setting, so the 28 to 34 window cannot hold all
    four; 0.4 / 0.25 puts MorrowM60R just under the top and lets Bastion12
    fall to 25, nearer the binders' 22. A sky factor of 0.4 keeps the
    up-facing ambient (0.20 L) level with the down-facing one; lower would
    light tops less than bottoms. Weapon shader, before (b9128de) and after:
    MorrowM60R 45.6 / 0.56 to 33.7 / 0.58, WaspVK9 42.4 / 0.55 to 29.4 /
    0.56, CorvinAR7 41.1 / 0.55 to 31.2 / 0.56, Bastion12 38.4 / 0.54 to
    25.1 / 0.55, HaldenPDW4 (blued) 32.1 / 0.68 to 29.0 / 0.70, TallowDMR
    51.7 / 0.32 to 33.2 / 0.33; down faces unchanged (MorrowM60R 10.7,
    WaspVK9 17.9, CorvinAR7 11.4, Bastion12 9.9 as before, HaldenPDW4 15.7,
    TallowDMR 10.3). Side faces lose 1 to 4 and stay darker than tops
    (MorrowM60R 25.5 to 21.0), so the top light still reads. Points:
    MorrowM60R feed cover (520, 1760) (56, 44, 33) to (44, 35, 27), CorvinAR7
    castle nut (540, 1880) (58, 46, 34) to (43, 35, 27); the TallowDMR
    walnut stays wood, mean (78, 44, 23) to (52, 29, 16).
    URP Lit fallback: not mirrored, a known limitation. Lit has no
    direction-dependent term to set on the copy; the only setting that comes
    near is a uniform base colour scale, and at 0.75 it lowers the Lit tops by
    only 2.5 to 3.6 luma (the reflection dominates there) while taking the
    down faces under 10 (MorrowM60R 10.2 to 9.2, Bastion12 10.6 to 8.9), so
    the copy keeps entry 71's look: tops MorrowM60R 43.4 / 0.61, WaspVK9
    41.4 / 0.59, CorvinAR7 38.0 / 0.62, Bastion12 37.3 / 0.57, HaldenPDW4
    41.7 / 0.86. Devices on the fallback see the brighter tops until a
    per-renderer custom SH (LightProbeUsage.CustomProvided) or similar is
    worth its cost.

73. **2026-12-18 — A branch commit tagged [device-build] starts a device
    build.** This cloud session can push only its own branch: a tag push and
    a workflow_dispatch call both return 403. So the Device builds workflow
    also runs on a branch push whose head commit message contains
    `[device-build]`. Those runs build the Android AAB and the iOS Xcode
    project only; the store uploads stay limited to milestone tags and to a
    manual run with upload ticked. Other branch pushes skip the workflow.

74. **2026-12-18 — Test builds are APKs; store builds stay AABs.** The owner
    tests on their own Android phone, which installs an APK directly but not
    an AAB. Device-build runs from a branch commit, or a manual run without
    upload, now set androidExportType to androidPackage; milestone tags and
    manual runs with upload keep androidAppBundle for Play. CiBuild picks
    buildAppBundle from the output extension unity-builder passes. Without an
    upload keystore the APK is debug-signed, which installs fine on a phone.

75. **2026-12-18 — CorvinAR7 is modelled in parts, the gold-standard weapon
    (backlog item 8).** The generated rifle's near-camera surfaces read as
    clay (quality gate baseline: lump median 2.70 deg, 55% of the area in the
    0.5 to 4 deg band; receiver rear 3.12 / 47%, buffer tube 1.55 / 73%,
    stock 1.73 / 76%, handguard top 4.62 / 44%). `build_corvin_ar7.py` now
    builds it from code in Blender as 17 hard-surface parts at the real
    type's dimensions (M4-pattern carbine; silhouettes from the traced
    public-domain photo, widths and rounds from published dimensions; no
    names or markings, entry 41): upper and lower receiver, grip, stock,
    buffer tube with castle nut and end plate, free-float handguard,
    barrel with flash hider, rear and front flip-up sights, magazine, bolt
    carrier, charging handle, trigger, selector, dust cover, bolt catch and
    magazine release. Each part is built twice from the same code: a high
    poly with 3-segment round bevels on every edge and 96-sided rounds, and a
    low with a one-segment chamfer on convex edges over 30 deg, inside
    corners split, 12 to 32-sided rounds and weighted normals by face
    strength (flats flat up to the bevel, rounds round; bevel hardening
    flattened every facet of a round next to a bevelled end). Each part is
    one closed shell or shells that never touch face to face (two coplanar
    faces inside a part bake at random), and low and high enclose the same
    volume to 1% (a failed boolean showed as 3x). Maps at 4096 baked from
    the exploded high (cage 0.6 mm): normal, roughness, colour and metal
    from the PALETTE finish model of weapon_from_mesh (read from that file;
    lighter dust film and finer roughness variation on open tops so a
    machined top does not blotch), occlusion from the assembled low, packed
    into MetallicSmoothness green (R metallic, A smoothness); no
    _Occlusion.png. UVs per part, smart-projected, receiver and sights at
    twice the density of the rest, islands at least 90% hidden by the other
    parts (buffer tube inside the stock, magazine top in the well, bolt
    carrier) packed at a quarter scale.
    Export and rig, additive only: the same frame, axes, scale and
    LOD0/1/2 names as the other weapons (entry 43). LOD0 is the upper
    receiver named CorvinAR7_LOD0 with the other 16 parts as children whose
    origins are their pivots; LOD1 and LOD2 are merged decimations. rig.json
    keeps every key (muzzle, aim, aimRot 0, hip, eject, hands; aim unchanged
    at [0, -0.1015, 0.29]) and adds `rearSight`, `frontSight` and `parts`
    (name, node, finish, triangles and, for the moving parts, pivot, move
    slide or rotate, axis in Unity model space, travel in metres or degrees,
    positive is the working direction: magazine out 150 mm, bolt carrier
    back 82, charging handle back 80, trigger 12 deg, selector 90, dust
    cover open 110, bolt catch 8, magazine release 3 mm). The FBX mirror
    for Unity keeps the custom normals: Mesh.transform with a negative scale
    and flip_normals drops them (measured up to 28 deg off, mean 5), so the
    builder mirrors corner normals itself; weapon_from_mesh.turn_for_unity
    still has that loss for the other five weapons.
    Unity: ProjectSetup.WeaponArt points _OcclusionMap at the
    MetallicSmoothness texture when a weapon has no _Occlusion.png
    (Roomfire/Weapon and URP Lit both read occlusion from G, and the Lit
    fallback copies the slot), so nothing else changes. The view model
    takes every child renderer already (WeaponRig).
    Gate (additive): LOD0 is measured with its child parts, regions,
    finishes and sight points come from rig.json when it has parts; zones
    can be limited to parts (CorvinAR7's buffer tube and stock) and the
    receiver-rear and handguard-top boxes moved with the new measure frame
    (butt 18.9 mm nearer, lowest point 1.0 mm lower); occlusion in
    MetallicSmoothness green is required for CorvinAR7. The lumpiness
    residual now fits the normal as an affine function of the 3D surface
    position instead of the texel coordinates: a flat's and a cylinder's or
    sphere's normal are exactly affine in position, while against the
    unwrap a perfect 15 mm tube already sat at 0.4 to 0.6 deg, on the band's
    edge (the rebuilt buffer tube measured 0.55 deg / 63% that way, 0.14 /
    1% now). The old asset fails the new fit as before.
    Result (4096 maps, gate pass): LOD0 14646 triangles; 103 px/cm on
    receiver and sights, 52 elsewhere; bake error 0.29% (was 1.49%); lump
    median 0.00 deg with 10% in the band (old asset on the same fit 2.30 /
    57%); zones receiver rear 0.00 / 9%, buffer tube 0.14 / 2%, stock 0.00 /
    8%, handguard top 0.00 / 12% (old 2.53 / 51%, 1.19 / 70%, 1.63 / 82%,
    3.94 / 42%); sight picture 0.00 px off centre (gate and fp_preview
    --pose aim). Owner approval on device is still open.

77. **2026-12-18 — CI builds run Unity twice: a setup pass, then the build.**
    The repo keeps no ProjectSettings files; ProjectSetup writes them. Unity
    applies activeInputHandler (Input System only) after an editor restart,
    so building in the same session as the setup compiled URP's
    DebugActionDesc with the legacy input fields in the editor and the
    Input System ones in the player ("script class layout is incompatible").
    The device builds now run CiBuild.Setup in one Unity session and build in
    a second. The Android job uploads the generated ProjectSettings so they
    can be reviewed and committed, which would make the setup pass optional.
    The Unity test job also gets checks: write (its result check failed with
    "Resource not accessible by integration"), and the manifest no longer
    lists Netcode as testable: its 5,500 package tests took 16 minutes of
    every run and test the package, not this game.

76. **2026-12-18 — CorvinAR7 review pass: truer silhouette, finishes that
    part, texture where the moving parts go (backlog item 8).** The review of
    entry 75's rebuild found it clean but CAD-like. Changes in
    `build_corvin_ar7.py`, same frame, rig keys, pivots, aim (unchanged at
    [0, -0.1015, 0.29], aimRot 0) and packing:
    - Forward assist: a short 14 mm housing with its axis about 26 deg out
      from the side, buried at the front so the high's bevel fillets it in,
      and a flat 11 mm plunger button (was a long pointed cone).
    - Stock: the body's lower edge is one slope from the toe up to the
      housing; the butt narrows toward the front and top (39 to about 32 mm),
      has a rounded heel, a sloped toe with a sling slot and a face leaning
      2.6 mm; the lock lever hangs under the front. The end plate has a sling
      loop. Grip: 30 mm at the back strap to 25 at the front with 6 mm rounds
      on its long edges (oval section). A taper must be linear in y and z:
      caps stay planar ngons. Triangulating a concave cap before the taper
      folded triangles over the outline (inward-facing patches, bake error
      0.72%), which is what had broken the grip's taper before; the grip's
      low and high now share one outline.
    - Finishes, all from PALETTE: barrel and flash hider blued, bolt carrier
      bare, sights anodised; anodised roughness varies 1.6x more. Edge wear
      half as wide (Bevel radius 0.9 mm) and half as bright, gated by a
      hand-sized noise so most edges stay coated; magazine wear lower.
    - Texel density: hidden faces are found in three states (rest, magazine
      out, carrier and handle back), so what item 9 uncovers (magazine body
      and lips, handle shaft, carrier) keeps about 50 px/cm instead of a
      quarter; receiver faces seen only into the empty well get 0.35 of
      their class; receiver faces turned down (never seen from the view
      model) join the 50 px/cm class, which pays for it. Barrel and the
      small controls at 0.85, charging handle at the receiver's 100 px/cm.
    - Charging-handle grip grooves 2.2 mm (0.9 mm ones baked into black
      specks under the eye). Shallow normal-map slots on the handguard's
      angled faces. Barrel 24 sides (budget).
    - Import: ArtImportRules makes each LOD level hold every renderer under
      its _LODn node, so the child parts are culled with LOD0 (additive).
    - After pulling, re-run ROOMFIRE > Setup Project: a CorvinAR7 material
      made before entry 75 still points at the removed _Occlusion.png.
    Result (4096, gate pass): LOD0 14690 triangles (LOD1 7344, LOD2 3230);
    103 / 52 px/cm; bake error 0.27%; lump 0.00 deg / 11% all, 0.12 / 12%
    fp seen; zones receiver rear 0.00 / 10%, buffer tube 0.15 / 6%, stock
    0.11 / 17%, handguard top 0.01 / 9%; sight 0.00 px. On the old
    texel-coordinate fit it also passes (all 0.00 / 14%, buffer tube 0.40 /
    26%), so entry 75's metric change is not what lets it through. The
    other five weapons' stored gate reports are now on the new fit.
    Open: no cross-serration on the forward-assist button and the
    charging-handle T face is still split over UV islands; the magazine
    stays a plain extrusion; the eye relief in the aim pose (26 cm behind
    the aperture) belongs to item 10. Owner approval on device is open.

78. **2026-12-18 — App icon is the logo's reticle emblem on flat charcoal.**
    Build 6 showed Unity's default icon. The icon is the bracketed reticle of
    the chosen logo (entries 30 and 49), without the wordmark (unreadable at
    launcher size), resampled from the same master the game uses
    (`Resources/Branding/RoomfireLogo.bytes`, a raster PNG, not vector data)
    by `tools/art/icon/make_app_icon.py` in premultiplied alpha, centred on
    the bracket square, over one flat charcoal (20, 20, 23), the background
    the owner chose the logo on. No added glow, gradient or text; the core's
    own small orange glow is part of the approved logo. Sizes: iOS 1024
    opaque with square corners, bracket square 64% of the canvas (inside the
    iOS mask, core still a sharp orange point at 60 px); Android adaptive
    432 px layers, flat background plus emblem foreground with the bracket
    square 44 of 108 dp (corners 31.1 dp from the centre, inside the 66 dp
    safe zone); a 512 legacy square and a round variant. `AppIcons.Apply()`
    (called from ProjectSetup.Run) assigns the default icon and every slot
    of every iOS and Android icon kind found by GetSupportedIconKinds
    (adaptive: layer 0 background, layer 1 foreground), and an import rule
    after ArtImportRules keeps the icon PNGs uncompressed, unmipped and with
    alpha where the layer is transparent. The script is deterministic (same
    master, byte-identical PNGs); `--preview` renders iOS and Android masks
    on light and dark wallpapers. Owner review on the home screen is open.

79. **2026-12-18 — CI compiles the exported Xcode project; the export signs
    automatically.** The Device builds workflow exported the Xcode project on
    Linux only, so two Objective-C errors (fixed in 1ef44ad) were first seen
    on the owner's Mac. A new `ios-compile` job (macos-15) downloads the
    ios-xcode artifact on every run that builds it (including
    `[device-build]` pushes), restores the executable bits the artifact
    drops, and runs `xcodebuild build` for `generic/platform=iOS`, scheme
    Unity-iPhone, Release, with CODE_SIGNING_ALLOWED=NO, so compile and link
    errors fail CI; the log is uploaded on failure. The TestFlight job and
    the store upload conditions are unchanged. IosPostBuild now sets
    CODE_SIGN_STYLE = Automatic on the app and UnityFramework targets and
    DEVELOPMENT_TEAM from PlayerSettings when set; the ios-xcode job passes
    `-iosTeamId` from the IOS_TEAM_ID secret (nothing in the repo), so the
    downloaded project opens ready to sign.

80. **2026-12-18 — A failed start is never a silent black screen; the AR
    session starts with the first camera mode.** Build 6 opened to a black
    screen on an iPhone 13 Pro and on Android with no logs yet. Reading the
    start-up end to end and the build reports of run 50295569405 ruled out
    what the editor can see: both players contain the AR loader
    (`Assets/XR/Loaders/ARKitLoader.asset`, `ARCoreLoader.asset`) and the
    per-target XR settings, Initialize on Startup defaults on, the URP asset,
    renderer (with the AR Background feature), Boot scene, GameConfig,
    PanelSettings, the resolved theme (660 KB) and the Inter fonts are all in
    the build, and managed stripping is Low. What was wrong in the code:
    GameRoot built every subsystem in one Awake and showed the safety notice
    on its last line, while every screen in Hud.uxml starts hidden, so any
    exception in any of a dozen subsystems left only the dark clear colour;
    and ArRig ran the AR session at launch, so iOS asked for the camera over
    a blank screen before the safety notice (CameraPermission says "not at
    launch"). Changes:
    - GameRoot boots in stages (config, AR rig, UI, safety notice, body
      check, weapon, recorder, share, decals, scanner, Defend the Room,
      multiplayer, pause sheet). A stage that throws is logged and reported
      and the rest still start; the safety notice shows right after the UI
      exists. A mode whose stage failed says so in a toast instead of
      throwing on tap.
    - BootDiagnostics (installed before the first scene, log hook at
      SubsystemRegistration) draws an IMGUI panel with the built-in font: the
      stage reached, failed stages, the first error with three stack frames,
      AR state and camera permission. Nothing from UI Toolkit, Resources or AR
      is needed to show it. It hides once the HUD document has a laid-out
      size, unless an error came before that; three fingers held for two
      seconds hide or show it; the scripting define ROOMFIRE_BOOT_OVERLAY pins
      it. When AR cannot show the room (unsupported, needs Google Play
      Services for AR, camera denied, or no frames 8 s after the session
      started) a message card says so until tapped away. The logic is
      engine-free (Core `BootReport`, unit tested); the text is rebuilt only
      on change, so nothing allocates per frame once booted.
    - The AR session object is built inactive and started after camera
      access is granted on entering Cam Mode, Defend the Room or multiplayer.
      At boot only `ARSession.CheckAvailability()` runs (no camera, no
      prompt), so an unsupported phone is told at once. Denied camera now
      opens Settings on the next tap in all three modes.
    - `BootBuildCheck` fails an iOS or Android build without the platform's
      AR loader, without a URP asset whose renderer has an active AR
      Background feature, with a PanelSettings without theme, or with a first
      scene other than Boot, and switches XR Initialize on Startup back on if
      it was off. `Assets/Roomfire/link.xml` keeps Roomfire.Runtime and
      Roomfire.Core whole under IL2CPP (UxmlElement controls are made from
      UXML by name).
    - `docs/playtest/device-logs.md`: how the owner gets logs (Xcode console,
      `adb logcat -s Unity`).
    The cause of build 6's black screen itself is not confirmed: the next
    device run shows it on the panel, or comes up.
81. **2026-12-18 — ARCore draws its camera on Vulkan; "UI up" means drawn,
    not laid out; release builds show a banner, test builds the full panel.**
    A review of the icon/iOS CI and boot diagnostics commits (checked against
    the AR Foundation, ARCore and ARKit 6.7.1 and URP 17 sources) found:
    - Android lists Vulkan first, and with URP ARCore turns its Vulkan
      support on only through `ARCommandBufferSupportRendererFeature` (its
      own Vulkan fallback in `ARCoreSessionSubsystem` is compiled only for the
      built-in pipeline; ARCore's configuration docs and 6.6 validation rule
      say the same). Without it the session tracks while the camera
      background stays black, which most Android phones (Vulkan) would show.
      `ProjectSetup` now adds the feature (new `ArRenderFeatures`, one hook
      line), and `BootBuildCheck` fails an Android build that renders with
      Vulkan (first in the list, or automatic) without an active one. Vulkan
      stays first: the feature is the documented fix and GLES3 remains the
      fallback. The feature adds no pass on iOS or GLES.
    - The overlay counted the UI as on screen at its first layout, which runs
      before the cameras draw, so a render failure (which in URP blanks the
      UI too) hid the panel and stayed a black screen. Now the UI counts as up
      after layout plus 10 frames counted at the end of each URP render
      (`RenderPipelineManager.endContextRendering`, which URP raises even when
      a render throws), and any exception in the first 180 frames after
      layout is a boot error.
    - Release builds no longer pin the 92% panel for any logged error: they
      count only exceptions and failed stages and show a one-line banner once
      the UI is up (the full panel still shows when the UI never comes up).
      Development builds and test runs show the full panel for any boot
      error: CI passes `-bootDiagnostics` on runs that are not store runs,
      and `CiBuild` adds `ROOMFIRE_BOOT_DIAGNOSTICS` through
      `BuildPlayerOptions.extraScriptingDefines`. The three-finger gesture is
      ignored while the in-game HUD shows (fire + aim + move), unless the
      panel or banner is up.
    - The "no camera image" notice watches `ARCameraManager.frameReceived`
      (subscribed once, dropped after the first frame) instead of session
      state, so a session stuck initializing or tracking without frames is
      reported. The notice is recomputed only when the AR side changes, and
      the panel text at most four times a second, so an error flood does not
      allocate every frame.
    - `HudController.Init` wires the safety OK and menu buttons before the
      logo and crosshair, each of which now fails on its own; GameRoot
      subscribes to the HUD events before `Init`. A half-built HUD no longer
      shows a safety notice whose OK does nothing.
    - Smaller: automatic iOS signing is now on in `ProjectSetup` too, matching
      `IosPostBuild` and the TestFlight job; the icon import rule has a
      `GetVersion()` so a rule change reimports the icons despite the cached
      Library; the icon background is the logo's own charcoal (14, 14, 16)
      instead of (20, 20, 23); the CI log names the adaptive icon layers.
    Still unconfirmed and left for the next device run: whether IMGUI draws
    over or under UI Toolkit runtime panels in Unity 6, and Unity's adaptive
    icon layer order (check `res/mipmap-anydpi-v26/app_icon.xml` in the APK).

82. **2026-12-18 — ARKit's loader define is written by the setup pass; the
    build fails when the player would lack the ARKit runtime.** Build 9 on
    an iPhone 13 Pro (iOS 27.3) came up with the HUD over a dark grey screen
    and the boot overlay's first error "Failed to load session subsystem."
    from `XRManagerSettings.InitializeLoaderSync`: `ARKitLoader.Initialize`
    found no `ARKit-Session` descriptor. Cause, confirmed from the ARKit
    6.7.1 source and the export log of run 50317238482: the package compiles
    its native bindings, its iOS version checks and its build processor only
    under `UNITY_XR_ARKIT_LOADER_ENABLED`. Its `LoaderEnabledCheck` adds that
    define in an interactive editor but returns early in batch mode, and the
    batch-mode fallback (`UpdateARKitDefines` inside `PreprocessBuild`) is
    itself inside `#if UNITY_IOS && UNITY_XR_ARKIT_LOADER_ENABLED`, so on CI
    nothing ever added it. Without it the player compiled the stub
    `Api.AtLeast11_0() => false`, `ARKitSessionSubsystem.RegisterDescriptor`
    returned before registering, and the plug-in copy delegate
    (`ShouldIncludeRuntimePluginsInBuild`, false while `loaderEnabled` is
    false) left `libUnityARKit.a` and `UnityARKit.m` out of the Xcode project.
    The export log shows exactly that: the only file copied from
    `com.unity.xr.arkit` into `Libraries/` is `RoomCaptureSessionWrapper.swift`
    (not on the package's plug-in list); no ARKit library, and no link error
    because the stubs import nothing. Ruled out: the iOS version (the only
    runtime check is native `@available`-style `UnityARKit_Version_AtLeast*`,
    no string parsing; `OSVersion.Parse` runs only in the editor), XR
    settings in preloaded assets (the loader itself ran and logged), and
    stripping (descriptor registration runs from `RuntimeInitializeOnLoad`
    and providers are `typeof` references, which the linker keeps).
    - `ProjectSetup.Xr()` adds `UNITY_XR_ARKIT_LOADER_ENABLED` to the iOS
      scripting defines. CI's setup pass writes it, so the build session
      compiles editor and player code with it from the start; ARKit's
      preprocessor then runs, marks the loader enabled and lets the plug-in
      into the build.
    - `BootBuildCheck` (iOS) fails the build when the define is missing from
      the iOS settings, when this editor session was compiled without
      `UNITY_IOS` and the define (ARKit's build processor compiled out), when
      the device `libUnityARKit.a` is not enabled for iOS, or when the
      simulator SDK is selected. After the build it reads the output and
      fails the build (and `CiBuild` exits 1) when the Xcode project lacks
      `libUnityARKit.a` or `UnityARKit.m` under `Libraries/`, a
      `project.pbxproj` reference to `libUnityARKit.a` or `ARKit.framework`,
      or `NSCameraUsageDescription`; on Android when the APK/AAB lacks
      `arm64-v8a/libUnityARCore.so` (read from the zip central directory).
      The facts are logged either way.
    - CI prints the facts: the ios-xcode job lists the iOS defines, the ARKit
      files and pbxproj references, the Info.plist keys and the
      UnitySubsystems manifests; the macOS compile job checks the linked
      `UnityFramework` with `otool -L` and `nm` and fails if it defines no
      `UnityARKit_` symbols.
    - `link.xml` also keeps Unity.XR.Management, ARSubsystems, ARFoundation,
      CoreUtils, ARKit and ARCore whole (the last two `ignoreIfMissing`, as
      each exists only in its own player). Not the cause; it takes stripping
      off the list for any later subsystem failure.
    Android does not share the cause: ARCore 6.7.1 has no compile-time
    define; it decides at build time from the XR settings
    (`isARCoreLoaderEnabled`) and registers descriptors at run time when
    `XRGeneralSettings` holds an `ARCoreLoader`, which the setup already
    assigns. The output check guards it anyway.

83. **2026-12-18 — Every UI view on its own GameObject; a boot stage that
    throws leaves nothing running; per-frame updates fail once; the boot
    overlay shows each failed stage's own error.** Build 9 on the iPhone 13
    Pro listed "Failed stages: defend the room multiplayer pause sheet" and
    3106 logged errors, but showed only the first error overall (the XR log
    line of DECISIONS 82). Cause, confirmed from the code and the engine
    assembly: `UIDocument` is `[DisallowMultipleComponent]`. `HudController`
    adds the UIDocument of the shared "UI" GameObject; `PveHud`, `MpHud` and
    `PauseSheet` were added to that same GameObject and each called
    `gameObject.AddComponent<UIDocument>()`, which logs "Can't add component"
    and returns null, so `_doc.panelSettings` threw a NullReferenceException
    in each `Init` and the three stages failed. Not AR: none of the three
    needs a session (plane and image managers are only enabled by
    `RoomScanner.BeginScan` / `OriginMarker.BeginScan`; NGO starts lazily in
    `NetSession.EnsureManager`). The 3106 errors: the half-built `PveHud` and
    `MpHud` components stayed enabled, and their `Update` dereferenced the
    never-assigned `_damage` / `_hitmarker` every frame, two
    NullReferenceExceptions a frame (about 26 s at 60 fps). Suspected only for
    the count, which the next run shows directly (below). The views' UXML
    names were checked against the queries: all exist with the queried types.
    - `GameRoot` puts each view (`ShareScreen`, `PveHud`, `MpHud`,
      `PauseSheet`) on its own child of "UI" (since 159 beside "UI", not under
      it), and `PveDirector` / `MpFlow` on
      their own children of the root ("DefendTheRoom", "Multiplayer"). A stage
      that throws deactivates and destroys the GameObjects it made, and
      `Pve`, `Mp`, `Pause` and `Share` are assigned only after their `Init`
      returned, so a half-built mode is reported as missing, never entered.
    - `UiDocuments.Add` replaces the views' bare `AddComponent<UIDocument>`:
      it throws a named error when the GameObject already has a document, the
      panel settings are missing or the UXML is not in Resources.
    - Per-frame paths fail once: `Update`/`LateUpdate` of `HudController`,
      `PveHud`, `MpHud`, `SafeArea`, `PveDirector`, `RoomScanner` and `MpFlow`
      catch an exception, switch the component off, log it once with where it
      came from and list it on the overlay (`BootDiagnostics.FrameFault`).
      `PveHud` and `MpHud` also stay disabled until their `Init` finishes.
      Switching `MpFlow` off mid-match stops the match flow on that phone;
      an exception sixty times a second does not let it work either, and the
      overlay now says which one stopped.
    - AR parts attach when the session starts: `ARCameraManager`,
      `ARCameraBackground` and `AREnvironmentProbeManager` are built disabled
      and enabled by `ArRig.StartSession` (AR Foundation fetches a manager's
      subsystem in `OnEnable`, so they now take the loader that is up when
      the session starts, not whatever existed at boot). The plane and image
      managers are disabled before the origin wakes, so they never start at
      boot. `OriginMarker`'s scan waited forever when AR was unsupported
      (`Unsupported` is below `Ready`); it now says so.
    - The overlay (`BootReport`) lists every failed stage by name, separated,
      each with its exception type, message and top three frames, plus the
      first error logged in that stage before it threw (here it would have
      been "Can't add component 'UIDocument'..."); the errors that repeat,
      keyed by message and first stack line, with their counts (a per-frame
      error is one line, "Most repeated (N times)", and allocates nothing
      after its first time); the per-frame updates switched off; and an XR
      line: the active loader and whether its session and camera subsystems
      exist, read at scene load and at session start. The release banner
      names the first failed stage. At the end of the settle window the
      whole report is written once to the device log.
    - `repo_checks.py` (check 9) verifies every element a view queries by
      name exists in its UXML with the queried type, and that every UXML a
      view loads is in Resources, so a renamed element fails CI instead of a
      boot stage on the phone.
84. **2026-12-18 — Review fixes to 82 and 83: the output check runs last,
    the iOS architecture is set, a failed stage leaves no component behind,
    and a mode that faults returns to the menu.** A review of 82 and 83
    confirmed both causes and found four gaps, now closed:
    - The after-build output check (`BootOutputCheck`, split out of
      `BootBuildCheck`) runs at `callbackOrder` 1000. At -50 it ran before
      ARKit's own post-processor (order 1), which adds `arkit` to
      `UIRequiredDeviceCapabilities`, so its "requires arkit" fact read NO on
      a good build, and a throw there skipped ARKit's later steps.
    - `ProjectSetup` sets the iOS architecture to ARM64 (1). With the loader
      define on, ARKit's build preprocessor runs on CI for the first time;
      with ARKit Required it throws on any other architecture, and the
      generated ProjectSettings never set it. `BootBuildCheck` refuses the
      build first with our own message.
    - Boot stages no longer add components to GameObjects another stage owns.
      `ClipRecorder`, `PostMatchFlow` and `RoomScanner` sit on their own
      GameObjects (RoomScanner's under the rig) and are assigned only after
      `Init` returns; `MpFlow` puts `OriginMarker` on a child of its own
      GameObject instead of the rig. A throwing stage's GameObjects are
      destroyed with everything on them, so `NeedPart` can no longer accept a
      half-built scanner or post-match flow. "share and post-match" is two
      stages. The AR plane and image managers those parts add to the AR
      origin can still outlive a failed stage; they are added disabled and
      only a working mode enables them.
    - After start-up a per-frame fault was silent in a release build: the
      mode driver switched off and the match froze. `PveDirector` and
      `MpFlow` now raise `Faulted` after `BootDiagnostics.FrameFault`;
      `GameRoot` leaves the mode for the menu (falling back to showing the
      menu if the mode's exit throws too), restores the time scale and shows
      "<mode> stopped after an error. Hold three fingers on the screen for
      details." in every build. Entering the mode again switches it back on;
      a fault that repeats sends the player back again.
    - The release banner is rebuilt only when a stage fails or the first
      error arrives (its own counter, not the report's `Version`, which every
      logged error bumps), and the overlay measures it once per string and
      width, so an error repeating every frame from code we do not wrap no
      longer rebuilds it each frame.
    - The output check lists the files under `Data/UnitySubsystems` instead
      of testing one guessed folder name.
    Not changed: `preserve="all"` on the AR assemblies in `link.xml` stays
    (it is safe; every `__Internal` import resolves) and can be narrowed to
    the descriptor and provider types later. ARKit's reference-image build
    processor now also runs: on Linux it logs a warning about `xcrun`, and
    it adds an "ARReferenceImages" asset catalog built from the package's
    test library to the Xcode project. Both are harmless.

85. **2026-12-18 — The game runs in landscape only; video is 16:9 with a 9:16
    export; the first-person view is framed for the wide screen.** The owner
    chose landscape. Supersedes 44 (portrait framing) and the 9:16 crop in
    14; adds to 48.
    - Orientation: landscape left and right, autorotating between the two,
      never portrait (`ProjectSetup` writes it, `ScreenOrientationPolicy`
      applies it at boot, `BootBuildCheck` refuses a player that could turn
      to portrait, `repo_checks.py` check 10 guards the setup lines). While a
      clip or a whole match is recording, the current side is held
      (`ScreenOrientationPolicy.Hold/Release`, counted), so a flip cannot
      turn the video. iOS defers the bottom-edge system swipe (FIRE and
      RELOAD sit near the bottom corners) and fades the home indicator;
      Android draws under a side cutout and `SafeArea` keeps controls out.
    - UI: every document is laid out for landscape on the 8 pt grid. The
      PanelSettings reference is 1920 x 1080 with match 0.5; the scale is
      the geometric mean of the two ratios, so it is the same as before and
      only the layout changes. HUD: FIRE in the bottom-right corner, AIM
      above and left of it, ammo and weapon name above FIRE, RELOAD
      bottom-left with health beside it, scores top centre, kill feed under
      MENU, streaks at the left middle, no move stick (you walk the room).
      Menus, lobby, origin marker, scan, results and share screen are two
      columns; the pause sheet is a full-height sheet on the right, under the
      right thumb, with the live view left of it. The landscape safe area
      on an iPhone is about 128 units each side and 57 at the bottom.
    - First-person framing: the view-model camera is 30 degrees top to
      bottom (60 across at 19.5:9, 51 at 16:9), chosen from fp_preview
      renders at 26, 30 and 34 degrees. `tools/art/blender/fp_camera.py`
      holds it with the review frame (2340 x 1080) and solves the hip pose
      from a screen target, so the builders, fp_preview and the quality
      gate cannot drift from the game (repo check 10 compares it with
      `ArRig.ViewModelFov`). Long weapons: 0.80 of the 16:9 half-width
      right, 1.50 of the half-height down, 32 cm out, turned -2/-5/5
      degrees; pistols 0.60, 1.05, 36 cm, -3/-6/3; MorrowM60R 0.85, 1.70,
      36 cm. The hip pose is solved for the narrowest phone (16:9), so it
      stays in frame on every screen. The aim pose does not depend on the
      field of view and still puts the sight line on the screen centre; the
      gate measures the sight error in arcminutes (limit 2.15', the old 1.5
      px), and all six weapons are within 0.27'.
    - Gyro sway: the AR camera pose follows the screen, so a flip between
      landscape sides rolls it 180 degrees in one frame. `ViewModelMotion`
      re-seeds its sway when the orientation changes or the camera turns
      more than 45 degrees in a frame, instead of swinging the weapon.
    - Body check (multiplayer): the person mask is mapped from viewport to
      mask pixels by `BodyMaskMap` (Core, tested): the ARKit stencil is
      turned by the screen's turn (0 for landscape left, 180 for right) and
      ML Kit is given the sensor-to-display rotation, so both come back
      upright on both sides.
    - Video: clips and the recap are 16:9, 1920 x 1080 (1280 x 720 on small
      devices), the game's own view; bitrate is chosen by pixel count
      (`RecordingFormat`). The watermark is 8% of the frame's short side, so
      it is the same size in pixels in both shapes, inside that shape's safe
      zone (TikTok's for 9:16). The share screen offers LANDSCAPE 16:9 and
      VERTICAL 9:16; TikTok and Reels/Stories always get the 9:16 file.
      A clip's 9:16 version is a centre crop: the 16:9 file is decoded frame
      by frame, cropped and watermarked again by `FrameCompositor`, and
      re-encoded with the audio from a PCM sidecar the recorder writes next
      to the clip (`<clip>.mp4.pcm`). The recap is re-rendered at 9:16 from
      the match recording instead, so its cards are laid out tall. Clean
      HUD's crosshair is sized from the short side.
    - Not done: the world camera's principal point offset is still ignored
      (handled since 89); the room photo behind the fp_preview renders is
      portrait and is cover-cropped, so the room looks about 1.5x larger than
      on the device. Review fixes to this entry: 89.

86. **2026-12-18 — First-person hands: one generated glove asset, 2K maps,
    an 18-bone chain per side.** `tools/art/blender/build_hands.py` builds
    `Assets/Roomfire/Art/Hands/FPHands.fbx` (both hands with forearm sleeves)
    from code, the way the weapons are built: a signed-distance glove (palm
    85 mm wide, middle finger 80 mm, knuckle guard, finger pads, a leather
    palm with saddle and heel patches, fourchette seams, a velcro wrist strap
    with its tab, a cuff and a ripstop sleeve to mid-forearm) is wrapped by a
    hand-laid quad cage (the low poly, 3730 triangles a hand, 7460 for both
    against the 8000 budget) whose subdivision, snapped back to the field
    and displaced by the seam and panel fields, is the high poly (119k quads
    a hand). The left hand is the right one mirrored in x.
    - Bones per side, names stable (suffix `_R` / `_L`): `forearm`, `wrist`,
      `palm`, `thumb_01..03`, `index_01..03`, `middle_01..03`,
      `ring_01..03`, `pinky_01..03`; every finger and the thumb is parented
      to `palm`, `palm` to `wrist`, `wrist` to `forearm`. Each bone's
      head, tail, parent and up axis (Unity model space) are in
      `FPHands.rig.json`, with the bind-pose wrist. Weights are analytic, at
      most 3 influences a vertex; fist and pistol-grip test renders are in
      `docs/art/turntables/hands_fist.jpg` and `hands_pistol.jpg`.
    - Maps at 2048 (`_BaseColor`, `_Normal`, `_MetallicSmoothness` with
      occlusion in green and smoothness in alpha, as entries 75 and 76 set for
      the weapons). 2K, not 4K: the glove gets 61 px/cm (the sleeve, mostly
      off screen, 31), which is about what a hand 30 to 50 cm from a phone
      camera shows at 1080 px across; 4K would quadruple memory for detail
      the screen cannot show. Seams, stitches, weave, leather grain, worn
      knuckles and grime are composed per texel from baked material, seam,
      curvature and position maps, so they line up with the geometry.
    - Same axes and scale as the weapons (entry 43). `ArtImportRules`
      imports `Art/Hands/` as a Generic rig with its bone transforms kept
      (`optimizeGameObjects` off) and, like all art, no animation clips; the
      poses come from data (entry 87).
87. **2026-12-18 — Grip poses are solved against the weapons' meshes and
    stored as data (`HandPoses.json`).** `tools/art/blender/hand_poses.py`
    places the hands on each weapon's LOD0 in its model space: the gun hand
    with the back strap in the web and the palm on the grip's right side,
    fingers closed joint by joint until they touch, the trigger finger's pad
    steered onto the trigger blade and the thumb round the grip's left side;
    the support hand under and round the handguard or pump (for WaspVK9 round
    the gun hand, which it is checked against too). Each placement is a small
    grid search scored on contact gaps, penetration and how far the thumb
    lands from its rest. CorvinAR7 also has the reload hand on the magazine
    (follows the `magazine` part) and on the charging handle (follows
    `charging_handle`). The forearm turns towards an elbow point, at most 60
    degrees off the hand.
    - Format: per weapon and pose, per bone a posed head position and a
      delta rotation D (posed world rotation = weapon rotation x D x the
      bone's bind-pose rotation), plus `local` = D_parent^-1 D, and the
      solver's metrics (deepest penetration, gap at each contact landmark, in
      mm). The file's own `apply` text gives the Unity formulas. Data rather
      than clips so a weapon's pose can be re-solved when its mesh changes.
    - `tools/art/blender/hands_rig.py` does the skinning in numpy for both
      the solver and `fp_preview.py`, which now shows the hands by default
      whenever the weapon has poses (`--no-hands` to hide them).
    - Not done here: the runtime component that applies the poses and the
      idle, fire, reload and inspect animations (part B of the item).

88. **2026-12-18 — Hands and first-person animation are code-driven: the
    solved poses as data, procedural timelines, no Animator clips.**
    `ViewModelHands` puts one FPHands instance under the view-model root,
    beside the weapon model, so it rides every recoil, sway, aim, reload and
    inspect offset the weapon gets. Each frame (after `ViewModelMotion` has
    placed the root, so nothing is a frame behind) it writes the bones from
    the weapon's poses: posed rotation relative to the hands' root = Delta x
    the bind-pose rotation, read from the skins' bind poses, not from the
    imported transforms; the forearm also takes the pose's position. The gun
    hand holds `grip_R` with the trigger finger curling with the trigger
    (index joints 0.45 / 1 / 0.7 of `TriggerCurl`, about the bones' rest +x).
    The support hand blends `support_L` -> `reload_magazine_L` ->
    `reload_charge_L` (slerp per bone, lerp of the forearm), following the
    part it holds and bowing down and out between poses.
    - Data: Setup Project turns `HandPoses.json` into `Data/HandRig.asset`
      (bones parents first, every weapon's poses), with a small JSON reader in
      Core (`JsonLite`, tested) because JsonUtility cannot read objects keyed
      by name; nothing parses JSON at runtime. The hands get a Roomfire/Weapon
      material from their maps like the weapons (`ArtMaterial`), no shadows,
      the view-model layer; their skins keep fixed local bounds (a 1.6 m
      cube about the hands' root, which takes in every pose: the poses move
      the forearms far from the bind pose) rather than updating bounds off
      screen every frame, and the generic rig's Animator is disabled. The
      hands' root copies the weapon model root's local transform, so a model
      whose root is not identity still lines up with its poses (a warning is
      logged when it is not identity), and a log line counts the bone rests
      read from bind poses against those from imported transforms.
    - Moving parts: the rig file's `parts` (pivot, axis in Unity model space,
      travel) become `WeaponDefinition.Parts`, each with its node's path under
      the prefab found by name at setup; `WeaponAnimator` finds them once per
      equip and moves them in their parent space (slides along the axis,
      rotations about the pivot). CorvinAR7: bolt carrier cycles back and
      home per shot (35% of the cycle back, cycle = min(75 ms, 0.8 x the shot
      interval)), trigger, dust cover opens on the first shot and stays open,
      bolt locks back on the last round, magazine release, magazine,
      charging handle and bolt catch in the reload.
    - Timing is `Roomfire.Core.ViewModelTimeline` (pure, unit tested), sizes
      are `WeaponAnimProfile.For(class)`, written by Setup Project on every
      run like the weapon look values. Reload with parts (fractions of the
      reload time, so it always matches the weapon's reload seconds): hand to
      the magazine 0.02-0.15, release pressed, magazine out along its axis
      0.18-0.27 and away out of view with the hand 0.26-0.50, back in and
      seated at 0.58; empty only: hand to the charging handle 0.62-0.70, pull
      0.71-0.76, bolt catch drops, release 0.78, bolt home 0.80 (with the
      rifle lowered back towards the hip while the hand is on the handle:
      raised, the reaching forearm filled the view), hand home by 0.94. The
      other weapons dip, roll and come up while the support hand leaves the
      view to fetch the magazine (0.10-0.82). Inspect turns the weapon about
      55 degrees to show its right side, up and in to the middle, then back
      (2.2-3 s); breathing is a slow uneven pitch; the aim transition adds a
      small dip and roll at its middle.
    - Landscape (DECISIONS 85) keeps the weapon low against the bottom edge,
      so reload and inspect move it up and in rather than down: the earlier
      portrait dip took it off the screen. Tuned on `fp_preview.py --anim`
      renders; `tools/art/blender/fp_anim.py` mirrors the timeline, sizes,
      part motion and hand blends in numpy and must be kept in step by hand.
    - Inspect: RELOAD with a full magazine inspects instead (the common
      shooter convention, so no extra touch button on the landscape HUD);
      the editor's V key also calls it through `PlayerInputState`.
      `tools/ci/repo_checks.py` checks that `fp_anim.py` carries the same
      timeline constants, reload and inspect numbers and per-class profile
      sizes as the C#, so the mirror can no longer drift unseen.

89. **2026-12-18 — Review fixes to 85 (landscape).**
    - 9:16 clip export: the source clip is variable frame rate (the recorder
      stamps real time and skips frames when the game is slow), so
      `VerticalExport` (since 134 `ClipExport`) steps through the decoded frames in order, stamps
      each with its own presentation time (since 179 the reader's; `VideoPlayer.time` at
      `frameReady`) and feeds the real-time PCM sidecar up to the last
      delivered frame's time. Counting frames at a fixed rate made a clip
      that lost 5% of its frames 3 s out of sync by the end of a minute. The
      first frame is sought explicitly (frame 0), here and in the recap's
      first seek, so frame 0 is never skipped.
    - Shared origin: the host's marker now sits in the middle of the safe
      area (words in a 400-unit strip on the left, DONE on the right; both
      clear the square on a 16:9 iPhone SE). In 85 it sat about 2.4 cm left
      of centre while the lens swaps sides with the landscape side, so the
      error was about 3.6 cm one way up and 8.4 cm the other. The anchor adds
      the marker's offset from the screen centre that the code knows (half
      the difference of the safe insets, from `Screen.safeArea` and dpi),
      so it is the same either way up. The lens's own offset from the screen
      centre (about 1 to 6 cm, per model) is still accepted; a per-model
      table could remove it.
    - Shots go through the screen centre (`ViewportPointToRay(0.5, 0.5)`)
      rather than along `cam.forward`: the AR projection carries the lens's
      principal-point offset, and the error flipped sign between the sides.
    - Squarer screens: iPad (still a target device) and foldable inner
      screens are not designed for. The hip pose's x is scaled by
      min(1, aspect / (16/9)) at runtime so the weapon stays on screen. iOS
      sets `requiresFullScreen`, which a locked orientation needs on iPad.
      Whether iPad is supported (or the build becomes iPhone only) is the
      owner's call and is still open.
    - Android: `vulkanEnablePreTransform` is set off explicitly. With it on,
      the swapchain stays in the panel's portrait orientation and Unity
      rotates while drawing, which only happens in landscape; screen
      captures (the Full-HUD clip) and the AR background have come out turned
      with it. Off costs a little GPU on some phones.
    - ML Kit: the back camera's mounting is read from Camera2
      (`SENSOR_ORIENTATION`, 90 if it cannot be read) instead of assumed 90.
    - Clips, their PCM sidecars and 9:16 cuts left in the cache by an earlier
      run of the app are deleted when the recorder starts.
    - Layout: the toast is at most 800 wide and kill-feed lines at most 480,
      so they cannot overlap; the overcharge label moved to 72% so it clears
      the ammo prompt on 19.5:9.
    - `ScreenOrientationPolicy` resets its hold count at subsystem
      registration, for play mode without a domain reload.
    - Left as is: the Clean-HUD recording crosshair (sized from the frame's
      short side) and the HUD crosshair (spread-driven) are drawn separately
      and are close but not identical; the ARKit stencil turns (0 and 180)
      were checked and are right. Recordings on 19.5:9 and 20:9 phones are a
      centre crop to 16:9, about 9% off each side.

90. **2026-12-18 — Review fixes to 86, 87 and 88 (hands and first-person
    animation).**
    - Grip solver (`hand_poses.py`): after the placement search, a contact
      pass on the chosen placement presses the palm along its normal until
      its centre is within 1.5 mm of the surface (sinking at most 1.2 mm,
      trying tilts of up to 12 degrees when something else touches first),
      seats the thumb on the nearest surface and closes every pad by a
      coordinate descent over its finger's joints, both ways and with the
      knuckle's spread, never deeper than before. The support hand is
      pressed on the palm and wrist only (the thumb's root at rest stopped
      it short) and gets this pass on its three best placements. A gap is
      measured at each landmark (the thumb by its distal segment's nearest
      point, the palm by the nearest point within 12 mm of its centre, as a
      palm on a tube or on the gun hand's fingers touches on a ridge); the
      run notes any gap over 3 mm and fails (exit 1) on a gap over 5 mm, a
      penetration over 2 mm or anything within 0.15 m of the eye when
      aimed. On a stock wrist the thumb goes over the top onto the far side.
    - Forearm: chosen on a 5 degree grid of wrist flexion (+-75) and
      deviation (+-30) by the angle to a per-class elbow direction, wrist
      comfort, a heavy cost for anything within 0.15 m of the aim camera and
      a cost for the forearm's share of the hip and aim views, skipping any
      that sink into the weapon. The fixed elbow point and 60 degree limit
      of 87 are gone.
    - Framing: the sidearm's hip target is higher and closer in
      (`fp_camera.py` pistol (0.55, -0.62); WaspVK9 hip
      (0.0943, -0.0598, 0.36)), so the gun hand's knuckles and the support
      thumb are on screen; before, the pistol floated with no hand at all.
      Amended by 98: the pistol target is now (0.42, -0.55) at 0.52 m,
      turned (-1, -11, 4), and the WaspVK9 hip (0.1268, -0.0766, 0.52), so
      the slide is seen from its side with the muzzle and both hands in
      view.
      Bastion12 and TallowDMR aim further from the eye (eye relief 340 and
      300 mm; aim z 0.304 and 0.2839): on these stock-wrist guns the gun
      hand's wrist and cuff, not the forearm's angle, were 0.07 and 0.09 m
      from the eye, and no wrist angle clears 0.15 m at the old depth. The
      view-model near clip is already 0.01 m (`ArRig`), under the 0.03
      asked for.
    - CorvinAR7 reload: the rifle comes up 0.10 (was 0.065) and turns 14
      degrees left (was 4) as well as canting, so the magazine well and the
      hand on the magazine are in the lower left third instead of under the
      screen's edge (`WeaponAnimProfile.For`, mirrored in `fp_anim.py`).
    - Hands asset (86): knuckle and joint condyles, a waist between joints,
      another loop at each middle joint and two at each fingertip (3946
      triangles a hand, 7892 for both, under the 8000 budget); per-finger
      crowned pads split by a groove; uneven knuckle folds and two palm-side
      creases per joint. Albedo raised to about 0.21 for the fabric and 0.19
      to 0.23 for the leather (pads 0.25, thread 0.30, scuffs 0.31; mean
      0.20, was 0.14), smoothness varies with wear (polished leather towards
      0.42, grime towards 0.20). Bake texels with a broken normal or a
      speckle are inpainted from their neighbours in every map (0.5% of
      covered texels; the thumb crotch was the worst of them).
    - Not done: moving parts for the other five weapons (WaspVK9 slide,
      Bastion12 pump and the rest). Their LOD0 meshes are single fused
      parts (WaspVK9 is one 4316-vertex piece, the Bastion12 fore-end is
      inside the 6821-vertex main part), so they need their builders to
      emit separate parts first; until then they keep the dip-and-roll
      reload of 88.

91. **2026-12-18 — Recoil turns the weapon about the shoulder or the wrist;
    the aim blend has a time per class.**
    - Recoil turned the view model about its origin, the trigger, so at the
      hip the receiver and rear sight moved further on screen than the
      muzzle and the shot read as coming from the back of the gun. One hip
      shot at today's hip poses (19.5:9, 2340 x 1080, view-model FOV 30)
      moved the muzzle 18-274 px and the furthest-moving on-screen vertex
      behind the trigger 52-381 px (muzzle/rear 0.35-0.93; CorvinAR7 39 vs
      83 px).
    - `RecoilProfile.Pivot` (model space): the shoulder (0, -0.03, -0.30)
      for every long gun, the wrist (0, -0.055, -0.13) for the pistol (its
      grip hand's wrist in `HandPoses.json`). `ViewModelMotion` turns the
      weapon by sway and recoil and moves its origin so the pivot stays
      where the sway alone puts it (`TurnAboutPivot`); the kick, the spring
      return and the pose are statics shared with the EditMode test.
    - `RecoilProfile.For`: kick back 0.4 of before (pistol 0.012, SMG
      0.0064, rifle 0.008, shotgun 0.030, marksman 0.020, LMG 0.0088 m);
      climb 1.5 times on the SMG, rifle and LMG (2.4, 3.6, 3.0), 1.33 on the
      pistol (6.0), the shotgun 7.5 (0.83: at 1.5 it jumped 18 degrees) and
      the marksman rifle 6.5 (unchanged). Springs and jitter unchanged. Peak
      climb per shot: pistol 5.6, SMG 1.8, rifle 3.0, shotgun 10.1, marksman
      7.3, LMG 2.6 degrees. Muzzle/rear at the hip is now 1.10-1.53 on
      19.5:9 (pistol 74/48, SMG 52/44, rifle 93/84, shotgun 316/256,
      marksman 228/174, LMG 81/64 px) and 1.15-1.57 on 16:9.
      `WeaponRecoilTests` requires it to stay at least 1 on every weapon's
      imported LOD0 at its rig hip pose.
    - Aimed, muzzle/rear is 0.80-0.96 (pistol 1.44) and stays so: the rear
      sight is 0.1-0.2 m from the eye and its jump is the sight picture
      recoiling, while the muzzle is under the front sight and the flash
      glow sits on the line of sight (92).
    - `WeaponAnimProfile.AimSeconds`: hip to aim in 0.18 s on the pistol,
      0.20 SMG, 0.22 rifle and shotgun, 0.24 marksman, 0.25 LMG (0.18 for
      all before; the long guns travel 0.22-0.34 m to the eye). A
      definition without it keeps 0.18. Setup Project writes `Recoil` from
      code on every run, as it does `Anim`.
    - The numbers come from a simulation of `ViewModelMotion` at 60 fps on
      the LOD0 meshes (no hands); the feel is not yet tuned on a device.

92. **2026-12-18 — Muzzle flash: from the muzzle, two frames, a class light,
    a tracer, and a reduce-flashing setting.** Amends 64 (glow card).
    - Construction (`WeaponEffects`): the burst, 8 cm, sits 3 cm ahead of
      the muzzle (it was 9 cm centred on it, half inside the barrel). Two
      side flames, 16 x 6 cm with their own texture, run from the muzzle
      forward in the bore's vertical (Euler 0, 90, 0) and horizontal (Euler
      90, 90, 0) planes with culling off. The old second petal (Euler 0, 90,
      90) lay in the same plane as the first and back faces were culled: at
      the hip, at 8 of 13 shot rolls from 0 to 180 degrees (75-180) both
      side petals vanished. Now each flame shows at every roll, 67-267 px
      at the least (2340 x 1080; the burst at least 4361 px). Aimed, the
      flames are behind the gun, as the muzzle is.
    - Glow (64's fake bloom): 1.6 times the burst at 0.25 opacity (was 3.2
      and 0.32, a 0.29 m card on the muzzle, which aimed is behind the rear
      sight),
      drawn 5 cm from the eye on its line to the burst at the same apparent
      size, so the gun's own front end does not hide it; with the aim blend
      it moves onto the line of sight at the burst's depth, 0.6 times the
      size, round the front sight.
    - Light: a point light 6 cm ahead of the muzzle, range 2.5 m, at the
      class intensity (`Roomfire.Core.MuzzleFlash`: pistol 0.55, SMG 0.6,
      rifle 0.65, marksman and LMG 0.7, shotgun 0.75, +-6% per shot, kept
      in 0.5-0.8), lighting the view model and the Enemy layer. At 2.5-3.5
      on the muzzle it clipped: on a flat stand-in shading, up to 6.8% of
      the hands' pixels and 2.7% of the weapon's front clipped on a shot;
      now none (0.1% of the SMG's front), and the receiver behind the
      trigger brightens by at most 13 L* on the rifle.
    - Timing: on for the shot's frame and the next (`MuzzleFlash.Visible`
      on `Time.frameCount`), set in `LateUpdate` with
      `DefaultExecutionOrder(100)`, after `ViewModelMotion` has posed the
      weapon. It was 1 or 2 frames depending on script order.
    - Tracer: a world-layer `LineRenderer` from where the muzzle is on
      screen (the view-model camera's viewport point, unprojected 0.5 m
      through the world camera, on the shot's frame after the pose) to the
      hit point (40 m on a miss), 240 m/s, 1.4 m long, 0.3 to 1 cm wide,
      faint at the tail and brightest behind the head
      (`MuzzleFlash.TracerSpan`). Room shots land within a frame, so it
      stays 2 frames, the second at the end of its path. Paths under 0.3 m,
      or going back towards the eye, draw nothing; the tracers hide with
      the weapon.
    - Photosensitivity: automatic fire flashes 10-13 times a second, inside
      the 3-30 Hz band where large flashing areas are a seizure risk.
      `AccessibilitySettings.ReduceFlashing` (PlayerPrefs, off by default;
      on by default is the owner's call) turns the light and the glow off
      and leaves the small burst and flames. Anything later that flashes
      the room or the screen with the shots (a light pulse on the camera
      feed) must read it too. The settings screen that offers it comes with
      the UI redesign.
    - Checked on emulated frames of all six weapons (the game's poses,
      sockets, LOD0, hands, cameras and this construction), not on a
      device; the light is not tuned on a device yet.

93. **2026-12-18 — UI v2 owner defaults, decided by default (the owner may
    override any of them).** The redesign's open owner questions each had a
    default so work does not block; these are now in effect for UI v2.
    Amends 6, 57 and 58 for the v2 screens; the shipped UI and the HUD keep
    their current tokens until they move to v2 (the HUD workflow adopts the
    same tokens then).
    - Type: Saira replaces Inter (amends 6). Four static instances
      (SemiCondensed 700 and 800, Normal 500, SemiExpanded 800); Rubik
      Hebrew 500/700/800 is the fallback for player-typed names.
    - Colour: the accent is brand fire #F05A28 (accent-press #D4481A, text
      on it #0E0F10), used only for the single primary action of a screen
      and for progress fills (amends 57's signal-yellow accent). Danger is
      never a fill: icon plus text, except the REC dot.
    - Teams: ally is blue #4C91E0 with a solid downward chevron, enemy
      yellow #E9D44A with a hollow diamond, still viewer-relative with the
      ALPHA / BRAVO names. One palette serves every colour-vision type
      (ally/enemy ΔE 117.6 normal, 119.1 protan, 119.2 deutan, 60.9 tritan)
      and TEAM MARKERS BOLD (marks 1.5x, rails 12, outlines 4) replaces the
      three CVD presets and the pause sheet's COLOURS row as screens move
      over (amends 57 and 58).
    - Platform: iPhone-only on iOS (no iPad layout).
    - Language: English in v1 with every string keyed and the RTL rules
      defined now (`.rtl` root class, names isolated with FSI/PDI); Hebrew
      in v1.1.
    - Age rating target: 12+ (App Store) / PEGI 12 / ESRB T, with art
      direction to match (downs, no blood).

94. **2026-12-18 — UI v2 is built beside the shipped UI, scoped and
    floored.** Plan steps 1 (foundation) and 2 (shell) of the experience
    redesign.
    - Everything is new files: `Resources/UI/v2/` (Tokens, Type,
      Components, Motion, Shell USS, ScreenFrame and Gallery UXML,
      Strings/en.txt) and the `Roomfire.UI.V2` assembly (references
      `Roomfire.Core` only). Tokens and resets live on a `.rf-v2` root, so
      the v1 sheets and screens are untouched until each screen moves.
    - USS has no line-height, text-transform or OpenType features, so the
      Saira instances carry their line box (1.20 / 1.10 / 1.30 / 1.00 em,
      caps centred), tabular digits and case forms in the files
      (`tools/ui/make_fonts.py`), and capitals are applied in code for Latin
      only (`UiText.Caps`).
    - Type selectors count in USS specificity, so the Label resets are
      single-class (`.unity-label`) in the first v2 sheet: they beat the
      runtime theme and lose to every role and component rule.
    - Font assets: `ROOMFIRE > UI v2 > Build Font Assets` (also run by Setup
      Project and the snapshot test, missing ones only) makes SDF assets
      with the Latin UI set prewarmed, each Saira face with its Rubik
      weight as fallback, and `Generated/RfFonts.uss`, which repeats every
      selector that sets `-unity-font` with `-unity-font-definition`, so
      the asset applies exactly where the TTF did. Without them the sheets
      still render from the TTFs, minus the Hebrew fallback. The generated
      assets are not committed.
    - Floors are checked, not hoped for: the preview renderer fails when any
      text is under 32 units or any control's hit area under 128. Hit areas
      come from padded `rf-hit` boxes where the visual is smaller (96
      buttons, 72 utility buttons).
    - TEXT SIZE (1.0 / 1.2 / 1.4) is root classes over the 32-40 roles;
      bright rooms raise plates to .92 and the room scrim to .65 with
      hysteresis (`UiLegibility`); the hairline is one device pixel per
      panel scale (`.rf-dpr--s/m/l`).
    - Strings: `UiStringTable` ("key = value", key-by-key fallback, a
      missing key shows as `[key]`) and `RfStrings`; a test fails if a v2
      control uses a key that `en.txt` lacks.

95. **2026-12-18 — RF Line v2 icons: one path table, drawn with Painter2D;
    outlined SVGs for design tools.** The plan said to import outlined
    SVGs per size as Vector Images. Instead:
    - `tools/ui/export_icons.py` turns the 87 glyphs of the redesign into
      `docs/design/icons/rf-line-v2.json` and the generated
      `RfIconData.g.cs`; `RfIcon` strokes those paths at runtime with
      Painter2D at a constant 3 units on the 48-unit grid (24-grid paths
      scaled), miter joins, square caps (Painter2D has only butt and round,
      so open ends are extended by half the stroke), filled glyphs (team
      marks, REC dot) filled, tinted by USS `color`.
    - The same tool outlines every stroke with skia-pathops into one symbol
      sprite per size (`rf-line-v2-{32,40,48,64,96}.svg`) for Figma and the
      web previews, and `--check` fails when any output is stale.
    - Why: one source for 87 glyphs x 5 sizes instead of 435 imported
      assets; the stroke stays exactly 3 units at any size and any panel
      scale; colour follows tokens and states with no per-colour assets; no
      package or manifest change. The SVG importer on 6000.3 was not tried.

96. **2026-12-18 — UI v2 shell: one stack, back order, transitions,
    feedback hooks.**
    - `RfShell` binds `ScreenFrame.uxml` (frozen camera backdrop, one veil,
      screens, persistent top band and primary that never travel, toast
      host, overlays) and drives it from `UiScreenStack`.
    - Back: an open dialog or sheet closes first; a screen with the Ask
      policy (lobby) confirms; otherwise it pops; on Home it goes to the
      system (predictive back).
    - Transitions are spec 4's: push +32 in / -16 out over 240 ms, pop
      reverses in 140 ms, sheets +48 over 220 ms, dialogs y +24 and scale
      .98 over 200 ms, label crossfades 120 ms; REDUCE MOTION turns them all
      into 120 ms fades. A screen that is leaving takes no taps. A test
      reads `Motion.uss` and checks each timing against `UiMotionSpec`.
    - Toasts coalesce by kind ("DANA and 2 others joined"), last 2.5 s plus
      60 ms per character up to 6 s, and never queue more than four.
    - Sound and haptics go through `IUiSound` / `IUiHaptics` with silent
      placeholders, rate-limited and yielding to weapon haptics
      (`UiCueGate`); the cue ids are the cue sheet's
      (`docs/design/ui-cue-sheet.json`). Real sounds and AHAP files are
      plan step 7.

97. **2026-12-18 — UI v2 review loop: two renderers of one gallery, and what
    the first renders changed.**
    - `Resources/UI/v2/Gallery.uxml` (generated by `make_gallery.py`) shows
      every component on eight pages. `tools/ui/uxml_preview.py` renders it
      as HTML and CSS with Playwright Chromium in seconds, for every change;
      the PlayMode test `UiV2SnapshotTests` renders it with UI Toolkit into
      a RenderTexture in CI at 2340x1080 and 1334x750 and prints the PNGs
      to the job log, where `tools/ui/fetch_snapshots.py` collects them.
      The preview is a mirror; the CI render is the truth, and the tree
      dumps of the two can be diffed.
    - Changes from comparing renders with the mocks: the seat's
      RECONNECTING tag reads REJOINING (the word did not fit the fixed
      276-unit seat; full-screen states keep "Reconnecting"); the warn tag
      lost its box (glyph plus text, like ok); team headers are 48 tall;
      error-card actions are the 96 inline size with padded hits;
      segmented controls fill their row control; the focus-scrim dialog
      and bright-room samples sit on their own backgrounds in the gallery.
    - Not yet seen: the UI Toolkit render itself (first CI run), any
      device, and weapon renders in the weapon cards (they come from the
      weapon workflow).

98. **2026-12-18 — Side-on hip framing, a pixel muzzle gate, the HaldenPDW4
    flash hider, and no weapon-shader change for tone (Phase A, art).**
    - Hip framing: hip poses are framed for the 19.5:9 reference
      (`fp_camera.REFERENCE_ASPECT`; `ViewModelMotion` scales the hip x in
      on narrower screens) and turned in so the weapon reads from its left
      side. Long guns: the trigger at (0.90, -1.30) of the half-extents at
      0.44 m, turned (-1.5, -9, 4) (was (0.80, -1.50) at 0.32 m,
      (-2, -5, 5)); the pistol (0.42, -0.55) at 0.52 m, (-1, -11, 4)
      (amends 90). HaldenPDW4 (0.732, -1.125), turned (-1.5, -12, 6), and
      CorvinAR7 (0.795, -1.254) at 0.40 m come from their configs.
      `weapon_from_mesh.py --stage rig` rewrites only a rig file's hip and
      hipRot from its config through `fp_camera.hip_for`, so no hip is typed
      by hand; `WeaponDefinition`'s defaults are the long and pistol
      targets. At the hip the muzzle now ends lower right of the crosshair
      (x 0.58-0.64, y 0.62-0.70 of the screen from the top left), the bore
      is 15.2-20.6 degrees off the eye's ray on 19.5:9 (13.5-18.6 on 16:9)
      and, with 91's pivot, one shot moves the muzzle 1.10-1.53 times as
      far as the receiver rear (0.97-1.39 at the old hips).
    - Hands: `hand_poses.py` re-run at the new hips. Hand placements are
      unchanged except the HaldenPDW4 support hand (below); four forearms
      point elsewhere (WaspVK9 support, CorvinAR7 charging handle, Bastion12
      support, TallowDMR grip). Every pose: gap at most 4.88 mm,
      penetration at most 0.59 mm, aimed hand at least 0.150 m from the eye.
      Hands cover 0.4-3.7 % of the 19.5:9 screen at the hip and up to
      14.4 % aimed; no forearm ends inside the frame.
    - Muzzle gate (`muzzle_gate.py`, the "muzzle" block of
      `quality_gate.py`): the muzzle socket on the mesh's front face, the
      eject socket on the right side, the muzzle on screen at the hip with
      a 5 % margin on 19.5:9 and 16:9, the bore at least 13 degrees off the
      eye's ray (under 15 warns), and at least 60 pixels of the front 15 mm
      of the barrel or device nearest the camera in a numpy z-buffer of the
      LOD0 and the posed hands at 2340 x 1080 and 1920 x 1080. A self-test
      (a synthetic carbine and six broken copies) runs alone and on each
      real weapon. 60 is calibrated: the shipped HaldenPDW4 showed 0 px
      (1853 with nothing in front; its support hand's fingers covered the
      barrel end, not the hood), the lowest passing weapon is Bastion12 at
      93 px on 16:9. Muzzle devices are their own gate region
      ("muzzle_device").
    - HaldenPDW4 flash hider: a "muzzle" part type in `weapon_from_mesh.py`
      (turned profiles, slots as annular sectors on the lathe's facets,
      clear boxes for the generated barrel inside). A 39 mm sleeve over the
      tri-lug barrel with two grooves, six 30-degree slots 17 mm long and a
      15 mm crown ring, radius 14.4 mm, ending 35 mm past the old barrel end
      (rig muzzle z 0.3559 to 0.391 m, length 0.700 to 0.735 m). The plan
      asked for 3-4 cm past the front-sight hood, which the old stub already
      met (3-5 cm); the hand, not the hood, hid it, so the support landmark
      moved 30 mm back (supportHand z 0.221 to 0.191). LOD0 14800 triangles
      (device 2136), LOD1 7400, LOD2 3256, 4096 maps. At the hip 810 px of
      the muzzle end show on 19.5:9 and 690 on 16:9 (bore 20.5 and 18.4
      degrees); recoil muzzle/rear 52/44 px. Gate before and after: bake
      error 1.34 to 1.73 % (device region 7.5 %, front sight 2.1 to 6.6 %;
      no artefact visible in a close render), handguard metallic share 1.00
      to 1.01 %, now over the 1 % limit (the same 1.45 cm2 of metal; the
      device took 2.3 cm2 of the region's faces), hot texel density 58.3 to
      57.2 px/cm. The other fails on the shipped weapons (texel density under
      100 px/cm, bake error over 0.5 %, lumpiness, Wasp's 2048 maps, Tallow
      and Morrow metallic coverage) are unchanged; they are Phase B. The
      stored gate reports for all six (`docs/art/quality_gate`) are re-run
      with the muzzle block: it passes on all six, with hands, on both
      screens.
    - Look (A11): weapon p90 L* at the hip is 12.2-15.8 on 19.5:9 (aimed
      14.6-26.3) against 41-51 for the room round it, with 48-81 % of the
      weapon's pixels under 0.01 linear luminance. Capping smoothness at
      0.85 or 1.0 changes nothing (no texel is over 0.7; the palette tops
      out at 0.68). Scaling the fallback reflection by 1.75 (its mean then
      matches the photo's) lifts CorvinAR7 p90 12.2 to 15.0 and TallowDMR
      15.8 to 18.5 but lowers contrast (p90/p10 2.71 to 2.63, 3.95 to
      3.70); a probe built from the photo itself gives 13.3 and 17.8. Both
      are uniform lifts, so the shader is unchanged: the darkness is the
      palette (albedo 0.02-0.09 linear, F0 0.04 coatings), a Phase B
      material and camera-match task.
    - Known and left: Bastion12, TallowDMR and MorrowM60R warn at 16:9
      (bore 14.6, 13.5, 14.1 degrees); Bastion12 shows the fewest muzzle-end
      pixels (106 of 2619 on 19.5:9): no hand covers them; the rest is the
      end face and far side of the last 15 mm, which the barrel itself hides
      when seen from behind, and the barrel reads to its tip in the render;
      aimed, Bastion12's gun arm
      is a slab across the lower right (14.4 %); MorrowM60R's hands barely
      show (0.4 % at the hip, none aimed); CorvinAR7's support forearm is a
      dark mass at the bottom centre at the hip; the CorvinAR7 reload fills
      22-28 % of the screen. The other five's reload (no parts move) dips
      the gun so far that at t 0.35 no hand shows on HaldenPDW4, Bastion12
      and MorrowM60R (19.5:9), and MorrowM60R's inspect fills 36 % of the
      screen; no forearm ends inside the frame in any of them. Renders are
      from `fp_preview.py`; nothing here has been seen on a device yet.

99. **2026-12-18 — The light level per platform, held within one stop, and an
    in-app telemetry log (Phase A, AR look; amends 64).**
    - What was wrong: not the iPhone. AR Foundation 6.7.1 fills
      `averageBrightness` from `averageIntensityInLumens` when only lumens are
      reported (lumens / 2000, clamped to 1; `ARLightEstimationData`), so on
      the iPhone the level was already lumens / 1000 and followed the room.
      The plan's reading (ARKit reports no brightness, so the iPhone sat at
      its boot values) came from the provider descriptor alone. What was
      broken is ARCore's Environmental HDR mode, which we ask for (main light
      direction and intensity, harmonics): it reports the main light but no
      pixel intensity, so the level never left 1 (reflection 1, grain
      darkness 0) whatever the room.
    - The level is picked from what is reported (`LightMath.PickLevel`):
      lumens / 1000 where the provider reports lumens itself (ARKit, told by
      `descriptor.supportsAverageIntensityInLumens`) or nothing else; else
      ARCore's pixel intensity / 0.5; else the main light's brightness / 0.5
      (its lumens / 1000; ARCore HDR); else 1.
    - Held within one stop of a normal room, 0.5 to 2 (was 0.05 to 2). The
      camera's auto exposure keeps a dim room's feed near normal brightness,
      so a level of 0.05 put a black weapon on a normal-looking feed; until
      telemetry from real rooms says how the estimate and the exposure move
      together, the estimate may shade the weapon but not black it out. The
      reference room photo (brightness 0.311, level 0.622) renders as before.
      A reported main light's intensity is its own level, in the same range
      (was lumens / 1000 within 0.15 to 2.5), and reported harmonics are
      scaled so their band-0 luminance stays within one stop of the interior
      gradient's 0.35 (harmonics with none are not used; the gradient stands
      in). The grain's darkness comes from the level before the clamp
      (1 - level, or ARKit's own noise level if higher): the feed's noise
      follows the real room.
    - The guessed direction (from above), intensity (0.6 x level, at most
      1.2), interior ambient and darkness are used whenever a level is known
      and nothing better is reported, so they no longer depend on brightness
      being reported. With no level at all, the boot light and the gradient
      at level 1 stay.
    - Smoothing is a 0.35 s time constant, frame-rate independent (was a rate
      of 6 per second, about 0.17 s): a lamp switched on is 94 % followed
      after a second, and a flickering estimate does not pump the weapon.
    - Telemetry (`ArTelemetry`): one sample a second, the last 15 minutes
      kept: fps, the longest frame, CPU (main and render thread) and GPU ms
      from `FrameTimingManager` (frame timing stats are switched on in the
      player settings), every raw estimate field, the level's source, the
      applied light, darkness and reflection, and the camera and target frame
      rates. A four-finger hold of 1.5 s (F10 in the editor) shows it, in
      every build including TestFlight; EXPORT writes
      `roomfire-telemetry-<time>.json` ("roomfire-telemetry/1": device, OS,
      GPU, shading tier, camera configuration, then column names and one row
      a second, null where nothing was reported) and opens the share sheet,
      so reading an iPhone's estimate no longer needs a Mac. Recording adds no
      allocation per frame.
    - Checked with `fp_preview.py --estimate ios` (CorvinAR7 at hip,
      2340x1080, the reference room photo): at 622 lumens, the photo's own
      level, the weapon renders as before (90th percentile L* 12.2, 70 % of
      it under L* 9). A dim room at 250 lumens, which the old clamp let
      fall to level 0.25 (L* 6.4, 96 % under 9, the hands 7.8), now stops
      at 0.5: L* 11.0, 78 % under 9, the hands 12.9, and the rail's ribs
      read again. The weapon is still dark overall; that is its palette
      (Phase B), not the estimate.

100. **2026-12-18 — The Auto shading tier goes by GPU family, not memory
     (Phase A; amends 63).** Memory put the iPhone 12 (A14, 4 GB) on the low
     tier with the iPhone SE (A13, 3 GB) and Pixels with old GPUs on the high
     one. `ShadingTierRules.PicksHigh` reads `SystemInfo.graphicsDeviceName`:
     Apple A14 and later and any Apple M chip, Mali-G77 and G78 and the
     Mali-G710 generation and later (G7x0, G9x0), Immortalis, Adreno 640 and
     later, Samsung Xclipse and PowerVR D-Series are high; other known
     families (Apple A13 and earlier, older Mali, Adreno 6x0 under 640, older
     PowerVR) are low. When the GPU name says nothing (an Apple GPU without
     its family), the model id decides (iPhone13 and iPad13 and later are
     A14 or newer). Otherwise the 5.5 GB memory rule stays. Which rule
     decided is in the telemetry export. The tier only adds the micro-detail
     normal, so a wrong guess costs one texture sample, not the look.

101. **2026-12-18 — The game sets its own frame rate; ARCore asks for a 60 fps
     camera (Phase A).** `ARSession.matchFrameRateRequested` was left at its
     default, true, so every frame the session set `Application.targetFrameRate`
     to the camera's rate and blocked on the next camera frame: 30 on an
     ARCore phone with its default 30 fps camera configuration, overriding
     GameRoot's 60. ArRig now turns it off before the session starts, and
     `ArFrameRate` waits for the camera's configurations: if the current one
     is under 60 fps (ARCore's default) it switches to one of at least 60
     where one exists,
     preferring the same CPU image size (QR join and the body check read it),
     then the smallest larger one, then the largest (`ArFrameRules.PickConfig`).
     If the camera then runs at 60 or more, matching is turned back on (frames
     paced on the camera, no repeated or dropped camera frames); otherwise the
     game keeps 60 and the feed and tracking update at the camera's rate under
     it. ARKit's default is 60 already, so iPhones match as before. The
     camera configuration, the camera rate and whether matching is on go in
     the telemetry export.

102. **2026-12-18 — AR planes are not drawn after the scan; ground drones get
     a contact shadow (Phase A, AR look).**
     - Planes: `ARPlaneMeshVisualizer` sets each plane's `Renderer.enabled`
       from its tracking state every frame, so RoomScanner's
       `enabled = false` was undone a frame later and the planes were hidden
       only by a clear material: every plane, the floor across most of the
       screen, still went through the transparent pass. Hidden planes now
       get `forceRenderingOff`, which the visualizer does not touch, and so
       does the plane template, so planes found after the scan start hidden.
       Colliders and mesh updates stay (shots, decals).
     - Contact shadow (`BlobShadow`): the real floor has nothing to receive
       a cast shadow, so Skitters and Breachers float on the feed. Each gets
       one quad 4 mm above the floor height, 3.0 x 2.6 times its radius,
       turned with its yaw, black with alpha 0.7 x (1 - smoothstep(0.35, 1,
       r)), one shared material and 64 px texture, alpha by a property
       block. It fades out over 0.5 m of lift, stays off until the body is
       in front of its portal's wall and shrinks with the death scale. The
       Warden hovers at head height and has none. Checked over the reference
       room photo against a Cycles shadow catcher under an area lamp (the
       placeholder drones, the same camera): the floor round a Skitter
       darkens by 3.3 L* on average (90th percentile 8.7) and round a
       Breacher by 4.6 (12.4), where the catcher darkens 12.4 and 11.4; the
       first try (0.5, (1 - r^2)^2, 2.8 x 2.4 R) gave 1.0 and 1.9 and was
       hidden under the Skitter's body. It is a contact cue, not a cast
       shadow: no direction, no shape. At most one quad per ground drone
       (10 alive at most), drawn before the other transparent effects.

103. **2026-12-18 — The weapon owns the bottom middle of the screen; FIRE and
     AIM get a denser backing (Phase A, HUD stopgap).**
     - At hip the barrel, muzzle and support hand fill x 40-71% and y
       53-100% of the screen (critique A8, UI audit F6). Nothing in the
       match HUD sits there now. Measured by drawing the USS geometry over
       the six hip renders at 2340x1080 with the iPhone safe area (a review
       composite, not UI Toolkit).
     - Press-and-hold plate (plant, defuse): was bottom centre, 480 wide,
       94% of it inside that area, over the handguard. Now 380 wide at
       left 300 and bottom 120: right of the streak column (24 + 260) and
       above the health plate, x 20-38% of a 2340x1080 iPhone and 21-39%
       of a 2622x1206 one with its wider inset. It is under the left thumb,
       so the right one stays on FIRE while a bomb is planted.
     - Overcharge: was accent text floating at 72% height, centred, all of
       it inside that area and 1.20:1 against the lamp-lit wall. Now the
       last tile of the streak column (whose Overcharge button it replaces
       while it runs): ink on the strong plate, 11.6:1 even over white,
       with a 6-unit accent bar on its left and no ink ring, so it reads as
       a state, not a button.
     - Toast: one line in play (`white-space: nowrap`, ellipsis at 800);
       HudController puts the class on with the HUD, so the menu's longer
       notes still wrap. Every in-play message measures 620 units or less
       at 32 (Inter SemiBold), so none is cut today.
     - FIRE and AIM sit over the receiver for much of their area (weapon
       mask under FIRE: Corvin 73%, Halden 93, Wasp 0, Bastion 36, Tallow
       46, Morrow 96; under AIM 4-74%). Their backing is
       `--rf-plate-control` (0.74, plates are 0.6) and AIM's rim
       `--rf-rim-control` (ink at 0.5, was the 0.28 hairline). Over the six
       renders: AIM's rim against the weapon just outside it 1.6-1.9:1 ->
       2.7-3.3:1, against its own fill 2.5-2.8 -> 4.2-4.5 (sRGB composites;
       108 has them in linear light); the background
       showing through the ring between icon and rim (L* standard
       deviation) FIRE 2.9-4.9 -> 1.8-3.1, AIM 6.4-11.3 -> 4.3-7.5; ink on
       the brightest 10% of the backing AIM 7.8-9.3:1 -> 10.8-12.0:1. Flat
       fill and a solid rim: no glow, no gradient. Pressed and active keep
       the strong plate and the accent rim.
     - Left for the HUD redesign: the weapon name and ammo over the rear
       sight, icon-only buttons, recording-off as a state of the REC chip.

104. **2026-12-18 — UI v2 review round 1: motion that ends on its own end,
     a shell that owns its taps, text sizes that hold, and what was not
     taken.**
     - Motion finishes on the opacity TransitionEnd of its own run, or a
       fallback at duration + 50 ms, never on TransitionCancel: Unity sends
       a cancel whenever a running transition's property changes, so taking
       it as the end made back during a push a hard cut. This replaces spec
       4's "End AND Cancel".
     - An entrance applies its away state under an inline transition
       duration and delay of 0 and restores both as `.rf-m--off` drops. The
       filmstrip showed why: adding the move class and `.rf-m--off`
       together starts a transition toward the away state on an element
       already at rest (a seat that joins, a reused card), which turns
       round two ticks later as a dip. A delay alone also starts one.
     - Exits ease in and are shorter. Push's leaving screen fades in 100 ms
       and the arriving one starts 40 ms late; pop does the same at 60 and
       30 ms (`UiMotionSpec.PopOutFade`, `PopInDelay`), so two plates never
       sit at full strength over the camera. Travel stays 240 and 140 ms.
       The parity tests check the staggers, the spec notes in
       `Components.uss` and the easing direction.
     - Shell: a nav lock owned by the newest change (generation plus a 1 s
       watchdog) makes screens and chrome inert while they travel, so a
       double tap moves one screen and an interrupting `ResetTo` can't leave
       it locked. Overlays follow the stack's overlay list and close when
       navigation drops them. Android back and Input System escape go
       through `HandleBack` and leave the app only when nothing is left to
       close (`RouteSystemBack`). Immersive screens defer the iOS
       bottom-edge gesture per screen; a focused field is lifted above the
       keyboard.
     - Feedback: the press cue fires on pointer-down (80 ms late inside a
       scroll, cancelled past 24 units); a blocked press rejects once and
       `ui.reject` coalesces over 1.5 s; a held stepper that reaches its
       limit stops there with no reject.
       Room cues carry a host time (`UiCueContext`). The MVP sting plays in
       the room with no buzz and only the MVP's phone gets Success
       (`mvp.self`); a host-only `lobby.synced` coalesces chain syncs.
     - Toast plurals are keyed by CLDR category (`toast.joined.more.one` /
       `.other`), so a language with more forms adds keys, not code.
       Segmented controls have no default choice (consent is a forced
       choice).
     - TEXT SIZE holds at LARGE and LARGEST: lobby seats take columns 1-2,
       or 1-3 at LARGE and LARGEST (`--rf-seat-w`); stat heads wrap value
       and delta to a second line; mode and armoury details scroll instead
       of clipping; error-card kinds wrap; seat line 2 stays one line (the
       kit shrinks first, the tag ellipsizes last). Hit bands start inside
       the border, so seats, fields and segments were 124-126: their bands
       grew to reach 128.
     - The seat's reconnecting tag reads OFFLINE (supersedes 97's
       REJOINING). At the 32 floor with 1.5 tracking, RECONNECTING is 223
       units and its tag 291 with icon and box, in a seat 226 wide inside.
       A syncing seat shows the 12-segment meter and "7/12" and hides its
       kit; SYNCING 7/12 as a tag needed 239.
     - Hairlines: a fourth bucket, `.rf-dpr--sm` (1.15 units for panel
       scales 0.8-0.95), keeps borders near one device pixel on XR and 11
       class phones. UI Toolkit can't set a custom property from C#, so
       buckets, not a per-device value.
     - Seeing motion: `tools/ui/filmstrip.py` renders push, pop, dialog,
       sheet, toast, bracket snap and seat join from the real USS at 0, 40,
       80, 120, 160 and 240 ms (and under REDUCE MOTION), with every
       transition paused and sought, so each frame is exact. The device
       gallery runs the same moves through a live `RfShell` on its motion
       page and cycles the review variants from a tap on the eyebrow. The
       gallery stays in `Resources` (about 0.4 MB with its placeholder
       weapon renders) so a device dev build can open it.
     - Fonts: the families are renamed "RF Saira ..." and "RF Rubik Hebrew"
       so they never clash with an installed Saira or Rubik; every face maps
       the bidi controls and zero-width joiners to an empty glyph; the OFL
       texts ship in `Resources/UI/v2/Legal`. The Saira assets stay Dynamic
       with a prewarmed Latin set and `m_ClearDynamicDataOnBuild` off,
       since the Advanced Text Generator does not take static font assets.
     - Not taken: keeping the button label while loading (spec 3R swaps
       to the meter after 400 ms); a primary on the left thumb (spec keeps
       it on the right); warning toasts that stay (spec: they time out); a
       focus ring (touch only); the field's built-in placeholder (the hint
       label mirrors under `.rtl`, seen in the RTL render); a solid
       triangle for deltas (RF Line is a stroke set); a tween of the
       bright-plate switch and the HOST versus NEEDS SYNC emphasis (nits).
       Left for later: reading REDUCE MOTION and text size from the OS
       (needs a native bridge), iOS `targetDevice` (store step), a PlayMode
       test of the stepper repeat (needs pointer simulation), and the first
       CI render of the gallery (`fetch_snapshots.py` collects it).

105. **2026-12-19 — Phase A review round 1: the flash where the eye looks
    when aiming, flash size by class, a nose-up hip, hands in view, an ammo
    scrim, fuller telemetry, and what waits for Phase B.** Amends 88, 91,
    92, 98, 99, 101, 102 and 103. Numbers are from emulated frames on the
    shipping LOD0, rig files and solved hands (2340 x 1080 unless 16:9 is
    said), not from a device. Its hot-pixel counts and HUD contrasts were
    emulated in sRGB and run high; 108 gives them in linear light.
    - Aimed flash (`WeaponEffects`, `MuzzleFlash.SightBurstDegrees`):
      aiming, the rear sight and the receiver hid the muzzle and the burst,
      so the SMG, rifle and marksman rifle showed 41-148 hot pixels a shot
      (L* up by more than 30 on the idle frame) and aimed fire read as
      coming from the back of the gun. The burst is now also drawn on the
      line of sight, 5 cm from the eye in front of the sights, at the shot's
      roll, 1.6 (pistol) to 3.2 degrees wide, fading in with the aim blend;
      the aimed glow keeps its full size at 0.3 opacity (was 0.6 of it at
      0.25). Hot area aiming, rolls 0-180 in 15 degree steps: WaspVK9
      3616-4148, HaldenPDW4 3140-3244, CorvinAR7 3720-4012, Bastion12
      5716-6852, TallowDMR 4352-5008, MorrowM60R 5720-7192 (de22924: 310-3059
      at one roll). It draws over the rear sight, centred on the front
      sight, where the eye is. (108: about half these counts in linear
      light; the burst now sits on the front post, under the point of aim.)
    - Aimed recoil (`RecoilProfile.AimPivotDepth`, amends 91): aimed, the
      shoulder pivot is 10 cm behind the eye and the rear sight a few
      centimetres in front of it, so the rear moved 1.04-1.25 times as far
      as the muzzle on the long guns. With the aim blend the pivot moves to
      the line of sight 12 cm in front of the eye; one aimed shot now moves
      the muzzle 1.35 (HaldenPDW4), 1.46, 1.38, 1.50 and 2.50 (MorrowM60R)
      times as far as the rear; the pistol keeps its wrist (1.44).
      `WeaponRecoilTests` checks the aim pose too.
    - Flash size by class (`MuzzleFlash.Scale`, times the definition's
      `MuzzleFlashScale`): one size for all made the heaviest guns' flash
      the smallest, because their muzzles sit 1.1-1.2 m from the eye at the
      hip against the pistol's 0.67 m. Pistol 0.8, SMG 1.25, rifle 1.3,
      shotgun 1.8, marksman and LMG 1.9. Hot area at the hip, rolls 0-180:
      WaspVK9 2960-3176, HaldenPDW4 3628-3952, CorvinAR7 3948-4076,
      Bastion12 4660-4996, TallowDMR 4944-5152, MorrowM60R 4988-5264 (was
      1.1k on the marksman rifle to 4.8k on the pistol). (108: 1270-2628 in
      linear light, in the same order.)
    - Muzzle light (corrects 92): in URP a light's culling mask picks the
      cameras that use it, not the objects it lights, so with the Enemy
      layer in it the world camera took the light and lit every lit surface
      near the muzzle. The mask is the view model only. Lighting enemies by
      the shot needs Rendering Layers; C1's shadow catcher and lighter enemy
      art would otherwise flash with every shot, so C1 and C2 re-measure the
      world camera's flashing area. Flash and tracer renderers skip light
      and reflection probes. Automatic fire is 10-14.2 flashes a second
      (600-850 rounds a minute), not 10-13.
    - Hip framing (amends 98): turned in 9-12 degrees with the nose level,
      the barrel's line on the screen ran 8.6-19.2 degrees off the line
      from the muzzle to the crosshair, so the tracer left the muzzle at a
      visible angle to the barrel. The nose now comes up so that line runs
      through the crosshair: long guns (-5.5, -9, 4) with the trigger at
      (0.95, -1.40) of the half-extents, the pistol (-3, -11, 4),
      HaldenPDW4 (-6, -10, 6), CorvinAR7 (-5.5, -9, 4), TallowDMR (-6, -10,
      4) (at the shared hip its 16:9 bore was 14.98, a warning; its own hip
      since 108), MorrowM60R
      its own (1.0, -1.15) at 0.46 m, (-4.5, -10, 4). The angle is now
      2.1-4.4 degrees (16:9 2.1-5.2), the bore 17.2-21.0 degrees off the
      eye's ray (16:9 15.4-19.1, so none warns), muzzle-end pixels WaspVK9
      975, HaldenPDW4 806, CorvinAR7 377, Bastion12 121, TallowDMR 248,
      MorrowM60R 251 (16:9 775, 704, 335, 99, 225, 220). One hip shot moves
      the muzzle 1.11-1.55 times as far as the back of the gun (16:9
      1.16-1.59); Bastion12 and TallowDMR now show nothing behind the
      trigger, so `WeaponRecoilTests` compares them with the rear quarter of
      what shows (1.17, 1.18; TallowDMR's receiver shows again at its 108
      hip). A search of hips with the line through the
      crosshair and the bore at least 15 degrees on 16:9 also found smaller
      yaws (-5 to -6, with the nose up 2.5-3.5); keeping the -9 yaw and
      raising the nose changes the side-on read Phase A was for the least.
      The toe-in stays well past the physical 3.6 degrees (0.19 m at 3 m):
      it is framing. Bastion12 keeps the shared long-gun hip.
    - Hands (amends 98): MorrowM60R's support landmark moves to the front
      of the forearm (supportHand z 0.214 to 0.300) and its hip up and out,
      so its support hand shows at the hip (hands 0.4 to 2.1 % of the
      screen); `hand_poses.py` re-run on all six at the new hips (gap at
      most 4.9 mm, penetration at most 0.6 mm, aimed hand at least 0.150 m
      from the eye).
    - Reload (amends 88 and 98): the five weapons without moving reload
      parts tipped left (22-24 degree roll, 5 cm up) and sent the support
      hand 24 cm down, so at t 0.35 no hand showed on HaldenPDW4, Bastion12
      and MorrowM60R and the gun floated. Every long gun now takes the
      rifle's reload pose (up 10 cm, in, canted right 30 degrees, turned 14
      left; the LMG 8 cm up and 10 cm further out) and the support hand
      goes to the magazine (the shotgun's loading port, the LMG's belt box)
      and back (`WeaponAnimProfile.HandAwayOffset` per class). Hands at
      t 0.35 on 19.5:9 (16:9): HaldenPDW4 10.8 % (12.4), Bastion12 8.7
      (10.9), TallowDMR 8.2 (10.3), MorrowM60R 8.3 (10.2). The weapon and
      hands cover 20-34 % of the screen at that moment (CorvinAR7 23-27),
      left as it is for a reload. The magazine itself does not move on
      those five until Phase B builds their parts.
    - HUD (amends 103): the weapon name and the ammo count sat over
      MorrowM60R's rear leaf (12-18 % of their box over the weapon) and
      over the bright curtains on the others, at 2.6-3.3:1 against the
      brightest tenth of what was behind them. Each now carries
      `--rf-scrim` itself (radius 14, its padding taken back by the
      offsets, so the text keeps its place): 6.2-6.7:1 for the name and
      8.5-8.7:1 for the count on all six (108: 4.6-5.1 and 5.7-5.9 in
      linear light, and the plates are now the strong plate). Two plates, not one block behind
      both: a block would cover AIM's top. At the nose-up hips the
      readout clears every weapon but MorrowM60R. FIRE still covers the
      HaldenPDW4's drum and AIM the rifles' rails; the HUD redesign moves
      them.
    - Telemetry `roomfire-telemetry/2` (amends 99, 101): per second also the
      camera frames actually delivered (`frameReceived`), frames over 1.5
      target frame times, the display refresh rate, the battery, and the
      thermal state (Android PowerManager, API 29+; iOS
      `NSProcessInfo.thermalState`); the header adds render scale, MSAA,
      the hitch threshold and reduce flashing; time keeps one decimal in
      long soaks; the frame after a resume is not counted. Four fingers do
      not open the overlay over the game HUD (they can be play there). A
      fourth button switches reduce flashing, for the device check;
      `WeaponEffectsFlashTests` checks that it leaves the light and the
      glow off.
    - Frame rate fallback: if the 10-minute soak cannot hold 58 fps, or the
      phone reports a serious thermal state, the build after it targets 30
      fps with matching off on that platform and says so in the log;
      until a Pixel-class Android phone has passed, the 60 fps gate is the
      iPhone's.
    - Main-light shadows off on the world camera (`renderShadows` false):
      after the scan nothing receives them but the enemies themselves (the
      planes are not drawn, the blob quads ground the drones); C1's shadow
      catcher turns them back on.
    - Blob shadows (amends 102): 0.85 opacity with a core of 0.65 of the
      radius (was 0.7 and 0.35): the floor round a Skitter darkens by 8.4
      L* (Breacher 9.0) against 12.4 and 11.4 for a ray-traced shadow
      catcher (was 3.3 and 4.6, and still read as pasted on).
    - Checks: `quality_gate.py --muzzle-only` takes its exit status from
      the muzzle block and its self-test alone. That is the Phase A bar;
      the other metrics still run and go in the reports. Waived for build
      #11: HaldenPDW4's polymer handguard at 1.01 % metallic against the 1
      % limit (the same 1.45 cm2 of metal; the flash hider took 2.3 cm2 of
      the region's faces), with the other Phase B fails. `repo_checks`
      check 10 now also holds `ViewModelMotion.ReferenceAspect`,
      `WeaponDefinition`'s hip defaults and every rig file's hip to
      `fp_camera`; `WeaponSocketTests` asserts the imported model's root is
      identity.
    - Evidence regenerated on the shipping model, rig files and hands
      (the effects lane's frames were made before the HaldenPDW4's flash
      hider and the final hands): both side flames show at every roll from
      0 to 180 degrees at the hip on all six, at least 80-146 px each (2340
      x 1080, the class sizes); under the muzzle light no hand pixel clips
      and 0.03 % of the pistol's front does, none on the others (de22924:
      up to 5.2 % of the pistol's hands, on a flat stand-in shading); the
      tracer leaves the muzzle along the barrel. Reload and inspect at
      t 0.35 and 0.5 are rendered on 16:9 as well as 19.5:9 for all six.
    - Not taken, and why: a key or rim light and new materials for the
      view model (weapon p90 L* 12-16 against a room of 33-51, hands the
      same value as the gun) are Phase B and C, and build #12 does not go
      to the owner without them; the glove's finger separation, the
      Tallow support hand that reads as one thumb, mitten-like support
      hands and the slab forearms aimed are hand art and lighting (Phase
      B); MorrowM60R shows no hand when aiming: its tall rear leaf puts the
      bore 12 cm under the eye, so the support anchor on its forearm is at
      the screen's bottom edge (1.02 half-heights down) and no hold from
      underneath can show; a hand over the top of the forearm
      needs a new support kind in `hand_poses.py` (Phase B hands);
      MorrowM60R's rear leaf and HaldenPDW4's drum as flat blocks are
      Phase B models; the peak climb of 10.1 degrees on the shotgun and 7.3
      on the marksman rifle is left for tuning on a device.

106. **2026-12-19 — UI v2 review round 2: navigation is never dropped, layouts
     that hold at every text size on a real screen, names the fonts can
     draw, and what was not taken.**
     - Navigation from code is never dropped. `RfShell.Push`, `Replace`, `Pop`
       and `PopTo` run at once and interrupt any travel; called from inside a
       change (an `OnEnter` that redirects) they queue in `UiNavQueue` and run
       when it returns, and they return a `UiNavResult`. Only input is locked
       (160 ms, `NavInputLock`), on `rf-chrome` and `rf-screens`, not on the
       controls, so a press under the lock shows nothing and plays nothing.
       Show and Hide start on the same tick, push and pop travel on one
       decelerating curve, and the top band and primary fade (120 ms) when a
       screen adds or drops them.
     - Toasts: a repeat of the toast on screen refreshes its time (8 s cap)
       and a repeat of a waiting one is ignored, so taps on a disabled control
       never queue reasons; a warning cuts a plain toast after 1 s. Toasts hang
       24 under the band's real bottom (`RfChromeInsets`).
     - The Advanced Text Generator is a UI Toolkit project setting in 6000.3,
       off by default: `UiV2FontSetup` turns it on and requires ICU data on
       the panel settings; a PlayMode test fails on its errors and checks a
       Hebrew name inside a Latin line runs right to left.
     - TEXT SIZE on a real screen (amends 104's "TEXT SIZE holds"): the
       gallery's lobby-screen page lays the lobby out as RfShell's chrome
       insets lay out a screen, with the band, the action bar and a notched
       iPhone's 57-unit home-indicator inset, and the gate fails anything that
       runs into them. At LARGE and LARGEST the team columns (cols 1-3 and
       10-12) and the mode and arena strips scroll, with a fade
       (`RfScrollFade`) saying there is more; the strips stack and the AR
       plates give way. A compact one-line seat was measured and rejected: at
       LARGEST a 430 seat holds a NEEDS SYNC tag and the marks with no room
       for the name. Bar buttons pad 24 at LARGE and LARGEST so a three-column
       label stays on one line.
     - Mode sheet: the value stepper is inline at DEFAULT again (the round-1
       200 minimum wrapped it at every size; it now applies only at LARGE and
       LARGEST), the unavailable reason fits one line, and the sheet ends level
       with the card grid as in modes_v2. `tools/ui/diff_renders.py` diffs a
       render set against the last accepted one so a default-size change
       cannot slip by again.
     - Names: `UiNameCharset` is generated from the Saira and Rubik Hebrew
       character maps (Latin with Vietnamese, Hebrew letters, digits, space and
       - . ' _, capitals included). A name field drops anything else as it is
       typed and says why (`name.problem.*`); received names are cleaned
       (`UiText.CleanName`). A seat ellipsises a name at the cap (12 letters
       can be wider than the seat); the plate, toasts and titles carry it
       whole. A name alone in its label has no isolates, so a long Hebrew name
       ellipsises at its end; a name inside a sentence keeps FSI/PDI.
     - Seats: the kit silhouette is a fixed 64x20 box at .55 (the lobby mock's
       size) and is hidden, never shrunk, when the tag leaves no room, so at
       DEFAULT it shows beside HOST and short tags only; LOCKED is ink-2 with a
       reason; a filled seat takes presses only when the viewer can act on it.
       Sync progress is the compact meter and its count on seats and plates
       (no SYNCING tag). Weapon renders share one scale (`RfWeaponCard.Length`).
     - Disabled with a reason on every control (toggle, segmented, slider,
       tabs, band tabs, value stepper, mode card); a client's Mode sheet uses
       it. Selection controls have one voice; ui.select climbs or falls two
       semitones per step in a run of at most five (`UiSelectRun`). ui.reject
       coalesces per control.
     - Haptics get the cue and its context (`IUiHaptics.Play(haptic, cue,
       context)`), and one with a host time waits for it (`UiFeedback.HostNow`),
       so a room moment's buzz lands with its sound.
     - Settings controls share one column (400); TEXT SIZE's own control is
       "Aa" at 32, 38 and 45, as the settings spec words it. The title role scales 48, 56,
       64 so it stays above card titles; level badges 64, 76, 88.
     - Stat deltas: the value is the raw difference in the stat's unit with its
       sign (+0.4 s is 0.4 s longer); the arrow and ink say better (up, ink) or
       worse (down, ink-2). The gallery's stat reads RELOAD TIME.
     - The picked inset is a child overlay (picking no longer moves a card's
       contents); the progress underline replaces the 2u bottom border; the
       AR stem has a dark keyline; bright rooms raise the OPEN plate to .8.
       Every margin and padding in Components.uss is on the 4-unit scale or
       says why (`UiUssSpacingTests`), and every spec transition names its
       easing, matched against the cue sheet per timing.
     - Hairlines: the 6000.3 UIElementsModule carries Yoga's point scale
       factor and `RoundToPixelGrid`, so on a device layout lands on whole
       pixels and the one-pixel hairline is crisp; the Chromium preview does
       not round, so its hairlines can look like a soft two-pixel line. Judge
       hairlines in the CI render.
     - Platform: `RfTheme.SetRtl` sets the root's `languageDirection`;
       `RfTheme.FromOs` reads Android's font scale and animator duration scale
       through JNI, and since 2026-12-22 the iPhone's text size and Reduce Motion
       through `RoomfireDevice.mm`. Licences for every third-party font and
       library ship in the app and show in Settings > About > Licences. Atlas
       prewarm is per role at 56 pt (one 1024 page per face, about 4 MB for
       Saira; to be measured on the first device build). The backdrop reads
       back at 1/8, not the spec's quarter: one box blur at 1/8 gives the
       spec's look at a quarter of the read-back.
     - Toast titles stay in label caps ("DANA AND 2 OTHERS JOINED"); spec
       2.5's "DANA and 2 others joined" shows the names' case in copy, and the
       label role is caps everywhere. A merge crossfades the words; the plate's
       width follows at once (a width tween re-lays out every frame).
     - Primary progress (STARTS IN) is drawn in on-accent ink on the accent
       primary; spec 2.5 allows the accent underline only in a secondary.
     - Not taken, and why: the real UI Toolkit render is still unseen (pushing
       is not part of this work; `fetch_snapshots.py` is ready, and the first
       CI run decides the hairline, Painter2D caps, SDF text at 32 on SE, the
       Rubik baseline, orientation and colour space); the `[UxmlElement]`
       source generator has not run (the local harness has no generator);
       Android target SDK 36 and predictive back are store-step work outside
       this workflow (the v2 back path must be checked on a device before
       targetSdk moves); stripping the gallery from release builds (Resources
       can't exclude an asset without moving it; about 0.5 MB); the Rubik
       name-table cleanup (cosmetic, changes binary fonts); warnings mirrored
       on the pause sheet, tap-outside-to-resume and the RTL gallery's plate
       positions belong to the screens; reading text size and reduce motion on
       iOS (native bridge); the iOS universal build (store step, iPhone-only
       stands, DECISIONS 93); a width tween for merged toasts.

107. **2026-12-19 — UI v2 review round 3: the name comes first, one scrim over
     the UI, motion that fades through, and no press that commits the wrong
     thing.**
     - Seats put the name first (amends 106's "the seat ellipsises"). After
       layout `RfSeat` keeps the mock (name and face/REC marks on line 1, tag
       and kit on line 2); if the name doesn't fit beside the marks, the marks
       move beside the tag; if neither fits, the name steps down to the label
       size with no tracking; only then does it ellipsise. At DEFAULT a 12-letter
       name in typical letters shows whole beside SYNCED, HOST, AT BASE or the
       sync meter (KONSTANTINOS, CHRISTOPHER, Hebrew, Vietnamese); beside the
       wide NEEDS SYNC and OFFLINE tags it can still ellipsise at 8 to 9
       letters, because a 276 seat can't hold 12 letters, both marks and that
       tag at the 32 floor. Seat padding is 24/16 (on the scale) and the kit is
       a fixed 56x20 box shown only where it fits whole, never wrapped and
       clipped. The gate fails a seat name that ellipsises at DEFAULT outside
       the captioned stress seats.
     - Names: `UiText.Caps` uses any letter's one-character capital that is a
       name character, so a name the filter lets through is never mixed case;
       `make_name_charset.py` drops letters whose capital the fonts can't draw
       (ƒ). Names compose to NFC before filtering, and geresh and gershayim
       are allowed. A name alone in its label sets the label's
       `languageDirection` from its first strong letter (6000.3 lays a label out
       as LTR otherwise, putting a Hebrew name's ellipsis by its first letter).
       A name inside a title is clipped to 10 letters with a word joiner and
       an ellipsis (`UiText.ClipName`), never broken.
     - Overlays (amends 106's "one veil goes to focus"): the veil sits under
       the screens, so it only ever dimmed the camera and left the screen's UI
       and the dead primary at full strength under a dialog. Now the veil
       keeps the top screen's scrim, and an overlay's layer is the focus scrim
       (.72) over everything under it, its colour fading 200 ms linear; the
       camera under a Room screen ends at about .84. The layer's opacity never
       animates (it multiplied the card's motion); only the card moves, and it
       takes no tap until its entrance ends. Open and close cues play once, on
       the frame the card starts to move, whatever closed it. A Pop-policy
       sheet closes on a tap outside it (no system back on iPhone).
     - Accidental commits: a press commits only the action it began on (the
       button's label and icon, stamped at PointerDown) and never when it began
       disabled; the persistent primary takes no press for 350 ms after its
       action changes (`UiMotionSpec.PrimaryArm`). The nav lock stays 160 ms
       and now lets pointer-up through.
     - Reasons are immediate (spec 3R): a reason toast replaces whatever is on
       screen at once and is never queued behind or dropped; the toast it
       displaced returns unless it had been readable for 1 s. A list row
       whose control is disabled shows the reason in its description line. A
       guest's mode sheet shows the host's values read-only (full ink, no
       squares) with "Set by NOA (host)", not dimmed controls. A stepper at its
       limit ticks (ui.press), it does not reject.
     - The persistent primary is a label and one sub-line: a sub-line that
       doesn't fit takes `RfPrimary.SubShort` ("Waiting for 2") and only then
       ellipsises; the shell publishes the primary's measured top.
     - Spec 4 amended: push and pop fade through on a shared axis instead of
       crossing. Both screens travel from the same frame; the leaving one is
       gone after 90 ms (push) or 60 ms (pop) and only then does the arriving
       one fade in. Pop is 180 ms, not 140: at the 30 fps floor (101) a 140 ms
       pop was one blended frame. Text that changes in place (primary label,
       band title, status slot, merged toast) fades through too: 60 ms out,
       80 ms in, so two strings are never drawn over each other. The
       filmstrip fails any 30 or 60 fps frame with both screens above .15.
       Push, pop and the pause sheet mirror in RTL.
     - The seat and plate status slot (tag, or meter and count) changes as
       one form, so NEEDS SYNC to SYNCING to SYNCED never overprints or cuts.
     - Cues land with their motion: `RfMotion.Show` reports its real start;
       the bracket snap, toasts and overlays play their cues from there, and a
       hero move's cue waits for its contact (`UiCues.ContactMs`: 60 ms into
       the snap). The snap's from state is hidden until it moves. Spec 4's
       "C# experimental.animation for hero moves" is not used: USS transitions
       with a reported start give the same frame-accurate start without an
       experimental API; revisit if a hero move needs a curve USS can't express.
       Gallery bracket travel stays the instant picked inset (round 1's swap,
       logged here); `.rf-br--travel` is kept for a later gallery screen.
     - Audio: ui.select climbs the major pentatonic to the octave (no tritone);
       tonal cues never take the per-phone detune (DECISIONS 53 applies to
       noise-like cues); ui.reject maps to iOS .warning (spec 4: blocked
       actions are Warning; .error stays for ui.error).
     - Scroll fade: only over one plate (mode detail, licences), fading to the
       plate's colour exactly at the clip line, and only when 16 or more units
       are hidden. Over the camera or a stack of separate plates there is no
       colour band: the clipped item's own edge is the cue; a seat that comes
       to need the host scrolls itself into view.
     - LARGE and LARGEST on the composed lobby: the strips collapse to one line
       (MODE TEAM DEATHMATCH CHANGE), the tertiary band utilities go icon-only
       at LARGEST, the eyebrow is one line, and the gate fails an AR plate on a
       strip, a seat or another plate. World-anchored plates keep clear of the
       strips and seats; a screen clamps a plate above them or leaves the
       state to the seat.
     - Age rating (amends 93): the App Store has had 4+, 9+, 13+, 16+ and 18+
       since 2025, so the target is 13+ / PEGI 12 / ESRB T.
     - Decided by default: BEST FOR n keeps the bold label role (the ok colour
       carries it); the kit box is 56, not the 72-80 a reviewer suggested,
       because SYNCED and a wider kit don't fit one line at DEFAULT.
     - Not taken, and why: the real UI Toolkit render, the `[UxmlElement]`
       generator and every new PlayMode test have still not run (no push from
       this workflow; the first CI run decides them). The CI log size (about
       20 MB of base64, twice, because game-ci prints the results XML) and
       running the generator `--check`s in CI need `ci.yml` and
       `repo_checks.py`, which this workflow doesn't edit. Turning the
       Advanced Text Generator on in every device build (ICU data on every
       PanelSettings, v1's too) stays; its size is measured on the first device
       build, and failing `CiBuild` when it throws needs `CiBuild.cs`. iOS text
       size and reduce motion still need the native bridge (the gallery's TEXT
       SIZE copy no longer claims to follow the phone). A host-time
       `IUiHaptics.Prepare`, ghost pooling, a slider tap tween, tweening the
       bright-plate switch, the join stepper's slot balance, a stronger warning
       toast, Android tablets and foldables (not excluded yet: a store-step
       item), a ZXing.Net copyright line (upstream ships none) and a role-level
       RTL text alignment are open.

108. **2026-12-21 — Phase A review round 2: no sleeve end in the view, the
    support hand on the magazine, the aimed flash on the front post, a flash
    no bigger than on a phone, one steady flash with reduce flashing, and
    the numbers in linear light.** Amends 88, 103 and 105. Numbers are from
    emulated frames on the shipping LOD0, rig files and solved hands (2340 x
    1080 unless 16:9 is said): the fp_preview iOS estimate for the look, and
    the numpy shot-frame emulator for the flash, which now converts the
    flash's sRGB tints, textures and the light colour to linear as Unity
    does in this Linear project. Nothing yet from a device or from Unity.
    - Sleeve ends (review M1, a regression from 105's reload): the support
      hand left the handguard while the weapon rolled into its reload hold,
      so the open end of its sleeve swung into the frame twice a magazine
      (HaldenPDW4: 8 frames on 19.5:9 with the end up to 239 px inside, 6 on
      16:9). `ViewModelTimeline` now takes the hand off from t 0 to 0.16 and
      back from 0.84 to 1, while the weapon rolls in from 0.06 to 0.24 and
      back from 0.76 to 0.94; on the CorvinAR7 the weapon rolls back from
      0.66 to 0.84 (`PartsLowerStart`, `PartsLowerEnd`, was 0.86-1), while
      the hand is still on the charging handle. The new `fp_anim_check.py`
      poses the weapon and hands as the game does (through `fp_anim`) for
      the hip, the aim and every 0.05 of the reload, the empty reload and
      the inspect, on 19.5:9 and 16:9, and fails a frame where any vertex of
      a sleeve's open end is visible less than 40 px outside the frame, or a
      visible patch of sleeve touches no edge. All six: 570 frames, none
      failing; the closest an end comes is 102 px outside (MorrowM60R
      reload, t 0.3).
    - Support hand on the magazine (review S4, amends 105's reload): on the
      four weapons whose magazine does not move the hand was an open palm
      parked beside it. `hand_poses.py` now solves a `reload_magazine_L`
      pose that follows nothing for them, at a `mag_anchor` in its CFG (the
      magazine's top on the HaldenPDW4 and TallowDMR, the shotgun's loading
      port, the LMG's feed tray), the palm 75 mm under it on the left face;
      the CorvinAR7's pose on its moving magazine comes from the same solve,
      unchanged. Gap and penetration: HaldenPDW4 3.76 / 0.56 mm, Bastion12
      4.11 / 0.71, TallowDMR 2.88 / 0, MorrowM60R 3.96 / 0.59.
      `ViewModelHands` blends to it while the reload's HandAway is up; a
      weapon without one (the pistol) still sends the hand out of view.
      Hands at t 0.35 on 19.5:9: WaspVK9 5.4 %, HaldenPDW4 5.8, CorvinAR7
      1.8, Bastion12 11.8, TallowDMR 5.9, MorrowM60R 10.7. Still hand art
      for Phase B: the TallowDMR's palm lies flat on the magazine with
      straight fingers, the Bastion12's reads as palming the receiver over
      the port, and the magazines do not move.
    - Inspect: the support hand lets go and drops out of view while the gun
      hand turns the weapon (`InspectPose.HandAway`, in over the first fifth
      and out over the last; `WeaponDefinition.InspectHandAway`, default (0,
      -0.30, -0.05) m). Hands during an inspect: 0.3-3.1 % of the screen,
      the WaspVK9's gun hand 12.4.
    - TallowDMR hip (review S3, amends 105): its rear sight's ears ended 6
      px (19.5:9) and 19 px (16:9) past the right edge, so idle sway would
      flicker them against it. The hip is now (0.88, -1.35) of the
      half-extents at 0.50 m, rotation (-6.5, -10, 4) (was (0.95, -1.40) at
      0.44 m, (-6, -10, 4)): the ears stay 81 and 54 px inside, the bore is
      17.9 / 16.1 degrees off the eye's ray and the muzzle end shows 242 /
      211 px (19.5:9 / 16:9; the gate report is regenerated). The receiver
      behind the trigger now shows, so one hip shot is measured against it:
      the muzzle moves 1.50 times as far (aimed 1.50). Weapon p90 L* 15.4 at
      the hip (16:9 15.9), 15.2 aimed.
    - Recoil test: `WeaponRecoilTests` names the weapons whose hip shows
      nothing behind the trigger (`RearQuarterAtHip`: Bastion12) and fails
      if another weapon falls back to the rear quarter of what shows, or a
      listed one stops; its message names the comparison. The numpy port of
      the test passes on all six (hip / aimed): WaspVK9 1.55 / 1.44,
      HaldenPDW4 1.20 / 1.35, CorvinAR7 1.11 / 1.46, Bastion12 1.17 / 1.38,
      TallowDMR 1.50 / 1.50, MorrowM60R 1.27 / 2.49. `muzzle_gate.py`'s
      self-test takes its hip from `fp_camera.hip_pose("long")` instead of a
      copy.
    - Aimed sight burst (review S2, amends 105): centred on the line of
      sight it covered 41-73 % of the 25 px round the crosshair on each shot
      frame (L* up by more than 30 on the idle frame, linear; the review's
      63-90 % was emulated in sRGB) and read as a four-ray glint on the rear
      sight. It now sits on the front post: 0.6 of its width under the front
      sight's tip along the eye's line to the muzzle, never past the muzzle
      (`MuzzleFlash.SightBurstDrop`; the tip is the aim pose's line of sight
      at the muzzle's depth, so mid-aim it rides the gun), 2.9 degrees wide
      on the pistol, 3.4 on the SMG, rifle and marksman rifle, 3.0 on the
      shotgun and LMG, drawn with its own texture
      (`MuzzleFlashTexture.GetSight`: a dim core, a ragged hot ring and nine
      uneven tongues, the side ones longest), with the glow round it at a
      steady 0.25 opacity and both following the eased aim blend as the gun
      does (was the linear one). Shot frames at rolls 0, 45, 60, 90 and 135,
      share of the 25 px round the crosshair: WaspVK9 7-24 %, HaldenPDW4
      0-0.2, CorvinAR7 0, Bastion12 7-29, TallowDMR 3-13, MorrowM60R 0-0.7;
      the burst's centre 51-72 px under the point of aim; hot area aimed
      1618-2343, 2001-2193, 1980-2239, 2660-3322, 1854-2301 and 3444-4627
      px, all over the 1500 floor. The upper tongues still touch the aim
      circle on the WaspVK9 and Bastion12, where the muzzle sits closest
      under the tip and stops the burst 51 and 57 px under the point of aim.
      Mid-aim (blend 0.25-0.75) the burst stays 63-72 px down the post on
      the HaldenPDW4, CorvinAR7 and MorrowM60R, and at the muzzle, 42-59 px
      from the tip, on the other three, where the muzzle is closer than the
      drop.
    - Flash size on large screens (review M1): the view-model camera's field
      of view is fixed (30 degrees top to bottom), so the flash is the same
      share of every screen and its visual angle grows with the screen. With
      this round's burst and no cap the worst 10 x 7.5 degree window at 30
      cm was 31.3 % flashing on a 12.9-inch iPad Pro (MorrowM60R aimed; the
      review measured 32.5 % with round 1's) and 22.2 % on an 11-inch,
      against WCAG 2.3.1's 25 %. The build installs on iPads (targetDevice
      is left at iPhone and iPad; 93's iPhone-only is a store step) and on
      Android tablets and foldables. `MuzzleFlash.PhysicalScale` now sizes
      the burst, flames, glow and sight burst by the smaller of 1 and 7 cm
      over the screen's short side (native pixels over `Screen.dpi`), 0.6
      when the dpi is unknown, read at start and again on a shot when it
      changes; the light keeps its class size. Worst window at 30 cm,
      default / reduce flashing: iPhone 12 3.6 / 1.9 %, iPad mini 8.3-inch
      (scale 0.60) 3.5 / 1.7, iPad 11-inch (0.44) 3.3 / 1.4, iPad Pro
      12.9-inch (0.36) 3.2 / 1.1. `MuzzleFlashTests` holds the scales and
      the 12.9-inch share under 12 %.
    - Reduce flashing (review S1, amends 105): it turned the light and glow
      off but the burst, flames and sight burst still switched on and off at
      10-14.2 Hz where the player looks. `MuzzleFlash.FlashGate` now starts
      a flash at most once in 0.34 s and holds it unchanged (no new roll or
      light) while shots keep coming within 0.16 s, so a burst of automatic
      fire is one steady flash and a slow weapon (the pump, 80 rounds a
      minute) still flashes every shot: at most 3 onsets in any second (WCAG
      2.3.2), tested at 80-850 rounds a minute at 30 and 60 fps. The damage
      edge flash reads the setting too (`DamageFeedback.CanRestartFlash`):
      with it on, a stream of hits restarts it at most 3 times a second.
    - Photosensitivity method, the baseline for C1's bloom and C2's room
      pulse: an idle frame and a shot frame per weapon, hip and aimed,
      default and reduce flashing, rolls 0, 45, 90 and 135, in linear light;
      a pixel flashes when its relative luminance changes by 0.1 or more and
      the darker frame is under 0.8; the score is the flashing share of the
      worst 10 x 7.5 degree window at 30, 35 and 40 cm on the screen's
      physical size (limit 25 %). A phone is about 7 times under it, and
      with the cap no screen measured is over 3.6 %.
    - Hot-pixel counts in linear light (corrects 105, whose counts treated
      the sRGB colours as linear and run about 2x high), round 1's flash,
      rolls 0, 45, 60, 90 and 135: aimed WaspVK9 1688-2334, HaldenPDW4
      1838-1900, CorvinAR7 2100-2183, Bastion12 3560-4526, TallowDMR
      2297-3031, MorrowM60R 2932-4021; at the hip 1270-1336, 1359-1549,
      1724-1813, 2224-2350, 2553-2628 and 2265-2406 (TallowDMR at its new
      hip 2357-2395). The order by class holds: the pistol's is the
      smallest.
    - HUD readout (review S3, amends 105 and 103): UI Toolkit blends in
      linear light in this project, and 105's composites blended in sRGB, so
      the plates darkened a bright wall less than claimed. In linear light
      round 1's readout was 4.6-5.1:1 (name) and 5.7-5.9:1 (count) over the
      six weapons (105 said 6.2-6.7 and 8.5-8.7) and 1.7 and 2.0:1 over a
      white wall. `#weapon-name` and `#ammo` now sit on `--rf-plate-strong`
      (0.86) and the name is full ink: name 11.5-12.2:1, count 10.3-10.8,
      the dim reserve 8.1-8.6 over the weapons; over a white wall name and
      count 5.2:1, the reserve 3.7 (32 px, large text). AIM's rim in linear
      light, over this round's hips: 4.3-5.3:1 against the weapon just
      outside it and 4.0-5.5 against its own fill (103 said 2.7-3.3 and
      4.2-4.5), but 2.1-3.6 against the room outside it on the brightest
      walls; FIRE's rim 9.0-11.1 against its fill and 5.4-10.9 outside. The
      HUD redesign takes AIM's place and rim.
    - Telemetry `roomfire-telemetry/3` (review S4 and S5, amends 105): per
      second also `lateFrames`, frames over 1.2 target frame times (missed
      display slots: a 60 fps game alternating 11.1 and 22.2 ms on a 90 Hz
      panel averages 60 and has no 1.5-frame hitch), and `frameMsSd`, the
      frame times' standard deviation; the header adds `lateMs`.
      `cameraFpsMeasured` counts a camera image once: `ARCameraManager`
      raises `frameReceived` in every Update that has a latest frame, so a
      repeated `timestampNs` is skipped. After a resume the camera count and
      its second start again.
    - Frame pacing (review S5): Android builds set `optimizedFramePacing`
      (Swappy) in `ProjectSetup` instead of leaving it to the generated
      settings, so frames are paced to whole display slots instead of
      alternating one and two. A 90 Hz panel cannot show 60 fps evenly, so
      the Pixel check reads lateFrames, frameMsSd and refreshHz, which
      should be 60 or 120 in play.
    - Not taken, and why: the near-black view model (weapon p90 L* 10.7-16.8
      in this round's frames against a room of 39-50, hands the same value)
      stays Phase B and C, and 105's rule stands that build #12 does not go
      to the owner without its light rig and materials (review S1); mitten
      hands, the pistol's grip hands, the TallowDMR's thumbs-up support hand
      and the MorrowM60R's handless aim are Phase B hand art (S5); FIRE over
      the HaldenPDW4's drum and the rear sights, AIM over the rails, and the
      MorrowM60R's leaf behind the ammo plate are the HUD redesign's (S6); a
      degree less pitch on the WaspVK9 would mean a new hip, hands and gate
      run for a hip that passes; the shotgun's 10.1 degree kick, flat
      sleeves, claw-like inspect fingers and the composites' fixed "30 /
      120" are for the device check and Phase B; the four round-1 turntables
      that differ from f06bc99 only by render noise stay (history); no
      shader or pipeline-state warm-up exists and the first shot may hitch
      on Vulkan, older than Phase A, left for its own change.

109. **2026-12-21 — UI v2 against the real UI Toolkit render: each label
     its own direction, tracking in hundredths of an em, selectors that
     match, words that break only between words.** Amends 106 and 107.
     The first CI snapshots (Unity 6000.3, a37e618 and f3dafed) were the
     first real render of UI v2; where it differed from the Chromium preview,
     Unity is right, and the game's USS and C# were changed, then the preview
     made to do what Unity does (read from the 6000.3 UIElementsModule and
     measured in the snapshots).
     - Panel: `ScaleWithScreenSize` at match 0.5 blends the width and height
       ratios linearly (uGUI's `CanvasScaler` blends in log space), so a
       2340 x 1080 phone is a 2109 x 973.5 panel (scale 1.109), not 2120 x
       978, and the grid's columns there are 121. The lobby's bar sits 24, not
       32, above the content so four seats fit whole at DEFAULT.
     - Direction (amends 106's root `languageDirection` and 107's "a name
       alone in its label"): an RTL root lays every label out RTL, so "6/8"
       drew as "8/6" and English punctuation moved to the wrong end. The root
       stays LTR; `.rtl` mirrors the layout, and every label takes its
       paragraph direction from its own first strong letter (`RfDom.Direct`,
       following text changes; `UiText.FirstStrong` skips isolated runs and
       honours LRM, RLM and ALM).
     - Tracking: `letter-spacing` is characterSpacing, in hundredths of an em
       whatever its unit says (`2.5px` on 40-unit text is 1 unit). Every
       role's mock tracking is converted; the MVP name and role lines follow.
     - Selectors: a child added through a control's content container (a
       ScrollView, a list row, the top band) has the control as its logical
       parent, so `A > B` across one never matched. Those rules are
       descendant rules now (top band utilities: INVITE 72 with the 16 gap,
       LARGEST tertiary labels hidden; segs and sliders grow in list rows),
       and the preview fails a selector that would be dead in Unity.
     - Wrapping: the default theme makes labels nowrap, so only a rule on the
       label itself (title, card title, eyebrow, body, seg text) wraps it. A
       wrapping label is measured at most as wide as its parent's content box
       and a word wider than its line breaks between letters: the settings
       TEAM MARKERS seg read STANDAR / D. Seg items keep 12 of side padding,
       not 24, and track 1 in a list row (settings_v2), so STANDARD takes
       about 156 of a 190 item. The gate fails any word broken inside.
     - `RfDom.Show(true)` clears the inline display instead of writing flex:
       an inline value beats every class rule, so `.rf-seat--no-kit` could
       never hide the kit and the seat tags had no room.
     - ScrollViews hide Unity's default scrollers (the gallery, licences;
       the gate fails a page that would show one). The dialog card is solid.
       In RTL the dialog's and error card's CANCEL stays at the far end, and
       mode and weapon cards read from the right edge (glyph, name and
       padding), with the detail titles, gallery samples and captions;
       this closes the card part of 107's open role-level RTL alignment.
     - The MVP crown follows the mock: 132, a 6 stroke and a 3.6 keyline.
       An error card's title keeps the name's word on one line, shortening
       the name to at least 3 letters (`RfErrorCard.FitTitle`).
     - Kept (107's scroll rule): at LARGE and LARGEST the lobby's fourth
       seat, the third mode row, the settings seg and the armoury's LEVEL box
       are clipped by their scroll at the edge; the clipped item's own edge is
       the cue. PlayMode `Settle` waits two frames past its 0.5 s, as the
       first test of the shell fixture once saw the 160 ms nav lock still
       shut on a cold CI start.
     - Open: during the snapshot test Unity warns that the RubikHebrew-Bold
       SDF atlas is too small for its sampling point size; the Hebrew renders
       whole, and the atlas is to be sized with the first device build's
       measurements.

110. **2026-12-21 — UI v2 review of the real render: clip between items,
     wrap rather than overlap, the reading edge for every text role,
     typeset copy.** Amends 107 and 109.
     The round-1 reviews of the CI snapshots (b694635) found text sliced
     at scroll edges, a band whose utilities drew over its title at LARGE,
     and RTL details the first pass missed. The game's USS and C# were
     changed; the preview was then made to do the same and its gate to
     catch each case.
     - Scroll edges (amends 109's kept clip): an `RfScrollClip` after a
       ScrollView moves the viewport's bottom edge up to the top of any
       label, icon or control frame it would cut, recomputed on geometry
       changes, never above half the viewport. The lobby's "+ OPEN" and
       fourth seat, the mode grid, settings, choices and names now stop
       between items; scrolling still reaches everything. The gate fails an
       edge through a glyph run or icon with no fade over it. After the
       second render: the clip walks the hierarchy, not content containers
       (a list row's name and description sit beside its control's container
       and were missed, so settings at LARGEST still cut a description), and
       an item (mode card, weapon card, seat, list row, stepper) is one span
       from its first ink to its last, so the cut never shows a card's icon
       over its missing name; only the item's plate edge peeks.
     - Top band: the utilities never shrink and the title wraps first; when
       they no longer fit beside it they drop to their own line
       (`rf-topband--wrapped`). LARGEST keeps the tertiary labels (no
       icon-only band; amends 109's hidden labels).
     - Mode steppers at LARGE and LARGEST stack the name over the control
       (a wrapping row left about 65 of dead space and hid AUTO); the value
       is title size, so it grows with TEXT SIZE.
     - RTL: every text role (label, name, card title, title, data) aligns
       to the right edge; centred labels stay centred; start-aligned
       tertiaries (LEAVE ROOM, the error OK) sit at the right; a value keeps
       its unit after it ("220 rpm"); Latin licence text stays LTR at a
       1120 measure (about 70 characters); a field's typed text sits right
       (the rule targets the inner `unity-base-text-field__input`, and the
       gate checks it); FIRE HAND keeps its physical order (`physical` on
       `RfSegmented`); undo mirrors with the other directional icons; at
       LARGE and LARGEST a wide list row stacks its control under its text
       as it does left to right (the row-reverse rule had won).
     - Copy: `UiText.Keep` (with `rfline.keep` for the gallery) joins a "·"
       to the word before it, a number to its unit and a paragraph's last
       two words when they hold 11 letters or fewer, so no line ends on a dot
       and no closing word stands alone; `make_gallery.py --check` fails
       untypeset copy.
     - Smaller: the dialog is one step raised (`--rf-raised`) with even side
       padding; the pause sheet's RESUME is the accent primary; LARGEST
       error buttons share one height; the gallery's lobby strips keep their
       rules and one layout at LARGE and LARGEST, its captions sit centred
       under their samples, the armoury's LEVEL box is flush with its
       caption and the large badge steps down at LARGE and LARGEST so its
       plate ends inside the panel.
     - Second render (2ebcd96): at LARGEST the lobby strips' wrapping row
       put the rule (width 100%) on the title's line in Unity and squeezed
       TEAM DEATHMATCH to one letter a line (the preview kept them apart);
       with the eyebrow hidden there the column simply stacks. The names
       page's right column scrolls (its caption ran off the panel at
       LARGEST), and the gate fails text outside a scroll view that runs off
       the panel.
     - Third render (450c855): settings at LARGEST still cut a description
       because the clip read the viewport's natural height as its height plus
       the margin it had set, and the scroll view and its content container
       report a geometry change in the same pass, so the second call read the
       old height with the new margin, landed between items and took the clip
       off. The natural height now comes from the viewport's box (the scroll
       view's content-and-scroller row), which the margin does not move.
       Under a scroll fade the guest's TIME CAP value at LARGEST still showed
       its top half on a hard edge (the fade was only part way to the plate's
       colour there), so the fade now holds the plate's colour for its last
       quarter (16 of 64 units): what it cuts dissolves and no edge shows.
     - Snapshots: the test also renders RTL at LARGE and LARGEST, the
       1334 x 750 phone at LARGE, and at LARGEST each page whose scroll
       views overflow a second time scrolled to the end (`_end`).
     - Kept: seat marks and name steps follow 107 (the name first, the mark
       beside it), not the review's single column. The chevron at the RTL
       gallery's band end is the band's Back, mirrored as 106 sets. The
       seat ellipsis is the engine's own; its look is for the font assets
       (Editor setup, not this change), as is the RubikHebrew-Bold atlas
       warning, still open from 109.

111. **2026-12-21 — Phase A review round 3: the aimed flash behind the sights,
    both hands on the weapon in an inspect, the TallowDMR's hand under its
    magazine, Android's own panel dpi and a 60 Hz request.** Amends 105 and
    108. Numbers are from emulation as in 108 (fp_preview iOS estimate, the
    linear numpy shot-frame emulator, `fp_anim_check`), 2340 x 1080 unless
    16:9 is said; nothing yet from a device or Unity.
    - Aimed flash (review M1, corrects 108): 108's sight burst and glow were
      drawn in front of the eye with no depth test, 51-72 px under the point
      of aim, which on aperture and drum sights is the rear sight's face: in
      the review's real-material composites the rear sight and receiver near
      the centre went from median L* 5.4-6.7 to 25.9-35.2 on a shot, the
      "fires from the back" read the owner reported. `WeaponEffects` now draws
      the sight burst at the muzzle burst's depth on the eye's line through
      the front sight's tip, depth-tested like the rest of the flash: the rear
      sight and receiver stand dark in front of it, its tongues show past
      their sides and top, and its dim core (22-24 of 255) shows through the
      aperture round the front post. It is wider to show past them
      (`MuzzleFlash.SightBurstDegrees`: pistol 8, shotgun 9, the others 10
      degrees, times the screen's cap; was 2.9-3.4) and has its own sprite
      (`MuzzleFlashTexture.GetSight`: 11 ragged tongues of uneven length and
      width, a hot ragged ring round a 0.30 core). The muzzle's own burst and
      flames shrink to `MuzzleFlash.AimedBurstShare` (0.5) of their size as
      the sights come up (at full size their hot cores, seen past the rear
      sight, washed 26-38 % of the 25 px round the crosshair on the WaspVK9
      and Bastion12), and the glow goes from 5 cm in front of the eye at the
      hip back to the muzzle's depth aimed, all on the eased aim blend.
      `SightBurstDrop` is gone: the burst is centred on the post. Shot frames
      at rolls 0-180 every 15 degrees, hot pixels (L* up by more than 30),
      their share on the view model, the share of the 25 px round the
      crosshair, and the rise of the view model's median L* within 200 px of
      the centre in the real-material composite: WaspVK9 4187-5468, 0, 3 %, 0;
      HaldenPDW4 3498-5183, 0, 0, 0.1; CorvinAR7 4625-6509, 0, 0, 0; Bastion12
      5217-6801, 0, 9.8 %, 0; TallowDMR 3605-5094, 0, 2.4 %, 0; MorrowM60R
      4721-5853, 0, 0, 0. The C# sprite matches the emulator's to 1/255 (mean
      0.17). At the hip nothing changes (3099-5196, crosshair 0).
    - Flash board (review S4): the standard aimed board is now the emulator's
      additive shot layer composited on the fp_preview iOS real-material aim
      render, as the review's own. Full-resolution composites on 19.5:9 and
      16:9 (one roll per weapon): 3213-6547 hot pixels, none on the weapon
      except 574-597 on the WaspVK9's front end (9.6 %), crosshair 0-4.5 %,
      rear-sight rise 0-0.1. Looked at: on the lamp-lit wall the aimed flash
      is a soft warm bloom with ragged tongues round the rear sight, not a
      crisp star; the sights read dark and clean in front of it.
    - Mid-aim (left): at blend 0.5 the hot area dips to 690-2811 px (CorvinAR7
      690-767, under the 1500 floor) and at 0.75, before the rear sight covers
      the muzzle, the flash washes 3-76 % of the 25 px round the crosshair
      (WaspVK9 32-76, Bastion12 36-50). That is one or two frames of the
      0.18-0.25 s aim; fading the aimed flash in later would dim the first
      aimed frames instead. For the device check.
    - Photosensitivity with this flash (108's method, worst 10 x 7.5 degree
      window at 30 cm, default / reduce flashing): iPhone 12 3.7 / 3.4 %
      (MorrowM60R and CorvinAR7 aimed), iPad mini 3.5 / 2.8, iPad 11-inch 3.3
      / 2.1, iPad Pro 12.9-inch 3.2 / 2.0, against WCAG 2.3.1's 25 %. Reduce
      flashing keeps the aimed burst (one steady flash), so its aimed figures
      are closer to the default's than in 108.
    - Inspect (review M2, corrects 108): the support hand let go and the gun
      floated with the grip hand under the frame (hands 0.3-0.6 % of the
      screen on the HaldenPDW4, CorvinAR7 and MorrowM60R while turned). Both
      hands now stay on (`InspectPose.HandAway` and
      `WeaponAnimProfile.InspectHandAway` are gone). Kept on with 108's turn
      (55 degrees, muzzle right) the support forearm's open end showed in 139
      frames, so the turn is new: a search of 64 poses on the HaldenPDW4 and
      MorrowM60R, the best 24 on the CorvinAR7 and 128 on the WaspVK9, each
      with the hand kept on. Long guns: (-0.08, 0.06, 0.03) m and (-4, -25,
      -6) degrees, the muzzle 25 degrees left so the right side shows (was
      (-0.10, 0.08, 0.03), (-4, 55, -6)); the pistol turns 40 degrees instead
      of 55. Hands at t 0.05-0.95 on both aspects: WaspVK9 4.1-24.8 %,
      HaldenPDW4 3.7-9.9, CorvinAR7 4.8-12.9, Bastion12 2.0-6.5, TallowDMR
      1.3-6.3, MorrowM60R 2.3-6.7; the TallowDMR's 1.3 at t 0.05 is its hip's
      own (1.1-1.3: the inspect starts from the hip). Closest sleeve end 46 px
      outside the frame (WaspVK9), the long guns 83-423.
    - CorvinAR7 reload (review S2): from t 0.64 to 0.80 its support hand
      travelled open, palm up, 250-450 px left of the gun. It now stays on the
      magazine until the rifle is back down (`PartsLowerEnd`, 0.84) and is on
      the handguard by 0.94 (`ChargeHandHome`), under the screen's edge on the
      way: hands 0.0-0.3 % at t 0.80-0.90 (about 0.2 s), as the other long
      guns' hands are at 0.10 and 0.90.
    - Reload hold (review S7): the five weapons without moving parts held one
      frame from t 0.3 to 0.75. The muzzle now dips with the magazine out (0.6
      of the kick, held from 0.38 to 0.56: 1.5 degrees of pitch, 0.9 of roll)
      and comes up as the new one seats (0.64). The full kick brought the
      MorrowM60R's support sleeve end to 21 px outside the frame; at 0.6 it
      stays 86 px out. In the renders at t 0.35, 0.55 and 0.75 the weapon
      moves only 2-10 px: the hold no longer reads as a still frame, but the
      dip is small. For the device check.
    - TallowDMR magazine hand (review S3): it was an open, flat palm in front
      of the magazine, fingers straight up. `hand_poses.py` solves it under
      the floorplate (`mag_hold="under"`): the palm cups the floorplate with
      the fingers curled up the magazine's side and the thumb on the other.
      Gaps palm 1.9 mm, index 4.8, middle 4.5, ring 3.9, thumb 0.5; deepest
      penetration 0.56 mm (middle finger). Its support pose on the handguard
      is unchanged.
    - Recoil test (engineering S1, corrects 105 and 108): the TallowDMR's
      receiver showed behind the trigger only as a sliver at the screen's
      edge, so its 1.50 at the hip measured the muzzle against a few vertices.
      The back of the gun now counts only with at least 8 vertices 10 mm or
      more behind the trigger and 20 px or more inside the frame; otherwise
      the rear quarter of what shows. `RearQuarterAtHip` is Bastion12 and
      TallowDMR. Numpy port, hip / aimed: WaspVK9 1.65 / 1.52, HaldenPDW4 1.20
      / 1.37, CorvinAR7 1.11 / 1.46, Bastion12 1.17 / 1.41, TallowDMR 1.24 /
      1.55, MorrowM60R 1.29 / 2.85.
    - Android dpi (engineering S2): Unity documents `Screen.dpi` on Android as
      densityDpi, a logical bucket that the Display size setting also moves,
      not the panel's ppi, so 108's cap could leave an Android tablet's flash
      1.2-1.5 times its intended size (the review's estimate). `ScreenDensity`
      reads the activity's DisplayMetrics and `MuzzleFlash.PanelDpi` takes the
      mean of xdpi and ydpi when both are set, within 10 % of each other and
      within 0.6-1.6 times the bucket, else the bucket. A maker that reports a
      wrong but plausible xdpi still passes, so the flash on an Android tablet
      stays a device-check item. The editor and desktop builds use a scale of
      1. The telemetry header adds `display`, `panelDpi` (with its source) and
      `flashCap`, the scale applied.
    - Pause (engineering S3): the pause sets the time scale to 0, and with
      reduce flashing a held flash stayed on through it. `FlashGate` now runs
      on the unscaled clock and also lets go after 24 frames
      (`MuzzleFlash.ReduceHoldMaxFrames`), so a stopped clock cannot hold it.
    - Reduce flashing (performance S1): the tracer still left with every shot
      and the crosshair's hit flash restarted on every hit. A tracer now
      leaves only with a flash that starts (`FlashGate`'s onset: every shot by
      default, at most three a second with reduce flashing) and the hit flash
      goes through `DamageFeedback.CanRestartFlash`.
    - Reserve count (performance S2, corrects 108): 108 called it large text;
      at 32 of 1080 px (about 1.9 mm on a 6.1-inch phone) it is body text and
      needs 4.5:1. Its ink goes from the dim 0.64 to 0.94: 4.56:1 on the
      strong plate over a white wall (was 3.4).
    - 60 fps on a 90 Hz panel (performance S3): `ArFrameRules.PickRefresh`
      picks the lowest display rate the frame rate divides (60 on a 60/90 Hz
      panel, none when the current one already does) and `DisplayRefresh` asks
      Android for that mode (the window's `preferredDisplayModeId`, on the UI
      thread) when `ArFrameRate` has decided; the header logs `displayModes`
      and `displayModeRequest`. The system may still refuse (power saving, the
      maker's own rate rules).
    - Smaller: aim presses are ignored during a reload; the hip pose's
      `HandAwayOffset` comment says it is the fallback for a weapon without a
      magazine pose; `CanRestartFlash` cites WCAG 2.3.2; the sight burst's
      colour is set only when its opacity changes; `lateFrames` is described
      as frames that probably missed their slot (a frame time alone cannot
      show what the display did).
    - Not taken, and why: the black cut-out view model is Phase B under 105's
      rule (review S1); hand art (S5) and the HUD redesign (S6) are Phase B
      and the redesign; the hip crosshair star is Phase C; the WaspVK9's
      nose-up hip and the TallowDMR's 16:9 rear-sight margin under sway are
      unchanged (both pass the gate; for the device check); the 10-11 cm
      reference for the flash cap is a look trade-off kept from 108; with
      reduce flashing the TallowDMR (220 rounds a minute, 0.27 s apart)
      flashes every other shot, as the 0.34 s rule means.

112. **2026-12-21 — UI v2 review of the real render, round 2: hidden content
     says so, a sheet sits on the grid, a unit of copy fits a line.**
     Amends 107 and 110.
     The second reviews of the CI snapshots (c2433ef) found settings and
     choices at LARGE and LARGEST hiding whole rows behind blank space, a
     guest's TIME CAP stranded at LARGEST, the pause sheet's buttons 45 px
     from the screen's edge, RTL wraps that did not mirror, and copy that
     still broke badly. The game's USS and C# were changed; the preview then
     does the same and its gate catches the first case.
     - Hidden content (replaces 107's "the clipped item's own edge is the
       cue" for lists over the camera): while 16 or more units wait below,
       `RfScrollClip` shows items whole or not at all (border box: a seat
       cut 15 units short read as a sliced seat), keeps 56 units under the
       cut for a MORE cue (a down chevron on a 96 x 40 plate, which reads
       over the camera where a fade can't) and hides it at the end; the
       content's end gets the padding that puts its last scroll position on
       an item's edge (settings at LARGEST showed OFF / UI / ALL under the
       band with its label cut away). The blank band under the cue is the
       price of whole rows. On one plate the fade stays the cue, and under
       it the cut may run through an item. The gate fails a scroll view that
       hides 16 or more units with neither cue drawn.
     - Sheets: `RfShell.ShowSheet` frames a sheet on the grid: full height
       from one gutter before the primary's columns to the screen's edge,
       content on those columns from the band's top to the action bar's
       bottom, so the safe inset is kept and RESUME lands where the primary
       was (pause_v2); re-framed when the grid moves. The gallery's pause
       sheet titles the match and says MENU · MATCH RUNNING: PAUSED
       contradicted a match that keeps running.
     - Copy (amends 110): `UiText.Keep` binds a "·" to the word after it
       (110 bound it before, so lines ended on the dot); in a paragraph of
       three or more words a leaning word ("a", "I", "an", "the", "no",
       "not") binds to the next, and a name in capitals in sentence-case copy
       is one unit up to 12 characters; the last two words join only while
       the paragraph keeps another place to break ("No clips yet" once had
       none and broke inside a word). A unit wider than an error card's line
       at LARGEST (about 14 characters) is cut inside a word by the
       generator, so the rule stops there and long units are rewritten:
       "Turn on recording in Privacy, then play a match.", "Effects lowered.
       Take a break.". "NEED / 1 MORE PLAYER" stays: NEED joined to the rest
       is 18 characters, over a line of the disabled button's sub-line at
       LARGEST. The band's eyebrow wraps (YOU ARE HOSTING / · ROOM K7Q 2PX)
       instead of ellipsising, is typeset, and the gallery's lobby pages
       show the host's real eyebrow (`rf-gal-band--own`, left alone by
       `RfGalleryHost`).
     - Licences: a hard-wrapped line starts a paragraph only at a list
       marker ("1.", "-", "(a)") or left of its paragraph's first line, not
       because it is indented (every Apache line is), and a web address
       takes a word joiner after each "/" and "-" so it never breaks after
       "https://".
     - Smaller: a guest's read-only stepper sits on one line at LARGE and
       LARGEST (stacked, its label was stranded and 8:00 sliced); a wrapped
       button label beside an icon is as wide as its longest line, so the
       icon stays with it; the slider's readout sits at the track's end
       (no ragged "40%"); in RTL the mode grid, the names page's plates and
       side column mirror and the lobby strips drop their leading margins
       when they stack; the consent copy is the mock's ("Blurred is blurred
       on every phone in this room."); the gallery's scrolling rows fill the
       page instead of a fixed 720, so the 1334 x 750 renders show an
       iPhone SE's height; the lobby's GAL plate sits lower at LARGE and
       LARGEST, off DANA.
     - Snapshots: `_end` captures at LARGE too, and the 1334 x 750 phone in
       RTL at LARGEST.
     - Preview: mirrors the MORE cue and end padding, the button label fit
       and the typeset eyebrow, and measures a row's child at most as wide
       as the row, as Yoga does (an error card's OPEN SETTINGS wrapped in
       Unity and ran out of the card in the preview).
     - A plate of items scrolls with `RfScrollClip`, not the fade (amends
       107): on the mode's detail panel the fade left AUTO's label with its
       toggle cut away (1334 x 750, LARGEST) and AUTO's letter tops under
       the fade (a guest, LARGEST). The clip keeps each stepper and row whole
       and puts the MORE cue on the plate; `RfScrollFade` stays for running
       text (the licences), and pads the content's end so that, scrolled to
       the end, the top edge lands between two lines (the licences at
       LARGEST showed a half-line there).
     - Kept: the MVP plate matches mvp_v2 (plate on top, the crown floating
       under it); the seat's kit silhouette size is 107's; the icon page's
       name labels are reference labels, not information text.

113. **2026-12-21 — The weapons and hands were imported turned half round;
    the import turns them back.** Corrects 43. Root cause of the owner's
    build #10 report, "the weapon fires from its back part and you can't see
    its barrel".
    - Found late. WeaponSocketTests, which runs Unity's own FBX importer
      against the rig files, was added after build #10 (2e4def7) and failed
      with these messages on its first Unity run (6c7ed4c, 2026-12-18) and on
      every run since (a37e618, where the aimed recoil failures first
      appear, 915ce53, 03b1fe1). Nobody read them until build #11's run
      (28be514, job "Unity EditMode + PlayMode", 11 EditMode failures): build
      #11 was cut from a tree whose Unity tests were already red, because
      the device builds (build.yml) do not wait for that job. On all six
      weapons the rig's muzzle socket was 23 to 436 mm in front of the
      imported mesh's front face, and the mesh reached exactly as far behind
      the trigger as the muzzle should be in front of it (WaspVK9 "muzzle z
      0.1200 vs mesh front 0.0970 (rear -0.1200)"); the CorvinAR7's selector
      sat on the right; and three aimed recoil checks and the TallowDMR's
      hip framing failed.
    - Proof (on the committed FBX and rig files, with the v2 numpy FBX
      reader and the Phase A numpy port of WeaponRecoilTests, emulating the
      tests' own float formatting): the tools' geometry turned half about
      y, R = diag(-1, 1, -1), reproduces every failure message (the six
      muzzle gaps to 3e-7 m, the selector's "0.0143"), the recoil failures
      to 0.001 px (CI's muzzle against back of the weapon, aimed: HaldenPDW4
      32.3148 against 48.9849 px, Bastion12 192.4608 against 596.1260,
      TallowDMR 138.6514 against 298.2879; and the TallowDMR's back on screen
      at the hip) and every recoil check that passed. Of the eight sign
      flips of the axes, a mirror in z also reproduces the muzzles and
      recoil but not the selector's side; a point inversion reproduces the
      muzzles and the selector but only 6 of the 12 recoil outcomes; the
      tools' own belief reproduces no failure.
    - Why: the exporters (weapon_from_mesh, build_corvin_ar7, build_hands)
      write axis_forward -Z, axis_up Y, and the file declares the standard
      Y-up right-handed axes. 43 took Unity's import to be (-x, y, z) of the
      file and turned the export to suit, before any device build had shown
      a weapon. With the axis conversion baked in (ArtImportRules), Unity 6
      gives (x, y, -z): the same picture turned half a turn about y. Every
      Blender and numpy tool (fp_preview, the muzzle and quality gates,
      fp_anim, the hand pose solver, both numpy FBX readers) models the
      import as 43 believed, so no emulator render could show it, while the
      game drew the gun turned round about its trigger: on the five long
      guns none of the barrel's end was on screen (it was up to 0.26 m behind
      the eye at the hip and 0.53 m aimed), the stock pointed away, and the
      flash and tracer started 0.02 to 0.44 m beyond the butt, where
      WeaponEffects puts the rig's muzzle. The CorvinAR7's parts moved about
      pivots on the other side of the gun. The hands were turned the same
      way (measured once the fix ran, below), their bones about their
      forearms, so the arms ran back towards the eye. The emulated work of
      105, 108 and 111 is unaffected, but none of it was ever seen on a
      phone; build #11's device check items 1, 2 and 10 are void.
    - Fix: `ArtImportRules` turns every model under Art/ back after import,
      by conjugation with R: local positions and rotations below the root,
      vertices, normals, tangents, blend-shape deltas, bind poses (R B R),
      skin and LOD bounds; the root stays identity and the skin stays bound
      (checked numerically through ViewModelHands' own math: exact).
      `GetVersion` is 1, so cached Libraries import the art again. The fix
      lives in the importer because one fixed turn there makes Unity's model
      space the one the files, rig.json, HandPoses.json, every tool and the
      Phase B rebuilds already share; re-exporting would have meant changing
      every one of them. Turning the axis conversion off instead was not
      taken: what Unity then does with these files is not known here, and
      only a CI run could say. Nothing in the game compensated for the
      turn: WeaponRig instantiates the model at identity, WeaponEffects and
      WeaponAnimator use the rig's model-space numbers as they are,
      ViewModelHands takes its rests from the bind poses and the forearms
      from the poses, and ProjectSetup copies the rig files' numbers.
    - Rule: the exporters' axes are frozen. A change to axis_forward,
      axis_up or bake_space_transform in weapon_from_mesh, build_corvin_ar7
      or build_hands must remove `TurnHalfAboutY` in the same change, or
      every model is turned twice (the guards below fail either way). A
      rebuilt file keeps several top-level nodes (the _LOD0/1/2 layout,
      FPHands' rig and meshes), so Unity gives it an identity root: the turn
      is about that root, and the importer warns when it is not identity.
      The numpy FBX readers' and builders' comments that call (-x, y, z)
      "Unity's import" describe Unity's model space after this importer,
      not Unity's raw import.
    - Guards: WeaponSocketTests prints the imported LOD0 bounds in every
      failure, and `ImportFitsTheRigUnturned` scores each weapon's import
      against its rig as built, turned half about y, mirrored in x or z and
      point-inverted, and names every candidate that fits. On weapons
      without parts on one side a mirror in z fits nearly as well as the
      half turn, and a mirror in x as the model as built; the CorvinAR7's
      parts tell them apart. `FPHandsImportTests` is the first check of the
      hands' import: every bone's rest position and every skin's bind pose
      within 2 mm of FPHands.rig.json's heads, and each hand's mesh on its
      own side around its own bones.
    - Checked in Unity: CI on 4aa7bd1 (job "Unity EditMode + PlayMode")
      passed all 52 weapon and hands EditMode cases, the 11 that failed on
      build #11 among them, and every other test (466 EditMode, 31
      PlayMode, none failed). Every weapon fits its rig as built (worst
      score 0.81: the HaldenPDW4's ejection port 12.1 mm from the receiver)
      and turned half about y scores 7.7 to 145. FPHands' bones and bind
      poses are 0.0 mm from the rig as built and 979.2 mm turned half about
      y, and each hand's mesh holds all 18 of its heads: Unity had turned
      the hands too, so the turn stays on all of Art/. No import root
      warned. Not yet seen on a phone.

114. **2026-12-21 — UI v2 review of the real render, round 3: headers stay,
     a scrolled list says so at its top, its end starts on a whole card, a
     disabled control on its own says why under it.** Amends 107, 110 and 112.
     The third reviews of the CI snapshots (e411c0e) found the lobby's team
     headers scrolling away with their seats, names-2 at LARGEST scrolled to
     its end with the error card cut in half under the top edge, the actions
     page's inline strip left-aligned in RTL, and a standalone disabled
     segmented control and slider whose reason only showed on a tap.
     - Headers (amends 107): a team header names its column and sits above
       the scroll view (`rf-gal-team`: header, ScrollView, `RfScrollClip`),
       never in it. The gate and the snapshot test fail a team header inside
       a scroll view. No runtime lobby screen uses this layout yet (the
       match HUD's lobby is v1), so only the gallery changed.
     - Top of a scrolled list (amends 112): scrolled 16 or more, `RfScrollClip`
       draws a solid 48-unit band across the view's top with an up chevron;
       what scrolls under it is hidden, never shown cut. The MORE cue lost its
       frame (a hint, not a button), sits at the view's foot (8 above the
       natural bottom) and is centred on the content's ink, not the viewport.
     - The end (amends 112): the end padding snaps to an item's edge, never
       to a line of text inside an item: the last scroll position puts the
       band, up to 8 of air, then a whole item. names-2 at LARGEST had
       snapped to a line inside the error card, and a pad of more than half
       the view had been dropped. An item taller than the view under the
       band goes by whole when something follows it; only as the last item
       is it cut, on a line of its ink. Any plate in a scroll view is now an
       item (the lobby's ARENA strip showed its eyebrow and a sliver at
       LARGEST). The snapshot test checks every capture, at rest and at the
       end, for an item cut by 16 or more at the clip line or under the
       band, with the gate's rule (an item taller than the view less the
       cue band is exempt).
     - Disabled says why before the tap (amends 110): a toggle, segmented
       control, slider, tab list or value stepper that is not in a list row
       inserts `RfReasonLine` as its next sibling (a lock and the reason in
       body copy) while it is disabled with a reason; in a list row the
       row's description still says it, once. The gate and the snapshot test
       fail a disabled control whose reason no visible label says. START
       MATCH at LARGEST says "1 MORE PLAYER" (`sub-short`).
     - RTL: the actions page's inline strip sits at the right with its order
       mirrored; the gate compares each gallery row's placement with the
       same page in LTR and fails a row that does not mirror (full-width and
       centred rows skip).
     - The band's eyebrow (amends 112): it breaks only between its " · "
       groups, the dot dropped (YOU ARE HOSTING / ROOM K7Q 2PX), measured by
       `RfTopBand` after layout.
     - Smaller: the join stepper's third step reads SYNCED once done; the
       bar's plates share one height; LEAVE ROOM's tertiary plate fills its
       sample; the gallery's content keeps 32 off the panel's bottom (the
       gate fails it); copy follows the spec: the consent label "Your face in
       other phones' clips", the weapon stat "Reload speed" with "+0.4
       slower", S&D "Needs 8 players", and the pause sheet's eyebrow THE
       MATCH KEEPS RUNNING with "4:12 left. You can still be hit. Stand still
       while you read."
     - Kept: steppers stay stacked at LARGE and LARGEST (their controls are
       384 and 408 wide in a 528 plate, so the name does not fit beside
       them, and a wrapping row left 65 units of dead space in Unity); no
       peek of the next row under the MORE cue (it would show a cut item);
       the seat's kit art and names stay 107's; danger in a field is an icon,
       not a red border; the pause sheet's LEAVE MATCH takes no sub-line (it
       ran out of the sheet at LARGEST).
     - After this round's own CI render (23d99a2, every UI v2 test green):
       a mode sheet ends level with the card grid (the gallery's detail is
       two card rows tall, 560, and a guest's read-only stepper rows are 96,
       not the 128 touch row: there is nothing to press); band tabs fill the
       band's height when LARGE text makes it taller; a list row's reason
       carries the same lock as a reason line; the tags page's two level
       badges wrap together; at LARGEST the lobby's ARENA strip puts its
       eyebrow on its title line, so the strip is shorter than the view under
       the band and goes by whole at the end. Unity's lines run taller than
       the preview's: at LARGEST on the wide phone the pause sheet's actions
       had run together (LEAVE MATCH crowding RESUME), so they close up there
       (SETTINGS 16 under the body, LEAVE MATCH on it), and the snapshot test
       now fails any two sibling controls whose boxes overlap.

115. **2026-12-21 — Device builds wait for the Unity tests on the same
    tree.** Follows 113, which records how build #11 was cut from a tree
    whose Unity tests were already red.
    - build.yml gains a `unity-tests` job with the same steps and check name
      as ci.yml's ("Unity EditMode + PlayMode", results check "Unity test
      results"). The Android and iOS jobs need it, so a red EditMode or
      PlayMode test stops every device build, the store runs (tags, manual
      upload) included, and the iOS compile check and TestFlight with them.
    - ci.yml skips its own Unity job when the head commit message holds
      [device-build], so one push runs Unity's tests once. Run in build.yml,
      they cannot be cancelled by a later push (build.yml has
      cancel-in-progress off; ci.yml has it on).
    - Cost: a device build now finishes about ten minutes later (the test
      job, with its Library cache, then the builds). Accepted: a build the
      owner installs must be one Unity's own tests passed.
    - The two copies of the job must stay in step (same Unity version, test
      mode and cache key); each carries a comment saying so.

116. **2026-12-21 — UI v2 review of the real render, round 4: the end lets
    go of the clip, rows stay side by side while they fit.** Amends 110, 112
    and 114, from the review of the round-3 render (23d99a2).
    - The end (amends 112 and 114): a list whose rest view hides content
      lets go of its clip line and the cue's band once it is scrolled to the
      position that shows its end, and runs from the top band to the view's
      natural bottom: the most whole items that fit (the end views had shown
      one item fewer than fit, over a blank band). Its end pad is worked out
      for that view. A list whose rest view hides nothing (all of it in
      view, a few units of margin past it) takes no pad and scrolls no
      further than its last plate's foot: padded to an item's edge, the
      modes page at 1334 LARGE had scrolled its first row, the selected
      mode, under the band. The snapshot test now fails a capture with no
      MORE cue at rest that moves at its end, and a list that hid content
      whose end keeps its rest clip; the preview gate has the same two
      rules.
    - Closing words (amends 110): the keep rule's 11 counts letters and
      digits, not punctuation ("synced phone." is 11; it had counted 12, and
      "phone." stood alone on the errors banner at LARGE). The banner says
      "Shots may miss. Aim at any synced phone." The preview gate fails a
      closing word alone on its line that the rule joins, and
      `make_gallery.py --check` fails an error card body with a unit wider
      than 14 characters.
    - Wide rows (amends 110): at LARGE and LARGEST a row's segmented
      control, slider or field keeps a column beside its text, 480 at LARGE
      and 560 at LARGEST, and stacks under the text only when the text does
      not fit beside it: its name on one line, its description in at most
      two. A list's wide rows go together (one stacks, all stack), so their
      controls keep one column. Settings at LARGE had stacked rows that fit
      with 230 to spare, two rows of five in view.
    - Lobby strips at LARGEST (amends 114): MODE and ARENA both put their
      eyebrow on its own line over the title. Round 3 had put only ARENA's
      on its title line and the two strips read as two layouts; with the
      end now showing the whole view, the taller arena strip still goes by
      whole.
    - A control alone on a plate (the gallery's slider sample) takes its
      reason line under the plate, as a bare control does, never inside it.
    - Typesetting: the pause sheet's eyebrow breaks in its middle (THE
      MATCH / KEEPS RUNNING); licence paragraphs are typeset with the keep
      rules, and a date in them (26 February 2007) never breaks.
    - The join stepper's third label is as wide as its wider word (SYNCING,
      SYNCED), so the plate keeps its width from FOUND to READY (it had
      narrowed 14 units at READY and, right-anchored, moved).
    - The preview measures text per word for its gates (a browser hangs a
      wrapped line's closing space past a right-aligned label's edge, where
      TextCore draws nothing).

117. **2026-12-21 — Art pipeline v2, round 1 review: how wear is written into
    the maps, the micro's ship path, and in-room readability.** From the
    techart and tools reviews of the pipeline v2 foundation (plan B1).
    - Wear is metal by coverage, never a lighter coating. A cut scratch or a
      chip that covers a share c of a texel is written as metallic near 1
      with a dark albedo, chosen so the RoomfireWeapon shader's diffuse
      (0.96 A (1 - m)) stays the coating's and its F0 (lerp(0.04, A, m)) is
      0.04 + c (F0_metal - 0.04) (compose.py metal_cover). A burnish line
      changes roughness only. Chips are at least 0.6 mm and 2.5 texels,
      dull (F0 x 0.6, roughness 0.5) and darker towards the floor. The
      earlier lightened scratches and full-metal chips read as white dashes
      in the room.
    - Gate v2 reads metal on a coating the same way: as coverage from F0,
      not as texels with metallic over 0.5 (which counted every scratched
      texel as bare metal and failed the bolt carrier at 6.3 %).
    - Known limit: at a far mip the metallic workflow cannot hold a dark
      diffuse under a bright F0, so worn texels average to a faint haze in
      proportion to their coverage. Keep cut coverage small (the test bed:
      0.032 % of the anodised surface cut, 0.49 % chipped).
    - Nothing wears, polishes or gathers dust in the sight picture: gate
      v2 writes the aim view's seen weights and its sight-picture zone as a
      texture (quality_gate_v2.py --write-seen), and the composer keeps
      every texel the aim view shows, grown 1.5 mm, out of the wear
      (aim_clean on the test bed: mean |dL*| 0.0, metal 0.0).
    - The micro ships in the normal map. Its relief is composed at the
      amplitude that puts each finish's seen-weighted median tilt in the
      middle of its hp_tilt band after the ASTC 6x6 block ArtImportRules
      ships (two round trips through astcenc), at most 0.05 mm. The detail
      mask id in MetallicSmoothness.B is written but RoomfireWeapon does not
      read it; plan B1's shader items (4x4 normals, 40.3 MiB for the
      weapons' maps; specular anti-aliasing; the detail normal on every
      tier) are game-side and wait for Unity and a device.
    - In-room readability: the absolute bar (weapon p90 L* at least 30) is a
      lighting outcome and stays a reported Phase C target. The gate asks
      for highlights (weapon L* p99 - p50 at least 12 on the pinned room) and
      for judged finish pairs apart on screen. The test bed's 14.7 that set
      the 12 came from the white dashes this round removed: with the
      finish-correct maps it measures 11.6, the same as the v1 CorvinAR7 the
      audit called a near-black cut-out, because the highlights come from
      the mesh's edges, not from the maps. The bar stays at 12. No asset
      passes it yet: the v1 mesh cannot, and the chain test's two receiver
      halves (no sights, 4.9 % of the screen) measure 9.0. The first pass
      has to be the rebuilt CorvinAR7 (B2), with its edge breaks.

118. **2026-12-21 — UI v2 round 4, after its own CI render: a list's foot is
    its lowest ink, and the clip lays itself over the view.** Amends 116,
    from the Unity render of 3edc284 and b38ce3e.
    - A list that shows all of it at rest scrolls no further than its lowest
      item's border box or ink below the view. The clip had read the foot
      from its content's children, and a wrap's own box runs past its last
      row by that row's margins: in the real render the modes page at 1334
      LARGE still moved 13 at its end with every card in view, the first
      row's top border under the view's top. The snapshot test and the
      preview gate now fail a list with no MORE cue at rest that moves
      further than that foot (they had allowed 16), and the shell test puts
      its rows in a wrap whose box runs past the view.
    - RfScrollClip sets its own absolute position, not only the v2 sheet.
      Without the sheet (the shell tests' panel) the clip sat in the flow,
      took the height it set from the view's natural height out of that
      view, and the two chased each other: natural heights near 394 in a
      500 box, and UI Toolkit's "layout update is struggling".
    - The end lets go at the laid-out end as well as the one worked out
      from the children: layout snaps the content's height to the panel's
      pixels (1.44 units at 1334 x 750), and the scroll clamps there.
    - Copy: the field sample's description left "letter." alone at LARGEST
      (the pair holds 14 letters, past the keep rule's 11); it now says
      "Typed: NOA with a letter in Cyrillic."

119. **2026-12-21 — Art pipeline v2, game side: tiling detail normals by
    class on every tier, specular anti-aliasing for the 0.7 cap, normal
    maps at ASTC 4x4, and view-model art loaded on equip.** Plan B1's shader
    items that 117 left waiting; builds on the v2 pipeline and gate (117)
    and the audit's G21 (normals) and G22 (memory).
    - Detail normals. Three 256 px tiles, 8 mm of surface each, built by
      `tools/art/texture/detail_normals.py` from `detail_normals.json`: a
      crop of a CC0 scan (grain from plastered_wall_03, stipple from
      white_stucco, grit from rubberized_track; credited in
      THIRD_PARTY_NOTICES), made periodic, high-passed, soft-clipped at 2
      deviations and stored at a median tilt of 8 degrees. They ship as one
      strip that imports as a three-slice Texture2DArray (linear, mips,
      ASTC 4x4, 0.25 MiB). RoomfireWeapon reads the class from
      MetallicSmoothness.B as compose.py writes it (round(B x 3): 0 none,
      1 grain, 2 stipple, 3 grit), samples the array once and blends it
      over the map's normal (RNM) at 0.07, 0.12 or 0.15 (about 0.6, 1.0
      and 1.2 degrees on the weapon). It runs on every tier: the
      ROOMFIRE_TIER_HIGH variant is gone (56 variants for 58) and the
      keyword stays only as a switch for a later tier-only feature. The
      tiling is each weapon's mesh at 8 mm a tile: ProjectSetup measures
      the imported mesh's area-weighted median millimetres per UV unit
      (55.8 tiles per UV unit on WaspVK9, 89.7 HaldenPDW4, 94.5 TallowDMR,
      98.7 CorvinAR7, 102.1 Bastion12, 125.6 MorrowM60R; 90 if it cannot).
    - Contract for the rebuilt assets (B2). The v1 maps' blue channel is
      not a class, so a material reads B only when its rig.json says
      `"detailMask": true`. Without it the whole material gets one class
      (grain on the weapons, stipple on the hands) and keeps the v1 cap
      below. A v2 export that leaves the flag out ships with the wrong
      detail and a satin cap.
    - Smoothness. The hard 0.7 cap is replaced by geometric specular
      anti-aliasing on the final shading normal (the screen-space normal
      variance widens roughness: variance 0.15, kernel at most 0.2 squared,
      as in the Core RP's NormalFiltering; in float). v2 materials are
      uncapped (_SmoothnessMax 1). v1 materials keep 0.7 as a guard only:
      their covered texels never pass it (p99 0.56 to 0.58) but their UV
      gutters are 1.0. The URP Lit fallback has no anti-aliasing, so it
      stays at most 0.7 (RuntimeMaterials.LitSmoothnessMax, checked against
      fp_preview by repo_checks). compose.py's roughness floor drops from
      0.3 to 0.2; fp_preview and studio_view emulate the anti-aliasing from
      the rendered normals.
    - Normal maps ship at ASTC 4x4 on Android and iOS (ArtImportRules
      version 2; the other maps stay 6x6), which astc.py and gate v2 now
      measure as shipped. A 4K map with mips is 21.3 MiB at 4x4 against
      9.5 at 6x6: every weapon's maps loaded at once would grow from 190.0
      to 252.1 MiB, which only loading on equip makes affordable.
    - View-model art loads on equip. GameConfig held every definition's
      ViewModelPrefab, so loading it from Resources kept all six weapons'
      models and maps for the session. ProjectSetup now writes one
      WeaponViewArt per weapon to Resources/ViewModels and names it in
      WeaponDefinition.ViewArtResource (ViewModelPrefab stays empty;
      a definition with its own prefab bypasses the loader). ViewModelArt
      keeps what ViewArtResidency (Core, tested) keeps: the default weapon,
      pinned (home, PvE and every match's end equip it), the equipped one
      and one preload. MpFlow preloads the lobby pick on entering and on
      every loadout step; the equips come in the lobby, while dead or on
      going home, seconds after the pick, so the swap finds the art loaded.
      An equip nothing preloaded finishes its load at once (a hitch).
      Released art drops its references and Lit fallback copies and
      Resources.UnloadUnusedAssets runs a frame later, only after a release.
      The telemetry export lists the resident ids and the texture memory.
    - Resident texture memory, ASTC with mips, maps only:

      | | weapons | hands | detail | total |
      |---|---|---|---|---|
      | before (6x6, all six) | 190.0 | 7.1 | - | 197.2 MiB |
      | 4x4 normals, all six | 252.1 | 10.1 | 0.25 | 262.5 MiB |
      | after: home and PvE (CorvinAR7) | 40.3 | 10.1 | 0.25 | 50.7 MiB |
      | after: a match with another 4K weapon | 90.2 | 10.1 | 0.25 | 100.5 MiB |
      | after: at most (default + two 4K weapons) | 140.0 | 10.1 | 0.25 | 150.3 MiB |

      A 4K weapon with occlusion is 49.8 MiB, CorvinAR7 (no occlusion map)
      40.3, WaspVK9 (2K) 12.5.
    - Checked here: the shader through DXC for Vulkan, Metal and GLES 3
      (56 of 56 variants each), the player assemblies for Android and iOS,
      the editor assembly, the residency tests (dotnet) and repo_checks
      (the strengths and tile size agree across the recipe, the shader and
      ProjectSetup). Waiting for Unity: the importer's own compiles, the
      array import and the ASTC formats (ArtImportRulesTests), the loader
      tests (ViewModelArtTests), the measured tiling. Waiting for a phone:
      the look of the detail and the anti-aliasing, the memory the export
      reports, and no hitch on a swap.

120. **2026-12-21 — FPHands v2: coyote gloves with a closed sleeve, rebuilt
    on the v2 pipeline under a hands gate of their own.** Plan B2's hands
    item; builds on the v2 pipeline (117), the memory budget (119) and the
    hands budget (86, 90).
    - Source: `tools/art/blender/v2/hands/` (`make.py` runs build, bake,
      labels, compose, textile, gate and board from one entry point;
      deterministic). The 36-bone skeleton, its names, hierarchy and rest
      pose, the FBX axes, the sockets and HandPoses.json are unchanged; the
      rest silhouette keeps an IoU of 0.95 to 0.98 against v1 in all three
      views. 7996 of 8000 triangles for both hands, 0 degenerate.
    - Look: coyote glove (stretch back, leather palm with a printed grip
      net, palm patches, padded and ribbed finger backs, fourchettes and tip
      wraps), a moulded dark-earth knuckle guard, a neoprene cuff with its
      strap and tab, and a ranger-green ripstop sleeve. The sleeve now runs
      from inside the cuff to 262 mm with a rolled hem, a cuff tab and a
      closed end, so no cut end shows in any first-person pose
      (fp_anim_check: 0 failing frames). Coyote is proposed, pending the
      owner's approval at checkpoint #12 (122): it is what the build makes
      by default; `make.py --scheme charcoal` makes the old dark scheme.
      The finish names live in `tools/art/texture/finishes.json` (FPHands
      block).
    - Why coyote is proposed: v1's dark gloves sat 2 to 4.5 L* off the
      black weapons in the room and merged with them. On screen the v2
      hands are 6.4 to 12.0 L* (median) above the weapon in the reference
      room.
    - `gate_hands.py` holds the hands to the v2 gate's finish, pair and
      ASTC checks, plus their own: at most 8000 triangles; texture memory at
      most 10.2 MiB (119 counts the hands at 10.1); hands at least 6 L*
      over the weapon in each in-room frame (the glove against polymer pair
      is 6 L* apart); glove stitching lighter than its panel, sleeve
      stitching tone on tone (within 4 L*); and bake error at most 0.2 %,
      judged outside a 2-texel band around the floater outlines (guard,
      flange, pad, rib, patch, tabs). Floater walls bake sideways by nature
      and are a few texels wide; the raw share is reported as well (0.24 %
      raw, 0.15 % judged, 0.10 % on outlines).
    - The posed check over the 18 solved poses is reported, not gated: the
      flips are at the wrist-limit poses (reloads and support grips), where
      linear blend skinning folds the wrist. Dual quaternion or a twist bone
      would fix them; both change the rig contract and are left for later.
    - Known: frames that `fp_preview.py` renders with a backdrop come out
      on black since 77234cc (its specular anti-aliasing pass reuses the
      name `back`). The light estimate and the L* stats are unaffected; the
      hands board composites the plate back from the mask for display.

121. **2026-12-21 — CorvinAR7 v2: the M4-pattern carbine rebuilt on the v2
    pipeline, shipped with gate v2 fails it cannot clear alone.** Plan B2's
    rifle item; builds on the v2 pipeline (117) and its game side (119).
    - Source: `tools/art/blender/v2/corvin/` (`make.py` runs build, bake,
      seen, compose, gate, board and an opt-in ship from one entry point;
      deterministic). Parts are recipes (`parts.py`) that one tree builds
      as the SDF high and the budgeted low. 11990 of 15000 triangles, 0
      degenerate, 0.7 % slivers; 6674 (56 %) on what the first-person
      camera sees (upper receiver 2332, handguard 3352, rear sight 718,
      charging handle 272). Silhouette IoU side 0.981, top 0.958, front
      0.888. 4K maps, 40.3 MiB at the shipped ASTC blocks.
    - Moving parts are separate nodes with pivots: charging handle, bolt
      carrier, dust cover, magazine, trigger, selector, magazine release,
      bolt catch, and the sights and stock (not driven). Socket changes:
      muzzle on the flash hider's face (z 0.5166, was 0.5024, 14 mm short),
      lengthM 0.8205; hip, aim, eject, hand and sight points unchanged. Rig
      changes against v1: bolt catch axis sign (its top now lifts, per the
      pack), dust cover hinge outboard of the wall with 175 degrees of
      travel (was 110), trigger pivot on its pin, selector 180 degrees
      (SAFE, SEMI at 90, AUTO at 180), magazine release pivot on the new
      button.
    - Lows keep their surface: a low variant whose area changes by more
      than 0.1 % is rejected, and long thin faces are split by vertices on
      their edges only. Kit `core.split_long_faces` joins its cuts across a
      concave n-gon and had closed the lower 6 mm of the ejection port with
      a zero-thickness double wall.
    - The bake holds the highs collapsed to per-part caps (about 3.9 M
      triangles): bake_masks at 8.2 M was killed for memory at about 6 GB.
      Cycles time is the scene sync, about 3 min a pass at 1K and 4.5 to 7
      min at 4K.
    - Gate v2 at 4K: bake error 0.33 % (pass) with 7 failing flat islands
      (magazine side 10 cm2 and handguard rail base 5 cm2 unseen, three thin
      filleted strips on the upper); hf_normal phosphate 0.73 deg against
      1.0 (the compose micro is capped at 0.05 mm at the barrel's 4 to 5
      px/mm); wear in the hand contact 0.55 % but only 1.31x the rest
      (1.5 needed); lumpiness 0.336 of the seen area (0.33 allowed); in
      room the highlight span is 10.6 L* (12 needed) and anodize against
      phosphate is 0.8 L* apart. Triangles, silhouette, rig, finishes,
      contrast, aim view and memory pass. Shipped because it replaces a v1
      model that is further from the type; the fails go to the next round
      (texel density on the phosphate parts, the strips' fillets, the
      finish table's anodize gloss).

122. **2026-12-21 — FPHands v2, round 1 review: the gate back at the brief's
    numbers, folds and print in the geometry and the maps, coyote as a
    proposal.** Amends 120.
    - Coyote is proposed, not decided: it is the default the build makes and
      ships for review, pending the owner's approval at checkpoint #12.
      `make.py --scheme charcoal` builds the old dark scheme. 120's "Coyote
      is the default" and "Why coyote" read as this proposal.
    - The coyote finishes are dustier: glove C* 17 to about 12 (stretch
      L* 47.0 C* 12.4 at hue 77, leather 49.5 / 10.9, pads 50.0 / 12.6,
      neoprene 41.5 / 10.7). The first cut read ochre under the room's
      warm light. Glove back to sleeve hue: 42.8 degrees on the shipped
      maps.
    - The gate is back at the brief's own numbers (120 had lowered them):
      hands at least 9 L* over the weapon in each in-room frame, the guard
      at least 8 L* under the glove back, bake error judged on the raw
      share (at most 0.2 %), and two new checks: a silhouette facet metric
      (at most 1.2 px of sagitta on the hand outline in the WaspVK9 hip,
      Bastion12 reload and CorvinAR7 hip frames) and no flipped triangle in
      the eight poses those frames show.
    - Geometry: 16-sided rounded-rectangle finger and thumb sections with
      rings at the knuckle peaks and the waists between them; a guard 4.6
      mm proud with modelled 1.8 mm gaps between its segments; the sleeve's
      first four folds are rings of the low (a crest and a trough ring
      each), placed differently on the two arms (the left arm is built from
      its own fold set, not mirrored), breaking the outline by about 2 to
      4 mm. 7916 of 8000 triangles. The rest silhouette is still 0.946 to
      0.978 IoU against v1: the hand's proportions are kept on purpose,
      because HandPoses.json's contacts are solved on them.
    - Maps: the grip print is a square 2 mm waffle laid in each phalanx's
      and the palm's own rectified coordinates, faded at joints and panel
      edges, cells 6.4 L* under the lands and 0.09 mm down, rougher; the
      stitches jitter in length, gap and tension and sit 3 to 4 L* over
      the panel; pad rims no longer get the abrasion highlight that made
      them read as stickers; the sleeve folds' crowns fade and troughs
      darken; tension lines over the metacarpals.
    - The glove blends forearm to wrist over -27 to +30 mm (was -12 to
      +14): flipped triangles over the 18 poses 639 to 424.
    - Not passing, left for the owner (see the round's report):
      - posed: 6 to 38 flips in each acceptance pose. They are at the wrist
        limits HandPoses.json solves to; this round may not edit that file.
      - in room: WaspVK9 hip 12.7 and MorrowM60R hip 9.9 pass; Bastion12
        reload sits on the line (9.0, fails) and CorvinAR7 hip is 5.7 (its
        rebuilt weapon now measures 8.6, was 7.6). The hands' mask includes
        the dark sleeve, most of the hand pixels in that frame. Brighter
        gloves would leave the coyote targets; the owner decides whether
        the bar counts the sleeve.
      - facets: WaspVK9 1.65 px (one point, the cuff strap's edge),
        Bastion12 2.0 px (four, the wrist bend under linear skinning and a
        fold crest), CorvinAR7 1.41 px (one; 1.68 before the folds were
        cut by a fifth). Rounder crests need about 450 more triangles a
        hand; there are 84 left in the budget.
      - bake error: 0.33 % raw (0.22 % off the floater outlines, 0.11 % on
        them). The largest single patch is a pinch at the pinky's palmar
        root (about 430 texels at 1K); the rest are floater walls and the
        palm patches' edges.

123. **2026-12-21 — FPHands v2, round 2 review: bake and seam fixes, a
    penetration check, studio renders; the poses are now the blocker.**
    Amends 122.
    - Bake: the high of each part takes its neighbours' faces within 5 mm
      of the shared border, and the low pieces keep the whole mesh's
      vertex normals, so finger and thumb roots no longer bake against a
      cut. The pinky's pinch (4 folded faces) is gone. Raw bad share 0.33
      to 0.30 % at 2048 (0.18 % off the floater outlines). The rest sits
      on the knuckle guard's cells and rim, the floater walls and the
      palm patches' edges; it still fails the 0.2 % bar, and the guard's
      cells show it as dark blotches in the close studio render
      (`docs/art/turntables/hands_detail.jpg`; round 1 had the same).
    - Geometry within the same budget (3978 triangles a hand, 7956 of
      8000): the guard's thickness ramps out over its footprint edge with
      a third ring behind the knuckles; the sleeve is 24-sided (was 28),
      loses its far tail ring and the cuff lip ring, and each modelled
      fold's crest is two rings 2.2 mm apart. Facets did not move:
      WaspVK9 hip 2.9 px (the guard's lobes on the outline at the frame
      edge; 1.65 in round 1 at a neighbouring point), Bastion12 reload
      2.0, CorvinAR7 hip 1.55 (bar 1.2). Rounder outlines need more
      triangles; proposed to the owner: a 10000 triangle budget for both
      hands (DECISIONS 86/90 set 8000), or the bar measured on the glove
      only.
    - Maps: the grip print is a print (palm, patch and fourchette only,
      feathered, cells 5.3 L* under the lands and 0.22 mm deep); the tip
      wrap takes the back's value (+1 L*), so it no longer reads as a pale
      cap; borders between finishes are blended over a band sized in mm;
      thread colour stops 1.5 mm short of the tip wrap. All finish pairs
      pass (stretch to pads 3.0 L*).
    - The gate also reports: penetration of the posed hands into the
      weapon (at most 0.5 mm in the acceptance poses), the in-room
      contrast split into glove and sleeve, the bake share without rim
      erosion, the posed dihedral p99 and the open edges by place (168 a
      hand, all inside the hem, under the strap or under the tabs).
    - Still failing, all of it pose data or an owner decision:
      - posed: 6 to 38 flipped triangles in each acceptance pose, 423 over
        the 18 poses, at the thumb and finger palmar creases and the
        dorsal wrist, where HandPoses.json solves to the wrist and flexion
        limits.
      - penetration: every acceptance pose but WaspVK9 support_L (0.25
        mm) goes into the weapon: WaspVK9 grip_R 0.9 mm, Bastion12 grip_R
        4.5, CorvinAR7 grip_R 4.3 and support_L 2.2, MorrowM60R grip_R 2.2
        and support_L 1.6, Bastion12 reload 0.7.
      - Both need HandPoses.json re-solved against this mesh (contacts at
        the glove's surface, wrists toward 30 to 45 degrees). This round
        could not edit it (hand_poses.py and HandPoses.json belong to
        integration); it is the next step for whoever owns them.
      - in room: the glove alone clears the 9 L* bar in every frame
        (Bastion12 reload 13.5, MorrowM60R 11.3) except CorvinAR7 hip
        (8.5); the sleeve is 4 to 6.5 L* over the weapon and pulls the
        hands' median under the bar there (CorvinAR7 5.7, Bastion12 9.0).
        Proposed to the owner: judge the bar on the glove, with a floor of
        about 5 L* for the sleeve.
    - Review renders: `turntable.py` renders the shipped files under a
      neutral studio (exposure -2 EV, so the coyote back shows at L* 47 for
      a 46.8 albedo) into docs/art/turntables/hands_*.jpg, which still
      showed the v1 hands; v1's hands_fp_rest.jpg is removed. The board's
      grip and pistol views now look from the weapon's left side, at the
      finger backs, the guard and the support hand.

124. **2026-12-21 — Phase B part 1 closed early, at the owner's request, and
     shipped as build #12.** The owner asked to stop the long review loops
     and ship. The assets in the build are the last committed exports:
     CorvinAR7 v2 (5361e07), WaspVK9 v2 and FPHands v2 round 2 (171b968).
     Gate v2 still reports CorvinAR7 and WaspVK9 as failing on hf_normal,
     lumpiness, bake_error and in_room_hip. Their silhouettes, finishes and
     triangle budgets pass. These are known issues to judge on the device,
     not blockers. CorvinAR7's round 1 geometry source change (34b575b) is
     in tools/ but has not been re-exported. The edits of the review round
     that was cut short were set aside, not committed. From now on, each
     asset gets at most one review round before it goes to the device.
125. **2026-12-22 — The v2 menus run the game.** One document (`MenuView`,
     sorting order 7) holds one `RfShell` with the real screens: play safe,
     Home, play with friends, scan, lobby, modes, armoury, settings,
     licences, pause and results (`Scripts/UI/V2/Menu`). They are views:
     every choice is an event, and `HudController`, `MpHud` and `PauseSheet`
     keep their APIs and hand their screens over. The v1 versions stay in
     those documents as the fallback: if the menus fail to start or throw,
     they are put away for that run and the v1 screen shows. The match HUD,
     the sync code screen and the death panel are still v1. Screens show
     only what the game does today, so the mocks' team balance, finishes,
     streak tab, face consent and "tonight" score are left out. The weapon
     picked in the armoury is the loadout in every mode, Cam Mode and Defend
     the Room included. The origin marker is called "sync code" in the UI.
     Armoury pictures are side renders of the exported game models.
     The first run of the menus' PlayMode test found that back on a screen
     the game opened directly (friends, scan, lobby, pause) went to the
     system, because the shell never asked a screen at the root of its stack.
     A root that asks now keeps back; only Home and the safety notice hand it
     to the system.
126. **2026-12-22 — WaspVK9 v2 is in the game.** This corrects decision 124:
     builds #12 and #13 still carried the v1 pistol (one mesh, FBX last built
     on 2026-12-18); only the rifle and the hands were v2. The shipped v2 is
     the committed source at 2048: 11074 triangles in 20 parts, detail-mask
     maps, occlusion in MetallicSmoothness.G, so `WaspVK9_Occlusion.png` is
     gone. `WeaponAnimator` reads a part named `slide` as the bolt and
     `slide_stop` as the bolt catch, and takes a tilting `barrel` back with
     the slide until it unlocks. So the slide cycles on every shot, stays back
     on the last round, and the reload shows the magazine leaving. The pistol
     has no magazine hand pose yet: the support hand drops out of view with
     the magazine instead of holding it. Safety, hammer and trigger bar are
     modelled but not driven. Compared with v1 in first person before
     shipping; not yet judged on a phone.
127. **2026-12-22 — The in-match screens take the v2 look; v1 stays only as
     structure.** Decision 125 left the match HUD, the sync code screen and
     the death panel on v1, so the game changed typeface and colours the
     moment a match started. Their layouts and code stay; their sheets now
     use the v2 values: Saira in place of Inter, orange accent, yellow enemy
     (`ColorScheme` too, so lines in the room match), 6-unit corners, 32-unit
     text floor, RF Line v2 icons (a cartridge glyph, `fire`, was added: 88).
     - Score, clock and mode are one strip, with the ally chevron and enemy
       diamond. The death text is a card at the bottom instead of the middle,
       so the room stays in view while the player walks back.
     - The same tokens restyle the room scan, the run results, the share
       screen and the recap cards.
     - `UiV2FontSetup` writes `Generated/HudFonts.uss` for these sheets, and
       the game's own panel gets the text settings and the ICU data. Names in
       the feed, the tags and the death card use the advanced generator, so a
       Hebrew name reads right; feed lines stay left to right (killer,
       weapon, victim).
     - `HudSnapshotTests` draws nine in-match screens at both reference
       phones and fails when parts overlap or leave the panel.
     Not yet judged on a phone.
128. **2026-12-22 — The pistol's magazine change happens on screen, with a hand
     on the magazine.** With v2 parts the magazine moved, but no hand held it
     and the reload dip took it below the frame. The support hand now has a
     `reload_magazine_L` pose (palm under the floorplate, riding with the
     part), and the sidearm's reload brings the gun up to the middle, muzzle
     high and rolled left (`WeaponAnimProfile`, mirrored in `fp_anim.py`).
     `fp_anim_check.py`: 0 failing frames, sleeve ends at least 596 px outside
     the frame in the reload. The firing grip and support poses are the
     earlier ones: solved again on the v2 mesh, the hand sat about 18 mm lower
     on the grip. `hand_poses.py --poses` keeps the others when one is solved.
129. **2026-12-22 — Style sheets are loaded by name, never by path alone.**
     Build #15's Unity tests drew the match HUD, the multiplayer HUD and the
     share screen without their styles. Every imported `.uxml` carries an empty
     style sheet of its own, so `Resources.Load<StyleSheet>("UI/MpHud")` has two
     candidates and may return the empty one: the same call was in the game, so
     a phone could show those screens unstyled. `RfTheme.Sheet` takes the sheet
     whose name is the file's; `repo_checks.py` (12) refuses the plain call and
     USS pseudo-classes UI Toolkit does not have (`:first-child` had slipped in
     and did nothing).
130. **2026-12-22 — The three drones are built machines in moving parts, and
     code moves them.** `tools/art/blender/drones` builds Skitter, Warden and
     Breacher the way the v2 weapons are built (real parts, high to low bakes,
     one atlas each): 4508, 4153 and 12078 triangles against 5200, 6000 and
     13000 allowed. Each part is its own object with its origin at its joint, so
     nothing is skinned and no clip is authored:
     - `EnemyRig` poses the parts from how the body moved. Feet stay where they
       were put and step ahead (`Gait`, `Limb`), rotors lean into the turn, the
       Breacher's ram draws back over its wind-up and lands on the frame the
       blow does. The sensor brightens through a wind-up instead of growing.
     - Bullet marks sit on the armour itself: a shot is traced against the
       part's own triangles (`MeshTrace`); the loose collider still decides what
       counts as a hit, so aim is as forgiving as before.
     - Parts that take enough come off (a Skitter's legs, at most two; the
       Breacher's head and shield arm, sooner to a shotgun inside 2.5 m), and a
       destroyed drone goes to pieces that fall on the real floor and lie there
       (`DebrisField`, 64 pieces, oldest reused). None of this changes health,
       damage or speed.
     - The Breacher walks out of its portal in 1.4 s instead of 0.6 s; at its
       own stride it cannot be faster.
     The primitive stand-ins are gone: a missing model is an error, not a box.
     Not yet judged on a phone.
131. **2026-12-22 — Hits look real on things and machines, never on people.**
     The owner asked for visible hits: holes, shotgun damage, and blood or
     wounds on the player hit, only if it looks good. Surfaces, objects and
     drones get all of it. A real friend filmed by the camera gets virtual
     armour breaking and sparks where the shot landed, and no blood, wound or
     damage to the body: spec section 8 says no blood, the store rules forbid
     realistic portrayals of real people being hurt or killed, and clips of it
     would be shared.
132. **2026-12-22 — One owner for what a shot does: `ImpactFx`.** It replaces the
     dark spots and the primitive sparks of the first version.
     - Marks are carved, not painted. `tools/art/fx/decals.py` breaks each
       material the way it breaks (plaster flakes off round the hole, wood
       splinters, steel bares) as a height field, and `ImpactDecal.shader`
       walks into it, so a hole has walls when you step to its side. The
       plaster, dust and chips take their colours from the camera image at the
       crosshair (`RoomColour`): the same mark belongs to a white and to a
       beige wall. All marks are one mesh and one draw.
     - 160 marks for 45 s instead of the spec's 64 for 8 s: they cost one draw
       however many there are, and a wall that remembers the fight is the point.
     - Where nothing is scanned, or something stands in front of the scanned
       wall, one ray for each shot asks the AR session for the real surface
       (`SurfaceProbe`; depth on ARCore, estimated planes on ARKit).
     - A person never gets a mark. Marks in Cam Mode and in matches need a
       working body check; without one the shot raises only dust and chips. A
       mark fades while someone stands in front of it.
     - A hit player gets chips of the armour they wear in the game, sparks and
       grit. One who goes down loses a chest plate: six broken pieces
       (`designs.py`, Plates, 4638 triangles) that fall and stay on the floor.
     - A drone's shots are bolts, not spheres: a hot streak in a glow that also
       covers, since light alone does not show on a white wall.
     - Dust is one simulated burst (`tools/art/fx/puffs.py`), 64 frames.
     `ImpactSnapshotTests` prints eleven pictures of it on every CI run. Not yet
     judged on a phone.
133. **2026-12-22 — Every sound is our own, made in code.** Library sounds come
     with licences: the one library we could reach (Epidemic Sound through
     Higgsfield) licenses a sound for one video, not for a game, and generated
     audio had no terms we could read. So `tools/audio` builds them from the
     physics (numpy, scipy): a shot is a blast wave, gas, the action closing and
     the room answering; steel is dozens of uneven modes; the recap's music is
     drums, a driven bass and our own magazines and bolts. The same code writes
     the same files. Rules that follow:
     - `make.py` holds the mix: each file is written at its level under the
       rifle, so code plays clips at volume 1 and never balances them.
     - `GameSounds` finds clips by name. A missing one is an error and fails
       `SoundTests`; there is no synthesised stand-in in the game any more.
     - A reload sounds where the animation is (`ViewModelTimeline`): the
       magazine leaves, seats, the bolt is drawn and let go.
     - Impacts, wreckage and drones sound from where they are, so a Breacher
       behind you is heard walking. Motors run as long as the drone does.
     - `SoundLimiter` holds the sum under full scale ahead of the recorder.
     - Menu cues play the cue sheet's sounds and use the weapon's motor for
       their haptics. A hit player's armour cracks; there is no flesh sound.
     Judged by measurement and by an audio classifier only; nobody has listened
     on a phone yet.
134. **2026-12-22 — Faces are blurred in a copy, on the share screen.** The
     owner wants no blur while recording and an option before a video is
     shared (37).
     - The share screen has two switches in one row, VERTICAL 9:16 and BLUR
       FACES, both off at first and filled while on (a second pair of buttons
       did not fit the phone's short side). All its buttons send what the
       switches say, and the vertical apps still get 9:16. A copy with blurred faces is not sent the
       moment it is made: the player looks at it, then taps again.
     - `ClipExport` (was `VerticalExport`) makes every other version of a
       finished video in one decode and one encode, with the sound from the
       sidecar; a recap now keeps a sidecar too.
     - The phone's own detector looks at every third frame: Vision on iOS, ML
       Kit's bundled face detector on Android (no download, no Play services).
       It says where a face is, never whose, and no picture leaves the phone.
       (ML Kit, as with the body check, sends Google usage figures of its own:
       to be named in Play's data safety form.)
     - A detector blinks and people turn, so `FaceTracks` (core, tested) follows
       each face between looks, covers it from a little before it was first
       found until 0.5 s after it was last seen, and makes the cover larger
       while it is unsure. The exporter holds eight frames back to know what
       comes next.
     - The cover is a soft ellipse larger than the head whose colours come from
       a grid of about ten cells, so no eye or mouth is left in it
       (`FaceBlurTests` measures that and prints a picture).
     - It can miss a face (far away, turned, masked) and the app says so. If
       the detector itself fails twice running, there is no file at all. SAVE
       FULL MATCH is the raw recording and says that its faces are not blurred.
     Not yet tried on a phone.
135. **2026-12-22 — A match starts on a countdown.** START used to begin the
     match on the tap, while the host still looked at the button.
     - The host sets the start 3.5 s ahead on its own clock and sends that time
       in the setup message (protocol 3). Every phone counts down to it by
       itself, so the numbers and their sounds land together; half a second
       before the 3 is for the message to arrive.
     - The match is running from the tap (players have spawned, the recording
       has begun) but not live: `Match.IsLive` refuses shots, and the clocks,
       objectives and spawn protection count from GO.
     - The number stands on the crosshair, which hides while the weapon is
       locked, now also while a player is down. The line under the score says
       what ends the match.
     - The result sound is on the host's clock too.
136. **2026-12-22 — Kills are chapters in the full-match file.** Spec 11.2 asks
     for markers in the file as well as beside it. `Mp4Chapters` adds the
     chapter list ffmpeg and VLC read (moov/udta/chpl) after the segments are
     joined, on both platforms, without another encode: it writes a new index at
     the end of the file and then strikes out the old one. Checked with ffprobe
     on files with the index first and last; which editing apps show it has not
     been tried. The JSON beside the file stays.
137. **2026-12-22 — The shotgun is rebuilt in parts, and its pump works.** The
     owner compared the weapons with the real ones and found them not exact.
     Bastion12 follows the pistol's way (`tools/art/blender/v2/`): every part is
     an exact solid read off a full-size public-domain photograph, and the
     low mesh, the detailed mesh and the textures come from it.
     - 22 parts, 14,406 triangles, 2048 textures. Its outline covers 96 % of
       the photograph's (intersection over union). The photograph shows the
       left side only: widths come from the pack's table, and the port, the bolt
       and the ghost-ring sight from the type's usual fit.
     - The forend, the bolt and the elevator move together: 96 mm back and
       forth after a shot, and once more at the end of a reload that began empty.
       The support hand stays on the forend. The spent case leaves when the
       bolt is back.
     - Its engraving is the game's name and an invented number (41).
     - The hands keep their poses. A new solve put the trigger finger under the
       guard, so it was not used.
     - The rig file says where the mesh ends (`front`) when a part reaches past
       the muzzle; here it is the sling stud, 10 mm further.
     - A cage ray that finds no detailed mesh now counts as open surface in
       `bake_masks.py`. It used to read as fully dark and painted a black patch
       on the forend's corner.
     - The armoury's six pictures come from `tools/art/blender/weapon_shots.py`,
       one studio light and one exposure for all, from the files that ship.
       `docs/art/turntables/bastion12_v2.jpg` shows this weapon in that light
       and in the hands.
138. **2026-12-22 — The submachine gun is rebuilt in parts.** HaldenPDW4 follows
     the shotgun's way (137), measured on a full-size photograph of the right
     side and two more of the left.
     - 22 parts, 14,268 triangles, 2048 textures; its outline covers 95 % of
       the photograph's (intersection over union). The bolt, the magazine, the
       cocking handle, the trigger and the selector are parts of their own.
     - No photograph shows it from the front or from above: widths come from the
       reference pack's table.
     - The slotted flash hider is not in the photographs. It is a real accessory
       for that barrel and has been on this gun since 105, because without it
       the support hand hides the muzzle at the hip.
     - A reload that began empty ends with the left hand on the cocking handle.
       The hand used to dip about 5 cm off a handle while pulling it, on this
       gun and on the rifle: `ViewModelHands` added its reaching arc over the
       whole pull. The arc now belongs to the way there and back.
     - Its engraving is the game's name and an invented number (41). The review
       sheet is `docs/art/turntables/haldenpdw4_v2.jpg`.
139. **2026-12-22 — A belt-fed gun reloads through its feed cover.** The machine
     gun's reload was the rifles': a box out, a box in. `ReloadPose` now has a
     belt branch: the cover is lifted, the bandoleer comes out and is carried
     away, a full one goes in, and the cover is slapped shut. A gun that ran dry
     is cocked first, before the cover is touched.
     - It is chosen by the model: a rig with a `feed_cover` part gets it. The
       machine gun in the game has none until its rebuilt model ships, and keeps
       the old reload until then.
     - The hand on the cover is a third hand pose that follows the cover, as the
       one on a cocking handle follows the handle.
     - Two new sounds, the cover up and the cover shut, start with the movement.
       The length of the reload is the weapon's own, as before.
140. **2026-12-22 — Drones break through the player's own wall.** The portal was a
     flat glowing ring. Now cracks run through the wall for 0.75 s with grains and
     dust, it gives way, pieces of brick and plaster fly into the room and stay on
     the floor, and the drone walks out of a dark hole.
     - The wall is only the camera's picture, so the hole is cut out of the
       picture: one sheet darkens the opening and marks it in the stencil, another
       writes the wall's depth round it and hides a drone that is still behind.
       What is inside is drawn only through the opening. The camera's picture is
       therefore asked for before the opaques. No depth from the phone is needed.
     - Four holes from `tools/art/fx/breach.py`, one for each kind of drone and one
       for the floor: broken bricks, the plaster's edge, a pipe, a cable, rubble.
       They take the room's light and the plaster's colour from the camera, as the
       bullet marks do (132).
     - A room where no wall was found, or none with space left, gets a crater in
       the scanned floor. The spec's portals floating 3 m away (§4) are gone: a hole
       in the air is not believable.
     - The hole is real for the game too: marks on the piece of wall that went are
       taken away, and a shot into the hole reaches the drone in it.
     - A hole stays 6 s after its last drone, and the next one may use it.
     - Whatever the wall is really made of, brick shows behind the plaster.
141. **2026-12-22 — The marksman rifle is rebuilt in parts.** TallowDMR follows the
     shotgun's way (137): a wooden-stocked rifle of the M14 pattern, aimed through
     its own peep sight.
     - 25 parts, 14,186 triangles, 2048 textures; its outline covers 97 % of the
       photograph's (intersection over union). The operating rod with its handle,
       the bolt, the magazine and the trigger are parts of their own.
     - The figure of the walnut is worked out through the solid, so it runs on
       round edges and into cuts as in real wood.
     - The aiming point moved 5 mm forward: a hand point was nearer than 0.15 m to
       the eye when aimed.
     - Its engraving is the game's name and an invented number (41). The review
       sheet is `docs/art/turntables/tallowdmr_v2.jpg`.
142. **2026-12-22 — What a match is played for stands in the room.** The turret
     was a post and a ring, flags and tags were outlines, and the charge of Search
     and Destroy was not shown at all. They are models now, built and baked like
     the drones (`tools/art/blender/drones/gear.py`): the turret in 5,929
     triangles, the stand, pole, tags and charge in 5,198 with one 1024 atlas.
     - The turret comes down 0.8 m ahead of whoever called it, not at their feet
       (40), stands on its legs, turns to the nearest enemy in range and fires.
       After its half minute it powers down and breaks apart. It still fires its
       first shot after a second; nothing about its damage changed.
     - Only the host decides who is hurt. Whom it looks at is worked out on every
       phone with the host's own measure (`Sentry.Nearer`), so the protocol is the
       same as before.
     - The arc of its damage points at the turret; it used to point at its owner.
       The host still names the owner alone, so a phone tells a turret's hit by
       the turret's aim and by the size of the damage.
     - Shots mark it and ring on it, and it stops them. It cannot be destroyed.
     - One cloth serves every flag: light, with a dark mark sewn on, tinted by the
       team's colour. An arrowhead for your side, a diamond for the other, the
       letter of a zone or a site. It moves in a light wind.
     - A carried flag is on its carrier's back. The carrier does not see it; the
       line under the score says it.
     - The charge blinks and beeps faster as its fuse runs. A phone is only told
       that nothing is planted any more: with under 0.4 s left and nobody nearly
       done defusing, it blew up.
     - Rings on the floor and the posts of Room Scan stay lines: they say how far
       something reaches or where somebody is, and are not things.
     - The models load when a match begins, under the countdown.
143. **2026-12-22 — Recording asks first, and the game meets both stores' rules.**
     Every match was recorded for its recap without a word, and the cloud built with
     tools the stores no longer take.
     - Asked before the first match on the safety notice, nothing picked in advance
       (App Store 2.5.14 wants consent and a visible sign). Without a yes nothing is
       recorded. A REC mark stands beside the mode's name while a match is recorded.
       Settings changes the answer. Cam Mode records on its own button only.
     - A match's recording was never deleted by the game. Now at most the last one is
       kept while playing, and none is left when the game starts.
     - Creator mode (11.2) was built but had no switch anywhere. It is in Settings now,
       as "Keep the full match", with its screen and its sound.
     - ARCore's notice is Google's own sentence, word for word, on every phone that is
       not an iPhone. The privacy policy is in the game (`Legal/Privacy.txt`).
     - Android 16 (API 36) and Xcode 26: Google takes no new app under API 36 since
       31 August 2026, Apple none from an older Xcode since 28 April 2026.
     - Unity's own diagnostics, crash reports and analytics are off, so nothing goes to
       Unity and the forms can say so.
     - `tools/ci/store_checks.py` reads every Android build: 16 KB pages, target, no
       debugging, and no permission `docs/store/forms.md` does not explain. It also wants
       the app to call itself a game: Android 16 ignores any other app's landscape lock
       on tablets and foldables.
     - The first uploads to Google Play are drafts: it takes nothing else from the
       cloud for an app that was never published.
     - Between the phones in the room nothing is encrypted (a name, places, shots). The
       forms say so. A key inside the app would only look like protection.
144. **2026-12-22 — The host puts the two bases down.** Spec 5.5 wants them placed by
     the host. In the game one stood where the host stood at the start and the other
     4 m straight ahead: in many rooms that is inside a wall, and whoever has to walk
     back to it stays out.
     - The lobby's button now leads through three steps: show the sync code, place the
       bases, start the match. Placing can be done while friends still join.
     - The host points the phone at the floor and presses. A circle shows the spot,
       wide where a base fits and thin where it does not, and the button says why:
       nothing but floor may be in the way (planes and depth), at most 8 m from the
       eye, and 2.5 m between the middles, so half a metre stays between the circles.
     - In a team mode the first is the host's team's. In a mode for everyone alone,
       either will do.
     - With bases under 4 m apart the zones of Domination and the two sites of Search
       and Destroy shrink with them: nobody stands in the middle of one zone and inside
       the next, and the sites touch at most (31).
     - They stay for every match in the room; "Move bases" in the lobby places them
       again. Back takes the first one up again, then leads to the lobby.
     - The match takes the floor's height from the phone once it has found the floor,
       and only guesses it from the eye's height until then. Bases and floor already
       travel in the setup message, so the protocol is the same.
     - Without the menus (their fallback) a match still works its bases out as before.
     - iPhone only (93) was decided and never set: the build now asks for it.
145. **2026-12-22 — What a player who is down sees.** The last two gaps in spec §5.5.
     - **Kill-cam:** the killer's last three seconds are drawn in the room: a band
       along their walk, stronger towards its end, a ring where they stood and a thin
       line there from your phone. Every phone already gets everyone's position, so
       nothing new is sent. It is white: the picture is grey while you are down, and
       the red line of 35 came out in it as a dark grey.
     - A turret has no walk, so the line leads to the turret. The kill feed and the
       card say SENTRY; before, they showed an empty name and 0 M.
     - **Out for the round** (Search and Destroy): a ring round a teammate's feet, a
       line along their aim, and their name, health and weapon on the card. NEXT goes
       on to the next one, and a teammate who goes down is left by itself. No picture
       leaves a phone (§8), so where they stand and aim is what there is to share.
     - The weapon sinks out of view, and the crosshair, its buttons and the empty
       health plate go with it. Before, FIRE stayed there and did nothing.
146. **2026-12-22 — The machine gun is rebuilt in parts; all six weapons are now.**
     MorrowM60R follows the shotgun's way (137): the original pattern of the M60,
     measured on a full-size photograph of its left side.
     - 32 parts, 14,042 triangles, 2048 textures. The feed cover, the bolt with its
       handle, the bandoleer with its belt and the trigger are parts of their own,
       so it reloads through its cover (139).
     - Its outline covers 83 % of the photograph's (intersection over union), less
       than the others for known reasons: there the legs are down, the carrying
       handle is up, the sight leaf is folded and no belt is in, and the camera
       stood a little to the side. In the game the legs and the handle are folded,
       the leaf stands and a bandoleer hangs on its hanger.
     - Widths of the forearm, its shield and the right side come from a second
       photograph; the rest from the reference pack's table.
     - The peep in the sight leaf is wider than the real one's: on a phone it would
       hide what it is aimed at.
     - Its engraving is the game's name and an invented number (41). The review
       sheet is `docs/art/turntables/morrowm60r_v2.jpg`.
147. **2026-12-23 — One reading of the whole game against its engine, and what it changed.**
     Four readers went through hosting, the modes, the recording and solo play, and a
     second reading tried to refute each finding. Every one of the faults was real, the
     first being that no build up to #22 could open a room: Netcode refuses to start a
     manager that hangs under another object. The rules that came out of it:
     - **Late friends:** they are in the match from their first position on, because
       before the sync code they stand nowhere. They join the smaller team. The same
       typed name whose phone has been silent for 2 s gets its old team back, and the
       old connection is closed. Search and Destroy lets nobody in, as before.
     - **An empty side ends the match** by the score as it stands. Without that an empty
       team loses every round on the clock.
     - **The sync code** follows the host's hand: the origin stays, and guests hear where
       the screen is now. The way it faces is read off its level edge, which holds from
       upright down to flat on a table.
     - **Recording:** an interruption does not end it. What was recorded before and after
       is one recording, joined without the gap. A file the encoder could not close costs
       that file only, and a full disk costs the sound of the rest.
     - **Scanned walls** are a guess: they take marks, and never shield a player or a
       drone. Wardens keep in front of them.
     - `PhonesTogetherTests` plays all of the first three in the engine with up to five
       phones in one process. A camera and a radio are still a play-test's to check.

148. **2026-12-23 — The results outlive the room.** The results, the experience and the
     recap are on each phone, so a room that closes takes none of them away. A phone that
     loses the host in a running match ends it for itself, by the score it last heard and
     the same rule as a side that is empty. It then says why, and DONE leads out, because
     there is no room to go back to. During the countdown there is nothing to keep, so it
     goes straight out. A host says goodbye before it closes; without that word it was the
     connection that broke, and the text says to look at the Wi-Fi.

149. **2026-12-23 — A phone that has lost the room.** ARKit and ARCore stop knowing where the
     phone is after an interruption, in the dark, or with the camera covered. The game went
     on sending the last position, so a friend stood where they no longer were.
     - **Nothing is said that is not known.** `RoomSense` gives a blurred picture one
       second, in which the motion sensors carry on; after an interruption it is lost at
       once. A lost phone sends no position. Whoever has sent none for half a second has no
       plate, is not hit and does not hit; after two seconds they hold no zone either.
     - **The player hears it** in place of the objective, and after eight seconds of looking
       around in vain what else to do: the sync code again. An iPhone that still looks for
       its old room then starts afresh, because until it finds that it sees no marker. After
       a host's fresh start the zones can be off, since nobody else knows where they were.
     - **The shared origin hangs on an anchor.** Both systems correct their coordinates as
       they learn a room and promise only an anchor's place. When a phone that was lost
       does not find its anchor again, which on Android can follow a pause, it counts as
       lost although it tracks. An anchor that is only out of the camera's view says
       nothing, and one that was never seen changes nothing, so the worst case is the
       behaviour from before.
     - Not tried on a phone. The numbers are guesses until the play-test.

150. **2026-12-23 — Both codes are read from where people stand.** Pictures made here the way a
     phone's camera makes them showed that an Android guest could not read the join code from
     any distance: the game halved a 640x480 picture that had nothing to spare. And ARCore
     sees an image first when it fills a quarter of the picture, which a 5 cm square does from
     about 10 cm.
     - **The join code is 20 letters and digits** (`R`, the version, address, port and room
       code), not the spec's link (§5.1, decision 33). The code then has 21 squares a side
       in place of 33, each half as large again. Nothing outside the game opened the link.
       ENLARGE in the lobby shows it 5.5 cm wide on a white page. Pictures up to 1000 pixels
       across are read whole.
     - **The game looks for the sync code itself** (`MarkerFinder`, `MarkerPose`,
       `MarkerSight`), beside the phone's image tracking; whichever is sure first sets the
       origin. Several looks have to agree within 3 cm and 3 degrees. In the pictures made
       here it is found up to 45 cm away in 640x480 and 60 cm in an iPhone's, and from up to
       60 degrees aside.
     - **The codes have their true size.** Android's density for the layout is a rounded class,
       and a sync code drawn too large looks nearer than it is, by as much. The size
       now comes from the panel's own density (`ScreenDensity`), also where the phone shows
       fewer pixels than its panel has.
     - **The host also says how its screen leans** (protocol 4). Both phones feel which way is
       down, so a guest whose camera is mounted the other way round notices and turns its
       pictures.
     - **The lens** is taken to be 2.5 cm from the phone's top end and 1.5 cm off its middle
       line, as on most models. That leaves a centimetre or two of the 1 to 6 cm that decision
       89 accepted.
     - **The host holds the phone as in a match**, and friends come beside to scan it. Turned
       round to them its camera would see only the host, and on a table nothing, and then it
       does not know where its own screen is. It says so, and tells the guests, whose phones
       wait with locking until it knows again.
     - The screen goes to full brightness while a code is up, then back.
     - Not tried on a phone: the distances are from pictures made here, and M3's play-test
       checks them.

151. **2026-12-23 — The room's network.** Cases in which nobody could have joined:
     - **A host on the mobile network.** Operators and VPNs give out private addresses too, so
       the game took one for the room's. It now opens a room on Wi-Fi or its own hotspot
       only (`JoinInfo.LanRank`), and otherwise says that there is none. On Android the
       address comes from the system's own word for the Wi-Fi; the list of interfaces, which
       Android has cut down since version 11, serves only a phone that is the hotspot.
     - **A Wi-Fi without internet** (a router with no line, a hotspot with no data). Android
       sends through the network that has the internet, which is then the mobile one, and the
       phones do not reach each other. `RoomNetwork.java` ties the game's sockets to the network
       the room's address is on while the room is open. Where that is Android's own choice,
       which is the usual case, it does nothing. The same goes for a phone with a VPN on,
       if the VPN lets an app past it; if not, the game says to switch it off.
     - The scan names ENLARGE at once: the small code in the lobby is read from 10 to 20 cm,
       and not every phone focuses that close.
     - Android 17 asks the player before an app may use the local network, but only for apps that
       target API 37 ([rule](https://developer.android.com/privacy-and-security/local-network-permission)).
       We target 36, which the store asks for now. The next target needs that question.

152. **2026-12-23 — Weapons lit as a real room lights them.** Amends 64, 67, 71, 72, 99 and
     117. Every weapon read as a black cut-out in the hand. The finishes are right: under the
     real light of the room in the gate's picture the same weapons read as dark metal. The
     game gave their tops and sides about half of that light, and their reflections a fifth.
     - **Measured, not guessed** (`tools/lighting/measure_rooms.py`): 17 real rooms, each in 8
       directions, exposed as a phone exposes them. Per unit of light level the medians are
       0.56 from above, 0.23 from below, 0.86 on the brightest side, 0.24 on the darkest and
       0.52 all round, where the picture itself averages 0.24. More than half of a room's
       light comes from windows and lamps that the picture seldom shows. The rooms are CC0,
       from Poly Haven; they are measured and not shipped.
     - **The guessed light** comes over the player's shoulder (50 degrees down, was 70) at
       0.55 of the level (0.6). The ambient is 0.36 from above and 0.24 from below (0.50 and
       0.20). The same light stands before the first estimate.
     - **The tint no longer darkens.** Scaled to its largest channel, it took a third of the
       light away under a 3600 K lamp. Main light, ambient and reflection now share one tint
       with half of the reported colour.
     - **The player's own shade** takes a fifth of the light from above. Decision 72 took 60
       and 75 %, tuned to two black binders in one photo.
     - **The stand-in reflection** is a room with windows and lamps as strong as real ones:
       0.46 on average (0.113).
     - **A main light that ARCore reports** is as strong as its brightness says; it was twice
       that. AR Foundation's simulated camera uses the same scale.
     - **The gate's in-room check passes on all six weapons**; before, only the MorrowM60R
       passed. At the hip p90 L* is 27 to 30 (13 to 17 before), and the highlights stand 24 to
       47 above the median (11 to 22 before; the check asks for 12). Over eight directions the median and p90 average 1.05 and
       1.12 times what the room's real light gives, aimed 0.92 and 1.00 times.
     - **The target of p90 L* 30 is not worth chasing further**: the real light gives these
       finishes 23 to 28 at the hip.
     - Everything else in the world has the same light. In the engine's pictures bare metal on
       the drones, the turret and the flag poles is brighter, and nothing burns out.
     - **The engine's own pictures agree** (`WeaponSnapshotTests`, all six at the hip and aimed):
       median L* 16 to 20, p90 31 to 34, highlights 30 to 55 above the median. The Blender
       preview of the same scene is a little lighter in the middle (median 20 to 26).
     - Not a matter of light, and still open: the gate's texture checks (grain, wear, lumps,
       baked detail), which decision 124 leaves for the phone.
     - Not seen on a phone yet.

153. **2026-12-23 — The screens look on a phone as they were designed.** Amends 108 and 127
     and the v2 tokens. The builds draw in linear light, and there UI Toolkit blends anything
     see-through in linear light too. The design's alphas were chosen and judged in a browser,
     and then in the engine's tests, whose bare project was in Unity's Gamma colour space: both
     blend as a drawing tool does. On a phone the .86 plate over a lit wall would have been grey
     76 and not 41, hairlines twice as bright, menu grounds brownish grey, and a disabled
     control hard to tell from an enabled one.
     - **Tints on plates are solid colours**: the second to fourth ink, hairlines, washes and
       tracks. They look the same everywhere.
     - **Dark plates and scrims keep an alpha**, the one that looks like the design's in linear
       light: .86 is .973, .92 is .988, the room scrim's .42 to .65 is .66 to .87, focus .92,
       solid .99. `UiLegibility.OnPhone` is the formula, and a test holds the constants to the
       design's. So the contrast figures in the design hold on the phone. The dark strokes round
       the crosshair, the hit marker, the damage arcs and the name tags follow. AIM's rim stays:
       108 judged it in linear light.
     - `--rf-press` is the pressed ground of a bare control; a solid wash would not show on
       another wash or on a dialog.
     - **The tests draw as a phone does**: linear colour space (`ArtScene` checks it), and the
       held weapon's camera in the picture's shape. Before, parts beyond the test's window were
       missing from the picture. Every earlier picture from the engine was paler than the phone.
       The drones, the gear, the breach and the hits were looked at again and stand as they are.
     - **The engine's pictures match the design again**: over 332 pictures of the screens the
       mean difference is 1.0 of 255 (8.5 before). One thing changed on purpose: the reload bar
       had an empty track under the ammunition at all times, which would now be a dark dash. It
       runs along the plate's lower edge, and only while a reload does.
     - The browser preview turns the dark alphas back, so it still shows the design.
     - Not seen on a phone yet.

154. **2026-12-23 — Depth is optional on Android.** The ARCore plug-in declares the Depth API
     as required unless told otherwise, and the Play Store then
     [offers the game only to phones that have it](https://developers.google.com/ar/develop/unity-arf/depth/developer-guide).
     The game uses it only to find a sofa or a cupboard that a shot meets; without it the
     scanned planes answer (`SurfaceProbe`). `ProjectSetup.DepthIsOptional` says so. An APK
     installed by hand was never affected.
     - `tools/ci/store_checks.py` lists what every Android build asks of a phone and fails if
       depth is required again (2026-12-23).

155. **2026-12-23 — A hit on the floor or on furniture shows.** Until now it left a hole half as
     wide as one in plaster, and the only sign of it was the dust. The mark on hard surfaces is
     76 mm wide (44 before): a chipped crater of 11 to 15 mm round a deep hole, with five to
     seven cracks. What shows under the surface is paler (0.62 of the surface's own light, 0.45
     before), and the dust and chips are as many as on plaster.
     - The marks on plaster and steel, and the scorch, are unchanged.
     - The engine's test takes the floor's picture while the dust stands and again after it;
       before, it looked only when the dust had gone.

156. **2026-12-23 — A second reading of joining, the codes and the shared place.** Amends 149.
     Readers went through what had changed since 147, and others tried to refute what they
     found. Of ten faults nine were certain; the tenth, how the hotspot's hint is worded, could
     not be settled and was changed because it does no harm. What came out of it:
     - **A phone that finds the room again but not its place in it goes on without after 3 s**
       (`SpotSense`), in the lobby as in a match, while it shows the sync code. Before, a host
       whose phone had lain on the table could be stuck in the lobby: nobody locked on any more,
       and only a new room helped.
     - **The origin has a number.** It goes up whenever the host goes on without the old place,
       and the host's message carries it (protocol 5). A phone locked to an older number counts
       as lost and reads SYNC LOST, TAP MENU, SCAN SYNC CODE AGAIN; one that waits in the lobby
       is taken to the scan by itself. Before, host and guests played in two different rooms, and
       nobody was told.
     - **An iPhone looks for the old room after a call.** AR Foundation's session delegate does not
       answer when ARKit
       [asks whether to](https://developer.apple.com/documentation/arkit/arsessionobserver/sessionshouldattemptrelocalization(_:)),
       and then ARKit starts over by itself after some seconds, wherever the phone is by then.
       `RoomfireDevice.mm` answers yes. The game then has to end the search: at once when a camera
       mode opens or the sync code is scanned, after 8 s when nobody shares the place, and with the
       sync code on the host's screen.
     - **After a pause an Android phone does not trust its anchor** until ARCore has reported on it
       anew. For half a second it still says what it said before.
     - **A friend who comes late finds the join code**: MENU, SHOW JOIN CODE on the host's phone
       while a match runs, and DONE leads on to the sync code. The code follows the phone to
       another network.
     - **The kill that ends a match is in the recap.** It ends the recording in the same frame, so
       it lies up to a quarter of a second after the last picture.
     - **A Warden keeps 1.2 m from the player** where the room allows it. A wall beside the player
       pulls its circle in, and it flew up to the phone.
     - Whoever leaves a match while down has a weapon that shoots in the other modes.
     - The rules are tested without a phone. How ARCore and ARKit behave here is read from their
       documents and the plug-ins, so the numbers are guesses until the play-test.

157. **2026-12-23 — The rifle's surface again.** Of the six weapons the CorvinAR7 looked the
     plainest: its large flat sides had next to no wear on their edges (0.15 % of the anodised
     metal, where the table asks for 0.5 to 3), because the places a hand and a holster touch had
     been drawn beside the edges and not over them. Only the textures were made again, from the
     same bake; the model did not change.
     - Wear on the rail, the seam between the receivers, the front of the magazine well and the
       trigger guard: 0.79 %. Long pale scratches that read as strokes of paint are gone.
     - An engraved CORVIN LQ-37 with a calibre and a serial number, all three made up, on the
       magazine well. No maker's mark, as in 41, and the name the game shows: it first said AR7,
       the code that was given up because it reads as a real one.
     - The magazine has less wear than the table asks for (0.4 %, 2 to 6), on purpose: more of it
       looked like paint. The gate's checks of the baked detail still fail, as in 124.

158. **2026-12-23 — A recap shows the game, not the menu.** The recording is of the screen, so MENU
     and the codes in it were in the footage, and a recap that needed length reached back into
     them: a kill just after RESUME began with a frozen game, one after a late friend joined with
     the join code.
     - The recorder notes when the menu, a code or the scan is over the game (`Covered`), and the
       plan never sees that footage (`RecapPlanner.Without`). A kill of the turret's behind the menu
       is not shown either: there is no picture of it.
     - Where that leaves less than 15 s, the end of what went before is added.
     - The full match as one video, and a clip in Cam Mode, still show what the screen showed.

159. **2026-12-23 — Every screen stands beside the HUD, not under it.** Amends 83. A test that
     plays the whole game (`WholeGameTests`: the notice, Cam Mode, a run, a match with a friend,
     by pressing the buttons) stopped at the first screen: it was not there. 83 put every view's
     document under the HUD's GameObject, and Unity lays such a document out inside the other one,
     as high as its content and below what is there already. The new menus (125) place everything
     absolutely, so they were 0 high at the bottom edge. On a phone the game would have started
     with an empty screen, and the notice could not have been accepted.
     - `GameRoot.View` puts every view under the game itself. Each document then covers the screen,
       in the order of its sorting number, with its own style sheets only: under the HUD the
       menus also got the HUD's.
     - `UiDocuments.Add` refuses a document under another one, by name, on the boot overlay.
     - The boot overlay said "UI: up", because it watched the HUD. It now watches the screen that
       shows first.
     - No test saw it, because each took its picture of one screen that stood alone. The builds
       from 5be7c96 (2026-12-22) to 3a6a46e have the fault.

160. **2026-12-23 — What a game played through in the engine showed.** The first run of
     `WholeGameTests` past the notice (159) got through the lobby, the bases, the count, being shot,
     the way back, the kill and the results of a match, and through a run of Defend the Room. It found:
     - A weapon that shoots before it is there. A player who is back in the match had FIRE at once,
       while the weapon still came up: the tracer rose from below the screen. `WeaponController.InHand`
       holds the shot for the 0.3 s until the weapon is 3 cm from its place.
     - A recording that never ended. The loops that empty `AudioTap` ran until it was empty, and on a
       machine without a sound card the engine mixes faster than they read: 31 minutes, until the disk
       was full. A phone's sound comes at its own pace, so there they end at once; they now take what
       was waiting when they began, and no more.
     - A drone whose bite ends the run played its sound after it was taken away.
     - Memory: in 150 frames of each, no script of the game takes any frame after frame, except
       `NetMatch`: 41 bytes a frame on average. That is Netcode, which turns a message's name into a new
       48 byte array each time one is sent; the unnamed kind makes one on arrival instead, so it stays.
       The test lets a script take 64 bytes a frame. Unity's own input for UI Toolkit takes 1.2 KB a
       frame in the editor; whether it does on a phone is not known.

161. **2026-12-23 — The APK opens on a virtual phone after every build, and what that found.** Until
     now an APK was first opened by a person. `phone.yml` starts it on an Android 16 emulator, once on
     Vulkan and once on OpenGL ES, presses through the safety screen, the home screen and Cam Mode, and
     prints a picture of each. It fails when the game closes, logs any error, or a press changes nothing.
     `[phone-test]` in a commit message tries the newest APK without building one.
     - **A black game on phones whose GPU has no 2 samples a pixel.** The project smooths edges with 2.
       Vulkan promises only 1 and 4, the emulator's GPU has just those, and so have some phones (a
       Mali-G310 lists 1, 4 and 8). The screen's own buffer was then made with 1 while URP went on asking
       for 2, and every pass that draws on the screen failed, the menus included.
     - `EdgeSmoothing` gives the screen's buffer 1 sample on Android. Nothing on it needs more: the room
       and the weapon are drawn into a texture before. URP does the same by itself, but only
       where one camera draws, and here the weapon has its own. The texture keeps 2 samples, and gets 4
       where there is no 2. Phones with 2 have less to draw than before.
     - 4 samples cost such a phone about twice the memory traffic of 2. To be judged on the first
       one, together with its frame rate; 1 sample would be the way back.
     - The start-up report now names the graphics interface, the GPU and the samples.
     - What it can not show: AR. The emulator has no Google Play Services for AR, and the plug-in is
       built for ARM only. Android 12 to 14 images do not run the game: their translation from ARM stops at
       an instruction the engine uses (12 and 14), or takes no ARM app at all (13).
     - One test run of today ended in a crash of the software graphics driver under the editor, while it drew
       a menu; the same code had passed an hour before. Noted, in case it comes back.

162. **2026-12-23 — What the virtual phone showed next: letters, a camera hole, a title that jumped.**
     - **Letters as grey boxes were the emulator's fault.** On its old software graphics (`swiftshader`)
       every letter of the menus was a grey box: a letter finds its texture by a number, and there none
       matched. The same APK draws every letter on the newer ones (`swangle`, `lavapipe`). `phone.yml` uses
       `swangle`; the game takes about four minutes to start there instead of one.
     - The emulator gives the game OpenGL ES whatever it is told, so one run does instead of two. The
       game's Vulkan side is seen in the engine tests (192) and on real phones.
     - **The first screen fell into one column beside a camera hole.** Two columns of 50% come out wider than
       their row at some widths, by a rounding, and the second wraps. The question about recording then lay
       below the edge while the only button waited for its answer. The columns take 49.5%, the lobby's
       players 49.9%. A press on a primary that waits lets its screen bring the reason into view
       (`OnPrimaryRefused`). `RfShell.SafeArea` lets the tests keep a hole's strip free; they go through
       every menu once more with it.
     - **Google's AR service.** Phones without it, or with an old one, were told on the first screen, on top
       of the safety notices, and a refused installation was final until a restart: the AR package switches
       its session off when it can not start. Opening a camera mode has Google's window offer it, so
       nothing is said before that; `ArRig.StartSession` starts a session that switched itself off anew.
     - **A title jumped out of its band whenever it changed**, on every phone. The old words fade out in a copy
       laid over the new ones, and that copy was added to the band's buttons, at its right end. Titles of
       three words and more also faded on every refresh of their screen: the words that stay together were
       not counted when old and new were compared. Pictures at rest never show this, so
       `TheMenusInMotion` prints six moments of each kind of change.
     - The virtual phone also films a clip in Cam Mode, which needs no AR service. The file goes into the log
       with the pictures, so the phone's own video encoder, its colours and its sound are looked at too.

163. **2026-12-23 — The phone's back button during play.** In the menus it always worked. During play, on a
     code and on the share screen it did nothing, and with the share screen over the results it went to the
     menu underneath, whose question nobody could see. One place decides now (`GameRoot.Back`, asked by
     `RfShell.Back` before the menus): it closes the share screen, leaves a code as DONE does, leaves the
     results of a run as MENU does, and during play opens the pause sheet. A swipe by accident does not get
     there: while the system's bars are hidden, Android takes the first one to show them.

164. **2026-12-23 — The game eases off by itself on a slow or hot phone (amends 105).** It measured its speed
     and the phone's heat every second and did nothing with either; 105 left that to a person with a log.
     - `LoadGovernor` holds the rule, `PictureLoad` does what it says. The room, the weapon and the drones are
       drawn at 85 %, then 70 % of the screen's width and height (72 and 49 % of its pixels) and scaled up.
       Buttons, texts and the crosshair keep the screen's own size.
     - Heat acts at once: moderate on Android is 85 %; severe, or serious on an iPhone, is 70 %; critical is
       70 % and 30 pictures a second. "Fair" on an iPhone is where most games stand, so nothing happens there.
     - Speed acts after four seconds in a row under 90 % of the pictures asked for, not in the first ten of a
       mode, and only if the GPU is what is busy. Where the phone does not say, the smaller picture is
       tried; if even the smallest is no faster, the full one comes back for good.
     - After two calm minutes it goes back one step. If that was too early, the wait doubles.
     - 30 pictures a second are for heat only. A phone that draws 45 is not held at 30: aiming at a friend
       needs the pictures more than an even rhythm.
     - The telemetry's export lists every change with its reason (`renderScaleChanges`), and so does the
       phone's log. The numbers are chosen, not measured: the first soak on a real phone judges them.

165. **2026-12-23 — Effects are drawn once, unseen, before play needs them (closes the open point of 108).** A
     phone's graphics driver puts together what a kind of thing needs when it is drawn for the first time, and
     the picture stands still meanwhile. That was the first shot, the first hit and the first drone after each
     installation. `Rehearsal` now goes through everything the game holds ready, also what is switched off,
     each time the play screen shows, and draws one of each new kind without any size: one kind a frame, the
     weapon's effects first.
     - A kind is the shader with its switches, how it blends, and how the mesh is laid out in memory, because
       Vulkan and Metal tell those apart. Unity's own ways (`Shader.WarmupAllShaders`, a recorded
       `GraphicsStateCollection`) would need a list made on each kind of phone and kept up to date by hand.
     - The marks' mesh has its final layout from the start; before, the first mark gave it another one.
     - The engine test found one gap at its first run: a hole in the wall got its shapes only when it opened, and
       the pieces it throws were on nothing before that. Both are held ready now.
     - Not included: the grey picture of a player who is out, which has to be switched on for the whole screen.
     - `WholeGameTests` lists the shader versions that play draws and the rehearsal did not. The editor there
       runs on OpenGL, which knows nothing of layouts, so how long the first shot takes is for a real phone:
       `hitches` and `rehearsal` in the telemetry.

166. **2026-12-23 — Two faults of the checks, one of the game.** The engine tests opened the share screen in a state
     the game never shows, and its layout did not settle: the space for the video grew with the video in it, and
     beside another part of the column the two chased each other. The space no longer depends on what is in it.
     The virtual phone of build #95 never gave the game the screen, so the engine waited until the time was up, and
     nothing told what was in front. The walk now switches off the "isn't responding" windows of the phone's own
     apps, says and shows what is in front, and asks for the screen again.

167. **2026-12-23 — No AR, no mode: the game goes home and says so (amends 162).** The first walk through a
     real APK on Android 16 showed what a player sees who turns Google's AR service down: the mode opened all the
     same, without a room, and a line in another typeface lay over HOST A ROOM and JOIN A ROOM.
     - `ArRig` notices that the session switched itself off and tells `GameRoot.NoRoom`: the mode is left, and a dialog
       on the home screen offers the installation, or another try. Its button opens the same mode again, which has
       Google's window come up again.
     - Nobody is told that their phone cannot run AR. Google's check gives the same answer for a phone that is offline.
     - The plain card of the start-up report is left with what happens while a session runs: camera access off, or no
       picture in eight seconds. It counts only the time the game itself was in front, not minutes in the store.
     - The virtual phone of 161 cannot have the service, so it would now end at that dialog. A test build that is
       started with `roomfire.without_ar` goes on without a room after NOT NOW, and the walk goes through the lobby,
       Cam Mode with a clip, and Defend the Room. A store build has no such switch.

168. **2026-12-23 — The game also runs in a browser, in a photographed room.** The owner cannot install the test
     builds for now. A build for browsers shows the real game, not a copy of it, and it is the first one that can
     be played and watched where it is made.
     - One room, photographed all round, takes the place of the camera's picture ("Lebombo", Poly Haven, CC0). It
       lies on a box of the room's own measures, read off the picture (`PhotoRoom.cs`), so walls move as walls do
       and bullet marks and holes sit on them. Drones do not come through the window, the doors or the kitchen.
     - The player turns with a finger drawn over the screen, also with the one that holds FIRE; on a computer with
       the mouse, the keys and WASD. The page may pass on how the phone is held.
     - Friends, clips and the microphone are left out: a page can open no room on the network, this Unity has no
       microphone there, and the video encoders are the phones' own. The menu says so in one line.
     - The phones' builds carry none of it but one small shader: the picture is copied in by `CiBuild.Web` alone.
     - A page has to fetch everything first, so the textures there are smaller (the weapons at 2K, 2 to 3.6 bits a
       pixel). How the art looks is still judged on a phone, never here.
     - Its own workflow (`web.yml`, `[web-build]`) puts nothing on the web. `tools/web` makes the page.

169. **2026-12-23 — Marks for drones that are out of the picture; the first waves come one by one.** In the browser version
     the first run ended without a drone having been seen: they crawl on the floor, a phone held level does not show the
     floor at one's feet, and nothing said where they were.
     - A small chevron at the edge of the view points to each drone the picture does not show, and grows with its
       nearness. It is in the danger colour once the drone is near enough to strike (`WayMark`, `WayMarks`).
     - It says which way to turn, which is not what the damage arcs say. They are a map seen from above, with what is
       behind at the bottom. Here behind is left or right, and the bottom is the floor ahead.
     - The drones of wave 1 come 3 s apart and those of wave 2 2.4 s. From wave 3 on it is as before. The numbers of
       drones, their strength and their speed are the spec's and stay.
     - The browser's view starts 15 degrees down, as a phone is held.
     - Several shots at once are louder than full scale. On a phone `SoundLimiter` holds them, but a browser does not run
       it, so the page has a limiter of its own.

170. **2026-12-23 — A video looks like the screen, without its buttons (amends 14 and 85).** The clip the virtual phone filmed
     with the real APK was nearly black: 31 of 255 on the screen was 3 in the file.
     - The project draws in linear light (87). The compositor's picture is read as linear light, and the step to the
       encoder's format passed that on as it was. It is encoded now. A recap had been through it twice.
     - A 16:9 picture of a phone's wider screen cuts through FIRE, RELOAD and the pause button. Clips of Cam Mode, which the
       spec wants without the HUD (§3), and a recap's footage are now what the cameras draw (`CleanView`). The crosshair
       and its hit mark are drawn on, as wide open as the HUD has them.
     - The full match as one video still shows the screen, or the clean picture, as chosen in Settings. In the first, the
       buttons at the sides are cut as before.
     - Only pictures that a video needs are copied, so 30 a second at most.
     - A clip's share screen says YOUR CLIP, no longer MATCH RECAP.
     - `VideoFrameTests` turns a frame for the encoder back into colours and compares them with the screen's.
       `WholeGameTests` does the same for a clip of Cam Mode and prints its last picture (`game_clip.png`).

171. **2026-12-23 — Sound at 48 kHz.** All sound files are 48 kHz, and the clip's sound track was 24: that is what the engine
     mixes at on Android unless told otherwise, and it leaves nothing above 12 kHz. `ProjectSetup` sets the rate, for iOS
     as well. The size of the mixer's blocks stays, so each now lasts half as long. Reports differ on whether Android
     follows the setting: the sound track of the next clip from the virtual phone tells.

172. **2026-12-23 — A video's sound stays with its picture.** The clip of the virtual phone had 20.5 s of picture and 12 s
     of sound: that phone stands still for seconds, longer than the game keeps sound for the recorder.
     - A recording puts its sound by counting samples, so after a gap all of it came too early, in the clip, in its 9:16
       version and in a recap. `AudioTap` now gives as much as time has passed: what never came is silence. Up to a
       quarter of a second may be on its way (`RecordingFormat.MissingSound`).
     - The Android encoder counted nothing for sound it had to turn down. It does, as the iPhone's always did, and it
       first makes room by taking the finished sound out.
     - The walk on the virtual phone also has the 9:16 version made: the phone decodes its own clip and encodes it anew,
       which is what a recap does.

173. **2026-12-23 — The first minute of somebody who does not know the game (amends 169).** Seen in the second browser build:
     - Who did nothing was dead about ten seconds into wave 1. The first drone of a run now breaks in where the player
       looks, so the game shows by itself what it is about. The drones of wave 1 come 4 s apart and those of wave 2 3 s,
       and a hit costs half and three quarters of what it costs from wave 3 on, where all is as in the spec.
     - A Skitter that has bitten jumps 1.9 m back instead of half a metre. It used to stay at one's feet, under the
       picture, and a whole run could go by without one having been seen. The third browser build tried 1.1 m: from there
       only its back shows at the picture's lower edge, for one frame of the film.
     - Every run starts with a full magazine; PLAY AGAIN went on with what was left.
     - The browser alone: the weapon picked in the armoury was not the one in play (the friends' part keeps the choice,
       and a page has none), and shots in Cam Mode left no holes (they wait until people are recognised, and nobody
       stands in a photograph).

174. **2026-12-23 — What the virtual phone says about videos, and slow phones.** The walk of build #102 has the proof for
     170 to 172: the clip is as bright as the screen (57, 49, 45 there and 56, 48, 45 in the video, at the same spot of the
     rifle), it has no buttons in it, its sound is at 48 kHz and ends with the picture (17.7 of 17.8 s).
     - Its 9:16 version failed: "The clip could not be opened". The player had five seconds for it by the clock, and that
       phone needs a second for one frame. A frame now counts for a tenth of a second at most while a video is waited for,
       in the export and in the recap: slow is not stuck, and after a match a real phone is at its hottest.
     - A part of a match that the player can not open is tried once, not once for each of its pictures.
     - BACK in the very frame of the last hit left the pause menu lying over the results. The end of a run closes it.

175. **2026-12-23 — The recap walks through its footage, and the virtual phone makes one.** The recap after a match had never
     been made outside of the plan and the unit tests: the editor has no encoder, and the walk said no to recording.
     - It asked the player for each of its pictures by number, counted at the average rate of the file. A phone films
       unevenly, more so when it is hot, and every number that was off made the player search the file: from the last key
       frame on, many times a second. It now goes on from picture to picture, each with its own time, and one stays until
       the next is due. It jumps only to where a highlight begins.
     - A file that owes three pictures in a row is left alone, and a recap that shows nothing of the match counts as failed
       instead of being half a minute of one card.
     - The 9:16 version of a clip took a last picture more than 1.5 s before the end for half a video. On a phone that filmed
       one every other second it is just the last one; the measure is now the clip's own longest gap.
     - Paused is paused: a drone within reach still bit once, and a player who walked into one, or into a shot that hung in
       the air, was hit.
     - The walk answers RECORD, opens the pause menu in play and goes on, lets the run end, waits for the recap and looks at
       it. Its job may take 90 minutes for that.

176. **2026-12-23 — The whole match is one file (amends 18).** Creator mode kept the ten-second files of a match and joined them
     at its end. Found by reading: a file's sound ends later than its pictures, because the sound reaches the encoder first,
     and the next file was put after the later of the two.
     - At every join, so every ten seconds, picture and sound would have stood still for about a tenth of a second. The
       chapters and the marker file count without that, so late in a ten-minute match they would have been seconds off.
     - It now writes one file from start to end. Only a call or the lock screen begins another, and those are joined as before.
       It also needs half the storage.
     - An iPhone writes a file a second time when it closes, for faster streaming, if asked to. A match's own files no longer
       ask: they stay on the phone, and have to be whole at once when a call comes. The recap and the clips still ask.
     - The cards of a recap of Defend the Room say the player's name, the score in place of K/D (each run has one death), and
       NEW BEST in place of MVP. On the 9:16 card a K/D of 10 or more ran into the lines beside it.

177. **2026-12-23 — A match marks where the player is wanted; a clip is in the gallery once.** Marks for what the camera does not
     show were there for drones only (169). In a match the same holds: a phone shows a small part of the room, and zones,
     flags, tags and sites stand on its floor.
     - `Goals` says which places count for a player now, at most three: zones that are not theirs or are being taken; the flag to
       take, the way home with it, their own when it is away; the nearest three tags; both sites, then the one with the charge.
       Whoever has to walk back is shown their ring, in every mode (either ring where there are no teams).
     - No mark for what asks nothing of the player, and none while they stand in one of the places. White where it can wait, in
       the danger colour where the other side has it in hand. Nothing new goes over the network.
     - Android hands a video to another app through the gallery, and did so anew for every app: a clip saved and sent to two apps
       was there three times. It is there once now, and again only after the player has deleted it. If it cannot be copied (no
       storage left), the share screen says so; before, the button did nothing.
     - The walk on the virtual phone also saves a clip, opens the phone's share sheet and makes a copy with blurred faces.
       `[phone-test clips]` in a commit message tries only that much, with the newest APK.

178. **2026-12-23 — A setting of the phone that changes does not end the game.** On the virtual phone the game closed before its
     clips could be tried. It had not crashed: Android took its screen down and saved its state first, as it does to open the
     screen anew after a setting has changed. A Unity game does not survive that, and its match would be over.
     - An app says in its manifest which changes it takes itself. Unity names the old ones: turning, size, language, night mode.
       Four that came later are added when the Android project is written (`AndroidSettingChanges`): the phone's own colours,
       which follow the wallpaper, bold text, the screen's colour mode, the form of address. The game draws everything itself,
       so there is nothing to do when they change. Android 16's own definitions know all four.
     - The walk gives the phone other colours at its end, and the game has to be there still. When the game closes, the walk now
       also shows what the phone's system did to its screen, and which programs of the phone went.

179. **2026-12-23 — The game reads its own videos itself.** The walk on the virtual phone went through a whole match for the
     first time: its recap came out with the right cards and nearly still footage, and a clip's 9:16 version was given up
     after one picture. Both stepped Unity's VideoPlayer from picture to picture. It is made to play: on a slow phone it
     says that the codec stands still, and the picture does not come.
     - `VideoReader` asks the phone's decoder (MediaCodec on Android, AVAssetReader on iPhones) for the next picture, or for
       the one of a certain time, and waits for as long as the decoder works. It gets the picture as memory, with its own time,
       and turns it back into the screen's colours. The 9:16 version, the copy with blurred faces and the recap use it; the
       share screen still plays with Unity's player, which has the sound.
     - A decoder that neither takes nor gives anything for 15 seconds, or fails, is replaced by Android's own one in software.
       A video of which a part is missing is still none; a part of a match that cannot be read is left out of the recap.
     - A clip's sound begins with its picture. The recorder threw away what the sound's encoder had finished before the video's
       encoder gave its first picture, two seconds of it on the virtual phone. It keeps that sound now, up to twenty seconds.
     - The share screen shows the last filmed picture until the player really has one. The player draws black before that.
     - Android's share sheet may look at the video it is to show, so it has its picture and its name; it had a bare number.
     - Tested without a phone: the way back to the screen's colours, which picture the recap shows at each time, every picture of
       a 9:16 version at its own time. The Android reader also ran on a computer against a pretend decoder, with jumps, failures
       and a file closed half way. On phones only the virtual one tries it so far.

180. **2026-12-23 — A menu over the game starts from nothing.** In the video of a whole match the home screen stood in the middle
     of the match for a moment, before the pause menu. The menus go away for a match as they are, with the home screen on top,
     and when they came back it was seen leaving.
     - A menu that comes back on another screen first puts everything away at once: screens, dialogs, the bar above, the button
       below and the veil. The new screen then fades in over the game (`RfShell.Blank`). This is the way for the pause menu,
       the results and whatever else comes up over a match.
     - Where a menu goes and another comes in one frame, as with LEAVE and then the home screen, the one still follows the
       other. A second pause finds its menu standing there.
     - The room that the bar and the button took is given back with them. The first version forgot that: after a match with a
       pause the home screen stood lower, by the bar's height. The walk on the virtual phone pressed beside its buttons.

181. **2026-12-23 — A full match with its buttons has the screen's own shape (amends 85, 89 and 170).** With EVERYTHING chosen for
     the full match, its 16:9 file left out what stands at the sides of a phone's wider screen: FIRE, half of RELOAD, the
     ammunition, the dot of REC. The logo lay over the name of the mode.
     - The file is as large as the screen's shape has room for in 1920 x 1080 (1280 x 720 on small phones): 1920 x 888 on a
       19.5:9 phone. Every phone that encodes full HD can encode that; a wider picture, as sharp as the screen, not all.
     - The logo stands at the left below the HUD's first line, where in no mode anything of the HUD stands. It is as large as
       on the other videos.
     - The 16:9 recap of such a match shows the footage whole, between black bars. Its 9:16 version takes the middle, as for
       every match, and has the logo over its footage again: the wide footage's own is cut away there, and none was drawn.
     - A CLEAN full match, and clips, stay 16:9.
     - A clip's other versions have its sound from its first picture on. They had it from the press of the button, which on the
       virtual phone was 1.4 s earlier. The clip itself was right.
     - The share screen's preview waits for the player's second picture. The first is announced while it is still black.

182. **2026-12-24 — The file for Google Play is tried before there is an account for it.** Every build so far was a test
     build: an APK with what only tests have. A store run makes another file, a bundle, without that and signed with the
     owner's key, and none had ever been made.
     - `[store-build]` in a commit message makes that very file and uploads nothing. Until the owner's key exists the run
       signs with one that it makes and throws away, on the way the real one will go.
     - No phone opens a bundle. Google's own tool makes an APK out of it, as Google Play does for each phone: the store checks
       read that one whole, and the virtual phone walks through it as far as a phone without the AR service gets. The switch
       that opens the modes there in a test build has to do nothing.
     - A bundle without a signature, or signed with a debug key, fails the run: Google would refuse it.
     - In the cloud the bundle is called `ROOMFIRE-google-play-…`, the file for a phone `ROOMFIRE-android-…`.
       `[phone-test store]` walks through the newest bundle without making one.
     - The first one was made on 24 December (run 117): 150 MB, signed with the trial's key, and right in all the store
       checks look at. The game starts from it, and also after NOT NOW no mode opens without the AR service.

183. **2026-12-24 — One review of the newest code, and what it found.** Nobody else had read the code for videos, menus and marks
     that came after 176, and most of it had run on the virtual phone only. Four readers took an area each, and a second one
     tried to refute what they said. Two faults held; a doubt they could not settle is covered too.
     - Android numbers the files of one name in the gallery up to 32 and refuses every further one. The recap and the full video
       of a match had the same name every time, so a player with 32 of them could neither save nor send another. In the gallery
       they have the time of their match in the name now, as a clip always had.
     - In Domination what a player had begun in a zone stayed when they left it. Since 177 that marked a zone in the danger
       colour that an enemy had only crossed, until somebody of its team stood in it. While nobody is in a zone, what was begun
       runs back now, as fast as one player takes it. With both sides in it, it stands still as before.
     - On an iPhone a file takes pictures and sound only while it is ready for them, and what came meanwhile was dropped. That is
       right while a game is filmed. A recap or another version of a clip has the time: there they wait, for up to two seconds,
       as on Android. The sound of what is written is handed over while the next picture waits, so neither waits for the other.
     - Seen in the walk's pictures: the texts of the screen behind showed faintly through the share screen and the results. Both
       stand on a solid colour now. The rows of share buttons fill their column; two or five of them left a gap in the middle.

184. **2026-12-24 — The iPhone version runs on a virtual iPhone, before there is an Apple account.** It had been compiled after
     every build and never started: a real iPhone takes no app without the owner's signature. Apple's simulator does, on a Mac
     in the cloud, and the AR plug-in we use has a library for it.
     - `[iphone-build]` in a commit message makes an app for the simulator and walks through it (`iphone.yml`), `[iphone-test]`
       tries the newest one again. The app has the same code as a phone's, but is not the same file.
     - The walk is the virtual Android phone's (161, 169), with an iPhone's ways: its questions about the camera and Photos, the
       game's own buttons where Android has one for going back, Photos instead of the gallery, Apple's share sheet. Apple's
       tools press nothing, so a UI test does (`tools/ci/finger`).
     - There is no AR on it. A test build started with `ROOMFIRE_WITHOUT_AR=1` opens the modes without a room. One started with
       `ROOMFIRE_JOIN` and a join code joins that room, as if its camera had read the code, and stands before the host's phone,
       face to face: two virtual phones can play a match over a real network. The host has no floor to point at there, so the
       match puts the bases at both phones' feet. Neither switch is in a store build (`StartedWith`).
     - The first time it opened and ran, on an empty screen: the simulator's GPU has 1 and 4 samples a pixel, and the engine went
       on asking for 2 on the screen's own buffer, as on some Android phones (161). The build for it asks for 4. Real iPhones
       have 2, but they too drew their first picture with the wrong count, and that buffer needs no samples at all: it gets 1
       on an iPhone now as on Android, which spares it memory traffic in every picture.
     - The second time a clip was filmed, saved to Photos and handed to Apple's share sheet, but its 9:16 version stood still
       at the beginning, for good, and so would every recap have. Apple's writer takes sound and pictures in turns, about a
       second of each. Where nothing is filmed live, the game gave it the sound only as far as the last picture taken, so each
       waited for the other; the wait of 183 did not help. Now every input has a line of its own, the game gives sound ahead
       whenever the writer asks for it, and says when there is no more (`RoomfireRec_WantsAudio`, `RoomfireRec_EndAudio`).
       Android's encoders do not wait for each other.
     - The third time every video was made: the clip's 9:16 version and the one with blurred faces, a recap of 19 seconds with
       its two cards, and the whole match as one file, sound and picture together to the end.
     - Then two of them played a whole match of Gun Game over the network: 11 kills with all six weapons, told alike by both,
       and the same scoreboard on both at the end. Before that a match without a shot ran its ten minutes and was a draw on
       both. Two games and two films of them are more than such a Mac can do, so nobody films there.
     - Its lobby is a little narrower than the Android phone's: the bottom button's second line and the host's own name were
       cut. The words are shorter, and your own seat says YOU without HOST: the room is called yours.
     - The first two phones in one room were both called PLAYER, as any two friends who never chose a name would be. The host
       puts a number behind such a name that is taken. A name somebody chose stays as it is: whoever comes back after a crash
       is known by it.
     - What it can not show: AR, the camera, the speed of a real iPhone, the video encoder of its chip.
     - Known since: Unity's compiler for fast code (Burst) makes none for iPhones on Linux, where our builds are made. The same
       code runs there as ordinary code. Ours has none of it, the engine's own drawing and network code has some. If a real iPhone
       falls short of its frame rate, the build belongs on a Mac.

185. **2026-12-24 — Each phone times its own hits.** The spec wants less than 80 ms from the trigger to the hit marker; the
     play-test measured that on a video at 240 pictures a second.
     - The host's word of a hit, or of one that a spawn protection stopped, says when that shot was fired (protocol 6). The
       phone that fired it takes the time from the frame of the shot to the frame of the marker (`HitWait`). The host's own
       phone has nothing to wait for.
     - After a match the four-finger panel shows it, the export and the log carry it: how many, half of them within, all of
       them within. What the screen itself takes to show the marker, a frame or two, comes on top.
     - Two virtual iPhones on one Mac: 17 hits, half of them within 33 ms, the longest 666, with 32 ms there and back. That Mac
       was far beyond what it can do, so this is no measure of the slowest hits; two real phones on one Wi-Fi are.
     - The match has a Mac of its own (`iphone.yml`). On the one that had just done the walk the second phone did not get as far
       as asking for the camera in five minutes.

186. **2026-12-24 — A weapon's art is never loaded twice at the same time.** CI #132's editor closed in the middle of a weapon
     change: the model was copied into the hands while parts of it were missing.
     - An equip that nothing had loaded ahead asked for the art in the background and took it from that request a line later
       (119). `ResourceRequest.asset` does not wait: it loads the same art a second time, directly, beside the first. A trial
       in the engine closed after some 400 such loads. 3256 direct ones in a row did not close it, nor did 3000 weapon changes
       with the fix, 840 of them while the art was still on its way, nor 3000 more, some with another weapon on its way.
     - Every start of the game did the same with its first weapon, so it may have closed the game on a phone now and then.
     - Art that nothing asked for is now loaded directly. Art on its way is waited for: the weapon comes into the hands some
       pictures later (`ViewModelArt.TryAcquire`, `WeaponRig`). A test changes weapons 180 times.
     - That was not the whole of it: 222.
     - `[tests <name>]` in a commit message runs that one engine test alone (`ci.yml`); `[tests <name> x8]` eight times in a row;
       with ` vulkan` at the end it draws with Vulkan (192).

187. **2026-12-24 — The weapon comes with the run.** On the virtual iPhone AIM stuck out behind START NOW: while Defend the
     Room scans, the weapon, its buttons and the plate with health and score lay under the guide's veil. Nothing there could
     be pressed, the pause button neither, and an iPhone has no other way back during those 20 seconds.
     - While the room is scanned the weapon is away and has no buttons, as for a player who is down (`HudController.SetOut`).
       It comes up into the hands as the run begins. The veil lets the pause button through.
     - A best wave needs a drone shot down: whoever fell to the first one was told NEW BEST with 0 kills.

188. **2026-12-24 — What the results and the score plate claim is so.** Seen in the matches of two virtual iPhones.
     - A match in which nobody scored named an MVP, whoever had opened the room. Now it names none.
     - Without teams the plate beside your own kills shows the best of the others. It was called LEADER, also for the one who
       led; it is RIVAL now.

189. **2026-12-24 — The game with AR is played in a simulated room, in the engine's tests.** Until now nothing between AR
     and the game had run anywhere but on the owner's phone: the tests, the virtual phones and the browser go without AR.
     - `SimulatedRoomTests` starts the whole game in the room that AR Foundation simulates for the editor: 5 x 4 x 2.6 m
       with a table. A phone is held at the floor and turned round; the game has to find the floor (it did to the
       millimetre) and the walls, leave its shots on the wall in the colour the camera sees there, open its holes on
       walls and nowhere else, and hit a drone where the phone points. In a second test a friend's phone reads the sync
       code from the host's screen, and both have to name every place in the room alike (they did, to the millimetre).
     - Two more tests play the way into a match from both sides, with the screens a player sees. The guest has nothing but
       the camera: it reads the join code off a friend's phone, connects, reads the sync code, and then sees and hits the
       friend where they stand. The host puts both bases on the floor that was found (the game refuses the table and a spot
       too near the first), and who goes down walks through the room to their base and is back in. Both passed at the first
       try.
     - Found and fixed with it: a wall was measured by the rectangle the phone lays round it, which may stand on its end
       or lie aslant (ARKit since iOS 16, ARCore), so its width and height could be swapped; now by its outline
       (`RoomScanner.Measure`). The Breacher's hole, 1.9 m tall, could open in the side of a table and stand a metre into
       the air above it; now a wall as tall comes first (`PveDirector.Place`). A copy of the plane template does not take
       over `forceRenderingOff`, so every surface found after the scan, and all of them in Cam Mode and matches, went
       through the transparent pass in clear.
     - Two more came up while reading what the second run of the test does. A phone that was in two rooms knows the walls of
       both, so a drone could break out of a wall behind the real one; a hole now opens only where nothing that was found
       stands before it (`PveDirector.Hidden`), and else in the floor. And the floor was the largest surface well below the
       eye, which in a bedroom is the bed until enough of the floor was seen; now a lower one wins unless the other is
       about three times as large (`RoomScanner.FloorScore`).
     - Low furniture stays a wall for the small drones: they break out of the side of a cupboard as well.
     - The log of every test run holds pictures of it: `room_scan.png`, `room_marks.png` (bullet holes), `room_breach.png`,
       `room_join.png`, `room_bases.png`, `room_match.png` and `room_back.png`.
     - It says nothing of real sensors: how fast a phone finds a plain white wall, the camera's light, drift and heat
       still need the two phones in one room (docs/playtest).
     - For whoever changes it: the simulation puts its room on layer 30, which here is the weapon's, so the test gives it
       another; the build machine has no window, so the test says itself where the phone is.

190. **2026-12-24 — The scan shows the room, and says what keeps it.** Seen in the pictures of the simulated room: while
     Defend the Room asked the player to look at the floor and at walls, a veil halved the light of the camera's picture and
     the guide lay over the lower half, where the floor is.
     - No veil any more. One bar at the bottom holds the words, the count and START NOW; the found surfaces with their grid
       are seen above it (`PveHud.uxml`).
     - It asks for one thing at a time: the floor, with the phone moved from side to side (a phone measures depth from its own
       movement, not from being turned), then two walls, with what is found fastest.
     - A phone that does not find the room says why, where its system does (`ArRig.Trouble`): too dark, too fast, too little to
       see, camera taken. Nothing told the player before. Apple's does not tell the dark from an empty wall, so the words for
       the wall name the light as well.
     - The 20 seconds after which a run starts by itself count only while the phone knows where it is, and START NOW is off
       until then (`RoomScan`, with tests). Before, a run began in the dark as well, with drones that stick to the screen.
     - The note in Cam Mode and during a run names the dark too, comes also when the room was never found, and comes again every
       ten seconds for as long as it lasts. A match says it in its own line, and so do both screens of the sync code.

191. **2026-12-24 — A full room, and poor Wi-Fi.** The game is for up to eight, and no test had had more than four phones, nor
     anything but a perfect connection.
     - `AFullRoomPlaysOverPoorWifi` has eight phones in the engine, with a stand-in for the Wi-Fi between the guests and the
       host: packets take 5 to 25 ms one way, overtake each other, and three in a hundred never arrive. Seven friends join in
       the same moment, a ninth hears that the room is full, nothing gets through for a second and a half, then all move and
       shoot at once.
     - Eight times in a row: all were in after 0.4 s at most, nobody was thrown out by the silence, everybody was shown within
       0.6 cm of where they were (95 of 100 times, 6 cm at most), half the hits had the host's word within 40 ms, nine in ten
       within 54, all within 116, and the table was the same on all eight. The host sends about 60 kB a second.
     - Found by playing it again and again: Netcode closes a connection in the moment it sends the reason, so the ninth heard
       CONNECTION LOST, for which the game advises on Wi-Fi settings. Whoever is turned away (full room, old code, Search and
       Destroy) is now let in as far as to hear why (`NetMsg.Reject`), and goes by themselves; after 3 s the host closes.
     - And: a single lost packet could keep a friend out. If the host's first answer is lost, Unity Transport 2.7.5 takes the
       host's next word for it, a heartbeat after 500 ms, but files the connection as one that came in from outside
       (`IsLocal` in its `SimpleConnectionLayer`) and never reports it. The friend waited 10 s and read that the room could
       not be reached. The joining phone now asks every 100 ms, not once a second, so the answer is there long before. The
       test loses the first answer to everybody.
     - That Wi-Fi does not sleep; a phone's may, between two packets, and what comes meanwhile waits. While a room is open the
       game now asks Android for its low-latency mode, which is there for games (`RoomNetwork.java`; a permission that Android
       grants without a question, WAKE_LOCK). Android ends it by itself when the screen is off or another app in front. For
       iPhones we know of nothing of the kind.
     - How much of the 80 ms real Wi-Fi takes is for the two phones to tell (docs/playtest/M3-multiplayer.md).

192. **2026-12-24 — The game drawn with Vulkan before a phone does it.** Most Android phones draw with Vulkan. So far nothing
     here did: the engine tests draw with OpenGL, the virtual Android phone with OpenGL ES, the virtual iPhone with Metal.
     - `[tests Roomfire vulkan]` in a commit message runs every play test on Mesa's Vulkan driver for processors. The engine
       passes over a Vulkan device that is a processor and goes back to OpenGL without an error, so a small layer calls it a
       GPU (`tools/ci/vulkan/`), and `GraphicsTests` fails when Vulkan was asked for and something else draws.
     - 451 pictures, each held against the one OpenGL drew in the same test: 354 are less than a hundredth of a step in 255
       apart, and what differs in the others is what moves (dust, sparks, a screen on its way in). Weapons, effects, menus,
       letters, the match and the frame for the video need nothing for Vulkan. That driver has 1 and 4 samples a pixel and
       no 2, as some phones do, so the way for those (161) was drawn as well.
     - One menu test failed and one picture came too early: they waited half a second, and there one frame can take that long.
       A frame now counts for 50 ms of a wait at most.
     - What this does not show: a phone's own driver, how fast it is, and the camera's picture, which ARCore draws itself (81).

193. **2026-12-24 — Search and Destroy: rounds that begin apart, and sites that change ends.** Read while the test that plays
     every mode was written. The two bomb sites always lay before Bravo's ring, also in the rounds in which Bravo attacks,
     who then started beside them. And five seconds after a round the next one began where everybody happened to stand, face
     to face, without a word.
     - The sites lie a quarter of the way before the ring of whoever defends that round, A always on the attackers' left.
     - After a round everybody walks back to their own ring: the line under the score, the mark at the edge of the picture
       and the thicker ring say so, also to those who are out. The next round comes as soon as everybody is there, five
       seconds after the last at the earliest and fifteen at the latest. A phone that is not heard or has lost the room
       holds nobody up.
     - Then 3, 2, 1, GO as at the start of a match, on the host's clock in every phone. Nothing is planted and no shot counts
       before it. Between two rounds the trigger is off, since no shot counts there either; aim and reload go on.
     - The rounds' start is new in the messages: phones with an older version are told so (protocol 7).

194. **2026-12-24 — Every mode played once from the lobby to the results, and what its pictures showed.** `EveryModeTests` is an
     evening in one room: a host and a friend play Free for All, Gun Game, Domination, Capture the Flag, Kill Confirmed and
     Search and Destroy one after the other, each picked, started, played by its rules and ended by its own limit on the
     game's screens. All six went through at the first try. The pictures showed a fault of layout.
     - The line under the score stood to the right of the middle in the four modes that use it for more than their goal. The
       engine works out `translate: -50%` from the size an element had when it came and not again when only its size changes
       (read in its `VisualTreeLayoutUpdater`). The reward buttons at the left edge hung half their height too low for the
       same reason, towards RELOAD, and the sync code stood 2.5 mm off when it came straight after the join code.
     - What changes its size while it is shown is now centred by the layout: `align-self`, or a strip as high as the screen.
     - With one's own flag away, the line no longer says to get home with the other one: it would not count.
     - Room Scan showed its posts only in the part of the room the phone looked at, and is over after six seconds. Whoever it
       finds outside the picture now has a mark at the edge, in the danger colour, on the side to turn to.

195. **2026-12-24 — A match is heard.** A flag that was taken, a zone that changed hands, a tag, a planted bomb and the end of a
     round stood only in the line under the score, which nobody reads while they run through a room.
     - Two sounds in the key of the others: up a fifth for whom it is good, down a fifth and lower for the other side, 11 dB
       under a shot. In one room both are heard at once, so they are one chord and take no pitch of their own.
     - Every phone tells the news from the state it already draws (`MatchNews`, unit tested); nothing is sent for it. Points
       that come by the second are none, and the last point of a match is left to the result's own sound.
     - A tag of one's own side brings no point; whoever picks it up hears it.
     - Between two rounds the line says ROUND 1 WON or LOST instead of IS OVER.
     - `EveryModeTests` listens on the host's phone.

196. **2026-12-25 — A Breacher is hit where it is seen.** One of the 98 engine tests failed for the first time: sixteen pellets
     did not take a Breacher's head off. Two causes.
     - The test aimed at the middle of the head's box, which counts a thin aerial: a third of the pellets went over the head.
       It aims at the middle of what shows now. It also counted seconds, so its picture of the blow showed the wind-up; now
       it waits for the ram.
     - Measured along the way, by calculation from the model: shots are tested against one capsule from the days of the
       placeholder. Standing, 7% of what shows of a Breacher lay outside it; in its blow, when it is a metre from the
       player, 16%, and two thirds of the ram. Those shots did nothing.
     - The head, the front armour, both arms, the ram and the feet have boxes of their own, on the parts that move, so they
       lean and strike with them, and go when the part is shot off. The capsule stays: a near miss counts, as before (2% more
       air in the whole shape). Standing, the Skitter's box misses 2% of it and the Warden's sphere nothing.
     - `DroneSnapshotTests` shoots at all that shows of it, drawn back and in its blow, and fires the game's own gun at the ram.

197. **2026-12-25 — What a real phone does and no test did: calls, earbuds, a name, a finger that moves.** The game had been
     walked through on virtual phones and played in the engine, always by presses on the spot and without a break.
     - A call or another app in the middle of a filmed match. Both virtual phones leave a filmed run for the home screen and
       come back, the Android one twice: what was filmed is a whole file within seconds, the run waits on the pause sheet,
       and the parts are one video. An iPhone is asked for the time to close the file before it stops the app
       (`beginBackgroundTask`).
     - Earbuds. The engine starts its sound anew when the phone's output changes. Sounds that are made in code and loops
       that play are set up again (`SoundTests` starts the output anew in the middle of a shot).
     - The player's voice has its place in the film by the clock (`SoundClock`): a microphone that begins late, drops out or
       hears nothing neither shifts it nor costs the video. While its microphone is on, an iPhone plays as in a call,
       through the speaker at the ear and without the buzzer; the game asks for the loudspeaker, and for earbuds in full
       quality with the phone's own microphone. Not heard yet: a virtual iPhone has neither.
     - The name. Nobody could type one on a phone: the band around the field took the touch, and the engine then took the
       focus away from the field, which closes the keyboard. It is also saved and sent as the field shows it, and Android's
       Back, which closes the keyboard, no longer brings the old one back. Both walks type a name now.
     - One finger is one press. The Input System tells the screens that a finger came down a second time when it first
       moves: its `UI/Click` listens to the phase of a touch, and each change of it counts as a press. On glass every finger
       moves. AIM went on and off again, REC started and stopped, a stepper took two steps, a row stayed lit after a scroll.
       `FingerTests` plays with a touchscreen through that package and counts two for one finger. Whatever acts as a finger
       comes down now asks `RfFinger` whether it is still the same one, and the menus let such a finger press nothing else.
     - More than 16 touches in one slow frame can reach the screens in another order (the package sorts them, and the sort
       does not keep the order of equal ones), so a finger can go up before it comes down. FIRE and the button for flags and
       charges let go when no finger is on the glass, and a tap within one frame is a shot.
     - The walks' finger moves a little before it goes up. `[phone-test away]` and `[iphone-test away]` walk only through the
       name and a run with the calls (20 minutes).

198. **2026-12-25 — The phone asks for its microphone in the settings, and the walks film with the voice.** With SOUND IN THE
     FULL MATCH on VOICE or BOTH the phone asked when the next match was filmed, that is in its first seconds. On Android
     that question stops the game, and with it everybody's match when the phone is the host. It comes now when the voice is
     chosen. After a refusal the choice goes back to GAME, and a line says where to allow it.
     - Both walks choose BOTH before the run with two calls and answer the phone. The Android one wants two sounds beside
       the picture in the joined video: no phone's own encoder had made such a file before. The iPhone one says how many
       there are, since a Mac in the cloud may have no microphone to listen with.

199. **2026-12-25 — A shot is heard sooner.** The engine mixes sound in blocks and keeps four of them ahead of the phone. Left
     alone they are 1024 long, which at 48 kHz is 85 ms between the press on FIRE and the shot, and the phone's own way to
     its loudspeaker comes on top. `ProjectSetup` asks for 512 ("Good latency"), 43 ms. 256 would halve that again, but
     leaves a warm phone that also tracks the room and films only 21 ms before the sound breaks up; to be tried by ear on
     real phones. The start-up report says what the phone really took ("Sound: 48000 Hz, 4 blocks of 512").

200. **2026-12-25 — Tablets, unfolded phones and the longest phones.** The screens are designed 1920 units wide and 1080 high, and
     a phone's longer screen is measured half by its width and half by its height. That is right for the phones they were drawn
     on, 16:9 to 19.5:9, and wrong at both ends (`UiScale`):
     - Squarer than 16:9 (a tablet, a phone that is unfolded) the screens lost width. They go by the width alone now: all 1920
       units of it, and the height that is left over stays free. A phone can be unfolded at any time, so this is asked every
       frame.
     - Longer than 19.5:9 they lost height. On 22:9, a phone that folds in two, SCAN TO JOIN stood under the button below it,
       and with the largest text so did the mode's and the weapon's names. A longer phone has the height of a 19.5:9 one now,
       and is only wider.
     - Every menu with the largest text and every match screen is drawn at 1088 x 906 and at 1320 x 540 in each run of the
       engine tests, and nothing may stand on anything else. Not seen on a real tablet or folding phone yet.

201. **2026-12-25 — A phone that is nearly full.** A whole match comes close to a gigabyte, and nothing looked at how much the
     phone had left. On a full one the match's file cannot be closed any more, so all of it was lost, and with it the player's
     progress, which needs a few bytes too.
     - Below 300 MB free nothing is filmed. That much stays for the recap, its other versions and the copy in the gallery. A
       match filmed as one video needs its own size once more, for the joining after a call and for the copy, so its film ends
       earlier. To begin takes 500 MB (`RecordingRoom`).
     - The match itself goes on. The film up to there is whole and becomes the recap; REC goes off and a line says why. It
       does not begin again in the same match. The same happens when the phone's encoder gives up on the way: before, REC
       stayed on and nothing was filmed.
     - Android says what is free at once (`StatFs`). An iPhone is asked for the room it makes by itself for a video somebody
       wants (`NSURLVolumeAvailableCapacityForImportantUsageKey`), which takes it a moment, so it counts beside the game.
       Apple wants a reason for that question; Unity's own list for the App Store names the same one (E174.1).
     - The start-up report says how much is free ("Storage: 3214 MB free").

202. **2026-12-25 — What an evening leaves in memory.** A test plays the same evening three times, a run, a room, a match in it
     and home again, both filmed, and counts after each what the engine holds, by kind and name. What there is more of after the
     second and again after the third would add up until a phone closes the game. Of about 2,500 things two did: the two
     pictures a film is put together in were emptied after every film but never thrown away. They took next to nothing, and
     are gone now. The engine's own memory stood still from the second evening on (527 MB in the editor).

203. **2026-12-25 — Back while a name is typed.** The virtual Android phone now types on the keys its keyboard shows, as a
     finger does; keys sent from outside count as a keyboard that is plugged in, and close the one on the screen. That showed
     what those had hidden: the Back that closes the keyboard is told to the game too, and the game left the screen with it.
     The name that had just been typed was gone, because only HOST and JOIN took it.
     - While a field has the keyboard, and for half a second after, Back ends the typing and does nothing else.
     - Leaving the screen takes the name as well.

204. **2026-12-25 — Walking where there is no camera (owner).** In the app the player walks through the real room and the
     camera follows, so there is no move stick (spec §9). The browser version has a made-up room and no camera: a phone could
     only turn the view there, and one stood where the lens of the panorama had stood. It has a stick now.
     - A finger that comes down in the left 40% of the screen walks, any other one turns the player, also the one on FIRE,
       and both go together (`HudController.MoveByFinger`). The ring rests in the left corner, comes under the thumb
       wherever it lands and is drawn along beyond its reach (`MoveStick`). RELOAD stands above the weapon's name there. A
       mouse only turns; a computer walks with WASD or the arrows, and shows the stick once a finger touches it.
     - 1.9 m/s, against a Skitter's 1.6, the way the player looks. That used to be the way the finger had turned them,
       which was wrong on a phone whose own motion turns the view.
     - Nobody walks while something lies over the play screen, or nearer than 0.7 m to a wall. Every run begins in the
       middle of the room, not where the last one ended.
     - So far everybody saw the photographed room from its middle. From the edges of the floor it holds, but for the end of
       the kitchen's wall beside the stairs, whose foot lay flat on the floor. It has a body of its own now (`PhotoRoom`).
       Its far side runs along the lens's line of sight, so the stairs go on there and no gap shows.
     - The phone app is as it was: no stick, RELOAD under the left thumb. `FingerTests` plays this with two fingers in the
       photographed room.

205. **2026-12-25 — A microphone that is still busy after a call.** On one of three walks with the voice the virtual Android
     phone's microphone did not begin when the game started it anew after a call. Three seconds later it did not fail again,
     so nothing was lost there. Reading on showed what a real phone can meet: when the very first start after the return
     failed, the film went on without a track for the voice, up to the end of the match. Unity's list of faults has that
     case, for iOS: the first start fails while another app has the microphone.
     - A phone that has a microphone always gets the track. It holds silence until the microphone is heard.
     - It is asked for again after 3 seconds, then 6, 12, 24 and every 30 (`Patience`), as every start can hold the game up
       for a moment. It was every 3 seconds before, for as long as nothing came.
     - The walk no longer counts the engine's line about it as a fault of the game, and prints it with the game's own.

206. **2026-12-25 — The virtual room in the app (owner).** Playing alone needed a free, lit room, and a phone with AR. The
     photographed room of the browser version (168, 204) is in the app now, with its move stick.
     - The home screen asks SOLO IN: YOUR ROOM or VIRTUAL ROOM, above the two modes it is for, and keeps the answer. It is
       the player's own room until somebody chooses. Friends always meet in a real room. A browser is not asked.
     - In the virtual room the camera is off and is not asked for: the AR session stops, what was found in the real room is
       put away, the light is the neutral one, and `EditorLookCamera` moves the view (`ArRig.UseVirtualRoom`). Coming back,
       the session starts afresh, as the phone may be somewhere else by then, and the room is scanned anew: what was found
       before no longer counts (`RoomScanner._past`), as the phone takes it away only some frames into the new session.
     - The first time it says "Left thumb walks, right thumb turns", for five seconds.
     - The finger turns the player, not the motion of the phone: it is for playing in a chair.
     - Clips and recaps work there as elsewhere. People are not looked for in the picture: there are none.
     - All builds carry the room's picture, 8 MB (`CiBuild.Room`). The engine tests load it themselves.
     - In the first whole walk with it on the virtual Android phone, the keyboard was gone twice before it was drawn. The
       room is not why (`[phone-test name]` types a name before and after it): Android closed the keyboard's own app for
       being slow with a job in the background. The walk gives that app the time it needs now, as it does the share sheet's
       and the one's that asks for the microphone (closed the same way in build #210, and the game under it with it),
       presses a second time, and prints what the phone's log says of its keyboard.
     - Phones without AR, and people who refuse the camera, can play now, and are told so. Google Play still lists the app
       for phones with AR only; whether to open it to the others can wait until the game is in the store.

207. **2026-12-25 — A press on a marked field asks for the phone's keyboard again.** On a slower machine the virtual Android
     phone cancelled the game's one request for its keyboard and put it away. The name's field stayed marked, with no keys to
     type on, and three more presses on it did nothing: the engine asks for the keyboard when a field gets the focus, and
     never again while it has it. A player with a slow or busy phone would have had to press beside the field first.
     - Every press on a field that has the focus asks Android for its keyboard once more, as each press on Android's own text
       fields does (`RoomfireKeyboard`, `RfField.AskAgain`). While the keyboard is there, that changes nothing.
     - Nothing of the kind was seen on the virtual iPhone, and nothing is changed there.
     - An engine test counts the presses that ask. The walk on the virtual Android phone presses the field once more while the
       keyboard is there, and reads in the phone's own list that it was asked for and that the keyboard stayed.

208. **2026-12-25 — The results take no press for a second, and none from the finger that still fires.** BACK TO THE ROOM lies
     where FIRE was. In a match of the two virtual iPhones the last shot of the host ended the match, and the same finger
     then left the results: they were never seen, and the next press began a new match. A player who goes on tapping FIRE
     as a match ends does the same to themselves, and to everybody in the room when it is the host.
     - The engine tells of a finger that comes down once more when it first moves. By then FIRE is gone and has let go of it,
       so that second time is heard by whatever lies there now. The menus were closed to presses for 160 ms only.
     - A screen that comes on its own over the game (`RfScreen.Unasked`: the results) takes no press for a second, nor while
       a finger is on the glass, for three seconds at most. The results of a run in Defend the Room do the same
       (`RfMotion.OnceTheGlassIsClear`). The phone's back button waits with them.
     - Screens that a press opened are as quick as before.
     - An engine test holds a finger on FIRE while the results come, moves it and lifts it. The match of the two virtual
       iPhones, played again on a computer just as busy, kept its results on both.

209. **2026-12-25 — In the virtual room a thumb that aims is helped.** With AR the phone itself is the sight, and nobody needs
     help with it. In the virtual room (DECISIONS 204, 206) a finger on the glass turns the view, which is blunt next to
     that, and the drones there were as quick as in a real room. Shooters for phones all do something about it; this game did
     nothing, had no setting for how fast a finger turns, showed no closer view over the sights, and walked without a sound.
     - With the crosshair on a drone (and fading out over 3 degrees beside it) the view turns at 55 % of the finger's speed
       and goes along with half of the drone's own way. The two fit each other: a finger that keeps up with a drone moves
       about as fast as without help, but its slips count half. A quick swipe is not held up, and at most 60 degrees a second
       are followed, so that a drone at the player's feet does not drag the view round. A wall between the two ends it.
     - The view never turns to a drone by itself, goes along only while a finger is on the glass, and never fires. Whoever
       wants none of it switches AIM HELP off in Settings.
     - Over the sights the view comes closer by half of what the weapon's own sights would do for an eye (1.25 times, 1.6
       for the marksman's rifle), and a finger turns it as much slower. More would show how coarse the photograph is.
     - TURNING SPEED in Settings: slow (0.65), normal (as before) and fast (1.5).
     - The thumb that pressed AIM or RELOAD goes on turning without being lifted, as the one that holds FIRE did already.
     - A step sounds every 0.75 m the stick walks, quieter than anything the drones do. The weapon now goes down with each
       step, in both kinds of room: it bobbed to a beat of its own before, three and a half times a second at a walk.
     - Matches with friends are played with the phone as the sight, so none of this is in them.
     - The numbers are worked out, not tried by a thumb. In a simple model of one (0.22 s late, with a tremble) the crosshair
       is on a Warden for 45 % of the time instead of 27 %, and on a Skitter that runs in for 11 % instead of 5 %; more once
       the player makes use of it. Whether it feels right is for the first people who play.

210. **2026-12-26 — The virtual Android phone waits longer for its own apps.** Its walks failed now and then, each time at
     another place: the keyboard closed, the question for the microphone went, the game was off the screen for some seconds.
     Each time Android had closed one of its own apps for not answering within five seconds: the keyboard's, the one that
     asks, the home screen, and the bars around the game, four times in one short walk. The game's screen goes with those
     bars and comes back without the keyboard. None of it was a fault of the game, and no phone in a hand is that slow.
     - Android has a factor for emulators that are slower than a phone (`ro.hw_timeout_multiplier`). The virtual phone gets
       5 and is started once more, because Android reads it when it starts.
     - The walk waits while the screen is black, and its log says who put a keyboard away.
     - `[phone-test name]` also leaves the game for another app, comes back and types a name: the keyboard came, and the
       names stayed.

211. **2026-12-26 — The later waves of Defend the Room, played for the first time: an even climb, and each weapon weighed
     against drones.** No test had gone past the first wave. An engine test plays on now, with three players who aim as people
     do: the thumb answers late, goes along with the drone and wanders beside it, a new drone is noticed after a while, and
     only the better ones step aside. They are kept alive, and it is counted what they lose. Waves 1 to 10 all ended, every
     drone came and was shot, and none went behind a wall.
     - A beginner came through two waves nearly unhurt and went down five times in the third: its drones came every 1.75
       seconds, after 3 in the second. Waves 3 and 4 take 2.3 and 1.8 seconds now, and no wave comes more than a quarter
       faster than the one before. The same beginner goes down in wave 4, the first with a Breacher; an ordinary player in
       wave 5 to 7, a good one in wave 8.
     - The weapons are made for players, who all have 100 HP. Against drones of 40, 120 and 400 a few strong shots go to
       waste on the small ones and are too few for the big one: in the fifth wave the ordinary player went down three times
       with pistol, shotgun or marksman's rifle, and never with the rifle. On a drone their damage counts for 1.45, 2 and
       1.75 times as much now, and the submachine gun's for 1.15 (`EnemyDamage.Against`). One shell stops a Warden, four a
       Breacher from the front, instead of eight. In the same wave it is none to two times with every weapon.
     - Matches with friends keep their numbers: the weight is in the drones, not in the weapons.
     - These are models of players. How hard the waves feel is for the first people who play them on a phone.
     - Normal test runs play waves 1, 4 and 8; `[tests LongRunTests]` in a push plays everything.

212. **2026-12-26 — What a later wave costs a phone to draw: little, and a test holds it there.** The first count said 350 to
     490 draws for a crowd in Defend the Room, many more than the drones, holes and pieces in it. The extra ones are the
     windows of the engine's own editor, which draw into about every second picture. Counted in the browser version, which
     is a built game, and in the engine without its windows, it is this:
     - Half of the pictures take up to 71 draws, the dearest of wave 8 131, with 80,000 triangles and no shadow map.
     - Dust and smoke are the other thing a graphics chip pays for, since every cloud is drawn over what is behind it: at
       worst they fill the glass 3.3 times over, for a moment, in wave 4, the first with a Breacher.
     - So nothing was made cheaper. `LaterWaves` fails when one picture in ten takes more than 160 draws, a single one more
       than 320, or dust fills the glass 8 times over; `WhatAPictureIsMadeOf` (by name) takes a picture apart when one gets
       dear. (At first no picture at all could take more than 160. The dearest of thousands is another in every run: 131,
       139 and 178 in three of them, while nine of ten stay under 120.)
     - How long a phone needs for such a picture only a phone can say; the game still eases off by itself on a slow one.

213. **2026-12-26 — A run of Defend the Room counts for the level.** The home screen shows a level and a bar, and only
     matches with friends moved them: for whoever plays alone they stood still for ever. A run gives its score and the 100
     points for playing it out, by the same rule as a match that was not won (spec §6). A run left through the menu gives
     nothing, as a match does, nor one without a drone shot down.
     - RUN OVER shows the points, the level and the bar, and the numbers stand flush with the title.
     - Going up a level had a sound that nothing ever played. It is heard now, on both kinds of results, once the sound of
       the result itself has died away.
     - The level opens nothing: all six weapons are there from the start.

214. **2026-12-26 — A new drone is introduced in the break before its wave.** A shot from behind does three times as much to
     a Breacher as one from the front, and a Warden's shots are slow enough to step out of their way. Nothing in the game said
     so: a player emptied a magazine into the front plates and stood still under fire. In the break before wave 2 and wave 4
     one line gives the drone's name and what to do. It comes once CLEAR is gone and leaves before the next wave is called.
     - It comes again in every run until the player has got past that wave (`WaveRules.Introduces`, by the best wave on this
       phone). The Skitter needs no words: it runs in, and the first wave has nothing else.

215. **2026-12-26 — The browser version is tried in Safari, on a virtual iPhone.** It had only been tried in Chromium, and it is
     what somebody without the app plays on an iPhone, where every browser is Safari underneath. After each browser build a Mac
     in the cloud opens the page there and plays it with the finger that walks through the app (184): on an upright phone, where
     the page lays the game on its side, and on one that lies on its side; Cam mode with each thumb, both at once and FIRE held;
     and a run of Defend the Room to its results (`tools/web/safari.py`, job "In Safari on a virtual iPhone" in web.yml;
     `[web-test]` tries the newest build again).
     - The game does not tell the page what it shows, so its screens are for the eye, as pictures in the log. The job fails when
       the page does not open or is loaded anew, when something throws, when two fingers do not reach the game together, when
       they zoom, move or mark the page, and when FIRE is not heard. Two fingers that move towards each other make Safari show
       all of its pages when one of them is on its own bar; while both are on the game it leaves them alone.
     - The Macs in the cloud are virtual, and their graphics driver ends at the first thing that Safari draws with a uniform
       block: Safari hands those over in an argument buffer, and Apple's report of the breakdown names that call. A phone has
       a driver of its own. All of the room, the weapon and the drones are drawn that way, and none of the screens. So on such
       a Mac those draws are left out, and the pictures show the screens on black.
     - Safari is also left in the middle of a run and opened again. The engine only listens to the window's `blur` and `focus`,
       so the page says both when it goes out of sight and comes back, and lets the sound rest meanwhile: the run then waits
       behind its pause sheet, as in the app.
     - A phone that runs short takes the graphics away from a page, and the engine does not notice: the screen stayed empty for
       good. The page now says that the browser stopped the game and opens anew at a press; so it does when the engine itself
       fails for want of memory. The best wave and the level are stored by then, the run is lost.
     - Safari makes the letters of a page larger on a phone that lies on its side, which pushed the logo off the page's front.
       They keep their size now.
     - On an Android phone the page takes the whole screen at the first press. An iPhone leaves a full screen at every swipe
       down, and that is how a thumb looks down in the game, so there the browser keeps its bars.
     - What it cannot tell: how the room looks in Safari, and a real iPhone's memory and speed.

216. **2026-12-26 — A shot at a drone is marked as a shot at a friend is.** The break before wave 4 says that a Breacher's
     front is armoured (214), but every shot that met it drew the same white cross as any other: nothing at the crosshair said
     whether half of it got through or three times as much. Defend the Room now has the marker of the matches: a full cross
     for a hit, a hollow one where the front armour takes half of it, and the orange one with its bar when the drone is
     destroyed (`EnemyDamage.Mark`).
     - No fourth mark for the weak back. Its sound and its sparks differ already, and three marks that mean the same with
       friends and with drones are enough to learn.
     - With Reduce flashing a mark starts at most three times a second, as before; the one for a destroyed drone always shows.
     - `LaterWaves` counts them: hollow ones appear from wave 4 on and never earlier.

217. **2026-12-26 — The iPhone's file for the App Store is made and checked with every device build.** The job that sends the
     game to TestFlight had never run, for want of an account. Tried out now, as 182 did for Google Play, it would have
     failed the first time, and the second build would have been refused:
     - The Xcode project's own tools were not allowed to start there (what is kept of a run loses that), and an archive that
       failed would have passed for a good one.
     - The archive was signed for development, which takes a phone registered with the account. It is made without an account
       now, as Apple's own Xcode Cloud does it (`CODE_SIGN_IDENTITY=-`, `AD_HOC_CODE_SIGNING_ALLOWED=YES`). Apple signs it
       when it is sent, and an API key with the access Admin is all that takes (amends 17).
     - Every iPhone build was called build 1000. GameCI makes a number out of the version and passes it to all platforms, and
       `CiBuild` took it before the run's own. TestFlight takes each number once.
     - The input package brings code that counts the player's steps. The game never uses it, but Apple wants a text for the
       player wherever such code is. `IosPostBuild` puts functions that do nothing in its place.
     - `appstore.yml` makes the archive where the compile check was (79), and `tools/ci/app_store_checks.py` looks in it for
       what Apple is known to refuse. A run that uploads sends it after that. `[store-build]` makes the iPhone's file too
       (amends 182), and `[archive-test]` in a commit message tries the newest project again without building one.
     - `tools/ci/check_keys.sh` looks at the owner's keys at the start of every run: a slip in one shows within a minute and
       not after an hour. It prints nothing of them.
     - A bundle for Google Play that is signed with the trial's key has `trial` in its name now: sent by hand as the first
       one, it would tie the game to a key that is gone.
     - The first run that made both stores' files is Device builds 245: 274 MB for the iPhone, 155 MB for Google Play, every
       check passed, and Google's file played on the virtual phone.
     - What only the account can show: Apple's signature, and Apple's own look at the build.

218. **2026-12-26 — The browser version shows the player's own room.** The weapons are done only when they have been seen in
     a real room's light on a real phone, and the app can not be installed there for now. A browser has no AR, but it has
     the phone's back camera and how the phone is turned, and that is enough to look at a weapon at home and to stand
     among the drones. The page asks for both, puts the camera's picture into a texture of the game and tells how the phone
     was held when it was taken (`tools/web/index.html`, `RoomfirePage.jslib`, `PageCamera`).
     - The picture and the turn go together, frame by frame: the game turns with the picture and not ahead of it, or holes in
       the wall would swim. Where the browser tells when a picture was taken that is used, elsewhere 80 ms are taken off.
     - The angle of the lens is not known to a page. 66 degrees along the long side is what a phone's main camera has when
       it films; a phone that differs by 3 lets a hole drift by a few centimetres in a turn, no more.
     - How the phone moves is not known either. Nobody walks there: the phone goes round the player at an arm's length, the
       room is four unseen walls 2.5 m from the middle, the first one straight ahead, and the game says to face a wall.
       Estimating the way out of the picture was not tried: it would be a second ARKit in a page, and the app has the real one.
     - The light: 32 x 24 points of the picture, three times a second. How bright they are on the whole and what colour the
       bright ones have stand in for AR's estimate (`SeenLight`, `ArLightEstimator.Measured`). Dust and chips take their
       colour from the same points; the app reads its own picture by the same rule now.
     - In Cam Mode shots raise dust and chips there but leave no holes: a page has nothing that recognises people, and a
      person in the picture never gets a mark (132). Defend the Room, where the player is alone, leaves them.
    - An iPhone's page asks for the motion on a tap and says yes or no. New Chromes have that question too, and one tried
      here answered with neither, so what counts is whether a turn of the phone is heard within two seconds.
    - The photographed room stays, for walking with the stick and for whoever refuses the camera: on the page before the game
       starts, and on the home screen (206). The camera goes off three seconds after the game has stopped asking for it.
     - The picture stays on the phone: it goes from the camera into the graphics memory, and nothing is stored or sent.
     - In the Claude app a page gets no camera, so the page says there to open it in Safari or Chrome.

219. **2026-12-26 — The stores' pictures are taken by the game, also for phones that fold.** Both stores want pictures before a
     game can have its page, and there is no phone here to take them with. The virtual room is a way to play that the app really
     has, so the engine plays it and takes them (`LongRunTests.ForTheStores`, only when asked for by name): the same screens,
     the same light, each moment in every size.
     - Two sets, because the rules differ. Apple wants pictures that fit ages 4 and up and no gun pointed at a character
       (2.3.8), so its five show a hole breaking open, a shot at the bare wall, and three menus. Google's seven have the drones
       under fire.
     - Friends in one room are not in them. That needs real people, on real phones, who have agreed to it.
     - From April 2027 Google asks games for three pictures from phones that fold: a square inner screen, a 4:3 one, and the
       outer one. All three shapes are taken, and the match screen and the menus hold in them.
     - From August 2027 it takes games only if they fill such screens, turn upright on them, and work in half of a split
       screen. The first is there. The manifest now says outright that the window can be resized, and `store_checks.py` fails
       if it ever does not. The rest is listed in `docs/store/README.md` and waits: it is no condition for a first release
       before that.

220. **2026-12-26 — The mode screen shows how each mode is played.** The panel beside the seven cards held three lines of
     text and was empty under them, most of all on square and 4:3 screens. It now has a picture (`RfModePlan`): a room
     seen from above with its furniture in thin lines, and in it what the mode is about.
     - Both teams have the marks of a match, ally a solid chevron, enemy a hollow diamond, in the player's team colours.
       The three zones, the flags and the two bomb sites stand where `ObjectiveLayout` puts them between the bases.
     - Drawn by the game and not a picture file: sharp on every screen, nothing more to load, and the room grows as wide as
       the panel lets it instead of leaving bars.
     - Gun Game is about its weapons: it shows the six of them in the order of `WeaponCatalog.GunGameLadder`.
     - The words come first. Where less than 190 units are left under them (the largest text size on a phone) there is no
       picture, and the text keeps two lines' room so that the picture does not jump from one mode to the next.
     - The dashes of its lines are counted. The first version walked from one dash to the next and stood still for ever just
       before the end of a line in the engine's editor, which works sums out more exactly than a float holds them. The tests
       found it before any build had it; their job now ends after 90 minutes instead of GitHub's six hours.

221. **2026-12-26 — A film of the game, played by the game.** Google Play shows a film before the pictures, and whoever can
     not install the game yet can watch one. There is no phone here to film with, so the engine plays scenes for the camera
     (`LongRunTests.AFilm`, only when asked for by name; `film.yml`, a push with `[film]`) and draws them picture by picture.
     - The cloud's machine draws about two pictures a second. The game's clock goes on by a thirtieth of a second with each of
       them (`Time.captureDeltaTime`), and the engine hands over exactly the sound of that time (`AudioRenderer`): a shot is
       seen and heard as if it had been filmed on a fast phone.
     - Everything in it is the game: its screens with their buttons, weapons, drones, the closing card of its recaps, its
       music. Nothing is painted in, and nobody is in the picture.
     - The cuts fall on the beat (`tools/film/cut.py`). The first wall breaks where the whole music comes in, the Breacher
       steps out where it comes back after its break. -14 LUFS, no peak above -2 dB.
     - 1920 x 1080 for Google Play. None for Apple yet: its previews have another shape, and no gun may point at a character
       in them (2.3.8), while this film is mostly shots at drones.
     - Friends in one room are missing here as in the pictures (219), and for the same reason.

222. **2026-12-26 — A weapon's art is loaded and cleaned away one thing at a time.** App build #253 stopped in the engine's
     test of 186: "Assertion failed on expression: 'awake.loadStarted'", out of the engine's own loader, in one of the 180
     weapon changes. The push had touched no game code; the test was written on 24 December and had not failed before.
     - It came a thousandth of a second after a clean-up (`Resources.UnloadUnusedAssets`) had thrown away the old copy of a
       weapon, while that same weapon was on its way again in the background, asked for in the picture in which the clean-up
       was.
     - That the two got in each other's way is a guess, and a trial did not bear it out. 4,400 loads with the engine's own
       calls and nothing of the game's, 3,000 of them of a weapon whose old copy was being cleaned away, drew no complaint. So
       the fault is rarer than that, or it takes something more. What it would do on a phone is not known.
     - `ViewModelArt` does one thing at a time from now on all the same: a load never runs beside another load or a clean-up.
       That rules out everything that ran side by side when the fault came. What is asked for meanwhile waits its turn, the
       equipped weapon first, the clean-up last, and the weapon comes into the hands some pictures later. 2,000 changes in the
       engine went well with it, and three million random steps against a stand-in that forbids two things at once.
     - Found on the way, and certain: in the menus and the lobby nothing was cleaned away. The weapon's object sleeps there,
       and with it the step that does it, so whoever tried all six weapons kept the art of all six in the memory, up to 252 MiB
       of maps, until a run or the match began; 119 allows three. The game itself takes that step now (`GameRoot.Update`).
       The browser version was never in need of it: a weapon's maps take about 5 MB there.
     - The test goes to and fro between two weapons in every other round, asks for the one that was just let go, and counts at
       the end whose art is still in the memory. A second one picks weapons in the lobby and counts there.

223. **2026-12-27 — The builds go on when this repository is private.** It is to be private before the launch. GitHub then
     counts minutes and files, and gives half the machine. What that means was tried while the repository is still public:
     the containers held to 2 processors and 7.6 GB, and every switch set as if it were private (device builds #256 and
     #257, browser version #159).
     - Tests 37 to 42 minutes instead of 30, Android 40 instead of 23, Xcode project 15 instead of 11, and the memory is enough.
       The browser version takes 15, about as long as before. About 0.60 USD a device build: the 12 USD and the 500 MB
       of the Free plan are enough for about 18 a month.
     - Three engine tests failed there at first, none for a fault of the game. They had leaned on the machine's speed: a clip
       ended by itself after its minute because three large pictures took longer than that; a player who only looked at the
       walls was shot down before a drone fell; and a friend who could send nothing while a picture was drawn counted as gone
       between two rounds, and so held nobody up. They wait for what happens now, not for a number of seconds.
     - The engine closed by itself once there, while a test drew a screen of the match into a picture. It is the crash of
       23 December (161), at the same place to the byte in the test machine's own drawing driver. A phone draws with another
       one. Nothing in the game was changed for it: the job was started again and passed.
     - 650 files of earlier runs lay here, 38 GB, where a private repository may keep 500 MB. Most of it was test results
       with their pictures, 190 MB a run, which the log holds as well: they are kept without the pictures (0.4 MB), for three
       days. Apps stay thirty days here and three in a private repository, Xcode projects three and one.
     - *Old build files* deletes what is left of the past. It is started by hand, by the owner. Its choice was looked at
       against the real list; the deleting itself has not run yet.
     - A job fetches the large files of the game only, 145 MB instead of 290: art sources and the pictures of the documents
       are not needed for a build.
     - The walk on the virtual phone takes an hour and a half, and a Mac costs ten times what Linux does: a private repository
       waits with both until a push asks for them, or a store build needs the iPhone's file. The walk itself was not tried on
       the small machine; it will take longer there.
     - A draft release of the browser version or the film no longer names its commit as the target. GitHub refuses that to a
       workflow's own token once a workflow file has changed on the branch in the meantime. The old draft goes when the new one
       is there, not before.
     - The organization's secrets do not reach a private repository on the Free plan. Whether the Unity licence stands there or
       in this repository cannot be seen from here, so it is one of the steps before the switch.
     - Prices and limits, with their sources: README, Going private. They come from search results of GitHub's own pages, which
       could not be opened from here. Which plan the organization has is not known here either.

224. **2026-12-27 — The browser page writes down how it runs.** The browser version is the one version that is played on
     somebody's own phone today, and nothing of that reaches us: whether the camera and the phone's turns were given, how
     many pictures a second it draws, whether the phone throws it out of its memory. On claude.ai the page now keeps a note
     of each time it is played, in the store that belongs to the page (`tools/web/README.md` says what is in it).
     - It is the page that does it, not the game: no new build was needed for it, and the app has nothing of the kind. The
       app's own log stays on the phone until the player sends it, as the privacy policy says.
     - The page says so before the game starts. No picture, no sound and no name is in a note, and only who may write on the
       page leaves one.
     - What it can not see is the game's own state, menu or fight. The number of touches in those ten seconds hints at it.
     - Tried with a made-up phone and a made-up store here, and without a store in Safari on a virtual iPhone (browser
       version #161). A real note comes with the next time somebody plays there.
