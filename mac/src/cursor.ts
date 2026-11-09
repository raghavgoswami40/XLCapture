// The pointer's path through a recording, and XL-Capture's own pointer, highlight and click rings drawn from it. The recorder keeps the path
// while it records (positions as fractions of the recorded area, and when the button was down) and saves it beside the video as <video>.cursor;
// the editor reads it back so the pointer and its effects can be changed or taken away. The same file layout the Windows app writes:
//   #fx hl=1 cl=1 hc=<colour> cc=<colour> ptr=1 dpi=2
//   t x y down        (one line per sample)

export interface Fx { pointer: boolean; highlight: boolean; hlColor: string; clicks: boolean; clickColor: string; size: number }
export const DEFAULT_FX: Fx = { pointer: true, highlight: true, hlColor: '#FFD400', clicks: true, clickColor: '#D62B2B', size: 1 };

export class CursorTrack {
  t: number[] = []; x: number[] = []; y: number[] = []; down: number[] = [];
  /** the effects as they were recorded; `own`: the video has no pointer in its picture, so the pointer is drawn here; `dpi`: recorded pixels for one point of the screen */
  rec: { highlight: boolean; clicks: boolean; hlColor: string; clickColor: string; own: boolean; dpi: number } = { highlight: true, clicks: true, hlColor: '#FFD400', clickColor: '#D62B2B', own: false, dpi: 1 };
  clickList: { t: number; x: number; y: number }[] = [];
  get empty() { return this.t.length === 0; }
  add(t: number, x: number, y: number, down: boolean) {
    const n = this.t.length;
    if (n && t < this.t[n - 1]) return;
    if (down && !(n && this.down[n - 1])) this.clickList.push({ t, x, y });             // a click is the button going down
    this.t.push(t); this.x.push(x); this.y.push(y); this.down.push(down ? 1 : 0);
  }
  clear() { this.t = []; this.x = []; this.y = []; this.down = []; this.clickList = []; }
  /** where the pointer was at time `t` (seconds into the recording), between the two samples either side of it */
  at(t: number): { x: number; y: number } | null {
    const n = this.t.length; if (!n || t < this.t[0] - 0.5 || t > this.t[n - 1] + 0.5) return null;
    let lo = 0, hi = n - 1;
    while (lo < hi) { const m = (lo + hi + 1) >> 1; if (this.t[m] <= t) lo = m; else hi = m - 1; }
    const a = lo, b = Math.min(n - 1, lo + 1), span = this.t[b] - this.t[a], k = span > 1e-6 ? Math.max(0, Math.min(1, (t - this.t[a]) / span)) : 0;
    return { x: this.x[a] + (this.x[b] - this.x[a]) * k, y: this.y[a] + (this.y[b] - this.y[a]) * k };
  }
  clicks(from: number, to: number) { return this.clickList.filter((c) => c.t > from && c.t <= to); }
  serialize() {
    const r = this.rec, out = [`#fx hl=${r.highlight ? 1 : 0} cl=${r.clicks ? 1 : 0} hc=${r.hlColor} cc=${r.clickColor} ptr=${r.own ? 1 : 0} dpi=${r.dpi.toFixed(3)}`];
    for (let i = 0; i < this.t.length; i++) out.push(`${this.t[i].toFixed(3)} ${this.x[i].toFixed(4)} ${this.y[i].toFixed(4)} ${this.down[i]}`);
    return out.join('\n');
  }
  static parse(text: string) {
    const c = new CursorTrack();
    for (const line of text.split(/\r?\n/)) {
      if (line.startsWith('#fx')) {
        for (const kv of line.slice(3).trim().split(/\s+/)) {
          const [k, v] = kv.split('=');
          if (k === 'hl') c.rec.highlight = v === '1'; else if (k === 'cl') c.rec.clicks = v === '1'; else if (k === 'ptr') c.rec.own = v === '1';
          else if (k === 'hc' && v) c.rec.hlColor = v; else if (k === 'cc' && v) c.rec.clickColor = v; else if (k === 'dpi') c.rec.dpi = Number(v) || 1;
        }
        continue;
      }
      if (!line || line.startsWith('#')) continue;
      const p = line.split(' '); if (p.length < 4) continue;
      c.add(Number(p[0]), Number(p[1]), Number(p[2]), p[3] === '1');
    }
    return c;
  }
}

const rgba = (hex: string, a: number) => {
  const m = /^#?([0-9a-f]{6})$/i.exec(hex) ?? /^#?([0-9a-f]{6})/i.exec('FFD400')!;
  const n = parseInt(m[1], 16);
  return `rgba(${(n >> 16) & 255},${(n >> 8) & 255},${n & 255},${Math.max(0, Math.min(1, a))})`;
};

/** XL-Capture's pointer: a white arrow with a dark edge, about 21 points tall at the recording's scale; its tip is at (x, y) */
function arrow(g: CanvasRenderingContext2D, x: number, y: number, k: number) {
  g.save(); g.translate(x, y); g.scale(k, k);
  g.beginPath(); g.moveTo(0, 0); g.lineTo(0, 16.5); g.lineTo(4.2, 12.6); g.lineTo(7.1, 19.4); g.lineTo(10, 18.2); g.lineTo(7.2, 11.6); g.lineTo(12.4, 11.6); g.closePath();
  g.lineJoin = 'round'; g.lineWidth = 1.4; g.strokeStyle = 'rgba(0,0,0,.92)'; g.stroke(); g.fillStyle = '#fff'; g.fill();
  g.restore();
}

/** the pointer, the highlight and the click rings at recording time `t`, on a picture `W` x `H`. `fx` says which of them are drawn. */
export function drawCursor(g: CanvasRenderingContext2D, W: number, H: number, track: CursorTrack, t: number, fx: Fx) {
  const own = track.rec.own, dpi = track.rec.dpi || 1, at = track.at(t);
  g.save();
  if (at && at.x > -0.05 && at.x < 1.05 && at.y > -0.05 && at.y < 1.05) {
    const x = at.x * W, y = at.y * H;
    if (fx.highlight) { g.fillStyle = rgba(fx.hlColor, 120 / 255); g.beginPath(); g.arc(x, y, 24 * dpi, 0, Math.PI * 2); g.fill(); }
    if (fx.pointer && own) arrow(g, x, y, dpi * Math.max(0.25, fx.size));
  }
  if (fx.clicks) {
    const anim = 0.55;                                                                // a ring that opens out and fades over half a second
    for (const c of track.clicks(t - anim, t)) {
      const k = (t - c.t) / anim, e = 1 - (1 - k) * (1 - k), r = (8 + 30 * e) * dpi, a = 0.9 * (1 - k), x = c.x * W, y = c.y * H;
      g.fillStyle = rgba(fx.clickColor, a / 4); g.beginPath(); g.arc(x, y, r, 0, Math.PI * 2); g.fill();
      g.strokeStyle = rgba(fx.clickColor, a); g.lineWidth = 3 * dpi; g.stroke();
    }
  }
  g.restore();
}

/** the choices the editor starts from: the effects as they were recorded */
export const fxOf = (t: CursorTrack): Fx => ({ pointer: true, highlight: t.rec.highlight, hlColor: t.rec.hlColor, clicks: t.rec.clicks, clickColor: t.rec.clickColor, size: 1 });
