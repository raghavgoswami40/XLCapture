// The editor: mark up a picture (arrows, shapes, text, numbered steps, highlight, blur, crop), play and trim a video,
// and browse the library. The recent captures run along the bottom, like Snagit's tray.
import { el, xl, keyLabel, type Item, type Settings } from './api';
import { icon } from './icons';
import { box, clone, drawObj, dragHandle, handles, hit, isLine, measureText, FONT, type Kind, type Obj } from './draw';
import { player } from './video';
import { sessionView } from './session';
import { themeButton } from './theme';

type ToolId = 'select' | Kind | 'crop';
interface Snap { base: HTMLCanvasElement; objs: Obj[] }
interface Pic { path: string | null; name: string; base: HTMLCanvasElement; objs: Obj[]; undo: Snap[]; redo: Snap[]; dirty: boolean }

const VIDEO = /\.(mp4|m4v|mov|webm)$/i, SESSION = /\.(clicktrail|xlsession)$/i;
const COLORS = ['#D62B2B', '#F2A100', '#FFD400', '#1A8A57', '#0B7A6A', '#2563EB', '#1C1F22', '#FFFFFF'];
const TOOLS: [ToolId, string, string, string][] = [
  ['select', 'select', 'Select and move', 'V'], ['arrow', 'arrow', 'Arrow', 'A'], ['rect', 'rect', 'Rectangle', 'R'], ['ellipse', 'ellipse', 'Ellipse', 'E'],
  ['line', 'line', 'Line', 'L'], ['highlight', 'highlight', 'Highlight', 'H'], ['text', 'text', 'Text', 'T'], ['step', 'step', 'Numbered step', 'N'],
  ['blur', 'blur', 'Blur', 'B'], ['crop', 'crop', 'Crop', 'C'],
];
const baseName = (p: string) => p.split(/[\\/]/).pop() ?? p;
const stem = (p: string) => baseName(p).replace(/\.[^.]+$/, '');

export default async function editor() {
  const s: Settings = await xl.settings();
  const mod = s.mac ? '⌘' : 'Ctrl+';
  const pics = new Map<string, Pic>();
  let pic: Pic | null = null;
  let view: 'empty' | 'image' | 'video' | 'session' | 'library' = 'empty';
  let sv: ReturnType<typeof sessionView> | null = null;
  let current: string | null = null;                  // the path shown (picture or video)
  let vp: ReturnType<typeof player> | null = null;
  let tool: ToolId = 'arrow';
  let sel: Obj | null = null;
  let zoom = 1, fitting = true, nextId = 1;
  let items: Item[] = [];
  let trayFilter: 'all' | 'image' | 'video' | 'session' = 'all';
  const style = { color: '#D62B2B', width: 4, text: 28, step: 16, blur: 12, hl: '#FFD400' };

  // ---- the frame of the window
  const root = document.getElementById('root')!;
  const toolBtns = new Map<ToolId, HTMLButtonElement>();
  const libBtn = el('button', { cls: 'btn quiet', title: 'Library: every capture' }, icon('library', 18), 'Library');
  const tools = el('div', { cls: 'seg', role: 'toolbar', ariaLabel: 'Tools' } as Partial<HTMLDivElement>);
  for (const [id, ic, label, k] of TOOLS) {
    const b = el('button', { cls: 'tool', title: `${label} (${k})`, ariaLabel: label } as Partial<HTMLButtonElement>, icon(ic, 19));
    b.onclick = () => setTool(id);
    toolBtns.set(id, b); tools.append(b);
  }
  const undoBtn = el('button', { cls: 'tool', title: `Undo (${mod}Z)`, ariaLabel: 'Undo' } as Partial<HTMLButtonElement>, icon('undo', 18));
  const redoBtn = el('button', { cls: 'tool', title: `Redo (${s.mac ? '⇧⌘Z' : 'Ctrl+Y'})`, ariaLabel: 'Redo' } as Partial<HTMLButtonElement>, icon('redo', 18));
  const newBtn = el('button', { cls: 'btn quiet', title: `New capture (${keyLabel(s.keys.area, s.mac)})` }, icon('area', 17), 'New capture');
  const copyBtn = el('button', { cls: 'btn', title: `Copy the picture (${mod}C)` }, icon('copy', 16), 'Copy');
  const saveBtn = el('button', { cls: 'btn primary', title: `Save (${mod}S)` }, icon('save', 16), 'Save');
  const saveAsBtn = el('button', { cls: 'btn icon quiet', title: `Save a copy as... (${s.mac ? '⇧⌘S' : 'Ctrl+Shift+S'})` }, icon('open', 16));
  const revealBtn = el('button', { cls: 'btn icon quiet', title: s.mac ? 'Show in Finder' : 'Show in folder' }, icon('folder', 16));
  const topbar = el('div', { cls: 'topbar' }, libBtn, el('span', { cls: 'sep' }), tools, el('span', { cls: 'sep' }), undoBtn, redoBtn, el('span', { cls: 'grow' }), newBtn, revealBtn, saveAsBtn, copyBtn, saveBtn, themeButton());
  const props = el('div', { cls: 'props' });
  const stage = el('div', { cls: 'stage' });
  const tray = el('div', { cls: 'tray', ariaLabel: 'Recent captures' } as Partial<HTMLDivElement>);
  const status = el('div', { cls: 'status', role: 'status' });
  root.append(el('div', { cls: 'editor' }, topbar, props, stage, tray), status);

  const canvas = el('canvas');
  const ctx = canvas.getContext('2d')!;
  const page = el('div', { cls: 'page' }, canvas);

  let sayTimer = 0;
  const say = (text: string) => { status.textContent = text; status.classList.add('show'); clearTimeout(sayTimer); sayTimer = window.setTimeout(() => status.classList.remove('show'), 3200); };

  // ---- opening things

  const toCanvas = async (bytes: Uint8Array) => {
    const url = URL.createObjectURL(new Blob([bytes as BlobPart]));
    try {
      const img = new Image();
      img.src = url;
      try { await img.decode(); } catch { await new Promise((r, j) => { if (img.complete && img.naturalWidth) r(null); else { img.onload = r; img.onerror = () => j(new Error('This picture could not be read.')); } }); }
      const c = el('canvas', { width: img.naturalWidth, height: img.naturalHeight });
      c.getContext('2d')!.drawImage(img, 0, 0);
      return c;
    } finally { URL.revokeObjectURL(url); }
  };

  async function open(p: string) {
    if (VIDEO.test(p)) return openVideo(p);
    if (SESSION.test(p)) return openSession(p);
    try {
      let pc = pics.get(p);
      if (!pc) {
        const proj = await xl.loadProject(p);
        const base = await toCanvas(proj ? proj.original : await xl.readFile(p));
        const objs = (proj?.objects ?? []) as Obj[];
        for (const o of objs) o.id = nextId++;
        pc = { path: p, name: stem(p), base, objs, undo: [], redo: [], dirty: false };
        pics.set(p, pc);
      }
      leaveVideo();
      pic = pc; current = p; sel = null; view = 'image'; fitting = true;
      showStage();
    } catch (e) { say(`Could not open ${baseName(p)}: ${(e as Error).message}`); }
  }

  async function openVideo(p: string) {
    const url = await xl.mediaUrl(p);
    if (!url) { say(`Could not open ${baseName(p)}.`); return; }
    leaveVideo();
    pic = null; current = p; sel = null; view = 'video';
    vp = player(p, url, { say, open: (f) => { reload().then(() => open(f)); } });
    stage.replaceChildren(vp.root);
    stage.style.display = 'block';
    syncChrome();
  }
  async function openSession(p: string) {
    try {
      const r = await xl.sessionOpen(p);
      leaveVideo();
      pic = null; current = p; sel = null; view = 'session';
      sv = sessionView(r.key, r.path, r.shared, r.doc, {
        say,
        changed: () => { document.title = (sv?.name ?? 'Session') + (sv?.dirty ? ' (edited)' : '') + ' - XL-Capture Editor'; },
        saved: (np) => { current = np; reload(); },
        openFile: (f) => { reload().then(() => open(f)); },
      });
      stage.replaceChildren(sv.root);
      stage.style.display = 'block';
      syncChrome();
    } catch (e) { say('Could not open ' + baseName(p) + ': ' + (e as Error).message); }
  }
  const leaveVideo = () => { if (vp) { vp.destroy(); vp = null; } if (sv) { sv.destroy(); sv = null; } stage.style.display = ''; };

  function showStage() {
    if (!pic) { showEmpty(); return; }
    canvas.width = pic.base.width; canvas.height = pic.base.height;
    stage.replaceChildren(page);
    applyZoom(); render(); syncChrome();
    document.title = `${pic.name}${pic.dirty ? ' (edited)' : ''} - XL-Capture Editor`;
  }

  function showEmpty() {
    leaveVideo();
    view = 'empty'; pic = null; current = null;
    const cap = el('button', { cls: 'btn primary' }, icon('area', 16), 'Capture an area');
    cap.onclick = () => xl.capture('area');
    const openB = el('button', { cls: 'btn' }, icon('open', 16), 'Open a file');
    openB.onclick = openFile;
    stage.replaceChildren(el('div', { cls: 'empty' }, el('h2', {}, 'Nothing open'), el('p', {}, 'Capture something, or pick a capture below. Pictures and videos open here.'), el('div', { css: 'display:flex;gap:8px;justify-content:center' }, cap, openB)));
    syncChrome();
  }

  // ---- the library. Select picks several captures to delete together: a tick on each card, Shift+click for a run, Select all.
  let selecting = false;
  const chosen = new Set<string>();
  let libCards = new Map<string, HTMLElement>(), libOrder: string[] = [], libAnchor = '', libBar: { sync: () => void } | null = null;
  function libSync() {
    for (const [p, c] of libCards) { c.setAttribute('aria-selected', String(chosen.has(p))); c.classList.toggle('selecting', selecting); }
    libBar?.sync();
  }
  function libPick(path: string, shift: boolean, toggle: boolean) {
    selecting = true;
    if (shift && libAnchor && libOrder.includes(libAnchor)) {
      const a = libOrder.indexOf(libAnchor), b = libOrder.indexOf(path);
      for (const p of libOrder.slice(Math.min(a, b), Math.max(a, b) + 1)) chosen.add(p);
    } else if (chosen.has(path) && (toggle || selecting)) chosen.delete(path); else chosen.add(path);
    libAnchor = path; libSync();
  }
  const deleteChosen = () => trashPaths([...chosen]);
  async function trashPaths(paths: string[]) {
    if (!paths.length) return;
    const names = paths.map(baseName);
    if (!confirm(paths.length === 1 ? `Move ${names[0]} to the Trash?` : `Move these ${paths.length} captures to the Trash?\n\n${names.slice(0, 6).join('\n')}${names.length > 6 ? `\n... and ${names.length - 6} more` : ''}`)) return;
    const n = await xl.trashMany(paths);
    for (const p of paths) pics.delete(p);
    for (const p of paths) chosen.delete(p);
    if (!chosen.size) selecting = false;
    say(`Moved ${n} ${n === 1 ? 'capture' : 'captures'} to the Trash.`);
    await showLibrary(true);
  }

  async function showLibrary(keepPicks = false) {
    leaveVideo();
    view = 'library'; current = null;
    await reload();
    if (!keepPicks) { selecting = false; chosen.clear(); libAnchor = ''; }
    else for (const p of [...chosen]) if (!items.some((i) => i.path === p)) chosen.delete(p);
    const lib = el('div', { cls: 'library' });
    libCards = new Map(); libOrder = items.map((i) => i.path);
    const count = el('span', { cls: 'libcount' });
    const selBtn = el('button', { cls: 'btn', title: 'Pick several captures to delete them together' }, icon('tick', 16), 'Select');
    const allBtn = el('button', { cls: 'btn', title: `Pick every capture (${mod}A)` }, 'Select all');
    const delBtn = el('button', { cls: 'btn danger', title: 'Move the picked captures to the Trash' }, icon('trash', 16), 'Delete');
    const bar = el('div', { cls: 'libbar' }, count, el('span', { cls: 'grow' }), delBtn, allBtn, selBtn);
    libBar = {
      sync() {
        selBtn.classList.toggle('on', selecting); selBtn.replaceChildren(icon(selecting ? 'close' : 'tick', 16), selecting ? 'Done' : 'Select');
        allBtn.hidden = delBtn.hidden = !selecting; allBtn.disabled = !items.length;
        allBtn.textContent = chosen.size >= items.length && items.length ? 'Select none' : 'Select all';
        delBtn.disabled = !chosen.size; delBtn.replaceChildren(icon('trash', 16), chosen.size ? `Delete ${chosen.size}` : 'Delete');
        count.textContent = selecting ? `${chosen.size} of ${items.length} selected` : items.length ? `${items.length} ${items.length === 1 ? 'capture' : 'captures'}` : '';
      },
    };
    selBtn.onclick = () => { selecting = !selecting; if (!selecting) chosen.clear(); libSync(); };
    allBtn.onclick = () => { if (chosen.size >= items.length) chosen.clear(); else for (const i of items) chosen.add(i.path); libSync(); };
    delBtn.onclick = deleteChosen;
    lib.append(bar);
    if (!items.length) lib.append(el('div', { cls: 'empty', css: 'margin:80px auto' }, el('h2', {}, 'No captures yet'), el('p', {}, `Captures are saved in ${s.folder}.`)));
    const day = (t: number) => {
      const d = new Date(t), today = new Date(); today.setHours(0, 0, 0, 0);
      const diff = Math.round((today.getTime() - new Date(d.getFullYear(), d.getMonth(), d.getDate()).getTime()) / 86400000);
      return diff === 0 ? 'Today' : diff === 1 ? 'Yesterday' : d.toLocaleDateString(undefined, { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' });
    };
    let lastDay = '', grid: HTMLElement | null = null;
    for (const it of items) {
      const d = day(it.time);
      if (d !== lastDay) { lastDay = d; grid = el('div', { cls: 'grid' }); lib.append(el('h3', {}, d), grid); }
      const trash = el('button', { cls: 'btn icon quiet', title: 'Move to the Trash' }, icon('trash', 15));
      const show = el('button', { cls: 'btn icon quiet', title: s.mac ? 'Show in Finder' : 'Show in folder' }, icon('folder', 15));
      const tick = el('span', { cls: 'tick', ariaHidden: 'true' } as Partial<HTMLSpanElement>, icon('tick', 14));
      const card = el('div', { cls: 'card', tabIndex: 0, title: it.name } as Partial<HTMLDivElement>, el('div', { cls: 'pic' }, preview(it), tick), el('div', { cls: 'meta' }, el('span', { cls: 'name' }, it.name), show, trash));
      card.onclick = (e) => { if (selecting || e.metaKey || e.ctrlKey || e.shiftKey) libPick(it.path, e.shiftKey, e.metaKey || e.ctrlKey); else open(it.path); };
      card.onkeydown = (e) => { if (e.key === 'Enter') { if (selecting) libPick(it.path, false, false); else open(it.path); } else if (e.key === ' ' && selecting) { e.preventDefault(); libPick(it.path, false, false); } };
      card.oncontextmenu = (e) => {
        e.preventDefault();
        const m = el('div', { cls: 'menu', role: 'menu' });
        const add = (label: string, run: () => void, danger = false) => { const b = el('button', { cls: `item${danger ? ' danger' : ''}`, role: 'menuitem' } as Partial<HTMLButtonElement>, label); b.onclick = () => { m.remove(); run(); }; m.append(b); };
        add('Open', () => open(it.path));
        add(chosen.has(it.path) ? 'Take out of the selection' : 'Select several...', () => libPick(it.path, false, true));
        if (chosen.size > 1 && chosen.has(it.path)) add(`Delete ${chosen.size} captures`, deleteChosen, true); else add('Move to the Trash', () => { void trashPaths([it.path]); }, true);
        document.body.append(m);
        m.style.left = `${Math.min(e.clientX, window.innerWidth - m.offsetWidth - 8)}px`; m.style.top = `${Math.min(e.clientY, window.innerHeight - m.offsetHeight - 8)}px`;
        const off = (ev: Event) => { if (!m.contains(ev.target as Node)) { m.remove(); document.removeEventListener('pointerdown', off, true); } };
        setTimeout(() => document.addEventListener('pointerdown', off, true), 0);
      };
      show.onclick = (e) => { e.stopPropagation(); xl.reveal(it.path); };
      trash.onclick = async (e) => {
        e.stopPropagation();
        await trashPaths([it.path]);
      };
      libCards.set(it.path, card);
      grid!.append(card);
    }
    stage.replaceChildren(lib);
    stage.style.display = 'block';
    libSync();
    syncChrome();
  }

  const preview = (it: Item) => {
    if (it.kind === 'session') return el('div', { css: 'position:relative;width:100%;height:100%;background:#e9ebe8' }, el('img', { src: it.url, alt: '', loading: 'lazy', decoding: 'async' }), el('span', { cls: 'badge' }, icon('session', 11), (it.steps ?? 0) + ' steps'));
    if (it.kind === 'video') {
      const v = el('video', { muted: true, preload: 'metadata', src: `${it.url}#t=0.1` } as Partial<HTMLVideoElement>);
      return el('div', { css: 'position:relative;width:100%;height:100%' }, v, el('span', { cls: 'badge' }, icon('video', 11), 'Video'));
    }
    return el('img', { src: it.url, alt: '', loading: 'lazy', decoding: 'async' });
  };

  async function openFile() {
    for (const p of await xl.openDialog()) await open(p);
  }

  // ---- the tray of recent captures

  async function reload() { items = await xl.library(); renderTray(); }
  function renderTray() {
    const add = el('button', { cls: 'thumb add', title: 'Open a picture or video from this Mac' }, icon('plus', 22));
    add.onclick = openFile;
    const list: HTMLElement[] = [add];
    const extra = [...pics.values()].filter((p) => p.path && !items.some((i) => i.path === p.path));
    for (const p of extra) {
      const t = el('button', { cls: 'thumb', title: p.name } as Partial<HTMLButtonElement>, el('img', { src: p.base.toDataURL('image/jpeg', 0.6), alt: '' }));
      t.dataset.path = p.path!; t.setAttribute('aria-current', String(current === p.path));
      t.onclick = () => open(p.path!);
      list.push(t);
    }
    for (const it of items.filter((i) => trayFilter === 'all' || i.kind === trayFilter).slice(0, 60)) {
      const edited = pics.get(it.path)?.dirty;
      const t = el('button', { cls: 'thumb', title: it.name + (edited ? ' (not saved)' : '') } as Partial<HTMLButtonElement>, preview(it));
      if (edited) t.append(el('span', { cls: 'badge', css: 'left:auto;right:4px;background:#0b7a6a' }, 'Edited'));
      t.dataset.path = it.path; t.setAttribute('aria-current', String(current === it.path));
      t.onclick = () => open(it.path);
      list.push(t);
    }
    // the filters along the top of the recent captures, like the Windows editor's (All, Images, Videos, Sessions)
    const count = (k: string) => items.filter((i) => k === 'all' || i.kind === k).length;
    const chips = el('div', { cls: 'chips2' });
    for (const [k, label] of [['all', 'All'], ['image', 'Images'], ['video', 'Videos'], ['session', 'Sessions']] as const) {
      const c = el('button', { cls: 'chip2' }, label + ' ' + count(k));
      c.setAttribute('aria-pressed', String(trayFilter === k));
      c.onclick = () => { trayFilter = k; renderTray(); };
      chips.append(c);
    }
    const info = el('span', { cls: 'trayinfo' }, current ? (sv && view === 'session' ? 'Session: ' + sv.name : stem(current)) : '');
    tray.replaceChildren(el('div', { cls: 'trayhead' }, chips, info), el('div', { cls: 'trayrow' }, ...list));
  }

  // ---- drawing

  function render() {
    if (!pic) return;
    ctx.clearRect(0, 0, canvas.width, canvas.height);
    ctx.drawImage(pic.base, 0, 0);
    for (const o of pic.objs) if (o !== editingText) drawObj(ctx, o, pic.base);
    if (crop) {
      const b = box(crop as Obj);
      ctx.save(); ctx.fillStyle = 'rgba(0,0,0,.45)';
      ctx.beginPath(); ctx.rect(0, 0, canvas.width, canvas.height); ctx.rect(b.x, b.y, b.w, b.h); ctx.fill('evenodd');
      ctx.strokeStyle = '#fff'; ctx.lineWidth = 1.5 / zoom; ctx.setLineDash([6 / zoom, 4 / zoom]); ctx.strokeRect(b.x, b.y, b.w, b.h); ctx.restore();
    }
    if (sel && pic.objs.includes(sel)) {
      ctx.save();
      const b = box(sel), pad = 4 / zoom;
      ctx.strokeStyle = '#0b7a6a'; ctx.lineWidth = 1.5 / zoom; ctx.setLineDash([5 / zoom, 4 / zoom]);
      if (!isLine(sel.kind)) ctx.strokeRect(b.x - pad, b.y - pad, b.w + pad * 2, b.h + pad * 2);
      ctx.setLineDash([]);
      const hs = 9 / zoom;
      for (const h of handles(sel)) { ctx.fillStyle = '#fff'; ctx.fillRect(h.x - hs / 2, h.y - hs / 2, hs, hs); ctx.strokeRect(h.x - hs / 2, h.y - hs / 2, hs, hs); }
      ctx.restore();
    }
  }

  function applyZoom() {
    if (!pic) return;
    // a screenshot has a pixel for each screen pixel, so its real size is 1 / devicePixelRatio; it never fits larger than that
    if (fitting) zoom = Math.min(1 / window.devicePixelRatio, (stage.clientWidth - 64) / pic.base.width, (stage.clientHeight - 64) / pic.base.height);
    canvas.style.width = `${pic.base.width * zoom}px`;
    canvas.style.height = `${pic.base.height * zoom}px`;
    syncProps();
  }
  new ResizeObserver(() => { if (view === 'image' && fitting) applyZoom(); }).observe(stage);

  // ---- history

  let pending: Snap | null = null;
  const snapshot = (): Snap => ({ base: pic!.base, objs: clone(pic!.objs) });
  const begin = () => { if (pic) pending = snapshot(); };
  const commit = () => {
    if (!pic || !pending) return;
    pic.undo.push(pending); pending = null; pic.redo = [];
    if (pic.undo.length > 100) pic.undo.shift();
    markDirty();
  };
  const markDirty = () => { if (!pic) return; const was = pic.dirty; pic.dirty = true; if (!was) { renderTray(); document.title = `${pic.name} (edited) - XL-Capture Editor`; } syncChrome(); };
  const restore = (from: Snap[], to: Snap[]) => {
    if (!pic || !from.length) return;
    to.push(snapshot());
    const sn = from.pop()!;
    const resized = sn.base.width !== pic.base.width || sn.base.height !== pic.base.height;
    pic.base = sn.base; pic.objs = sn.objs; sel = null;
    if (resized) { canvas.width = pic.base.width; canvas.height = pic.base.height; applyZoom(); }
    markDirty(); render();
  };
  const undo = () => { finishText(); restore(pic?.undo ?? [], pic?.redo ?? []); };
  const redo = () => { finishText(); restore(pic?.redo ?? [], pic?.undo ?? []); };

  // ---- the pointer on the picture

  let drag: null | { mode: 'new' | 'move' | 'handle' | 'crop'; obj?: Obj; handle?: string; x: number; y: number; ox?: Obj; changed?: boolean } = null;
  let crop: { x1: number; y1: number; x2: number; y2: number; kind: 'rect' } | null = null;
  const at = (e: PointerEvent | MouseEvent) => { const r = canvas.getBoundingClientRect(); return { x: (e.clientX - r.left) / zoom, y: (e.clientY - r.top) / zoom }; };
  const k = () => window.devicePixelRatio || 1;       // widths and sizes are in screen points; Retina pictures have 2 pixels per point

  canvas.onpointerdown = (e) => {
    if (!pic || e.button !== 0) return;
    finishText();
    const p = at(e), slop = 6 / zoom;
    canvas.setPointerCapture(e.pointerId);
    if (tool === 'crop') { crop = { x1: p.x, y1: p.y, x2: p.x, y2: p.y, kind: 'rect' }; drag = { mode: 'crop', x: p.x, y: p.y }; render(); return; }
    // a handle of the chosen mark, or any mark, is picked up whatever the tool (like Snagit)
    if (sel) {
      const h = handles(sel).find((h) => Math.abs(h.x - p.x) <= slop * 1.5 && Math.abs(h.y - p.y) <= slop * 1.5);
      if (h) { begin(); drag = { mode: 'handle', obj: sel, handle: h.id, x: p.x, y: p.y }; return; }
    }
    const under = hit(pic.objs, p.x, p.y, slop);
    // marks are picked up by any tool, except that the text and step tools only make new ones (and the text tool edits text)
    if (under && (tool === 'select' || under === sel || (tool !== 'text' && tool !== 'step'))) {
      sel = under; begin(); drag = { mode: 'move', obj: under, x: p.x, y: p.y, ox: { ...under } }; syncProps(); render(); return;
    }
    if (under && tool === 'text' && under.kind === 'text') { sel = under; editText(under); return; }
    if (tool === 'select') { sel = null; syncProps(); render(); return; }
    begin();
    const o: Obj = { id: nextId++, kind: tool as Kind, x1: p.x, y1: p.y, x2: p.x, y2: p.y, color: style.color, width: style.width * k() };
    if (tool === 'highlight') { o.color = style.hl; }
    if (tool === 'blur') { o.width = style.blur * k(); o.color = '#000000'; }
    if (tool === 'step') { o.size = style.step * k(); o.n = Math.max(0, ...pic.objs.filter((x) => x.kind === 'step').map((x) => x.n ?? 0)) + 1; }
    if (tool === 'text') {
      o.size = style.text * k(); o.text = '';
      pic.objs.push(o); sel = o; measureText(ctx, o); editText(o, true); return;
    }
    pic.objs.push(o); sel = o;
    drag = { mode: 'new', obj: o, x: p.x, y: p.y };
    if (tool === 'step') { drag = null; commit(); syncProps(); }
    render();
  };

  canvas.onpointermove = (e) => {
    if (!pic) return;
    const p = at(e);
    if (!drag) {
      const slop = 6 / zoom;
      const onHandle = sel && handles(sel).some((h) => Math.abs(h.x - p.x) <= slop * 1.5 && Math.abs(h.y - p.y) <= slop * 1.5);
      canvas.style.cursor = onHandle ? 'nwse-resize' : hit(pic.objs, p.x, p.y, slop) && (tool === 'select') ? 'move' : tool === 'select' ? 'default' : tool === 'text' ? 'text' : 'crosshair';
      return;
    }
    let { x, y } = p;
    if (drag.mode === 'crop' && crop) { crop.x2 = clampX(x); crop.y2 = clampY(y); render(); syncProps(); return; }
    const o = drag.obj!;
    drag.changed = true;
    if (drag.mode === 'move') {
      const dx = x - drag.x, dy = y - drag.y, ox = drag.ox!;
      o.x1 = ox.x1 + dx; o.y1 = ox.y1 + dy; o.x2 = ox.x2 + dx; o.y2 = ox.y2 + dy;
    } else if (drag.mode === 'handle') {
      dragHandle(o, drag.handle!, x, y);
    } else {
      if (e.shiftKey) {
        const dx = x - o.x1, dy = y - o.y1;
        if (isLine(o.kind)) { const a = Math.round(Math.atan2(dy, dx) / (Math.PI / 4)) * (Math.PI / 4), l = Math.hypot(dx, dy); x = o.x1 + Math.cos(a) * l; y = o.y1 + Math.sin(a) * l; }
        else { const m = Math.max(Math.abs(dx), Math.abs(dy)); x = o.x1 + Math.sign(dx || 1) * m; y = o.y1 + Math.sign(dy || 1) * m; }
      }
      o.x2 = x; o.y2 = y;
    }
    render();
  };
  const clampX = (x: number) => Math.max(0, Math.min(pic!.base.width, x));
  const clampY = (y: number) => Math.max(0, Math.min(pic!.base.height, y));

  canvas.onpointerup = () => {
    if (!pic || !drag) return;
    const d = drag; drag = null;
    if (d.mode === 'crop') { syncProps(); return; }
    if (d.mode === 'new') {
      const o = d.obj!, b = box(o);
      if ((isLine(o.kind) ? Math.hypot(o.x2 - o.x1, o.y2 - o.y1) : Math.min(b.w, b.h)) < 3 / zoom) { pic.objs.splice(pic.objs.indexOf(o), 1); sel = null; pending = null; render(); return; }
      commit();
    } else if (d.changed) commit(); else pending = null;
    syncProps(); render();
  };
  canvas.ondblclick = (e) => { if (!pic) return; const o = hit(pic.objs, at(e).x, at(e).y, 6 / zoom); if (o && o.kind === 'text') { sel = o; editText(o); } };

  stage.addEventListener('wheel', (e) => {
    if (view !== 'image' || !(e.ctrlKey || e.metaKey)) return;
    e.preventDefault();
    setZoom(zoom * (e.deltaY < 0 ? 1.1 : 1 / 1.1));
  }, { passive: false });
  const setZoom = (z: number) => { fitting = false; zoom = Math.max(0.05, Math.min(8, z)); applyZoom(); render(); };
  const shownPercent = () => Math.round(zoom * window.devicePixelRatio * 100);     // 100% is the real size on screen

  // ---- text

  let editingText: Obj | null = null, textArea: HTMLTextAreaElement | null = null, textIsNew = false;
  function editText(o: Obj, isNew = false) {
    finishText();
    editingText = o; textIsNew = isNew;
    if (!isNew) begin();
    const size = (o.size ?? 24) * zoom;
    const ta = el('textarea', { cls: 'text-edit', value: o.text ?? '', spellcheck: false } as Partial<HTMLTextAreaElement>);
    Object.assign(ta.style, { left: `${o.x1 * zoom}px`, top: `${o.y1 * zoom}px`, font: `600 ${size}px ${FONT}`, color: o.color, padding: `${size * 0.15}px ${size * 0.25}px`, minWidth: `${size * 2}px` });
    const fitBox = () => { ta.style.height = '0'; ta.style.width = '0'; ta.style.height = `${ta.scrollHeight + 2}px`; ta.style.width = `${ta.scrollWidth + size}px`; };
    ta.oninput = () => { o.text = ta.value; measureText(ctx, o); fitBox(); };
    ta.onkeydown = (e) => {
      e.stopPropagation();
      if (e.key === 'Escape' || (e.key === 'Enter' && (e.metaKey || e.ctrlKey))) { e.preventDefault(); finishText(); }
    };
    ta.onblur = () => finishText();
    page.append(ta); textArea = ta; fitBox(); render();
    requestAnimationFrame(() => { ta.focus(); ta.select(); });
  }
  function finishText() {
    if (!editingText || !pic) return;
    const o = editingText, ta = textArea;
    editingText = null; textArea = null; ta?.remove();
    if (!(o.text ?? '').trim()) { pic.objs.splice(pic.objs.indexOf(o), 1); if (sel === o) sel = null; if (!textIsNew) commit(); else pending = null; }
    else { measureText(ctx, o); commit(); }
    syncProps(); render();
  }

  // ---- tools and their settings

  function setTool(t: ToolId) {
    finishText();
    if (tool === 'crop' && t !== 'crop') crop = null;
    tool = t;
    if (t !== 'select' && sel && t !== sel.kind) sel = null;
    syncChrome(); render();
  }

  const applyToSel = (fn: (o: Obj) => void) => { if (sel && pic) { begin(); fn(sel); if (sel.kind === 'text') measureText(ctx, sel); commit(); render(); } };
  const slider = (label: string, min: number, max: number, value: number, change: (v: number) => void) => {
    const r = el('input', { type: 'range', min: String(min), max: String(max), value: String(value), ariaLabel: label } as Partial<HTMLInputElement>);
    let started = false;
    r.oninput = () => { if (sel && !started) { begin(); started = true; } change(Number(r.value)); if (sel) render(); };
    r.onchange = () => { if (started) { commit(); started = false; } };
    return [el('span', { cls: 'lbl' }, label), r];
  };

  function syncProps() {
    const kids: (HTMLElement | string)[] = [];
    if (view === 'image' && pic) {
      const kind = (sel && tool === 'select' ? sel.kind : tool) as ToolId;
      if (kind === 'crop') {
        const has = crop && Math.abs(crop.x2 - crop.x1) > 4 && Math.abs(crop.y2 - crop.y1) > 4;
        const go = el('button', { cls: 'btn', disabled: !has }, icon('crop', 16), 'Crop to the box');
        go.onclick = applyCrop;
        const cancel = el('button', { cls: 'btn quiet', disabled: !crop }, 'Cancel');
        cancel.onclick = () => { crop = null; render(); syncProps(); };
        kids.push(el('span', { cls: 'lbl' }, has ? `${Math.round(Math.abs(crop!.x2 - crop!.x1))} × ${Math.round(Math.abs(crop!.y2 - crop!.y1))}` : 'Drag over the picture to choose what to keep. Enter crops.'), go, cancel);
      } else if (kind !== 'select' && kind) {
        if (kind !== 'blur') {
          const colors = el('div', { css: 'display:flex;gap:6px' });
          const currentColor = sel && tool === 'select' ? sel.color : kind === 'highlight' ? style.hl : style.color;
          for (const c of COLORS) {
            const b = el('button', { cls: 'swatch', title: c, ariaLabel: `Colour ${c}` } as Partial<HTMLButtonElement>);
            b.style.background = c; b.setAttribute('aria-pressed', String(currentColor.toUpperCase() === c));
            b.onclick = () => { if (kind === 'highlight') style.hl = c; else style.color = c; applyToSel((o) => { o.color = c; }); syncProps(); };
            colors.append(b);
          }
          kids.push(el('span', { cls: 'lbl' }, 'Colour'), colors);
        }
        if (kind === 'text') kids.push(...slider('Size', 10, 120, Math.round((sel?.kind === 'text' ? sel.size! / k() : style.text)), (v) => { style.text = v; if (sel?.kind === 'text') { sel.size = v * k(); measureText(ctx, sel); } }));
        else if (kind === 'step') kids.push(...slider('Size', 8, 60, Math.round(sel?.kind === 'step' ? sel.size! / k() : style.step), (v) => { style.step = v; if (sel?.kind === 'step') sel.size = v * k(); }));
        else if (kind === 'blur') kids.push(...slider('Strength', 4, 40, Math.round(sel?.kind === 'blur' ? sel.width / k() : style.blur), (v) => { style.blur = v; if (sel?.kind === 'blur') sel.width = v * k(); }));
        else if (kind !== 'highlight') kids.push(...slider('Width', 1, 20, Math.round(sel && sel.kind === kind ? sel.width / k() : style.width), (v) => { style.width = v; if (sel && sel.kind !== 'blur') sel.width = v * k(); }));
      } else kids.push(el('span', { cls: 'lbl' }, 'Click a mark to choose it. Drag to move it, drag its corners to resize it. Delete removes it.'));
      if (sel) { const del = el('button', { cls: 'btn quiet danger' }, icon('trash', 15), 'Delete'); del.onclick = deleteSel; kids.push(del); }
      const fitB = el('button', { cls: 'btn icon quiet', title: `Fit to window (${mod}0)` }, icon('fit', 16)); fitB.onclick = () => { fitting = true; applyZoom(); render(); };
      const zoomOut = el('button', { cls: 'btn icon quiet', title: `Zoom out (${mod}-)` }, icon('minus', 16)); zoomOut.onclick = () => setZoom(zoom / 1.25);
      const zoomIn = el('button', { cls: 'btn icon quiet', title: `Zoom in (${mod}+)` }, icon('plus', 16)); zoomIn.onclick = () => setZoom(zoom * 1.25);
      kids.push(el('span', { cls: 'note' }, `${pic.base.width} × ${pic.base.height} px`), zoomOut, el('span', { cls: 'lbl', css: 'min-width:40px;text-align:center' }, `${shownPercent()}%`), zoomIn, fitB);
    } else if (view === 'session') {
      kids.push(el('span', { cls: 'lbl' }, 'Click a step to see it on its screen. Double-click a step to change its text. Drag a box, number or text on the screenshot to move it.'));
    } else if (view === 'video') {
      kids.push(el('span', { cls: 'lbl' }, 'Space plays. S splits at the playhead. Drag a clip\'s ends to trim it, put a Transition on a cut, or add a Zoom-n-Pan that ends at the playhead. The green and red markers (I and O) choose a part to keep or cut out.'));
    } else if (view === 'library') {
      kids.push(el('span', { cls: 'lbl' }, `Every capture in ${s.folder}. Click one to open it; Select picks several to delete.`));
    } else kids.push(el('span', { cls: 'lbl' }, 'Pick a capture below, or make a new one.'));
    props.replaceChildren(...kids);
  }

  function syncChrome() {
    const img = view === 'image' && !!pic;
    for (const [id, b] of toolBtns) { b.disabled = !img; b.setAttribute('aria-pressed', String(img && tool === id)); }
    undoBtn.disabled = !img || !pic!.undo.length; redoBtn.disabled = !img || !pic!.redo.length;
    copyBtn.disabled = !img; saveBtn.disabled = !img; saveAsBtn.disabled = !img;
    revealBtn.disabled = !(current && (view === 'image' || view === 'video' || view === 'session') && (view !== 'image' || pic?.path));
    libBtn.classList.toggle('on', view === 'library');
    if (view !== 'image') document.title = (view === 'video' || view === 'session') && current ? `${stem(current)} - XL-Capture Editor` : view === 'library' ? 'Library - XL-Capture Editor' : 'XL-Capture Editor';
    syncProps();
    tray.querySelectorAll<HTMLElement>('.thumb').forEach((t) => t.setAttribute('aria-current', String(!!current && t.dataset.path === current)));
  }

  function deleteSel() {
    if (!sel || !pic) return;
    begin(); pic.objs.splice(pic.objs.indexOf(sel), 1); sel = null; commit(); render(); syncProps();
  }

  function applyCrop() {
    if (!pic || !crop) return;
    const b = box(crop as Obj), x = Math.round(b.x), y = Math.round(b.y), w = Math.round(b.w), h = Math.round(b.h);
    if (w < 4 || h < 4) return;
    begin();
    const c = el('canvas', { width: w, height: h });
    c.getContext('2d')!.drawImage(pic.base, x, y, w, h, 0, 0, w, h);
    pic.base = c;
    for (const o of pic.objs) { o.x1 -= x; o.x2 -= x; o.y1 -= y; o.y2 -= y; }
    crop = null; sel = null; commit();
    canvas.width = w; canvas.height = h; fitting = true; applyZoom(); render();
    setTool('select');
  }

  // ---- copy and save

  const flatten = async () => {
    finishText();
    const c = el('canvas', { width: pic!.base.width, height: pic!.base.height });
    const cx = c.getContext('2d')!;
    cx.drawImage(pic!.base, 0, 0);
    for (const o of pic!.objs) drawObj(cx, o, pic!.base);
    return png(c);
  };
  const png = async (c: HTMLCanvasElement) => new Uint8Array(await (await new Promise<Blob | null>((r) => c.toBlob(r, 'image/png')))!.arrayBuffer());

  async function copy() {
    if (!pic) return;
    await xl.copyImage(await flatten());
    say('Copied. Paste it anywhere.');
  }
  async function save(saveAs = false) {
    if (!pic) return;
    const bytes = await flatten();
    const dest = await xl.savePicture({ path: pic.path, bytes, original: await png(pic.base), objects: pic.objs.map(({ id, ...o }) => o), saveAs: saveAs || !pic.path });
    if (!dest) return;
    if (dest !== pic.path) { if (pic.path) pics.delete(pic.path); pic.path = dest; pic.name = stem(dest); pics.set(dest, pic); current = dest; }
    pic.dirty = false;
    document.title = `${pic.name} - XL-Capture Editor`;
    await reload(); syncChrome();
    say(`Saved ${baseName(dest)}. The marks stay movable when you open it again here.`);
  }

  undoBtn.onclick = undo; redoBtn.onclick = redo;
  copyBtn.onclick = copy; saveBtn.onclick = () => save(); saveAsBtn.onclick = () => save(true);
  revealBtn.onclick = () => { if (current) xl.reveal(current); };
  newBtn.onclick = () => xl.capture('area');
  libBtn.onclick = () => (view === 'library' ? (pic ? (view = 'image', showStage()) : showEmpty()) : showLibrary());

  document.addEventListener('copy', (e) => { if (view === 'image' && pic && !editingText && !(document.activeElement instanceof HTMLInputElement)) { e.preventDefault(); copy(); } });

  window.addEventListener('keydown', (e) => {
    if (view === 'library' && (e.metaKey || e.ctrlKey) && e.key.toLowerCase() === 'a' && !(e.target instanceof HTMLInputElement)) { e.preventDefault(); selecting = true; for (const i of items) chosen.add(i.path); libSync(); return; }
    if (view === 'library' && e.key === 'Delete' && chosen.size) { e.preventDefault(); void deleteChosen(); return; }
    if (view === 'library' && e.key === 'Escape' && selecting) { selecting = false; chosen.clear(); libSync(); return; }
    if (editingText || (e.target as HTMLElement).tagName === 'INPUT' || (e.target as HTMLElement).tagName === 'SELECT') return;
    const cmd = e.metaKey || e.ctrlKey;
    if (view !== 'image' || !pic) {
      if (cmd && e.key.toLowerCase() === 'o') { e.preventDefault(); openFile(); }
      return;
    }
    const key = e.key.toLowerCase();
    if (cmd && key === 'z') { e.preventDefault(); e.shiftKey ? redo() : undo(); return; }
    if (cmd && key === 'y') { e.preventDefault(); redo(); return; }
    if (cmd && key === 's') { e.preventDefault(); save(e.shiftKey); return; }
    if (cmd && key === 'c') { e.preventDefault(); copy(); return; }
    if (cmd && key === 'o') { e.preventDefault(); openFile(); return; }
    if (cmd && key === '0') { e.preventDefault(); fitting = true; applyZoom(); render(); return; }
    if (cmd && (key === '=' || key === '+')) { e.preventDefault(); setZoom(zoom * 1.25); return; }
    if (cmd && key === '-') { e.preventDefault(); setZoom(zoom / 1.25); return; }
    if (cmd && key === '1') { e.preventDefault(); setZoom(1 / window.devicePixelRatio); return; }
    if (cmd) return;
    if ((key === 'delete' || key === 'backspace') && sel) { e.preventDefault(); deleteSel(); return; }
    if (key === 'escape') { if (crop) { crop = null; } else sel = null; render(); syncProps(); return; }
    if (key === 'enter' && crop) { applyCrop(); return; }
    if (sel && key.startsWith('arrow')) {
      e.preventDefault();
      const n = e.shiftKey ? 10 : 1, dx = key === 'arrowleft' ? -n : key === 'arrowright' ? n : 0, dy = key === 'arrowup' ? -n : key === 'arrowdown' ? n : 0;
      begin(); sel.x1 += dx; sel.x2 += dx; sel.y1 += dy; sel.y2 += dy; commit(); render(); return;
    }
    const t = TOOLS.find((x) => x[3].toLowerCase() === key);
    if (t) setTool(t[0]);
  });

  window.addEventListener('beforeunload', (e) => { finishText(); if ([...pics.values()].some((p) => p.dirty) || sv?.dirty) { e.preventDefault(); e.returnValue = ''; } });

  xl.onOpen(async (paths) => { await reload(); for (const p of paths) await open(p); });
  xl.onLibraryChanged(() => { if (view === 'library') showLibrary(true); else reload(); });

  await reload();
  showEmpty();
  xl.editorReady();
}
