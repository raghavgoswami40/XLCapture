# XL-Capture for Mac

The Mac version of XL-Capture. It is a separate app from the Windows one (which is a Windows Forms program and cannot
run on macOS), built with Electron the same way as XL-PDF's Mac version, and it uses the same logo and look.

## Install on a Mac

`npm run dist:mac` writes two zips to `release\mac\`:

- `XL-Capture-1.4.0-mac-arm64.zip`: Macs with an Apple chip (M1 and later).
- `XL-Capture-1.4.0-mac-x64.zip`: Macs with an Intel chip. (Apple menu > About This Mac shows which you have.)

Unzip, right-click **Install XL-Capture.command** > Open. It copies the app into Applications, clears the
"downloaded" flag, signs it for that Mac and opens it. **READ ME FIRST.txt** in the zip has the same steps by hand and
the permissions macOS asks for (Screen Recording, then the microphone).

The app is not signed with an Apple Developer ID, so macOS needs that one-time step. After an update macOS may ask for
Screen Recording again.

## What it does

| Feature | Mac |
|---|---|
| Capture an area, a window (Space while choosing) or the full screen | Yes, with macOS's own screencapture tool |
| Delay, copy to clipboard, open in the editor, show the pointer | Yes |
| Shortcuts anywhere: ⌃⌥X area, ⌃⌥W window, ⌃⌥F full screen, ⌃⌥R record / stop | Yes |
| Menu-bar icon with every action | Yes |
| Record a video of the screen or a dragged area, with the microphone | Yes (MP4) |
| Countdown before recording, shown on what will be recorded | Yes |
| Recording panel: time, mic level, Pause/Resume, Start again, Cancel, Stop | Yes; on another screen when there is one, and kept out of the recording |
| Editor: arrow, rectangle, ellipse, line, highlight, text, numbered steps, blur, crop | Yes |
| Undo/redo, move and resize marks, Copy, Save, Save a copy | Yes |
| Marks stay movable after saving (kept in a hidden `.xl-capture` folder) | Yes |
| Recent captures along the bottom, Library grouped by day, Show in Finder, Move to Trash | Yes |
| Video editor: split into clips, trim, cut a part out, keep only a part, frame to picture | Yes; saved as a new file, the original is kept. Making it takes as long as the new video lasts |
| Video: transitions across a cut (fade, wipe, slide, zoom), centred on the cut, 1 s by default, drag the edge to change the length; the video trimmed off each clip is used | Yes, as in the Windows editor |
| Video: Zoom-n-Pan animations that end at the playhead, with the easing choices (exponential in-out, linear, ease in or out, smooth, bounce, spring) and a replica of the screen to drag, resize or click where it zooms | Yes |
| Cursor: XL-Capture draws the pointer, a highlight and click rings itself while recording (Cursor in the Video tab), keeps the pointer's path, and the editor can hide or resize the pointer and change or remove the highlight and rings | Yes. The recording is kept with a hidden pointer-free copy. If macOS will not leave its own pointer out of the picture, that pointer stays and only the highlight and rings can be changed |
| Sessions: record your clicks, typing and scrolling in other apps; each click becomes a numbered step with a screenshot | Yes. ⌃⌥S starts and stops it. Saved as a `.clicktrail` file the Windows app and ClickTrail open too |
| Session editor: screens and steps listed on the left, boxes and numbers you can drag on the screenshot, edit step text, add, delete, move, merge or split screens, Appearance (shapes, colours, step text), undo | Yes |
| Tasks: name several screens as a task (Task menu), rename, ungroup; a heading for each task in the list | Yes |
| Pick several screens or steps (Ctrl/Cmd or Shift + click) and delete them together; drag screens onto another task | Yes |
| Library: Select, Select all and Delete several captures at once | Yes |
| Share a session as a PowerPoint (a slide for each screen: the session name as the title, the task as the subtitle, then the screenshot as it looks under Appearance) or a PDF guide with the same pages | Yes |
| Light and dark mode (the sun / moon button; follows macOS until a choice is made) | Yes |
| Share a session: a copy only XL-Capture can open, a PNG for every screen, or a slide pack folder for the xlcapture-slides skill | Yes |
| System sound in recordings | No (macOS needs a separate audio driver for that) |
| Shapes and blur on videos, joining videos, the other tracks, effects and animated annotations of the Windows video editor | Not yet |
| Following a procedure, replaying a session, crop or paste in the session editor, OCR blur-all-text, FTP/email sharing | Not yet (Windows only) |

## Sessions on a Mac

Recording a session needs three permissions, in System Settings > Privacy & Security: **Screen & System Audio Recording**
(to take the screenshots), **Accessibility** (to see where you click and name the button, box or menu) and **Input Monitoring**
(to see clicks, scrolls and keys in other apps). Turn XL-Capture on in each, then quit and open it again. XL-Capture shows
which one is missing; without Accessibility the steps still record, but only as "Click here" until you edit them.

How it works: a hidden page watches each screen and keeps the last half second, so a step's screenshot is the screen just
before the click. A small helper (osascript, built into macOS) asks Accessibility what was under the pointer. Steps on the same
unchanged screen share one screenshot. The recording panel goes on another screen when there is one and is kept out of the pictures.

## Building and checking (on Windows, no Mac needed)

```
npm install
npm run app          # run it here
npm run dist:mac     # the two Mac zips
```

`XLCAP_TEST=1 npx electron .` runs the scripted check (`electron/devtest.cjs`): capture, marks, undo/redo, save and
reopen, crop, library, an area recording with pause, keep-a-part, a countdown and Cancel, with real mouse and key
events. It uses a temporary folder and writes `check.log` and pictures of each window there. On Windows a picture
is the whole screen; on a Mac it comes from screencapture.

Not tested on a real Mac yet (sessions most of all: the click listener, the Accessibility helper and the three permissions): the packages were checked for structure, permissions, links and Info.plist, and the app
was run and checked on Windows. The Mac-only parts (screencapture, the menu-bar template icon, macOS permission
prompts, keeping the panel out of the recording) need a first run on a MacBook. On macOS 15 and later, windows marked
"keep out of recordings" may still show up in screen recordings; the panel goes on another screen when there is one.
