# Where each weapon model came from

Checked on 2026-12-22 against git history, the FBX files and the generation history of the owner's
Higgsfield account. The six `ArtSource/Weapons/*/*_high.glb` files match six image-to-3D results in that
account (triangle counts and proportions; vertex counts too, except the Corvin's), all made on
2026-12-17 with the model `hunyuan3d_v3_image_to_3d` (Tencent Hunyuan3D v3, run through Higgsfield).

| Weapon | FBX in the game | Generated mesh (job id) | FBX last built |
|---|---|---|---|
| VK-9 Wasp | Converted from the generated mesh by `weapon_from_mesh.py` | `1e0eca2d-a4de-4385-bcc9-327eb27f70ea` | db7f2e3 |
| Halden PDW-4 | Converted from the generated mesh | `fcabc3b6-37ff-4b94-b056-0c1ad39bada6` | ca8a781 |
| Corvin LQ-37 | Built in parts by our own script (`tools/art/blender/v2/corvin`); the generated mesh is not in it | `088c575a-44a0-4dea-a625-0d6d36ab3044` (unused) | 5361e07 |
| Bastion 12 | Converted from the generated mesh | `79d18251-742e-46f6-aa6c-2b434c917a6d` | dbf4e85 |
| Tallow DMR | Converted from the generated mesh | `a958ab1d-b763-4cfd-99ab-cb807c1c1349` | ba145e0 |
| Morrow WX-29 | Converted from the generated mesh | `14734a46-81f9-4804-a473-1f59ae0068cd` | eb44fc6 |

DECISIONS 124 says the Wasp shipped as v2. The committed FBX is still the converted v1: one mesh, no
moving parts, last changed on 2026-12-18.

## Licence

- No third-party model file was bought or downloaded. The repository's own licence is All Rights Reserved.
- The five converted models also depend on the terms of the service that generated them. Higgsfield's help
  centre says it does not claim ownership of outputs and allows commercial use on any plan. That was read in
  search results only: the terms themselves, and any Tencent terms behind them, were not read.
  **Open: read and archive the terms in force on 2026-12-17.**
- The history does not show which photo was uploaded for each generation. The reference photos each pack
  lists are in its `CREDITS.md`; most are public domain, some are CC BY or CC BY-SA. **Open: confirm the
  input photos.** If a CC BY-SA photo was an input, its terms need a legal look.
- The shapes follow real firearm types (DECISIONS 41). A licence for the file does not cover design or
  trademark claims by a maker.
- Detail normals on all six: Poly Haven, CC0 (`THIRD_PARTY_NOTICES.md`).

## Candidates, not in the game

Two builds of the VK-9 Wasp by our own script (`tools/art/blender/original/wasp.py`), from no traced outline
and no generated mesh. Slide, trigger and magazine are separate nodes. They wait for the owner's choice;
decision 41 stands until then.

- `ArtSource/Weapons/WaspClassic`: drawn by eye to look like the shipped Wasp, so it still follows the same
  real type in its general shape.
- `ArtSource/Weapons/WaspOriginal`: a made-up angular design; the shipped Wasp gave only its size and hand
  position.
