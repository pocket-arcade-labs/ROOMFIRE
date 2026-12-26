# Answers for the store forms

The facts about the build first, then the answer each form gets from them. The forms change, so read every
question on the live page. When a fact here changes, change this file, the
[privacy policy](../../Assets/Roomfire/Resources/UI/v2/Legal/Privacy.txt) and the answer in the store together.
The build fails when it asks for an Android permission this file does not explain (`tools/ci/store_checks.py`), and
when the iPhone app can ask for something without one of the texts below (`tools/ci/app_store_checks.py`).

## What leaves the phone

| What | To whom | When |
|---|---|---|
| Camera pictures, sound, faces, outlines of people | Nobody. Only inside a video the player shares or saves | When the player taps it |
| The typed name, team, weapon, place in the room, shots, hits, scores | The other phones in the room, over the local Wi-Fi, **not encrypted**. Names and scores can end up in another player's recap | While playing together |
| ARCore, on Android: identifiers of the device or Google account, performance and faults, use of AR | Google, encrypted ([list](https://developers.google.com/ar/develop/play-safety-label)) | While the camera runs |
| ML Kit, on Android: device and app information, an identifier of the installation, speed, settings, event types, error codes | Google, encrypted ([list](https://developers.google.com/ml-kit/android-data-disclosure)) | When people or faces are looked for |
| A file of technical measurements | Whoever the player sends it to | Only when exported from the hidden test panel |
| Anything to Pocket Arcade Labs | Nothing. There is no server, account, advertising or analytics | Never |
| Anything to Unity | Nothing. Its analytics, diagnostics and crash reports are switched off (`ProjectSetup.SendsNothingToUnity`); the device build prints it | Never |

Kept on the phone: name, level, settings; recordings until the next start of the game at the latest.

## Apple

**App Privacy.** *Data is collected*: **No**. Apple counts data that leaves the device so that the developer or a
partner can keep it ([definition](https://developer.apple.com/app-store/app-privacy-details/)). On an iPhone
nothing does: ARKit and Vision work on the device, and the other phones in the room are not partners.
Tracking: **No**.

**Age rating.** Aimed at **13+**. Nobody bleeds, nobody is hurt: hits are sparks and chips of virtual armour.

| Question | Answer |
|---|---|
| Cartoon or fantasy violence | Frequent |
| Realistic violence | None. Real people are aimed at through the camera, so the review notes say it openly. If Apple sees it as realistic and frequent, the rating is 18+ ([table](https://developer.apple.com/help/app-store-connect/reference/age-ratings)) |
| Prolonged graphic or sadistic violence | None |
| Guns or other weapons | Frequent |
| Everything about sex, drugs, gambling, contests, medicine, horror, bad language | None |
| Unrestricted web access, user-generated content, messaging and chat, advertising | No |
| Parental controls, age assurance | No |

**Encryption.** The app has none of its own (`ITSAppUsesNonExemptEncryption` = false).

**Notes for the reviewer** (paste):
```
ROOMFIRE is an augmented reality shooter for friends in one real room. Please review it in a lit room with a free floor.

Alone, on one phone: Home > Defend the room (drones break through the walls) and Home > Cam mode (film your own shots).
At a desk, without moving: choose Virtual room under Solo in, on Home. Both open in a photographed room then, without the camera; the left thumb walks, another finger turns.
Together: two phones on the same Wi-Fi. Home > Play with friends: one hosts, the other scans the code. A video of a match is in the review attachment.

Players aim at each other through the camera. No blood, no injuries: a hit shows sparks and chips of virtual armour. The safety notice at every start asks to play only with people who agreed.

Recording: before the first match the app asks whether matches may be recorded, with nothing chosen in advance, and says that everyone in the room has to agree. While it records, the screen shows REC. It can be switched off in Settings. Videos stay on the phone until the player shares or saves one.

No account and no server. The local network permission is for the phones in the room to find each other.
```
The review attachment is a short video of two phones playing. It still has to be filmed.

## Google Play

**Data safety.**

| Question | Answer |
|---|---|
| Does the app collect or share user data? | **Yes**: data that leaves the phone counts, and so does what Google's libraries send ([help](https://support.google.com/googleplay/android-developer/answer/10787469?hl=en)) |
| Is all of it encrypted in transit? | **No**, the careful answer: the name and the game's messages go to the friends' phones over the local Wi-Fi as they are |
| Can users ask for deletion? | **No**: we hold nothing. Accounts: the app has none |

| Data type | Why | Collected | Shared | Optional |
|---|---|---|---|---|
| Personal info > Name (the one typed in the game) | App functionality | Yes, not kept | No | Yes, only when playing with friends |
| Personal info > User IDs (ARCore: the Google account's) | Analytics, app functionality | Yes | No | No |
| Device or other IDs (ARCore, ML Kit) | Analytics, app functionality | Yes | No | No |
| App info and performance > Diagnostics (both) | Analytics | Yes | No | No |
| App activity > App interactions (both) | Analytics | Yes | No | No |
| Photos and videos, audio, location, contacts, messages, files | | No | No | |

**Content rating (IARC).** The facts it asks about: the player shoots at other players, who are real people seen
through the camera, and at machines, with lifelike guns; no blood, no wounds, no bodies; no fear, sex, drugs,
gambling or bad language; players meet only in the same room and cannot write or speak to each other through the
game; nothing is bought; no place on a map is shared. Aimed at PEGI 12 and ESRB T; the form decides.

**Other declarations.** Ads: none. Audience: 13 and up, no age group below. App access: everything opens without
signing in; playing together needs a second phone. Advertising ID: not used. News, health, finance, government: no.

**Permissions.**

| Permission | Why |
|---|---|
| `CAMERA` | the room and the players in it, through ARCore. Asked for when a mode in the real room is opened; without it only the virtual room can be played, alone |
| `RECORD_AUDIO` | the player's voice in a full-match video, only if chosen in Settings. Asked for as soon as it is chosen |
| `MODIFY_AUDIO_SETTINGS`, `BLUETOOTH` | the engine adds them with the microphone, for a voice through a wireless headset. The phone grants them without a question; our own code uses neither and looks for no device |
| `VIBRATE` | shots, hits and reloads |
| `INTERNET`, `ACCESS_NETWORK_STATE` | the phones in the room to each other, and which network they are on; ARCore and ML Kit to Google |
| `WAKE_LOCK` | the Wi-Fi does not sleep while a room is open, so that hits are answered at once. The phone grants it without a question |
| `…DYNAMIC_RECEIVER_NOT_EXPORTED_PERMISSION` | AndroidX adds it, inside the app only |

The app can see whether TikTok, Instagram and WhatsApp are installed (`queries` in the manifest), to show their
share buttons. It asks for no other apps.

## The texts the phone shows when it asks

They are in `ProjectSetup.cs` and `IosPostBuild.cs`.

| | |
|---|---|
| Camera | ROOMFIRE uses the camera to show your room and the players in it. Everything is processed on your phone and never uploaded. |
| Microphone | ROOMFIRE records your voice only if you choose it in Settings as the sound of a full-match video. |
| Photos | ROOMFIRE saves your clips to Photos when you tap Save. |
| Local network | ROOMFIRE connects to friends' phones on the same Wi-Fi to play together in your room. |
