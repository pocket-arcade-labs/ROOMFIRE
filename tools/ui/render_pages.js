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
//    the panel;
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
  // The box as drawn: cut to every overflow-hidden ancestor (a plate area squeezed to nothing at
  // LARGEST hides its plates; a scroll view's viewport clips its content).
  const drawn = e => {
    const r = e.getBoundingClientRect();
    let l = r.left, t = r.top, rt = r.right, b = r.bottom;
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
    return out;
  };
  const textRects = e => {
    // Glyph runs only: one range per text node (a range over the label would also return the boxes
    // of its ut-run blocks, which are as wide as the label).
    const all = [];
    const walk = document.createTreeWalker(e, NodeFilter.SHOW_TEXT);
    for (let t = walk.nextNode(); t; t = walk.nextNode()) {
      if (t.parentElement.closest('ut-label') !== e) continue;
      const range = document.createRange();
      range.selectNodeContents(t);
      all.push(...range.getClientRects());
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
      // A scroll view with the fade is long by design (the licences, a detail panel): it says it scrolls.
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
    const cues = [...sv.parentElement.querySelectorAll(':scope > ut-rfscrollfade, :scope > ut-rfscrollclip')];
    if (cues.some(f => getComputedStyle(f).visibility !== 'hidden' && visible(f))) continue;
    out.layout.push(`${name(sv)} hides ${hidden.toFixed(0)} below with no cue`);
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
    const report = await page.evaluate(audit, j.variant || 'default');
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
