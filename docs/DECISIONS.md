# Decision log

Decisions made without blocking on a question. Newest at the bottom.
Format: date — decision — why.

1. **2026-12-17 — Spec written from the brief.** `docs/ROOMFIRE-spec.md` did not
   exist in the repo (the repo was empty). The brief is detailed enough, so the
   spec was written from it with concrete numbers filled in (damage, timings,
   wave sizes, mode win conditions). Any of those numbers can be changed there.
2. **2026-12-17 — Unity 6.3 LTS, `6000.3.30f1`.** Newest Unity 6 LTS that has
   GameCI iOS and Android images, so CI and local builds use the same editor.
3. **2026-12-17 — Rules in an engine-free assembly.** `Roomfire.Core`
   (`noEngineReferences: true`) holds damage, scoring, respawn, modes, XP and
   killstreak rules. It compiles in Unity and on plain .NET 8, so the unit tests
   run in CI on every push without a Unity license, and host and client share
   the exact same code.
4. **2026-12-17 — Scenes built from code.** Hand-writing Unity YAML scenes and
   prefabs outside the editor is error-prone. Scenes are minimal (one bootstrap
   object); the runtime builds rigs, HUD and pools from ScriptableObject configs.
   An editor menu (`ROOMFIRE > Setup Project`) creates the default config assets
   and the scenes in a fresh checkout.
5. **2026-12-17 — HUD with UI Toolkit.** Runtime UI Toolkit (UXML/USS) gives
   one stylesheet for the type family, grid and colours (design tokens as USS
   variables), and costs less per frame than many uGUI canvases.
6. **2026-12-17 — Type family: Inter (SIL OFL 1.1).** Free to ship in a
   commercial app, wide weights, tabular figures for ammo and scores.
7. **2026-12-17 — Hit model.** Capsule raycast on the shooter plus an on-device
   body-segmentation check at the crosshair; host validates and applies damage.
   If a device cannot run body detection, host falls back to a tighter capsule.
   Face recognition is never used (spec §5.3).
8. **2026-12-17 — Placeholder art is flagged, never shipped as final.**
   Until the Blender assets pass on-device review, the code uses procedural
   placeholder meshes tagged `PLACEHOLDER` in their asset names. Release builds
   fail the CI art check while any `PLACEHOLDER` asset is referenced.
