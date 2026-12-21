# MorrowM60R reference pack: credits

Real type: M60 7.62 mm general-purpose machine gun (original pattern): fixed polymer butt with shoulder rest, top-hinged feed cover, folding leaf rear sight on the receiver, ribbed forearm with slotted top shield, barrel-mounted carrying handle, gas cylinder with bipod, tall front sight, slotted flash hider. Modelled 1:1 with no maker names, logos or maker markings (DECISIONS.md #41, #42).

| File | Shows | Source | Author | Licence |
|---|---|---|---|---|
| `m60_left_usaf.jpg` | left side, full gun on white (bipod deployed, handle raised; side mask traced from it after mirroring) | https://commons.wikimedia.org/wiki/File:M60_Medium_Machine_Gun_(7414626098).jpg | U.S. Air Force (via Flickr) | Public domain (PD-USGov-Military-Air Force) |
| `m60_right_quarter_navy.jpg` | right rear three-quarter view on a flight deck: right side of the receiver and forearm, bipod, front sight | https://commons.wikimedia.org/wiki/File:M60_machine_gun.jpg | Sheldon Rowley, U.S. Navy | Public domain (PD-USGov-Military-Navy (navy.mil image 39336)) |
| `m60_rear_sight_cover_closeup_army.jpg` | crop of a front-left view: rear sight leaf raised, feed cover, belt of rounds (cropped to the gun, no face) | https://commons.wikimedia.org/wiki/File:M60_Machine_Gun.jpg | U.S. Army Europe Images (Flickr) | CC BY 2.0 (https://creativecommons.org/licenses/by/2.0) |

Derived files (our own work from the sources above): `silhouette_side.png` (traced from m60_left_usaf.jpg (mirrored to a right-side view)), `silhouette_top.png` and `silhouette_front.png` (constructed), `dimensions.json`, `finishes.json`, `parts.json`.

Also used, not committed (re-fetch with `fetch_refs.py`):

- TM-9-1005-224-10.pdf (operator's manual, machine gun 7.62 mm M60): https://commons.wikimedia.org/wiki/File:TM-9-1005-224-10.pdf, U.S. Department of the Army, Public domain. Used for: equipment data (overall length 43.5 in, weight 23 lb: PDF page 23); component nomenclature and the oblique component figures (PDF pages 16..21, same URL pattern with the page number changed).

Images were resized (long edge at most 2048 px) or cropped and re-encoded as JPEG; nothing else was changed. CC BY-SA images stay under CC BY-SA.
