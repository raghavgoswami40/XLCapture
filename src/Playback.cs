// Playing the project smoothly. What the project looks like at a moment never depends on anything but that moment, so the pictures can be drawn
// AHEAD of time, in any order, on several worker threads (each with its own copies of the video's pictures: a picture object cannot be used by two
// threads at once). A presenter thread, on a 1 ms timer, shows each one the moment the sound reaches its time, dropping any that came too late, so a
// slow picture never holds up the ones after it, and the window itself (menus, buttons, the timeline) does no drawing work and stays responsive.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace SnapLite
{
    // a picture the drawing threads draw into with GDI+ (Bmp) and the window copies from with GDI (a Windows DIB section: one block of memory both can use), so
    // that showing it is a plain memory copy
    class Dib : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)] struct BITMAPINFOHEADER { public int Size, Width, Height; public short Planes, BitCount; public int Compression, SizeImage, XPels, YPels, ClrUsed, ClrImportant; }
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
        public readonly Bitmap Bmp; public readonly IntPtr H; public readonly int W, Ht;
        public Dib(int w, int h)
        {
            W = w; Ht = h; var bi = new BITMAPINFOHEADER { Size = Marshal.SizeOf(typeof(BITMAPINFOHEADER)), Width = w, Height = -h, Planes = 1, BitCount = 32 };      // top-down
            IntPtr bits; H = CreateDIBSection(IntPtr.Zero, ref bi, 0, out bits, IntPtr.Zero, 0);
            if (H == IntPtr.Zero || bits == IntPtr.Zero) throw new OutOfMemoryException("picture memory");
            Bmp = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, bits);
        }
        public void Dispose() { Bmp.Dispose(); DeleteObject(H); }
    }

    class Playback : IDisposable
    {
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr o);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
        IntPtr memDc;
        public const int Fps = 30;
        public const int MaxW = 1600;      // playing pictures are drawn no wider than this (the video's preview pictures are 1280 across): a window of 4K size then costs no more to play than a small one; the picture is stretched when shown
        [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, uint rop);
        [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr hdc, int mode);
        static bool SameShape(Dib d, RectangleF fr) { return d != null && fr.Width > 1 && fr.Height > 1 && Math.Abs(d.W / (double)d.Ht - fr.Width / fr.Height) < 0.01 * d.W / (double)d.Ht + 0.004; }
        [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
        [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);
        readonly VProject p; readonly double from; readonly int lastK, w, h; readonly Func<double> clock; const int Ahead = 10;      // pictures made ahead of the one on screen
        readonly object gate = new object();       // the queues: held only for a moment
        readonly object drawLock = new object();   // the picture on screen: held while it is copied to the window, and while it is replaced
        readonly Dictionary<int, Dib> ready = new Dictionary<int, Dib>(); readonly Stack<Dib> spare = new Stack<Dib>(); readonly List<Dib> all = new List<Dib>();
        int next, shown = -1; volatile bool stop; Dib current; Thread presenter; readonly List<Thread> workers = new List<Thread>();
        public event Action<double> Presented;      // on the presenter thread: the time of the picture just put on screen
        public event Action Ended;                  // on the presenter thread: the end of the project was reached
        public int Dropped { get; private set; }    // pictures that were ready too late to be shown (the dev check reports it)

        // snapshot: the project as it was when playing started; from: where; w x h: the size of the pictures; clock: seconds since playing began (the sound's position)
        public Playback(VProject snapshot, double from, int w, int h, Func<double> clock)
        {
            p = snapshot; this.from = from; this.w = Math.Max(2, w); this.h = Math.Max(2, h); this.clock = clock;
            lastK = Math.Max(0, (int)Math.Ceiling((p.Duration - from) * Fps));
        }
        public void Start()
        {
            // the picture memory is claimed now, before anything is shown: finding it while playing stalls the window
            lock (gate) for (int i = 0; i < Ahead + 3; i++) { var d = new Dib(w, h); all.Add(d); spare.Push(d); }
            int n = Math.Max(2, Math.Min(4, Environment.ProcessorCount / 2));
            for (int i = 0; i < n; i++) { var t = new Thread(Work) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "playback draw " + i }; workers.Add(t); t.Start(); }      // below the window and the presenter, so they always win
        }
        // wait for the first pictures, so that the first moments of the sound are not shown late
        public bool WaitReady(int ms)
        {
            var sw = Stopwatch.StartNew(); int want = Math.Min(6, lastK + 1);
            while (sw.ElapsedMilliseconds < ms) { lock (gate) { int have = 0; for (int k = 0; k < want; k++) if (ready.ContainsKey(k)) have++; if (have >= want) return true; } Thread.Sleep(2); }
            return false;
        }
        public void StartPresenting() { presenter = new Thread(Present) { IsBackground = true, Priority = ThreadPriority.AboveNormal, Name = "playback show" }; presenter.Start(); }

        void Work()
        {
            var frames = new PreviewFrames(true);
            try
            {
                while (!stop)
                {
                    int k;
                    lock (gate) { if (next > lastK) return; if (next > shown + Ahead) k = -1; else k = next++; }
                    if (k < 0) { Thread.Sleep(2); continue; }
                    Dib b = null; lock (gate) { if (spare.Count > 0) b = spare.Pop(); }
                    if (b == null) { b = new Dib(w, h); lock (gate) all.Add(b); }
                    try { VRender.Render(b.Bmp, p, Math.Min(p.Duration, from + k / (double)Fps), (c, s) => frames.Get(c, s), true, false); } catch { }
                    lock (gate) { ready[k] = b; }
                }
            }
            finally { frames.Dispose(); }
        }

        void Present()
        {
            timeBeginPeriod(1);
            try
            {
                while (!stop)
                {
                    int target = (int)Math.Floor(Math.Max(0, clock()) * Fps); bool end = target > lastK; if (end) target = lastK;
                    int pickK = -1; Dib pickBmp = null;
                    lock (gate)
                    {
                        // the newest picture that is ready and not later than now; the older ones are dropped
                        int best = -1; foreach (var k in ready.Keys) if (k <= target && k > best) best = k;
                        if (best > shown)
                        {
                            pickBmp = ready[best];
                            foreach (var k in ready.Keys.Where(k => k < best).ToList()) { spare.Push(ready[k]); ready.Remove(k); }
                            ready.Remove(best); Dropped += Math.Max(0, best - shown - 1); shown = best; pickK = best;      // the pictures between were never shown
                        }
                    }
                    if (pickBmp != null)
                    {
                        Dib old; lock (drawLock) { old = current; current = pickBmp; }      // waits only for a copy to the window that is in progress
                        if (old != null) lock (gate) spare.Push(old);
                    }
                    if (pickK >= 0) { var ev = Presented; if (ev != null) ev(Math.Min(p.Duration, from + pickK / (double)Fps)); }
                    if (end) { stop = true; var e = Ended; if (e != null) e(); return; }
                    Thread.Sleep(1);
                }
            }
            finally { timeEndPeriod(1); }
        }

        // is the picture on screen the size the canvas shows it at (so it can be copied as it is)
        public bool Fits(RectangleF fr) { lock (drawLock) return current != null && (SameShape(current, fr) || (Math.Abs(current.W - fr.Width) < 1.5 && Math.Abs(current.Ht - fr.Height) < 1.5)); }
        // draw the picture on screen now (false: none yet), where the project's frame is on the canvas
        public bool Draw(Graphics g, RectangleF fr)
        {
            lock (drawLock)
            {
                if (current == null) return false;
                if (Math.Abs(current.W - fr.Width) < 1.5 && Math.Abs(current.Ht - fr.Height) < 1.5)
                {
                    // the same size as shown: a GDI copy of the picture's memory, with no conversion and no blending
                    var hdc = g.GetHdc();
                    try { if (memDc == IntPtr.Zero) memDc = CreateCompatibleDC(hdc); var old = SelectObject(memDc, current.H); BitBlt(hdc, (int)Math.Round(fr.X), (int)Math.Round(fr.Y), current.W, current.Ht, memDc, 0, 0, 0x00CC0020); SelectObject(memDc, old); }
                    finally { g.ReleaseHdc(hdc); }
                }
                else if (SameShape(current, fr))
                {
                    // a larger window than the pictures: stretched by GDI (half-tone mode, about 10 ms for a 4K window where GDI+ takes 40 or more)
                    var hdc = g.GetHdc();
                    try { if (memDc == IntPtr.Zero) memDc = CreateCompatibleDC(hdc); var old = SelectObject(memDc, current.H); SetStretchBltMode(hdc, 4); StretchBlt(hdc, (int)Math.Round(fr.X), (int)Math.Round(fr.Y), (int)Math.Round(fr.Width), (int)Math.Round(fr.Height), memDc, 0, 0, current.W, current.Ht, 0x00CC0020); SelectObject(memDc, old); }
                    finally { g.ReleaseHdc(hdc); }
                }
                else { g.InterpolationMode = InterpolationMode.HighQualityBilinear; g.DrawImage(current.Bmp, fr); }      // the window was resized while playing: scaled until it is played again
                return true;
            }
        }

        public void Dispose()
        {
            stop = true;
            if (presenter != null) presenter.Join(1000);
            foreach (var t in workers) t.Join(1000);
            lock (drawLock) lock (gate) { foreach (var b in all) b.Dispose(); all.Clear(); ready.Clear(); spare.Clear(); current = null; if (memDc != IntPtr.Zero) { DeleteDC(memDc); memDc = IntPtr.Zero; } }
        }
    }
}
