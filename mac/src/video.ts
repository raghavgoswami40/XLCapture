// A video in the editor: play it, choose a part with the green (start) and red (end) markers, then keep only that
// part or cut it out. The result is a new file next to the original; the original is never changed.
//
// The new file is made by playing the chosen parts once and recording them again, so it takes as long as the parts
// last. That needs nothing beyond the app itself.
import { el, xl } from './api';
import { icon } from './icons';

const MIMES = ['video/mp4;codecs=avc1.640028,mp4a.40.2', 'video/mp4;codecs=avc1,mp4a.40.2', 'video/mp4;codecs=avc1,opus', 'video/mp4', 'video/webm;codecs=vp9,opus', 'video/webm'];
const fmt = (s: number) => {
  if (!isFinite(s)) s = 0;
  const m = Math.floor(s / 60), r = s - m * 60;
  return `${m}:${r.toFixed(1).padStart(4, '0')}`;
};
const once = (t: EventTarget, ev: string) => new Promise<void>((r) => t.addEventListener(ev, () => r(), { once: true }));

/** Recorded videos (WebM especially) may not say how long they are until the end has been read. */
async function realDuration(v: HTMLVideoElement) {
  if (v.readyState < 1) await once(v, 'loadedmetadata');
  if (isFinite(v.duration) && v.duration > 0) return v.duration;
  v.currentTime = 1e101;
  await once(v, 'timeupdate');
  const d = v.duration;
  v.currentTime = 0;
  await once(v, 'seeked');
  return isFinite(d) ? d : 0;
}

export interface PlayerHost { say(text: string): void; open(path: string): void }

export function player(path: string, url: string, host: PlayerHost) {
  const v = el('video', { crossOrigin: 'anonymous', src: url, preload: 'auto', playsInline: true } as Partial<HTMLVideoElement>);
  let length = 0, a = 0, b = 0, busy = false;

  const playBtn = el('button', { cls: 'btn icon primary', title: 'Play (Space)' }, icon('play', 16));
  const time = el('span', { cls: 'time' }, '0:00.0 / 0:00.0');
  const range = el('div', { cls: 'range' });
  const head = el('div', { cls: 'head' });
  const mIn = el('div', { cls: 'marker in', title: 'Start of the part (I)' });
  const mOut = el('div', { cls: 'marker out', title: 'End of the part (O)' });
  const line = el('div', { cls: 'timeline', title: 'Click to move the playhead' }, range, mIn, mOut, head);
  const partLabel = el('span', { cls: 'time' });
  const keepBtn = el('button', { cls: 'btn', title: 'Make a new video of only the part between the markers' }, icon('keep', 16), 'Keep only this part');
  const cutBtn = el('button', { cls: 'btn', title: 'Make a new video without the part between the markers' }, icon('scissors', 16), 'Cut this part out');
  const frameBtn = el('button', { cls: 'btn quiet', title: 'Save the frame under the playhead as a picture, and open it' }, icon('frame', 16), 'Frame to picture');
  const revealBtn = el('button', { cls: 'btn quiet', title: 'Show in Finder' }, icon('folder', 16));
  const screenBox = el('div', { cls: 'screen' }, v);
  const root = el('div', { cls: 'player' },
    screenBox,
    el('div', { cls: 'controls' },
      line,
      el('div', { cls: 'line' }, playBtn, time, el('span', { css: 'flex:1' }), partLabel, keepBtn, cutBtn, frameBtn, revealBtn),
    ),
  );

  const pos = (t: number) => `${length ? (t / length) * 100 : 0}%`;
  const paint = () => {
    head.style.left = pos(v.currentTime);
    mIn.style.left = pos(a); mOut.style.left = pos(b);
    range.style.left = pos(a); range.style.width = `${length ? ((b - a) / length) * 100 : 0}%`;
    time.textContent = `${fmt(v.currentTime)} / ${fmt(length)}`;
    partLabel.textContent = `Part ${fmt(a)} to ${fmt(b)}`;
    playBtn.replaceChildren(icon(v.paused ? 'play' : 'pause', 16));
    const whole = a <= 0.05 && b >= length - 0.05;
    keepBtn.disabled = busy || whole; cutBtn.disabled = busy || whole;
  };
  realDuration(v).then((d) => { length = d; a = 0; b = d; paint(); });
  v.addEventListener('timeupdate', paint); v.addEventListener('play', paint); v.addEventListener('pause', paint);
  let raf = 0;
  const loop = () => { paint(); if (!v.paused) raf = requestAnimationFrame(loop); };
  v.addEventListener('play', () => { raf = requestAnimationFrame(loop); });

  const toggle = () => { if (busy) return; if (v.paused) { if (v.currentTime >= length - 0.05) v.currentTime = 0; v.play(); } else v.pause(); };
  playBtn.onclick = toggle;
  screenBox.onclick = toggle;

  const timeAt = (clientX: number) => { const r = line.getBoundingClientRect(); return Math.max(0, Math.min(length, ((clientX - r.left) / r.width) * length)); };
  const drag = (onMove: (t: number) => void) => (e: PointerEvent) => {
    if (busy || !length) return;
    e.preventDefault(); e.stopPropagation();
    const move = (ev: PointerEvent) => { onMove(timeAt(ev.clientX)); paint(); };
    move(e);
    const up = () => { window.removeEventListener('pointermove', move); window.removeEventListener('pointerup', up); };
    window.addEventListener('pointermove', move); window.addEventListener('pointerup', up);
  };
  line.onpointerdown = drag((t) => { v.currentTime = t; });
  mIn.onpointerdown = drag((t) => { a = Math.min(t, b - 0.1); v.currentTime = a; });
  mOut.onpointerdown = drag((t) => { b = Math.max(t, a + 0.1); v.currentTime = b; });

  const exportParts = async (parts: [number, number][], what: string) => {
    if (busy) return;
    busy = true; v.pause(); paint();
    const bar = el('progress', { max: 1, value: 0 });
    const cover = el('div', { cls: 'busy' }, el('div', { cls: 'box' }, el('p', {}, `${what}... this takes as long as the new video lasts.`), bar));
    root.append(cover);
    try {
      const { blob, ext } = await rerecord(url, parts, (p) => { bar.value = p; });
      const file = await xl.saveVideo({ bytes: new Uint8Array(await blob.arrayBuffer()), from: path, ext });
      host.say(`Saved as ${file.split(/[\\/]/).pop()}. The original is unchanged.`);
      host.open(file);
    } catch (e) {
      host.say(`The new video could not be made: ${(e as Error).message}`);
    } finally {
      busy = false; cover.remove(); paint();
    }
  };
  keepBtn.onclick = () => exportParts([[a, b]], 'Keeping only this part');
  cutBtn.onclick = () => exportParts([[0, a], [b, length]].filter(([x, y]) => y - x > 0.05) as [number, number][], 'Cutting this part out');
  frameBtn.onclick = async () => {
    const c = el('canvas', { width: v.videoWidth, height: v.videoHeight });
    c.getContext('2d')!.drawImage(v, 0, 0);
    const blob = await new Promise<Blob | null>((r) => c.toBlob(r, 'image/png'));
    if (!blob) return;
    const name = `${path.split(/[\\/]/).pop()!.replace(/\.[^.]+$/, '')} frame ${fmt(v.currentTime).replace(':', '.')}`;
    const file = await xl.newPicture({ bytes: new Uint8Array(await blob.arrayBuffer()), name });
    host.open(file);
  };
  revealBtn.onclick = () => xl.reveal(path);

  const key = (e: KeyboardEvent) => {
    if (busy || (e.target as HTMLElement).tagName === 'INPUT') return;
    const step = e.shiftKey ? 1 : 1 / 30;
    if (e.key === ' ') { e.preventDefault(); toggle(); }
    else if (e.key === 'ArrowLeft') { v.pause(); v.currentTime = Math.max(0, v.currentTime - step); }
    else if (e.key === 'ArrowRight') { v.pause(); v.currentTime = Math.min(length, v.currentTime + step); }
    else if (e.key.toLowerCase() === 'i') { a = Math.min(v.currentTime, b - 0.1); paint(); }
    else if (e.key.toLowerCase() === 'o') { b = Math.max(v.currentTime, a + 0.1); paint(); }
    else return;
    paint();
  };
  window.addEventListener('keydown', key);

  return {
    root,
    destroy() { window.removeEventListener('keydown', key); cancelAnimationFrame(raf); v.pause(); v.removeAttribute('src'); v.load(); },
  };
}

/** Plays the parts once and records them into one new video. */
async function rerecord(url: string, parts: [number, number][], progress: (p: number) => void) {
  const v = el('video', { crossOrigin: 'anonymous', src: url, preload: 'auto', playsInline: true } as Partial<HTMLVideoElement>);
  await realDuration(v);
  const c = el('canvas', { width: v.videoWidth & ~1, height: v.videoHeight & ~1 });
  const ctx = c.getContext('2d', { alpha: false })!;
  const draw = () => ctx.drawImage(v, 0, 0, c.width, c.height);
  const ac = new AudioContext();
  await ac.resume();
  const dest = ac.createMediaStreamDestination();
  ac.createMediaElementSource(v).connect(dest);               // heard only by the recorder, not the speakers
  const stream = new MediaStream([...c.captureStream(30).getVideoTracks(), ...dest.stream.getAudioTracks()]);
  const mime = MIMES.find((m) => MediaRecorder.isTypeSupported(m)) ?? '';
  const rec = new MediaRecorder(stream, { mimeType: mime || undefined, videoBitsPerSecond: 8_000_000 });
  const chunks: Blob[] = [];
  rec.ondataavailable = (e) => { if (e.data.size) chunks.push(e.data); };
  const timer = setInterval(draw, 1000 / 30);
  const total = parts.reduce((n, [x, y]) => n + (y - x), 0);
  let done = 0;
  try {
    for (const [x, y] of parts) {
      v.currentTime = x; await once(v, 'seeked'); draw();
      if (rec.state === 'inactive') rec.start(500); else rec.resume();
      await v.play();
      await new Promise<void>((resolve) => {
        const t = setInterval(() => {
          progress(Math.min(1, (done + Math.max(0, v.currentTime - x)) / total));
          if (v.currentTime >= y - 0.02 || v.ended) { clearInterval(t); v.pause(); resolve(); }
        }, 15);
      });
      draw(); rec.pause(); done += y - x;
    }
    const stopped = once(rec, 'stop');
    rec.stop();
    await stopped;
  } finally {
    clearInterval(timer); ac.close(); v.removeAttribute('src'); v.load();
  }
  return { blob: new Blob(chunks, { type: mime || 'video/webm' }), ext: mime.startsWith('video/mp4') ? 'mp4' : 'webm' };
}
