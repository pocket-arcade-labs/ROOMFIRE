# Shooter design teardown and plan

Research done 2026-12-17 from public sources only: patch notes, official blogs, press, platform guidelines and design talks. No game files were decompiled, datamined or extracted, and nothing here is to be copied: every ROOMFIRE design is original and only the principles carry over (see *Do not copy*). Each finding was checked by a second agent; corrections are marked CORRECTED. The full data with every source is in `teardown.json` next to this file.

## Prioritised backlog

| # | Item | Area | Effort | Impact |
|---|---|---|---|---|
| 1 | Fix the flow and HUD defects that make the build feel broken | Stability / flow | M | high |
| 2 | Fix weapon bugs: frame-rate fire, missing rig file, decals, shells | Weapons / gunplay | S | high |
| 3 | Hit-confirm trio: marker states, sound and haptic together | HUD feel | S | high |
| 4 | Legibility and touch floor over live video | HUD / accessibility | S | high |
| 5 | Colour system: separate accent, viewer-relative teams | Visual identity | S | high |
| 6 | Friend-or-foe tags and damage direction | Multiplayer HUD | M | high |
| 7 | Make the weapon read as metal: reflections, light, shader | Graphics / AR compositing | M | high |
| 8 | Rebuild the rifle as the gold-standard weapon, in separate parts | Weapon art | L | high |
| 9 | Gloved hands and code-driven part animation | Weapon animation | L | high |
| 10 | Aim down sights that works: zoom, per-weapon time, sight picture | Gunplay | M | high |
| 11 | Tracers, impacts and visible fire from other players | Effects | M | high |
| 12 | Layered original gun audio and a mixer | Audio | M | high |
| 13 | Haptic vocabulary and engine fixes | Haptics | M | medium |
| 14 | UI foundation: screen manager, display face, motion, UI sound | Visual identity / UI system | M | high |
| 15 | Armoury screen: grid of six, detail panel, studio preview | Weapons meta | L | high |
| 16 | Stat bars and shots-to-kill computed from the rules | Weapons meta | S | high |
| 17 | Kits: three presets, five custom slots, usable in every mode | Loadout | M | medium |
| 18 | Bring the other five weapons to the rifle's standard | Weapon art | L | high |
| 19 | Home screen with the equipped weapon on stage | Front end | M | high |
| 20 | Lobby for eight friends: seats, teams, ready, mode cards | Multiplayer lobby | M | high |
| 21 | Match moments: countdown, medals, kill feed, results sequence | HUD / flow | M | medium |
| 22 | Death and walk-back respawn presented as a feature | Multiplayer HUD | S | medium |
| 23 | Progression that pays out: free track, weapon levels, earned currency | Progression | M | medium |
| 24 | Finishes: mask-driven looks and a short mastery ladder | Cosmetics | M | medium |
| 25 | Kit Room: a small earned-currency store with AR try-on | Store | L | medium |
| 26 | Settings, control presets and accessibility | Settings | M | medium |
| 27 | Test range and first-run flow | Onboarding | M | medium |
| 28 | Occlusion, quality tiers and a release-proof project | Performance / release | L | medium |

### 1. Fix the flow and HUD defects that make the build feel broken

**Build.** Fix the eight defects found by reading code. Raise an equip event so the HUD weapon name updates. Make reserve ammo agree between client and host. Show results first and open the recap from a WATCH RECAP button. Replace MENU-quits-on-touch-down with a pause sheet (Resume, Re-anchor, Leave with confirm; the host is warned that leaving closes the room). Read Screen.safeArea into USS padding. Return clients to the waiting screen after each match so they can change weapon. Send shots and hits in the snapshot so recap accuracy is real.

**Why (benchmark principle).** Celebrate briefly and reach the numbers fast; no destructive action on a single touch.

**Files.** Assets/Roomfire/Scripts/UI/HudController.cs; Scripts/Weapons/WeaponController.cs; Scripts/Core/Rules/Match.cs; Scripts/Multiplayer/MpFlow.cs; Scripts/Core/GameRoot.cs; Scripts/Recording/PostMatchFlow.cs; new Scripts/UI/PauseSheet.cs and SafeArea.cs

**Risks.** All eight were read, not run. Confirm each on a phone before and after. The reserve-ammo fix changes host validation, so add rules unit tests.

### 2. Fix weapon bugs: frame-rate fire, missing rig file, decals, shells

**Build.** Make fire rate independent of frame rate with a time accumulator, so 850 RPM is 850 at 30 or 60 fps (unit test). Generate CorvinAR7.rig.json from the Blender script so muzzle, ejection port and sight line use measured offsets. Stop decals attaching to player capsules and guard the pool against destroyed entries, which today throws before flash, sound and shot claim. Fix the shell cylinder scale axis. Lift shotgun damage so a full pattern at 2 m or less kills (proposal: 8 pellets of 13). Rename 'Corvin AR-7' and 'Morrow M-60R' to codes matching no real model.

**Why (benchmark principle).** Weapon behaviour must be deterministic and host-validated; invented, systematic names.

**Files.** Scripts/Weapons/WeaponController.cs; Scripts/Weapons/ImpactDecals.cs; Scripts/Weapons/WeaponEffects.cs; Scripts/Weapons/WeaponRig.cs; Scripts/Core/Rules/WeaponCatalog.cs; tools/art/blender/build_corvin_ar7.py; rules unit tests

**Risks.** The shotgun change is a balance proposal to playtest. A working-tree edit is in progress on WeaponRig; merge carefully.

### 3. Hit-confirm trio: marker states, sound and haptic together

**Build.** Three original marker states drawn in VectorElements: hit (ink X with dark under-stroke), blocked by spawn protection (hollow X; host sends TargetProtected to the shooter), elimination (X expanding 1.5x plus a short bar). Restart the animation on every confirm: pop 1.3x to 1.0x in 60 ms, gone by 180 ms, so automatic fire at 71-100 ms reads as separate hits. Add three synthesised cues on a reserved 2D voice: hit tick 30-60 ms, elimination about 200 ms, dull knock for blocked. Haptic on eliminations only for automatics. All driven by HitConfirmed.

**Why (benchmark principle).** A real person shows no hit reaction, so marker, sound and haptic must land together and restart faster than the fastest weapon fires.

**Files.** Scripts/UI/MpHud.cs; Scripts/UI/VectorElements.cs; Resources/UI/MpHud.uxml and .uss; Scripts/Multiplayer/NetMatch.cs; Scripts/Multiplayer/MpFlow.cs (line 424); Scripts/Weapons/WeaponAudio.cs; Scripts/Weapons/Haptics.cs

**Risks.** Timings are proposals. Test with eight phones in one room: every speaker is audible to everyone.

### 4. Legibility and touch floor over live video

**Build.** In Tokens.uss raise the smallest text from 24 and 20 units to 28, in-match labels to 32-36. Raise --rf-touch-min from 112 to 144 units, gaps to 30, keep FIRE at 184 or more. Move MENU to the top edge, away from RELOAD. Give ammo digits, marker ticks and every glyph without a plate the dark under-stroke the crosshair has. Replace the 0.96 press shrink with a ring that extends outside the button. Add a text low-ammo prompt under the crosshair at a quarter magazine and at empty; dim RELOAD at full magazine.

**Why (benchmark principle).** Platform floors: 44 pt or 48 dp targets, 11 pt minimum text, never colour alone, each glyph carries its own contrast.

**Files.** Assets/Roomfire/Resources/UI/Tokens.uss; Resources/UI/Hud.uss; Resources/UI/Hud.uxml; Scripts/UI/HudController.cs; Scripts/UI/VectorElements.cs

**Risks.** Point sizes are arithmetic, not measured. Check on the narrowest supported phone against a white wall, a window and a dark room.

### 5. Colour system: separate accent, viewer-relative teams

**Build.** Give --rf-accent its own hue, no longer the same RGB as --rf-bravo and clear of danger red. Add --rf-ally and --rf-enemy tokens resolved per viewer (your side always one colour, the enemy the other) while spoken team names stay ALPHA and BRAVO. Add protan, deutan and tritan presets as token swaps. Back every colour cue with a shape or label. Mark the local player's kill-feed lines with an ink border. Keep red out of any tier palette.

**Why (benchmark principle).** Colour is reserved for meaning; team colour is relative to the viewer; accent never reads as allegiance.

**Files.** Resources/UI/Tokens.uss; Resources/UI/MpHud.uss; Scripts/UI/MpHud.cs; new Scripts/UI/ColorScheme.cs

**Risks.** Friends see each other's screens, so viewer-relative colours can confuse talk across the room. Keep the fixed team name on every plate.

### 6. Friend-or-foe tags and damage direction

**Build.** Float a small plate over each tracked player after origin lock and body consent: name, ally or enemy colour plus shape (ally chevron, enemy diamond), fading inside 1 m of the crosshair so it never covers the person aimed at. Add damage arcs about 180 units from screen centre pointing at the attacker's synced position, 1 s fade, thickness by damage, using the attacker id MpFlow discards at line 423. Add a brief edge flash and a damage haptic. Replace PvE's four edge bars with the same element.

**Why (benchmark principle).** Players must know who is hostile and where damage came from at a glance; in a real room the attacker is often behind you.

**Files.** Scripts/Multiplayer/RemotePlayer.cs; Scripts/Multiplayer/MpFlow.cs; Scripts/UI/MpHud.cs; Scripts/UI/VectorElements.cs; Scripts/UI/PveHud.cs; new Scripts/UI/PlayerTag.cs and DamageArcs.cs

**Risks.** Tags depend on body-tracking quality and may jitter; smooth them and hide when tracking is lost. Arc radius is a proposal.

### 7. Make the weapon read as metal: reflections, light, shader

**Build.** Assign a neutral interior cubemap as RenderSettings.customReflection and enable probe blending, so metal never mirrors the default sky. In ArLightEstimator branch on which estimates arrive (HasValue): with only brightness and temperature, scale and tint ambient from them and point a weakened light downward. Write a weapon shader on URP Lit inputs: soft highlight shoulder, thin rim term to lift the gun off the feed, detail normal on the high tier, noise that strengthens as light drops (ARKit camera grain on iOS). Keep camera post-processing off; fake flash bloom with an additive card.

**Why (benchmark principle).** Gun metal reads as real only when it mirrors the room; glow and roll-off belong on virtual objects, never on the camera frame.

**Files.** Assets/Roomfire/Scripts/Camera/ArRig.cs; Scripts/Camera/ArLightEstimator.cs; Scripts/Core/RuntimeMaterials.cs; Editor/ProjectSetup.cs; new Shaders/RoomfireWeapon.shader; generated interior cubemap

**Risks.** Hand-written shaders cannot be previewed without the Editor; only the C# compile check runs. Keep a stock URP Lit fallback switch. Smoothness cap near 0.7 is a proposal.

### 8. Rebuild the rifle as the gold-standard weapon, in separate parts

**Build.** Rebuild the Corvin in Blender as separate objects: receiver, bolt, charging handle, magazine, trigger, selector, dust cover, stock, sights. Bevel every edge, remove stair-stepping, bake from a high-poly source. Proper UV islands at about 100 px/cm on receiver and sights, half elsewhere. Region materials with real variation: steel, anodised aluminium, polymer, edge wear, grime in recesses. First-person LOD0 at 15k triangles or less. Pack occlusion into the metallic-smoothness green channel. Add a quality gate: turntable renders under the studio rig plus metallic coverage and roughness-spread checks, reviewed against generated reference images.

**Why (benchmark principle).** Detail goes where the camera looks: rear sight, receiver, silhouette. Bevels, normal maps and materials matter more than triangles.

**Files.** tools/art/blender/build_corvin_ar7.py; tools/art/blender/weapon_from_mesh.py; Assets/Roomfire/Art/Weapons/CorvinAR7; docs/art/turntables; Editor/ArtImportRules.cs; new tools/art/blender/quality_gate.py

**Risks.** The owner's main complaint; nothing else hides a weak model. Blender renders are not the phone: the owner must approve on device in room light. Record provenance for generated meshes.

### 9. Gloved hands and code-driven part animation

**Build.** Model one pair of gloved forearms in Blender, posed per weapon into a fixed grip (no skinned rig at MVP). Animate the separated parts from C# with curves: bolt cycles each shot, magazine drops and returns across the reload timer with the support hand travelling with it, trigger and selector move, slide or bolt locks on empty, pump stroke on the shotgun. Add a 0.25 s draw on equip and a 2 s inspect. Split magazine-in and bolt sounds in time. Add tactical and empty reload variants.

**Why (benchmark principle).** Shooters sell weapons through mechanism motion and hands; a gun that moves as one rigid block reads as a prop.

**Files.** Scripts/Weapons/ViewModelMotion.cs; Scripts/Weapons/WeaponRig.cs; Scripts/Weapons/WeaponDefinition.cs; rig.json schema (part pivots and travel); new Scripts/Weapons/WeaponPartAnimator.cs; new tools/art/blender/build_hands.py; Scripts/Weapons/PlaceholderViewModel.cs

**Risks.** Rigid posed hands will look stiff in close inspection; keep inspect framing on the gun. Finger animation and skinned arms are deferred. Timings need device tuning.

### 10. Aim down sights that works: zoom, per-weapon time, sight picture

**Build.** Read AimZoom (1.5; marksman 2.2) and apply it by cropping the camera feed together with the world camera. Add AdsSeconds per weapon: sidearm 0.15, SMG 0.18, rifle 0.24, shotgun 0.26, marksman 0.32, LMG 0.38, ease-out; drive zoom, spread and view-model position from one curve. Hide the crosshair when aimed. Offer hold or toggle. Halve flash size when aimed. Widen the rear aperture so the sight block no longer covers about 60% of the width, or add a simple original reflex optic to the rifle.

**Why (benchmark principle).** Aim time is a per-weapon stat tuned in tens of milliseconds, and the sight picture must not hide the target.

**Files.** Scripts/Weapons/ViewModelMotion.cs (line 94); Scripts/Weapons/WeaponDefinition.cs; Scripts/Weapons/PlayerInputState.cs; Scripts/Camera/ArRig.cs; Scripts/UI/HudController.cs; Scripts/Core/Rules/WeaponStats.cs

**Risks.** Cropping the AR background and body-check projection together is the hard part; verify hit rays still match the zoomed image. Long ADS values may feel laggy when aiming is physical.

### 11. Tracers, impacts and visible fire from other players

**Build.** Thin muzzle-to-hit streak for 2-3 frames: every shot on semi-autos, every second or third on automatics. A 100-150 ms spark or shield flicker at the hit point on players, no blood. Broadcast a compact shot event from the host so other players' muzzle flash and tracer appear on your screen. Muzzle flash from a 2x2 flipbook of generated shapes with random roll, a second frame at 40% brightness, light decaying over a few frames, 3-6 sparks, flash kept off screen centre, plus a reduced-flash setting.

**Why (benchmark principle).** In AR a shot has no visible consequence unless the game draws one; flash sells by variation, not size.

**Files.** Scripts/Weapons/WeaponEffects.cs; Scripts/Weapons/ImpactDecals.cs; Scripts/Multiplayer/NetMatch.cs; Scripts/Multiplayer/RemotePlayer.cs; new Scripts/Weapons/Tracers.cs; generated flipbook texture

**Risks.** Tracer cadence has no public source; tune on device. Extra shot events add LAN traffic at 850 RPM, so batch them. Fourteen flashes a second needs the reduced option.

### 12. Layered original gun audio and a mixer

**Build.** Give each weapon four or five original layers: mechanism, body, low thump, crack, short indoor tail, so rifle, SMG and LMG stop sounding alike. Add six variations and round-robin. Add an AudioMixer with weapon, UI and music groups, a limiter and ducking under hit-confirm cues. Stop re-pitching voices that are still playing. Do not replay remote players' shots at full level, since the room already carries them; add only a faint positional layer if playtests ask. Add reload foley split in time and pump and bolt cycles.

**Why (benchmark principle).** A convincing gunshot is built from layers, and interface cues must cut through it.

**Files.** Scripts/Weapons/WeaponAudio.cs; Scripts/Weapons/WeaponDefinition.cs; Editor/ProjectSetup.cs (mixer creation); new Assets/Roomfire/Audio/Weapons; PlaceholderSynth

**Risks.** Source by synthesis or generation with licence recorded; never rip game audio. Phone speakers lack bass, so judge on a phone, not headphones.

### 13. Haptic vocabulary and engine fixes

**Build.** Define five events (own shot, elimination, damage taken, reload, empty) at three strengths (0.5, 0.7, 1.0) with per-weapon intensity and sharpness, so a sidearm and an LMG differ. Automatics: one strong transient then a lower continuous pattern on iOS; Android composition primitives where supported, with a designed on/off fallback. Reuse pattern players instead of building one per shot. Fill the empty stoppedHandler so the engine restarts after an interruption. Set allowHapticsAndSystemSoundsDuringRecording for creator mode. Expose a toggle.

**Why (benchmark principle).** Causality, harmony, utility; actuators cannot render every shot of a fast weapon, and strength tiers need a 1.4 ratio.

**Files.** Scripts/Weapons/Haptics.cs; Assets/Plugins/iOS/RoomfireHaptics.mm; Assets/Plugins/Android/RoomfireNative.androidlib/.../RoomfireHaptics.java; Scripts/Weapons/WeaponRig.cs (line 46); Scripts/Recording/MicTap.cs

**Risks.** Native code cannot be compiled or felt in the container; the owner must test on both platforms. The recording-mutes-haptics behaviour is from memory of Apple's documentation.

### 14. UI foundation: screen manager, display face, motion, UI sound

**Build.** Add a screen manager with a back stack so one screen owns the display, replacing four documents stacked by sort order. Add shared components: tab page, card, modal sheet, bottom scrim (small gradient texture). Add one open-licence condensed display face for titles, mode names, results, ammo and scores; Inter stays for body. Motion tokens: press 80 ms, select 160, panel in 240 ease-out, out 180 ease-in, screen 320, row stagger 30-40, animating opacity and translate. Seven quiet UI sounds from one palette with haptic ticks. Borders 2 px at alpha 0.5 or more.

**Why (benchmark principle).** Perceived quality rides on shared layers: type voice, motion, sound, text protection. One token change upgrades every screen.

**Files.** Resources/UI/Tokens.uss; Resources/UI/Hud.uss; new Scripts/UI/ScreenManager.cs, UiMotion.cs, UiAudio.cs; Assets/Roomfire/UI/Fonts; docs/ROOMFIRE-spec.md (section 9); docs/DECISIONS.md

**Risks.** Trial Barlow Condensed, Saira Condensed, Sofia Sans Extra Condensed and Big Shoulders Display on device and read each licence. None may cover Hebrew. display:none cannot transition; switch it on transition end.

### 15. Armoury screen: grid of six, detail panel, studio preview

**Build.** One landscape screen replacing the lobby text cycler. Left: six cards in a 3x2 grid (side render from the weapon's own mesh, name, class tag, mastery bar). Right: selected weapon in a 3D preview with its own camera at 16-27 degrees vertical FOV, yawed 20-30 degrees, a fixed studio rig (soft top key, two cool rims, weak fill) on a dark neutral gradient. One-finger drag yaws, pitch clamped 25 degrees, pinch 1-2.5x, double-tap resets, auto-rotate after 3 s idle. Buttons in fixed corners: Equip, Customize, Test.

**Why (benchmark principle).** Show the whole arsenal on one screen with actions one tap away; frame the menu weapon like a product shot.

**Files.** New Resources/UI/Armoury.uxml and .uss; new Scripts/UI/ArmouryScreen.cs, WeaponPreviewStage.cs, PreviewOrbit.cs; Scripts/Multiplayer/MpFlow.cs (StepWeapon, line 157); Resources/UI/MpHud.uxml; tools/art/blender (silhouette renders)

**Risks.** The app is portrait today; decide whether Armoury rotates to landscape or uses a stacked portrait layout. Do not ship before item 8 passes review: a hero view magnifies a weak model.

### 16. Stat bars and shots-to-kill computed from the rules

**Build.** In the Armoury detail panel show five bars computed from WeaponStats: Damage, Fire rate, Accuracy (from HipSpread and AimSpread), Magazine, Reload. Replace a Range bar with shots-to-kill at 2, 5 and 8 m, because half the arsenal keeps full damage across a room. Tap a bar for exact numbers. When comparing against the equipped weapon, draw the difference as a lighter or darker segment with a plus or minus sign, not colour alone. Add a pure function with unit tests so UI and host never disagree.

**Why (benchmark principle).** A few bars for glanceable comparison, real numbers on demand; vague bars send players elsewhere.

**Files.** New Scripts/Core/Rules/WeaponDisplayStats.cs with tests; Scripts/Core/Rules/WeaponStats.cs; Scripts/Core/Rules/WeaponCatalog.cs; Scripts/UI/ArmouryScreen.cs

**Risks.** Normalisation ranges must be fixed across the six weapons or bars shift when one is retuned.

### 17. Kits: three presets, five custom slots, usable in every mode

**Build.** Three preset kits with invented names shown first, Customize visible from match one, five custom slots. One saved kit (weapon and finish, later parts) applies in Cam Mode, Defend the Room and multiplayer, ending the fixed-rifle rule in solo modes. One-tap kit switcher in the lobby, on the death panel and on results. Host validates the kit. Add Copy kit on scoreboard rows over the existing session. Store as versioned JSON beside XP.

**Why (benchmark principle).** Presets first, customisation second, slots capped, one build across modes; no level gate in a party game.

**Files.** New Scripts/Core/Rules/Kit.cs with tests; new Scripts/Core/PlayerProfile.cs; Scripts/Multiplayer/MpFlow.cs; Scripts/Multiplayer/NetMatch.cs; Scripts/Core/GameRoot.cs; Scripts/Enemies/PveDirector.cs

**Risks.** Weapon change while dead must respect MatchRules. Gun Game ignores the pick; say so in the lobby.

### 18. Bring the other five weapons to the rifle's standard

**Build.** Run sidearm, SMG, shotgun, marksman rifle and LMG through the pipeline proved on the rifle: generated high-poly source, part separation, bevel and bake, region finishes, rig.json, posed hands, part animation data, per-weapon recoil profile, audio layers and haptic profile. Each must pass the item 8 quality gate and an owner device review before PLACEHOLDER_ART is removed. Write full region configs to replace the five stubs. Order by play frequency: SMG, shotgun, sidearm, marksman, LMG. Load only the equipped weapon's textures; add a 2K tier.

**Why (benchmark principle).** Consistent fidelity across the arsenal; budgets depend on device, so tier textures.

**Files.** tools/art/blender/weapon_from_mesh.py; tools/art/weapons (five configs); ArtSource/Weapons; Assets/Roomfire/Art/Weapons; Scripts/Weapons/WeaponDefinition.cs; Scripts/Core/GameConfig.cs; tools/ci/repo_checks.py

**Risks.** Fused generated meshes resist part separation; some guns may need hand-built parts in Blender script. About 40 MB per 4K weapon today. Have silhouettes reviewed before store release.

### 19. Home screen with the equipped weapon on stage

**Build.** Replace the logo-and-three-buttons veil. Top: player card (name, level, XP bar, currency). Centre: the equipped weapon turning slowly in the live feed, lit by the room, camera-locked with slight lag. Lower third over a bottom scrim: mode cards with a line icon and one-line description for Cam Mode, Defend the Room, Play with Friends. Entries to Armoury, Kit Room, Settings. Add a tracking-ready state, app icon and launch screen. Dim or pause the stage after 20 s idle.

**Why (benchmark principle).** A modern shooter's front end is a stage with restrained chrome over a lit 3D object.

**Files.** Resources/UI/Hud.uxml and .uss; Scripts/Core/GameRoot.cs; new Scripts/UI/HomeScreen.cs; Scripts/UI/WeaponPreviewStage.cs; Editor/ProjectSetup.cs (icon, launch screen)

**Risks.** Running camera and tracking in menus costs heat; measure over ten minutes. Depends on items 8 and 14.

### 20. Lobby for eight friends: seats, teams, ready, mode cards

**Build.** Eight fixed seats, each a card: name, level, team, weapon silhouette, ready tick, origin-locked mark. Team picker by tapping a side, plus host shuffle. Mode chosen from cards with a description; time and score limits; Team Deathmatch marked START HERE. Room code in the display face with typed entry as fallback to QR. Host places both bases by walking and tapping. Host rules: Bare kit, everything unlocked tonight. Joined players may shoot virtual targets while waiting. Join haptic; rejoin by name.

**Why (benchmark principle).** Same-room party games win on join friction; shooters add the party shown as people and playable waiting time.

**Files.** Resources/UI/MpHud.uxml and .uss; Scripts/Multiplayer/MpFlow.cs; Scripts/Multiplayer/NetMatch.cs; Scripts/UI/MpHud.cs; Scripts/Core/Rules/MatchRules.cs; new Scripts/UI/LobbyScreen.cs

**Risks.** Team choice changes match setup rules; add unit tests for uneven teams. Never let QR scans unlock content.

### 21. Match moments: countdown, medals, kill feed, results sequence

**Build.** Add a 3-2-1 intro with mode and objective. About ten medals with original names and line icons: first elimination, two and three within 4 s, streaks at 3, 5 and 7, revenge, objective plays; one banner at a time, 1.2-1.5 s, lower quarter. Kill feed rows: attacker, weapon-class icon, victim, team bar. Results: banner 2 s, MVP and top three 4 s with tap-to-skip, then the board with count-up XP, XP breakdown, team totals, assists, accuracy, Rematch and Share. Reuse medals in the recap.

**Why (benchmark principle).** Medals turn ordinary play into named moments; celebrate briefly, allow skipping, reach the board within about 6 s.

**Files.** Scripts/UI/MpHud.cs; Resources/UI/MpHud.uxml; Scripts/Core/Rules/Scoring.cs; Scripts/Core/Rules/Match.cs (assists); new Scripts/Core/Rules/Medals.cs with tests; Scripts/Recording/RecapCards.cs; Scripts/UI/VectorElements.cs

**Risks.** Banners can crowd a small screen; add an off switch. Medal names and art must be original.

### 22. Death and walk-back respawn presented as a feature

**Build.** Killer card: name, weapon silhouette, distance, their remaining health, Copy kit. Floor arrow and distance in metres to your base ring, the ring pulsing in ally colour, a hold progress ring replacing the green bar. Kit switcher available while dead. Respawn flash, sound and haptic. Search and Destroy: spectate plate showing teammates' status. Keep the red killer line and greyscale.

**Why (benchmark principle).** Edge indicators guide people to offscreen virtual objects; the death screen is where players change kit.

**Files.** Scripts/Multiplayer/MpFlow.cs; Resources/UI/MpHud.uxml; Scripts/Multiplayer/ObjectiveVisuals.cs; Scripts/UI/MpHud.cs

**Risks.** Walking while looking at a phone is a safety issue; keep the feed full-brightness enough to see the room while dead.

### 23. Progression that pays out: free track, weapon levels, earned currency

**Build.** Move profile to versioned JSON: XP, wallet, owned items, per-weapon kills and XP. One earned currency (working title Embers): match XP divided by 10, plus a level-up bonus. Turn the 50 levels into a free permanent track with cosmetic rewards at 5, 10, 20, 30, 40, 50 and extra rewards in levels 1-15. Ten levels per weapon from kills and assists. Grant XP in Defend the Room and Cam Mode Test. Per-session goals such as three matches and one objective win. Mastery badges at 25, 75, 150 kills shown on scoreboard and lobby seat.

**Why (benchmark principle).** Level each weapon by using it; rewards steer play without buying power; nothing expires.

**Files.** Scripts/Core/Rules/Scoring.cs; new Scripts/Core/Rules/Progression.cs and WeaponProgress.cs with tests; Scripts/Core/PlayerProfile.cs; Scripts/Multiplayer/MpFlow.cs; new Scripts/UI/ProfileScreen.cs

**Risks.** Level 50 needs 343,000 XP, about 340 matches: long for monthly play. Local storage is lost on reinstall; say so on screen.

### 24. Finishes: mask-driven looks and a short mastery ladder

**Build.** Extend the weapon shader with an ID mask and pattern layer so finishes recolour and re-pattern the same mesh with no new modelling. Per weapon: three base finishes at 10, 25, 50 kills, one skill finish (three kills without dying, five times), one mastery finish; all six mastered unlocks one animated finish. Four tiers with a glyph each: Issue (colourway), Field (wear and decals), Custom (tracer and impact hue), Signature (later). Grounded looks only: anodised, painted, field-worn, competition, ceremonial. Finish id rides the kit message.

**Why (benchmark principle).** Chain finish goals from weapon to arsenal with a small per-weapon count; tier is a promise about content, shown by shape as well as colour.

**Files.** Shaders/RoomfireWeapon.shader; tools/art/blender (ID mask bake); new Scripts/Core/Rules/FinishCatalog.cs with tests; new Scripts/Weapons/WeaponFinish.cs; Scripts/UI/ArmouryScreen.cs; generated pattern textures

**Risks.** A finish ships only for a weapon that passed device review. Tracer hues must hold equal brightness and length. Patterns must be original.

### 25. Kit Room: a small earned-currency store with AR try-on

**Build.** One hero slot, four offer cards, tabs Featured, Weapons, Identity, Effects. Featured set derived from the ISO week number; no countdowns; the full catalogue always buyable. Card: three-quarter render, name, class, tier glyph and flat bar, price or OWNED/EQUIPPED. Detail page lists every item, with Try in room for 10 s. Hold-to-confirm 0.8 s showing balance before and after, then a toast with Undo; full refund until used in a match. Prices 300, 800, 2,000, 3,500. Version 1 stock: finishes, 12 player cards, 12 emblems, 4 recap themes. Locked during matches.

**Why (benchmark principle).** A small curated front, direct purchase of known items, deliberate confirmation with easy undo, cosmetic only.

**Files.** New Resources/UI/KitRoom.uxml and .uss; new Scripts/UI/KitRoomScreen.cs; new Scripts/Core/Rules/StoreCatalog.cs and Wallet.cs with tests; Scripts/Core/PlayerProfile.cs; Scripts/Recording/RecapCards.cs

**Risks.** Twenty-four finishes cost 48,600 against about 34,300 earned by level 50; rebalance. Generated emblem art needs an originality check. Do not start before items 8, 18 and 24.

### 26. Settings, control presets and accessibility

**Build.** One settings screen: volumes for weapons, UI and music; haptics on/off; three control presets (right-handed, mirrored, large buttons); aim hold or toggle; crosshair static or dynamic, centre dot of 6 units, four colours; colour-blind presets; reduce motion, reduce flash, weapon-motion slider 50-100%; HUD shake 0-100%; standard effects toggle; recording options that already have saved keys (creator mode, HUD in video, audio, watermark corner, face blur); privacy policy; licences page for Inter, the display face and ZXing.

**Why (benchmark principle).** Mobile shooters ship presets and toggles; avoid shake and blinking or let players turn them off.

**Files.** New Resources/UI/Settings.uxml and .uss; new Scripts/UI/SettingsScreen.cs and GameSettings.cs; Scripts/Recording/RecordingSettings.cs; Scripts/UI/HudController.cs (lines 219-222); Scripts/UI/VectorElements.cs; Resources/UI/Hud.uss

**Risks.** A drag-and-scale layout editor is deferred. Honour the system Reduce Motion setting where the platform exposes it.

### 27. Test range and first-run flow

**Build.** Test from the Armoury: target markers at 2, 5 and 8 m in the real room (fewer in a small room), per-hit damage numbers, a spread pattern plate, then return to the same screen with the selection intact. First run: safety notice, camera permission, a 60-90 s guided range (aim, fire, reload on one virtual target), one easy Defend the Room wave ending in a win and level 2, then Play with Friends. Show the safety notice in full once, then as a one-line reminder.

**Why (benchmark principle).** Put a test space one tap from the build screen; keep the tutorial to moving and shooting with a first win in minutes.

**Files.** New Scripts/Modes/TestRange.cs; Scripts/Core/GameRoot.cs; Scripts/Enemies/PveDirector.cs; Scripts/UI/ArmouryScreen.cs; new Scripts/UI/FirstRunFlow.cs

**Risks.** Never hard-lock modes behind the tutorial: one new host would block the whole group. Distances are proposals for room scale.

### 28. Occlusion, quality tiers and a release-proof project

**Build.** Occlude world content (drones, flags, rings, decals) behind people using the human stencil already requested; environment depth only where the device reports support; fade edges; never occlude the held weapon. Three quality tiers chosen by device memory: texture size, MSAA 2x or 4x, occlusion on/off, with thermal fallback. Commit .meta files, URP asset and ProjectSettings so GUIDs are stable. Replace cube drones with modelled enemies. Fill the device playtest sheet: frame time, heat and memory over a 10-minute match.

**Why (benchmark principle).** Virtual objects drawn over real people break the illusion fastest; protect frame rate before quality.

**Files.** Scripts/Multiplayer/BodyProviders.cs (lines 196-198); Editor/ProjectSetup.cs; Editor/ArtImportRules.cs; Scripts/Core/GameRoot.cs; docs/playtest; .github/workflows/build.yml; ProjectSettings

**Risks.** Committing .meta files needs a machine with the Editor; the container cannot generate them reliably. Human depth costs GPU time and heat.

## Decisions proposed by the plan

- **Order of work: fix defects and feedback first, then weapon art, then screens, then store.** Items 1-7 are small and change how every match feels this week. The weapon rebuild (8, 9, 18) answers the owner's main complaint but is large. Armoury, home stage and store all magnify weapon quality, so none ships before its weapon passes on-device review.
- **Real-money purchases: not in the MVP. No Billing library, no in-app purchases declared.** Progress lives in PlayerPrefs with no backend, so purchases could not survive a reinstall. Shipping without them avoids in-app purchase, refund, parental-consent and age-rating duties on TestFlight and Play Internal Testing. First paid step later: cloud save, then one non-consumable supporter pack.
- **Store scope: one earned currency, direct purchase, cosmetic only, nothing random, nothing expiring.** An earned-only currency sits outside EU paid-currency guidance; no random paid items avoids PEGI 16 and Belgian gambling law; no countdowns avoids the PEGI 12 flag and suits a game played weekly or monthly. Write 'no paid random items, ever' and 'no purchasable power' into the spec.
- **All six weapons and all killstreaks stay open at level 1; levels and currency unlock looks only.** Friends in one room include first-time guests. Level-gated weapons or stat parts make guests feel outgunned. Add host rules 'Bare kit' and 'everything unlocked tonight'.
- **Attachments: defer past MVP. When added: five slots, equip three, shared optics and muzzles, about 25-30 meshes.** Each part must change the first-person silhouette, which is real art work while base weapons still look bad. WeaponStats has no handling fields to trade. One exception worth pulling forward: a single original reflex optic on the rifle to fix the iron-sight picture.
- **Finish and mastery ladder: yes, small. Three base finishes, one skill finish, one mastery finish per weapon, one arsenal finish; four tiers.** Mask-driven finishes need no new modelling and give the 50 levels and weapon levels a purpose. The benchmark trend is fewer challenges per weapon, not more. Signature tier (new inspect animations) waits.
- **Typography: add one open-licence condensed display face beside Inter; raise the text floor to 28 units.** Benchmarks run two type roles. Current captions render near 9.6 pt and button labels near 8 pt, under Apple's 11 pt minimum. Choose the face on a phone and read its licence file; check Hebrew coverage before any localisation.
- **Reopen spec section 9: keep flat fills and no decorative glow; allow 2 px borders, text scrims, and light in the 3D layer only. Give the accent its own hue.** The current rule blocks a professional look less than the missing stage, motion and sound do. Accent, team Bravo and danger are near-identical today, so 'important', 'enemy' and 'warning' look alike.
- **Recoil stays visual at MVP: no aim-point recoil pattern, no head bonus, no camera shake on the feed.** The camera is the player's hand and the feed must stay locked to the room. Rewarding face aiming or sudden movement is a safety and review risk. Skill comes from spread bloom and pacing; revisit an aim-offset pattern after playtests.
- **Hands: fixed posed gloved forearms and code-driven part animation now; skinned arms and finger animation later.** There is no Unity Editor and no animator in the loop. Rigid parts moved by curves can be built and unit-checked from code and Blender scripts, and deliver bolt, magazine and pump motion, which is most of what is missing.
- **Correct the working brief: the UI is UI Toolkit (static UXML and USS), not uGUI drawn from C#.** Recorded in DECISIONS.md item 5 and confirmed by the audit. All UI items above are written for UXML, USS and VectorElements. Worth saving to memory; learned from the audit input, not from memory (memory was empty).
- **Rename two weapons and have silhouettes reviewed by a lawyer before store release.** 'Corvin AR-7' matches a real rifle designation and 'Morrow M-60R' echoes another. The guns are modelled 1:1 on real types, and some real firearm shapes are claimed as trade dress. This is a flag, not legal advice.
- **Defer past MVP: attachments and auto-build, paid anything, seasonal pass, Signature tier, layout editor, kill replay, Hebrew and right-to-left, cloud save, ranked play.** Each needs infrastructure or art the MVP does not have. Hebrew matters to the owner but the bundled fonts have no Hebrew glyphs; it needs a font and layout pass of its own.
- **Every item ends with an owner device check; treat sourced numbers as benchmarks and proposals as starting values.** Nothing in the audit was run and the container has no Unity Editor: only the C# compile check and rules unit tests run here. Shaders, native haptics, AR zoom and lighting can only be judged on a phone in a real room.

## Do not copy

- Any game's names for features or tiers: Gunsmith, Gunny, Gunfighter, Blueprint, Operator, Calling Card, Tracer Pack, Mastercraft, BlackCell, Dark Matter, Damascus, Orion, Mythic.
- Fictional weapon makers and weapon names from other games, and real manufacturer names, logos, markings or model designations.
- Camo and skin artwork, medal names and medal art, rarity or edition icons, emblem art from any game.
- Fonts that are proprietary or commercial to a game or foundry (Hitmarker, Stratum, Kairos), or look-alikes made to imitate them.
- Screen layouts traced from screenshots; build from ROOMFIRE's own grid, tokens and type.
- Sounds sampled or closely imitated from any game, including hit-marker and elimination cues.
- Game assets or data obtained by decompiling, datamining or extraction; this research used public information only.
- Monetisation patterns: paid loot boxes, premium currency, countdown offers, purchasable stat or visibility advantages, one-tap buying.
- Store or marketing imagery showing a gun pointed at a specific person or character.

## What the critique found missing

- **Step 0: a real Unity build on a phone, via CI, before any backlog item.** No .meta files, scene, URP asset or ProjectSettings are committed and the playtest sheet is blank: nothing shows the project ever opened in Unity. All 28 items stack on that. The plan leaves .meta files to item 28, last. *Suggested:* Order 0: make .github/workflows/build.yml run Unity in batch mode, execute ProjectSetup, commit the generated .meta, URP and ProjectSettings files, and produce a TestFlight and Play Internal build. Reuse the job as the shader and import compile check for items 7, 8, 12 and 24.
- **Teardown must 'Age ratings, age gating and children's rules' and the store-compliance paperwork have no backlog item.** It appears only as a decision. Nobody is assigned the IARC questionnaire, App Privacy and Play Data Safety answers, a hosted privacy policy URL, or the consent wording for filming other people, including minors, in recap clips. *Suggested:* Release compliance pack: IARC answers, teen-and-up positioning, privacy policy page, App Privacy and Data Safety forms, bystander recording consent text, face-blur button before sharing, re-read of App Review 1.1, 1.4.5, 2.3.8 and 5.1.
- **Teardown musts 'no purchasable power' and 'no paid random items' are decisions only; no item edits the spec or tests them.** Item 14 touches spec section 9 only. Without a written rule and a unit test, a later finish, tracer or killstreak change can quietly alter sight picture, silhouette or damage. *Suggested:* Add spec rules plus a rules unit test: no catalogue item changes any WeaponStats field; cosmetic effects render on the owner's screen only; hit sparks, team colours and Room Scan outlines are never skinnable.
- **Teardown must 'Originality guardrails': lawyer review of silhouettes has no item, owner or date.** Items 8 and 18 rebuild all six guns 1:1 on real types first and review last, so a bad finding means redoing the largest art work in the plan. *Suggested:* Fold into item 8: change each silhouette on purpose during the rebuild (stock, handguard, sights, magazine profile), keep a reference-versus-result sheet per weapon, and book the legal review after the rifle, before the other five.
- **Secondary weapon and weapon swap.** Every benchmark shooter gives a primary and a sidearm with a swap button; players reach for it in the first firefight when the magazine runs dry. Kits hold one weapon, so the sidearm competes with the rifle and the 0.25 s draw has nothing to draw to. *Suggested:* Kit gets primary plus sidearm; swap button on the HUD; host validates both; swap uses the draw animation from item 9. Lethal and tactical equipment can stay deferred, stated as a decision.
- **Killstreak presentation.** The audit found three text buttons. No streak progress meter, earned banner, icon, activation effect or sound is planned, though killstreaks are a headline feature and Room Scan and Sentry Drop are visible in the first match. *Suggested:* Streak meter beside health (3, 5, 7), earned cue with sound and haptic, original line icons, activation effect, Room Scan outline and a modelled Sentry. Rename the feature away from 'killstreak' if desired.
- **Objective markers, off-screen arrows and an in-match scoreboard.** Item 6 tags players and item 22 points to the base only when dead. Flags, zones and bomb sites have no HUD marker, distance or capture progress, and there is no way to see scores mid-match. Five of seven modes are objective modes. *Suggested:* World markers with edge arrows and distance for flags, zones and sites; capture progress ring; hold-to-view scoreboard; move the kill feed to the spec position or change the spec.
- **PvE enemies as a real item, not a clause in item 28.** Item 27 makes the first five minutes a Defend the Room wave, fought against drones built from cubes. That is the first thing a new player sees after the menu, and it sits at order 28. *Suggested:* Model three enemy types through the weapon pipeline, add hit reactions, health bars, weak-point cue, off-screen threat arrows, death effect and layered sounds. Schedule before item 27.
- **Music and announcer voice.** Item 12 creates a music mixer group but nothing fills it. Benchmark shooters have menu music, a match-start sting, a victory and defeat sting and spoken callouts for objectives and time. Silence in menus reads as unfinished within seconds. *Suggested:* Original menu loop, four stings, and about 25 generated announcer lines (match start, lead taken, flag taken, one minute left, victory, defeat) with licence recorded, played on the owner's phone only.
- **Failure and interruption states.** No item covers camera or local-network permission denied, unsupported device, tracking lost, host drop, app backgrounded by a call, or low battery. On iOS a denied local-network prompt makes join fail silently, the commonest first-night failure for a LAN game. *Suggested:* Error and recovery screens with one clear action each: permission deep links, 'tracking lost, re-anchor' prompt, host-left sheet, resume after backgrounding, host migration decision recorded.
- **Hebrew player names and brand assets.** The owner writes in Hebrew and the bundled fonts have no Hebrew glyphs, so his own name may render as boxes. The audit also says the chrome-and-orange logo clashes with the flat UI; item 19 configures an icon but no item redraws the logo or icon. *Suggested:* Add an open-licence Hebrew fallback font for names only (full localisation stays deferred). Redraw logo, app icon and launch screen to the new accent and display face.
- **MVP cut line and milestones.** Twenty-eight items with five rated L is not an MVP. Nothing says which items gate the first TestFlight build and which follow it, so the store and finishes can absorb time while the gun still looks bad. *Suggested:* Three milestones: A (build 0, items 1-7, 10-13) feel; B (8, 9, 18, enemies, 14-16, 19-22, 26-27) look; C (17, 23-25) meta, after owner sign-off on B.
- **Smaller teardown points dropped without a decision.** Marker tick length scaling with shotgun pellets landed; touch sizes computed from Screen.dpi; a showcase LOD for the preview; camera-grain and black-level match; filled-versus-outline icon test; 'Place in room' at 1:1 scale. *Suggested:* Add each to its parent item (3, 4, 15, 7, 14, 15) or list it under deferred with a reason.

### Critique: wrongOrRisky

[
 "Item 12 is not buildable as written: Unity has no public API to create an AudioMixer asset, its groups, a limiter or ducking from an editor script. Either commit a hand-authored mixer asset from a machine with the Editor, or do gain staging, ducking and a limiter in C# (per-source volumes, OnAudioFilterRead).",
 "Item 8 repeats the method that produced the current greybox rifle: Blender modelling by script, judged by an agent from renders. It is the owner's main complaint and the least proven capability. Run a short spike first comparing script-built parts, image-to-3D with scripted part cuts, and per-part generation; give the owner the option of licensed models as a fallback.",
 "Item 9 hands built from a Blender script will likely look like the old box gloves. Rigid forearms that slide with the magazine can read worse than no hands. Generate the gloved hands by image-to-3D, and get one weapon approved on device before posing six.",
 "Item 7 hand-written URP shader: the C# compile check does not compile shaders, and a missing pass or include shows as a pink gun on the phone. Start with stock URP Lit detail inputs and material values, and only add the custom shader once the CI build from step 0 compiles it. The same applies to the item 24 mask layer.",
 "Item 10 zoom by cropping the feed means replacing or wrapping the AR background pass and re-deriving hit rays, human-stencil lookups, body-tracking projection, tags, decals and the recording path. Unverifiable in the container. Do a device spike with one weapon first; fallback is view-model-only ADS with reduced spread and a hidden crosshair.",
 "Item 15 landscape Armoury in a portrait AR app: rotating mid-session changes the camera background, safe area and panel scale, and the preview camera must be excluded from the AR background feature and rendered to a texture. Choose a stacked portrait layout; the teardown's landscape advice came from landscape games.",
 "App review: the plan pushes toward realistic firearms while targets are real people on live video, some of them possibly minors, with recorded clips shared to social apps. Keep the no-blood, spark and shield feedback, keep hit effects and tracers off faces, and get an external TestFlight review early, since internal testing proves nothing about approval.",
 "Reads as one specific game: the mode names Kill Confirmed and Search and Destroy, plus Gun Game, Domination and the word killstreak, are strongly tied to Call of Duty, and doNotCopy does not cover mode names. Rename at least Kill Confirmed and Search and Destroy. Check 'Kit Room', 'Embers' and the new weapon codes for clashes too. Not legal advice.",
 "Item 23 grants XP in Cam Mode Test and Defend the Room, and currency is XP divided by 10, so solo farming buys the store. Cap solo XP per session. Level 50 at about 340 matches and 24 finishes costing more than a full track earns are both flagged in the plan but left unresolved.",
 "Item 6 tags sit on body tracking that can swap or lose people in a crowded room: a wrong ally or enemy tag is worse than none. Item 5's viewer-relative colours plus eight visible screens add confusion. Hide the tag when identity confidence is low and always show the fixed team name.",
 "Item 4 raises sizes in fixed panel units. On tablets, foldables and very narrow phones the physical size still drifts; the teardown must said to compute from Screen.dpi. Add a runtime check that scales the panel so FIRE and RELOAD never fall under about 9 mm.",
 "Item 1 bundles eight unverified defects, including a host validation change, into one item rated M, and item 2's weapon renames touch saved picks and recap text. Split the reserve-ammo fix out with its own unit tests and migrate the saved weapon index.",
 "Item 19 keeps camera and tracking running in the menu and item 25 adds a 10 s AR try-on; with item 28's occlusion last, heat is untested until the end. Measure a ten-minute menu-plus-match session at milestone A, not at item 28.",
 "Item 3 and item 12 assume phone speakers; with eight phones in one room the hit tick and elimination cue from other phones will be heard as your own. Keep these cues quieter than the gun, vary pitch per device, and let the haptic carry the confirmation."
]
