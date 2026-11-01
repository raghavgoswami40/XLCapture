// The session editor: the screens of a recorded session, each with its numbered boxes and steps. Laid out like the Windows
// app's session editor: the steps on the left, the screenshot on the right, Share for pictures and slide packs.
import { el, xl, type SessionDoc, type SessionStyle, type Step } from './api';
import { icon } from './icons';

type Rect = { x: number; y: number; w: number; h: number };
type Hit = { step: Step; part: 'box' | 'badge' | 'text' | 'tl' | 'tr' | 'bl' | 'br' };
interface Hooks { say: (t: string) => void; changed: () => void; saved: (path: string) => void }

const FONT_STACK = '-apple-system, "SF Pro Text", "Segoe UI", "Helvetica Neue", Arial, sans-serif';
const ROLE_WORDS: Record<string, string> = { Button: 'button', MenuItem: 'menu item', TabItem: 'tab', Hyperlink: 'link', CheckBox: 'check box', RadioButton: 'option', ListItem: 'item', TreeItem: 'item', Edit: 'box', ComboBox: 'list', Document: 'document' };
const FIELDS = new Set(['Edit', 'Document', 'ComboBox', 'Spinner', 'SpinBox']);
const short = (s: string) => { s = s.replace(/[\r\n]+/g, ' ').trim(); return s.length > 60 ? `${s.slice(0, 57)}...` : s; };

/** the instruction shown for a step: the edited text if any, otherwise one made from what was recorded (the same wording the Windows app makes) */
export function stepText(s: Step): string {
  if (s.stepText && s.stepText.trim()) return s.stepText;
  if (s.manual) return 'Describe this step';
  if (s.kind === 'scroll') return `Scroll ${s.scrollDirection ?? 'down'}`;
  const label = s.label ?? '', role = s.role ?? '', word = ROLE_WORDS[role] ?? '';
  const what = label ? `“${short(label)}”` : word ? `the ${word}` : 'here';
  if (s.param) return s.typed ? `Enter {{${s.param}}} in ${what}` : `Choose {{${s.param}}}`;
  if (s.typed && FIELDS.has(role)) return `${s.keyboard ? 'Type in ' : 'Click '}${what}${s.keyboard ? '' : ' and type'}`;
  return `Click ${what}${label && word ? ` ${word}` : ''}`;
}
export const plain = (s: Step) => stepText(s).replace(/\*\*/g, '').replace(/__/g, '');

const groupsOf = (doc: SessionDoc) => {
  const g: Step[][] = [];
  for (const s of doc.steps) { if (!g.length || s.breakBefore) g.push([]); g[g.length - 1].push(s); }
  return g;
};
const renumber = (doc: SessionDoc) => doc.steps.forEach((s, i) => { s.seq = i + 1; if (i === 0) s.breakBefore = true; });

// ---- which picture a screen shows
const frameUrl = (key: string, s: Step, kind: 'f' | 'a' | 'c') => `media://sess/${key}/${s.id}/${kind}`;
function pictureOf(key: string, g: Step[]): string | null {
  const f = g[0];
  if (f._c) return frameUrl(key, f, 'c');
  if (f.frameFrom) for (const s of g) { if (f.frameFrom === `${s.id}:f` && s._f) return frameUrl(key, s, 'f'); if (f.frameFrom === `${s.id}:a` && s._a) return frameUrl(key, s, 'a'); }
  return f._f ? frameUrl(key, f, 'f') : null;
}
const viewOf = (g: Step[], w: number, h: number): Rect => {
  const c = g[0].crop;
  if (!c || c.w < 40 || c.h < 40 || c.x < 0 || c.y < 0 || c.x + c.w > w || c.y + c.h > h) return { x: 0, y: 0, w, h };
  return { x: c.x, y: c.y, w: c.w, h: c.h };
};

// ---- drawing the marks (a port of the Windows SessionDoc.DrawMarks, in the picture's own pixels)
const measureCtx = document.createElement('canvas').getContext('2d')!;
const fontOf = (st: SessionStyle, px: number) => `${st.textWeight === 'regular' ? 400 : st.textWeight === 'bold' ? 700 : 600} ${px}px "${st.textFont}", ${FONT_STACK}`;
const labelText = (st: SessionStyle, s: Step) => (st.textNumber ? `${s.seq}. ` : '') + plain(s);
function wrap(ctx: CanvasRenderingContext2D, text: string, maxW: number) {
  const lines: string[] = [];
  for (const para of text.split(/\r?\n/)) {
    let line = '';
    for (const word of para.split(' ')) {
      const t = line ? `${line} ${word}` : word;
      if (line && ctx.measureText(t).width > maxW) { lines.push(line); line = word; } else line = t;
    }
    lines.push(line);
  }
  return lines;
}
const badgeCenter = (s: Step, st: SessionStyle, width: number) => {
  if (s.badgePos) return { x: s.badgePos.x, y: s.badgePos.y };
  const k = Math.max(1, width / 1600), r = st.stepSize * k;
  return { x: Math.max(r + 2, s.box.x - r * 0.4), y: Math.max(r + 2, s.box.y - r * 0.4) };
};
const cornerOf = (s: Step) => { const m = Math.min(s.box.w, s.box.h); const rd = s.boxRound; return typeof rd === 'number' && rd >= 0 ? Math.min(0.5, rd) * m : Math.max(3, m * 0.28); };
function boxPath(ctx: CanvasRenderingContext2D, st: SessionStyle, s: Step) {
  const b = s.box;
  ctx.beginPath();
  if (st.boxShape === 'ellipse') { const ix = b.w * 0.06, iy = b.h * 0.12; ctx.ellipse(b.x + b.w / 2, b.y + b.h / 2, b.w / 2 + ix, b.h / 2 + iy, 0, 0, Math.PI * 2); }
  else if (st.boxShape === 'rounded') ctx.roundRect(b.x, b.y, b.w, b.h, cornerOf(s));
  else ctx.rect(b.x, b.y, b.w, b.h);
}
/** where a step's text label sits and how big it is; null when the step has none */
export function textRect(st: SessionStyle, s: Step, width: number, view: Rect): Rect | null {
  if (s.manual && !(s.stepText ?? '').trim()) return null;
  const text = labelText(st, s); if (!plain(s).trim()) return null;
  const k = Math.max(1, width / 1600), r = st.stepSize * k, px = Math.max(6, st.textSize * k), pad = 7 * k, maxW = 360 * k;
  measureCtx.font = fontOf(st, px);
  const lines = wrap(measureCtx, text, maxW - 2 * pad);
  const w = Math.min(maxW, Math.max(...lines.map((l) => measureCtx.measureText(l).width)) + 2 * pad), h = lines.length * px * 1.22 + pad * 1.2;
  const c = badgeCenter(s, st, width);
  let x: number, y: number;
  if (s.textPos) {
    x = Math.max(view.x - 4 * view.w, Math.min(view.x + view.w + 3 * view.w, s.textPos.x));
    y = Math.max(view.y - 4 * view.h, Math.min(view.y + view.h + 3 * view.h, s.textPos.y));
  } else {
    x = c.x + r + 6 * k; y = c.y - h / 2;
    if (x + w > view.x + view.w - 2 * k) x = c.x - r - 6 * k - w;
    if (x < view.x + 2 * k) x = view.x + 2 * k;
    if (x + w > view.x + view.w - 2 * k) x = Math.max(view.x + 2 * k, view.x + view.w - 2 * k - w);
    if (y + h > view.y + view.h - 2 * k) y = view.y + view.h - 2 * k - h;
    if (y < view.y + 2 * k) y = view.y + 2 * k;
  }
  return { x, y, w, h };
}
function drawStepText(ctx: CanvasRenderingContext2D, st: SessionStyle, s: Step, rect: Rect, k: number, hi: boolean) {
  const px = Math.max(6, st.textSize * k), pad = 7 * k;
  ctx.save();
  ctx.font = fontOf(st, px); ctx.textBaseline = 'top';
  const lines = wrap(ctx, labelText(st, s), 360 * k - 2 * pad);
  if (st.textStyle !== 'plain') {
    ctx.beginPath(); ctx.roundRect(rect.x, rect.y, rect.w, rect.h, st.calloutShape === 'square' ? 0 : Math.min(rect.h / 2, 9 * k));
    ctx.globalAlpha = Math.max(0, Math.min(100, st.calloutOpacity)) / 100; ctx.fillStyle = st.calloutColor; ctx.fill(); ctx.globalAlpha = hi ? 1 : 0.6;
    ctx.lineWidth = 1.5 * k; ctx.strokeStyle = st.boxColor; ctx.stroke();
  } else { ctx.fillStyle = `rgba(0,0,0,${hi ? 0.35 : 0.2})`; lines.forEach((l, i) => ctx.fillText(l, rect.x + pad + k, rect.y + pad * 0.6 + k + i * px * 1.22)); }
  ctx.globalAlpha = hi ? 1 : 0.7; ctx.fillStyle = st.textColor;
  lines.forEach((l, i) => ctx.fillText(l, rect.x + pad, rect.y + pad * 0.6 + i * px * 1.22));
  ctx.restore();
}
function drawScroll(ctx: CanvasRenderingContext2D, s: Step, color: string, k: number) {
  const L = 26 * k, dir = s.scrollDirection ?? 'down', cx = s.x, cy = s.y;
  const [ax, ay, bx, by] = dir === 'up' ? [cx, cy + L, cx, cy - L] : dir === 'left' ? [cx + L, cy, cx - L, cy] : dir === 'right' ? [cx - L, cy, cx + L, cy] : [cx, cy - L, cx, cy + L];
  ctx.save(); ctx.strokeStyle = color; ctx.fillStyle = color; ctx.lineWidth = 4 * k; ctx.lineCap = 'round';
  ctx.beginPath(); ctx.moveTo(ax, ay); ctx.lineTo(bx, by); ctx.stroke();
  const a = Math.atan2(by - ay, bx - ax), h = 11 * k;
  ctx.beginPath(); ctx.moveTo(bx, by); ctx.lineTo(bx - h * Math.cos(a - 0.5), by - h * Math.sin(a - 0.5)); ctx.lineTo(bx - h * Math.cos(a + 0.5), by - h * Math.sin(a + 0.5)); ctx.closePath(); ctx.fill();
  ctx.restore();
}
/** boxes, numbered badges and (if on) the step text for one screen; origin is the top-left of the whole picture */
export function drawMarks(ctx: CanvasRenderingContext2D, st: SessionStyle, g: Step[], width: number, view: Rect, highlight: Step | null) {
  const k = Math.max(1, width / 1600);
  for (const s of g) {
    const hi = !highlight || s === highlight, r = st.stepSize * k, c = badgeCenter(s, st, width);
    ctx.save();
    if (s.kind === 'scroll') drawScroll(ctx, s, hi ? st.boxColor : `${st.boxColor}99`, k);
    else if (st.showBoxes) { ctx.globalAlpha = hi ? 1 : 0.6; ctx.strokeStyle = st.boxColor; ctx.lineWidth = 3 * k; boxPath(ctx, st, s); ctx.stroke(); }
    if (st.showNumbers) {
      ctx.globalAlpha = hi ? 1 : 0.66; ctx.fillStyle = st.stepColor; ctx.beginPath(); ctx.arc(c.x, c.y, r, 0, Math.PI * 2); ctx.fill();
      ctx.lineWidth = 2 * k; ctx.strokeStyle = '#fff'; ctx.stroke();
      ctx.fillStyle = '#fff'; ctx.font = `700 ${r * 1.05}px ${FONT_STACK}`; ctx.textAlign = 'center'; ctx.textBaseline = 'middle'; ctx.fillText(String(s.seq), c.x, c.y + k);
    }
    ctx.restore();
    if (st.showText) { const tr = textRect(st, s, width, view); if (tr) drawStepText(ctx, st, s, tr, k, hi); }
  }
}

const loadImage = (url: string) => new Promise<HTMLImageElement>((res, rej) => { const i = new Image(); i.onload = () => res(i); i.onerror = () => rej(new Error('picture')); i.src = url; });
const toPng = (c: HTMLCanvasElement) => new Promise<Uint8Array>((res, rej) => c.toBlob(async (b) => (b ? res(new Uint8Array(await b.arrayBuffer())) : rej(new Error('png'))), 'image/png'));

// ---- the editor

export function sessionView(key: string, path: string, shared: boolean, source: SessionDoc, hooks: Hooks) {
  let doc: SessionDoc = JSON.parse(JSON.stringify(source));
  let screen = 0, sel: Step | null = null, zoomK = 1, dirty = false, savedPath = path, editing: HTMLInputElement | null = null;
  const undo: string[] = [], redo: string[] = [];
  const images = new Map<string, HTMLImageElement>();

  // ---- the frame
  const name = el('input', { type: 'text', ariaLabel: 'Session name' } as Partial<HTMLInputElement>);
  name.value = doc.name;
  const meta = el('div', { cls: 'meta' });
  const list = el('div', { cls: 'steps', role: 'listbox', ariaLabel: 'Steps', tabIndex: 0 } as Partial<HTMLDivElement>);
  const stepMenuBtn = menuButton('Step', 'Edit, add, delete or move the selected step');
  const head = el('div', { cls: 'shead' }, el('label', {}, 'Session name'), name, meta);
  const side = el('div', { cls: 'sside' }, head, list, el('div', { cls: 'sactions' }, stepMenuBtn));

  const prev = el('button', { cls: 'btn icon', title: 'Previous screen' }, icon('chevronLeft', 16));
  const next = el('button', { cls: 'btn icon', title: 'Next screen' }, icon('chevron', 16));
  const screenLabel = el('span', { cls: 'slabel' });
  const zoomOut = el('button', { cls: 'btn icon quiet', title: 'Zoom out' }, icon('minus', 16));
  const zoomIn = el('button', { cls: 'btn icon quiet', title: 'Zoom in' }, icon('plus', 16));
  const fit = el('button', { cls: 'btn icon quiet', title: 'Fit: show the whole screenshot' }, icon('fit', 16));
  const zoomLabel = el('span', { cls: 'slabel', css: 'min-width:48px' });
  const shareBtn = menuButton('Share', 'Share this session or export its screens');
  const saveBtn = el('button', { cls: 'btn primary', title: 'Save the session' }, icon('save', 16), 'Save');
  const bar = el('div', { cls: 'sbar' }, prev, screenLabel, next, el('span', { cls: 'grow' }), zoomOut, zoomLabel, zoomIn, fit, el('span', { cls: 'sep' }), shareBtn, saveBtn);
  const screenBtn = menuButton('Screen', 'Merge, split or delete this screen');
  const lookBtn = el('button', { cls: 'btn' }, icon('gear', 16), 'Appearance');
  const undoBtn = el('button', { cls: 'btn icon quiet', title: 'Undo the last change' }, icon('undo', 16));
  const redoBtn = el('button', { cls: 'btn icon quiet', title: 'Redo' }, icon('redo', 16));
  const tools = el('div', { cls: 'sbar tools' }, screenBtn, lookBtn, el('span', { cls: 'grow' }), undoBtn, redoBtn);
  const canvas = el('canvas');
  const ctx = canvas.getContext('2d')!;
  const stage = el('div', { cls: 'sstage' }, canvas);
  const main = el('div', { cls: 'smain' }, bar, tools, stage);
  const root = el('div', { cls: 'sview' }, side, main);

  function menuButton(text: string, tip: string) {
    const b = el('button', { cls: 'btn', title: tip }, text, icon('chevronDown', 14));
    return b;
  }
  // a small menu under a button
  function popup(anchor: HTMLElement, items: (null | { label: string; run: () => void; disabled?: boolean; danger?: boolean; hint?: string })[]) {
    document.querySelectorAll('.menu').forEach((m) => m.remove());
    const m = el('div', { cls: 'menu', role: 'menu' });
    for (const it of items) {
      if (!it) { m.append(el('div', { cls: 'sepline' })); continue; }
      const b = el('button', { cls: `item${it.danger ? ' danger' : ''}`, role: 'menuitem', disabled: !!it.disabled, title: it.hint ?? '' } as Partial<HTMLButtonElement>, it.label);
      b.onclick = () => { m.remove(); it.run(); };
      m.append(b);
    }
    const r = anchor.getBoundingClientRect();
    document.body.append(m);
    m.style.left = `${Math.max(8, Math.min(window.innerWidth - m.offsetWidth - 8, r.left))}px`; m.style.top = `${r.bottom + 4}px`;
    const off = (e: Event) => { if (!m.contains(e.target as Node)) { m.remove(); document.removeEventListener('pointerdown', off, true); } };
    setTimeout(() => document.addEventListener('pointerdown', off, true), 0);
    const esc = (e: KeyboardEvent) => { if (e.key === 'Escape') { m.remove(); document.removeEventListener('keydown', esc, true); } };
    document.addEventListener('keydown', esc, true);
  }

  // ---- history
  const snap = () => JSON.stringify({ name: doc.name, style: doc.style, steps: doc.steps });
  const push = () => { undo.push(snap()); if (undo.length > 100) undo.shift(); redo.length = 0; markDirty(); };
  const restore = (from: string[], to: string[]) => {
    if (!from.length) return;
    to.push(snap());
    const s = JSON.parse(from.pop()!) as { name: string; style: SessionStyle; steps: Step[] };
    doc.name = s.name; doc.style = s.style; doc.steps = s.steps; name.value = s.name; sel = sel ? doc.steps.find((x) => x.id === sel!.id) ?? null : null;
    markDirty(); rebuild(screen);
  };
  const markDirty = () => { dirty = true; hooks.changed(); syncTools(); };

  // ---- the steps on the left
  const groups = () => groupsOf(doc);
  function rebuild(keep = screen) {
    const g = groups();
    screen = Math.max(0, Math.min(g.length - 1, keep));
    renumber(doc);
    const tasks = new Set(doc.steps.map((s) => s.task).filter(Boolean)).size;
    meta.textContent = `${tasks ? `${tasks} ${tasks === 1 ? 'task' : 'tasks'}, ` : ''}${doc.steps.length} ${doc.steps.length === 1 ? 'step' : 'steps'} on ${g.length} ${g.length === 1 ? 'screen' : 'screens'}  ·  recorded ${new Date(doc.startedAt).toLocaleString(undefined, { day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' })}`;
    const rows: HTMLElement[] = [];
    g.forEach((grp, gi) => {
      const h = el('div', { cls: 'row screenrow', tabIndex: -1 } as Partial<HTMLDivElement>, el('b', {}, `Screen ${gi + 1}`), el('span', { cls: 'sub' }, `${grp.length} ${grp.length === 1 ? 'step' : 'steps'}`));
      h.setAttribute('aria-selected', String(gi === screen && !sel)); h.onclick = () => { sel = null; show(gi); };
      rows.push(h);
      for (const s of grp) {
        const r = el('div', { cls: 'row steprow', tabIndex: -1 } as Partial<HTMLDivElement>, el('span', { cls: 'num' }, String(s.seq)), el('span', { cls: 'txt' }, plain(s)));
        r.dataset.id = s.id; r.setAttribute('aria-selected', String(sel === s));
        r.onclick = () => { sel = s; show(gi); };
        r.ondblclick = () => editText(s, r);
        rows.push(r);
      }
    });
    list.replaceChildren(...rows);
    show(screen);
  }
  function show(gi: number) {
    screen = gi;
    list.querySelectorAll('.row').forEach((r) => {
      const e = r as HTMLElement;
      e.setAttribute('aria-selected', String(e.dataset.id ? sel?.id === e.dataset.id : e.classList.contains('screenrow') && e.querySelector('b')?.textContent === `Screen ${gi + 1}` && !sel));
    });
    list.querySelector<HTMLElement>('[aria-selected="true"]')?.scrollIntoView({ block: 'nearest' });
    draw(); syncTools();
  }
  function editText(s: Step, row: HTMLElement) {
    endEdit(true);
    const txt = row.querySelector('.txt') as HTMLElement;
    const input = el('input', { type: 'text', value: plain(s), ariaLabel: 'Step text' } as Partial<HTMLInputElement>);
    input.onkeydown = (e) => { e.stopPropagation(); if (e.key === 'Enter') endEdit(true); else if (e.key === 'Escape') endEdit(false); };
    input.onblur = () => endEdit(true);
    txt.replaceChildren(input); editing = input; input.dataset.id = s.id;
    input.focus(); input.select();
  }
  function endEdit(apply: boolean) {
    const input = editing; if (!input) return;
    editing = null;
    const s = doc.steps.find((x) => x.id === input.dataset.id);
    if (apply && s && input.value.trim() !== plain(s)) { push(); s.stepText = input.value.trim(); if (s.stepText) s.stepTextEdited = true; else delete s.stepText; }
    rebuild(screen);
  }

  // ---- the picture
  let cur: { img: HTMLImageElement; view: Rect; width: number; g: Step[] } | null = null;
  async function draw() {
    const g = groups()[screen];
    screenLabel.textContent = g ? `Screen ${screen + 1} of ${groups().length}` : 'No screens';
    prev.disabled = screen <= 0; next.disabled = screen >= groups().length - 1;
    if (!g) { canvas.width = 1; canvas.height = 1; cur = null; return; }
    const url = pictureOf(key, g);
    if (!url) { canvas.width = 800; canvas.height = 200; ctx.fillStyle = '#e9ebe8'; ctx.fillRect(0, 0, 800, 200); ctx.fillStyle = '#5e656c'; ctx.font = `16px ${FONT_STACK}`; ctx.fillText('This screen has no screenshot.', 24, 100); cur = null; return; }
    let img = images.get(url);
    const token = ++drawToken;
    if (!img) { try { img = await loadImage(url); images.set(url, img); } catch { return; } }
    if (token !== drawToken) return;
    const view = viewOf(g, img.naturalWidth, img.naturalHeight);
    cur = { img, view, width: img.naturalWidth, g };
    canvas.width = view.w; canvas.height = view.h;
    paint();
    layout();
  }
  let drawToken = 0;
  function paint() {
    if (!cur) return;
    const { img, view, width, g } = cur;
    ctx.clearRect(0, 0, canvas.width, canvas.height);
    ctx.save(); ctx.translate(-view.x, -view.y);
    ctx.drawImage(img, 0, 0);
    drawMarks(ctx, doc.style, g, width, view, sel && g.includes(sel) ? sel : null);
    if (sel && g.includes(sel) && !sel.manual && sel.kind !== 'scroll') {                   // the handles of the chosen step's box
      const k = Math.max(1, width / 1600), hs = 5 * k;
      ctx.fillStyle = '#fff'; ctx.strokeStyle = '#0b7a6a'; ctx.lineWidth = 1.5 * k;
      for (const [hx, hy] of corners(sel)) { ctx.fillRect(hx - hs, hy - hs, hs * 2, hs * 2); ctx.strokeRect(hx - hs, hy - hs, hs * 2, hs * 2); }
    }
    ctx.restore();
  }
  const corners = (s: Step): [number, number][] => [[s.box.x, s.box.y], [s.box.x + s.box.w, s.box.y], [s.box.x, s.box.y + s.box.h], [s.box.x + s.box.w, s.box.y + s.box.h]];
  const scale = () => {
    if (!cur) return 1;
    const fitK = Math.max(0.02, Math.min(1 / window.devicePixelRatio, (stage.clientWidth - 56) / cur.view.w, (stage.clientHeight - 56) / cur.view.h));
    return fitK * zoomK;
  };
  function layout() {
    if (!cur) return;
    const z = scale();
    canvas.style.width = `${cur.view.w * z}px`; canvas.style.height = `${cur.view.h * z}px`;
    zoomLabel.textContent = `${Math.round(z * window.devicePixelRatio * 100)}%`;
  }
  new ResizeObserver(layout).observe(stage);
  const setZoom = (f: number) => { zoomK = Math.max(1, Math.min(10, zoomK * f)); if (zoomK < 1.001) zoomK = 1; layout(); };
  zoomIn.onclick = () => setZoom(1.25); zoomOut.onclick = () => setZoom(1 / 1.25); fit.onclick = () => { zoomK = 1; layout(); };
  stage.addEventListener('wheel', (e) => { if (!(e.ctrlKey || e.metaKey)) return; e.preventDefault(); setZoom(e.deltaY < 0 ? 1.1 : 1 / 1.1); }, { passive: false });
  prev.onclick = () => { sel = null; show(screen - 1); }; next.onclick = () => { sel = null; show(screen + 1); };

  // ---- the pointer on the picture: choose a step, move its box, number or text, resize its box
  const pt = (e: PointerEvent) => { const r = canvas.getBoundingClientRect(), z = scale(); return { x: (e.clientX - r.left) / z + cur!.view.x, y: (e.clientY - r.top) / z + cur!.view.y }; };
  function hitAt(p: { x: number; y: number }): Hit | null {
    if (!cur) return null;
    const { g, width, view } = cur, st = doc.style, k = Math.max(1, width / 1600), slop = 8 * k;
    if (sel && g.includes(sel) && !sel.manual && sel.kind !== 'scroll') {
      const names = ['tl', 'tr', 'bl', 'br'] as const;
      const cs = corners(sel);
      for (let i = 0; i < 4; i++) if (Math.abs(cs[i][0] - p.x) <= slop && Math.abs(cs[i][1] - p.y) <= slop) return { step: sel, part: names[i] };
    }
    for (const s of [...g].reverse()) {
      if (st.showNumbers) { const c = badgeCenter(s, st, width), r = st.stepSize * k; if (Math.hypot(p.x - c.x, p.y - c.y) <= r + 2 * k) return { step: s, part: 'badge' }; }
      if (st.showText) { const tr = textRect(st, s, width, view); if (tr && p.x >= tr.x && p.x <= tr.x + tr.w && p.y >= tr.y && p.y <= tr.y + tr.h) return { step: s, part: 'text' }; }
    }
    for (const s of [...g].reverse()) {
      if (s.kind === 'scroll' || s.manual || !st.showBoxes) continue;
      const b = s.box;
      if (p.x >= b.x - slop && p.x <= b.x + b.w + slop && p.y >= b.y - slop && p.y <= b.y + b.h + slop) return { step: s, part: 'box' };
    }
    return null;
  }
  let drag: null | { hit: Hit; x: number; y: number; orig: { box: Step['box']; badge: Step['badgePos']; text: { x: number; y: number }; moved: boolean } } = null;
  canvas.onpointerdown = (e) => {
    if (!cur || e.button !== 0) return;
    endEdit(true);
    const p = pt(e), h = hitAt(p);
    if (!h) { if (sel) { sel = null; rebuild(screen); } return; }
    if (sel !== h.step) { sel = h.step; list.querySelectorAll('.row').forEach((r) => r.setAttribute('aria-selected', String((r as HTMLElement).dataset.id === sel!.id))); paint(); syncTools(); }
    const tr = doc.style.showText ? textRect(doc.style, h.step, cur.width, cur.view) : null;
    drag = { hit: h, x: p.x, y: p.y, orig: { box: { ...h.step.box }, badge: h.step.badgePos ? { ...h.step.badgePos } : null, text: tr ? { x: tr.x, y: tr.y } : { x: 0, y: 0 }, moved: false } };
    canvas.setPointerCapture(e.pointerId);
  };
  canvas.onpointermove = (e) => {
    if (!cur) return;
    const p = pt(e);
    if (!drag) { const h = hitAt(p); canvas.style.cursor = h ? (h.part === 'box' ? 'move' : h.part === 'badge' || h.part === 'text' ? 'grab' : 'nwse-resize') : 'default'; return; }
    const dx = p.x - drag.x, dy = p.y - drag.y, s = drag.hit.step, o = drag.orig;
    if (!o.moved && Math.hypot(dx, dy) < 3) return;
    if (!o.moved) { push(); o.moved = true; }
    const W = cur.width, H = cur.img.naturalHeight;
    if (drag.hit.part === 'box') { s.box = { ...o.box, x: Math.round(Math.max(0, Math.min(W - o.box.w, o.box.x + dx))), y: Math.round(Math.max(0, Math.min(H - o.box.h, o.box.y + dy))) }; s.boxEdited = true; }
    else if (drag.hit.part === 'badge') { const c = o.badge ?? badgeCenter({ ...s, badgePos: null }, doc.style, W); s.badgePos = { x: Math.round(c.x + dx), y: Math.round(c.y + dy) }; }
    else if (drag.hit.part === 'text') s.textPos = { x: Math.round(o.text.x + dx), y: Math.round(o.text.y + dy) };
    else {
      let { x, y, w, h } = o.box; const part = drag.hit.part;
      if (part === 'tl' || part === 'bl') { const nx = Math.min(x + w - 6, x + dx); w = x + w - nx; x = nx; } else w = Math.max(6, w + dx);
      if (part === 'tl' || part === 'tr') { const ny = Math.min(y + h - 6, y + dy); h = y + h - ny; y = ny; } else h = Math.max(6, h + dy);
      s.box = { x: Math.round(x), y: Math.round(y), w: Math.round(w), h: Math.round(h) }; s.boxEdited = true;
    }
    paint();
  };
  canvas.onpointerup = () => { if (drag?.orig.moved) { rebuild(screen); } drag = null; };

  // ---- the Step menu
  const stepIndex = () => (sel ? doc.steps.indexOf(sel) : -1);
  function deleteStep() {
    if (!sel) return;
    push(); const i = doc.steps.indexOf(sel), s = sel;
    const next = doc.steps[i + 1];
    if (s.breakBefore && next && !next.breakBefore) next.breakBefore = true;          // the screen's first step goes: the next one starts the screen
    doc.steps.splice(i, 1); sel = null; rebuild(screen);
  }
  function addStep() {
    const g = groups()[screen]; if (!g) return;
    push();
    const after = sel && g.includes(sel) ? sel : g[g.length - 1], i = doc.steps.indexOf(after);
    const st: Step = { id: `manual_${Date.now().toString(36)}`, seq: 0, breakBefore: false, kind: 'click', manual: true, ts: Date.now(), x: 0, y: 0, box: { x: 0, y: 0, w: 0, h: 0 }, vw: after.vw, vh: after.vh, url: '', title: '', label: '', role: '', _f: false, _a: false, _c: false };
    doc.steps.splice(i + 1, 0, st); sel = st; rebuild(screen);
    const row = list.querySelector<HTMLElement>(`[data-id="${st.id}"]`); if (row) editText(st, row);
  }
  function move(d: -1 | 1) {
    const i = stepIndex(), j = i + d; if (i < 0 || j < 0 || j >= doc.steps.length) return;
    push();
    const a = doc.steps[i], b = doc.steps[j];
    [a.breakBefore, b.breakBefore] = [b.breakBefore, a.breakBefore];                   // a screen keeps its first step's place
    doc.steps[i] = b; doc.steps[j] = a;
    const bb = doc.steps[0]; bb.breakBefore = true;
    rebuild(groups().findIndex((g) => g.includes(a)));
  }
  stepMenuBtn.onclick = () => popup(stepMenuBtn, [
    { label: 'Edit step text', hint: 'Change the instruction for the selected step (Return)', disabled: !sel, run: () => { const r = list.querySelector<HTMLElement>(`[data-id="${sel!.id}"]`); if (sel && r) editText(sel, r); } },
    { label: 'Add a step', hint: 'Add a step by hand to this screen, for something that is not a click', run: addStep },
    { label: 'Delete step', disabled: !sel, run: deleteStep },
    null,
    { label: 'Move up', disabled: stepIndex() <= 0, run: () => move(-1) },
    { label: 'Move down', disabled: stepIndex() < 0 || stepIndex() >= doc.steps.length - 1, run: () => move(1) },
  ]);

  // ---- the Screen menu
  async function screenshot(g: Step[]) {
    const url = pictureOf(key, g); if (!url) return null;
    const img = images.get(url) ?? await loadImage(url); images.set(url, img);
    const view = viewOf(g, img.naturalWidth, img.naturalHeight);
    const c = el('canvas', { width: view.w, height: view.h }); const cx = c.getContext('2d')!;
    cx.translate(-view.x, -view.y); cx.drawImage(img, 0, 0); drawMarks(cx, doc.style, g, img.naturalWidth, view, null);
    return c;
  }
  const copyScreen = async () => { const g = groups()[screen]; if (!g) return; const c = await screenshot(g); if (c) { await xl.copyImage(await toPng(c)); hooks.say('Copied this screen with its boxes and numbers.'); } };
  function mergePrev() { const g = groups()[screen]; if (!g || screen === 0) return; push(); g[0].breakBefore = false; rebuild(screen - 1); }
  function splitHere() { if (!sel) return; const g = groups()[screen]; if (!g || g[0] === sel || !sel._f) return; push(); sel.breakBefore = true; rebuild(screen + 1); }
  function deleteScreen() {
    const g = groups()[screen]; if (!g) return;
    if (!confirm(`Delete screen ${screen + 1} and its ${g.length} ${g.length === 1 ? 'step' : 'steps'}? Undo brings it back.`)) return;
    push(); const ids = new Set(g.map((s) => s.id)); doc.steps = doc.steps.filter((s) => !ids.has(s.id)); sel = null; rebuild(screen);
  }
  screenBtn.onclick = () => popup(screenBtn, [
    { label: 'Copy screenshot', hint: 'Copy this screen with its boxes, numbers and text, to paste into another app', run: copyScreen },
    { label: 'Merge with previous', hint: "Use the previous screen's screenshot for this screen's steps too", disabled: screen === 0, run: mergePrev },
    { label: 'New screenshot from here', hint: 'Start a new screen at the selected step, with the picture taken at that step', disabled: !sel || groups()[screen]?.[0] === sel || !sel._f, run: splitHere },
    null,
    { label: 'Delete screenshot', danger: true, hint: 'Delete this screen and all its steps (Undo brings it back)', run: deleteScreen },
  ]);

  // ---- Appearance
  lookBtn.onclick = () => {
    document.querySelectorAll('.pop').forEach((m) => m.remove());
    const st = doc.style;
    const row = (label: string, ctl: HTMLElement) => el('div', { cls: 'prow' }, el('label', {}, label), ctl);
    const toggle = (label: string, key: 'showBoxes' | 'showNumbers' | 'showText' | 'textNumber') => {
      const b = el('button', { cls: 'switch', role: 'switch', ariaLabel: label } as Partial<HTMLButtonElement>); b.setAttribute('aria-checked', String(!!st[key]));
      b.onclick = () => { push(); st[key] = !st[key]; b.setAttribute('aria-checked', String(st[key])); paint(); };
      return row(label, b);
    };
    const select = (label: string, key: 'boxShape' | 'textStyle', opts: [string, string][]) => {
      const s = el('select', { ariaLabel: label } as Partial<HTMLSelectElement>);
      for (const [v, t] of opts) s.append(el('option', { value: v, textContent: t, selected: st[key] === v }));
      s.onchange = () => { push(); (st[key] as string) = s.value; paint(); };
      return row(label, s);
    };
    const color = (label: string, key: 'boxColor' | 'stepColor') => {
      const i = el('input', { type: 'color', value: st[key], ariaLabel: label } as Partial<HTMLInputElement>);
      i.onchange = () => { push(); st[key] = i.value; paint(); };
      return row(label, i);
    };
    const range = (label: string, key: 'stepSize' | 'textSize', min: number, max: number) => {
      const i = el('input', { type: 'range', min: String(min), max: String(max), value: String(st[key]), ariaLabel: label } as Partial<HTMLInputElement>);
      i.onchange = () => { push(); st[key] = Number(i.value); paint(); };
      i.oninput = () => { st[key] = Number(i.value); paint(); };
      return row(label, i);
    };
    const pop = el('div', { cls: 'pop' }, el('h4', {}, 'Appearance'), toggle('Boxes', 'showBoxes'), select('Box shape', 'boxShape', [['rect', 'Square'], ['rounded', 'Rounded'], ['ellipse', 'Oval']]), color('Box colour', 'boxColor'),
      toggle('Numbers', 'showNumbers'), color('Number colour', 'stepColor'), range('Number size', 'stepSize', 8, 40),
      toggle('Step text on screenshots', 'showText'), toggle('Number the text', 'textNumber'), select('Text style', 'textStyle', [['callout', 'In a box'], ['plain', 'Plain']]), range('Text size', 'textSize', 10, 40));
    document.body.append(pop);
    const r = lookBtn.getBoundingClientRect();
    pop.style.left = `${Math.max(8, Math.min(window.innerWidth - pop.offsetWidth - 8, r.left))}px`; pop.style.top = `${r.bottom + 4}px`;
    const off = (e: Event) => { if (!pop.contains(e.target as Node) && e.target !== lookBtn) { pop.remove(); document.removeEventListener('pointerdown', off, true); } };
    setTimeout(() => document.addEventListener('pointerdown', off, true), 0);
  };

  // ---- Share
  const slug = () => doc.name.replace(/[<>:"/\\|?*\x00-\x1f]/g, '').replace(/\s+/g, ' ').trim().slice(0, 60) || 'session';
  async function exportPictures() {
    const files: { name: string; bytes: Uint8Array }[] = [];
    let i = 0;
    for (const g of groups()) { i++; const c = await screenshot(g); if (c) files.push({ name: `${slug()} - ${String(i).padStart(2, '0')}.png`, bytes: await toPng(c) }); }
    if (!files.length) { hooks.say('There are no screenshots to export.'); return; }
    const dir = await xl.exportFiles({ title: 'Save the screens in', defaultName: `${slug()} - pictures`, files });
    if (dir) hooks.say(`Saved ${files.length} pictures.`);
  }
  const splitTask = (t: string) => { const m = /^(\d[\d.]*)\s+(.*)$/.exec(t.trim()); return m ? { code: m[1], title: m[2].trim() } : { code: '', title: t.trim() }; };
  async function exportPack() {
    const s = await xl.settings(); const template = s.sesTemplate;
    const slides: unknown[] = [], tasks: { task: string; code: string; title: string; firstSlide: number; slides: number[] }[] = [], files: { name: string; bytes: Uint8Array | string }[] = [];
    let no = 0, prevTask: string | null = null;
    const all = { ...doc.style, showText: true };
    for (const g of groups()) {
      const url = pictureOf(key, g); if (!url) continue;
      const img = images.get(url) ?? await loadImage(url); images.set(url, img);
      const view = viewOf(g, img.naturalWidth, img.naturalHeight);
      const c = el('canvas', { width: view.w, height: view.h }); c.getContext('2d')!.drawImage(img, view.x, view.y, view.w, view.h, 0, 0, view.w, view.h);
      no++; const file = `slide-${String(no).padStart(2, '0')}.png`; files.push({ name: file, bytes: await toPng(c) });
      const first = g[0], task = first.task ?? '', { code, title } = splitTask(task), cont = task.length > 0 && task === prevTask; prevTask = task;
      const inView = (r: Rect) => r.x < view.w && r.y < view.h && r.x + r.w > 0 && r.y + r.h > 0;
      const steps = g.map((st, idx) => {
        const box = { x: st.box.x - view.x, y: st.box.y - view.y, w: st.box.w, h: st.box.h };
        const tr = textRect(all, st, img.naturalWidth, view);
        let textBox: Record<string, unknown> | null = null;
        if (tr) { const r = { x: tr.x - view.x, y: tr.y - view.y, w: tr.w, h: tr.h }; textBox = { x: +r.x.toFixed(1), y: +r.y.toFixed(1), w: +r.w.toFixed(1), h: +r.h.toFixed(1), outside: !(r.x + r.w / 2 >= 0 && r.x + r.w / 2 <= view.w && r.y + r.h / 2 >= 0 && r.y + r.h / 2 <= view.h), placed: !!st.textPos }; }
        return { no: st.seq, index: idx + 1, text: plain(st), actionCode: st.actionCode ?? '', label: st.label ?? '', kind: st.kind, box: st.kind !== 'scroll' && inView(box) ? { x: +box.x.toFixed(1), y: +box.y.toFixed(1), w: +box.w.toFixed(1), h: +box.h.toFixed(1) } : null, textBox };
      });
      slides.push({ no, task, taskCode: code, taskTitle: title, continued: cont, image: file, width: view.w, height: view.h, steps });
      if (task) { let t = tasks.find((x) => x.task === task); if (!t) { t = { task, code, title, firstSlide: no, slides: [] }; tasks.push(t); } t.slides.push(no); }
    }
    if (!no) { hooks.say('The session has no screens with a picture.'); return; }
    const ext = /\.(pptx|potx)$/i.exec(template)?.[0].toLowerCase();
    const proc = (doc.procedure ?? {}) as Record<string, unknown>;
    const activity = (proc.activity ?? {}) as Record<string, unknown>;
    const root = { schemaVersion: 2, name: doc.name, generatedAt: new Date().toISOString().slice(0, 19), process: proc.process ?? {}, activity: proc.activity ?? {}, template: ext ? `template${ext}` : null, appendTo: null, diagram: null, tasks, procedure: Array.isArray(proc.tasks) ? proc.tasks : [], slides };
    files.push({ name: 'slides.json', bytes: JSON.stringify(root) });
    const title = typeof activity.title === 'string' && activity.title ? activity.title : doc.name;
    files.push({ name: 'claude-prompt.txt', bytes: `Use the xlcapture-slides skill to build the slide pack for "${title}" from the folder '{{DIR}}'. Follow the skill: use template.pptx in that folder, look at diagram.png (if there is one) to fill in the highlight, run build_deck.py, check the result, and save the PowerPoint in that same folder.` });
    const dir = await xl.exportFiles({ title: 'Save the slide pack in', defaultName: `${slug()} - slide pack`, files });
    if (!dir) return;
    if (ext) await xl.copyTemplate({ dir, template });
    hooks.say(`Slide pack saved with ${no} ${no === 1 ? 'slide' : 'slides'}. Give the folder to Claude with the xlcapture-slides skill.`);
  }
  async function shareSession() { const p = await xl.sessionShare({ key, doc: prepared() }); if (p) hooks.say('Saved a copy only XL-Capture can open.'); }
  async function chooseTemplate() { const p = await xl.chooseTemplate(); if (p) { await xl.setSettings({ sesTemplate: p }); hooks.say('That template will be used for slide packs.'); } }
  shareBtn.onclick = async () => {
    const s = await xl.settings();
    popup(shareBtn, [
      { label: 'Share session...', hint: 'Save a copy that only XL-Capture can open, to send to a colleague', run: shareSession },
      null,
      { label: 'Pictures...', hint: 'Save every screen, marked up, as PNG files', run: exportPictures },
      { label: 'Slide pack for Claude...', hint: 'One slide per screenshot, grouped by task: a folder Claude turns into the slide pack PowerPoint', run: exportPack },
      { label: s.sesTemplate ? `Slide template: ${s.sesTemplate.split(/[\\/]/).pop()}...` : 'Choose the slide template...', hint: 'The PowerPoint template the slide pack is built on', run: chooseTemplate },
    ]);
  };

  // ---- saving
  const prepared = (): SessionDoc => { renumber(doc); doc.name = name.value.trim() || doc.name; return doc; };
  async function save() {
    endEdit(true);
    try { savedPath = await xl.sessionSave({ key, doc: prepared() }); dirty = false; hooks.changed(); hooks.saved(savedPath); syncTools(); hooks.say(`Saved ${savedPath.split(/[\\/]/).pop()}.`); }
    catch (e) { hooks.say(`The session could not be saved: ${(e as Error).message}`); }
  }
  saveBtn.onclick = save;
  undoBtn.onclick = () => restore(undo, redo); redoBtn.onclick = () => restore(redo, undo);
  name.oninput = () => { if (name.value !== doc.name) { push(); doc.name = name.value; } };
  function syncTools() {
    undoBtn.disabled = !undo.length; redoBtn.disabled = !redo.length;
    saveBtn.disabled = false;
    saveBtn.title = shared ? 'This is a shared copy: Save keeps an editable copy in your captures folder' : 'Save the session';
  }

  // ---- keys
  const onKey = (e: KeyboardEvent) => {
    const t = e.target as HTMLElement;
    if (editing || t.tagName === 'INPUT' || t.tagName === 'SELECT' || t.tagName === 'TEXTAREA') return;
    const cmd = e.metaKey || e.ctrlKey, k = e.key.toLowerCase();
    if (cmd && k === 's') { e.preventDefault(); save(); return; }
    if (cmd && k === 'z') { e.preventDefault(); e.shiftKey ? restore(redo, undo) : restore(undo, redo); return; }
    if (cmd && k === 'y') { e.preventDefault(); restore(redo, undo); return; }
    if (cmd && k === 'c') { e.preventDefault(); copyScreen(); return; }
    if (cmd) return;
    if ((k === 'delete' || k === 'backspace') && sel) { e.preventDefault(); deleteStep(); return; }
    if ((k === 'enter' || k === 'f2') && sel) { e.preventDefault(); const r = list.querySelector<HTMLElement>(`[data-id="${sel.id}"]`); if (r) editText(sel, r); return; }
    if (k === 'arrowdown' || k === 'arrowup') {
      e.preventDefault();
      const i = sel ? doc.steps.indexOf(sel) : -1, j = Math.max(0, Math.min(doc.steps.length - 1, i + (k === 'arrowdown' ? 1 : -1)));
      sel = doc.steps[j]; const gi = groups().findIndex((g) => g.includes(sel!)); show(gi);
    }
  };
  window.addEventListener('keydown', onKey);

  rebuild(0);
  return {
    root, key,
    get dirty() { return dirty; },
    get path() { return savedPath; },
    get name() { return doc.name; },
    save,
    destroy() { window.removeEventListener('keydown', onKey); document.querySelectorAll('.menu,.pop').forEach((m) => m.remove()); xl.sessionClose(key); },
  };
}
