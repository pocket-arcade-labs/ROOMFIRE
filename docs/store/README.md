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

Apple shows no Team Keys the first time: the owner of the account presses *Request Access* there once
([how](https://developer.apple.com/help/app-store-connect/get-started/app-store-connect-api)).

The upload key is made on any computer with Java, or without installing anything in Google's
[Cloud Shell](https://shell.cloud.google.com/?show=terminal), which has Java and costs nothing. It asks for one password,
which goes into both `…_PASS` secrets; `ANDROID_KEYALIAS_NAME` is then `upload`, and the second line gives the text for
`ANDROID_KEYSTORE_BASE64`:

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
A first set is here, so the store pages can be filled in on the first day. The game took these pictures itself, in its
virtual room, which is one of the app's own ways to play, with its screens as a phone shows them. Nothing was painted in.

| For | Here | The rule |
|---|---|---|
| App Store | [appstore](screenshots/appstore), five, 2868 x 1320 (iPhone 6.9"). None for iPad: the app is for iPhone only | one to ten ([sizes](https://developer.apple.com/help/app-store-connect/reference/app-information/screenshot-specifications)); they show the game being played, and fit ages 4 and up whatever the game's own rating is, so no gun is pointed at a character ([2.3.3 and 2.3.8](https://developer.apple.com/app-store/review/guidelines/)) |
| Google Play, phone | [play](screenshots/play), seven, 1920 x 1080 | two to eight; Google only recommends games with three or more at 16:9 and this size ([rule](https://support.google.com/googleplay/android-developer/answer/9866151?hl=en)) |
| Google Play, phones that fold | [play/folding](screenshots/play/folding), six: unfolded to a square 2106 x 2106 and to 4:3 2688 x 2016, and the outer screen 2016 x 1260 | asked for from April 2027, at least three ([games](https://developer.android.com/blog/posts/elevating-game-quality-foldables-large-screens-google-play)) |
| Google Play, feature graphic | [feature-graphic.png](feature-graphic.png), 1024 x 500 | needed |
| Google Play, film | [film.mp4](film.mp4), 29 seconds, 1920 x 1080 | not needed, see below |
| Google Play, icon | [AppIcon_Android_Legacy.png](../../Assets/Roomfire/Art/AppIcon/AppIcon_Android_Legacy.png), 512 x 512 | needed |

The numbers in the names are the order. Keep the two stores' sets apart: Google's has shots at drones, Apple's does not.

What they lack is the game's best side, friends in one real room. Those pictures come from phones, and everyone in them
has agreed: a friend across the room with the arrow over their head, the results with the recap. In Apple's set nobody
aims at them.

A push with `[tests LongRunTests.ForTheStores]` in its message takes the whole set anew, for when the game looks
different. The pictures are in that run's log: `python3 tools/ui/fetch_snapshots.py --log FILE --out FOLDER`.

### The film
[film.mp4](film.mp4) shows the six weapons, walls breaking open, three kinds of drones and the biggest one taken apart, in
29 seconds with the game's own sound and music. The game played it itself, in its virtual room, like the pictures.

- **Google Play** takes the address of one YouTube video, not of a channel or a list, and not a short link. The video is
  the owner's own, other pages may show it, and it carries no ads
  ([rule](https://support.google.com/googleplay/android-developer/answer/9866151?hl=en)).
- **App Store:** none yet. A preview there has another shape, 1920 x 886
  ([sizes](https://developer.apple.com/help/app-store-connect/reference/app-information/app-preview-specifications)), and
  as in the pictures no gun is pointed at a character. This film is mostly shots at drones.
- **To make it anew,** push with `[film]` in the message. The game plays thirteen scenes, which takes about an hour, and
  they lie in a draft release `film-<number>`. `python3 tools/film/cut.py --scenes FOLDER --out docs/store/film.mp4` cuts
  them on the beat of the music. Look at the scenes first and choose the first picture of each at the top of that script:
  drones never come the same way twice.

## 7. Going public
- [ ] Every line of the play-test lists has passed on real phones.
- [ ] The music of the recap and all art have passed the owner's own look and ear.
- [ ] This repository is private. Not before the first uploads, and in the order of [Going private](../../README.md#going-private).

## 8. Later: Google's rules for large screens
From August 2027 Google takes new games and updates only if they come up to its lowest level for phones that fold and for
tablets ([games](https://developer.android.com/blog/posts/elevating-game-quality-foldables-large-screens-google-play),
[the tests](https://developer.android.com/games/large-screen/tier-3)).

- There already: the game fills a square screen, 4:3 and 16:10, and no text or button stands on another.
- [ ] On an unfolded phone it also turns upright. Today it is played on its side only.
- [ ] It can be played in one half of a split screen, and gives up camera and sound while another app is in front.
- [ ] It goes on when the phone is folded or unfolded in the middle of a match. Built for that, not tried on a real one.
