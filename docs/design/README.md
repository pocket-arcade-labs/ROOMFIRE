# ROOMFIRE UI v2

The front-end design system from the experience redesign: type, colour, grid,
icons, components, the screen shell, motion and feedback hooks. It lives beside
the shipped UI and no shipped screen uses it yet; screens move to it one at a
time (plan steps 3 onwards). Decisions: DECISIONS 93 (owner defaults), 94
(foundation), 95 (icons), 96 (shell), 97 (review loop), 104 (review round 1).
Spec: section 9.

## Files

| Where | What |
|---|---|
| `Assets/Roomfire/Fonts/Saira`, `Fonts/Rubik` | Static Saira instances (SemiCondensed 700 and 800, Medium 500, SemiExpanded 800) and Rubik Hebrew 500/700/800, SIL OFL. Built by `tools/ui/make_fonts.py`. |
| `Assets/Roomfire/Resources/UI/v2/` | `Tokens.uss`, `Type.uss`, `Components.uss`, `Motion.uss`, `Shell.uss`, `ScreenFrame.uxml`, `Gallery.uxml`, `Gallery.uss` and `Gallery/` (placeholder renders), `Strings/en.txt`, `Legal/` (the OFL texts, shipped in the player). |
| `Assets/Roomfire/Scripts/UI/V2/` | `Roomfire.UI.V2` assembly: the controls (`RfButton`, `RfSeat`, `RfTopBand`, ...), `RfTheme`, `RfShell`, `RfMotion`, `RfBackdrop`, `RfStrings`, `UiFeedback`, `RfGalleryHost`, the generated `RfIconData.g.cs`. |
| `Assets/Roomfire/Scripts/Core/Rules/Ui/` | Rules with no UnityEngine reference: `UiScreenStack` (router and back), `UiToastQueue`, `UiLegibility` and `UiGrid`, `UiMotionSpec` and `UiWaitLadder`, `UiCues` and `UiCueGate`, `UiText`, `UiValueStepper`, `UiStrings`, `SvgPath`. |
| `Assets/Roomfire/Editor/UiV2/` | `UiV2FontSetup` (font assets) and `UiV2GalleryScene` (gallery scene). |
| `docs/design/icons/` | RF Line v2: `rf-line-v2.json` (the path table) and the outlined SVG sprites per size. |
| `docs/design/ui-cue-sheet.json` | One row per UI event: motion, sound, iOS and Android haptic. Cue ids match `UiCues`. |
| `tools/ui/` | `make_fonts.py`, `export_icons.py` (+ `rfline.py`), `make_gallery.py`, `uxml_preview.py` (+ `render_pages.js`), `filmstrip.py` (+ `filmstrip.js`), `fetch_snapshots.py`. |

## Using it on a screen

- `RfTheme.Apply(root)` adds the `.rf-v2` class and the four sheets (plus the
  generated `RfFonts.uss` when it exists) to a root element. Every v2 rule is
  scoped under `.rf-v2`, so v1 screens are not affected.
- Root classes set by `RfTheme`: TEXT SIZE `.rf-text--l` (1.2) and
  `.rf-text--xl` (1.4), bright room `.rf-bright` (plates .92), REDUCE MOTION
  `.rf-reduce-motion`, TEAM MARKERS BOLD `.rf-markers--bold`, right-to-left
  `.rtl`, and the hairline class `.rf-dpr--s/sm/m/l` from the panel scale
  (about one device pixel: 1.4 units below 0.8, 1.15 to 0.95, 0.9 to 1.25,
  then 0.75).
- `RfShell.Create(host)` clones `ScreenFrame.uxml` and drives it from a
  `UiScreenStack`: `Register(id, factory)`, `Push`, `Replace`, `Pop`, `PopTo`,
  `ResetTo`, `ShowDialog`, `CloseOverlay`, `HandleBack`, `SetLight`. A screen
  is an `RfScreen` that declares its scrim, back policy, nav, eyebrow, title
  and primary action; the shell owns the top band and the primary button, so
  they never travel with the screen.
- Text comes from `RfStrings.Get("key")` / `RfStrings.Format("key", ...)`
  (`Strings/en.txt`, `key = value`). A missing key shows as `[key]`; the
  EditMode test `UiStringsTests` fails when a v2 control uses a key that
  `en.txt` lacks. Player names go through `UiText.IsolateName`.
- Sound and haptics: `UiFeedback.Play(UiCues.Press)` and so on. The sound and
  haptic back ends are silent placeholders behind `IUiSound` / `IUiHaptics`;
  the gate rate-limits haptics and yields to weapon haptics.

## Rules the sheets rely on

- Panel: 1920x1080 reference, match 0.5. A 2340x1080 phone is a 2120x978
  panel, an iPhone SE 1920x1080. Floors in panel units: information text 32,
  touch targets 128 (visuals of 96 or 72 sit inside a padded `rf-hit` box).
- Grid: 12 fluid columns, gutter 32, margins of the safe inset + 32; a span of
  k columns is 154k - 32 on the 2340 iPhone (`UiGrid`).
- USS has no line-height, text-transform or font features. Line boxes,
  tabular digits and case forms are baked into the font files; capitals are
  applied in code for Latin text only (`UiText.Caps`).
- Type selectors count in USS specificity: the Label reset is the single
  class `.unity-label`, so it beats the runtime theme and loses to every role
  and component class. Keep new rules class-only.
- Colour: brand fire `--rf-accent` only for the screen's single primary action
  and for progress; danger is never a fill. Ally blue with a solid chevron,
  enemy yellow with a hollow diamond.
- Motion durations in `Motion.uss` and `Components.uss` carry `/* spec: Name */`
  notes; the EditMode test `UiMotionUssParityTests` checks each against
  `UiMotionSpec`, plus the push and pop fade staggers and that exits ease in
  and entrances ease out.
- `RfMotion.Show` puts the away state on with an inline transition duration
  and delay of 0, then restores them as `.rf-m--off` drops. A from state of
  your own (like `.rf-toast--from`) needs `transition-duration: 0ms` for the
  same reason: otherwise an element already at rest starts fading toward it.

## Fonts

- The families are named "RF Saira ..." and "RF Rubik Hebrew", so they never
  clash with an installed Saira or Rubik. Every face draws the bidi controls
  and zero-width joiners as empty glyphs, so isolated Hebrew names show no
  boxes.
- `python3 tools/ui/make_fonts.py --download` rebuilds the TTFs from the
  pinned variable sources (needs `pip install fonttools`). The committed TTFs are the
  output; rebuild only to change an instance.
- In Unity, `ROOMFIRE > UI v2 > Build Font Assets` writes SDF font assets to
  `Assets/Roomfire/Fonts/Generated/` (Latin set prewarmed, each Saira face
  with its Rubik weight as fallback), the generated `Resources/UI/v2/Generated/RfFonts.uss`
  and the `RfPanelText` / `RfPanelSettings` assets. Setup Project and the
  snapshot test run it for whatever is missing. These generated assets are
  not committed; without them the sheets still render from the TTFs, minus
  the Hebrew fallback.

## Icons

- The path table `docs/design/icons/rf-line-v2.json` (87 glyphs, 24 grid,
  3-unit stroke, square caps, miter joins) is the source.
- `python3 tools/ui/export_icons.py` writes the outlined SVG sprites and
  `Scripts/UI/V2/RfIconData.g.cs`; `--check` fails if either is stale.
  Outlining the sprites needs `skia-pathops` (`pip install skia-pathops`);
  the C# table does not.
- In the game `RfIcon` draws the paths with Painter2D (`<rf:RfIcon icon="back" size="48"/>`),
  tinted by USS `color`.

## Seeing it

Both renderers draw the same `Gallery.uxml` (twelve pages: actions; tags,
notices and toasts; lobby; mode; armoury; settings; two of error states; dialog
and bright room; join steps; motion; icons) at 2340x1080 and 1334x750.
Regenerate the gallery with `python3 tools/ui/make_gallery.py` (`--check` in
review); never edit `Gallery.uxml` by hand. The weapon and kit images in
`Resources/UI/v2/Gallery/` are dev placeholder renders, labelled on the page.

1. Preview, seconds, for every change. HTML and CSS in Playwright Chromium;
   it expands each control into the same element tree its C# builds. The
   gate fails on text under 32, a hit area under 128 (a control plus its
   hit band), text running out of its component or over other text or a
   control, a component leaving the component it sits in, and a component
   leaving the panel (scrolled content is clipped, not out).

       npm i -g playwright && npx playwright install chromium
       python3 tools/ui/uxml_preview.py --out Temp/ui_preview \
           --sizes 2340x1080,1334x750 [--pages lobby,modes] \
           [--variants default,l,xl,bright,rtl,room,reduce] [--backdrop PHOTO]

   It needs Node and the Node `playwright` module (`PLAYWRIGHT_MODULE=<path>`
   for one outside the global modules); `CHROMIUM=<path to chrome>` uses a
   browser you already have.

   It writes `gallery_<page>_<WxH>.png` (with `_<variant>` for the
   variants: LARGE, LARGEST, bright room, right to left, over a room photo,
   REDUCE MOTION). `--backdrop` takes a local room photo for the room
   variant; room photos are never committed. `--dump-tree FILE` writes the
   element tree, `--html-only` writes the HTML and stops before the
   screenshots.

   Motion: `python3 tools/ui/filmstrip.py --out Temp/filmstrip [--reduce]`
   plays push, pop, dialog, sheet, toast, bracket snap and seat join on the
   same HTML, pauses every transition and seeks it to 0, 40, 80, 120, 160
   and 240 ms (`--times`), and writes one strip per move
   (`<move>[_reduce].png`). UI Toolkit easing keywords are drawn with their
   cubic-bezier fits.

2. UI Toolkit itself, in CI. The PlayMode test `UiV2SnapshotTests` renders
   every page into a RenderTexture and prints the PNGs and a tree dump to the
   log between `RFSNAP1` markers. Collect them with

       python3 tools/ui/fetch_snapshots.py --run <run id> --out Temp/ui_snapshots
       python3 tools/ui/fetch_snapshots.py --job <job id>   # or --log job.log

   The file names match the preview's, so the two can be compared side by
   side, and the two tree dumps can be diffed.

3. On a device or in the editor: `ROOMFIRE > UI v2 > Open Component Gallery`
   opens a scene with `RfGalleryHost`. Tap the title for the next page, the
   back arrow for the previous one, and the eyebrow to cycle LARGE, LARGEST,
   BRIGHT ROOM, RIGHT TO LEFT, REDUCE MOTION and BOLD MARKERS (the eyebrow
   names the one in force). The motion page runs a live `RfShell`: PUSH, POP,
   DIALOG, SHEET and TOAST go through the shell, SNAP and JOIN play on the
   seat. This is the ground truth for motion.

## Tests

- `dotnet test Tests~/Roomfire.Core.Tests` and the EditMode tests under
  `Tests/EditMode/Core/Ui`: screen stack and back order, toast coalescing and
  duration, legibility hysteresis, grid, motion and wait ladder, cue gate,
  caps and name isolation, value stepper, strings, SVG paths, motion parity
  (timings, fade staggers, easing direction), cue sheet parity.
- PlayMode `Tests/PlayMode/UiV2`: shell behaviour (push, inert covered
  screens, back order, chrome, toast text, the nav lock, back during a push,
  orphan dialogs, Ask back, a tap-through toast) and the snapshots (default,
  LARGE, LARGEST and RTL).
