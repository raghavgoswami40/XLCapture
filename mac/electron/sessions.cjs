// Sessions: record the clicks, typing and scrolls made in other apps, one screenshot per step, saved as a .clicktrail file
// (the same file the Windows app and ClickTrail use). Modelled on the Windows recorder:
//  - a global listener (uiohook-napi) sees every left click, wheel turn and key in any app;
//  - a hidden page per screen keeps the last half second of that screen, so a click's picture shows the screen BEFORE the click;
//  - macOS Accessibility (asked through a small osascript helper) names and outlines the control that was clicked;
//  - steps on the same unchanged screen share one screenshot ("screens"); typing earns an "after" screenshot;
//  - XL-Capture's own windows are never recorded.
// Without the Accessibility permission the steps still record, with a box around the click and no control name (editable later).
const { BrowserWindow, screen, systemPreferences, dialog, shell, ipcMain, app, webContents } = require('electron');
const { spawn } = require('node:child_process');
const fs = require('node:fs');
const path = require('node:path');
const ct = require('./ctsess.cjs');

const MODIFIER_KEYS = new Set([42, 54, 29, 3613, 56, 3640, 3675, 3676, 58]);       // shift, control, alt/option, command, caps lock (libuiohook codes)
const SCROLL_SETTLE_MS = 650;

// Windows control names, so the step text reads the same on both systems ("Click “Save” button")
const ROLES = {
  AXButton: 'Button', AXMenuItem: 'MenuItem', AXMenuBarItem: 'MenuItem', AXMenuButton: 'MenuItem', AXTab: 'TabItem', AXLink: 'Hyperlink', AXCheckBox: 'CheckBox',
  AXRadioButton: 'RadioButton', AXRow: 'ListItem', AXCell: 'ListItem', AXTextField: 'Edit', AXTextArea: 'Edit', AXSearchField: 'Edit', AXSecureTextField: 'Edit',
  AXComboBox: 'ComboBox', AXPopUpButton: 'ComboBox', AXWebArea: 'Document', AXDisclosureTriangle: 'Button', AXToolbarButton: 'Button',
};
const FIELD_ROLES = new Set(['Edit', 'ComboBox', 'Document']);

// ---- the Accessibility helper: JXA run by osascript, one request per line, one JSON answer per line
const AX_SCRIPT = String.raw`
ObjC.import('Cocoa'); ObjC.import('ApplicationServices');
function out(o) { var s = $.NSString.alloc.initWithUTF8String(JSON.stringify(o) + '\n'); $.NSFileHandle.fileHandleWithStandardOutput.writeData(s.dataUsingEncoding($.NSUTF8StringEncoding)); }
function attr(el, name) { try { var r = Ref(); var e = $.AXUIElementCopyAttributeValue(el, $(name), r); return e === 0 ? r[0] : null; } catch (x) { return null; } }
function str(v) { if (v === null || v === undefined) return ''; try { var u = ObjC.unwrap(v); return typeof u === 'string' ? u : (typeof u === 'number' ? String(u) : ''); } catch (x) { return ''; } }
function desc(v) { if (v === null || v === undefined) return ''; try { return str($.CFCopyDescription(v)); } catch (x) { return ''; } }
function nums(d, a, b) { var m = new RegExp(a + ':\\s*(-?[0-9.]+)[^-0-9]+' + b + ':\\s*(-?[0-9.]+)').exec(d); return m ? [parseFloat(m[1]), parseFloat(m[2])] : null; }
var CLICKABLE = { AXButton: 1, AXMenuItem: 1, AXMenuBarItem: 1, AXMenuButton: 1, AXCheckBox: 1, AXRadioButton: 1, AXLink: 1, AXPopUpButton: 1, AXTab: 1, AXTextField: 1, AXTextArea: 1,
  AXSearchField: 1, AXComboBox: 1, AXSecureTextField: 1, AXRow: 1, AXCell: 1, AXDisclosureTriangle: 1, AXToolbarButton: 1 };
function label(el) { var v = str(attr(el, 'AXTitle')); if (!v) v = str(attr(el, 'AXDescription')); if (!v) v = str(attr(el, 'AXValue')); if (!v) v = str(attr(el, 'AXHelp')); return v.replace(/\s+/g, ' ').trim(); }
function frame(el) { var p = nums(desc(attr(el, 'AXPosition')), 'x', 'y'), s = nums(desc(attr(el, 'AXSize')), 'w', 'h'); return p && s ? { x: p[0], y: p[1], w: s[0], h: s[1] } : null; }
function describe(el) {
  var chain = [], cur = el, i;
  for (i = 0; i < 6 && cur; i++) { chain.push({ el: cur, role: str(attr(cur, 'AXRole')) }); cur = attr(cur, 'AXParent'); }
  var pick = chain[0];
  for (i = 0; i < chain.length; i++) if (CLICKABLE[chain[i].role]) { pick = chain[i]; break; }
  var l = label(pick.el);
  for (i = 0; !l && i < chain.length; i++) l = label(chain[i].el);
  var app = '', win = '';
  try { var pr = Ref(); $.AXUIElementGetPid(pick.el, pr); var a = $.NSRunningApplication.runningApplicationWithProcessIdentifier(pr[0]); if (a) app = str(a.localizedName); } catch (x) {}
  var w = attr(pick.el, 'AXWindow'); if (w) win = str(attr(w, 'AXTitle'));
  return { role: pick.role, label: l, app: app, window: win, frame: frame(pick.el) };
}
function handle(line) {
  var p = line.split(' '), id = parseInt(p[1], 10);
  try {
    if (p[0] === 'P') { out({ id: id, ok: true, trusted: $.AXIsProcessTrusted() }); return; }
    if (p[0] === 'Q') {
      var r = Ref(), sys = $.AXUIElementCreateSystemWide();
      if ($.AXUIElementCopyElementAtPosition(sys, parseFloat(p[2]), parseFloat(p[3]), r) !== 0) { out({ id: id, ok: false }); return; }
      var d = describe(r[0]); d.id = id; d.ok = true; out(d); return;
    }
    if (p[0] === 'F') {
      var f = attr($.AXUIElementCreateSystemWide(), 'AXFocusedUIElement');
      out(f ? { id: id, ok: true, role: str(attr(f, 'AXRole')) } : { id: id, ok: false }); return;
    }
  } catch (x) { out({ id: id, ok: false, error: String(x) }); }
}
var h = $.NSFileHandle.fileHandleWithStandardInput, buf = '';
while (true) {
  var d = h.availableData; if (d.length === 0) break;
  buf += ObjC.unwrap($.NSString.alloc.initWithDataEncoding(d, $.NSUTF8StringEncoding));
  var i; while ((i = buf.indexOf('\n')) >= 0) { var line = buf.slice(0, i); buf = buf.slice(i + 1); if (line) handle(line); }
}
`;

class Ax {
  constructor(dir) { this.dir = dir; this.proc = null; this.n = 0; this.waiting = new Map(); this.buf = ''; this.fake = process.env.XLCAP_FAKE_AX === '1'; }
  start() {
    if (this.fake || process.platform !== 'darwin') return;
    try {
      fs.mkdirSync(this.dir, { recursive: true });
      const file = path.join(this.dir, 'ax-helper.js'); fs.writeFileSync(file, AX_SCRIPT);
      this.proc = spawn('/usr/bin/osascript', ['-l', 'JavaScript', file], { stdio: ['pipe', 'pipe', 'ignore'] });
      this.proc.stdout.on('data', (d) => {
        this.buf += d.toString('utf8'); let i;
        while ((i = this.buf.indexOf('\n')) >= 0) {
          const line = this.buf.slice(0, i); this.buf = this.buf.slice(i + 1);
          try { const m = JSON.parse(line), w = this.waiting.get(m.id); if (w) { this.waiting.delete(m.id); w(m); } } catch {}
        }
      });
      this.proc.on('exit', () => { this.proc = null; for (const w of this.waiting.values()) w(null); this.waiting.clear(); });
      this.proc.on('error', () => { this.proc = null; });
    } catch { this.proc = null; }
  }
  ask(line, ms = 900) {
    return new Promise((resolve) => {
      if (!this.proc) return resolve(null);
      const id = ++this.n;
      const t = setTimeout(() => { this.waiting.delete(id); resolve(null); }, ms);
      this.waiting.set(id, (m) => { clearTimeout(t); resolve(m); });
      try { this.proc.stdin.write(line.replace('#', String(id)) + '\n'); } catch { clearTimeout(t); this.waiting.delete(id); resolve(null); }
    });
  }
  ready() { return this.fake ? Promise.resolve({ ok: true, trusted: true }) : this.ask('P #', 4000); }
  query(x, y) {
    if (this.fake) return Promise.resolve({ ok: true, role: 'AXButton', label: 'Test control', app: 'Test app', window: 'Test window', frame: { x: x - 40, y: y - 18, w: 80, h: 36 } });
    return this.ask(`Q # ${x} ${y}`);
  }
  focus() { return this.fake ? Promise.resolve({ ok: true, role: 'AXTextField' }) : this.ask('F #', 500); }
  stop() { try { this.proc?.stdin.end(); this.proc?.kill(); } catch {} this.proc = null; }
}

module.exports = function sessions(ctx) {
  const { MAC, settings, folder, freeName, stamp, page, prefs, showEditor, notifyLibrary, updateTray, hideOwn, showHome, screenPermissionOk, countdownInTray, allow } = ctx;
  let S = null;                         // the recording being made
  let panel = null, picking = false;
  const gwins = new Map();              // webContents id -> display id, for the screen-capture permission of the hidden pages
  const calls = new Map(); let callN = 0;
  const open = new Map();               // opened session documents, by key: { path, doc, shared }
  let uio = null;

  const dip = (x, y) => (process.platform === 'win32' ? screen.screenToDipPoint({ x, y }) : { x, y });
  const inside = (r, p) => p.x >= r.x && p.x < r.x + r.width && p.y >= r.y && p.y < r.y + r.height;
  const publish = () => { if (panel && !panel.isDestroyed() && S) panel.webContents.send('session:state', { count: S.doc.steps.length, paused: S.paused, last: S.last ?? '' }); updateTray(); };

  // ---- the hidden pages that watch the screens
  function ask(displayId, msg, ms = 4000) {
    return new Promise((resolve) => {
      const g = S?.grabbers.get(displayId); if (!g || g.win.isDestroyed()) return resolve(null);
      const n = ++callN, t = setTimeout(() => { calls.delete(n); resolve(null); }, ms);
      calls.set(n, (v) => { clearTimeout(t); resolve(v); });
      g.win.webContents.send('grab:cmd', { n, ...msg });
    });
  }
  ipcMain.on('grab:reply', (_e, { n, result }) => { const c = calls.get(n); if (c) { calls.delete(n); c(result); } });
  ipcMain.on('grab:ready', (e, info) => {
    const id = gwins.get(e.sender.id), g = S?.grabbers.get(id); if (!g) return;
    if (info.ok) { g.info = info; g.ready?.(true); g.ready = null; }
    else if (g.ready) { g.error = info.error; g.ready(false); g.ready = null; }
    else if (S && !S.stopping) { dialog.showMessageBox({ type: 'warning', message: 'A screen stopped being recorded.', detail: 'Stop this session and start again.' }); }
  });
  function addGrabber(d) {
    const win = new BrowserWindow({ width: 320, height: 200, show: false, skipTaskbar: true, webPreferences: prefs({ backgroundThrottling: false }) });
    gwins.set(win.webContents.id, d.id);
    const g = { win, display: d, info: null, ready: null };
    g.done = new Promise((resolve) => { g.ready = resolve; });
    const fake = process.env.XLCAP_TEST && process.env.XLCAP_FAKE_FRAMES;      // the scripted check, on a PC whose screen cannot be captured
    win.loadURL(page(fake ? `grab:${d.id}:fake:${Math.round(d.bounds.width * d.scaleFactor)}x${Math.round(d.bounds.height * d.scaleFactor)}` : `grab:${d.id}`));
    S.grabbers.set(d.id, g);
    return g;
  }

  // ---- starting
  function axTrusted() {
    if (!MAC) return true;
    return systemPreferences.isTrustedAccessibilityClient(false);
  }
  async function start(mode, display, rect) {
    if (S) return;
    const target = { mode, display, rect };            // mode: 'all' (every screen) or 'area' (a chosen part of one screen)
    S = {
      doc: { id: new Date().toISOString().replace(/\D/g, '').slice(0, 14), name: `Session ${stamp().replace(' at ', ' ').replace(/\./g, '.')}`, startedAt: Date.now(), style: { ...ct.DEFAULT_STYLE }, procedure: null, steps: [] },
      target, grabbers: new Map(), paused: false, stopping: false, chain: Promise.resolve(), dirty: null, lastKey: null, gesture: null, lastDir: null, scrollTimer: null, last: '', ax: new Ax(path.join(app.getPath('userData'), 'ax')),
    };
    const displays = mode === 'all' ? screen.getAllDisplays() : [display];
    for (const d of displays) addGrabber(d);
    const oks = await Promise.all([...S.grabbers.values()].map((g) => g.done));
    if (!S || oks.some((x) => !x)) {
      const why = [...(S?.grabbers.values() ?? [])].find((g) => g.error)?.error;
      abort(); dialog.showMessageBox({ type: 'warning', message: 'The screen could not be watched.', detail: `Allow XL-Capture under Screen Recording in System Settings, then quit and open XL-Capture again.${why ? `\n\n(${why})` : ''}` });
      return;
    }
    S.ax.start();
    const trust = await S.ax.ready();
    S.axOk = !!(trust && trust.ok && trust.trusted !== false);
    try { uio = require('uiohook-napi').uIOhook; }
    catch (e) { abort(); dialog.showMessageBox({ type: 'warning', message: 'Session recording is not available.', detail: String(e.message ?? e) }); return; }
    uio.on('mousedown', onDown); uio.on('wheel', onWheel); uio.on('keydown', onKey); uio.on('mousedown', btnDown); uio.on('mouseup', btnUp);
    try { uio.start(); } catch (e) { abort(); dialog.showMessageBox({ type: 'warning', message: 'Session recording could not start.', detail: String(e.message ?? e) }); return; }
    openPanel(display);
    if (settings.sesVideo) {
      // the screen is filmed too: the hidden page that watches the screen the session started on records it (the microphone with it, when that is on)
      const g = S.grabbers.get(display.id);
      if (g) { const ok = await ask(display.id, { cmd: 'vstart', rect: mode === 'area' ? rect : null, bounds: { width: display.bounds.width, height: display.bounds.height }, mic: !!settings.sesVideoMic,
        fx: { highlight: !!settings.vidHighlight, hlColor: settings.vidHighlightColor, clicks: !!settings.vidClick, clickColor: settings.vidClickColor } }, 15000); if (ok && ok.ok) S.video = { display: display.id }; }
    }
    updateTray();
    ctx.toast?.('Recording a session', 'Use the app you are documenting. Each click becomes a step.');
  }
  // the button state, for the click rings in the session's video
  const btnDown = (e) => { if (S && e.button === 1) S.down = true; }, btnUp = (e) => { if (S && e.button === 1) S.down = false; };
  ipcMain.handle('session:cursor', () => {
    if (!S || !S.video) return null;
    const t = S.target, d = t.display, a = t.mode === 'area' ? { x: d.bounds.x + t.rect.x, y: d.bounds.y + t.rect.y, width: t.rect.width, height: t.rect.height } : d.bounds;
    const p = screen.getCursorScreenPoint();
    return { x: (p.x - a.x) / a.width, y: (p.y - a.y) / a.height, down: !!S.down };
  });
  function abort() {
    if (!S) return;
    const s = S; S = null;
    try { uio?.off('mousedown', btnDown); uio?.off('mouseup', btnUp); } catch {}
    try { uio?.off('mousedown', onDown); uio?.off('wheel', onWheel); uio?.off('keydown', onKey); uio?.stop(); } catch {}
    s.ax.stop();
    clearTimeout(s.scrollTimer);
    for (const g of s.grabbers.values()) { gwins.delete(g.win.webContents.id); if (!g.win.isDestroyed()) g.win.destroy(); }
    if (panel && !panel.isDestroyed()) panel.destroy(); panel = null;
    updateTray();
  }

  function openPanel(display) {
    const others = screen.getAllDisplays().filter((x) => x.id !== display.id);
    const on = others[0] ?? display;                       // on another screen when there is one, so it is never in a picture
    const W = 470, H = 64, wa = on.workArea;
    panel = new BrowserWindow({ x: Math.round(wa.x + (wa.width - W) / 2), y: wa.y + wa.height - H - 24, width: W, height: H, frame: false, resizable: false, maximizable: false, minimizable: false, fullscreenable: false, skipTaskbar: true, show: false, hasShadow: true, transparent: true, backgroundColor: '#00000000', focusable: false, webPreferences: prefs({ backgroundThrottling: false }) });
    panel.setAlwaysOnTop(true, 'floating');
    panel.setContentProtection(true);
    if (MAC) panel.setVisibleOnAllWorkspaces(true, { visibleOnFullScreen: true });
    panel.loadURL(page('panel:session'));
    panel.once('ready-to-show', () => { panel.showInactive(); publish(); });
    panel.on('closed', () => { panel = null; });
  }

  // ---- where a step is captured
  function areaFor(pt) {
    const t = S.target;
    if (t.mode === 'area') {
      const r = { x: t.display.bounds.x + t.rect.x, y: t.display.bounds.y + t.rect.y, width: t.rect.width, height: t.rect.height };
      return inside(r, pt) ? { display: t.display, rect: r } : null;
    }
    const d = screen.getDisplayNearestPoint(pt);
    return S.grabbers.has(d.id) ? { display: d, rect: d.bounds } : null;
  }
  // the scripted check clicks in a window of its own, so there only the recording panel is left out
  const ownWindowAt = (pt) => BrowserWindow.getAllWindows().some((w) => !w.isDestroyed() && w.isVisible() && (!process.env.XLCAP_TEST || w === panel) && inside(w.getBounds(), pt));
  const scaleOf = (display) => { const g = S.grabbers.get(display.id); return g?.info ? g.info.w / display.bounds.width : display.scaleFactor; };
  // the picture's part for this area, in the frame's pixels
  const pixelArea = (a) => {
    const s = scaleOf(a.display), full = a.rect.width === a.display.bounds.width && a.rect.height === a.display.bounds.height;
    return full ? null : { x: Math.round((a.rect.x - a.display.bounds.x) * s), y: Math.round((a.rect.y - a.display.bounds.y) * s), w: Math.round(a.rect.width * s), h: Math.round(a.rect.height * s) };
  };
  const enqueue = (fn) => { if (S) S.chain = S.chain.then(fn).catch((e) => console.error('[session]', e)); };

  // ---- events (they arrive on the main thread; keep them quick)
  let snapId = 0;
  function onDown(e) {
    if (process.env.XLCAP_TEST) console.log('[session] mousedown', e.button, e.x, e.y);
    if (!S || S.paused || picking || e.button !== 1) return;
    const pt = dip(e.x, e.y);
    if (ownWindowAt(pt)) return;
    const area = areaFor(pt); if (!area) return;
    const t = Date.now(), id = ++snapId;
    const snap = ask(area.display.id, { cmd: 'snap', id, t });
    const ax = S.axOk || S.ax.fake ? S.ax.query(pt.x, pt.y) : Promise.resolve(null);
    enqueue(() => handleClick(pt, area, t, id, snap, ax));
  }
  function onWheel(e) {
    if (!S || S.paused || picking || !e.rotation) return;
    const horizontal = e.direction === 4;
    const dir = horizontal ? (e.rotation > 0 ? 'right' : 'left') : (e.rotation > 0 ? 'down' : 'up');
    const g = S.gesture;
    if (g) { g.dir = dir; clearTimeout(S.scrollTimer); S.scrollTimer = setTimeout(() => enqueue(endScroll), SCROLL_SETTLE_MS); return; }
    const pt = dip(e.x, e.y);
    if (ownWindowAt(pt)) return;
    const area = areaFor(pt); if (!area) return;
    const id = ++snapId;
    S.gesture = { dir, pt, area, id, snap: ask(area.display.id, { cmd: 'snap', id, t: Date.now() }), ax: S.axOk || S.ax.fake ? S.ax.query(pt.x, pt.y) : Promise.resolve(null) };
    S.scrollTimer = setTimeout(() => enqueue(endScroll), SCROLL_SETTLE_MS);
  }
  function onKey(e) {
    if (!S || S.paused || picking || !settings.sesTyping) return;
    if (MODIFIER_KEYS.has(e.keycode) || e.ctrlKey || e.altKey || e.metaKey) return;        // shortcuts are commands, not text
    enqueue(handleKey);
  }

  // ---- building a step
  const mapRole = (r) => ROLES[r] ?? '';
  function boxFor(ax, pt, area) {
    const s = scaleOf(area.display), aw = area.rect.width * s, ah = area.rect.height * s;
    const px = (v, o) => (v - o) * s;
    const f = ax && ax.frame;
    if (f && f.w * s >= 4 && f.h * s >= 4) {
      let ok = pt.x >= f.x - 3 && pt.x <= f.x + f.w + 3 && pt.y >= f.y - 3 && pt.y <= f.y + f.h + 3;
      if (ok) {
        const role = mapRole(ax.role), frac = (f.w * s * f.h * s) / (aw * ah);
        const field = FIELD_ROLES.has(role), container = !role && ['AXGroup', 'AXScrollArea', 'AXSplitGroup', 'AXToolbar', 'AXTable', 'AXOutline', 'AXList', 'AXWindow', 'AXUnknown', 'AXWebArea'].includes(ax.role);
        const big = field ? (frac > 0.35 || f.w * s > aw * 0.95 || f.h * s > ah * 0.6)
          : container ? (frac > 0.04 || f.w * s > aw * 0.5 || f.h * s > ah * 0.35)
          : (frac > 0.10 || f.h * s > ah * 0.4);
        if (!big) {
          const x0 = Math.max(0, px(f.x, area.rect.x)), y0 = Math.max(0, px(f.y, area.rect.y)), x1 = Math.min(aw, px(f.x + f.w, area.rect.x)), y1 = Math.min(ah, px(f.y + f.h, area.rect.y));
          if (x1 - x0 >= 4 && y1 - y0 >= 4) return { x: Math.round(x0), y: Math.round(y0), w: Math.round(x1 - x0), h: Math.round(y1 - y0) };
        }
      }
    }
    const w = Math.round(Math.min(Math.max(aw * 0.03, 36), 120)), h = Math.round(Math.min(Math.max(aw * 0.02, 28), 80));
    const bx = Math.min(Math.max(Math.round(px(pt.x, area.rect.x) - w / 2), 0), Math.max(0, Math.round(aw) - w)), by = Math.min(Math.max(Math.round(px(pt.y, area.rect.y) - h / 2), 0), Math.max(0, Math.round(ah) - h));
    return { x: bx, y: by, w, h };
  }
  async function push(rec, area, id, snapOk, extra) {
    const a = pixelArea(area), box = rec.box;
    const key = `${rec.url}|${area.display.id}|${a ? `${a.x},${a.y},${a.w},${a.h}` : ''}`;
    const forceNew = S.doc.steps.length === 0 || key !== S.lastKey;
    const r = snapOk ? await ask(area.display.id, { cmd: 'commit', id, area: a, box, forceNew, ...extra }) : null;
    if (!r || !r.bytes) { await ask(area.display.id, { cmd: 'drop', id }); return null; }
    S.lastKey = key;
    rec.breakBefore = r.newScreen; rec.vw = r.w; rec.vh = r.h;
    const step = { rec, frame: Buffer.from(r.bytes), afterFrame: null, customFrame: null };
    S.doc.steps.push(step);
    const n = S.doc.steps.length; rec.seq = n; rec.order = n; rec.id = `${S.doc.id}_${String(n).padStart(5, '0')}`; rec.sessionId = S.doc.id;
    S.last = rec.label ? `${rec.kind === 'scroll' ? 'Scroll' : 'Click'} ${rec.label}` : rec.kind === 'scroll' ? `Scroll ${rec.scrollDirection}` : 'Click';
    publish();
    return step;
  }
  const procOf = (ax) => (ax && ax.app) || 'app';
  async function flushTyping(id, area) {
    const d = S.dirty; if (!d) return;
    S.dirty = null;
    if (!d.afterFrame) { const r = await ask(d.area.display.id, id ? { cmd: 'peek', id, area: pixelArea(d.area) } : { cmd: 'peek', area: pixelArea(d.area) }); if (r && r.bytes) d.step.afterFrame = Buffer.from(r.bytes); }
    d.step.rec.typed = true;
  }
  async function handleClick(pt, area, t, id, snapP, axP) {
    if (!S) return;
    const snap = await snapP, ax = (await axP) || null;
    if (process.env.XLCAP_TEST) console.log('[session] click', JSON.stringify(pt), 'snap', JSON.stringify(snap), 'ax', !!ax);
    const ok = !!(snap && snap.ok);
    if (ok) await flushTyping(id, area);                      // typing into the previous field is finished: this click's picture shows the result
    await endScroll();
    S.lastDir = null;
    const known = ax && ax.ok ? ax : null;
    const s = scaleOf(area.display), title = known?.window ?? '', proc = procOf(known);
    const rec = ct.newRecord({
      kind: 'click', ts: t, x: Math.round((pt.x - area.rect.x) * s), y: Math.round((pt.y - area.rect.y) * s), box: null,
      url: `app://${proc}/${title}`, title, label: known?.label ?? '', role: known ? mapRole(known.role) : '', className: known?.role ?? '', testId: '',
    });
    rec.box = boxFor(known, pt, area);
    const step = await push(rec, area, id, ok, {});
    S.lastStep = step ? { step, area } : S.lastStep;
  }
  async function endScroll() {
    const g = S?.gesture; if (!g) return;
    S.gesture = null; clearTimeout(S.scrollTimer);
    const snap = await g.snap;
    if (!settings.sesScroll || S.lastDir === g.dir) { S.lastDir = g.dir; await ask(g.area.display.id, { cmd: 'drop', id: g.id }); return; }       // folded into the previous scroll
    S.lastDir = g.dir;
    const ax = await g.ax, known = ax && ax.ok ? ax : null, s = scaleOf(g.area.display);
    const x = Math.round((g.pt.x - g.area.rect.x) * s), y = Math.round((g.pt.y - g.area.rect.y) * s);
    const rec = ct.newRecord({ kind: 'scroll', scrollDirection: g.dir, ts: Date.now(), x, y, box: { x: x - 14, y: y - 14, w: 28, h: 28 }, url: `app://${procOf(known)}/${known?.window ?? ''}`, title: known?.window ?? '', label: `Scroll ${g.dir}`, role: 'scrollbar', container: 'window' });
    await push(rec, g.area, g.id, !!(snap && snap.ok), {});
  }
  async function handleKey() {
    if (!S || S.dirty || !S.lastStep) return;
    const f = S.ax.fake || S.axOk ? await S.ax.focus() : null;
    const role = f && f.ok ? mapRole(f.role) : '';
    if (f && f.ok && !FIELD_ROLES.has(role)) return;          // typing, but not into a box: nothing to show
    S.dirty = { step: S.lastStep.step, area: S.lastStep.area, afterFrame: null };
    S.lastStep.step.rec.typed = true;
  }

  // ---- stopping
  const isActive = () => !!S;
  async function stop() {
    if (!S || S.stopping) return;
    const s = S; s.stopping = true;
    try { uio?.off('mousedown', onDown); uio?.off('wheel', onWheel); uio?.off('keydown', onKey); uio?.stop(); } catch {}
    await s.chain; await endScroll(); await s.chain;
    await flushTyping(0, null);
    const doc = s.doc;
    let film = null;
    if (s.video) { const v = await ask(s.video.display, { cmd: 'vstop' }, 180000); if (v && v.bytes && v.bytes.length) film = { bytes: Buffer.from(v.bytes), ext: v.ext || 'webm' }; }
    abort();
    if (!doc.steps.length) { ctx.toast?.('Nothing recorded', 'No clicks landed in the area being recorded.'); return; }
    doc.steps[0].rec.breakBefore = true;
    const dir = folder();
    const clean = doc.name.replace(/[<>:"/\\|?*\x00-\x1f]/g, '').trim().slice(0, 60) || 'Session';
    const file = freeName(dir, `${clean} (${doc.id})`, ct.EXT);
    if (film) {                                  // the film goes beside the session, with its name
      const vp = file.replace(/\.clicktrail$/i, '') + '.' + film.ext;
      try { await fs.promises.writeFile(vp, film.bytes); doc.video = vp; allow(vp); } catch (e) { ctx.toast?.('The session video could not be saved', String(e.message ?? e)); }
    }
    ct.save(file, doc);
    allow(file); notifyLibrary();
    if (settings.sesOpenIn === 'folder') shell.showItemInFolder(file); else showEditor(file);
    ctx.toast?.('Session saved', `${doc.steps.length} steps on ${doc.steps.filter((x) => x.rec.breakBefore).length} screens`);
    return file;
  }
  async function confirmThrowAway(title, detail, ok) {
    if (!S || !S.doc.steps.length) return true;
    picking = true;
    try {
      const r = await dialog.showMessageBox(panel && !panel.isDestroyed() ? panel : undefined, { type: 'warning', buttons: [ok, 'Keep recording'], defaultId: 1, cancelId: 1, message: title, detail });
      return r.response === 0;
    } finally { picking = false; }
  }
  async function cancel() {
    if (!S) return;
    const n = S.doc.steps.length;
    if (!(await confirmThrowAway('Cancel this recording?', `The ${n} ${n === 1 ? 'step' : 'steps'} recorded so far will be thrown away. Nothing is saved.`, 'Cancel recording'))) return;
    abort(); ctx.toast?.('Recording cancelled', 'Nothing was saved.');
  }
  async function restart() {
    if (!S) return;
    const n = S.doc.steps.length;
    if (!(await confirmThrowAway('Start this recording again?', `The ${n} ${n === 1 ? 'step' : 'steps'} recorded so far will be thrown away, and your next click will be step 1.`, 'Start again'))) return;
    await S.chain; clearTimeout(S.scrollTimer);
    S.doc.steps = []; S.dirty = null; S.gesture = null; S.lastKey = null; S.lastStep = null; S.lastDir = null; S.last = '';
    for (const d of S.grabbers.keys()) await ask(d, { cmd: 'reset' });
    if (S.video) await ask(S.video.display, { cmd: 'vrestart' });
    publish(); ctx.toast?.('Recording started again', 'The earlier steps were thrown away. Your next click is step 1.');
  }
  const togglePause = () => { if (!S) return; S.paused = !S.paused; if (!S.paused) S.lastKey = null; if (S.video) ask(S.video.display, { cmd: S.paused ? 'vpause' : 'vresume' }); publish(); };

  ipcMain.on('session:cmd', (_e, c) => { if (c === 'stop') stop(); else if (c === 'pause') togglePause(); else if (c === 'restart') restart(); else if (c === 'cancel') cancel(); });
  ipcMain.handle('session:state', () => (S ? { count: S.doc.steps.length, paused: S.paused, last: S.last } : null));

  // ---- opened sessions (the editor works on the records; the pictures stay here and are served by media://sess/<key>/<step>/<kind>)
  const wireDoc = (d) => ({
    id: d.id, name: d.name, startedAt: d.startedAt, style: d.style, procedure: d.procedure, video: d.video || '',
    steps: d.steps.map((s) => ({ ...s.rec, _f: !!s.frame, _a: !!s.afterFrame, _c: !!s.customFrame })),
  });
  ipcMain.handle('session:open', async (_e, p) => {
    if (!allow(p, true)) throw new Error('That file is not in the captures folder.');
    const doc = ct.parse(await fs.promises.readFile(p));
    const key = Math.random().toString(36).slice(2, 10);
    open.set(key, { path: p, doc, shared: /\.xlsession$/i.test(p) });
    return { key, path: p, shared: /\.xlsession$/i.test(p), doc: wireDoc(doc) };
  });
  ipcMain.on('session:close', (_e, key) => { open.delete(key); });
  // the records come back from the editor; the pictures are put back beside them by step id
  const rebuild = (key, wire) => {
    const o = open.get(key); if (!o) throw new Error('This session is no longer open.');
    const by = new Map(o.doc.steps.map((s) => [s.rec.id, s]));
    const steps = wire.steps.map((w) => {
      const { _f, _a, _c, _src, ...rec } = w, old = by.get(rec.id), src = _src ?? {};
      const from = (kind, id) => { const o = (id && by.get(id)) || old; return o ? o[kind] ?? null : null; };
      return { rec, frame: src.f ? from('frame', src.f) ?? old?.frame ?? null : old?.frame ?? null, afterFrame: src.a ? from('afterFrame', src.a) ?? old?.afterFrame ?? null : old?.afterFrame ?? null, customFrame: src.c ? from('customFrame', src.c) ?? old?.customFrame ?? null : old?.customFrame ?? null };
    });
    return { o, doc: { ...o.doc, id: wire.id, name: wire.name, startedAt: wire.startedAt, style: wire.style, procedure: wire.procedure ?? o.doc.procedure, steps } };
  };
  ipcMain.handle('session:save', async (_e, { key, doc: wire }) => {
    const { o, doc } = rebuild(key, wire);
    let dest = o.path;
    if (o.shared) { const clean = doc.name.replace(/[<>:"/\\|?*\x00-\x1f]/g, '').trim().slice(0, 60) || 'Session'; dest = freeName(folder(), `${clean} (${doc.id})`, ct.EXT); }
    ct.save(dest, doc); allow(dest);
    open.set(key, { path: dest, doc: { ...doc, steps: doc.steps }, shared: false });
    notifyLibrary();
    return dest;
  });
  ipcMain.handle('session:share', async (e, { key, doc: wire }) => {
    const { doc } = rebuild(key, wire);
    const clean = doc.name.replace(/[<>:"/\\|?*\x00-\x1f]/g, '').trim().slice(0, 60) || 'Session';
    const r = await dialog.showSaveDialog(BrowserWindow.fromWebContents(e.sender), { title: 'Share session', defaultPath: path.join(folder(), `${clean}${ct.SHARE_EXT}`), filters: [{ name: 'XL-Capture shared session', extensions: ['xlsession'] }] });
    if (r.canceled || !r.filePath) return null;
    const dest = /\.xlsession$/i.test(r.filePath) ? r.filePath : `${r.filePath}.xlsession`;
    ct.save(dest, doc, true);
    shell.showItemInFolder(dest);
    return dest;
  });
  ipcMain.handle('session:export-files', async (e, { title, defaultName, files }) => {
    const r = await dialog.showOpenDialog(BrowserWindow.fromWebContents(e.sender), { title, properties: ['openDirectory', 'createDirectory'], defaultPath: folder() });
    if (r.canceled || !r.filePaths[0]) return null;
    const base = r.filePaths[0];
    const dir = defaultName ? freeDir(base, defaultName) : base;
    fs.mkdirSync(dir, { recursive: true });
    for (const f of files) await fs.promises.writeFile(path.join(dir, f.name), typeof f.bytes === 'string' ? f.bytes.split('{{DIR}}').join(dir) : Buffer.from(f.bytes));
    shell.openPath(dir);
    return dir;
  });
  const freeDir = (base, name) => { let d = path.join(base, name); for (let i = 2; fs.existsSync(d); i++) d = path.join(base, `${name} ${i}`); return d; };
  ipcMain.handle('session:choose-template', async (e) => {
    const r = await dialog.showOpenDialog(BrowserWindow.fromWebContents(e.sender), { title: 'PowerPoint template for the slides', properties: ['openFile'], filters: [{ name: 'PowerPoint', extensions: ['pptx', 'potx'] }], defaultPath: settings.sesTemplate || undefined });
    if (r.canceled || !r.filePaths[0]) return '';
    return r.filePaths[0];
  });
  ipcMain.handle('session:copy-template', async (_e, { dir, template }) => {
    if (!template || !fs.existsSync(template)) return null;
    const name = `template${path.extname(template).toLowerCase()}`;
    await fs.promises.copyFile(template, path.join(dir, name));
    return name;
  });

  // pictures and thumbnails for the protocol handler
  function frameOf(key, stepId, kind) {
    const o = open.get(key); const s = o?.doc.steps.find((x) => x.rec.id === stepId); if (!s) return null;
    const b = kind === 'a' ? s.afterFrame : kind === 'c' ? s.customFrame : s.frame;
    return b ? { bytes: b, type: b[0] === 0xff && b[1] === 0xd8 ? 'image/jpeg' : 'image/png' } : null;
  }
  const thumbs = new Map();
  function thumb(p) {
    const st = fs.statSync(p), c = thumbs.get(p);
    if (c && c.mtime === st.mtimeMs) return c.bytes;
    const first = ct.firstPicture(p); let bytes = null;
    if (first && first.bytes) { const { nativeImage } = require('electron'); const img = nativeImage.createFromBuffer(first.bytes); if (!img.isEmpty()) { const s = img.getSize(), k = Math.min(1, 480 / Math.max(s.width, s.height)); bytes = img.resize({ width: Math.max(1, Math.round(s.width * k)), height: Math.max(1, Math.round(s.height * k)), quality: 'good' }).toJPEG(80); } }
    thumbs.set(p, { mtime: st.mtimeMs, bytes }); return bytes;
  }

  return { start, stop, isActive, cancel, frameOf, thumb, displayFor: (wcId) => gwins.get(wcId), toggle: null, axTrusted, summary: ct.summary };
};
