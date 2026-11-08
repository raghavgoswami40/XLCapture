// A session as a PowerPoint file: one 16:9 slide per screen. The slide's title is the session name (the activity), under it the task's name as the
// subtitle, and then the screenshot with its boxes and numbers, with the step texts on it or not. The .pptx is written directly (the Office Open XML
// parts in a zip), so no PowerPoint is needed to make it.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace SnapLite
{
    static class PptxExport
    {
        const long W = 12192000, H = 6858000;            // 13.333 x 7.5 inches
        const long In = 914400;
        const int MaxPicturePx = 2560;                   // wider screenshots are made smaller, so the file stays a size that can be sent
        const string NsA = "http://schemas.openxmlformats.org/drawingml/2006/main", NsR = "http://schemas.openxmlformats.org/officeDocument/2006/relationships", NsP = "http://schemas.openxmlformats.org/presentationml/2006/main";

        static string Esc(string s)
        {
            var sb = new StringBuilder(s.Length);
            foreach (char c in s ?? "")
            {
                if (c == '&') sb.Append("&amp;"); else if (c == '<') sb.Append("&lt;"); else if (c == '>') sb.Append("&gt;"); else if (c == '"') sb.Append("&quot;");
                else if (c == '\t' || c == '\n' || c == '\r' || (c >= 0x20 && c != 0xFFFE && c != 0xFFFF && !char.IsSurrogate(c)) || char.IsSurrogate(c)) sb.Append(c);      // control characters are not allowed in XML
            }
            return sb.ToString();
        }
        static string Num(long v) { return v.ToString(System.Globalization.CultureInfo.InvariantCulture); }

        // what the slides hold: the title and subtitle, the picture (PNG) and its size
        public class Slide { public string Title, Subtitle, Alt; public byte[] Png; public int PxW, PxH; }

        // Builds the slides from a session. withStepText: the step texts are written on the screenshots.
        public static List<Slide> Slides(SessionDoc doc, bool withStepText)
        {
            var slides = new List<Slide>(); bool was = doc.ShowText; doc.ShowText = withStepText;
            try
            {
                var groups = doc.Groups();
                for (int i = 0; i < groups.Count; i++)
                {
                    Bitmap shot = doc.RenderGroup(groups[i], null); if (shot == null) continue;
                    using (shot)
                    {
                        Bitmap use = shot; Bitmap small = null;
                        if (shot.Width > MaxPicturePx) { int h = Math.Max(1, (int)Math.Round(shot.Height * (MaxPicturePx / (double)shot.Width))); small = Effects.Resize(shot, MaxPicturePx, h); use = small; }
                        try
                        {
                            var steps = string.Join("; ", groups[i].Select(s => s.Seq + ". " + s.Plain));
                            slides.Add(new Slide { Title = doc.Name ?? "", Subtitle = (groups[i][0].Task ?? "").Trim(), Png = SessionDoc.Encode(use), PxW = use.Width, PxH = use.Height, Alt = "Screen " + (i + 1) + ": " + steps });
                        }
                        finally { if (small != null) small.Dispose(); }
                    }
                }
            }
            finally { doc.ShowText = was; }
            return slides;
        }

        // one slide drawn as a picture of a page, `pxW` pixels wide (the PDF guide's pages): the same layout as the slide
        public static Bitmap Page(Slide s, int pxW)
        {
            double k = pxW / (double)W; int pxH = (int)Math.Round(H * k);
            Func<long, int> px = v => (int)Math.Round(v * k);
            var page = new Bitmap(pxW, pxH, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(page))
            {
                g.Clear(Color.White); g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias; g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                float titlePx = (float)(28.0 / 72 * In * k), subPx = (float)(18.0 / 72 * In * k);
                using (var f = new Font(Theme.LabelFamily, titlePx, FontStyle.Bold, GraphicsUnit.Pixel)) using (var b = new SolidBrush(Color.FromArgb(0x1C, 0x1F, 0x22)))
                using (var sf = new StringFormat { LineAlignment = StringAlignment.Far, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                    g.DrawString(s.Title, f, b, new RectangleF(px(Margin), px(TitleY), px(W - 2 * Margin), px(TitleH)), sf);
                if (s.Subtitle.Length > 0)
                    using (var f = new Font(Theme.BodyFamily, subPx, GraphicsUnit.Pixel)) using (var b = new SolidBrush(Color.FromArgb(0x5F, 0x6B, 0x76)))
                    using (var sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                        g.DrawString(s.Subtitle, f, b, new RectangleF(px(Margin), px(SubY), px(W - 2 * Margin), px(SubH)), sf);
                long areaW = W - 2 * Margin, areaH = PicBottom - PicTop; double kk = Math.Min(areaW / (double)s.PxW, areaH / (double)s.PxH);
                long pw = (long)(s.PxW * kk), ph = (long)(s.PxH * kk), x0 = (W - pw) / 2, y0 = PicTop + (areaH - ph) / 2;
                var dest = new Rectangle(px(x0), px(y0), px(pw), px(ph));
                using (var ms = new MemoryStream(s.Png)) using (var im = Image.FromStream(ms)) g.DrawImage(im, dest);
                using (var pen = new Pen(Color.FromArgb(0xD5, 0xD9, 0xDE), Math.Max(1f, (float)(9525 * k)))) g.DrawRectangle(pen, dest);
            }
            return page;
        }

        public static int Write(SessionDoc doc, string path, bool withStepText) { var s = Slides(doc, withStepText); Write(s, path); return s.Count; }

        public static void Write(List<Slide> slides, string path)
        {
            if (slides.Count == 0) throw new InvalidOperationException("There are no screens to put on slides.");
            string tmp = path + "." + Guid.NewGuid().ToString("N").Substring(0, 6) + ".tmp";
            try
            {
                using (var fs = new FileStream(tmp, FileMode.Create)) using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
                {
                    Action<string, string> text = delegate(string name, string xml) { var e = zip.CreateEntry(name, CompressionLevel.Optimal); using (var w = new StreamWriter(e.Open(), new UTF8Encoding(false))) w.Write(xml); };
                    text("[Content_Types].xml", ContentTypes(slides.Count));
                    text("_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                        "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"ppt/presentation.xml\"/>" +
                        "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties\" Target=\"docProps/core.xml\"/>" +
                        "<Relationship Id=\"rId3\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/extended-properties\" Target=\"docProps/app.xml\"/></Relationships>");
                    text("docProps/core.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<cp:coreProperties xmlns:cp=\"http://schemas.openxmlformats.org/package/2006/metadata/core-properties\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:dcterms=\"http://purl.org/dc/terms/\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\"><dc:title>" + Esc(slides[0].Title) + "</dc:title><dc:creator>XL-Capture</dc:creator><dcterms:created xsi:type=\"dcterms:W3CDTF\">" + DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ") + "</dcterms:created></cp:coreProperties>");
                    text("docProps/app.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<Properties xmlns=\"http://schemas.openxmlformats.org/officeDocument/2006/extended-properties\"><Application>XL-Capture</Application><Slides>" + slides.Count + "</Slides></Properties>");
                    text("ppt/presentation.xml", Presentation(slides.Count));
                    text("ppt/_rels/presentation.xml.rels", PresentationRels(slides.Count));
                    text("ppt/theme/theme1.xml", ThemeXml());
                    text("ppt/slideMasters/slideMaster1.xml", Master());
                    text("ppt/slideMasters/_rels/slideMaster1.xml.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/slideLayout\" Target=\"../slideLayouts/slideLayout1.xml\"/><Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/theme\" Target=\"../theme/theme1.xml\"/></Relationships>");
                    text("ppt/slideLayouts/slideLayout1.xml", Layout());
                    text("ppt/slideLayouts/_rels/slideLayout1.xml.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/slideMaster\" Target=\"../slideMasters/slideMaster1.xml\"/></Relationships>");
                    for (int i = 0; i < slides.Count; i++)
                    {
                        int n = i + 1;
                        text("ppt/slides/slide" + n + ".xml", SlideXml(slides[i], n));
                        text("ppt/slides/_rels/slide" + n + ".xml.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/slideLayout\" Target=\"../slideLayouts/slideLayout1.xml\"/><Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/image\" Target=\"../media/image" + n + ".png\"/></Relationships>");
                        var pe = zip.CreateEntry("ppt/media/image" + n + ".png", CompressionLevel.NoCompression); using (var s = pe.Open()) s.Write(slides[i].Png, 0, slides[i].Png.Length);      // a PNG is compressed already
                    }
                }
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            }
            finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
        }

        // ---- where things sit on a slide (EMU): title, subtitle, and the room left for the picture
        const long Margin = (long)(0.45 * In);
        const long TitleY = (long)(0.28 * In), TitleH = (long)(0.62 * In);
        const long SubY = (long)(0.92 * In), SubH = (long)(0.42 * In);
        const long PicTop = (long)(1.46 * In), PicBottom = H - (long)(0.32 * In);

        static string SlideXml(Slide s, int n)
        {
            long areaW = W - 2 * Margin, areaH = PicBottom - PicTop; double k = Math.Min(areaW / (double)s.PxW, areaH / (double)s.PxH);
            long pw = (long)(s.PxW * k), ph = (long)(s.PxH * k), px = (W - pw) / 2, py = PicTop + (areaH - ph) / 2;
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<p:sld xmlns:a=\"" + NsA + "\" xmlns:r=\"" + NsR + "\" xmlns:p=\"" + NsP + "\"><p:cSld><p:spTree>");
            sb.Append("<p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"0\" cy=\"0\"/><a:chOff x=\"0\" y=\"0\"/><a:chExt cx=\"0\" cy=\"0\"/></a:xfrm></p:grpSpPr>");
            // the title: the session name (the activity)
            sb.Append("<p:sp><p:nvSpPr><p:cNvPr id=\"2\" name=\"Title\"/><p:cNvSpPr><a:spLocks noGrp=\"1\"/></p:cNvSpPr><p:nvPr><p:ph type=\"title\"/></p:nvPr></p:nvSpPr>");
            sb.Append("<p:spPr><a:xfrm><a:off x=\"" + Num(Margin) + "\" y=\"" + Num(TitleY) + "\"/><a:ext cx=\"" + Num(W - 2 * Margin) + "\" cy=\"" + Num(TitleH) + "\"/></a:xfrm></p:spPr>");
            sb.Append("<p:txBody><a:bodyPr lIns=\"0\" rIns=\"0\" anchor=\"b\"><a:normAutofit/></a:bodyPr><a:lstStyle/><a:p><a:pPr algn=\"l\"/><a:r><a:rPr lang=\"en-US\" sz=\"2800\" b=\"1\" dirty=\"0\"><a:solidFill><a:srgbClr val=\"1C1F22\"/></a:solidFill></a:rPr><a:t>" + Esc(s.Title) + "</a:t></a:r></a:p></p:txBody></p:sp>");
            // the subtitle: the task's name (left out when the screen is in no task)
            if (s.Subtitle.Length > 0)
            {
                sb.Append("<p:sp><p:nvSpPr><p:cNvPr id=\"3\" name=\"Subtitle\"/><p:cNvSpPr><a:spLocks noGrp=\"1\"/></p:cNvSpPr><p:nvPr><p:ph type=\"body\" idx=\"1\"/></p:nvPr></p:nvSpPr>");
                sb.Append("<p:spPr><a:xfrm><a:off x=\"" + Num(Margin) + "\" y=\"" + Num(SubY) + "\"/><a:ext cx=\"" + Num(W - 2 * Margin) + "\" cy=\"" + Num(SubH) + "\"/></a:xfrm></p:spPr>");
                sb.Append("<p:txBody><a:bodyPr lIns=\"0\" rIns=\"0\" anchor=\"t\"><a:normAutofit/></a:bodyPr><a:lstStyle/><a:p><a:pPr marL=\"0\" indent=\"0\" algn=\"l\"><a:buNone/></a:pPr><a:r><a:rPr lang=\"en-US\" sz=\"1800\" dirty=\"0\"><a:solidFill><a:srgbClr val=\"5F6B76\"/></a:solidFill></a:rPr><a:t>" + Esc(s.Subtitle) + "</a:t></a:r></a:p></p:txBody></p:sp>");
            }
            // the screenshot
            sb.Append("<p:pic><p:nvPicPr><p:cNvPr id=\"4\" name=\"Screenshot " + n + "\" descr=\"" + Esc(s.Alt) + "\"/><p:cNvPicPr><a:picLocks noChangeAspect=\"1\"/></p:cNvPicPr><p:nvPr/></p:nvPicPr><p:blipFill><a:blip r:embed=\"rId2\"/><a:stretch><a:fillRect/></a:stretch></p:blipFill>");
            sb.Append("<p:spPr><a:xfrm><a:off x=\"" + Num(px) + "\" y=\"" + Num(py) + "\"/><a:ext cx=\"" + Num(pw) + "\" cy=\"" + Num(ph) + "\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom><a:ln w=\"9525\"><a:solidFill><a:srgbClr val=\"D5D9DE\"/></a:solidFill></a:ln></p:spPr></p:pic>");
            sb.Append("</p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sld>");
            return sb.ToString();
        }

        static string ContentTypes(int slides)
        {
            var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Default Extension=\"png\" ContentType=\"image/png\"/>");
            sb.Append("<Override PartName=\"/ppt/presentation.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml\"/>");
            sb.Append("<Override PartName=\"/ppt/slideMasters/slideMaster1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.presentationml.slideMaster+xml\"/>");
            sb.Append("<Override PartName=\"/ppt/slideLayouts/slideLayout1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.presentationml.slideLayout+xml\"/>");
            sb.Append("<Override PartName=\"/ppt/theme/theme1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.theme+xml\"/>");
            sb.Append("<Override PartName=\"/docProps/core.xml\" ContentType=\"application/vnd.openxmlformats-package.core-properties+xml\"/><Override PartName=\"/docProps/app.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.extended-properties+xml\"/>");
            for (int i = 1; i <= slides; i++) sb.Append("<Override PartName=\"/ppt/slides/slide" + i + ".xml\" ContentType=\"application/vnd.openxmlformats-officedocument.presentationml.slide+xml\"/>");
            return sb.Append("</Types>").ToString();
        }
        static string Presentation(int slides)
        {
            var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<p:presentation xmlns:a=\"" + NsA + "\" xmlns:r=\"" + NsR + "\" xmlns:p=\"" + NsP + "\"><p:sldMasterIdLst><p:sldMasterId id=\"2147483648\" r:id=\"rId1\"/></p:sldMasterIdLst><p:sldIdLst>");
            for (int i = 1; i <= slides; i++) sb.Append("<p:sldId id=\"" + (255 + i) + "\" r:id=\"rId" + (i + 1) + "\"/>");
            return sb.Append("</p:sldIdLst><p:sldSz cx=\"" + Num(W) + "\" cy=\"" + Num(H) + "\"/><p:notesSz cx=\"6858000\" cy=\"9144000\"/></p:presentation>").ToString();
        }
        static string PresentationRels(int slides)
        {
            var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/slideMaster\" Target=\"slideMasters/slideMaster1.xml\"/>");
            for (int i = 1; i <= slides; i++) sb.Append("<Relationship Id=\"rId" + (i + 1) + "\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/slide\" Target=\"slides/slide" + i + ".xml\"/>");
            sb.Append("<Relationship Id=\"rId" + (slides + 2) + "\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/theme\" Target=\"theme/theme1.xml\"/>");
            return sb.Append("</Relationships>").ToString();
        }

        const string Grp = "<p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"0\" cy=\"0\"/><a:chOff x=\"0\" y=\"0\"/><a:chExt cx=\"0\" cy=\"0\"/></a:xfrm></p:grpSpPr>";
        static string Ph(int id, string name, string ph, long x, long y, long cx, long cy, string prompt)
        {
            return "<p:sp><p:nvSpPr><p:cNvPr id=\"" + id + "\" name=\"" + name + "\"/><p:cNvSpPr><a:spLocks noGrp=\"1\"/></p:cNvSpPr><p:nvPr><p:ph " + ph + "/></p:nvPr></p:nvSpPr><p:spPr><a:xfrm><a:off x=\"" + Num(x) + "\" y=\"" + Num(y) + "\"/><a:ext cx=\"" + Num(cx) + "\" cy=\"" + Num(cy) + "\"/></a:xfrm></p:spPr>" +
                "<p:txBody><a:bodyPr/><a:lstStyle/><a:p><a:r><a:rPr lang=\"en-US\"/><a:t>" + prompt + "</a:t></a:r></a:p></p:txBody></p:sp>";
        }
        static string Master()
        {
            return "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<p:sldMaster xmlns:a=\"" + NsA + "\" xmlns:r=\"" + NsR + "\" xmlns:p=\"" + NsP + "\"><p:cSld><p:bg><p:bgPr><a:solidFill><a:srgbClr val=\"FFFFFF\"/></a:solidFill><a:effectLst/></p:bgPr></p:bg><p:spTree>" + Grp +
                Ph(2, "Title Placeholder 1", "type=\"title\"", Margin, TitleY, W - 2 * Margin, TitleH, "Click to edit the title") +
                Ph(3, "Text Placeholder 2", "type=\"body\" idx=\"1\"", Margin, SubY, W - 2 * Margin, SubH, "Click to edit the subtitle") +
                "</p:spTree></p:cSld><p:clrMap bg1=\"lt1\" tx1=\"dk1\" bg2=\"lt2\" tx2=\"dk2\" accent1=\"accent1\" accent2=\"accent2\" accent3=\"accent3\" accent4=\"accent4\" accent5=\"accent5\" accent6=\"accent6\" hlink=\"hlink\" folHlink=\"folHlink\"/>" +
                "<p:sldLayoutIdLst><p:sldLayoutId id=\"2147483649\" r:id=\"rId1\"/></p:sldLayoutIdLst>" +
                "<p:txStyles><p:titleStyle><a:lvl1pPr algn=\"l\"><a:defRPr sz=\"2800\" b=\"1\"><a:solidFill><a:schemeClr val=\"tx1\"/></a:solidFill><a:latin typeface=\"+mj-lt\"/><a:ea typeface=\"+mj-ea\"/><a:cs typeface=\"+mj-cs\"/></a:defRPr></a:lvl1pPr></p:titleStyle>" +
                "<p:bodyStyle><a:lvl1pPr marL=\"0\" indent=\"0\" algn=\"l\"><a:buNone/><a:defRPr sz=\"1800\"><a:solidFill><a:schemeClr val=\"tx1\"/></a:solidFill><a:latin typeface=\"+mn-lt\"/><a:ea typeface=\"+mn-ea\"/><a:cs typeface=\"+mn-cs\"/></a:defRPr></a:lvl1pPr></p:bodyStyle>" +
                "<p:otherStyle><a:lvl1pPr marL=\"0\" algn=\"l\"><a:defRPr sz=\"1800\"><a:solidFill><a:schemeClr val=\"tx1\"/></a:solidFill><a:latin typeface=\"+mn-lt\"/><a:ea typeface=\"+mn-ea\"/><a:cs typeface=\"+mn-cs\"/></a:defRPr></a:lvl1pPr></p:otherStyle></p:txStyles></p:sldMaster>";
        }
        static string Layout()
        {
            return "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<p:sldLayout xmlns:a=\"" + NsA + "\" xmlns:r=\"" + NsR + "\" xmlns:p=\"" + NsP + "\" preserve=\"1\" userDrawn=\"1\"><p:cSld name=\"Title, subtitle and screenshot\"><p:spTree>" + Grp +
                Ph(2, "Title 1", "type=\"title\"", Margin, TitleY, W - 2 * Margin, TitleH, "Click to edit the title") +
                Ph(3, "Subtitle 2", "type=\"body\" idx=\"1\"", Margin, SubY, W - 2 * Margin, SubH, "Click to edit the subtitle") +
                "</p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sldLayout>";
        }
        static string ThemeXml()
        {
            Func<string, string, string> c = (n, v) => "<a:" + n + "><a:srgbClr val=\"" + v + "\"/></a:" + n + ">";
            string line = "<a:ln w=\"9525\" cap=\"flat\" cmpd=\"sng\" algn=\"ctr\"><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill><a:prstDash val=\"solid\"/></a:ln>";
            string fill = "<a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill>";
            return "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<a:theme xmlns:a=\"" + NsA + "\" name=\"XL-Capture\"><a:themeElements><a:clrScheme name=\"XL-Capture\">" +
                "<a:dk1><a:srgbClr val=\"1C1F22\"/></a:dk1><a:lt1><a:srgbClr val=\"FFFFFF\"/></a:lt1>" + c("dk2", "44546A") + c("lt2", "E7E6E6") + c("accent1", "0F766E") + c("accent2", "D62B2B") + c("accent3", "5F6B76") + c("accent4", "D9A400") + c("accent5", "2F6FBF") + c("accent6", "7A4FB3") + c("hlink", "0563C1") + c("folHlink", "954F72") + "</a:clrScheme>" +
                "<a:fontScheme name=\"XL-Capture\"><a:majorFont><a:latin typeface=\"Calibri\"/><a:ea typeface=\"\"/><a:cs typeface=\"\"/></a:majorFont><a:minorFont><a:latin typeface=\"Calibri\"/><a:ea typeface=\"\"/><a:cs typeface=\"\"/></a:minorFont></a:fontScheme>" +
                "<a:fmtScheme name=\"XL-Capture\"><a:fillStyleLst>" + fill + fill + fill + "</a:fillStyleLst><a:lnStyleLst>" + line + line + line + "</a:lnStyleLst><a:effectStyleLst><a:effectStyle><a:effectLst/></a:effectStyle><a:effectStyle><a:effectLst/></a:effectStyle><a:effectStyle><a:effectLst/></a:effectStyle></a:effectStyleLst><a:bgFillStyleLst>" + fill + fill + fill + "</a:bgFillStyleLst></a:fmtScheme>" +
                "</a:themeElements></a:theme>";
        }
    }
}
