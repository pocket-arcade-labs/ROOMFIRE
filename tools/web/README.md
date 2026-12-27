# The browser version

The game on a page, for looking at it without installing anything (DECISIONS 168). On a phone whose browser lets the page
have the back camera and the phone's motion, it plays in the player's own room: the camera's picture is behind the
weapon and the phone turns the view (DECISIONS 218). Elsewhere, or by choice, a photographed room stands in for it. The
player walks through that one with a stick under the left thumb (WASD or the arrows on a computer) and turns with
another finger, the mouse, or the phone itself. Defend the room and Cam mode can be played; friends and clips need the app.

| File | What it is |
|---|---|
| `room.jpg` | The room: "Lebombo" by Greg Zaal, Poly Haven, CC0 (`polyhaven.com/a/lebombo`, the 8K tone-mapped JPG). How it was measured: `PhotoRoom.cs`. The app carries it too, for its virtual room (DECISIONS 206). |
| `index.html` | The page: fetches the game with its progress shown, starts it, turns it on an upright phone, hands it the camera's pictures. |
| `pack.py` | Makes the page's folder out of a build. |
| `safari.py` | Tries that folder in Safari on a virtual iPhone (DECISIONS 215); `witness.js` tells it what happens on the page. The room, the weapon and the drones are left out there: the Macs in the cloud can not draw them. |

1. Push with `[web-build]` in the head commit message, or start "Browser version" by hand. It takes about 15 minutes,
   and the trial in Safari after it as long again, once a Mac is free. `[web-test]` tries the newest build again, with today's page round it.
2. Fetch the files: the artifact `ROOMFIRE-browser-<number>`, or the same ones from the draft release `browser-<number>`.
3. `python3 tools/web/pack.py --build <those files> --out <new folder>`.
4. Serve the folder from any web server to try it (`python3 -m http.server`), or put it on a page. A browser gives the
   camera and the phone's motion only to an `https` address, or to `localhost`.

On claude.ai the page keeps a note of each time it is played, in its own store, collection `runs` (the page has to declare
`db`; without a store it keeps none, and the sentence about it is not shown). A note says which phone and browser it was,
how long the download and the opening took, the size of the picture and of the camera's, every ten seconds how many
pictures were drawn and how long the longest pause was, what went wrong in words, and how it ended: `left`, `stopped` (the
browser took its memory), or nothing, when the page was thrown away without a word. No picture and no sound is in it.

It needs a browser of 2023 or later (WebAssembly with SIMD, `DecompressionStream`).
