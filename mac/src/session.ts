// The session editor: the screens of a recorded session, each with its numbered boxes and steps. Laid out like the Windows
// app's session editor: the steps on the left, the screenshot on the right, Share for pictures and slide packs.
import { el, xl, type SessionDoc, type SessionStyle, type Shape, type Step } from './api';
import { icon } from './icons';
import { form } from './dialog';
import { MAX_PICTURE_PX, pdfOfSlides, pptxBytes, type Slide } from './export';

type Rect = { x: number; y: number; w: number; h: number };
type Hit = { step: Step; part: 'box' | 'badge' | 'text' | 'tl' | 'tr' | 'bl' | 'br' };
interface Hooks { say: (t: string) => void; changed: () => void; saved: (path: string) => void; openFile?: (path: string) => void }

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
const frameUrl = (key: string, s: Step, kind: 'f' | 'a' | 'c') => `media://sess/${key}/${s._src?.[kind] ?? s.id}/${kind}`;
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
// ---- shapes drawn on the screenshot: rectangle, ellipse, highlight, arrow, line (a port of the Windows SessionDoc.DrawShape)
const SHAPE_NAME: Record<Shape['kind'], string> = { rect: 'rectangle', ellipse: 'ellipse', highlight: 'highlight', arrow: 'arrow', line: 'line' };
const isLinear = (sh: Shape) => sh.kind === 'arrow' || sh.kind === 'line';
const shapeBounds = (sh: Shape) => ({ x: Math.min(sh.x1, sh.x2), y: Math.min(sh.y1, sh.y2), w: Math.abs(sh.x2 - sh.x1), h: Math.abs(sh.y2 - sh.y1) });
export function drawShape(ctx: CanvasRenderingContext2D, sh: Shape, k: number) {
  const b = shapeBounds(sh), w = Math.max(1, sh.width * k);
  ctx.save(); ctx.lineWidth = w; ctx.strokeStyle = sh.color; ctx.fillStyle = sh.color;
  if (sh.kind === 'highlight') { ctx.globalAlpha = 90 / 255; ctx.fillRect(b.x, b.y, b.w, b.h); }
  else if (sh.kind === 'rect') { ctx.lineJoin = 'miter'; ctx.strokeRect(b.x, b.y, b.w, b.h); }
  else if (sh.kind === 'ellipse') { ctx.beginPath(); ctx.ellipse(b.x + b.w / 2, b.y + b.h / 2, b.w / 2, b.h / 2, 0, 0, Math.PI * 2); ctx.stroke(); }
  else {
    ctx.lineCap = 'round'; ctx.beginPath(); ctx.moveTo(sh.x1, sh.y1);
    if (sh.kind === 'arrow') {
      // the head is (head wide, 1.15 x head long) line widths, as on Windows; the line stops at its base
      const head = Math.max(3, 2.4 + 0.2 * sh.width), hw = head * w, hl = Math.min(Math.hypot(sh.x2 - sh.x1, sh.y2 - sh.y1), head * 1.15 * w), a = Math.atan2(sh.y2 - sh.y1, sh.x2 - sh.x1);
      const bx = sh.x2 - Math.cos(a) * hl, by = sh.y2 - Math.sin(a) * hl;
      ctx.lineTo(bx, by); ctx.stroke();
      ctx.beginPath(); ctx.moveTo(sh.x2, sh.y2); ctx.lineTo(bx + Math.sin(a) * hw / 2, by - Math.cos(a) * hw / 2); ctx.lineTo(bx - Math.sin(a) * hw / 2, by + Math.cos(a) * hw / 2); ctx.closePath(); ctx.fill();
    } else { ctx.lineTo(sh.x2, sh.y2); ctx.stroke(); }
  }
  ctx.restore();
}
/** boxes, numbered badges and (if on) the step text for one screen; origin is the top-left of the whole picture */
export function drawMarks(ctx: CanvasRenderingContext2D, st: SessionStyle, g: Step[], width: number, view: Rect, highlight: Step | null) {
  const k = Math.max(1, width / 1600);
  for (const s of g) {
    const hi = !highlight || s === highlight, r = st.stepSize * k, c = badgeCenter(s, st, width);
    if (s.shapes) for (const sh of s.shapes) drawShape(ctx, sh, k);      // the shapes go under the boxes and numbers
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

const loadImage = (url: string) => new Promise<HTMLImageElement>((res, rej) => { const i = new Image(); i.crossOrigin = 'anonymous'; i.onload = () => res(i); i.onerror = () => rej(new Error('picture')); i.src = url; });
const toPng = (c: HTMLCanvasElement) => new Promise<Uint8Array>((res, rej) => c.toBlob(async (b) => (b ? res(new Uint8Array(await b.arrayBuffer())) : rej(new Error('png'))), 'image/png'));

// ---- the editor

export function sessionView(key: string, path: string, shared: boolean, source: SessionDoc, hooks: Hooks) {
  let doc: SessionDoc = JSON.parse(JSON.stringify(source));
  let screen = 0, sel: Step | null = null, zoomK = 1, dirty = false, savedPath = path, editing: HTMLInputElement | null = null;
  // the list on the left: a heading where a task starts, a row for each screen, a row for each step. Several rows can be picked (Ctrl/Cmd or Shift + click).
  type Row = { kind: 'head' | 'screen' | 'step'; key: string; group: number; task: string; screens: number; steps: number; step?: Step; el?: HTMLElement };
  let rows: Row[] = [];
  let picked = new Set<string>(), anchorKey = '';
  let dragScreens: number[] = [], drop: { before: number; task: string; row: Row; below: boolean } | null = null;
  const undo: string[] = [], redo: string[] = [];
  const images = new Map<string, HTMLImageElement>();
  // shapes drawn on the screenshot: the kind being drawn (null: none), the shape chosen, and a drag of one
  let drawKind: Shape['kind'] | null = null, selShape: { step: Step; shape: Shape } | null = null;
  let sdrag: null | { mode: 'new' | 'move' | 'handle'; handle: number; from: { x: number; y: number }; before: Shape; step: Step; shape: Shape; snapBefore: string; moved: boolean } = null;

  // ---- the frame
  const name = el('input', { type: 'text', ariaLabel: 'Session name' } as Partial<HTMLInputElement>);
  name.value = doc.name;
  const meta = el('div', { cls: 'meta' });
  const list = el('div', { cls: 'steps', role: 'listbox', ariaLabel: 'Steps', tabIndex: 0 } as Partial<HTMLDivElement>);
  list.setAttribute('aria-multiselectable', 'true');
  const stepMenuBtn = menuButton('Step', 'Edit, add, delete or move the selected step');
  const taskMenuBtn = menuButton('Task', 'Group screens into tasks: a task is a name for several screenshots');
  const head = el('div', { cls: 'shead' }, el('label', {}, 'Session name'), name, meta);
  const side = el('div', { cls: 'sside' }, head, list, el('div', { cls: 'sactions' }, stepMenuBtn, taskMenuBtn));

  const prev = el('button', { cls: 'btn icon', title: 'Previous screen' }, icon('chevronLeft', 16));
  const next = el('button', { cls: 'btn icon', title: 'Next screen' }, icon('chevron', 16));
  const screenLabel = el('span', { cls: 'slabel' });
  const openVideoBtn = el('button', { cls: 'btn', title: 'Open the video of this recording in the video editor (made when Also record a video is on)' }, 'Open video');
  const zoomOut = el('button', { cls: 'btn icon quiet', title: 'Zoom out' }, icon('minus', 16));
  const zoomIn = el('button', { cls: 'btn icon quiet', title: 'Zoom in' }, icon('plus', 16));
  const fit = el('button', { cls: 'btn icon quiet', title: 'Fit: show the whole screenshot' }, icon('fit', 16));
  const zoomLabel = el('span', { cls: 'slabel', css: 'min-width:48px' });
  const shareBtn = menuButton('Share', 'Share this session or export its screens');
  const saveBtn = el('button', { cls: 'btn primary', title: 'Save the session' }, icon('save', 16), 'Save');
  const bar = el('div', { cls: 'sbar' }, prev, screenLabel, next, openVideoBtn, el('span', { cls: 'grow' }), zoomOut, zoomLabel, zoomIn, fit, el('span', { cls: 'sep' }), shareBtn, saveBtn);
  const screenBtn = menuButton('Screen', 'Merge, split or delete this screen');
  const shapesBtn = menuButton('Shapes', 'Draw rectangles, ellipses, arrows, lines and highlights on the screenshot');
  const lookBtn = el('button', { cls: 'btn' }, icon('gear', 16), 'Appearance');
  const undoBtn = el('button', { cls: 'btn icon quiet', title: 'Undo the last change' }, icon('undo', 16));
  const redoBtn = el('button', { cls: 'btn icon quiet', title: 'Redo' }, icon('redo', 16));
  const tools = el('div', { cls: 'sbar tools' }, screenBtn, shapesBtn, lookBtn, el('span', { cls: 'grow' }), undoBtn, redoBtn);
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
  function popup(anchor: Pick<HTMLElement, 'getBoundingClientRect'>, items: (null | { label: string; run: () => void; disabled?: boolean; danger?: boolean; hint?: string })[]) {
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
    selShape = null; drawKind = null; doc.name = s.name; doc.style = s.style; doc.steps = s.steps; name.value = s.name; sel = sel ? doc.steps.find((x) => x.id === sel!.id) ?? null : null;
    markDirty(); rebuild(screen);
  };
  const markDirty = () => { dirty = true; hooks.changed(); syncTools(); };

  // ---- the steps on the left
  const groups = () => groupsOf(doc);
  const taskOf = (gi: number) => (groups()[gi]?.[0].task ?? '').trim();
  const keyOfGroup = (g: Step[]) => `g:${g[0].id}`;
  const focusKey = () => { const g = groups()[screen]; return sel ? `s:${sel.id}` : g ? keyOfGroup(g) : ''; };
  function rebuild(keep = screen) {
    const g = groups();
    screen = Math.max(0, Math.min(g.length - 1, keep));
    renumber(doc);
    const tasks = new Set(doc.steps.map((s) => s.task).filter(Boolean)).size;
    meta.textContent = `${tasks ? `${tasks} ${tasks === 1 ? 'task' : 'tasks'}, ` : ''}${doc.steps.length} ${doc.steps.length === 1 ? 'step' : 'steps'} on ${g.length} ${g.length === 1 ? 'screen' : 'screens'}  ·  recorded ${new Date(doc.startedAt).toLocaleString(undefined, { day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' })}`;
    rows = [];
    g.forEach((grp, gi) => {
      const tk = taskOf(gi);
      if (tk && (gi === 0 || taskOf(gi - 1) !== tk)) {                         // a heading where a task starts: how many screens and steps it has
        let n = 1, st = grp.length; while (gi + n < g.length && taskOf(gi + n) === tk) { st += g[gi + n].length; n++; }
        rows.push({ kind: 'head', key: `h:${grp[0].id}`, group: gi, task: tk, screens: n, steps: st });
      }
      rows.push({ kind: 'screen', key: keyOfGroup(grp), group: gi, task: tk, screens: 1, steps: grp.length });
      for (const s of grp) rows.push({ kind: 'step', key: `s:${s.id}`, group: gi, task: tk, screens: 1, steps: 1, step: s });
    });
    const keys = new Set(rows.map((r) => r.key));
    picked = new Set([...picked].filter((k) => keys.has(k)));
    list.replaceChildren(...rows.map(rowElement));
    show(screen, picked.size > 1);
  }
  function rowElement(r: Row) {
    let e: HTMLElement;
    if (r.kind === 'head') {
      e = el('div', { cls: 'row taskrow', tabIndex: -1, draggable: true, title: 'A task. Double-click to rename it; drag it to move all its screens' } as Partial<HTMLDivElement>, el('b', {}, r.task), el('span', { cls: 'sub' }, `${r.screens} ${r.screens === 1 ? 'screen' : 'screens'}  ·  ${r.steps} ${r.steps === 1 ? 'step' : 'steps'}`));
      e.ondblclick = () => { choose(r, false, false); renameTask(); };
    } else if (r.kind === 'screen') {
      const first = groups()[r.group][0];
      e = el('div', { cls: 'row screenrow', tabIndex: -1, draggable: true, title: 'Drag onto another task to move this screen there' } as Partial<HTMLDivElement>, el('b', {}, `Screen ${r.group + 1}`), first.title ? el('span', { cls: 'ttl' }, first.title) : null, el('span', { cls: 'sub' }, `${r.steps} ${r.steps === 1 ? 'step' : 'steps'}`));
    } else {
      const s = r.step!;
      e = el('div', { cls: 'row steprow', tabIndex: -1 } as Partial<HTMLDivElement>, el('span', { cls: 'num' }, String(s.seq)), el('span', { cls: 'txt' }, plain(s)));
      e.dataset.id = s.id;
      e.ondblclick = () => editText(s, e);
    }
    e.dataset.key = r.key; r.el = e;
    e.onclick = (ev) => choose(r, ev.shiftKey, ev.metaKey || ev.ctrlKey);
    e.oncontextmenu = (ev) => { ev.preventDefault(); if (!picked.has(r.key)) choose(r, false, false); rowMenu(ev.clientX, ev.clientY); };
    if (r.kind !== 'step') {
      e.ondragstart = (ev) => dragStart(r, ev);
      e.ondragend = () => { dragScreens = []; clearDrop(); };
    }
    return e;
  }
  // click: one row; Ctrl/Cmd adds or takes away a row; Shift picks everything from the last row clicked
  function choose(r: Row, shift: boolean, toggle: boolean) {
    endEdit(true);
    if (shift && anchorKey && rows.some((x) => x.key === anchorKey)) {
      const a = rows.findIndex((x) => x.key === anchorKey), b = rows.findIndex((x) => x.key === r.key);
      picked = new Set(rows.slice(Math.min(a, b), Math.max(a, b) + 1).map((x) => x.key));
    } else if (toggle) {
      if (picked.has(r.key)) picked.delete(r.key); else picked.add(r.key);
      anchorKey = r.key;
    } else { picked = new Set([r.key]); anchorKey = r.key; }
    sel = r.kind === 'step' ? r.step! : null;
    show(r.group, picked.size > 1 || toggle || shift);
  }
  function show(gi: number, keepPicked = false) {
    screen = gi;
    if (!keepPicked) { picked = new Set([focusKey()]); anchorKey = focusKey(); }
    for (const r of rows) r.el?.setAttribute('aria-selected', String(picked.has(r.key)));
    list.querySelector<HTMLElement>('.row[aria-selected="true"]')?.scrollIntoView({ block: 'nearest' });
    draw(); syncTools();
  }

  // ---- several screens at once: deleting them, and dragging them onto another task
  const pickedRows = () => rows.filter((r) => picked.has(r.key));
  /** the screens the picked rows cover: screen rows, and every screen of a picked task heading */
  function pickedScreens() {
    const gs = new Set<number>();
    for (const r of pickedRows()) { if (r.kind === 'head') for (let g = r.group; g < r.group + r.screens; g++) gs.add(g); else if (r.kind === 'screen') gs.add(r.group); }
    return [...gs].sort((x, y) => x - y);
  }
  /** take a step out; the first step of a screen holds that screen's settings and picture, so they go to the next step on the same screen */
  function removeStep(s: Step) {
    const i = doc.steps.indexOf(s); if (i < 0) return;
    const next = doc.steps[i + 1];
    if (s.breakBefore && next && !next.breakBefore) {
      next.breakBefore = true;
      next._src = { ...(next._src ?? {}) };
      if (!next._f && s._f) { next._f = true; next._src.f = s._src?.f ?? s.id; }
      if (!next._a && s._a) { next._a = true; next._src.a = s._src?.a ?? s.id; }
      if (s._c) { next._c = true; next._src.c = s._src?.c ?? s.id; }
      next.frameFrom = s.frameFrom; next.crop = s.crop ? { ...s.crop } : s.crop;
      if (!next.task && s.task) next.task = s.task;
    }
    doc.steps.splice(i, 1);
  }
  function deleteSelection() {
    const pr = pickedRows(); if (!pr.length) return;
    if (pr.length === 1 && pr[0].kind === 'step') { deleteStep(); return; }
    if (pr.length === 1 && pr[0].kind === 'head') { hooks.say("To delete a task's screens, select them (click the first, Shift+click the last), then press Delete."); return; }
    const gs = pickedScreens(), g = groups(), inGs = new Set(gs);
    const lone = pr.filter((r) => r.kind === 'step' && !inGs.has(r.group)).map((r) => r.step!);
    const n = gs.reduce((t, x) => t + g[x].length, 0) + lone.length;
    if (!gs.length && !lone.length) return;
    push();
    const first = gs.length ? gs[0] : g.findIndex((x) => x.includes(lone[0]));
    for (const x of gs) for (const st of g[x]) doc.steps.splice(doc.steps.indexOf(st), 1);
    for (const st of lone) removeStep(st);
    sel = null; picked = new Set();
    rebuild(Math.min(first, Math.max(0, groups().length - 1)));
    hooks.say(`Deleted ${gs.length ? `${gs.length} ${gs.length === 1 ? 'screenshot' : 'screenshots'} with ` : ''}${n} ${n === 1 ? 'step' : 'steps'}. Undo brings them back.`);
  }
  /** put the screens (by number) before screen `before` (groups().length: at the end), in the task `task` */
  function moveScreens(moving: number[], before: number, task: string) {
    const g = groups(); moving = [...new Set(moving)].filter((x) => x >= 0 && x < g.length).sort((x, y) => x - y); if (!moving.length) return;
    const keep = g.map((_, i) => i).filter((i) => !moving.includes(i)), pos = keep.filter((i) => i < before).length;
    const order = keep.map((i) => g[i]); order.splice(pos, 0, ...moving.map((i) => g[i]));
    const same = order.every((x, i) => x === g[i]) && moving.every((i) => g[i].every((x) => (x.task ?? '') === task)); if (same) return;
    push();
    for (const i of moving) { for (const x of g[i]) { if (task) x.task = task; else delete x.task; } g[i][0].breakBefore = true; }
    doc.steps = order.flat(); sel = null;
    picked = new Set(moving.map((i) => keyOfGroup(g[i])));
    rebuild(pos); anchorKey = keyOfGroup(groups()[pos]);
    const what = moving.length === 1 ? `screen ${pos + 1}` : `${moving.length} screens`;
    hooks.say(task ? `Moved ${what} into the task “${task}”.` : `Moved ${what}. ${moving.length === 1 ? 'It is' : 'They are'} not in a task.`);
  }
  function dragStart(r: Row, ev: DragEvent) {
    // a row that is one of several picked rows takes the others with it
    const inSel = picked.has(r.key) && picked.size > 1;
    dragScreens = inSel ? pickedScreens() : r.kind === 'head' ? Array.from({ length: r.screens }, (_, i) => r.group + i) : [r.group];
    if (!dragScreens.length) dragScreens = [r.group];
    ev.dataTransfer!.effectAllowed = 'move'; ev.dataTransfer!.setData('text/plain', `${dragScreens.length} screens`);
    if (!inSel) { picked = new Set([r.key]); for (const x of rows) x.el?.setAttribute('aria-selected', String(picked.has(x.key))); }
  }
  /** where screens dropped at a point go: on a task's heading, to the start of that task; on the top half of a screen, before it in its task;
      on its lower half or one of its steps, after it in its task; below the list, at the end */
  function dropTarget(clientY: number, target: EventTarget | null) {
    const g = groups(), rowEl = (target as HTMLElement | null)?.closest?.('.row') as HTMLElement | null;
    const r = rowEl ? rows.find((x) => x.el === rowEl) : undefined;
    const last = rows[rows.length - 1];
    if (!r) return { before: g.length, task: taskOf(g.length - 1), row: last, below: true };
    if (r.kind === 'head') return { before: r.group, task: r.task, row: r, below: false };
    const rc = rowEl!.getBoundingClientRect();
    if (r.kind === 'screen' && clientY < rc.top + rc.height / 2) return { before: r.group, task: taskOf(r.group), row: r, below: false };
    let line = r; for (const x of rows) if (x.group === r.group && x.kind !== 'head') line = x;           // the last row of this screen
    return { before: r.group + 1, task: taskOf(r.group), row: line, below: true };
  }
  function clearDrop() { list.querySelectorAll('.dropabove,.dropbelow').forEach((e) => e.classList.remove('dropabove', 'dropbelow')); drop = null; }
  list.ondragover = (ev) => {
    if (!dragScreens.length) return;
    ev.preventDefault(); ev.dataTransfer!.dropEffect = 'move';
    const lr = list.getBoundingClientRect();
    if (ev.clientY < lr.top + 24) list.scrollTop -= 12; else if (ev.clientY > lr.bottom - 24) list.scrollTop += 12;
    const d = dropTarget(ev.clientY, ev.target);
    if (drop && drop.row === d.row && drop.below === d.below) return;
    clearDrop(); drop = d; d.row.el?.classList.add(d.below ? 'dropbelow' : 'dropabove');
  };
  list.ondragleave = (ev) => { if (!list.contains(ev.relatedTarget as Node | null)) clearDrop(); };
  list.ondrop = (ev) => {
    if (!dragScreens.length) return;
    ev.preventDefault();
    const d = dropTarget(ev.clientY, ev.target), moving = dragScreens; dragScreens = []; clearDrop();
    moveScreens(moving, d.before, d.task);
  };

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
    if (selShape && g.includes(selShape.step) && selShape.step.shapes?.includes(selShape.shape)) {         // the handles of the chosen shape
      const hs = 5 / scale(), lw = 1.5 / scale(), sh = selShape.shape;
      ctx.save(); ctx.lineWidth = lw; ctx.strokeStyle = '#0b7a6a';
      if (!isLinear(sh)) { const b = shapeBounds(sh); ctx.setLineDash([6 / scale(), 4 / scale()]); ctx.strokeRect(b.x, b.y, b.w, b.h); ctx.setLineDash([]); }
      ctx.fillStyle = '#fff';
      for (const [hx, hy] of shapeHandles(sh)) { ctx.fillRect(hx - hs, hy - hs, hs * 2, hs * 2); ctx.strokeRect(hx - hs, hy - hs, hs * 2, hs * 2); }
      ctx.restore();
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

  // ---- shapes: choose, draw, move, resize, recolour, delete
  const shapeTol = () => 7 / scale();
  const shapeOwner = () => { const g = groups()[screen]; return sel && g.includes(sel) ? sel : g[0]; };
  const shapeHandles = (sh: Shape): [number, number][] => { if (isLinear(sh)) return [[sh.x1, sh.y1], [sh.x2, sh.y2]]; const b = shapeBounds(sh); return [[b.x, b.y], [b.x + b.w, b.y], [b.x, b.y + b.h], [b.x + b.w, b.y + b.h]]; };
  function shapeHandleAt(sh: Shape, p: { x: number; y: number }) {
    const tol = shapeTol() * 1.4, hs = shapeHandles(sh);
    for (let i = hs.length - 1; i >= 0; i--) if (Math.hypot(p.x - hs[i][0], p.y - hs[i][1]) <= tol) return i;
    return -1;
  }
  /** on the line (or in a highlight); the chosen shape can also be taken from inside */
  function shapeHit(sh: Shape, p: { x: number; y: number }, tol: number, inside: boolean) {
    tol += sh.width * 0.5; const b = shapeBounds(sh);
    if (isLinear(sh)) {
      const vx = sh.x2 - sh.x1, vy = sh.y2 - sh.y1, len2 = vx * vx + vy * vy, t = len2 <= 0 ? 0 : Math.max(0, Math.min(1, ((p.x - sh.x1) * vx + (p.y - sh.y1) * vy) / len2));
      return Math.hypot(p.x - (sh.x1 + t * vx), p.y - (sh.y1 + t * vy)) <= tol;
    }
    if (p.x < b.x - tol || p.x > b.x + b.w + tol || p.y < b.y - tol || p.y > b.y + b.h + tol) return false;
    if (sh.kind === 'highlight' || inside) return true;
    if (sh.kind === 'ellipse') {
      const rx = Math.max(1, b.w / 2), ry = Math.max(1, b.h / 2), dx = (p.x - (b.x + rx)) / rx, dy = (p.y - (b.y + ry)) / ry;
      return Math.abs(Math.hypot(dx, dy) - 1) * Math.min(rx, ry) <= tol;
    }
    return !(p.x > b.x + tol && p.x < b.x + b.w - tol && p.y > b.y + tol && p.y < b.y + b.h - tol);
  }
  function shapeAt(p: { x: number; y: number }): { step: Step; shape: Shape } | null {
    if (!cur) return null; const tol = shapeTol(), g = groups()[screen]; if (!g) return null;
    if (selShape && g.includes(selShape.step) && selShape.step.shapes?.includes(selShape.shape) && shapeHit(selShape.shape, p, tol, true)) return selShape;
    for (let i = g.length - 1; i >= 0; i--) { const l = g[i].shapes; if (!l) continue; for (let j = l.length - 1; j >= 0; j--) if (shapeHit(l[j], p, tol, false)) return { step: g[i], shape: l[j] }; }
    return null;
  }
  function startShape(kind: Shape['kind']) {
    if (!cur) { hooks.say('This screen has no picture to draw on.'); return; }
    drawKind = kind; selShape = null; canvas.style.cursor = 'crosshair'; paint();
    hooks.say(`Drag on the screenshot to draw ${kind === 'arrow' ? 'an' : 'a'} ${SHAPE_NAME[kind]}. Esc stops.`);
  }
  const clampPt = (p: { x: number; y: number }) => ({ x: Math.max(0, Math.min(cur!.width, p.x)), y: Math.max(0, Math.min(cur!.img.naturalHeight, p.y)) });
  /** a new shape: it is added at once, so it shows as it is dragged; a click without a drag leaves nothing behind */
  function beginShape(p0: { x: number; y: number }, e: PointerEvent) {
    const p = clampPt(p0), before = snap(), owner = shapeOwner();
    const shape: Shape = { kind: drawKind!, x1: p.x, y1: p.y, x2: p.x, y2: p.y, color: doc.style.shapeColor ?? '#e01a3a', width: doc.style.shapeWidth ?? 3 };
    owner.shapes = [...(owner.shapes ?? []), shape]; selShape = { step: owner, shape };
    sdrag = { mode: 'new', handle: -1, from: p, before: { ...shape }, step: owner, shape, snapBefore: before, moved: false };
    canvas.setPointerCapture(e.pointerId); paint();
  }
  function startShapeDrag(mode: 'move' | 'handle', handle: number, p: { x: number; y: number }, e: PointerEvent) {
    const sh = selShape!;
    sdrag = { mode, handle, from: p, before: { ...sh.shape }, step: sh.step, shape: sh.shape, snapBefore: snap(), moved: false };
    canvas.setPointerCapture(e.pointerId);
  }
  function dragShape(p0: { x: number; y: number }) {
    const d = sdrag!, sh = d.shape, p = clampPt(p0), W = cur!.width, H = cur!.img.naturalHeight;
    if (d.mode === 'move' && Math.hypot(p0.x - d.from.x, p0.y - d.from.y) < 3 && !d.moved) return;
    d.moved = true;
    if (d.mode === 'new') { sh.x2 = p.x; sh.y2 = p.y; return; }
    if (d.mode === 'move') {
      const b = d.before, minx = Math.min(b.x1, b.x2), maxx = Math.max(b.x1, b.x2), miny = Math.min(b.y1, b.y2), maxy = Math.max(b.y1, b.y2);
      const dx = Math.max(-minx, Math.min(W - maxx, p0.x - d.from.x)), dy = Math.max(-miny, Math.min(H - maxy, p0.y - d.from.y));
      sh.x1 = b.x1 + dx; sh.y1 = b.y1 + dy; sh.x2 = b.x2 + dx; sh.y2 = b.y2 + dy; return;
    }
    if (isLinear(sh)) { if (d.handle === 0) { sh.x1 = p.x; sh.y1 = p.y; } else { sh.x2 = p.x; sh.y2 = p.y; } return; }
    // the corner being dragged moves; the opposite corner stays (handles: 0 top left, 1 top right, 2 bottom left, 3 bottom right)
    const b = shapeBounds(d.before); let l = b.x, t = b.y, rt = b.x + b.w, bt = b.y + b.h;
    if (d.handle % 2 === 0) l = p.x; else rt = p.x; if (d.handle < 2) t = p.y; else bt = p.y;
    sh.x1 = l; sh.y1 = t; sh.x2 = rt; sh.y2 = bt;
  }
  function endShapeDrag() {
    const d = sdrag!; sdrag = null;
    if (d.mode === 'new') {
      const tol = shapeTol() * 1.5, b = shapeBounds(d.shape), tiny = isLinear(d.shape) ? Math.hypot(d.shape.x2 - d.shape.x1, d.shape.y2 - d.shape.y1) < tol : b.w < tol && b.h < tol;
      if (tiny) { d.step.shapes = d.step.shapes!.filter((x) => x !== d.shape); if (!d.step.shapes.length) delete d.step.shapes; selShape = null; paint(); return; }       // a click, not a shape
      undo.push(d.snapBefore); if (undo.length > 100) undo.shift(); redo.length = 0; markDirty(); drawKind = null; canvas.style.cursor = 'default'; paint(); return;
    }
    if (d.moved) { undo.push(d.snapBefore); if (undo.length > 100) undo.shift(); redo.length = 0; markDirty(); }
    paint();
  }
  const shapeValid = () => !!(selShape && selShape.step.shapes?.includes(selShape.shape));
  function deleteShape() {
    if (!shapeValid()) { hooks.say('Click a shape on the screenshot first.'); return; }
    push(); const st = selShape!.step; st.shapes = st.shapes!.filter((x) => x !== selShape!.shape); if (!st.shapes.length) delete st.shapes; selShape = null; paint();
  }
  function deleteAllShapes() {
    const g = groups()[screen]; if (!g || !g.some((x) => x.shapes?.length)) { hooks.say('There are no shapes on this screen.'); return; }
    push(); for (const x of g) delete x.shapes; selShape = null; paint();
  }
  function shapeColour() {
    const i = el('input', { type: 'color', value: doc.style.shapeColor ?? '#e01a3a', ariaLabel: 'Shape colour' } as Partial<HTMLInputElement>);
    i.style.cssText = 'position:fixed;left:-200px;top:0;opacity:0';
    i.onchange = () => { push(); doc.style.shapeColor = i.value; if (shapeValid()) selShape!.shape.color = i.value; paint(); i.remove(); };
    document.body.append(i); i.click(); setTimeout(() => i.remove(), 60000);
  }
  function shapeWidthSet(w: number) { push(); doc.style.shapeWidth = w; if (shapeValid()) selShape!.shape.width = w; paint(); }
  shapesBtn.onclick = () => popup(shapesBtn, [
    ...(['rect', 'ellipse', 'arrow', 'line', 'highlight'] as Shape['kind'][]).map((k) => ({ label: `Draw ${k === 'arrow' ? 'an' : 'a'} ${SHAPE_NAME[k]}`, hint: `Drag on the screenshot to draw ${k === 'arrow' ? 'an' : 'a'} ${SHAPE_NAME[k]}. Then drag it to move it, or drag its handles to change it. Esc stops drawing.`, run: () => startShape(k) })),
    null,
    { label: 'Shape colour...', hint: 'The colour of the shapes you draw next (and of the chosen shape)', run: shapeColour },
    ...([['Thin', 2], ['Medium', 3], ['Thick', 6], ['Extra thick', 10]] as [string, number][]).map(([t, w]) => ({ label: `Line width: ${t}${(doc.style.shapeWidth ?? 3) === w ? '  ✓' : ''}`, run: () => shapeWidthSet(w) })),
    null,
    { label: 'Delete the selected shape', hint: 'Remove the shape you clicked (Delete)', disabled: !shapeValid(), run: deleteShape },
    { label: 'Delete all the shapes on this screen', hint: 'Remove every shape drawn on this screenshot (Undo brings them back)', run: deleteAllShapes },
  ]);

  // ---- copying steps: a step's box, number, text and shapes, pasted on this screenshot or another one (in this session, or one opened later)
  const CLIP_KEY = 'xlcapture-copied-steps';
  const copiedSteps = (): Step[] => { try { const v = JSON.parse(localStorage.getItem(CLIP_KEY) ?? '[]'); return Array.isArray(v) ? v : []; } catch { return []; } };
  /** the steps the picked rows cover: picked step rows, and every step of a picked screen or task; with nothing picked, the step the person is on */
  function stepsToCopy(): Step[] {
    const l: Step[] = [];
    for (const r of pickedRows()) if (r.step && !l.includes(r.step)) l.push(r.step);
    for (const gi of pickedScreens()) for (const s of groups()[gi]) if (!l.includes(s)) l.push(s);
    if (!l.length && sel) l.push(sel);
    return l.sort((a, b) => doc.steps.indexOf(a) - doc.steps.indexOf(b));
  }
  function copySteps() {
    const l = stepsToCopy(); if (!l.length) { hooks.say('Select the steps to copy first (Ctrl or Cmd + click, or Shift + click, for several).'); return; }
    localStorage.setItem(CLIP_KEY, JSON.stringify(l.map((s) => { const c = JSON.parse(JSON.stringify(s)) as Step; delete c._src; return c; })));
    hooks.say(`Copied ${l.length === 1 ? `step ${l[0].seq}` : `${l.length} steps`}. Go to a screenshot and paste (Ctrl or Cmd + V), or right-click where the box should go and choose Paste steps here.`);
  }
  const sameBox = (a: Step['box'], b: Step['box']) => a.x === b.x && a.y === b.y && a.w === b.w && a.h === b.h;
  /** at: the point on the picture the first pasted box is centred on (the others keep their places around it) */
  function placeCopies(src: Step[], at: { x: number; y: number } | null, verb: string) {
    const g = groups()[screen]; if (!g || !src.length) return;
    const first = g[0], after = sel && g.includes(sel) ? sel : g[g.length - 1], w = cur?.width ?? Math.max(1, first.vw), h = cur?.img.naturalHeight ?? Math.max(1, first.vh);
    let dx = 0, dy = 0; const b0 = src[0].box;
    if (at) { dx = at.x - (b0.x + b0.w / 2); dy = at.y - (b0.y + b0.h / 2); }
    else if (src.some((c) => g.some((s) => s.id === c.id || sameBox(s.box, c.box)))) dx = dy = 16 * Math.max(1, w / 1600);      // on a screen that has them already: a little down and to the right, so the copy shows
    const boxes = src.map((c) => c.box).filter((b) => b.w > 0 && b.h > 0);
    if (boxes.length) {                                                   // kept on the picture: the boxes together are moved back inside it
      const rt = Math.max(...boxes.map((b) => b.x + b.w)) + dx, bt = Math.max(...boxes.map((b) => b.y + b.h)) + dy;
      if (rt > w) dx -= rt - w; if (bt > h) dy -= bt - h;
      const l = Math.min(...boxes.map((b) => b.x)) + dx, t = Math.min(...boxes.map((b) => b.y)) + dy; if (l < 0) dx -= l; if (t < 0) dy -= t;
    }
    const mx = Math.round(dx), my = Math.round(dy), stamp = Date.now().toString(36), made: Step[] = [];
    src.forEach((c, i) => {
      const s = JSON.parse(JSON.stringify(c)) as Step;
      s.id = `${doc.id}_p${stamp}_${i}`; s.seq = 0;
      // the copy is a step on this screen: no picture of its own, the screen's task and size; it is shown and exported, but a replay does not act on it
      s.breakBefore = false; s._f = s._a = s._c = false; delete s._src; delete s.frameFrom; s.crop = null; delete s.frameW; delete s.frameH;
      s.decor = true; delete s.param; s.typed = false; delete s.expect; if (first.task) s.task = first.task; else delete s.task; s.vw = first.vw; s.vh = first.vh; s.ts = Date.now();
      s.box = { x: s.box.x + mx, y: s.box.y + my, w: s.box.w, h: s.box.h }; s.x += mx; s.y += my; s.boxEdited = true;
      if (s.badgePos) s.badgePos = { x: s.badgePos.x + mx, y: s.badgePos.y + my };
      if (s.textPos) s.textPos = { x: s.textPos.x + mx, y: s.textPos.y + my };
      if (s.shapes) s.shapes = s.shapes.map((sh) => ({ ...sh, x1: sh.x1 + mx, y1: sh.y1 + my, x2: sh.x2 + mx, y2: sh.y2 + my }));
      made.push(s);
    });
    push(); doc.steps.splice(doc.steps.indexOf(after) + 1, 0, ...made); sel = made[made.length - 1]; picked = new Set(made.map((s) => `s:${s.id}`));
    rebuild(screen); for (const r of rows) r.el?.setAttribute('aria-selected', String(picked.has(r.key)));
    hooks.say(`${verb} ${made.length === 1 ? 'a step' : `${made.length} steps`} on screen ${screen + 1}. They are only shown: a replay does not act on them. Undo removes them.`);
  }
  function pasteSteps(at: { x: number; y: number } | null = null) {
    const src = copiedSteps(); if (!src.length) { hooks.say('Copy one or more steps first: select them, then Ctrl or Cmd + C (or Step > Copy steps).'); return; }
    placeCopies(src, at, 'Pasted');
  }
  function duplicateSteps() {
    const l = stepsToCopy(); if (!l.length) { hooks.say('Select the steps to duplicate first.'); return; }
    const gi = groups().findIndex((g) => g.includes(l[l.length - 1])); if (gi >= 0) screen = gi; sel = l[l.length - 1];
    placeCopies(l.map((s) => { const c = JSON.parse(JSON.stringify(s)) as Step; delete c._src; return c; }), null, 'Duplicated');
  }
  canvas.oncontextmenu = (e) => {
    e.preventDefault(); if (!cur) return;
    const at = pt(e as unknown as PointerEvent);
    popup({ getBoundingClientRect: () => new DOMRect(e.clientX, e.clientY, 0, 0) }, [
      { label: 'Paste steps here', hint: 'Paste the copied steps with the first box where you clicked (Ctrl or Cmd + V pastes them in the same place)', disabled: !copiedSteps().length, run: () => pasteSteps(at) },
      { label: "Copy this screen's steps", hint: 'Copy every step on this screenshot, to paste on another one', run: () => { picked = new Set([keyOfGroup(groups()[screen])]); for (const r of rows) r.el?.setAttribute('aria-selected', String(picked.has(r.key))); copySteps(); } },
    ]);
  };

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
    const p = pt(e);
    if (drawKind) { beginShape(p, e); return; }
    if (selShape) { const hh = shapeHandleAt(selShape.shape, p); if (hh >= 0) { startShapeDrag('handle', hh, p, e); return; } }
    let h = hitAt(p);
    if (!h || h.part === 'box') { const hit = shapeAt(p); if (hit) { selShape = hit; startShapeDrag('move', -1, p, e); paint(); return; } }       // a shape is taken before the box under it
    if (!h) { if (selShape) { selShape = null; paint(); } if (sel) { sel = null; picked = new Set(); rebuild(screen); } return; }
    if (selShape) selShape = null;
    if (sel !== h.step) { sel = h.step; picked = new Set([`s:${h.step.id}`]); anchorKey = `s:${h.step.id}`; for (const r of rows) r.el?.setAttribute('aria-selected', String(picked.has(r.key))); paint(); syncTools(); }
    const tr = doc.style.showText ? textRect(doc.style, h.step, cur.width, cur.view) : null;
    drag = { hit: h, x: p.x, y: p.y, orig: { box: { ...h.step.box }, badge: h.step.badgePos ? { ...h.step.badgePos } : null, text: tr ? { x: tr.x, y: tr.y } : { x: 0, y: 0 }, moved: false } };
    canvas.setPointerCapture(e.pointerId);
  };
  canvas.onpointermove = (e) => {
    if (!cur) return;
    const p = pt(e);
    if (sdrag) { dragShape(p); paint(); return; }
    if (drawKind) { canvas.style.cursor = 'crosshair'; return; }
    if (!drag && selShape && shapeHandleAt(selShape.shape, p) >= 0) { canvas.style.cursor = isLinear(selShape.shape) ? 'move' : 'nwse-resize'; return; }
    if (!drag && !hitAt(p) && shapeAt(p)) { canvas.style.cursor = 'move'; return; }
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
  canvas.onpointerup = () => { if (sdrag) { endShapeDrag(); return; } if (drag?.orig.moved) { rebuild(screen); } drag = null; };

  // ---- the Step menu
  const stepIndex = () => (sel ? doc.steps.indexOf(sel) : -1);
  function deleteStep() {
    if (!sel) return;
    push(); const s = sel; removeStep(s); sel = null; picked = new Set(); rebuild(screen);
  }
  function addStep() {
    const g = groups()[screen]; if (!g) return;
    push();
    const after = sel && g.includes(sel) ? sel : g[g.length - 1], i = doc.steps.indexOf(after);
    const st: Step = { id: `manual_${Date.now().toString(36)}`, seq: 0, breakBefore: false, kind: 'click', manual: true, ts: Date.now(), x: 0, y: 0, box: { x: 0, y: 0, w: 0, h: 0 }, vw: after.vw, vh: after.vh, url: '', title: '', label: '', role: '', task: groups()[screen][0].task, _f: false, _a: false, _c: false };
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
    { label: 'Copy steps', hint: 'Copy the selected steps (box, number, text and shapes) to paste on this or another screenshot (Ctrl or Cmd + C)', run: copySteps },
    { label: 'Paste steps', hint: 'Paste the copied steps on this screenshot, in the same place, after the selected step (Ctrl or Cmd + V)', disabled: !copiedSteps().length, run: () => pasteSteps() },
    { label: 'Duplicate steps', hint: 'Make a copy of the selected steps on the same screenshot, a little down and to the right (Ctrl or Cmd + D)', run: duplicateSteps },
    null,
    { label: 'Move up', disabled: stepIndex() <= 0, run: () => move(-1) },
    { label: 'Move down', disabled: stepIndex() < 0 || stepIndex() >= doc.steps.length - 1, run: () => move(1) },
  ]);

  // ---- tasks: a name for several screenshots
  /** screens `from` to `to` (0-based, both included) belong to the task `name`; an empty name takes them out of any task */
  function setTask(from: number, to: number, name: string) {
    const g = groups(); from = Math.max(0, from); to = Math.min(g.length - 1, to); name = name.trim(); if (to < from) return;
    const steps = g.slice(from, to + 1).flat();
    if (steps.every((x) => (x.task ?? '') === name)) return;
    push(); for (const x of steps) { if (name) x.task = name; else delete x.task; }
    sel = null; picked = new Set(); rebuild(screen);
    const n = to - from + 1, which = n === 1 ? `screen ${from + 1}` : `screens ${from + 1} to ${to + 1}`;
    hooks.say(name ? `${which[0].toUpperCase()}${which.slice(1)} ${n === 1 ? 'is' : 'are'} in the task “${name}” now.` : `Took ${which} out of ${n === 1 ? 'its' : 'their'} task.`);
  }
  async function groupDialog() {
    const g = groups(); if (!g.length) return;
    const names = [...new Set(doc.steps.map((x) => (x.task ?? '').trim()).filter(Boolean))], fresh = '(a new name, typed above)';
    const ps = pickedScreens(), lo = (ps.length ? ps[0] : screen) + 1, hi = (ps.length ? ps[ps.length - 1] : screen) + 1;
    const fields: Parameters<typeof form>[2] = [{ label: 'Task name', kind: 'text', value: taskOf(screen) }];
    if (names.length) fields.push({ label: 'Or an existing task', kind: 'choice', choices: [fresh, ...names], value: fresh });
    fields.push({ label: 'From screen', kind: 'int', value: lo, min: 1, max: g.length }, { label: 'To screen', kind: 'int', value: hi, min: 1, max: g.length });
    const r = await form('Group screens into a task', 'Group', fields); if (!r) return;
    let nm = String(r['Task name']).trim(); const pick = r['Or an existing task'] as string | undefined; if (pick && pick !== fresh) nm = pick;
    if (!nm) { hooks.say('Give the task a name.'); return; }
    let a = Number(r['From screen']) - 1, b = Number(r['To screen']) - 1; if (a > b) [a, b] = [b, a];
    setTask(a, b, nm);
  }
  const addToTaskAbove = () => { if (screen > 0 && taskOf(screen - 1)) setTask(screen, screen, taskOf(screen - 1)); };
  const takeOutOfTask = () => { const ps = pickedScreens(); if (ps.length > 1) setTask(ps[0], ps[ps.length - 1], ''); else setTask(screen, screen, ''); };
  async function renameTask() {
    const old = taskOf(screen); if (!old) { hooks.say('This screen is not in a task. Use Task > Group screens into a task.'); return; }
    const r = await form('Rename task', 'Rename', [{ label: 'Task name', kind: 'text', value: old }]); if (!r) return;
    const nm = String(r['Task name']).trim(); if (!nm || nm === old) return;
    push(); for (const x of doc.steps) if ((x.task ?? '') === old) x.task = nm;
    rebuild(screen); hooks.say(`Renamed the task to “${nm}”.`);
  }
  function ungroupTask() {
    const old = taskOf(screen); if (!old) return;
    push(); for (const x of doc.steps) if ((x.task ?? '') === old) delete x.task;
    picked = new Set(); rebuild(screen); hooks.say(`Removed the task “${old}”: its screens stay, without a task. Undo brings it back.`);
  }
  const taskItems = () => [
    { label: 'Group screens into a task...', hint: 'Name a task and choose the screens in it: they get a heading in the list and are grouped on the slides and in the guide', disabled: !groups().length, run: groupDialog },
    { label: 'Add to the task above', hint: 'Make this screen part of the task of the screen before it', disabled: !(screen > 0 && taskOf(screen - 1) && taskOf(screen) !== taskOf(screen - 1)), run: addToTaskAbove },
    null,
    { label: 'Rename task...', hint: "Change this task's name (double-click its heading does the same)", disabled: !taskOf(screen), run: renameTask },
    { label: 'Take this screen out of its task', hint: 'Leave this screen without a task', disabled: !taskOf(screen), run: takeOutOfTask },
    { label: 'Ungroup the task', hint: 'Remove the task: its screens stay, without a task', disabled: !taskOf(screen), run: ungroupTask },
  ];
  taskMenuBtn.onclick = () => popup(taskMenuBtn, taskItems());
  function rowMenu(x: number, y: number) {
    const n = pickedRows().length;
    popup({ getBoundingClientRect: () => new DOMRect(x, y, 0, 0) }, [{ label: 'Copy steps', run: copySteps }, { label: 'Paste steps', disabled: !copiedSteps().length, run: () => pasteSteps() }, { label: 'Duplicate steps', run: duplicateSteps }, null, ...taskItems(), null, { label: n > 1 ? `Delete ${n} rows` : 'Delete', danger: true, hint: 'Delete the picked screens with their steps, and picked steps (Undo brings them back)', run: deleteSelection }]);
  }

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
  function mergePrev() {
    const g = groups()[screen]; if (!g || screen === 0) return;
    if (taskOf(screen) !== taskOf(screen - 1)) { hooks.say('These screens belong to different tasks. Screens can only be merged within a task.'); return; }
    push(); g[0].breakBefore = false; rebuild(screen - 1);
  }
  function splitHere() { if (!sel) return; const g = groups()[screen]; if (!g || g[0] === sel || !sel._f) return; push(); sel.breakBefore = true; rebuild(screen + 1); }
  function deleteScreen() {
    const g = groups()[screen]; if (!g) return;
    if (!confirm(`Delete screen ${screen + 1} and its ${g.length} ${g.length === 1 ? 'step' : 'steps'}? Undo brings it back.`)) return;
    push(); const ids = new Set(g.map((s) => s.id)); doc.steps = doc.steps.filter((s) => !ids.has(s.id)); sel = null; picked = new Set(); rebuild(screen);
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
  // every screen as a slide: the session name over the task name over the screenshot, as the screenshots look under Appearance
  async function slidesOf(): Promise<Slide[]> {
    const out: Slide[] = [], title = name.value.trim() || doc.name;
    for (const [i, g] of groups().entries()) {
      let c = await screenshot(g); if (!c) continue;
      if (c.width > MAX_PICTURE_PX) {                              // a screenshot wider than this is made smaller, so the file stays a size that can be sent
        const k = MAX_PICTURE_PX / c.width, small = el('canvas', { width: MAX_PICTURE_PX, height: Math.max(1, Math.round(c.height * k)) }), cx = small.getContext('2d')!;
        cx.imageSmoothingQuality = 'high'; cx.drawImage(c, 0, 0, small.width, small.height); c = small;
      }
      out.push({ title, subtitle: (g[0].task ?? '').trim(), alt: `Screen ${i + 1}: ${g.map((x) => `${x.seq}. ${plain(x)}`).join('; ')}`, png: await toPng(c), w: c.width, h: c.height });
    }
    return out;
  }
  async function exportSlides(kind: 'pptx' | 'pdf') {
    endEdit(true);
    if (!groups().length) { hooks.say('There are no screens to export.'); return; }
    const pptx = kind === 'pptx';
    const dest = await xl.pickFile({ title: pptx ? 'Save the PowerPoint' : 'Save the PDF', name: slug(), ext: kind, label: pptx ? 'PowerPoint presentation' : 'PDF document' });
    if (!dest) return;
    try {
      hooks.say(pptx ? 'Making the PowerPoint...' : 'Making the PDF...');
      const slides = await slidesOf();
      if (!slides.length) { hooks.say('There are no screenshots to export.'); return; }
      const file = await xl.writeFile({ path: dest, bytes: pptx ? await pptxBytes(slides) : await pdfOfSlides(slides) });
      hooks.say(pptx ? `Saved a ${slides.length}-slide PowerPoint to ${file}` : `Saved a ${slides.length}-page guide to ${file}`);
    } catch (e) { hooks.say(`Could not export: ${(e as Error).message}`); }
  }
  // the session's video: the file it was saved with (next to the session, with its name)
  async function videoFile() {
    const p = doc.video; if (!p) { hooks.say('This session has no video. A video is made when Also record a video is on (the capture window, Session tab) while the session is recorded.'); return null; }
    if (!(await xl.mediaUrl(p))) { hooks.say('The session video could not be found. It was saved beside the session when it was recorded.'); return null; }
    return p;
  }
  async function openVideo() { const p = await videoFile(); if (p) hooks.openFile?.(p); }
  async function saveVideo() {
    const p = await videoFile(); if (!p) return;
    const ext = /\.(\w+)$/.exec(p)?.[1]?.toLowerCase() ?? 'mp4';
    const dest = await xl.pickFile({ title: 'Save the session video', name: slug(), ext, label: ext === 'mp4' ? 'MP4 video' : 'Video' }); if (!dest) return;
    try { hooks.say(`Saved the session video as ${(await xl.writeFile({ path: dest, bytes: await xl.readFile(p) })).split(/[\\/]/).pop()}.`); } catch (e) { hooks.say(`The video could not be saved: ${(e as Error).message}`); }
  }
  openVideoBtn.onclick = openVideo;
  async function shareSession() { const p = await xl.sessionShare({ key, doc: prepared() }); if (p) hooks.say('Saved a copy only XL-Capture can open.'); }
  async function chooseTemplate() { const p = await xl.chooseTemplate(); if (p) { await xl.setSettings({ sesTemplate: p }); hooks.say('That template will be used for slide packs.'); } }
  shareBtn.onclick = async () => {
    const s = await xl.settings();
    popup(shareBtn, [
      { label: 'Share session...', hint: 'Save a copy that only XL-Capture can open, to send to a colleague', run: shareSession },
      { label: 'Session video (MP4)...', hint: 'Save the video of this recording, filmed while the session was recorded (Also record a video, on the capture window\'s Session tab)', run: saveVideo },
      { label: 'Open the session video in the video editor', run: openVideo },
      null,
      { label: 'PowerPoint...', hint: 'One slide per screen: the session name as the title, the task as the subtitle, then the screenshot as it looks under Appearance', run: () => exportSlides('pptx') },
      { label: 'PDF guide...', hint: 'One page per screen: the session name as the title, the task as the subtitle, then the screenshot as it looks under Appearance', run: () => exportSlides('pdf') },
      { label: 'Pictures...', hint: 'Save every screen, marked up, as PNG files', run: exportPictures },
      { label: 'Slide pack for Claude...', hint: 'One slide per screenshot, grouped by task: a folder Claude turns into the slide pack PowerPoint', run: exportPack },
      { label: s.sesTemplate ? `Slide template: ${s.sesTemplate.split(/[\\/]/).pop()}...` : 'Choose the slide template...', hint: 'The PowerPoint template the slide pack is built on', run: chooseTemplate },
    ]);
  };

  // ---- saving
  const prepared = (): SessionDoc => { renumber(doc); doc.name = name.value.trim() || doc.name; return doc; };
  async function save() {
    endEdit(true);
    try { savedPath = await xl.sessionSave({ key, doc: prepared() }); for (const x of doc.steps) delete x._src; dirty = false; hooks.changed(); hooks.saved(savedPath); syncTools(); hooks.say(`Saved ${savedPath.split(/[\\/]/).pop()}.`); }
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
  let nudgeAt = 0;
  const onKey = (e: KeyboardEvent) => {
    const t = e.target as HTMLElement;
    if (editing || t.tagName === 'INPUT' || t.tagName === 'SELECT' || t.tagName === 'TEXTAREA') return;
    const cmd = e.metaKey || e.ctrlKey, k = e.key.toLowerCase();
    if (cmd && k === 's') { e.preventDefault(); save(); return; }
    if (cmd && k === 'z') { e.preventDefault(); e.shiftKey ? restore(redo, undo) : restore(undo, redo); return; }
    if (cmd && k === 'y') { e.preventDefault(); restore(redo, undo); return; }
    if (cmd && k === 'c') { e.preventDefault(); copySteps(); return; }
    if (cmd && k === 'v') { e.preventDefault(); pasteSteps(); return; }
    if (cmd && k === 'd') { e.preventDefault(); duplicateSteps(); return; }
    if (cmd && k === 'a') { e.preventDefault(); picked = new Set(rows.map((r) => r.key)); for (const r of rows) r.el?.setAttribute('aria-selected', 'true'); return; }
    if (cmd) return;
    if (drawKind && k === 'escape') { drawKind = null; canvas.style.cursor = 'default'; hooks.say('Stopped drawing.'); return; }
    if (shapeValid()) {
      if (k === 'delete' || k === 'backspace') { e.preventDefault(); deleteShape(); return; }
      if (k === 'escape') { selShape = null; paint(); return; }
      if (k.startsWith('arrow') && cur) {                                // an arrow key moves the chosen shape a pixel (Shift: ten); a run of presses is one change to undo
        e.preventDefault(); const n = e.shiftKey ? 10 : 1, sh = selShape!.shape, dx = k === 'arrowleft' ? -n : k === 'arrowright' ? n : 0, dy = k === 'arrowup' ? -n : k === 'arrowdown' ? n : 0;
        if (Date.now() - nudgeAt > 900) push(); nudgeAt = Date.now();
        sh.x1 += dx; sh.x2 += dx; sh.y1 += dy; sh.y2 += dy; markDirty(); paint(); return;
      }
    }
    if ((k === 'delete' || k === 'backspace') && picked.size) { e.preventDefault(); deleteSelection(); return; }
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
