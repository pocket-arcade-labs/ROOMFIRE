# Play-test checklist — M3 same-room multiplayer

At least two real phones (one iPhone 12 class, one Pixel 6 class), then four
and up to eight. All with the same build (remove an older one first), on the same
Wi-Fi or on one phone's hotspot. Note the devices, OS, build, network, room size and
lighting.

## Join
- [ ] PLAY WITH FRIENDS, HOST A ROOM shows a QR code and a 6-letter room code.
- [ ] With no Wi-Fi or hotspot, HOST shows the network message instead of a dead room, also
      with mobile data on.
- [ ] On a Wi-Fi without internet (unplug the router's line, or a hotspot with data off) and with
      mobile data on, an Android phone hosts and another joins.
- [ ] An Android phone and an iPhone each host from their own hotspot, and the other joins.
- [ ] JOIN A ROOM reads the code in the host's lobby within 2 s at 10 to 20 cm.
- [ ] ENLARGE in the lobby shows the code alone on white, 5.5 cm wide or as high as the
      screen, and it is read within 2 s at 20 to 40 cm. The screen is bright while it
      shows and as before after DONE.
- [ ] A QR code that is not a ROOMFIRE room says so and keeps scanning.
- [ ] With a build from before 2026-12-23 on one of the phones, it says that the versions differ.
- [ ] A phone on another network times out after 10 s with the Wi-Fi message.
- [ ] YOUR NAME opens the phone's keyboard. The keyboard's own key closes it, and on Android Back does, which leaves the
      screen only when pressed once more. The name stays in its field, also after a look at the home screen, and the
      friend sees it in the lobby.
- [ ] Names show in the host's roster and on every client; leaving removes them everywhere.
- [ ] A ninth phone is refused with ROOM IS FULL.
- [ ] A friend comes in during a match (not Search and Destroy): the host taps MENU, SHOW JOIN
      CODE, the friend scans it, DONE brings up the sync code, the friend scans that and is in
      the match at once: a team, a base ring, and shots that count both ways.
- [ ] With the join code on the screen the host's phone changes to another Wi-Fi: within a few
      seconds the code is another one, and a friend on that Wi-Fi gets in.
- [ ] Close the game on one phone in a match and join again with the same name: the same
      team, and only one of you on the scoreboard.
- [ ] In Search and Destroy a late phone is refused with MATCH IN PROGRESS.

## Shared origin
- [ ] SHOW SYNC CODE shows a white screen with a square 5 cm wide (measure it).
- [ ] A client locks within 3 s at 20 to 45 cm, in normal room light, on Android and iPhone.
      The log says how: `[ROOMFIRE] Sync code: own sight, from 0.31 m`, or the phone's image
      tracking. "Upside down" there is a phone whose camera is mounted the other way.
- [ ] The same with the host's phone the other way up, and with the guest's.
- [ ] It says "There it is" once the code is in sight, and what else to try after 8 s without.
- [ ] The host lays the phone on a table while it shows the sync code: within 2 s both phones
      say that it has lost the room and how to hold it, and nobody locks. Held up again,
      the next one locks in the right place. The same when the host turns the phone round to a
      friend, so that its camera sees only the host.
- [ ] In the lobby, with a friend already locked, the host's phone lies face up on a table for
      half a minute and is then held up in another corner of the room with the sync code on it:
      after a few seconds at most it can be scanned again. If it says that everyone scans once
      more, the friend's phone has gone to the scan by itself.
- [ ] After lock, stand side by side: the other player's capsule sits on their body (within 10 cm).
- [ ] Host walks 3 m away and shows the marker again: a late joiner lines up with the others.
- [ ] SCAN SYNC CODE AGAIN fixes a client that drifted.
- [ ] The host turns to each friend in turn and tilts the phone far back, but does not lay it
      down: everyone who scans it then still lines up with the others (within 10 cm).

## Bases
- [ ] After the sync code the host's button says PLACE THE BASES. A circle lies on the floor where the camera points: blue for the host's team, yellow for the other, pale in Gun Game.
- [ ] Pointed at a wall, a table or over 8 m away, or under 2.5 m from the first base, PUT IT HERE is off and says why.
- [ ] Back after the first base takes it up again; back once more leads to the lobby.
- [ ] In the match both circles lie on the floor at the same spots on every phone (within 10 cm), and stay there in the next match.
- [ ] MOVE BASES in the lobby places them again.

## Match
- [ ] START needs the marker shown, the bases placed and at least two players.
- [ ] Hold the phones side by side: 3, 2, 1, GO appears and sounds together on
      all of them, and FIRE does nothing before GO.
- [ ] Shots on a player at 3 m register; shots 1 m to the side never do.
- [ ] Hit marker on every confirmed hit; red marker on the kill.
- [ ] Hit confirm comes as marker, sound and (where due) haptic together: ink X and a tick on a hit, a growing red X with a bar under it and a falling two-note cue on an elimination, a hollow X and a dull knock when the target is under spawn protection. With an automatic held on a target, each hit pops the marker again (separate hits, not one steady X); the phone pulses on hits only with a semi-automatic or pump weapon and on every elimination.
- [ ] With all phones in one room, the confirm cues stay quieter than the guns and players can tell their own cue from the next phone's.
- [ ] Kill feed shows killer, weapon, victim; scores and timer match on every phone.
- [ ] A flag, a zone, a tag, the bomb and the end of a round sound on every phone: rising for the side it is good for, falling and
      lower for the other, and the two do not clash side by side.
- [ ] Gun Game: each kill moves you to the next weapon on your phone.
- [ ] Held trigger on the Halden PDW-4 and the Morrow WX-29: every shot of a full magazine counts on the host (ammo on the HUD never jumps back, no missing hit markers), also with a busy Wi-Fi.
- [ ] LAN hit latency under 80 ms, fire to hit marker. After a match, hold four fingers on the results for 1.5 s on a
      phone that did not host: "hits confirmed 42, half within 31 ms, all within 58 ms" (the picture adds a frame or two).

## Objective modes
- [ ] Domination: three flags with A, B and C, a ring round each, on the line between bases; the cloth takes the owner's colour; standing alone in one fills it in 5 s; both teams inside freezes it.
- [ ] CTF: walking into the enemy flag ring picks it up; carrying it home with yours at home scores; a dropped flag returns after 15 s or on touch by its team. The flag is seen on its carrier's back on every phone but theirs, and leaning where it was dropped.
- [ ] Kill Confirmed: a pair of dog tags turns in the air where a player fell; the other team picking it up scores, your team denies it.
- [ ] S&D: HOLD TO PLANT shows only for attackers inside A or B; 4 s plants; defenders defuse in 6 s; the clock switches to the fuse; dead players watch until the round ends. The charge is on the floor from the plant on, blinks and beeps faster, and blows up or goes dark when defused, on every phone at the same moment.
- [ ] S&D, between rounds: everybody is told to walk back to their own ring, and the ring is thicker. The next round
  counts 3, 2, 1 once all stand in theirs (after 15 s at the latest). A and B are now near the other ring, whose
  team defends.
- [ ] The status line under the scores matches what is on the floor on every phone.

## Death and respawn
- [ ] On death the screen goes grey, ELIMINATED BY shows name, weapon, distance.
- [ ] The weapon sinks out of view; the crosshair, FIRE, AIM, RELOAD and the health plate are gone until you are back.
- [ ] Kill-cam, 3 s: a white band shows where the player who got you walked in their last 3 s, on the floor where they really walked (within 20 cm), with a ring where they stood and a line there from your phone. Easy to see in a bright room.
- [ ] Taken out by a turret: the line leads to the turret, and the card says SENTRY.
- [ ] S&D, out for the round: a ring stands round a living teammate's feet and a line shows where they aim; the card has their name, health and weapon. NEXT goes on to the next one; when they go down it moves on by itself.
- [ ] Your base ring is drawn thicker; standing inside it for 3 s respawns you.
- [ ] SPAWN PROTECTION shows for 3 s after respawn; you cannot be damaged during it.
- [ ] Colour returns as soon as you respawn.

## End
- [ ] The match ends at the score limit or the timer; every phone shows VICTORY / DEFEAT / DRAW.
- [ ] Scoreboard is sorted by score with your row marked; MVP is named.
- [ ] Host BACK TO ROOM returns to the lobby; a new match starts for everyone.
- [ ] The host leaves in the middle of a match: every other phone shows the results with
      the score as it stood and says who closed the room; WATCH RECAP plays, DONE leads
      out. The same when the host leaves from the results.
- [ ] Everyone of one team leaves: the match ends with the score as it stands.
- [ ] The host leaves in the middle of Search and Destroy and opens a new room: friends
      get into it.

## A phone that goes quiet
- [ ] The host locks their phone for 5 s in a match: the others read NO CONNECTION TO
      THE HOST under the score within 2 s, and play goes on when it is unlocked.
- [ ] A client locks their phone for 10 s in a match and unlocks it: within a second
      its shots count again and the others see it where it stands.
- [ ] After such a lock the arrow over that player's head is on them again within a few
      seconds of looking around, on every phone. Meanwhile their own phone says LOST THE
      ROOM and does not shoot, and they have no arrow.
- [ ] The same with an iPhone after a call of a minute, during which the player walks to the
      other side of the room: it says LOST THE ROOM, finds it when it is pointed at something
      it saw before, and the arrows are on the players again.
- [ ] The host's phone stays lost: MENU, SHOW SYNC CODE. Within 5 s of seeing the room it says
      that everyone has to scan again, the friends' phones say SYNC LOST, and after each has
      scanned all of them line up (within 10 cm).
- [ ] Cover the camera for 3 s: the same. Turn round fast: neither of it.
- [ ] First room on a freshly installed iPhone: the question about the local network comes
      with the sync code, before anyone scans. A friend can join after Allow.
- [ ] A client that stays lost: MENU, SCAN SYNC CODE AGAIN brings it back, on an iPhone
      and on an Android phone.
- [ ] After a 10-minute match with a lot of walking the arrows are still on the players.
- [ ] Longer than about 30 s: that phone shows its results and says that the connection
      is gone, no hang.

## Performance
- [ ] 8 players, 10-minute TDM: ≥ 30 fps on every phone (target 60), no thermal throttling.
- [ ] Death greyscale costs no more than 2 ms on iPhone 12 / Pixel 6.
