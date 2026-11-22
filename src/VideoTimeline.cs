// The video editor's timeline, laid out like Camtasia's: track headers on the left (name, show, sound, lock), a time ruler with the playhead and its
// green and red range handles, and the tracks with their clips: thumbnails and the sound's waveform on a video, transitions at a clip's ends,
// zoom-and-pan animations as arrows along its top. Clips move between tracks, trim at their edges and snap to each other and to the playhead.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace SnapLite
{
    class VTimeline : Control
    {
        public VProject Project;
        public double Time; public double SelA = -1, SelB = -1;      // the playhead, and the green..red range (none when SelA < 0)
        public VClip Selected; public VZoom SelectedZoom;
        // several clips chosen at once (Ctrl+click, or dragging a box round them on an empty part of the tracks): they move, delete, copy and join together.
        // Empty, or one clip, means just Selected.
        public readonly List<VClip> Multi = new List<VClip>();
        public List<VClip> SelectedClips { get { return Multi.Count > 1 ? Multi.ToList() : Selected != null ? new List<VClip> { Selected } : new List<VClip>(); } }
        public bool IsSelected(VClip c) { return ReferenceEquals(c, Selected) || (Multi.Count > 1 && Multi.Contains(c)); }
        public VClip SelTrans; public bool SelTransStart;      // a selected transition: its clip and side (one across a cut is the left clip's end)
        public double Pps = 60;                                      // pixels per second
        double scrollX; int scrollY;
        public event Action<double> Seek;
        public event Action BeforeChange, Changed, SelectionChanged;
        public event Action<VClip, Point> ClipMenu;
        public event Action<int, Point> TrackMenu;                   // the track's index in Project.Tracks
        public event Action<string, int, double, VClip> DropItem;   // payload, track index (-1: a new track on top), time, the clip under the pointer
        readonly ToolTip tip = new ToolTip();
        // made once: a new font on every paint was a measurable part of each redraw
        static readonly Font fSemi9 = Theme.Semi(9f), fSemi85 = Theme.Semi(8.5f), fBody8 = Theme.Body(8f), fBody85 = Theme.Body(8.5f), fBold7 = Theme.BodyBold(7f), fBold75 = Theme.BodyBold(7.5f);

        int HeaderW { get { return Dpi.S(176); } }
        int RulerH { get { return Dpi.S(32); } }
        int TrackH { get { return Dpi.S(54); } }
        int BarH { get { return Dpi.S(12); } }
        Rectangle Area { get { return new Rectangle(HeaderW, RulerH, Math.Max(1, Width - HeaderW), Math.Max(1, Height - RulerH - BarH)); } }

        public VTimeline()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Theme.Paper; AllowDrop = true; TabStop = true; Font = Theme.Body(9f);
        }

        public static string Clock(double s, bool fine = true)
        {
            if (s < 0) s = 0; s = Math.Round(s, 3); int m = (int)(s / 60); double r = s - m * 60;
            return fine ? m.ToString("00") + ":" + r.ToString("00.00", System.Globalization.CultureInfo.InvariantCulture) : m.ToString("00") + ":" + ((int)r).ToString("00");
        }
        public double XToTime(int x) { return Math.Max(0, scrollX + (x - HeaderW) / Pps); }
        public int TimeToX(double t) { return HeaderW + (int)Math.Round((t - scrollX) * Pps); }
        // tracks are shown top first: the last in the list (drawn over the others) at the top
        int RowOf(int ti) { return Project.Tracks.Count - 1 - ti; }
        int TrackY(int ti) { return RulerH + RowOf(ti) * TrackH - scrollY; }
        int TrackAt(int y) { if (Project == null || y < RulerH) return -2; int row = (y - RulerH + scrollY) / TrackH; int ti = Project.Tracks.Count - 1 - row; return ti >= 0 && ti < Project.Tracks.Count ? ti : -1; }
        Rectangle ClipRect(int ti, VClip c) { int y = TrackY(ti); return new Rectangle(TimeToX(c.Start), y + Dpi.S(3), Math.Max(2, (int)Math.Round(c.Length * Pps)), TrackH - Dpi.S(6)); }

        public void EnsureVisible(double t)
        {
            var a = Area; double vis = a.Width / Pps;
            if (t < scrollX) scrollX = Math.Max(0, t - vis * 0.1); else if (t > scrollX + vis * 0.95) scrollX = t - vis * 0.5;
        }
        // the playhead moved: only the strips it left and reached are drawn again (the rest of a wide timeline has not changed)
        public void MoveTime(double t)
        {
            double old = Time, sx = scrollX; Time = Math.Max(0, t); EnsureVisible(Time);
            if (sx != scrollX || !IsHandleCreated) { Invalidate(); return; }
            int w = Dpi.S(90); foreach (var x in new[] { TimeToX(old), TimeToX(Time) }) Invalidate(new Rectangle(x - w, 0, w * 2, Height));
        }
        // scroll so a clip's track (and the clip) can be seen
        public void EnsureClipVisible(VClip c)
        {
            if (Project == null || c == null) return; int ti = Project.Tracks.FindIndex(t => t.Clips.Contains(c)); if (ti < 0) return;
            int y = TrackY(ti), max = Math.Max(0, Project.Tracks.Count * TrackH - Area.Height);
            if (y < RulerH) scrollY = Math.Max(0, scrollY - (RulerH - y)); else if (y + TrackH > Area.Bottom) scrollY = Math.Min(max, scrollY + (y + TrackH - Area.Bottom));
            double vis = Area.Width / Pps; if (c.End < scrollX || c.Start > scrollX + vis) scrollX = Math.Max(0, c.Start - vis * 0.1);
            Invalidate();
        }
        public void ZoomToFit()
        {
            double d = Math.Max(5, Project == null ? 5 : Project.Duration + 1); Pps = Math.Max(4, Math.Min(400, Area.Width / d)); scrollX = 0; Invalidate();
        }
        public void ZoomBy(double k, double around)
        {
            double x = TimeToX(around); Pps = Math.Max(2, Math.Min(600, Pps * k)); scrollX = Math.Max(0, around - (x - HeaderW) / Pps); Invalidate();
        }
        double MaxScroll { get { return Math.Max(0, (Project == null ? 0 : Project.Duration) + 5 - Area.Width / Pps); } }

        // ---------------------------------------------------------------- painting
        protected override void OnPaint(PaintEventArgs e)
        {
#if DEVCHECKS
            var swTl = System.Diagnostics.Stopwatch.StartNew(); try { PaintAll(e); } finally { double q; VRender.Cost.TryGetValue("TL", out q); VRender.Cost["TL"] = q + swTl.Elapsed.TotalMilliseconds; }
        }
        void PaintAll(PaintEventArgs e)
        {
#endif
            var g = e.Graphics; g.Clear(Theme.Paper); if (Project == null) return; paintClip = e.ClipRectangle;
            g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            var a = Area;
            // tracks
            for (int ti = 0; ti < Project.Tracks.Count; ti++)
            {
                var tr = Project.Tracks[ti]; int y = TrackY(ti); if (y + TrackH < RulerH || y > Height) continue;
                using (var b = new SolidBrush(RowOf(ti) % 2 == 0 ? Theme.White : Theme.Sheet)) g.FillRectangle(b, a.Left, y, a.Width, TrackH);
                using (var p = new Pen(Theme.Rule)) g.DrawLine(p, a.Left, y + TrackH - 1, Width, y + TrackH - 1);
                var st = g.Save(); g.SetClip(new Rectangle(a.Left, RulerH, a.Width, a.Height));
                foreach (var c in tr.Clips) DrawClip(g, ti, tr, c);
                DrawTransitions(g, ti, tr);
                g.Restore(st);
            }
            // the range
            if (SelA >= 0 && SelB > SelA)
            {
                int x1 = Math.Max(a.Left, TimeToX(SelA)), x2 = Math.Min(Width, TimeToX(SelB));
                if (x2 > x1) using (var b = new SolidBrush(Color.FromArgb(46, Theme.Accent))) g.FillRectangle(b, x1, RulerH, x2 - x1, a.Height);
            }
            // the box being dragged round clips
            if (dragMode == Drag.Marquee && marquee.Width > 1)
            {
                using (var b = new SolidBrush(Color.FromArgb(40, Theme.Accent))) g.FillRectangle(b, marquee);
                using (var p = new Pen(Theme.Accent) { DashStyle = DashStyle.Dash }) g.DrawRectangle(p, marquee);
            }
            // headers
            for (int ti = 0; ti < Project.Tracks.Count; ti++)
            {
                var tr = Project.Tracks[ti]; int y = TrackY(ti); if (y + TrackH < RulerH || y > Height) continue;
                var st = g.Save(); g.SetClip(new Rectangle(0, RulerH, HeaderW, a.Height));
                using (var b = new SolidBrush(Theme.Sheet)) g.FillRectangle(b, 0, y, HeaderW, TrackH);
                using (var p = new Pen(Theme.Rule)) { g.DrawLine(p, 0, y + TrackH - 1, HeaderW, y + TrackH - 1); }
                { var f = fSemi9; TextRenderer.DrawText(g, tr.Name, f, new Rectangle(Dpi.S(10), y + Dpi.S(6), HeaderW - Dpi.S(16), Dpi.S(20)), tr.Hidden ? Theme.Mist : Theme.Ink, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix); }
                var bs = HeaderButtons(ti);
                Ico(g, bs[0], tr.Hidden ? Ic.EyeOff : Ic.Eye, tr.Hidden ? "Show" : "Hide", tr.Hidden);
                Ico(g, bs[1], tr.Mute ? Ic.Mute : Ic.Speaker, tr.Mute ? "Sound off" : "Sound on", tr.Mute);
                Ico(g, bs[2], tr.Lock ? Ic.Lock : Ic.Unlock, tr.Lock ? "Locked" : "Lock", tr.Lock);
                g.Restore(st);
            }
            using (var p = new Pen(Theme.Rule)) g.DrawLine(p, HeaderW - 1, RulerH, HeaderW - 1, Height);
            // ruler
            DrawRuler(g);
            // playhead
            int px = TimeToX(Time);
            if (px >= a.Left - 1 && px <= Width)
            {
                using (var p = new Pen(Theme.Ink, Dpi.S(2))) g.DrawLine(p, px, RulerH - Dpi.S(6), px, a.Bottom);
                string label = Clock(Time); using (var f = Theme.Semi(8.5f))
                {
                    var sz = TextRenderer.MeasureText(label, f); var r = new Rectangle(px - sz.Width / 2 - Dpi.S(4), Dpi.S(3), sz.Width + Dpi.S(8), Dpi.S(20));
                    if (r.Left < HeaderW) r.X = HeaderW; using (var path = Theme.RoundRect(r, Dpi.S(5))) using (var b = new SolidBrush(Theme.Ink)) g.FillPath(b, path);
                    TextRenderer.DrawText(g, label, f, r, Theme.Paper, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);      // the ink's opposite: readable in light and dark
                }
            }
            if (SelA >= 0 && SelB > SelA) { Handle(g, TimeToX(SelA), Theme.Ok); Handle(g, TimeToX(SelB), Theme.Mark); }
            // the scroll bar
            var bar = new Rectangle(HeaderW, Height - BarH, a.Width, BarH);
            using (var b = new SolidBrush(Theme.Sheet)) g.FillRectangle(b, bar);
            double total = Math.Max(Area.Width / Pps, (Project.Duration + 5)); var thumb = ThumbRect();
            using (var path = Theme.RoundRect(thumb, Dpi.S(4))) using (var b = new SolidBrush(dragMode == Drag.Scroll ? Theme.Slate : Theme.Line)) g.FillPath(b, path);
            if (dropAt >= 0) using (var p = new Pen(Theme.Accent, Dpi.S(2)) { DashStyle = DashStyle.Dash }) { int x = TimeToX(dropAt); g.DrawLine(p, x, RulerH, x, a.Bottom); }
            if (!Focused) { } else using (var p = new Pen(Theme.Accent)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        }
        Rectangle paintClip;      // what is being drawn again: anything outside it is skipped
        Rectangle ThumbRect()
        {
            var a = Area; double vis = a.Width / Pps, total = Math.Max(vis, (Project == null ? 0 : Project.Duration) + 5);
            int w = Math.Max(Dpi.S(30), (int)(a.Width * vis / total)), x = HeaderW + (int)((a.Width - w) * (total <= vis ? 0 : scrollX / (total - vis)));
            return new Rectangle(x, Height - BarH + Dpi.S(2), w, BarH - Dpi.S(4));
        }
        void Handle(Graphics g, int x, Color c)
        {
            if (x < HeaderW - 2) return;
            using (var p = new Pen(c, Dpi.S(2))) g.DrawLine(p, x, RulerH, x, Area.Bottom);
            var pts = new[] { new Point(x - Dpi.S(7), RulerH - Dpi.S(14)), new Point(x + Dpi.S(7), RulerH - Dpi.S(14)), new Point(x + Dpi.S(7), RulerH - Dpi.S(5)), new Point(x, RulerH), new Point(x - Dpi.S(7), RulerH - Dpi.S(5)) };
            using (var b = new SolidBrush(c)) g.FillPolygon(b, pts);
        }
        Rectangle[] HeaderButtons(int ti)
        {
            int y = TrackY(ti) + TrackH - Dpi.S(30), s = Dpi.S(24);
            return new[] { new Rectangle(Dpi.S(8), y, s, s), new Rectangle(Dpi.S(8) + s + Dpi.S(4), y, s, s), new Rectangle(Dpi.S(8) + 2 * (s + Dpi.S(4)), y, s, s) };
        }
        void Ico(Graphics g, Rectangle r, Ic ic, string name, bool on)
        {
            if (on) using (var path = Theme.RoundRect(r, Dpi.S(4))) using (var b = new SolidBrush(Theme.AccentTint)) g.FillPath(b, path);
            g.DrawImage(Icons.Get(ic, Dpi.S(16), on ? Theme.AccentDark : Theme.Slate), r.X + (r.Width - Dpi.S(16)) / 2, r.Y + (r.Height - Dpi.S(16)) / 2);
        }
        void DrawRuler(Graphics g)
        {
            using (var b = new SolidBrush(Theme.Sheet)) g.FillRectangle(b, 0, 0, Width, RulerH);
            using (var p = new Pen(Theme.Rule)) g.DrawLine(p, 0, RulerH - 1, Width, RulerH - 1);
            double[] steps = { 0.1, 0.2, 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600 };
            double major = steps.FirstOrDefault(s => s * Pps >= Dpi.S(90)); if (major == 0) major = 600; double minor = major / 5;
            var st = g.Save(); g.SetClip(new Rectangle(HeaderW, 0, Width - HeaderW, RulerH));
            double t0 = Math.Floor(scrollX / minor) * minor;
            using (var p = new Pen(Theme.Line)) using (var f = Theme.Body(8f))
                for (double t = t0; TimeToX(t) < Width; t += minor)
                {
                    int x = TimeToX(t); if (x < paintClip.Left - Dpi.S(80) || x > paintClip.Right) continue; bool isMajor = Math.Abs(t / major - Math.Round(t / major)) < 1e-6;
                    g.DrawLine(p, x, RulerH - (isMajor ? Dpi.S(12) : Dpi.S(6)), x, RulerH - 1);
                    if (isMajor) TextRenderer.DrawText(g, major < 1 ? Clock(t) : Clock(t, false), f, new Point(x + Dpi.S(3), Dpi.S(4)), Theme.Slate, TextFormatFlags.NoPadding);
                }
            g.Restore(st);
            { var f = fBody85; TextRenderer.DrawText(g, Project.Tracks.Count + (Project.Tracks.Count == 1 ? " track" : " tracks"), f, new Rectangle(Dpi.S(10), 0, HeaderW - Dpi.S(12), RulerH), Theme.Slate, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix); }
        }

        static Color MediaFill { get { return Theme.ClipVideo; } } static Color MediaEdge { get { return Theme.ClipVideoEdge; } } static Color AnnoFill { get { return Theme.ClipNote; } } static Color AnnoEdge { get { return Theme.ClipNoteEdge; } }
        static Color ImageFill { get { return Theme.ClipPicture; } } static Color ImageEdge { get { return Theme.ClipPictureEdge; } } static Color AudioFill { get { return Theme.ClipSound; } } static Color AudioEdge { get { return Theme.ClipSoundEdge; } }
        void DrawClip(Graphics g, int ti, VTrack tr, VClip c)
        {
            var r = ClipRect(ti, c); if (r.Right < HeaderW || r.Left > Width || !r.IntersectsWith(paintClip)) return;
            var m = c.HasMedia ? MediaStore.Get(c.File) : null; bool audioOnly = m != null && !m.HasVideo;
            Color fill = c.Kind == VKind.Media ? (audioOnly ? AudioFill : MediaFill) : c.Kind == VKind.Image ? ImageFill : AnnoFill, edge = c.Kind == VKind.Media ? (audioOnly ? AudioEdge : MediaEdge) : c.Kind == VKind.Image ? ImageEdge : AnnoEdge;
            if (tr.Hidden || tr.Lock) fill = Theme.Mix(fill, Theme.Paper, 0.5f);
            using (var path = Theme.RoundRect(r, Dpi.S(6)))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                var st = g.Save(); g.SetClip(path, CombineMode.Intersect);
                int labelH = Dpi.S(18);
                // thumbnails along the clip
                if (m != null && m.HasVideo)
                {
                    int th = r.Height - labelH - (m.HasAudio ? Dpi.S(14) : 0); var sz = m.Size; int tw = Math.Max(8, th * sz.Width / Math.Max(1, sz.Height));
                    for (int x = Math.Max(r.Left, HeaderW - tw); x < Math.Min(r.Right, Width); x += tw)
                    {
                        if (x + tw < paintClip.Left || x > paintClip.Right) continue;
                        double local = (x - r.Left) / Pps;
                        Image thumb = m.IsImage ? (Image)m.Picture : m.ThumbAt(c.SrcAt(local));
                        if (thumb != null) { g.InterpolationMode = InterpolationMode.HighQualityBilinear; if (m.IsImage) { lock (m) g.DrawImage(thumb, new Rectangle(x, r.Top + labelH, tw, th)); } else g.DrawImage(thumb, new Rectangle(x, r.Top + labelH, tw, th)); }
                    }
                }
                // the waveform
                if (m != null && m.Peaks != null && c.Kind == VKind.Media)
                {
                    int top = m.HasVideo ? r.Bottom - Dpi.S(14) : r.Top + labelH, h = r.Bottom - top - 1, mid = top + h / 2;
                    // one shape for the whole visible waveform (a line per pixel was most of the timeline's drawing time)
                    int x0 = Math.Max(Math.Max(r.Left, HeaderW), paintClip.Left - 1), x1 = Math.Min(Math.Min(r.Right, Width), paintClip.Right + 1);
                    if (x1 > x0 + 1)
                    {
                        var upper = new PointF[x1 - x0]; var bottom = new PointF[x1 - x0];
                        for (int x = x0; x < x1; x++)
                        {
                            double lx = (x - r.Left) / Pps, s = c.SrcAt(lx); int k = (int)(s * 100); float v = !c.Moving(lx) || k < 0 || k >= m.Peaks.Length ? 0 : Math.Min(1f, m.Peaks[k] * (float)c.Volume * 1.6f);
                            float hh = Math.Max(0.5f, v * h / 2); upper[x - x0] = new PointF(x, mid - hh); bottom[x1 - 1 - x] = new PointF(x, mid + hh);
                        }
                        var pts = new PointF[upper.Length * 2]; upper.CopyTo(pts, 0); bottom.CopyTo(pts, upper.Length);
                        var sm = g.SmoothingMode; g.SmoothingMode = SmoothingMode.None;
                        using (var b = new SolidBrush(tr.Mute ? Theme.Mist : Theme.Mix(edge, Theme.Ink, 0.2f))) g.FillPolygon(b, pts);
                        g.SmoothingMode = sm;
                    }
                }
                // label
                using (var b = new SolidBrush(Color.FromArgb(225, fill))) g.FillRectangle(b, r.Left, r.Top, r.Width, labelH);
                string label = c.Label; if (c.Speed != 1) label += "  " + c.Speed.ToString("0.##") + "x";
                { var f = fBody85; TextRenderer.DrawText(g, label, f, new Rectangle(Math.Max(r.Left, HeaderW) + Dpi.S(6), r.Top + Dpi.S(1), Math.Max(0, r.Right - Math.Max(r.Left, HeaderW) - Dpi.S(30)), labelH), Theme.Ink, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter); }
                if (m != null && !m.FramesDone && m.HasVideo && !m.IsImage) { var f = fBody8; TextRenderer.DrawText(g, "preparing...", f, new Rectangle(r.Left + Dpi.S(6), r.Bottom - Dpi.S(18), r.Width, Dpi.S(16)), Theme.Slate, TextFormatFlags.NoPrefix); }
                if (m != null && m.Failed) { var f = fBody8; TextRenderer.DrawText(g, "cannot be read", f, new Rectangle(r.Left + Dpi.S(6), r.Bottom - Dpi.S(18), r.Width, Dpi.S(16)), Theme.Mark, TextFormatFlags.NoPrefix); }
                // effects badge
                bool fx = c.Shadow || c.Gray || c.Sepia || c.Border > 0 || c.Corners > 0 || c.Brightness != 0 || c.Contrast != 0 || c.CursorHighlight || c.ClickRings || c.CursorMagnify || c.FadeIn > 0 || c.FadeOut > 0;
                if (fx && r.Width > Dpi.S(40)) { var br = new Rectangle(r.Right - Dpi.S(26), r.Top + Dpi.S(2), Dpi.S(22), Dpi.S(14)); using (var bp = Theme.RoundRect(br, Dpi.S(3))) using (var bb = new SolidBrush(edge)) g.FillPath(bb, bp); TextRenderer.DrawText(g, "fx", fBold7, br, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding); }
                // held first and last frames
                if (c.HoldStart > 0) Hold(g, new Rectangle(r.Left, r.Top + labelH, (int)Math.Round(c.HoldStart * Pps), r.Height - labelH));
                if (c.HoldEnd > 0) { int hw = (int)Math.Round(c.HoldEnd * Pps); Hold(g, new Rectangle(r.Right - hw, r.Top + labelH, hw, r.Height - labelH)); }
                g.Restore(st);
                using (var p = new Pen(IsSelected(c) ? Theme.Ink : edge, IsSelected(c) ? Dpi.S(3) : 1)) g.DrawPath(p, path);
            }
        }
        static void Hold(Graphics g, Rectangle r)
        {
            if (r.Width < 1) return;
            using (var b = new HatchBrush(HatchStyle.WideUpwardDiagonal, Color.FromArgb(110, Color.White), Color.FromArgb(70, Theme.Ink))) g.FillRectangle(b, r);
            if (r.Width > Dpi.S(44)) TextRenderer.DrawText(g, "hold", fBold7, new Rectangle(r.X, r.Bottom - Dpi.S(16), r.Width, Dpi.S(14)), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
        }
        // drawn after the transitions, so an arrow is never hidden under one
        void DrawZooms(Graphics g, Rectangle r, VClip c)
        {
            foreach (var z in c.Zooms)
            // zoom-and-pan animations, as Camtasia draws them: an arrow from where the animation starts to where it ends, with a handle at each end
            {
                int x1 = r.Left + (int)Math.Round(z.At * Pps), x2 = Math.Max(x1 + Dpi.S(4), r.Left + (int)Math.Round(z.End * Pps)), y = ZoomY(r); bool sel = ReferenceEquals(z, SelectedZoom);
                Color ink = sel ? Theme.Mark : Theme.Charcoal; int rad = Dpi.S(5);
                using (var b = new SolidBrush(Color.FromArgb(sel ? 70 : 40, ink))) using (var band = Theme.RoundRect(new Rectangle(x1 - rad, y - rad - 1, x2 - x1 + rad * 2, rad * 2 + 2), rad + 1)) g.FillPath(b, band);
                using (var p = new Pen(ink, Dpi.S(2)) { EndCap = LineCap.ArrowAnchor }) g.DrawLine(p, x1 + rad, y, x2 - rad - Dpi.S(1), y);
                using (var b = new SolidBrush(Theme.White)) using (var p = new Pen(ink, Dpi.S(2))) { g.FillEllipse(b, x1 - rad, y - rad, rad * 2, rad * 2); g.DrawEllipse(p, x1 - rad, y - rad, rad * 2, rad * 2); }
                using (var b = new SolidBrush(ink)) g.FillEllipse(b, x2 - rad, y - rad, rad * 2, rad * 2);
                if (x2 - x1 > Dpi.S(44)) { var f = fBold75; TextRenderer.DrawText(g, (z.Scale * 100).ToString("0") + "%", f, new Point(x1 + rad + Dpi.S(3), y + rad + Dpi.S(1)), ink, TextFormatFlags.NoPadding); }
            }

        }
        int ZoomY(Rectangle r) { return r.Top + Dpi.S(18) + Dpi.S(9); }

        // ---------------------------------------------------------------- transitions on the timeline, laid over the clips' ends (one across a cut is centred on it)
        struct TransItem { public VClip Clip; public bool Start, Span; public Rectangle R; public double Cut; }
        List<TransItem> TransItems(int ti)
        {
            var list = new List<TransItem>(); var tr = Project.Tracks[ti];
            foreach (var c in tr.Clips)
            {
                var r = ClipRect(ti, c);
                if (c.TransIn.Length > 0 && !VTrans.SpansIn(Project, c)) { int w = Math.Max(Dpi.S(10), (int)Math.Round(c.TransInLen * Pps)); list.Add(new TransItem { Clip = c, Start = true, R = new Rectangle(r.Left, r.Top, Math.Min(w, r.Width), r.Height), Cut = c.Start }); }
                if (c.TransOut.Length > 0)
                {
                    bool span = VTrans.SpansOut(Project, c); int w = Math.Max(Dpi.S(10), (int)Math.Round(c.TransOutLen * Pps));
                    list.Add(new TransItem { Clip = c, Start = false, Span = span, R = span ? new Rectangle(r.Right - w / 2, r.Top, w, r.Height) : new Rectangle(r.Right - Math.Min(w, r.Width), r.Top, Math.Min(w, r.Width), r.Height), Cut = c.End });
                }
            }
            return list;
        }
        static string TransName(string k) { int i = Array.IndexOf(VideoEditorForm.TransKeysPublic, k); return i >= 0 ? VideoEditorForm.TransNamesPublic[i] : k; }
        void DrawTransitions(Graphics g, int ti, VTrack tr)
        {
            foreach (var it in TransItems(ti))
            {
                if (!it.R.IntersectsWith(paintClip)) continue;
                bool sel = ReferenceEquals(it.Clip, SelTrans) && it.Start == SelTransStart;
                DrawTransBox(g, it.R, TransName(it.Start ? it.Clip.TransIn : it.Clip.TransOut), sel, false);
            }
            foreach (var c in tr.Clips) if (c.Zooms.Count > 0) { var r = ClipRect(ti, c); if (r.IntersectsWith(paintClip)) { var st = g.Save(); g.SetClip(r, CombineMode.Intersect); DrawZooms(g, r, c); g.Restore(st); } }
            // a transition being dragged onto a clip: the side it will go on is tinted, and where it will sit shows as an outline
            if (ghostClip != null && tr.Clips.Contains(ghostClip))
            {
                var r = ClipRect(ti, ghostClip); var half = ghostStart ? new Rectangle(r.Left, r.Top, r.Width / 2, r.Height) : new Rectangle(r.Left + r.Width / 2, r.Top, r.Width - r.Width / 2, r.Height);
                using (var b = new SolidBrush(Color.FromArgb(60, Theme.Accent))) g.FillRectangle(b, half);
                int w = Math.Max(Dpi.S(10), (int)Math.Round(VTrans.DefaultLen * Pps)); bool span = VTrans.Neighbour(Project, ghostClip, !ghostStart) != null;
                var gr = span ? new Rectangle((ghostStart ? r.Left : r.Right) - w / 2, r.Top, w, r.Height) : ghostStart ? new Rectangle(r.Left, r.Top, Math.Min(w, r.Width), r.Height) : new Rectangle(r.Right - Math.Min(w, r.Width), r.Top, Math.Min(w, r.Width), r.Height);
                DrawTransBox(g, gr, null, true, true);
            }
        }
        void DrawTransBox(Graphics g, Rectangle r, string name, bool sel, bool ghost)
        {
            var box = Rectangle.FromLTRB(r.Left, r.Top + Dpi.S(18), r.Right, r.Bottom - Dpi.S(2));      // below the clip's name, which stays readable
            using (var path = Theme.RoundRect(box, Dpi.S(5)))
            {
                using (var b = new SolidBrush(ghost ? Color.FromArgb(70, Theme.Accent) : Color.FromArgb(sel ? 215 : 175, 38, 40, 48))) g.FillPath(b, path);
                using (var p = new Pen(sel ? Theme.Accent : Color.FromArgb(220, 255, 255, 255), Dpi.S(sel ? 2 : 1)) { DashStyle = ghost ? DashStyle.Dash : DashStyle.Solid }) g.DrawPath(p, path);
            }
            if (!ghost)
            {
                // the two edges that can be dragged
                using (var b = new SolidBrush(Color.FromArgb(230, 255, 255, 255))) { int h = Math.Min(Dpi.S(16), box.Height / 2); g.FillRectangle(b, box.Left + Dpi.S(2), box.Top + (box.Height - h) / 2, Dpi.S(2), h); g.FillRectangle(b, box.Right - Dpi.S(4), box.Top + (box.Height - h) / 2, Dpi.S(2), h); }
                if (name != null && box.Width > Dpi.S(40)) TextRenderer.DrawText(g, name, fBold7, new Rectangle(box.Left + Dpi.S(6), box.Top, box.Width - Dpi.S(12), box.Height), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }
        // the transition under a point, if any
        bool HitTrans(Point pt, out TransItem hit)
        {
            hit = new TransItem(); int ti = TrackAt(pt.Y); if (ti < 0) return false;
            foreach (var it in TransItems(ti)) if (Rectangle.Inflate(it.R, Dpi.S(2), 0).Contains(pt)) { hit = it; return true; }
            return false;
        }
        // a zoom arrow (and which part: 0 its start handle, 1 its end handle, 2 the arrow) under a point on a clip
        VZoom HitZoom(Rectangle r, VClip c, Point pt, out int part)
        {
            part = -1; int y = ZoomY(r), rad = Dpi.S(7); if (Math.Abs(pt.Y - y) > rad + Dpi.S(2)) return null;
            foreach (var z in c.Zooms.OrderByDescending(z => ReferenceEquals(z, SelectedZoom)))
            {
                int x1 = r.Left + (int)Math.Round(z.At * Pps), x2 = Math.Max(x1 + Dpi.S(4), r.Left + (int)Math.Round(z.End * Pps));
                if (Math.Abs(pt.X - x2) <= rad) { part = 1; return z; }
                if (Math.Abs(pt.X - x1) <= rad) { part = 0; return z; }
                if (pt.X > x1 && pt.X < x2) { part = 2; return z; }
            }
            return null;
        }
        // where a zoom may go on its clip: not over another one, and inside the clip
        void ZoomRoom(VClip c, VZoom z, out double lo, out double hi)
        {
            lo = 0; hi = c.Length;
            foreach (var o in c.Zooms) { if (o == z) continue; if (o.At < z.At - 1e-6 || (Math.Abs(o.At - z.At) < 1e-6 && c.Zooms.IndexOf(o) < c.Zooms.IndexOf(z))) lo = Math.Max(lo, o.End); else hi = Math.Min(hi, o.At); }
        }

        // ---------------------------------------------------------------- mouse
        enum Drag { None, Marquee, Playhead, RangeNew, RangeA, RangeB, Move, TrimL, TrimR, HoldL, HoldR, Scroll, Zoom, ZoomStart, ZoomEnd, TransLen }
        TransItem dragTransItem; double origZLen; VClip ghostClip; bool ghostStart;
        bool Edits(Drag d) { return d == Drag.Move || d == Drag.TrimL || d == Drag.TrimR || d == Drag.HoldL || d == Drag.HoldR || d == Drag.Zoom || d == Drag.ZoomStart || d == Drag.ZoomEnd || d == Drag.TransLen; }
        List<VClip> marqueeKeep; Dictionary<VClip, double> groupStarts; bool collapseOnUp; Rectangle marquee;
        Drag dragMode; Point downAt; VClip dragClip; int dragTrack; double origStart, origLen, origIn, origHoldS, origHoldE, grabOffset; bool holding, altDragged; bool moved; int scrollGrab; double origScroll; double dropAt = -1; VZoom dragZoom; double origAt;

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus(); if (Project == null) return; downAt = e.Location; moved = false;
            double t = XToTime(e.X);
            if (e.Y >= Height - BarH && e.X >= HeaderW) { var th = ThumbRect(); if (th.Contains(e.Location)) { dragMode = Drag.Scroll; scrollGrab = e.X; origScroll = scrollX; } else { scrollX = Math.Max(0, Math.Min(MaxScroll, scrollX + (e.X < th.Left ? -1 : 1) * Area.Width / Pps * 0.8)); Invalidate(); } return; }
            if (e.Y < RulerH)
            {
                if (e.X < HeaderW) return;
                if (SelA >= 0 && SelB > SelA && Math.Abs(e.X - TimeToX(SelA)) <= Dpi.S(8)) { dragMode = Drag.RangeA; return; }
                if (SelA >= 0 && SelB > SelA && Math.Abs(e.X - TimeToX(SelB)) <= Dpi.S(8)) { dragMode = Drag.RangeB; return; }
                if ((ModifierKeys & Keys.Shift) != 0) { dragMode = Drag.RangeNew; SelA = SelB = t; Invalidate(); return; }
                SelA = SelB = -1; dragMode = Drag.Playhead; DoSeek(Snap(t, null, false)); return;
            }
            if (e.X < HeaderW)
            {
                int ti = TrackAt(e.Y); if (ti < 0) return;
                var bs = HeaderButtons(ti); var tr = Project.Tracks[ti];
                if (e.Button == MouseButtons.Left)
                {
                    if (bs[0].Contains(e.Location)) { Fire(BeforeChange); tr.Hidden = !tr.Hidden; Fire(Changed); }
                    else if (bs[1].Contains(e.Location)) { Fire(BeforeChange); tr.Mute = !tr.Mute; Fire(Changed); }
                    else if (bs[2].Contains(e.Location)) { Fire(BeforeChange); tr.Lock = !tr.Lock; Fire(Changed); }
                }
                else if (e.Button == MouseButtons.Right && TrackMenu != null) TrackMenu(ti, PointToScreen(e.Location));
                Invalidate(); return;
            }
            TransItem hitT;
            if (HitTrans(e.Location, out hitT))
            {
                Selected = hitT.Clip; SelectedZoom = null; SelTrans = hitT.Clip; SelTransStart = hitT.Start; Fire(SelectionChanged); Invalidate();
                if (e.Button == MouseButtons.Right) { if (ClipMenu != null) ClipMenu(hitT.Clip, PointToScreen(e.Location)); return; }
                if (Project.Tracks[TrackAt(e.Y)].Lock) return;
                // either edge changes its length (one across a cut grows on both sides of it)
                dragTransItem = hitT; dragMode = Drag.TransLen; return;
            }
            SelTrans = null;
            int tiHit = TrackAt(e.Y); VClip hit = null; int hitTrack = -1;
            if (tiHit >= 0) foreach (var c in Project.Tracks[tiHit].Clips) if (ClipRect(tiHit, c).Contains(e.Location)) { hit = c; hitTrack = tiHit; }
            if (hit == null)
            {
                // an empty part of the tracks: a click moves the playhead, a drag draws a box that chooses the clips it touches (Ctrl adds to the ones chosen)
                bool add = (ModifierKeys & Keys.Control) != 0;
                if (!add) { Selected = null; Multi.Clear(); } SelectedZoom = null; Fire(SelectionChanged);
                if (e.Button == MouseButtons.Left) { dragMode = Drag.Marquee; marquee = Rectangle.Empty; if (!add) DoSeek(Snap(t, null, false)); }
                Invalidate(); return;
            }
            // a zoom arrow on the selected clip
            var r = ClipRect(hitTrack, hit); int zpart; VZoom z = HitZoom(r, hit, e.Location, out zpart);
            collapseOnUp = false; groupStarts = null; if (Multi.Count > 1 && Multi.Contains(hit) && (ModifierKeys & Keys.Control) == 0) z = null;      // several chosen: a drag anywhere on one moves them all
            if ((ModifierKeys & Keys.Control) != 0 && e.Button == MouseButtons.Left)
            {
                // Ctrl+click adds the clip to the chosen ones, or takes it out
                if (Multi.Count == 0 && Selected != null && !ReferenceEquals(Selected, hit)) Multi.Add(Selected);
                if (Multi.Contains(hit)) { Multi.Remove(hit); Selected = Multi.LastOrDefault(); if (Multi.Count == 1) Multi.Clear(); SelectedZoom = null; Fire(SelectionChanged); Invalidate(); return; }
                if (Multi.Count > 0) Multi.Add(hit); z = null;
            }
            else if (Multi.Count > 1 && Multi.Contains(hit) && e.Button == MouseButtons.Left) collapseOnUp = true;      // a plain click on one of several: a drag moves them all, a click alone chooses just it
            else if (!(Multi.Count > 1 && Multi.Contains(hit))) Multi.Clear();
            Selected = hit; SelectedZoom = z; Fire(SelectionChanged); Invalidate();
            if (e.Button == MouseButtons.Right) { if (ClipMenu != null) ClipMenu(hit, PointToScreen(e.Location)); return; }
            if (Project.Tracks[hitTrack].Lock) return;
            dragClip = hit; dragTrack = hitTrack; origStart = hit.Start; origLen = hit.Length; origIn = hit.In; origHoldS = hit.HoldStart; origHoldE = hit.HoldEnd; grabOffset = t - hit.Start;
            holding = (ModifierKeys & Keys.Alt) != 0 && hit.Kind == VKind.Media;      // Alt on an edge of a video: hold its first or last frame
            if (z != null) { dragMode = zpart == 0 ? Drag.ZoomStart : zpart == 1 ? Drag.ZoomEnd : Drag.Zoom; dragZoom = z; origAt = z.At; origZLen = z.Len; return; }
            int edgeW = Dpi.S(7);
            dragMode = e.X - r.Left <= edgeW && r.Width > edgeW * 3 ? Drag.TrimL : r.Right - e.X <= edgeW && r.Width > edgeW * 3 ? Drag.TrimR : Drag.Move;
            if (Multi.Count > 1) { dragMode = Drag.Move; groupStarts = Multi.Where(o => Project.TrackOf(o) != null && !Project.TrackOf(o).Lock).ToDictionary(o => o, o => o.Start); if (!groupStarts.ContainsKey(hit)) groupStarts = null; }      // several chosen: they move together, by the same amount
            if (holding && dragMode == Drag.TrimL) dragMode = Drag.HoldL; else if (holding && dragMode == Drag.TrimR) dragMode = Drag.HoldR;
        }
        void DoSeek(double t) { MoveTime(t); if (Seek != null) Seek(t); }
        bool HitTransHover(Point pt, ref Cursor cur, ref string tp)
        {
            TransItem it; if (!HitTrans(pt, out it)) return false;
            string k = it.Start ? it.Clip.TransIn : it.Clip.TransOut; double len = it.Start ? it.Clip.TransInLen : it.Clip.TransOutLen;
            cur = Cursors.SizeWE; tp = TransName(k) + " transition, " + len.ToString("0.0#") + " s" + (it.Span ? " across the cut" : it.Start ? " at the start" : " at the end") + "\nDrag to change its length. Delete removes it.";
            return true;
        }
        static void Fire(Action a) { if (a != null) a(); }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (Project == null) return; double t = XToTime(e.X);
            if (dragMode == Drag.None)
            {
                Cursor c = Cursors.Default; string tp = null;
                int ti = TrackAt(e.Y);
                if (e.Y < RulerH && e.X >= HeaderW) { tp = "Click to move the playhead. Shift+drag to choose a range (green to red)."; if (SelA >= 0 && (Math.Abs(e.X - TimeToX(SelA)) <= Dpi.S(8) || Math.Abs(e.X - TimeToX(SelB)) <= Dpi.S(8))) c = Cursors.SizeWE; }
                else if (ti >= 0 && e.X >= HeaderW && HitTransHover(e.Location, ref c, ref tp)) { }
                else if (ti >= 0 && e.X >= HeaderW)
                    foreach (var cl in Project.Tracks[ti].Clips)
                    {
                        var r = ClipRect(ti, cl); if (!r.Contains(e.Location)) continue; int zp; var hz = HitZoom(r, cl, e.Location, out zp);
                        if (hz != null) { c = zp == 2 ? Cursors.SizeAll : Cursors.SizeWE; tp = "Zoom-n-Pan to " + (hz.Scale * 100).ToString("0") + "%, " + hz.Len.ToString("0.0#") + " s\n" + (zp == 0 ? "Drag to change where it starts (its lead-in)." : zp == 1 ? "Drag to change where it ends." : "Drag to move it. Click it, then drag the frame on the canvas to choose what it shows."); continue; }
                        bool edge = e.X - r.Left <= Dpi.S(7) || r.Right - e.X <= Dpi.S(7);
                        c = edge ? Cursors.SizeWE : Cursors.Hand; tp = cl.Label + "  " + Clock(cl.Start) + " - " + Clock(cl.End) + (edge && cl.Kind == VKind.Media ? "\nDrag to trim. Alt+drag to hold the first or last frame." : "");
                    }
                else if (ti >= 0 && e.X < HeaderW) { var bs = HeaderButtons(ti); tp = bs[0].Contains(e.Location) ? "Show or hide this track" : bs[1].Contains(e.Location) ? "Turn this track's sound on or off" : bs[2].Contains(e.Location) ? "Lock this track so its clips cannot change" : "Right-click for track options"; }
                Cursor = c; if (tip.GetToolTip(this) != (tp ?? "")) tip.SetToolTip(this, tp ?? "");
                return;
            }
            if (!moved && Math.Abs(e.X - downAt.X) < 3 && Math.Abs(e.Y - downAt.Y) < 3 && dragMode != Drag.Playhead && dragMode != Drag.Scroll) return;
            if (!moved && Edits(dragMode)) Fire(BeforeChange);
            moved = true;
            switch (dragMode)
            {
                case Drag.Marquee:
                {
                    int x1 = Math.Max(HeaderW, Math.Min(downAt.X, e.X)), x2 = Math.Max(downAt.X, e.X), y1 = Math.Max(RulerH, Math.Min(downAt.Y, e.Y)), y2 = Math.Max(downAt.Y, e.Y);
                    marquee = new Rectangle(x1, y1, Math.Max(1, x2 - x1), Math.Max(1, y2 - y1));
                    if (marqueeKeep == null) marqueeKeep = (ModifierKeys & Keys.Control) != 0 ? SelectedClips : new List<VClip>();
                    Multi.Clear(); foreach (var c in marqueeKeep) Multi.Add(c);
                    for (int ti2 = 0; ti2 < Project.Tracks.Count; ti2++) foreach (var c in Project.Tracks[ti2].Clips) if (!Multi.Contains(c) && ClipRect(ti2, c).IntersectsWith(marquee)) Multi.Add(c);
                    Selected = Multi.LastOrDefault(); if (Multi.Count == 1) Multi.Clear();
                    break;
                }
                case Drag.Scroll: { var a = Area; double vis = a.Width / Pps, total = Math.Max(vis, Project.Duration + 5); var th = ThumbRect(); scrollX = Math.Max(0, Math.Min(MaxScroll, origScroll + (e.X - scrollGrab) * (total - vis) / Math.Max(1, a.Width - th.Width))); break; }
                case Drag.Playhead: DoSeek(Snap(t, null, false)); break;
                case Drag.RangeNew: { double s = Snap(t, null, false); SelB = Math.Max(SelA, s); if (s < SelA) { SelB = SelA; SelA = s; dragMode = Drag.RangeA; } break; }
                case Drag.RangeA: SelA = Math.Max(0, Math.Min(SelB - 0.05, Snap(t, null, false))); break;
                case Drag.RangeB: SelB = Math.Max(SelA + 0.05, Snap(t, null, false)); break;
                case Drag.Zoom:
                {
                    // the whole animation moves; it snaps by its start or its end, and stays between its neighbours
                    var c = dragClip; double lo, hi; ZoomRoom(c, dragZoom, out lo, out hi); double at = origAt + (e.X - downAt.X) / Pps;
                    at = Snap(c.Start + at, c, true, dragZoom.Len) - c.Start; dragZoom.At = Math.Max(lo, Math.Min(Math.Max(lo, hi - dragZoom.Len), at)); break;
                }
                case Drag.ZoomStart:
                {
                    var c = dragClip; double lo, hi; ZoomRoom(c, dragZoom, out lo, out hi); double end = origAt + origZLen;
                    double at = Math.Max(lo, Math.Min(end - VTrans.Frame, Snap(t, c, false) - c.Start)); dragZoom.At = at; dragZoom.Len = end - at; break;
                }
                case Drag.ZoomEnd:
                {
                    var c = dragClip; double lo, hi; ZoomRoom(c, dragZoom, out lo, out hi);
                    double end = Math.Max(dragZoom.At + VTrans.Frame, Math.Min(hi, Snap(t, c, false) - c.Start)); dragZoom.Len = end - dragZoom.At; break;
                }
                case Drag.TransLen:
                {
                    var it = dragTransItem; var c = it.Clip; double len = it.Span ? 2 * Math.Abs(t - it.Cut) : it.Start ? t - c.Start : c.End - t;
                    VTrans.SetLen(Project, c, it.Start, Math.Max(VTrans.Frame, len)); break;
                }
                case Drag.Move:
                {
                    double ns = Math.Max(0, t - grabOffset); ns = Snap(ns, dragClip, true, dragClip.Length);
                    if (groupStarts != null)
                    {
                        double d = ns - origStart; d = Math.Max(d, -groupStarts.Values.Min());      // none goes before the start
                        foreach (var kv in groupStarts) kv.Key.Start = kv.Value + d;
                        break;
                    }
                    dragClip.Start = ns;
                    int ti = TrackAt(e.Y); if (ti >= 0 && ti != dragTrack && !Project.Tracks[ti].Lock) { Project.Tracks[dragTrack].Clips.Remove(dragClip); Project.Tracks[ti].Clips.Add(dragClip); dragTrack = ti; }
                    break;
                }
                case Drag.HoldL:
                {
                    // dragging left lengthens the still of the first frame; back right shortens it, never into the video
                    var c = dragClip; double prevEnd = Project.Tracks[dragTrack].Clips.Where(o => o != c && o.End <= origStart + 0.001).Select(o => o.End).DefaultIfEmpty(0).Max();
                    double ns = Math.Max(prevEnd, Snap(Math.Max(0, t), c, false)); double hold = Math.Max(0, origHoldS + (origStart - ns)); double d = origHoldS - hold;
                    c.HoldStart = hold; c.Start = origStart + d; c.Length = origLen - d; c.Zooms.ForEach(z => z.At = Math.Max(0, z.At)); altDragged = true;
                    break;
                }
                case Drag.HoldR:
                {
                    var c = dragClip; double nextStart = Project.Tracks[dragTrack].Clips.Where(o => o != c && o.Start >= origStart + origLen - 0.001).Select(o => o.Start).DefaultIfEmpty(double.MaxValue).Min();
                    double ne = Math.Min(nextStart, Snap(t, c, false)); double hold = Math.Max(0, origHoldE + (ne - (origStart + origLen)));
                    c.HoldEnd = hold; c.Length = origLen - origHoldE + hold; altDragged = true;
                    break;
                }
                case Drag.TrimL:
                {
                    var c = dragClip; double ns = Snap(Math.Max(0, t), c, false); double d = ns - origStart;
                    double minLen = 0.1; d = Math.Min(d, origLen - minLen);
                    if (c.Kind == VKind.Media) { d = Math.Max(d, -origIn / c.Speed); d = Math.Min(d, origLen - origHoldS - origHoldE - 0.05); }
                    double prevEnd = Project.Tracks[dragTrack].Clips.Where(o => o != c && o.End <= origStart + 0.001).Select(o => o.End).DefaultIfEmpty(0).Max(); d = Math.Max(d, prevEnd - origStart);
                    c.Start = origStart + d; c.Length = origLen - d; if (c.Kind == VKind.Media) c.In = Math.Max(0, origIn + d * c.Speed);
                    c.Zooms.ForEach(z => z.At = Math.Max(0, z.At));
                    break;
                }
                case Drag.TrimR:
                {
                    var c = dragClip; double ne = Snap(t, c, false); double len = Math.Max(0.1, ne - c.Start);
                    var m = c.Kind == VKind.Media ? MediaStore.Get(c.File) : null;
                    if (m != null && m.Duration > 0) len = Math.Min(len, c.HoldStart + c.HoldEnd + (m.Duration - c.In) / c.Speed);
                    if (c.Kind == VKind.Media) len = Math.Max(len, c.HoldStart + c.HoldEnd + 0.05);
                    double nextStart = Project.Tracks[dragTrack].Clips.Where(o => o != c && o.Start >= c.Start + origLen - 0.001).Select(o => o.Start).DefaultIfEmpty(double.MaxValue).Min(); len = Math.Min(len, nextStart - c.Start);
                    c.Length = len; break;
                }
            }
            if (e.X > Width - Dpi.S(20) && dragMode != Drag.Scroll) scrollX = Math.Min(MaxScroll + 5, scrollX + 4 / Pps * 10); else if (e.X < HeaderW + Dpi.S(10) && dragMode != Drag.Scroll && scrollX > 0) scrollX = Math.Max(0, scrollX - 4 / Pps * 10);
            if (dragMode != Drag.Playhead) Invalidate();      // moving the playhead redraws only its own strips (MoveTime)
            if (Edits(dragMode)) Fire(Live);
        }
        public event Action Live;      // a clip is being dragged: the preview follows
        protected override void OnMouseUp(MouseEventArgs e)
        {
            var mode = dragMode; dragMode = Drag.None;
            if (mode == Drag.Marquee) { marquee = Rectangle.Empty; marqueeKeep = null; if (moved) Fire(SelectionChanged); Invalidate(); return; }
            if (mode == Drag.Move && !moved && collapseOnUp) { Multi.Clear(); Fire(SelectionChanged); }
            if (mode == Drag.Move && moved && groupStarts != null)
            {
                // a moved clip that now overlaps one that stayed goes on a new track above its own (the moved ones from one track together)
                var moving = groupStarts.Keys.ToList();
                foreach (var tr0 in Project.Tracks.ToList())
                {
                    var clash = tr0.Clips.Where(c => moving.Contains(c) && tr0.Clips.Any(o => !moving.Contains(o) && o.Start < c.End - 0.001 && o.End > c.Start + 0.001)).ToList();
                    if (clash.Count == 0) continue;
                    var nt = new VTrack { Name = "Track " + (Project.Tracks.Count + 1) }; foreach (var c in clash) { tr0.Clips.Remove(c); nt.Clips.Add(c); }
                    Project.Tracks.Insert(Project.Tracks.IndexOf(tr0) + 1, nt);
                }
            }
            else if (mode == Drag.Move && moved)
            {
                // two clips cannot share a stretch of one track: an overlapping clip goes on a new track above
                var tr = Project.Tracks[dragTrack];
                if (tr.Clips.Any(o => o != dragClip && o.Start < dragClip.End - 0.001 && o.End > dragClip.Start + 0.001))
                {
                    tr.Clips.Remove(dragClip); var nt = new VTrack { Name = "Track " + (Project.Tracks.Count + 1) }; nt.Clips.Add(dragClip); Project.Tracks.Insert(dragTrack + 1, nt);
                }
            }
            if (moved && Edits(mode)) Fire(Changed);
            if ((mode == Drag.RangeNew || mode == Drag.RangeA || mode == Drag.RangeB) && SelB - SelA < 0.05) SelA = SelB = -1;
            if (mode == Drag.RangeNew || mode == Drag.RangeA || mode == Drag.RangeB) Fire(SelectionChanged);
            dragClip = null; dragZoom = null; groupStarts = null; Invalidate();
        }
        protected override void OnMouseDoubleClick(MouseEventArgs e) { if (e.Y > RulerH && e.X > HeaderW && Selected != null) DoSeek(XToTime(e.X)); }

        // the nearest edge, playhead or range end within a few pixels
        double Snap(double t, VClip self, bool both, double len = 0)
        {
            if ((ModifierKeys & Keys.Alt) != 0 || Project == null) return t;
            double best = t, bestD = Dpi.S(9) / Pps;
            var pts = new List<double> { 0, Time }; if (SelA >= 0) { pts.Add(SelA); pts.Add(SelB); }
            foreach (var c in Project.AllClips) if (c != self) { pts.Add(c.Start); pts.Add(c.End); }
            foreach (var p in pts)
            {
                if (self != null && p == Time && dragMode == Drag.Playhead) continue;
                double d = Math.Abs(p - t); if (d < bestD) { bestD = d; best = p; }
                if (both) { d = Math.Abs(p - (t + len)); if (d < bestD) { bestD = d; best = p - len; } }
            }
            return Math.Max(0, best);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (Project == null) return;
            if ((ModifierKeys & Keys.Control) != 0) ZoomBy(Math.Pow(1.2, e.Delta / 120.0), XToTime(e.X));
            else if ((ModifierKeys & Keys.Shift) != 0 || e.X < HeaderW) { int max = Math.Max(0, Project.Tracks.Count * TrackH - Area.Height); scrollY = Math.Max(0, Math.Min(max, scrollY - e.Delta / 2)); }
            else scrollX = Math.Max(0, Math.Min(MaxScroll, scrollX - e.Delta / 120.0 * Area.Width / Pps * 0.15));
            Invalidate();
        }

        // ---------------------------------------------------------------- drag and drop from the panels on the left (and files from Explorer)
        protected override void OnDragOver(DragEventArgs e)
        {
            base.OnDragOver(e); var p = PointToClient(new Point(e.X, e.Y));
            bool ok = e.Data.GetDataPresent(DataFormats.StringFormat) || e.Data.GetDataPresent(DataFormats.FileDrop);
            e.Effect = ok ? DragDropEffects.Copy : DragDropEffects.None; dropAt = ok ? Snap(XToTime(p.X), null, false) : -1;
            // a transition shows where it will go: the nearer end of the clip under the pointer, across the cut when another clip touches that end
            ghostClip = null; var str = e.Data.GetDataPresent(DataFormats.StringFormat) ? e.Data.GetData(DataFormats.StringFormat) as string : null;
            if (str != null && str.StartsWith("trans:")) { dropAt = -1; int ti = TrackAt(p.Y); if (ti >= 0) foreach (var c in Project.Tracks[ti].Clips) { var r = ClipRect(ti, c); if (r.Contains(p) && !VKind.Animates(c.Kind)) { ghostClip = c; ghostStart = p.X < r.Left + r.Width / 2; } } }
            Invalidate();
        }
        protected override void OnDragLeave(EventArgs e) { base.OnDragLeave(e); dropAt = -1; ghostClip = null; Invalidate(); }
        protected override void OnDragDrop(DragEventArgs e)
        {
            base.OnDragDrop(e); var p = PointToClient(new Point(e.X, e.Y)); dropAt = -1; ghostClip = null; Invalidate();
            int ti = TrackAt(p.Y); double t = Snap(XToTime(p.X), null, false); VClip under = null;
            if (ti >= 0) foreach (var c in Project.Tracks[ti].Clips) if (ClipRect(ti, c).Contains(p)) under = c;
            if (DropItem == null) return;
            if (e.Data.GetDataPresent(DataFormats.FileDrop)) { foreach (var f in (string[])e.Data.GetData(DataFormats.FileDrop)) DropItem("file:" + f, ti, t, under); return; }
            var s = e.Data.GetData(DataFormats.StringFormat) as string; if (s != null) DropItem(s, ti, t, under);
        }
#if DEVCHECKS      // the dev check drives drags through these
        internal void SimDown(Point p) { OnMouseDown(new MouseEventArgs(MouseButtons.Left, 1, p.X, p.Y, 0)); }
        internal void SimMove(Point p) { OnMouseMove(new MouseEventArgs(MouseButtons.Left, 0, p.X, p.Y, 0)); }
        internal void SimUp(Point p) { OnMouseUp(new MouseEventArgs(MouseButtons.Left, 1, p.X, p.Y, 0)); }
        internal Point RulerPoint(double t) { return new Point(TimeToX(t), RulerH / 2); }
        internal Point ClipPoint(VClip c) { int ti = Project.Tracks.FindIndex(tr => tr.Clips.Contains(c)); var r = ClipRect(ti, c); return new Point(r.X + r.Width / 2, r.Y + r.Height / 2); }
#endif
        public override bool PreProcessMessage(ref Message msg)
        {
            const int WM_SYSKEYUP = 0x105, VK_MENU = 0x12;
            if (msg.Msg == WM_SYSKEYUP && msg.WParam.ToInt32() == VK_MENU && altDragged) { altDragged = false; return true; }
            return base.PreProcessMessage(ref msg);
        }
        // which end of a clip a point is nearer, for dropping a transition
        public bool NearStart(VClip c, Point screen) { var p = PointToClient(screen); int ti = Project.Tracks.FindIndex(t => t.Clips.Contains(c)); if (ti < 0) return true; var r = ClipRect(ti, c); return p.X < r.Left + r.Width / 2; }
    }
}
