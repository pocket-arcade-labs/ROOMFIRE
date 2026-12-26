// Comes before the page's own scripts while safari.py tries it: tells what goes wrong, notes what the fingers do and what is
// heard, and answers questions. It is no part of the page.
{
const tell = (what, said) => fetch(`told?${what}`, { method: 'POST', body: String(said).slice(0, 3000) }).catch(() => {});
const seen = self.seen = { at: [], most: 0, taken: 0, sounds: 0, frames: 0, sound: null };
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
addEventListener('touchcancel', e => { seen.taken += e.changedTouches.length; }, { capture: true, passive: true });
for (const name of ['AudioContext', 'webkitAudioContext']) {
  const Own = self[name];
  if (Own) self[name] = class extends Own { constructor(...how) { super(...how); seen.sound = this; } };
}
// Where safari.py puts two fingers at once: a part of the page with a name, clear of the game's buttons, and deaf itself.
addEventListener('DOMContentLoaded', () => {
  const part = document.body.appendChild(document.createElement('div'));
  part.setAttribute('role', 'img');
  part.setAttribute('aria-label', 'שתי אצבעות');
  part.style.cssText = 'position:fixed;inset:14% 15%;pointer-events:none';
});
const start = AudioBufferSourceNode.prototype.start;
AudioBufferSourceNode.prototype.start = function (...when) { seen.sounds++; return start.apply(this, when); };
const count = () => { seen.frames++; requestAnimationFrame(count); };
count();

const P = WebGL2RenderingContext.prototype, held = new WeakMap(), bound = {};
// What the game keeps in the graphics chip's memory, and the last things it asked of it: for when the phone takes the picture away.
const graphics = seen.graphics = { textures: 0, targets: 0, buffers: 0, programs: 0, left: 0, large: [], last: [] };
const MB = n => Math.round(n / 1e6);
const blocks = { 0: [4, 4], 1: [5, 4], 2: [5, 5], 3: [6, 5], 4: [6, 6], 5: [8, 5], 6: [8, 6], 7: [8, 8], 8: [10, 5], 9: [10, 6], 10: [10, 8], 11: [10, 10], 12: [12, 10], 13: [12, 12] };
const pixel = { 0x83f0: 0.5, 0x83f1: 0.5, 0x8c4d: 0.5, 0x83f3: 1, 0x8c4f: 1, 0x8229: 1, 0x822b: 2, 0x81a5: 2, 0x8d62: 2, 0x822d: 2, 0x881a: 8, 0x8814: 16, 0x822f: 4, 0x8d48: 1 }; // the others that a game asks for: 4
const bytes = (format, w, h, d = 1) => {
  const astc = format >= 0x93b0 && format <= 0x93bd ? blocks[format - 0x93b0] : format >= 0x93d0 && format <= 0x93dd ? blocks[format - 0x93d0] : null;
  return astc ? Math.ceil(w / astc[0]) * Math.ceil(h / astc[1]) * 16 * d : w * h * d * (pixel[format] ?? 4);
};
const keep = (kind, target, n, what) => {
  const thing = bound[target];
  if (!thing) return;
  graphics[kind] += n;
  held.set(thing, [kind, (held.get(thing)?.[1] ?? 0) + n]);
  if (n > 8e6) graphics.large.push(`${what} ${MB(n)} MB`);
};
const did = what => {
  const last = graphics.last, [name, times] = (last.at(-1) ?? '').split(' x');
  if (name === what) last[last.length - 1] = `${what} x${(+times || 1) + 1}`;
  else if (last.push(what) > 40) last.shift();
};
const also = (name, first) => { const own = P[name]; P[name] = function (...a) { first.apply(this, a); return own.apply(this, a); }; };
for (const name of ['bindTexture', 'bindBuffer', 'bindRenderbuffer']) also(name, (target, thing) => { bound[target] = thing; });
for (const name of ['deleteTexture', 'deleteBuffer', 'deleteRenderbuffer']) also(name, thing => {
  const [kind, n] = thing && held.get(thing) || [];
  if (kind) { graphics[kind] -= n; held.delete(thing); }
});
const levels = (count, format, w, h, d) => { let n = 0; for (let i = 0; i < count; i++) n += bytes(format, Math.max(1, w >> i), Math.max(1, h >> i), d); return n; };
also('texStorage2D', (t, count, f, w, h) => keep('textures', t, levels(count, f, w, h, t === 0x8513 ? 6 : 1), `${w}x${h} 0x${f.toString(16)}`));
also('texStorage3D', (t, count, f, w, h, d) => keep('textures', t, levels(count, f, w, h, d), `${w}x${h}x${d} 0x${f.toString(16)}`));
also('texImage2D', (t, level, f, w, h) => { if (h > 0) keep('textures', t, bytes(f, w, h), `${w}x${h} 0x${f.toString(16)}`); });
also('compressedTexImage2D', (t, level, f, w, h) => keep('textures', t, bytes(f, w, h), `${w}x${h} 0x${f.toString(16)}`));
also('renderbufferStorage', (t, f, w, h) => keep('targets', t, bytes(f, w, h), `target ${w}x${h}`));
also('renderbufferStorageMultisample', (t, s, f, w, h) => keep('targets', t, bytes(f, w, h) * Math.max(1, s), `target ${w}x${h} x${s}`));
also('bufferData', (t, d, use, from, n) => keep('buffers', t, n ?? (typeof d === 'number' ? d : d?.byteLength ?? 0), 'buffer')); // the engine hands over its whole memory, and which part of it
also('linkProgram', () => { graphics.programs++; });
for (const name of ['compileShader', 'linkProgram', 'getProgramParameter', 'texStorage2D', 'texStorage3D', 'texImage2D', 'texSubImage2D', 'texSubImage3D', 'compressedTexImage2D',
  'compressedTexSubImage2D', 'generateMipmap', 'blitFramebuffer', 'readPixels', 'finish', 'clear', 'clearBufferfv', 'drawArrays', 'drawElements', 'drawArraysInstanced', 'drawElementsInstanced'])
  also(name, () => did(name));
if (self.blockless) { // the Mac's graphics driver ends at the first thing that is drawn with a uniform block (safari.py)
  const blocks = new WeakMap();
  let program = null;
  also('useProgram', p => { program = p; });
  for (const name of ['drawArrays', 'drawElements', 'drawArraysInstanced', 'drawElementsInstanced']) {
    const own = P[name];
    P[name] = function (...a) {
      if (program && !blocks.has(program)) blocks.set(program, this.getProgramParameter(program, this.ACTIVE_UNIFORM_BLOCKS) > 0);
      if (blocks.get(program)) graphics.left++; else own.apply(this, a);
    };
  }
}
seen.picture = () => {
  const { textures, targets, buffers, programs, left, large, last } = graphics;
  return `textures ${MB(textures)} MB, targets ${MB(targets)} MB, buffers ${MB(buffers)} MB, ${programs} programs, ${left} draws left out; the large ones: ${large.join(', ')}; last: ${last.join(', ')}`;
};
addEventListener('webglcontextlost', e => tell('lost', `${e.statusMessage || 'no reason given'}; ${seen.picture()}`), true);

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
