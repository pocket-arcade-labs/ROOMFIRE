# Third-party notices

ROOMFIRE is All Rights Reserved (see `LICENSE`). It includes these third-party
components under their own licenses:

| Component | Version | License | Where |
|---|---|---|---|
| Inter typeface | as shipped | SIL Open Font License 1.1 | `Assets/Roomfire/UI/Fonts/` (license text alongside) |
| Saira typeface (four static instances) | google/fonts `Saira[wdth,wght].ttf`, Version 1.101 | SIL Open Font License 1.1 | `Assets/Roomfire/Fonts/Saira/` (`OFL.txt` alongside) |
| Rubik typeface (Hebrew subset, 500/700/800) | google/fonts `Rubik[wght].ttf`, Version 2.300 | SIL Open Font License 1.1 | `Assets/Roomfire/Fonts/Rubik/` (`OFL.txt` alongside) |
| ZXing.Net | 0.16.10 | Apache License 2.0 | `Assets/Plugins/ZXing/` (notice alongside) |
| Weapon detail normals, derived from three Poly Haven scans: `plastered_wall_03` (Rob Tuytel), `white_stucco` (Amal Kumar), `rubberized_track` (Charlotte Baglioni) | `polyhaven.com/a/<id>`, files hashed in the recipe's report | CC0 1.0 (public domain dedication) | `Assets/Roomfire/Art/Shared/RoomfireDetail_Normals.png` (built by `tools/art/texture/detail_normals.py` from `detail_normals.json`) |
| The room of the browser version: "Lebombo" (Greg Zaal), Poly Haven | `polyhaven.com/a/lebombo`, the 8K JPG | CC0 1.0 (public domain dedication) | `tools/web/room.jpg`; in the browser build only |

Unity packages are used under the Unity Companion License / Unity terms.

CC0 asks for no notice; the Poly Haven scans and room are credited above and in `tools/art/texture/library.json`
as a courtesy, and no licence text ships in the app for them.

The Saira and Rubik files are Modified Versions under the OFL, built by `tools/ui/make_fonts.py`
from the pinned google/fonts sources: static instances of the variable fonts, OpenType `tnum`/`case`
frozen into the character map, vertical metrics set for UI line boxes, and Rubik subset to Hebrew
and scaled by 1.06, the bidi controls and zero-width joiners mapped to an empty glyph, and the
families renamed "RF Saira ..." and "RF Rubik Hebrew". Neither font declares a Reserved Font Name;
the originals' copyright and licence notices are kept in each file's name table and in the `OFL.txt`
beside it, and copies of both licences ship in the player from `Assets/Roomfire/Resources/UI/v2/Legal/`.

In the app: the full texts of every licence above (Saira, Rubik and Inter under the OFL 1.1, ZXing.Net
under Apache 2.0, the Apache text as published at apache.org, SHA-256 cfc7749b...523d30) ship in
`Assets/Roomfire/Resources/UI/v2/Legal/` and show in Settings > About > Licences (`RfLicences`, in the
order of `Legal/index.txt`). A new third-party component adds its licence there.
