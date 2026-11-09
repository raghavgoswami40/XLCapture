// A small form in a window of its own over the page: a few text, choice or number fields, and OK / Cancel. Resolves with the values, or null.
import { el } from './api';

export type Field =
  | { label: string; kind: 'text'; value: string; hint?: string }
  | { label: string; kind: 'choice'; choices: string[]; value: string }
  | { label: string; kind: 'int'; value: number; min: number; max: number };

export function form(title: string, ok: string, fields: Field[]): Promise<Record<string, string | number> | null> {
  return new Promise((resolve) => {
    const inputs = new Map<string, HTMLInputElement | HTMLSelectElement>();
    const body = el('div', { cls: 'dform' });
    for (const f of fields) {
      let c: HTMLInputElement | HTMLSelectElement;
      if (f.kind === 'choice') { c = el('select', { ariaLabel: f.label } as Partial<HTMLSelectElement>); for (const v of f.choices) c.append(el('option', { value: v, textContent: v, selected: v === f.value })); }
      else if (f.kind === 'int') c = el('input', { type: 'number', min: String(f.min), max: String(f.max), value: String(f.value), ariaLabel: f.label } as Partial<HTMLInputElement>);
      else c = el('input', { type: 'text', value: f.value, ariaLabel: f.label, spellcheck: false } as Partial<HTMLInputElement>);
      inputs.set(f.label, c);
      body.append(el('label', { cls: 'drow' }, el('span', {}, f.label), c));
    }
    const cancel = el('button', { cls: 'btn' }, 'Cancel'), go = el('button', { cls: 'btn primary' }, ok);
    const card = el('div', { cls: 'dcard', role: 'dialog', ariaLabel: title } as Partial<HTMLDivElement>, el('h4', {}, title), body, el('div', { cls: 'dbtns' }, cancel, go));
    const shade = el('div', { cls: 'dshade' }, card);
    const done = (v: Record<string, string | number> | null) => { document.removeEventListener('keydown', key, true); shade.remove(); resolve(v); };
    const submit = () => {
      const out: Record<string, string | number> = {};
      for (const f of fields) {
        const c = inputs.get(f.label)!;
        out[f.label] = f.kind === 'int' ? Math.max(f.min, Math.min(f.max, Math.round(Number(c.value)) || f.value)) : c.value;
      }
      done(out);
    };
    const key = (e: KeyboardEvent) => {
      if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); done(null); }
      else if (e.key === 'Enter' && (e.target as HTMLElement).tagName !== 'SELECT' && (e.target as HTMLElement).tagName !== 'BUTTON') { e.preventDefault(); e.stopPropagation(); submit(); }
    };
    cancel.onclick = () => done(null); go.onclick = submit;
    shade.onpointerdown = (e) => { if (e.target === shade) done(null); };
    document.addEventListener('keydown', key, true);
    document.body.append(shade);
    const first = body.querySelector<HTMLInputElement>('input'); (first ?? go).focus(); first?.select();
  });
}
