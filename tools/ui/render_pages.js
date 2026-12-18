// Screenshots the pages tools/ui/uxml_preview.py wrote. Usage: node render_pages.js jobs.json
// Each job: {html, png, width, height, scale}; the viewport is the panel size and the device
// scale factor maps it back to the phone's pixels (2120x978 at 1080/978 = 2340x1080).
// Also checks the floors on every page: hit areas of controls at least 128 and text at least 32;
// exits 3 when any page misses one.
const fs = require('fs');
const path = require('path');
let playwright;
for (const p of [process.env.PLAYWRIGHT_MODULE, 'playwright', '/opt/node22/lib/node_modules/playwright']) {
  if (!p) continue;
  try { playwright = require(p); break; } catch (e) { /* next */ }
}
if (!playwright) { console.error('render_pages: playwright is not installed (npm i -g playwright)'); process.exit(2); }

(async () => {
  const jobs = JSON.parse(fs.readFileSync(process.argv[2], 'utf8'));
  const exe = process.env.CHROMIUM || undefined;
  const browser = await playwright.chromium.launch(exe ? { executablePath: exe } : {});
  let problems = 0;
  for (const j of jobs) {
    const page = await browser.newPage({ viewport: { width: j.width, height: j.height }, deviceScaleFactor: j.scale });
    await page.goto('file://' + j.html);
    await page.evaluate(() => document.fonts.ready);
    const report = await page.evaluate(() => {
      const out = { smallText: [], smallHit: [] };
      for (const e of document.querySelectorAll('ut-label')) {
        const cs = getComputedStyle(e);
        if (!e.textContent.trim() || e.offsetParent === null) continue;
        const fs = parseFloat(cs.fontSize);
        if (fs < 31.99) out.smallText.push(`${fs}px "${e.textContent.trim().slice(0, 24)}"`);
      }
      const hits = '.rf-btn, .rf-ibtn, .rf-toggle, .rf-seg__item, .rf-tab, .rf-slider, .rf-field, .rf-mode, .rf-weapon, .rf-lrow';
      for (const e of document.querySelectorAll(hits)) {
        if (e.offsetParent === null) continue;
        const r = e.getBoundingClientRect();
        let w = r.width, h = r.height;
        for (const c of e.querySelectorAll(':scope > .rf-hit, :scope > .rf-btn__hit')) {
          if (getComputedStyle(c).display === 'none') continue;
          const cr = c.getBoundingClientRect();
          w = Math.max(w, cr.width); h = Math.max(h, cr.height);
        }
        // sliders, segmented controls and toggles take hits across their 128 row
        const row = e.closest('.rf-lrow, .rf-stepper');
        if (row) h = Math.max(h, row.getBoundingClientRect().height);
        if (Math.min(w, h) < 127.5) out.smallHit.push(`${e.className.split(' ').find(c => c.startsWith('rf-'))} ${w.toFixed(0)}x${h.toFixed(0)}`);
      }
      return out;
    });
    await page.screenshot({ path: j.png });
    await page.close();
    const issues = report.smallText.length + report.smallHit.length;
    problems += issues;
    console.log(`${path.basename(j.png)}${issues ? `  text<32: ${report.smallText.length} hit<128: ${report.smallHit.length}` : ''}`);
    for (const s of report.smallText.slice(0, 5)) console.log('   text ' + s);
    for (const s of report.smallHit.slice(0, 5)) console.log('   hit  ' + s);
  }
  await browser.close();
  console.log(problems ? `${problems} floor issue(s)` : 'floors ok: text >= 32, hits >= 128');
  if (problems) process.exitCode = 3;
})().catch(e => { console.error(e); process.exit(1); });
