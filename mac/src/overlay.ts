// Laid over every screen before a video: drag an area, or click to record the whole screen. Esc cancels.
import { el, xl } from './api';

export default function overlay(arg?: string) {
  const displayId = Number(arg);
  const root = document.getElementById('root')!;
  const sel = el('div', { cls: 'sel' });
  const size = el('div', { cls: 'size' });
  const session = location.hash.split(':')[2] === 'session';
  const help = session
    ? el('div', { cls: 'help' }, el('b', {}, 'Drag to choose what to record'), el('br'), 'Click anywhere to record this whole screen  ·  Esc cancels', el('br'), 'Then use your app: each click becomes a numbered step')
    : el('div', { cls: 'help' }, el('b', {}, 'Drag to choose the area to record'), el('br'), 'Click to record this whole screen  ·  Esc cancels');
  const layer = el('div', { cls: 'overlay' }, help);
  root.append(layer);
  let start: { x: number; y: number } | null = null;
  let rect = { x: 0, y: 0, width: 0, height: 0 };

  layer.onmousedown = (e) => {
    if (e.button !== 0) return;
    start = { x: e.clientX, y: e.clientY };
    help.remove(); layer.classList.add('dragging'); layer.append(sel, size);
    move(e);
  };
  const move = (e: MouseEvent) => {
    if (!start) return;
    const x = Math.min(start.x, e.clientX), y = Math.min(start.y, e.clientY);
    rect = { x: Math.round(x), y: Math.round(y), width: Math.round(Math.abs(e.clientX - start.x)), height: Math.round(Math.abs(e.clientY - start.y)) };
    Object.assign(sel.style, { left: `${rect.x}px`, top: `${rect.y}px`, width: `${rect.width}px`, height: `${rect.height}px` });
    Object.assign(size.style, { left: `${rect.x}px`, top: `${rect.y}px` });
    size.textContent = `${rect.width} × ${rect.height}`;
  };
  window.onmousemove = move;
  window.onmouseup = () => {
    if (!start) return;
    start = null;
    xl.overlayDone({ displayId, rect: rect.width >= 16 && rect.height >= 16 ? rect : null });
  };
  window.onkeydown = (e) => { if (e.key === 'Escape') xl.overlayCancel(); };
  window.focus();
}
