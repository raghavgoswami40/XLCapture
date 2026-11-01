// The dashed line around the area being recorded.
import { el } from './api';

export default function frame() {
  document.getElementById('root')!.append(el('div', { cls: 'frame' }));
}
