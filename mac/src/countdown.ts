// The delay before a recording starts, shown over what will be recorded. Click starts at once, Esc cancels.
import { el, xl } from './api';

export default function countdown(arg?: string) {
  let n = Math.max(1, Number(arg) || 3);
  const num = el('div', { cls: 'n' }, String(n));
  const root = document.getElementById('root')!;
  root.append(el('div', { cls: 'countdown' }, num, el('div', { cls: 'sub' }, 'Click to start now  ·  Esc cancels')));
  const t = setInterval(() => {
    n--;
    if (n <= 0) { clearInterval(t); xl.countdownEnd(true); return; }
    num.textContent = String(n);
  }, 1000);
  root.onclick = () => { clearInterval(t); xl.countdownEnd(true); };
  window.onkeydown = (e) => { if (e.key === 'Escape') { clearInterval(t); xl.countdownEnd(false); } };
  window.focus();
}
