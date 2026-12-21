# CorvinAR7 reference pack: credits

Real type: M4A1-pattern 5.56 mm carbine in its common free-float form: flat-top upper, 10 in free-float
handguard with a full-length top rail, folding sights, 14.5 in barrel with the launcher groove, A2-pattern
flash hider, six-position stock, 30-round box magazine. Modelled 1:1 with no maker names, logos or maker markings (DECISIONS.md #41).
Maker markings visible on the sources are blurred in the committed crops; source titles and URLs are
quoted only so the files can be found and credited.

| File | Shows | Source | Author | Licence |
|---|---|---|---|---|
| `side_right_peo_ras.jpg` | right side, full carbine with fixed front sight base, quad rail and collapsible stock, on a white studio background (primary reference; the receivers, grip, trigger guard, magazine, barrel and flash hider of the side mask and every photo dimension come from it); 3840 px thumbnail resized to 2048 px wide; a small maker stamp on the upper receiver blurred | https://commons.wikimedia.org/wiki/File:PEO_M4_Carbine_RAS.jpg | PEO Soldier, U.S. Army (photo courtesy of PEO Soldier) | Public domain (PD-USGov-Military-Army) |
| `side_right_rectified_0p5mm.jpg` | the same photo levelled and perspective-rectified into the pack frame: measure on it directly; yaw-perspective rectified (tools in the scratchpad), frame grid y -340..540 mm, z 80..-200 mm, 0.5 mm/px; the same maker stamp blurred | https://commons.wikimedia.org/wiki/File:PEO_M4_Carbine_RAS.jpg | PEO Soldier, U.S. Army (photo courtesy of PEO Soldier) | Public domain (PD-USGov-Military-Army) |
| `left_receiver_closeup.jpg` | left side of the receivers as seen in first person: selector at SEMI (lever down), bolt catch, magazine catch arm, charging handle latch, folded rear sight; crop x 520..1500, y 60..780 of the 1920 px thumbnail; manufacturer markings blurred | https://commons.wikimedia.org/wiki/File:Colt_m4_carbin,Used_by_Taiwan_Taipei_City_swat_team,left_side.jpg | TWJunDa2002 | CC BY-SA 4.0 (https://creativecommons.org/licenses/by-sa/4.0) |
| `right_port_open_closeup.jpg` | right side with the dust cover open and hanging under the port, bolt carrier visible, forward assist, brass deflector, castle nut; crop x 900..2400, y 80..1080 of the 3840 px thumbnail; a maker stamp on the upper receiver blurred | https://commons.wikimedia.org/wiki/File:Coltm4a1.jpeg | Jackolmos | CC BY-SA 3.0 (https://creativecommons.org/licenses/by-sa/3.0) |
| `parts_field_strip.jpg` | field-stripped parts: charging handle, bolt carrier group, buffer and spring, receivers, magazines; 1920 px thumbnail, unchanged except a blurred marking on the lower receiver | https://commons.wikimedia.org/wiki/File:AR-15_disassembled_noBG.jpg | BigBattles (photo); Auge=mit (composition, cut-out, retouching) | CC BY-SA 4.0 (https://creativecommons.org/licenses/by-sa/4.0) |
| `manual_fm3-22-9_fig2-3.jpg` | manual figure 2-3: carbine and adapter rail sections (parts view from the Army field manual); figure 2-3 cropped from a 200 dpi render of the manual page | https://commons.wikimedia.org/wiki/File:FM_3-22.9_Rifle_Marksmanship_M16-_(and)_M4-Series_Weapons_August_2008.pdf | Headquarters, Department of the Army | Public domain (PD-USGov-Military-Army; distribution statement A (approved for public release)) |
| `accessory_slot_drawing.jpg` | dimensioned drawing of the free-float handguard's accessory slot (32 x 7 mm at 40 mm pitch); original, unchanged | https://commons.wikimedia.org/wiki/File:M-LOK_dimensions.jpg | Francis Flinch | CC BY-SA 4.0 (https://creativecommons.org/licenses/by-sa/4.0) |

Derived files (our own work from the sources above): `silhouette_side.png` and `silhouette_side_parts.png`
(composed in the pack frame at 0.25 mm per pixel: about 76% of the area traced from the rectified
`side_right_peo_ras.jpg`, the stock from the registered `m4a1_right_peo_soldier.jpg`, handguard, sights,
exposed buffer tube and rail slots constructed from the dimensions), `side_right_rectified_0p5mm.jpg`,
`silhouette_top.png` and `silhouette_front.png` (constructed from the side silhouette and the widths in
`dimensions.json`; no orthographic top or front photo was available), `dimensions.json`, `finishes.json`,
`parts.json`.

Also used:

- M4 PEO Soldier.jpg: https://commons.wikimedia.org/wiki/File:M4_PEO_Soldier.jpg, PEO Soldier, U.S. Army, Public domain (PD-USGov-Military-Army) (already committed as `docs/art/reference/m4a1_right_peo_soldier.jpg`). Used for: 6-position stock silhouette (registered by ECC on the receivers).
- PEO M16A4 Rifle.jpg: https://commons.wikimedia.org/wiki/File:PEO_M16A4_Rifle.jpg, PEO Soldier, U.S. Army (photo courtesy of PEO Soldier), Public domain (PD-USGov-Military-Army) (not committed, re-fetch with `fetch_refs.py`). Used for: cross-check only: same studio, fixed-stock rifle measured against its published overall length.

Images were resized (long edge at most 2048 px), cropped, rectified or had maker markings blurred, and
were re-encoded as JPEG (quality 88); nothing else was changed. CC BY-SA images stay under CC BY-SA.
