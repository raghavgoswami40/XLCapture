// The scripted check: XLCAP_TEST=1 electron .   Runs capture, mark-up, save, reopen, library, record and trim with
// real mouse and key events, photographs each window into <tmp>/xl-capture-test/shots, writes check.log, and quits.
// It never runs in the shipped app (the Mac package leaves this file out).
const { app, clipboard, ipcMain, screen } = require('electron');
const fs = require('node:fs');
const path = require('node:path');

module.exports = async function devtest(x) {
  const shots = path.join(x.TEST, 'shots'), log = [];
  fs.rmSync(x.TEST + '/captures', { recursive: true, force: true });
  fs.mkdirSync(shots, { recursive: true }); try { fs.rmSync(path.join(x.TEST, 'check.partial.log'), { force: true }); } catch {}
  x.settings.mic = false; x.settings.delay = 0; x.settings.videoDelay = 0;
  const wait = (ms) => new Promise((r) => setTimeout(r, ms));
  const until = async (fn, ms = 15000) => { const t = Date.now(); while (Date.now() - t < ms) { const v = await fn(); if (v) return v; await wait(100); } return null; };
  const check = (name, ok, detail = '') => { const line = `${ok ? 'PASS' : 'FAIL'}  ${name}${detail ? ': ' + detail : ''}`; log.push(line); try { fs.appendFileSync(path.join(x.TEST, 'check.partial.log'), line.slice(0, 300) + String.fromCharCode(10)); } catch {} };
  const shot = async (w, name) => { if (w && !w.isDestroyed()) fs.writeFileSync(path.join(shots, name + '.png'), (await w.webContents.capturePage()).toPNG()); };
  const js = (w, code) => w.webContents.executeJavaScript(`(async () => { try { return await (${code}); } catch (e) { return { __error: String(e && e.stack || e) }; } })()`).catch((e) => { throw new Error(String(e.message) + ' IN: ' + code.slice(0, 160)); }).then((v) => { if (v && v.__error) throw new Error(`${v.__error}
  in: ${code.slice(0, 120)}`); return v; });
  app.on('web-contents-created', (_e, wc) => wc.on('console-message', (ev) => { if (ev.level === 'error' || ev.level === 3) log.push(`console: ${ev.message}`); }));
  const mouse = async (w, type, px, py) => { w.webContents.sendInputEvent({ type, x: Math.round(px), y: Math.round(py), button: 'left', clickCount: 1 }); await wait(30); };
  const dragOn = async (w, r, x1, y1, x2, y2) => {
    await mouse(w, 'mouseDown', r.x + x1, r.y + y1);
    for (let i = 1; i <= 6; i++) await mouse(w, 'mouseMove', r.x + x1 + ((x2 - x1) * i) / 6, r.y + y1 + ((y2 - y1) * i) / 6);
    await mouse(w, 'mouseUp', r.x + x2, r.y + y2);
  };
  const key = async (w, keyCode, modifiers = []) => { w.webContents.sendInputEvent({ type: 'keyDown', keyCode, modifiers }); if (keyCode.length === 1 && !modifiers.length) w.webContents.sendInputEvent({ type: 'char', keyCode }); w.webContents.sendInputEvent({ type: 'keyUp', keyCode, modifiers }); await wait(60); };
  let pptWithout = 0;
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
    await js(home, `document.querySelectorAll('.rtab')[1].click()`); await wait(1500); await shot(home, '02-home-video');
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
    const dur = await until(() => js(ed3, `(() => { const c = document.querySelector('.player .vcanvas'); const t = document.querySelector('.player .time'); return c && c.width > 10 && t && !t.textContent.endsWith('/ 0:00.0') ? [c.width, c.height, t.textContent] : null; })()`), 15000);
    check('recording opens in the editor and plays', !!dur, dur ? dur.join(' ') : '');
    await wait(500); await shot(ed3, '11-video');
    // the pointer's path and the copy without the pointer were kept beside it
    const curFile = path.join(x.settings.folder, vid + '.cursor'), cleanFile = path.join(x.settings.folder, '.xl-capture', vid.replace(/\.[^.]+$/, '') + '.clean' + path.extname(vid));
    await until(() => fs.existsSync(cleanFile), 5000);
    const curText = fs.existsSync(curFile) ? fs.readFileSync(curFile, 'utf8') : '';
    check('the pointer path is saved beside the recording', /^#fx /.test(curText) && curText.split('\n').length > 20, `${curText.split('\n').length} lines; ${curText.split('\n')[0]}`);
    check('a copy without the pointer is kept in the hidden folder', fs.existsSync(cleanFile) && fs.statSync(cleanFile).size > 1000, fs.existsSync(cleanFile) ? fs.statSync(cleanFile).size + ' bytes' : 'missing');
    log.push('pointer hidden by the system: ' + /ptr=1/.test(curText));
    check('the editor offers the cursor controls for it', await js(ed3, `!document.querySelector('.player .vbar .btn[title^="Change the pointer"]').hidden`));

    // keep a part
    if (dur) {
      const tlAt = async (sec) => { const r = await js(ed3, `(() => { const b = document.querySelector('.player .vtl').getBoundingClientRect(); const m = /\\/ (\\d+):([\\d.]+)/.exec(document.querySelector('.player .time').textContent); return { l: b.left, w: b.width, y: b.top + 12, tot: Number(m[1]) * 60 + Number(m[2]) }; })()`); await mouse(ed3, 'mouseDown', r.l + (sec / r.tot) * r.w, r.y); await mouse(ed3, 'mouseUp', r.l + (sec / r.tot) * r.w, r.y); await wait(300); };
      ed3.focus(); await tlAt(0.8); await key(ed3, 'I'); await tlAt(2.4); await key(ed3, 'O');
      await shot(ed3, '12-video-markers');
      const before2 = new Set(files());
      await js(ed3, `[...document.querySelectorAll('.controls .btn')].find((b) => b.textContent.includes('Keep only')).click()`);
      await wait(300);
      await js(ed3, `[...document.querySelectorAll('.controls .btn')].find((b) => b.textContent.includes('Export video')).click()`);
      await wait(700); await shot(ed3, '13-video-busy');
      const out = await until(() => files().find((f) => /\(edited\)\.(mp4|webm)$/.test(f) && !before2.has(f)), 20000);
      check('kept part saved as a new video', !!out, out ?? '');
      const dur2 = await until(() => js(ed3, `(() => { const t = document.querySelector('.player .time'); const c = document.querySelector('.player .vcanvas'); return c && c.width > 10 && t && !t.textContent.endsWith('/ 0:00.0') && !document.querySelector('.player .busy') ? t.textContent : null; })()`), 15000);
      check('the new video is about 1.6 s long', !!dur2 && /\/ 0:01\.[4-9]|\/ 0:02\.0/.test(dur2), dur2 ?? '');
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
    check('Cancel throws the recording away', !files().some((f) => /^Recording.*[.](mp4|webm)$/.test(f) && !before.has(f) && f !== vid && !/edited/.test(f)));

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

      // ---- shapes drawn on a screenshot, and copied steps (the session saved after each, then read back)
      {
        const sfile = path.join(x.settings.folder, file);
        x.showEditor(sfile);
        const sed2 = await until(() => { const e = x.wins().editor; return e && e.isVisible() && e; });
        await until(() => js(sed2, `document.querySelectorAll('.sview .steprow').length`), 15000);
        await wait(600); sed2.focus();
        const read = () => ct.parse(fs.readFileSync(sfile));
        const canvasBox = () => js(sed2, `(() => { const c = document.querySelector('.sstage canvas'); const b = c.getBoundingClientRect(); return { x: b.left, y: b.top, w: b.width, h: b.height, cw: c.width, ch: c.height }; })()`);
        const menuItem = async (btn, label) => {
          await js(sed2, `[...document.querySelectorAll('.sview .tools .btn, .sview .sactions .btn')].find((b) => b.textContent.includes('${btn}')).click()`); await wait(250);
          await js(sed2, `[...document.querySelectorAll('.menu .item')].find((b) => b.textContent.includes('${label}')).click()`); await wait(250);
        };
        await js(sed2, `document.querySelector('.sview .steprow').click()`); await wait(200);
        let cvb = await canvasBox(), zk = cvb.w / cvb.cw;
        const at = (px, py) => [cvb.x + px * zk, cvb.y + py * zk];
        // a rectangle, drawn with the mouse
        await menuItem('Shapes', 'Draw a rectangle');
        { const [a, b] = at(150, 400), [c, d] = at(420, 520); await dragOn(sed2, { x: 0, y: 0 }, a, b, c, d); }
        await wait(300); await key(sed2, 'S', ['control']); await wait(900);
        let st0 = read().steps[0].rec;
        check('a rectangle drawn on the screenshot is saved with the step', Array.isArray(st0.shapes) && st0.shapes.length === 1 && st0.shapes[0].kind === 'rect' && Math.abs(st0.shapes[0].x2 - st0.shapes[0].x1 - 270) < 8, JSON.stringify(st0.shapes));
        // an arrow, then an ellipse; dragging the rectangle's edge moves it; Delete takes the chosen shape away
        await menuItem('Shapes', 'Draw an arrow'); { const [a, b] = at(600, 450), [c, d] = at(800, 550); await dragOn(sed2, { x: 0, y: 0 }, a, b, c, d); }
        await wait(200);
        const rectBefore = read().steps[0].rec.shapes[0];
        { const [a, b] = at(285, 400), [c, d] = at(335, 440); await dragOn(sed2, { x: 0, y: 0 }, a, b, c, d); }      // the rectangle's top edge
        await wait(200); await key(sed2, 'S', ['control']); await wait(900);
        st0 = read().steps[0].rec;
        check('an arrow was added, and dragging the rectangle moved it', st0.shapes.length === 2 && st0.shapes[1].kind === 'arrow' && st0.shapes[0].x1 > rectBefore.x1 + 20, JSON.stringify(st0.shapes.map((q) => [q.kind, Math.round(q.x1), Math.round(q.y1)])));
        await key(sed2, 'Delete'); await wait(250); await key(sed2, 'S', ['control']); await wait(900);
        st0 = read().steps[0].rec;
        check('Delete takes the chosen shape away', st0.shapes.length === 1 && st0.shapes[0].kind === 'arrow', JSON.stringify((st0.shapes || []).map((q) => q.kind)));
        await key(sed2, 'Z', ['control']); await wait(250); await key(sed2, 'S', ['control']); await wait(900);
        check('undo brings the shape back', read().steps[0].rec.shapes.length === 2);
        await shot(sed2, '21-session-shapes');
        // copy the first step (with its shapes) and paste it on the second screen
        await js(sed2, `document.querySelector('.sview .steprow').click()`); await wait(200);
        await key(sed2, 'C', ['control']); await wait(250);
        await js(sed2, `[...document.querySelectorAll('.sview .steprow')][2].click()`); await wait(250);
        await key(sed2, 'V', ['control']); await wait(500); await key(sed2, 'S', ['control']); await wait(900);
        let all = read().steps;
        const pasted = all.find((q) => q.rec.decor === true && Array.isArray(q.rec.shapes));
        check('copied steps are pasted on another screen, with their shapes', all.length === 5 && !!pasted && pasted.rec.shapes.length === 2 && pasted.rec.breakBefore !== true && !pasted.frame, `${all.length} steps`);
        await key(sed2, 'D', ['control']); await wait(500); await key(sed2, 'S', ['control']); await wait(900);
        check('Duplicate makes another copy of the chosen step on the same screen', read().steps.length === 6);
      }
    }

    // ---- tasks, several screens at once, PowerPoint and PDF, the library's Select, and light / dark
    {
      const ct = require('./ctsess.cjs');
      const { BrowserWindow, nativeImage, dialog } = require('electron');
      const JSZip = require('jszip');
      const pic = async (bg, label) => {
        const w = new BrowserWindow({ show: false, useContentSize: true, width: 1200, height: 750 });
        await w.loadURL('data:text/html;charset=utf-8,' + encodeURIComponent('<body style="margin:0;background:' + bg + ';font:28px sans-serif"><h1 style="margin:40px">' + label + '</h1><button style="position:absolute;left:100px;top:200px;width:300px;height:90px;font-size:28px">Save</button></body>'));
        await wait(300);
        const png = (await w.webContents.capturePage()).toPNG(); w.destroy(); return png;
      };
      const frames = [await pic('#eef', 'Screen one'), await pic('#fed', 'Screen two'), await pic('#efe', 'Screen three'), await pic('#ffe', 'Screen four'), await pic('#eff', 'Screen five')];
      const size = nativeImage.createFromBuffer(frames[0]).getSize();
      const rec = (n, o) => ct.newRecord({ kind: 'click', ts: 1767268800000 + n * 1000, vw: size.width, vh: size.height, role: 'Button', x: 250, y: 245, box: { x: 100, y: 200, w: 300, h: 90 }, label: 'Save', url: 'app://Test/' + n, ...o });
      const steps = [
        { rec: rec(1, { breakBefore: true }), frame: frames[0] }, { rec: rec(2, { label: 'Second step' }) },
        { rec: rec(3, { breakBefore: true }), frame: frames[1] }, { rec: rec(4, { breakBefore: true }), frame: frames[2] },
        { rec: rec(5, { breakBefore: true }), frame: frames[3] }, { rec: rec(6, { breakBefore: true }), frame: frames[4] },
      ];
      const file = 'Task session (20260102120000).clicktrail';
      ct.save(path.join(x.settings.folder, file), { id: '20260102120000', name: 'Month end close', startedAt: 1767268800000, style: { ...ct.DEFAULT_STYLE }, procedure: null, steps });
      x.showEditor(path.join(x.settings.folder, file));
      const sed = await until(() => { const e = x.wins().editor; return e && e.isVisible() && e; });
      await until(() => js(sed, `document.querySelectorAll('.sview .screenrow').length === 5`), 15000);
      sed.focus(); await wait(500);
      const q = (code) => js(sed, code);
      const rowsInfo = () => q(`[...document.querySelectorAll('.sview .steps .row')].map((r) => (r.classList.contains('taskrow') ? 'T:' + r.querySelector('b').textContent + '|' + r.querySelector('.sub').textContent : r.classList.contains('screenrow') ? 'S:' + r.querySelector('b').textContent : 'p:' + r.querySelector('.txt').textContent))`);
      const clickRow = (idx, mods = {}) => q(`document.querySelectorAll('.sview .steps .row')[${idx}].dispatchEvent(new MouseEvent('click', { bubbles: true, ctrlKey: ${!!mods.ctrl}, shiftKey: ${!!mods.shift} }))`);
      const screenRow = (n) => q(`[...document.querySelectorAll('.sview .steps .row')].findIndex((r) => r.classList.contains('screenrow') && r.querySelector('b').textContent === 'Screen ${n}')`);
      const selectedCount = () => q(`document.querySelectorAll('.sview .steps .row[aria-selected="true"]').length`);
      const menuItem = async (btnText, itemText) => {
        await q(`[...document.querySelectorAll('.sview .btn')].find((b) => b.textContent.trim().startsWith(${JSON.stringify(btnText)})).click()`); await wait(150);
        await q(`[...document.querySelectorAll('.menu .item')].find((b) => b.textContent.startsWith(${JSON.stringify(itemText)})).click()`); await wait(250);
      };
      const setField = (label, value) => q(`(() => { const i = document.querySelector('.dform [aria-label=${JSON.stringify(label)}]'); i.value = ${JSON.stringify(String(value))}; })()`);

      // group screens 1-2 into a task, 3-4 into another
      await clickRow(await screenRow(1)); await menuItem('Task', 'Group screens into a task');
      await setField('Task name', 'Sign in'); await setField('From screen', 1); await setField('To screen', 2);
      await q(`document.querySelector('.dcard .btn.primary').click()`); await wait(300);
      await menuItem('Task', 'Group screens into a task');
      await setField('Task name', 'Reports'); await setField('From screen', 3); await setField('To screen', 4);
      await q(`document.querySelector('.dcard .btn.primary').click()`); await wait(300);
      let rows = await rowsInfo();
      check('screens can be grouped into tasks, each with a heading', rows.includes('T:Sign in|2 screens  ·  3 steps') && rows.includes('T:Reports|2 screens  ·  2 steps'), rows.filter((r) => r.startsWith('T:')).join(' ; '));
      await shot(sed, 'm-30-tasks');

      // pick several screens (click, Shift+click) and a separate one (Ctrl+click)
      await clickRow(await screenRow(3)); await clickRow(await screenRow(4), { shift: true });
      const shiftCount = await selectedCount();
      await clickRow(await screenRow(1), { ctrl: true });
      const ctrlCount = await selectedCount();
      check('several rows can be picked with Shift and Ctrl', shiftCount >= 2 && ctrlCount === shiftCount + 1, `${shiftCount} then ${ctrlCount}`);
      await shot(sed, 'm-31-multi-select');

      // drag screen 5 onto the "Sign in" heading: it joins that task, at its start
      const drag = (fromIdx, toIdx, upper) => q(`(() => {
        const rs = document.querySelectorAll('.sview .steps .row'), a = rs[${fromIdx}], b = rs[${toIdx}], dt = new DataTransfer();
        a.dispatchEvent(new DragEvent('dragstart', { bubbles: true, dataTransfer: dt }));
        const r = b.getBoundingClientRect(), y = r.top + r.height * ${upper ? 0.2 : 0.8};
        b.dispatchEvent(new DragEvent('dragover', { bubbles: true, cancelable: true, clientY: y, dataTransfer: dt }));
        const line = document.querySelectorAll('.dropabove, .dropbelow').length;
        b.dispatchEvent(new DragEvent('drop', { bubbles: true, cancelable: true, clientY: y, dataTransfer: dt }));
        a.dispatchEvent(new DragEvent('dragend', { bubbles: true, dataTransfer: dt }));
        return line;
      })()`);
      await clickRow(await screenRow(5));
      const headIdx = (await rowsInfo()).findIndex((r) => r.startsWith('T:Sign in'));
      const lineShown = await drag(await screenRow(5), headIdx, true); await wait(400);
      rows = await rowsInfo();
      const tasksNow = rows.filter((r) => r.startsWith('T:'));
      check('dragging a screen onto a task moves it into the task', lineShown === 1 && tasksNow[0] === 'T:Sign in|3 screens  ·  4 steps', `${lineShown} line; ${tasksNow.join(' ; ')}`);
      check('the moved screen comes first in its task', rows[1] === 'S:Screen 1' && rows.indexOf('S:Screen 4') > rows.indexOf('T:Reports|2 screens  ·  2 steps'), rows.filter((r) => !r.startsWith('p:')).join(' '));
      await shot(sed, 'm-32-after-drag');
      // out of any task: drag screen 1 below the last row
      const last = (await rowsInfo()).length - 1;
      await clickRow(await screenRow(1));
      await drag(await screenRow(1), last, false); await wait(300);
      rows = await rowsInfo();
      check('a screen dragged to the end leaves in the task it lands in', rows.filter((r) => r.startsWith('T:')).length === 2, rows.filter((r) => r.startsWith('T:')).join(' ; '));
      await q(`document.querySelectorAll('.sview .tools .btn.icon')[0].click()`); await wait(200); await q(`document.querySelectorAll('.sview .tools .btn.icon')[0].click()`); await wait(200);   // undo twice

      // delete several screens at once, then undo
      rows = await rowsInfo(); const before = rows.filter((r) => r.startsWith('S:')).length;
      await clickRow(await screenRow(2)); await clickRow(await screenRow(3), { ctrl: true });
      await key(sed, 'Delete'); await wait(400);
      const after = (await rowsInfo()).filter((r) => r.startsWith('S:')).length;
      check('several screens are deleted together with Delete', after === before - 2, `${before} -> ${after}`);
      await key(sed, 'Z', ['control']); await wait(300);
      check('Undo brings the deleted screens back', (await rowsInfo()).filter((r) => r.startsWith('S:')).length === before);
      // deleting a screen's first step must not lose its picture
      await clickRow(await screenRow(1)); await q(`document.querySelectorAll('.sview .steps .steprow')[0].dispatchEvent(new MouseEvent('click', { bubbles: true }))`);
      await key(sed, 'Delete'); await wait(400);
      const pictured = await until(() => q(`(() => { const c = document.querySelector('.sstage canvas'); return c && c.width > 400 ? c.width : 0; })()`), 4000);
      check('the screen keeps its picture when its first step is deleted', !!pictured, String(pictured));
      await key(sed, 'Z', ['control']); await wait(300);

      // PowerPoint and PDF: the save window comes first, then the file, laid out as the screenshots look under Appearance
      const out = path.join(x.TEST, 'export'); fs.rmSync(out, { recursive: true, force: true }); fs.mkdirSync(out, { recursive: true });
      let shownFilter = '';
      dialog.showSaveDialog = async (_w, o) => { const o2 = o || _w; shownFilter = (o2.filters || []).map((f) => f.name).join(','); return { canceled: false, filePath: path.join(out, path.basename(o2.defaultPath)) }; };
      require('electron').shell.showItemInFolder = () => {};
      const exportSlides = async (name) => { await menuItem('Share', name); return until(() => fs.readdirSync(out).find((f) => f.endsWith(name.startsWith('Power') ? '.pptx' : '.pdf') && fs.statSync(path.join(out, f)).size > 500 && f), 15000); };
      const pptName = await exportSlides('PowerPoint');
      check('PowerPoint opens the save window straight away', shownFilter.includes('PowerPoint'), shownFilter);
      if (pptName) {
        const zip = await JSZip.loadAsync(fs.readFileSync(path.join(out, pptName)));
        const slides = Object.keys(zip.files).filter((n) => /^ppt\/slides\/slide\d+\.xml$/.test(n));
        const s1 = await zip.file('ppt/slides/slide1.xml').async('string');
        check('the PowerPoint has a slide for each screen', slides.length === 5, slides.length + ' slides');
        check('slide title is the session name and subtitle is the task', s1.includes('>Month end close<') && s1.includes('>Sign in<'), (s1.match(/<a:t>[^<]*<\/a:t>/g) || []).join(' '));
        const media = Object.keys(zip.files).filter((n) => /^ppt\/media\/.*\.png$/.test(n));
        check('each slide holds a screenshot', media.length === 5);
        pptWithout = (await zip.file(media[0]).async('nodebuffer')).length;
        for (const n of Object.keys(zip.files)) if (n.endsWith('.xml') || n.endsWith('.rels')) { const t = await zip.file(n).async('string'); if (!t.startsWith('<?xml') || (t.match(/</g) || []).length !== (t.match(/>/g) || []).length) check('part is well-formed XML: ' + n, false); }
      } else check('PowerPoint file was written', false, await q(`document.querySelector('.status')?.textContent ?? ''`));
      const pdfName = await exportSlides('PDF guide');
      if (pdfName) { const b = fs.readFileSync(path.join(out, pdfName)); check('the PDF has a page for each screen', b.subarray(0, 5).toString() === '%PDF-' && (b.toString('latin1').match(/\/Type \/Page /g) || []).length === 5, `${b.length} bytes`); }
      else check('PDF file was written', false);
      // the step texts follow Appearance: with them on, the screenshots differ
      await q(`[...document.querySelectorAll('.sview .tools .btn')].find((b) => b.textContent.includes('Appearance')).click()`); await wait(250);
      await q(`[...document.querySelectorAll('.pop .prow')].find((r) => r.textContent.includes('Step text')).querySelector('.switch').click()`); await wait(250);
      await q(`document.body.click()`);
      fs.rmSync(path.join(out, pptName || 'x'), { force: true });
      const ppt2 = await exportSlides('PowerPoint');
      if (ppt2) { const zip = await JSZip.loadAsync(fs.readFileSync(path.join(out, ppt2))); const m2 = Object.keys(zip.files).filter((n) => /^ppt\/media\/.*\.png$/.test(n)); const w = (await zip.file(m2[0]).async('nodebuffer')).length; check('the slides follow the Appearance step-text setting', w !== pptWithout, `${pptWithout} vs ${w} bytes`); }
      await shot(sed, 'm-33-after-export');

      // light and dark
      const themeBtn = `document.querySelector('.topbar .btn.icon:last-child')`;
      const was = await q(`document.documentElement.dataset.theme`);
      await q(`${themeBtn}.click()`); await wait(400);
      const now = await q(`document.documentElement.dataset.theme + '|' + getComputedStyle(document.querySelector('.sview .sside')).backgroundColor`);
      check('the sun / moon button switches light and dark', was !== now.split('|')[0], `${was} -> ${now}`);
      await shot(sed, 'm-34-dark-session');
      const homeW = x.wins().home; if (homeW && !homeW.isDestroyed()) { await wait(200); await wait(700); const ht = await js(homeW, `document.documentElement.dataset.theme`); check('the other window follows the choice', ht === now.split('|')[0], ht); if (homeW.isVisible()) await shot(homeW, 'm-35-dark-home'); }

      // the library: Select, Select all, Delete
      for (let i = 1; i <= 4; i++) { const png = frames[i % frames.length]; fs.writeFileSync(path.join(x.settings.folder, `Lib pick ${i}.png`), png); }
      await q(`document.querySelector('.topbar .btn.quiet').click()`); await wait(900);
            await q(`(window.confirm = () => true, 1)`);
      const nCards = await q(`document.querySelectorAll('.library .card').length`);
      await q(`[...document.querySelectorAll('.libbar .btn')].find((b) => b.textContent.trim() === 'Select').click()`); await wait(200);
      const tickShown = await q(`getComputedStyle(document.querySelector('.card .tick')).display`);
      await q(`document.querySelectorAll('.library .card')[0].click()`); await q(`document.querySelectorAll('.library .card')[1].click()`); await wait(150);
      const c2 = await q(`document.querySelector('.libcount').textContent`);
      check('library Select shows ticks and counts the cards picked', tickShown === 'grid' && c2 === `2 of ${nCards} selected`, `${tickShown}; ${c2}`);
      await shot(sed, 'm-36-library-select');
      await q(`[...document.querySelectorAll('.libbar .btn')].find((b) => b.textContent.includes('Select all')).click()`); await wait(150);
      const c3 = await q(`document.querySelector('.libcount').textContent`);
      check('Select all picks every capture', c3 === `${nCards} of ${nCards} selected`, c3);
      await q(`[...document.querySelectorAll('.libbar .btn')].find((b) => b.textContent.includes('Select none')).click()`); await wait(100);
      await q(`document.querySelectorAll('.library .card')[0].click()`); await q(`document.querySelectorAll('.library .card')[1].click()`);
      const names = await q(`[...document.querySelectorAll('.library .card.selecting[aria-selected="true"]')].map((c) => c.title)`);
      await q(`[...document.querySelectorAll('.libbar .btn')].find((b) => b.textContent.startsWith('Delete')).click()`);
      await until(() => !names.some((n) => fs.existsSync(path.join(x.settings.folder, n))), 8000);
      await wait(600);
      const left = await q(`document.querySelectorAll('.library .card').length`);
      check('the picked captures are deleted together', names.length === 2 && names.every((n) => !fs.existsSync(path.join(x.settings.folder, n))) && left === nCards - 2, `${names.join(', ')}; ${nCards} -> ${left}`);
      await q(`document.querySelector('.topbar .btn.icon:last-child').click()`);     // back to light
    }

    // ---- the video editor: split, cut, a transition on the cut, a zoom-n-pan, and the exported file
    {
      const { BrowserWindow } = require('electron');
      // a 4 s test video: each second the left half and the right half change colour
      const gen = new BrowserWindow({ show: false, webPreferences: { backgroundThrottling: false } });
      await gen.loadURL('data:text/html;charset=utf-8,<body></body>');
      const b64 = await gen.webContents.executeJavaScript(`(async () => {
        const c = document.createElement('canvas'); c.width = 640; c.height = 360; const g = c.getContext('2d');
        const L = ['#ff0000', '#00ff00', '#0000ff', '#ffff00'], R = ['#00ffff', '#ff00ff', '#ffffff', '#3c3c3c'];
        const rec = new MediaRecorder(c.captureStream(30), { mimeType: 'video/webm;codecs=vp9', videoBitsPerSecond: 4000000 }); const chunks = [];
        rec.ondataavailable = (e) => e.data.size && chunks.push(e.data);
        const t0 = performance.now(); rec.start(200);
        await new Promise((res) => { const iv = setInterval(() => { const t = (performance.now() - t0) / 1000; if (t >= 4.05) { clearInterval(iv); res(); return; } const k = Math.min(3, Math.floor(t)); g.fillStyle = L[k]; g.fillRect(0, 0, 320, 360); g.fillStyle = R[k]; g.fillRect(320, 0, 320, 360); }, 20); });
        const done = new Promise((r) => (rec.onstop = r)); rec.stop(); await done;
        const buf = new Uint8Array(await new Blob(chunks).arrayBuffer()); let s = ''; for (let i = 0; i < buf.length; i += 32768) s += String.fromCharCode.apply(null, buf.subarray(i, i + 32768)); return btoa(s);
      })()`);
      gen.destroy();
      const vfile = path.join(x.settings.folder, 'Edit test.webm');
      fs.writeFileSync(vfile, Buffer.from(b64, 'base64'));
      check('a test video was made', fs.statSync(vfile).size > 5000, fs.statSync(vfile).size + ' bytes');
      // a pointer path and a copy without the pointer, as the recorder keeps them: the pointer sits at 25% across, half way down, all the time
      { const rows = ['#fx hl=1 cl=1 hc=#FFD400 cc=#D62B2B ptr=1 dpi=1']; for (let i = 0; i <= 42; i++) rows.push((i / 10).toFixed(3) + ' 0.2500 0.5000 0');
        fs.writeFileSync(vfile + '.cursor', rows.join(String.fromCharCode(10)));
        fs.mkdirSync(path.join(x.settings.folder, '.xl-capture'), { recursive: true }); fs.copyFileSync(vfile, path.join(x.settings.folder, '.xl-capture', 'Edit test.clean.webm')); }
      x.showEditor(vfile);
      const ved = await until(() => { const e2 = x.wins().editor; return e2 && e2.isVisible() && e2; });
      await until(() => js(ved, `document.querySelectorAll('.player .vclip').length === 1 && document.querySelector('.player .time').textContent.includes('/ 0:0') && !document.querySelector('.player .time').textContent.endsWith('0:00.0')`), 20000);
      ved.focus(); await wait(800);
      const qv = (code) => js(ved, code);
      const totalNow = () => qv(`(() => { const m = /\\/ (\\d+):([\\d.]+)/.exec(document.querySelector('.player .time').textContent); return Number(m[1]) * 60 + Number(m[2]); })()`);
      const total0 = await totalNow();
      check('the video opens in the editor with one clip', total0 > 3.5 && total0 < 4.6, total0 + ' s');
      await shot(ved, 'm-40-video-editor');
      const clickAtSec = async (sec) => { const r = await qv(`(() => { const b = document.querySelector('.player .vtl').getBoundingClientRect(); return { l: b.left, w: b.width, y: b.top + 12 }; })()`); const tot = await totalNow(); await mouse(ved, 'mouseDown', r.l + (sec / tot) * r.w, r.y); await mouse(ved, 'mouseUp', r.l + (sec / tot) * r.w, r.y); await wait(250); };
      const timeNow = () => qv(`(() => { const m = /^(\\d+):([\\d.]+)/.exec(document.querySelector('.player .time').textContent); return Number(m[1]) * 60 + Number(m[2]); })()`);
      // the pointer: XL-Capture's own arrow and highlight, drawn from the path, that can be changed or taken away
      check('a recording with a pointer path offers the cursor controls', await qv(`!document.querySelector('.player .vbar .btn[title^="Change the pointer"]').hidden`));
      const px3 = (cx, cy) => qv(`(() => { const c = document.querySelector('.player .vcanvas'); const d = c.getContext('2d').getImageData(${cx}, ${cy}, 1, 1).data; return [d[0], d[1], d[2]]; })()`);
      await clickAtSec(0.5); await wait(900);
      const hlOn = await px3(145, 180), arrowOn = await px3(162, 188);
      check('the highlight is drawn round the pointer (yellow over red)', hlOn[0] > 200 && hlOn[1] > 60 && hlOn[1] < 160 && hlOn[2] < 60, hlOn.join(','));
      check('the pointer is drawn as a white arrow', arrowOn.every((v) => v > 215), arrowOn.join(','));
      await qv(`document.querySelector('.player .vbar .btn[title^="Change the pointer"]').click()`); await wait(300);
      const cp = await qv(`({ h: document.querySelector('.vside h4').textContent, rows: [...document.querySelectorAll('.vside .vrow label')].map((l) => l.textContent) })`);
      check('the Cursor panel has the pointer, highlight and click rings', cp.h === 'Cursor' && ['Show pointer', 'Highlight cursor', 'Click rings'].every((r) => cp.rows.includes(r)), JSON.stringify(cp));
      const flip = (label) => qv(`[...document.querySelectorAll('.vside .vrow')].find((r) => r.querySelector('label').textContent === ${JSON.stringify(label)}).querySelector('.switch').click()`);
      await flip('Show pointer'); await wait(500);
      const arrowOff = await px3(162, 188);
      check('Show pointer off takes the arrow out of the picture', !arrowOff.every((v) => v > 215), arrowOff.join(','));
      await flip('Highlight cursor'); await wait(500);
      const hlOff = await px3(145, 180);
      check('Highlight off takes the highlight out too', hlOff[0] > 200 && hlOff[1] < 40 && hlOff[2] < 40, hlOff.join(','));
      await shot(ved, 'm-40b-cursor-panel');
      await key(ved, 'Z', ['control']); await wait(500);
      const hlBack = await px3(145, 180);
      check('Undo brings the highlight back', hlBack[1] > 60, hlBack.join(','));
      await qv(`document.querySelector('.vruler').click()`);
      // take the second second (1 to 2 s) out with the I and O markers
      await clickAtSec(1.0); await key(ved, 'I'); await clickAtSec(2.0); await key(ved, 'O');
      await qv(`[...document.querySelectorAll('.player .btn')].find((b) => b.textContent.includes('Cut this part out')).click()`); await wait(400);
      const clips1 = await qv(`document.querySelectorAll('.player .vclip').length`), total1 = await totalNow();
      check('a part can be cut out: two clips, the video shorter', clips1 === 2 && Math.abs(total1 - (total0 - 1)) < 0.35, `${clips1} clips, ${total1} s`);
      // a transition on the cut
      await clickAtSec(total1 / 3);
      await qv(`[...document.querySelectorAll('.player .vbar .btn')].find((b) => b.textContent.includes('Transition')).click()`); await wait(200);
      await qv(`[...document.querySelectorAll('.menu .item')].find((b) => b.textContent === 'Fade').click()`); await wait(300);
      const tr = await qv(`({ boxes: document.querySelectorAll('.player .vtrans').length, side: document.querySelector('.vside h4').textContent, w: document.querySelector('.player .vtrans').getBoundingClientRect().width, tl: document.querySelector('.player .vtl').getBoundingClientRect().width })`);
      check('a transition goes on the cut, centred, 1 s long', tr.boxes === 1 && tr.side === 'Transition' && Math.abs(tr.w / tr.tl - 1 / total1) < 0.03, JSON.stringify(tr));
      await shot(ved, 'm-41-video-transition');
      // a zoom-n-pan that ends at the playhead, then pointed at the right of the screen on the replica
      await clickAtSec(total1 - 0.5);
      await qv(`[...document.querySelectorAll('.player .vbar .btn')].find((b) => b.textContent.includes('Zoom-n-Pan')).click()`); await wait(400);
      const zi = await qv(`({ zooms: document.querySelectorAll('.player .vzoom').length, side: document.querySelector('.vside h4').textContent, box: !!document.querySelector('.zpbox'), label: document.querySelector('.vzoom b').textContent })`);
      check('a zoom-n-pan is added with its replica panel', zi.zooms === 1 && zi.side === 'Zoom-n-Pan' && zi.box && zi.label === '200%', JSON.stringify(zi));
      const zr = await qv(`(() => { const b = document.querySelector('.zpbox').getBoundingClientRect(); return { x: b.left, y: b.top, w: b.width, h: b.height }; })()`);
      await mouse(ved, 'mouseDown', zr.x + zr.w * 0.9, zr.y + zr.h * 0.5); await mouse(ved, 'mouseUp', zr.x + zr.w * 0.9, zr.y + zr.h * 0.5); await wait(300);
      const fr = await qv(`(() => { const f = document.querySelector('.zpframe'), b = document.querySelector('.zpbox'); const r = f.getBoundingClientRect(), br = b.getBoundingClientRect(); return { left: (r.left - br.left) / br.width, w: r.width / br.width }; })()`);
      check('clicking the replica moves the zoom frame there', fr.left > 0.45 && Math.abs(fr.w - 0.5) < 0.03, JSON.stringify(fr));
      // drag the frame's corner out to zoom less
      await shot(ved, 'm-42-video-zoom');
      // the preview shows the zoomed picture: near the end the left of the screen is the right-hand colour (grey), not yellow
      await clickAtSec(total1 - 0.2); await wait(900);
      const px2 = await qv(`(() => { const c = document.querySelector('.player .vcanvas'); const d = c.getContext('2d').getImageData(10, c.height / 2, 1, 1).data; return [d[0], d[1], d[2]]; })()`);
      check('the preview shows the zoomed picture', px2[0] < 120 && px2[1] < 120 && px2[2] < 120, px2.join(','));
      await clickAtSec(1.2); await wait(900);
      const pv = await qv(`(() => { const c = document.querySelector('.player .vcanvas'); const d = c.getContext('2d').getImageData(10, c.height / 2, 1, 1).data; return [d[0], d[1], d[2]]; })()`);
      check('the preview mixes the clips across the cut (green going to blue at 1.2 s)', pv[0] < 40 && pv[1] > 40 && pv[1] < 130 && pv[2] > 140, pv.join(','));
      // export: the new file lasts as long as the edit and carries the transition and the zoom
      const before = new Set(fs.readdirSync(x.settings.folder));
      await qv(`[...document.querySelectorAll('.player .btn')].find((b) => b.textContent.includes('Export video')).click()`);
      const outName = await until(() => fs.readdirSync(x.settings.folder).find((f) => /Edit test \(edited\)/.test(f) && !before.has(f)), 30000);
      check('the edited video is exported as a new file', !!outName, outName || '');
      if (outName) {
        await wait(500);
        const wv = new BrowserWindow({ show: false });
        await wv.loadURL('data:text/html;charset=utf-8,<body></body>');
        const bytes = fs.readFileSync(path.join(x.settings.folder, outName)).toString('base64');
        const res = await wv.webContents.executeJavaScript(`(async () => {
          const bin = atob('${bytes}'); const u = new Uint8Array(bin.length); for (let i = 0; i < bin.length; i++) u[i] = bin.charCodeAt(i);
          const v = document.createElement('video'); v.muted = true; v.src = URL.createObjectURL(new Blob([u], { type: 'video/webm' }));
          await new Promise((r) => v.addEventListener('loadedmetadata', r, { once: true }));
          if (!isFinite(v.duration)) { v.currentTime = 1e101; await new Promise((r) => v.addEventListener('timeupdate', r, { once: true })); }
          const dur = v.duration; const out = { dur };
          const at = async (t) => { v.currentTime = t; await new Promise((r) => v.addEventListener('seeked', r, { once: true })); await new Promise((r) => setTimeout(r, 60)); const c = document.createElement('canvas'); c.width = v.videoWidth; c.height = v.videoHeight; const g = c.getContext('2d'); g.drawImage(v, 0, 0); const d = g.getImageData(8, c.height / 2, 1, 1).data; return [d[0], d[1], d[2]]; };
          out.samples = []; for (let tt = 0.4; tt <= 1.7; tt += 0.1) out.samples.push(tt.toFixed(1) + ':' + (await at(tt)).join('/')); out.start = await at(0.2); out.pre = await at(0.8); out.mid = await at(1.2); out.end = await at(dur - 0.25);
          return out;
        })()`);
        wv.destroy();
        log.push('samples ' + res.samples.join(' '));
        const near = (a, b, tol) => a.every((v, i) => Math.abs(v - b[i]) <= tol);
        check('the exported video is as long as the edit', Math.abs(res.dur - total1) < 0.6, `${res.dur} vs ${total1}`);
        check('the exported video starts on the first clip (red on the left)', near(res.start, [255, 0, 0], 60), res.start.join(','));
        check('the fade starts before the cut, using footage trimmed off the first clip', res.pre[0] > 120 && res.pre[1] > 30 && res.pre[2] < 60, res.pre.join(','));
        check('and carries on after it into the second clip (blue coming in over green)', res.mid[0] < 70 && res.mid[1] > 30 && res.mid[1] < 140 && res.mid[2] > 120, res.mid.join(','));
        check('the exported video ends zoomed into the right half (grey on the left)', res.end.every((v) => v < 120), res.end.join(','));
      }
      // undo takes the last changes back
      await key(ved, 'Z', ['control']); await wait(300);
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
      x.settings.sesVideo = true; x.settings.sesVideoMic = false;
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
        const filmed = ct.parse(fs.readFileSync(path.join(x.settings.folder, sesFile))).video;
        check('the session also saved a video beside it (Also record a video)', !!filmed && fs.existsSync(filmed) && fs.statSync(filmed).size > 2000 && filmed.replace(/\.\w+$/, '') === path.join(x.settings.folder, sesFile).replace(/\.clicktrail$/, ''), filmed ? `${path.basename(filmed)}, ${fs.statSync(filmed).size} bytes` : 'none');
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
