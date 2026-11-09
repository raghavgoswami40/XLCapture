// One page, several windows: the part after # says which one this is.
import './styles.css';
import './hub.css';
import { initTheme } from './theme';

const [view, arg] = location.hash.slice(1).split(':');
document.documentElement.dataset.view = view;
document.documentElement.dataset.platform = window.xl?.platform ?? 'web';

const pages: Record<string, () => Promise<{ default: (arg?: string) => void }>> = {
  home: () => import('./home'),
  editor: () => import('./editor'),
  overlay: () => import('./overlay'),
  countdown: () => import('./countdown'),
  panel: () => import('./panel'),
  frame: () => import('./frame'),
  grab: () => import('./grabber'),
};
const dressed = ['home', 'editor', undefined].includes(view) || !(view in pages);      // the capture and editor windows follow light / dark; the overlays and the recording panel stay as they are
if (dressed) void initTheme();
(pages[view] ?? pages.home)().then((m) => m.default(arg));
