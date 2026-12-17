# Changelog

All notable changes. Format based on Keep a Changelog. Versions follow
`milestone.minor.patch` until 1.0.

## [Unreleased]

### Added
- Engine-free rules core (`Roomfire.Core`): damage, falloff, armor, shot
  validation, scoring, assists, XP/levels, killstreaks, respawn, all 7 modes,
  PvE waves. 65 unit tests (run in .NET and in Unity EditMode).
- Cam Mode (M1, in progress): AR camera rig with light estimation and
  environment probes; first-person weapon with recoil springs, gyro sway, aim
  zoom, muzzle flash, pooled shell ejection, per-weapon audio, haptics
  (Core Haptics / VibrationEffect); UI Toolkit HUD with FIRE/AIM/RELOAD,
  ammo counter, vector icons, Inter type.
- 9:16 clip recording: GPU crop + watermark + NV12, async readback, native
  H.264/AAC encoders (iOS AVAssetWriter, Android MediaCodec), share sheet and
  save to gallery.
- `ROOMFIRE ▸ Setup Project` editor command, iOS post-build (frameworks and
  usage strings), CI build entry points, device build workflow for Play
  Internal Testing and TestFlight.
- Repository foundation: Unity `.gitignore`, Git LFS rules, All Rights Reserved
  license, README, spec (`docs/ROOMFIRE-spec.md`), decision log.
