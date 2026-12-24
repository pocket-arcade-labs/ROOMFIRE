# Putting ROOMFIRE in the stores

What the owner has to do once, in this order. The texts are in [listing.md](listing.md), the answers for the
forms in [forms.md](forms.md). Store rules change: where a live page says something else, the live page is right.

## 1. Accounts and app records
- [ ] Apple Developer Program and Google Play Console, both in the name that should stand in the store.
- [ ] Google: a *personal* account opened after 13 November 2023 must first run a closed test with at least 12
      testers for 14 days in a row before the game can go public
      ([rule](https://support.google.com/googleplay/android-developer/answer/14151465?hl=en)). Internal testing
      works without it.
- [ ] App Store Connect: new app, iOS, bundle id `com.pocketarcade.roomfire`, English (U.S.).
- [ ] Play Console: new app, package `com.pocketarcade.roomfire`, English (United States), game, free.

## 2. Two addresses only the owner can give
- [ ] A public page with the privacy policy. Its text is
      [`Privacy.txt`](../../Assets/Roomfire/Resources/UI/v2/Legal/Privacy.txt), word for word: the app shows the
      same one under Settings > Privacy and licences. Any page that opens without signing in will do. This
      repository will become private, so a link into it will not.
- [ ] A contact address for the store page. The policy points people to it.

## 3. Keys, as GitHub Secrets (never in the repository)
Settings > Secrets and variables > Actions, in this repository:

| Secret | What it is |
|---|---|
| `ANDROID_KEYSTORE_BASE64`, `ANDROID_KEYSTORE_PASS`, `ANDROID_KEYALIAS_NAME`, `ANDROID_KEYALIAS_PASS` | the upload key: a keystore file in base64, its password, the key's name and password. Keep a copy somewhere safe |
| `PLAY_SERVICE_ACCOUNT_JSON` | a Google Cloud service account that may upload for this app (Play Console > Users and permissions) |
| `IOS_TEAM_ID` | the ten characters under Membership |
| `APPSTORE_CONNECT_KEY_ID`, `APPSTORE_CONNECT_ISSUER_ID`, `APPSTORE_CONNECT_KEY_P8` | an App Store Connect API key (Users and Access > Integrations) and the text of its .p8 file |

## 4. The first upload
- [ ] GitHub > Actions > Device builds > Run workflow, with *Upload to Play Internal and TestFlight* on.
- [ ] iPhone: the build appears in TestFlight. Internal testers can install it once Apple has processed it.
- [ ] Android: Google does not know the app before its first file. Download `ROOMFIRE-google-play-…` from the run,
      upload the `.aab` in it by hand under Testing > Internal testing, and start the release there. Later runs upload
      by themselves. While the app has never been published, Google takes them only as drafts, so *Play release*
      stays on `draft` and the last press on *Start rollout* is yours. After that choose `completed`.

## 5. Before the forms are sent
- [ ] Play a match on two phones per [M3-multiplayer.md](../playtest/M3-multiplayer.md).
- [ ] Look once at what the phones send: the network inspector of Android Studio, or a proxy on the Wi-Fi. On
      Android only Google's own addresses may show up, on an iPhone none. The other traffic is phone to phone.
- [ ] Fill in the forms from [forms.md](forms.md).

## 6. Pictures for the store
Taken on a phone, in the game, in a real room. Everyone in them has agreed; none are renders.

| Store | Needed |
|---|---|
| App Store | iPhone 6.9": 2868 x 1320. None for iPad: the app is for iPhone only ([sizes](https://developer.apple.com/help/app-store-connect/reference/app-information/screenshot-specifications)) |
| Google Play | at least two phone screenshots, 16:9, 1920 x 1080 or more; a feature graphic 1024 x 500; the icon 512 x 512 |

Two of these are here already. The feature graphic is [feature-graphic.png](feature-graphic.png): the logo beside a
picture the engine drew of drones coming through a wall; one from a real room can take its place later. The icon is
[AppIcon_Android_Legacy.png](../../Assets/Roomfire/Art/AppIcon/AppIcon_Android_Legacy.png).

A good set: a friend across the room with the arrow over their head; a drone climbing out of the wall; the
rifle up close; the seven modes; the results with the recap.

## 7. Going public
- [ ] Every line of the play-test lists has passed on real phones.
- [ ] The music of the recap and all art have passed the owner's own look and ear.
- [ ] This repository is private.
