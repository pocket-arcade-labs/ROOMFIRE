# Part kit and SDF high poly (art pipeline v2)

The machined, stamped and moulded parts every weapon shares, built from code to real dimensions,
and the signed-distance-field route that turns a part's profiles into a high poly with true
fillets. The v2 weapon builders (plan B2, not written yet) will call these; until then `proof.py`
builds real parts of the first two weapons with them, runs them through the chain and renders them
for review.

Run everything with the headless Blender module (`<blender python> -I ...`). Units are
millimetres while a part is built (one Blender unit = 1 mm: the exact boolean solver and the 0.1 to
0.2 mm voxel grids stay well inside float precision); `core.to_metres()` scales a finished object for
the game's metre frame. No brand names or maker marks anywhere: function markings only.

## Modules

| module | what | local frame |
|---|---|---|
| `core` | 2D outlines (true-arc `fillet_poly`, `rounded` with per-point radii, `chamfer_poly`, `offset_poly`, `rrect`, `stadium`, `arc`, `resample`, `bezier`); solids (`prism`, `box`, `lathe`, `cylinder`, `loft`, `sweep`, `uv_sphere`); exact booleans (`boolean`, `union`, `intersect`, then `tidy` collapses edges under the gate's 0.01 mm weld); `bevel` (convex-only option, weighted normals), `weighted_normals`, `triangulate`; `place` / `frame_matrix`; `health` (the gate's degenerate definition, open and non-manifold edges, slivers), `bbox`, `tri_count` | per builder |
| `fasteners` | `pin` (flush, chamfered, optional punch dimple), `roll_pin` (slotted spring pin), `coiled_pin`, `push_pin` (takedown / pivot head with the detent groove), `detent_nub`, `screw` (cheese, pan, button, flat, socket heads; slot, hex or six-lobe (hexalobular) drive with a drill-point), `rivet` (round, flat, countersunk, pop), `hex_nut`, `pin_set`; `SIZES` holds the M4-pattern and M9-pattern pin and screw sizes | z = outward normal, z = 0 the surface |
| `rails` | `picatinny_section` (MIL-STD-1913: 21.2 apex, 15.6 top, 45 degree upper and lower flanks, 0.8 land), `picatinny` (slots 5.23 wide at 10.0 pitch, any phase, 45 degree end chamfers), `picatinny_slot_cutters`, `slot_centres`; `slot_cutter` / `slot_panel` (free-float accessory slots: 32 x 7, 2.38 corner radius, 40 pitch, 0.5 entry chamfer); `qd_cup` (boss and cutter: 9.65 bore, counterbored cup, entry chamfer) | rail along +y, top at top_z; accessory slots and QD z = outward |
| `turned` | `barrel` (y, r stations, every step chamfered, crown), `crown_profile` (flat, 11 degree, recessed), `profile_chamfer`, `thread_rings`, `castle_nut` (35 OD, 3 notches), `birdcage` (A2 pattern: 5 slots, 6 o'clock closed) | axis +y |
| `sheet` | `bent_shell` (folded section with press-brake bend radii), `rib` (pressed, tapered ends), `groove`, `weld_bead` (ripples, ragged ends), `rivet_row`, `points_along`, `spot_welds` | path points in the part frame, `up` = sheet normal |
| `moulded` | `drafted` (parting-plane outline extruded with draft both ways and a face round), `parting_line` ridge, `ejector_marks`, `gate_vestige`, `texture_panel_outline`, `normal_of` | outline (y, z) on the plane x = mid |
| `patterns` | height functions (numpy, no Blender): `checkering`, `knurl`, `serrations`, `stipple`; `height_image`, `normal_from_height`, `slope_stats`; floaters: `floater_plane`, `floater_cylinder` (normal-only meshes for the bake); `serration_cutters` (geometry serrations: slanted V grooves to subtract) | floater: u = x, v = y, z out of the face |
| `review` | Cycles CPU review scenes: `matcap` (Workbench matcap rebuilt as an emission lookup, `review.MATCAP`), `studio` (finish table albedo / roughness / metallic, soft key, rim, fill, top, AgX), `camera` (ortho or perspective at a target from a direction), `render` | scene in mm |
| `uv` | `layout([(obj, px_per_mm)], size, margin_px=16)`: smart-project each part, scale it to its texel density (hero parts 8 px/mm at 4096, the rest 4), pack every island in one atlas with the margin; reports the density p10/p50/p90, islands and atlas share, and raises when the atlas does not hold them | object frame, mm |
| `proof` | the worked example and regression: real parts of CorvinAR7 and WaspVK9, stats and renders; `chain` runs the v2 chain on the two receiver halves (lows to the allocated budget, UVs, decimated highs, bake scene, FBX and rig) | pack frames |

`hp_sdf.py` (one level up) holds the SDF route:

```python
import hp_sdf as H
body = H.intersect(H.mesh(side_prism), H.mesh(top_prism), fillet=1.0)  # profile body, edges rounded 1.0
body = H.union(body, H.mesh(boss), fillet=2.4)                         # exact 2.4 mm fillet at the join
body = H.subtract(body, H.mesh(port), fillet=0.6)                      # rounded lip on the cut only
body = H.edge_break(body, 0.3)                                         # every convex edge 0.3
obj, info = H.to_mesh(body, "part_high", voxel=0.15)                   # info: seconds, tris, voxel, band
```

Also `profile_body` (exact intersection of side, top and section outlines), `loft_y` (skin through
measured sections), `offset`, `fill_concave` (closing), `smooth`, `lowpoly` (the scripted cage: one
chamfer segment on convex edges, concave edges split, boolean strips under 0.06 mm collapsed while
the mesh stays closed, thin faces' long edges cut so no triangle is longer than 40 x the face's
width (`core.split_long_faces`), triangulated, coplanar pairs flipped to the better diagonal,
weighted normals), `fp_visibility` (screen share of each part from a first-person eye, BVH ray grid;
`eye_from_rig` gives the game's hip or aim eye at its 30 degree view-model field), `allocate`
(triangle budget by that share, with a warning when the floors alone exceed it), `surface_error`
(distance from points on one mesh to another: p50, p90, max), `decimate_collapse` (a whole high
poly; 0.2 x the triangles moved a receiver half by at most 0.013 mm) and `decimate_planar` (small
parts only: quadratic on big flats).

## How the SDF fillets stay exact (and what it cost to find out)

Blender 5.3 evaluates Math nodes voxel by voxel on grid sockets, so the hg_sdf (Mercury) round,
chamfer and smooth unions are built from plain Math nodes. But a Math node only sees ACTIVE voxels:
the interior tiles of a level set come out as background, i.e. "outside". On its own such a grid
meshes with inner shells and inverted volumes, and SDF Grid Offset returns nothing (in probe
scenes a filleted union had two shells and a negative volume, and an edge break of it was empty).
The fixes in `hp_sdf`:

* union with fillet, chamfer or blend: the Math-built blend is unioned (SDF Grid Boolean) with the
  hard union. The blends are monotone and never exceed `min(a, b)`, so wherever an input's interior
  was lost the hard union's interior wins, and at the join the blend's exact arc does. The blend
  grid must be the LAST link into the boolean's multi-input (the output takes its class from it;
  the other order gave a mesh with inverted normals).
* intersect with fillet: the hard intersection, then an opening of radius r (rounds every convex
  edge of the result).
* subtract with fillet: the hard difference, and an opening of the part's neighbourhood of the
  cutters only (the rims), unioned back over the untouched rest.
* offsets run on a 3-voxel band (Grid to Mesh / Mesh to SDF round trip when the tree's band is
  wider for a blend; back to the wide band before the next blend): an edge break that took 58 s on
  a 13-voxel band runs in about a third of that.
* a boolean of a narrow and a wide grid is MIXED: its inactive tiles carry two backgrounds. It
  meshes correctly, but an offset run on it grows islands: the first QD cup (subtract fillet,
  then an edge break) came out with droplets on the cup floor and ridges down the bore and its
  plate 0.33 mm too deep, and the upper receiver's floor sat 0.3 mm under the parting line. The builder tracks each grid's band (wide, narrow, mixed) and re-bands a
  mixed grid before any offset or blend; the cup is now clean and exact to the drawing.

Rules that follow: faces of two inputs that are coplanar and touching bulge by r(1 - 1/sqrt 2)
under a union fillet (embed bosses, or keep the seam on a hidden face); features thinner than 2r
vanish under an opening; the band (and memory) grows with the largest blend radius over the voxel.

## Timings and counts (4 CPU cores shared with other jobs)

From `proof.py` (`<stage>_stats.json`), Blender 5.3 headless, load average 8 to 14 on 4 cores
while these ran, so single-job times are lower. Build time is the SDF evaluation only; each
review render (1400 x 875, 32 samples, Cycles CPU) adds 40 to 90 s.

| part | route | voxel mm | build s | triangles | open / non-manifold | degenerate |
|---|---|---|---|---|---|---|
| lower receiver (M4 pattern) | SDF: side x top x tower, filleted well block, flare, ears, cuts | 0.15 | 364 | 3,927,252 | 0 / 0 | 466 |
| upper receiver | SDF: section x side, rail, forward-assist loft, deflector loft, cuts | 0.15 | 200 | 3,703,656 | 0 / 0 | 62 |
| pistol slide (M9 pattern) | SDF: side x section x top, cuts, 18 serrations | 0.12 | 444 | 2,706,140 | 0 / 0 | 32 |
| safety levers | SDF union, fillet 1.2 | 0.10 | 3.9 | 206,372 | 0 / 0 | 56 |
| MIL-STD-1913 rail, 100 mm | SDF edge break of the exact section | 0.10 | 18.1 | 1,477,652 | 0 / 0 | 120 |
| accessory-slot panel | SDF edge break | 0.12 | 10.5 | 691,476 | 0 / 0 | 2 |
| QD cup on a plate | SDF union 1.2, subtract fillet 0.3, edge break | 0.12 | 24.4 | 362,828 | 0 / 0 | 450 |
| sheet shell, ribs, grooves | SDF | 0.12 | 35.7 | 2,540,340 | 0 / 0 | 2,296 |
| weld bead | SDF | 0.10 | 16.5 | 1,634,140 | 0 / 0 | 168 |
| moulded panel (draft, parting line) | SDF | 0.10 | 0.6 | 1,193,012 | 0 / 0 | 1,960 |
| receiver low poly (lower + upper) | exact booleans, one-segment chamfer cage | - | about 1 | 820 + 1,780 | 0 / 0 | 0 |
| pins, screws, rivets, nut (12 parts) | exact | - | under 1 each | 480 to 4,224 | 0 / 0 | 0 |
| castle nut, birdcage, barrel, threads | exact | - | under 1 each | 2,112 to 7,936 | 0 / 0 | 0 |
| receiver pins and controls (11 parts) | exact | - | under 1 | 11,960 | 0 / 0 | 0 |

The SDF meshes are bake sources: their degenerate triangles (Grid to Mesh) never reach the game.
The pattern floaters (checkering, knurl, stipple, serrations; 0.4 to 0.5 M triangles each) are
open sheets on purpose. First-person share from the proof eye (`fp_visibility`, 234 x 108 rays):
lower 1.31 %, upper 0.92 % of the screen, so `allocate(6000, floor=300)` splits 3,478 / 2,521.

## Limits

* **Speed.** The SDF offsets (every opening: `intersect(fillet)`, `subtract(fillet)`,
  `edge_break`) dominate, and Blender runs them on under two cores. Iterate at 0.2 to 0.25 mm and
  finish at 0.12 to 0.15 mm; the cost grows roughly with (1 / voxel)^2 to ^3 and with the radius
  over the voxel. Keep blend radii to what the reference shows.
* **High-poly density.** Grid to Mesh emits even triangles: 1 to 3 M per receiver half or slide at
  0.12 to 0.15 mm. They are bake sources only; `decimate_collapse` (45 s for a 3.9 M triangle
  lower receiver) or `to_mesh(adaptivity=...)` before storing one. Grid to Mesh also leaves tens to a few hundred degenerate triangles per million;
  harmless in a bake source. The low poly is the scripted cage and must be clean (0 degenerate
  on both receiver halves).
* **Coplanar faces under a round union** bulge by r (1 - 1/sqrt 2) (lower tower rear face
  0.35 mm, rail end 0.21 mm). Embed one input past the other or keep the seam on a hidden face.
* **`intersect(fillet=r)` rounds every convex edge** of the result, not only the profile
  crossings. For one sharp edge, intersect hard and add the round with a local union.
* **Thin walls vanish.** An opening of r removes anything thinner than 2 r: the forward-assist
  bore had to stop 3.5 mm into the housing because the canted crown left a 0.8 mm wall over a
  deeper bore, and a 0.6 mm subtract fillet ate it. A 0.1 mm skin (the first upper had its bolt
  bore 0.1 mm above the parting line) breaks both the SDF and the low poly's bevel.
* **Lofts.** `loft_y` resamples each section by arc length from its top-most point, so a sharp
  corner of a section drifts between stations and cuts diagonal notches. Keep such corners inside
  another solid (the fairing's flank starts 2 mm inside the wall) or give sections smooth outlines.
* **Low-poly bevel.** Blender clamps bevel overlap with ONE limit for the whole mesh. `core.bevel`
  (convex_only) skips edges with a neighbour shorter than 2 x width, and `H.lowpoly` tidies after
  the bevel, but a thin wall anywhere still shrinks every chamfer: check that the triangle count
  rose after the bevel.
* **Proof lows against their highs** (the round 1 chain, `proof.py chain`): the lows close what
  the highs leave open (the buffer tower's bore, the fire-control pocket, the pin holes), so 10.5 %
  of the low surface finds no high within the 6 mm cage (bake_masks miss share; lower 18.5 %,
  upper 3.7 %). The low has to come from the same cutters as the high. The upper's lows at
  segment levels 2 to 4 come out of the booleans with open or non-manifold edges, so the budget
  search keeps level 1 (5,546 triangles against an allocation of 5,092, slivers 3.6 %).
* **What the proof parts leave out or approximate**: the trigger guard (only its ears), grip,
  charging handle, port door and buffer tube are separate parts not built here; the buffer tower is
  a plain cylinder; the selector lever and magazine button are simple; the forward-assist fairing
  and the brass deflector are fitted to one rectified side photo, so their top-view shapes are
  estimates; the upper's front pivot ears are not modelled (the section stops at the parting line,
  so the lower's lug shows full width); the slide's rear sight, extractor and levers are simplified.
* **Helpers that read as helpers**: the weld bead's ripples are evenly spaced (a TIG look; a MIG
  or hand weld wants jittered pitch and width), and the stipple floater reads as a cellular
  pattern up close. Both bake well at game distance; neither is a hero detail yet.
* **Review renders**: the matcap is an emulation (Cycles emission looked up by the camera-space
  normal) because Workbench and EEVEE need a GPU headless; studio lights are tuned for dark
  finishes (bright finishes clip).
* **Ceiling.** Code-built hard surface reads machined: rails, pins, turned parts, slide, receiver
  flats and fillets. Cast and blended forms (the forward-assist fairing, grips) come out good but
  not great without hand sculpting, and every one of them needs measured sections from a photo.
