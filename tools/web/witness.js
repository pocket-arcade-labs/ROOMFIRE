// Comes before the page's own scripts while safari.py tries it: tells what goes wrong, notes what the fingers do and what is
// heard, and answers questions. It is no part of the page.
{
const tell = (what, said) => fetch(`told?${what}`, { method: 'POST', body: String(said).slice(0, 3000) }).catch(() => {});
const seen = self.seen = { at: [], most: 0, sounds: 0, frames: 0, sound: null };
for (const kind of ['error', 'warn']) {
  const own = console[kind];
  console[kind] = (...all) => { own.apply(console, all); tell(kind, all.map(a => a?.stack ? `${a}\n${a.stack}` : a).join(' ')); };
}
addEventListener('error', e => tell('error', `${e.message} ${e.filename}:${e.lineno}`));
addEventListener('unhandledrejection', e => tell('error', e.reason?.stack ?? e.reason));
addEventListener('touchstart', e => {
  seen.most = Math.max(seen.most, e.touches.length);
  seen.at = Array.from({ length: e.touches.length }, (_, i) => [e.touches[i].clientX, e.touches[i].clientY]);
}, { capture: true, passive: true });
for (const name of ['AudioContext', 'webkitAudioContext']) {
  const Own = self[name];
  if (Own) self[name] = class extends Own { constructor(...how) { super(...how); seen.sound = this; } };
}
const start = AudioBufferSourceNode.prototype.start;
AudioBufferSourceNode.prototype.start = function (...when) { seen.sounds++; return start.apply(this, when); };
const count = () => { seen.frames++; requestAnimationFrame(count); };
count();

(async () => {
  for (;;) {
    const [, number, asked] = (await fetch('ask').then(reply => reply.text(), () => '')).match(/^(\d+) ([^]*)$/) ?? [];
    if (!asked) { await new Promise(on => setTimeout(on, 200)); continue; }
    let said;
    try { said = JSON.stringify(await (0, eval)(asked)) ?? 'null'; } catch (e) { said = JSON.stringify(`threw ${e}`); }
    await fetch(`answer?${number}`, { method: 'POST', body: said }).catch(() => {});
  }
})();
tell('page', `${innerWidth}x${innerHeight} at ${devicePixelRatio}, ${navigator.userAgent}`);
}
