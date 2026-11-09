// A video in the editor, laid out like the Windows video editor: the picture on top, the timeline under it with the clips, the transitions between
// them and the zoom-n-pan animations, and a panel on the right. Split the video, take parts out, put a transition on a cut, add a zoom that ends at the
// playhead and set where it zooms to on a replica of the screen. The result is a new file next to the original; the original is never changed.
//
// The new file is made by playing the edited video once and recording it again, so it takes as long as the new video lasts. That needs nothing
// beyond the app itself.
import { el, xl } from './api';
import { icon } from './icons';
import { CursorTrack, drawCursor, fxOf, type Fx } from './cursor';

const MIMES = ['video/mp4;codecs=avc1.640028,mp4a.40.2', 'video/mp4;codecs=avc1,mp4a.40.2', 'video/mp4;codecs=avc1,opus', 'video/mp4', 'video/webm;codecs=vp9,opus', 'video/webm'];
const fmt = (s: number) => {
  if (!isFinite(s)) s = 0;
  const m = Math.floor(s / 60), r = s - m * 60;
  return `${m}:${r.toFixed(1).padStart(4, '0')}`;
};
const once = (t: EventTarget, ev: string) => new Promise<void>((r) => t.addEventListener(ev, () => r(), { once: true }));
const clamp = (v: number, lo: number, hi: number) => Math.max(lo, Math.min(hi, v));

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

// ---- the edit: clips played one after another, transitions across the cuts, zoom-n-pan animations on the edited timeline

export interface Clip { a: number; b: number }                                            // a stretch of the original video (seconds)
export interface Trans { kind: string; len: number }                                      // across the cut after a clip, centred on it
export interface Zoom { at: number; len: number; scale: number; cx: number; cy: number; ease: string }
export interface Edit { clips: Clip[]; trans: (Trans | null)[]; zooms: Zoom[]; cursor?: Fx }

export const EASE_CODES = ['eioe', 'linr', 'esIn', 'esOt', 'eios', 'bnce', 'sprg'];
export const EASE_NAMES = ['Exponential in-out', 'Linear', 'Ease in', 'Ease out', 'Smooth in-out', 'Bounce', 'Spring'];
export const TRANS_KINDS: [string, string][] = [['fade', 'Fade'], ['wipe', 'Wipe'], ['slide-left', 'Slide from left'], ['slide-right', 'Slide from right'], ['slide-up', 'Slide up'], ['zoom', 'Zoom']];
export const DEFAULT_TRANS = 1.0, DEFAULT_ZOOM = 1.0;

/** how far an animation has got (0 to 1) after `p` of its length: Camtasia's eioe (the default), linear, ease in or out, smooth, bounce and spring */
export function ease(code: string, p: number) {
  p = clamp(p, 0, 1); if (p <= 0 || p >= 1) return p;
  switch (code) {
    case 'linr': return p;
    case 'esIn': return p * p * p;
    case 'esOt': return 1 - (1 - p) ** 3;
    case 'eios': return -(Math.cos(Math.PI * p) - 1) / 2;
    case 'bnce': { const n = 7.5625, d = 2.75; if (p < 1 / d) return n * p * p; if (p < 2 / d) { p -= 1.5 / d; return n * p * p + 0.75; } if (p < 2.5 / d) { p -= 2.25 / d; return n * p * p + 0.9375; } p -= 2.625 / d; return n * p * p + 0.984375; }
    case 'sprg': return 1 - Math.exp(-6 * p) * Math.cos(p * Math.PI * 3.5);
    default: return p < 0.5 ? 2 ** (20 * p - 10) / 2 : (2 - 2 ** (-20 * p + 10)) / 2;
  }
}

export const starts = (e: Edit) => { let t = 0; return e.clips.map((c) => { const s = t; t += c.b - c.a; return s; }); };
export const totalOf = (e: Edit) => e.clips.reduce((n, c) => n + (c.b - c.a), 0);
const dur = (c: Clip) => c.b - c.a;
/** the longest a transition on cut `j` can be: half of it goes into each clip */
export const maxTrans = (e: Edit, j: number) => Math.max(0.1, 2 * Math.min(dur(e.clips[j]), dur(e.clips[j + 1])));
/** where a zoom starts and ends, once the animations before and after it are accounted for */
export const zoomState = (zooms: Zoom[], t: number) => {
  // the visible window (left/top edge and width, as fractions of the picture) moves in a straight line, so a zoom is a true zoom about one fixed
  // point: zooming in on the right edge grows outwards from it at once, rather than zooming into the middle and then sliding across
  const win = (z: { scale: number; cx: number; cy: number }) => { const w = 1 / Math.max(1, z.scale); return { w, l: clamp(z.cx, w / 2, 1 - w / 2) - w / 2, t: clamp(z.cy, w / 2, 1 - w / 2) - w / 2 }; };
  const back = (v: { w: number; l: number; t: number }) => ({ scale: 1 / v.w, cx: v.l + v.w / 2, cy: v.t + v.w / 2 });
  let s = { w: 1, l: 0, t: 0 };
  for (const z of [...zooms].sort((x, y) => x.at - y.at)) {
    if (t < z.at) break;
    const to = win(z);
    if (t >= z.at + z.len || z.len <= 0) { s = to; continue; }
    const k = ease(z.ease, (t - z.at) / z.len);
    return back({ w: s.w + (to.w - s.w) * k, l: s.l + (to.l - s.l) * k, t: s.t + (to.t - s.t) * k });
  }
  return back(s);
};

export interface Layer { clip: number; src: number; weight: number }
/** what is on screen at output time `t`: one clip, or the two clips either side of a cut while a transition runs */
export function layersAt(e: Edit, t: number, mediaLen: number): { layers: Layer[]; kind: string | null; p: number } {
  const st = starts(e), n = e.clips.length; t = clamp(t, 0, totalOf(e));
  for (let j = 0; j < n - 1; j++) {
    const tr = e.trans[j]; if (!tr) continue;
    const T = st[j + 1], L = Math.min(tr.len, maxTrans(e, j));
    if (t >= T - L / 2 && t < T + L / 2) {
      const p = (t - (T - L / 2)) / L;
      return { layers: [{ clip: j, src: clamp(e.clips[j].b + (t - T), 0, mediaLen), weight: 1 - p }, { clip: j + 1, src: clamp(e.clips[j + 1].a + (t - T), 0, mediaLen), weight: p }], kind: tr.kind, p };
    }
  }
  let i = n - 1; for (let k = 0; k < n; k++) if (t < st[k] + dur(e.clips[k])) { i = k; break; }
  return { layers: [{ clip: i, src: clamp(e.clips[i].a + (t - st[i]), 0, mediaLen), weight: 1 }], kind: null, p: 0 };
}

// ---- editing the edit (all of these keep the transitions and zooms in step)

const cloneEdit = (e: Edit): Edit => JSON.parse(JSON.stringify(e));
/** take the stretch [x, y] of the edited timeline out; what follows moves up. Zooms inside it go, those after it move up with it. */
export function cutRange(e: Edit, x: number, y: number) {
  x = Math.max(0, x); y = Math.min(totalOf(e), y); if (y - x < 0.01) return;
  const st = starts(e), frags: { c: Clip; p: number }[] = [];
  e.clips.forEach((c, i) => {
    const s0 = st[i], en = s0 + dur(c);
    if (en <= x || s0 >= y) frags.push({ c: { ...c }, p: i });
    else { if (s0 < x) frags.push({ c: { a: c.a, b: c.a + (x - s0) }, p: i }); if (en > y) frags.push({ c: { a: c.a + (y - s0), b: c.b }, p: i }); }
  });
  const trans: (Trans | null)[] = [];
  for (let k = 1; k < frags.length; k++) {                  // a transition stays only between two clips that were next to each other, both still whole at the cut
    const f1 = frags[k - 1], f2 = frags[k];
    trans.push(f2.p === f1.p + 1 && f1.c.b === e.clips[f1.p].b && f2.c.a === e.clips[f2.p].a ? e.trans[f1.p] ?? null : null);
  }
  const w = y - x;
  e.zooms = e.zooms.filter((z) => z.at + z.len <= x || z.at >= y).map((z) => (z.at >= y ? { ...z, at: z.at - w } : z));
  e.clips = frags.map((f) => f.c); e.trans = trans;
}
/** the clip under time `t` is cut in two there; false when that is too close to an edge */
export function splitAt(e: Edit, t: number) {
  const st = starts(e);
  for (let i = 0; i < e.clips.length; i++) {
    const c = e.clips[i], s = st[i];
    if (t > s + 0.05 && t < s + dur(c) - 0.05) { const m = c.a + (t - s); e.clips.splice(i, 1, { a: c.a, b: m }, { a: m, b: c.b }); e.trans.splice(i, 0, null); return true; }
  }
  return false;
}

// ---- drawing

/** draws what is on screen onto `scene` (full size): the clip, or the two clips of a transition */
function composeScene(g: CanvasRenderingContext2D, W: number, H: number, frames: HTMLVideoElement[], kind: string | null, p: number) {
  g.globalAlpha = 1; g.fillStyle = '#000'; g.fillRect(0, 0, W, H);
  const ok = (v: HTMLVideoElement | undefined) => !!v && v.readyState >= 2 && v.videoWidth > 0;
  if (!frames.length) return;
  if (ok(frames[0])) g.drawImage(frames[0], 0, 0, W, H);
  if (frames.length < 2 || !kind || !ok(frames[1])) return;
  const b = frames[1];
  g.save();
  switch (kind) {
    case 'wipe': g.beginPath(); g.rect(0, 0, W * p, H); g.clip(); g.drawImage(b, 0, 0, W, H); break;
    case 'slide-left': g.drawImage(b, -(1 - p) * W, 0, W, H); break;
    case 'slide-right': g.drawImage(b, (1 - p) * W, 0, W, H); break;
    case 'slide-up': g.drawImage(b, 0, (1 - p) * H, W, H); break;
    case 'zoom': { const s = 0.5 + 0.5 * p; g.globalAlpha = p; g.drawImage(b, W * (1 - s) / 2, H * (1 - s) / 2, W * s, H * s); break; }
    default: g.globalAlpha = p; g.drawImage(b, 0, 0, W, H);                       // a fade is a straight mix
  }
  g.restore();
}
/** XL-Capture's pointer, highlight and click rings, from the path the recorder kept, at the time of the clip that shows most */
function paintCursor(g: CanvasRenderingContext2D, W: number, H: number, track: CursorTrack | null, fx: Fx | undefined, layers: Layer[]) {
  if (!track || !fx || !layers.length) return;
  const top = layers.reduce((a, b) => (b.weight > a.weight ? b : a));
  drawCursor(g, W, H, track, top.src, fx);
}
/** the part of the scene a zoom shows */
const viewOf = (W: number, H: number, z: { scale: number; cx: number; cy: number }) => {
  const s = Math.max(1, z.scale), w = W / s, h = H / s;
  return { x: clamp(z.cx * W - w / 2, 0, W - w), y: clamp(z.cy * H - h / 2, 0, H - h), w, h };
};

/** two copies of the video, one for each side of a cut, kept at the right place for the edited timeline */
class Rig {
  decks: { v: HTMLVideoElement; key: number }[];
  constructor(url: string, public mediaLen: number, public ac?: AudioContext, public dest?: MediaStreamAudioDestinationNode) {
    this.decks = [0, 1].map(() => {
      const v = el('video', { crossOrigin: 'anonymous', src: url, preload: 'auto', playsInline: true } as Partial<HTMLVideoElement>);
      return { v, key: -1 };
    });
    this.gains = this.decks.map((d) => { if (!ac || !dest) return null; const g = ac.createGain(); ac.createMediaElementSource(d.v).connect(g); g.connect(dest); return g; });
  }
  gains: (GainNode | null)[];
  private volume(i: number, w: number) { const d = this.decks[i]; if (this.gains[i]) this.gains[i]!.gain.value = w; else { d.v.volume = clamp(w, 0, 1); d.v.muted = w <= 0.001; } }
  /** put the decks where output time `t` needs them; returns the video to draw for each layer */
  frame(e: Edit, t: number, playing: boolean) {
    const L = layersAt(e, t, this.mediaLen), used = new Set<number>(), out: HTMLVideoElement[] = [];
    for (const lay of L.layers) {
      let i = this.decks.findIndex((d, k) => d.key === lay.clip && !used.has(k)); if (i < 0) i = this.decks.findIndex((_d, k) => !used.has(k));
      used.add(i); const d = this.decks[i], v = d.v;
      d.key = lay.clip;
      const drift = Math.abs(v.currentTime - lay.src);
      if (drift > (playing ? 0.3 : 0.015) && v.readyState >= 1) v.currentTime = lay.src;
      const atEnd = lay.src >= this.mediaLen - 0.03;
      if (playing && !atEnd) { if (v.paused) void v.play().catch(() => {}); } else if (!v.paused) v.pause();
      this.volume(i, playing ? lay.weight : 0);
      out.push(v);
    }
    // the other deck waits at the start of what comes next
    const spare = this.decks.findIndex((_d, k) => !used.has(k));
    if (spare >= 0) {
      const st = starts(e), d = this.decks[spare];
      let nextKey = -1, at = 0;
      for (let j = 0; j < e.clips.length - 1; j++) { const T = st[j + 1], half = e.trans[j] ? Math.min(e.trans[j]!.len, maxTrans(e, j)) / 2 : 0; if (T - half > t && T - half - t < 1.5) { nextKey = j + 1; at = Math.max(0, e.clips[j + 1].a - half); break; } }
      if (nextKey >= 0) { if (d.key !== nextKey || Math.abs(d.v.currentTime - at) > 0.05) { d.key = nextKey; if (d.v.readyState >= 1) d.v.currentTime = at; } if (!d.v.paused) d.v.pause(); }
      else if (!d.v.paused) d.v.pause();
      this.volume(spare, 0);
    }
    return { frames: out, kind: L.kind, p: L.p, layers: L.layers };
  }
  stop() { for (const d of this.decks) { d.v.pause(); d.v.removeAttribute('src'); d.v.load(); } }
}

// ---- the replica of the screen for zooming and panning: drag the frame to pan, drag a corner or use the wheel to zoom, click outside to centre there
function zoomPanBox(onBegin: () => void, onChange: (s: { scale: number; cx: number; cy: number }) => void, onDone: () => void) {
  const canvas = el('canvas', { cls: 'zpimg' });
  const frame = el('div', { cls: 'zpframe', title: 'Drag to pan. Drag a corner or use the wheel to zoom.' }, el('i', { cls: 'h tl' }), el('i', { cls: 'h tr' }), el('i', { cls: 'h bl' }), el('i', { cls: 'h br' }));
  const box = el('div', { cls: 'zpbox' }, canvas, frame);
  let st = { scale: 1, cx: 0.5, cy: 0.5 }, aspect = 16 / 9;
  const place = () => {
    const s = Math.max(1, st.scale), w = 1 / s, h = 1 / s;
    const x = clamp(st.cx - w / 2, 0, 1 - w), y = clamp(st.cy - h / 2, 0, 1 - h);
    frame.style.left = `${x * 100}%`; frame.style.top = `${y * 100}%`; frame.style.width = `${w * 100}%`; frame.style.height = `${h * 100}%`;
    frame.classList.toggle('whole', s <= 1.001);
  };
  const centreOf = (x: number, y: number, s: number) => { const w = 1 / s; return { cx: clamp(x, w / 2, 1 - w / 2), cy: clamp(y, w / 2, 1 - w / 2) }; };
  const at = (e: PointerEvent) => { const r = box.getBoundingClientRect(); return { x: clamp((e.clientX - r.left) / r.width, 0, 1), y: clamp((e.clientY - r.top) / r.height, 0, 1) }; };
  let drag: null | { kind: 'pan' | 'size'; dx: number; dy: number } = null, began = false;
  const begin = () => { if (!began) { began = true; onBegin(); } };
  box.onpointerdown = (e) => {
    e.preventDefault(); box.setPointerCapture(e.pointerId);
    const p = at(e), tgt = e.target as HTMLElement;
    if (tgt.classList.contains('h')) { drag = { kind: 'size', dx: 0, dy: 0 }; return; }
    if (tgt === frame) { drag = { kind: 'pan', dx: p.x - st.cx, dy: p.y - st.cy }; return; }
    begin(); st = { ...st, ...centreOf(p.x, p.y, st.scale) }; place(); onChange({ ...st }); drag = { kind: 'pan', dx: 0, dy: 0 };      // a click outside the frame centres it there
  };
  box.onpointermove = (e) => {
    if (!drag) return;
    const p = at(e); begin();
    if (drag.kind === 'pan') st = { ...st, ...centreOf(p.x - drag.dx, p.y - drag.dy, st.scale) };
    else { const half = Math.max(Math.abs(p.x - st.cx), Math.abs(p.y - st.cy), 0.05); const s = clamp(0.5 / half, 1, 6); st = { scale: s, ...centreOf(st.cx, st.cy, s) }; }
    place(); onChange({ ...st });
  };
  box.onpointerup = () => { if (drag) { drag = null; if (began) onDone(); began = false; } };
  box.onwheel = (e) => { e.preventDefault(); begin(); const s = clamp(st.scale * (e.deltaY < 0 ? 1.08 : 1 / 1.08), 1, 6); st = { scale: s, ...centreOf(st.cx, st.cy, s) }; place(); onChange({ ...st }); clearTimeout(wheelEnd); wheelEnd = window.setTimeout(() => { onDone(); began = false; }, 250); };
  let wheelEnd = 0;
  return {
    root: box, canvas,
    set(s: { scale: number; cx: number; cy: number }, a: number) { st = { ...s }; if (a !== aspect) { aspect = a; } box.style.aspectRatio = String(aspect); place(); },
  };
}

export interface PlayerHost { say(text: string): void; open(path: string): void }

export function player(path: string, url: string, host: PlayerHost) {
  // the edit, its history and what is chosen
  let e: Edit = { clips: [{ a: 0, b: 0 }], trans: [], zooms: [] };
  let mediaLen = 0, t = 0, playing = false, busy = false, markA = 0, markB = 0;
  let sel: { kind: 'clip' | 'trans' | 'zoom' | 'cursor'; i: number } | null = null;
  let track: CursorTrack | null = null, src = url;               // the pointer's path, when the recording has one (then `src` is the copy without the pointer)
  const undo: string[] = [], redo: string[] = [];
  const stamp = () => JSON.stringify(e);
  const push = () => { undo.push(stamp()); if (undo.length > 100) undo.shift(); redo.length = 0; };
  const restore = (from: string[], to: string[]) => { if (!from.length) return; to.push(stamp()); e = JSON.parse(from.pop()!); sel = null; markA = 0; markB = totalOf(e); paint(); };

  // ---- the picture
  const screenCanvas = el('canvas', { cls: 'vcanvas' });
  const sg = screenCanvas.getContext('2d', { alpha: false })!;
  const scene = document.createElement('canvas');
  const scg = scene.getContext('2d', { alpha: false })!;
  const screenBox = el('div', { cls: 'screen' }, screenCanvas);
  let rig: Rig | null = null;
  let drawQueued = 0;
  const requestDraw = () => { if (!drawQueued) drawQueued = requestAnimationFrame(() => { drawQueued = 0; render(); }); };

  // ---- the side panel
  const side = el('div', { cls: 'vside' });
  // ---- the timeline
  const ruler = el('div', { cls: 'vruler' });
  const clipTrack = el('div', { cls: 'vtrack clips' });
  const zoomTrack = el('div', { cls: 'vtrack zooms' });
  const head = el('div', { cls: 'vhead' });
  const mIn = el('div', { cls: 'vmark in', title: 'Start of the part (I)' }), mOut = el('div', { cls: 'vmark out', title: 'End of the part (O)' });
  const tl = el('div', { cls: 'vtl' }, ruler, clipTrack, zoomTrack, mIn, mOut, head);

  // ---- the buttons
  const playBtn = el('button', { cls: 'btn icon primary', title: 'Play (Space)' }, icon('play', 16));
  const time = el('span', { cls: 'time' }, '0:00.0 / 0:00.0');
  const partLabel = el('span', { cls: 'time part' });
  const splitBtn = el('button', { cls: 'btn', title: 'Split the clip at the playhead (S)' }, icon('split', 16), 'Split');
  const delBtn = el('button', { cls: 'btn', title: 'Delete the chosen clip, transition or zoom (Delete)' }, icon('trash', 16), 'Delete');
  const transBtn = el('button', { cls: 'btn', title: 'Put a transition on the cut nearest the playhead' }, icon('layers', 16), 'Transition', icon('chevronDown', 14));
  const zoomBtn = el('button', { cls: 'btn', title: 'Add a zoom-n-pan animation that ends at the playhead' }, icon('zoomin', 16), 'Zoom-n-Pan');
  const cursorBtn = el('button', { cls: 'btn', title: "Change the pointer: show or hide it, its highlight and its click rings", hidden: true } as Partial<HTMLButtonElement>, icon('select', 16), 'Cursor');
  const undoBtn = el('button', { cls: 'btn icon quiet', title: 'Undo (⌘Z)' }, icon('undo', 16)), redoBtn = el('button', { cls: 'btn icon quiet', title: 'Redo (⇧⌘Z)' }, icon('redo', 16));
  const keepBtn = el('button', { cls: 'btn', title: 'Make a new video of only the part between the markers' }, icon('keep', 16), 'Keep only this part');
  const cutBtn = el('button', { cls: 'btn', title: 'Take the part between the markers out of the video' }, icon('scissors', 16), 'Cut this part out');
  const exportBtn = el('button', { cls: 'btn primary', title: 'Make a new video from this edit' }, icon('save', 16), 'Export video');
  const frameBtn = el('button', { cls: 'btn quiet', title: 'Save the frame under the playhead as a picture, and open it' }, icon('frame', 16), 'Frame to picture');
  const revealBtn = el('button', { cls: 'btn quiet', title: 'Show in Finder' }, icon('folder', 16));
  const bar = el('div', { cls: 'vbar' }, splitBtn, delBtn, transBtn, zoomBtn, cursorBtn, el('span', { cls: 'sep' }), undoBtn, redoBtn, el('span', { css: 'flex:1' }), exportBtn);
  const root = el('div', { cls: 'player' }, screenBox, side, el('div', { cls: 'controls' }, bar, tl, el('div', { cls: 'line' }, playBtn, time, el('span', { css: 'flex:1' }), partLabel, keepBtn, cutBtn, frameBtn, revealBtn)));

  // ---- drawing the picture
  function render() {
    if (!rig || !mediaLen) return;
    const d = rig.decks[0].v, W = d.videoWidth || 1280, H = d.videoHeight || 720;
    if (screenCanvas.width !== W || screenCanvas.height !== H) { screenCanvas.width = W; screenCanvas.height = H; scene.width = W; scene.height = H; }
    const f = rig.frame(e, t, playing);
    composeScene(scg, W, H, f.frames, f.kind, f.p); paintCursor(scg, W, H, track, e.cursor, f.layers);
    const z = zoomState(e.zooms, t), v = viewOf(W, H, z);
    sg.drawImage(scene, v.x, v.y, v.w, v.h, 0, 0, W, H);
    if (zp && sel?.kind === 'zoom') { const c = zp.canvas, r = W / H; const cw = 320; if (c.width !== cw) { c.width = cw; c.height = Math.round(cw / r); } c.getContext('2d')!.drawImage(scene, 0, 0, c.width, c.height); }
  }
  const frameCanvas = () => { render(); const c = el('canvas', { width: screenCanvas.width, height: screenCanvas.height }); c.getContext('2d')!.drawImage(screenCanvas, 0, 0); return c; };

  // ---- the timeline
  const total = () => totalOf(e);
  const px = (sec: number) => `${total() ? (sec / total()) * 100 : 0}%`;
  const secAt = (clientX: number) => { const r = tl.getBoundingClientRect(); return clamp(((clientX - r.left) / r.width) * total(), 0, total()); };
  function paintTimeline() {
    const st = starts(e);
    ruler.replaceChildren();
    const step = total() > 120 ? 30 : total() > 40 ? 10 : total() > 12 ? 5 : 1;
    for (let s = 0; s <= total() + 1e-6; s += step) ruler.append(el('span', { cls: 'tick', css: `left:${px(s)}` }, fmt(s).replace(/\.0$/, '')));
    clipTrack.replaceChildren(); zoomTrack.replaceChildren();
    e.clips.forEach((c, i) => {
      const b = el('div', { cls: 'vclip', css: `left:${px(st[i])};width:${px(dur(c))}`, title: `Clip ${i + 1}: ${fmt(c.a)} to ${fmt(c.b)} of the original` }, el('b', {}, `Clip ${i + 1}`), el('span', { cls: 'edge l' }), el('span', { cls: 'edge r' }));
      b.dataset.kind = 'clip'; b.dataset.i = String(i); b.setAttribute('aria-selected', String(sel?.kind === 'clip' && sel.i === i));
      (b.querySelector('.l') as HTMLElement).dataset.kind = 'trimL'; (b.querySelector('.r') as HTMLElement).dataset.kind = 'trimR';
      (b.querySelector('.l') as HTMLElement).dataset.i = (b.querySelector('.r') as HTMLElement).dataset.i = String(i);
      clipTrack.append(b);
    });
    e.trans.forEach((tr, j) => {
      if (!tr) return;
      const L = Math.min(tr.len, maxTrans(e, j)), T = st[j + 1];
      const b = el('div', { cls: 'vtrans', css: `left:${px(T - L / 2)};width:${px(L)}`, title: `${TRANS_KINDS.find((k) => k[0] === tr.kind)?.[1] ?? 'Transition'}, ${L.toFixed(1)} s. Drag its edge to change the length.` }, el('b', {}, TRANS_KINDS.find((k) => k[0] === tr.kind)?.[1] ?? tr.kind), el('span', { cls: 'edge r' }));
      b.dataset.kind = 'trans'; b.dataset.i = String(j); b.setAttribute('aria-selected', String(sel?.kind === 'trans' && sel.i === j));
      (b.querySelector('.r') as HTMLElement).dataset.kind = 'transEdge'; (b.querySelector('.r') as HTMLElement).dataset.i = String(j);
      clipTrack.append(b);
    });
    e.zooms.forEach((z, i) => {
      const b = el('div', { cls: 'vzoom', css: `left:${px(z.at)};width:${px(z.len)}`, title: `Zoom to ${Math.round(z.scale * 100)}%. Drag to move it; drag an end to change how long it takes.` }, el('b', {}, `${Math.round(z.scale * 100)}%`), el('span', { cls: 'zh l' }), el('span', { cls: 'zh r' }));
      b.dataset.kind = 'zoom'; b.dataset.i = String(i); b.setAttribute('aria-selected', String(sel?.kind === 'zoom' && sel.i === i));
      (b.querySelector('.l') as HTMLElement).dataset.kind = 'zoomL'; (b.querySelector('.r') as HTMLElement).dataset.kind = 'zoomR';
      (b.querySelector('.l') as HTMLElement).dataset.i = (b.querySelector('.r') as HTMLElement).dataset.i = String(i);
      zoomTrack.append(b);
    });
    head.style.left = px(t); mIn.style.left = px(markA); mOut.style.left = px(markB);
  }

  // pointer: choose, scrub, trim, move and stretch
  tl.onpointerdown = (ev) => {
    if (busy) return;
    const tgt = ev.target as HTMLElement, kind = tgt.dataset.kind ?? '', i = Number(tgt.dataset.i ?? -1);
    ev.preventDefault(); tl.setPointerCapture(ev.pointerId);
    const x0 = secAt(ev.clientX);
    // drags: `first` runs once, when the pointer really moves (that is when the edit goes on the undo list); the side panel is rebuilt when it ends
    const move = (fn: (s: number) => void, first?: () => void) => {
      let started = false;
      const m = (e2: PointerEvent) => { const s = secAt(e2.clientX); if (!started) { if (Math.abs(s - x0) < 0.02) return; started = true; first?.(); } fn(s); paint(false); };
      const up = () => { tl.removeEventListener('pointermove', m); tl.removeEventListener('pointerup', up); if (started) paint(); };
      tl.addEventListener('pointermove', m); tl.addEventListener('pointerup', up);
    };
    if (kind === 'trimL' || kind === 'trimR') {
      sel = { kind: 'clip', i }; const c0 = { ...e.clips[i] }, st = starts(e)[i];
      move((s) => { const d = s - (kind === 'trimL' ? st : st + dur(c0)); const c = e.clips[i]; if (kind === 'trimL') c.a = clamp(c0.a + d, 0, c0.b - 0.1); else c.b = clamp(c0.b + d, c0.a + 0.1, mediaLen); markB = Math.min(markB, total()); }, push);
      paint(); return;
    }
    if (kind === 'transEdge') {
      sel = { kind: 'trans', i }; const T = starts(e)[i + 1];
      move((s) => { e.trans[i]!.len = clamp(2 * Math.abs(s - T), 0.1, maxTrans(e, i)); }, push); paint(); return;
    }
    if (kind === 'zoomL' || kind === 'zoomR' || kind === 'zoom') {
      sel = { kind: 'zoom', i }; const z0 = { ...e.zooms[i] }, others = e.zooms.filter((_z, k) => k !== i);
      const lo = Math.max(0, ...others.filter((o) => o.at + o.len <= z0.at + 1e-6).map((o) => o.at + o.len)), hi = Math.min(total(), ...others.filter((o) => o.at >= z0.at + z0.len - 1e-6).map((o) => o.at));
      move((s) => {
        const z = e.zooms[i];
        if (kind === 'zoomL') { const end = z0.at + z0.len, at = clamp(s, lo, end - 0.1); z.at = at; z.len = end - at; }
        else if (kind === 'zoomR') z.len = clamp(s - z0.at, 0.1, hi - z0.at);
        else z.at = clamp(z0.at + (s - x0), lo, hi - z0.len);
      }, push);
      paint(); return;
    }
    if (kind === 'trans') { sel = { kind: 'trans', i }; paint(); return; }
    sel = kind === 'clip' ? { kind: 'clip', i } : null;            // a click on a clip chooses it; anywhere on the timeline moves the playhead there, and dragging scrubs
    pause(); t = x0; paint();
    move((s) => { t = s; });
  };
  mIn.onpointerdown = (ev) => { if (busy) return; ev.preventDefault(); ev.stopPropagation(); tl.setPointerCapture(ev.pointerId); const m = (e2: PointerEvent) => { markA = Math.min(secAt(e2.clientX), markB - 0.1); t = markA; pause(); paint(); }; const up = () => { tl.removeEventListener('pointermove', m); tl.removeEventListener('pointerup', up); }; tl.addEventListener('pointermove', m); tl.addEventListener('pointerup', up); };
  mOut.onpointerdown = (ev) => { if (busy) return; ev.preventDefault(); ev.stopPropagation(); tl.setPointerCapture(ev.pointerId); const m = (e2: PointerEvent) => { markB = Math.max(secAt(e2.clientX), markA + 0.1); t = markB; pause(); paint(); }; const up = () => { tl.removeEventListener('pointermove', m); tl.removeEventListener('pointerup', up); }; tl.addEventListener('pointermove', m); tl.addEventListener('pointerup', up); };

  // ---- the panel on the right
  let zp: ReturnType<typeof zoomPanBox> | null = null;
  const field = (label: string, ctl: HTMLElement) => el('div', { cls: 'vrow' }, el('label', {}, label), ctl);
  function paintSide() {
    zp = null;
    const kids: HTMLElement[] = [];
    if (sel?.kind === 'zoom' && e.zooms[sel.i]) {
      const z = e.zooms[sel.i], i = sel.i;
      const box = zoomPanBox(() => push(), (s) => { Object.assign(e.zooms[i], s); scaleOut.textContent = `${Math.round(s.scale * 100)}%`; scaleIn.value = String(Math.round(s.scale * 100)); t = clamp(t, z.at + z.len, total()); requestDraw(); paintTimelineOnly(); }, () => paint());
      zp = box; box.set(z, (screenCanvas.width || 16) / (screenCanvas.height || 9));
      const scaleIn = el('input', { type: 'range', min: '100', max: '400', value: String(Math.round(z.scale * 100)), ariaLabel: 'Zoom' } as Partial<HTMLInputElement>);
      const scaleOut = el('span', { cls: 'val' }, `${Math.round(z.scale * 100)}%`);
      scaleIn.onpointerdown = () => push();
      scaleIn.oninput = () => { const s = Number(scaleIn.value) / 100, w = 1 / s; Object.assign(e.zooms[i], { scale: s, cx: clamp(e.zooms[i].cx, w / 2, 1 - w / 2), cy: clamp(e.zooms[i].cy, w / 2, 1 - w / 2) }); scaleOut.textContent = `${scaleIn.value}%`; box.set(e.zooms[i], (screenCanvas.width || 16) / (screenCanvas.height || 9)); requestDraw(); paintTimelineOnly(); };
      const easeSel = el('select', { ariaLabel: 'Easing' } as Partial<HTMLSelectElement>);
      EASE_CODES.forEach((c, k) => easeSel.append(el('option', { value: c, textContent: EASE_NAMES[k], selected: c === z.ease })));
      easeSel.onchange = () => { push(); e.zooms[i].ease = easeSel.value; requestDraw(); };
      const len = el('input', { type: 'number', min: '0.1', max: '10', step: '0.1', value: z.len.toFixed(1), ariaLabel: 'How long the zoom takes, in seconds' } as Partial<HTMLInputElement>);
      len.onchange = () => { push(); const others = e.zooms.filter((_x, k) => k !== i), hi = Math.min(total(), ...others.filter((o) => o.at >= z.at).map((o) => o.at)); e.zooms[i].len = clamp(Number(len.value) || 1, 0.1, Math.max(0.1, hi - z.at)); paint(); };
      const reset = el('button', { cls: 'btn', title: 'Zoom out to the whole screen' }, 'Zoom out to 100%'); reset.onclick = () => { push(); Object.assign(e.zooms[i], { scale: 1, cx: 0.5, cy: 0.5 }); paint(); };
      const del = el('button', { cls: 'btn danger' }, icon('trash', 15), 'Delete'); del.onclick = deleteSel;
      kids.push(el('h4', {}, 'Zoom-n-Pan'), el('p', { cls: 'vhint' }, 'Drag the frame to choose what the video zooms to. It starts from where the last zoom left off and ends at the playhead.'), box.root,
        field('Zoom', el('span', { cls: 'vctl' }, scaleIn, scaleOut)), field('Easing', easeSel), field('Seconds', len), el('div', { cls: 'vbtns' }, reset, del));
    } else if (sel?.kind === 'trans' && e.trans[sel.i]) {
      const j = sel.i, tr = e.trans[j]!;
      const kind = el('select', { ariaLabel: 'Transition' } as Partial<HTMLSelectElement>);
      for (const [k, n] of TRANS_KINDS) kind.append(el('option', { value: k, textContent: n, selected: k === tr.kind }));
      kind.onchange = () => { push(); e.trans[j]!.kind = kind.value; paint(); };
      const L = Math.min(tr.len, maxTrans(e, j));
      const len = el('input', { type: 'range', min: '2', max: String(Math.round(maxTrans(e, j) * 10)), value: String(Math.round(L * 10)), ariaLabel: 'Length' } as Partial<HTMLInputElement>);
      const out = el('span', { cls: 'val' }, `${L.toFixed(1)} s`);
      len.onpointerdown = () => push(); len.oninput = () => { e.trans[j]!.len = Number(len.value) / 10; out.textContent = `${(Number(len.value) / 10).toFixed(1)} s`; paint(); };
      const del = el('button', { cls: 'btn danger' }, icon('trash', 15), 'Delete'); del.onclick = deleteSel;
      kids.push(el('h4', {}, 'Transition'), el('p', { cls: 'vhint' }, 'It sits on the cut and runs half before it and half after, using the video trimmed off each clip (or a still of its last or first frame).'), field('Kind', kind), field('Length', el('span', { cls: 'vctl' }, len, out)), el('div', { cls: 'vbtns' }, del));
    } else if (sel?.kind === 'clip' && e.clips[sel.i]) {
      const i = sel.i, c = e.clips[i];
      const del = el('button', { cls: 'btn danger' }, icon('trash', 15), 'Delete clip'); del.onclick = deleteSel;
      kids.push(el('h4', {}, `Clip ${i + 1}`), el('p', { cls: 'vhint' }, `${fmt(dur(c))} long, from ${fmt(c.a)} to ${fmt(c.b)} of the original. Drag its ends to trim it. What follows moves up when a clip is deleted.`), el('div', { cls: 'vbtns' }, del));
    } else if (sel?.kind === 'cursor' || (!sel && track)) {
      kids.push(...cursorPanel(sel?.kind === 'cursor'));
    } else {
      kids.push(el('h4', {}, 'Edit'), el('p', { cls: 'vhint' }, 'Split (S) cuts the clip at the playhead. Delete takes a clip out. Put a Transition on a cut, or add a Zoom-n-Pan that ends at the playhead. Click a clip, transition or zoom to change it.'));
    }
    side.replaceChildren(...kids);
  }
  const paintTimelineOnly = () => { paintTimeline(); };

  // the pointer: XL-Capture drew it (and its highlight and click rings) from the path the recorder kept, so each can be changed or taken away
  function cursorPanel(only: boolean): HTMLElement[] {
    if (!track || !e.cursor) return [el('h4', {}, 'Cursor'), el('p', { cls: 'vhint' }, 'This recording has no pointer path, so its pointer cannot be changed here. Recordings made with Cursor on in the capture window can.')];
    const fx = e.cursor, own = track.rec.own;
    const toggle = (label: string, on: boolean, change: (v: boolean) => void, why?: string) => {
      const b = el('button', { cls: 'switch', role: 'switch', ariaLabel: label } as Partial<HTMLButtonElement>); b.setAttribute('aria-checked', String(on));
      if (why) { b.disabled = true; b.title = why; }
      b.onclick = () => { push(); const v = b.getAttribute('aria-checked') !== 'true'; b.setAttribute('aria-checked', String(v)); change(v); requestDraw(); };
      return b;
    };
    const color = (label: string, value: string, change: (v: string) => void) => {
      const c = el('input', { type: 'color', value, ariaLabel: `${label} colour`, title: `${label} colour` } as Partial<HTMLInputElement>);
      c.onfocus = () => push(); c.oninput = () => { change(c.value); requestDraw(); };
      return c;
    };
    const size = el('input', { type: 'range', min: '50', max: '300', value: String(Math.round(fx.size * 100)), ariaLabel: 'Pointer size', disabled: !own } as Partial<HTMLInputElement>);
    const sizeOut = el('span', { cls: 'val' }, `${Math.round(fx.size * 100)}%`);
    size.onpointerdown = () => push(); size.oninput = () => { fx.size = Number(size.value) / 100; sizeOut.textContent = `${size.value}%`; requestDraw(); };
    return [
      el('h4', {}, 'Cursor'),
      el('p', { cls: 'vhint' }, own ? 'XL-Capture drew the pointer, its highlight and the click rings from where the pointer went. Change or remove any of them.' : 'The system pointer is part of this recording\'s picture, so it cannot be hidden or resized. The highlight and click rings are XL-Capture\'s and can be changed.'),
      field('Show pointer', toggle('Show pointer', fx.pointer && own, (v) => { fx.pointer = v; }, own ? undefined : 'The pointer is in the picture of this recording')),
      field('Pointer size', el('span', { cls: 'vctl' }, size, sizeOut)),
      field('Highlight cursor', el('span', { cls: 'vctl' }, color('Highlight', fx.hlColor, (v) => { fx.hlColor = v; }), toggle('Highlight cursor', fx.highlight, (v) => { fx.highlight = v; }))),
      field('Click rings', el('span', { cls: 'vctl' }, color('Click rings', fx.clickColor, (v) => { fx.clickColor = v; }), toggle('Click rings', fx.clicks, (v) => { fx.clicks = v; }))),
      only ? el('p', { cls: 'vhint' }, 'Click a clip, transition or zoom to change those instead.') : el('span'),
    ];
  }

  // ---- everything that shows the state
  function paint(side = true) {
    t = clamp(t, 0, total());
    markA = clamp(markA, 0, total()); markB = clamp(markB || total(), markA + 0.05, Math.max(total(), markA + 0.05));
    paintTimeline();
    time.textContent = `${fmt(t)} / ${fmt(total())}`;
    partLabel.textContent = `Part ${fmt(markA)} to ${fmt(markB)}`;
    playBtn.replaceChildren(icon(playing ? 'pause' : 'play', 16));
    const whole = markA <= 0.05 && markB >= total() - 0.05;
    keepBtn.disabled = busy || whole; cutBtn.disabled = busy || whole;
    splitBtn.disabled = busy; delBtn.disabled = busy || !sel; transBtn.disabled = busy; zoomBtn.disabled = busy; exportBtn.disabled = busy;
    undoBtn.disabled = busy || !undo.length; redoBtn.disabled = busy || !redo.length;
    if (side) paintSide();
    requestDraw();
  }

  // ---- playing
  let clockFrom = 0, clockAt = 0, raf = 0;
  const loop = () => {
    if (!playing) return;
    const now = performance.now(), next = clockFrom + (now - clockAt) / 1000;
    t = next;
    if (t >= total()) { t = total(); pause(); paint(); return; }
    time.textContent = `${fmt(t)} / ${fmt(total())}`; head.style.left = px(t);
    render();
    raf = requestAnimationFrame(loop);
  };
  function play() { if (busy || !mediaLen) return; if (t >= total() - 0.05) t = 0; playing = true; clockFrom = t; clockAt = performance.now(); paint(); raf = requestAnimationFrame(loop); }
  function pause() { if (!playing) return; playing = false; cancelAnimationFrame(raf); rig?.frame(e, t, false); paint(); }
  const toggle = () => (playing ? pause() : play());
  playBtn.onclick = toggle; screenBox.onclick = toggle;

  // ---- the buttons' actions
  function split() { push(); if (splitAt(e, t)) { sel = null; paint(); } else { undo.pop(); host.say('Move the playhead into a clip, away from its ends, to split it there.'); } }
  function deleteSel() {
    if (!sel || busy) return;
    push();
    if (sel.kind === 'zoom') e.zooms.splice(sel.i, 1);
    else if (sel.kind === 'trans') e.trans[sel.i] = null;
    else {
      if (e.clips.length < 2) { undo.pop(); host.say('A video needs at least one clip. Use Cut this part out for part of it.'); return; }
      const st = starts(e)[sel.i]; cutRange(e, st, st + dur(e.clips[sel.i]));
    }
    sel = null; markA = 0; markB = total(); paint();
  }
  function addZoom() {
    // a zoom already under the playhead is changed instead of stacked
    const under = e.zooms.findIndex((z) => t >= z.at - 1e-6 && t <= z.at + z.len + 1e-6);
    if (under >= 0) { sel = { kind: 'zoom', i: under }; paint(); host.say('This zoom is under the playhead: drag its frame on the replica to change it.'); return; }
    push();
    const prevEnd = Math.max(0, ...e.zooms.filter((z) => z.at + z.len <= t + 1e-6).map((z) => z.at + z.len));
    const len = Math.max(0.1, Math.min(DEFAULT_ZOOM, t - prevEnd));
    const after = state(); const z: Zoom = { at: t - len, len, scale: after.scale > 1.01 ? 1 : 2, cx: 0.5, cy: 0.5, ease: 'eioe' };
    e.zooms.push(z); e.zooms.sort((a, b) => a.at - b.at); sel = { kind: 'zoom', i: e.zooms.indexOf(z) }; paint();
  }
  const state = () => zoomState(e.zooms, t);
  function addTransition(kind: string) {
    const st = starts(e); if (e.clips.length < 2) { host.say('Split the video, then cut some of it out: a transition goes on a cut between two clips.'); return; }
    let j = 0, best = 1e9; for (let k = 0; k < e.clips.length - 1; k++) { const d = Math.abs(st[k + 1] - t); if (d < best) { best = d; j = k; } }
    push(); e.trans[j] = { kind, len: Math.min(DEFAULT_TRANS, maxTrans(e, j)) }; sel = { kind: 'trans', i: j }; t = st[j + 1] - e.trans[j]!.len / 2; paint();
  }
  transBtn.onclick = () => {
    document.querySelectorAll('.menu').forEach((m) => m.remove());
    const m = el('div', { cls: 'menu', role: 'menu' });
    for (const [k, n] of TRANS_KINDS) { const b = el('button', { cls: 'item', role: 'menuitem' } as Partial<HTMLButtonElement>, n); b.onclick = () => { m.remove(); addTransition(k); }; m.append(b); }
    document.body.append(m); const r = transBtn.getBoundingClientRect();
    m.style.left = `${Math.max(8, Math.min(window.innerWidth - m.offsetWidth - 8, r.left))}px`; m.style.top = `${Math.max(8, r.top - m.offsetHeight - 4)}px`;
    const off = (ev: Event) => { if (!m.contains(ev.target as Node)) { m.remove(); document.removeEventListener('pointerdown', off, true); } };
    setTimeout(() => document.addEventListener('pointerdown', off, true), 0);
  };
  splitBtn.onclick = split; delBtn.onclick = deleteSel; zoomBtn.onclick = addZoom; cursorBtn.onclick = () => { sel = { kind: 'cursor', i: 0 }; paint(); };
  undoBtn.onclick = () => restore(undo, redo); redoBtn.onclick = () => restore(redo, undo);
  keepBtn.onclick = () => { push(); const x = markA, y = markB; cutRange(e, y, total()); cutRange(e, 0, x); sel = null; t = 0; markA = 0; markB = total(); paint(); host.say('Kept only that part. Export video makes it a new file.'); };
  cutBtn.onclick = () => { push(); cutRange(e, markA, markB); sel = null; t = clamp(markA, 0, total()); markA = 0; markB = total(); paint(); host.say('Took that part out. Export video makes it a new file.'); };
  frameBtn.onclick = async () => {
    const c = frameCanvas();
    const blob = await new Promise<Blob | null>((r) => c.toBlob(r, 'image/png'));
    if (!blob) return;
    const name = `${path.split(/[\\/]/).pop()!.replace(/\.[^.]+$/, '')} frame ${fmt(t).replace(':', '.')}`;
    const file = await xl.newPicture({ bytes: new Uint8Array(await blob.arrayBuffer()), name });
    host.open(file);
  };
  revealBtn.onclick = () => xl.reveal(path);
  exportBtn.onclick = async () => {
    if (busy) return;
    pause(); busy = true; paint();
    const bar2 = el('progress', { max: 1, value: 0 });
    const cover = el('div', { cls: 'busy' }, el('div', { cls: 'box' }, el('p', {}, 'Making the new video... this takes as long as the new video lasts.'), bar2));
    root.append(cover);
    try {
      const { blob, ext } = await renderEdit(src, e, mediaLen, (p) => { bar2.value = p; }, track);
      const file = await xl.saveVideo({ bytes: new Uint8Array(await blob.arrayBuffer()), from: path, ext });
      host.say(`Saved as ${file.split(/[\\/]/).pop()}. The original is unchanged.`);
      host.open(file);
    } catch (err) {
      host.say(`The new video could not be made: ${(err as Error).message}`);
    } finally { busy = false; cover.remove(); paint(); }
  };

  const key = (ev: KeyboardEvent) => {
    const tg = ev.target as HTMLElement;
    if (busy || tg.tagName === 'INPUT' || tg.tagName === 'SELECT') return;
    const cmd = ev.metaKey || ev.ctrlKey, k = ev.key.toLowerCase(), step = ev.shiftKey ? 1 : 1 / 30;
    if (cmd && k === 'z') { ev.preventDefault(); ev.shiftKey ? restore(redo, undo) : restore(undo, redo); return; }
    if (cmd && k === 'y') { ev.preventDefault(); restore(redo, undo); return; }
    if (cmd) return;
    if (ev.key === ' ') { ev.preventDefault(); toggle(); }
    else if (k === 's') split();
    else if (k === 'delete' || k === 'backspace') { ev.preventDefault(); deleteSel(); }
    else if (ev.key === 'ArrowLeft') { pause(); t = Math.max(0, t - step); paint(); }
    else if (ev.key === 'ArrowRight') { pause(); t = Math.min(total(), t + step); paint(); }
    else if (k === 'i') { markA = Math.min(t, markB - 0.1); paint(); }
    else if (k === 'o') { markB = Math.max(t, markA + 0.1); paint(); }
    else return;
  };
  window.addEventListener('keydown', key);

  // ---- start: find out whether the recording has a pointer path (then the copy without the pointer is played), how long it is, and show the first frame
  void (async () => {
    try {
      const info = await xl.videoCursor(path);
      if (info?.track && info.cleanUrl) { const tr = CursorTrack.parse(info.track); if (!tr.empty) { track = tr; src = info.cleanUrl; } }
    } catch { /* an ordinary recording */ }
    if (!rig) {
      rig = new Rig(src, 0);
      for (const d of rig.decks) for (const ev of ['seeked', 'loadeddata']) d.v.addEventListener(ev, requestDraw);
    }
    const probe = el('video', { crossOrigin: 'anonymous', src, preload: 'metadata', playsInline: true } as Partial<HTMLVideoElement>);
    const d = await realDuration(probe);
    mediaLen = d; if (rig) rig.mediaLen = d;
    e = { clips: [{ a: 0, b: d }], trans: [], zooms: [], cursor: track ? fxOf(track) : undefined }; markA = 0; markB = d; probe.removeAttribute('src'); probe.load();
    cursorBtn.hidden = !track;
    paint(); setTimeout(requestDraw, 80);
  })();
  paint();

  return {
    root,
    /** for the scripted check */
    get edit() { return e; }, get time() { return t; }, set time(v: number) { t = v; paint(); }, get length() { return mediaLen; },
    destroy() { window.removeEventListener('keydown', key); cancelAnimationFrame(raf); cancelAnimationFrame(drawQueued); playing = false; rig?.stop(); rig = null; },
  };
}

/** Plays the edit once and records it into one new video. */
export async function renderEdit(url: string, edit: Edit, mediaLen: number, progress: (p: number) => void, track: CursorTrack | null = null) {
  const ac = new AudioContext();
  await ac.resume();
  const dest = ac.createMediaStreamDestination();
  const rig = new Rig(url, mediaLen, ac, dest);
  for (const d of rig.decks) { if (d.v.readyState < 1) await once(d.v, 'loadedmetadata'); }
  const W = rig.decks[0].v.videoWidth & ~1, H = rig.decks[0].v.videoHeight & ~1;
  const out = el('canvas', { width: W, height: H }), og = out.getContext('2d', { alpha: false })!;
  const sc = el('canvas', { width: W, height: H }), sg2 = sc.getContext('2d', { alpha: false })!;
  const stream = new MediaStream([...out.captureStream(30).getVideoTracks(), ...dest.stream.getAudioTracks()]);
  const mime = MIMES.find((m) => MediaRecorder.isTypeSupported(m)) ?? '';
  const rec = new MediaRecorder(stream, { mimeType: mime || undefined, videoBitsPerSecond: 8_000_000 });
  const chunks: Blob[] = [];
  rec.ondataavailable = (ev) => { if (ev.data.size) chunks.push(ev.data); };
  const total = totalOf(edit);
  let t = 0;
  const draw = () => {
    const f = rig.frame(edit, t, true);
    composeScene(sg2, W, H, f.frames, f.kind, f.p); paintCursor(sg2, W, H, track, edit.cursor, f.layers);
    const v = viewOf(W, H, zoomState(edit.zooms, t));
    og.drawImage(sc, v.x, v.y, v.w, v.h, 0, 0, W, H);
  };
  try {
    const still = () => { const f = rig.frame(edit, 0, false); composeScene(sg2, W, H, f.frames, f.kind, f.p); paintCursor(sg2, W, H, track, edit.cursor, f.layers); const v = viewOf(W, H, zoomState(edit.zooms, 0)); og.drawImage(sc, v.x, v.y, v.w, v.h, 0, 0, W, H); };
    still(); await new Promise((r) => setTimeout(r, 400)); still();                 // the first frame is in before the recording starts
    rec.start(500);
    const t0 = performance.now();
    await new Promise<void>((resolve) => {
      const timer = setInterval(() => {
        t = (performance.now() - t0) / 1000;
        progress(Math.min(1, t / total));
        if (t >= total) { clearInterval(timer); resolve(); return; }
        draw();
      }, 1000 / 30);
    });
    t = total; draw();
    const stopped = once(rec, 'stop');
    rec.stop();
    await stopped;
  } finally {
    rig.stop(); ac.close();
  }
  return { blob: new Blob(chunks, { type: mime || 'video/webm' }), ext: mime.startsWith('video/mp4') ? 'mp4' : 'webm' };
}
