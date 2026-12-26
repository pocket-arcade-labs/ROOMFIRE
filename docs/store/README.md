# Putting ROOMFIRE in the stores

What the owner has to do once, in this order. The texts are in [listing.md](listing.md), the answers for the
forms in [forms.md](forms.md). Store rules change: where a live page says something else, the live page is right.

## 1. Accounts and app records
- [ ] Apple Developer Program and Google Play Console, both in the name that should stand in the store.
- [ ] Google: a *personal* account opened after 13 November 2023 must first run a closed test with at least 12
      testers for 14 days in a row before the game can go public
      ([rule](https://support.google.com/googleplay/android-developer/answer/14151465?hl=en)). Internal testing
      works without it.
- [ ] developer.apple.com > Certificates, Identifiers & Profiles > Identifiers: a new App ID,
      `com.pocketarcade.roomfire`, explicit, with none of the capabilities ticked
      ([how](https://developer.apple.com/help/account/identifiers/register-an-app-id/)). No certificate, no
      profile and no registered phone are needed.
- [ ] App Store Connect: new app, iOS, that bundle id, English (U.S.).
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
| `ANDROID_KEYSTORE_BASE64`, `ANDROID_KEYSTORE_PASS`, `ANDROID_KEYALIAS_NAME`, `ANDROID_KEYALIAS_PASS` | the upload key: a keystore file in base64, its password, the key's name and password (below). Keep a copy somewhere safe |
| `PLAY_SERVICE_ACCOUNT_JSON` | the key, a JSON file, of a Google Cloud service account. The Google Play Developer API has to be enabled in its Cloud project, and its address invited under Play Console > Users and permissions, with the right to release this app to testing tracks ([how](https://developers.google.com/android-publisher/getting_started)) |
| `IOS_TEAM_ID` | the ten characters under Membership |
| `APPSTORE_CONNECT_KEY_ID`, `APPSTORE_CONNECT_ISSUER_ID`, `APPSTORE_CONNECT_KEY_P8` | an App Store Connect API key (Users and Access > Integrations > Team Keys) with the access *Admin*, and the whole text of its .p8 file. Apple lets it be downloaded once. The game is signed with it, and keys with less access were [refused](https://developer.apple.com/forums/thread/698117) that |

The upload key is made on any computer with Java. It asks for one password, which goes into both `…_PASS` secrets;
`ANDROID_KEYALIAS_NAME` is then `upload`, and the second line gives the text for `ANDROID_KEYSTORE_BASE64`:

```
keytool -genkeypair -keystore upload.keystore -storetype PKCS12 -alias upload -keyalg RSA -keysize 4096 -validity 10000 -dname "CN=ROOMFIRE"
base64 -i upload.keystore
```

Every run looks at the keys first and says within a minute which of them is not what it should be.

## 4. The first upload
- [ ] GitHub > Actions > Device builds > Run workflow, with *Upload to Play Internal and TestFlight* on.
- [ ] iPhone: the build appears in TestFlight. Internal testers can install it once Apple has processed it.
- [ ] Android: Google does not know the app before its first file. Download `ROOMFIRE-google-play-…` from this run,
      upload the `.aab` in it by hand under Testing > Internal testing, and start the release there. Never one with
      `trial` in its name: it was made before the upload key was here, signed with one that is gone.
      `PLAY_SERVICE_ACCOUNT_JSON` is for the runs after this one, which upload by themselves; if it is there already,
      the upload to Google fails in this run, and that does no harm. While the app has never been published, Google
      takes them only as drafts, so *Play release* stays on `draft` and the last press on *Start rollout* is yours.
      After that choose `completed`.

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
