# Weapon quality gate (backlog item 8, step 1)

`tools/art/blender/quality_gate.py` measures what ships (the exported FBX's `_LOD0` and the four
PNG maps) and fails a weapon on numbers. Thresholds: `tools/art/blender/quality_gate.json`. The
metrics are described in the script's docstring. It needs Blender's Python (bpy), so CI does not
run it: `tools/ci/repo_checks.py` only checks the rig keys and the LOD0 budget from the rig files.

Run from the repo root (about 2 minutes a weapon with renders, 35 s with `--no-render`):

    <blender python> -I tools/art/blender/quality_gate.py . all
    <blender python> -I tools/art/blender/quality_gate.py . CorvinAR7 --asset-root <build out-root> --out <dir>

Output here: `<name>_gate.json` (every number, per region and per zone), `<name>_turntable.jpg`
(eight studio-rig angles plus a close look at the receiver from the eye's side, for the review
against the reference images) and `gate_summary.json`. Numbers catch regressions; the owner still
approves on device in room light.

## Lumpiness calibration

The shading normal (vertex normal bent by the normal map) is rebuilt over the UV atlas and a plane
is fitted to it in a 6 mm window; the residual is what a machined flat, a tube or a bevel's middle
does not have. Control: the old procedural build (`build_corvin_ar7.py`, CAD-like bevelled parts,
run into a scratch root with `--no-config`): median residual 0.00 deg, 21% of the area in the 0.5 to
4 deg lump band (edges and detail). The generated CorvinAR7: median 2.70 deg, 55%. Gate: median at
most 0.8 deg and lump band at most 30%, on the whole weapon, on the surfaces the player sees, and on
each zone.

## Baseline (2026-12-18, all six current builds)

| Weapon | LOD0 tris | open / non-manifold edges | px/cm hot / other | bake error | metallic | roughness p5/p50/p95, std, within-region std | lump p50 deg / band (all) | lump p50 / band (fp seen) | sight px | fails |
|---|---|---|---|---|---|---|---|---|---|---|
| Bastion12 | 14799 | 1 (0.8 mm) / 3 | 50 / 50 | 1.86% | 0.78% | 0.47/0.63/0.81, 0.106, 0.057 | 1.49 / 77% | 1.58 / 61% | 0.00 | 8 |
| CorvinAR7 | 14800 | 0 / 0 | 48 / 48 | 1.49% | 0.05% | 0.44/0.57/0.77, 0.105, 0.059 | 2.70 / 55% | 3.11 / 49% | 0.43 | 15 |
| HaldenPDW4 | 14800 | 0 / 0 | 58 / 58 | 1.34% | 45.45% | 0.47/0.57/0.72, 0.088, 0.054 | 2.54 / 59% | 3.10 / 54% | 0.00 | 6 |
| MorrowM60R | 14800 | 0 / 2 | 41 / 41 | 1.17% | 0.01% | 0.48/0.59/0.73, 0.087, 0.056 | 2.95 / 49% | 2.90 / 46% | 0.19 | 9 |
| TallowDMR | 14799 | 3 (4.4 mm) / 6 | 54 / 54 | 0.82% | 0.00% | 0.48/0.59/0.66, 0.059, 0.043 | 0.80 / 45% | 1.59 / 45% | 0.17 | 8 |
| WaspVK9 | 9000 | 2 (0.4 mm) / 4 | 46 / 46 | 2.07% | 36.88% | 0.46/0.53/0.70, 0.076, 0.050 | 3.39 / 41% | 2.70 / 46% | 0.12 | 10 |

CorvinAR7 zones (the owner's near-camera surfaces):

| Zone | lump p50 deg | lump band | over 2 deg | px/cm |
|---|---|---|---|---|
| receiver_rear | 3.12 | 47% | 63% | 48 |
| buffer_tube | 1.55 | 73% | 42% | 48 |
| stock | 1.73 | 76% | 42% | 48 |
| handguard_top | 4.62 | 44% | 63% | 48 |

All six fail. Common to all: texel density about half the 100 px/cm item 8 asks of the receiver and
sights (xatlas spreads it evenly), bake error 0.8 to 2.1% (limit 0.5%), and lumpy shading
everywhere (the generated meshes). Sight alignment passes on all six (at most 0.43 px). TallowDMR
and MorrowM60R show no bare metal at all (no worn edge reaches metal). HaldenPDW4 and WaspVK9 are
blued, so mostly metallic by design. Occlusion is still a separate map on every weapon (item 8
packs it into the metallic-smoothness green channel; the gate reports `occlusion_in_ms_green`).

## Lumpiness fit against 3D position (DECISIONS 75)

The residual now comes from fitting the normal as an affine function of the 3D surface position
rather than of the texel coordinates. A flat's normal is constant and a cylinder's or sphere's is
(p - c) / r, so both fit exactly; against the unwrap, a perfect 15 mm tube already sat at 0.4 to
0.6 deg, on the lump band's edge. Re-measured with the new fit (`--no-render`, maps as shipped
before the rebuild). The five other weapons' stored reports (`<name>_gate.json`) were re-run on
the new fit and hold these numbers; their fail counts are unchanged from the baseline table, which
stays as measured with the old fit:

| Weapon | lump p50 deg / band (all) | lump p50 / band (fp seen) |
|---|---|---|
| Bastion12 | 1.43 / 74% | 1.43 / 60% |
| CorvinAR7 (generated, baseline) | 2.30 / 57% | 2.74 / 51% |
| HaldenPDW4 | 2.19 / 64% | 2.62 / 60% |
| MorrowM60R | 2.34 / 53% | 2.48 / 50% |
| TallowDMR | 0.64 / 41% | 1.38 / 46% |
| WaspVK9 | 2.84 / 43% | 2.25 / 47% |

## CorvinAR7 rebuilt in parts (step 2): passes

`build_corvin_ar7.py` models the rifle as 17 hard-surface parts (DECISIONS 75). Gate report:
`corvinar7_gate.json`, contact sheet `corvinar7_turntable.jpg` (same cameras as the baseline's,
commit a3d9504).

| | baseline (generated) | rebuilt |
|---|---|---|
| LOD0 triangles | 14800 | 14646 |
| open / non-manifold edges | 0 / 0 | 0 / 0 |
| px/cm hot / other | 48 / 48 | 103 / 52 |
| bake error | 1.49% | 0.29% |
| metallic | 0.05% | 0.14% |
| roughness std, within-region std | 0.105, 0.059 | 0.103, 0.042 |
| lump p50 / band, all (3D fit) | 2.30 / 57% | 0.00 / 10% |
| lump p50 / band, fp seen (3D fit) | 2.74 / 51% | 0.12 / 13% |
| occlusion in MS green | no | yes |
| sight error | 0.43 px | 0.00 px |
| fails | 15 | 0 |

Zones (3D fit; buffer tube and stock are the parts of those names, the two boxes moved with the
new measure frame):

| Zone | baseline p50 deg / band | rebuilt p50 deg / band |
|---|---|---|
| receiver_rear | 2.53 / 51% | 0.00 / 9% |
| buffer_tube | 1.19 / 70% | 0.14 / 2% |
| stock | 1.63 / 82% | 0.00 / 8% |
| handguard_top | 3.94 / 42% | 0.00 / 12% |

## CorvinAR7 review pass (DECISIONS 76): passes on both fits

The review of the rebuild asked for a truer silhouette, more material contrast and an independent
check of the metric change. Rebuilt (forward assist, stock, grip, finishes, wear, texel density
over the moving parts' travel) and measured again with the 3D-position fit and with the old
texel-coordinate fit (`quality_gate.py` as of e55d465^, its own thresholds, `--no-render`):

| | rebuild (c4919ff) | review pass | review pass, old fit |
|---|---|---|---|
| LOD0 triangles | 14646 | 14690 | |
| px/cm hot / other | 103 / 52 | 103 / 52 | |
| bake error | 0.29% | 0.27% | |
| metallic | 0.14% | 6.4% (blued barrel, bare carrier) | |
| roughness std, within-region std | 0.103, 0.042 | 0.113, 0.042 | |
| lump p50 / band, all | 0.00 / 10% | 0.00 / 11% | 0.00 / 14% |
| lump p50 / band, fp seen | 0.12 / 13% | 0.12 / 12% | 0.12 / 21% |
| receiver_rear | 0.00 / 9% | 0.00 / 10% | 0.00 / 13% |
| buffer_tube | 0.14 / 2% | 0.15 / 6% | 0.40 / 26% |
| stock | 0.00 / 8% | 0.11 / 17% | 0.11 / 17% |
| handguard_top | 0.00 / 12% | 0.01 / 9% | 0.01 / 12% |
| sight error | 0.00 px | 0.00 px | |
| fails | 0 | 0 | 0 |

The rebuilt asset passes the old fit too, so the metric change is not what lets it through; the old
fit only reads round parts (the buffer tube) as rougher. The stock's band share rose with its new
sloped, tapered body (more bevelled edges per area); it stays under the 30% limit.

## Landscape camera (DECISIONS 85)

The game is landscape, and the gate now views each weapon as the game does: `fp_camera.py` gives the
view-model camera (30 degrees vertical), the review frame (2340 x 1080) and the hip pose solved from a
screen target. The sight check is measured in arcminutes, so it does not depend on the review frame.
The limit is 2.15', the old 1.5 px at the portrait camera's scale. Re-run with `--no-render`; the
turntables do not use this camera and are unchanged. In the hip pose the weapon now sits lower and
further out, so less of it is visible ("fp seen" area). The fail counts do not change:

| Weapon | fp seen area cm2, before / now | fp seen lump p50 / band, before | fp seen lump p50 / band, now | sight error now | fails before / now |
|---|---|---|---|---|---|
| Bastion12 | 544 / 403 | 1.43 / 60% | 1.19 / 53% | 0.00 px, 0.00' | 8 / 8 |
| CorvinAR7 | 856 / 538 | 0.12 / 12% | 0.13 / 11% | 0.00 px, 0.00' | 0 / 0 |
| HaldenPDW4 | 706 / 461 | 2.62 / 60% | 3.03 / 54% | 0.00 px, 0.00' | 6 / 6 |
| MorrowM60R | 794 / 521 | 2.48 / 50% | 2.43 / 55% | 0.16 px, 0.27' | 9 / 9 |
| TallowDMR | 689 / 448 | 1.38 / 46% | 1.44 / 45% | 0.14 px, 0.24' | 8 / 8 |
| WaspVK9 | 249 / 192 | 2.25 / 47% | 2.30 / 48% | 0.10 px, 0.17' | 10 / 10 |

## Phase A: side-on hips and the muzzle block (DECISIONS 98)

All six re-run with renders (`quality_gate.py . <names> --out <dir>`, two processes of three) after
the side-on hip poses, the hand re-solve and the HaldenPDW4 flash hider. The new "muzzle" block
(`muzzle_gate.py`, thresholds under "muzzle" in `quality_gate.json`) passes on all six with the
posed hands, on both screens, and on every weapon each broken copy of its rig file (socket at the
butt, millimetres, eject mirrored, hip off screen) fails as it should (`--self-test` adds a hood over
the muzzle and an end-on pose on a synthetic carbine):

| Weapon | socket to front mm | eject x mm | bore deg 19.5:9 / 16:9 | muzzle-end px 19.5:9 / 16:9 (with nothing in front) | muzzle on screen (x, y from top left) | fails before / now |
|---|---|---|---|---|---|---|
| Bastion12 | 0.01 | 20 | 16.5 / 14.6 (warns) | 106 / 93 (2619 / 2661) | 0.593, 0.668 | 8 / 8 |
| CorvinAR7 | 0.03 | 15 | 17.1 / 15.2 | 354 / 308 (1368 / 1380) | 0.600, 0.680 | 0 / 0 |
| HaldenPDW4 | 0.00 | 21 | 20.5 / 18.4 | 810 / 690 (4331 / 4239) | 0.607, 0.699 | 6 / 7 |
| MorrowM60R | 0.05 | 23 | 15.9 / 14.1 (warns) | 216 / 191 (1209 / 1220) | 0.584, 0.660 | 9 / 9 |
| TallowDMR | -0.05 | 14 | 15.2 / 13.5 (warns) | 219 / 188 (1121 / 1113) | 0.575, 0.651 | 8 / 8 |
| WaspVK9 | 0.02 | 8 | 20.6 / 18.6 | 964 / 767 (6665 / 6623) | 0.637, 0.616 | 10 / 10 |

The shipped HaldenPDW4 (before the flash hider) gave 0 / 0 muzzle-end px (1853 / 1823 with nothing
in front): the support hand's fingers covered the barrel end. `tip_px_min` 60 sits between that and
the lowest passing weapon (Bastion12, 93 px on 16:9). Most of a muzzle end's "nothing in front"
pixels are its far side, hidden by the barrel's own near wall when the gun is seen from behind at
15-20 degrees; the visible part is the crescent of the last 15 mm, so the counts are small next to
the totals and still match the renders (`fp_preview.py`, the same hip pose and hands).

The only new fail is HaldenPDW4's polymer handguard at 1.01 % metallic (limit 1 %): the metal is the
same area as before (1.45 cm2 now, 1.46 then), but the rebuild moved 2.3 cm2 of the handguard region's faces under the
flash hider ("muzzle_device", 115.6 cm2, 97 % metal, bake error 7.5 %), so the share rose from
1.00 %. The other fails are as before (texel density, bake error, lumpiness, Wasp's 2048 maps,
Tallow and Morrow metallic); "fp seen" numbers moved with the new hip view.

## Phase A review round 1: nose-up hips (DECISIONS 105)

All six re-run with renders (`quality_gate.py . all --muzzle-only`) after the nose-up hip poses
(the barrel's line on the screen runs through the crosshair), MorrowM60R's and TallowDMR's own hips
and the hands re-solved for them. `--muzzle-only` takes the exit status from the muzzle block and
its self-test (the Phase A bar); it exits 0. The muzzle block passes on all six with the posed hands
on both screens, with no warning (TallowDMR's 16:9 bore was 14.98 at the shared hip):

| Weapon | bore deg 19.5:9 / 16:9 | muzzle-end px 19.5:9 / 16:9 (with nothing in front) | muzzle on screen 19.5:9 (x, y from top left) | fails |
|---|---|---|---|---|
| Bastion12 | 18.2 / 16.3 | 121 / 99 (2596 / 2639) | 0.604, 0.609 | 8 |
| CorvinAR7 | 18.0 / 16.2 | 377 / 335 (1362 / 1377) | 0.601, 0.608 | 0 |
| HaldenPDW4 | 20.6 / 18.7 | 806 / 704 (4349 / 4266) | 0.623, 0.630 | 7 |
| MorrowM60R | 18.1 / 16.0 | 251 / 220 (1153 / 1165) | 0.602, 0.579 | 9 |
| TallowDMR | 17.2 / 15.4 | 248 / 225 (1136 / 1129) | 0.576, 0.576 | 8 |
| WaspVK9 | 21.0 / 19.1 | 975 / 775 (6661 / 6642) | 0.638, 0.604 | 10 |

The full gate's fail counts are unchanged (Bastion12 8, CorvinAR7 0, HaldenPDW4 7, MorrowM60R 9,
TallowDMR 8, WaspVK9 10): texel density, bake error, lumpiness, open and non-manifold edges,
Wasp's 2048 maps, Tallow and Morrow metallic, and HaldenPDW4's handguard at 1.01 % metallic, which
DECISIONS 105 waives for build #11. "fp seen" lumpiness moved a little with the new hip views.
