// The scripted check: XLCAP_TEST=1 electron .   Runs capture, mark-up, save, reopen, library, record and trim with
// real mouse and key events, photographs each window into <tmp>/xl-capture-test/shots, writes check.log, and quits.
// It never runs in the shipped app (the Mac package leaves this file out).
const { app, clipboard, ipcMain, screen } = require('electron');
const fs = require('node:fs');
const path = require('node:path');

module.exports = async function devtest(x) {
  const shots = path.join(x.TEST, 'shots'), log = [];
  fs.rmSync(x.TEST + '/captures', { recursive: true, force: true });
  fs.mkdirSync(shots, { recursive: true });
  x.settings.mic = false; x.settings.delay = 0; x.settings.videoDelay = 0;
  const wait = (ms) => new Promise((r) => setTimeout(r, ms));
  const until = async (fn, ms = 15000) => { const t = Date.now(); while (Date.now() - t < ms) { const v = await fn(); if (v) return v; await wait(100); } return null; };
  const check = (name, ok, detail = '') => { log.push(`${ok ? 'PASS' : 'FAIL'}  ${name}${detail ? ': ' + detail : ''}`); };
  const shot = async (w, name) => { if (w && !w.isDestroyed()) fs.writeFileSync(path.join(shots, name + '.png'), (await w.webContents.capturePage()).toPNG()); };
  const js = (w, code) => w.webContents.executeJavaScript(`(async () => { try { return await (${code}); } catch (e) { return { __error: String(e && e.stack || e) }; } })()`).then((v) => { if (v && v.__error) throw new Error(`${v.__error}
  in: ${code.slice(0, 120)}`); return v; });
  app.on('web-contents-created', (_e, wc) => wc.on('console-message', (ev) => { if (ev.level === 'error' || ev.level === 3) log.push(`console: ${ev.message}`); }));
  const mouse = async (w, type, px, py) => { w.webContents.sendInputEvent({ type, x: Math.round(px), y: Math.round(py), button: 'left', clickCount: 1 }); await wait(30); };
  const dragOn = async (w, r, x1, y1, x2, y2) => {
    await mouse(w, 'mouseDown', r.x + x1, r.y + y1);
    for (let i = 1; i <= 6; i++) await mouse(w, 'mouseMove', r.x + x1 + ((x2 - x1) * i) / 6, r.y + y1 + ((y2 - y1) * i) / 6);
    await mouse(w, 'mouseUp', r.x + x2, r.y + y2);
  };
  const key = async (w, keyCode, modifiers = []) => { w.webContents.sendInputEvent({ type: 'keyDown', keyCode, modifiers }); if (keyCode.length === 1 && !modifiers.length) w.webContents.sendInputEvent({ type: 'char', keyCode }); w.webContents.sendInputEvent({ type: 'keyUp', keyCode, modifiers }); await wait(60); };
  const files = () => (fs.existsSync(x.settings.folder) ? fs.readdirSync(x.settings.folder) : []);

  // the session editor, on a session file in the captures folder (a recorded one, or one made from pictures of a page)
  const editorChecks = async (sesFile, tag) => {
    const ct = require('./ctsess.cjs');
    const doc = ct.parse(fs.readFileSync(path.join(x.settings.folder, sesFile)));
    const recs = doc.steps.map((st) => st.rec), box0 = recs[0].box;
    x.showEditor(path.join(x.settings.folder, sesFile));
      const sed = await until(() => { const e = x.wins().editor; return e && e.isVisible() && e; });
    const upSes = await until(() => js(sed, `document.querySelectorAll('.sview .steprow').length`), 15000);
    check('session opens in the editor with its steps listed ('+tag+')', upSes === recs.length, `${upSes} rows`);
    await wait(800); await shot(sed, '17-session-editor');
    const cv = await js(sed, `(() => { const c = document.querySelector('.sstage canvas'); const b = c.getBoundingClientRect(); return { x: b.left, y: b.top, w: b.width, h: b.height, cw: c.width, ch: c.height }; })()`);
    check('screenshot is shown with its marks ('+tag+')', cv.w > 100 && cv.cw === recs[0].vw, `${Math.round(cv.w)}x${Math.round(cv.h)} of ${cv.cw}x${cv.ch}`);
    sed.focus();
    // change a step's text: double-click it, type, Return
    await js(sed, `document.querySelector('.sview .steprow').dispatchEvent(new MouseEvent('dblclick', { bubbles: true }))`);
    await wait(200);
    await js(sed, `(() => { const i = document.querySelector('.sview .steprow input'); i.value = 'Press the first button'; i.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true })); })()`);
    await wait(300);
    const edited = await js(sed, `document.querySelector('.sview .steprow .txt').textContent`);
    check('a step text can be edited in the list ('+tag+')', edited === 'Press the first button', edited);
    // move the first step's box on the picture with the mouse
    const z = cv.w / cv.cw, bx = cv.x + (box0.x + box0.w / 2) * z, by = cv.y + (box0.y + box0.h / 2) * z;
    await dragOn(sed, { x: 0, y: 0 }, bx, by, bx + 70, by + 50);
    await wait(300);
    await key(sed, 'S', ['control']);
    await wait(900);
    const after = ct.parse(fs.readFileSync(path.join(x.settings.folder, sesFile))).steps[0].rec;
    check('edited text and moved box are saved in the file ('+tag+')', after.stepText === 'Press the first button' && after.stepTextEdited === true && after.boxEdited === true && after.box.x > box0.x + 20, JSON.stringify({ t: after.stepText, e: after.boxEdited, x: [box0.x, after.box.x] }));
    await wait(300); await shot(sed, '18-session-edited');
    // Appearance: show the step text on the screenshots, then the library lists the session
    await js(sed, `[...document.querySelectorAll('.sview .tools .btn')].find((b) => b.textContent.includes('Appearance')).click()`); await wait(300);
    await js(sed, `[...document.querySelectorAll('.pop .prow')].find((r) => r.textContent.includes('Step text')).querySelector('.switch').click()`); await wait(300);
    await shot(sed, '19-session-appearance');
    await js(sed, `document.body.click()`);
    await js(sed, `document.querySelector('.topbar .btn').click()`); await wait(900);
    const badge = await js(sed, `[...document.querySelectorAll('.card .badge')].map((b) => b.textContent).join('|')`);
    check('library lists the session with its step count ('+tag+')', /\d+ steps/.test(badge), badge);
    await shot(sed, '20-library-with-session');
  };

  try {
    // the capture window
    const home = await until(() => { const h = x.wins().home; return h && h.isVisible() && h; });
    await wait(600); await shot(home, '01-home');
    const hubInfo = await js(home, `({ tabs: document.querySelectorAll('.rail .rtab').length, big: document.querySelector('.bigbtn b').textContent, chips: document.querySelectorAll('.chips kbd').length, card: !!document.querySelector('.fcard'), editorBtn: !!document.querySelector('.hub footer .btn.outline') })`);
    check('capture window has the Windows layout (tabs, card, round button)', hubInfo.tabs === 3 && hubInfo.big === 'Capture' && hubInfo.chips >= 2 && hubInfo.card && hubInfo.editorBtn, JSON.stringify(hubInfo));
    await js(home, `document.querySelectorAll('.rtab')[1].click()`); await wait(400); await shot(home, '02-home-video');
    await js(home, `document.querySelectorAll('.rtab')[2].click()`); await wait(400); await shot(home, '02b-home-session');
    const sesBtn = await until(() => js(home, `(() => { const t = document.querySelector('.bigbtn b').textContent + '/' + document.querySelectorAll('.fcol h3')[0].textContent; return t === 'Record/Session' ? t : null; })()`), 4000);
    check('Sessions tab shows Record', sesBtn === 'Record/Session', String(sesBtn));
    await js(home, `document.querySelectorAll('.rtab')[0].click()`);
    check('capture window opens', !!home);

    if (!process.env.XLCAP_SKIP_SCREEN) {          // these parts need the screen to be capturable
    // a picture, straight into the editor
    await x.capture('screen');
    const ed = await until(() => { const e = x.wins().editor; return e && e.isVisible() && e; });
    const picFile = files().find((f) => f.endsWith('.png'));
    check('full-screen picture saved', !!picFile, picFile);
    const hasPng = async () => (await clipboard.read()).some((i) => i.types.includes('image/png'));
    check('picture copied to the clipboard', await hasPng());
    await until(() => js(ed, `!!document.querySelector('.stage canvas') && document.querySelector('.stage canvas').width > 10`));
    ed.focus(); await wait(500);
    if (!(await js(ed, `!!document.querySelector('.stage canvas')`))) { await shot(ed, '03-editor-FAILED'); log.push('thumb: ' + (await js(ed, `(async () => { const src = document.querySelector('.thumb:not(.add) img').src; const out = [src]; try { const r = await fetch(src); out.push(r.status); } catch (e) { out.push('fetch failed ' + e); } try { const p = decodeURIComponent(src.split('/file/')[1]); const b = await window.xl.readFile(p); out.push('read ' + b.length); const l = await window.xl.loadProject(p); out.push('project ' + JSON.stringify(l && l.objects && l.objects.length)); } catch (e) { out.push('read failed ' + e); } return out.join(' | '); })()`))); }
    const r = await js(ed, `(() => { const b = document.querySelector('.stage canvas').getBoundingClientRect(); return { x: b.left, y: b.top, w: b.width, h: b.height }; })()`);
    check('editor shows the picture', r.w > 100, `${Math.round(r.w)}x${Math.round(r.h)}`);
    const px = () => js(ed, `(() => { const c = document.querySelector('.stage canvas'); const d = c.getContext('2d').getImageData(0,0,c.width,c.height).data; let n = 0; for (let i = 0; i < d.length; i += 4) if (d[i] > 200 && d[i+1] < 70 && d[i+2] < 70) n++; return n; })()`);
    const redBefore = await px();

    // marks: rectangle, arrow, steps, text, blur, highlight
    await key(ed, 'R'); await dragOn(ed, r, 40, 40, 260, 160);
    await key(ed, 'A'); await dragOn(ed, r, 420, 260, 300, 120);
    await key(ed, 'N'); await mouse(ed, 'mouseDown', r.x + 500, r.y + 80); await mouse(ed, 'mouseUp', r.x + 500, r.y + 80);
    await mouse(ed, 'mouseDown', r.x + 560, r.y + 80); await mouse(ed, 'mouseUp', r.x + 560, r.y + 80);
    await key(ed, 'T'); await mouse(ed, 'mouseDown', r.x + 60, r.y + 220); await mouse(ed, 'mouseUp', r.x + 60, r.y + 220); await wait(200);
    for (const ch of 'Click here') await key(ed, ch === ' ' ? 'Space' : ch);
    await key(ed, 'Escape');
    await key(ed, 'B'); await dragOn(ed, r, 300, 300, 480, 380);
    await key(ed, 'H'); await dragOn(ed, r, 60, 400, 300, 430);
    await wait(200); await shot(ed, '03-editor-marks');
    const redAfter = await px();
    check('marks are drawn in red', redAfter > redBefore + 500, `${redBefore} -> ${redAfter} red pixels`);
    const text = await js(ed, `document.title`);
    check('picture shows as edited', /edited/.test(text), text);

    // undo / redo
    const sum = () => js(ed, `(() => { const c = document.querySelector('.stage canvas'); const d = c.getContext('2d').getImageData(0,0,c.width,c.height).data; let n = 0; for (let i = 0; i < d.length; i += 52) n = (n + d[i] * (i % 7 + 1)) % 1000000007; return n; })()`);
    await key(ed, 'Escape'); const marked = await sum();
    await key(ed, 'Z', ['control']); await key(ed, 'Z', ['control']);
    const undone = await sum();
    await key(ed, 'Z', ['control', 'shift']); await key(ed, 'Z', ['control', 'shift']);
    const redone = await sum();
    check('undo and redo', redone === marked && undone !== marked, `${marked} / ${undone} / ${redone}`);

    // move the rectangle with the select tool
    await key(ed, 'V'); await dragOn(ed, r, 40, 100, 80, 130);
    await wait(150); await shot(ed, '04-editor-moved');

    // save, with the marks kept movable
    await key(ed, 'S', ['control']);
    const side = path.join(x.settings.folder, '.xl-capture', picFile + '.json');
    await until(() => fs.existsSync(side), 5000);
    check('saved with movable marks', fs.existsSync(side) && JSON.parse(fs.readFileSync(side, 'utf8')).objects.length >= 6, side);
    await clipboard.clear(); await key(ed, 'C', ['control']); await wait(400);
    check('Copy puts the marked picture on the clipboard', await hasPng());

    // crop
    await key(ed, 'C'); await dragOn(ed, r, 20, 20, 620, 460); await key(ed, 'Return'); await wait(300);
    const cw = await js(ed, `document.querySelector('.stage canvas').width`);
    check('crop', cw > 50 && cw < 3800, `width now ${cw}`);
    await shot(ed, '05-editor-cropped');
    await key(ed, 'Z', ['control']); await wait(200);

    // reopen: the marks are still there and movable
    ed.destroy(); await until(() => !x.wins().editor);
    x.showEditor(path.join(x.settings.folder, picFile));
    const ed2 = await until(() => { const e = x.wins().editor; return e && e.isVisible() && e; });
    await until(() => js(ed2, `!!document.querySelector('.stage canvas')`));
    ed2.focus(); await wait(500);
    const r2 = await js(ed2, `(() => { const b = document.querySelector('.stage canvas').getBoundingClientRect(); return { x: b.left, y: b.top }; })()`);
    await key(ed2, 'V'); await mouse(ed2, 'mouseDown', r2.x + 500, r2.y + 80); await mouse(ed2, 'mouseUp', r2.x + 500, r2.y + 80); await wait(150);
    const selected = await js(ed2, `document.querySelector('.props').textContent`);
    check('reopened picture: a mark can be chosen again', /Delete/.test(selected), selected.slice(0, 80));
    await shot(ed2, '06-reopened');

    // library
    await js(ed2, `document.querySelector('.topbar .btn').click()`); await wait(800);
    const cards = await js(ed2, `document.querySelectorAll('.card').length`);
    check('library lists the captures', cards >= 1, `${cards} card(s)`);
    await shot(ed2, '07-library');

    // a video of an area
    x.startRecording();
    const overlays = await until(() => { const o = x.wins().overlays; return o.length && o.every((w) => !w.isDestroyed() && w.isVisible()) && o; });
    check('area chooser covers every screen', !!overlays && overlays.length === screen.getAllDisplays().length, `${overlays ? overlays.length : 0} overlay(s)`);
    if (overlays) {
      await mouse(overlays[0], 'mouseDown', 200, 200); await mouse(overlays[0], 'mouseMove', 400, 300); await mouse(overlays[0], 'mouseMove', 840, 560);
      await shot(overlays[0], '08-overlay'); await mouse(overlays[0], 'mouseUp', 840, 560);
    }
    const panel = await until(() => { const p = x.wins().panel; return p && p.isVisible() && p; });
    check('recording panel opens', !!panel);
    check('frame around the area', !!x.wins().frame);
    await wait(3500);
    if (panel) { await shot(panel, '09-panel'); const t = await js(panel, `document.querySelector('.t').textContent`); check('panel counts the time', t !== '0:00', t); }
    if (panel) { await js(panel, `document.querySelector('.pbtn[title="Pause"]').click()`); await wait(1200); await shot(panel, '10-panel-paused'); await js(panel, `document.querySelector('.pbtn[title="Resume"]').click()`); await wait(800); }
    const before = new Set(files());
    x.stopRecording();
    const vid = await until(() => files().find((f) => /^Recording .*\.(mp4|webm)$/.test(f) && !before.has(f)), 20000);
    check('recording saved', !!vid, vid ? `${vid} (${fs.statSync(path.join(x.settings.folder, vid)).size} bytes)` : 'none');
    const ed3 = x.wins().editor;
    const dur = await until(() => js(ed3, `(() => { const v = document.querySelector('.player video'); return v && v.videoWidth ? [v.videoWidth, v.videoHeight, document.querySelector('.player .time').textContent] : null; })()`), 15000);
    check('recording opens in the editor and plays', !!dur, dur ? dur.join(' ') : '');
    await wait(500); await shot(ed3, '11-video');

    // keep a part
    if (dur) {
      await js(ed3, `document.querySelector('.player video').currentTime = 0.8`); await wait(400); ed3.focus(); await key(ed3, 'I');
      await js(ed3, `document.querySelector('.player video').currentTime = 2.4`); await wait(400); await key(ed3, 'O');
      await shot(ed3, '12-video-markers');
      const before2 = new Set(files());
      await js(ed3, `[...document.querySelectorAll('.controls .btn')].find((b) => b.textContent.includes('Keep only')).click()`);
      await wait(700); await shot(ed3, '13-video-busy');
      const out = await until(() => files().find((f) => /\(edited\)\.(mp4|webm)$/.test(f) && !before2.has(f)), 20000);
      check('kept part saved as a new video', !!out, out ?? '');
      const dur2 = await until(() => js(ed3, `(() => { const v = document.querySelector('.player video'); const t = document.querySelector('.player .time'); return v && v.videoWidth && t && !t.textContent.endsWith('0:00.0') ? t.textContent : null; })()`), 15000);
      check('the new video is about 1.6 s long', !!dur2 && /0:01\.[4-9]|0:02\.0/.test(dur2), dur2 ?? '');
      await wait(400); await shot(ed3, '14-video-kept');
    }

    // whole-screen video with a countdown
    x.settings.videoDelay = 2;
    x.startRecording();
    const ov = await until(() => { const o = x.wins().overlays; return o.length && o.every((w) => !w.isDestroyed() && w.isVisible()) && o; });
    if (ov) { await mouse(ov[0], 'mouseDown', 300, 300); await mouse(ov[0], 'mouseUp', 300, 300); }
    await wait(900);
    const { BrowserWindow } = require('electron');
    const cd = BrowserWindow.getAllWindows().find((w) => w.webContents.getURL().includes('#countdown'));
    check('countdown shows before the recording', !!cd);
    if (cd) await shot(cd, '15-countdown');
    const p2 = await until(() => x.wins().panel, 8000);
    check('whole-screen recording starts after the countdown', !!p2);
    await wait(1500);
    if (p2) { await js(p2, `document.querySelector('.pbtn[title^="Cancel"]').click()`); }
    await until(() => !x.wins().panel, 5000);
    check('Cancel throws the recording away', !files().some((f) => /^Recording/.test(f) && !before.has(f) && f !== vid && !/edited/.test(f)));

    }

    // ---- the session editor on a session made from pictures of a page (works even when the screen cannot be recorded)
    {
      const ct = require('./ctsess.cjs');
      const { BrowserWindow, nativeImage } = require('electron');
      const pic = async (bg, label) => {
        const w = new BrowserWindow({ show: false, useContentSize: true, width: 1200, height: 750 });
        await w.loadURL('data:text/html;charset=utf-8,' + encodeURIComponent('<body style="margin:0;background:' + bg + ';font:28px sans-serif"><h1 style="margin:40px">' + label + '</h1><button style="position:absolute;left:100px;top:200px;width:300px;height:90px;font-size:28px">Save</button><button style="position:absolute;left:500px;top:200px;width:300px;height:90px;font-size:28px">Cancel</button></body>'));
        await wait(400);
        const png = (await w.webContents.capturePage()).toPNG(); w.destroy(); return png;
      };
      const p1 = await pic('#eef', 'First screen'), p2 = await pic('#fed', 'Second screen');
      const size = nativeImage.createFromBuffer(p1).getSize();
      const docId = '20260101120000';
      const rec = (n, o) => ct.newRecord({ kind: 'click', ts: 1767268800000 + n * 1000, vw: size.width, vh: size.height, role: 'Button', ...o });
      const steps = [
        { rec: rec(1, { breakBefore: true, x: 250, y: 245, box: { x: 100, y: 200, w: 300, h: 90 }, label: 'Save', url: 'app://Test/First' }), frame: p1 },
        { rec: rec(2, { x: 650, y: 245, box: { x: 500, y: 200, w: 300, h: 90 }, label: 'Cancel', url: 'app://Test/First' }), frame: p1 },
        { rec: rec(3, { breakBefore: true, x: 250, y: 245, box: { x: 100, y: 200, w: 300, h: 90 }, label: 'Save', url: 'app://Test/Second' }), frame: p2 },
        { rec: rec(4, { kind: 'scroll', scrollDirection: 'down', x: 600, y: 400, box: { x: 586, y: 386, w: 28, h: 28 }, label: 'Scroll down', role: 'scrollbar', url: 'app://Test/Second' }), frame: p2 },
      ];
      const synth = { id: docId, name: 'Synthetic session', startedAt: 1767268800000, style: { ...ct.DEFAULT_STYLE }, procedure: null, steps };
      const file = 'Synthetic session (' + docId + ').clicktrail';
      fs.mkdirSync(x.settings.folder, { recursive: true });
      ct.save(path.join(x.settings.folder, file), synth);
      const back = ct.parse(fs.readFileSync(path.join(x.settings.folder, file)));
      check('a session file written here reads back with its pictures', back.steps.length === 4 && back.steps[0].frame.equals(p1) && back.steps[2].rec.breakBefore === true && back.steps[0].rec.label === 'Save');
      await editorChecks(file, 'synthetic');
    }

    // ---- a session: real mouse clicks, a scroll and typing in a window of our own, recorded through the global listener
    if (process.platform === 'win32') {
      const ct = require('./ctsess.cjs');
      const { BrowserWindow } = require('electron');
      process.env.XLCAP_FAKE_AX = '1';
      x.settings.sesTarget = 'all'; x.settings.sesDelay = 0; x.settings.sesTyping = true; x.settings.sesScroll = true; x.settings.sesOpenIn = 'editor';
      const html = '<body style="margin:0;font:16px sans-serif;background:#eef"><h2 style="margin:20px">Session test page</h2>'
        + '<button id=a style="position:absolute;left:40px;top:90px;width:200px;height:60px;font-size:18px" onclick="document.body.style.background=\'#fdd\'">Button A</button>'
        + '<input id=i style="position:absolute;left:40px;top:180px;width:300px;height:40px;font-size:18px">'
        + '<button id=b style="position:absolute;left:300px;top:90px;width:200px;height:60px;font-size:18px" onclick="document.body.style.background=\'#dfd\'">Button B</button>'
        + '<button id=c style="position:absolute;left:300px;top:260px;width:200px;height:60px;font-size:18px">Button C</button></body>';
      const tw = new BrowserWindow({ x: 160, y: 120, width: 640, height: 440, show: true, title: 'session test', webPreferences: { sandbox: true } });
      await tw.loadURL('data:text/html;charset=utf-8,' + encodeURIComponent(html));
      tw.setAlwaysOnTop(true, 'screen-saver'); await wait(500);
      const at = async (id) => {
        const r = await tw.webContents.executeJavaScript(`(() => { const b = document.getElementById('${id}').getBoundingClientRect(); return { x: b.left + b.width / 2, y: b.top + b.height / 2 }; })()`);
        const c = tw.getContentBounds();
        const p = screen.dipToScreenPoint({ x: Math.round(c.x + r.x), y: Math.round(c.y + r.y) });
        return { x: p.x, y: p.y };
      };
      const A = await at('a'), I = await at('i'), B = await at('b'), C = await at('c');
      const script = path.join(x.TEST, 'mouse.ps1'), plan = path.join(x.TEST, 'mouse.json');
      fs.writeFileSync(script, [
        "$ErrorActionPreference = 'Stop'",
        "Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public class M { [DllImport(\"user32.dll\")] public static extern bool SetProcessDPIAware(); [DllImport(\"user32.dll\")] public static extern bool SetCursorPos(int x, int y); [DllImport(\"user32.dll\")] public static extern void mouse_event(int f, int dx, int dy, int d, int e); [DllImport(\"user32.dll\")] public static extern void keybd_event(byte vk, byte sc, int f, int e); }'",
        '[M]::SetProcessDPIAware() | Out-Null',
        '$acts = Get-Content -Raw $args[0] | ConvertFrom-Json',
        'foreach ($a in $acts) {',
        "  if ($a.a -eq 'click') { [M]::SetCursorPos($a.x, $a.y) | Out-Null; Start-Sleep -Milliseconds 150; [M]::mouse_event(2, 0, 0, 0, 0); Start-Sleep -Milliseconds 70; [M]::mouse_event(4, 0, 0, 0, 0) }",
        "  elseif ($a.a -eq 'wheel') { [M]::SetCursorPos($a.x, $a.y) | Out-Null; Start-Sleep -Milliseconds 150; [M]::mouse_event(2048, 0, 0, $a.d, 0) }",
        "  elseif ($a.a -eq 'key') { [M]::keybd_event($a.vk, 0, 0, 0); Start-Sleep -Milliseconds 50; [M]::keybd_event($a.vk, 0, 2, 0) }",
        "  elseif ($a.a -eq 'wait') { Start-Sleep -Milliseconds $a.ms }",
        '}',
      ].join('\n'));
      const mid = { x: Math.round((A.x + C.x) / 2), y: Math.round((A.y + C.y) / 2) };
      fs.writeFileSync(plan, JSON.stringify([
        { a: 'click', ...A }, { a: 'wait', ms: 1100 },
        { a: 'click', ...I }, { a: 'wait', ms: 500 }, { a: 'key', vk: 72 }, { a: 'key', vk: 73 }, { a: 'wait', ms: 900 },
        { a: 'click', ...B }, { a: 'wait', ms: 1100 },
        { a: 'wheel', ...mid, d: -120 }, { a: 'wait', ms: 1400 },
        { a: 'click', ...C }, { a: 'wait', ms: 1100 },
      ]));
      const beforeSes = new Set(files());
      await x.startSession();
      const sp = await until(() => BrowserWindow.getAllWindows().find((w) => w.webContents.getURL().includes('#panel:session') && w.isVisible()), 20000);
      check('session panel opens', !!sp);
      if (sp) await shot(sp, '16-session-panel');
      if (process.env.XLCAP_SYNTH_EVENTS) {
        // the PC's screen cannot be driven (locked): feed the recorder the events the global listener would deliver
        const { uIOhook } = require('uiohook-napi');
        const down = async (p) => { uIOhook.emit('mousedown', { button: 1, x: p.x, y: p.y, clicks: 1 }); await wait(1100); };
        await down(A); await down(I);
        uIOhook.emit('keydown', { keycode: 35, ctrlKey: false, altKey: false, metaKey: false, shiftKey: false }); await wait(300);
        uIOhook.emit('keydown', { keycode: 23, ctrlKey: false, altKey: false, metaKey: false, shiftKey: false }); await wait(900);
        await down(B);
        uIOhook.emit('wheel', { x: mid.x, y: mid.y, rotation: 100, direction: 3, amount: 3 }); await wait(1500);
        await down(C);
      } else await new Promise((resolve) => require('node:child_process').execFile('powershell.exe', ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', script, plan], { timeout: 60000 }, (err, so, se) => { if (err) log.push('mouse script: ' + String(err).slice(0, 300) + ' ' + se); resolve(); }));
      const live = sp ? await js(sp, `document.querySelector('.panel .t').textContent`) : '';
      check('panel counts the steps', /\d+ steps?/.test(live) && !/ 0 steps/.test(live), live);
      tw.destroy();
      await x.sess.stop();
      const sesFile = await until(() => files().find((f) => /\.clicktrail$/.test(f) && !beforeSes.has(f)), 15000);
      check('session saved as a .clicktrail file', !!sesFile, sesFile ?? '');
      if (sesFile) {
        const doc = ct.parse(fs.readFileSync(path.join(x.settings.folder, sesFile)));
        const recs = doc.steps.map((s) => s.rec);
        const kinds = recs.map((r) => r.kind + (r.typed ? '+typed' : '')).join(',');
        check('the clicks became steps (3 buttons, a field, a scroll)', recs.filter((r) => r.kind === 'click').length === 4 && recs.some((r) => r.kind === 'scroll'), kinds);
        check('each step has a numbered record, a box and a label', recs.every((r) => r.box && r.box.w > 4 && r.seq > 0) && recs.filter((r) => r.kind === 'click').every((r) => r.label === 'Test control'), JSON.stringify(recs[0].box));
        check('first screenshot is a PNG of the whole screen', !!doc.steps[0].frame && doc.steps[0].frame.subarray(1, 4).toString() === 'PNG' && recs[0].vw > 500, `${recs[0].vw}x${recs[0].vh}`);
        const screens = recs.filter((r) => r.breakBefore).length;
        check('a changed page starts a new screen', screens >= 2, `${screens} screens`);
        const typedStep = doc.steps.find((s) => s.rec.typed);
        check('typing marks the step and keeps an after screenshot', !!typedStep && !!typedStep.afterFrame, typedStep ? `after ${typedStep.afterFrame ? typedStep.afterFrame.length : 0} bytes` : 'none');
        const box0 = recs[0].box;

        // the shared (encrypted) copy opens again, and a changed one is refused
        const tmp = path.join(x.TEST, 'shared.xlsession');
        ct.save(tmp, doc, true);
        const back = ct.parse(fs.readFileSync(tmp));
        const bad = Buffer.from(fs.readFileSync(tmp)); bad[bad.length - 40] ^= 1;
        let refused = false; try { ct.parse(bad); } catch { refused = true; }
        check('shared copy round-trips and tampering is refused', back.steps.length === doc.steps.length && refused);
        check('thumbnail for the library', (x.sess.thumb(path.join(x.settings.folder, sesFile)) || []).length > 200);

        await editorChecks(sesFile, 'recorded');
      }
    }
  } catch (e) {
    check('no errors', false, e.stack);
  }
  fs.writeFileSync(path.join(x.TEST, 'check.log'), log.join('\n') + '\n' + (log.some((l) => l.startsWith('FAIL')) ? 'SOME FAILED' : 'ALL PASSED') + '\n');
  app.exit(0);
};
