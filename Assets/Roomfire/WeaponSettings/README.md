# Weapon settings

One file per weapon. Edit it, then run ROOMFIRE > Setup Project (every CI build runs it).
The values are applied on top of the model's own measurements, so the files as shipped change nothing.

| Key | Meaning | Range | Neutral |
|---|---|---|---|
| `colour.tint` | Colour multiplied over the whole weapon's texture (`#RRGGBB`). It can shift or darken a colour, not lighten it | any | `#FFFFFF` |
| `colour.brightness` | Lightens or darkens the texture | 0.25 to 3 | 1 |
| `colour.gloss` | Shininess: under 1 is more matte | 0.3 to 1.3 | 1 |
| `colour.edgeLight` | Strength of the light on the outline | 0 to 2 | 0.25 |
| `size` | Size of the weapon. The hands grow with it, so the grip still fits | 0.7 to 1.3 | 1 |
| `hand.rightCm`, `upCm`, `forwardCm` | Moves the weapon and hands on the screen, not aiming | -20 to 20 | 0 |
| `hand.pitchDeg`, `yawDeg`, `rollDeg` | Turns them, not aiming | -30 to 30 | 0 |
| `aim.forwardCm` | Distance from the eye when aiming. The sights stay lined up | -10 to 20 | 0 |

Damage, fire rate and ammo are not here. They stay in `Scripts/Core/Rules/WeaponCatalog.cs`,
and a file with any other key fails `tools/ci/repo_checks.py`.
