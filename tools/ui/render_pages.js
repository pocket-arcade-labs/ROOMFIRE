// Screenshots the pages tools/ui/uxml_preview.py wrote. Usage: node render_pages.js jobs.json
// Each job: {html, png, width, height, scale}; the viewport is the panel size and the device
// scale factor maps it back to the phone's pixels (2120x978 at 1080/978 = 2340x1080).
//
// Gates on every page (exit 3 when any page fails one):
//  - text at least 32 units;
//  - hit areas at least 128 units, measured on the boxes that really take picks (the control and
//    its rf-hit / rf-hitband children), never credited with the row around them;
//  - layout: text that runs out of its component, text that overlaps other text or a control it is
//    not part of, and components that leave the panel;
//  - chrome: content that runs into the persistent chrome: the top band, and on a composed screen
//    (rf-gal-chrome) the action bar and the home-indicator inset.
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
function audit() {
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
    const r = e.getBoundingClientRect();
    let l = r.left, t = r.top, rt = r.right, b = r.bottom;
    for (const c of e.querySelectorAll(':scope > .rf-hit, :scope > .rf-hitband, :scope > .rf-btn__hit')) {
      if (getComputedStyle(c).display === 'none') continue;
      const cr = c.getBoundingClientRect();
      l = Math.min(l, cr.left); t = Math.min(t, cr.top); rt = Math.max(rt, cr.right); b = Math.max(b, cr.bottom);
    }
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
  // A component inside another (a tag in a seat, a button in a card) stays inside it.
  for (const e of document.querySelectorAll('#rf-panel *')) {
    if (!visible(e) || ![...e.classList].some(c => comp.test(c))) continue;
    const c = component(e);
    const scrolled = e.closest('.unity-scroll-view__content-container');  // scrolled content is clipped, not out
    if (c && !(scrolled && c.contains(scrolled)) && !inside(e.getBoundingClientRect(), c.getBoundingClientRect(), 2))
      out.layout.push(`${name(e)} out of ${name(c)}`);
  }
  for (let i = 0; i < runs.length; i++)
    for (let j = i + 1; j < runs.length; j++) {
      const a = runs[i], b = runs[j];
      if (a.e.contains(b.e) || b.e.contains(a.e)) continue;
      if (a.rects.some(ra => b.rects.some(rb => inter(ra, rb, 2))))
        out.layout.push(`text on text: ${short(a.e)} / ${short(b.e)}`);
    }
  const solids = [...document.querySelectorAll('.rf-ibtn, .rf-toggle, .rf-tag, .rf-btn, .rf-meter, .rf-slider__area, .rf-icon')]
    .filter(visible);
  for (const { e, rects } of runs)
    for (const s of solids) {
      if (s.contains(e) || e.contains(s)) continue;
      const sr = drawn(s);
      if (rects.some(r => inter(r, sr, 2))) { out.layout.push(`text on ${name(s)}${s.textContent.trim() ? ' ' + short(s) : ''}: ${short(e)}`); break; }
    }
  // 4. Chrome: the top band, and a composed screen's action bar and inset, stay clear of content. A
  // scroll view is checked as its viewport (its content is clipped to it).
  const chrome = [...document.querySelectorAll('.rf-gal-band, .rf-gal-chrome')].filter(visible);
  for (const e of document.querySelectorAll('#rf-panel *')) {
    if (!visible(e) || e.closest('.rf-gal-band, .rf-gal-chrome, .unity-scroll-view__content-container')) continue;
    const isComp = [...e.classList].some(c => comp.test(c)) || e.classList.contains('unity-scroll-view');
    if (!isComp) continue;
    const r = e.getBoundingClientRect();
    for (const c of chrome) {
      if (c.contains(e) || e.contains(c)) continue;
      if (inter(r, c.getBoundingClientRect(), 1)) { out.layout.push(`${name(e)} runs into ${name(c)}`); break; }
    }
  }
  const panel = document.getElementById('rf-panel').getBoundingClientRect();
  // Content scrolled inside a ScrollView may run past the panel: the viewport clips it, and the
  // viewport itself is checked as a whole.
  for (const e of document.querySelectorAll('.rf-btn, .rf-toast, .rf-ecard, .rf-mode, .rf-weapon, .rf-seat, .rf-lrow, .rf-dialog, .rf-topband, .unity-scroll-view')) {
    if (!visible(e) || e.closest('.unity-scroll-view__content-container')) continue;
    if (!inside(e.getBoundingClientRect(), panel, 1)) out.layout.push(`${name(e)} leaves the panel`);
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
    const report = await page.evaluate(audit);
    await page.screenshot({ path: j.png });
    await page.close();
    const issues = report.smallText.length + report.smallHit.length + report.layout.length;
    problems += issues;
    const counts = issues ? `  text<32: ${report.smallText.length} hit<128: ${report.smallHit.length} layout: ${report.layout.length}` : '';
    console.log(`${path.basename(j.png)}${counts}`);
    for (const s of report.smallText.slice(0, 5)) console.log('   text   ' + s);
    for (const s of report.smallHit.slice(0, 5)) console.log('   hit    ' + s);
    for (const s of report.layout.slice(0, 8)) console.log('   layout ' + s);
  }
  await browser.close();
  console.log(problems ? `${problems} issue(s)` : 'floors ok: text >= 32, hits >= 128; layout ok: no overflow or overlap');
  if (problems) process.exitCode = 3;
})().catch(e => { console.error(e); process.exit(1); });
