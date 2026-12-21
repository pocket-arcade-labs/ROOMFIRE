// Screenshots the pages tools/ui/uxml_preview.py wrote. Usage: node render_pages.js jobs.json
// Each job: {html, png, width, height, scale}; the viewport is the panel size and the device
// scale factor maps it back to the phone's pixels (2109x973.5 at 1.109375 = 2340x1080: match 0.5 is a linear blend).
//
// Gates on every page (exit 3 when any page fails one):
//  - text at least 32 units;
//  - hit areas at least 128 units, measured on the boxes that really take picks (the control and
//    its rf-hit / rf-hitband children), never credited with the row around them;
//  - layout: text that runs out of its component, text that overlaps other text or a control it is
//    not part of, a word broken inside (a line break between two letters), and components that leave
//    the panel, and a closing word alone on its line that the keep rule joins (last two words of 11
//    letters or fewer);
//  - chrome: content that runs into the persistent chrome: the top band, and on a composed screen
//    (rf-gal-chrome) the action bar, the persistent primary and the home-indicator inset; an AR plate on
//    a composed screen that lands on a strip, a seat or another plate;
//  - clipping: a child partly visible inside an overflow-hidden row (the kit's top peeking under a tag),
//    and at DEFAULT text size any gallery scroll view that hides content (every sample is seen whole);
//  - names: at DEFAULT a seat name that ellipsises, unless the seat is a captioned stress sample
//    (rf-gal-may-clip);
//  - the scroll fade: drawn while less than 16 units are hidden, or over the accent primary;
//  - scrollers: a ScrollView that would show UI Toolkit's default scroller (uxml_preview's page script
//    works out what a device shows: Auto shows one for any content past the viewport, hit boxes too);
//  - the clip line: a scroll view's viewport that cuts through a line of text or a glyph (RfScrollClip
//    moves it off them), unless a scroll fade is drawn over the cut;
//  - hidden content: a scroll view that hides 16 or more units below with neither a scroll fade nor its
//    RfScrollClip's MORE cue drawn;
//  - whole items at the clip: an item (card, seat, list row, stepper, toast, error card, AR plate, plate) cut by a
//    scroll view's clip line or its RfScrollClip's top band, more than 10 units of it in view and 16 or
//    more hidden (an item taller than the view is cut on a line of its ink instead);
//  - the end: a list with no MORE cue at rest that moves 16 or more at its end, and a list that hid content
//    at rest whose end is not seen in the whole view (the band to its natural bottom);
//  - pinned headers: a team header inside a scroll view's content (it scrolls away with its seats);
//  - reasons: a disabled control with a reason (data-reason) that draws no line with that reason (its
//    sub-line, its list row's description or its own reason line);
//  - mirroring: in RTL a sample row of the gallery that sits where it sat left to right instead of mirrored;
//  - the bottom margin: on a page that is not a composed screen, content within 32 of the panel's bottom;
//  - right to left: a text field whose typed text starts at the left edge.
//  - the panel: text outside a scroll view that runs past the panel's edge (cut through its letters).
// Text clipped by an overflow-hidden box (an ellipsised name) is measured as drawn, inside the clip.
const fs = require('fs');
const path = require('path');
let playwright;
for (const p of [process.env.PLAYWRIGHT_MODULE, 'playwright', '/opt/node22/lib/node_modules/playwright']) {
  if (!p) continue;
  try { playwright = require(p); break; } catch (e) { /* next */ }
}
if (!playwright) { console.error('render_pages: playwright is not installed (npm i -g playwright)'); process.exit(2); }

// Runs in the page.
function audit(variant) {
  const out = { smallText: [], smallHit: [], layout: [] };
  // A scroll view's RfScrollClip: the first one after it in its parent, before the next scroll view.
  const clipOf = sv => {
    for (let n = sv.nextElementSibling; n; n = n.nextElementSibling) {
      if (n.classList.contains('unity-scroll-view')) return null;
      if (n.tagName.toLowerCase() === 'ut-rfscrollclip') return n;
    }
    return null;
  };
  // The bottom of the solid top band over the scroll view that holds e, while it is drawn: what passes
  // under it is hidden, as under the viewport's edge.
  const bandBottom = e => {
    const cc = e.closest('.unity-scroll-view__content-container');
    const c = cc && clipOf(cc.closest('.unity-scroll-view'));
    const band = c && c.querySelector(':scope > .rf-scrollclip__top');
    return band && getComputedStyle(band).display !== 'none' ? band.getBoundingClientRect().bottom : -Infinity;
  };
  // The box as drawn: cut to every overflow-hidden ancestor (a plate area squeezed to nothing at
  // LARGEST hides its plates; a scroll view's viewport clips its content) and to a scroll clip's top band.
  const drawn = e => {
    const r = e.getBoundingClientRect();
    let l = r.left, t = Math.max(r.top, bandBottom(e)), rt = r.right, b = r.bottom;
    for (let p = e.parentElement; p && p.id !== 'rf-panel'; p = p.parentElement) {
      if (getComputedStyle(p).overflow !== 'hidden' || p.tagName.toLowerCase() === 'ut-run') continue;
      const c = p.getBoundingClientRect();
      l = Math.max(l, c.left); t = Math.max(t, c.top); rt = Math.min(rt, c.right); b = Math.min(b, c.bottom);
    }
    return { left: l, top: t, right: rt, bottom: b, width: rt - l, height: b - t };
  };
  const visible = e => {
    if (!e || e.offsetParent === null) return false;
    for (let p = e; p && p.id !== 'rf-panel'; p = p.parentElement) {
      const cs = getComputedStyle(p);
      if (cs.display === 'none' || cs.visibility === 'hidden' || parseFloat(cs.opacity) === 0) return false;
    }
    const r = drawn(e);
    return r.width > 0.5 && r.height > 0.5;
  };
  const name = e => (e.className.split(' ').find(c => c.startsWith('rf-')) || e.tagName.toLowerCase());
  const short = e => `"${e.textContent.trim().replace(/\s+/g, ' ').slice(0, 22)}"`;
  const inter = (a, b, pad = 1) =>
    Math.min(a.right, b.right) - Math.max(a.left, b.left) > pad && Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top) > pad;
  const inside = (a, b, pad = 1) =>
    a.left >= b.left - pad && a.right <= b.right + pad && a.top >= b.top - pad && a.bottom <= b.bottom + pad;

  // 1. Text floor.
  const labels = [...document.querySelectorAll('ut-label')].filter(e => e.textContent.trim() && visible(e));
  // Gallery reference annotations (glyph names) are not game UI: rf-gal-ref skips the text floor.
  for (const e of labels) {
    if (e.closest('.rf-gal-ref')) continue;
    const f = parseFloat(getComputedStyle(e).fontSize);
    if (f < 31.99) out.smallText.push(`${f}px ${short(e)}`);
  }

  // 2. Hit floor: the union of the boxes that take picks.
  const controls = '.rf-btn, .rf-ibtn, .rf-toggle, .rf-seg__item, .rf-tab, .rf-btab, .rf-slider, .rf-field, ' +
                   '.rf-mode, .rf-weapon, .rf-lrow--toggle, .rf-seat';
  for (const e of document.querySelectorAll(controls)) {
    if (!visible(e)) continue;
    // Measured at rest: a pinned press sample is scaled 0.97 (rf-press-scale) only while the finger is down.
    const pressed = getComputedStyle(e).scale !== 'none';
    const was = [e.style.scale, e.style.transition];
    if (pressed) { e.style.transition = 'none'; e.style.scale = 'none'; }
    const r = e.getBoundingClientRect();
    let l = r.left, t = r.top, rt = r.right, b = r.bottom;
    for (const c of e.querySelectorAll(':scope > .rf-hit, :scope > .rf-hitband, :scope > .rf-btn__hit')) {
      if (getComputedStyle(c).display === 'none') continue;
      const cr = c.getBoundingClientRect();
      l = Math.min(l, cr.left); t = Math.min(t, cr.top); rt = Math.max(rt, cr.right); b = Math.max(b, cr.bottom);
    }
    if (pressed) { e.style.scale = was[0]; void e.getBoundingClientRect(); e.style.transition = was[1]; }
    const w = rt - l, h = b - t;
    if (Math.min(w, h) < 127.5) out.smallHit.push(`${name(e)} ${w.toFixed(0)}x${h.toFixed(0)}`);
  }

  // 3. Layout: text boxes measured on the glyph runs, not the label box.
  const comp = /^rf-(btn|ibtn|tag|seat|mode|weapon|ecard|toast|notice|thd|lrow|stepper|seg|tab|btab|dialog|topband|arplate__plate|pstep|stat|fieldc|plate|gal-detail|lvl)$/;
  const component = e => {
    for (let p = e.parentElement; p && p.id !== 'rf-panel'; p = p.parentElement)
      if ([...p.classList].some(c => comp.test(c))) return p;
    return null;
  };
  // Glyph runs as drawn: cut to every overflow-hidden box between the text and the panel.
  const clips = e => {
    const out = [];
    for (let p = e; p && p.id !== 'rf-panel'; p = p.parentElement)
      if (getComputedStyle(p).overflow === 'hidden' && p.tagName.toLowerCase() !== 'ut-run') out.push(p.getBoundingClientRect());
    const bb = bandBottom(e);
    if (bb > -Infinity) out.push({ left: -Infinity, right: Infinity, top: bb, bottom: Infinity });
    return out;
  };
  const textRects = e => {
    // Glyph runs only: one range per text node (a range over the label would also return the boxes
    // of its ut-run blocks, which are as wide as the label).
    const all = [];
    const walk = document.createTreeWalker(e, NodeFilter.SHOW_TEXT);
    // One range per word: a space draws nothing, and a browser hangs the space at a wrapped line's end
    // past the label's edge (in right-aligned text, past the row), where TextCore draws no glyph.
    for (let t = walk.nextNode(); t; t = walk.nextNode()) {
      if (t.parentElement.closest('ut-label') !== e) continue;
      for (const m of t.data.matchAll(/[^\s]+/gu)) {
        const range = document.createRange();
        range.setStart(t, m.index);
        range.setEnd(t, m.index + m[0].length);
        all.push(...range.getClientRects());
      }
    }
    const cs = clips(e);
    return all.map(r => {
      let l = r.left, t = r.top, rt = r.right, b = r.bottom;
      for (const c of cs) { l = Math.max(l, c.left); t = Math.max(t, c.top); rt = Math.min(rt, c.right); b = Math.min(b, c.bottom); }
      return { left: l, top: t, right: rt, bottom: b, width: rt - l, height: b - t };
    }).filter(r => r.width > 0.5 && r.height > 0.5);
  };
  const runs = labels.map(e => ({ e, rects: textRects(e), comp: component(e) }));
  for (const { e, rects, comp: c } of runs) {
    if (!c) continue;
    const cr = c.getBoundingClientRect();
    if (rects.some(r => !inside(r, cr, 2))) out.layout.push(`text out of ${name(c)}: ${short(e)}`);
  }
  // A word is never broken inside: TextCore breaks a word wider than its line between two letters
  // (STANDAR / D in a segment), and so does the preview (overflow-wrap: anywhere).
  for (const e of labels) {
    if (e.closest('.rf-gal-ref')) continue;
    const walk = document.createTreeWalker(e, NodeFilter.SHOW_TEXT);
    let prevTop = null, prevCh = ' ';
    for (let t = walk.nextNode(); t; t = walk.nextNode()) {
      if (t.parentElement.closest('ut-label') !== e) continue;
      const text = t.textContent;
      for (let i = 0; i < text.length; i++) {
        const ch = text[i];
        if (/\s/.test(ch)) { prevCh = ' '; continue; }
        const range = document.createRange();
        range.setStart(t, i); range.setEnd(t, i + 1);
        const r = range.getClientRects()[0];
        if (!r || r.width === 0) continue;
        if (prevTop !== null && r.top > prevTop + 2 && !/[\s\-\u2010-\u2014/\u00b7]/.test(prevCh)) {
          out.layout.push(`word broken inside: ${short(e)}`);
          i = text.length; break;
        }
        prevTop = r.top; prevCh = ch;
      }
    }
  }
  // No closing word stands alone that UiText.Keep joins (DECISIONS 110): in a paragraph of three or more
  // words whose last two hold at most 11 letters together (punctuation not counted), the last word never
  // starts a line of its own ("Aim at a synced / phone." had counted the period and was left apart).
  for (const e of labels) {
    if (e.closest('.rf-gal-ref')) continue;
    const text = e.textContent;
    const para = text.split('\n').pop();
    const words = para.split(/[\s\u00a0]+/).filter(w => w);
    if (words.length < 3) continue;
    const letters = (words[words.length - 2] + words[words.length - 1]).replace(/[^\p{L}\p{N}]/gu, '').length;
    if (letters > 11) continue;
    // the tops of the last word's first letter and the word before's last letter
    const nodes = [];
    const walk = document.createTreeWalker(e, NodeFilter.SHOW_TEXT);
    for (let t = walk.nextNode(); t; t = walk.nextNode()) if (t.parentElement.closest('ut-label') === e) nodes.push(t);
    const chars = [];
    for (const t of nodes) for (let i = 0; i < t.textContent.length; i++) chars.push([t, i, t.textContent[i]]);
    let k = chars.length - 1;
    while (k >= 0 && /[\s\u00a0]/.test(chars[k][2])) k--;
    while (k >= 0 && !/[\s\u00a0]/.test(chars[k][2])) k--;
    const first = k + 1;
    while (k >= 0 && /[\s\u00a0]/.test(chars[k][2])) k--;
    if (k < 0 || first >= chars.length) continue;
    // a line apart, not a few units (a bold digit in its own run sits a little lower on the same line)
    const box = ([t, i]) => { const r = document.createRange(); r.setStart(t, i); r.setEnd(t, i + 1); return r.getClientRects()[0] || null; };
    const a = box(chars[k]), b = box(chars[first]);
    if (a && b && b.top > a.top + 0.5 * a.height) out.layout.push(`closing word alone on its line: ${short(e)}`);
  }
  // A component inside another (a tag in a seat, a button in a card) stays inside it.
  for (const e of document.querySelectorAll('#rf-panel *')) {
    if (!visible(e) || ![...e.classList].some(c => comp.test(c))) continue;
    const c = component(e);
    const scrolled = e.closest('.unity-scroll-view__content-container');  // scrolled content is clipped, not out
    if (c && !(scrolled && c.contains(scrolled)) && !inside(e.getBoundingClientRect(), c.getBoundingClientRect(), 2))
      out.layout.push(`${name(e)} out of ${name(c)}`);
  }
  // An overlay (dialog, sheet) sits on its focus scrim over the screen: what it covers is not overlap.
  const layer = e => e.closest('.rf-dialog-layer, .rf-sheet-layer');
  const covered = (a, b) => layer(a) !== layer(b);
  for (let i = 0; i < runs.length; i++)
    for (let j = i + 1; j < runs.length; j++) {
      const a = runs[i], b = runs[j];
      if (a.e.contains(b.e) || b.e.contains(a.e) || covered(a.e, b.e)) continue;
      if (a.rects.some(ra => b.rects.some(rb => inter(ra, rb, 2))))
        out.layout.push(`text on text: ${short(a.e)} / ${short(b.e)}`);
    }
  const solids = [...document.querySelectorAll('.rf-ibtn, .rf-toggle, .rf-tag, .rf-btn, .rf-meter, .rf-slider__area, .rf-icon')]
    .filter(visible);
  for (const { e, rects } of runs)
    for (const s of solids) {
      if (s.contains(e) || e.contains(s) || covered(s, e)) continue;
      const sr = drawn(s);
      if (rects.some(r => inter(r, sr, 2))) { out.layout.push(`text on ${name(s)}${s.textContent.trim() ? ' ' + short(s) : ''}: ${short(e)}`); break; }
    }
  // 4. Chrome: the top band, and a composed screen's action bar and inset, stay clear of content. A
  // scroll view is checked as its viewport (its content is clipped to it).
  const chrome = [...document.querySelectorAll('.rf-gal-band, .rf-gal-chrome')].filter(visible);
  for (const e of document.querySelectorAll('#rf-panel *')) {
    if (!visible(e) || e.closest('.rf-gal-band, .rf-gal-chrome, .unity-scroll-view__content-container, .rf-dialog-layer, .rf-sheet-layer')) continue;
    const isComp = [...e.classList].some(c => comp.test(c)) || e.classList.contains('unity-scroll-view');
    if (!isComp) continue;
    const r = e.getBoundingClientRect();
    for (const c of chrome) {
      if (c.contains(e) || e.contains(c)) continue;
      if (inter(r, c.getBoundingClientRect(), 1)) { out.layout.push(`${name(e)} runs into ${name(c)}`); break; }
    }
  }
  // 5. AR plates on a composed screen stay in the room: never on a strip, a seat or another plate.
  const plates = [...document.querySelectorAll('.rf-gal-screen .rf-arplate__plate')].filter(visible);
  const solidsOnScreen = [...document.querySelectorAll('.rf-gal-screen .rf-plate, .rf-gal-screen .rf-seat, .rf-gal-screen .rf-thd')].filter(visible);
  for (let i = 0; i < plates.length; i++) {
    const pr = plates[i].getBoundingClientRect();
    for (const o of solidsOnScreen) if (inter(pr, o.getBoundingClientRect(), 1)) { out.layout.push(`AR plate ${short(plates[i])} on ${name(o)}`); break; }
    for (let j = i + 1; j < plates.length; j++)
      if (inter(pr, plates[j].getBoundingClientRect(), 1)) out.layout.push(`AR plate ${short(plates[i])} on AR plate ${short(plates[j])}`);
  }
  // 6. Clipping: a child partly visible inside an overflow-hidden box is a defect (a hidden kit's top
  // under a tag); a scroll view's viewport and a label's own text are not rows.
  for (const p of document.querySelectorAll('#rf-panel *')) {
    if (!visible(p)) continue;
    const tag = p.tagName.toLowerCase();
    if (tag === 'ut-label' || tag === 'ut-run' || p.closest('.unity-scroll-view')) continue;
    if (getComputedStyle(p).overflow !== 'hidden' || p.classList.contains('rf-gal-page') || p.classList.contains('rf-gal-plates-area')) continue;
    const r = p.getBoundingClientRect();
    for (const c of p.children) {
      if (!visible(c)) continue;
      const cr = c.getBoundingClientRect();
      if (inter(cr, r, 0.5) && !inside(cr, r, 1)) { out.layout.push(`${name(c)} partly clipped in ${name(p)}`); break; }
    }
  }
  if (variant === 'default') {
    for (const sv of document.querySelectorAll('.rf-gal-page .unity-scroll-view')) {
      // A scroll view with the fade is long by design (the licences): it says it scrolls.
      if (!visible(sv) || sv.parentElement.querySelector(':scope > ut-rfscrollfade')) continue;
      const vp = sv.querySelector('.unity-scroll-view__content-viewport'), cc = sv.querySelector('.unity-scroll-view__content-container');
      let bottom = -1e9;
      for (const c of cc.children) if (visible(c) || getComputedStyle(c).display !== 'none') bottom = Math.max(bottom, c.getBoundingClientRect().bottom);
      if (bottom - vp.getBoundingClientRect().bottom > 1) out.layout.push(`${name(sv)} hides a sample at DEFAULT (${(bottom - vp.getBoundingClientRect().bottom).toFixed(0)} below)`);
    }
    // 7. Names: a seat's name is whole at DEFAULT, except the captioned stress samples.
    for (const n of document.querySelectorAll('.rf-seat__name')) {
      if (!visible(n) || n.closest('.rf-gal-may-clip')) continue;
      const run = n.querySelector('ut-run') || n;
      if (run.scrollWidth > run.clientWidth + 1) out.layout.push(`seat name ellipsised at DEFAULT: ${short(n)}`);
    }
  }
  // 8. The scroll fade: only over hidden content, never over the accent primary.
  const accents = [...document.querySelectorAll('.rf-btn--primary')].filter(visible);
  for (const f of document.querySelectorAll('ut-rfscrollfade')) {
    if (getComputedStyle(f).visibility === 'hidden' || !visible(f)) continue;
    if (parseFloat(f.dataset.hidden || '0') < 16) out.layout.push(`scroll fade shown with ${f.dataset.hidden} hidden`);
    const fr = f.getBoundingClientRect();
    for (const a of accents) if (inter(fr, a.getBoundingClientRect(), 1)) { out.layout.push('scroll fade over the accent primary'); break; }
  }
  // 9. Scrollers: the default theme's scroller is never part of the design.
  for (const sv of document.querySelectorAll('.unity-scroll-view')) {
    if (visible(sv) && sv.dataset.scrollers) out.layout.push(`${name(sv)} shows a ${sv.dataset.scrollers === 'v' ? 'vertical' : 'horizontal'} scroller`);
  }
  // 10. The clip line: no glyph is cut through by a viewport's bottom edge (half-height letters).
  for (const sv of document.querySelectorAll('.unity-scroll-view')) {
    if (!visible(sv)) continue;
    const fade = sv.parentElement.querySelector(':scope > ut-rfscrollfade');
    if (fade && getComputedStyle(fade).visibility !== 'hidden' && visible(fade)) continue;
    const vp = sv.querySelector(':scope > .unity-scroll-view__content-viewport');
    if (!vp) continue;
    const vb = vp.getBoundingClientRect().bottom;
    let cut = null;
    for (const l of vp.querySelectorAll('ut-label, ut-rficon')) {
      if (l.tagName.toLowerCase() === 'ut-label' && !l.textContent.trim()) continue;
      let hidden = false;
      for (let p = l; p && p !== vp; p = p.parentElement) {
        const cs = getComputedStyle(p);
        if (cs.display === 'none' || cs.visibility === 'hidden' || parseFloat(cs.opacity) === 0) { hidden = true; break; }
      }
      if (hidden) continue;
      const rects = l.tagName.toLowerCase() === 'ut-label' ? [...l.querySelectorAll('ut-run')].flatMap(r => {
        const out = [], w = document.createTreeWalker(r, NodeFilter.SHOW_TEXT);
        for (let t = w.nextNode(); t; t = w.nextNode()) { const g = document.createRange(); g.selectNodeContents(t); out.push(...g.getClientRects()); }
        return out;
      }) : [l.getBoundingClientRect()];
      if (rects.some(r => r.height > 0.5 && r.top < vb - 1 && r.bottom > vb + 1)) { cut = l; break; }
    }
    if (cut) out.layout.push(`${name(sv)} cuts through ${cut.tagName.toLowerCase() === 'ut-label' ? short(cut) : 'a glyph'} at its clip line`);
  }
  // 12. Hidden content has a cue: a scroll view that hides 16 or more units below its viewport shows a
  // scroll fade or its RfScrollClip's MORE cue (whole rows hidden behind blank space read as "no more").
  for (const sv of document.querySelectorAll('.unity-scroll-view')) {
    if (!visible(sv)) continue;
    const vp = sv.querySelector(':scope > .unity-scroll-view__content-viewport');
    const cc = vp && vp.querySelector(':scope > .unity-scroll-view__content-container');
    if (!cc) continue;
    let bottom = -1e9;
    for (const c of cc.children) if (getComputedStyle(c).display !== 'none') bottom = Math.max(bottom, c.getBoundingClientRect().bottom);
    const hidden = bottom - vp.getBoundingClientRect().bottom;
    if (hidden < 16) continue;
    const clip = clipOf(sv);
    const cues = [...sv.parentElement.querySelectorAll(':scope > ut-rfscrollfade')];
    if (clip) cues.push(clip.querySelector(':scope > .rf-scrollclip__cue'));
    if (cues.some(f => getComputedStyle(f).visibility !== 'hidden' && visible(f))) continue;
    out.layout.push(`${name(sv)} hides ${hidden.toFixed(0)} below with no cue`);
  }
  // 13. Whole items at the clip (UiV2SnapshotTests asserts the same on the device's captures): an item
  // in view is whole, or shows at most 10 units of paint (the air under the top band), or hides less than
  // 16. Its paint is its box when it has a plate (a background), else its ink (a list row's padding and
  // hairline are blank). The region is the viewport less the top band while RfScrollClip draws it; an item
  // taller than the viewport less the cue's band (56) is cut on a line of its ink instead (rule 10).
  const ITEM = '.rf-mode, .rf-weapon, .rf-seat, .rf-lrow, .rf-stepper, .rf-toast, .rf-ecard, .rf-arplate, .rf-plate';
  const plated = e => { const c = getComputedStyle(e).backgroundColor.match(/[\d.]+/g); return c && (c.length < 4 || parseFloat(c[3]) > 0); };
  const paint = it => {
    if (plated(it)) return [it.getBoundingClientRect()];
    return [...it.querySelectorAll('ut-label, ut-rficon, .rf-toggle, .rf-seg, .rf-field, .rf-slider, .rf-btn, .rf-ibtn, .rf-tag, .rf-plate')]
      .filter(e => getComputedStyle(e).display !== 'none' && (e.tagName.toLowerCase() !== 'ut-label' || e.textContent.trim()))
      .map(e => e.getBoundingClientRect()).filter(r => r.height > 0.5);
  };
  for (const sv of document.querySelectorAll('.unity-scroll-view')) {
    if (!visible(sv)) continue;
    const vp = sv.querySelector(':scope > .unity-scroll-view__content-viewport');
    const cc = vp && vp.querySelector(':scope > .unity-scroll-view__content-container');
    if (!cc) continue;
    const vr = vp.getBoundingClientRect();
    const clip = clipOf(sv);
    const band = clip && clip.querySelector(':scope > .rf-scrollclip__top');
    const top = band && getComputedStyle(band).display !== 'none' ? band.getBoundingClientRect().bottom : vr.top;
    for (const it of cc.querySelectorAll(ITEM)) {
      if (it.parentElement.closest(ITEM)) continue;
      let gone = false;
      for (let p = it; p && p !== cc; p = p.parentElement) if (getComputedStyle(p).display === 'none') { gone = true; break; }
      if (gone) continue;
      const r = it.getBoundingClientRect();
      if (r.height > vr.height - 56 + 0.5) continue;
      const hiddenPart = r.height - Math.max(0, Math.min(r.bottom, vr.bottom) - Math.max(r.top, top));
      if (hiddenPart < 16) continue;
      const rs = paint(it);
      if (!rs.length) continue;
      const lo = Math.max(top, Math.min(...rs.map(q => q.top))), hi = Math.min(vr.bottom, Math.max(...rs.map(q => q.bottom)));
      const seen = rs.some(q => Math.min(q.bottom, vr.bottom) - Math.max(q.top, top) > 0.5) ? hi - lo : 0;
      if (seen > 10) out.layout.push(`${name(it)} ${short(it)} cut at the clip (${seen.toFixed(0)} of its paint in view, ${hiddenPart.toFixed(0)} hidden)`);
    }
  }
  // 13b. The end (UiV2SnapshotTests.Ends asserts the same on the device's captures): a list that shows all of
  // it at rest (no MORE cue) moves at its end no further than its lowest item's or text's foot below the view
  // (modes had padded a whole row and scrolled the selected mode under the band into blank space; then moved
  // 13 with every card in view, the foot of the cards' wrap taken for content), and a list that hid content
  // at rest shows its end in the
  // whole view, the band to its natural bottom, not in the rest clip with the cue's band left blank.
  for (const c of document.querySelectorAll('ut-rfscrollclip')) {
    let sv = c.previousElementSibling;
    while (sv && !sv.classList.contains('unity-scroll-view')) sv = sv.previousElementSibling;
    if (!sv || !visible(sv) || c.dataset.natural === undefined) continue;
    const vp = sv.querySelector(':scope > .unity-scroll-view__content-viewport');
    const off = vp.scrollTop || 0;
    if (off < 0.5) continue;
    if (c.dataset.hides !== '1') {
      const cc = vp.querySelector(':scope > .unity-scroll-view__content-container');
      const rest = vp.getBoundingClientRect().top - off;
      let foot = 0;
      const shownEl = e => {
        for (let p = e; p && p !== cc; p = p.parentElement) {
          const cs = getComputedStyle(p);
          if (cs.display === 'none' || cs.visibility === 'hidden' || parseFloat(cs.opacity) === 0) return false;
        }
        return true;
      };
      for (const e of cc.querySelectorAll(ITEM + ', ut-label')) {
        if (!shownEl(e) || (e.tagName.toLowerCase() === 'ut-label' && !e.textContent.trim())) continue;
        foot = Math.max(foot, e.getBoundingClientRect().bottom - rest);
      }
      const allowed = Math.max(0, foot - parseFloat(c.dataset.natural));
      if (off > allowed + 1) out.layout.push(`${name(sv)} showed all of it at rest yet moved ${off.toFixed(0)} at its end (its foot ${allowed.toFixed(0)} below the view)`);
      continue;
    }
    const view = vp.getBoundingClientRect().height;
    if (off >= vp.scrollHeight - vp.clientHeight - 0.5 && (c.dataset.atEnd !== '1' || Math.abs(view - parseFloat(c.dataset.natural)) > 2))
      out.layout.push(`${name(sv)} keeps its rest clip at its end (${view.toFixed(0)} of a ${parseFloat(c.dataset.natural).toFixed(0)} view)`);
  }
  // 14. A team header stays pinned over its seats: never inside the scroll view's content.
  for (const h of document.querySelectorAll('.rf-thd')) {
    if (visible(h) && h.closest('.unity-scroll-view__content-container')) out.layout.push(`team header ${short(h)} scrolls with its seats`);
  }
  // 15. A disabled control says why without a tap: its reason is drawn (its sub-line, its list row's
  // description, or the reason line after it).
  const norm = t => (t || '').replace(/[\u00a0\u2009\u202f]/g, ' ').replace(/\s+/g, ' ').trim().toUpperCase();
  for (const e of document.querySelectorAll('[data-reason]')) {
    if (!visible(e)) continue;
    const want = norm(e.dataset.reason);
    // a control alone on a plate has its reason line under the plate (RfReasonLine)
    const host = e.parentElement, plated = host.classList.contains('rf-plate') && host.children.length === 1;
    const scope = e.closest('ut-rflistrow') || (plated ? host.parentElement : host);
    const said = [...scope.querySelectorAll('ut-label')].some(l => visible(l) && (norm(l.textContent) === want || (e.contains(l) && l.dataset.subShort)));
    if (!said) out.layout.push(`disabled ${name(e)} does not say why ("${e.dataset.reason}")`);
  }
  // 16. The bottom margin: a page's content keeps 32 clear of the panel's bottom (a composed screen keeps
  // its own inset, rule 4).
  {
    const pb = document.getElementById('rf-panel').getBoundingClientRect().bottom;
    for (const pg of document.querySelectorAll('.rf-gal-page')) {
      if (!visible(pg) || pg.querySelector('.rf-gal-screen')) continue;
      for (const e of pg.querySelectorAll('.rf-plate, .rf-btn, .rf-seg, .rf-lrow, .rf-ecard, .rf-mode, .rf-weapon, .rf-seat, .rf-stepper, .unity-scroll-view, ut-label')) {
        if (!visible(e) || e.closest('.unity-scroll-view__content-container, .rf-dialog-layer, .rf-sheet-layer, .rf-gal-band')) continue;
        if (e.tagName.toLowerCase() === 'ut-label' && !e.textContent.trim()) continue;
        const b = drawn(e).bottom;
        if (b > pb - 32 + 1) { out.layout.push(`${name(e)} ${short(e)} within ${(pb - b).toFixed(0)} of the panel's bottom`); break; }
      }
    }
  }
  // 11. Right to left: typed text starts at the right edge.
  if (document.querySelector('.rf-v2.rtl')) {
    for (const l of document.querySelectorAll('.unity-base-text-field__input > ut-label')) {
      if (!l.textContent.trim() || !visible(l)) continue;
      const a = getComputedStyle(l).textAlign;
      if (a !== 'right' && a !== 'end') out.layout.push(`field text starts at the left in RTL: ${short(l)}`);
    }
  }
  const panel = document.getElementById('rf-panel').getBoundingClientRect();
  // Content scrolled inside a ScrollView may run past the panel: the viewport clips it, and the
  // viewport itself is checked as a whole.
  for (const e of document.querySelectorAll('.rf-btn, .rf-toast, .rf-ecard, .rf-mode, .rf-weapon, .rf-seat, .rf-lrow, .rf-dialog, .rf-topband, .unity-scroll-view')) {
    if (!visible(e) || e.closest('.unity-scroll-view__content-container')) continue;
    if (!inside(e.getBoundingClientRect(), panel, 1)) out.layout.push(`${name(e)} leaves the panel`);
  }
  // Text outside a scroll view stays on the panel whole: the panel's edge would cut its letters through.
  for (const l of document.querySelectorAll('ut-label')) {
    if (!l.textContent.trim() || l.closest('.unity-scroll-view__content-container') || !visible(l)) continue;
    if (!inside(l.getBoundingClientRect(), panel, 1)) out.layout.push(`${short(l)} runs off the panel`);
  }
  return out;
}

// Runs in the page, right to left only: a gallery sample row mirrors its left-to-right place in its parent
// (the inline strip kept its left edge in RTL). Measured with .rtl taken off and put back.
function mirror() {
  const root = document.querySelector('.rf-v2.rtl');
  if (!root) return [];
  const rows = [...document.querySelectorAll('.rf-gal-page:not(.rf-gal-page--hidden) .rf-gal-row')]
    .filter(e => e.offsetParent !== null && !e.closest('.rf-gal-screen, .rf-arplate, .rf-gal-at'));
  const place = () => rows.map(e => {
    const r = e.getBoundingClientRect(), p = e.parentElement.getBoundingClientRect();
    return { l: r.left - p.left, r: p.right - r.right, w: r.width };
  });
  const rtl = place();
  root.classList.remove('rtl');
  const ltr = place();
  root.classList.add('rtl');
  void root.getBoundingClientRect();
  const out = [];
  rows.forEach((e, k) => {
    const a = ltr[k], b = rtl[k];
    // a row as wide as its parent (or wider: the gallery rows' -32 for their last sample's gap) or centred
    // mirrors through its own row-reverse; one that hugs an edge must hug the other
    if (Math.abs(a.w - b.w) > 3 || (a.l <= 3 && a.r <= 3) || Math.abs(a.l - a.r) <= 3) return;
    if (Math.abs(b.l - a.r) > 3 || Math.abs(b.r - a.l) > 3)
      out.push(`${(e.className.split(' ').filter(c => c.startsWith('rf-')).join('.'))} not mirrored in RTL (left ${a.l.toFixed(0)} -> ${b.l.toFixed(0)})`);
  });
  return out;
}

(async () => {
  const jobs = JSON.parse(fs.readFileSync(process.argv[2], 'utf8'));
  const exe = process.env.CHROMIUM || undefined;
  const browser = await playwright.chromium.launch(exe ? { executablePath: exe } : {});
  let problems = 0;
  for (const j of jobs) {
    const page = await browser.newPage({ viewport: { width: j.width, height: j.height }, deviceScaleFactor: j.scale });
    await page.goto('file://' + j.html);
    await page.evaluate(() => document.fonts.ready);
    await page.evaluate(() => window.rfLayout && window.rfLayout());
    // The _end capture: scrolled to the end as UiV2SnapshotTests does; a page with nothing to scroll has none.
    if (j.end && !(await page.evaluate(() => window.rfScrollEnd && window.rfScrollEnd()))) { await page.close(); continue; }
    const report = await page.evaluate(audit, j.variant || 'default');
    if (!j.end) report.layout.push(...await page.evaluate(mirror));
    await page.screenshot({ path: j.png });
    await page.close();
    const issues = report.smallText.length + report.smallHit.length + report.layout.length;
    problems += issues;
    const counts = issues ? `  text<32: ${report.smallText.length} hit<128: ${report.smallHit.length} layout: ${report.layout.length}` : '';
    console.log(`${path.basename(j.png)}${counts}`);
    for (const s of report.smallText.slice(0, 5)) console.log('   text   ' + s);
    for (const s of report.smallHit.slice(0, 5)) console.log('   hit    ' + s);
    for (const s of report.layout.slice(0, 12)) console.log('   layout ' + s);
  }
  await browser.close();
  console.log(problems ? `${problems} issue(s)` : 'floors ok: text >= 32, hits >= 128; layout ok: no overflow or overlap');
  if (problems) process.exitCode = 3;
})().catch(e => { console.error(e); process.exit(1); });
