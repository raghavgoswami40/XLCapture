// Light and dark: one choice for the whole app, made from any window (the sun / moon button) and remembered. Until a choice is made the
// Mac's own setting (System Settings > Appearance) decides. The colours are the variables in styles.css; this only sets data-theme.
import { el, xl } from './api';
import { icon } from './icons';

const dark = (t: string) => t === 'dark' || (t !== 'light' && matchMedia('(prefers-color-scheme: dark)').matches);
let choice: string = 'system';
const buttons = new Set<HTMLButtonElement>();

function apply() {
  const d = dark(choice);
  document.documentElement.dataset.theme = d ? 'dark' : 'light';
  for (const b of buttons) {
    b.replaceChildren(icon(d ? 'sun' : 'moon', 17));
    b.title = d ? 'Switch to light mode' : 'Switch to dark mode'; b.ariaLabel = b.title;
  }
}

/** call once when a page opens: shows the saved choice, and follows it when another window changes it */
export async function initTheme() {
  try { choice = (await xl.settings()).theme ?? 'system'; } catch { /* the page stays light */ }
  apply();
  matchMedia('(prefers-color-scheme: dark)').addEventListener('change', apply);
  xl.onSettingsChanged(async () => { choice = (await xl.settings()).theme ?? 'system'; apply(); });
}

/** the sun / moon button */
export function themeButton(cls = 'btn icon quiet') {
  const b = el('button', { cls }) as HTMLButtonElement;
  b.onclick = async () => { choice = dark(choice) ? 'light' : 'dark'; await xl.setSettings({ theme: choice as 'light' | 'dark' }); apply(); };
  buttons.add(b); apply();
  return b;
}
