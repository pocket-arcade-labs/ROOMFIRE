# Weapon art references

ROOMFIRE weapons are modelled 1:1 from real firearm types with no manufacturer names, markings or
logos (DECISIONS.md #41). The Corvin's geometry is our own, built by the scripts in `tools/art/`; the
other five are converted from image-to-3D meshes (`MODEL_SOURCES.md`).

## Corvin LQ-37 (M4A1 carbine pattern)

| File | Shows | Source | Licence |
|---|---|---|---|
| `m4a1_right_peo_soldier.jpg` | M4A1, right side (primary reference: side silhouettes are traced from it) | https://commons.wikimedia.org/wiki/File:M4_PEO_Soldier.jpg | Public domain (PD-USGov-Military-Army). Photo courtesy of PEO Soldier, U.S. Army |

Scale 1.264 px/mm, from the MIL-STD-1913 rail slot pitch (10.0 mm = 12.64 px). Cross-checks: overall
length 775 mm (stock position 2 of 4: 756 mm closed + 27 mm), rail top 31.6 mm over the bore
(published flat-top measurements 31.2 to 31.7 mm), front sight post 64.9 mm over the bore
(published sight line 2.6 in = 66 mm).

Published dimensions used for what a side photo cannot show:

| Value | Source |
|---|---|
| Overall length 29.75 in closed, 33.0 in open; barrel 14.5 in | FM 3-22.9 (2008) table 2-1; TC 3-22.9 (2016) table 2-1 |
| Rail slot width 0.206 in, pitch 0.394 in, depth 0.118 in, top width 0.835 in | MIL-STD-1913 |
| Buffer tube 1.148 in OD (mil-spec carbine receiver extension) | Manufacturer specifications |
| A2 flash hider 1.75 in long, 0.86 in diameter, bottom closed | Manufacturer specifications |
| USGI 30-round magazine 7.125 in tall, 2.5 in deep, 0.882 in wide, two side ribs | Published specifications; rib positions from https://commons.wikimedia.org/wiki/File:M1-M14-M16-magazines.JPG (CC BY-SA 3.0, M62), used as a measurement reference only |
| Takedown and pivot pins 0.250 in | Manufacturer specifications |

Widths (x) that no source gives are estimates and are marked as such in
`tools/art/blender/build_corvin_ar7.py`.

AI-generated orthographic views (Higgsfield) were used only to check the left side and top, which
the photo does not show; they are not traced and not committed.

## CorvinAR7 reference pack (art pipeline v2)

`CorvinAR7/` is the v2 reference pack for this carbine: seven reference images (three public domain:
two from a PEO Soldier studio photo and one figure from FM 3-22.9; four CC BY-SA crops and drawings),
the side silhouette rectified and scaled to 0.25 mm per pixel with constructed top and front views,
and `dimensions.json`, `finishes.json`, `parts.json` and `sources.json`. Every file is credited in
`CorvinAR7/CREDITS.md`; `python3 -I docs/art/reference/fetch_refs.py CorvinAR7 <out dir>` downloads
the sources again. Where the pack and the 1024 px trace above differ, the pack wins: it measures on a
perspective-rectified 3840 px photo, and the differences are listed under `discrepancies` in
`CorvinAR7/dimensions.json`.

## WaspVK9 reference pack (M9 pistol pattern, art pipeline v2)

`WaspVK9/` is the v2 reference pack for the sidearm: six reference images (four public domain U.S.
government photos and figures, two CC BY-SA), the side silhouette traced from a DoD studio photo and
scaled to 0.2 mm per pixel by the published overall length (217 mm), a top silhouette traced from a
museum photo with the grip constructed, a constructed front silhouette, and `dimensions.json`,
`finishes.json`, `parts.json` and `sources.json`. Maker names, serial numbers and the grip medallion
are blurred in the committed images. Every file is credited in `WaspVK9/CREDITS.md`;
`python3 -I docs/art/reference/fetch_refs.py WaspVK9 <out dir>` downloads the sources again.

## HaldenPDW4, Bastion12, TallowDMR and MorrowM60R reference packs (art pipeline v2)

Lighter v2 packs for the other four weapons, in the same layout: `HaldenPDW4/` (MP5A3 pattern),
`Bastion12/` (590A1 pattern), `TallowDMR/` (M14) and `MorrowM60R/` (M60). Each holds three reference
images (public domain, CC BY 2.0 and CC BY-SA 4.0; every file credited in the pack's `CREDITS.md`), a
side silhouette traced from a rectified, scaled photo, constructed top and front silhouettes (no top
or front photographs of these guns were found on Commons: the gate should treat those two as
warnings), and `dimensions.json`, `finishes.json`, `parts.json` and `sources.json`. The shotgun's
model stamp and serial number are blurred in its committed images.
`python3 -I docs/art/reference/fetch_refs.py <Pack> <out dir>` downloads the sources again. Scale
sources and their uncertainty are in each `dimensions.json` (`scale`); open questions are under `gaps`.
