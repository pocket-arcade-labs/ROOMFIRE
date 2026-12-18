#!/usr/bin/env node
// Plays a Motion.uss transition on a uxml_preview page and captures it at fixed times.
// Usage: node filmstrip.js jobs.json   (written by tools/ui/filmstrip.py)
// Each job: { html, width, height, scale, scenario, times: [ms...], prefix }. Writes prefix_<t>.png.
// The page does what RfMotion does: an entrance adds the move class with .rf-m--off under an inline
// transition-duration and -delay of 0 (the away state lands at once), lets one style pass happen, then drops
// both so the element travels; an exit adds the exit class with .rf-m--off. Every CSS transition is
// then paused and sought with the Web Animations API, so each frame is exact, not a timing guess.
'use strict';
const fs = require('fs');

let playwright = null;
for (const p of [process.env.PLAYWRIGHT_MODULE, 'playwright', '/opt/node22/lib/node_modules/playwright',
                 '/opt/node-tools/node_modules/playwright']) {
  if (!p) continue;
  try { playwright = require(p); break; } catch (e) { /* next */ }
}
if (!playwright) { console.error('filmstrip: playwright is not installed (npm i -g playwright)'); process.exit(2); }

// Runs in the page: starts the scenario, pauses its transitions at 0 and returns the clip rect.
function start(scenario) {
  const q = (sel, root = document) => root.querySelector(sel);
  const page = name => q(`[data-name="page-${name}"]`);
  const flush = e => void getComputedStyle(e).opacity;
  const pad = (r, m) => ({ x: Math.max(0, r.left - m), y: Math.max(0, r.top - m), width: r.width + 2 * m, height: r.height + 2 * m });
  // A style pass after each change: the transition exists only once the style system has seen it.
  const enter = (e, cls) => {
    Object.assign(e.style, { transitionDuration: '0s', transitionDelay: '0s' }); e.classList.add(cls, 'rf-m--off'); flush(e);
    Object.assign(e.style, { transitionDuration: '', transitionDelay: '' }); e.classList.remove('rf-m--off'); flush(e);
  };
  const exit = (e, cls) => { e.classList.add(cls, 'rf-m--off'); flush(e); };
  // Screens: the lobby body leaves while the armoury body arrives in the same place.
  const swap = (outCls, inCls) => {
    const lobby = page('lobby');
    const from = q('.rf-gal-body', lobby);
    const to = q('.rf-gal-body', page('armoury'));
    const r = from.getBoundingClientRect(), pr = lobby.getBoundingClientRect();
    Object.assign(from.style, { position: 'absolute', left: `${r.left - pr.left}px`, top: `${r.top - pr.top}px` });
    lobby.appendChild(to);
    flush(to);
    exit(from, outCls);
    enter(to, inCls);
    return pad(lobby.getBoundingClientRect(), 0);
  };
  let clip;
  switch (scenario) {
    case 'push': clip = swap('rf-m--push-out', 'rf-m--push-in'); break;
    case 'pop': clip = swap('rf-m--pop-out', 'rf-m--pop-in'); break;
    case 'dialog': {
      const card = q('.rf-gal-dialog .rf-dialog', page('contrast'));
      enter(card, 'rf-m--dialog');
      clip = pad(q('.rf-gal-dialog', page('contrast')).getBoundingClientRect(), 0);
      break;
    }
    case 'sheet': {
      // The pause sheet RfGalleryHost opens in the motion stage: a plate on the stage's end edge.
      const stage = q('[data-name="motion-stage"]', page('motion'));
      const sheet = document.createElement('div');
      sheet.className = 'ut rf-plate rf-gal-sheet';
      Object.assign(sheet.style, { position: 'absolute', right: '0px', top: '0px', bottom: '0px' });
      const title = document.createElement('div');
      title.className = 'ut rf-t-ctitle';
      title.textContent = 'THE MATCH KEEPS RUNNING';
      sheet.appendChild(title);
      stage.appendChild(sheet);
      flush(sheet);
      enter(sheet, 'rf-m--sheet');
      clip = pad(stage.getBoundingClientRect(), 0);
      break;
    }
    case 'toast': {
      const toast = q('.rf-toast', page('tags'));
      toast.classList.add('rf-toast--from'); flush(toast); toast.classList.remove('rf-toast--from'); flush(toast);
      clip = pad(toast.getBoundingClientRect(), 40);
      break;
    }
    case 'snap': {
      const br = q('.rf-seat .rf-br', page('lobby'));
      br.classList.add('rf-br--from'); flush(br); br.classList.remove('rf-br--from'); flush(br);
      clip = pad(br.parentElement.getBoundingClientRect(), 48);
      break;
    }
    case 'join': {
      const seat = [...page('lobby').querySelectorAll('.rf-seat')][1];
      enter(seat, 'rf-m--join');
      clip = pad(seat.getBoundingClientRect(), 24);
      break;
    }
    default: throw new Error('unknown scenario ' + scenario);
  }
  const anims = document.getAnimations();
  for (const a of anims) { a.pause(); a.currentTime = 0; }
  window.__rfAnims = anims;
  return { clip, count: anims.length };
}

(async () => {
  const jobs = JSON.parse(fs.readFileSync(process.argv[2], 'utf8'));
  const exe = process.env.CHROMIUM || undefined;
  const browser = await playwright.chromium.launch(exe ? { executablePath: exe } : {});
  for (const j of jobs) {
    const pg = await browser.newPage({ viewport: { width: j.width, height: j.height }, deviceScaleFactor: j.scale });
    await pg.goto('file://' + j.html);
    await pg.evaluate(() => document.fonts.ready);
    const { clip, count } = await pg.evaluate(start, j.scenario);
    for (const t of j.times) {
      await pg.evaluate(ms => { for (const a of window.__rfAnims) a.currentTime = ms; }, t);
      await pg.screenshot({ path: `${j.prefix}_${t}.png`, clip });
    }
    console.log(`${j.scenario}${j.variant ? ' (' + j.variant + ')' : ''}: ${count} transition(s), ${j.times.length} frames`);
    await pg.close();
  }
  await browser.close();
})().catch(e => { console.error(e); process.exit(1); });
