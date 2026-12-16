// The capture window, laid out like the Windows app's: the tabs down the left (Image, Video, Sessions), a white card with
// "what to capture" and its options, the big round Capture / Record button with its shortcut, and the editor along the bottom.
import { el, keyLabel, xl, type Settings } from './api';
import { icon } from './icons';
import { themeButton } from './theme';

type Tab = 'image' | 'video' | 'session';
const DELAYS = [1, 2, 3, 5, 10, 15, 30];
const DEFAULTS: Record<Tab, Record<string, unknown>> = {
  image: { imgSel: 'area', copy: true, editor: true, cursor: false, delay: 0 },
  video: { videoDelay: 0, mic: true, micId: '', vidCursor: true, vidHighlight: true, vidClick: true },
  session: { sesTarget: 'pick', sesOpenIn: 'editor', sesTyping: true, sesScroll: true, sesVideo: true, sesVideoMic: false, sesDelay: 0 },
};

export default async function home() {
  const root = document.getElementById('root')!;
  let s: Settings = await xl.settings();
  let tab: Tab = s.tab ?? 'image';
  const set = async (patch: Record<string, unknown>) => { await xl.setSettings(patch as Partial<Settings>); s = await xl.settings(); };
  const rest = (k: string) => (s as unknown as Record<string, unknown>)[k];

  const sw = (on: boolean, label: string, change: (v: boolean) => void) => {
    const b = el('button', { cls: 'switch', role: 'switch', ariaLabel: label } as Partial<HTMLButtonElement>);
    b.setAttribute('aria-checked', String(on));
    b.onclick = () => { const v = b.getAttribute('aria-checked') !== 'true'; b.setAttribute('aria-checked', String(v)); change(v); };
    return b;
  };
  const select = (label: string, opts: [string, string][], value: string, change: (v: string) => void) => {
    const c = el('select', { ariaLabel: label } as Partial<HTMLSelectElement>);
    for (const [v, t] of opts) c.append(el('option', { value: v, textContent: t, selected: v === value }));
    c.onchange = () => change(c.value);
    return c;
  };
  const row = (label: string, ctl: HTMLElement | null, ...extra: (HTMLElement | null)[]) => el('div', { cls: 'frow' }, el('label', {}, label), ctl, ...extra);
  const toggleRow = (label: string, on: boolean, change: (v: boolean) => void, why?: string) => {
    const t = sw(on, label, change);
    if (why) { t.disabled = true; t.title = why; }
    const r = el('div', { cls: `frow trow${why ? ' off' : ''}`, title: why ?? '' }, el('label', {}, label), t);
    return r;
  };
  // "Time delay (3s)" with its switch, and a chevron that opens the choices (the same row the Windows app has)
  const delayRow = (key: 'delay' | 'videoDelay' | 'sesDelay') => {
    const cur = Number(rest(key) ?? 0), pick = Number(localStorage.getItem(`pick-${key}`) ?? 3) || 3;
    const label = el('label', {}, cur > 0 ? `Time delay (${cur}s)` : 'Time delay');
    const t = sw(cur > 0, 'Time delay', async (v) => { await set({ [key]: v ? pick : 0 }); render(); });
    const chev = el('button', { cls: 'btn icon bare', title: 'Choose the delay', ariaLabel: 'Choose the delay' }, icon('chevron', 16));
    chev.onclick = () => {
      const m = el('div', { cls: 'menu', role: 'menu' });
      for (const n of DELAYS) {
        const b = el('button', { cls: 'item', role: 'menuitem' } as Partial<HTMLButtonElement>, `${n} ${n === 1 ? 'second' : 'seconds'}${cur === n ? '  ✓' : ''}`);
        b.onclick = async () => { m.remove(); localStorage.setItem(`pick-${key}`, String(n)); await set({ [key]: n }); render(); };
        m.append(b);
      }
      document.body.append(m);
      const r = chev.getBoundingClientRect();
      m.style.left = `${Math.max(8, r.right - m.offsetWidth)}px`; m.style.top = `${Math.min(r.bottom + 4, window.innerHeight - m.offsetHeight - 8)}px`;
      const off = (e: Event) => { if (!m.contains(e.target as Node)) { m.remove(); document.removeEventListener('pointerdown', off, true); } };
      setTimeout(() => document.addEventListener('pointerdown', off, true), 0);
    };
    return el('div', { cls: 'frow trow' }, label, t, chev);
  };

  // "Also record a video (MP4)" with its switch, and an arrow that opens the sound choices (the microphone; macOS has no system audio without a driver)
  const videoRow = (s: { sesVideo: boolean; sesVideoMic: boolean }) => {
    const label = el('label', {}, 'Also record a video (MP4)');
    const t = sw(s.sesVideo, 'Also record a video (MP4)', async (v) => { await set({ sesVideo: v }); render(); });
    const chev = el('button', { cls: 'btn icon bare', title: 'Sound in the session video', ariaLabel: 'Sound in the session video' }, icon('chevron', 16));
    chev.onclick = () => {
      document.querySelectorAll('.menu').forEach((m) => m.remove());
      const m = el('div', { cls: 'menu', role: 'menu' });
      m.append(el('div', { cls: 'item', css: 'opacity:.6;pointer-events:none' }, 'Sound in the session video'));
      const mic = el('button', { cls: 'item', role: 'menuitem' } as Partial<HTMLButtonElement>, `Record the microphone${s.sesVideoMic ? '  ✓' : ''}`);
      mic.onclick = async () => { m.remove(); const on = !s.sesVideoMic; await set({ sesVideoMic: on, ...(on && !s.sesVideo ? { sesVideo: true } : {}) }); render(); };
      const sys = el('button', { cls: 'item', role: 'menuitem', disabled: true, title: 'macOS needs a separate audio driver to record system sound' } as Partial<HTMLButtonElement>, 'Record system audio');
      m.append(mic, sys); document.body.append(m);
      const r = chev.getBoundingClientRect();
      m.style.left = `${Math.max(8, r.right - m.offsetWidth)}px`; m.style.top = `${Math.min(r.bottom + 4, window.innerHeight - m.offsetHeight - 8)}px`;
      const off = (e: Event) => { if (!m.contains(e.target as Node)) { m.remove(); document.removeEventListener('pointerdown', off, true); } };
      setTimeout(() => document.addEventListener('pointerdown', off, true), 0);
    };
    return el('div', { cls: 'frow trow' }, label, t, chev);
  };

  async function micOptions() {
    const out: [string, string][] = [['', 'Default microphone']];
    try { for (const d of await navigator.mediaDevices.enumerateDevices()) if (d.kind === 'audioinput' && d.deviceId && d.deviceId !== 'default' && d.label) out.push([d.deviceId, d.label]); } catch {}
    return out;
  }

  let drawn = 0;
  async function render() {
    const mine = ++drawn;
    const rail = el('nav', { cls: 'rail', role: 'tablist' });
    for (const [id, label, ic] of [['image', 'Image', 'camera'], ['video', 'Video', 'video'], ['session', 'Sessions', 'session']] as const) {
      const t = el('button', { cls: 'rtab', role: 'tab' } as Partial<HTMLButtonElement>, icon(ic, 26), label);
      t.setAttribute('aria-selected', String(tab === id));
      t.onclick = async () => { tab = id; await set({ tab: id }); render(); };
      rail.append(t);
    }

    let left: HTMLElement[], right: HTMLElement[], head: [string, string], action: string, accel: string, red = false;
    if (tab === 'image') {
      head = ['Capture', 'Options']; accel = s.keys.area; action = 'Capture';
      const sel = String(rest('imgSel') ?? 'area') as 'area' | 'window' | 'screen';
      accel = s.keys[sel];
      left = [
        row('Selection', select('Selection', [['area', 'Area'], ['window', 'Window'], ['screen', 'Full screen']], sel, async (v) => { await set({ imgSel: v }); render(); })),
        el('p', { cls: 'fhint' }, sel === 'area' ? 'Drag a box. Press Space to pick a window instead. Esc cancels.' : sel === 'window' ? 'Click the window to capture. Esc cancels.' : 'The whole screen the pointer is on.'),
      ];
      right = [
        toggleRow('Preview in editor', s.editor, (v) => set({ editor: v })),
        toggleRow('Copy to clipboard', s.copy, (v) => set({ copy: v })),
        toggleRow('Cursor', s.cursor, (v) => set({ cursor: v })),
        delayRow('delay'),
      ];
    } else if (tab === 'video') {
      head = ['Record', 'Include']; accel = s.keys.video; action = 'Record'; red = true;
      const mics = await micOptions();
      left = [
        row('Delay', select('Delay before the recording starts', [['0', 'No delay'], ['3', '3 seconds'], ['5', '5 seconds'], ['10', '10 seconds'], ['15', '15 seconds'], ['30', '30 seconds']], String(s.videoDelay), async (v) => { await set({ videoDelay: Number(v) }); })),
        row('Microphone', select('Microphone', mics, s.micId, (v) => set({ micId: v }))),
        el('p', { cls: 'fhint' }, 'Drag an area, or click to record the whole screen. The controls stay out of the recording. With Cursor on, XL-Capture draws the pointer and its highlight itself, and the editor can change or remove them.'),
      ];
      const colorRow = (label: string, on: boolean, color: string, keyOn: string, keyColor: string, why: string) => {
        const c = el('input', { type: 'color', value: color, ariaLabel: `${label} colour`, title: `${label} colour` } as Partial<HTMLInputElement>);
        c.onchange = () => set({ [keyColor]: c.value });
        const t = sw(on, label, (v) => set({ [keyOn]: v }));
        if (!s.vidCursor) { t.disabled = true; c.disabled = true; }
        return el('div', { cls: `frow trow${s.vidCursor ? '' : ' off'}`, title: s.vidCursor ? why : 'Turn Cursor on to use this' }, el('label', {}, label), c, t);
      };
      right = [
        toggleRow('Microphone', s.mic, (v) => set({ mic: v })),
        toggleRow('System audio', false, () => {}, s.mac ? 'macOS needs a separate audio driver to record system sound' : 'Not available in this version'),
        toggleRow('Cursor', s.vidCursor, async (v) => { await set({ vidCursor: v }); render(); }),
        colorRow('Highlight cursor', s.vidHighlight, s.vidHighlightColor, 'vidHighlight', 'vidHighlightColor', 'A soft spot round the pointer'),
        colorRow('Click rings', s.vidClick, s.vidClickColor, 'vidClick', 'vidClickColor', 'A ring that opens out at each click'),
      ];
    } else {
      head = ['Session', 'Options']; accel = s.keys.session; action = 'Record'; red = true;
      left = [
        row('Record', select('Record', [['pick', 'Pick on screen'], ['all', 'Every screen']], s.sesTarget, (v) => set({ sesTarget: v }))),
        row('Open in', select('Open in', [['editor', 'XL-Capture Editor'], ['folder', 'Folder only']], s.sesOpenIn, (v) => set({ sesOpenIn: v }))),
        el('p', { cls: 'fhint' }, 'Press Record, then drag an area or click a screen. Each click you make there becomes a numbered step. Press the shortcut again to stop.'),
      ];
      right = [
        toggleRow('Record typing', s.sesTyping, (v) => set({ sesTyping: v })),
        toggleRow('Record scrolling', s.sesScroll, (v) => set({ sesScroll: v })),
        delayRow('sesDelay'),
        videoRow(s),
      ];
    }

    if (mine !== drawn) return;                          // a newer tab was chosen while this one was being built
    const card = el('section', { cls: 'fcard' }, el('div', { cls: 'fcol' }, el('h3', {}, head[0]), ...left), el('div', { cls: tab === 'video' ? 'fcol tight' : 'fcol' }, el('h3', {}, head[1]), ...right));

    // the big round button: crop marks round its label, teal to capture, red to record
    const go = el('button', { cls: `bigbtn${red ? ' red' : ''}`, title: `${action} (${keyLabel(accel, s.mac)})` }, el('span', { cls: 'marks' }), el('b', {}, action));
    go.onclick = () => xl.capture(tab === 'image' ? ((rest('imgSel') as 'area' | 'window' | 'screen') ?? 'area') : tab === 'video' ? 'video' : 'session');
    const chips = el('div', { cls: 'chips', title: 'The shortcut works from anywhere, even with this window hidden' });
    const parts = s.mac ? accel.replace('Control+', '⌃,').replace('Alt+', '⌥,').replace('Shift+', '⇧,').replace('CommandOrControl+', '⌘,').split(',') : accel.split('+');
    for (const p of parts) chips.append(el('kbd', {}, p));
    const reset = el('button', { cls: 'btn quiet reset', title: "Put this tab's settings back to their defaults" }, icon('restart', 16), 'Reset tab');
    reset.onclick = async () => { await set(DEFAULTS[tab]); render(); };
    const side = el('div', { cls: 'fside' }, go, chips, el('span', { cls: 'grow' }), reset);

    const folderBtn = el('button', { cls: 'btn quiet', title: `Captures are saved in ${s.folder}. Click to choose another folder.` }, icon('folder', 17), 'Folder');
    folderBtn.onclick = async () => { await xl.chooseFolder(); s = await xl.settings(); render(); };
    const editorBtn = el('button', { cls: 'btn outline' }, icon('edit', 17), 'Open XL-Capture Editor');
    editorBtn.onclick = () => xl.showEditor();

    root.replaceChildren(el('div', { cls: 'hub' },
      el('header', {}, el('img', { src: './icon-512.png', alt: 'XL-Capture', height: 30 }), el('span', { cls: 'grow' }), themeButton()),
      el('div', { cls: 'hubmain' }, rail, card, side),
      s.keysFailed.length ? el('div', { cls: 'warn' }, `These shortcuts are taken by another app: ${s.keysFailed.map((k) => keyLabel(k, s.mac)).join(', ')}`) : null,
      el('footer', {}, folderBtn, el('span', { cls: 'path', title: s.folder }, s.folder), el('span', { cls: 'grow' }), editorBtn),
    ));
  }
  xl.onLibraryChanged(() => {});
  render();
}
