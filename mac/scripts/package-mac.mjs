// Builds XL-Capture for macOS on any computer, Windows included.
//
// electron-builder can only make a Mac app on a Mac, because a Mac app is full of symbolic links that Windows cannot
// create. This script avoids the problem by never extracting anything: it reads Electron's official macOS zip as a zip,
// copies every entry with its permissions and links intact, and swaps in XL-Capture's own code, icon and Info.plist.
//
// Usage: npm run build && node scripts/package-mac.mjs [arm64] [x64]
import { createRequire } from 'node:module';
import { cpSync, existsSync, mkdirSync, readdirSync, readFileSync, rmSync, statSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';

const require = createRequire(import.meta.url);
const JSZip = require('jszip');
const asar = require('@electron/asar');
const plist = require('plist');
const { downloadArtifact } = await import('@electron/get');

const root = process.cwd();
const pkg = JSON.parse(readFileSync(path.join(root, 'package.json'), 'utf8'));
const electronVersion = JSON.parse(readFileSync(path.join(root, 'node_modules/electron/package.json'), 'utf8')).version;
const archs = process.argv.slice(2).length ? process.argv.slice(2) : ['arm64', 'x64'];
const APP = 'XL-Capture.app';
const out = path.join(root, 'release', 'mac');
mkdirSync(out, { recursive: true });

const FILE = 0o100644;
const DIR = 0o040755;
const LINK = 0o120000;

// ---- the app's own code, as app.asar. Session recording uses uiohook-napi, a native module: only the build for this kind of Mac
// goes in, and the .node file is kept outside the archive (app.asar.unpacked) because macOS cannot load code from inside it.
async function buildAsar(arch) {
  const stage = path.join(tmpdir(), 'xlcapture-mac-stage-' + arch);
  rmSync(stage, { recursive: true, force: true });
  mkdirSync(stage, { recursive: true });
  cpSync(path.join(root, 'dist'), path.join(stage, 'dist'), { recursive: true });
  cpSync(path.join(root, 'electron'), path.join(stage, 'electron'), { recursive: true, filter: (f) => !f.endsWith('devtest.cjs') });
  for (const mod of ['uiohook-napi', 'node-gyp-build']) {
    cpSync(path.join(root, 'node_modules', mod), path.join(stage, 'node_modules', mod), {
      recursive: true,
      filter: (f) => {
        const seg = path.relative(path.join(root, 'node_modules', mod), f).split(path.sep);
        if (seg[0] === 'libuiohook' || seg[0] === 'src') return false;
        if (seg[0] === 'prebuilds' && seg[1] && seg[1] !== 'darwin-' + arch) return false;
        return true;
      },
    });
  }
  if (!existsSync(path.join(stage, 'node_modules/uiohook-napi/prebuilds/darwin-' + arch))) throw new Error('uiohook-napi has no build for darwin-' + arch);
  writeFileSync(
    path.join(stage, 'package.json'),
    JSON.stringify({ name: pkg.name, productName: pkg.productName, version: pkg.version, description: pkg.description, author: pkg.author, main: 'electron/main.cjs' }, null, 2),
  );
  const asarFile = path.join(tmpdir(), 'xlcapture-mac-app-' + arch + '.asar');
  rmSync(asarFile + '.unpacked', { recursive: true, force: true });
  await asar.createPackageWithOptions(stage, asarFile, { unpack: '*.node' });
  const unpacked = [];
  const walk = (dir) => { for (const n of readdirSync(dir)) { const p = path.join(dir, n); if (statSync(p).isDirectory()) walk(p); else unpacked.push([path.relative(asarFile + '.unpacked', p).split(path.sep).join('/'), readFileSync(p)]); } };
  if (existsSync(asarFile + '.unpacked')) walk(asarFile + '.unpacked');
  return { appAsar: readFileSync(asarFile), unpacked };
}

// ---- the app icon: PNG images wrapped in the .icns container
const icnsTypes = [['icp4', 16], ['icp5', 32], ['icp6', 64], ['ic07', 128], ['ic08', 256], ['ic09', 512], ['ic10', 1024]];
const chunks = icnsTypes.map(([type, size]) => {
  const data = readFileSync(path.join(root, 'build', 'png', `icon-${size}.png`));
  const head = Buffer.alloc(8);
  head.write(type, 0, 'ascii');
  head.writeUInt32BE(8 + data.length, 4);
  return Buffer.concat([head, data]);
});
const icnsHead = Buffer.alloc(8);
icnsHead.write('icns', 0, 'ascii');
icnsHead.writeUInt32BE(8 + chunks.reduce((n, c) => n + c.length, 0), 4);
const icns = Buffer.concat([icnsHead, ...chunks]);

// ---- text for people installing on a Mac
const installCommand = `#!/bin/bash
# Installs XL-Capture: copies it into Applications and clears the "downloaded from the internet" flag.
cd "$(dirname "$0")" || exit 1
APP="${APP}"
if [ ! -d "$APP" ]; then
  echo "${APP} was not found next to this file."
  read -n 1 -s -r -p "Press any key to close."
  exit 1
fi
DEST="/Applications"
if [ ! -w "$DEST" ]; then
  DEST="$HOME/Applications"
  mkdir -p "$DEST"
fi
echo "Installing XL-Capture into $DEST ..."
rm -rf "$DEST/$APP"
ditto "$APP" "$DEST/$APP" || exit 1
xattr -cr "$DEST/$APP"
if codesign --force --deep --sign - "$DEST/$APP" 2>/dev/null; then
  echo "Signed for this Mac."
else
  echo "Skipped signing."
fi
echo "Done. Opening XL-Capture ..."
open "$DEST/$APP"
`;

const readme = `XL-Capture ${pkg.version} for Mac
=========================

Which file you have
  XL-Capture-${pkg.version}-mac-arm64.zip   Macs with an Apple chip (M1, M2, M3, M4 and later)
  XL-Capture-${pkg.version}-mac-x64.zip     Macs with an Intel chip
  Not sure? Apple menu > About This Mac. "Chip: Apple M..." means arm64. "Processor: Intel..." means x64.

Install (easiest)
  1. Double-click the zip to unpack it.
  2. Right-click "Install XL-Capture.command" and choose Open, then Open again in the box that appears.
     (macOS asks because the app is not from the App Store. Right-click > Open is the way past it.)
  3. It copies XL-Capture into Applications and opens it.

Install (by hand)
  1. Drag XL-Capture.app into Applications.
  2. Open Terminal and paste this, then press Return:
       xattr -cr /Applications/XL-Capture.app && codesign --force --deep --sign - /Applications/XL-Capture.app
  3. Open XL-Capture from Applications or Launchpad.

If macOS still says the app "is damaged" or "cannot be opened", step 2 was missed: run that Terminal line once.

First time
  - XL-Capture lives in the menu bar (the brackets-and-X icon at the top right) and opens its capture window.
  - The first capture asks for Screen Recording permission: System Settings > Privacy & Security >
    Screen & System Audio Recording > turn on XL-Capture, then quit XL-Capture (menu bar icon > Quit) and open it again.
  - The first video with the microphone on asks for the microphone; click Allow.
  - Recording a session (the Sessions tab) also needs Accessibility and Input Monitoring: System Settings > Privacy & Security >
    Accessibility, and Input Monitoring > turn on XL-Capture in both, then quit and open XL-Capture again. These let it see
    where you click and name the button. Without them the steps are still recorded, but only as "Click here".
  - After reinstalling or updating, macOS may ask again (the app is signed for this Mac only).

Shortcuts (anywhere)
  Control+Option+X  capture an area (press Space to switch to a window)
  Control+Option+W  capture a window
  Control+Option+F  capture the full screen
  Control+Option+R  record a video; press it again to stop
  Control+Option+S  record a session (each click becomes a numbered step); press it again to stop

Captures are saved in Pictures > XL-Capture and open in the editor.
`;

// ---- one package for each kind of Mac
const sentinel = Buffer.from('dL7pKGdnNz796PbbjQWNKmHXBZaB9tsX');
const FUSES = ['RunAsNode', 'EnableCookieEncryption', 'EnableNodeOptionsEnvironmentVariable', 'EnableNodeCliInspectArguments', 'EnableEmbeddedAsarIntegrityValidation', 'OnlyLoadAppFromAsar', 'LoadBrowserProcessSpecificV8Snapshot', 'GrantFileProtocolExtraPrivileges'];

for (const arch of archs) {
  console.log(`\n== ${arch}: Electron ${electronVersion}`);
  const zipPath = await downloadArtifact({ version: electronVersion, platform: 'darwin', arch, artifactName: 'electron' });
  const src = await JSZip.loadAsync(readFileSync(zipPath));
  const dest = new JSZip();
  let links = 0;
  let files = 0;

  for (const [name, entry] of Object.entries(src.files)) {
    const mode = entry.unixPermissions ?? (entry.dir ? DIR : FILE);
    if ((mode & 0o170000) === LINK) links++;

    if (!name.startsWith('Electron.app/')) {
      // Licence files that travel with Electron.
      if (!entry.dir) dest.file(`Licenses/${name}`, await entry.async('uint8array'), { unixPermissions: mode, date: entry.date });
      continue;
    }
    let target = APP + name.slice('Electron.app'.length);
    if (target === `${APP}/Contents/Resources/default_app.asar`) continue;
    if (target === `${APP}/Contents/MacOS/Electron`) target = `${APP}/Contents/MacOS/XL-Capture`;
    if (target === `${APP}/Contents/Resources/electron.icns`) target = `${APP}/Contents/Resources/icon.icns`;

    if (target === `${APP}/Contents/Info.plist`) {
      const info = plist.parse(await entry.async('string'));
      delete info.ElectronAsarIntegrity;
      Object.assign(info, {
        CFBundleName: 'XL-Capture',
        CFBundleDisplayName: 'XL-Capture',
        CFBundleExecutable: 'XL-Capture',
        CFBundleIdentifier: 'com.xlyour.xlcapture',
        CFBundleShortVersionString: pkg.version,
        CFBundleVersion: pkg.version,
        CFBundleIconFile: 'icon.icns',
        NSHumanReadableCopyright: 'Copyright © XLYOUR',
        LSApplicationCategoryType: 'public.app-category.productivity',
        // what macOS shows when it asks for the microphone (video narration)
        NSMicrophoneUsageDescription: 'XL-Capture records your voice with screen recordings when the microphone is turned on.',
        NSCameraUsageDescription: 'XL-Capture does not use the camera.',
        // listed under Open With for pictures and videos, but not claimed as the default
        CFBundleDocumentTypes: [
          { CFBundleTypeName: 'Picture', CFBundleTypeRole: 'Editor', LSHandlerRank: 'Alternate', LSItemContentTypes: ['public.png', 'public.jpeg', 'com.compuserve.gif'] },
          { CFBundleTypeName: 'Video', CFBundleTypeRole: 'Viewer', LSHandlerRank: 'Alternate', LSItemContentTypes: ['public.mpeg-4', 'com.apple.quicktime-movie', 'org.webmproject.webm'] },
          { CFBundleTypeName: 'XL-Capture session', CFBundleTypeRole: 'Editor', LSHandlerRank: 'Alternate', CFBundleTypeExtensions: ['clicktrail', 'xlsession'] },
        ],
      });
      dest.file(target, plist.build(info), { unixPermissions: mode, date: entry.date });
      files++;
      continue;
    }
    if (target === `${APP}/Contents/Resources/icon.icns`) {
      dest.file(target, icns, { binary: true, unixPermissions: FILE, date: entry.date });
      files++;
      continue;
    }

    if (entry.dir) dest.file(target, null, { dir: true, unixPermissions: mode, date: entry.date, createFolders: false });
    else {
      dest.file(target, await entry.async('uint8array'), { binary: true, unixPermissions: mode, date: entry.date, createFolders: false });
      files++;
    }
  }

  const { appAsar, unpacked } = await buildAsar(arch);
  dest.file(`${APP}/Contents/Resources/app.asar`, appAsar, { binary: true, unixPermissions: FILE, createFolders: false });
  for (const [rel, data] of unpacked) dest.file(`${APP}/Contents/Resources/app.asar.unpacked/${rel}`, data, { binary: true, unixPermissions: 0o100755, createFolders: true });
  console.log('unpacked native files:', unpacked.map(([r]) => r).join(', ') || 'none');
  dest.file('Install XL-Capture.command', installCommand, { unixPermissions: 0o100755 });
  dest.file('READ ME FIRST.txt', readme, { unixPermissions: FILE });

  // Report how Electron's own security switches are set, because one of them needs extra data we do not supply.
  const fw = await src.file('Electron.app/Contents/Frameworks/Electron Framework.framework/Versions/A/Electron Framework').async('nodebuffer');
  const at = fw.indexOf(sentinel);
  if (at >= 0) {
    const states = [...fw.subarray(at + sentinel.length + 2, at + sentinel.length + 2 + fw[at + sentinel.length + 1])].map((b) => String.fromCharCode(b));
    console.log('fuses:', states.map((s, i) => `${FUSES[i] ?? `fuse${i}`}=${s === '1' ? 'on' : s === '0' ? 'off' : 'removed'}`).join(', '));
    if (states[4] === '1') throw new Error('Embedded asar integrity validation is on; the Mac package would need ElectronAsarIntegrity in Info.plist.');
  }

  const buf = await dest.generateAsync({ type: 'nodebuffer', platform: 'UNIX', compression: 'DEFLATE', compressionOptions: { level: 6 } });
  const file = path.join(out, `XL-Capture-${pkg.version}-mac-${arch}.zip`);
  writeFileSync(file, buf);
  console.log(`wrote ${file} (${(buf.length / 1048576).toFixed(1)} MB), ${files} files, ${links} symbolic links kept`);
}
