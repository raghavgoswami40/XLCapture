// One page, several windows: the part after # says which one this is.
import './styles.css';
import './hub.css';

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
(pages[view] ?? pages.home)().then((m) => m.default(arg));
