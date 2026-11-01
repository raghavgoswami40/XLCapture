// The recording panel: it records (screen, or an area of it, plus the microphone) and holds Pause, Stop, Start again
// and Cancel. The app keeps this window out of the recording and puts it on another screen when there is one.
import { el, xl } from './api';
import { icon } from './icons';

const MIMES = ['video/mp4;codecs=avc1.640028,mp4a.40.2', 'video/mp4;codecs=avc1,mp4a.40.2', 'video/mp4;codecs=avc1,opus', 'video/mp4', 'video/webm;codecs=vp9,opus', 'video/webm'];

// the panel while a session records: the steps so far, Pause, Start again, Cancel and Stop
async function sessionPanel() {
  const root = document.getElementById('root')!;
  const count = el('span', { cls: 't', css: 'min-width:0;font-size:13px;font-family:inherit' }, 'Recording');
  const last = el('span', { cls: 'msg', css: 'white-space:nowrap;overflow:hidden;text-overflow:ellipsis;max-width:120px' });
  const pauseBtn = el('button', { cls: 'pbtn', title: 'Pause: clicks are not recorded' }, icon('pause', 16));
  const againBtn = el('button', { cls: 'pbtn', title: 'Start again: throw away the steps so far' }, icon('restart', 16));
  const cancelBtn = el('button', { cls: 'pbtn', title: 'Cancel: throw this recording away' }, icon('close', 16));
  const stopBtn = el('button', { cls: 'pbtn stop', title: 'Stop and open the session' }, icon('stop', 14), 'Stop');
  const box = el('div', { cls: 'panel' }, el('span', { cls: 'dot' }), count, last, el('span', { cls: 'grow' }), pauseBtn, againBtn, cancelBtn, stopBtn);
  root.append(box);
  const show = (s: { count: number; paused: boolean; last: string }) => {
    count.textContent = `${s.paused ? 'Paused' : 'Recording'} · ${s.count} ${s.count === 1 ? 'step' : 'steps'}`;
    last.textContent = s.last; box.classList.toggle('paused', s.paused);
    pauseBtn.replaceChildren(icon(s.paused ? 'play' : 'pause', 16)); pauseBtn.title = s.paused ? 'Resume' : 'Pause: clicks are not recorded';
  };
  pauseBtn.onclick = () => xl.sessionCmd('pause'); againBtn.onclick = () => xl.sessionCmd('restart');
  cancelBtn.onclick = () => xl.sessionCmd('cancel'); stopBtn.onclick = () => { stopBtn.disabled = true; xl.sessionCmd('stop'); };
  xl.onSessionState(show);
  const s = await xl.sessionState(); if (s) show(s);
}

export default async function panel(arg?: string) {
  if (arg === 'session') return sessionPanel();
  const info = await xl.recInfo();
  if (!info) { xl.closeMe(); return; }
  const root = document.getElementById('root')!;
  const time = el('span', { cls: 't' }, '0:00');
  const lvlBar = el('i');
  const msg = el('span', { cls: 'msg' });
  const pauseBtn = el('button', { cls: 'pbtn', title: 'Pause' }, icon('pause', 16));
  const stopBtn = el('button', { cls: 'pbtn stop', title: 'Stop and open in the editor' }, icon('stop', 14), 'Stop');
  const againBtn = el('button', { cls: 'pbtn', title: 'Start again' }, icon('restart', 16));
  const cancelBtn = el('button', { cls: 'pbtn', title: 'Cancel: throw this recording away' }, icon('close', 16));
  const box = el('div', { cls: 'panel' }, el('span', { cls: 'dot' }), time, info.mic ? el('span', { cls: 'lvl', title: 'Microphone level' }, lvlBar) : null, msg, el('span', { cls: 'grow' }), pauseBtn, againBtn, cancelBtn, stopBtn);
  root.append(box);

  let screenStream: MediaStream | null = null, micStream: MediaStream | null = null;
  let recorder: MediaRecorder | null = null, chunks: Blob[] = [];
  let tick = 0, drawTimer = 0, elapsed = 0, since = 0, paused = false, discard = false;
  const mime = MIMES.find((m) => MediaRecorder.isTypeSupported(m)) ?? '';
  const ext = mime.startsWith('video/mp4') ? 'mp4' : 'webm';

  // the screen, cropped to the area when one was chosen
  try {
    screenStream = await navigator.mediaDevices.getDisplayMedia({ video: { frameRate: { ideal: 30, max: 30 } }, audio: false });
  } catch (e) {
    msg.textContent = 'The screen could not be recorded. Allow XL-Capture under Screen Recording in System Settings.';
    stopBtn.disabled = pauseBtn.disabled = againBtn.disabled = true;
    return;
  }
  if (info.mic) {
    try { micStream = await navigator.mediaDevices.getUserMedia({ audio: info.micId ? { deviceId: { exact: info.micId } } : true }); }
    catch { msg.textContent = 'No microphone'; }
  }

  let videoTrack = screenStream.getVideoTracks()[0];
  if (info.rect) {
    const v = el('video', { muted: true, playsInline: true });
    v.srcObject = screenStream;
    await v.play();
    await new Promise<void>((r) => (v.videoWidth ? r() : v.addEventListener('loadedmetadata', () => r(), { once: true })));
    const sx = v.videoWidth / info.bounds.width, sy = v.videoHeight / info.bounds.height;
    const src = { x: Math.round(info.rect.x * sx), y: Math.round(info.rect.y * sy), w: Math.round(info.rect.width * sx), h: Math.round(info.rect.height * sy) };
    const canvas = el('canvas', { width: src.w & ~1, height: src.h & ~1 });
    const ctx = canvas.getContext('2d', { alpha: false })!;
    const draw = () => ctx.drawImage(v, src.x, src.y, canvas.width, canvas.height, 0, 0, canvas.width, canvas.height);
    draw();
    drawTimer = window.setInterval(draw, 1000 / 30);
    videoTrack = canvas.captureStream(30).getVideoTracks()[0];
  }
  const tracks: MediaStreamTrack[] = [videoTrack];
  if (micStream) {
    tracks.push(...micStream.getAudioTracks());
    const ac = new AudioContext(), an = ac.createAnalyser(); an.fftSize = 512;
    ac.createMediaStreamSource(micStream).connect(an);
    const buf = new Uint8Array(an.fftSize);
    setInterval(() => { an.getByteTimeDomainData(buf); let peak = 0; for (const b of buf) peak = Math.max(peak, Math.abs(b - 128)); lvlBar.style.width = `${Math.min(100, (peak / 128) * 160)}%`; }, 80);
  }
  const stream = new MediaStream(tracks);

  const show = () => {
    const t = Math.floor((elapsed + (paused || !since ? 0 : performance.now() - since)) / 1000);
    time.textContent = `${Math.floor(t / 60)}:${String(t % 60).padStart(2, '0')}`;
  };
  const begin = () => {
    chunks = []; elapsed = 0; paused = false; discard = false; box.classList.remove('paused');
    recorder = new MediaRecorder(stream, { mimeType: mime || undefined, videoBitsPerSecond: 8_000_000, audioBitsPerSecond: 128_000 });
    recorder.ondataavailable = (e) => { if (e.data.size) chunks.push(e.data); };
    recorder.onstop = finish;
    recorder.start(1000);
    since = performance.now();
    clearInterval(tick); tick = window.setInterval(show, 250); show();
    xl.recState('recording');
  };
  const finish = async () => {
    if (discard) return;
    clearInterval(tick); clearInterval(drawTimer);
    for (const t of [...(screenStream?.getTracks() ?? []), ...(micStream?.getTracks() ?? []), videoTrack]) t.stop();
    msg.textContent = 'Saving...';
    pauseBtn.disabled = stopBtn.disabled = againBtn.disabled = cancelBtn.disabled = true;
    const blob = new Blob(chunks, { type: mime || 'video/webm' });
    await xl.recSave({ bytes: new Uint8Array(await blob.arrayBuffer()), ext });
  };
  const stop = () => { if (recorder && recorder.state !== 'inactive') recorder.stop(); };
  const togglePause = () => {
    if (!recorder) return;
    if (!paused) { recorder.pause(); elapsed += performance.now() - since; paused = true; box.classList.add('paused'); pauseBtn.replaceChildren(icon('play', 16)); pauseBtn.title = 'Resume'; xl.recState('paused'); }
    else { recorder.resume(); since = performance.now(); paused = false; box.classList.remove('paused'); pauseBtn.replaceChildren(icon('pause', 16)); pauseBtn.title = 'Pause'; xl.recState('recording'); }
    show();
  };
  const again = () => { if (!recorder) return; discard = true; recorder.onstop = null; if (recorder.state !== 'inactive') recorder.stop(); pauseBtn.replaceChildren(icon('pause', 16)); begin(); };
  const cancel = () => {
    if (elapsed + (paused ? 0 : performance.now() - since) > 5000 && !confirm('Throw this recording away?')) return;
    discard = true; if (recorder && recorder.state !== 'inactive') recorder.stop();
    for (const t of [...(screenStream?.getTracks() ?? []), ...(micStream?.getTracks() ?? [])]) t.stop();
    xl.recCancel();
  };

  pauseBtn.onclick = togglePause; stopBtn.onclick = stop; againBtn.onclick = again; cancelBtn.onclick = cancel;
  xl.onRecCommand((c) => (c === 'stop' ? stop() : c === 'pause' ? togglePause() : c === 'cancel' ? cancel() : null));
  // the screen share ends by itself if the display goes away
  screenStream.getVideoTracks()[0].addEventListener('ended', stop);
  begin();
}
