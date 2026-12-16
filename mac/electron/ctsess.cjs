// A session file, the same layout the Windows app and ClickTrail use:
//   8 bytes "CTSESS01" | 4 bytes header length (little endian) | UTF-8 JSON header | screenshots appended one after another.
// The header lists one record per step; a record's "_blobs" says where its pictures sit after the header.
// A shared session (.xlsession) is the same file, encrypted and signed with a key built into XL-Capture, so it opens only there.
const fs = require('node:fs');
const crypto = require('node:crypto');

const MAGIC = Buffer.from('CTSESS01', 'ascii');
const SHARE_MAGIC = Buffer.from('XLCSHR01', 'ascii');
const EXT = '.clicktrail', SHARE_EXT = '.xlsession';
const isSessionFile = (p) => /\.(clicktrail|xlsession)$/i.test(p);

// ---- shared (encrypted) copies
let keys = null;
const derive = (purpose) => crypto.pbkdf2Sync(`XLYOUR.XLCapture.shared-session.v1:${purpose}`, 'xlcapture-share-salt', 20000, 32, 'sha1');
const shareKeys = () => (keys ??= { enc: derive('enc'), mac: derive('mac') });
const hmac = (data) => crypto.createHmac('sha256', shareKeys().mac).update(data).digest();

function protect(plain) {
  const iv = crypto.randomBytes(16);
  const c = crypto.createCipheriv('aes-256-cbc', shareKeys().enc, iv);
  const body = Buffer.concat([iv, c.update(plain), c.final()]);
  return Buffer.concat([SHARE_MAGIC, body, hmac(body)]);
}
function unprotect(all) {
  if (all.length < SHARE_MAGIC.length + 16 + 16 + 32) throw new Error('This shared session is incomplete or damaged.');
  if (!all.subarray(0, SHARE_MAGIC.length).equals(SHARE_MAGIC)) throw new Error('This is not a session shared from XL-Capture.');
  const body = all.subarray(SHARE_MAGIC.length, all.length - 32), mac = all.subarray(all.length - 32);
  if (!crypto.timingSafeEqual(mac, hmac(body))) throw new Error('This shared session was changed or is damaged, so XL-Capture will not open it.');
  const d = crypto.createDecipheriv('aes-256-cbc', shareKeys().enc, body.subarray(0, 16));
  return Buffer.concat([d.update(body.subarray(16)), d.final()]);
}

// ---- reading
// doc: { id, name, startedAt (ms), style, procedure, steps: [{ rec, frame, afterFrame, customFrame }] }
// rec is the step's record as saved (without _blobs); the pictures are Buffers beside it.
function parse(buf, withBlobs = true) {
  if (buf.length >= 8 && buf.subarray(0, 8).equals(SHARE_MAGIC)) buf = unprotect(buf);
  if (buf.length < 12 || !buf.subarray(0, 8).equals(MAGIC)) throw new Error('This is not a session file.');
  const len = buf.readUInt32LE(8);
  if (12 + len > buf.length) throw new Error('This session file is incomplete or damaged.');
  const header = JSON.parse(buf.subarray(12, 12 + len).toString('utf8'));
  if (!header.session || !Array.isArray(header.records)) throw new Error('This is not a session file.');
  const base = 12 + len;
  const blob = (ref) => {
    if (!ref || !withBlobs) return null;
    if (ref.offset < 0 || ref.size <= 0 || base + ref.offset + ref.size > buf.length) throw new Error('This session file is incomplete or damaged (a screenshot is missing).');
    return Buffer.from(buf.subarray(base + ref.offset, base + ref.offset + ref.size));
  };
  const steps = header.records.map((rec) => {
    const bl = rec._blobs ?? {};
    const s = { rec: { ...rec }, frame: blob(bl.frame), afterFrame: blob(bl.afterFrame), customFrame: blob(bl.customFrame) };
    delete s.rec._blobs;
    return s;
  });
  return { id: String(header.session.id ?? ''), name: header.session.name ?? '', startedAt: header.session.startedAt ?? Date.now(), style: header.style ?? {}, procedure: header.procedure ?? null, video: typeof header.video === 'string' ? header.video : '', steps, producer: header.producer };
}
const load = (p) => parse(fs.readFileSync(p));

// the first picture, for a thumbnail: reads only the header and the one picture
function firstPicture(p) {
  const fd = fs.openSync(p, 'r');
  try {
    const head = Buffer.alloc(12); fs.readSync(fd, head, 0, 12, 0);
    if (!head.subarray(0, 8).equals(MAGIC)) return null;                // a shared copy is encrypted: no thumbnail
    const len = head.readUInt32LE(8), hb = Buffer.alloc(len); fs.readSync(fd, hb, 0, len, 12);
    const header = JSON.parse(hb.toString('utf8'));
    for (const r of header.records) {
      const ref = r._blobs?.customFrame ?? r._blobs?.frame; if (!ref) continue;
      const out = Buffer.alloc(ref.size); fs.readSync(fd, out, 0, ref.size, 12 + len + ref.offset);
      return { bytes: out, steps: header.records.length, screens: header.records.filter((x) => x.breakBefore).length, name: header.session.name };
    }
    return { bytes: null, steps: header.records.length, screens: 0, name: header.session.name };
  } finally { fs.closeSync(fd); }
}
function summary(p) {
  const fd = fs.openSync(p, 'r');
  try {
    const head = Buffer.alloc(12); fs.readSync(fd, head, 0, 12, 0);
    if (!head.subarray(0, 8).equals(MAGIC)) return null;
    const len = head.readUInt32LE(8), hb = Buffer.alloc(len); fs.readSync(fd, hb, 0, len, 12);
    const h = JSON.parse(hb.toString('utf8'));
    return { name: h.session.name, steps: h.records.length, screens: h.records.filter((x) => x.breakBefore).length };
  } catch { return null; } finally { fs.closeSync(fd); }
}

// ---- writing
const isJpeg = (b) => b.length > 1 && b[0] === 0xff && b[1] === 0xd8;
function serialize(doc, shared) {
  const blobs = []; let offset = 0;
  const add = (b) => { const r = { offset, size: b.length, type: isJpeg(b) ? 'image/jpeg' : 'image/png' }; blobs.push(b); offset += b.length; return r; };
  const records = doc.steps.map((st, i) => {
    const r = { ...st.rec };
    const seq = i + 1;
    r.seq = seq; r.order = seq; r.sessionId = doc.id; r.id = r.id || `${doc.id}_${String(seq).padStart(5, '0')}`;
    if (i === 0) r.breakBefore = true;
    r.late = false; r.captureError = '';
    const bl = {};
    if (st.frame) { bl.frame = add(st.frame); r.frameW = r.vw; r.frameH = r.vh; }
    if (st.customFrame) bl.customFrame = add(st.customFrame);
    if (st.afterFrame) { bl.afterFrame = { ...add(st.afterFrame), meta: { w: r.vw, h: r.vh, source: 'capture', late: false } }; }
    r._blobs = bl;
    return r;
  });
  const header = {
    format: 1, app: 'ClickTrail', producer: 'XLCapture', savedAt: new Date().toISOString(),
    session: { id: doc.id, name: doc.name, startedAt: doc.startedAt }, style: doc.style, records,
    ...(doc.procedure ? { procedure: doc.procedure } : {}),
    ...(doc.video ? { video: doc.video } : {}),      // the MP4 filmed while the session was recorded: its full path
  };
  const hb = Buffer.from(JSON.stringify(header), 'utf8'), len = Buffer.alloc(4); len.writeUInt32LE(hb.length);
  const file = Buffer.concat([MAGIC, len, hb, ...blobs]);
  return shared ? protect(file) : file;
}
function save(p, doc, shared = false) {
  const tmp = `${p}.tmp`;
  fs.writeFileSync(tmp, serialize(doc, shared));
  fs.renameSync(tmp, p);
}

// a record for a click, typed or scrolled step, with every field the Windows app and ClickTrail read
function newRecord(o) {
  return {
    id: '', sessionId: '', seq: 0, order: 0, breakBefore: false, late: false, captureError: '',
    kind: 'click', scrollDirection: null, manual: false, keyboard: false, typed: false, ts: Date.now(), x: 0, y: 0, box: { x: 0, y: 0, w: 0, h: 0 },
    vw: 0, vh: 0, dpr: 1, scrollX: 0, scrollY: 0, url: '', title: '', label: '', text: '', role: '', tag: '', container: '', heading: '', classHint: '', testId: '',
    boxEdited: false, badgePos: null, crop: null, ...o,
  };
}
const DEFAULT_STYLE = {
  boxColor: '#d62b2b', stepColor: '#d62b2b', showBoxes: true, showNumbers: true, showText: false, textNumber: false, boxShape: 'rect', stepSize: 14,
  textStyle: 'callout', calloutColor: '#ffffff', calloutOpacity: 100, textFont: 'Segoe UI', textWeight: 'semibold', textSize: 16, textColor: '#1b1b1b',
};

module.exports = { EXT, SHARE_EXT, isSessionFile, parse, load, firstPicture, summary, save, serialize, newRecord, DEFAULT_STYLE };
