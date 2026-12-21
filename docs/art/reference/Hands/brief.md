# Hands v2 brief: glove and sleeve

Status: proposal for the Phase B hands rebuild (TASK B0). The colour choice is the owner's call: the finish table
(`tools/art/texture/finishes.json`) keeps charcoal as the default and lists coyote as a variant. This brief recommends
coyote and gives the evidence. The targets are in `materials.json`, the references in this folder (credited in
`CREDITS.md`, re-downloadable with `fetch_refs.py Hands`). The glove and sleeve are generic types: no maker names,
logos or marks.

Current asset: `tools/art/blender/build_hands.py` → `Assets/Roomfire/Art/Hands/` (DECISIONS 86 to 90): an SDF glove
wrapped by a quad cage, 3946 triangles a hand (7892 for both, budget 8000), 2K maps, an 18-bone chain a side, poses
from `HandPoses.json`.

## 1. What reads as low quality today

Sources: the turntables in `docs/art/turntables/hands_*.jpg`; 38 Phase A round-2 frames (2340x1080, iOS light estimate
over the reference room); the maps and `HandPoses.json` at HEAD; the colour-test renders (section 3). Screen scale:
30 degree vertical FOV over 1080 px gives 5.8 px/mm at 0.35 m (a hand on a grip) and 8.1 px/mm at 0.25 m (the sleeve
in a lower corner).

Value and material (the biggest problem):

1. **The glove has the weapons' albedo.** Its median albedo luminance is 0.038 (L* 23). Hard-coat anodising is 0.045
   and the polymers 0.026 to 0.027. In the room the hands' median L* is 9.1 and the weapons' is 6.9 (38 frames), so the
   hands and the weapon merge into one dark cut-out about 39 L* under the room. A gloved hand on a black receiver reads
   as a mitten.
2. **The micro-detail is lost at that albedo.** The glove normal map has a median tilt of 6.4 degrees and a
   high-frequency median of 3.2 degrees, enough to read on a mid-value fabric, but it is invisible at L* 9 on screen.
3. **The glove finishes sit too close together.** Fabric, leather, guard, pad, patch, cuff, strap and tab span only
   0.15 to 0.26 in sRGB value, so the panel construction does not read even in the turntables.
4. **The thread is 1.9 times the fabric's luminance** (0.069 against 0.037 linear). In charcoal it barely shows. In any
   lighter colour it turns into cartoon dashed lines (seen on the coyote recolour's cuff).
5. **The sleeve is a smooth green pipe.** Its smoothness is a constant 0.20 (p5 to p95 is 0.192 to 0.208). Its normal
   map's median tilt is 1.9 degrees, with 54 percent of texels under 2 degrees and a high-frequency median of 0.9
   degrees. It has no folds and no ripstop grid that reads.

Silhouette and geometry:

6. **Faceted outlines.** Finger rings have 12 sides: 0.34 mm sagitta, about 2 px at 0.35 m. The sleeve ring has 24
   sides: 0.39 mm, about 3 px at 0.25 m. The fingertip caps are visibly polygonal (`hands_palm.jpg`, `hands_pistol.jpg`
   and the coyote Bastion12 frame).
7. **Sausage fingers.** The fingers are near-uniform tubes. The knuckle peaks, the waist between the joints and the
   flattened palmar pads exist in the SDF but are lost at the cage's 12 sides. On the grip (WaspVK9, HaldenPDW4) the
   four fingers merge into one slab, with no gaps and no stepped fingertips.
8. **The knuckle guard is a strip of four pillows**, 2.6 mm proud over a 64x19 mm footprint with 0.9 mm grooves. Real
   moulded guards (`knuckle_guard_sleeve_cuff_reload.jpg`) stand 4 to 6 mm proud. They are articulated into segments
   with deep flex gaps and a stitched flange, and their light-catching crowns are what sells the glove at arm's length.
9. **The finger-back pads read as stickers.** They are about 1.1 mm proud with crisp outlines and no flex ribs.
10. **The back of the hand is empty except for two straight parallel seams** (x = -21 and 17 mm), which read as lane
    markings. Real gloves curve their seams around the guard and the thumb and leave the back as one stretch panel
    (`glove_coyote_grip_and_magazine.jpg`).
11. **The cuff reads as a bracelet.** It is a straight neoprene tube about 50 mm long that flares to 39x27 mm, with a
    flat strap and a slab tab. It adds a hard ring between the glove and the sleeve.
12. **The sleeve ends in a hard cylindrical rim**, with no hem band, no cuff tab and no gathering where a cinched cuff
    meets the glove. The Phase A R2a fix covered only the cut end.
13. **Shading and shape faults.** The fist is boxy (`hands_fist.jpg`). There is a black triangle inside the pistol
    grip (`hands_pistol.jpg`). Shading tears at the finger webs and the thumb crotch (`hands_palm.jpg`). The thumb root
    reads as a separate tube.
14. **CG cleanliness.** Wear and grime are noise thresholds with no cause: no polish where the grip sits, no pilling on
    the knuckle line, no lint in the hook-and-loop, no darkening in the creases, no loose thread ends.

Poses (`HandPoses.json` at HEAD; the R3b hands work in progress may already move some of these):

15. **Wrists at the solver's limits.** Every support hand has a wrist flex of 65 to 75 degrees (limit 75). The firing
    hand sits at flex -75 / deviation -30, both limits, on Bastion12 and TallowDMR (-60 on CorvinAR7). That reads as a
    broken wrist. Real firing grips are near neutral (`pistol_two_hand_grip_side.jpg`,
    `glove_coyote_grip_and_magazine.jpg`).
16. **Floating contacts.** The support palm is 4.4 mm off the WaspVK9 frame, and the magazine palm gaps are 4.1 to
    4.9 mm (CorvinAR7, Bastion12, HaldenPDW4). At 5.8 px/mm that is a 25 px gap. In CorvinAR7's reload at t = 0.75
    the left hand claws in mid-air.

Scale is right: palm 86 mm at the knuckles, middle finger 79 mm from the crease, wrist 66x43 mm, which is an adult
male hand plus a 1.5 to 2 mm glove. The "too big" impression in the WaspVK9 frames comes from perspective at 0.3 m plus
the mitten silhouette, not from the dimensions. Do not shrink the hands.

## 2. The glove

Type: a short-cuff shooting glove. Synthetic suede-finish leather on the palm and finger fronts with a printed grip
pattern, a stretch softshell back, a moulded knuckle guard, padded finger backs, and a neoprene cuff with a
hook-and-loop strap. References: `glove_coyote_grip_and_magazine.jpg` (panels, print, seams, fourchettes, tip wrap),
`knuckle_guard_sleeve_cuff_reload.jpg` (guard articulation, cuff and strap), `support_hand_on_handguard.jpg`
(finger-back pads on a support hand), `glove_cuff_under_sleeve_strap.jpg` (leather wrapping from the palm onto the
back, cuff under a sleeve strap).

Panels (finish names as in `materials.json` / `finishes.json`):

| Panel | Finish | Construction | Relief and size |
|---|---|---|---|
| Palm, finger fronts, thumb front, index side | `glove_synthleather` + `glove_grip_print` | One palm piece with a set-in thumb. The leather wraps over each fingertip and ends in a curved seam 3 to 5 mm behind the nail line on the back | Leather 1 mm; print cells about 2 mm pitch (estimated from the photo), 0.05 mm high, 30 to 40 percent coverage; no print on the tip wraps or the fourchettes |
| Palm reinforcements | `glove_synthleather` (polished) | Saddle patch over the thumb web and the index base, heel patch at the hypothenar | 0.8 mm proud, edges turned and stitched |
| Back of the hand | `glove_stretch` | One stretch panel from the cuff seam to the finger bases. Seams curve round the guard and into the thumb, never straight parallel lines | Fabric 0.8 to 1 mm; tension lines along the metacarpals when the hand is open; 2 to 3 transverse gathers over each knuckle when it closes |
| Fourchettes (finger sides) | `glove_stretch` | 6 to 8 mm side gussets seamed to the palm and to the back | Seam ridges 0.5 to 0.8 mm with a 0.4 to 0.6 mm pinch |
| Knuckle guard | `glove_tpr` | Moulded shell: 4 segments over the MCP joints plus a bridge over the metacarpals. 1.5 to 2 mm flex gaps between segments, a 2 to 3 mm stitched flange, 2 or 3 vent slots | 4 to 6 mm proud at the crowns, about 70x28 mm overall, rounded crowns that catch light |
| Finger-back pads | `glove_pad` | Over the proximal phalanges, with 3 or 4 accordion flex ribs (2 to 3 mm pitch) at each PIP joint | 1.5 to 2.5 mm proud, soft edges (not stickers) |
| Thumb back | `glove_stretch` | Continuation of the back panel, seamed to the set-in thumb | |
| Cuff | `glove_neoprene` | Short cuff ending 30 to 40 mm past the wrist crease, a slight taper (not a flare), with an open slit on the ulnar side under the strap | 2.5 to 3 mm thick, rounded edge |
| Strap | `glove_hookloop` | 25 mm wide, wraps about three quarters round the cuff | 1.5 mm, fuzzy face, lint |
| Pull tab | `glove_tpr` | Ridged rubber tab at the strap end, about 15x20 mm | 3 mm thick, 3 or 4 grip ridges |
| Seams | `stitch_thread` | Double-needle (two rows 3 mm apart) on the guard flange, cuff and strap; single-needle on the fingers; stitch length 3.0 to 3.5 mm | Thread 0.3 mm in the normal map; colour tone on tone (about +6 L*) |

Folds and wear (placed by hand per region, not by noise thresholds):

- Folds: palm creases along the palmar lines and two flexion creases a finger joint, gathers over the knuckles in the
  grip poses, tension lines on the support hand's extended fingers.
- Polish (rougher becomes smoother by 0.1 to 0.2, and darker): palm heel, thumb web, the index pad, fingertips.
- Abrasion (paler, pilled): the knuckle line, finger backs, guard crowns.
- Grime: in creases, along seams, between the guard segments, at the cuff edge.

Geometry rules for the rebuild:

- The finger cross-section is a rounded rectangle, flatter on the palm side (about 0.86 depth to width, as the SDF
  already has), with knuckle peaks and a waist between the joints in the cage.
- Fingertips are rounded wraps with a seam, not caps.
- Gun-hand fingers keep visible gaps and a stepped tip line on the grip (`pistol_two_hand_grip_side.jpg`).
- The thumb blends into the thenar mass instead of starting as a tube.

## 3. Colour: coyote glove, dark-earth rubber, ranger-green sleeve

Recommendation: a coyote/tan glove (stretch target linear [0.200, 0.140, 0.080], L* 45, chroma 17), dark-earth guard
and tab (L* 32), and the ranger-green sleeve from the finish table (L* 33). All values are in `materials.json`.

Evidence. We recoloured the current BaseColor per class and rendered WaspVK9 at hip and Bastion12 in a reload at
t = 0.35 with `fp_preview.py` (iOS light estimate, 3579 K, reference room). Values are the in-room median L*:

| Variant | Hands minus weapon, WaspVK9 | Hands minus weapon, Bastion12 | What it looks like |
|---|---|---|---|
| Current | 3.1 | 4.5 | Hands and weapon merge |
| Finish-table charcoal | 5.1 | 5.8 | Still one dark mass |
| Finish-table coyote | 12.9 | 10.0 | Hands clearly separate from the black receiver and slide |
| Coyote (Lab 50/4/18) | 14.4 | 9.3 | Same |
| Wolf grey (Lab 48/0/-1) | 12.8 | 8.6 | Separates, but reads as dead grey under the warm light |
| Ranger-green glove | 8.5 | 7.2 | Merges into the sleeve |

The in-room ΔE between glove and weapon is 4.4 to 6.1 today, 6.7 to 8.6 for charcoal and 15.9 to 19.9 for coyote.
At the albedo targets, coyote stretch sits 20 L* and 17.6 C* away from hard-coat anodising; charcoal sits 3.6 L* and
0.7 C* away. In the reference photo the coyote glove sits 30 to 36 L* above the black receiver in the same sunlit
frame (camera contrast included).

The renders are in the session scratchpad (`overhaul/phaseB/hands_ref/colortest/`), not committed.

Inside the hand, at the targets:

| Pair | Contrast |
|---|---|
| Guard against the back | 13.5 L* darker |
| Leather against the back | 2.6 L* lighter, and 0.2 smoother |
| Pads against the back | 3.3 L* lighter |
| Cuff against the back | 4.9 L* darker |
| Thread against the back | 6.2 L* lighter |
| Sleeve against the cuff | 7.9 L* darker and 42 degrees of hue apart |

The lighter glove also exposes geometry that charcoal hid: faceted tips, mitten fingers and dashed-line stitches. That
is useful, but it means colour and geometry have to ship together.

Charcoal stays available as the fallback (the finish-table defaults, copied in `materials.json`). If the owner keeps
charcoal, the separation has to come from the weapons getting lighter, which their finish targets do not allow.

## 4. The sleeve

Type: a combat-shirt forearm sleeve in nylon-cotton ripstop (`sleeve_ripstop`, ranger green), ending at the wrist
over the glove cuff. References: `combat_shirt_sleeve_cuff_tab.jpg` (cuff tab, hem, seams),
`knuckle_guard_sleeve_cuff_reload.jpg` (sleeve cinched over the glove cuff, elbow folds),
`glove_cuff_under_sleeve_strap.jpg` (glove cuff tucked under a strapped sleeve), and
`pistol_two_hand_grip_from_behind.jpg` / `magazine_insert_bare_hand.jpg` (cuffs bunching at the wrist).

- **Hem:** a 15 to 20 mm turned cuff band, double-stitched, with a soft rolled edge 3 to 4 mm thick, not a cut
  cylinder. It overlaps the glove cuff by 10 to 20 mm. A shadow rim under the hem separates the two.
- **Cuff tab:** a hook-and-loop tab 25 mm wide and 50 to 60 mm long (`sleeve_hookloop`) on the outer (ulnar) side,
  sewn at one end. It cinches the cuff, so 2 to 4 radial pleats run from the tab round the wrist.
- **Folds:** 3 to 5 irregular stacked compression folds 40 to 120 mm above the hem, 3 to 6 mm deep, plus one long
  diagonal tension fold toward the elbow on the support arm. The folds must break the silhouette by 2 to 4 mm, not
  live only in the normal map. Their placement is authored and differs per side.
- **Seams:** a felled seam on the underside (two rows 6 mm apart, `sleeve_thread`) and the cuff-band seam.
- **Surface:** a 5 to 6 mm ripstop grid (0.4 to 0.6 mm threads, 0.03 mm high, slightly smoother and lighter, in the
  normal and roughness maps only), the `stretch_poplin` weave, and fade on the fold crowns and the forearm top.
- **Measurable fixes:**
  - Roughness p5 to p95 spread of at least 0.08 (today 0.016).
  - Normal median tilt in 1.5 to 4 degrees with fewer than 25 percent of texels under 2 degrees (today 54 percent).

## 5. Triangle budget (DECISIONS 86 and 90: 8000 for both hands)

The budget stays 8000 for both, which is 4000 a hand with the left mirrored, as now. The allocation moves triangles
from even rings into silhouettes:

| Part | Triangles a hand | Notes |
|---|---|---|
| Four fingers | 1344 | 16 sides by about 10.5 segments each (knuckle peak, waist, two at the PIP, two at the DIP, a 2-ring tip wrap); 0.19 mm sagitta, 1.1 px at 0.35 m (today 12 sides, 0.34 mm, 2 px) |
| Thumb | 336 | Same section, blended into the thenar mass |
| Palm and back | 960 | 40 around by 12 along; extra loops on the knuckle line and the thumb web |
| Knuckle guard | 220 | Separate raised shell, 4 segments plus the bridge, gaps cut through |
| Cuff, strap, tab | 480 | Tapered cuff, strap as its own layer, ridged tab |
| Sleeve | 640 | 32 sides by 8 rings plus the hem roll and tab; 0.22 mm sagitta, about 1.8 px at 0.25 m (today 24 sides, 0.39 mm, 3 px); the modelled folds break the outline so the facets do not read as a polygon |
| **Total** | **3980** | **7960 for both, 40 spare** |

The acceptance criterion: no silhouette facet over 1.2 px in the reference frames (WaspVK9 hip, Bastion12 reload, a
CorvinAR7 support-hand frame), checked on the renders.

Honest note: a sleeve at 1 px or less at 0.25 m needs 44 sides. If the fold-broken 32-sided sleeve still reads faceted
in review, the fix is a DECISIONS amendment to about 10,000 for both hands (5000 a hand: sleeve 44 sides, 20-sided
fingertips, a denser guard). That is a proposal for the owner, not something this brief decides.

## 6. Textures and memory

- Keep 2K BaseColor, Normal and MetallicSmoothness, shared by both hands (mirrored UVs).
- Texel density: glove 61 px/cm (about 1:1 with the 58 px/cm a hand at 0.35 m gets on screen), sleeve 31 px/cm.
  At those densities:
  - grip-print cell: 12 texels;
  - stitch: 20 texels;
  - ripstop square: 17 texels, with the thread at 1.5.
  All three resolve. Nothing needs 4K.
- Memory at ASTC 6x6 with mips is about 7.5 MB for the three maps. With the normal at ASTC 4x4 (critique G21) it is
  about 10.6 MB. The normal map carries the grip print, stitches and ripstop, so 4x4 for the normal is recommended.
- Specular aliasing on the polished palm and guard crowns needs the geometric specular AA from critique G24.

## 7. Poses to fix with the rebuild

Reference images per pose:

| Pose | Reference |
|---|---|
| Pistol grip | `pistol_two_hand_grip_side.jpg`, `pistol_two_hand_grip_from_behind.jpg` |
| Carbine grip | `glove_coyote_grip_and_magazine.jpg` |
| Support hand on the handguard (over the top, thumb forward, the C-clamp family) | `support_hand_on_handguard.jpg` |
| Magazine handling | `glove_coyote_grip_and_magazine.jpg`, `magazine_insert_bare_hand.jpg`, `knuckle_guard_sleeve_cuff_reload.jpg` |

Targets:

- **Firing-hand wrist:** within ±25 degrees of flex and ±15 of deviation. Today Bastion12 and TallowDMR are at -75 /
  -30, CorvinAR7 at -60. Move the forearm, not the wrist.
- **Support-hand wrist:** flex of 40 degrees or less. Today it is 65 to 75 on every weapon.
- **Contact gaps:** palm-to-part gaps of 1.5 mm or less on the grip, handguard and magazine (today 4.1 to 4.9 mm on
  the magazine, 4.4 mm on the WaspVK9 support hand).
- **CorvinAR7 reload at t = 0.75:** a hand going to or coming from a part, not a claw in mid-air.
- **Finger spacing:** on a grip, 1 to 3 mm gaps between the fingers and the tips stepped, not a slab.

## 8. Acceptance checks for the rebuilt hands

| Check | Target |
|---|---|
| In-room hands median L* minus the weapon's (`fp_preview.py --stats`) | 9 or more in the reference frames (today 3.1 to 4.5) |
| Guard against the stretch back (albedo) | 8 L* or more |
| Sleeve against the glove | 40 degrees of hue or more |
| Thread against its panel | 3 to 8 L* |
| Roughness spread inside each fabric finish | 0.08 or more |
| Silhouette facets in the reference frames | 1.2 px or less |
| Triangles | 8000 or fewer for both (unless amended) |
| Review | Rendered, looked at, critiqued and iterated against the references in this folder before it is called done; one render per acceptance frame, kept with its stats JSON |

## 9. Honest limits

- The in-house method (SDF high poly, a hand-laid cage, composed textures) reaches good top-tier-mobile hard surfaces.
  For organic cloth it reaches "good, not great". Generated folds tend to look regular, so fold placement has to be
  authored per region and per side.
- There is no cloth simulation. The folds are skinned, so they stretch at extreme wrist angles. The pose fixes in
  section 7 also protect the folds.
- The colour change is the cheapest and largest single win. The geometry is the expensive part: fingers, guard, cuff
  and sleeve are a rebuild of the cage and of the high-poly fields, not a tweak.
- The reference set has only two close-ups of a modern shooting glove under an allowed licence. Most product photos
  carry maker marks, and the UK MOD sets are OGL, which is not an allowed licence. Dimensions such as the guard height
  and print pitch are therefore estimates from photos (±1 mm and ±0.5 mm). They are marked as estimates in the tables
  and should be judged on the renders.
