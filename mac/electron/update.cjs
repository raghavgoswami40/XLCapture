// Telling people when a newer XL-Capture is out (the same as the Windows app). The releases live on the App Hub SharePoint site, which needs a sign-in, so
// the app reads one small file instead: latest.json, kept on the App Hub and shared with "Anyone with the link". When it names a newer version, a notice
// offers to open the App Hub, where the person downloads the new Mac zip. What the file says is only shown, never run.
const { app, dialog, net, shell } = require('electron');

const APP_HUB = 'https://xlyour.sharepoint.com/sites/AppHub/SitePages/CollabHome.aspx';
const LATEST = '';      // the "Anyone with the link" share link to latest.json on the App Hub (empty: no automatic check)

const openAppHub = () => shell.openExternal(APP_HUB);
const parts = (v) => String(v).split('.').map((n) => parseInt(n, 10) || 0);
function newer(a, b) { const x = parts(a), y = parts(b); for (let i = 0; i < Math.max(x.length, y.length); i++) { const d = (x[i] ?? 0) - (y[i] ?? 0); if (d) return d > 0; } return false; }

async function read() {
  let url = LATEST;
  if (/sharepoint\.com/i.test(url) && !/download=1/i.test(url)) url += (url.includes('?') ? '&' : '?') + 'download=1';      // the file, not SharePoint's page about it
  const res = await net.fetch(url, { headers: { 'User-Agent': `XL-Capture/${app.getVersion()}` } });
  if (!res.ok) throw new Error(`the App Hub answered ${res.status}`);
  const text = await res.text(); if (text.length > 20000) throw new Error('the version file is too big');
  const d = JSON.parse(text);
  const version = String(d.version ?? '').trim(); if (!/^\d+(\.\d+){1,3}$/.test(version)) throw new Error('the version file has no version number');
  let notes = String(d.notes ?? ''); if (notes.length > 700) notes = notes.slice(0, 700) + '...';
  return { version, notes };
}

async function prompt(win, settings, save, version, notes) {
  const r = await dialog.showMessageBox(win ?? undefined, {
    type: 'info', buttons: ['Open the App Hub', 'Later', 'Skip this version'], defaultId: 0, cancelId: 1,
    message: `XL-Capture ${version} is available`,
    detail: `You have version ${app.getVersion()}. Download the new Mac zip from the App Hub (the ${version} folder): Apple chip or Intel. Your captures and settings are kept.${notes ? '\n\n' + notes : ''}`,
  });
  if (r.response === 0) openAppHub();
  else if (r.response === 2) { settings.updateSkip = version; save(); }
}

// once a day, a little after starting, quietly
function checkLater(settings, save) {
  if (!LATEST) return;
  setTimeout(async () => {
    const today = new Date().toISOString().slice(0, 10); if (settings.updateDay === today) return;
    try {
      const { version, notes } = await read(); settings.updateDay = today; save();
      if (newer(version, app.getVersion()) && version !== settings.updateSkip) prompt(null, settings, save, version, notes);
    } catch {}
  }, 20000);
}

// the menu's Check for updates
async function checkNow(win, settings, save) {
  if (!LATEST) { openAppHub(); return; }
  try {
    const { version, notes } = await read(); settings.updateDay = new Date().toISOString().slice(0, 10); save();
    if (newer(version, app.getVersion())) prompt(win, settings, save, version, notes);
    else dialog.showMessageBox(win ?? undefined, { type: 'info', message: `You have the latest version of XL-Capture (${app.getVersion()}).` });
  } catch (err) {
    const r = await dialog.showMessageBox(win ?? undefined, { type: 'info', buttons: ['Open the App Hub', 'Close'], defaultId: 0, cancelId: 1, message: 'XL-Capture could not find out about new versions.', detail: String(err && err.message || err) });
    if (r.response === 0) openAppHub();
  }
}

module.exports = { checkLater, checkNow, openAppHub, newer };
