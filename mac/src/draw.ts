// The marks drawn on a picture: what they are, how they are painted, and how the pointer finds them.
export type Kind = 'arrow' | 'line' | 'rect' | 'ellipse' | 'highlight' | 'text' | 'step' | 'blur';
export interface Obj {
  id: number; kind: Kind;
  x1: number; y1: number; x2: number; y2: number;
  color: string; width: number;
  text?: string; size?: number; n?: number;
}
export interface Box { x: number; y: number; w: number; h: number }

export const FONT = '-apple-system, BlinkMacSystemFont, "SF Pro Text", "Segoe UI", system-ui, sans-serif';
export const box = (o: Obj): Box => {
  if (o.kind === 'step') { const r = o.size ?? 16; return { x: o.x1 - r, y: o.y1 - r, w: r * 2, h: r * 2 }; }
  return { x: Math.min(o.x1, o.x2), y: Math.min(o.y1, o.y2), w: Math.abs(o.x2 - o.x1), h: Math.abs(o.y2 - o.y1) };
};
export const isBoxy = (k: Kind) => k === 'rect' || k === 'ellipse' || k === 'highlight' || k === 'blur';
export const isLine = (k: Kind) => k === 'arrow' || k === 'line';

const pixelCache = new WeakMap<Obj, { key: string; c: HTMLCanvasElement }>();

/** Text marks get their size from their words; call after the text or its size changes. */
export function measureText(ctx: CanvasRenderingContext2D, o: Obj) {
  const size = o.size ?? 24;
  ctx.font = `600 ${size}px ${FONT}`;
  const lines = (o.text ?? '').split('\n');
  const w = Math.max(size * 0.6, ...lines.map((l) => ctx.measureText(l).width));
  o.x2 = o.x1 + w + size * 0.5; o.y2 = o.y1 + lines.length * size * 1.2 + size * 0.3;
}

export function drawObj(ctx: CanvasRenderingContext2D, o: Obj, base: CanvasImageSource) {
  ctx.save();
  ctx.lineCap = 'round'; ctx.lineJoin = 'round';
  ctx.strokeStyle = o.color; ctx.fillStyle = o.color; ctx.lineWidth = o.width;
  const b = box(o);
  switch (o.kind) {
    case 'line':
      ctx.beginPath(); ctx.moveTo(o.x1, o.y1); ctx.lineTo(o.x2, o.y2); ctx.stroke();
      break;
    case 'arrow': {
      const a = Math.atan2(o.y2 - o.y1, o.x2 - o.x1), len = Math.hypot(o.x2 - o.x1, o.y2 - o.y1);
      const head = Math.min(len * 0.6, Math.max(12, o.width * 3.6)), spread = 0.45;
      const bx = o.x2 - Math.cos(a) * head * 0.8, by = o.y2 - Math.sin(a) * head * 0.8;
      ctx.beginPath(); ctx.moveTo(o.x1, o.y1); ctx.lineTo(bx, by); ctx.stroke();
      ctx.beginPath(); ctx.moveTo(o.x2, o.y2);
      ctx.lineTo(o.x2 - Math.cos(a - spread) * head, o.y2 - Math.sin(a - spread) * head);
      ctx.lineTo(o.x2 - Math.cos(a + spread) * head, o.y2 - Math.sin(a + spread) * head);
      ctx.closePath(); ctx.fill();
      break;
    }
    case 'rect':
      ctx.beginPath(); ctx.roundRect(b.x, b.y, b.w, b.h, Math.min(o.width, b.w / 2, b.h / 2)); ctx.stroke();
      break;
    case 'ellipse':
      ctx.beginPath(); ctx.ellipse(b.x + b.w / 2, b.y + b.h / 2, b.w / 2, b.h / 2, 0, 0, Math.PI * 2); ctx.stroke();
      break;
    case 'highlight':
      ctx.globalCompositeOperation = 'multiply'; ctx.globalAlpha = 0.45; ctx.fillRect(b.x, b.y, b.w, b.h);
      break;
    case 'blur': {
      if (b.w < 1 || b.h < 1) break;
      const block = Math.max(3, o.width);
      const key = `${b.x},${b.y},${b.w},${b.h},${block}`;
      let hit = pixelCache.get(o);
      if (!hit || hit.key !== key) {
        const sw = Math.max(1, Math.round(b.w / block)), sh = Math.max(1, Math.round(b.h / block));
        const c = document.createElement('canvas'); c.width = sw; c.height = sh;
        const cx = c.getContext('2d')!; cx.imageSmoothingQuality = 'high';
        cx.drawImage(base, b.x, b.y, b.w, b.h, 0, 0, sw, sh);
        hit = { key, c }; pixelCache.set(o, hit);
      }
      ctx.imageSmoothingEnabled = false;
      ctx.drawImage(hit.c, 0, 0, hit.c.width, hit.c.height, b.x, b.y, b.w, b.h);
      break;
    }
    case 'text': {
      const size = o.size ?? 24;
      ctx.font = `600 ${size}px ${FONT}`; ctx.textBaseline = 'top';
      // a thin light edge keeps the words readable on any screenshot
      ctx.lineWidth = Math.max(2, size / 8); ctx.strokeStyle = isDark(o.color) ? 'rgba(255,255,255,.9)' : 'rgba(0,0,0,.75)';
      (o.text ?? '').split('\n').forEach((line, i) => {
        const y = o.y1 + size * 0.15 + i * size * 1.2;
        ctx.strokeText(line, o.x1 + size * 0.25, y); ctx.fillText(line, o.x1 + size * 0.25, y);
      });
      break;
    }
    case 'step': {
      const r = o.size ?? 16;
      ctx.beginPath(); ctx.arc(o.x1, o.y1, r, 0, Math.PI * 2); ctx.fill();
      ctx.lineWidth = Math.max(1.5, r / 9); ctx.strokeStyle = '#fff'; ctx.stroke();
      ctx.fillStyle = isDark(o.color) ? '#fff' : '#1c1f22';
      ctx.font = `700 ${Math.round(r * 1.1)}px ${FONT}`; ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
      ctx.fillText(String(o.n ?? 1), o.x1, o.y1 + r * 0.06);
      break;
    }
  }
  ctx.restore();
}

export function isDark(hex: string) {
  const n = parseInt(hex.slice(1), 16), r = n >> 16, g = (n >> 8) & 255, b = n & 255;
  return r * 0.299 + g * 0.587 + b * 0.114 < 160;
}

const distToSeg = (px: number, py: number, x1: number, y1: number, x2: number, y2: number) => {
  const dx = x2 - x1, dy = y2 - y1, l = dx * dx + dy * dy;
  const t = l ? Math.max(0, Math.min(1, ((px - x1) * dx + (py - y1) * dy) / l)) : 0;
  return Math.hypot(px - (x1 + t * dx), py - (y1 + t * dy));
};

/** The topmost mark under the point; slop is in picture pixels. */
export function hit(objs: Obj[], x: number, y: number, slop: number) {
  for (let i = objs.length - 1; i >= 0; i--) {
    const o = objs[i];
    if (isLine(o.kind)) { if (distToSeg(x, y, o.x1, o.y1, o.x2, o.y2) <= o.width / 2 + slop) return o; continue; }
    if (o.kind === 'step') { if (Math.hypot(x - o.x1, y - o.y1) <= (o.size ?? 16) + slop) return o; continue; }
    const b = box(o);
    // outlined shapes are picked up by their line, so things inside them stay reachable
    if (o.kind === 'rect' || o.kind === 'ellipse') {
      const edge = o.width / 2 + slop;
      if (o.kind === 'rect') {
        const inOuter = x >= b.x - edge && x <= b.x + b.w + edge && y >= b.y - edge && y <= b.y + b.h + edge;
        const inInner = x > b.x + edge && x < b.x + b.w - edge && y > b.y + edge && y < b.y + b.h - edge;
        if (inOuter && !inInner) return o;
      } else {
        const rx = b.w / 2, ry = b.h / 2, cx = b.x + rx, cy = b.y + ry;
        const d = Math.hypot((x - cx) / Math.max(1, rx), (y - cy) / Math.max(1, ry));
        if (Math.abs(d - 1) * Math.min(rx, ry) <= edge) return o;
      }
      continue;
    }
    if (x >= b.x - slop && x <= b.x + b.w + slop && y >= b.y - slop && y <= b.y + b.h + slop) return o;
  }
  return null;
}

/** The handles a selected mark can be dragged by: line ends, or box corners. */
export function handles(o: Obj): { id: string; x: number; y: number }[] {
  if (isLine(o.kind)) return [{ id: 'p1', x: o.x1, y: o.y1 }, { id: 'p2', x: o.x2, y: o.y2 }];
  if (isBoxy(o.kind)) { const b = box(o); return [{ id: 'nw', x: b.x, y: b.y }, { id: 'ne', x: b.x + b.w, y: b.y }, { id: 'sw', x: b.x, y: b.y + b.h }, { id: 'se', x: b.x + b.w, y: b.y + b.h }]; }
  return [];
}

export function dragHandle(o: Obj, id: string, x: number, y: number) {
  if (id === 'p1') { o.x1 = x; o.y1 = y; return; }
  if (id === 'p2') { o.x2 = x; o.y2 = y; return; }
  const b = box(o);
  let l = b.x, t = b.y, r = b.x + b.w, btm = b.y + b.h;
  if (id.includes('w')) l = x; if (id.includes('e')) r = x;
  if (id.includes('n')) t = y; if (id.includes('s')) btm = y;
  o.x1 = l; o.y1 = t; o.x2 = r; o.y2 = btm;
}

export const clone = (objs: Obj[]) => objs.map((o) => ({ ...o }));
