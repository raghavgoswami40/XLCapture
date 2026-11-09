// A session as a PowerPoint file or a PDF: one 16:9 page per screen. The title is the session name (the activity), under it the task's
// name as the subtitle, then the screenshot as it looks under Appearance. The .pptx is written directly (the Office Open XML parts in a
// zip), so no PowerPoint is needed to make it; the PDF is one picture per page. The same layout as the Windows app.
import JSZip from 'jszip';

export interface Slide { title: string; subtitle: string; alt: string; png: Uint8Array; w: number; h: number }

const W = 12192000, H = 6858000, IN = 914400;               // 13.333 x 7.5 inches, in EMU
const MARGIN = Math.round(0.45 * IN), TITLE_Y = Math.round(0.28 * IN), TITLE_H = Math.round(0.62 * IN), SUB_Y = Math.round(0.92 * IN), SUB_H = Math.round(0.42 * IN);
const PIC_TOP = Math.round(1.46 * IN), PIC_BOTTOM = H - Math.round(0.32 * IN);
export const MAX_PICTURE_PX = 2560;                         // wider screenshots are made smaller, so the file stays a size that can be sent
const NS_A = 'http://schemas.openxmlformats.org/drawingml/2006/main', NS_R = 'http://schemas.openxmlformats.org/officeDocument/2006/relationships', NS_P = 'http://schemas.openxmlformats.org/presentationml/2006/main';
const XML = '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>\n';
const REL = 'http://schemas.openxmlformats.org/officeDocument/2006/relationships';

const esc = (s: string) => (s ?? '').replace(/[\u0000-\u0008\u000b\u000c\u000e-\u001f￾￿]/g, '').replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');

/** where the picture goes on the page: as large as fits in the room under the heading, centred */
export function pictureBox(s: { w: number; h: number }) {
  const areaW = W - 2 * MARGIN, areaH = PIC_BOTTOM - PIC_TOP, k = Math.min(areaW / s.w, areaH / s.h);
  const w = Math.floor(s.w * k), h = Math.floor(s.h * k);
  return { x: Math.floor((W - w) / 2), y: Math.floor(PIC_TOP + (areaH - h) / 2), w, h };
}

function slideXml(s: Slide, n: number) {
  const p = pictureBox(s);
  let x = `${XML}<p:sld xmlns:a="${NS_A}" xmlns:r="${NS_R}" xmlns:p="${NS_P}"><p:cSld><p:spTree>`;
  x += '<p:nvGrpSpPr><p:cNvPr id="1" name=""/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr><a:xfrm><a:off x="0" y="0"/><a:ext cx="0" cy="0"/><a:chOff x="0" y="0"/><a:chExt cx="0" cy="0"/></a:xfrm></p:grpSpPr>';
  x += '<p:sp><p:nvSpPr><p:cNvPr id="2" name="Title"/><p:cNvSpPr><a:spLocks noGrp="1"/></p:cNvSpPr><p:nvPr><p:ph type="title"/></p:nvPr></p:nvSpPr>';
  x += `<p:spPr><a:xfrm><a:off x="${MARGIN}" y="${TITLE_Y}"/><a:ext cx="${W - 2 * MARGIN}" cy="${TITLE_H}"/></a:xfrm></p:spPr>`;
  x += `<p:txBody><a:bodyPr lIns="0" rIns="0" anchor="b"><a:normAutofit/></a:bodyPr><a:lstStyle/><a:p><a:pPr algn="l"/><a:r><a:rPr lang="en-US" sz="2800" b="1" dirty="0"><a:solidFill><a:srgbClr val="1C1F22"/></a:solidFill></a:rPr><a:t>${esc(s.title)}</a:t></a:r></a:p></p:txBody></p:sp>`;
  if (s.subtitle) {
    x += '<p:sp><p:nvSpPr><p:cNvPr id="3" name="Subtitle"/><p:cNvSpPr><a:spLocks noGrp="1"/></p:cNvSpPr><p:nvPr><p:ph type="body" idx="1"/></p:nvPr></p:nvSpPr>';
    x += `<p:spPr><a:xfrm><a:off x="${MARGIN}" y="${SUB_Y}"/><a:ext cx="${W - 2 * MARGIN}" cy="${SUB_H}"/></a:xfrm></p:spPr>`;
    x += `<p:txBody><a:bodyPr lIns="0" rIns="0" anchor="t"><a:normAutofit/></a:bodyPr><a:lstStyle/><a:p><a:pPr marL="0" indent="0" algn="l"><a:buNone/></a:pPr><a:r><a:rPr lang="en-US" sz="1800" dirty="0"><a:solidFill><a:srgbClr val="5F6B76"/></a:solidFill></a:rPr><a:t>${esc(s.subtitle)}</a:t></a:r></a:p></p:txBody></p:sp>`;
  }
  x += `<p:pic><p:nvPicPr><p:cNvPr id="4" name="Screenshot ${n}" descr="${esc(s.alt)}"/><p:cNvPicPr><a:picLocks noChangeAspect="1"/></p:cNvPicPr><p:nvPr/></p:nvPicPr><p:blipFill><a:blip r:embed="rId2"/><a:stretch><a:fillRect/></a:stretch></p:blipFill>`;
  x += `<p:spPr><a:xfrm><a:off x="${p.x}" y="${p.y}"/><a:ext cx="${p.w}" cy="${p.h}"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom><a:ln w="9525"><a:solidFill><a:srgbClr val="D5D9DE"/></a:solidFill></a:ln></p:spPr></p:pic>`;
  return `${x}</p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sld>`;
}

const GRP = '<p:nvGrpSpPr><p:cNvPr id="1" name=""/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr><a:xfrm><a:off x="0" y="0"/><a:ext cx="0" cy="0"/><a:chOff x="0" y="0"/><a:chExt cx="0" cy="0"/></a:xfrm></p:grpSpPr>';
const ph = (id: number, name: string, attrs: string, x: number, y: number, cx: number, cy: number, prompt: string) =>
  `<p:sp><p:nvSpPr><p:cNvPr id="${id}" name="${name}"/><p:cNvSpPr><a:spLocks noGrp="1"/></p:cNvSpPr><p:nvPr><p:ph ${attrs}/></p:nvPr></p:nvSpPr><p:spPr><a:xfrm><a:off x="${x}" y="${y}"/><a:ext cx="${cx}" cy="${cy}"/></a:xfrm></p:spPr><p:txBody><a:bodyPr/><a:lstStyle/><a:p><a:r><a:rPr lang="en-US"/><a:t>${prompt}</a:t></a:r></a:p></p:txBody></p:sp>`;
const rels = (...r: [string, string, string][]) => `${XML}<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">${r.map(([id, type, target]) => `<Relationship Id="${id}" Type="${type}" Target="${target}"/>`).join('')}</Relationships>`;

const master = () => `${XML}<p:sldMaster xmlns:a="${NS_A}" xmlns:r="${NS_R}" xmlns:p="${NS_P}"><p:cSld><p:bg><p:bgPr><a:solidFill><a:srgbClr val="FFFFFF"/></a:solidFill><a:effectLst/></p:bgPr></p:bg><p:spTree>${GRP}` +
  ph(2, 'Title Placeholder 1', 'type="title"', MARGIN, TITLE_Y, W - 2 * MARGIN, TITLE_H, 'Click to edit the title') +
  ph(3, 'Text Placeholder 2', 'type="body" idx="1"', MARGIN, SUB_Y, W - 2 * MARGIN, SUB_H, 'Click to edit the subtitle') +
  '</p:spTree></p:cSld><p:clrMap bg1="lt1" tx1="dk1" bg2="lt2" tx2="dk2" accent1="accent1" accent2="accent2" accent3="accent3" accent4="accent4" accent5="accent5" accent6="accent6" hlink="hlink" folHlink="folHlink"/>' +
  '<p:sldLayoutIdLst><p:sldLayoutId id="2147483649" r:id="rId1"/></p:sldLayoutIdLst>' +
  `<p:txStyles><p:titleStyle><a:lvl1pPr algn="l"><a:defRPr sz="2800" b="1"><a:solidFill><a:schemeClr val="tx1"/></a:solidFill>${'<a:latin typeface="+mj-lt"/><a:ea typeface="+mj-ea"/><a:cs typeface="+mj-cs"/>'}</a:defRPr></a:lvl1pPr></p:titleStyle>` +
  `<p:bodyStyle><a:lvl1pPr marL="0" indent="0" algn="l"><a:buNone/><a:defRPr sz="1800"><a:solidFill><a:schemeClr val="tx1"/></a:solidFill>${'<a:latin typeface="+mn-lt"/><a:ea typeface="+mn-ea"/><a:cs typeface="+mn-cs"/>'}</a:defRPr></a:lvl1pPr></p:bodyStyle>` +
  `<p:otherStyle><a:lvl1pPr marL="0" algn="l"><a:defRPr sz="1800"><a:solidFill><a:schemeClr val="tx1"/></a:solidFill>${'<a:latin typeface="+mn-lt"/><a:ea typeface="+mn-ea"/><a:cs typeface="+mn-cs"/>'}</a:defRPr></a:lvl1pPr></p:otherStyle></p:txStyles></p:sldMaster>`;

const layout = () => `${XML}<p:sldLayout xmlns:a="${NS_A}" xmlns:r="${NS_R}" xmlns:p="${NS_P}" preserve="1" userDrawn="1"><p:cSld name="Title, subtitle and screenshot"><p:spTree>${GRP}` +
  ph(2, 'Title 1', 'type="title"', MARGIN, TITLE_Y, W - 2 * MARGIN, TITLE_H, 'Click to edit the title') +
  ph(3, 'Subtitle 2', 'type="body" idx="1"', MARGIN, SUB_Y, W - 2 * MARGIN, SUB_H, 'Click to edit the subtitle') +
  '</p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sldLayout>';

function theme() {
  const c = (n: string, v: string) => `<a:${n}><a:srgbClr val="${v}"/></a:${n}>`;
  const line = '<a:ln w="9525" cap="flat" cmpd="sng" algn="ctr"><a:solidFill><a:schemeClr val="phClr"/></a:solidFill><a:prstDash val="solid"/></a:ln>';
  const fill = '<a:solidFill><a:schemeClr val="phClr"/></a:solidFill>';
  return `${XML}<a:theme xmlns:a="${NS_A}" name="XL-Capture"><a:themeElements><a:clrScheme name="XL-Capture"><a:dk1><a:srgbClr val="1C1F22"/></a:dk1><a:lt1><a:srgbClr val="FFFFFF"/></a:lt1>` +
    c('dk2', '44546A') + c('lt2', 'E7E6E6') + c('accent1', '0F766E') + c('accent2', 'D62B2B') + c('accent3', '5F6B76') + c('accent4', 'D9A400') + c('accent5', '2F6FBF') + c('accent6', '7A4FB3') + c('hlink', '0563C1') + c('folHlink', '954F72') + '</a:clrScheme>' +
    '<a:fontScheme name="XL-Capture"><a:majorFont><a:latin typeface="Calibri"/><a:ea typeface=""/><a:cs typeface=""/></a:majorFont><a:minorFont><a:latin typeface="Calibri"/><a:ea typeface=""/><a:cs typeface=""/></a:minorFont></a:fontScheme>' +
    `<a:fmtScheme name="XL-Capture"><a:fillStyleLst>${fill}${fill}${fill}</a:fillStyleLst><a:lnStyleLst>${line}${line}${line}</a:lnStyleLst><a:effectStyleLst><a:effectStyle><a:effectLst/></a:effectStyle><a:effectStyle><a:effectLst/></a:effectStyle><a:effectStyle><a:effectLst/></a:effectStyle></a:effectStyleLst><a:bgFillStyleLst>${fill}${fill}${fill}</a:bgFillStyleLst></a:fmtScheme></a:themeElements></a:theme>`;
}

/** the .pptx file's bytes */
export async function pptxBytes(slides: Slide[]): Promise<Uint8Array> {
  if (!slides.length) throw new Error('There are no screens to put on slides.');
  const n = slides.length, zip = new JSZip();
  const R = (t: string) => `${REL}/${t}`;
  let ct = `${XML}<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Default Extension="png" ContentType="image/png"/>`;
  ct += '<Override PartName="/ppt/presentation.xml" ContentType="application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml"/><Override PartName="/ppt/slideMasters/slideMaster1.xml" ContentType="application/vnd.openxmlformats-officedocument.presentationml.slideMaster+xml"/>';
  ct += '<Override PartName="/ppt/slideLayouts/slideLayout1.xml" ContentType="application/vnd.openxmlformats-officedocument.presentationml.slideLayout+xml"/><Override PartName="/ppt/theme/theme1.xml" ContentType="application/vnd.openxmlformats-officedocument.theme+xml"/>';
  ct += '<Override PartName="/docProps/core.xml" ContentType="application/vnd.openxmlformats-package.core-properties+xml"/><Override PartName="/docProps/app.xml" ContentType="application/vnd.openxmlformats-officedocument.extended-properties+xml"/>';
  for (let i = 1; i <= n; i++) ct += `<Override PartName="/ppt/slides/slide${i}.xml" ContentType="application/vnd.openxmlformats-officedocument.presentationml.slide+xml"/>`;
  zip.file('[Content_Types].xml', `${ct}</Types>`);
  zip.file('_rels/.rels', rels(['rId1', R('officeDocument'), 'ppt/presentation.xml'], ['rId2', 'http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties', 'docProps/core.xml'], ['rId3', R('extended-properties'), 'docProps/app.xml']));
  zip.file('docProps/core.xml', `${XML}<cp:coreProperties xmlns:cp="http://schemas.openxmlformats.org/package/2006/metadata/core-properties" xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:dcterms="http://purl.org/dc/terms/" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"><dc:title>${esc(slides[0].title)}</dc:title><dc:creator>XL-Capture</dc:creator><dcterms:created xsi:type="dcterms:W3CDTF">${new Date().toISOString().slice(0, 19)}Z</dcterms:created></cp:coreProperties>`);
  zip.file('docProps/app.xml', `${XML}<Properties xmlns="http://schemas.openxmlformats.org/officeDocument/2006/extended-properties"><Application>XL-Capture</Application><Slides>${n}</Slides></Properties>`);
  let pres = `${XML}<p:presentation xmlns:a="${NS_A}" xmlns:r="${NS_R}" xmlns:p="${NS_P}"><p:sldMasterIdLst><p:sldMasterId id="2147483648" r:id="rId1"/></p:sldMasterIdLst><p:sldIdLst>`;
  for (let i = 1; i <= n; i++) pres += `<p:sldId id="${255 + i}" r:id="rId${i + 1}"/>`;
  zip.file('ppt/presentation.xml', `${pres}</p:sldIdLst><p:sldSz cx="${W}" cy="${H}"/><p:notesSz cx="6858000" cy="9144000"/></p:presentation>`);
  const pr: [string, string, string][] = [['rId1', R('slideMaster'), 'slideMasters/slideMaster1.xml']];
  for (let i = 1; i <= n; i++) pr.push([`rId${i + 1}`, R('slide'), `slides/slide${i}.xml`]);
  pr.push([`rId${n + 2}`, R('theme'), 'theme/theme1.xml']);
  zip.file('ppt/_rels/presentation.xml.rels', rels(...pr));
  zip.file('ppt/theme/theme1.xml', theme());
  zip.file('ppt/slideMasters/slideMaster1.xml', master());
  zip.file('ppt/slideMasters/_rels/slideMaster1.xml.rels', rels(['rId1', R('slideLayout'), '../slideLayouts/slideLayout1.xml'], ['rId2', R('theme'), '../theme/theme1.xml']));
  zip.file('ppt/slideLayouts/slideLayout1.xml', layout());
  zip.file('ppt/slideLayouts/_rels/slideLayout1.xml.rels', rels(['rId1', R('slideMaster'), '../slideMasters/slideMaster1.xml']));
  slides.forEach((s, i) => {
    const k = i + 1;
    zip.file(`ppt/slides/slide${k}.xml`, slideXml(s, k));
    zip.file(`ppt/slides/_rels/slide${k}.xml.rels`, rels(['rId1', R('slideLayout'), '../slideLayouts/slideLayout1.xml'], ['rId2', R('image'), `../media/image${k}.png`]));
    zip.file(`ppt/media/image${k}.png`, s.png, { compression: 'STORE' });            // a PNG is compressed already
  });
  return zip.generateAsync({ type: 'uint8array', compression: 'DEFLATE', mimeType: 'application/vnd.openxmlformats-officedocument.presentationml.presentation' });
}

// ---- the PDF: each slide drawn as a picture of a page, then one JPEG per page

const loadPng = (png: Uint8Array) => new Promise<HTMLImageElement>((res, rej) => {
  const url = URL.createObjectURL(new Blob([png as BlobPart], { type: 'image/png' })), i = new Image();
  i.onload = () => { URL.revokeObjectURL(url); res(i); }; i.onerror = () => { URL.revokeObjectURL(url); rej(new Error('picture')); }; i.src = url;
});
const SANS = '-apple-system, "SF Pro Text", "Segoe UI", Calibri, "Helvetica Neue", Arial, sans-serif';

/** one slide as a page, `pxW` pixels wide: the same layout as the slide */
export async function drawPage(s: Slide, pxW: number): Promise<HTMLCanvasElement> {
  const k = pxW / W, c = document.createElement('canvas');
  c.width = pxW; c.height = Math.round(H * k);
  const g = c.getContext('2d')!, px = (v: number) => Math.round(v * k);
  g.fillStyle = '#fff'; g.fillRect(0, 0, c.width, c.height);
  const fit = (text: string, font: string, maxW: number) => { g.font = font; if (g.measureText(text).width <= maxW) return text; let t = text; while (t.length > 1 && g.measureText(`${t}…`).width > maxW) t = t.slice(0, -1); return `${t}…`; };
  g.textAlign = 'left';
  const titlePx = (28 / 72) * IN * k, subPx = (18 / 72) * IN * k;
  g.fillStyle = '#1C1F22'; g.textBaseline = 'bottom';
  g.fillText(fit(s.title, `700 ${titlePx}px ${SANS}`, px(W - 2 * MARGIN)), px(MARGIN), px(TITLE_Y + TITLE_H));
  if (s.subtitle) { g.fillStyle = '#5F6B76'; g.textBaseline = 'top'; g.fillText(fit(s.subtitle, `400 ${subPx}px ${SANS}`, px(W - 2 * MARGIN)), px(MARGIN), px(SUB_Y)); }
  const p = pictureBox(s), img = await loadPng(s.png);
  g.imageSmoothingQuality = 'high'; g.drawImage(img, px(p.x), px(p.y), px(p.w), px(p.h));
  g.strokeStyle = '#D5D9DE'; g.lineWidth = Math.max(1, 9525 * k); g.strokeRect(px(p.x), px(p.y), px(p.w), px(p.h));
  return c;
}

const ascii = (s: string) => new TextEncoder().encode(s);
/** a PDF with one picture (JPEG) per page, each page `0.75 x` the picture's pixels in points */
export function pdfBytes(pages: { jpg: Uint8Array; w: number; h: number }[]): Uint8Array {
  const parts: Uint8Array[] = []; let len = 0; const offsets: number[] = [];
  const put = (b: Uint8Array | string) => { const u = typeof b === 'string' ? ascii(b) : b; parts.push(u); len += u.length; };
  const obj = (id: number, body: () => void) => { while (offsets.length < id) offsets.push(0); offsets[id - 1] = len; put(`${id} 0 obj\n`); body(); put('endobj\n'); };
  const n = pages.length, f = (v: number) => (Math.round(v * 100) / 100).toString();
  put(new Uint8Array([...ascii('%PDF-1.4\n%'), 0xe2, 0xe3, 0xcf, 0xd3, 10]));
  obj(1, () => put('<< /Type /Catalog /Pages 2 0 R >>\n'));
  obj(2, () => put(`<< /Type /Pages /Count ${n} /Kids [${pages.map((_, i) => `${3 + i * 3} 0 R`).join(' ')}] >>\n`));
  pages.forEach((p, i) => {
    const pid = 3 + i * 3, cid = pid + 1, iid = pid + 2, pw = f(p.w * 0.75), ph = f(p.h * 0.75), content = `q ${pw} 0 0 ${ph} 0 0 cm /Im0 Do Q`;
    obj(pid, () => put(`<< /Type /Page /Parent 2 0 R /MediaBox [0 0 ${pw} ${ph}] /Contents ${cid} 0 R /Resources << /XObject << /Im0 ${iid} 0 R >> >> >>\n`));
    obj(cid, () => put(`<< /Length ${content.length} >>\nstream\n${content}\nendstream\n`));
    obj(iid, () => { put(`<< /Type /XObject /Subtype /Image /Width ${p.w} /Height ${p.h} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length ${p.jpg.length} >>\nstream\n`); put(p.jpg); put('\nendstream\n'); });
  });
  const xref = len, count = offsets.length + 1;
  put(`xref\n0 ${count}\n0000000000 65535 f \n${offsets.map((o) => `${String(o).padStart(10, '0')} 00000 n \n`).join('')}trailer\n<< /Size ${count} /Root 1 0 R >>\nstartxref\n${xref}\n%%EOF\n`);
  const out = new Uint8Array(len); let at = 0; for (const p of parts) { out.set(p, at); at += p.length; }
  return out;
}

/** the PDF guide: a page for each slide */
export async function pdfOfSlides(slides: Slide[]): Promise<Uint8Array> {
  if (!slides.length) throw new Error('There are no screens to export.');
  const pages: { jpg: Uint8Array; w: number; h: number }[] = [];
  for (const s of slides) {
    const c = await drawPage(s, 2400);
    const blob = await new Promise<Blob | null>((r) => c.toBlob(r, 'image/jpeg', 0.88));
    if (!blob) throw new Error('A page could not be made.');
    pages.push({ jpg: new Uint8Array(await blob.arrayBuffer()), w: c.width, h: c.height });
  }
  return pdfBytes(pages);
}
