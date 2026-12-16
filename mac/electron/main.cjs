// XL-Capture for Mac: a menu-bar app with a capture window, an editor, and a small panel while a video records.
//
// Pictures come from macOS's own screencapture tool (the same one Command+Shift+4 uses), so selecting an area or a
// window feels native and macOS asks for the Screen Recording permission in the usual way. Videos are recorded in the
// panel window with Chromium's screen capture and MediaRecorder. Everything is saved in ~/Pictures/XL-Capture.
// On Windows the app runs too (for development): pictures are then the whole screen under the pointer.
const { app, BrowserWindow, Menu, Tray, dialog, ipcMain, protocol, shell, screen, desktopCapturer, globalShortcut, clipboard, ClipboardItem, nativeImage, systemPreferences, session, webContents, Notification } = require('electron');
const fs = require('node:fs');
const path = require('node:path');
const os = require('node:os');
const { execFile } = require('node:child_process');
const { Readable } = require('node:stream');

const MAC = process.platform === 'darwin';
const MAC_MENU = MAC || process.env.XLCAP_FAKE_MAC === '1';
const DIST = path.join(__dirname, '..', 'dist');
const MIME = {
  '.html': 'text/html; charset=utf-8', '.js': 'text/javascript; charset=utf-8', '.css': 'text/css; charset=utf-8', '.json': 'application/json',
  '.svg': 'image/svg+xml', '.png': 'image/png', '.jpg': 'image/jpeg', '.jpeg': 'image/jpeg', '.gif': 'image/gif', '.ico': 'image/x-icon',
  '.mp4': 'video/mp4', '.m4v': 'video/mp4', '.mov': 'video/quicktime', '.webm': 'video/webm', '.woff2': 'font/woff2',
};
const IMAGE = /\.(png|jpe?g|gif)$/i, VIDEO = /\.(mp4|m4v|mov|webm)$/i, SESSION = /\.(clicktrail|xlsession)$/i;

// app:// is the app's own pages; media:// serves the captures (with byte ranges, so videos can seek)
protocol.registerSchemesAsPrivileged([
  { scheme: 'app', privileges: { standard: true, secure: true, supportFetchAPI: true, corsEnabled: true, stream: true } },
  { scheme: 'media', privileges: { standard: true, secure: true, supportFetchAPI: true, corsEnabled: true, stream: true } },
]);
app.setName('XL-Capture');
if (process.platform === 'win32') app.setAppUserModelId('com.xlyour.xlcapture');

// ---- settings

// the scripted check (electron/devtest.cjs) keeps its settings and captures in a temporary folder
const TEST = process.env.XLCAP_TEST ? path.join(os.tmpdir(), 'xl-capture-test') : null;
if (TEST) app.setPath('userData', path.join(TEST, 'userdata'));
const SETTINGS = path.join(app.getPath('userData'), 'settings.json');
const defaults = {
  folder: path.join(app.getPath('pictures'), 'XL-Capture'), copy: true, editor: true, delay: 0, cursor: false, mic: true, micId: '', videoDelay: 0,
  tab: 'image', imgSel: 'area', sesTarget: 'pick', sesTyping: true, sesScroll: true, sesVideo: true, sesVideoMic: false, sesOpenIn: 'editor', sesTemplate: '', sesDelay: 0, theme: 'system',
  vidCursor: true, vidHighlight: true, vidHighlightColor: '#FFD400', vidClick: true, vidClickColor: '#D62B2B',
};
let settings = { ...defaults };
try { settings = { ...defaults, ...JSON.parse(fs.readFileSync(SETTINGS, 'utf8')) }; } catch {}
if (TEST) settings.folder = path.join(TEST, 'captures');
const updates = require('./update.cjs');
const saveSettings = () => { try { fs.mkdirSync(path.dirname(SETTINGS), { recursive: true }); fs.writeFileSync(SETTINGS, JSON.stringify(settings, null, 2)); } catch {} };
const folder = () => { fs.mkdirSync(settings.folder, { recursive: true }); return settings.folder; };

const stamp = () => {
  const d = new Date(), p = (n) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())} at ${p(d.getHours())}.${p(d.getMinutes())}.${p(d.getSeconds())}`;
};
const freeName = (dir, base, ext) => {
  let f = path.join(dir, base + ext);
  for (let i = 2; fs.existsSync(f); i++) f = path.join(dir, `${base} (${i})${ext}`);
  return f;
};

// files the person opened from elsewhere may be shown too; nothing else outside the captures folder is served
const opened = new Set();
const allowed = (p) => {
  const full = path.resolve(p);
  const root = path.resolve(settings.folder) + path.sep;
  return full.startsWith(root) || opened.has(full) || full.startsWith(path.resolve(os.tmpdir()) + path.sep);
};
const mediaUrl = (p) => 'media://file/' + encodeURIComponent(path.resolve(p));

// ---- windows

let home = null, editor = null, panel = null, frame = null, tray = null;
let editorReady = false;
const editorQueue = [];
let rec = null;             // the recording being set up or made: { displayId, bounds, rect, scale, overlays, countdown }
const ICON = path.join(DIST, 'icon-512.png');

const page = (hash) => `app://xlcapture/index.html#${hash}`;
const prefs = (extra) => ({ preload: path.join(__dirname, 'preload.cjs'), contextIsolation: true, sandbox: true, nodeIntegration: false, spellcheck: false, ...extra });

function showHome() {
  if (home) { home.show(); home.focus(); return; }
  home = new BrowserWindow({ width: 890, height: 450, useContentSize: true, resizable: false, maximizable: false, fullscreenable: false, show: false, title: 'XL-Capture', icon: ICON, backgroundColor: '#F3F4F2', webPreferences: prefs() });
  home.loadURL(page('home'));
  home.once('ready-to-show', () => home.show());
  home.on('closed', () => { home = null; });
}

function showEditor(open) {
  if (open) editorQueue.push(open);
  if (editor) {
    if (editorReady && editorQueue.length) editor.webContents.send('editor:open', editorQueue.splice(0));
    if (editor.isMinimized()) editor.restore();
    editor.show(); editor.focus();
    return;
  }
  editorReady = false;
  const area = screen.getPrimaryDisplay().workAreaSize;
  editor = new BrowserWindow({ width: Math.min(1400, area.width - 80), height: Math.min(900, area.height - 60), minWidth: 820, minHeight: 540, show: false, title: 'XL-Capture Editor', icon: ICON, backgroundColor: '#F3F4F2', webPreferences: prefs() });
  editor.loadURL(page('editor'));
  editor.once('ready-to-show', () => editor.show());
  editor.webContents.on('will-prevent-unload', (e) => {
    const choice = dialog.showMessageBoxSync(editor, { type: 'warning', buttons: ['Keep editing', 'Close without saving'], defaultId: 0, cancelId: 0, message: 'A picture has changes that are not saved.', detail: 'If you close now, those changes are lost.' });
    if (choice === 1) e.preventDefault();
  });
  editor.on('closed', () => { editor = null; editorReady = false; });
}

const lockDown = (w) => {
  w.webContents.setWindowOpenHandler(({ url }) => { if (/^https?:/i.test(url)) shell.openExternal(url); return { action: 'deny' }; });
  w.webContents.on('will-navigate', (e, url) => { if (!url.startsWith('app://')) e.preventDefault(); });
};
app.on('browser-window-created', (_e, w) => lockDown(w));

// ---- pictures

const hideOwn = () => { for (const w of [home]) if (w && w.isVisible()) w.hide(); };
const wait = (ms) => new Promise((r) => setTimeout(r, ms));

async function countdownInTray(seconds) {
  for (let s = seconds; s > 0; s--) { if (tray && MAC) tray.setTitle(` ${s}`); await wait(1000); }
  if (tray && MAC) tray.setTitle('');
}

function screenPermissionOk() {
  if (!MAC) return true;
  const status = systemPreferences.getMediaAccessStatus('screen');
  if (status !== 'denied' && status !== 'restricted') return true;
  const r = dialog.showMessageBoxSync({
    type: 'info', buttons: ['Open System Settings', 'Cancel'], defaultId: 0, cancelId: 1,
    message: 'XL-Capture needs permission to record the screen.',
    detail: 'In System Settings > Privacy & Security > Screen & System Audio Recording, turn on XL-Capture, then quit and open XL-Capture again.',
  });
  if (r === 0) shell.openExternal('x-apple.systempreferences:com.apple.preference.security?Privacy_ScreenCapture');
  return false;
}

async function capture(mode) {
  if (rec || sess.isActive()) return;
  if (!screenPermissionOk()) return;
  hideOwn();
  await wait(MAC ? 150 : 250);
  if (settings.delay > 0) await countdownInTray(settings.delay);
  const file = freeName(folder(), `Capture ${stamp()}`, '.png');
  let ok = false;
  if (MAC) {
    const args = ['-x'];
    if (mode === 'area') args.push('-i');
    else if (mode === 'window') args.push('-i', '-W');
    else {
      const d = screen.getDisplayNearestPoint(screen.getCursorScreenPoint()).bounds;
      args.push('-R', `${d.x},${d.y},${d.width},${d.height}`);
      if (settings.cursor) args.push('-C');
    }
    args.push(file);
    await new Promise((resolve) => execFile('/usr/sbin/screencapture', args, () => resolve()));
    ok = fs.existsSync(file) && fs.statSync(file).size > 0;
  } else {
    const d = screen.getDisplayNearestPoint(screen.getCursorScreenPoint());
    const size = { width: Math.round(d.size.width * d.scaleFactor), height: Math.round(d.size.height * d.scaleFactor) };
    const sources = await desktopCapturer.getSources({ types: ['screen'], thumbnailSize: size });
    const s = sources.find((x) => x.display_id === String(d.id)) ?? sources[0];
    if (s) { fs.writeFileSync(file, s.thumbnail.toPNG()); ok = true; }
  }
  if (!ok) return;                                   // Esc in the selection: nothing to do
  if (settings.copy) await copyPng(await fs.promises.readFile(file));
  if (settings.editor) showEditor(file);
  else if (MAC) app.dock?.bounce?.('informational');
  notifyLibrary();
}

// a picture on the clipboard, for pasting anywhere
const copyPng = (buf) => clipboard.write([new ClipboardItem({ 'image/png': new Blob([buf], { type: 'image/png' }) })]);

const notifyLibrary = () => { for (const w of [editor, home]) if (w) w.webContents.send('library:changed'); };

const toast = (title, body) => { try { if (Notification.isSupported()) new Notification({ title, body, silent: true }).show(); } catch {} };
const sess = require('./sessions.cjs')({
  MAC, settings, folder, freeName, stamp, page, prefs, toast, wait, countdownInTray, showEditor, notifyLibrary,
  updateTray: () => updateTray(), hideOwn, showHome, screenPermissionOk,
  allow: (p, check) => { if (check) return allowed(p); opened.add(path.resolve(p)); return true; },
});

// ---- video: choose the area, count down, record in the panel, save

async function startRecording() {
  if (rec) { stopRecording(); return; }
  if (sess.isActive()) return;
  if (!screenPermissionOk()) return;
  // asking for the sources once makes macOS list XL-Capture under Screen Recording, so the person can allow it
  try { await desktopCapturer.getSources({ types: ['screen'], thumbnailSize: { width: 1, height: 1 } }); } catch {}
  if (MAC && settings.mic && systemPreferences.getMediaAccessStatus('microphone') === 'not-determined') { try { await systemPreferences.askForMediaAccess('microphone'); } catch {} }
  hideOwn();
  openOverlays('video');
}

// ---- a session: choose what to record (or every screen), count down, then record the clicks
async function startSession() {
  if (sess.isActive()) { sess.stop(); return; }
  if (rec) return;
  if (!screenPermissionOk()) return;
  if (MAC && !sess.axTrusted()) {
    const r = dialog.showMessageBoxSync({
      type: 'info', buttons: ['Allow Accessibility', 'Record without control names', 'Cancel'], defaultId: 0, cancelId: 2,
      message: 'To record clicks, XL-Capture needs the Accessibility permission.',
      detail: 'It lets XL-Capture see where you click and name the button or box. In System Settings > Privacy & Security, turn on XL-Capture under Accessibility and under Input Monitoring, then quit and open XL-Capture again.\n\nWithout it the steps are still recorded, but each one only says "Click here" until you edit it.',
    });
    if (r === 0) { systemPreferences.isTrustedAccessibilityClient(true); shell.openExternal('x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility'); return; }
    if (r === 2) return;
  }
  try { await desktopCapturer.getSources({ types: ['screen'], thumbnailSize: { width: 1, height: 1 } }); } catch {}
  if (MAC && settings.sesVideo && settings.sesVideoMic && systemPreferences.getMediaAccessStatus('microphone') === 'not-determined') { try { await systemPreferences.askForMediaAccess('microphone'); } catch {} }
  hideOwn();
  if (settings.sesTarget === 'all') {
    if (settings.sesDelay > 0) await countdownInTray(settings.sesDelay);
    sess.start('all', screen.getDisplayNearestPoint(screen.getCursorScreenPoint()), null);
  } else openOverlays('session');
}

function openOverlays(kind) {
  rec = { kind, overlays: [] };
  for (const d of screen.getAllDisplays()) {
    const w = new BrowserWindow({
      x: d.bounds.x, y: d.bounds.y, width: d.bounds.width, height: d.bounds.height, frame: false, transparent: true, hasShadow: false, resizable: false, movable: false,
      enableLargerThanScreen: true, skipTaskbar: true, show: false, fullscreenable: false, backgroundColor: '#00000000', webPreferences: prefs(),
    });
    w.setAlwaysOnTop(true, 'screen-saver');
    if (MAC) w.setVisibleOnAllWorkspaces(true, { visibleOnFullScreen: true });
    w.loadURL(page(`overlay:${d.id}:${kind}`));
    w.once('ready-to-show', () => { w.show(); if (d.bounds.x <= screen.getCursorScreenPoint().x && screen.getCursorScreenPoint().x < d.bounds.x + d.bounds.width) w.focus(); });
    rec.overlays.push(w);
  }
}

const closeOverlays = () => { if (rec) for (const w of rec.overlays) if (!w.isDestroyed()) w.close(); if (rec) rec.overlays = []; };

ipcMain.on('overlay:cancel', () => { closeOverlays(); rec = null; });
ipcMain.on('overlay:done', async (_e, { displayId, rect }) => {
  const d = screen.getAllDisplays().find((x) => x.id === displayId) ?? screen.getPrimaryDisplay();
  closeOverlays();
  if (!rec) return;
  // an area smaller than a few pixels is a click: the whole screen
  const r = rect && rect.width >= 16 && rect.height >= 16 ? rect : null;
  if (rec.kind === 'session') {                       // a click is the whole screen it was made on
    rec = null;
    if (settings.sesDelay > 0) await countdownInTray(settings.sesDelay);
    sess.start('area', d, r ?? { x: 0, y: 0, width: d.bounds.width, height: d.bounds.height });
    return;
  }
  Object.assign(rec, { displayId: d.id, bounds: d.bounds, scale: d.scaleFactor, rect: r });
  const delay = settings.videoDelay | 0;
  if (delay > 0) {
    const go = await countdown(d, r, delay);
    if (!go) { rec = null; return; }
  }
  openPanel(d, r);
});

// the countdown shows on the screen being recorded; it is closed before the recording starts
function countdown(d, r, seconds) {
  return new Promise((resolve) => {
    const area = r ? { x: d.bounds.x + r.x, y: d.bounds.y + r.y, width: r.width, height: r.height } : d.bounds;
    const w = new BrowserWindow({ ...area, frame: false, transparent: true, hasShadow: false, resizable: false, movable: false, skipTaskbar: true, show: false, focusable: true, enableLargerThanScreen: true, backgroundColor: '#00000000', webPreferences: prefs() });
    w.setAlwaysOnTop(true, 'screen-saver');
    w.loadURL(page(`countdown:${seconds}`));
    w.once('ready-to-show', () => { w.show(); w.focus(); });
    let done = false;
    const finish = (go) => { if (done) return; done = true; ipcMain.removeListener('countdown:end', onEnd); if (!w.isDestroyed()) w.close(); setTimeout(() => resolve(go), 120); };
    const onEnd = (_e, go) => finish(go);
    ipcMain.on('countdown:end', onEnd);
    w.on('closed', () => finish(false));
  });
}

function openPanel(d, r) {
  const others = screen.getAllDisplays().filter((x) => x.id !== d.id);
  const on = others[0] ?? d;                                   // the panel goes on another screen when there is one
  const W = 420, H = 64;
  const wa = on.workArea;
  let x = Math.round(wa.x + (wa.width - W) / 2), y = wa.y + wa.height - H - 24;
  if (on === d && r) {
    // on the same screen: under the area if it fits, otherwise above it
    const below = d.bounds.y + r.y + r.height + 16, above = d.bounds.y + r.y - H - 16;
    if (below + H <= wa.y + wa.height) y = below; else if (above >= wa.y) y = above;
  }
  panel = new BrowserWindow({ x, y, width: W, height: H, frame: false, resizable: false, maximizable: false, minimizable: false, fullscreenable: false, skipTaskbar: true, show: false, hasShadow: true, transparent: true, backgroundColor: '#00000000', webPreferences: prefs({ backgroundThrottling: false }) });
  panel.setAlwaysOnTop(true, 'floating');
  panel.setContentProtection(true);                        // kept out of the recording
  if (MAC) panel.setVisibleOnAllWorkspaces(true, { visibleOnFullScreen: true });
  panel.loadURL(page('panel'));
  panel.once('ready-to-show', () => panel.showInactive());
  panel.on('closed', () => { panel = null; closeFrame(); rec = null; updateTray(); });
  if (r) showFrame(d, r);
  updateTray();
}

// a thin frame around the area being recorded, outside it, and kept out of the recording too
function showFrame(d, r) {
  const pad = 4;
  frame = new BrowserWindow({ x: d.bounds.x + r.x - pad, y: d.bounds.y + r.y - pad, width: r.width + pad * 2, height: r.height + pad * 2, frame: false, transparent: true, hasShadow: false, resizable: false, movable: false, focusable: false, skipTaskbar: true, show: false, enableLargerThanScreen: true, backgroundColor: '#00000000', webPreferences: prefs() });
  frame.setIgnoreMouseEvents(true);
  frame.setAlwaysOnTop(true, 'floating');
  frame.setContentProtection(true);
  frame.loadURL(page('frame'));
  frame.once('ready-to-show', () => frame && frame.showInactive());
}
const closeFrame = () => { if (frame && !frame.isDestroyed()) frame.close(); frame = null; };

function stopRecording() { if (panel) panel.webContents.send('rec:command', 'stop'); }

ipcMain.handle('rec:info', () => (rec ? { displayId: rec.displayId, bounds: rec.bounds, rect: rec.rect, scale: rec.scale, mic: settings.mic, micId: settings.micId,
  cursor: settings.vidCursor, highlight: settings.vidHighlight, highlightColor: settings.vidHighlightColor, clicks: settings.vidClick, clickColor: settings.vidClickColor } : null));

// ---- the pointer while a video records: where it is (as fractions of what is recorded) and whether the button is down. The panel keeps the path
// and draws XL-Capture's pointer, highlight and click rings; the global listener (the same one sessions use) tells it about the button.
let cursorWatch = null;
function cursorStop() {
  const w = cursorWatch; cursorWatch = null; if (!w || !w.uio) return;
  try { w.uio.off('mousedown', w.dn); w.uio.off('mouseup', w.up); w.uio.stop(); } catch {}
}
ipcMain.handle('cursor:start', () => {
  cursorStop(); cursorWatch = { down: false, uio: null };
  const w = cursorWatch;
  try {
    const uio = require('uiohook-napi').uIOhook;
    w.dn = (e) => { if (e.button === 1) w.down = true; }; w.up = (e) => { if (e.button === 1) w.down = false; };
    uio.on('mousedown', w.dn); uio.on('mouseup', w.up); uio.start(); w.uio = uio;
    return true;
  } catch { return false; }                                  // without the listener the path is kept but no clicks
});
ipcMain.handle('cursor:now', () => {
  if (!rec || !rec.bounds) return null;
  const p = screen.getCursorScreenPoint(), r = rec.rect ?? { x: 0, y: 0, width: rec.bounds.width, height: rec.bounds.height };
  return { x: (p.x - rec.bounds.x - r.x) / r.width, y: (p.y - rec.bounds.y - r.y) / r.height, down: !!(cursorWatch && cursorWatch.down) };
});
ipcMain.on('cursor:stop', () => cursorStop());

// the copy of the recording without the pointer: it arrives in pieces while recording and is kept beside the video, in the hidden .xl-capture folder
let cleanTmp = null;
const cleanReset = () => { if (cleanTmp) { try { fs.rmSync(cleanTmp, { force: true }); } catch {} } cleanTmp = null; };
ipcMain.handle('rec:clean-chunk', async (_e, bytes) => { if (!cleanTmp) cleanTmp = path.join(os.tmpdir(), `xl-capture-clean-${process.pid}-${Date.now()}.part`); await fs.promises.appendFile(cleanTmp, Buffer.from(bytes)); return true; });
ipcMain.on('rec:clean-reset', () => cleanReset());
const cleanCopyOf = (p) => path.join(path.dirname(p), '.xl-capture', path.basename(p, path.extname(p)) + '.clean' + path.extname(p));
ipcMain.on('rec:state', (_e, state) => { if (rec) rec.state = state; updateTray(); });
ipcMain.on('rec:cancel', () => { cursorStop(); cleanReset(); if (panel) panel.close(); });
ipcMain.handle('rec:save', async (_e, { bytes, ext, cursor }) => {
  cursorStop();
  const file = freeName(folder(), `Recording ${stamp()}`, ext === 'webm' ? '.webm' : '.mp4');
  await fs.promises.writeFile(file, Buffer.from(bytes));
  // the pointer's path, and the copy without the pointer, so the pointer and its effects can be changed in the editor
  if (cursor && cleanTmp && fs.existsSync(cleanTmp) && fs.statSync(cleanTmp).size > 1000) {
    try {
      const dest = cleanCopyOf(file); await fs.promises.mkdir(path.dirname(dest), { recursive: true });
      if (MAC) execFile('/usr/bin/chflags', ['hidden', path.dirname(dest)], () => {});
      await fs.promises.copyFile(cleanTmp, dest);
      await fs.promises.writeFile(file + '.cursor', cursor);
    } catch {}
  }
  cleanReset();
  if (panel) panel.close();
  notifyLibrary();
  showEditor(file);
  return file;
});

// ---- the tray (menu bar) and hotkeys

const KEYS = { area: 'Control+Alt+X', window: 'Control+Alt+W', screen: 'Control+Alt+F', video: 'Control+Alt+R', session: 'Control+Alt+S' };

function updateTray() {
  if (!tray) return;
  const recording = !!panel, session = sess.isActive(), busy = recording || session;
  tray.setToolTip(recording ? 'XL-Capture: recording' : session ? 'XL-Capture: recording a session' : 'XL-Capture');
  tray.setContextMenu(Menu.buildFromTemplate([
    { label: 'Capture area', accelerator: KEYS.area, enabled: !busy, click: () => capture('area') },
    { label: 'Capture window', accelerator: KEYS.window, enabled: !busy, click: () => capture('window') },
    { label: 'Capture full screen', accelerator: KEYS.screen, enabled: !busy, click: () => capture('screen') },
    { label: recording ? 'Stop recording' : 'Record video', accelerator: KEYS.video, enabled: !session, click: () => startRecording() },
    { label: session ? 'Stop session' : 'Record session', accelerator: KEYS.session, enabled: !recording, click: () => startSession() },
    { type: 'separator' },
    { label: 'Capture window...', click: showHome },
    { label: 'Editor and library', click: () => showEditor() },
    { label: 'Open the captures folder', click: () => shell.openPath(folder()) },
    { type: 'separator' },
    { label: 'Check for updates...', click: () => updates.checkNow(null, settings, saveSettings) },
    { label: 'Open the App Hub', click: () => updates.openAppHub() },
    { type: 'separator' },
    { label: 'Quit XL-Capture', role: 'quit' },
  ]));
}

function makeTray() {
  const img = MAC ? nativeImage.createFromPath(path.join(DIST, 'trayTemplate.png')) : nativeImage.createFromPath(path.join(DIST, 'icon-32.png'));
  if (MAC) img.setTemplateImage(true);
  tray = new Tray(img);
  if (!MAC) tray.on('click', showHome);
  updateTray();
}

function registerKeys() {
  globalShortcut.unregisterAll();
  const failed = [];
  const reg = (accel, fn) => { try { if (!globalShortcut.register(accel, fn)) failed.push(accel); } catch { failed.push(accel); } };
  reg(KEYS.area, () => capture('area'));
  reg(KEYS.window, () => capture('window'));
  reg(KEYS.screen, () => capture('screen'));
  reg(KEYS.video, () => startRecording());
  reg(KEYS.session, () => startSession());
  return failed;
}

function macMenu() {
  return Menu.buildFromTemplate([
    { label: 'XL-Capture', submenu: [{ role: 'about' }, { label: 'Check for updates...', click: () => updates.checkNow(BrowserWindow.getFocusedWindow(), settings, saveSettings) }, { label: 'Open the App Hub', click: () => updates.openAppHub() }, { type: 'separator' }, { label: 'Capture window', click: showHome }, { label: 'Editor and library', accelerator: 'CommandOrControl+E', click: () => showEditor() }, { type: 'separator' }, { role: 'hide' }, { role: 'hideOthers' }, { role: 'unhide' }, { type: 'separator' }, { role: 'quit' }] },
    { label: 'Capture', submenu: [
      { label: 'Capture area', accelerator: KEYS.area, click: () => capture('area') },
      { label: 'Capture window', accelerator: KEYS.window, click: () => capture('window') },
      { label: 'Capture full screen', accelerator: KEYS.screen, click: () => capture('screen') },
      { label: 'Record video', accelerator: KEYS.video, click: () => startRecording() },
      { label: 'Record session', accelerator: KEYS.session, click: () => startSession() },
    ] },
    // undo, redo, copy and the rest go to the editor's own handlers (the page listens for the keys itself)
    { label: 'Edit', submenu: [{ role: 'cut' }, { role: 'copy' }, { role: 'paste' }, { role: 'selectAll' }] },
    { label: 'View', submenu: [{ role: 'togglefullscreen' }] },
    { label: 'Window', submenu: [{ role: 'minimize' }, { role: 'zoom' }, { role: 'close' }] },
  ]);
}

// ---- start

if (!app.requestSingleInstanceLock()) {
  app.quit();
} else {
  app.on('second-instance', () => showHome());
  app.on('open-file', (e, file) => {
    e.preventDefault();
    if (IMAGE.test(file) || VIDEO.test(file) || SESSION.test(file)) { opened.add(path.resolve(file)); if (app.isReady()) showEditor(path.resolve(file)); else editorQueue.push(path.resolve(file)); }
  });

  app.whenReady().then(() => {
    protocol.handle('app', async (req) => {
      let rel = decodeURIComponent(new URL(req.url).pathname);
      if (rel === '/' || rel === '') rel = '/index.html';
      const file = path.normalize(path.join(DIST, rel));
      if (!file.startsWith(DIST)) return new Response('Not found', { status: 404 });
      try { return new Response(await fs.promises.readFile(file), { headers: { 'Content-Type': MIME[path.extname(file).toLowerCase()] ?? 'application/octet-stream' } }); }
      catch { return new Response('Not found', { status: 404 }); }
    });
    protocol.handle('media', async (req) => {
      const u = new URL(req.url);
      if (u.hostname === 'sess') {                       // a picture of an opened session: /<key>/<step>/<f|a|c>
        const [, key, id, kind] = decodeURIComponent(u.pathname).split('/');
        const f = sess.frameOf(key, id, kind);
        return f ? new Response(f.bytes, { headers: { 'Content-Type': f.type, 'Access-Control-Allow-Origin': '*', 'Cache-Control': 'max-age=3600' } }) : new Response('Not found', { status: 404 });
      }
      if (u.hostname === 'thumb') {                      // the first screenshot of a session file
        const p = decodeURIComponent(u.pathname.replace(/^\//, ''));
        try { const b = allowed(p) && sess.thumb(p); if (b) return new Response(b, { headers: { 'Content-Type': 'image/jpeg', 'Access-Control-Allow-Origin': '*' } }); } catch {}
        return new Response('Not found', { status: 404 });
      }
      const file = decodeURIComponent(u.pathname.replace(/^\//, ''));
      if (!allowed(file) || !fs.existsSync(file)) return new Response('Not found', { status: 404 });
      const size = (await fs.promises.stat(file)).size;
      const type = MIME[path.extname(file).toLowerCase()] ?? 'application/octet-stream';
      const head = { 'Content-Type': type, 'Accept-Ranges': 'bytes', 'Access-Control-Allow-Origin': '*', 'Cache-Control': 'no-cache' };
      const m = /bytes=(\d*)-(\d*)/.exec(req.headers.get('range') ?? '');
      if (m && size > 0) {
        const start = m[1] ? Number(m[1]) : Math.max(0, size - Number(m[2]));
        const end = m[1] && m[2] ? Math.min(Number(m[2]), size - 1) : size - 1;
        if (start >= size) return new Response(null, { status: 416, headers: { ...head, 'Content-Range': `bytes */${size}` } });
        return new Response(Readable.toWeb(fs.createReadStream(file, { start, end })), { status: 206, headers: { ...head, 'Content-Range': `bytes ${start}-${end}/${size}`, 'Content-Length': String(end - start + 1) } });
      }
      return new Response(Readable.toWeb(fs.createReadStream(file)), { headers: { ...head, 'Content-Length': String(size) } });
    });

    session.defaultSession.setPermissionRequestHandler((wc, permission, cb) => cb(wc.getURL().startsWith('app://') && ['media', 'display-capture', 'clipboard-sanitized-write', 'fullscreen'].includes(permission)));
    session.defaultSession.setPermissionCheckHandler((wc, permission) => !!wc && wc.getURL().startsWith('app://') && ['media', 'display-capture', 'clipboard-sanitized-write'].includes(permission));
    // the recording panel asks for the screen; it gets the screen chosen in the overlay, never a picker
    session.defaultSession.setDisplayMediaRequestHandler(async (req, cb) => {
      try {
        const sources = await desktopCapturer.getSources({ types: ['screen'], thumbnailSize: { width: 1, height: 1 } });
        const ids = screen.getAllDisplays().map((d) => d.id);
        let want = rec?.displayId;
        try { const wc = req.frame ? webContents.fromFrame(req.frame) : null; const g = wc ? sess.displayFor(wc.id) : undefined; if (g !== undefined) want = g; } catch {}   // a session's hidden page asks for its own screen
        const s = sources.find((x) => x.display_id === String(want)) ?? sources[Math.max(0, ids.indexOf(want))] ?? sources[0];
        cb(s ? { video: s } : {});
      } catch { cb({}); }
    });

    Menu.setApplicationMenu(MAC_MENU ? macMenu() : null);
    if (MAC) app.setAboutPanelOptions({ applicationName: 'XL-Capture', applicationVersion: app.getVersion(), copyright: 'XLYOUR', iconPath: ICON });
    makeTray();
    const failed = registerKeys();
    if (failed.length) settings.keysFailed = failed;
    showHome();
    updates.checkLater(settings, saveSettings);      // once a day: is there a newer version on the App Hub
    if (editorQueue.length) showEditor();
    if (TEST) require('./devtest.cjs')({ TEST, capture, startRecording, stopRecording, startSession, sess, showEditor, settings, wins: () => ({ home, editor, panel, frame, overlays: rec?.overlays ?? [] }) });
    app.on('activate', () => { if (!home && !editor) showHome(); });
  });

  // the app lives in the menu bar: closing its windows does not quit it
  app.on('window-all-closed', () => {});
  app.on('will-quit', () => globalShortcut.unregisterAll());
}

// ---- requests from the pages

ipcMain.handle('settings:get', () => ({ ...settings, keys: KEYS, mac: MAC, keysFailed: settings.keysFailed ?? [] }));
ipcMain.handle('settings:set', (_e, patch) => {
  for (const k of Object.keys(defaults)) if (k in patch && k !== 'folder') settings[k] = patch[k];
  saveSettings();
  if ('theme' in patch) for (const w of BrowserWindow.getAllWindows()) if (!w.isDestroyed()) w.webContents.send('settings:changed');      // light or dark: one choice for every window
  return settings;
});
ipcMain.handle('settings:choose-folder', async (e) => {
  const r = await dialog.showOpenDialog(BrowserWindow.fromWebContents(e.sender), { title: 'Save captures in', defaultPath: settings.folder, properties: ['openDirectory', 'createDirectory'] });
  if (r.canceled || !r.filePaths[0]) return settings.folder;
  settings.folder = r.filePaths[0]; saveSettings(); notifyLibrary();
  return settings.folder;
});
ipcMain.on('capture', (_e, mode) => (mode === 'video' ? startRecording() : mode === 'session' ? startSession() : capture(mode)));
ipcMain.on('show-editor', () => showEditor());
ipcMain.on('editor:ready', () => { editorReady = true; if (editor && editorQueue.length) editor.webContents.send('editor:open', editorQueue.splice(0)); });
ipcMain.on('close-me', (e) => BrowserWindow.fromWebContents(e.sender)?.close());

ipcMain.handle('library:list', async () => {
  const dir = folder();
  const names = await fs.promises.readdir(dir);
  const items = [];
  for (const n of names) {
    if (!IMAGE.test(n) && !VIDEO.test(n) && !SESSION.test(n)) continue;
    try {
      const p = path.join(dir, n), st = await fs.promises.stat(p);
      if (!st.isFile()) continue;
      if (SESSION.test(n)) { const m = sess.summary(p); items.push({ path: p, name: n, kind: 'session', time: st.mtimeMs, size: st.size, url: 'media://thumb/' + encodeURIComponent(p), steps: m?.steps ?? 0, screens: m?.screens ?? 0, title: m?.name ?? '' }); }
      else items.push({ path: p, name: n, kind: VIDEO.test(n) ? 'video' : 'image', time: st.mtimeMs, size: st.size, url: mediaUrl(p) });
    } catch {}
  }
  return items.sort((a, b) => b.time - a.time);
});
ipcMain.handle('media-url', (_e, p) => (allowed(p) ? mediaUrl(p) : null));
ipcMain.handle('file:read', async (_e, p) => { if (!allowed(p)) throw new Error('That file is not in the captures folder.'); return new Uint8Array(await fs.promises.readFile(p)); });
ipcMain.handle('file:open-dialog', async (e) => {
  const r = await dialog.showOpenDialog(BrowserWindow.fromWebContents(e.sender), { title: 'Open', properties: ['openFile', 'multiSelections'], filters: [{ name: 'Pictures, videos and sessions', extensions: ['png', 'jpg', 'jpeg', 'gif', 'mp4', 'm4v', 'mov', 'webm', 'clicktrail', 'xlsession'] }] });
  if (r.canceled) return [];
  for (const p of r.filePaths) opened.add(path.resolve(p));
  return r.filePaths;
});
const sidecars = (p) => [p + '.cursor', cleanCopyOf(p), path.join(path.dirname(p), '.xl-capture', path.basename(p)), path.join(path.dirname(p), '.xl-capture', path.basename(p) + '.json')];
ipcMain.handle('file:trash', async (_e, p) => {
  if (!allowed(p)) return false;
  await shell.trashItem(p);
  for (const side of sidecars(p)) if (fs.existsSync(side)) await shell.trashItem(side).catch(() => {});
  notifyLibrary(); return true;
});
// what the editor needs to change a recording's pointer: its path, and the copy without the pointer
ipcMain.handle('video:cursor', async (_e, p) => {
  if (!allowed(p)) return null;
  try {
    const text = await fs.promises.readFile(p + '.cursor', 'utf8'), clean = cleanCopyOf(p);
    return { track: text, cleanUrl: fs.existsSync(clean) && fs.statSync(clean).size > 1000 ? mediaUrl(clean) : null };
  } catch { return null; }
});
// several at once (the library's Select): each goes to the Trash with the marks kept beside it, and the library is told once
ipcMain.handle('file:trash-many', async (_e, paths) => {
  let n = 0;
  for (const p of paths) {
    if (!allowed(p)) continue;
    try {
      await shell.trashItem(p); n++;
      for (const side of sidecars(p)) if (fs.existsSync(side)) await shell.trashItem(side).catch(() => {});
    } catch {}
  }
  notifyLibrary();
  return n;
});
// a PowerPoint or PDF made from a session: the save window opens straight away (pick), the file is written once its pages are made (write)
const exportTargets = new Set();
ipcMain.handle('session:pick-file', async (e, { title, name, ext, label }) => {
  const r = await dialog.showSaveDialog(BrowserWindow.fromWebContents(e.sender), { title, defaultPath: path.join(folder(), `${name}.${ext}`), filters: [{ name: label, extensions: [ext] }] });
  if (r.canceled || !r.filePath) return null;
  const dest = r.filePath.toLowerCase().endsWith(`.${ext}`) ? r.filePath : `${r.filePath}.${ext}`;
  exportTargets.add(path.resolve(dest));
  return dest;
});
ipcMain.handle('session:write-file', async (_e, { path: dest, bytes }) => {
  const full = path.resolve(dest);
  if (!exportTargets.delete(full)) throw new Error('That file was not chosen in the save window.');
  await fs.promises.writeFile(full, Buffer.from(bytes));
  notifyLibrary();
  shell.showItemInFolder(full);
  return full;
});
ipcMain.on('file:reveal', (_e, p) => { if (allowed(p)) shell.showItemInFolder(p); });
ipcMain.handle('clipboard:image', async (_e, bytes) => { await copyPng(Buffer.from(bytes)); return true; });

// The edits to a picture are kept beside the library, so a saved picture opens again with its marks still movable:
// <folder>/.xl-capture/<name>.json holds the marks, <folder>/.xl-capture/<name> the picture as it was captured.
const projDir = (p) => path.join(path.dirname(p), '.xl-capture');
ipcMain.handle('project:load', async (_e, p) => {
  if (!allowed(p)) return null;
  try {
    const json = JSON.parse(await fs.promises.readFile(path.join(projDir(p), path.basename(p) + '.json'), 'utf8'));
    const original = path.join(projDir(p), path.basename(p));
    if (!fs.existsSync(original)) return null;
    // the picture was changed by another app since: open it as it is now
    if (json.size && (await fs.promises.stat(p)).size !== json.size) return null;
    return { objects: json.objects ?? [], original: new Uint8Array(await fs.promises.readFile(original)) };
  } catch { return null; }
});
ipcMain.handle('picture:save', async (e, { path: target, bytes, original, objects, saveAs }) => {
  let dest = target;
  if (!dest || saveAs) {
    const r = await dialog.showSaveDialog(BrowserWindow.fromWebContents(e.sender), { title: 'Save a copy', defaultPath: target ?? path.join(folder(), `Capture ${stamp()}.png`), filters: [{ name: 'PNG picture', extensions: ['png'] }] });
    if (r.canceled || !r.filePath) return null;
    dest = /\.png$/i.test(r.filePath) ? r.filePath : `${r.filePath}.png`;
    opened.add(path.resolve(dest));
  }
  if (!allowed(dest)) return null;
  // the marks stay movable for pictures in the captures folder
  if (original && path.resolve(path.dirname(dest)) === path.resolve(settings.folder)) {
    const dir = projDir(dest); await fs.promises.mkdir(dir, { recursive: true });
    if (MAC) execFile('/usr/bin/chflags', ['hidden', dir], () => {});
    await fs.promises.writeFile(path.join(dir, path.basename(dest)), Buffer.from(original));
    await fs.promises.writeFile(path.join(dir, path.basename(dest) + '.json'), JSON.stringify({ app: 'XL-Capture', version: 1, size: bytes.length, objects }));
  }
  await fs.promises.writeFile(dest, Buffer.from(bytes));
  notifyLibrary();
  return dest;
});
ipcMain.handle('picture:new', async (_e, { bytes, name }) => {
  const file = freeName(folder(), name || `Capture ${stamp()}`, '.png');
  await fs.promises.writeFile(file, Buffer.from(bytes));
  notifyLibrary();
  return file;
});
ipcMain.handle('video:save', async (_e, { bytes, from, ext }) => {
  const base = path.basename(from, path.extname(from)).replace(/ \(edited( \d+)?\)$/, '');
  const file = freeName(folder(), `${base} (edited)`, ext === 'webm' ? '.webm' : '.mp4');
  await fs.promises.writeFile(file, Buffer.from(bytes));
  notifyLibrary();
  return file;
});
