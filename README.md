# ROOMFIRE

Mobile AR multiplayer FPS for iOS and Android. Friends battle in the same real
room: the back camera is the world, the phone is the gun, and one phone hosts
over local Wi-Fi.

> Proprietary. All Rights Reserved — see [LICENSE](LICENSE). This repository is
> public for a limited time and will become private before store launch.

## Status

| Milestone | Scope | State |
|---|---|---|
| 1 Cam Mode | camera, FP weapon, recoil/flash/shells, haptics, audio, HUD, 16:9 clips with a 9:16 export; also without the camera, in a ready-made virtual room | in code, an early build tried on a phone, the virtual room on both virtual phones |
| 2 Defend the Room | planes, drones breaking through the walls, 3 enemies, waves, decals; also in the virtual room | in code, played in a simulated room in the engine and in the virtual room in a browser, waits for a phone |
| 3 Same-room multiplayer | QR join, image-tracked origin, 8 players, 7 modes | in code, a whole match played by two virtual iPhones, a full room of eight played in the engine over poor Wi-Fi, every mode played there from the lobby to the results, joining by camera played in the simulated room, waits for a two-phone test |
| 4 Progression | 6 weapon classes, XP, scoring, killstreaks, scoreboard | in code, all six weapons rebuilt after the real types |

Spec: [docs/ROOMFIRE-spec.md](docs/ROOMFIRE-spec.md) ·
Decisions: [docs/DECISIONS.md](docs/DECISIONS.md) ·
Changes: [CHANGELOG.md](CHANGELOG.md) ·
Stores: [docs/store](docs/store/README.md)

## Requirements

- Unity **6000.3.30f1** (Unity 6.3 LTS) with iOS and Android build support
- Git LFS (`git lfs install` before cloning)
- Xcode 26+ for iOS (App Store Connect takes nothing older), Android SDK 36 / NDK from Unity Hub for Android
- .NET 8 SDK (optional, to run rule tests without Unity)

## Getting started

```bash
git lfs install
git clone https://github.com/pocket-arcade-labs/roomfire.git
```

1. Open the folder in Unity Hub with 6000.3.30f1. Packages resolve from
   `Packages/manifest.json`.
2. Run **ROOMFIRE ▸ Setup Project** once. It creates the default config assets
   and scenes under `Assets/Roomfire/`.
3. Switch platform to iOS or Android and build `Assets/Roomfire/Scenes/Boot.unity`.

## Layout

```
Assets/Roomfire/
  Scripts/
    Core/         engine-free rules: damage, scoring, respawn, modes, XP (Roomfire.Core)
    Camera/       AR session, light estimation, gyro sway
    Weapons/      weapon runtime, recoil, VFX, shells, audio, haptics
    Enemies/      PvE enemies, the holes they break in the walls, waves
    Multiplayer/  NGO host/client, QR join, shared origin, pose sync, hit claims
    UI/           HUD and menus (UI Toolkit)
    Recording/    16:9 clip capture, 9:16 export and share
  Data/           ScriptableObject configs (weapons, modes, enemies)
  UI/             UXML, USS (design tokens), fonts, icons
  Tests/          EditMode and PlayMode tests
Tests~/           .NET test project for Roomfire.Core (ignored by Unity)
docs/             spec, decisions, play-test checklists (docs/playtest), store texts and forms (docs/store)
tools/            CI checks, logo geometry generator
```

## Tests

```bash
dotnet test Tests~/Roomfire.Core.Tests     # rules, no Unity needed
```

Unity EditMode/PlayMode tests run through GameCI in CI.

## CI and secrets

GitHub Actions (`.github/workflows/`) run rule tests on every push and Unity
tests/builds through GameCI. Builds need these **GitHub Secrets** (never commit
them): `UNITY_LICENSE`, `UNITY_EMAIL`, `UNITY_PASSWORD`, `ANDROID_KEYSTORE_BASE64`,
`ANDROID_KEYSTORE_PASS`, `ANDROID_KEYALIAS_NAME`, `ANDROID_KEYALIAS_PASS`,
`APPSTORE_CONNECT_KEY_ID`, `APPSTORE_CONNECT_ISSUER_ID`, `APPSTORE_CONNECT_KEY_P8`,
`IOS_TEAM_ID`, `PLAY_SERVICE_ACCOUNT_JSON`. Optional: `META_APP_ID` (Instagram
Stories button) and `TIKTOK_CLIENT_KEY`.

Device builds: run the **Device builds** workflow (Actions tab), or push a tag
`m1`, `m2`, ... It builds an Android App Bundle and uploads it to Play Internal
Testing, and builds the Xcode project, archives and checks it on macOS, signs it
through the App Store Connect API key, and uploads it to TestFlight.
What needs a missing secret is left out with a notice. Without the Android signing
secrets the result is an APK to install by hand, signed with a debug key that the next
build does not have: remove an older ROOMFIRE from the phone before installing it. Locally,
`Roomfire.EditorTools.CiBuild.Android` / `.IOS` are the same entry points.

The Play app must exist in Play Console with one manual upload before the API
can publish to it, and the App Store Connect app record must exist with bundle
id `com.pocketarcade.roomfire`.

## Going private

This repository becomes private before the launch. No workflow needs it public. What changes is what GitHub counts and
gives. Read on 27 December 2026, for the Free plan:

| | Public | Private |
|---|---|---|
| Machine time | free | 12 USD of it a month is [included](https://docs.github.com/en/billing/reference/product-usage-included); Linux costs 0.006 USD a minute, a Mac [0.062](https://docs.github.com/en/billing/concepts/product-billing/github-actions) |
| A Linux machine | 4 processors, 16 GB | [2 processors, 8 GB](https://docs.github.com/en/actions/reference/runners/github-hosted-runners) |
| Files that runs leave behind | free | 500 MB over a month included, counted by the hour |
| Secrets | the organization's and this repository's | [only this repository's](https://docs.github.com/actions/security-guides/using-secrets-in-github-actions) |
| Stars and watchers | | [lost for good](https://docs.github.com/en/repositories/managing-your-repositorys-settings-and-features/managing-repository-settings/setting-repository-visibility); there are none today |

A device build was tried the way a private repository runs it: tests 42 minutes, Android 40, Xcode project 15, about
0.60 USD in all. The included amounts, money and files, are enough for about 18 of them a month. A push without a marker
runs the engine's tests (about 0.27 USD); `[skip ci]` in its message leaves them out. When the money is used up and no
payment is set up, nothing runs until the next month.

In a private repository the workflows leave out by themselves what costs most:

- A device build does not walk through the app on the virtual phone, and makes the iPhone's file only when it is a store
  build. A push with `[phone-test]` or `[archive-test]` in its message does either for the newest build.
- The browser version is built, and tried in Safari only after a push with `[web-test]`.
- Apps are kept for three days instead of thirty, Xcode projects for one.

The switch, in this order:

1. The first upload to both stores ([docs/store](docs/store/README.md)): as long as the repository is public, builds cost
   nothing.
2. Settings > Secrets and variables > Actions: every secret stands under *Repository secrets*. Without `UNITY_LICENSE`
   there the builds are skipped with no more than a notice.
3. Actions > **Old build files** > Run workflow. Tens of gigabytes lie there from the time when they cost nothing. In a
   private repository they would use up the month's amount within half a day, deleting them then gives nothing back, and
   runs that may not keep a file fail. The newest app for a phone stays.
4. Settings > General > Danger Zone > Change visibility.

## Privacy and safety

All camera processing happens on the device. No images are uploaded or sent to
other players. Body detection confirms hits; face recognition is never used.
Play indoors with friends and mind obstacles.
