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
            Box = "box", SlideCallout = "slidecallout";      // the custom ones: a dashed box that fades in and out while its dashes keep moving round it, a callout that slides in from the right and types itself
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

    // The look a person has set as the default for the custom Box and Slide-in callout: every new one starts from it (kept in the settings file).
    // Sizes are kept as fractions of the project's width or height, so a default set in one video suits a video of another size.
    static class VDefaults
    {
        static string F(double v) { return v.ToString("R", System.Globalization.CultureInfo.InvariantCulture); }
        static double N(string s, double dflt) { double d; return double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d) ? d : dflt; }
        public static bool Has(string kind) { return Settings.AnnoDefaults.ContainsKey(kind); }
        public static string Capture(VClip c, VProject p)
        {
            double w = Math.Max(1, p.Width), h = Math.Max(1, p.Height); var l = new List<string>();
            Action<string, string> add = (k, v) => l.Add(k + "=" + v);
            add("op", F(c.Opacity));
            if (c.Kind == VKind.Box)
            {
                add("color", c.Color.ToString()); add("thick", F(c.Thickness / w)); add("draw", F(c.DrawTime)); add("spin", F(c.Spin)); add("len", F(c.Length));
                add("w", F(c.W / w)); add("h", F(c.H / h)); add("x", F(c.X / w)); add("y", F(c.Y / h)); add("round", F(c.Roundness));
            }
            else if (c.Kind == VKind.SlideCallout)
            {
                add("font", Uri.EscapeDataString(c.FontName ?? "")); add("size", F(c.FontSize / w)); add("bold", c.Bold ? "1" : "0"); add("fill", c.Fill.ToString()); add("tcolor", c.TextColor.ToString());
                add("center", c.TextCenter ? "1" : "0"); add("cow", F(c.CoW / w)); add("coh", F(c.CoH / h)); add("type", F(c.TypeSpeed)); add("slide", F(c.SlideTime)); add("y", F(c.Y / h));
            }
            return string.Join(";", l);
        }
        public static void Save(VClip c, VProject p) { Settings.AnnoDefaults[c.Kind] = Capture(c, p); Settings.Save(); }
        public static void Reset(string kind) { Settings.AnnoDefaults.Remove(kind); Settings.Save(); }
        public static void Apply(VClip c, VProject p)
        {
            string s; if (!Settings.AnnoDefaults.TryGetValue(c.Kind, out s)) return;
            var d = new Dictionary<string, string>(); foreach (var kv in s.Split(';')) { int i = kv.IndexOf('='); if (i > 0) d[kv.Substring(0, i)] = kv.Substring(i + 1); }
            Func<string, double, double> g = (k, dflt) => { string v; return d.TryGetValue(k, out v) ? N(v, dflt) : dflt; };
            Func<string, int, int> gi = (k, dflt) => { string v; int r; return d.TryGetValue(k, out v) && int.TryParse(v, out r) ? r : dflt; };
            double w = p.Width, h = p.Height; c.Opacity = Math.Max(0, Math.Min(1, g("op", c.Opacity)));
            if (c.Kind == VKind.Box)
            {
                c.Color = gi("color", c.Color); c.Thickness = Math.Max(1, Math.Min(80, g("thick", c.Thickness / w) * w)); c.DrawTime = Math.Max(0, Math.Min(10, g("draw", c.DrawTime))); c.Spin = Math.Max(0, Math.Min(5, g("spin", c.Spin)));
                c.Length = Math.Max(0.1, g("len", c.Length)); c.W = Math.Max(10, g("w", c.W / w) * w); c.H = Math.Max(10, g("h", c.H / h) * h); c.X = g("x", c.X / w) * w; c.Y = g("y", c.Y / h) * h; c.Roundness = Math.Max(-1, Math.Min(1, g("round", c.Roundness)));
            }
            else if (c.Kind == VKind.SlideCallout)
            {
                string f; if (d.TryGetValue("font", out f)) { f = Uri.UnescapeDataString(f); if (f.Length > 0) c.FontName = f; }
                c.FontSize = Math.Max(8, Math.Min(400, g("size", c.FontSize / w) * w)); c.Bold = gi("bold", c.Bold ? 1 : 0) == 1; c.Fill = gi("fill", c.Fill); c.TextColor = gi("tcolor", c.TextColor);
                c.TextCenter = gi("center", c.TextCenter ? 1 : 0) == 1; c.CoW = Math.Max(0, g("cow", c.CoW / w) * w); c.CoH = Math.Max(0, g("coh", c.CoH / h) * h);
                c.TypeSpeed = Math.Max(0, Math.Min(200, g("type", c.TypeSpeed))); c.SlideTime = Math.Max(0, Math.Min(5, g("slide", c.SlideTime))); c.Y = g("y", c.Y / h) * h;
            }
        }
    }

    // a box's animation (the Box annotation): from At (seconds into the clip) it moves and resizes over Len seconds from where the one before it left it to this
    // rectangle (X, Y: its centre from the canvas centre; W, H), and holds there until the next one
    class VMove
    {
        public double At, Len = 0.7, X, Y, W, H; public string Ease = VEase.Default;
        public double End { get { return At + Len; } }
        public VMove Copy() { return (VMove)MemberwiseClone(); }
    }
    // a zoom-and-pan animation on a clip, as in Camtasia: from At (seconds into the clip) it moves over Len seconds from where the one before it left the picture
    // to Scale, centred on Cx, Cy (0..1 of the picture), and holds there until the next one. Ease is Camtasia's interpolation code (eioe: exponential in-out, the default)
    class VZoom
    {
        public const double DefaultLen = 1.0;      // Camtasia's default animation length (Preferences > Timing > Animations: 1 s)
        public double At, Len = DefaultLen, Scale = 2, Cx = 0.5, Cy = 0.5; public string Ease = VEase.Default;
        public double End { get { return At + Len; } }
        public VZoom Copy() { return (VZoom)MemberwiseClone(); }
    }

    // the easing curves of Camtasia's animation menu (its interpolation codes)
    static class VEase
    {
        public const string Default = "eioe";
        public static readonly string[] Codes = { "eioe", "linr", "esIn", "esOt", "eios", "bnce", "sprg" };
        public static readonly string[] Names = { "Exponential in-out", "Linear", "Ease in", "Ease out", "Smooth in-out", "Bounce", "Spring" };
        public static double At(string code, double p)
        {
            p = Math.Max(0, Math.Min(1, p)); if (p <= 0 || p >= 1) return p;
            switch (code)
            {
                case "linr": return p;
                case "esIn": return p * p * p;
                case "esOt": return 1 - Math.Pow(1 - p, 3);
                case "eios": return -(Math.Cos(Math.PI * p) - 1) / 2;
                case "bnce":
                {
                    const double n = 7.5625, d = 2.75;
                    if (p < 1 / d) return n * p * p; if (p < 2 / d) { p -= 1.5 / d; return n * p * p + 0.75; } if (p < 2.5 / d) { p -= 2.25 / d; return n * p * p + 0.9375; } p -= 2.625 / d; return n * p * p + 0.984375;
                }
                case "sprg": return 1 - Math.Exp(-6 * p) * Math.Cos(p * Math.PI * 3.5);      // overshoots, then settles
                default: return p < 0.5 ? Math.Pow(2, 20 * p - 10) / 2 : (2 - Math.Pow(2, -20 * p + 10)) / 2;      // eioe
            }
        }
    }

    // transitions as in Camtasia: at a clip's start, at its end, or across the cut between two clips that touch on one track (one per side of a clip).
    // One across a cut is kept on both clips (the left one's end and the right one's start, the same kind and length) and is centred on the cut: the clip
    // going out carries on past the cut and the one coming in starts before it, using the video trimmed off them (or a still of their first or last frame)
    static class VTrans
    {
        public const double DefaultLen = 1.0;      // Camtasia's default transition length (Preferences > Timing > Transitions: 1 s)
        public const double Frame = 1 / 30.0;
        public static VTrack TrackOf(VProject p, VClip c) { foreach (var t in p.Tracks) if (t.Clips.Contains(c)) return t; return null; }
        // the clip touching c's end (after) or start on its track
        public static VClip Neighbour(VProject p, VClip c, bool after)
        {
            var t = TrackOf(p, c); if (t == null) return null;
            foreach (var o in t.Clips) if (o != c && o.HasMedia && (after ? Math.Abs(o.Start - c.End) < 0.02 : Math.Abs(o.End - c.Start) < 0.02)) return o;
            return null;
        }
        public static bool SpansOut(VProject p, VClip c) { if (!c.TransOutSpan || c.TransOut.Length == 0 || !c.HasMedia) return false; var b = Neighbour(p, c, true); return b != null && b.TransInSpan && b.TransIn == c.TransOut; }
        public static bool SpansIn(VProject p, VClip c) { if (!c.TransInSpan || c.TransIn.Length == 0 || !c.HasMedia) return false; var a = Neighbour(p, c, false); return a != null && a.TransOutSpan && a.TransOut == c.TransIn; }
        // when the clip is seen: a transition across a cut shows it for half the transition beyond its edge
        public static double VisFrom(VProject p, VClip c) { return SpansIn(p, c) ? c.Start - c.TransInLen / 2 : c.Start; }
        public static double VisTo(VProject p, VClip c) { return SpansOut(p, c) ? c.End + c.TransOutLen / 2 : c.End; }
        // the longest a transition on that side can be: the clip less its other transition (half of one across a cut sits on each clip)
        public static double MaxLen(VProject p, VClip c, bool start)
        {
            double other = start ? (c.TransOut.Length > 0 ? (SpansOut(p, c) ? c.TransOutLen / 2 : c.TransOutLen) : 0) : (c.TransIn.Length > 0 ? (SpansIn(p, c) ? c.TransInLen / 2 : c.TransInLen) : 0);
            return Math.Max(Frame, c.Length - other);
        }
        // put a transition on a side of a clip: across the cut when another clip touches that side, else on the edge; a transition already there is replaced
        public static void Add(VProject p, VClip c, bool start, string kind, double len = DefaultLen)
        {
            Remove(p, c, start);
            var o = c.HasMedia ? Neighbour(p, c, !start) : null;
            if (o != null)
            {
                Remove(p, o, !start); var a = start ? o : c; var b = start ? c : o;
                double l = Math.Max(Frame, Math.Min(len, 2 * Math.Min(MaxLen(p, a, false), MaxLen(p, b, true))));
                a.TransOut = b.TransIn = kind; a.TransOutSpan = b.TransInSpan = true; a.TransOutLen = b.TransInLen = l;
                return;
            }
            double m = Math.Max(Frame, Math.Min(len, MaxLen(p, c, start)));
            if (start) { c.TransIn = kind; c.TransInSpan = false; c.TransInLen = m; } else { c.TransOut = kind; c.TransOutSpan = false; c.TransOutLen = m; }
        }
        public static void Remove(VProject p, VClip c, bool start)
        {
            if (start) { if (SpansIn(p, c)) { var a = Neighbour(p, c, false); a.TransOut = ""; a.TransOutSpan = false; } c.TransIn = ""; c.TransInSpan = false; }
            else { if (SpansOut(p, c)) { var b = Neighbour(p, c, true); b.TransIn = ""; b.TransInSpan = false; } c.TransOut = ""; c.TransOutSpan = false; }
        }
        public static void SetKind(VProject p, VClip c, bool start, string kind) { if (kind.Length == 0) { Remove(p, c, start); return; } double l = start ? c.TransInLen : c.TransOutLen; bool span = start ? SpansIn(p, c) : SpansOut(p, c); if (span || (start ? c.TransIn : c.TransOut).Length > 0) { if (start) c.TransIn = kind; else c.TransOut = kind; if (span) { var o = Neighbour(p, c, !start); if (start) o.TransOut = kind; else o.TransIn = kind; } } else Add(p, c, start, kind, l); }
        // a transition's length, kept the same on both clips of one across a cut, and within what the clips allow
        public static void SetLen(VProject p, VClip c, bool start, double len)
        {
            if (start ? SpansIn(p, c) : SpansOut(p, c))
            {
                var o = Neighbour(p, c, !start); var a = start ? o : c; var b = start ? c : o;
                double l = Math.Max(Frame, Math.Min(len, 2 * Math.Min(MaxLen(p, a, false), MaxLen(p, b, true)))); a.TransOutLen = b.TransInLen = l;
            }
            else { double l = Math.Max(Frame, Math.Min(len, MaxLen(p, c, start))); if (start) c.TransInLen = l; else c.TransOutLen = l; }
        }
    }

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
        public string TransIn = "", TransOut = ""; public double TransInLen = VTrans.DefaultLen, TransOutLen = VTrans.DefaultLen; public bool TransInSpan, TransOutSpan;      // Span: across the cut to the clip touching that side
        public List<VZoom> Zooms = new List<VZoom>(); public List<VMove> Moves = new List<VMove>(); public bool TextCenter;      // Moves: a Box's animation; TextCenter: a slide-in callout's lines are centred
        // the custom annotations' own timing: how long a box takes to draw itself; how long a callout takes to slide, and how fast it types
        public double Roundness = -1;      // a box's corners: 0 square .. 1 a capsule (half the shorter side); -1: as in the example video (about 4 line widths)
        public double DrawTime = 0.5, SlideTime = 0.5, TypeSpeed = 22;      // DrawTime: how long a box takes to fade in, and to fade out at its end
        public double Spin = 0.85;      // once a box has drawn itself, its dashes keep moving round it counter-clockwise, this many dash lengths a second (0: they stay still)
        // the slide-in callout's text with its formatting (null: Text in one style), and its size set by hand (0: fitted to the text)
        public List<VRun> Runs; public double CoW, CoH;
        // effects
        // the pointer, for a recording that kept a copy without it: hidden, its size, and XL-Capture's highlight and click animation turned off or recoloured (colour 0: as recorded)
        public bool PointerHidden, HighlightOff, ClicksOff; public double PointerSize = 1; public int HighlightColor, ClickColor;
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
        // as SrcAt, and before the start or past the end (a transition across a cut shows that much more): the video trimmed off there, or its first or last frame
        public double SrcAtX(double local, double mediaLen)
        {
            if (local < 0 && HoldStart <= 0) return Math.Max(0, In + local * Speed);
            if (local > Length && HoldEnd <= 0) { double v = In + (PlayLen + local - Length) * Speed; return mediaLen > 0 ? Math.Min(v, Math.Max(0, mediaLen - 0.001)) : In + PlayLen * Speed; }
            return SrcAt(Math.Max(0, Math.Min(Length, local)));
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
            b.Moves = Moves.Where(m => m.At >= cut).Select(m => { var y = m.Copy(); y.At -= cut; return y; }).ToList(); Moves = Moves.Where(m => m.At < cut).ToList();
            TransOut = ""; TransOutSpan = false; b.TransIn = ""; b.TransInSpan = false; FadeOut = 0; b.FadeIn = 0;
            return b;
        }
        public double End { get { return Start + Length; } }
        public bool HasMedia { get { return Kind == VKind.Media || Kind == VKind.Image; } }
        public VClip Copy() { var c = (VClip)MemberwiseClone(); c.Zooms = Zooms.Select(z => z.Copy()).ToList(); c.Moves = Moves == null ? new List<VMove>() : Moves.Select(m => m.Copy()).ToList(); if (Runs != null) c.Runs = Runs.Select(r => r.Copy()).ToList(); return c; }
        public string Label { get { return Kind == VKind.Media || Kind == VKind.Image ? Path.GetFileNameWithoutExtension(File ?? "") : (Text.Length > 0 ? Text.Replace("\n", " ") : VKind.Name(Kind)); } }
    }

    // the text rules for slide-in callouts: one sentence of at most 20 words, or a title (in Title Case) with up to 3 short bullets, set in Articulat CF
    // (Demi Bold for the title, Medium for a sentence, Normal for bullets)
    static class CoType
    {
        public const int MaxWords = 20, MaxBullets = 3; public const string Bullet = "• ";
        public const string TitleName = "Articulat CF Demi Bold", SentenceName = "Articulat CF Medium", BodyName = "Articulat CF Normal";
        static int have = -1;
        public static bool Have { get { if (have < 0) { try { using (var fc = new System.Drawing.Text.InstalledFontCollection()) have = fc.Families.Any(f => f.Name == TitleName) && fc.Families.Any(f => f.Name == SentenceName) && fc.Families.Any(f => f.Name == BodyName) ? 1 : 0; } catch { have = 0; } } return have == 1; } }
        public static string Title { get { return Have ? TitleName : "Segoe UI Semibold"; } }
        public static string Sentence { get { return Have ? SentenceName : "Segoe UI"; } }
        public static string Body { get { return Have ? BodyName : "Segoe UI"; } }
        public static bool IsBrand(string f) { return f == null || f == TitleName || f == SentenceName || f == BodyName || f == "Segoe UI" || f == "Segoe UI Semibold"; }
        static readonly HashSet<string> small = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "a", "an", "and", "as", "at", "but", "by", "for", "in", "nor", "of", "on", "or", "per", "the", "to", "via", "vs" };
        static bool WordChar(char c) { return char.IsLetterOrDigit(c) || c == '\'' || c == '’'; }
        public static string TitleCase(string s)
        {
            var sb = new System.Text.StringBuilder(s.Length); int i = 0, wordNo = 0, words = 0;
            for (int k = 0; k < s.Length; k++) if (char.IsLetterOrDigit(s[k]) && (k == 0 || !WordChar(s[k - 1]))) words++;
            while (i < s.Length)
            {
                if (!char.IsLetterOrDigit(s[i])) { sb.Append(s[i++]); continue; }
                int j = i; while (j < s.Length && WordChar(s[j])) j++;
                string w = s.Substring(i, j - i); wordNo++;
                int upper = w.Count(char.IsUpper); bool acronym = upper >= 2 || (upper == 1 && w.Skip(1).Any(char.IsUpper));      // IBM, iPhone, eBay: left alone
                if (acronym) sb.Append(w); else if (small.Contains(w) && wordNo > 1 && wordNo < words) sb.Append(w.ToLowerInvariant()); else sb.Append(char.ToUpperInvariant(w[0])).Append(w.Substring(1).ToLowerInvariant());
                i = j;
            }
            return sb.ToString();
        }
        public static int WordsIn(string s) { return s.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Count(w => w != "•" && w != "-" && w != "*"); }
        static List<string> Paras(string plain) { return plain.Replace("\r", "").Split('\n').Where(l => l.Trim().Length > 0).ToList(); }
        // what the text is so far, for the bar above the callout
        public static string Describe(string plain, out bool over)
        {
            var ps = Paras(plain); over = false; if (ps.Count == 0) return "A sentence (20 words) or a title with 3 bullets";
            if (ps.Count == 1) { int n = WordsIn(ps[0]); over = n > MaxWords; return "Sentence " + n + " / " + MaxWords + " words"; }
            int b = ps.Count - 1; over = b > MaxBullets; return "Title + " + b + " / " + MaxBullets + " bullets";
        }
        // the runs, made to follow the rules: surplus words and bullets cut, the title in Title Case, bullets marked, the three weights of Articulat CF
        public static List<VRun> Enforce(List<VRun> runs)
        {
            var ch = new List<char>(); var st = new List<VRun>();
            foreach (var r in runs) foreach (var c in (r.Text ?? "").Replace("\r", "")) { ch.Add(c); st.Add(r); }
            var paras = new List<int[]>(); int s0 = 0;
            for (int i = 0; i <= ch.Count; i++) if (i == ch.Count || ch[i] == '\n') { bool blank = true; for (int k = s0; k < i; k++) if (!char.IsWhiteSpace(ch[k])) { blank = false; break; } if (!blank) paras.Add(new[] { s0, i }); s0 = i + 1; }
            if (paras.Count == 0) return runs;
            var oc = new List<char>(); var os = new List<VRun>(); var made = new Dictionary<string, VRun>();
            Func<VRun, int, VRun> role = delegate(VRun r, int kind)      // 0 sentence, 1 title, 2 bullet
            {
                string key = kind + "|" + r.GetHashCode(); VRun m; if (made.TryGetValue(key, out m)) return m;
                m = r.Copy(); if (IsBrand(m.Font)) { m.Font = kind == 1 ? Title : kind == 0 ? Sentence : Body; if (kind == 1 && Have) m.Bold = false; }
                if (kind == 1) { if (Math.Abs(m.Scale - 1) < 0.001) m.Scale = CalloutEditor.HeadingScale; } else if (Math.Abs(m.Scale - CalloutEditor.HeadingScale) < 0.001) m.Scale = 1;
                made[key] = m; return m;
            };
            Action<string, List<VRun>, int> put = delegate(string t, List<VRun> styles, int kind) { for (int i = 0; i < t.Length; i++) { oc.Add(t[i]); os.Add(role(styles[Math.Min(i, styles.Count - 1)], kind)); } };
            // a paragraph's text and styles, without a bullet the person typed (it is put back the same way for every bullet)
            Func<int[], List<VRun>, string> grab = delegate(int[] p, List<VRun> styles)
            {
                int a = p[0], b = p[1]; while (a < b && char.IsWhiteSpace(ch[a])) a++; while (b > a && char.IsWhiteSpace(ch[b - 1])) b--;
                if (a < b && (ch[a] == '•' || ch[a] == '-' || ch[a] == '*')) { a++; while (a < b && char.IsWhiteSpace(ch[a])) a++; }
                for (int i = a; i < b; i++) styles.Add(st[i]); return new string(ch.GetRange(a, b - a).ToArray());
            };
            if (paras.Count == 1)
            {
                var sty = new List<VRun>(); string t = grab(paras[0], sty);
                int n = 0, cut = t.Length; bool inW = false; for (int i = 0; i < t.Length; i++) { bool w = !char.IsWhiteSpace(t[i]); if (w && !inW) { n++; if (n > MaxWords) { cut = i; break; } } inW = w; }
                t = t.Substring(0, cut).TrimEnd(); put(t, sty, 0);
            }
            else
            {
                var sty = new List<VRun>(); string t = TitleCase(grab(paras[0], sty)); put(t, sty, 1);
                for (int p = 1; p < paras.Count && p <= MaxBullets; p++)
                {
                    var bs = new List<VRun>(); string bt = grab(paras[p], bs); oc.Add('\n'); os.Add(os[os.Count - 1]);
                    var first = bs.Count > 0 ? bs[0] : st[0]; put(Bullet, new List<VRun> { first }, 2); put(bt, bs, 2);
                }
            }
            var res = new List<VRun>(); VRun cur = null; var sb = new System.Text.StringBuilder();
            for (int i = 0; i < oc.Count; i++) { if (cur != null && cur.SameStyle(os[i])) { sb.Append(oc[i]); continue; } if (cur != null) { cur.Text = sb.ToString(); res.Add(cur); } cur = os[i].Copy(); sb.Clear(); sb.Append(oc[i]); }
            if (cur != null) { cur.Text = sb.ToString(); res.Add(cur); }
            return res;
        }
        public static VRun TitleRun(string text) { return new VRun { Text = text, Font = Title, Bold = !Have, Scale = CalloutEditor.HeadingScale }; }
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
        public int Width = 1920, Height = 1080, Fps = 30; public int Background = unchecked((int)0xFFFFFFFF);      // the canvas behind everything: white to begin with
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
            foreach (var t in p.Tracks) { if (t.Clips == null) t.Clips = new List<VClip>(); foreach (var c in t.Clips) { if (c.Zooms == null) c.Zooms = new List<VZoom>(); if (c.Moves == null) c.Moves = new List<VMove>(); if (c.Text == null) c.Text = ""; if (c.TransIn == null) c.TransIn = ""; if (c.TransOut == null) c.TransOut = ""; } }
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
        public struct Pt { public double T; public float X, Y; public bool Down; public int Shape; }
        public readonly List<Pt> Points = new List<Pt>();
        // the pointer's pictures (newer recordings keep them, with a copy of the video without the pointer), and how XL-Capture drew the pointer while recording
        public class Shape { public Bitmap Pic; public int Hx, Hy; }
        public readonly Dictionary<int, Shape> Shapes = new Dictionary<int, Shape>();
        public bool RecHighlight, RecClicks; public int RecHighlightColor = unchecked((int)0xFFFFD400), RecClickColor = unchecked((int)0xFFD62B2B); public float RecDpi = 1, RecPtr = 1;      // RecPtr: how much larger than its picture the pointer was shown (the pointer size chosen in Windows)
        public static string FileFor(string video) { return video + ".cursor"; }
        // the copy without the pointer, in a hidden folder beside the video so it is not listed with the recordings
        public static string CleanFor(string video) { return Path.Combine(Path.GetDirectoryName(video) ?? "", ".xlcapture", Path.GetFileName(video) + ".clean.mp4"); }
        static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;
        public static CursorTrack Load(string video)
        {
            var f = FileFor(video); if (!File.Exists(f)) return null;
            var ct = new CursorTrack();
            foreach (var line in File.ReadAllLines(f))
            {
                var p = line.Split(' '); double t; float x, y;
                if (p.Length >= 5 && p[0] == "#shape")
                {
                    int id, hx, hy; if (!int.TryParse(p[1], out id) || !int.TryParse(p[2], out hx) || !int.TryParse(p[3], out hy)) continue;
                    try { using (var ms = new MemoryStream(Convert.FromBase64String(p[4]))) using (var b = new Bitmap(ms)) ct.Shapes[id] = new Shape { Pic = new Bitmap(b), Hx = hx, Hy = hy }; } catch { }
                    continue;
                }
                if (p[0] == "#fx")
                {
                    foreach (var kv in p.Skip(1)) { int eq = kv.IndexOf('='); if (eq < 0) continue; string k = kv.Substring(0, eq), v = kv.Substring(eq + 1); int iv; float fv;
                        if (k == "hl") ct.RecHighlight = v == "1"; else if (k == "cl") ct.RecClicks = v == "1";
                        else if (k == "hc" && int.TryParse(v, out iv)) ct.RecHighlightColor = iv; else if (k == "cc" && int.TryParse(v, out iv)) ct.RecClickColor = iv;
                        else if (k == "dpi" && float.TryParse(v, System.Globalization.NumberStyles.Float, Inv, out fv)) ct.RecDpi = fv; else if (k == "ptr" && float.TryParse(v, System.Globalization.NumberStyles.Float, Inv, out fv) && fv >= 0.25f && fv <= 6f) ct.RecPtr = fv; }
                    continue;
                }
                if (p.Length >= 4 && double.TryParse(p[0], System.Globalization.NumberStyles.Float, Inv, out t)
                    && float.TryParse(p[1], System.Globalization.NumberStyles.Float, Inv, out x)
                    && float.TryParse(p[2], System.Globalization.NumberStyles.Float, Inv, out y))
                {
                    int sh = -2; if (p.Length >= 5) int.TryParse(p[4], out sh);
                    ct.Points.Add(new Pt { T = t, X = x, Y = y, Down = p[3] == "1", Shape = sh });
                }
            }
            return ct.Points.Count > 0 ? ct : null;
        }
        // the pointer's picture at t (null: hidden, or not kept)
        public Shape ShapeAt(double t) { if (Points.Count == 0) return null; Shape s; return Shapes.TryGetValue(Points[Find(t)].Shape, out s) ? s : null; }
        public bool HasShapes { get { return Shapes.Count > 0; } }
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
        // where the pictures are read from: the copy without the pointer when the recorder kept one (the editor then draws the pointer itself), else the video
        public string Pic; public bool OwnPointer { get { return Pic != null && Pic != Path; } }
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
            m.Pic = path;
            try { var cl = CursorTrack.CleanFor(path); if (m.Info.HasVideo && m.Cursor != null && m.Cursor.HasShapes && File.Exists(cl) && Math.Abs(MediaInfo.Read(cl).Duration - m.Info.Duration) < 1.0) m.Pic = cl; } catch { m.Pic = path; }
            // the sound first (quick), then the pictures, on their own threads
            new Thread(delegate() { try { LoadSound(m); } catch { } m.SoundDone = true; Raise(m); }) { IsBackground = true }.Start();
            if (m.Info.HasVideo) new Thread(delegate() { try { LoadFrames(m); } catch (Exception ex) { m.Error = ex.Message; } m.FramesDone = true; Raise(m); }) { IsBackground = true, Priority = ThreadPriority.BelowNormal }.Start();
            else m.FramesDone = true;
            return m;
        }
        // read the file again next time (the recorder has just finished the copy without the pointer)
        public static void Forget(string path) { MediaEntry m; lock (all) { if (!all.TryGetValue(path, out m)) return; all.Remove(path); } Raise(m); }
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
        // the preview copy: at most 1280 pixels wide (800 for long videos) and up to 30 pictures a second, as JPEG
        static void LoadFrames(MediaEntry m)
        {
            int maxW = m.Info.Duration > 300 ? 800 : 1280;
            // as many pictures a second as the video has, up to 30 (like a player), fewer for a long video so that the copies stay a reasonable size (about 150 MB at most)
            double rate = Math.Min(Math.Min(30, Math.Max(1, m.Info.Fps)), Math.Max(15, 2500 / Math.Max(1.0, m.Info.Duration))), step = 1.0 / rate, next = -1;
            var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
            var ep = new EncoderParameters(1); ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 85L);
            using (var r = new VideoReader(m.Pic ?? m.Path, maxW))      // the reader makes the small pictures itself
            {
                double k = Math.Min(1.0, maxW / (double)Math.Max(1, r.Width)); int w = Math.Max(2, (int)(r.Width * k)), h = Math.Max(2, (int)(r.Height * k)); int count = 0; double lastThumb = -1;
                Bitmap b;
                while ((b = r.Next()) != null)
                {
                    using (b)
                    {
                        if (r.Time + 0.0005 < next) continue;
                        next = (next < 0 ? r.Time : next) + step; if (next < r.Time) next = r.Time + step;
                        // the reader already gave a picture of the right size (else it is shrunk here)
                        Bitmap shrunk = b.Width > w + 1 ? new Bitmap(w, h, PixelFormat.Format24bppRgb) : null;
                        if (shrunk != null) using (var g = Graphics.FromImage(shrunk)) { g.InterpolationMode = InterpolationMode.HighQualityBilinear; g.PixelOffsetMode = PixelOffsetMode.Half; g.DrawImage(b, 0, 0, w, h); }
                        var small = shrunk ?? b;
                        try
                        {
                            Bitmap thumb = null;
                            if (r.Time - lastThumb >= 0.25 || lastThumb < 0)
                            {
                                lastThumb = r.Time; int th = 64, tw = Math.Max(8, w * th / Math.Max(1, h)); thumb = new Bitmap(tw, th, PixelFormat.Format32bppPArgb);
                                using (var tg = Graphics.FromImage(thumb)) { tg.InterpolationMode = InterpolationMode.HighQualityBilinear; tg.DrawImage(small, 0, 0, tw, th); }
                            }
                            using (var ms = new MemoryStream()) { small.Save(ms, codec, ep); lock (m.Frames) { m.Times.Add(r.Time); m.Frames.Add(ms.ToArray()); if (thumb != null) { m.ThumbTimes.Add(r.Time); m.Thumbs.Add(thumb); } } }
                        }
                        finally { if (shrunk != null) shrunk.Dispose(); }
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
            // Each zoom moves the visible window (its left and top edge, and its width as a fraction of the picture) in a straight line from where it was to
            // where it ends. That is a true zoom about one fixed point: zooming in on something at the right edge keeps the right edge still and grows
            // outwards from there at once, instead of zooming into the middle first and then sliding across.
            double w = 1, l = 0, tp = 0;
            foreach (var z in c.Zooms.OrderBy(z => z.At))
            {
                if (t < z.At) break;
                double p = z.Len <= 0.01 ? 1 : VEase.At(z.Ease ?? VEase.Default, (t - z.At) / z.Len);
                double zs = Math.Max(1, z.Scale), w1 = 1 / zs, hf = w1 / 2, l1 = Math.Max(hf, Math.Min(1 - hf, z.Cx)) - hf, t1 = Math.Max(hf, Math.Min(1 - hf, z.Cy)) - hf;
                w += (w1 - w) * p; l += (l1 - l) * p; tp += (t1 - tp) * p;
            }
            w = Math.Max(0.01, Math.Min(1, w)); s = 1 / w; double h2 = w / 2;
            cx = Math.Max(h2, Math.Min(1 - h2, l + h2)); cy = Math.Max(h2, Math.Min(1 - h2, tp + h2));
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
                // on whole pixels (a shift of at most a pixel; the height follows from the width so the proportions stay true): a picture of exactly this size then goes on the
                // frame as a plain copy, the cheapest way to draw it
                if (c.Rotation == 0) { w = (float)Math.Max(2, Math.Round(w)); h = (float)Math.Max(2, Math.Round(w * sz.Height / (double)Math.Max(1, sz.Width))); return new RectangleF((float)Math.Round(p.Width / 2.0 + c.X - w / 2), (float)Math.Round(p.Height / 2.0 + c.Y - h / 2), w, h); }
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

        // a Box with moves is somewhere else at each time; everything else sits where BoxOf says
        public static RectangleF BoxAt(VProject p, VClip c, double t)
        {
            if (c.Kind != VKind.Box || c.Moves == null || c.Moves.Count == 0) return BoxOf(p, c);
            double x = c.X, y = c.Y, w = c.W, h = c.H, tc = t - c.Start;
            foreach (var m in c.Moves.OrderBy(m => m.At))
            {
                if (tc < m.At) break;
                double k = m.Len <= 0.001 || tc >= m.At + m.Len ? 1 : VEase.At(m.Ease, (tc - m.At) / m.Len);
                x += (m.X - x) * k; y += (m.Y - y) * k; w += (m.W - w) * k; h += (m.H - h) * k;
                if (k < 1) break;
            }
            float bw = (float)(w * c.Scale), bh = (float)(h * c.Scale);
            return new RectangleF((float)(p.Width / 2.0 + x - bw / 2), (float)(p.Height / 2.0 + y - bh / 2), bw, bh);
        }
        // the rectangle being edited at time t: the box itself before its first move, otherwise the last move that has started (its target)
        public static int Governing(VClip c, double t) { int g = -1; if (c.Moves == null) return g; double tc = t - c.Start; for (int i = 0; i < c.Moves.Count; i++) if (tc >= c.Moves[i].At - 1e-6) g = i; return g; }
        public static void SetBoxRect(VProject p, VClip c, double t, RectangleF r)
        {
            double cx = r.X + r.Width / 2 - p.Width / 2.0, cy = r.Y + r.Height / 2 - p.Height / 2.0, w = r.Width / Math.Max(0.01, c.Scale), h = r.Height / Math.Max(0.01, c.Scale); int g = Governing(c, t);
            if (g < 0) { c.X = cx; c.Y = cy; c.W = w; c.H = h; } else { var m = c.Moves[g]; m.X = cx; m.Y = cy; m.W = w; m.H = h; }
        }

        // frames(clip, source time) gives the clip's picture at that time (owned by the caller of Render's provider; not disposed here)
        public static bool Bicubic;      // export scaling: bicubic is sharper when enlarging but about 5 times slower than "high quality" bilinear, which is as good when the picture is shrunk or left near its size
        [ThreadStatic] static bool draft;      // a quick drawing while something is being dragged: pictures scaled without smoothing, shadows without anti-aliasing
        public static void Render(Bitmap target, VProject p, double t, Func<VClip, double, Bitmap> frames, bool preview, bool quick = false)
        {
            draft = quick;
            using (var g = Graphics.FromImage(target))
            {
                float k = target.Width / (float)p.Width;
                g.Clear(System.Drawing.Color.FromArgb(p.Background));
                g.SmoothingMode = SmoothingMode.AntiAlias; g.InterpolationMode = quick ? InterpolationMode.NearestNeighbor : preview || !Bicubic ? InterpolationMode.HighQualityBilinear : InterpolationMode.HighQualityBicubic;      // in GDI+ "high quality" bilinear is several times faster than plain bilinear for enlarging g.PixelOffsetMode = PixelOffsetMode.Half;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.ScaleTransform(k, k);
                foreach (var track in p.Tracks)
                {
                    if (track.Hidden) continue;
                    foreach (var c in track.Clips.OrderBy(o => o.Start))      // in time order: a clip coming in across a cut is drawn over the one going out
                    {
                        if (t < c.Start || t >= c.End) { if (!c.HasMedia || t < VTrans.VisFrom(p, c) || t >= VTrans.VisTo(p, c)) continue; }
#if DEVCHECKS
                        var sw = System.Diagnostics.Stopwatch.StartNew();
#endif
                        try { DrawClip(g, target, k, p, c, t, frames); } catch { }
#if DEVCHECKS
                        lock (Cost) { double ms; Cost.TryGetValue(c.Kind, out ms); Cost[c.Kind] = ms + sw.Elapsed.TotalMilliseconds; }
#endif
                    }
                }
            }
        }

        static void DrawClip(Graphics g, Bitmap target, float k, VProject p, VClip c, double t, Func<VClip, double, Bitmap> frames)
        {
            // across a cut, the clip coming in does the transition (from the cut less half its length) over the one going out, which stays as it is
            bool spanIn = VTrans.SpansIn(p, c), spanOut = VTrans.SpansOut(p, c);
            double ip = spanIn ? Math.Max(0, Math.Min(1, (t - (c.Start - c.TransInLen / 2)) / c.TransInLen)) : InP(c, t), op = spanOut ? 1 : OutP(c, t); double alpha = c.Opacity; float dx = 0, dy = 0; double sc = 1; RectangleF? wipe = null;
            var box = BoxAt(p, c, t);
            Action<string, double> apply = delegate(string kind, double prog)
            {
                double e = Ease(prog);
                switch (kind)
                {
                    case "fade": alpha *= prog; break;      // a fade is a straight mix, as in Camtasia
                    case "slide-left": dx += (float)((1 - e) * -(box.Right + 20)); break;
                    case "slide-right": dx += (float)((1 - e) * (p.Width - box.Left + 20)); break;
                    case "slide-up": dy += (float)((1 - e) * (p.Height - box.Top + 20)); break;
                    case "wipe": wipe = new RectangleF(box.X, box.Y - 2, (float)(box.Width * prog), box.Height + 4); break;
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
            double local = t - c.Start, src = c.SrcAtX(local, m.Duration);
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
            if (!DrawCopy(g, c, bmp, r, srcR, alpha)) using (var ia = Look(c, alpha)) g.DrawImage(bmp, ToPoints(r), srcR, GraphicsUnit.Pixel, ia);
            // cursor effects, from the path the recorder kept (in the recording's own pixels)
            if (m.Cursor != null) DrawPointer(g, c, m, bmp, r, src, s, cx, cy, alpha);
            g.Restore(st);
            if (c.Border > 0) using (var pen = new Pen(System.Drawing.Color.FromArgb((int)(255 * alpha), System.Drawing.Color.FromArgb(c.BorderColor)), (float)c.Border)) { if (round != null) g.DrawPath(pen, round); else g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height); }
            if (round != null) round.Dispose();
        }
        // the pointer and its effects, from the path the recorder kept (in the recording's own pixels). A recording with a copy without the pointer has the pointer drawn here,
        // with XL-Capture's own highlight and click animation (as they were recorded, unless changed); an older one has its pointer in the picture, and only the extra effects
        static void DrawPointer(Graphics g, VClip c, MediaEntry m, Bitmap bmp, RectangleF r, double src, double s, double cx, double cy, double alpha)
        {
            var ct = m.Cursor; bool own = m.OwnPointer; var size = m.Size;
            bool hl = own ? (ct.RecHighlight && !c.HighlightOff) || c.CursorHighlight : c.CursorHighlight;
            bool cl = own ? (ct.RecClicks && !c.ClicksOff) || c.ClickRings : c.ClickRings;
            bool ptr = own && !c.PointerHidden;
            if (!hl && !cl && !ptr && !c.CursorMagnify) return;
            Func<PointF, PointF> map = delegate(PointF q) { return new PointF(r.X + (float)((q.X / size.Width - (cx - 0.5 / s)) * s * r.Width), r.Y + (float)((q.Y / size.Height - (cy - 0.5 / s)) * s * r.Height)); };
            float unit = r.Width / 1000f, px = (float)(s * r.Width / size.Width), dpi = ct.RecDpi;      // px: shown pixels for one pixel of the recording
            PointF at;
            if (ct.At(src, out at))
            {
                var q = map(at);
                if (c.CursorMagnify)
                {
                    float rad = 70 * unit; var lens = new RectangleF(q.X - rad, q.Y - rad, rad * 2, rad * 2);
                    float bx = (float)(at.X / size.Width * bmp.Width), by = (float)(at.Y / size.Height * bmp.Height), bs = (float)(rad / (r.Width / bmp.Width) / 2 / s);
                    using (var pth = new GraphicsPath()) { pth.AddEllipse(lens); var s2 = g.Save(); g.SetClip(pth, CombineMode.Intersect); g.DrawImage(bmp, lens, new RectangleF(bx - bs, by - bs, bs * 2, bs * 2), GraphicsUnit.Pixel); g.Restore(s2); }
                    using (var pen = new Pen(System.Drawing.Color.FromArgb((int)(220 * alpha), 255, 255, 255), 3 * unit)) g.DrawEllipse(pen, lens);
                }
                if (ptr)
                {
                    var sh = ct.ShapeAt(src);
                    if (sh != null)
                    {
                        float k = px * ct.RecPtr * (float)Math.Max(0.25, c.PointerSize); var dest = new RectangleF(q.X - sh.Hx * k, q.Y - sh.Hy * k, sh.Pic.Width * k, sh.Pic.Height * k);
                        var im = g.InterpolationMode; g.InterpolationMode = k > 1.01f ? InterpolationMode.HighQualityBicubic : InterpolationMode.HighQualityBilinear;
                        using (var ia = new ImageAttributes()) { ia.SetWrapMode(WrapMode.TileFlipXY); if (alpha < 0.999) ia.SetColorMatrix(new ColorMatrix { Matrix33 = (float)alpha }); g.DrawImage(sh.Pic, ToPoints(dest), new RectangleF(0, 0, sh.Pic.Width, sh.Pic.Height), GraphicsUnit.Pixel, ia); }
                        g.InterpolationMode = im;
                    }
                }
                if (hl)
                {
                    if (own) { float rad = 15 * dpi * px; var col = System.Drawing.Color.FromArgb(c.HighlightColor != 0 ? c.HighlightColor : ct.RecHighlightColor); using (var b = new SolidBrush(System.Drawing.Color.FromArgb((int)(120 * alpha), col))) g.FillEllipse(b, q.X - rad, q.Y - rad, rad * 2, rad * 2); }
                    else { float rad = 26 * unit; using (var b = new SolidBrush(System.Drawing.Color.FromArgb((int)(110 * alpha), 255, 230, 0))) g.FillEllipse(b, q.X - rad, q.Y - rad, rad * 2, rad * 2); }
                }
            }
            if (!cl) return;
            if (own)
            {
                // XL-Capture's click animation, as in Snagit: a thin ring that opens slowly from the click and fades over about a second
                const double anim = 1.0; var col = System.Drawing.Color.FromArgb(c.ClickColor != 0 ? c.ClickColor : ct.RecClickColor);
                foreach (var ck in ct.Clicks(src - anim, src))
                {
                    double k = (src - ck.T) / anim; float rad = (float)(1.6 + 19.2 * k) * dpi * px; int a = (int)(255 * 0.6 * (1 - Math.Pow(k, 1.5)) * alpha); var q = map(new PointF(ck.X, ck.Y));
                    using (var pen = new Pen(System.Drawing.Color.FromArgb(a, col), Math.Max(1.2f, 1.6f * dpi * px))) g.DrawEllipse(pen, q.X - rad, q.Y - rad, rad * 2, rad * 2);
                }
            }
            else
                foreach (var ck in ct.Clicks(src - 0.5, src))
                {
                    double age = (src - ck.T) / 0.5; var q = map(new PointF(ck.X, ck.Y)); float rad = (float)((10 + 40 * age) * unit);
                    using (var pen = new Pen(System.Drawing.Color.FromArgb((int)(230 * (1 - age) * alpha), 214, 43, 43), 4 * unit)) g.DrawEllipse(pen, q.X - rad, q.Y - rad, rad * 2, rad * 2);
                }
        }
        // A picture exactly as big as it is shown, on whole pixels, with nothing done to its colours: a plain copy, about 2 ms where drawing it with the wrap attributes
        // (to stop its edges fading when it is scaled) takes 20 to 80. False when it is not that case.
        static bool DrawCopy(Graphics g, VClip c, Bitmap bmp, RectangleF r, RectangleF srcR, double alpha)
        {
            if (c.Sepia || c.Gray || c.Brightness != 0 || c.Contrast != 0 || alpha < 0.999) return false;
            if (Math.Abs(bmp.Width - r.Width) > 0.01 || Math.Abs(bmp.Height - r.Height) > 0.01 || Math.Abs(srcR.Width - bmp.Width) > 0.01 || Math.Abs(srcR.Height - bmp.Height) > 0.01 || Math.Abs(srcR.X) > 0.01 || Math.Abs(srcR.Y) > 0.01 || r.X != 0 || r.Y != 0) return false;
            float[] el; using (var m = g.Transform) el = m.Elements;
            if (Math.Abs(el[0] - 1) > 1e-4 || Math.Abs(el[3] - 1) > 1e-4 || Math.Abs(el[1]) > 1e-4 || Math.Abs(el[2]) > 1e-4) return false;
            double ix = Math.Round(el[4]), iy = Math.Round(el[5]); if (Math.Abs(el[4] - ix) > 0.01 || Math.Abs(el[5] - iy) > 0.01) return false;
            var mode = g.InterpolationMode; var po = g.PixelOffsetMode; g.InterpolationMode = InterpolationMode.NearestNeighbor; g.PixelOffsetMode = PixelOffsetMode.None;
            g.DrawImage(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height), 0, 0, bmp.Width, bmp.Height, GraphicsUnit.Pixel);      // at 0, 0: the graphics' own transform (a whole-pixel shift, checked above) puts it in place
            g.InterpolationMode = mode; g.PixelOffsetMode = po; return true;
        }
        static PointF[] ToPoints(RectangleF r) { return new[] { new PointF(r.Left, r.Top), new PointF(r.Right, r.Top), new PointF(r.Left, r.Bottom) }; }

        static Color A(int argb, double alpha) { var c = System.Drawing.Color.FromArgb(argb); return System.Drawing.Color.FromArgb((int)Math.Max(0, Math.Min(255, c.A * alpha)), c); }

        // ---- the slide-in callout's text, wrapped to at most 40% of the canvas width
        public class CoSeg { public string Text; public VRun Style; public float X, W, Ascent; public int Start; }
        public class CoLine { public float Y, H, Base, W; public List<CoSeg> Segs = new List<CoSeg>(); }
        public class CoLayout { public float Px, Pad, PadX, W, H; public List<CoLine> Lines; public int Total; }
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
            string key = string.Join("\u0001", runs.Select(r => r.Text + "\u0002" + r.Bold + r.Italic + r.Underline + r.Scale + "|" + r.Color + "|" + r.Font)) + "|" + px + "|" + p.Width + "|" + c.FontName + "|" + c.CoW + "|" + c.CoH + "|" + c.TextCenter;
            lock (coCache)
            {
                CoLayout L; if (coCache.TryGetValue(key, out L)) return L;
                if (coCache.Count > 400) coCache.Clear();
                float pad = px * 0.7f, padX = c.TextCenter && c.CoW > 0 ? (float)(c.CoW * 0.115) : pad, maxW = (float)(c.CoW > 0 ? c.CoW : p.Width * 0.4) - 2 * padX;      // centred text keeps about a nineth of the width clear each side, as in the example
                var lines = new List<CoLine>(); var line = new CoLine(); float x = 0, mw = 0; int chars = 0; bool wrapped = false;
                var lineFonts = new List<Font>(); Font baseFont = RunFont(c, new VRun());
                Action endLine = delegate
                {
                    float asc = 0, desc = 0;
                    foreach (var f in lineFonts) { asc = Math.Max(asc, AscentOf(f)); desc = Math.Max(desc, DescentOf(f)); }
                    if (lineFonts.Count == 0) { asc = AscentOf(baseFont); desc = DescentOf(baseFont); }
                    float size = lineFonts.Count == 0 ? baseFont.Size : lineFonts.Max(f => f.Size);
                    line.H = size * 1.3f; line.Base = (line.H - (asc + desc)) / 2 + asc; line.W = x; mw = Math.Max(mw, x);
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
                float block = lines.Sum(ln => ln.H), padV = c.TextCenter ? px * 0.9f : pad;
                float w0 = (float)(c.CoW > 0 ? c.CoW : Math.Ceiling(Math.Max(px * 3, mw + 2 * padX))), h0 = (float)Math.Max(c.CoH, Math.Ceiling(block + 2 * padV));
                float y = c.TextCenter ? (h0 - block) / 2 : pad; foreach (var ln in lines) { ln.Y = y; y += ln.H; }
                L = new CoLayout { Px = px, Pad = pad, PadX = padX, Lines = lines, W = w0, H = h0, Total = chars };
                coCache[key] = L; return L;
            }
        }
        // how long a slide-in callout needs: in, typing, two seconds to read, out
        public static double CalloutLength(VProject p, VClip c) { return Math.Max(4, c.SlideTime + (c.TypeSpeed > 0 ? CalloutLayout(p, c).Total / c.TypeSpeed : 0) + 4.2); }

        static void DrawAnnotation(Graphics g, Bitmap target, float k, VProject p, VClip c, RectangleF r, double alpha, RectangleF box, float dx, float dy, double t)
        {
            float th = (float)Math.Max(1, c.Thickness);
            switch (c.Kind)
            {
                case VKind.Box:
                {
                    // a dashed line with rounded corners (as in the example video: dashes 4 line widths long with 2.75 between, corners about 4 line widths round, flat ends).
                    // It fades in where it is, its dashes move round it counter-clockwise from the moment it appears, and it fades out at its end.
                    double fin = c.DrawTime <= 0.01 ? 1 : Math.Max(0, Math.Min(1, (t - c.Start) / c.DrawTime)), fout = c.DrawTime <= 0.01 ? 1 : Math.Max(0, Math.Min(1, (c.End - t) / c.DrawTime));
                    double fa = alpha * Math.Min(fin, fout); if (fa <= 0.003) break;
                    float rad = c.Roundness >= 0 ? (float)(Math.Min(1.0, c.Roundness) * Math.Min(r.Width, r.Height) / 2) : Math.Max(0, Math.Min(th * 3.9f, Math.Min(r.Width, r.Height) / 2 - th));
                    using (var path = new GraphicsPath())
                    {
                        if (rad < 1) path.AddRectangle(r);
                        else
                        {
                            float d = rad * 2; path.AddLine(r.Left + rad, r.Top, r.Right - rad, r.Top); path.AddArc(r.Right - d, r.Top, d, d, 270, 90); path.AddLine(r.Right, r.Top + rad, r.Right, r.Bottom - rad);
                            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); path.AddLine(r.Right - rad, r.Bottom, r.Left + rad, r.Bottom); path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
                            path.AddLine(r.Left, r.Bottom - rad, r.Left, r.Top + rad); path.AddArc(r.Left, r.Top, d, d, 180, 90); path.CloseFigure();
                        }
                        using (var pen = new Pen(A(c.Color, fa), th) { LineJoin = LineJoin.Round, DashCap = DashCap.Flat })
                        {
                            const float dash = 4.05f, gap = 2.75f; pen.DashPattern = new[] { dash, gap };
                            if (c.Spin > 0) pen.DashOffset = (float)(((t - c.Start) * c.Spin * (dash + gap)) % (dash + gap));
                            g.DrawPath(pen, path);
                        }
                    }
                    break;
                }
                case VKind.SlideCallout:
                {
                    // slides in from the right edge (fading in as it comes), types its text fast at first and settling, and fades away where it is at its end
                    var L = CalloutLayout(p, c);
                    double inP = c.SlideTime <= 0.01 ? 1 : Math.Max(0, Math.Min(1, (t - c.Start) / c.SlideTime)); if (inP <= 0) break;
                    double ein = 1 - Math.Pow(1 - inP, 4), outA = c.SlideTime <= 0.01 ? 1 : Math.Max(0, Math.Min(1, (c.End - t) / 0.2));
                    double a = alpha * Math.Min(1, ein * 3.4) * outA; if (a <= 0.003) break;
                    float off = (float)((1 - ein) * L.W);
                    double typeDur = c.TypeSpeed > 0 ? L.Total / c.TypeSpeed : 0, pp = typeDur <= 0 ? 1 : Math.Max(0, Math.Min(1, (t - c.Start - c.SlideTime * 0.5) / typeDur));
                    double nf = L.Total * (1 - Math.Pow(1 - pp, 3)); int n = pp >= 1 ? L.Total : (int)Math.Floor(nf); double frac = pp >= 1 ? 0 : nf - n;      // the letter being typed comes in as it is typed
                    float x = r.X + off, y = r.Y;
                    using (var b = new SolidBrush(A(c.Fill, a))) g.FillRectangle(b, x, y, L.W + 2, L.H);
                    var fonts = new Dictionary<VRun, Font>();
                    try
                    {
                        using (var sf = Typo())
                            foreach (var ln in L.Lines)
                            {
                                float lx = x + L.PadX + (c.TextCenter ? (L.W - 2 * L.PadX - ln.W) / 2 : 0);
                                foreach (var sg in ln.Segs)
                                {
                                    if (sg.Start > n) break;
                                    int shown = Math.Max(0, Math.Min(sg.Text.Length, n - sg.Start)); bool part = frac > 0.001 && n >= sg.Start && n < sg.Start + sg.Text.Length;
                                    if (shown <= 0 && !part) continue;
                                    Font f; if (!fonts.TryGetValue(sg.Style, out f)) { f = RunFont(c, sg.Style); fonts[sg.Style] = f; }
                                    float top = y + ln.Y + ln.Base - sg.Ascent; int col = sg.Style.Color != 0 ? sg.Style.Color : c.TextColor;
                                    string sub = sg.Text.Substring(0, shown);
                                    if (shown > 0) using (var b = new SolidBrush(A(col, a))) g.DrawString(sub, f, b, lx + sg.X, top, sf);
                                    if (part) { float w0 = shown > 0 ? g.MeasureString(sub, f, int.MaxValue, sf).Width : 0; using (var b = new SolidBrush(A(col, a * frac))) g.DrawString(sg.Text.Substring(shown, 1), f, b, lx + sg.X + w0, top, sf); }
                                }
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
                    double vf = VTrans.VisFrom(p, c), vt = VTrans.VisTo(p, c); bool spanIn = vf < c.Start, spanOut = vt > c.End;
                    double end = from + frames / R; if (vt <= from || vf >= end) continue;
                    var m = MediaStore.Get(c.File); var s = m == null ? null : m.Sound; if (s == null) continue;
                    long n = s.Length / 2;
                    int i0 = Math.Max(0, (int)Math.Floor((vf - from) * R)), i1 = Math.Min(frames, (int)Math.Ceiling((vt - from) * R));
                    for (int i = i0; i < i1; i++)
                    {
                        double tt = from + i / R, local = tt - c.Start; if (tt < vf || tt >= vt) continue;
                        bool inside = local >= 0 && local < c.Length;
                        if (inside && !c.Moving(local)) continue;      // a held frame is silent
                        if (!inside && ((local < 0 && c.HoldStart > 0) || (local >= c.Length && c.HoldEnd > 0))) continue;
                        double pos = c.SrcAtX(local, m.Duration) * R; long a = (long)pos; if (a < 0 || a + 1 >= n) continue; double f = pos - a;
                        double gain = c.Volume;
                        if (c.FadeIn > 0.01 && local < c.FadeIn) gain *= Math.Max(0, local) / c.FadeIn;
                        if (c.FadeOut > 0.01 && c.End - tt < c.FadeOut) gain *= Math.Max(0, c.End - tt) / c.FadeOut;
                        // across a cut the two clips' sound crosses over in a straight line; a fade at an edge fades the sound too
                        if (spanIn) { if (tt < vf + c.TransInLen) gain *= (tt - vf) / c.TransInLen; } else if (c.TransIn == "fade") gain *= InP(c, tt);
                        if (spanOut) { if (tt > vt - c.TransOutLen) gain *= (vt - tt) / c.TransOutLen; } else if (c.TransOut == "fade") gain *= OutP(c, tt);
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
        // local: a private copy for one playback thread (it owns its pictures, shares none, and lets go of the old ones at once)
        readonly bool local; readonly int keep; public PreviewFrames(bool local = false) { this.local = local; keep = local ? 12 : 28; }      // 28 is about 100 MB of 1280-wide pictures
        readonly Dictionary<string, Bitmap> cache = new Dictionary<string, Bitmap>(); readonly LinkedList<string> order = new LinkedList<string>(); readonly Dictionary<string, Bitmap> pictures = new Dictionary<string, Bitmap>();
        public Bitmap Get(VClip c, double src)
        {
            var m = MediaStore.Get(c.File); if (m == null) return null;
            if (m.IsImage)
            {
                if (!local) return m.Picture;
                Bitmap pic; if (!pictures.TryGetValue(c.File, out pic) && m.Picture != null) { lock (m) pic = new Bitmap(m.Picture); pictures[c.File] = pic; }
                return pic;
            }
            if (WantSharp && !local) { var sb = Sharp(c, src, m); if (sb != null) return sb; }      // paused: the picture at its own size, when it is ready
            int i = m.FrameIndex(src); if (i < 0) return null;
            string key = (m.Pic ?? c.File) + "|" + i; Bitmap b;      // by the file the pictures come from: the copy without the pointer replaces the video once it is ready
            if (cache.TryGetValue(key, out b)) { order.Remove(key); order.AddFirst(key); return b; }
            var bytes = m.FrameBytes(i); if (bytes == null) return null;
            b = Premultiplied(bytes); cache[key] = b; order.AddFirst(key);
            // the picture just dropped may still be on screen in this paint, so it is let go of a little later rather than disposed here
            while (order.Count > keep) { var old = order.Last.Value; order.RemoveLast(); var ob = cache[old]; cache.Remove(old); if (local) ob.Dispose(); else retired.Add(ob); }
            return b;
        }
        // Paused (and not dragging): the exact picture from the video itself, as big as the screen needs (up to 2560 wide), not the small copy that playing uses.
        // It is decoded on another thread; until it is ready the small one is shown, and Refresh asks for another paint.
        public bool WantSharp; public Action Refresh;
        readonly Dictionary<string, Bitmap> sharp = new Dictionary<string, Bitmap>(); readonly LinkedList<string> sharpOrder = new LinkedList<string>(); readonly HashSet<string> sharpPending = new HashSet<string>();
        Bitmap Sharp(VClip c, double src, MediaEntry m)
        {
            if (m.Info == null || m.Info.Width <= 0 || m.Info.Width <= 1300) return null;      // its own size is already what the small copy is
            string file = m.Pic ?? c.File, key = file + "|s|" + (long)Math.Round(src * Math.Max(1, m.Info.Fps)); Bitmap b;
            lock (sharp) { if (sharp.TryGetValue(key, out b)) { sharpOrder.Remove(key); sharpOrder.AddFirst(key); return b; } if (!sharpPending.Add(key)) return null; }
            int w = Math.Min(m.Info.Width, 2560);
            ThreadPool.QueueUserWorkItem(delegate
            {
                Bitmap made = null;
                try { using (var r = new VideoReader(file, w)) { r.Seek(src); using (var raw = r.Next()) if (raw != null) made = Premultiplied(raw); } } catch { }
                lock (sharp)
                {
                    sharpPending.Remove(key);
                    if (made != null)
                    {
                        sharp[key] = made; sharpOrder.AddFirst(key);
                        while (sharpOrder.Count > 6) { var old = sharpOrder.Last.Value; sharpOrder.RemoveLast(); retired.Add(sharp[old]); sharp.Remove(old); }
                    }
                }
                if (made != null) { var rf = Refresh; if (rf != null) rf(); }
            });
            return null;
        }
        public static Bitmap Premultiplied(Bitmap src)
        {
            var o = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(o)) { g.CompositingMode = CompositingMode.SourceCopy; g.InterpolationMode = InterpolationMode.NearestNeighbor; g.DrawImage(src, 0, 0, src.Width, src.Height); }
            return o;
        }
        readonly List<Bitmap> retired = new List<Bitmap>();
        public void AfterPaint() { lock (sharp) { foreach (var b in retired) b.Dispose(); retired.Clear(); } }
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
        public void Dispose() { lock (sharp) { foreach (var b in sharp.Values) b.Dispose(); sharp.Clear(); sharpOrder.Clear(); } foreach (var b in cache.Values) b.Dispose(); foreach (var b in pictures.Values) b.Dispose(); cache.Clear(); pictures.Clear(); order.Clear(); AfterPaint(); }
    }

    // ------------------------------------------------------------------ the export: every picture at full size, read from the files in order
    static class VExport
    {
        class Src : IDisposable
        {
            public VideoReader R; public Bitmap Cur, Next; public double CurT = -1, NextT = -1; public bool Ended;
            public void Dispose() { if (Cur != null) Cur.Dispose(); if (Next != null) Next.Dispose(); if (R != null) R.Dispose(); }
        }
        // how wide a picture of a clip's video needs to be: as wide as the clip is shown across the part of the video that is visible (its zoom shows less of it, so
        // needs more), with a little to spare. 0: the video's own size (it is no bigger than that anyway). Decoding at this size instead of in full is most of the export's speed.
        public static readonly Dictionary<string, double> Cost = new Dictionary<string, double>();      // seconds spent in each stage of an export (the dev check reports them)
        static void Spent(string what, long since) { double s = (System.Diagnostics.Stopwatch.GetTimestamp() - since) / (double)System.Diagnostics.Stopwatch.Frequency; lock (Cost) { double o; Cost.TryGetValue(what, out o); Cost[what] = o + s; } }
        public static string CostReport() { lock (Cost) return string.Join(", ", Cost.Select(kv => kv.Key + " " + kv.Value.ToString("0.0") + " s")); }
        // How big a picture of a clip's video needs to be. A clip that is not zoomed is shown as one box, so its pictures are made exactly that size and go on the frame as a plain
        // copy; a zoomed one shows only part of the video, so it needs more (the box width times the zoom, with a little to spare). Zero sizes: the video's own size (it is no
        // bigger than that anyway). Decoding at this size instead of in full is most of the export's speed.
        public static bool FullDecode;      // the dev check turns this on to time an export the old way
        public static void DecodeSize(VProject p, VClip c, out int dw, out int dh)
        {
            dw = dh = 0; if (FullDecode) return;
            var m = MediaStore.Get(c.File); if (m == null || m.Info == null || m.Info.Width <= 0) return;
            var box = VRender.BoxOf(p, c); double zoom = c.Zooms.Count == 0 ? 1 : Math.Max(1, c.Zooms.Max(z => z.Scale));
            if (zoom <= 1.001 && c.Rotation == 0) { dw = (int)Math.Round(box.Width); dh = (int)Math.Round(box.Height); }
            else { dw = (int)Math.Ceiling(box.Width * zoom * 1.2 / 2) * 2; dh = (int)Math.Round(dw * (double)m.Info.Height / m.Info.Width); }
            if (dw >= m.Info.Width * 0.95) dw = dh = 0;      // about the video's own size: not worth scaling
        }
        public static int DecodeWidth(VProject p, VClip c) { int w, h; DecodeSize(p, c, out w, out h); return w; }        // writes the project to an MP4; progress(0..1); returns false when cancelled
        public static bool Run(VProject p, string mp4, Action<double> progress, Func<bool> cancelled)
        {
            double dur = p.Duration; if (dur <= 0.05) throw new InvalidOperationException("The timeline is empty.");
            int fps = p.Fps, total = (int)Math.Ceiling(dur * fps); bool audio = p.AllClips.Any(c => c.Kind == VKind.Media && MediaStore.Get(c.File) != null && MediaStore.Get(c.File).HasAudio);
            // the sound must be read before it can be mixed
            foreach (var c in p.AllClips.Where(c => c.HasMedia)) { var m = MediaStore.Get(c.File); while (m != null && !m.SoundDone) { if (cancelled()) return false; Thread.Sleep(50); } }
            string tmp = mp4 + ".part.mp4"; var worker = new ExportWorker(p);
            // One thread draws, in order. (Several drawing threads were tried: GDI+ takes a lock on every drawing call, so they only queued behind each other and the export got
            // slower.) What makes it fast is how little there is to do for each frame: the video is decoded at the size it is shown, and drawn as a plain copy.
            try
            {
                using (var w = new Mp4Writer(tmp, p.Width, p.Height, fps, audio))
                using (var frame = new Bitmap(w.Width, w.Height, PixelFormat.Format32bppRgb))
                {
                    var abuf = new float[(AudioDecoder.Rate / fps + 2) * 2]; long audioDone = 0;
                    for (int n = 0; n < total; n++)
                    {
                        if (cancelled()) return false;
                        double t = n / (double)fps; long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                        VRender.Render(frame, p, t, worker.Get, false); Spent("draw (includes decoding)", t0); t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                        w.AddFrame(frame); Spent("encode", t0);
                        if (audio)
                        {
                            long want = (long)Math.Round((n + 1) * (double)AudioDecoder.Rate / fps); int cnt = (int)(want - audioDone);
                            if (cnt > 0) { if (abuf.Length < cnt * 2) abuf = new float[cnt * 2]; Array.Clear(abuf, 0, cnt * 2); VRender.Mix(p, audioDone / (double)AudioDecoder.Rate, abuf, cnt); w.AddAudio(abuf, 0, cnt * 2); audioDone = want; }
                        }
                        worker.LetGoOf(t);
                        if (progress != null && n % 5 == 0) progress(n / (double)total);
                    }
                    w.Finish();
                }
                worker.Dispose();
                if (File.Exists(mp4)) File.Delete(mp4);
                File.Move(tmp, mp4);
                return true;
            }
            finally { worker.Dispose(); try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
        }

        // the readers and the copies of pictures the export uses        // one drawing thread's own readers and copies of pictures: nothing in it is shared with another thread
        class ExportWorker : IDisposable
        {
            readonly VProject p; readonly Dictionary<VClip, Src> srcs = new Dictionary<VClip, Src>(); readonly Dictionary<string, Bitmap> pictures = new Dictionary<string, Bitmap>();      // pictures: a private copy of each image
            public ExportWorker(VProject p) { this.p = p; }
            VideoReader OpenReader(VClip c) { int dw, dh; DecodeSize(p, c, out dw, out dh); var m = MediaStore.Get(c.File); string f = m != null && m.Pic != null ? m.Pic : c.File; return dw > 0 ? new VideoReader(f, dw, dh) : new VideoReader(f); }
            // the picture of a clip's video at a time in it (the newest one not later than that), reading on from where this thread was
            public Bitmap Get(VClip c, double src)
            {
                long g0 = System.Diagnostics.Stopwatch.GetTimestamp();
                try
                {
                    var m = MediaStore.Get(c.File); if (m == null) return null;
                    if (m.IsImage) { Bitmap pic; if (!pictures.TryGetValue(c.File, out pic) && m.Picture != null) { lock (m) pic = new Bitmap(m.Picture); pictures[c.File] = pic; } return pic; }
                    Src s; if (!srcs.TryGetValue(c, out s)) { s = new Src { R = OpenReader(c) }; s.R.Seek(Math.Max(0, src - 0.05)); srcs[c] = s; }
                    if (s.Cur != null && src < s.CurT - 0.2) { s.Dispose(); s = new Src { R = OpenReader(c) }; s.R.Seek(Math.Max(0, src - 0.05)); srcs[c] = s; }      // went back: start again there
                    // move on until the next picture is later than the time wanted
                    while (!s.Ended)
                    {
                        if (s.Next == null) { s.Next = s.R.Next(); if (s.Next == null) { s.Ended = true; break; } s.NextT = s.R.Time; }
                        if (s.Cur == null || s.NextT <= src + 0.0005) { if (s.Cur != null) s.Cur.Dispose(); s.Cur = s.Next; s.CurT = s.NextT; s.Next = null; }
                        else break;
                    }
                    return s.Cur;
                }
                finally { Spent("decode", g0); }
            }
            // clips that have ended let go of their files
            public void LetGoOf(double t) { foreach (var c in srcs.Keys.Where(c => VTrans.VisTo(p, c) <= t).ToList()) { srcs[c].Dispose(); srcs.Remove(c); } }      // a clip going out across a cut is still seen for half the transition
            public void Dispose() { foreach (var s in srcs.Values) s.Dispose(); srcs.Clear(); foreach (var b in pictures.Values) b.Dispose(); pictures.Clear(); }
        }
    }
}
