// A hidden page that watches one screen while a session records. It keeps the last half second of the screen, so a click's
// screenshot shows the screen as it was a moment BEFORE the click reached the app. The app (electron/sessions.cjs) asks it for
// that picture, and it also decides whether a step is still on the same screen: the earlier steps' boxes must look the same.
import { xl } from './api';
import { CursorTrack, drawCursor, type Fx } from './cursor';

interface Frame { t: number; bmp: ImageBitmap }
type Rect = { x: number; y: number; w: number; h: number };

const KEEP = 8, EVERY = 60;                    // about half a second of frames, one every 60 ms

export default async function grabber() {
  const video = document.createElement('video');
  video.muted = true;
  let stream: MediaStream;
  const [, , mode, dims] = location.hash.slice(1).split(':');
  if (mode === 'fake') {                      // the scripted check: a made-up screen that changes colour every 3 seconds
    const [fw, fh] = dims.split('x').map(Number);
    const c = document.createElement('canvas'); c.width = fw; c.height = fh;
    const g = c.getContext('2d')!;
    const paint = () => { const phase = Math.floor(Date.now() / 3000) % 2; g.fillStyle = phase ? '#fde8e8' : '#e8eefd'; g.fillRect(0, 0, fw, fh); g.fillStyle = '#333'; g.font = '40px sans-serif'; g.fillText('fake screen ' + phase, 60, 90); };
    paint(); setInterval(paint, 40);
    stream = c.captureStream(20);
  } else {
    try { stream = await navigator.mediaDevices.getDisplayMedia({ video: { frameRate: { ideal: 20, max: 30 } }, audio: false }); }
    catch (e) { xl.grabReady({ ok: false, error: String((e as Error).message ?? e) }); return; }
  }
  video.srcObject = stream;
  await video.play();
  await new Promise<void>((r) => (video.videoWidth ? r() : video.addEventListener('loadedmetadata', () => r(), { once: true })));
  const W = video.videoWidth, H = video.videoHeight;

  const ring: Frame[] = [];
  const grab = async () => {
    if (video.readyState < 2) return;
    try { const bmp = await createImageBitmap(video); ring.push({ t: Date.now(), bmp }); while (ring.length > KEEP) ring.shift()!.bmp.close(); } catch {}
  };
  setInterval(grab, EVERY);
  await grab();
  xl.grabReady({ ok: true, w: W, h: H });

  const pending = new Map<number, ImageBitmap>();
  let groupFrame: HTMLCanvasElement | null = null;
  let anchors: Rect[] = [];

  // the newest frame taken at least `before` ms ahead of t (a click's own press is already on the screen a few milliseconds later)
  const pick = (t: number, before: number) => {
    for (let i = ring.length - 1; i >= 0; i--) if (ring[i].t <= t - before) return ring[i];
    return ring[0] ?? null;
  };
  const crop = (src: ImageBitmap | HTMLCanvasElement, a: Rect | null) => {
    const w = a ? a.w : W, h = a ? a.h : H;
    const c = document.createElement('canvas'); c.width = w; c.height = h;
    c.getContext('2d', { alpha: false })!.drawImage(src as CanvasImageSource, a?.x ?? 0, a?.y ?? 0, w, h, 0, 0, w, h);
    return c;
  };
  const encode = (c: HTMLCanvasElement, png: boolean) => new Promise<Uint8Array>((res, rej) =>
    c.toBlob(async (b) => (b ? res(new Uint8Array(await b.arrayBuffer())) : rej(new Error('encode'))), png ? 'image/png' : 'image/jpeg', 0.85));

  // have the screen under the earlier steps' boxes changed? then the next step needs a new picture (ClickTrail's rule)
  const intact = (frame: HTMLCanvasElement) => {
    if (!groupFrame || groupFrame.width !== frame.width || groupFrame.height !== frame.height) return false;
    const g1 = groupFrame.getContext('2d')!, g2 = frame.getContext('2d')!;
    for (const a of anchors) {
      const x = Math.max(0, a.x - 2), y = Math.max(0, a.y - 2), w = Math.min(frame.width - x, a.w + 4), h = Math.min(frame.height - y, a.h + 4);
      if (w < 2 || h < 2) continue;
      const p = g1.getImageData(x, y, w, h).data, q = g2.getImageData(x, y, w, h).data;
      let sum = 0, n = 0;
      for (let i = 0; i + 2 < p.length; i += 12) { sum += Math.abs(p[i] - q[i]) + Math.abs(p[i + 1] - q[i + 1]) + Math.abs(p[i + 2] - q[i + 2]); n += 3; }
      if (n > 0 && sum / n > 14) return false;
    }
    return true;
  };

  // ---- the session's video: this stream recorded (cropped to the area chosen), with the highlight and click rings drawn in, and the microphone when asked
  const MIMES = ['video/mp4;codecs=avc1.640028,mp4a.40.2', 'video/mp4;codecs=avc1,mp4a.40.2', 'video/mp4;codecs=avc1,opus', 'video/mp4', 'video/webm;codecs=vp9,opus', 'video/webm'];
  const mime = MIMES.find((x) => MediaRecorder.isTypeSupported(x)) ?? '', vext = mime.startsWith('video/mp4') ? 'mp4' : 'webm';
  let vrec: MediaRecorder | null = null, vchunks: Blob[] = [], vdraw = 0, vpoll = 0, vmic: MediaStream | null = null, vpaused = false, velapsed = 0, vsince = 0, vstopped: Promise<void> | null = null;
  let vtrack = new CursorTrack(), vopts: any = null;
  const vnow = () => (velapsed + (vpaused || !vsince ? 0 : performance.now() - vsince)) / 1000;
  async function startVideo(m: any) {
    dropVideo(); vopts = m; vchunks = []; vtrack = new CursorTrack(); vpaused = false; velapsed = 0;
    const sx = video.videoWidth / m.bounds.width, sy = video.videoHeight / m.bounds.height;
    const src = m.rect ? { x: Math.round(m.rect.x * sx), y: Math.round(m.rect.y * sy), w: Math.round(m.rect.width * sx), h: Math.round(m.rect.height * sy) } : { x: 0, y: 0, w: video.videoWidth, h: video.videoHeight };
    const k = Math.min(1, 1920 / src.w), cw = Math.max(2, Math.round(src.w * k) & ~1), ch = Math.max(2, Math.round(src.h * k) & ~1);
    const canvas = document.createElement('canvas'); canvas.width = cw; canvas.height = ch;
    const g = canvas.getContext('2d', { alpha: false })!;
    const fx: Fx = { pointer: false, highlight: !!m.fx?.highlight, hlColor: m.fx?.hlColor ?? '#FFD400', clicks: !!m.fx?.clicks, clickColor: m.fx?.clickColor ?? '#D62B2B', size: 1 };
    vtrack.rec = { highlight: fx.highlight, clicks: fx.clicks, hlColor: fx.hlColor, clickColor: fx.clickColor, own: false, dpi: cw / (m.rect?.width ?? m.bounds.width) };
    const paint = () => { g.drawImage(video, src.x, src.y, src.w, src.h, 0, 0, cw, ch); drawCursor(g, cw, ch, vtrack, vnow(), fx); };
    paint(); vdraw = window.setInterval(paint, 1000 / 24);
    const tracks: MediaStreamTrack[] = [canvas.captureStream(24).getVideoTracks()[0]];
    if (m.mic) { try { vmic = await navigator.mediaDevices.getUserMedia({ audio: true }); tracks.push(...vmic.getAudioTracks()); } catch { vmic = null; } }
    vrec = new MediaRecorder(new MediaStream(tracks), { mimeType: mime || undefined, videoBitsPerSecond: 4_000_000, audioBitsPerSecond: 128_000 });
    vrec.ondataavailable = (e) => { if (e.data.size) vchunks.push(e.data); };
    vstopped = new Promise<void>((res) => { vrec!.onstop = () => res(); });
    vrec.start(1000); vsince = performance.now();
    // where the pointer is, about sixty times a second (not while paused)
    let busy = false;
    vpoll = window.setInterval(async () => {
      if (busy || vpaused || !vrec || vrec.state !== 'recording') return; busy = true;
      try { const c = await xl.sessionCursor(); if (c && !vpaused) vtrack.add(vnow(), c.x, c.y, c.down); } finally { busy = false; }
    }, 16);
  }
  function dropVideo() {
    clearInterval(vdraw); clearInterval(vpoll);
    if (vrec) { vrec.ondataavailable = null; vrec.onstop = null; if (vrec.state !== 'inactive') { try { vrec.stop(); } catch {} } vrec = null; }
    vmic?.getTracks().forEach((t) => t.stop()); vmic = null; vchunks = [];
  }
  async function stopVideo() {
    if (!vrec) return null;
    clearInterval(vdraw); clearInterval(vpoll);
    if (vrec.state !== 'inactive') vrec.stop();
    await vstopped; vmic?.getTracks().forEach((t) => t.stop()); vmic = null; vrec = null;
    const blob = new Blob(vchunks, { type: mime || 'video/webm' }); vchunks = [];
    return { bytes: new Uint8Array(await blob.arrayBuffer()), ext: vext };
  }
  const pauseVideo = (p: boolean) => {
    if (!vrec) return;
    if (p && !vpaused) { vrec.pause(); velapsed += performance.now() - vsince; vpaused = true; }
    else if (!p && vpaused) { vrec.resume(); vsince = performance.now(); vpaused = false; }
  };

  xl.onGrabCommand(async (m: { n: number; cmd: string; [k: string]: any }) => {
    let result: unknown = null;
    try {
      if (m.cmd === 'snap') {                             // keep a picture for a click that just happened; the step is built once its box is known
        const f = pick(m.t, m.before ?? 70);
        if (f) { pending.set(m.id, await createImageBitmap(f.bmp)); result = { ok: true }; } else result = { ok: false };
      } else if (m.cmd === 'drop') {
        pending.get(m.id)?.close(); pending.delete(m.id);
      } else if (m.cmd === 'peek') {                        // the picture as a PNG, with no effect on the screens (what typing left behind)
        const bmp = m.id ? pending.get(m.id) : pick(Date.now(), 0)?.bmp;
        if (bmp) result = { bytes: await encode(crop(bmp, m.area), true) };
      } else if (m.cmd === 'commit') {
        const bmp = pending.get(m.id);
        if (bmp) {
          const frame = crop(bmp, m.area);
          const same = !m.forceNew && intact(frame);
          if (!same) { groupFrame = frame; anchors = []; }
          if (m.box) anchors.push(m.box);
          result = { bytes: await encode(frame, !same), png: !same, newScreen: !same, w: frame.width, h: frame.height };
          bmp.close(); pending.delete(m.id);
        }
      } else if (m.cmd === 'reset') { groupFrame = null; anchors = []; result = true; }
      else if (m.cmd === 'vstart') { await startVideo(m); result = { ok: !!vrec }; }
      else if (m.cmd === 'vpause') { pauseVideo(true); result = true; }
      else if (m.cmd === 'vresume') { pauseVideo(false); result = true; }
      else if (m.cmd === 'vrestart') { const o = vopts; if (o) { await startVideo(o); } result = true; }
      else if (m.cmd === 'vstop') result = await stopVideo();
    } catch (e) { result = { error: String((e as Error).message ?? e) }; }
    xl.grabReply(m.n, result);
  });
  stream.getVideoTracks()[0].addEventListener('ended', () => xl.grabReady({ ok: false, ended: true }));
}
