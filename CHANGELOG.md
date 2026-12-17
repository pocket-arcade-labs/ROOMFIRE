# Changelog

All notable changes. Format based on Keep a Changelog. Versions follow
`milestone.minor.patch` until 1.0.

## [Unreleased]

### Changed
- New ROOMFIRE logo after the owner's reference (Higgsfield-made master with
  alpha), used in the menu, the recap outro card and the export watermark. The
  outro adds the slogan "YOUR ROOM · YOUR BATTLEFIELD" and the publisher line.

### Added
- Engine-free rules core (`Roomfire.Core`): damage, falloff, armor, shot
  validation, scoring, assists, XP/levels, killstreaks, respawn, all 7 modes,
  PvE waves, recap planning, PvE runs. 81 unit tests (run in .NET and in Unity EditMode).
- Cam Mode (M1, in progress): AR camera rig with light estimation and
  environment probes; first-person weapon with recoil springs, gyro sway, aim
  zoom, muzzle flash, pooled shell ejection, per-weapon audio, haptics
  (Core Haptics / VibrationEffect); UI Toolkit HUD with FIRE/AIM/RELOAD,
  ammo counter, vector icons, Inter type.
- 9:16 clip recording: GPU crop + watermark + NV12, async readback, native
  H.264/AAC encoders (iOS AVAssetWriter, Android MediaCodec), share sheet and
  save to gallery.
- Defend the Room (M2, in progress): room scan (floor + walls), wall portals
  with telegraph, Skitter / Warden / Breacher drones (placeholder models),
  endless waves with breaks and best-wave record, directional damage and
  regen, pooled impact decals, PvE HUD, recap at run end.
- Video & sharing (spec §11): segmented match recording (highlights or creator
  full-match POV, HUD Full/Clean, game/mic/both on separate tracks, kill
  markers sidecar); automatic recap per player (intro, beat-synced highlights,
  stats card, outro) rendered after the match with a progress bar; share
  screen with preview and TikTok / Reels / Stories / WhatsApp / Save / system
  sheet; watermark on every export, Pro-movable only; face-blur hook for
  players who decline clip consent; shots/hits accuracy in the rules core.
- Camera permission flow (denied → Settings) and AR availability messages.
- `ROOMFIRE ▸ Setup Project` editor command, iOS post-build (frameworks and
  usage strings), CI build entry points, device build workflow for Play
  Internal Testing and TestFlight.
- Repository foundation: Unity `.gitignore`, Git LFS rules, All Rights Reserved
  license, README, spec (`docs/ROOMFIRE-spec.md`), decision log.
