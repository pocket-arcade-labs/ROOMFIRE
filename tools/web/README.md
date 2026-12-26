# The browser version

The game on a page, for looking at it without installing anything (DECISIONS 168). A browser has no AR, so a
photographed room stands in for the camera's picture. The player walks through it with a stick under the left thumb
(WASD or the arrows on a computer) and turns with another finger, the mouse, or the phone itself where the page may
read its motion. Defend the room and Cam mode can be played; friends and clips need the app.

| File | What it is |
|---|---|
| `room.jpg` | The room: "Lebombo" by Greg Zaal, Poly Haven, CC0 (`polyhaven.com/a/lebombo`, the 8K tone-mapped JPG). How it was measured: `PhotoRoom.cs`. The app carries it too, for its virtual room (DECISIONS 206). |
| `index.html` | The page: fetches the game with its progress shown, starts it, turns it on an upright phone. |
| `pack.py` | Makes the page's folder out of a build. |
| `safari.py` | Tries that folder in Safari on a virtual iPhone (DECISIONS 215); `witness.js` tells it what happens on the page. The room, the weapon and the drones are left out there: the Macs in the cloud can not draw them. |

1. Push with `[web-build]` in the head commit message, or start "Browser version" by hand. It takes about 15 minutes,
   and the trial in Safari after it as long again, once a Mac is free. `[web-test]` tries the newest build again, with today's page round it.
2. Fetch the files: the artifact `ROOMFIRE-browser-<number>`, or the same ones from the draft release `browser-<number>`.
3. `python3 tools/web/pack.py --build <those files> --out <new folder>`.
4. Serve the folder from any web server to try it (`python3 -m http.server`), or put it on a page.

It needs a browser of 2023 or later (WebAssembly with SIMD, `DecompressionStream`).
