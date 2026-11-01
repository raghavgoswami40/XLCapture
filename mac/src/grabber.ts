// A hidden page that watches one screen while a session records. It keeps the last half second of the screen, so a click's
// screenshot shows the screen as it was a moment BEFORE the click reached the app. The app (electron/sessions.cjs) asks it for
// that picture, and it also decides whether a step is still on the same screen: the earlier steps' boxes must look the same.
import { xl } from './api';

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
    } catch (e) { result = { error: String((e as Error).message ?? e) }; }
    xl.grabReply(m.n, result);
  });
  stream.getVideoTracks()[0].addEventListener('ended', () => xl.grabReady({ ok: false, ended: true }));
}
