# Weapon art references

ROOMFIRE weapons are modelled 1:1 from real firearm types with no manufacturer names, markings or
logos (DECISIONS.md #41). All geometry is our own, built by the scripts in `tools/art/`.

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
