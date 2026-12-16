// What the app (electron/preload.cjs) offers the pages.
export interface Settings {
  folder: string; copy: boolean; editor: boolean; delay: number; cursor: boolean; mic: boolean; micId: string; videoDelay: number;
  tab: 'image' | 'video' | 'session'; sesTarget: 'pick' | 'all'; sesTyping: boolean; sesScroll: boolean; sesVideo: boolean; sesVideoMic: boolean; sesOpenIn: 'editor' | 'folder'; sesTemplate: string; sesDelay: number; theme: 'system' | 'light' | 'dark';
  vidCursor: boolean; vidHighlight: boolean; vidHighlightColor: string; vidClick: boolean; vidClickColor: string;
  keys: { area: string; window: string; screen: string; video: string; session: string }; mac: boolean; keysFailed: string[];
}
export interface Item { path: string; name: string; kind: 'image' | 'video' | 'session'; time: number; size: number; url: string; steps?: number; screens?: number; title?: string }

/** One step of a session, as saved in the file (the same field names the Windows app and ClickTrail use) */
/** a shape drawn on a screenshot (kept with the step it was drawn for, in the picture's own pixels): the same record the Windows app saves */
export interface Shape { kind: 'rect' | 'ellipse' | 'highlight' | 'arrow' | 'line'; x1: number; y1: number; x2: number; y2: number; color: string; width: number }
export interface Step {
  id: string; seq: number; breakBefore: boolean; kind: string; scrollDirection?: string | null; manual?: boolean; keyboard?: boolean; typed?: boolean; ts: number;
  x: number; y: number; box: { x: number; y: number; w: number; h: number }; vw: number; vh: number;
  url?: string; title?: string; label?: string; role?: string; task?: string; actionCode?: string; param?: string;
  stepText?: string; stepTextEdited?: boolean; boxEdited?: boolean; badgePos?: { x: number; y: number } | null; boxRound?: number; textPos?: { x: number; y: number } | null;
  crop?: { x: number; y: number; w: number; h: number } | null; frameFrom?: string; decor?: boolean; shapes?: Shape[];
  _f: boolean; _a: boolean; _c: boolean; _src?: { f?: string; a?: string; c?: string };
  [k: string]: unknown;
}
export interface SessionStyle {
  boxColor: string; stepColor: string; showBoxes: boolean; showNumbers: boolean; showText: boolean; textNumber: boolean; boxShape: 'rect' | 'rounded' | 'ellipse'; stepSize: number;
  textStyle: 'callout' | 'plain'; calloutColor: string; calloutOpacity: number; calloutShape?: string; textFont: string; textWeight: string; textSize: number; textColor: string; shapeColor?: string; shapeWidth?: number;
  [k: string]: unknown;
}
export interface SessionDoc { id: string; name: string; startedAt: number; style: SessionStyle; procedure: Record<string, unknown> | null; steps: Step[]; video?: string }
export interface RecInfo { displayId: number; bounds: { x: number; y: number; width: number; height: number }; rect: { x: number; y: number; width: number; height: number } | null; scale: number; mic: boolean; micId: string; cursor: boolean; highlight: boolean; highlightColor: string; clicks: boolean; clickColor: string }

export interface XL {
  platform: string;
  settings(): Promise<Settings>;
  setSettings(patch: Partial<Settings>): Promise<Settings>;
  chooseFolder(): Promise<string>;
  capture(mode: 'area' | 'window' | 'screen' | 'video' | 'session'): void;
  showEditor(): void;
  closeMe(): void;
  editorReady(): void;
  onOpen(fn: (paths: string[]) => void): () => void;
  onLibraryChanged(fn: () => void): () => void;
  library(): Promise<Item[]>;
  mediaUrl(p: string): Promise<string | null>;
  readFile(p: string): Promise<Uint8Array>;
  openDialog(): Promise<string[]>;
  trash(p: string): Promise<boolean>;
  trashMany(paths: string[]): Promise<number>;
  pickFile(req: { title: string; name: string; ext: string; label: string }): Promise<string | null>;
  writeFile(req: { path: string; bytes: Uint8Array }): Promise<string>;
  onSettingsChanged(fn: () => void): () => void;
  reveal(p: string): void;
  copyImage(bytes: Uint8Array): Promise<boolean>;
  loadProject(p: string): Promise<{ objects: unknown[]; original: Uint8Array } | null>;
  savePicture(req: { path: string | null; bytes: Uint8Array; original: Uint8Array | null; objects: unknown[]; saveAs?: boolean }): Promise<string | null>;
  newPicture(req: { bytes: Uint8Array; name?: string }): Promise<string>;
  saveVideo(req: { bytes: Uint8Array; from: string; ext: string }): Promise<string>;
  overlayDone(v: { displayId: number; rect: { x: number; y: number; width: number; height: number } | null }): void;
  overlayCancel(): void;
  countdownEnd(go: boolean): void;
  recInfo(): Promise<RecInfo | null>;
  recState(s: string): void;
  recCancel(): void;
  recSave(v: { bytes: Uint8Array; ext: string; cursor?: string | null }): Promise<string>;
  cursorStart(): Promise<boolean>;
  cursorNow(): Promise<{ x: number; y: number; down: boolean } | null>;
  cursorStop(): void;
  cleanChunk(bytes: Uint8Array): Promise<boolean>;
  cleanReset(): void;
  videoCursor(p: string): Promise<{ track: string; cleanUrl: string | null } | null>;
  onRecCommand(fn: (c: string) => void): () => void;
  sessionCmd(c: 'stop' | 'pause' | 'restart' | 'cancel'): void;
  sessionCursor(): Promise<{ x: number; y: number; down: boolean } | null>;
  sessionState(): Promise<{ count: number; paused: boolean; last: string } | null>;
  onSessionState(fn: (s: { count: number; paused: boolean; last: string }) => void): () => void;
  grabReady(v: { ok: boolean; w?: number; h?: number; error?: string; ended?: boolean }): void;
  grabReply(n: number, result: unknown): void;
  onGrabCommand(fn: (m: { n: number; cmd: string; [k: string]: any }) => void): void;
  sessionOpen(p: string): Promise<{ key: string; path: string; shared: boolean; doc: SessionDoc }>;
  sessionClose(key: string): void;
  sessionSave(req: { key: string; doc: SessionDoc }): Promise<string>;
  sessionShare(req: { key: string; doc: SessionDoc }): Promise<string | null>;
  exportFiles(req: { title: string; defaultName?: string; files: { name: string; bytes: Uint8Array | string }[] }): Promise<string | null>;
  chooseTemplate(): Promise<string>;
  copyTemplate(req: { dir: string; template: string }): Promise<string | null>;
}

declare global { interface Window { xl: XL } }
export const xl = window.xl;

/** "Control+Alt+X" as a Mac shows it: ⌃⌥X */
export const keyLabel = (accel: string, mac: boolean) =>
  mac ? accel.replace('Control+', '⌃').replace('Alt+', '⌥').replace('Shift+', '⇧').replace('CommandOrControl+', '⌘') : accel.replace(/\+/g, ' + ');

export const el = <K extends keyof HTMLElementTagNameMap>(tag: K, props: Partial<HTMLElementTagNameMap[K]> & { cls?: string; css?: string } = {}, ...kids: (Node | string | null | false)[]) => {
  const e = document.createElement(tag);
  const { cls, css, ...rest } = props as { cls?: string; css?: string };
  if (cls) e.className = cls;
  if (css) e.style.cssText = css;
  Object.assign(e, rest);
  for (const k of kids) if (k) e.append(k);
  return e;
};
