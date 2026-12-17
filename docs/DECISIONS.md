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
9. **2026-12-17 — Package versions pinned from needle-mirror metadata.** The
   Unity registry is unreachable from the build container, so versions were
   chosen as the newest whose `unity` field is ≤ 6000.3: AR Foundation/ARKit/
   ARCore 6.7.1, NGO 2.14.0 (3.x needs a newer editor), Transport 2.7.5,
   Input System 1.20.2, XR Management 4.7.0, Core Utils 2.6.0. URP 17.3.0 and
   Test Framework 1.6.0 are the versions built into 6000.3.30f1.
10. **2026-12-17 — Video system (spec §11) on one capture path.** Gameplay
    frames are encoded once, in real time, by the hardware encoder into a
    rolling buffer (recap) or a file (creator mode). The watermark is
    composited on the GPU before encoding, so no output can skip it. The recap
    is a post-match edit: it re-muxes the selected segments and renders only
    the intro, stats and outro cards, so it costs no gameplay frames.
11. **2026-12-17 — "Pro" watermark controls behind an entitlement flag.**
    No monetization exists yet. Watermark position/size is gated by
    `Entitlements.IsPro` (always false) until a Pro tier is defined. Removing
    the watermark is not an option in any tier.
12. **2026-12-17 — Direct share targets.** TikTok through the TikTok Share
    Kit SDK, Instagram Reels/Stories through Instagram's documented share
    intents/URL schemes, WhatsApp and the system sheet through the platform
    share APIs, Photos through PHPhotoLibrary / MediaStore. TikTok and Meta
    need developer app IDs; they go in GitHub Secrets / build config and are
    never committed.
