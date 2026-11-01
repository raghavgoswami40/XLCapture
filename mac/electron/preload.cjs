// The only things the pages may ask of the app.
const { contextBridge, ipcRenderer } = require('electron');

const on = (channel) => (fn) => { const h = (_e, v) => fn(v); ipcRenderer.on(channel, h); return () => ipcRenderer.removeListener(channel, h); };

contextBridge.exposeInMainWorld('xl', {
  platform: process.platform,
  settings: () => ipcRenderer.invoke('settings:get'),
  setSettings: (patch) => ipcRenderer.invoke('settings:set', patch),
  chooseFolder: () => ipcRenderer.invoke('settings:choose-folder'),
  capture: (mode) => ipcRenderer.send('capture', mode),
  showEditor: () => ipcRenderer.send('show-editor'),
  closeMe: () => ipcRenderer.send('close-me'),

  editorReady: () => ipcRenderer.send('editor:ready'),
  onOpen: on('editor:open'),
  onLibraryChanged: on('library:changed'),
  library: () => ipcRenderer.invoke('library:list'),
  mediaUrl: (p) => ipcRenderer.invoke('media-url', p),
  readFile: (p) => ipcRenderer.invoke('file:read', p),
  openDialog: () => ipcRenderer.invoke('file:open-dialog'),
  trash: (p) => ipcRenderer.invoke('file:trash', p),
  reveal: (p) => ipcRenderer.send('file:reveal', p),
  copyImage: (bytes) => ipcRenderer.invoke('clipboard:image', bytes),
  loadProject: (p) => ipcRenderer.invoke('project:load', p),
  savePicture: (req) => ipcRenderer.invoke('picture:save', req),
  newPicture: (req) => ipcRenderer.invoke('picture:new', req),
  saveVideo: (req) => ipcRenderer.invoke('video:save', req),

  overlayDone: (v) => ipcRenderer.send('overlay:done', v),
  overlayCancel: () => ipcRenderer.send('overlay:cancel'),
  countdownEnd: (go) => ipcRenderer.send('countdown:end', go),
  recInfo: () => ipcRenderer.invoke('rec:info'),
  recState: (s) => ipcRenderer.send('rec:state', s),
  recCancel: () => ipcRenderer.send('rec:cancel'),
  recSave: (v) => ipcRenderer.invoke('rec:save', v),
  onRecCommand: on('rec:command'),

  // sessions: the recording panel, the hidden page that watches a screen, and the session editor
  sessionCmd: (c) => ipcRenderer.send('session:cmd', c),
  sessionState: () => ipcRenderer.invoke('session:state'),
  onSessionState: on('session:state'),
  grabReady: (v) => ipcRenderer.send('grab:ready', v),
  grabReply: (n, result) => ipcRenderer.send('grab:reply', { n, result }),
  onGrabCommand: (fn) => ipcRenderer.on('grab:cmd', (_e, m) => fn(m)),
  sessionOpen: (p) => ipcRenderer.invoke('session:open', p),
  sessionClose: (key) => ipcRenderer.send('session:close', key),
  sessionSave: (req) => ipcRenderer.invoke('session:save', req),
  sessionShare: (req) => ipcRenderer.invoke('session:share', req),
  exportFiles: (req) => ipcRenderer.invoke('session:export-files', req),
  chooseTemplate: () => ipcRenderer.invoke('session:choose-template'),
  copyTemplate: (req) => ipcRenderer.invoke('session:copy-template', req),
});
