// The video editor's project (laid out like Camtasia's, studied with REA: tracks of clips on a timeline, each clip with its place on the canvas,
// transitions at its ends, zoom-and-pan animations and effects), the media it uses (a small copy of every picture for the preview and the
// timeline, and the sound), and the one renderer that draws a moment of the project, for the preview and for the exported MP4 alike.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;

namespace SnapLite
{
    // ------------------------------------------------------------------ the project
    static class VKind
    {
        public const string Media = "media", Image = "image", Callout = "callout", Text = "text", Arrow = "arrow", Rect = "rect", Ellipse = "ellipse",
            Highlight = "highlight", Blur = "blur", Spotlight = "spotlight", Keystroke = "keystroke",
            Box = "box", SlideCallout = "slidecallout";      // the custom ones: a dotted box that draws itself, a callout that slides in from the right and types itself
        // these two carry their own way in and out, so they take no transition
        public static bool Animates(string k) { return k == Box || k == SlideCallout; }
        public static bool IsAnnotation(string k) { return k != Media && k != Image; }
        public static string Name(string k)
        {
            switch (k)
            {
                case Media: return "Video"; case Image: return "Image"; case Callout: return "Callout"; case Text: return "Text"; case Arrow: return "Arrow";
                case Rect: return "Rectangle"; case Ellipse: return "Ellipse"; case Highlight: return "Highlight"; case Blur: return "Blur"; case Spotlight: return "Spotlight"; case Keystroke: return "Keystroke";
                case Box: return "Box"; case SlideCallout: return "Slide-in callout";
            }
            return k;
        }
    }

    // a zoom-and-pan animation on a clip: from At (seconds into the clip) it moves over Len seconds to show the picture at Scale, centred on Cx, Cy (0..1 of the picture)
    class VZoom { public double At, Len = 0.8, Scale = 2, Cx = 0.5, Cy = 0.5; public VZoom Copy() { return (VZoom)MemberwiseClone(); } }

    class VClip
    {
        public string Kind = VKind.Media;
        public double Start, Length = 4;                      // where it sits on the timeline, in seconds
        // a video, image or sound file
        public string File; public double In; public double Speed = 1; public double Volume = 1; public double FadeIn, FadeOut;
        // where it sits on the canvas, in project pixels: X, Y move its centre from the canvas centre; Scale 1 = fitted to the canvas (media) or as drawn (annotations)
        public double X, Y, Scale = 1, Opacity = 1, Rotation;
        // annotations: a box W x H around X, Y; an arrow from X, Y to X2, Y2 (all from the canvas centre)
        public double W = 480, H = 160, X2, Y2;
        public string Text = ""; public string FontName = "Segoe UI"; public double FontSize = 40; public bool Bold = true;
        public int Color = unchecked((int)0xFFD62B2B), Fill = unchecked((int)0xFFFFFFFF), TextColor = unchecked((int)0xFF1C1F22); public double Thickness = 8;
        // transitions (and an annotation's behaviour) at the start and the end: "", fade, slide-left, slide-right, slide-up, wipe, zoom, pop
        public string TransIn = "", TransOut = ""; public double TransInLen = 0.6, TransOutLen = 0.6;
        public List<VZoom> Zooms = new List<VZoom>();
        // the custom annotations' own timing: how long a box takes to draw itself; how long a callout takes to slide, and how fast it types
        public double DrawTime = 1.0, SlideTime = 0.5, TypeSpeed = 22;
        public double Spin = 3;      // once a box has drawn itself, its dots keep moving round it clockwise, this many dots a second (0: they stay still)
        // the slide-in callout's text with its formatting (null: Text in one style), and its size set by hand (0: fitted to the text)
        public List<VRun> Runs; public double CoW, CoH;
        // effects
        public bool Shadow, Gray, Sepia, CursorHighlight, ClickRings, CursorMagnify; public double Border, Corners, Brightness, Contrast; public int BorderColor = unchecked((int)0xFFFFFFFF);
        // a still of the first frame before the video plays, and of the last one after it (Alt+drag a clip's edge)
        public double HoldStart, HoldEnd;
        public double PlayLen { get { return Math.Max(0, Length - HoldStart - HoldEnd); } }
        // the time in the media file shown at `local` seconds into the clip
        public double SrcAt(double local)
        {
            if (local <= HoldStart) return In;
            double play = PlayLen; if (local >= HoldStart + play) return In + play * Speed;
            return In + (local - HoldStart) * Speed;
        }
        public bool Moving(double local) { return local >= HoldStart && local < HoldStart + PlayLen; }      // not a held frame: its sound plays
        // split `cut` seconds into the clip: this keeps the part before it, and the part after is returned (holds, zooms and the file's times carried over)
        public VClip SplitOff(double cut)
        {
            var b = Copy(); double play = PlayLen;
            double playA = Math.Max(0, Math.Min(play, cut - HoldStart)), holdEndA = Math.Max(0, cut - HoldStart - play);
            b.HoldStart = Math.Max(0, HoldStart - cut); b.HoldEnd = Math.Max(0, HoldEnd - holdEndA); b.In = In + playA * Speed; b.Start = Start + cut; b.Length = Length - cut;
            HoldStart = Math.Min(HoldStart, cut); HoldEnd = holdEndA; Length = cut;
            b.Zooms = Zooms.Where(z => z.At >= cut).Select(z => { var y = z.Copy(); y.At -= cut; return y; }).ToList(); Zooms = Zooms.Where(z => z.At < cut).ToList();
            TransOut = ""; b.TransIn = ""; FadeOut = 0; b.FadeIn = 0;
            return b;
        }
        public double End { get { return Start + Length; } }
        public bool HasMedia { get { return Kind == VKind.Media || Kind == VKind.Image; } }
        public VClip Copy() { var c = (VClip)MemberwiseClone(); c.Zooms = Zooms.Select(z => z.Copy()).ToList(); if (Runs != null) c.Runs = Runs.Select(r => r.Copy()).ToList(); return c; }
        public string Label { get { return Kind == VKind.Media || Kind == VKind.Image ? Path.GetFileNameWithoutExtension(File ?? "") : (Text.Length > 0 ? Text.Replace("\n", " ") : VKind.Name(Kind)); } }
    }

    // a stretch of a slide-in callout's text in one style; Scale is to the callout's text size, Color 0 and Font null mean the callout's own
    class VRun
    {
        public string Text = ""; public bool Bold, Italic, Underline; public double Scale = 1; public int Color; public string Font;
        public VRun Copy() { return (VRun)MemberwiseClone(); }
        public bool SameStyle(VRun o) { return o != null && Bold == o.Bold && Italic == o.Italic && Underline == o.Underline && Math.Abs(Scale - o.Scale) < 0.001 && Color == o.Color && Font == o.Font; }
    }

    class VTrack
    {
        public string Name = "Track"; public bool Mute, Lock, Hidden;
        public List<VClip> Clips = new List<VClip>();
        public VTrack Copy() { var t = (VTrack)MemberwiseClone(); t.Clips = Clips.Select(c => c.Copy()).ToList(); return t; }
    }

    class VProject
    {
        public int Width = 1920, Height = 1080, Fps = 30; public int Background = unchecked((int)0xFF000000);
        public List<VTrack> Tracks = new List<VTrack>();      // Tracks[0] is the bottom one: higher tracks are drawn over lower ones
        public List<string> Media = new List<string>();      // the media bin
        [ScriptIgnore] public string Path;
        [ScriptIgnore] public double Duration { get { double d = 0; foreach (var t in Tracks) foreach (var c in t.Clips) d = Math.Max(d, c.End); return d; } }
        public IEnumerable<VClip> AllClips { get { return Tracks.SelectMany(t => t.Clips); } }
        public VTrack TrackOf(VClip c) { return Tracks.FirstOrDefault(t => t.Clips.Contains(c)); }

        static JavaScriptSerializer Json() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 64 }; }
        public string ToJson() { return Json().Serialize(this); }
        public static VProject FromJson(string s)
        {
            var p = Json().Deserialize<VProject>(s) ?? new VProject();
            if (p.Tracks == null) p.Tracks = new List<VTrack>(); if (p.Media == null) p.Media = new List<string>();
            foreach (var t in p.Tracks) { if (t.Clips == null) t.Clips = new List<VClip>(); foreach (var c in t.Clips) { if (c.Zooms == null) c.Zooms = new List<VZoom>(); if (c.Text == null) c.Text = ""; if (c.TransIn == null) c.TransIn = ""; if (c.TransOut == null) c.TransOut = ""; } }
            p.Width = Math.Max(16, Math.Min(7680, p.Width)) & ~1; p.Height = Math.Max(16, Math.Min(4320, p.Height)) & ~1; p.Fps = Math.Max(5, Math.Min(60, p.Fps));
            return p;
        }
        public const string Ext = ".xlvideo";
        public void Save(string path) { File.WriteAllText(path, ToJson(), System.Text.Encoding.UTF8); Path = path; }
        public static VProject Load(string path)
        {
            var info = new FileInfo(path); if (info.Length > 64L << 20) throw new InvalidDataException("The project file is too big to be an XL-Capture video project.");
            var p = FromJson(File.ReadAllText(path)); p.Path = path; return p;
        }
    }

    // ------------------------------------------------------------------ the cursor's path in a recording (written beside it by the recorder)
    class CursorTrack
    {
        public struct Pt { public double T; public float X, Y; public bool Down; }
        public readonly List<Pt> Points = new List<Pt>();
        public static string FileFor(string video) { return video + ".cursor"; }
        public static CursorTrack Load(string video)
        {
            var f = FileFor(video); if (!File.Exists(f)) return null;
            var ct = new CursorTrack();
            foreach (var line in File.ReadAllLines(f))
            {
                var p = line.Split(' '); double t; float x, y;
                if (p.Length >= 4 && double.TryParse(p[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out t)
                    && float.TryParse(p[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out x)
                    && float.TryParse(p[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out y))
                    ct.Points.Add(new Pt { T = t, X = x, Y = y, Down = p[3] == "1" });
            }
            return ct.Points.Count > 0 ? ct : null;
        }
        public bool At(double t, out PointF pos)
        {
            pos = PointF.Empty; if (Points.Count == 0) return false;
            int i = Find(t); var a = Points[i]; if (i + 1 >= Points.Count) { pos = new PointF(a.X, a.Y); return true; }
            var b = Points[i + 1]; double k = b.T > a.T ? Math.Max(0, Math.Min(1, (t - a.T) / (b.T - a.T))) : 0;
            pos = new PointF((float)(a.X + (b.X - a.X) * k), (float)(a.Y + (b.Y - a.Y) * k)); return true;
        }
        int Find(double t) { int lo = 0, hi = Points.Count - 1; while (lo < hi) { int m = (lo + hi + 1) / 2; if (Points[m].T <= t) lo = m; else hi = m - 1; } return lo; }
        // the clicks (the moment the button went down) between a and b
        public IEnumerable<Pt> Clicks(double a, double b)
        {
            for (int i = Find(Math.Max(0, a)); i < Points.Count && Points[i].T <= b; i++)
                if (Points[i].Down && (i == 0 || !Points[i - 1].Down) && Points[i].T >= a) yield return Points[i];
        }
    }

    // ------------------------------------------------------------------ the media: small pictures for the preview and the timeline, and the sound
    class MediaEntry
    {
        public string Path; public MediaInfo Info; public bool IsImage, Failed; public string Error = "";
        public Bitmap Picture;                                   // an image file, whole
        public readonly List<double> Times = new List<double>(); public readonly List<byte[]> Frames = new List<byte[]>();      // the preview copies (JPEG), in time order
        public readonly List<double> ThumbTimes = new List<double>(); public readonly List<Bitmap> Thumbs = new List<Bitmap>();     // little pictures for the timeline, made with the preview copies (a few a second)
        public Bitmap ThumbAt(double t)
        {
            lock (Frames)
            {
                int n = ThumbTimes.Count; if (n == 0) return null; int lo = 0, hi = n - 1;
                while (lo < hi) { int m = (lo + hi + 1) / 2; if (ThumbTimes[m] <= t + 0.001) lo = m; else hi = m - 1; }
                return Thumbs[lo];
            }
        }
        public short[] Sound; public float[] Peaks;             // 48 kHz stereo; the loudest sample in each hundredth of a second
        public volatile bool FramesDone, SoundDone; public CursorTrack Cursor;
        public double Duration { get { return IsImage ? 5 : Info == null ? 0 : Info.Duration; } }
        public Size Size { get { return IsImage && Picture != null ? Picture.Size : Info == null ? new Size(16, 9) : new Size(Math.Max(1, Info.Width), Math.Max(1, Info.Height)); } }
        public bool HasVideo { get { return IsImage || (Info != null && Info.HasVideo); } }
        public bool HasAudio { get { return Info != null && Info.HasAudio; } }
        public int FrameIndex(double t)
        {
            lock (Frames)
            {
                int n = Times.Count; if (n == 0) return -1; int lo = 0, hi = n - 1;
                while (lo < hi) { int m = (lo + hi + 1) / 2; if (Times[m] <= t + 0.001) lo = m; else hi = m - 1; }
                return lo;
            }
        }
        public byte[] FrameBytes(int i) { lock (Frames) return i >= 0 && i < Frames.Count ? Frames[i] : null; }
    }

    static class MediaStore
    {
        static readonly Dictionary<string, MediaEntry> all = new Dictionary<string, MediaEntry>(StringComparer.OrdinalIgnoreCase);
        public static event Action<MediaEntry> Changed;      // raised on a worker thread
        public static readonly string[] ImageExt = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff" };
        public static readonly string[] VideoExt = { ".mp4", ".mov", ".wmv", ".avi", ".m4v", ".mkv", ".webm" };
        public static readonly string[] AudioExt = { ".wav", ".mp3", ".m4a", ".wma", ".aac" };
        public static bool Accepts(string path) { var e = System.IO.Path.GetExtension(path).ToLowerInvariant(); return ImageExt.Contains(e) || VideoExt.Contains(e) || AudioExt.Contains(e); }

        public static MediaEntry Get(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            MediaEntry m;
            lock (all)
            {
                if (all.TryGetValue(path, out m)) return m;
                m = new MediaEntry { Path = path }; all[path] = m;
            }
            var e = System.IO.Path.GetExtension(path).ToLowerInvariant();
            if (ImageExt.Contains(e))
            {
                m.IsImage = true; m.FramesDone = m.SoundDone = true;
                try { using (var b = new Bitmap(path)) { m.Picture = new Bitmap(b.Width, b.Height, PixelFormat.Format32bppPArgb); using (var g = Graphics.FromImage(m.Picture)) g.DrawImage(b, 0, 0, b.Width, b.Height); } } catch (Exception ex) { m.Failed = true; m.Error = ex.Message; }
                return m;
            }
            try { m.Info = MediaInfo.Read(path); } catch (Exception ex) { m.Failed = true; m.Error = ex.Message; m.FramesDone = m.SoundDone = true; return m; }
            // the recorder's cursor path, unless the video has been trimmed or cut since (its times would no longer match)
            try { m.Cursor = CursorTrack.Load(path); if (m.Cursor != null && Math.Abs(m.Cursor.Points[m.Cursor.Points.Count - 1].T - m.Info.Duration) > 1.0) m.Cursor = null; } catch { m.Cursor = null; }
            // the sound first (quick), then the pictures, on their own threads
            new Thread(delegate() { try { LoadSound(m); } catch { } m.SoundDone = true; Raise(m); }) { IsBackground = true }.Start();
            if (m.Info.HasVideo) new Thread(delegate() { try { LoadFrames(m); } catch (Exception ex) { m.Error = ex.Message; } m.FramesDone = true; Raise(m); }) { IsBackground = true, Priority = ThreadPriority.BelowNormal }.Start();
            else m.FramesDone = true;
            return m;
        }
        static void Raise(MediaEntry m) { var h = Changed; if (h != null) try { h(m); } catch { } }
        static void LoadSound(MediaEntry m)
        {
            if (!m.Info.HasAudio) return;
            var f = AudioDecoder.Read(m.Path); if (f == null) return;
            var s = new short[f.Length]; for (int i = 0; i < f.Length; i++) { float v = f[i]; s[i] = (short)(v >= 1f ? 32767 : v <= -1f ? -32768 : v * 32767f); }
            int per = AudioDecoder.Rate / 100; var peaks = new float[f.Length / 2 / per + 1];
            for (int i = 0; i < f.Length / 2; i++) { float a = Math.Max(Math.Abs(f[i * 2]), Math.Abs(f[i * 2 + 1])); int k = i / per; if (a > peaks[k]) peaks[k] = a; }
            m.Sound = s; m.Peaks = peaks;
        }
        // the preview copy: at most 960 pixels wide (640 for long videos) and 15 pictures a second, as JPEG
        static void LoadFrames(MediaEntry m)
        {
            int maxW = m.Info.Duration > 300 ? 640 : 960; double step = 1.0 / Math.Min(15, Math.Max(1, m.Info.Fps)), next = -1;
            var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
            var ep = new EncoderParameters(1); ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 78L);
            using (var r = new VideoReader(m.Path))
            {
                double k = Math.Min(1.0, maxW / (double)Math.Max(1, r.Width)); int w = Math.Max(2, (int)(r.Width * k)), h = Math.Max(2, (int)(r.Height * k)); int count = 0; double lastThumb = -1;
                Bitmap b;
                while ((b = r.Next()) != null)
                {
                    using (b)
                    {
                        if (r.Time + 0.0005 < next) continue;
                        next = (next < 0 ? r.Time : next) + step; if (next < r.Time) next = r.Time + step;
                        using (var small = new Bitmap(w, h, PixelFormat.Format24bppRgb))
                        {
                            using (var g = Graphics.FromImage(small)) { g.InterpolationMode = InterpolationMode.HighQualityBilinear; g.PixelOffsetMode = PixelOffsetMode.Half; g.DrawImage(b, 0, 0, w, h); }
                            Bitmap thumb = null;
                            if (r.Time - lastThumb >= 0.25 || lastThumb < 0)
                            {
                                lastThumb = r.Time; int th = 64, tw = Math.Max(8, w * th / Math.Max(1, h)); thumb = new Bitmap(tw, th, PixelFormat.Format32bppPArgb);
                                using (var tg = Graphics.FromImage(thumb)) { tg.InterpolationMode = InterpolationMode.HighQualityBilinear; tg.DrawImage(small, 0, 0, tw, th); }
                            }
                            using (var ms = new MemoryStream()) { small.Save(ms, codec, ep); lock (m.Frames) { m.Times.Add(r.Time); m.Frames.Add(ms.ToArray()); if (thumb != null) { m.ThumbTimes.Add(r.Time); m.Thumbs.Add(thumb); } } }
                        }
                    }
                    if (++count % 30 == 0) Raise(m);
                }
            }
        }
    }

    // ------------------------------------------------------------------ drawing one moment of the project
    static class VRender
    {
#if DEVCHECKS
        public static readonly Dictionary<string, double> Cost = new Dictionary<string, double>();      // time spent drawing each kind of clip (the dev check reads it)
#endif
        public static double Ease(double p) { p = Math.Max(0, Math.Min(1, p)); return p < 0.5 ? 4 * p * p * p : 1 - Math.Pow(-2 * p + 2, 3) / 2; }

        // the zoom-and-pan at local time t of a clip: scale and the centre shown (0..1)
        public static void ZoomAt(VClip c, double t, out double s, out double cx, out double cy)
        {
            s = 1; cx = 0.5; cy = 0.5;
            foreach (var z in c.Zooms.OrderBy(z => z.At))
            {
                if (t < z.At) break;
                double p = z.Len <= 0.01 ? 1 : Ease((t - z.At) / z.Len);
                s += (z.Scale - s) * p; cx += (z.Cx - cx) * p; cy += (z.Cy - cy) * p;
            }
            s = Math.Max(1, s); double half = 0.5 / s; cx = Math.Max(half, Math.Min(1 - half, cx)); cy = Math.Max(half, Math.Min(1 - half, cy));
        }

        // how far a clip's start and end transitions have got at timeline time t (1 = done / not started)
        public static double InP(VClip c, double t) { return c.TransIn.Length == 0 || c.TransInLen <= 0.01 ? 1 : Math.Max(0, Math.Min(1, (t - c.Start) / c.TransInLen)); }
        public static double OutP(VClip c, double t) { return c.TransOut.Length == 0 || c.TransOutLen <= 0.01 ? 1 : Math.Max(0, Math.Min(1, (c.End - t) / c.TransOutLen)); }

        // the clip's box on the canvas, in project pixels (before transitions)
        public static RectangleF BoxOf(VProject p, VClip c)
        {
            if (c.HasMedia)
            {
                var m = MediaStore.Get(c.File); var sz = m == null ? new Size(16, 9) : m.Size;
                double fit = Math.Min(p.Width / (double)sz.Width, p.Height / (double)sz.Height) * c.Scale;
                float w = (float)(sz.Width * fit), h = (float)(sz.Height * fit);
                return new RectangleF((float)(p.Width / 2.0 + c.X - w / 2), (float)(p.Height / 2.0 + c.Y - h / 2), w, h);
            }
            if (c.Kind == VKind.Arrow)
            {
                float x1 = (float)(p.Width / 2.0 + c.X), y1 = (float)(p.Height / 2.0 + c.Y), x2 = (float)(p.Width / 2.0 + c.X2), y2 = (float)(p.Height / 2.0 + c.Y2);
                return RectangleF.FromLTRB(Math.Min(x1, x2), Math.Min(y1, y2), Math.Max(x1, x2), Math.Max(y1, y2));
            }
            if (c.Kind == VKind.SlideCallout)
            {
                // against the right edge; only its height on the canvas can change
                var L = CalloutLayout(p, c); return new RectangleF(p.Width - L.W, (float)(p.Height / 2.0 + c.Y - L.H / 2), L.W, L.H);
            }
            float bw = (float)(c.W * c.Scale), bh = (float)(c.H * c.Scale);
            return new RectangleF((float)(p.Width / 2.0 + c.X - bw / 2), (float)(p.Height / 2.0 + c.Y - bh / 2), bw, bh);
        }

        // frames(clip, source time) gives the clip's picture at that time (owned by the caller of Render's provider; not disposed here)
        [ThreadStatic] static bool draft;      // a quick drawing while something is being dragged: pictures scaled without smoothing, shadows without anti-aliasing
        public static void Render(Bitmap target, VProject p, double t, Func<VClip, double, Bitmap> frames, bool preview, bool quick = false)
        {
            draft = quick;
            using (var g = Graphics.FromImage(target))
            {
                float k = target.Width / (float)p.Width;
                g.Clear(System.Drawing.Color.FromArgb(p.Background));
                g.SmoothingMode = SmoothingMode.AntiAlias; g.InterpolationMode = quick ? InterpolationMode.NearestNeighbor : preview ? InterpolationMode.HighQualityBilinear : InterpolationMode.HighQualityBicubic;      // in GDI+ "high quality" bilinear is several times faster than plain bilinear for enlarging g.PixelOffsetMode = PixelOffsetMode.Half;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.ScaleTransform(k, k);
                foreach (var track in p.Tracks)
                {
                    if (track.Hidden) continue;
                    foreach (var c in track.Clips)
                    {
                        if (t < c.Start || t >= c.End) continue;
#if DEVCHECKS
                        var sw = System.Diagnostics.Stopwatch.StartNew();
#endif
                        try { DrawClip(g, target, k, p, c, t, frames); } catch { }
#if DEVCHECKS
                        double ms; Cost.TryGetValue(c.Kind, out ms); Cost[c.Kind] = ms + sw.Elapsed.TotalMilliseconds;
#endif
                    }
                }
            }
        }

        static void DrawClip(Graphics g, Bitmap target, float k, VProject p, VClip c, double t, Func<VClip, double, Bitmap> frames)
        {
            double ip = InP(c, t), op = OutP(c, t); double alpha = c.Opacity; float dx = 0, dy = 0; double sc = 1; RectangleF? wipe = null;
            var box = BoxOf(p, c);
            Action<string, double> apply = delegate(string kind, double prog)
            {
                double e = Ease(prog);
                switch (kind)
                {
                    case "fade": alpha *= e; break;
                    case "slide-left": dx += (float)((1 - e) * -(box.Right + 20)); break;
                    case "slide-right": dx += (float)((1 - e) * (p.Width - box.Left + 20)); break;
                    case "slide-up": dy += (float)((1 - e) * (p.Height - box.Top + 20)); break;
                    case "wipe": wipe = new RectangleF(box.X, box.Y - 2, (float)(box.Width * e), box.Height + 4); break;
                    case "zoom": sc *= 0.3 + 0.7 * e; alpha *= e; break;
                    case "pop": { double b = prog < 1 ? 1 + Math.Sin(Math.Min(1, prog) * Math.PI) * 0.15 * (1 - prog) : 1; sc *= Math.Min(1, prog * 2) * b; alpha *= Math.Min(1, prog * 3); break; }
                }
            };
            if (ip < 1) apply(c.TransIn, ip);
            if (op < 1) apply(c.TransOut, op);
            if (alpha <= 0.003 || sc <= 0.003) return;

            var st = g.Save();
            float cxp = box.X + box.Width / 2 + dx, cyp = box.Y + box.Height / 2 + dy;
            g.TranslateTransform(cxp, cyp); if (c.Rotation != 0) g.RotateTransform((float)c.Rotation); if (sc != 1) g.ScaleTransform((float)sc, (float)sc); g.TranslateTransform(-box.Width / 2, -box.Height / 2);
            var local = new RectangleF(0, 0, box.Width, box.Height);
            if (wipe.HasValue) g.SetClip(new RectangleF(wipe.Value.X - box.X, wipe.Value.Y - box.Y, wipe.Value.Width, wipe.Value.Height), CombineMode.Intersect);
            if (c.HasMedia) DrawMedia(g, c, t, local, alpha, frames);
            else DrawAnnotation(g, target, k, p, c, local, alpha, box, dx, dy, t);
            g.Restore(st);
        }

        // a colour matrix makes GDI+ work pixel by pixel (several times slower), so it is used only when a clip needs one
        static ImageAttributes Look(VClip c, double alpha)
        {
            if (!c.Sepia && !c.Gray && c.Brightness == 0 && c.Contrast == 0 && alpha >= 0.999) { var plain = new ImageAttributes(); plain.SetWrapMode(WrapMode.TileFlipXY); return plain; }
            float a = (float)Math.Max(0, Math.Min(1, alpha)); float b = (float)(c.Brightness / 100.0), ct = (float)(1 + c.Contrast / 100.0); float off = b + 0.5f * (1 - ct);
            float[][] m;
            if (c.Sepia) m = new[] { new[] { .393f * ct, .349f * ct, .272f * ct, 0, 0 }, new[] { .769f * ct, .686f * ct, .534f * ct, 0, 0 }, new[] { .189f * ct, .168f * ct, .131f * ct, 0, 0 }, new[] { 0f, 0, 0, a, 0 }, new[] { off, off, off, 0, 1 } };
            else if (c.Gray) m = new[] { new[] { .299f * ct, .299f * ct, .299f * ct, 0, 0 }, new[] { .587f * ct, .587f * ct, .587f * ct, 0, 0 }, new[] { .114f * ct, .114f * ct, .114f * ct, 0, 0 }, new[] { 0f, 0, 0, a, 0 }, new[] { off, off, off, 0, 1 } };
            else m = new[] { new[] { ct, 0, 0, 0, 0 }, new[] { 0, ct, 0, 0, 0 }, new[] { 0, 0, ct, 0, 0 }, new[] { 0f, 0, 0, a, 0 }, new[] { off, off, off, 0, 1 } };
            var ia = new ImageAttributes(); ia.SetColorMatrix(new ColorMatrix(m)); ia.SetWrapMode(WrapMode.TileFlipXY); return ia;
        }

        static void DrawMedia(Graphics g, VClip c, double t, RectangleF r, double alpha, Func<VClip, double, Bitmap> frames)
        {
            var m = MediaStore.Get(c.File); if (m == null || !m.HasVideo) return;
            double local = t - c.Start, src = c.SrcAt(local);
            var bmp = frames(c, src); if (bmp == null) return;
            double s, cx, cy; ZoomAt(c, local, out s, out cx, out cy);
            float sw = bmp.Width / (float)s, sh = bmp.Height / (float)s; var srcR = new RectangleF((float)(cx * bmp.Width - sw / 2), (float)(cy * bmp.Height - sh / 2), sw, sh);
            // a quick drawing leaves out the shadow and the rounded corners; the proper drawing a moment later puts them back
            GraphicsPath round = c.Corners > 0 && !draft ? Theme.RoundRect(Rectangle.Round(r), (int)c.Corners) : null;
            if (c.Shadow && !draft)
            {
                var sm = g.SmoothingMode; if (draft) g.SmoothingMode = SmoothingMode.None;
                for (int i = 3; i >= 1; i--)
                {
                    using (var b = new SolidBrush(System.Drawing.Color.FromArgb((int)(34 * alpha), 0, 0, 0)))
                    using (var pth = Theme.RoundRect(Rectangle.Round(new RectangleF(r.X + i * 4 - 6, r.Y + i * 4 - 2, r.Width + 12 - i * 4 + 6, r.Height + 12 - i * 4 + 6)), (int)Math.Max(4, c.Corners + i * 4))) g.FillPath(b, pth);
                }
                g.SmoothingMode = sm;
            }
            var st = g.Save();
            if (round != null) g.SetClip(round, CombineMode.Intersect);
            using (var ia = Look(c, alpha)) g.DrawImage(bmp, ToPoints(r), srcR, GraphicsUnit.Pixel, ia);
            // cursor effects, from the path the recorder kept (in the recording's own pixels)
            if (m.Cursor != null && (c.CursorHighlight || c.ClickRings || c.CursorMagnify))
            {
                var size = m.Size; Func<PointF, PointF> map = delegate(PointF q) { return new PointF(r.X + (float)((q.X / size.Width - (cx - 0.5 / s)) * s * r.Width), r.Y + (float)((q.Y / size.Height - (cy - 0.5 / s)) * s * r.Height)); };
                float unit = r.Width / 1000f;
                PointF at;
                if (m.Cursor.At(src, out at))
                {
                    var q = map(at);
                    if (c.CursorMagnify)
                    {
                        float rad = 70 * unit; var lens = new RectangleF(q.X - rad, q.Y - rad, rad * 2, rad * 2);
                        float bx = (float)(at.X / size.Width * bmp.Width), by = (float)(at.Y / size.Height * bmp.Height), bs = (float)(rad / (r.Width / bmp.Width) / 2 / s);
                        using (var pth = new GraphicsPath()) { pth.AddEllipse(lens); var s2 = g.Save(); g.SetClip(pth, CombineMode.Intersect); g.DrawImage(bmp, lens, new RectangleF(bx - bs, by - bs, bs * 2, bs * 2), GraphicsUnit.Pixel); g.Restore(s2); }
                        using (var pen = new Pen(System.Drawing.Color.FromArgb((int)(220 * alpha), 255, 255, 255), 3 * unit)) g.DrawEllipse(pen, lens);
                    }
                    if (c.CursorHighlight) { float rad = 26 * unit; using (var b = new SolidBrush(System.Drawing.Color.FromArgb((int)(110 * alpha), 255, 230, 0))) g.FillEllipse(b, q.X - rad, q.Y - rad, rad * 2, rad * 2); }
                }
                if (c.ClickRings)
                    foreach (var ck in m.Cursor.Clicks(src - 0.5, src))
                    {
                        double age = (src - ck.T) / 0.5; var q = map(new PointF(ck.X, ck.Y)); float rad = (float)((10 + 40 * age) * unit);
                        using (var pen = new Pen(System.Drawing.Color.FromArgb((int)(230 * (1 - age) * alpha), 214, 43, 43), 4 * unit)) g.DrawEllipse(pen, q.X - rad, q.Y - rad, rad * 2, rad * 2);
                    }
            }
            g.Restore(st);
            if (c.Border > 0) using (var pen = new Pen(System.Drawing.Color.FromArgb((int)(255 * alpha), System.Drawing.Color.FromArgb(c.BorderColor)), (float)c.Border)) { if (round != null) g.DrawPath(pen, round); else g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height); }
            if (round != null) round.Dispose();
        }
        static PointF[] ToPoints(RectangleF r) { return new[] { new PointF(r.Left, r.Top), new PointF(r.Right, r.Top), new PointF(r.Left, r.Bottom) }; }

        static Color A(int argb, double alpha) { var c = System.Drawing.Color.FromArgb(argb); return System.Drawing.Color.FromArgb((int)Math.Max(0, Math.Min(255, c.A * alpha)), c); }

        // ---- the slide-in callout's text, wrapped to at most 40% of the canvas width
        public class CoSeg { public string Text; public VRun Style; public float X, W, Ascent; public int Start; }
        public class CoLine { public float Y, H, Base; public List<CoSeg> Segs = new List<CoSeg>(); }
        public class CoLayout { public float Px, Pad, W, H; public List<CoLine> Lines; public int Total; }
        public static List<VRun> RunsOf(VClip c) { return c.Runs != null && c.Runs.Count > 0 ? c.Runs : new List<VRun> { new VRun { Text = c.Text ?? "", Bold = c.Bold } }; }
        public static string PlainOf(List<VRun> runs) { return string.Concat(runs.Select(r => r.Text)); }
        public static Font RunFont(VClip c, VRun r, float k = 1)
        {
            var st = (r.Bold ? FontStyle.Bold : 0) | (r.Italic ? FontStyle.Italic : 0) | (r.Underline ? FontStyle.Underline : 0); float size = (float)Math.Max(4, c.FontSize * r.Scale * k);
            try { return new Font(r.Font ?? c.FontName ?? "Segoe UI", size, st, GraphicsUnit.Pixel); } catch { return new Font("Segoe UI", size, st, GraphicsUnit.Pixel); }
        }
        static float AscentOf(Font f) { var ff = f.FontFamily; return f.Size * ff.GetCellAscent(f.Style) / Math.Max(1, ff.GetEmHeight(f.Style)); }
        static float DescentOf(Font f) { var ff = f.FontFamily; return f.Size * ff.GetCellDescent(f.Style) / Math.Max(1, ff.GetEmHeight(f.Style)); }
        static readonly Dictionary<string, CoLayout> coCache = new Dictionary<string, CoLayout>();
        static readonly Bitmap measureBmp = new Bitmap(1, 1);

        public static Font CalloutFont(VClip c) { return new Font(c.FontName ?? "Segoe UI", (float)Math.Max(6, c.FontSize), c.Bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel); }
        static StringFormat Typo() { var sf = (StringFormat)StringFormat.GenericTypographic.Clone(); sf.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap; return sf; }
        public static CoLayout CalloutLayout(VProject p, VClip c)
        {
            var runs = RunsOf(c); float px = (float)Math.Max(6, c.FontSize);
            string key = string.Join("\u0001", runs.Select(r => r.Text + "\u0002" + r.Bold + r.Italic + r.Underline + r.Scale + "|" + r.Color + "|" + r.Font)) + "|" + px + "|" + p.Width + "|" + c.FontName + "|" + c.CoW + "|" + c.CoH;
            lock (coCache)
            {
                CoLayout L; if (coCache.TryGetValue(key, out L)) return L;
                if (coCache.Count > 400) coCache.Clear();
                float pad = px * 0.7f, maxW = (float)(c.CoW > 0 ? c.CoW : p.Width * 0.4) - 2 * pad;
                var lines = new List<CoLine>(); var line = new CoLine(); float x = 0, mw = 0; int chars = 0; bool wrapped = false;
                var lineFonts = new List<Font>(); Font baseFont = RunFont(c, new VRun());
                Action endLine = delegate
                {
                    float asc = 0, desc = 0;
                    foreach (var f in lineFonts) { asc = Math.Max(asc, AscentOf(f)); desc = Math.Max(desc, DescentOf(f)); }
                    if (lineFonts.Count == 0) { asc = AscentOf(baseFont); desc = DescentOf(baseFont); }
                    float size = lineFonts.Count == 0 ? baseFont.Size : lineFonts.Max(f => f.Size);
                    line.H = size * 1.3f; line.Base = (line.H - (asc + desc)) / 2 + asc; mw = Math.Max(mw, x);
                    lines.Add(line); line = new CoLine(); x = 0; lineFonts.Clear();
                };
                var made = new List<Font>();
                try
                {
                    using (var g = Graphics.FromImage(measureBmp)) using (var sf = Typo())
                        foreach (var r in runs)
                        {
                            var f = RunFont(c, r); made.Add(f); float asc = AscentOf(f); string text = (r.Text ?? "").Replace("\r", "");
                            int i = 0;
                            while (i < text.Length)
                            {
                                // the next piece: a line break, a stretch of spaces, or a word
                                int j = i; string piece;
                                if (text[i] == '\n') { endLine(); chars++; i++; wrapped = false; continue; }
                                if (text[i] == ' ' || text[i] == '\t') { while (j < text.Length && (text[j] == ' ' || text[j] == '\t')) j++; }
                                else { while (j < text.Length && text[j] != ' ' && text[j] != '\t' && text[j] != '\n') j++; }
                                piece = text.Substring(i, j - i); bool space = piece[0] == ' ' || piece[0] == '\t';
                                float w = g.MeasureString(piece, f, int.MaxValue, sf).Width;
                                if (!space && x + w > maxW && line.Segs.Any(s => s.Text.Trim().Length > 0)) { endLine(); wrapped = true; }
                                if (space && wrapped && line.Segs.Count == 0) { chars += piece.Length; i = j; continue; }      // spaces that fall at a wrap are not shown
                                wrapped = false;
                                line.Segs.Add(new CoSeg { Text = piece, Style = r, X = x, W = w, Ascent = asc, Start = chars });
                                if (!lineFonts.Contains(f)) lineFonts.Add(f);
                                x += w; chars += piece.Length; i = j;
                            }
                        }
                    endLine();
                }
                finally { foreach (var f in made) f.Dispose(); baseFont.Dispose(); }
                float y = pad; foreach (var ln in lines) { ln.Y = y; y += ln.H; }
                float w0 = (float)(c.CoW > 0 ? c.CoW : Math.Ceiling(Math.Max(px * 3, mw + 2 * pad))), h0 = (float)Math.Max(c.CoH, Math.Ceiling(y + pad));
                L = new CoLayout { Px = px, Pad = pad, Lines = lines, W = w0, H = h0, Total = chars };
                coCache[key] = L; return L;
            }
        }
        // how long a slide-in callout needs: in, typing, two seconds to read, out
        public static double CalloutLength(VProject p, VClip c) { return Math.Max(4, c.SlideTime * 2 + (c.TypeSpeed > 0 ? CalloutLayout(p, c).Total / c.TypeSpeed : 0) + 2); }

        static void DrawAnnotation(Graphics g, Bitmap target, float k, VProject p, VClip c, RectangleF r, double alpha, RectangleF box, float dx, float dy, double t)
        {
            float th = (float)Math.Max(1, c.Thickness);
            switch (c.Kind)
            {
                case VKind.Box:
                {
                    // a line of round dots that runs clockwise round the box from its top-left corner, then stays
                    double prog = c.DrawTime <= 0.01 ? 1 : Math.Max(0, Math.Min(1, (t - c.Start) / c.DrawTime)); if (prog <= 0) break;
                    using (var pen = new Pen(A(c.Color, alpha), th) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round, DashCap = DashCap.Round })
                    {
                        pen.DashPattern = new[] { 0.001f, 2.2f };
                        if (prog >= 1)
                        {
                            // drawn: the dots keep marching round clockwise until the box ends (a rectangle is drawn clockwise from its top-left corner,
                            // so a negative offset moves the dots forward along it; the offset is in line widths, one dot every 2.2)
                            if (c.Spin > 0) pen.DashOffset = (float)(-((t - c.Start - c.DrawTime) * c.Spin * 2.2) % 2.2);
                            g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height); break;
                        }
                        double e = 0.5 - Math.Cos(Math.PI * prog) / 2, left = e * 2 * (r.Width + r.Height);
                        var pts = new[] { new PointF(r.Left, r.Top), new PointF(r.Right, r.Top), new PointF(r.Right, r.Bottom), new PointF(r.Left, r.Bottom), new PointF(r.Left, r.Top) };
                        var path = new List<PointF> { pts[0] };
                        for (int i = 1; i < 5 && left > 0; i++)
                        {
                            float sl = (float)Math.Sqrt(Math.Pow(pts[i].X - pts[i - 1].X, 2) + Math.Pow(pts[i].Y - pts[i - 1].Y, 2)); float f = (float)Math.Min(1, left / Math.Max(0.001, sl));
                            path.Add(new PointF(pts[i - 1].X + (pts[i].X - pts[i - 1].X) * f, pts[i - 1].Y + (pts[i].Y - pts[i - 1].Y) * f)); left -= sl;
                        }
                        if (path.Count > 1) g.DrawLines(pen, path.ToArray());
                    }
                    break;
                }
                case VKind.SlideCallout:
                {
                    // slides in from the right edge, types its text with a caret, slides back out at its end
                    var L = CalloutLayout(p, c);
                    double inP = c.SlideTime <= 0.01 ? 1 : Math.Max(0, Math.Min(1, (t - c.Start) / c.SlideTime)), outP = c.SlideTime <= 0.01 ? 1 : Math.Max(0, Math.Min(1, (c.End - t) / c.SlideTime));
                    double m = Math.Min(inP, outP); float off = (float)((1 - (1 - Math.Pow(1 - m, 3))) * L.W); if (off >= L.W) break;
                    int n = c.TypeSpeed <= 0 ? L.Total : (int)Math.Max(0, Math.Min(L.Total, Math.Floor((t - c.Start - c.SlideTime) * c.TypeSpeed)));
                    float x = r.X + off, y = r.Y, rad = L.Px * 0.35f;
                    using (var path = new GraphicsPath())
                    {
                        path.AddLine(x + rad, y, x + L.W + 2, y); path.AddLine(x + L.W + 2, y, x + L.W + 2, y + L.H); path.AddLine(x + L.W + 2, y + L.H, x + rad, y + L.H);
                        path.AddArc(x, y + L.H - rad * 2, rad * 2, rad * 2, 90, 90); path.AddArc(x, y, rad * 2, rad * 2, 180, 90); path.CloseFigure();
                        using (var b = new SolidBrush(A(c.Fill, alpha))) g.FillPath(b, path);
                    }
                    var fonts = new Dictionary<VRun, Font>();
                    try
                    {
                        using (var sf = Typo())
                        {
                            float tx = x + L.Pad; bool caretDone = n >= L.Total; float lastX = tx, lastTop = y + L.Pad, lastH = L.Px;
                            foreach (var ln in L.Lines)
                            {
                                foreach (var sg in ln.Segs)
                                {
                                    int shown = Math.Max(0, Math.Min(sg.Text.Length, n - sg.Start)); if (shown <= 0 && sg.Start >= n) { if (!caretDone) break; continue; }
                                    Font f; if (!fonts.TryGetValue(sg.Style, out f)) { f = RunFont(c, sg.Style); fonts[sg.Style] = f; }
                                    string sub = sg.Text.Substring(0, shown); float top = y + ln.Y + ln.Base - sg.Ascent;
                                    using (var b = new SolidBrush(A(sg.Style.Color != 0 ? sg.Style.Color : c.TextColor, alpha))) g.DrawString(sub, f, b, tx + sg.X, top, sf);
                                    lastX = tx + sg.X + (shown == sg.Text.Length ? sg.W : g.MeasureString(sub, f, int.MaxValue, sf).Width); lastTop = top; lastH = f.Size;
                                }
                            }
                            if (!caretDone) using (var b = new SolidBrush(A(c.TextColor, alpha))) g.FillRectangle(b, lastX + 2, lastTop, Math.Max(2, L.Px * 0.06f), lastH * 1.05f);
                        }
                    }
                    finally { foreach (var f in fonts.Values) f.Dispose(); }
                    break;
                }
                case VKind.Rect: using (var pen = new Pen(A(c.Color, alpha), th) { LineJoin = LineJoin.Round }) { if ((c.Fill >> 24 & 255) > 0) using (var b = new SolidBrush(A(c.Fill, alpha))) g.FillRectangle(b, r); g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height); } break;
                case VKind.Ellipse: using (var pen = new Pen(A(c.Color, alpha), th)) g.DrawEllipse(pen, r); break;
                case VKind.Highlight: using (var b = new SolidBrush(System.Drawing.Color.FromArgb((int)(100 * alpha), System.Drawing.Color.FromArgb(c.Color)))) g.FillRectangle(b, r); break;
                case VKind.Arrow:
                {
                    // the arrow is drawn in its own box: from the start corner to the end corner
                    float x1 = (float)(p.Width / 2.0 + c.X) - box.X, y1 = (float)(p.Height / 2.0 + c.Y) - box.Y, x2 = (float)(p.Width / 2.0 + c.X2) - box.X, y2 = (float)(p.Height / 2.0 + c.Y2) - box.Y;
                    using (var pen = new Pen(A(c.Color, alpha), th) { StartCap = LineCap.Round, CustomEndCap = new AdjustableArrowCap(3.2f, 3.6f, true) }) g.DrawLine(pen, x1, y1, x2, y2);
                    break;
                }
                case VKind.Text:
                case VKind.Callout:
                case VKind.Keystroke:
                {
                    if (c.Kind != VKind.Text)
                    {
                        using (var path = Theme.RoundRect(Rectangle.Round(r), (int)Math.Min(r.Height / 2, c.Kind == VKind.Keystroke ? 14 : 18)))
                        {
                            for (int i = 3; i >= 1; i--) using (var sb = new SolidBrush(System.Drawing.Color.FromArgb((int)(20 * alpha), 0, 0, 0))) { var s2 = g.Save(); g.TranslateTransform(0, i * 2); g.FillPath(sb, path); g.Restore(s2); }
                            using (var b = new SolidBrush(A(c.Fill, alpha))) g.FillPath(b, path);
                            if (c.Kind == VKind.Callout) using (var pen = new Pen(A(c.Color, alpha), Math.Max(2, th / 2))) g.DrawPath(pen, path);
                        }
                    }
                    using (var f = new Font(c.FontName ?? "Segoe UI", (float)Math.Max(6, c.FontSize), c.Bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
                    using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    {
                        var tr = RectangleF.Inflate(r, -Math.Min(r.Width / 4, 16), -Math.Min(r.Height / 4, 8));
                        if (c.Kind == VKind.Text) using (var sh = new SolidBrush(System.Drawing.Color.FromArgb((int)(120 * alpha), 0, 0, 0))) { var s2 = g.Save(); g.TranslateTransform(2, 3); g.DrawString(c.Text, f, sh, tr, sf); g.Restore(s2); }
                        using (var b = new SolidBrush(A(c.TextColor, alpha))) g.DrawString(c.Text, f, b, tr, sf);
                    }
                    break;
                }
                case VKind.Blur:
                case VKind.Spotlight:
                {
                    // these change what is already drawn: work on the target's pixels in output pixels
                    g.Flush();
                    var outR = Rectangle.Round(new RectangleF((box.X + dx) * k, (box.Y + dy) * k, box.Width * k, box.Height * k));
                    outR.Intersect(new Rectangle(0, 0, target.Width, target.Height)); if (outR.Width < 2 || outR.Height < 2) break;
                    var st = g.Save(); g.ResetTransform();
                    if (c.Kind == VKind.Blur)
                    {
                        int cell = Math.Max(2, (int)(c.Thickness * 2 * k));
                        using (var part = target.Clone(outR, PixelFormat.Format32bppArgb))
                        using (var small = new Bitmap(Math.Max(1, outR.Width / cell), Math.Max(1, outR.Height / cell)))
                        {
                            using (var sg = Graphics.FromImage(small)) { sg.InterpolationMode = InterpolationMode.HighQualityBilinear; sg.DrawImage(part, 0, 0, small.Width, small.Height); }
                            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                            using (var ia = new ImageAttributes()) { ia.SetWrapMode(WrapMode.TileFlipXY); ia.SetColorMatrix(new ColorMatrix { Matrix33 = (float)alpha }); g.DrawImage(small, outR, 0, 0, small.Width, small.Height, GraphicsUnit.Pixel, ia); }
                        }
                    }
                    else
                    {
                        using (var reg = new Region(new Rectangle(0, 0, target.Width, target.Height)))
                        using (var hole = new GraphicsPath())
                        {
                            hole.AddEllipse(outR); reg.Exclude(hole);
                            using (var b = new SolidBrush(System.Drawing.Color.FromArgb((int)(150 * alpha), 0, 0, 0))) g.FillRegion(b, reg);
                        }
                    }
                    g.Restore(st);
                    break;
                }
            }
        }

        // ---- sound: the project's mix from time `from`, frames stereo frames at 48 kHz, added into buf (interleaved floats)
        public static void Mix(VProject p, double from, float[] buf, int frames)
        {
            const double R = AudioDecoder.Rate;
            foreach (var track in p.Tracks)
            {
                if (track.Mute) continue;
                foreach (var c in track.Clips)
                {
                    if (c.Kind != VKind.Media || c.Volume <= 0) continue;
                    double end = from + frames / R; if (c.End <= from || c.Start >= end) continue;
                    var m = MediaStore.Get(c.File); var s = m == null ? null : m.Sound; if (s == null) continue;
                    long n = s.Length / 2;
                    int i0 = Math.Max(0, (int)Math.Floor((c.Start - from) * R)), i1 = Math.Min(frames, (int)Math.Ceiling((c.End - from) * R));
                    for (int i = i0; i < i1; i++)
                    {
                        double tt = from + i / R, local = tt - c.Start; if (local < 0 || tt >= c.End) continue;
                        if (!c.Moving(local)) continue;      // a held frame is silent
                        double pos = c.SrcAt(local) * R; long a = (long)pos; if (a < 0 || a + 1 >= n) continue; double f = pos - a;
                        double gain = c.Volume;
                        if (c.FadeIn > 0.01 && local < c.FadeIn) gain *= local / c.FadeIn;
                        if (c.FadeOut > 0.01 && c.End - tt < c.FadeOut) gain *= (c.End - tt) / c.FadeOut;
                        if (c.TransIn == "fade") gain *= InP(c, tt); if (c.TransOut == "fade") gain *= OutP(c, tt);
                        float l = (float)((s[a * 2] + (s[a * 2 + 2] - s[a * 2]) * f) / 32768.0 * gain), r = (float)((s[a * 2 + 1] + (s[a * 2 + 3] - s[a * 2 + 1]) * f) / 32768.0 * gain);
                        buf[i * 2] += l; buf[i * 2 + 1] += r;
                    }
                }
            }
        }
    }

    // ------------------------------------------------------------------ the preview's pictures: the small copies, decoded when needed
    class PreviewFrames : IDisposable
    {
        const int Keep = 40;      // about 80 MB of 960-wide pictures
        readonly Dictionary<string, Bitmap> cache = new Dictionary<string, Bitmap>(); readonly LinkedList<string> order = new LinkedList<string>();
        public Bitmap Get(VClip c, double src)
        {
            var m = MediaStore.Get(c.File); if (m == null) return null;
            if (m.IsImage) return m.Picture;
            int i = m.FrameIndex(src); if (i < 0) return null;
            string key = c.File + "|" + i; Bitmap b;
            if (cache.TryGetValue(key, out b)) { order.Remove(key); order.AddFirst(key); return b; }
            var bytes = m.FrameBytes(i); if (bytes == null) return null;
            b = Premultiplied(bytes); cache[key] = b; order.AddFirst(key);
            // the picture just dropped may still be on screen in this paint, so it is let go of a little later rather than disposed here
            while (order.Count > Keep) { var old = order.Last.Value; order.RemoveLast(); var ob = cache[old]; cache.Remove(old); retired.Add(ob); }
            return b;
        }
        readonly List<Bitmap> retired = new List<Bitmap>();
        public void AfterPaint() { foreach (var b in retired) b.Dispose(); retired.Clear(); }
        // a JPEG as a premultiplied 32-bit bitmap: GDI+ draws these several times faster than any other format
        public static Bitmap Premultiplied(byte[] jpeg)
        {
            using (var ms = new MemoryStream(jpeg)) using (var b = Image.FromStream(ms, false, false))
            {
                var o = new Bitmap(b.Width, b.Height, PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(o)) { g.CompositingMode = CompositingMode.SourceCopy; g.InterpolationMode = InterpolationMode.NearestNeighbor; g.DrawImage(b, 0, 0, b.Width, b.Height); }
                return o;
            }
        }
        public void Trim(VProject p) { }      // the cache keeps pictures by file and frame, so clips that went need nothing done
        public void Dispose() { foreach (var b in cache.Values) b.Dispose(); cache.Clear(); order.Clear(); AfterPaint(); }
    }

    // ------------------------------------------------------------------ the export: every picture at full size, read from the files in order
    static class VExport
    {
        class Src : IDisposable
        {
            public VideoReader R; public Bitmap Cur, Next; public double CurT = -1, NextT = -1; public bool Ended;
            public void Dispose() { if (Cur != null) Cur.Dispose(); if (Next != null) Next.Dispose(); if (R != null) R.Dispose(); }
        }
        // writes the project to an MP4; progress(0..1); returns false when cancelled
        public static bool Run(VProject p, string mp4, Action<double> progress, Func<bool> cancelled)
        {
            double dur = p.Duration; if (dur <= 0.05) throw new InvalidOperationException("The timeline is empty.");
            int fps = p.Fps, total = (int)Math.Ceiling(dur * fps); bool audio = p.AllClips.Any(c => c.Kind == VKind.Media && MediaStore.Get(c.File) != null && MediaStore.Get(c.File).HasAudio);
            // the sound must be read before it can be mixed
            foreach (var c in p.AllClips.Where(c => c.HasMedia)) { var m = MediaStore.Get(c.File); while (m != null && !m.SoundDone) { if (cancelled()) return false; Thread.Sleep(50); } }
            var srcs = new Dictionary<VClip, Src>(); string tmp = mp4 + ".part.mp4";
            try
            {
                using (var w = new Mp4Writer(tmp, p.Width, p.Height, fps, audio))
                using (var frame = new Bitmap(w.Width, w.Height, PixelFormat.Format32bppRgb))
                {
                    var abuf = new float[(AudioDecoder.Rate / fps + 2) * 2]; long audioDone = 0;
                    Func<VClip, double, Bitmap> get = delegate(VClip c, double src)
                    {
                        var m = MediaStore.Get(c.File); if (m == null) return null; if (m.IsImage) return m.Picture;
                        Src s; if (!srcs.TryGetValue(c, out s)) { s = new Src { R = new VideoReader(c.File) }; s.R.Seek(Math.Max(0, src - 0.05)); srcs[c] = s; }
                        if (s.Cur != null && src < s.CurT - 0.2) { s.Dispose(); s = new Src { R = new VideoReader(c.File) }; s.R.Seek(Math.Max(0, src - 0.05)); srcs[c] = s; }      // went back: start again there
                        // move on until the next picture is later than the time wanted
                        while (!s.Ended)
                        {
                            if (s.Next == null) { s.Next = s.R.Next(); if (s.Next == null) { s.Ended = true; break; } s.NextT = s.R.Time; }
                            if (s.Cur == null || s.NextT <= src + 0.0005) { if (s.Cur != null) s.Cur.Dispose(); s.Cur = s.Next; s.CurT = s.NextT; s.Next = null; }
                            else break;
                        }
                        return s.Cur;
                    };
                    for (int n = 0; n < total; n++)
                    {
                        if (cancelled()) return false;
                        double t = n / (double)fps;
                        VRender.Render(frame, p, t, get, false);
                        w.AddFrame(frame);
                        if (audio)
                        {
                            long want = (long)Math.Round((n + 1) * (double)AudioDecoder.Rate / fps); int cnt = (int)(want - audioDone);
                            if (cnt > 0) { if (abuf.Length < cnt * 2) abuf = new float[cnt * 2]; Array.Clear(abuf, 0, cnt * 2); VRender.Mix(p, audioDone / (double)AudioDecoder.Rate, abuf, cnt); w.AddAudio(abuf, 0, cnt * 2); audioDone = want; }
                        }
                        // clips that have ended let go of their files
                        foreach (var c in srcs.Keys.Where(c => c.End <= t).ToList()) { srcs[c].Dispose(); srcs.Remove(c); }
                        if (progress != null && n % 5 == 0) progress(n / (double)total);
                    }
                    w.Finish();
                }
                foreach (var s in srcs.Values) s.Dispose(); srcs.Clear();
                if (File.Exists(mp4)) File.Delete(mp4);
                File.Move(tmp, mp4);
                return true;
            }
            finally { foreach (var s in srcs.Values) s.Dispose(); try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
        }
    }
}
