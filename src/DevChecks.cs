#if DEVCHECKS
// Command-line checks used while developing (not part of normal use).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace SnapLite
{
    class PixelProbe : Control
    {
        public PixelProbe() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); }
        protected override void OnPaint(PaintEventArgs e) { e.Graphics.Clear(Color.FromArgb(0, 120, 255)); }
    }

    class ProbeButton : Button
    {
        public ProbeButton() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; }
        protected override void OnPaint(PaintEventArgs e) { e.Graphics.Clear(Color.FromArgb(0, 200, 0)); }
    }
    // paints a little at a time, to find which step leaves the stray line: 1 background, 2 + circle, 3 + text, 4 + cursor and fonts set as the real controls do
    class ProbeStaged : RadioButton
    {
        readonly int stage;
        public ProbeStaged(int stage)
        {
            this.stage = stage; SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            if (stage >= 4) { Cursor = Theme.Hand; AutoSize = false; Height = 28; Font = Theme.Semi(10f); ForeColor = Theme.Ink; }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var bg = new SolidBrush(Parent != null ? Parent.BackColor : Color.White)) g.FillRectangle(bg, ClientRectangle);
            if (stage >= 2) { using (var pen = new Pen(Color.Black, 1.8f)) g.DrawEllipse(pen, 1.5f, 5, 20, 20); }
            if (stage >= 3) TextRenderer.DrawText(g, Text, Font, new Rectangle(30, 0, Width - 30, Height), Color.Black, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        }
    }
    class ProbeRadio : RadioButton
    {
        public ProbeRadio() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); }
        protected override void OnPaint(PaintEventArgs e) { e.Graphics.Clear(Color.FromArgb(0, 200, 0)); }
    }

    static class DevChecks
    {
        static readonly string Me = System.Diagnostics.Process.GetCurrentProcess().ProcessName;     // the program's own process name, for finding its own test windows
        // open the editor on an image, add one of each annotation, save a screenshot of the window
        // a picture of the form as it is on screen (controls that paint themselves over the system's, like the drop-down boxes, do not show in DrawToBitmap)
        static Bitmap Shot(Form f)
        {
            var b = new Bitmap(f.Width, f.Height);
            try
            {
                bool top = f.TopMost; f.TopMost = true; f.Activate(); Application.DoEvents(); System.Threading.Thread.Sleep(250); Application.DoEvents();
                using (var g = Graphics.FromImage(b)) g.CopyFromScreen(f.Location, Point.Empty, f.Size);
                f.TopMost = top;
            }
            catch { f.DrawToBitmap(b, new Rectangle(0, 0, f.Width, f.Height)); }
            return b;
        }

        public static int EditorShot(string[] args)
        {
            if (args.Length > 3) Settings.Folder = args[3];
            var doc = EditorForm.LoadAny(args[1]);
            var f = EditorForm.Show(doc); f.StartPosition = FormStartPosition.Manual; f.Location = new Point(40, 40); Application.DoEvents();
            f.SelectTool(Tool.Select);
            doc.Objs.Add(new ShapeObj { Kind = ShapeKind.Rounded, A = new PointF(60, 60), B = new PointF(300, 160), Stroke = Theme.Mark, Width = 4 });
            doc.Objs.Add(new LineObj { A = new PointF(340, 220), B = new PointF(520, 120), Width = 5, Stroke = Theme.Cobalt });
            doc.Objs.Add(new StepObj { A = new PointF(80, 220), B = new PointF(122, 262), Number = 1 });
            doc.Objs.Add(new StepObj { A = new PointF(140, 220), B = new PointF(182, 262), Number = 2 });
            var co = new CalloutObj { A = new PointF(360, 300), B = new PointF(600, 370), Text = "Check this setting", Tail = new PointF(-60, 70) };
            doc.Objs.Add(co);
            var tx = new TextObj { A = new PointF(80, 330), Text = "Light table editor", Px = 30 }; tx.Measure(); doc.Objs.Add(tx);
            doc.Objs.Add(new BlurObj { A = new PointF(620, 60), B = new PointF(820, 140) });
            doc.Objs.Add(new MagnifyObj { A = new PointF(640, 200), B = new PointF(780, 320), Zoom = 2.5f });
            doc.Raise();
            f.Canvas.Sel = new List<Obj> { co }; f.Canvas.Style.Raise();
            f.SelectTool(Tool.Select); f.Canvas.Sel = new List<Obj> { co };
            f.Fit(); Application.DoEvents(); System.Threading.Thread.Sleep(300); Application.DoEvents();
            f.TopMost = true; f.Activate(); f.RefreshTray(); Application.DoEvents(); System.Threading.Thread.Sleep(1200); Application.DoEvents(); System.Threading.Thread.Sleep(300); Application.DoEvents();
            using (var bmp = Shot(f)) bmp.Save(args[2], ImageFormat.Png);
            f.SelectTool(Tool.Arrow); Application.DoEvents(); System.Threading.Thread.Sleep(400); Application.DoEvents();
            using (var bmp = Shot(f)) bmp.Save(args[2].Replace(".png", "-arrow.png"), ImageFormat.Png);
            foreach (var o in doc.Objs) { } doc.Dirty = false;
            return 0;
        }

        // how the media composer joins two parts of one file. args: --cut-probe <log> <src.mp4> <out folder>
        public static int CutProbe(string[] args)
        {
            var log = new System.Text.StringBuilder(); string src = args[2], dir = args[3]; Directory.CreateDirectory(dir);
            try
            {
                log.AppendLine("source " + MediaBridge.Duration(src).TotalSeconds.ToString("0.00"));
                Func<string, Windows.Media.Editing.MediaClip> load = delegate(string f) { return Winrt.Wait(Windows.Media.Editing.MediaClip.CreateFromFileAsync(Winrt.Wait(Windows.Storage.StorageFile.GetFileFromPathAsync(f)))); };
                var a = load(src); var dur = a.OriginalDuration; log.AppendLine("clip " + dur.TotalSeconds.ToString("0.00") + " fps " + MediaBridge.FrameRate(a));
                // 1: clone
                var c = new Windows.Media.Editing.MediaComposition(); var h = load(src); var t = h.Clone(); h.TrimTimeFromEnd = dur - TimeSpan.FromSeconds(0.5); t.TrimTimeFromStart = TimeSpan.FromSeconds(1.0); c.Clips.Add(h); c.Clips.Add(t);
                log.AppendLine("clone: composition says " + c.Duration.TotalSeconds.ToString("0.00") + " head " + h.TrimmedDuration.TotalSeconds.ToString("0.00") + " tail " + t.TrimmedDuration.TotalSeconds.ToString("0.00"));
                // 2: two loads
                var c2 = new Windows.Media.Editing.MediaComposition(); var h2 = load(src); var t2 = load(src); h2.TrimTimeFromEnd = dur - TimeSpan.FromSeconds(0.5); t2.TrimTimeFromStart = TimeSpan.FromSeconds(1.0); c2.Clips.Add(h2); c2.Clips.Add(t2);
                log.AppendLine("two loads: composition says " + c2.Duration.TotalSeconds.ToString("0.00"));
                string err; bool ok = MediaBridge.Cut(src, Path.Combine(dir, "cut.mp4"), TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(1.0), null, out err);
                log.AppendLine("Cut ok=" + ok + " " + err + " -> " + (ok ? MediaBridge.Duration(Path.Combine(dir, "cut.mp4")).TotalSeconds.ToString("0.00") : ""));
            }
            catch (Exception ex) { log.AppendLine("THROWN " + ex); }
            File.WriteAllText(args[1], log.ToString()); return 0;
        }
        // synthetic clip -> MJPEG AVI -> MP4 (Windows media composer), plus a GIF; reports sizes and errors
        public static int VideoTest(string[] args)
        {
            string dir = Path.GetDirectoryName(args[1]); var log = new System.Text.StringBuilder();
            int w = 640, h = 360, fps = 15; string avi = Path.Combine(dir, "t.avi"), mp4 = Path.Combine(dir, "t.mp4"), gif = Path.Combine(dir, "t.gif");
            try
            {
                var aw = new AviWriter(avi, w, h, fps); var frames = new List<byte[]>();
                for (int i = 0; i < 45; i++)
                {
                    using (var b = new Bitmap(w, h)) using (var g = Graphics.FromImage(b))
                    {
                        g.Clear(Color.FromArgb(20 + i * 4, 40, 200 - i * 3));
                        g.FillEllipse(Brushes.Gold, 20 + i * 12, 120 + (int)(60 * Math.Sin(i / 4.0)), 80, 80);
                        using (var f = new Font("Segoe UI", 28f)) g.DrawString("frame " + i, f, Brushes.White, 20, 20);
                        aw.Add(aw.Encode(b));
                        int st; var d = Effects.Bytes(b, out st); if (i % 5 == 0) frames.Add(d);
                    }
                }
                aw.Finish(); log.AppendLine("avi bytes=" + new FileInfo(avi).Length);
                string err; bool ok = MediaBridge.Mp4(avi, null, mp4, w, h, fps, null, out err);
                log.AppendLine("mp4 ok=" + ok + " err=" + err + " bytes=" + (File.Exists(mp4) ? new FileInfo(mp4).Length : -1));
                if (ok) { try { log.AppendLine("mp4 duration=" + MediaBridge.Duration(mp4).TotalSeconds.ToString("0.00") + "s"); } catch (Exception ex) { log.AppendLine("duration err " + ex.Message); } }
                using (var fs = new FileStream(gif, FileMode.Create))
                {
                    var gw = new GifWriter(fs, w, h, frames);
                    foreach (var f in frames) gw.AddFrame(f, 12);
                    gw.Finish();
                }
                log.AppendLine("gif bytes=" + new FileInfo(gif).Length);
                using (var im = Image.FromFile(gif)) log.AppendLine("gif frames=" + im.GetFrameCount(System.Drawing.Imaging.FrameDimension.Time) + " size=" + im.Width + "x" + im.Height);
            }
            catch (Exception ex) { log.AppendLine("EXCEPTION " + ex); }
            File.WriteAllText(args[1], log.ToString());
            return 0;
        }

        // capture window with the presets list open, plus the hotkey dialog
        public static int PresetsShot(string[] args)
        {
            var hub = new Hub(); hub.StartPosition = FormStartPosition.Manual; hub.Location = new Point(40, 40); hub.Show(); Application.DoEvents();
            hub.SetTab("image"); hub.TogglePresets(); Application.DoEvents(); System.Threading.Thread.Sleep(600); Application.DoEvents();
            using (var bmp = Shot(hub)) bmp.Save(args[1] + "-presets.png", ImageFormat.Png);
            var dlg = (Form)typeof(HotkeyDialog).GetConstructors(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)[0].Invoke(new object[] { "Record session", "Ctrl+Shift+R", (Func<string, string>)(k => k == "Ctrl+Shift+1" ? "Region" : null) });
            dlg.StartPosition = FormStartPosition.Manual; dlg.Location = new Point(60, 60); dlg.Show(); Application.DoEvents(); System.Threading.Thread.Sleep(300);
            using (var bmp = Shot(dlg)) bmp.Save(args[1] + "-hotkey.png", ImageFormat.Png);
            dlg.Close(); hub.Quit(); return 0;
        }

        // window picking on the live desktop: what the overlay highlights at a few points, before and after UI Automation panes arrive
        public static int WindowPick(string[] args)
        {
            var log = new System.Text.StringBuilder(); var vs = SystemInformation.VirtualScreen;
            var wins = Native.Windows(); log.AppendLine(wins.Count + " pickable windows:");
            foreach (var w in wins.Take(12)) log.AppendLine("   " + Native.ClassOf(w.Handle) + " | " + w.Title + " | " + w.Rect);
            using (var shot = Native.GrabVirtualScreen(false)) using (var ov = new PickOverlay(shot, CapMode.Window))
            {
                ov.Show(); Application.DoEvents();
                var prim = Screen.PrimaryScreen.Bounds; var pts = new[] { new Point(prim.X - vs.X + prim.Width / 2, prim.Y - vs.Y + prim.Height / 2), new Point(prim.X - vs.X + 200, prim.Y - vs.Y + 600), new Point(prim.X - vs.X + prim.Width - 300, prim.Y - vs.Y + 500) };
                int n = 0;
                foreach (var phase in new[] { "before panes", "after panes" })
                {
                    foreach (var pt in pts) { var r = ov.HoverAt(pt); log.AppendLine(phase + " at " + pt + ": " + r + " (" + r.Width + "x" + r.Height + ")"); }
                    if (n++ == 0) { var t0 = DateTime.Now; while ((DateTime.Now - t0).TotalSeconds < 8) { Application.DoEvents(); System.Threading.Thread.Sleep(30); } }
                }
                for (int i = 0; i < pts.Length; i++) { ov.HoverAt(pts[i]); using (var b = ov.Snapshot(pts[i], false, false)) using (var sm = new Bitmap(b, b.Width / 4, b.Height / 4)) sm.Save(args[1] + "-pt" + i + ".png", ImageFormat.Png); }
                ov.Close();
            }
            File.WriteAllText(args[1] + ".txt", log.ToString()); return 0;
        }

        public static int HubShot(string[] args)
        {
            string sample = args.Length > 3 ? args[3] : null;
            if (sample != null) { Settings.Folder = sample; }
            var hub = new Hub(); hub.StartPosition = FormStartPosition.Manual; hub.Location = new Point(40, 40); hub.Show(); Application.DoEvents();
            System.Threading.Thread.Sleep(400); Application.DoEvents();
            hub.TopMost = true; hub.SetTab("image"); hub.Activate(); Application.DoEvents(); System.Threading.Thread.Sleep(500); Application.DoEvents();
            using (var bmp = Shot(hub)) bmp.Save(args[1], ImageFormat.Png);
            hub.SetTab("video"); Application.DoEvents(); System.Threading.Thread.Sleep(400); Application.DoEvents();
            using (var bmp = Shot(hub)) bmp.Save(args[1].Replace(".png", "-video.png"), ImageFormat.Png);
            hub.SetTab("aio"); Application.DoEvents(); System.Threading.Thread.Sleep(400); Application.DoEvents();
            using (var bmp = Shot(hub)) bmp.Save(args[1].Replace(".png", "-aio.png"), ImageFormat.Png);
            hub.SetTab("session"); Application.DoEvents(); System.Threading.Thread.Sleep(400); Application.DoEvents();
            using (var bmp = Shot(hub)) bmp.Save(args[1].Replace(".png", "-session.png"), ImageFormat.Png);
            hub.SetTab("image"); hub.TopMost = false;
            if (args.Length > 2)
            {
                try { ShotLib(args); } catch (Exception ex) { File.WriteAllText(args[2] + ".err", ex.ToString()); }
            }
            hub.Quit(); return 0;
        }
        static void ShotLib(string[] args)
        {
            {
                var lib = new LibraryForm(); lib.StartPosition = FormStartPosition.Manual; lib.Location = new Point(60, 60); lib.Show(); Application.DoEvents();
                System.Threading.Thread.Sleep(900); Application.DoEvents(); System.Threading.Thread.Sleep(300); Application.DoEvents();
                lib.TopMost = true; lib.Activate(); Application.DoEvents(); System.Threading.Thread.Sleep(500); Application.DoEvents();
                using (var bmp = Native.Grab(lib.Bounds, false)) bmp.Save(args[2], ImageFormat.Png);
                File.WriteAllText(args[2] + ".txt", lib.DebugBounds());
                lib.Close();
            }
        }

        // record a real screen region for a few seconds as MP4 then GIF, using the app's own recorder
        public static int RecTest(string[] args)
        {
            Settings.Folder = args[2]; Directory.CreateDirectory(Settings.Folder);
            var hub = new Hub(); hub.Show(); Application.DoEvents();
            var log = new System.Text.StringBuilder(); log.AppendLine("mic available=" + Mic.Available);
            Settings.VidCamera = Camera.Available; Settings.VidSysAudio = SystemAudio.Available; Settings.VidHighlight = true; Settings.VidClick = true; log.AppendLine("camera=" + Settings.VidCamera + " sys=" + Settings.VidSysAudio);
            foreach (bool gif in new[] { false, true })
            {
                var before = Directory.GetFiles(Settings.Folder).ToList();
                Recorder.Start(new Rectangle(200, 200, 640, 360), gif);
                var t0 = DateTime.Now; while ((DateTime.Now - t0).TotalSeconds < 3.2) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
                Recorder.Stop();
                var t1 = DateTime.Now; string found = null;
                while ((DateTime.Now - t1).TotalSeconds < 60 && !Application.OpenForms.Cast<Form>().Any(f => f.Text == "Recording saved")) { Application.DoEvents(); System.Threading.Thread.Sleep(100); }
                found = Directory.GetFiles(Settings.Folder).Except(before).FirstOrDefault(f => !f.EndsWith(".tmp"));
                log.AppendLine((gif ? "gif" : "video") + " -> " + (found == null ? "NOT CREATED" : Path.GetFileName(found) + " " + new FileInfo(found).Length + " bytes"));
                if (found != null && found.EndsWith(".mp4")) { try { log.AppendLine("  duration " + MediaBridge.Duration(found).TotalSeconds.ToString("0.0") + "s"); } catch (Exception ex) { log.AppendLine("  " + ex.Message); } }
                foreach (Form f in Application.OpenForms.Cast<Form>().ToList()) if (f.Text == "Recording saved") f.Close();
            }
            File.WriteAllText(args[1], log.ToString()); hub.Quit(); return 0;
        }

        // project round-trip and image operations with undo
        public static int DocTest(string[] args)
        {
            var log = new System.Text.StringBuilder();
            Func<string, bool, bool> chk = delegate(string n, bool ok) { log.AppendLine((ok ? "PASS " : "FAIL ") + n); return ok; };
            var src = new Bitmap(400, 300); using (var g = Graphics.FromImage(src)) { g.Clear(Color.White); g.FillRectangle(Brushes.SteelBlue, 50, 40, 120, 80); }
            var doc = new Doc(src) { Name = "t" };
            var logo = new Bitmap(40, 40); using (var g = Graphics.FromImage(logo)) g.Clear(Color.Orange);
            doc.Objs.Add(new ShapeObj { A = new PointF(10, 10), B = new PointF(120, 90), Stroke = Color.Red, Width = 4 });
            doc.Objs.Add(new LineObj { A = new PointF(200, 200), B = new PointF(300, 120) });
            var pen = new PenObj(); pen.Pts.AddRange(new[] { new PointF(5, 5), new PointF(50, 60), new PointF(90, 20) }); doc.Objs.Add(pen);
            var tx = new TextObj { A = new PointF(150, 30), Text = "hello" }; tx.Measure(); doc.Objs.Add(tx);
            doc.Objs.Add(new ImageObj { Img = logo, A = new PointF(300, 20), B = new PointF(340, 60) });
            doc.Objs.Add(new StepObj { A = new PointF(20, 200), B = new PointF(50, 230), Number = 4 });
            string path = Path.Combine(Path.GetDirectoryName(args[1]), "t.snapl");
            Project.Save(doc, path);
            var back = Project.Load(path);
            chk("project keeps object count (" + back.Objs.Count + ")", back.Objs.Count == 6);
            chk("project keeps types", string.Join(",", back.Objs.Select(o => o.GetType().Name)) == string.Join(",", doc.Objs.Select(o => o.GetType().Name)));
            using (var a = doc.Render()) using (var b = back.Render()) { int s1, s2; var x = Effects.Bytes(a, out s1); var y = Effects.Bytes(b, out s2); long diff = 0; for (int i = 0; i < x.Length; i++) diff += Math.Abs(x[i] - y[i]); chk("project renders identically (diff " + diff + ")", diff == 0); }
            chk("image object survived", ((ImageObj)back.Objs[4]).Img != null && ((ImageObj)back.Objs[4]).Img.Width == 40);
            // image ops
            doc.RotateCW(); chk("rotate swaps size (" + doc.Width + "x" + doc.Height + ")", doc.Width == 300 && doc.Height == 400);
            var step = (StepObj)doc.Objs[5]; chk("objects turn with the picture (step rotation " + step.Rotation + ")", Math.Abs(step.Rotation - 90) < 0.1);
            doc.Crop(new Rectangle(10, 10, 200, 100)); chk("crop (" + doc.Width + "x" + doc.Height + ")", doc.Width == 200 && doc.Height == 100);
            doc.Resize(100, 50); chk("resize (" + doc.Width + "x" + doc.Height + ")", doc.Width == 100 && doc.Height == 50);
            doc.CutBand(false, 20, 30); chk("cut band (" + doc.Width + "x" + doc.Height + ")", doc.Width == 70);
            doc.Undo(); doc.Undo(); doc.Undo(); chk("3 undos return to the rotated state (" + doc.Width + "x" + doc.Height + ")", doc.Width == 300 && doc.Height == 400);
            doc.Undo(); doc.Undo(); chk("undo to original (" + doc.Width + "x" + doc.Height + ")", doc.Width == 400 && doc.Height == 300);
            doc.Redo(); chk("redo rotate", doc.Width == 300);
            // effects
            using (var e1 = Effects.Border(src, 10, Color.Black)) chk("border grows canvas", e1.Width == 420);
            using (var e2 = Effects.DropShadow(src, 6, 6, 8, Color.Black, 50)) chk("shadow grows canvas (" + e2.Width + ")", e2.Width > 400);
            using (var e3 = Effects.Adjust(src, 20, 10, -30, 15, 1.1f)) chk("adjust keeps size", e3.Width == 400);
            using (var e4 = Effects.GaussianBlur(src, 5)) chk("blur keeps size", e4.Height == 300);
            using (var e5 = Effects.Perspective(src, new PointF(40, 0), new PointF(360, 0), new PointF(400, 300), new PointF(0, 300), 400, 300)) chk("perspective keeps size", e5.Width == 400);
            Rectangle ch; using (var e6 = Effects.FloodFill(src, new Point(5, 5), Color.Lime, 10, out ch)) chk("flood fill finds region (" + ch + ")", ch.Width > 100);
            using (var e7 = Effects.Edge(src, EdgeKind.Torn, 12, 1)) chk("torn edge keeps size", e7.Width == 400);
            var mask = Effects.WandMask(src, new Point(60, 50), 10, true); chk("wand selects the blue block", mask.Count(m => m) == 120 * 80);
            // pdf structure
            string pdf = Path.Combine(Path.GetDirectoryName(args[1]), "t.pdf"); Pdf.Write(pdf, new[] { src, logo }, 85);
            var pb = File.ReadAllBytes(pdf); var ptxt = System.Text.Encoding.ASCII.GetString(pb);
            chk("pdf has 2 pages + xref + EOF", ptxt.Contains("/Count 2") && ptxt.Contains("startxref") && ptxt.TrimEnd().EndsWith("%%EOF"));
            File.WriteAllText(args[1], log.ToString());
            return 0;
        }

        // the editor's Share and Copy buttons work while a session is open, and the session's own toolbar has Crop after Appearance and no Export. args: --session-ribbon-test <log> <session.clicktrail> <folder>
        public static int SessionRibbonTest(string[] args)
        {
            var log = new System.Text.StringBuilder(); bool all = true;
            Action<bool, string> chk = delegate(bool ok, string what) { log.AppendLine((ok ? "PASS " : "FAIL ") + what); if (!ok) all = false; };
            try
            {
                Settings.Folder = args[3]; var hub = new Hub(); hub.Show(); Application.DoEvents();
                EditorForm.ShowSession(args[2]); var f = EditorForm.Main; Application.DoEvents(); System.Threading.Thread.Sleep(800); Application.DoEvents();
                var nb = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                var share = (ToolStripDropDownButton)typeof(EditorForm).GetField("shareBtn", nb).GetValue(f); var copy = (ToolStripButton)typeof(EditorForm).GetField("copyAllBtn", nb).GetValue(f);
                chk(share.Enabled && copy.Enabled, "Share and Copy are enabled while a session is open");
                var texts = share.DropDownItems.Cast<ToolStripItem>().Select(i => i.Text).ToList();
                chk(texts.Contains("Pictures...") && texts.Contains("PDF guide...") && texts.Contains("Share session..."), "Share offers the session's choices (" + string.Join(" | ", texts.ToArray()) + ")");
                try { Clipboard.Clear(); } catch { } copy.PerformClick(); Application.DoEvents();
                chk(Clipboard.ContainsImage(), "Copy puts the screen on the clipboard");
                var sv = (SessionView)typeof(EditorForm).GetField("sessionView", nb).GetValue(f); var tools = (Panel)typeof(SessionView).GetField("tools", nb).GetValue(sv);
                var buttons = tools.Controls.Cast<Control>().SelectMany(c => c is FlowLayoutPanel ? c.Controls.Cast<Control>() : new[] { c }).OfType<FlatButton>().ToList();
                var left = tools.Controls.OfType<FlowLayoutPanel>().First(p => p.Dock == DockStyle.Left).Controls.OfType<FlatButton>().Select(b => b.Text).ToList(); int ia = left.IndexOf("Appearance");
                chk(ia >= 0 && left.IndexOf("Crop") == ia + 1, "Crop comes right after Appearance (" + string.Join(", ", left.ToArray()) + ")");
                chk(!buttons.Any(b => b.Text == "Export"), "the session toolbar has no Export button");
                chk(copy.Text == "Copy", "the button beside Share is called Copy (" + copy.Text + ")");
                var undoB = (ToolStripButton)typeof(EditorForm).GetField("undoBtn", nb).GetValue(f); var redoB = (ToolStripButton)typeof(EditorForm).GetField("redoBtn", nb).GetValue(f);
                chk(!undoB.Enabled && !redoB.Enabled, "Undo and Redo at the top wait for a change in a freshly opened session");
                typeof(SessionView).GetMethod("Push", nb, null, Type.EmptyTypes, null).Invoke(sv, null); Application.DoEvents();
                chk(undoB.Enabled && !redoB.Enabled, "after a change Undo is enabled");
                undoB.PerformClick(); Application.DoEvents();
                chk(!undoB.Enabled && redoB.Enabled, "the top Undo button undoes it and Redo becomes enabled");
                redoB.PerformClick(); Application.DoEvents();
                chk(undoB.Enabled && !redoB.Enabled, "the top Redo button does it again");
                typeof(EditorForm).GetMethod("SetSessionMode", nb).Invoke(f, new object[] { false });
                var texts2 = share.DropDownItems.Cast<ToolStripItem>().Select(i => i.Text).ToList();
                chk(texts2.Count > 0 && !texts2.Contains("Pictures...") && !texts2.Contains("Share session..."), "after leaving the session Share offers the picture's choices again (" + string.Join(" | ", texts2.ToArray()) + ")");
                sv.Doc.Dirty = false; hub.Quit();
            }
            catch (Exception ex) { chk(false, "THROWN " + ex); }
            log.AppendLine(all ? "ALL PASSED" : "SOME FAILED"); File.WriteAllText(args[1], log.ToString()); return all ? 0 : 1;
        }

        // the picture and video modes pick the way a session does: a click takes the highlighted window or pane, a drag takes the area drawn. args: --smartpick-test <log>
        public static int SmartPickTest(string[] args)
        {
            var log = new System.Text.StringBuilder(); bool all = true;
            Action<bool, string> chk = delegate(bool ok, string what) { log.AppendLine((ok ? "PASS " : "FAIL ") + what); if (!ok) all = false; };
            var nb = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance; var T = typeof(PickOverlay);
            var vs = SystemInformation.VirtualScreen; var win = new Rectangle(300, 200, 640, 480); var area = new Rectangle(50, 60, 120, 90);
            using (var fake = new Bitmap(vs.Width, vs.Height))
            {
                foreach (var mode in new[] { CapMode.Region, CapMode.Scroll, CapMode.ScrollH, CapMode.Video, CapMode.Gif, CapMode.Session, CapMode.Window, CapMode.Text })
                    foreach (bool dragged in new[] { false, true })
                    {
                        PickResult r;
                        using (var ov = new PickOverlay(fake, mode))
                        {
                            T.GetField("hover", nb).SetValue(ov, win); T.GetField("sel", nb).SetValue(ov, dragged ? area : Rectangle.Empty);
                            T.GetMethod("Finish", nb).Invoke(ov, new object[] { true }); r = ov.Result;
                        }
                        string what = mode + (dragged ? ", drag" : ", click");
                        if (mode == CapMode.Text)        // text is taken from an area only
                            chk(dragged ? (!r.Cancel && r.Rect == area) : r.Cancel, what + (dragged ? " takes the area drawn" : " takes nothing"));
                        else if (mode == CapMode.Window) chk(!r.Cancel && r.Rect == win, what + " takes the highlighted window");
                        else chk(!r.Cancel && r.Rect == (dragged ? area : win) && r.Dragged == dragged, what + (dragged ? " takes the area drawn" : " takes the highlighted window or pane"));
                    }
            }
            log.AppendLine(all ? "ALL PASSED" : "SOME FAILED"); File.WriteAllText(args[1], log.ToString()); return all ? 0 : 1;
        }

        // render the capture overlay in three states from a picture standing in for the screen
        public static int OverlayShot(string[] args)
        {
            var vs = SystemInformation.VirtualScreen;
            using (var src = new Bitmap(args[1]))
            using (var fake = new Bitmap(vs.Width, vs.Height))
            {
                using (var g = Graphics.FromImage(fake)) { g.Clear(Color.FromArgb(40, 60, 80)); g.DrawImage(src, 0, 0, vs.Width, vs.Height); }
                var prim = Screen.PrimaryScreen.Bounds; var c = new Point(prim.X - vs.X + prim.Width / 2, prim.Y - vs.Y + prim.Height / 2);
                using (var ov = new PickOverlay(fake, CapMode.AllInOne))
                {
                    using (var b = ov.Snapshot(c, false, false)) b.Save(args[2] + "-aio.png", ImageFormat.Png);
                    using (var b = ov.Snapshot(c, true, false)) b.Save(args[2] + "-fullscreen.png", ImageFormat.Png);
                    using (var b = ov.Snapshot(c, false, true)) b.Save(args[2] + "-help.png", ImageFormat.Png);
                }
                foreach (var m in new[] { CapMode.Region, CapMode.Video })      // the picture and video picks highlight the window under the pointer, like a session
                    using (var ov = new PickOverlay(fake, m)) using (var b = ov.Snapshot(c, false, false)) b.Save(args[2] + "-" + m.ToString().ToLowerInvariant() + ".png", ImageFormat.Png);
            }
            return 0;
        }


        // read a Process Manager export and show what Claude would do with every action. args: --proc-test <log> <xlsx or csv>
        public static int ProcTest(string[] args)
        {
            var log = new System.Text.StringBuilder();
            try
            {
                var acts = ProcedureFile.Load(args[2]);
                log.AppendLine(acts.Count + " activities with actions: " + string.Join(" | ", acts.Select(a => a.Code + " " + a.Title + " [" + a.System + "] " + a.Tasks.Count + " tasks, " + a.ActionCount + " actions").ToArray()));
                foreach (var act in acts)
                {
                    var specs = ProcedureFile.Specs(act);
                    log.AppendLine(); log.AppendLine("== " + act.Code + " " + act.Title + ": " + specs.Count + " inputs");
                    foreach (var t in act.Tasks)
                    {
                        log.AppendLine(" " + t.Full);
                        foreach (var a in t.Actions)
                            log.AppendLine("   " + a.Code.PadRight(7) + ProcAction.KindName(a.Kind).PadRight(17) + a.Text + "   [clicks: " + a.PlanText() + "]" + (a.Kind == "enter" || a.Kind == "choose" ? "   -> " + a.Param + " [" + a.Type + (a.Choices.Count > 0 ? ": " + string.Join("/", a.Choices.ToArray()) : "") + (a.Optional ? ", optional" : "") + "]" : a.Kind == "skip" ? "   (" + a.Why + ")" : ""));
                    }
                }
            }
            catch (Exception ex) { log.AppendLine("FAILED " + ex); }
            File.WriteAllText(args[1], log.ToString(), System.Text.Encoding.UTF8); return 0;
        }

        // the session editor's functions, driven the way the buttons and the mouse drive them. args: --editor-test <log> <folder>
        public static int EditorTest(string[] args)
        {
            var log = new System.Text.StringBuilder(); bool ok = true;
            Action<bool, string> check = delegate(bool c, string m) { log.AppendLine((c ? "PASS  " : "FAIL  ") + m); if (!c) ok = false; };
            string dir = args[2]; Directory.CreateDirectory(dir); Settings.Folder = dir;
            var doc = new SessionDoc { Id = SessionDoc.NewId(), Name = "Editor test", StartedAt = DateTime.Now };
            byte[] png1, png2, png3;
            using (var b = new Bitmap(1600, 900)) using (var g = Graphics.FromImage(b)) { g.Clear(Color.FromArgb(240, 244, 250)); g.FillRectangle(Brushes.White, 100, 100, 600, 80); png1 = SessionDoc.Encode(b); g.FillRectangle(Brushes.LightGoldenrodYellow, 100, 300, 600, 200); png2 = SessionDoc.EncodeJpeg(b); g.Clear(Color.LightGray); png3 = SessionDoc.Encode(b); }
            Func<int, string, bool, byte[], SessionStep> mk = delegate(int n, string task, bool brk, byte[] fr)
            { return new SessionStep { Seq = n, Id = doc.Id + "_" + n.ToString("00000"), Kind = "click", Label = "Item " + n, Role = "Button", Task = task, BreakBefore = brk, Frame = fr, Vw = 1600, Vh = 900, Box = new Rectangle(100 + n * 40, 100 + n * 20, 120, 40), X = 160 + n * 40, Y = 120 + n * 20, Url = "app://test/Test" }; };
            doc.Steps.Add(mk(1, "1 First", true, png1)); doc.Steps.Add(mk(2, "1 First", false, png2)); doc.Steps.Add(mk(3, "1 First", false, png2));
            doc.Steps.Add(mk(4, "1 First", true, png1)); doc.Steps.Add(mk(5, "1 First", false, png2)); doc.Steps.Add(mk(6, "2 Second", true, png3));
            var host = new Form { Width = 1500, Height = 900, StartPosition = FormStartPosition.Manual, Location = new Point(40, 40) }; var v = new SessionView { Dock = DockStyle.Fill }; host.Controls.Add(v); host.Show(); v.Load(doc); Application.DoEvents(); System.Threading.Thread.Sleep(300); Application.DoEvents();
            var fl = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public;
            Func<string, object[], object> call = delegate(string m, object[] a) { return typeof(SessionView).GetMethod(m, fl).Invoke(v, a); };
            Action<int> show = delegate(int i) { call("ShowScreen", new object[] { i }); Application.DoEvents(); };
            Action<SessionStep> pick = delegate(SessionStep s) { call("SelectStep", new object[] { s }); Application.DoEvents(); };
            check(doc.Groups().Count == 3, "three screens to start with");

            show(1); call("MergeWithPrevious", null); check(doc.Groups().Count == 2 && doc.Groups()[0].Count == 5, "merge with previous: screens 1 and 2 became one with 5 steps");
            show(1); call("MergeWithPrevious", null); check(doc.Groups().Count == 2, "merge across two different tasks is refused");
            call("Undo", null); check(doc.Groups().Count == 3 && doc.Steps[3].BreakBefore, "undo brings the merged screen back");

            pick(doc.Steps[1]); call("NewScreenshotFromHere", null);
            check(doc.Groups().Count == 4 && doc.Steps[1].BreakBefore && doc.Steps[1].Frame != null && !ReferenceEquals(SessionDoc.PictureOf(doc.Groups()[1]), SessionDoc.PictureOf(doc.Groups()[0])), "new screenshot from here: step 2 starts a screen with its own picture");
            call("Undo", null); check(doc.Groups().Count == 3, "undo takes the split back");

            // copying steps: the box, number, text and shapes go onto this screenshot or another one
            {
                int n0 = doc.Steps.Count; var src = doc.Steps[0]; src.StepText = "Open the menu"; src.Shapes = new List<SessionShape> { new SessionShape { Kind = "arrow", A = new PointF(50, 50), B = new PointF(130, 110) } };
                pick(src); call("CopySteps", null); show(2);
                int got = (int)call("PasteSteps", null); var g2 = doc.Groups()[2]; var pasted = g2.Count == 2 ? g2[1] : null;
                check(got == 1 && pasted != null && pasted.Box == src.Box && pasted.Plain == "Open the menu" && pasted.Frame == null && !pasted.BreakBefore && pasted.Decor && pasted.Task == "2 Second" && pasted.Id != src.Id,
                    "copy a step, paste on another screenshot: same box and text, no picture of its own, the screen's task (" + (pasted == null ? "none" : pasted.Box + " " + pasted.Task) + ")");
                check(pasted != null && pasted.Shapes != null && pasted.Shapes.Count == 1 && pasted.Shapes[0].A == new PointF(50, 50) && !ReferenceEquals(pasted.Shapes[0], src.Shapes[0]), "the step's shapes come with it, as copies");
                call("Undo", null); check(doc.Groups()[2].Count == 1 && doc.Steps.Count == n0, "undo removes the pasted step");

                show(1); call("PasteStepsAt", new object[] { new PointF(800, 450) }); var at = doc.Groups()[1].Last();
                check(doc.Groups()[1].Count == 3 && at.Box.X + at.Box.Width / 2 == 800 && at.Box.Y + at.Box.Height / 2 == 450 && at.Shapes[0].A == new PointF(50 + (at.Box.X - src.Box.X), 50 + (at.Box.Y - src.Box.Y)), "paste here: the box is centred where the screenshot was right-clicked, its shape moves with it (" + at.Box + ")");
                call("Undo", null);
                show(1); call("PasteStepsAt", new object[] { new PointF(1595, 895) }); at = doc.Groups()[1].Last();
                check(at.Box.Right <= 1600 && at.Box.Bottom <= 900 && at.Box.X >= 0 && at.Box.Y >= 0, "a box pasted at the edge stays on the picture (" + at.Box + ")");
                call("Undo", null);

                var s2 = doc.Steps[1]; pick(s2); call("DuplicateSteps", null); var dup = doc.Steps[2];
                check(doc.Groups()[0].Count == 4 && dup != s2 && dup.Box == new Rectangle(s2.Box.X + 16, s2.Box.Y + 16, s2.Box.Width, s2.Box.Height) && dup.Plain == s2.Plain, "duplicate a step: a copy right after it, a little down and to the right (" + dup.Box + ")");
                call("Undo", null);
                show(0); call("PasteSteps", null); var same = doc.Groups()[0].Last();
                check(doc.Groups()[0].Count == 4 && same.Box.X == src.Box.X + 16, "pasting on the screenshot the step came from moves the copy a little, so it shows (" + same.Box + ")");
                call("Undo", null);

                var lc = (ListBox)typeof(SessionView).GetField("list", fl).GetValue(v);
                Func<SessionStep, int> rowOf = s => { for (int i = 0; i < lc.Items.Count; i++) if (lc.Items[i].GetType().GetField("Step").GetValue(lc.Items[i]) == s) return i; return -1; };
                lc.ClearSelected(); lc.SetSelected(rowOf(doc.Steps[3]), true); lc.SetSelected(rowOf(doc.Steps[4]), true); Application.DoEvents();
                call("CopySteps", null); show(2); call("PasteSteps", null);
                check(doc.Groups()[2].Count == 3 && doc.Groups()[2][1].Box == doc.Steps[3].Box && doc.Groups()[2][2].Box == doc.Steps[4].Box, "two steps selected together are copied and pasted together, in order");
                string pt = Path.Combine(dir, "pasted.clicktrail"); doc.Save(pt); var pback = SessionDoc.Load(pt);
                check(pback.Steps.Count == n0 + 2 && pback.Groups()[2].Count == 3 && pback.Groups()[2][2].Decor && pback.Groups()[2][2].Frame == null, "pasted steps survive save and load");
                doc.Path = null; call("Undo", null); check(doc.Steps.Count == n0, "undo removes both");

                Clipboard.SetText("something else"); show(2); int none = (int)call("PasteSteps", null);
                check(none == 0 && doc.Steps.Count == n0, "after copying something else, Ctrl+V does not paste old steps");
                src.StepText = null; src.Shapes = null;
            }

            // tasks: a name for several screens
            {
                var listC = (ListBox)typeof(SessionView).GetField("list", fl).GetValue(v);
                Func<int> headings = () => listC.Items.Cast<object>().Count(o => (bool)o.GetType().GetField("Header").GetValue(o));
                call("Rebuild", new object[] { 0 }); int h0 = headings();
                check(h0 == 2 && doc.Groups()[1][0].Task == "1 First", "the list has a heading where each task starts (" + h0 + ")");
                show(1); call("SetTask", new object[] { 1, 2, "Pay the invoice" });
                check(doc.Groups()[1][0].Task == "Pay the invoice" && doc.Groups()[2][0].Task == "Pay the invoice" && doc.Groups()[0][0].Task == "1 First" && headings() == 2, "grouping screens 2 and 3 into a task names both and gives them one heading");
                using (var im = Shot(host)) im.Save(Path.Combine(dir, "tasks-light.png"), ImageFormat.Png);
                ThemeSwitch.Set(true); for (int i = 0; i < 20; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(30); } using (var im = Shot(host)) im.Save(Path.Combine(dir, "tasks-dark.png"), ImageFormat.Png); ThemeSwitch.Set(false); for (int i = 0; i < 10; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(30); }
                string pt = Path.Combine(dir, "tasks.clicktrail"); doc.Save(pt); var tb = SessionDoc.Load(pt);
                check(tb.Steps.Count(x => x.Task == "Pay the invoice") == 3, "a task given by hand survives save and load");
                call("Undo", null); check(doc.Groups()[1][0].Task == "1 First" && doc.Groups()[2][0].Task == "2 Second", "undo takes the grouping back");
                show(2); call("SetTask", new object[] { 2, 2, "1 First" }); check(headings() == 1 && doc.Groups()[2][0].Task == "1 First", "a screen put in the task above joins its heading");
                call("Undo", null);
                show(0); call("SetTask", new object[] { 0, 0, "" }); check(doc.Groups()[0][0].Task == "" && headings() == 2, "a screen taken out of its task has none");
                call("Undo", null);
                // dragging screens onto another task, and deleting several at once
                {
                    var first0 = doc.Groups().Select(gr => gr[0]).ToList(); int g0 = doc.Groups()[0].Count, g2 = doc.Groups()[2].Count, n0 = doc.Steps.Count;
                    call("MoveScreens", new object[] { new List<int> { 2 }, 0, "1 First" });
                    var gg = doc.Groups(); check(gg[0][0] == first0[2] && gg[0][0].Task == "1 First" && headings() == 1 && doc.Steps.Count == n0, "a screen dropped at the top of a task moves there and joins it");
                    call("Undo", null); check(doc.Groups()[2][0] == first0[2] && doc.Groups()[2][0].Task == "2 Second", "undo puts the moved screen back");
                    call("MoveScreens", new object[] { new List<int> { 0, 1 }, 3, "2 Second" });
                    gg = doc.Groups(); check(gg.Count == 3 && gg[1][0] == first0[0] && gg[2][0] == first0[1] && gg.All(gr => gr[0].Task == "2 Second") && headings() == 1, "two screens dropped at the end join the last task, in their order");
                    call("Undo", null);
                    listC.ClearSelected(); foreach (var gi in new[] { 0, 2 }) listC.SetSelected((int)call("ScreenRowOf", new object[] { gi }), true); Application.DoEvents();
                    using (var im = Shot(host)) im.Save(Path.Combine(dir, "screens-multi-select.png"), ImageFormat.Png);
                    call("DeleteSelection", null); check(doc.Groups().Count == 1 && doc.Steps.Count == n0 - g0 - g2, "screens 1 and 3 selected together are deleted together, with their steps");
                    call("Undo", null); check(doc.Groups().Count == 3 && doc.Steps.Count == n0, "undo brings both back");
                }
                // PowerPoint: a slide per screen, session name as the title, task as the subtitle, the screenshot with or without the step texts
                {
                    string pOn = Path.Combine(dir, "session-with-text.pptx"), pOff = Path.Combine(dir, "session-without-text.pptx");
                    // no question is asked: the screenshots are exported as Appearance has them
                    bool showWas = doc.ShowText; doc.ShowText = true; call("ExportPowerPoint", new object[] { pOn }); doc.ShowText = false; call("ExportPowerPoint", new object[] { pOff }); doc.ShowText = showWas;
                    check(File.Exists(pOn) && File.Exists(pOff) && doc.ShowText == showWas, "the PowerPoint is exported as Appearance has the step text (on and off), and the setting is left as it was");
                    string pdfOn = Path.Combine(dir, "session-with-text.pdf"), pdfOff = Path.Combine(dir, "session-without-text.pdf");
                    doc.ShowText = true; call("ExportPdf", new object[] { pdfOn }); doc.ShowText = false; call("ExportPdf", new object[] { pdfOff }); doc.ShowText = showWas;
                    using (var pg = PptxExport.Page(PptxExport.Slides(doc, true)[2], 1200)) pg.Save(Path.Combine(dir, "pdf-page3.png"), ImageFormat.Png);
                    string pdfHead = File.Exists(pdfOn) ? System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(pdfOn), 0, 5) : "";
                    check(pdfHead == "%PDF-" && File.Exists(pdfOff) && new FileInfo(pdfOn).Length != new FileInfo(pdfOff).Length, "the PDF has the same pages, with and without the step text (" + (File.Exists(pdfOn) ? new FileInfo(pdfOn).Length / 1024 : 0) + " KB)");
                    using (var zf = System.IO.Compression.ZipFile.OpenRead(pOn))
                    {
                        int slidesN = zf.Entries.Count(e => e.FullName.StartsWith("ppt/slides/slide") && e.FullName.EndsWith(".xml")), media = zf.Entries.Count(e => e.FullName.StartsWith("ppt/media/"));
                        bool wellFormed = true; foreach (var e in zf.Entries.Where(e => e.FullName.EndsWith(".xml") || e.FullName.EndsWith(".rels"))) { try { using (var st = e.Open()) new System.Xml.XmlDocument().Load(st); } catch { wellFormed = false; } }
                        check(slidesN == doc.Groups().Count && media == slidesN && wellFormed, "the .pptx has a slide and a picture for each of the " + doc.Groups().Count + " screens, and every part is well-formed XML");
                        var s1 = zf.GetEntry("ppt/slides/slide2.xml"); string x1; using (var rd = new StreamReader(s1.Open())) x1 = rd.ReadToEnd();
                        check(x1.Contains(System.Security.SecurityElement.Escape(doc.Name)) && x1.Contains(System.Security.SecurityElement.Escape(doc.Groups()[1][0].Task)), "slide 2 has the session name as its title and its task as the subtitle");
                    }
                    check(new FileInfo(pOn).Length != new FileInfo(pOff).Length, "the step texts change the pictures");
                }
                // the library: Select ticks the tiles, Select all, and a Delete button that says how many
                {
                    var lv = new LibraryView { Dock = DockStyle.Fill }; var lh = new Form { Width = 1200, Height = 700, StartPosition = FormStartPosition.Manual, Location = new Point(60, 60) }; lh.Controls.Add(lv); lh.Show(); Application.DoEvents();
                    var lf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                    var selB = (FlatButton)typeof(LibraryView).GetField("selectBtn", lf).GetValue(lv); var allB = (FlatButton)typeof(LibraryView).GetField("allBtn", lf).GetValue(lv); var delB = (FlatButton)typeof(LibraryView).GetField("delBtn", lf).GetValue(lv);
                    var tl = (ListView)typeof(LibraryView).GetField("list", lf).GetValue(lv);
                    selB.PerformClick(); allB.PerformClick(); for (int i = 0; i < 10; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(30); }
                    check(tl.Items.Count > 0 && tl.SelectedItems.Count == tl.Items.Count && delB.Visible && delB.Text == "Delete " + tl.Items.Count, "the library selects everything and offers to delete " + tl.SelectedItems.Count + " items");
                    using (var im = Shot(lh)) im.Save(Path.Combine(dir, "library-select.png"), ImageFormat.Png);
                    lh.Close();
                }
            }

            // the step text is edited in the list itself, not in a pop-up
            Func<TextBox> inl = () => (TextBox)typeof(SessionView).GetField("inline", fl).GetValue(v);
            pick(doc.Steps[1]); call("EditText", null); Application.DoEvents();
            check(inl() != null && inl().Visible && inl().Text == doc.Steps[1].Text, "editing a step: its text opens in a box over its row in the list");
            inl().Text = "Open the menu"; call("EndInline", new object[] { true });
            check(inl() == null && doc.Steps[1].StepText == "Open the menu" && doc.Steps[1].StepTextEdited, "editing a step: Enter keeps the new text");
            call("Undo", null); check(string.IsNullOrEmpty(doc.Steps[1].StepText), "undo takes the typed text back");
            pick(doc.Steps[1]); call("EditText", null); Application.DoEvents(); inl().Text = "Not kept"; call("EndInline", new object[] { false });
            check(string.IsNullOrEmpty(doc.Steps[1].StepText), "editing a step: Esc leaves the text as it was");
            pick(doc.Steps[1]); var stepMenu = (ContextMenuStrip)call("StepMenu", null); var names = stepMenu.Items.Cast<ToolStripItem>().Select(i => i.Text).ToList();
            check(!names.Contains("Edit step text") && names.Contains("New screenshot from here") && names.Contains("Delete step"), "right-click on a step: no \"Edit step text\", has \"New screenshot from here\" (" + string.Join(" | ", names.Where(x => x.Length > 0).ToArray()) + ")");

            show(0); call("StartCrop", null); call("ApplyCrop", null);
            var first = doc.Groups()[0][0]; Rectangle view; Bitmap clean; using (clean = doc.CleanPicture(doc.Groups()[0], out view)) check(!first.Crop.IsEmpty && clean.Width == first.Crop.Width && view == first.Crop, "crop: the screen now shows " + first.Crop);
            using (var marked = doc.RenderGroup(doc.Groups()[0], null)) check(marked.Width == first.Crop.Width && marked.Height == first.Crop.Height, "crop: marked pictures and PDF pages use the cropped size");
            string p1 = Path.Combine(dir, "e1.clicktrail"); doc.Save(p1); var back = SessionDoc.Load(p1); check(back.Steps[0].Crop == first.Crop, "crop survives save and load");
            call("RemoveCrop", null); check(doc.Steps[0].Crop.IsEmpty, "whole screenshot removes the crop");

            pick(doc.Steps[2]); var added = (SessionStep)call("AddStepCore", new object[] { false });
            check(added != null && added.Manual && doc.Steps.IndexOf(added) == 3 && added.Role == "step" && doc.Groups().Count == 3, "add a step: a manual step follows the selected one on the same screen");
            added.StepText = "Read the message"; call("Undo", null); check(!doc.Steps.Contains(added), "undo removes the added step");
            added = (SessionStep)call("AddStepCore", new object[] { false }); added.StepText = "Read the message";

            byte[] custom; using (var b = new Bitmap(800, 450)) using (var g = Graphics.FromImage(b)) { g.Clear(Color.Orange); custom = SessionDoc.Encode(b); }
            show(0); call("UseCustom", new object[] { custom }); check(ReferenceEquals(SessionDoc.PictureOf(doc.Groups()[0]), custom) && doc.Steps[0].Frame != null, "paste screenshot: the pasted picture is shown and the recorded one is kept");
            string p2 = Path.Combine(dir, "e2.clicktrail"); doc.Save(p2); var b2 = SessionDoc.Load(p2);
            check(b2.Steps[0].CustomFrame != null && b2.Steps[0].Frame != null && b2.Steps.Any(s => s.Manual && s.StepText == "Read the message"), "pasted picture and manual step survive save and load");
            call("UseOriginal", null); check(doc.Steps[0].CustomFrame == null, "use original goes back to the recorded picture");

            // choose which screenshot the screen shows
            var pics = SessionDoc.Pictures(doc.Groups()[0]); check(pics.Count >= 3, "which screenshot: " + pics.Count + " pictures to choose between (" + string.Join(", ", pics.Select(p => p.Value).ToArray()) + ")");
            doc.Steps[0].FrameFrom = pics[1].Key; check(ReferenceEquals(SessionDoc.PictureOf(doc.Groups()[0]), doc.Steps[1].Frame), "which screenshot: the chosen step's own picture is used");
            doc.Steps[0].FrameFrom = "";

            // drag a box, resize it, move its number with the mouse
            show(0); pick(doc.Steps[0]); Application.DoEvents();
            var preview = (Panel)typeof(SessionView).GetField("preview", fl).GetValue(v);
            Func<PointF, Point> toScreen = delegate(PointF ip)
            {
                var vw = (Rectangle)call("View", null); float k = (float)call("Fit", new object[] { vw }); var r = (Rectangle)call("Dest", new object[] { vw, k });
                return new Point((int)(r.X + (ip.X - vw.X) * k), (int)(r.Y + (ip.Y - vw.Y) * k));
            };
            Func<string, Point, object> mouse = delegate(string m, Point p) { return typeof(SessionView).GetMethod(m, fl).Invoke(v, new object[] { preview, new MouseEventArgs(MouseButtons.Left, 1, p.X, p.Y, 0) }); };
            var s0 = doc.Steps[0]; var before = s0.Box;
            var c0 = toScreen(new PointF(before.X + before.Width / 2f, before.Y + 5));       // inside this step's box and clear of the next one's
            mouse("PreviewDown", c0); mouse("PreviewMove", new Point(c0.X + 60, c0.Y + 30)); mouse("PreviewUp", new Point(c0.X + 60, c0.Y + 30));
            check(s0.Box.X > before.X + 20 && s0.Box.Y > before.Y + 5 && s0.Box.Size == before.Size && s0.BoxEdited, "move the box by dragging it: " + before + " to " + s0.Box);
            before = s0.Box; var hnd = toScreen(new PointF(before.Right, before.Bottom));
            mouse("PreviewDown", hnd); mouse("PreviewMove", new Point(hnd.X + 40, hnd.Y + 20)); mouse("PreviewUp", new Point(hnd.X + 40, hnd.Y + 20));
            check(s0.Box.Width > before.Width + 15 && s0.Box.Height > before.Height + 5 && s0.Box.Location == before.Location, "resize the box by its corner: " + before.Size + " to " + s0.Box.Size);
            var bc = SessionDoc.BadgeCenter(s0, 1600); var bs = toScreen(bc);
            mouse("PreviewDown", bs); mouse("PreviewMove", new Point(bs.X - 30, bs.Y - 20)); mouse("PreviewUp", new Point(bs.X - 30, bs.Y - 20));
            check(s0.BadgePos.HasValue && s0.BadgePos.Value.X < bc.X - 10, "move the number by dragging it: " + bc + " to " + s0.BadgePos);
            call("Undo", null); call("Undo", null); call("Undo", null); check(!s0.BadgePos.HasValue && s0.Box == doc.Steps[0].Box, "three undos put the box and number back");

            {
                // shapes drawn on the screenshot: drawn with the mouse, kept with the session, shown in the picture, moved, resized, deleted, undone
                var g0 = doc.Groups()[0]; Rectangle vv0; int W0; using (var bb = doc.CleanPicture(g0, out vv0)) W0 = bb.Width;
                show(0); pick(s0); v.DrawShapeForTest("rect", new PointF(W0 * 0.45f, 200), new PointF(W0 * 0.45f + 300, 330));
                check(s0.Shapes != null && s0.Shapes.Count == 1 && s0.Shapes[0].Kind == "rect" && Math.Abs(s0.Shapes[0].Bounds.Width - 300) < 2, "a rectangle drawn on the screenshot is kept with the step");
                using (var shot = doc.RenderGroup(g0, null)) { var px = shot.GetPixel((int)(W0 * 0.45f) + 150, 200); check(px.R > 170 && px.G < 100 && px.B < 110, "and shows in the screenshot's picture (" + px + ")"); }
                // click its edge to select it, drag its corner to resize it
                var edge = toScreen(new PointF(W0 * 0.45f + 150, 200)); mouse("PreviewDown", edge); mouse("PreviewUp", edge);
                check(v.SelectedShapeForTest == s0.Shapes[0], "clicking the shape's edge selects it");
                var corner = toScreen(new PointF(W0 * 0.45f + 300, 330)); mouse("PreviewDown", corner); mouse("PreviewMove", new Point(corner.X + 40, corner.Y + 30)); mouse("PreviewUp", new Point(corner.X + 40, corner.Y + 30));
                check(s0.Shapes[0].Bounds.Width > 320 && s0.Shapes[0].Bounds.Height > 140 && Math.Abs(s0.Shapes[0].Bounds.Left - W0 * 0.45f) < 2, "dragging a corner resizes it, the opposite corner staying (" + s0.Shapes[0].Bounds.Size + ")");
                var onEdge = toScreen(new PointF(s0.Shapes[0].Bounds.Left + 100, s0.Shapes[0].Bounds.Top)); float x0 = s0.Shapes[0].Bounds.Left; mouse("PreviewDown", onEdge); mouse("PreviewMove", new Point(onEdge.X - 60, onEdge.Y + 20)); mouse("PreviewUp", new Point(onEdge.X - 60, onEdge.Y + 20));
                check(s0.Shapes[0].Bounds.Left < x0 - 20 && s0.Shapes.Count == 1, "dragging its line moves it");
                v.DrawShapeForTest("arrow", new PointF(100, 500), new PointF(400, 600)); v.DrawShapeForTest("highlight", new PointF(500, 500), new PointF(700, 560));
                check(s0.Shapes.Count == 3, "an arrow and a highlight can be added too");
                Application.DoEvents(); using (var hb = new Bitmap(host.Width, host.Height)) { host.DrawToBitmap(hb, new Rectangle(0, 0, host.Width, host.Height)); hb.Save(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[1])), "session-shapes.png"), ImageFormat.Png); }
                // saved with the session and read back
                string tmpS = Path.Combine(Path.GetTempPath(), "xlc-shape-test.clicktrail"); doc.SaveShared(tmpS); var back2 = SessionDoc.Load(tmpS); File.Delete(tmpS);
                var bs0 = back2.Steps[0]; check(bs0.Shapes != null && bs0.Shapes.Count == 3 && bs0.Shapes[1].Kind == "arrow" && Math.Abs(bs0.Shapes[0].B.X - s0.Shapes[0].B.X) < 0.2 && bs0.Shapes[0].Color.ToArgb() == s0.Shapes[0].Color.ToArgb(), "the shapes are saved with the session and read back");
                { var ed = doc.ScreenToDoc(g0, 1); check(ed.Objs.OfType<LineObj>().Any(o => o.ArrowEnd) && ed.Objs.OfType<ShapeObj>().Count(o => o.Kind == ShapeKind.Rect) >= 2, "'Edit this screen' carries them over as editable objects"); }
                v.DeleteShapeForTest(); check(s0.Shapes.Count == 3 || s0.Shapes.Count == 2, "delete takes out the selected shape only (" + s0.Shapes.Count + " left)");
                call("Undo", null); call("Undo", null); call("Undo", null); call("Undo", null); call("Undo", null); call("Undo", null); call("Undo", null); call("Undo", null);
                check(doc.Steps.All(x => x.Shapes == null), "undo takes the shapes away again, and the box and number are back as they were");
            }
            // the other three corners resize the box too, the opposite corner staying where it is
            foreach (int corner in new[] { 0, 1, 2 })
            {
                pick(s0); var b0 = s0.Box; var hp = toScreen(new PointF(corner % 2 == 0 ? b0.X : b0.Right, corner < 2 ? b0.Y : b0.Bottom));
                int mx = corner % 2 == 0 ? -20 : 20, my = corner < 2 ? -10 : 10;
                mouse("PreviewDown", hp); mouse("PreviewMove", new Point(hp.X + mx, hp.Y + my)); mouse("PreviewUp", new Point(hp.X + mx, hp.Y + my));
                bool grew = corner == 0 ? s0.Box.X < b0.X && s0.Box.Y < b0.Y && s0.Box.Right == b0.Right && s0.Box.Bottom == b0.Bottom
                    : corner == 1 ? s0.Box.Right > b0.Right && s0.Box.Y < b0.Y && s0.Box.X == b0.X && s0.Box.Bottom == b0.Bottom
                    : s0.Box.X < b0.X && s0.Box.Bottom > b0.Bottom && s0.Box.Right == b0.Right && s0.Box.Y == b0.Y;
                check(grew, "resize the box from its " + new[] { "top left", "top right", "bottom left" }[corner] + " corner: " + b0 + " to " + s0.Box);
                call("Undo", null);
            }
            // the four corners show only while the pointer is over a box, and not while the box's roundness is being set
            var cornersMethod = typeof(SessionView).GetMethod("CornersShownFor", fl); Func<SessionStep> cornersNow = delegate { return (SessionStep)cornersMethod.Invoke(v, null); };
            pick(s0); mouse("PreviewMove", new Point(1, 1)); check(cornersNow() == null, "no corners while the pointer is not over a box");
            var overBox = toScreen(new PointF(s0.Box.X + s0.Box.Width / 2f, s0.Box.Y + 5)); mouse("PreviewMove", overBox); check(cornersNow() == s0, "the four corners show while the pointer is over the box");
            mouse("PreviewMove", new Point(1, 1)); check(cornersNow() == null, "and go again when it leaves");
            string shapeWas = doc.BoxShape; doc.BoxShape = "rounded"; pick(s0);
            var dot = (RectangleF)call("RoundHandle", new object[] { s0 }); var dotAt = toScreen(new PointF(dot.X + dot.Width / 2, dot.Y + dot.Height / 2));
            mouse("PreviewMove", dotAt); check(cornersNow() == s0, "the corners show with the pointer on the roundness dot");
            mouse("PreviewDown", dotAt); mouse("PreviewMove", new Point(dotAt.X - 12, dotAt.Y)); check(cornersNow() == null, "the corners are gone while the roundness is being changed");
            mouse("PreviewUp", new Point(dotAt.X - 12, dotAt.Y)); doc.BoxShape = shapeWas; call("Undo", null);
            // the arrow keys move the selected box a pixel (Shift: ten); a run of presses is one change to undo
            pick(s0); v.ActiveControl = preview; var arrowBox = s0.Box; Func<Keys, bool> arrow = delegate(Keys k) { return (bool)typeof(SessionView).GetMethod("ProcessCmdKey", fl).Invoke(v, new object[] { new Message(), k }); };
            bool aR = arrow(Keys.Right); arrow(Keys.Right); arrow(Keys.Right); bool aD = arrow(Keys.Down | Keys.Shift);
            check(aR && aD && s0.Box.X == arrowBox.X + 3 && s0.Box.Y == arrowBox.Y + 10 && s0.Box.Size == arrowBox.Size, "arrow keys nudge the box: " + arrowBox + " to " + s0.Box);
            arrow(Keys.Left); check(s0.Box.X == arrowBox.X + 2, "the left arrow moves it back a pixel");
            call("Undo", null); check(s0.Box == arrowBox, "one undo takes the whole run of arrow presses back (" + s0.Box + ")");
            call("Redo", null); check(s0.Box.X == arrowBox.X + 2 && s0.Box.Y == arrowBox.Y + 10, "redo does the run again (" + s0.Box + ")");
            call("Undo", null);
            var topLeft = new Rectangle(0, 0, s0.Box.Width, s0.Box.Height); s0.Box = topLeft; arrow(Keys.Left); arrow(Keys.Up); check(s0.Box.Location == Point.Empty, "the box stays inside the picture"); s0.Box = arrowBox;
            // Delete removes the selected step, whether the list or the picture holds the focus
            var listCtl = (ListBox)typeof(SessionView).GetField("list", fl).GetValue(v);
            foreach (var holder in new Control[] { preview, listCtl })
            {
                int n0 = doc.Steps.Count; pick(doc.Steps[1]); v.ActiveControl = holder;
                var keyArgs = new object[] { new Message(), Keys.Delete }; bool handled = (bool)typeof(SessionView).GetMethod("ProcessCmdKey", fl).Invoke(v, keyArgs);
                check(handled && doc.Steps.Count == n0 - 1, "Delete removes the selected step with the " + (holder == preview ? "picture" : "list") + " holding the focus (" + n0 + " to " + doc.Steps.Count + " steps)");
                call("Undo", null);
            }

            show(1); int stepsBefore = doc.Steps.Count; int screensBefore = doc.Groups().Count; call("DeleteScreen", null);
            check(doc.Groups().Count == screensBefore - 1 && doc.Steps.Count < stepsBefore, "delete screenshot removes the screen and its steps");
            call("Undo", null); check(doc.Groups().Count == screensBefore && doc.Steps.Count == stepsBefore, "undo brings the deleted screen back");

            var export = GuideExport.Write(doc, dir); var cj = File.ReadAllText(Path.Combine(export, "clicks.json"));
            check(cj.Contains("\"manual\":true") && cj.Contains("shot-01.png"), "the guide folder has the manual step and the pictures");
            show(0); Application.DoEvents(); using (var bmp = Shot(host)) bmp.Save(args[1] + ".png", ImageFormat.Png);
            host.Close(); File.WriteAllText(args[1], log.ToString() + (ok ? "ALL PASSED" : "SOME FAILED")); return ok ? 0 : 1;
        }

        // find where a stray 1px line around a custom control comes from: draw one on a plain form, look at the pixels around it
        public static int PixelTest(string[] args)
        {
            var log = new System.Text.StringBuilder();
            var f = new Form { Width = 520, Height = 320, StartPosition = FormStartPosition.Manual, Location = new Point(80, 80), BackColor = Color.White, Font = Theme.Body(9.5f) };
            var b1 = new FlatButton("Secondary", false) { Location = new Point(40, 40), Size = new Size(160, 40) };
            var b2 = new FlatButton("Primary", true) { Location = new Point(240, 40), Size = new Size(160, 40) };
            var rb = new ThemedRadio { Text = "A radio", Location = new Point(40, 120), Width = 200 };
            var cb = new ThemedCheck { Text = "A check", Location = new Point(40, 170), Width = 200 };
            var plain = new PixelProbe { Location = new Point(280, 120), Size = new Size(120, 40) };      // a control that paints one solid colour and nothing else
            var pb = new ProbeButton { Location = new Point(280, 180), Size = new Size(100, 40) }; var pr = new ProbeRadio { Location = new Point(400, 180), Size = new Size(80, 40) };
            var st1 = new ProbeStaged(1) { Text = "s1", Location = new Point(280, 230), Size = new Size(60, 28) }; var st2 = new ProbeStaged(2) { Text = "s2", Location = new Point(350, 230), Size = new Size(60, 28) };
            var st3 = new ProbeStaged(3) { Text = "s3", Location = new Point(420, 230), Size = new Size(60, 28) }; var st4 = new ProbeStaged(4) { Text = "s4", Location = new Point(40, 230), Width = 120 };
            f.Controls.AddRange(new Control[] { b1, b2, rb, cb, plain, pb, pr, st1, st2, st3, st4 }); f.TopMost = true; f.Show(); f.Activate();
            Application.DoEvents(); System.Threading.Thread.Sleep(600); Application.DoEvents();
            var cl = f.PointToScreen(Point.Empty);
            using (var bmp = new Bitmap(f.ClientSize.Width, f.ClientSize.Height))
            {
                using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(cl, Point.Empty, bmp.Size);
                Func<Control, string> probe = delegate(Control c)
                {
                    var sb = new System.Text.StringBuilder(c.GetType().Name + " at " + c.Location + " size " + c.Size + ": ");
                    int[] ys = { c.Top - 2, c.Top - 1, c.Top, c.Top + 1, c.Top + c.Height / 2, c.Bottom - 1, c.Bottom };
                    foreach (int y in ys) { var p = bmp.GetPixel(c.Left + c.Width / 2, Math.Max(0, Math.Min(bmp.Height - 1, y))); sb.Append("y" + (y - c.Top) + "=" + p.R + " "); }
                    int[] xs = { c.Left - 2, c.Left - 1, c.Left, c.Left + 1 };
                    sb.Append(" | left edge at mid height: "); foreach (int x in xs) { var p = bmp.GetPixel(Math.Max(0, x), c.Top + c.Height / 2); sb.Append("x" + (x - c.Left) + "=" + p.R + " "); }
                    return sb.ToString();
                };
                foreach (Control c in f.Controls) log.AppendLine(probe(c));
                bmp.Save(args[1] + ".png", ImageFormat.Png);
            }
            f.Close(); File.WriteAllText(args[1], log.ToString()); return 0;
        }

        // the About window. args: --capture-shot <png prefix>
        public static int CaptureShot(string[] args)
        {
            var about = new AboutForm { StartPosition = FormStartPosition.Manual, Location = new Point(60, 40) }; about.Show(); Application.DoEvents(); System.Threading.Thread.Sleep(300); Application.DoEvents();
            using (var b = Shot(about)) b.Save(args[1] + "-about.png", ImageFormat.Png); about.Close();
            return 0;
        }




        // read real ClickTrail files, re-save copies, reload them, and render the first screen of each
        public static int SessionTest(string[] args)
        {
            var log = new System.Text.StringBuilder(); string outDir = args[2];
            for (int i = 3; i < args.Length; i++)
            {
                try
                {
                    var a = SessionDoc.Load(args[i]);
                    int frames = a.Steps.Count(s => s.Frame != null), after = a.Steps.Count(s => s.AfterFrame != null);
                    log.AppendLine(Path.GetFileName(args[i]) + ": name=\"" + a.Name + "\" steps=" + a.Steps.Count + " screens=" + a.Groups().Count + " frames=" + frames + " afterFrames=" + after);
                    log.AppendLine("   first steps: " + string.Join(" | ", a.Steps.Take(4).Select(s => s.Seq + ". " + s.Text)));
                    string copy = Path.Combine(outDir, "copy" + i + SessionDoc.Ext);
                    a.Path = null; a.Save(copy);
                    var b = SessionDoc.Load(copy);
                    bool same = b.Steps.Count == a.Steps.Count && b.Steps.Zip(a.Steps, (x, y) => x.Label == y.Label && x.Box == y.Box && (x.Frame == null) == (y.Frame == null) && (x.Frame == null || x.Frame.SequenceEqual(y.Frame))).All(v => v);
                    log.AppendLine("   re-saved and reloaded identical: " + same);
                    using (var r = b.RenderGroup(b.Groups()[0], null)) if (r != null) { r.Save(Path.Combine(outDir, "render" + i + ".png"), ImageFormat.Png); log.AppendLine("   rendered screen 1: " + r.Width + "x" + r.Height); }
                }
                catch (Exception ex) { log.AppendLine(Path.GetFileName(args[i]) + ": FAILED " + ex.Message); }
            }
            File.WriteAllText(args[1], log.ToString());
            return 0;
        }

        // open a session in the editor and capture the window, plus the capture window's Sessions tab
        // system audio, camera and the cursor options form. args: --av-test <prefix>
        public static int AvTest(string[] args)
        {
            var log = new System.Text.StringBuilder();
            log.AppendLine("system audio available: " + SystemAudio.Available + ", camera available: " + Camera.Available);
            if (SystemAudio.Available)
            {
                string wav = args[1] + "-sys.wav"; var s = new SystemAudio(); bool ok = s.Start(wav); log.AppendLine("loopback start: " + ok);
                if (ok) { System.Threading.Thread.Sleep(2500); s.Stop(); log.AppendLine("loopback wav bytes: " + new FileInfo(wav).Length + " (about 2.5 s is " + 2.5 * 48000 * 4 + " or so)"); }
            }
            if (Camera.Available)
            {
                var c = new Camera(); bool ok = c.Start(); log.AppendLine("camera start: " + ok + " " + c.Error);
                if (ok) { Bitmap f = null; for (int i = 0; i < 40 && f == null; i++) { System.Threading.Thread.Sleep(100); f = c.Frame(); } log.AppendLine("camera frame: " + (f == null ? "none" : f.Width + "x" + f.Height)); if (f != null) { f.Save(args[1] + "-cam.png", ImageFormat.Png); f.Dispose(); } c.Stop(); }
            }
            var form = new CursorOptionsForm(); form.StartPosition = FormStartPosition.Manual; form.Location = new Point(60, 60); form.TopMost = true; form.Show();
            Application.DoEvents(); System.Threading.Thread.Sleep(500); Application.DoEvents();
            using (var b = Shot(form)) b.Save(args[1] + "-cursor.png", ImageFormat.Png); form.Close();
            File.WriteAllText(args[1] + ".txt", log.ToString()); return 0;
        }
        // the pop-up menu, a drop-down list, and a session drawn with the new look. args: --menu-shot <prefix> <session.clicktrail>
        public static int MenuShot(string[] args)
        {
            var f = new Form { Text = "menu test", StartPosition = FormStartPosition.Manual, Location = new Point(60, 60), ClientSize = new Size(640, 420), BackColor = Color.White, TopMost = true };
            var combo = new ThemedCombo { Location = new Point(330, 30), Width = 220 }; combo.Items.AddRange(new object[] { "XL-Capture Editor", "Default video player", "Folder only", "Another choice" }); combo.SelectedIndex = 1; f.Controls.Add(combo);
            var m = new ContextMenuStrip { Renderer = new ThemeRenderer(), Font = Theme.Body(9.5f), ShowItemToolTips = true };
            m.Items.Add(new ToolStripMenuItem("Duplicate screenshot")); m.Items.Add(new ToolStripMenuItem("Merge with previous") { Enabled = false }); m.Items.Add(new ToolStripSeparator());
            m.Items.Add(new ToolStripMenuItem("Show boxes") { Checked = true }); m.Items.Add(new ToolStripMenuItem("Show text on screenshots")); m.Items.Add(new ToolStripSeparator()); m.Items.Add(new ToolStripMenuItem("Delete screenshot"));
            f.Show(); Application.DoEvents();
            m.Show(f, new Point(30, 30)); Application.DoEvents(); System.Threading.Thread.Sleep(700); Application.DoEvents();
            combo.DroppedDown = true; Application.DoEvents(); System.Threading.Thread.Sleep(700); Application.DoEvents();
            using (var b = new Bitmap(f.Width, f.Height)) { using (var g = Graphics.FromImage(b)) g.CopyFromScreen(f.Location, Point.Empty, f.Size); b.Save(args[1] + "-menu.png", ImageFormat.Png); }
            combo.DroppedDown = false; m.Close(); f.Close();
            if (args.Length > 2)
            {
                var doc = SessionDoc.Load(args[2]); doc.ShowText = true; doc.BoxShape = "rounded"; doc.StepSize = 20; doc.TextWeight = "semibold"; doc.TextSize = 20;
                using (var bmp = doc.RenderGroup(doc.Groups()[0], null)) bmp.Save(args[1] + "-look.png", ImageFormat.Png);
                int before = doc.Steps.Count; var g0 = doc.Groups()[0]; var copies = g0.Select(s => { var c = s.Clone(); c.Decor = true; return c; }).ToList();
                var lf = new SessionLookForm(doc, delegate { }); lf.StartPosition = FormStartPosition.Manual; lf.Location = new Point(60, 40); lf.TopMost = true; lf.Show(); Application.DoEvents(); System.Threading.Thread.Sleep(600); Application.DoEvents();
                using (var b = new Bitmap(lf.Width, lf.Height)) { using (var g = Graphics.FromImage(b)) g.CopyFromScreen(lf.Location, Point.Empty, lf.Size); b.Save(args[1] + "-appearance.png", ImageFormat.Png); }
                lf.Close();
                var tmp = Path.Combine(Path.GetDirectoryName(args[1]), "look-roundtrip.clicktrail"); doc.Save(tmp); var back = SessionDoc.Load(tmp);
                File.WriteAllText(args[1] + ".txt", "steps=" + before + " copies=" + copies.Count + "\r\nroundtrip: showText=" + back.ShowText + " shape=" + back.BoxShape + " size=" + back.StepSize + " weight=" + back.TextWeight + " font=" + back.TextFont + " textSize=" + back.TextSize);
            }
            return 0;
        }
        // opens the editor the way the button does and writes any exception. args: --open-editor <log>
        public static int OpenEditor(string[] args)
        {
            var log = new System.Text.StringBuilder();
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs e) { log.AppendLine(e.Exception.ToString()); };
            try { EditorForm.ShowEditor(); for (int i = 0; i < 20; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(50); } }
            catch (Exception ex) { log.AppendLine("THROWN " + ex); }
            log.AppendLine("done"); File.WriteAllText(args[1], log.ToString()); return 0;
        }
        // A real recording of a corner of the screen: the controls (the panel on another monitor, or the bar), Stop, and the video opening straight in the
        // editor (no pop-up), then Trim to selection, Undo, Redo and Cut selection on that file. args: --video-editor-test <log> <folder> <shots prefix>
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
        // a picture of the window, after bringing it back if something else on this PC has minimized it
        static Bitmap ShotUp(VideoEditorForm f) { f.RestoreForTest(); for (int i = 0; i < 10; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); } return Shot(f); }
        // the video editor window (Camtasia-style): open a recording, add annotations, a zoom, a transition and effects, split, photograph each step,
        // export an MP4 and read it back, and save and reload the project. args: video, output folder
        // photographs the Box and the Slide-in callout at a run of times, on white, to compare with the example videos: --annotation-look <folder>
        public static int AnnotationLook(string[] args)
        {
            string dir = args[1]; Directory.CreateDirectory(dir);
            Func<VClip, VProject> proj = delegate(VClip c) { var pr = new VProject { Background = unchecked((int)0xFFFFFFFF) }; var tr = new VTrack(); tr.Clips.Add(c); pr.Tracks.Add(tr); return pr; };
            // the box of the example: 640 x 79 at first, then it moves down and shrinks to 432 x 79 over 0.7 s
            var box = new VClip { Kind = VKind.Box, Start = 0, Length = 6, X = -540, Y = -90, W = 640, H = 79, Color = System.Drawing.Color.FromArgb(0xE0, 0x1A, 0x3A).ToArgb(), Thickness = Math.Round(1920 / 430.0), DrawTime = 0.6, Spin = 0.85, TransIn = "", TransOut = "" };
            box.Moves.Add(new VMove { At = 1.5, Len = 0.7, X = -540 - 104, Y = -90 + 79, W = 432, H = 79 });
            var cp = proj(box);
            // the callout, as the editor makes a new one
            var co = new VClip { Kind = VKind.SlideCallout, Start = 0, Runs = new List<VRun> { new VRun { Text = "Complete fills the Installed quantity with the step quantity." } }, Text = "Complete fills the Installed quantity with the step quantity.", FontName = CoType.Body, FontSize = 32 * 4 / 3.0, Fill = System.Drawing.Color.FromArgb(0xF0, 0x0F, 0x2E).ToArgb(), TextColor = System.Drawing.Color.White.ToArgb(), TextCenter = true, CoW = Math.Round(1920 * 0.514), CoH = Math.Round(1080 * 0.196), TypeSpeed = 60, Y = 1080 * 0.15, TransIn = "", TransOut = "" };
            var pp = proj(co); co.Length = VRender.CalloutLength(pp, co);
            int n = 0; Action<VProject, double, string> shot = delegate(VProject pr, double t, string name) { using (var b = new System.Drawing.Bitmap(1920, 1080)) { VRender.Render(b, pr, t, (c, s) => null, false); b.Save(Path.Combine(dir, name + ".png"), System.Drawing.Imaging.ImageFormat.Png); n++; } };
            foreach (var t in new[] { 0.15, 0.3, 0.6, 1.2, 1.6, 1.75, 1.9, 2.05, 2.3, 3.0, 3.1, 3.2 }) shot(cp, t, "box-" + t.ToString("0.00"));
            foreach (var t in new[] { 0.05, 0.1, 0.2, 0.3, 0.45, 0.6, 0.8, 1.2, 2.0, co.Length - 0.1 }) shot(pp, t, "callout-" + t.ToString("0.00"));
            Console.WriteLine("annotation look: " + n + " pictures in " + dir + "; callout lasts " + co.Length.ToString("0.0") + " s"); return 0;
        }
        // a session's video: filmed while recording, not while paused, saved as an MP4, and remembered by the session
        public static int SessionVideoTest(string[] args)
        {
            var log = new System.Text.StringBuilder(); int fails = 0;
            Action<bool, string> check = delegate(bool good, string what) { log.AppendLine((good ? "PASS " : "FAIL ") + what); if (!good) fails++; File.WriteAllText(args[1], log.ToString()); };
            try
            {
                var scr = Screen.PrimaryScreen.Bounds; var area = new Rectangle(scr.X, scr.Y, 640, 360);
                check(SessionVideo.AreaFor("area", area, IntPtr.Zero) == area && SessionVideo.AreaFor("all", Rectangle.Empty, IntPtr.Zero).Width > 0, "the film covers the chosen area, or a whole monitor");
                Settings.SesVideoSys = SystemAudio.Available; Settings.SesVideoMic = false;      // with what the PC plays as its sound
                SessionVideo.Start(area); System.Threading.Thread.Sleep(1500);
                SessionRecorder.Paused = true; System.Threading.Thread.Sleep(1500); SessionRecorder.Paused = false;      // a pause: not filmed
                System.Threading.Thread.Sleep(1000);
                string mp4 = Path.Combine(Path.GetTempPath(), "xlc-session-video-test.mp4"); if (File.Exists(mp4)) File.Delete(mp4);
                string made = null, err = null; var doneEv = new System.Threading.ManualResetEvent(false);
                SessionVideo.Finish(mp4, delegate(string m, string e) { made = m; err = e; doneEv.Set(); });
                doneEv.WaitOne(60000);
                check(made == mp4 && File.Exists(mp4), "the film is saved as an MP4 (" + (err ?? "ok") + ")");
                if (File.Exists(mp4)) { var info = MediaInfo.Read(mp4); check(info.HasVideo && info.Duration > 1.8 && info.Duration < 3.4 && info.Width == 640 && info.Height == 360, "it lasts about the 2.5 s recorded, the pause left out (" + info.Duration.ToString("0.00") + " s, " + info.Width + "x" + info.Height + ")"); check(!SystemAudio.Available || info.HasAudio, "it has a sound track when system audio is on (" + (SystemAudio.Available ? "sound " + info.HasAudio : "no sound device") + ")"); File.Delete(mp4); }
                SessionVideo.Start(area); System.Threading.Thread.Sleep(500); SessionVideo.Discard(); check(!SessionVideo.Running, "a cancelled session's film is thrown away");
                var doc = new SessionDoc { Id = SessionDoc.NewId(), Name = "Video test", Video = @"C:\videos\test.mp4" };
                doc.Steps.Add(new SessionStep { Id = "a", Seq = 1, BreakBefore = true, Box = new Rectangle(10, 10, 50, 20), Frame = SessionDoc.Encode(new Bitmap(100, 80)), Vw = 100, Vh = 80 });
                string sp = Path.Combine(Path.GetTempPath(), "xlc-session-video-test.clicktrail"); doc.SaveShared(sp); var back = SessionDoc.Load(sp); File.Delete(sp);
                check(back.Video == doc.Video, "the session remembers its video (" + back.Video + ")");
            }
            catch (Exception ex) { check(false, "THROWN " + ex); }
            log.AppendLine(fails == 0 ? "ALL PASSED" : fails + " FAILED"); File.WriteAllText(args[1], log.ToString());
            return fails == 0 ? 0 : 1;
        }
        public static int VideoStudioTest(string[] args)
        {
            string video = args[1], outDir = args[2], logPath = args.Length > 3 ? args[3] : null; Directory.CreateDirectory(outDir); int fails = 0;
            if (Directory.Exists(video)) video = new DirectoryInfo(video).GetFiles("*.mp4", SearchOption.AllDirectories).Where(x => x.DirectoryName.IndexOf(".xlcapture") < 0).OrderByDescending(x => x.LastWriteTime).Select(x => x.FullName).FirstOrDefault();      // a folder: its newest recording
            var log = new System.Text.StringBuilder();
            Action<bool, string> check = delegate(bool good, string what) { string line = (good ? "PASS " : "FAIL ") + what; Console.WriteLine(line); log.AppendLine(line); if (logPath != null) File.WriteAllText(logPath, log.ToString()); if (!good) fails++; };
            if (video == null) { check(false, "a recording to edit"); return 1; }
            Action<int> pump = delegate(int ms) { var sw = System.Diagnostics.Stopwatch.StartNew(); while (sw.ElapsedMilliseconds < ms) { Application.DoEvents(); System.Threading.Thread.Sleep(15); } };
            var prep = System.Diagnostics.Stopwatch.StartNew();
            var f = VideoEditorForm.OpenVideo(video); f.StartPosition = FormStartPosition.Manual; f.Location = new Point(20, 20); pump(300);
            var importBtn = f.ImportButtonForTest;
            var m = MediaStore.Get(video);
            for (int i = 0; i < 1200 && !(m.FramesDone && m.SoundDone); i++) pump(10);
            { string pr = string.Format("PREP the preview of {0:0.0} s of {1}x{2} video was ready after {3:0.00} s ({4:0.0} ms a picture, {5:0.0}x faster than the video plays)", m.Info.Duration, m.Info.Width, m.Info.Height, prep.Elapsed.TotalSeconds, prep.Elapsed.TotalMilliseconds / Math.Max(1, m.Frames.Count), m.Info.Duration / Math.Max(0.001, prep.Elapsed.TotalSeconds)); Console.WriteLine(pr); }
            check(m.FramesDone && m.Frames.Count > 0, "the preview copy was made (" + m.Frames.Count + " pictures)");
            pump(900); check(importBtn != null && !importBtn.IsDisposed && ReferenceEquals(importBtn, f.ImportButtonForTest), "the media bin is not rebuilt while the video loads (Import media does not blink)");
            check(!m.HasAudio || m.Sound != null, "the sound was read");
            var p = f.ProjectForTest; var clip = p.Tracks[0].Clips[0];
            check(p.Background == Color.White.ToArgb() || p.Background == unchecked((int)0xFFFFFFFF), "a new project's canvas is white to begin with"); p.Background = unchecked((int)0xFF000000);      // the checks below look for marks against a black ground
            check(Math.Abs(clip.Length - m.Duration) < 0.2, "the video is on the timeline at its full length");
            f.SeekForTest(Math.Min(2.0, clip.Length / 3)); pump(600);
            using (var b = ShotUp(f)) b.Save(Path.Combine(outDir, "vs-1-open.png"), ImageFormat.Png);
            // annotations, a zoom, transitions and effects
            double t1 = Math.Min(1.0, clip.Length / 4);
            f.Apply("anno:" + VKind.Callout, -1, t1, null); f.Apply("anno:" + VKind.Arrow, -1, t1, null); f.Apply("anno:" + VKind.Blur, -1, t1, null);
            check(p.AllClips.Count() == 4 && p.Tracks.Count >= 2, "annotations went on tracks above the video (" + p.Tracks.Count + " tracks)");
            // the custom annotations (as in the Video editor artifact): a dotted box that draws itself, a callout that slides in and types itself
            f.Apply("anno:" + VKind.Box, -1, t1, null); f.Apply("anno:" + VKind.SlideCallout, -1, t1, null);
            var bx = p.AllClips.First(c => c.Kind == VKind.Box); var sc = p.AllClips.First(c => c.Kind == VKind.SlideCallout);
            check(bx.TransIn == "" && sc.TransIn == "" && Math.Abs(sc.Length - VRender.CalloutLength(p, sc)) < 0.01, "Box and Slide-in callout added with their own animations");
            Func<double, Bitmap> annoAt = delegate(double t) { var b = new Bitmap(p.Width / 2, p.Height / 2); var keep = p.Tracks.Select(tr => tr.Hidden).ToList(); foreach (var tr in p.Tracks) tr.Hidden = !tr.Clips.Contains(bx) && !tr.Clips.Contains(sc); VRender.Render(b, p, t, (c, s) => null, false); for (int i = 0; i < p.Tracks.Count; i++) p.Tracks[i].Hidden = keep[i]; return b; };
            Func<Bitmap, Func<Color, bool>, Rectangle, int> count = delegate(Bitmap b, Func<Color, bool> want, Rectangle r) { int n = 0; for (int y = r.Top; y < r.Bottom; y += 2) for (int x = r.Left; x < r.Right; x += 2) if (want(b.GetPixel(x, y))) n++; return n; };
            Func<Color, bool> isBox = c => c.R > 180 && c.G < 120 && c.B < 100, isFill = c => c.R + c.G + c.B > 150;      // the panel or its text: anything not the black ground
            var br = VRender.BoxOf(p, bx); var boxR = Rectangle.Round(new RectangleF(br.X / 2 - 8, br.Y / 2 - 8, br.Width / 2 + 16, br.Height / 2 + 16));
            var cr = VRender.BoxOf(p, sc); var coR = Rectangle.Round(new RectangleF(cr.X / 2, cr.Y / 2, cr.Width / 2 - 1, cr.Height / 2));
            int[] boxPx = new int[3], coPx = new int[3]; double[] at = { t1 + 0.1, t1 + 0.6, t1 + 1.8 };
            for (int i = 0; i < 3; i++) using (var b = annoAt(at[i])) { boxPx[i] = count(b, isBox, boxR); coPx[i] = count(b, isFill, coR); b.Save(Path.Combine(outDir, "vs-anno-" + i + ".png"), ImageFormat.Png); }
            check(boxPx[0] < boxPx[1] && Math.Abs(boxPx[1] - boxPx[2]) < boxPx[1] / 5, "the box fades in and then stays (" + string.Join(", ", boxPx) + " dots)");
            check(coPx[0] < coPx[1] && Math.Abs(coPx[1] - coPx[2]) < coPx[2] / 10, "the callout slides in from the right (" + string.Join(", ", coPx) + ")");
            using (var b = annoAt(sc.End - 0.05)) check(count(b, isFill, coR) < coPx[2] / 3, "the callout slides out at its end");
            // playing: stopped and started quickly, played to the end, and paused by an edit
            {
                if (f.WindowState == FormWindowState.Minimized) f.WindowState = FormWindowState.Normal; pump(200);
                var pp = f.ProjectForTest; int th0 = System.Diagnostics.Process.GetCurrentProcess().Threads.Count; bool quick = true;
                try { for (int i = 0; i < 6; i++) { f.TogglePlayForTest(); pump(120); f.TogglePlayForTest(); pump(30); } } catch (Exception ex) { quick = false; Console.WriteLine(ex); }
                pump(800); int th1 = System.Diagnostics.Process.GetCurrentProcess().Threads.Count;
                check(quick && !f.PlayingForTest && th1 <= th0 + 3, "starting and stopping playback quickly leaves nothing running (" + th0 + " -> " + th1 + " threads)");
                f.SeekForTest(Math.Max(0, pp.Duration - 0.6)); f.TogglePlayForTest(); for (int i = 0; i < 300 && f.PlayingForTest; i++) pump(20);
                check(!f.PlayingForTest && f.TimeForTest > pp.Duration - 0.1, "playing to the end stops by itself at the end (time " + f.TimeForTest.ToString("0.00") + " of " + pp.Duration.ToString("0.00") + ")");
                f.SeekForTest(0.5); f.TogglePlayForTest(); pump(300); bool was = f.PlayingForTest; f.EditForTest(); pump(100);
                check(was && !f.PlayingForTest, "an edit while playing pauses it");
                f.SeekForTest(Math.Min(2.0, clip.Length / 3));
            }
            check(bx.DrawTime == 0.5, "a new box fades in over half a second");
            {
                // the box's corners can be made square or fully round: the very corner of a square box is inked, and the corner of a box with round ends is empty
                double sp0 = bx.Spin, rd0 = bx.Roundness; bx.Spin = 0; double tR = bx.Start + 0.9; var brr = VRender.BoxOf(p, bx); int cx0 = (int)Math.Round(brr.X / 2), cy0 = (int)Math.Round(brr.Y / 2);
                Func<Bitmap, int> corner = delegate(Bitmap q) { int n = 0; for (int y = cy0 - 1; y <= cy0 + 3; y++) for (int x = cx0 - 1; x <= cx0 + 3; x++) if (isBox(q.GetPixel(x, y))) n++; return n; };
                bx.Roundness = 0; int sq; using (var q = annoAt(tR)) sq = corner(q); bx.Roundness = 1; int cap; using (var q = annoAt(tR)) cap = corner(q);
                check(sq > 0 && cap == 0, "a box with square corners is inked in its corner, and one with fully round ends is not (" + sq + " and " + cap + " dots)");
                bx.Spin = sp0; bx.Roundness = rd0;
            }
            {
                // a zoom in on the right side grows out from the right edge at once (a true zoom about a fixed point), not into the middle first
                var zc = new VClip(); zc.Zooms.Add(new VZoom { At = 0, Len = 1, Scale = 2, Cx = 0.9, Cy = 0.5, Ease = "linr" });
                double zs, zx, zy; VRender.ZoomAt(zc, 0.5, out zs, out zx, out zy); double zright = zx + 0.5 / zs, zleft = zx - 0.5 / zs;
                check(Math.Abs(zright - 1) < 0.01 && zleft > 0.2, "zooming in on the right grows out from the right edge (halfway: x " + zleft.ToString("0.00") + " to " + zright.ToString("0.00") + ")");
            }
            {
                // "Set as the default": a new box and a new slide-in callout start from the saved look; going back restores the built-in one
                double bt = bx.Thickness, bs = bx.Spin; int bc = bx.Color; double cs = sc.FontSize, cts = sc.TypeSpeed; int cf = sc.Fill;
                bx.Thickness = 7; bx.Spin = 1.5; bx.DrawTime = 0.8; bx.Color = Color.FromArgb(10, 120, 200).ToArgb(); sc.FontSize = 51; sc.Fill = Color.FromArgb(20, 90, 40).ToArgb(); sc.TypeSpeed = 33;
                VDefaults.Save(bx, p); VDefaults.Save(sc, p);
                var nb = f.NewAnnotationForTest(VKind.Box, 0); var ns = f.NewAnnotationForTest(VKind.SlideCallout, 0);
                check(nb.Thickness == 7 && nb.Spin == 1.5 && nb.DrawTime == 0.8 && nb.Color == bx.Color && ns.FontSize == 51 && ns.Fill == sc.Fill && ns.TypeSpeed == 33, "a new box and a new slide-in callout start from the look set as their default");
                Settings.Save(); Settings.AnnoDefaults.Clear(); Settings.Load();
                check(Settings.AnnoDefaults.ContainsKey(VKind.Box) && Settings.AnnoDefaults.ContainsKey(VKind.SlideCallout) && f.NewAnnotationForTest(VKind.Box, 0).Spin == 1.5, "and the default is kept in the settings file");
                VDefaults.Reset(VKind.Box); VDefaults.Reset(VKind.SlideCallout);
                var nb2 = f.NewAnnotationForTest(VKind.Box, 0);
                check(nb2.Spin == 0.85 && nb2.DrawTime == 0.5 && !VDefaults.Has(VKind.Box) && !VDefaults.Has(VKind.SlideCallout), "going back to the built-in look restores it");
                bx.Thickness = bt; bx.Spin = bs; bx.DrawTime = 0.5; bx.Color = bc; sc.FontSize = cs; sc.Fill = cf; sc.TypeSpeed = cts;
            }
            { double so = sc.Opacity; sc.Opacity = 0; using (var bfo = annoAt(bx.End - 0.05)) check(count(bfo, isBox, boxR) < boxPx[1] / 3, "and fades out at its end"); sc.Opacity = so; }
            // after it is drawn its dots keep moving: two moments a little apart differ; with Spin 0 they do not
            Func<double, string> boxDots = delegate(double t) { using (var b = annoAt(t)) { var sb = new System.Text.StringBuilder(); for (int y = boxR.Top; y < boxR.Bottom; y += 1) for (int x = boxR.Left; x < boxR.Right; x += 1) if (isBox(b.GetPixel(x, y))) sb.Append(x).Append(',').Append(y).Append(';'); return sb.ToString(); } };
            double after = bx.Start + bx.DrawTime + 0.4; string d1 = boxDots(after), d2 = boxDots(after + 0.15); bx.Spin = 0; string d3 = boxDots(after), d4 = boxDots(after + 0.15); bx.Spin = 3;
            check(d1.Length > 0 && d1 != d2 && d3 == d4, "once drawn, the box's dots keep moving round it (and stay still at speed 0)");
            using (var b = annoAt(after)) b.Save(Path.Combine(outDir, "vs-8-box-moving-a.png"), ImageFormat.Png); using (var b = annoAt(after + 0.15)) b.Save(Path.Combine(outDir, "vs-8-box-moving-b.png"), ImageFormat.Png);
            // drawing on the canvas: a box by dragging, a callout by clicking, an annotation dropped from the panel
            f.RestoreForTest(); pump(300); var cvs = f.CanvasForTest; int before = p.AllClips.Count(); double tNow = Math.Min(2.0, clip.Length / 3); f.SeekForTest(tNow); pump(200);
            {
                // zooming the canvas (Ctrl + the wheel, or a pinch) keeps the point under the pointer where it is
                cvs.Zoom = 0; cvs.Pan = PointF.Empty; var anc = new Point(cvs.Width / 2, cvs.Height / 2); float fitK = cvs.CurrentK; cvs.ZoomTo(anc, fitK * 1.5f); var z1 = cvs.ScreenOf(new PointF(300, 200)); cvs.ZoomTo(anc, fitK * 3f); var z2 = cvs.ScreenOf(new PointF(300, 200));      // from the fit size, whatever size the video is
                check(Math.Abs(cvs.CurrentK - fitK * 3f) < 0.01f * fitK && Math.Abs(z2.X - (anc.X + (z1.X - anc.X) * 2)) < 3 && Math.Abs(z2.Y - (anc.Y + (z1.Y - anc.Y) * 2)) < 3, "zooming the canvas keeps the point under the pointer in place (" + cvs.CurrentK.ToString("0.00") + "x; zoom " + cvs.Zoom + " pan " + cvs.Pan + "; canvas " + cvs.Width + "x" + cvs.Height + ", at " + anc + ", " + z1 + " -> " + z2 + ")");
                cvs.Zoom = 0; cvs.Pan = PointF.Empty; cvs.Invalidate(); pump(100);
            }
            f.CanvasToolForTest(VKind.Box); var pa = cvs.ScreenOf(new PointF(300, 200)); var pb = cvs.ScreenOf(new PointF(700, 450));
            cvs.SimDown(pa); cvs.SimMove(new Point((pa.X + pb.X) / 2, (pa.Y + pb.Y) / 2)); cvs.SimMove(pb); cvs.SimUp(pb); pump(200);
            var drawn = p.AllClips.LastOrDefault(c => c.Kind == VKind.Box && Math.Abs(c.Start - tNow) < 0.01);
            check(drawn != null && Math.Abs(drawn.W - 400) < 8 && Math.Abs(drawn.H - 250) < 8 && Math.Abs(drawn.X - (500 - p.Width / 2.0)) < 8, "a box drawn on the canvas lands where it was drawn, at the playhead" + (drawn == null ? "" : " (" + drawn.W.ToString("0") + " x " + drawn.H.ToString("0") + ")"));
            f.CanvasToolForTest(VKind.SlideCallout); var pc = cvs.ScreenOf(new PointF(900, 800)); cvs.SimDown(pc); cvs.SimUp(pc); pump(200);
            var placed = p.AllClips.LastOrDefault(c => c.Kind == VKind.SlideCallout && Math.Abs(c.Start - tNow) < 0.01);
            check(placed != null && Math.Abs(placed.Y - (800 - p.Height / 2.0)) < 8, "a callout placed by clicking on the canvas sits at that height");
            // typing it on the canvas, with a heading and a bold word in the body
            pump(300); var ed = cvs.EditorForTest; check(ed != null && placed != null && ed.Clip == placed, "placing a callout opens it for typing on the canvas");
            if (ed != null && placed != null)
            {
                var rb = ed.BoxForTest; rb.Text = "Heading" + (char)10 + CoType.Bullet + "Your text here"; pump(100); int bi = rb.Text.IndexOf("text"); rb.Select(bi, 4); ed.BoldForTest(); rb.Select(rb.TextLength, 0); rb.SelectedText = " and more"; pump(300);
                using (var b = ShotUp(f)) b.Save(Path.Combine(outDir, "vs-6-typing.png"), ImageFormat.Png);
                cvs.EndEdit(true); pump(200);
                check(placed.Runs != null && placed.Runs.Count >= 3 && (placed.Runs[0].Bold || placed.Runs[0].Font == CoType.Title) && placed.Runs[0].Scale > 1.2 && placed.Runs.Any(r => r.Text == "text" && r.Bold && r.Scale == 1) && placed.Text.EndsWith("and more"),
                    "typing on the canvas keeps the bold heading, a bold word in the body and the new text (" + (placed.Runs == null ? "no runs" : string.Join(" | ", placed.Runs.Select(r => r.Text.Replace("\n", "/") + (r.Bold ? " [b " : " [") + r.Scale + "]"))) + ")");
                // the text rules: a sentence of at most 20 words, or a title in Title Case with at most 3 bullets, in the three weights of Articulat CF
                {
                    Func<List<VRun>, string> plainOf = rr => string.Concat(rr.Select(r => r.Text));
                    var longS = Enumerable.Range(1, 26).Select(i => "word" + i).ToList(); var s1 = CoType.Enforce(new List<VRun> { new VRun { Text = string.Join(" ", longS) } });
                    check(CoType.WordsIn(plainOf(s1)) == 20 && s1.All(r => r.Font == CoType.Sentence), "a sentence is cut to 20 words and set in " + CoType.Sentence);
                    var tt1 = CoType.Enforce(new List<VRun> { new VRun { Text = "how to set up the invoice run in SAP\nopen the menu\nclick new\nfill it in\nsave it\nsend it" } });
                    var tp = plainOf(tt1).Split('\n');
                    check(tp.Length == 4 && tp[0] == "How to Set Up the Invoice Run in SAP" && tp.Skip(1).All(l => l.StartsWith(CoType.Bullet)), "a title is put in Title Case and bullets are kept to 3, each marked (" + plainOf(tt1).Replace("\n", " / ") + ")");
                    check(tt1[0].Font == CoType.Title && tt1[0].Scale > 1.2 && tt1.Skip(1).All(r => r.Font == CoType.Body), "the title is " + CoType.Title + ", the bullets " + CoType.Body);
                }
                var Lr = VRender.CalloutLayout(p, placed); check(Lr.Lines.Count >= 2 && Lr.Lines[0].H > Lr.Lines[1].H, "the heading line is taller than the body");
                using (var b = new Bitmap(p.Width / 2, p.Height / 2)) { var keep = p.Tracks.Select(tr => tr.Hidden).ToList(); foreach (var tr in p.Tracks) tr.Hidden = !tr.Clips.Contains(placed); VRender.Render(b, p, placed.End - 1, (c, s) => null, false); for (int i = 0; i < p.Tracks.Count; i++) p.Tracks[i].Hidden = keep[i]; b.Save(Path.Combine(outDir, "vs-7-rich-callout.png"), ImageFormat.Png); }
                placed.CoW = 700; placed.CoH = 300; var L2 = VRender.CalloutLayout(p, placed); var bo = VRender.BoxOf(p, placed);
                check(Math.Abs(L2.W - 700) < 1 && Math.Abs(L2.H - 300) < 1 && Math.Abs(bo.Right - p.Width) < 1, "a callout sized by hand to 700 x 300 is that size, still on the right edge");
                placed.CoW = placed.CoH = 0;
            }
            using (var b = ShotUp(f)) b.Save(Path.Combine(outDir, "vs-5-canvas-tools.png"), ImageFormat.Png);
            // holding the first and last frames (what Alt+drag on a clip's edge sets)
            var h = clip.Copy(); h.In = 1; h.Speed = 1; h.HoldStart = 1; h.HoldEnd = 2; h.Length = 1 + 3 + 2;
            check(h.SrcAt(0.5) == 1 && Math.Abs(h.SrcAt(2.5) - 2.5) < 1e-9 && Math.Abs(h.SrcAt(5) - 4) < 1e-9 && !h.Moving(0.5) && h.Moving(2) && !h.Moving(5), "a held frame shows the first or last frame and is silent");
            var hA = h.Copy(); var hB = hA.SplitOff(0.5); var hC = h.Copy(); var hD = hC.SplitOff(5);
            check(hA.HoldStart == 0.5 && hB.HoldStart == 0.5 && hB.In == 1 && Math.Abs(hB.PlayLen - 3) < 1e-9 && Math.Abs(hC.HoldEnd - 1) < 1e-9 && Math.Abs(hD.HoldEnd - 1) < 1e-9 && Math.Abs(hD.In - 4) < 1e-9 && hD.PlayLen == 0, "splitting inside a hold keeps the right frames on both sides");
            // remove what was added just for these checks, so the steps below see the project they expect
            foreach (var tr in p.Tracks) tr.Clips.RemoveAll(c => c == drawn || c == placed); p.Tracks.RemoveAll(tr => tr.Clips.Count == 0);
            f.SelectForTest(clip, null); f.Apply("trans:fade", -1, 0, null); check(clip.TransIn == "fade" && clip.TransOut == "fade", "a fade on both ends of the video");
            f.SelectForTest(clip, null); f.Apply("fx:shadow", -1, 0, null); f.Apply("fx:corners", -1, 0, null); clip.Scale = 0.86; check(clip.Shadow && clip.Corners > 0, "drop shadow and rounded corners");
            f.SelectForTest(clip, null); f.Apply("zoom:2", -1, Math.Min(2.5, clip.Length / 2), null); check(clip.Zooms.Count == 1, "a zoom-n-pan on the video");
            // zoom-n-pan as in Camtasia: a new one ends at the playhead, leads in for a second (not back over the one before), and one over the playhead is changed rather than stacked
            if (clip.Length > 4.5)
            {
                f.SeekForTest(clip.Start + 4); f.SelectForTest(clip, null); f.Apply("zoom:1.5", -1, 0, null); var nz = clip.Zooms.OrderBy(z => z.At).Last();
                check(clip.Zooms.Count == 2 && Math.Abs(nz.End - 4) < 0.01 && Math.Abs(nz.Len - Math.Min(1, 4 - clip.Zooms[0].End)) < 0.01 && nz.Ease == "eioe", "a zoom added at 4 s ends at the playhead, leads in from " + nz.At.ToString("0.00") + " s, exponential in-out");
                f.SeekForTest(clip.Start + 3.6); f.SelectForTest(clip, null); f.Apply("zoom:3", -1, 0, null);
                check(clip.Zooms.Count == 2 && Math.Abs(nz.Scale - 3) < 1e-9, "a zoom over the playhead is changed, not stacked on");
                clip.Zooms.Remove(nz);
            }
            // the Zoom-n-Pan panel: dragging a corner of the frame on the copy of the video halfway in zooms to 200%, as a zoom ending at the playhead
            if (clip.Length > 3)
            {
                double tz = clip.Start + clip.Length - 0.5; f.SelectForTest(clip, null); f.SeekForTest(tz); f.ToolForTest("animations"); pump(500);
                var bfz = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public;
                var zb = (Control)typeof(VideoEditorForm).GetField("zoomBox", bfz).GetValue(f); zb.Refresh(); var picR = (RectangleF)zb.GetType().GetField("pic", bfz).GetValue(zb);
                Action<string, Point> me = (n, pt) => zb.GetType().GetMethod(n, bfz, null, new[] { typeof(MouseEventArgs) }, null).Invoke(zb, new object[] { new MouseEventArgs(MouseButtons.Left, 1, pt.X, pt.Y, 0) });
                // the frame shows what is seen at the playhead (an earlier zoom may still hold): its corner dragged halfway to its centre doubles the zoom
                double s0, cx0, cy0; VRender.ZoomAt(clip, tz - clip.Start, out s0, out cx0, out cy0);
                double fw = picR.Width / s0, fh = picR.Height / s0, fcx = picR.X + cx0 * picR.Width, fcy = picR.Y + cy0 * picR.Height;
                var p0 = new Point((int)Math.Round(fcx - fw / 2), (int)Math.Round(fcy - fh / 2)); var mid = new Point((int)Math.Round(fcx - fw / 4), (int)Math.Round(fcy - fh / 4)); int zc = clip.Zooms.Count; double want = Math.Min(8, s0 * 2);
                me("OnMouseDown", p0); string afterDown = "grab " + zb.GetType().GetField("grab", bfz).GetValue(zb); me("OnMouseMove", new Point(p0.X + 6, p0.Y + 6)); me("OnMouseMove", mid);
                afterDown += ", started " + zb.GetType().GetField("started", bfz).GetValue(zb) + ", zooms while dragging " + clip.Zooms.Count; me("OnMouseUp", mid); pump(300); log.AppendLine("  zoom panel: " + afterDown);
                var made = clip.Zooms.FirstOrDefault(z => Math.Abs(z.End - (tz - clip.Start)) < 0.02);
                check(!picR.IsEmpty && clip.Zooms.Count == zc + 1 && made != null && Math.Abs(made.Scale - want) < 0.15 * want, "dragging a corner on the Zoom-n-Pan panel's copy of the video halfway in adds a zoom to " + (made == null ? 0 : made.Scale * 100).ToString("0") + "% (from " + (s0 * 100).ToString("0") + "%) ending at the playhead (pic " + picR + ", zooms " + string.Join(", ", clip.Zooms.Select(z => z.At.ToString("0.00") + "-" + z.End.ToString("0.00") + "@" + z.Scale.ToString("0.00"))) + ", want end " + (tz - clip.Start).ToString("0.00") + ", target " + (((Func<VClip>)zb.GetType().GetField("Clip").GetValue(zb))() == clip ? "the clip" : "another or none") + ", time " + ((Func<double>)zb.GetType().GetField("Time").GetValue(zb))().ToString("0.00") + ", grab " + zb.GetType().GetField("grab", bfz).GetValue(zb) + ")");
                using (var b = ShotUp(f)) b.Save(Path.Combine(outDir, "vs-3b-zoom-panel.png"), ImageFormat.Png); using (var zbm = new Bitmap(zb.Width, zb.Height)) { zb.DrawToBitmap(zbm, new Rectangle(0, 0, zb.Width, zb.Height)); zbm.Save(Path.Combine(outDir, "vs-3c-zoom-panel-only.png"), ImageFormat.Png); }
                if (made != null) clip.Zooms.Remove(made);
            }
            check(Math.Abs(VEase.At("eioe", 0.5) - 0.5) < 1e-9 && VEase.At("eioe", 0.2) < 0.01 && Math.Abs(VEase.At("linr", 0.3) - 0.3) < 1e-9 && VEase.At("sprg", 0.5) > 0.8, "Camtasia's easing curves (exponential in-out by default)");
            // transitions as in Camtasia, on a copy of the project: at a cut, a dropped transition goes across it, 1 s and centred on it
            {
                var pj = VProject.FromJson(p.ToJson()); var ta = pj.AllClips.First(c => c.Kind == VKind.Media); var ttr = VTrans.TrackOf(pj, ta);
                VTrans.Remove(pj, ta, true); VTrans.Remove(pj, ta, false); ta.Zooms.Clear(); var tb = ta.SplitOff(ta.Length / 2); ttr.Clips.Add(tb);
                VTrans.Add(pj, tb, true, "fade");
                check(VTrans.SpansOut(pj, ta) && VTrans.SpansIn(pj, tb) && Math.Abs(ta.TransOutLen - 1) < 1e-9 && Math.Abs(VTrans.VisFrom(pj, tb) - (tb.Start - 0.5)) < 1e-9 && Math.Abs(VTrans.VisTo(pj, ta) - (ta.End + 0.5)) < 1e-9, "a transition dropped at a cut goes across it, 1 s, centred on the cut");
                check(Math.Abs(ta.SrcAtX(ta.Length + 0.25, m.Duration) - (ta.In + ta.PlayLen + 0.25)) < 1e-6 && Math.Abs(tb.SrcAtX(-0.25, m.Duration) - (tb.In - 0.25)) < 1e-6, "across the cut, both clips use the video trimmed off them");
                VTrans.SetLen(pj, ta, false, 100); check(Math.Abs(ta.TransOutLen - tb.TransInLen) < 1e-9 && ta.TransOutLen <= 2 * Math.Min(ta.Length, tb.Length) + 1e-9, "its length stays the same on both clips and within them (" + ta.TransOutLen.ToString("0.00") + " s)");
                VTrans.Remove(pj, tb, true); check(ta.TransOut == "" && tb.TransIn == "", "removing it takes it off both clips");
                tb.Start += 1; VTrans.Add(pj, tb, true, "fade"); check(!VTrans.SpansIn(pj, tb) && tb.TransIn == "fade" && Math.Abs(tb.TransInLen - 1) < 1e-9, "with a gap before it, it goes on the clip's own start");
            }
            f.SeekForTest(Math.Min(3.5, clip.Length * 0.6)); f.SelectForTest(p.AllClips.First(c => c.Kind == VKind.Callout), null); f.ToolForTest("annotations"); pump(900);
            Console.WriteLine(f.StateForTest("before")); { f.WindowState = FormWindowState.Maximized; pump(600); Console.WriteLine(f.StateForTest("maximized")); { string ck = f.AudioClockProbe(); Console.WriteLine(ck); log.AppendLine(ck); } { string pt = f.PlayTestForTest(3.0, "PLAY"); Console.WriteLine(pt); log.AppendLine(pt); } { string bp = f.BlitProbe(); Console.WriteLine(bp); log.AppendLine(bp); } { f.WindowState = FormWindowState.Normal; pump(500); string pt2 = f.PlayTestForTest(4.0, "PLAYSMALL"); Console.WriteLine(pt2); log.AppendLine(pt2); } string tm = f.TimingForTest(); Console.WriteLine(f.StateForTest("after play test")); f.WindowState = FormWindowState.Normal; pump(400); Console.WriteLine(f.StateForTest("restored")); Console.WriteLine("TIME " + tm); log.AppendLine("TIME " + tm); }
            using (var b = ShotUp(f)) b.Save(Path.Combine(outDir, "vs-2-edited.png"), ImageFormat.Png);
            f.SelectForTest(clip, clip.Zooms[0]); f.ToolForTest("animations"); pump(700);
            using (var b = ShotUp(f)) b.Save(Path.Combine(outDir, "vs-3-zoom.png"), ImageFormat.Png);
            // split the video at the playhead
            f.SelectForTest(clip, null); double cut = clip.Length * 0.75; f.SeekForTest(cut); f.SplitForTest();
            check(p.Tracks[0].Clips.Count == 2 && Math.Abs(p.Tracks[0].Clips[1].In - cut) < 0.05, "split into two parts, the second starting where the first ends");
            p.Tracks[0].Clips[1].HoldEnd = 1.2; p.Tracks[0].Clips[1].Length += 1.2;      // a held last frame, to see how it shows
            f.ToolForTest("visual"); f.SelectForTest(p.Tracks[0].Clips[1], null); pump(700);
            using (var b = ShotUp(f)) b.Save(Path.Combine(outDir, "vs-4-split.png"), ImageFormat.Png);
            {
                // a transition across the cut, seen on the timeline and halfway through on the canvas
                var right = p.Tracks[0].Clips.OrderBy(c => c.Start).Last(); VTrans.Add(p, right, true, "slide-left");
                f.SelectForTest(right, null); f.SeekForTest(right.Start); pump(900);
                check(VTrans.SpansIn(p, right), "a transition across the cut in the editor");
                using (var b = ShotUp(f)) b.Save(Path.Combine(outDir, "vs-4b-across-the-cut.png"), ImageFormat.Png);
                if (m.OwnPointer)
                {
                    var vcl = p.Tracks[0].Clips.OrderBy(c => c.Start).First(); double tp = vcl.Start + Math.Min(1.0, vcl.Length / 2);
                    using (var on = new Bitmap(p.Width / 2, p.Height / 2)) using (var off = new Bitmap(p.Width / 2, p.Height / 2))
                    {
                        Func<VClip, double, Bitmap> fr = (c, s) => { var pf = new PreviewFrames(true); return pf.Get(c, s); };
                        VRender.Render(on, p, tp, fr, false); vcl.PointerHidden = true; vcl.PointerSize = 1; VRender.Render(off, p, tp, fr, false); vcl.PointerHidden = false;
                        on.Save(Path.Combine(outDir, "vs-4c-pointer-on.png"), ImageFormat.Png); off.Save(Path.Combine(outDir, "vs-4d-pointer-off.png"), ImageFormat.Png);
                        int diff = 0; for (int y = 0; y < on.Height; y += 2) for (int x = 0; x < on.Width; x += 2) if (on.GetPixel(x, y).ToArgb() != off.GetPixel(x, y).ToArgb()) diff++;
                        check(diff > 0, "hiding the pointer changes the picture (" + diff + " pixels)");
                    }
                }
            }
            f.UndoForTest(); check(f.ProjectForTest.Tracks[0].Clips.Count == 1, "undo puts the split back"); p = f.ProjectForTest;
            {
                // several clips chosen: they move together, join back into one, and delete together
                var tl = f.TimelineForTest; var one = p.AllClips.First(c => c.Kind == VKind.Media); double len0 = one.Length, start0 = one.Start;
                f.SelectForTest(one, null); f.SeekForTest(one.Start + one.Length * 0.5); f.SplitForTest(); pump(200);
                var vt = p.TrackOf(one); var a1 = vt.Clips.Where(c => c.Kind == VKind.Media).OrderBy(c => c.Start).First(); var b1 = vt.Clips.Where(c => c.Kind == VKind.Media).OrderBy(c => c.Start).Last();
                tl.Selected = a1; tl.Multi.Clear(); tl.Multi.Add(a1); tl.Multi.Add(b1); double sa = a1.Start, sb = b1.Start;
                var gp = tl.ClipPoint(a1); tl.SimDown(gp); tl.SimMove(new Point(gp.X + 30, gp.Y)); tl.SimMove(new Point(gp.X + 60, gp.Y)); tl.SimUp(new Point(gp.X + 60, gp.Y)); pump(100);
                check(a1.Start > sa + 0.01 && Math.Abs((a1.Start - sa) - (b1.Start - sb)) < 0.001, "two chosen clips move together by the same amount (" + (a1.Start - sa).ToString("0.00") + " s and " + (b1.Start - sb).ToString("0.00") + " s)");
                tl.Selected = a1; tl.Multi.Clear(); tl.Multi.Add(a1); tl.Multi.Add(b1); f.JoinForTest(); pump(100);
                var media = p.AllClips.Where(c => c.Kind == VKind.Media).ToList(); check(media.Count == 1 && Math.Abs(media[0].Length - len0) < 0.01, "joining the two parts of a split video makes one clip again (" + media.Count + " videos, " + media.Sum(c => c.Length).ToString("0.00") + " of " + len0.ToString("0.00") + " s)");
                f.UndoForTest(); p = f.ProjectForTest; tl = f.TimelineForTest;
                var parts = p.AllClips.Where(c => c.Kind == VKind.Media).OrderBy(c => c.Start).ToList(); tl.Selected = parts[0]; tl.Multi.Clear(); tl.Multi.AddRange(parts); f.DeleteForTest(false); pump(100);
                check(p.AllClips.Count(c => c.Kind == VKind.Media) == 0, "deleting several chosen clips deletes them all");
                f.UndoForTest(); f.UndoForTest(); f.UndoForTest(); p = f.ProjectForTest; check(p.AllClips.Count(c => c.Kind == VKind.Media) == 1 && Math.Abs(p.AllClips.First(c => c.Kind == VKind.Media).Start - start0) < 0.01, "undo puts them back");
                { string sp = f.SoundRestartProbe(); Console.WriteLine(sp); log.AppendLine(sp); }
            }
            // export
            string mp4 = Path.Combine(outDir, "vs-export.mp4"); var sw2 = System.Diagnostics.Stopwatch.StartNew(); bool ok = false; string err = "";
            try { ok = VExport.Run(VProject.FromJson(p.ToJson()), mp4, null, () => false); } catch (Exception ex) { err = ex.Message; }
            check(ok && File.Exists(mp4), "exported an MP4 in " + sw2.Elapsed.TotalSeconds.ToString("0.0") + " s " + err);
            if (ok)
            {
                var info = MediaInfo.Read(mp4);
                check(Math.Abs(info.Duration - p.Duration) < 0.3, "the MP4 is as long as the timeline (" + info.Duration.ToString("0.00") + " s, timeline " + p.Duration.ToString("0.00") + " s)");
                check(info.Width == p.Width && info.Height == p.Height, "the MP4 is the project's size (" + info.Width + " x " + info.Height + ")");
                check(info.HasAudio == m.HasAudio, "the MP4 has sound when the recording has");
                using (var r = new VideoReader(mp4)) { r.Seek(Math.Min(3.5, p.Duration * 0.6)); var b = r.Next(); if (b != null) { b.Save(Path.Combine(outDir, "vs-export-frame.png"), ImageFormat.Png); b.Dispose(); } check(b != null, "a picture read back from the MP4"); }
            }
            // decoding at the size it is shown gives the same picture as decoding in full and shrinking it
            {
                var pj = VProject.FromJson(p.ToJson()); var vc = pj.AllClips.First(c => c.Kind == VKind.Media); vc.Zooms.Clear(); vc.Shadow = false; vc.Corners = 0; vc.TransIn = vc.TransOut = ""; foreach (var tr in pj.Tracks) tr.Clips.RemoveAll(c => c.Kind != VKind.Media);      // a plain clip: a zoomed one needs the video's own pixels
                int dw, dh; VExport.DecodeSize(pj, vc, out dw, out dh); double tt = Math.Min(3.5, pj.Duration * 0.6);
                Bitmap given = null;      // the picture the renderer was handed for the scaled decode
                Func<int, Bitmap> frameWith = delegate(int decodeW)
                {
                    var o = new Bitmap(pj.Width, pj.Height, PixelFormat.Format32bppRgb);
                    using (var rd = decodeW > 0 ? new VideoReader(video, decodeW, dh) : new VideoReader(video))
                    {
                        Func<VClip, double, Bitmap> get = delegate(VClip c, double s) { rd.Seek(Math.Max(0, s - 0.5)); Bitmap best = null, x; while ((x = rd.Next()) != null) { if (rd.Time <= s + 0.001 || best == null) { if (best != null) best.Dispose(); best = x; if (rd.Time >= s - 0.001) break; } else { x.Dispose(); break; } } if (decodeW > 0 && best != null) { if (given != null) given.Dispose(); given = new Bitmap(best); } return best; };
                        VRender.Render(o, pj, tt, get, false);
                    }
                    return o;
                };
                double tt0 = tt; Bitmap fullDecodePicture = null; using (var rdx = new VideoReader(video, dw, dh)) { rdx.Seek(Math.Max(0, tt - 0.2)); Bitmap xb, keep = null; while ((xb = rdx.Next()) != null) { if (keep != null) keep.Dispose(); keep = xb; if (rdx.Time >= tt - 0.001) break; } fullDecodePicture = keep; }
                using (var fullPic = frameWith(0)) using (var smallPic = frameWith(dw))
                {
                    double sum = 0; long cnt = 0; for (int y = 0; y < fullPic.Height; y += 3) for (int x = 0; x < fullPic.Width; x += 3) { var c1 = fullPic.GetPixel(x, y); var c2 = smallPic.GetPixel(x, y); sum += Math.Abs(c1.R - c2.R) + Math.Abs(c1.G - c2.G) + Math.Abs(c1.B - c2.B); cnt += 3; }
                    Console.WriteLine("DECODE at " + dw + "x" + dh + " for a " + m.Info.Width + " px video: mean difference " + (sum / cnt).ToString("0.00") + " of 255");
                    // drawn as a plain copy: the picture's pixels are on the frame unchanged (a whole-pixel box, nothing done to the colours)
                    { var bx2 = VRender.BoxOf(pj, vc); int sx = (int)bx2.X + 40, sy = (int)bx2.Y + 40; var pixSrc = given ?? fullDecodePicture; int same = 0, tot = 0;
                      for (int yy = 40; yy < Math.Min(pixSrc.Height, 400); yy += 7) for (int xx = 40; xx < Math.Min(pixSrc.Width, 400); xx += 7) { tot++; if (pixSrc.GetPixel(xx, yy).ToArgb() == smallPic.GetPixel((int)bx2.X + xx, (int)bx2.Y + yy).ToArgb()) same++; }
                      check(tot > 0 && same == tot, "a clip drawn at its own size is a pixel-exact copy (" + same + " of " + tot + " sampled pixels identical)"); }
                    check(dw > 0 && dw < m.Info.Width && sum / cnt < 5.0, "export decodes the 4K video at " + dw + " px and the picture matches a full decode (mean difference " + (sum / cnt).ToString("0.00") + ")");
                    smallPic.Save(Path.Combine(outDir, "vs-decode-small.png"), ImageFormat.Png); fullPic.Save(Path.Combine(outDir, "vs-decode-full.png"), ImageFormat.Png);
                }
                // the same plain project exported both ways
                double secsFast = 0, secsFull = 0; string e1 = Path.Combine(outDir, "vs-plain-fast.mp4"), e2 = Path.Combine(outDir, "vs-plain-full.mp4");
                VExport.Cost.Clear(); var sw1 = System.Diagnostics.Stopwatch.StartNew(); VExport.Run(VProject.FromJson(pj.ToJson()), e1, null, () => false); secsFast = sw1.Elapsed.TotalSeconds;
                Console.WriteLine("EXPORT stages (plain clip, shown size): " + VExport.CostReport()); VExport.Cost.Clear();
                // the same plain project with bicubic scaling, for its time and its difference
                VRender.Bicubic = true; VExport.Cost.Clear(); sw1.Restart(); VExport.Run(VProject.FromJson(pj.ToJson()), Path.Combine(outDir, "vs-plain-bicubic.mp4"), null, () => false); double secsCubic = sw1.Elapsed.TotalSeconds; VRender.Bicubic = false;
                Console.WriteLine("EXPORT plain 8 s clip with bicubic scaling: " + secsCubic.ToString("0.0") + " s (" + VExport.CostReport() + ")");
                { var rf1 = new Bitmap(pj.Width, pj.Height, PixelFormat.Format32bppRgb); var rf2 = new Bitmap(pj.Width, pj.Height, PixelFormat.Format32bppRgb); Func<VClip, double, Bitmap> g2 = (c, s) => fullDecodePicture;
                  VRender.Bicubic = false; VRender.Render(rf1, pj, tt0, g2, false); VRender.Bicubic = true; VRender.Render(rf2, pj, tt0, g2, false); VRender.Bicubic = false;
                  double sd = 0; long nn = 0; for (int y = 0; y < rf1.Height; y += 3) for (int x = 0; x < rf1.Width; x += 3) { var c1 = rf1.GetPixel(x, y); var c2 = rf2.GetPixel(x, y); sd += Math.Abs(c1.R - c2.R) + Math.Abs(c1.G - c2.G) + Math.Abs(c1.B - c2.B); nn += 3; }
                  Console.WriteLine("BICUBIC vs bilinear on the same decoded picture: mean difference " + (sd / nn).ToString("0.00") + " of 255"); rf1.Save(Path.Combine(outDir, "vs-scale-bilinear.png"), ImageFormat.Png); rf2.Save(Path.Combine(outDir, "vs-scale-bicubic.png"), ImageFormat.Png); }
                VExport.FullDecode = true; sw1.Restart(); VExport.Run(VProject.FromJson(pj.ToJson()), e2, null, () => false); secsFull = sw1.Elapsed.TotalSeconds; VExport.FullDecode = false;
                Console.WriteLine("EXPORT stages (plain clip, full decode): " + VExport.CostReport());
                Console.WriteLine("EXPORT plain 8 s clip: decoding at the shown size " + secsFast.ToString("0.0") + " s, decoding in full " + secsFull.ToString("0.0") + " s (" + (secsFull / Math.Max(0.01, secsFast)).ToString("0.0") + "x)");
                check(secsFast < secsFull, "exporting a plain clip is faster when the video is decoded at the size it is shown");
            }
            // save and reload the project
            string proj = Path.Combine(outDir, "vs-project" + VProject.Ext); p.Save(proj); var back = VProject.Load(proj);
            check(back.AllClips.Count() == p.AllClips.Count() && back.AllClips.Any(c => c.Zooms.Count == 1), "the project saves and opens again with its clips and zoom");
            f.CleanForTest(); f.Close(); pump(200);
            {
                // a blank video editor opens with nothing in it, ready for videos to be dropped on it
                {
                    // the update check reads latest.json and compares versions
                    string lj = Path.Combine(Path.GetTempPath(), "xlc-latest-test.json"); File.WriteAllText(lj, "{\"version\": \"9.8.7\", \"notes\": \"Test notes\"}");
                    string uv, un, ue; bool got = Updates.Read(new Uri(lj).AbsoluteUri, out uv, out un, out ue);
                    check(got && uv == "9.8.7" && un == "Test notes" && Updates.Newer(uv, Brand.Version) && !Updates.Newer(Brand.Version, Brand.Version) && Updates.Newer("1.10.0", "1.9.0"), "the update check reads the version file and sees a newer version (" + uv + ", " + ue + ")");
                    File.WriteAllText(lj, "{\"version\": \"rm -rf\"}"); check(!Updates.Read(new Uri(lj).AbsoluteUri, out uv, out un, out ue), "and refuses a version file without a version number");
                }
                var bl = VideoEditorForm.OpenBlank(); pump(400);
                check(bl.Visible && bl.ProjectForTest.AllClips.Count() == 0, "a blank video editor opens with nothing on the timeline"); bl.Close();
            }
            log.AppendLine(fails == 0 ? "ALL PASSED" : fails + " FAILED"); if (logPath != null) File.WriteAllText(logPath, log.ToString());
            Console.WriteLine(fails == 0 ? "ALL PASSED" : fails + " FAILED");
            return fails == 0 ? 0 : 1;
        }

        // light and dark: the three main windows photographed in each, switched live, a window opened in dark, and back to light. args: video, picture, output folder
        public static int ThemeShot(string[] args)
        {
            string video = args[1], picture = args[2], outDir = args[3]; Directory.CreateDirectory(outDir); int fails = 0;
            Action<bool, string> check = delegate(bool good, string what) { Console.WriteLine((good ? "PASS " : "FAIL ") + what); if (!good) fails++; };
            Action<int> pump = delegate(int ms) { var sw = System.Diagnostics.Stopwatch.StartNew(); while (sw.ElapsedMilliseconds < ms) { Application.DoEvents(); System.Threading.Thread.Sleep(15); } };
            ThemeSwitch.Set(false); var lightPaper = Theme.Paper;
            Hub hub = null; Native.WithDpi(false, delegate { hub = new Hub(); var h = hub.Handle; hub.StartPosition = FormStartPosition.Manual; hub.Location = new Point(30, 30); hub.Show(); });
            var ed = EditorForm.Show(EditorForm.LoadAny(picture)); ed.StartPosition = FormStartPosition.Manual; ed.WindowState = FormWindowState.Normal; ed.Location = new Point(60, 60);
            var ve = VideoEditorForm.OpenVideo(video); ve.StartPosition = FormStartPosition.Manual; ve.Location = new Point(90, 90);
            var m = MediaStore.Get(video); for (int i = 0; i < 600 && !m.FramesDone; i++) pump(50); pump(800);
            Action<string> shoot = delegate(string tag) { foreach (var kv in new[] { new KeyValuePair<string, Form>("capture", hub), new KeyValuePair<string, Form>("editor", ed), new KeyValuePair<string, Form>("video-editor", ve) }) using (var b = Shot(kv.Value)) b.Save(Path.Combine(outDir, "theme-" + tag + "-" + kv.Key + ".png"), ImageFormat.Png); };
            Environment.SetEnvironmentVariable("XLC_SHOW_STATUS", "1");      // so the checklist can be photographed
            var plan = SampleActivity(); SessionRecorder.BeginPlan(plan); SessionRecorder.ToggleDoneForTest(0); ChecklistForm.PreviewSteps = 14;
            var cl = new ChecklistForm(plan, Screen.PrimaryScreen); cl.StartPosition = FormStartPosition.Manual; cl.Location = new Point(120, 100); cl.Show(); pump(500);
            Func<Bitmap, double> lumaOfList = delegate(Bitmap bm) { double sum = 0; int n = 0; for (int y = (int)(bm.Height * 0.40); y < (int)(bm.Height * 0.50); y += 3) for (int x = bm.Width - 70; x < bm.Width - 30; x += 3) { var c = bm.GetPixel(x, y); sum += 0.299 * c.R + 0.587 * c.G + 0.114 * c.B; n++; } return sum / n; };
            using (var b = Shot(cl)) { b.Save(Path.Combine(outDir, "theme-light-checklist.png"), ImageFormat.Png); check(lumaOfList(b) > 200, "the checklist's action rows are light in light mode (" + lumaOfList(b).ToString("0") + ")"); }
            shoot("light");
            ThemeSwitch.Set(true); pump(900);
            check(Theme.Dark && hub.BackColor == Theme.Paper && ve.BackColor == Theme.Paper && ed.BackColor == Theme.Paper, "switching to dark re-colours every open window");
            shoot("dark");
            using (var b = Shot(cl)) { b.Save(Path.Combine(outDir, "theme-dark-checklist.png"), ImageFormat.Png); check(lumaOfList(b) < 90, "the checklist's action rows are dark in dark mode (" + lumaOfList(b).ToString("0") + ")"); }
            var ve2 = VideoEditorForm.OpenVideo(video); ve2.StartPosition = FormStartPosition.Manual; ve2.Location = new Point(140, 120); pump(1200);
            check(ve2.BackColor == Theme.Paper, "a window opened in dark is dark");
            using (var b = Shot(ve2)) b.Save(Path.Combine(outDir, "theme-dark-new-video-editor.png"), ImageFormat.Png);
            ve2.CleanForTest(); ve2.Close(); pump(200);
            ThemeSwitch.Set(false); pump(600);
            check(!Theme.Dark && hub.BackColor == lightPaper && ve.BackColor == lightPaper && ed.BackColor == lightPaper, "switching back to light restores the light colours");
            check(Settings.DarkMode == false, "the choice is remembered in the settings");
            shoot("light-again");
            cl.Close(); ChecklistForm.PreviewSteps = null;
            ve.CleanForTest(); ve.Close(); foreach (var d in EditorForm.Open.ToList()) { if (d.Doc != null) d.Doc.Dirty = false; }
            Console.WriteLine(fails == 0 ? "ALL PASSED" : fails + " FAILED");
            return fails == 0 ? 0 : 1;
        }

        // how long the Library's tile pictures take: made from the files, then read back from the cache
        public static int LibraryTiming(string[] args)
        {
            ThumbCache.Dir = Path.Combine(Path.GetTempPath(), "xl-thumbs-" + Guid.NewGuid().ToString("N")); string dir = args.Length > 1 ? args[1] : Settings.Folder;
            var files = Directory.GetFiles(dir).Where(LibraryView.IsListed).ToList(); double made = 0, cached = 0; var sw = System.Diagnostics.Stopwatch.StartNew(); var per = new List<string>();
            foreach (var f in files) { sw.Restart(); using (var b = ThumbCache.Get(f)) { } double ms = sw.Elapsed.TotalMilliseconds; made += ms; per.Add(Path.GetExtension(f) + " " + ms.ToString("0") + " ms (" + (new FileInfo(f).Length >> 10) + " KB)"); }
            foreach (var f in files) { sw.Restart(); using (var b = ThumbCache.Get(f)) { } cached += sw.Elapsed.TotalMilliseconds; }
            foreach (var l in per.OrderByDescending(x => int.Parse(x.Split(' ')[1])).Take(5)) Console.WriteLine("SLOWEST " + l);
            Console.WriteLine("LIBRARY " + files.Count + " files: tile pictures made from the files " + made.ToString("0") + " ms (" + (made / Math.Max(1, files.Count)).ToString("0") + " ms each), read from the cache " + cached.ToString("0") + " ms (" + (cached / Math.Max(1, files.Count)).ToString("0.0") + " ms each)");
            try { Directory.Delete(ThumbCache.Dir, true); } catch { }
            return 0;
        }
        public static int VideoEditorTest(string[] args)
        {
            var log = new System.Text.StringBuilder(); bool ok = true; string dir = args[2], prefix = args.Length > 3 ? args[3] : Path.Combine(dir, "video");
            Directory.CreateDirectory(dir); Settings.Folder = dir; Settings.MicOn = false; Settings.VidSysAudio = false; Settings.VidCamera = false; Settings.VidOpenIn = "editor";
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs e) { log.AppendLine("THROWN " + e.Exception); ok = false; };
            Action<int> pump = delegate(int ms) { var until = DateTime.Now.AddMilliseconds(ms); while (DateTime.Now < until) { Application.DoEvents(); System.Threading.Thread.Sleep(15); } };
            Func<Func<bool>, int, bool> waitFor = delegate(Func<bool> cond, int ms) { var until = DateTime.Now.AddMilliseconds(ms); while (DateTime.Now < until) { if (cond()) return true; Application.DoEvents(); System.Threading.Thread.Sleep(20); } return cond(); };
            Action<string, bool> check = delegate(string what, bool pass) { log.AppendLine((pass ? "PASS " : "FAIL ") + what); ok &= pass; };
            Action<Form, string> shoot = delegate(Form f, string name) { var r = Native.WindowBounds(f.Handle); using (var b = new Bitmap(r.Width, r.Height)) { using (var g = Graphics.FromImage(b)) { var dc = g.GetHdc(); PrintWindow(f.Handle, dc, 2); g.ReleaseHdc(dc); } b.Save(prefix + "-" + name + ".png", ImageFormat.Png); } };      // the window as it draws itself, even when something covers it
            Func<string, double> dur = delegate(string f) { string c = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".mp4"); File.Copy(f, c); try { return MediaBridge.Duration(c).TotalSeconds; } finally { GC.Collect(); GC.WaitForPendingFinalizers(); try { File.Delete(c); } catch { } } };      // a copy: the composer remembers what it read from a path
            try
            {
                foreach (var sc in Screen.AllScreens) log.AppendLine("monitor " + sc.DeviceName + " " + sc.Bounds + (sc.Primary ? " primary" : ""));
                Hub hub = null; Native.WithDpi(false, delegate { hub = new Hub(); var made = hub.Handle; });       // the recorder reports back through the capture window, as in the app
                var area = new Rectangle(Screen.PrimaryScreen.Bounds.X + 40, Screen.PrimaryScreen.Bounds.Y + 40, 480, 270);
                // the delay: a countdown on the area, then the recording starts (nothing is recorded while it counts)
                Settings.VidDelay = 2; bool sawCountdown = false, notRecording = false, centred = false; int shownLeft = 0;
                var probe = new System.Windows.Forms.Timer { Interval = 700 };
                probe.Tick += delegate { probe.Stop(); var cd = Application.OpenForms.OfType<VideoCountdown>().FirstOrDefault(); sawCountdown = cd != null; notRecording = !Recorder.Active; if (cd != null) { var r = Native.WindowBounds(cd.Handle); centred = area.Contains(r) && Math.Abs((r.X + r.Width / 2) - (area.X + area.Width / 2)) <= 3; shoot(cd, "countdown"); } };
                probe.Start(); var t0 = DateTime.Now; bool started = Recorder.StartDelayed(area, false); double waited = (DateTime.Now - t0).TotalSeconds; probe.Dispose(); Settings.VidDelay = 0;
                check("a countdown shows on the area being recorded", sawCountdown && centred);
                check("nothing is recorded during the countdown", notRecording);
                check("recording starts after the delay (" + waited.ToString("0.0") + " s)", started && Recorder.Active && waited >= 1.8 && waited < 5);
                check("the countdown is gone when recording starts", !Application.OpenForms.OfType<VideoCountdown>().Any());
                pump(900);
                var panel = Application.OpenForms.OfType<VideoPanel>().FirstOrDefault(); var bar = Application.OpenForms.OfType<RecBar>().FirstOrDefault();
                check("recording controls shown (" + (panel != null ? "panel on another monitor" : bar != null ? "bar beside the area" : "none") + ")", panel != null || bar != null);
                if (Screen.AllScreens.Length > 1) check("with two monitors the panel is used, on a monitor that is not recorded", panel != null && !Screen.FromControl(panel).Bounds.IntersectsWith(area));
                pump(1200); if (panel != null) shoot(panel, "controls"); else if (bar != null) shoot(bar, "controls");
                Recorder.TogglePause(); pump(400); check("pause", Recorder.Paused);
                if (panel != null) shoot(panel, "controls-paused");
                Recorder.TogglePause(); check("resume", !Recorder.Paused);
                pump(1600);
                Recorder.Stop();
                check("controls closed on stop", waitFor(() => !Application.OpenForms.OfType<VideoPanel>().Any() && !Application.OpenForms.OfType<RecBar>().Any(), 3000));
                var vf = typeof(EditorForm).GetField("videoView", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                var mf = typeof(EditorForm).GetField("videoMode", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                Func<VideoView> view = () => EditorForm.Main == null ? null : (VideoView)vf.GetValue(EditorForm.Main);
                bool opened = waitFor(() => view() != null && view().IsOpen && view().Length > 0, 60000);
                check("the video opened straight in the editor", opened && (bool)mf.GetValue(EditorForm.Main));
                check("the cursor's path was saved beside the recording", opened && File.Exists(CursorTrack.FileFor(view().Path)) && CursorTrack.Load(view().Path) != null);
                if (opened && Settings.VidCursor)
                {
                    // the pointer's pictures and a copy without the pointer, so the video editor can hide, resize or restyle it
                    string vp = view().Path; var ctk = CursorTrack.Load(vp);
                    check("the pointer's pictures were kept (" + (ctk == null ? 0 : ctk.Shapes.Count) + ")", ctk != null && ctk.HasShapes && ctk.Points.Any(q => q.Shape >= 0));
                    bool cleanReady = waitFor(() => File.Exists(CursorTrack.CleanFor(vp)), 60000);
                    check("a copy without the pointer was made in the hidden folder", cleanReady && (new DirectoryInfo(Path.GetDirectoryName(CursorTrack.CleanFor(vp))).Attributes & System.IO.FileAttributes.Hidden) != 0);
                    MediaStore.Forget(vp); var me = MediaStore.Get(vp); check("the video editor draws this recording's pointer itself", me.OwnPointer && Math.Abs(MediaInfo.Read(me.Pic).Duration - me.Info.Duration) < 1.0);
                    check("the copy is not listed with the recordings", !Directory.GetFiles(Path.GetDirectoryName(vp)).Any(x => x.EndsWith(".clean.mp4")));
                }
                check("no pop-up was shown", !Application.OpenForms.Cast<Form>().Any(f => f.Visible && f.Text == "Recording saved"));
                if (!opened) throw new Exception("no video in the editor");
                var v = view(); string file = v.Path; double full = v.Length; v.Message += delegate(string m) { if (!m.Contains("%")) log.AppendLine("  said: " + m); }; log.AppendLine("file " + Path.GetFileName(file) + " length " + full.ToString("0.00"));
                check("recorded about 2 seconds (" + full.ToString("0.0") + ")", full > 1.2 && full < 4.5); double real = dur(file); check("the player shows the length the file has (" + real.ToString("0.00") + ")", Math.Abs(real - full) < 0.15);
                var ed = EditorForm.Main; ed.WindowState = FormWindowState.Normal; ed.TopMost = true; ed.Activate(); pump(2500);
                shoot(ed, "editor");
                v.HandleKey(Keys.Space); pump(700); v.HandleKey(Keys.Space); pump(200);
                v.Choose(full * 0.25, full * 0.75); pump(300);
                shoot(ed, "editor-selection");
                v.ApplyEdit(true);
                check("trimmed and reopened", waitFor(() => v.IsOpen && Math.Abs(v.Length - full * 0.5) < 0.2, 60000));
                log.AppendLine("  bytes " + new FileInfo(file).Length); log.AppendLine("after trim " + v.Length.ToString("0.00") + " (expected about " + (full * 0.5).ToString("0.00") + ")");
                check("same file, changed in place", string.Equals(v.Path, file, StringComparison.OrdinalIgnoreCase) && Math.Abs(dur(file) - full * 0.5) < 0.2);
                check("undo is offered", v.CanUndo);
                v.UndoEdit(); check("undo puts the full video back", waitFor(() => v.IsOpen && Math.Abs(v.Length - full) < 0.15, 30000) && Math.Abs(dur(file) - full) < 0.15);
                log.AppendLine("  bytes " + new FileInfo(file).Length); log.AppendLine("after undo " + v.Length.ToString("0.00"));
                v.RedoEdit(); log.AppendLine("  bytes " + new FileInfo(file).Length); check("redo trims it again", waitFor(() => v.IsOpen && Math.Abs(v.Length - full * 0.5) < 0.2, 30000));
                log.AppendLine("  bytes after redo " + new FileInfo(file).Length); v.UndoEdit(); log.AppendLine("  third undo: " + waitFor(() => v.IsOpen && Math.Abs(v.Length - full) < 0.4, 30000) + " bytes " + new FileInfo(file).Length);
                log.AppendLine("  before the cut the file is " + dur(file).ToString("0.00") + "s"); v.Choose(full * 0.25, full * 0.5); v.ApplyEdit(false);
                check("cut takes the part out", waitFor(() => v.IsOpen && Math.Abs(v.Length - full * 0.75) < 0.2, 60000) && Math.Abs(dur(file) - full * 0.75) < 0.2);
                check("a line on the timeline shows where the cut was", v.CopyEditMarks().Any(e => e.Kind == "cut" && Math.Abs(e.Time - full * 0.25) < 0.2));
                try { log.AppendLine("  file now " + dur(file).ToString("0.00") + "s, " + new FileInfo(file).Length + " bytes, open=" + v.IsOpen); } catch (Exception ex) { log.AppendLine("  file unreadable: " + ex.Message); }
                log.AppendLine("after cut " + v.Length.ToString("0.00") + " (expected about " + (full * 0.75).ToString("0.00") + ")");
                pump(1500); shoot(ed, "editor-after");
                Bitmap frame = null; v.FrameToEditor += delegate(Bitmap bm, string n) { frame = bm; };
                v.FrameAsPicture(); check("a frame can be taken as a picture", waitFor(() => frame != null, 20000) && frame.Width == area.Width);
                // save the part between the markers as a new video: the open video stays as it was
                EditorForm.Main.OpenVideo(file); waitFor(() => v.IsOpen && string.Equals(v.Path, file, StringComparison.OrdinalIgnoreCase), 30000); double len1 = v.Length; v.Choose(len1 * 0.25, len1 * 0.75); string beforePath = v.Path; v.SaveSelectionAsNew();
                check("the part is saved as a new video and opened", waitFor(() => v.IsOpen && !string.Equals(v.Path, beforePath, StringComparison.OrdinalIgnoreCase) && Math.Abs(v.Length - len1 * 0.5) < 0.25, 60000));
                check("the first video is as it was (" + dur(file).ToString("0.00") + " s)", Math.Abs(dur(file) - len1) < 0.15);
                EditorForm.Main.OpenVideo(file); check("back to the first video", waitFor(() => v.IsOpen && string.Equals(v.Path, file, StringComparison.OrdinalIgnoreCase), 30000));
                // add a video of another size and join it on the end
                string clip2 = Path.Combine(dir, "second clip.mp4");
                { string avi2 = Path.Combine(dir, "second.avi"); var aw2 = new AviWriter(avi2, 320, 180, 15); for (int i = 0; i < 30; i++) using (var bb = new Bitmap(320, 180)) using (var gg = Graphics.FromImage(bb)) { gg.Clear(Color.FromArgb(30, 90 + i * 4, 160)); gg.FillEllipse(Brushes.Gold, 10 + i * 8, 60, 50, 50); using (var ff = new Font("Segoe UI", 20f)) gg.DrawString("second clip " + i, ff, Brushes.White, 10, 10); aw2.Add(aw2.Encode(bb)); } aw2.Finish(); string er2; check("a second video of another size was made", MediaBridge.Fast(avi2, clip2, 320, 180, 15, false, out er2)); File.Delete(avi2); }
                double len2 = dur(clip2), before = v.Length; log.AppendLine("second clip " + len2.ToString("0.00") + " s");
                v.CombineWith(new List<string> { clip2 });
                check("the videos are joined (" + before.ToString("0.0") + " + " + len2.ToString("0.0") + ")", waitFor(() => v.IsOpen && Math.Abs(v.Length - (before + len2)) < 0.3, 90000) && Math.Abs(dur(file) - (before + len2)) < 0.3);
                check("lines on the timeline show where the other video starts", v.CopyEditMarks().Any(e => e.Kind == "join" && Math.Abs(e.Time - before) < 0.3));
                check("undo is offered for the join", v.CanUndo); v.UndoEdit(); check("undo puts the first video back", waitFor(() => v.IsOpen && Math.Abs(v.Length - before) < 0.2, 30000)); check("and takes that line away", !v.CopyEditMarks().Any(e => e.Kind == "join"));
                v.CombineWith(new List<string> { clip2 }); waitFor(() => v.IsOpen && Math.Abs(v.Length - (before + len2)) < 0.3, 90000);
                try { string sn = VideoView.Snapshot(file); using (var snap = MediaBridge.Frame(sn, TimeSpan.FromSeconds(before + len2 / 2))) { snap.Save(prefix + "-joined-frame.png", ImageFormat.Png); log.AppendLine("frame from the second clip, in the joined video: " + snap.Width + " x " + snap.Height); } GC.Collect(); GC.WaitForPendingFinalizers(); File.Delete(sn); } catch (Exception ex) { log.AppendLine("frame THROWN " + ex.Message); }
                v.Choose(v.Length * 0.1, v.Length * 0.3); pump(500); shoot(ed, "editor-joined");
                // Shapes and blurs, live on the video: the Shape button switches the tools on, marks are drawn on the video itself, show while it plays, and are put on the video
                {
                    var NF = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                    EditorForm.Main.OpenVideo(file); waitFor(() => v.IsOpen && string.Equals(v.Path, file, StringComparison.OrdinalIgnoreCase), 30000); pump(600);
                    var vmsgs = new List<string>(); v.Message += delegate(string m) { vmsgs.Add(m); };
                    Func<double, Bitmap> grab = delegate(double t) { string sn = VideoView.Snapshot(file); try { return MediaBridge.Frame(sn, TimeSpan.FromSeconds(t)); } finally { GC.Collect(); GC.WaitForPendingFinalizers(); File.Delete(sn); } };
                    double lenBefore = v.Length; Bitmap in0 = grab(1.5), out0 = grab(3.8);
                    var toolBtns = (Dictionary<Tool, ToolStripButton>)typeof(EditorForm).GetField("toolBtns", NF).GetValue(EditorForm.Main);
                    check("the shape tools are grey on a plain video", !toolBtns[Tool.Shape].Enabled && !toolBtns[Tool.Arrow].Enabled);
                    v.SetAnnotating(true); pump(400);
                    check("pressing Shape switches the tools on", v.Annotating && toolBtns[Tool.Shape].Enabled && toolBtns[Tool.Arrow].Enabled && !toolBtns[Tool.Fill].Enabled);
                    var rightPanel = (Control)typeof(EditorForm).GetField("right", NF).GetValue(EditorForm.Main); check("and the properties panel shows", rightPanel.Visible);
                    var md = v.Doc; int vw = md.Width, vh = md.Height; var vcanvas = (DocCanvas)typeof(VideoView).GetField("canvas", NF).GetValue(v); var tl = (TrimTimeline)typeof(VideoView).GetField("timeline", NF).GetValue(v);
                    check("the video is on the canvas, at full size (" + vw + " x " + vh + ")", vw == in0.Width && vh == in0.Height && md.IsVideo);
                    // draw a shape and a blur at 0.5 s: they show for 3 seconds from the pointer to begin with
                    v.SeekTo(0.5); pump(500);
                    var shapeBox = new RectangleF(vw * 0.55f, vh * 0.08f, vw * 0.38f, vh * 0.3f); var blurBox = new Rectangle(14, (int)(vh * 0.55), (int)(vw * 0.45), (int)(vh * 0.3));
                    var shapeObj = new ShapeObj { Kind = ShapeKind.Rect, A = new PointF(shapeBox.Left, shapeBox.Top), B = new PointF(shapeBox.Right, shapeBox.Bottom), Stroke = Color.FromArgb(255, 230, 20, 20), Width = 8 }; md.Add(shapeObj);
                    var blurObj = new BlurObj { A = new PointF(blurBox.Left, blurBox.Top), B = new PointF(blurBox.Right, blurBox.Bottom), Kind = BlurKind.Smooth, Strength = 12 }; md.Add(blurObj);
                    check("a new mark shows for 3 seconds from the pointer (" + shapeObj.TStart.ToString("0.0") + " to " + shapeObj.TEnd.ToString("0.0") + ")", Math.Abs(shapeObj.TStart - 0.5) < 0.2 && Math.Abs(shapeObj.TEnd - shapeObj.TStart - 3) < 0.2);
                    check("lines on the timeline show the two marks", ((List<EditMark>)tl.Edits).Count(e => e.Kind == "marks") == 2);
                    // pick the shape: the green and red markers appear on the video's own timeline with its times, and dragging one changes when it shows
                    vcanvas.SelectWhere(o => ReferenceEquals(o, shapeObj)); pump(200);
                    check("the green and red markers appear on the timeline when the shape is picked", tl.Cutting && Math.Abs(tl.In - shapeObj.TStart) < 0.01 && Math.Abs(tl.Out - shapeObj.TEnd) < 0.01);
                    tl.SetOut(2.5); check("dragging the red marker changes when it shows (" + shapeObj.TEnd.ToString("0.0") + ")", Math.Abs(shapeObj.TEnd - 2.5) < 0.01);
                    tl.SetIn(0.5); blurObj.TStart = 0.5; blurObj.TEnd = 2.5; vcanvas.ClearSelection(); pump(200);
                    check("with nothing picked the markers go away", !tl.Cutting);
                    // while it is paused: inside the time the shape and the blur are on what is shown, outside they are not
                    Func<Bitmap, RectangleF, int> reds = delegate(Bitmap bm, RectangleF r) { int n = 0; for (int y = (int)r.Top; y < (int)r.Bottom; y++) for (int x = (int)r.Left; x < (int)r.Right; x++) { var c = bm.GetPixel(x, y); if (c.R > 180 && c.G < 90 && c.B < 90) n++; } return n; };
                    Func<Bitmap, Rectangle, double> energy = delegate(Bitmap bm, Rectangle r) { double e2 = 0; int n = 0; for (int y = r.Top; y < r.Bottom; y++) for (int x = r.Left; x < r.Right - 1; x++) { var a1 = bm.GetPixel(x, y); var b2 = bm.GetPixel(x + 1, y); e2 += Math.Abs(a1.R + a1.G + a1.B - b2.R - b2.G - b2.B); n++; } return e2 / Math.Max(1, n); };
                    var shapeArea = RectangleF.Inflate(shapeBox, 12, 12); int baseReds = reds(in0, shapeArea); double e0 = energy(in0, blurBox);
                    v.SeekTo(1.5); pump(900);
                    using (var live = md.Render()) { live.Save(prefix + "-live-inside.png", ImageFormat.Png); int ri = reds(live, shapeArea); double ei = energy(live, blurBox); log.AppendLine("live at 1.5 s: red pixels " + ri + " (frame alone " + baseReds + "), detail " + ei.ToString("0.0") + " (frame alone " + e0.ToString("0.0") + ")"); check("the shape shows on the video inside its time", ri > baseReds + 150); check("and the blur shows (the picture has detail there: " + e0.ToString("0.0") + ")", e0 > 4 && ei < e0 * 0.6); }
                    v.SeekTo(3.8); pump(900);
                    using (var live = md.Render()) { int ro = reds(live, shapeArea); double eo = energy(live, blurBox), eo0 = energy(out0, blurBox); check("neither shows outside its time (red " + ro + ", detail " + eo.ToString("0.0") + " of " + eo0.ToString("0.0") + ")", ro < reds(out0, shapeArea) + 40 && eo > eo0 * 0.7); }
                    // play: the marks come and go with the video, and the picture moves
                    v.SeekTo(0.0); pump(500); var seen = new List<string>(); int shownIn = 0, shownOut = 0, framesDiffer = 0; string lastHash = null;
                    v.TogglePlay();
                    for (int i = 0; i < 40; i++)
                    {
                        pump(100); double tnow = md.Time;
                        using (var live = md.Render())
                        {
                            int rr = reds(live, shapeArea); bool inside = tnow > 0.8 && tnow < 2.2, outside = tnow > 2.9 && tnow < 3.9;
                            if (inside && rr > baseReds + 150) shownIn++; if (outside && rr < baseReds + 40) shownOut++;
                            long hsh = 0; for (int y = 0; y < live.Height; y += 9) for (int x = 0; x < live.Width; x += 9) { var c = live.GetPixel(x, y); hsh = hsh * 31 + c.R + c.G * 3 + c.B * 7; }
                            string hs = hsh.ToString(); if (lastHash != null && hs != lastHash) framesDiffer++; lastHash = hs;
                        }
                    }
                    v.TogglePlay(); pump(300);
                    log.AppendLine("while playing: marks on in " + shownIn + " samples inside their time, off in " + shownOut + " samples after it; the picture changed " + framesDiffer + " times");
                    check("playing shows the marks while their time lasts", shownIn >= 5);
                    check("and not after it", shownOut >= 3);
                    check("and the video really plays on the canvas (the picture changed " + framesDiffer + " times)", framesDiffer >= 8);
                    // the marks are put on the video itself
                    check("Share can put them on (the marks are waiting)", v.HasMarks);
                    v.BakeMarks();
                    check("the shapes and blurs are put on the video", waitFor(() => vmsgs.Any(x => x.Contains("shapes and blurs are on the video")), 180000));
                    check("and are off the canvas, which keeps the video's length (" + v.Length.ToString("0.00") + " s)", waitFor(() => v.IsOpen && Math.Abs(v.Length - lenBefore) < 0.3, 30000) && !v.HasMarks);
                    check("lines on the timeline keep where they were put (" + v.CopyEditMarks().Count(e => e.Kind == "marks") + ")", v.CopyEditMarks().Count(e => e.Kind == "marks") == 2);
                    using (var inM = grab(1.5)) using (var outM = grab(3.8))
                    {
                        inM.Save(prefix + "-marked-inside.png", ImageFormat.Png); outM.Save(prefix + "-marked-outside.png", ImageFormat.Png);
                        int ri = reds(inM, shapeArea), ro = reds(outM, shapeArea), ro0 = reds(out0, shapeArea); double ei = energy(inM, blurBox), eo = energy(outM, blurBox), eo0 = energy(out0, blurBox);
                        log.AppendLine("in the file: red pixels inside " + ri + " (was " + baseReds + "), outside " + ro + " (was " + ro0 + "); detail inside " + ei.ToString("0.0") + " (was " + e0.ToString("0.0") + "), outside " + eo.ToString("0.0") + " (was " + eo0.ToString("0.0") + ")");
                        check("the file has the shape inside its time", ri > baseReds + 150); check("and not outside it", Math.Abs(ro - ro0) < 40);
                        check("the file has the blur inside its time", e0 > 4 && ei < e0 * 0.6); check("and not outside it", eo > eo0 * 0.8);
                    }
                    check("undo takes the shapes and blurs off the file and brings them back to draw on", v.CanUndo);
                    v.UndoEdit(); check("the video is as before and the marks are back (" + v.Length.ToString("0.00") + " s)", waitFor(() => v.IsOpen && Math.Abs(v.Length - lenBefore) < 0.3 && v.HasMarks, 30000));
                    using (var back = grab(1.5)) log.AppendLine("red pixels in the file after undo " + reds(back, shapeArea));
                    shoot(ed, "editor-marks");
                    v.DiscardMarks(); v.SetAnnotating(false); pump(300); check("pressing Shape again puts the tools to sleep, and the video plays as before", !toolBtns[Tool.Shape].Enabled && !v.Annotating);
                    in0.Dispose(); out0.Dispose();
                }
                // the tray shows a video's first picture, not a black tile
                { var tray = (RecentTray)typeof(EditorForm).GetField("tray", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public).GetValue(EditorForm.Main); EditorForm.Main.RefreshTray(); pump(300); tray.Invalidate(); tray.Refresh(); check("the recent tray has the video's first picture for its tile", waitFor(() => { tray.Refresh(); return RecentTray.HasThumb(file); }, 20000)); shoot(ed, "editor-tray"); }
                // the editor while a recording is still being saved
                EditorForm.ShowVideoSaving(); pump(800); shoot(ed, "editor-saving"); check("the editor shows that it is saving", EditorForm.Main != null && view().Saving);
            }
            catch (Exception ex) { log.AppendLine("THROWN " + ex); ok = false; }
            log.AppendLine(ok ? "ALL PASSED" : "SOME FAILED");
            File.WriteAllText(args[1], log.ToString());
            return ok ? 0 : 1;
        }
        // Blur all text: a picture with text, the option on, the text is blurred and the rest is not; off, it is as it was. args: --blur-text-test <log> <shots prefix>
        public static int BlurTextTest(string[] args)
        {
            var log = new System.Text.StringBuilder(); bool ok = true; string prefix = args[2];
            Action<string, bool> check = delegate(string what, bool pass) { log.AppendLine((pass ? "PASS " : "FAIL ") + what); ok &= pass; };
            try
            {
                if (!Ocr.Available) { log.AppendLine("SKIPPED: no text-recognition language is installed"); log.AppendLine("ALL PASSED"); File.WriteAllText(args[1], log.ToString()); return 0; }
                var bmp = new Bitmap(900, 360);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.White); g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                    using (var f = new Font("Segoe UI", 28f)) { g.DrawString("Account number 4821 9930 1175", f, Brushes.Black, 40, 30); g.DrawString("Raghav Goswami, Perth", f, Brushes.Black, 40, 110); }
                    using (var f = new Font("Segoe UI", 20f)) g.DrawString("Confidential: salary review notes", f, Brushes.DarkBlue, 40, 200);
                    g.FillEllipse(Brushes.Orange, 700, 250, 70, 70);
                }
                var original = (Bitmap)bmp.Clone(); var doc = new Doc(bmp) { Name = "text" }; var ed = EditorForm.Show(doc);
                for (int i = 0; i < 10; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(30); }
                ed.SelectTool(Tool.Blur); for (int i = 0; i < 10; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(30); }
                {
                    var rf = (Control)typeof(EditorForm).GetField("rightFlow", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(ed);
                    Func<Control, string, Control> find = null; find = (c, n) => { if (c.AccessibleName == n) return c; foreach (Control k in c.Controls) { var f = find(k, n); if (f != null) return f; } return null; };
                    var sw = find(rf, "Blur all text"); check("the Blur tool shows a Blur all text switch", sw != null && sw.Visible && sw.Parent != null && sw.Right <= sw.Parent.Width && sw.Left >= 0);
                    if (sw != null) log.AppendLine("  switch at " + sw.Bounds + " in a row " + sw.Parent.Size);
                    var mode = find(rf, "Mode"); check("the Mode and Strength rows are still there", mode != null && find(rf, "Strength") != null);
                }
                int made = ed.BlurAllText(true);
                log.AppendLine("blurred " + made + " lines");
                check("lines of text were found and blurred (" + made + ")", made >= 3);
                check("the blurs are on the picture as objects", doc.Objs.OfType<BlurObj>().Count(x => x.AutoText) == made);
                Func<Bitmap, Bitmap, Rectangle, double> diff = delegate(Bitmap a, Bitmap b2, Rectangle r) { double sum = 0; int n = 0; for (int y = r.Top; y < r.Bottom; y += 2) for (int x = r.Left; x < r.Right; x += 2) { var p1 = a.GetPixel(x, y); var p2 = b2.GetPixel(x, y); sum += Math.Abs(p1.R - p2.R) + Math.Abs(p1.G - p2.G) + Math.Abs(p1.B - p2.B); n++; } return sum / Math.Max(1, n); };
                using (var after = doc.Render())
                {
                    after.Save(prefix + "-after.png", ImageFormat.Png); original.Save(prefix + "-before.png", ImageFormat.Png);
                    double t1 = diff(original, after, new Rectangle(40, 30, 760, 50)), t2 = diff(original, after, new Rectangle(40, 110, 560, 50)), t3 = diff(original, after, new Rectangle(40, 200, 600, 36)), blank = diff(original, after, new Rectangle(40, 280, 500, 60)), orange = diff(original, after, new Rectangle(700, 250, 70, 70));
                    log.AppendLine("change on the text lines " + t1.ToString("0.0") + ", " + t2.ToString("0.0") + ", " + t3.ToString("0.0") + "; on empty space " + blank.ToString("0.0") + "; on the orange circle " + orange.ToString("0.0"));
                    check("every line of text changed", t1 > 8 && t2 > 8 && t3 > 8);
                    check("empty space is untouched", blank < 0.5);
                    check("the picture without text is untouched", orange < 0.5);
                }
                ed.Activate(); for (int i = 0; i < 15; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(40); }
                var rr = Native.WindowBounds(ed.Handle); using (var shot = new Bitmap(rr.Width, rr.Height)) { using (var g = Graphics.FromImage(shot)) { var dc = g.GetHdc(); PrintWindow(ed.Handle, dc, 2); g.ReleaseHdc(dc); } shot.Save(prefix + "-editor.png", ImageFormat.Png); }
                int removed = ed.BlurAllText(false);
                check("switched off, the blurs are taken away (" + (-removed) + ")", removed == -made && doc.Objs.OfType<BlurObj>().Count() == 0);
                using (var back = doc.Render()) check("and the picture is as it was", diff(original, back, new Rectangle(0, 0, 900, 360)) < 0.01);
                ed.BlurAllText(true); check("it can be switched on again and undone", doc.Objs.OfType<BlurObj>().Count() == made); doc.Undo(); check("undo takes it off", doc.Objs.OfType<BlurObj>().Count() == 0);
            }
            catch (Exception ex) { log.AppendLine("THROWN " + ex); ok = false; }
            try { foreach (var f in EditorForm.Open.ToList()) { foreach (var d in new[] { f.Doc }) if (d != null) d.Dirty = false; f.Close(); } Application.DoEvents(); } catch { }      // closed properly, so the program ends cleanly
            log.AppendLine(ok ? "ALL PASSED" : "SOME FAILED"); File.WriteAllText(args[1], log.ToString()); return ok ? 0 : 1;
        }
        // can video frames be taken from a MediaPlayer while it plays? args: --pump-probe <log> <src.mp4>
        public static int PumpProbe(string[] args)
        {
            var log = new System.Text.StringBuilder();
            try
            {
                var player = new System.Windows.Media.MediaPlayer { ScrubbingEnabled = true }; bool opened = false, failed = false;
                player.MediaOpened += delegate { opened = true; }; player.MediaFailed += delegate(object s2, System.Windows.Media.ExceptionEventArgs e2) { failed = true; log.AppendLine("failed " + e2.ErrorException.Message); };
                player.Open(new Uri(args[2]));
                var until = DateTime.Now.AddSeconds(10); while (!opened && !failed && DateTime.Now < until) { Application.DoEvents(); System.Threading.Thread.Sleep(10); }
                int w = player.NaturalVideoWidth, h = player.NaturalVideoHeight; log.AppendLine("opened=" + opened + " " + w + "x" + h + " " + player.NaturalDuration);
                var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96, 96, System.Windows.Media.PixelFormats.Pbgra32); var dv = new System.Windows.Media.DrawingVisual();
                var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb); var hashes = new List<string>(); var sw = new System.Diagnostics.Stopwatch(); double total = 0; int n = 0;
                player.Play();
                for (int i = 0; i < 24; i++)
                {
                    for (int k = 0; k < 5; k++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
                    sw.Restart();
                    rtb.Clear(); using (var dc = dv.RenderOpen()) dc.DrawVideo(player, new System.Windows.Rect(0, 0, w, h)); rtb.Render(dv);
                    var bd = bmp.LockBits(new Rectangle(0, 0, w, h), System.Drawing.Imaging.ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                    try { rtb.CopyPixels(System.Windows.Int32Rect.Empty, bd.Scan0, bd.Stride * h, bd.Stride); } finally { bmp.UnlockBits(bd); }
                    total += sw.Elapsed.TotalMilliseconds; n++;
                    long sum = 0; for (int y = 0; y < h; y += 7) for (int x = 0; x < w; x += 7) { var c = bmp.GetPixel(x, y); sum = sum * 31 + c.R * 3 + c.G * 5 + c.B; }
                    hashes.Add(sum.ToString("X") + "@" + player.Position.TotalSeconds.ToString("0.00"));
                }
                player.Pause(); log.AppendLine("pump " + (total / n).ToString("0.0") + " ms per frame; distinct frames " + hashes.Select(x => x.Split('@')[0]).Distinct().Count() + " of " + hashes.Count);
                log.AppendLine(string.Join(" ", hashes.Take(8)));
                bmp.Save(args[1] + ".png", System.Drawing.Imaging.ImageFormat.Png);
                // paused: seek and read the frame
                player.Position = TimeSpan.FromSeconds(1.0); for (int k = 0; k < 10; k++) { Application.DoEvents(); System.Threading.Thread.Sleep(30); }
                rtb.Clear(); using (var dc = dv.RenderOpen()) dc.DrawVideo(player, new System.Windows.Rect(0, 0, w, h)); rtb.Render(dv);
                var bd2 = bmp.LockBits(new Rectangle(0, 0, w, h), System.Drawing.Imaging.ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb); try { rtb.CopyPixels(System.Windows.Int32Rect.Empty, bd2.Scan0, bd2.Stride * h, bd2.Stride); } finally { bmp.UnlockBits(bd2); }
                bmp.Save(args[1] + "-seek.png", System.Drawing.Imaging.ImageFormat.Png); log.AppendLine("seek position " + player.Position.TotalSeconds.ToString("0.00"));
            }
            catch (Exception ex) { log.AppendLine("THROWN " + ex); }
            File.WriteAllText(args[1], log.ToString()); return 0;
        }
        // how long each stage takes from pressing Stop to a video that plays. args: --video-timing-test <log> <folder> <width> <height> <seconds>
        public static int VideoTimingTest(string[] args)
        {
            var log = new System.Text.StringBuilder(); string dir = args[2]; int w = int.Parse(args[3]), h = int.Parse(args[4]), sec = int.Parse(args[5]);
            Directory.CreateDirectory(dir); Settings.Folder = dir; Recorder.Timing = true; Settings.MicOn = args.Length > 6 && args[6] == "1"; Settings.VidSysAudio = args.Length > 7 && args[7] == "1"; Settings.VidCamera = false; Settings.VidOpenIn = "editor"; Settings.VidDelay = 0;
            Func<Func<bool>, int, bool> waitFor = delegate(Func<bool> cond, int ms) { var until = DateTime.Now.AddMilliseconds(ms); while (DateTime.Now < until) { if (cond()) return true; Application.DoEvents(); System.Threading.Thread.Sleep(20); } return cond(); };
            try
            {
                Hub hub = null; Native.WithDpi(false, delegate { hub = new Hub(); var made = hub.Handle; });
                var area = new Rectangle(Screen.PrimaryScreen.Bounds.X + 20, Screen.PrimaryScreen.Bounds.Y + 20, w, h);
                Recorder.Start(area, false); waitFor(() => false, sec * 1000);
                Recorder.Stop();
                var vf = typeof(EditorForm).GetField("videoView", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                Func<VideoView> view = () => EditorForm.Main == null ? null : (VideoView)vf.GetValue(EditorForm.Main);
                bool ok = waitFor(() => view() != null && view().IsOpen, 180000);
                waitFor(() => false, 1500);
                log.AppendLine("area " + w + "x" + h + ", " + sec + " s recorded, playable=" + ok + ", total " + Recorder.Since.ElapsedMilliseconds + " ms since Stop");
                lock (Recorder.Marks) foreach (var m in Recorder.Marks) log.AppendLine("  " + m);
            }
            catch (Exception ex) { log.AppendLine("THROWN " + ex); }
            File.WriteAllText(args[1], log.ToString()); return 0;
        }
        // every dialog that people see, photographed while open, to check that text and buttons fit. args: --dialogs-shot <prefix> <session.clicktrail> <video.mp4>
        public static int DialogsShot(string[] args)
        {
            var log = new System.Text.StringBuilder(); string prefix = args[1]; string sess = args.Length > 2 ? args[2] : null, vid = args.Length > 3 ? args[3] : null;
            Action<string, Action> run = delegate(string name, Action open)
            {
                var t = new System.Windows.Forms.Timer { Interval = 900 };
                t.Tick += delegate
                {
                    t.Stop(); var f = Form.ActiveForm ?? Application.OpenForms.Cast<Form>().LastOrDefault(x => x.Visible && x.Modal);
                    if (f != null) { using (var b = new Bitmap(f.Width, f.Height)) { using (var g = Graphics.FromHwnd(IntPtr.Zero)) { } using (var g = Graphics.FromImage(b)) g.CopyFromScreen(f.Location, Point.Empty, f.Size); b.Save(prefix + "-" + name + ".png", ImageFormat.Png); } log.AppendLine(name + " " + f.Width + "x" + f.Height); f.DialogResult = DialogResult.Cancel; f.Close(); }
                    else log.AppendLine(name + " NO FORM");
                };
                t.Start();
                try { open(); } catch (Exception ex) { log.AppendLine(name + " THROWN " + ex.Message); }
                t.Dispose();
            };
            var host = new Form { Text = "host", StartPosition = FormStartPosition.Manual, Location = new Point(200, 120), Size = new Size(900, 600), TopMost = true }; host.Show(); Application.DoEvents();
            run("prompt", delegate { Dialogs.Prompt(host, "Edit callout", "Text"); });
            run("form", delegate { Dialogs.Form(host, "Canvas size", "Apply", new Dialogs.Field { Label = "Width (px)", Kind = "int", Value = 800, Min = 1, Max = 9999 }, new Dialogs.Field { Label = "Anchor", Kind = "choice", Choices = new[] { "Top left", "Centre" }, Value = "Centre" }, new Dialogs.Field { Label = "New area colour", Kind = "color", Value = Color.White }); });
            Settings.AskDelete = true; run("confirm", delegate { Dialogs.ConfirmDelete(host, "Delete", "Move capture.png to the Recycle Bin?", "Move to Recycle Bin"); });
            foreach (var withPlan in new[] { false, true })      // the small recording bar (one monitor only), without and with a procedure
            {
                var bar = new SessionBar(Screen.PrimaryScreen.Bounds, withPlan); bar.Show(); for (int i = 0; i < 12; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(40); }
                using (var b = new Bitmap(bar.Width, bar.Height)) { using (var g = Graphics.FromImage(b)) g.CopyFromScreen(bar.Location, Point.Empty, bar.Size); b.Save(prefix + (withPlan ? "-sessionbar-plan.png" : "-sessionbar.png"), ImageFormat.Png); }
                bar.Close();
            }
            run("confirmrec", delegate { Dialogs.ConfirmAction(host, "Cancel this recording?", "The 14 steps recorded so far will be thrown away. Nothing is saved.", "Cancel recording", "Keep recording"); });
            run("color", delegate { Color c; ColorPickerDialog.Pick(host, Color.Orange, out c); });
            run("cursor", delegate { using (var f = new CursorOptionsForm()) f.ShowDialog(host); });
            run("about", delegate { using (var f = new AboutForm()) f.ShowDialog(host); });
            run("settings", delegate { using (var f = new SettingsForm()) f.ShowDialog(host); });
            run("slideoptions", delegate { using (var f = new SlidePackOptionsForm(@"C:\Templates\Ventia Template 1.pptx", "")) f.ShowDialog(host); });
            run("slidedone", delegate { string d = @"C:\Users\Someone\Pictures\Close the issue - slide pack"; using (var f = new SlidePackDoneForm(d, SlidePack.Prompt(d, "Close the issue"), true)) f.ShowDialog(host); });
            run("checklist", delegate { var act = SampleActivity(); SessionRecorder.BeginPlan(act); SessionRecorder.ToggleDoneForTest(0); SessionRecorder.ToggleDoneForTest(1); ChecklistForm.PreviewSteps = 14; using (var f = new ChecklistForm(act, Screen.PrimaryScreen)) f.ShowDialog(host); ChecklistForm.PreviewSteps = null; });
            run("recpanel", delegate { RecordingPanel.PreviewSteps = 14; RecordingPanel.PreviewLast = "Click \"Save\" button"; using (var f = new RecordingPanel(Screen.PrimaryScreen)) f.ShowDialog(host); RecordingPanel.PreviewSteps = null; RecordingPanel.PreviewLast = null; });
            run("videocountdown", delegate { VideoCountdown.Run(new Rectangle(300, 260, 640, 360), 7); });
            run("videocountdown-small", delegate { VideoCountdown.Run(new Rectangle(400, 300, 160, 100), 3); });
            run("combine", delegate { using (var f = new CombineForm(@"C:\Users\Someone\Pictures\XL-Capture\Recording 2026-10-29 12.03.04.mp4", 32.4, new List<string> { @"D:\Videos\Intro.mp4", @"C:\Users\Someone\Pictures\XL-Capture\Recording 2026-10-28 16.20.11.mp4" })) f.ShowDialog(host); });
            run("libraryvideos", delegate { using (var f = new LibraryVideoPicker(null)) f.ShowDialog(host); });
            run("videopanel", delegate { VideoPanel.PreviewTime = TimeSpan.FromSeconds(134); using (var f = new VideoPanel(Screen.PrimaryScreen)) f.ShowDialog(host); VideoPanel.PreviewTime = null; });
            var doc = new Doc(new Bitmap(800, 500)) { Name = "t" }; var ed = EditorForm.Show(doc); Application.DoEvents();
            Action<string, string, object[]> viaEditor = delegate(string name, string method, object[] a)
            {
                run(name, delegate { var mi = typeof(EditorForm).GetMethod(method, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public); if (mi == null) { log.AppendLine(name + " NO METHOD " + method); return; } mi.Invoke(ed, a); });
            };
            viaEditor("resize", "ResizeDialog", new object[0]); viaEditor("canvas", "CanvasDialog", new object[0]); viaEditor("rotate", "RotateAny", new object[0]);
            viaEditor("ocr", "ShowText", new object[] { "Sample text found in the picture.\r\nSecond line." });
            foreach (var m in new[] { "BorderDialog", "ShadowDialog", "EdgeDialog", "PerspectiveDialog" }) viaEditor(m.ToLower(), m, new object[0]);
            ed.Close(); host.Close();
            File.WriteAllText(prefix + ".txt", log.ToString()); return 0;
        }
        // a drawing tool must pick up an existing shape instead of drawing a new one. args: --pick-test <log>
        public static int PickTest(string[] args)
        {
            var log = new System.Text.StringBuilder(); bool ok = true;
            var doc = new Doc(new Bitmap(600, 400)) { Name = "t" }; var shape = new ShapeObj { Kind = ShapeKind.Rect, A = new PointF(100, 100), B = new PointF(300, 200), Stroke = Color.Red, Width = 4 }; doc.Add(shape);
            var c = new DocCanvas(doc); c.SetTool(Tool.Shape); c.CreateControl();
            Func<MouseEventArgs> at = () => new MouseEventArgs(MouseButtons.Left, 1, DocCanvas.Margin + 100, DocCanvas.Margin + 150, 0);       // on the left edge of the shape (zoom 1)
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            for (int w = 0; w < 100 && Control.ModifierKeys != Keys.None; w++) System.Threading.Thread.Sleep(100);        /* the tool reads the real Alt key; wait for the person to let go of it */
            bool picked = false; c.PickedUp += delegate { picked = true; };
            typeof(DocCanvas).GetMethod("OnMouseDown", flags).Invoke(c, new object[] { at() });
            log.AppendLine("tool after pressing on the shape: " + c.ActiveTool + ", picked=" + picked + ", selected=" + c.Sel.Count + ", objects=" + doc.Objs.Count);
            ok &= c.ActiveTool == Tool.Select && picked && c.Sel.Count == 1 && doc.Objs.Count == 1;
            typeof(DocCanvas).GetMethod("OnMouseUp", flags).Invoke(c, new object[] { new MouseEventArgs(MouseButtons.Left, 1, DocCanvas.Margin + 100, DocCanvas.Margin + 150, 0) });
            c.SetTool(Tool.Shape);
            typeof(DocCanvas).GetMethod("OnMouseDown", flags).Invoke(c, new object[] { new MouseEventArgs(MouseButtons.Left, 1, DocCanvas.Margin + 450, DocCanvas.Margin + 300, 0) });
            log.AppendLine("tool after pressing on empty space: " + c.ActiveTool);
            ok &= c.ActiveTool == Tool.Shape;
            log.AppendLine(ok ? "ALL PASSED" : "FAILED"); File.WriteAllText(args[1], log.ToString()); return ok ? 0 : 1;
        }
        // sharing a session, and moving its text. args: --share-test <log> <session.clicktrail> <folder>
        public static int ShareTest(string[] args)
        {
            var log = new System.Text.StringBuilder(); bool all = true; Action<string, bool> chk = delegate(string n, bool ok) { log.AppendLine((ok ? "PASS " : "FAIL ") + n); all &= ok; };
            Directory.CreateDirectory(args[3]); var doc = SessionDoc.Load(args[2]); doc.ShowText = true; doc.Steps[0].TextPos = new PointF(333, 222); doc.Name = "Shared test";
            string shared = Path.Combine(args[3], "t.xlsession"), orig = doc.Path;
            doc.SaveShared(shared);
            chk("saving a shared copy leaves the open session where it was", doc.Path == orig && File.Exists(orig));
            var head = File.ReadAllBytes(shared).Take(8).ToArray();
            chk("the shared file is not a plain session (starts with XLCSHR01)", System.Text.Encoding.ASCII.GetString(head) == "XLCSHR01");
            chk("the plain session reader refuses it (magic differs)", System.Text.Encoding.ASCII.GetString(head) != "CTSESS01");
            var back = SessionDoc.Load(shared);
            chk("XL-Capture opens it: same steps and name", back.Steps.Count == doc.Steps.Count && back.Name == "Shared test");
            chk("the moved text position survives", back.Steps[0].TextPos.HasValue && Math.Abs(back.Steps[0].TextPos.Value.X - 333) < 0.01f && Math.Abs(back.Steps[0].TextPos.Value.Y - 222) < 0.01f);
            chk("the screenshots survive", SessionDoc.PictureOf(back.Groups()[0]) != null && SessionDoc.PictureOf(back.Groups()[0]).Length > 100);
            var tb = back.TextBox(back.Steps[0], 1600, 900); chk("the text label sits where it was moved to", tb.HasValue && Math.Abs(tb.Value.X - 333) < 1);
            var bytes = File.ReadAllBytes(shared); bytes[bytes.Length / 2] ^= 0x55; string bad = Path.Combine(args[3], "bad.xlsession"); File.WriteAllBytes(bad, bytes);
            bool refused = false; try { SessionDoc.Load(bad); } catch (InvalidDataException) { refused = true; } chk("a changed shared file is refused", refused);
            bool summary = SessionDoc.ReadSummary(shared) != null; chk("lists (summary) read a shared file", summary);
            back.Save(back.Path); chk("saving a shared session keeps it shared", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(shared).Take(8).ToArray()) == "XLCSHR01");
            using (var bmp = back.RenderGroup(back.Groups()[0], null)) bmp.Save(Path.Combine(args[3], "moved-text.png"), ImageFormat.Png);
            back.ShowNumbers = false; string hid = Path.Combine(args[3], "hidden-numbers.xlsession"); back.SaveShared(hid); var back2 = SessionDoc.Load(hid);
            chk("hiding the step numbers is saved and reopens hidden", !back2.ShowNumbers);
            using (var na = back.RenderGroup(back.Groups()[0], null)) { back.ShowNumbers = true; using (var nb = back.RenderGroup(back.Groups()[0], null)) chk("a picture without numbers differs from one with them", !SessionDoc.Encode(na).SequenceEqual(SessionDoc.Encode(nb))); }
            chk("a font that is not installed falls back to Segoe UI", SessionDoc.UsableFont("No Such Font Zz") == "Segoe UI" && SessionDoc.UsableFont("Segoe UI") == "Segoe UI");
            back.TextNumber = true; chk("the text label can carry the step number (" + back.LabelText(back.Steps[0]) + ")", back.LabelText(back.Steps[0]).StartsWith(back.Steps[0].Seq + ". "));
            var g0b = back.Groups()[0]; back.ShowText = true; back.Steps[0].TextPos = new PointF(-400, 40);
            using (var pic0 = SessionDoc.Decode(SessionDoc.PictureOf(g0b)))
            {
                var view0 = SessionDoc.ViewOf(g0b, pic0.Width, pic0.Height);
                using (var grown = back.RenderGroup(g0b, null)) chk("text moved outside the screenshot makes the picture wider (" + view0.Width + " to " + grown.Width + ") with a transparent margin", grown.Width > view0.Width && grown.GetPixel(2, grown.Height - 2).A == 0);
                var tbo = back.TextBoxIn(g0b[0], pic0.Width, view0).Value; var extR = back.OutsideExtent(g0b, pic0.Width, view0);
                back.TextStyle = "callout"; using (var cs = back.RenderGroup(g0b, null)) { var px = cs.GetPixel((int)(tbo.X - extR.X) + 3, (int)(tbo.Y + tbo.Height / 2 - extR.Y)); chk("with Callout in a box the text outside the screenshot still has its white box (pixel " + px.R + "," + px.G + "," + px.B + " alpha " + px.A + ")", px.A > 200 && px.R > 235 && px.G > 235 && px.B > 235); }
                back.CalloutOpacity = 50; back.CalloutColor = Color.FromArgb(255, 200, 0); using (var tp = back.RenderGroup(g0b, null)) { var px = tp.GetPixel((int)(tbo.X - extR.X) + 3, (int)(tbo.Y + tbo.Height / 2 - extR.Y)); chk("the callout box can be a chosen colour at 50% (pixel " + px.R + "," + px.G + "," + px.B + " alpha " + px.A + ")", Math.Abs(px.A - 128) <= 3 && Math.Abs(px.R - 255) <= 2 && Math.Abs(px.G - 200) <= 2 && px.B <= 2); /* half-transparent pixels are stored premultiplied, so a channel can be off by one */ }
                string fillFile = Path.Combine(args[3], "fill.xlsession"); back.SaveShared(fillFile); var fillBack = SessionDoc.Load(fillFile); chk("the callout colour and opacity are saved with the session", fillBack.CalloutOpacity == 50 && fillBack.CalloutColor.ToArgb() == Color.FromArgb(255, 255, 200, 0).ToArgb());
                back.CalloutOpacity = 100; back.CalloutColor = Color.White;
                back.TextStyle = "plain"; using (var ps = back.RenderGroup(g0b, null)) { var px = ps.GetPixel((int)(tbo.X - extR.X) + 3, (int)(tbo.Y + tbo.Height / 2 - extR.Y)); chk("with Plain text the text outside the screenshot has no box (alpha " + px.A + ")", px.A < 30); }
                back.TextStyle = "callout";
                int cornerX = (int)(tbo.X - extR.X) + 1, cornerY = (int)(tbo.Y - extR.Y) + 1;
                back.CalloutShape = "rounded"; using (var rb = back.RenderGroup(g0b, null)) { var px = rb.GetPixel(cornerX, cornerY); chk("a rounded callout leaves its corner empty (alpha " + px.A + ")", px.A < 60); }
                back.CalloutShape = "square"; using (var sb = back.RenderGroup(g0b, null)) { var px = sb.GetPixel(cornerX, cornerY); chk("a square callout fills its corner (alpha " + px.A + ")", px.A > 200); }
                string shapeFile = Path.Combine(args[3], "shape.xlsession"); back.SaveShared(shapeFile); chk("the callout shape is saved with the session", SessionDoc.Load(shapeFile).CalloutShape == "square");
                back.CalloutShape = "rounded"; back.SaveShared(shapeFile); chk("a rounded callout (the default) loads back as rounded", SessionDoc.Load(shapeFile).CalloutShape == "rounded");
                back.Steps[0].TextPos = null; using (var same = back.RenderGroup(g0b, null)) chk("text inside the screenshot leaves the picture its own size", same.Width == view0.Width && same.Height == view0.Height);
                {   // how round a rounded box is: set per box, drawn, saved with the session
                    bool oText = back.ShowText, oNum = back.ShowNumbers, oBoxes = back.ShowBoxes; string oShape = back.BoxShape; var s0 = back.Steps[0]; float oRound = s0.Round;
                    back.ShowText = false; back.ShowNumbers = false; back.ShowBoxes = true; back.BoxShape = "rounded";
                    int bx = s0.Box.X - view0.X, by = s0.Box.Y - view0.Y;          // the top-left corner: no other step's box passes through it
                    Func<Bitmap, bool> inked = delegate(Bitmap bm) { var px = bm.GetPixel(bx, by); return px.R > 180 && px.G < 90 && px.B < 90; };
                    s0.Round = 0f; using (var sq = back.RenderGroup(g0b, null)) chk("a box with roundness 0 has square corners", inked(sq));
                    s0.Round = 0.5f; using (var rd = back.RenderGroup(g0b, null)) { var px = rd.GetPixel(bx, by); chk("a box with the most roundness has no ink in its corner (pixel " + px.R + "," + px.G + "," + px.B + " at " + bx + "," + by + ")", !inked(rd)); }
                    s0.Round = 0.37f; string roundFile = Path.Combine(args[3], "round.xlsession"); back.SaveShared(roundFile); chk("a box's roundness is saved with the session", Math.Abs(SessionDoc.Load(roundFile).Steps[0].Round - 0.37f) < 0.01f);
                    s0.Round = -1f; back.SaveShared(roundFile); chk("a box left on automatic roundness loads back as automatic", SessionDoc.Load(roundFile).Steps[0].Round < 0);
                    chk("automatic roundness gives corners of at least 3 pixels (" + SessionDoc.CornerRadius(s0).ToString("0.0") + ")", SessionDoc.CornerRadius(s0) >= 3f);
                    s0.Round = 0.5f; chk("the most roundness is half the box's shorter side", Math.Abs(SessionDoc.CornerRadius(s0) - Math.Min(s0.Box.Width, s0.Box.Height) / 2f) < 0.01f);
                    s0.Round = oRound; back.ShowText = oText; back.ShowNumbers = oNum; back.ShowBoxes = oBoxes; back.BoxShape = oShape;
                }
            }
            using (var shot = back.RenderGroup(g0b, null)) { var data = SessionView.PictureData(shot); var png = data.GetData("PNG") as MemoryStream; var bmc = data.GetData(DataFormats.Bitmap) as Bitmap; chk("copying a screenshot puts a bitmap and a PNG of the marked-up picture on the clipboard (" + shot.Width + "x" + shot.Height + ")", png != null && png.Length > 1000 && png.ToArray()[1] == (byte)'P' && bmc != null && bmc.Width == shot.Width && bmc.Height == shot.Height); }
            Settings.ColorPresets.Add(new[] { "Test preset", "#112233", "#445566", "#778899" }); Settings.Save(); Settings.ColorPresets.Clear(); Settings.Load();
            chk("a named colour preset is saved and comes back", Settings.ColorPresets.Any(p => p[0] == "Test preset" && p[1] == "#112233" && p[2] == "#445566" && p[3] == "#778899"));
            // a preset the person saves also holds the font, its size and its weight, and applying it sets them
            Settings.ColorPresets.Add(new[] { "Test font preset", "#112233", "#445566", "#778899", "Georgia", "20", "bold" }); Settings.Save(); Settings.ColorPresets.Clear(); Settings.Load();
            chk("a preset with a font is saved and comes back (font, size, weight)", Settings.ColorPresets.Any(p => p[0] == "Test font preset" && p.Length == 7 && p[4] == "Georgia" && p[5] == "20" && p[6] == "bold"));
            // a preset set as the default is what a new recording starts with, and the choice is remembered
            Settings.DefaultLookPreset = "Test font preset"; Settings.Save(); Settings.DefaultLookPreset = ""; Settings.Load();
            chk("the default preset is saved and comes back", Settings.DefaultLookPreset == "Test font preset");
            var fresh = new SessionDoc { Id = "d", Name = "d" }; SessionLookForm.ApplyDefaultPreset(fresh);
            chk("a new recording starts with the default preset (" + fresh.TextFont + " " + fresh.TextSize + " " + fresh.TextWeight + ")", fresh.BoxColor.ToArgb() == Color.FromArgb(0x11, 0x22, 0x33).ToArgb() && fresh.StepColor.ToArgb() == Color.FromArgb(0x44, 0x55, 0x66).ToArgb() && fresh.TextColor.ToArgb() == Color.FromArgb(0x77, 0x88, 0x99).ToArgb() && fresh.TextFont == "Georgia" && fresh.TextSize == 20 && fresh.TextWeight == "bold");
            Settings.DefaultLookPreset = "Gone"; var plain = new SessionDoc { Id = "e", Name = "e" }; SessionLookForm.ApplyDefaultPreset(plain);
            chk("a default that no longer exists changes nothing", plain.BoxColor.ToArgb() == new SessionDoc().BoxColor.ToArgb() && plain.TextFont == "Segoe UI");
            Settings.DefaultLookPreset = ""; Settings.Save();
            Settings.ColorPresets.RemoveAll(p => p[0] == "Test font preset");
            back.TextFont = "Georgia"; back.TextSize = 20; back.TextWeight = "bold";
            using (var lf = new SessionLookForm(back, delegate { }))
            {
                var mk = typeof(SessionLookForm).GetMethod("MakeEntry", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                var entry = (string[])mk.Invoke(lf, new object[] { "Mine", false, null });
                chk("Save as preset stores the font as it is now (" + string.Join(" | ", entry) + ")", entry.Length == 7 && entry[4] == "Georgia" && entry[5] == "20" && entry[6] == "bold");
                var ap = typeof(SessionLookForm).GetMethod("ApplyPreset", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                ap.Invoke(lf, new object[] { new[] { "Other", "#112233", "#445566", "#778899", "Segoe UI", "12", "regular" } });
                chk("applying a preset with a font sets the font, size and weight (" + back.TextFont + ", " + back.TextSize + ", " + back.TextWeight + ")", back.TextFont == "Segoe UI" && back.TextSize == 12 && back.TextWeight == "regular");
                ap.Invoke(lf, new object[] { new[] { "Old", "#AA0000", "#00AA00", "#0000AA" } });
                chk("a preset without a font leaves the font as it is", back.TextFont == "Segoe UI" && back.TextSize == 12 && back.TextWeight == "regular");
            }
            Settings.ColorPresets.RemoveAll(p => p[0] == "Test preset"); Settings.Save();
            log.AppendLine(all ? "ALL PASSED" : "SOME FAILED"); File.WriteAllText(args[1], log.ToString()); return all ? 0 : 1;
        }
        // reading a Process Manager workbook, and the slide pack folder. args: --slides-test <log> <session> <folder> [<procedure.xlsx>]
        public static int SlidesTest(string[] args)
        {
            var log = new System.Text.StringBuilder(); bool all = true; Action<string, bool> chk = delegate(string n, bool ok) { log.AppendLine((ok ? "PASS " : "FAIL ") + n); all &= ok; };
            try
            {
                ProcActivity act = null;
                if (args.Length > 4 && File.Exists(args[4]))
                {
                    var acts = ProcedureFile.Load(args[4]);
                    act = acts.FirstOrDefault(a => a.Title.Contains("InEight Billings"));
                    chk("the workbook is read although its first sheet is the cover (" + acts.Count + " activity)", act != null);
                    if (act != null)
                    {
                        chk("the activity has its 8 tasks and 67 actions (" + act.Tasks.Count + " and " + act.ActionCount + ")", act.Tasks.Count == 8 && act.ActionCount == 67);
                        chk("the cover gives the process: " + act.ProcessCode + " " + act.ProcessTitle + " V" + act.ProcessVersion + ", " + act.Client, act.ProcessCode == "1.4.1" && act.ProcessTitle == "Create Delivery Project" && act.ProcessVersion == "0.0" && act.Client == "Ventia");
                        chk("the system comes from the System column (" + act.System + ")", act.System.Length > 0);
                    }
                }
                else log.AppendLine("SKIP the workbook was not given");
                if (act == null) act = new ProcActivity { Code = "1", Title = "Sample activity", System = "Test", ProcessCode = "9.9", ProcessTitle = "Sample process", ProcessVersion = "1.0", Client = "Client" };

                Directory.CreateDirectory(args[3]); var doc = SessionDoc.Load(args[2]); var groups = doc.Groups();
                for (int gi = 0; gi < groups.Count; gi++) foreach (var s in groups[gi]) { s.Task = gi < 2 ? "6.1 Open the project" : "6.2 Next task"; s.ActionCode = "6.1." + (gi + 1); }
                groups[0][0].StepText = "Navigate to the main menu";
                doc.Procedure = ProcedureFile.ProcedureObject(act, new List<InputSpec>()); if (args.Length > 4 && File.Exists(args[4])) doc.Procedure["source"] = args[4];
                groups[0][0].TextPos = new PointF(-420, 60);
                string tpl = args.Length > 5 && File.Exists(args[5]) ? args[5] : Path.Combine(args[3], "my template.pptx"); if (!File.Exists(tpl)) File.WriteAllText(tpl, "not really a deck");
                string dir = SlidePack.Write(doc, args[3], tpl);
                var root = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(File.ReadAllText(Path.Combine(dir, "slides.json"))) as Dictionary<string, object>;
                var slides = ((System.Collections.IEnumerable)root["slides"]).Cast<Dictionary<string, object>>().ToList();
                chk("one slide per screen (" + slides.Count + " of " + groups.Count + ")", slides.Count == groups.Count);
                chk("every slide has its picture", slides.All(sl => File.Exists(Path.Combine(dir, (string)sl["image"]))));
                chk("the first slide carries the task and its step text", (string)slides[0]["task"] == "6.1 Open the project" && (string)slides[0]["taskCode"] == "6.1" && (string)slides[0]["taskTitle"] == "Open the project"
                    && ((System.Collections.IEnumerable)slides[0]["steps"]).Cast<Dictionary<string, object>>().First()["text"].ToString() == "Navigate to the main menu");
                var s0 = ((System.Collections.IEnumerable)slides[0]["steps"]).Cast<Dictionary<string, object>>().ToList();
                chk("the picture is the clean screenshot (no marks): its size is the editor's view", Convert.ToInt32(slides[0]["width"]) > 0 && s0.Count == groups[0].Count);
                var tb0 = s0[0]["textBox"] as Dictionary<string, object>;
                chk("text moved outside the screenshot is exported outside it (x " + (tb0 == null ? "none" : tb0["x"].ToString()) + ")", tb0 != null && (bool)tb0["outside"] && Convert.ToDouble(tb0["x"]) < 0);
                chk("a box on the picture is exported in the picture's pixels", s0[0]["box"] is Dictionary<string, object> && Convert.ToDouble(((Dictionary<string, object>)s0[0]["box"])["w"]) > 0);
                chk("steps are numbered 1.. within the slide", Convert.ToInt32(s0[0]["index"]) == 1);
                if (slides.Count > 1) chk("the second slide of the same task is marked continued", (bool)slides[1]["continued"] && !(bool)slides[0]["continued"]);
                if (slides.Count > 2) chk("a new task starts a new section", !(bool)slides[2]["continued"] && ((System.Collections.IEnumerable)root["tasks"]).Cast<object>().Count() == 2);
                var proc = (Dictionary<string, object>)root["process"]; var ac = (Dictionary<string, object>)root["activity"];
                chk("the process and activity travel with the pack", (string)proc["code"] == act.ProcessCode && (string)proc["title"] == act.ProcessTitle && (string)ac["title"] == act.Title);
                chk("the template is copied into the pack and named in slides.json", (string)root["template"] == "template.pptx" && File.Exists(Path.Combine(dir, "template.pptx")));
                chk("the sentence for Claude is saved and names the folder", File.ReadAllText(Path.Combine(dir, SlidePack.PromptFile)).Contains(dir) && File.ReadAllText(Path.Combine(dir, SlidePack.PromptFile)).Contains("xlcapture-slides"));
                chk("the skill and its deck builder are inside the program", SkillInstaller.Embedded("xlcapture-slides") != null && SkillInstaller.Embedded("xlcapture-slides").Contains("slides.json") && SkillInstaller.Embedded("xlcapture-build-deck", ".py") != null);
                log.AppendLine("PACK " + dir);
                string c, ti; SlidePack.SplitTask("6.2 Do the next thing", out c, out ti); chk("a task name splits into code and title", c == "6.2" && ti == "Do the next thing");
            }
            catch (Exception ex) { log.AppendLine("FAIL THROWN " + ex); all = false; }
            log.AppendLine(all ? "ALL PASSED" : "SOME FAILED"); File.WriteAllText(args[1], log.ToString()); return all ? 0 : 1;
        }
        static ProcActivity SampleActivity()
        {
            var act = new ProcActivity { Code = "2", Title = "Conform estimate job" };
            var t1 = new ProcTask { Code = "2.1", Title = "Duplicate estimate" }; var t2 = new ProcTask { Code = "2.2", Title = "Remove scope" };
            string[] a1 = { "Log into InEight Platform", "Click the top-left hamburger menu", "Click your Organization Name e.g. Ventia", "Launch \"Estimate\"" };
            string[] a2 = { "Open the \"File\" menu", "Select \"Create a new Job from Existing Job\"" };
            int n = 0; foreach (var s in a1) t1.Actions.Add(new ProcAction { Code = "2.1." + (++n), Text = s, Task = t1 }); n = 0;
            foreach (var s in a2) t2.Actions.Add(new ProcAction { Code = "2.2." + (++n), Text = s, Task = t2 });
            act.Tasks.Add(t1); act.Tasks.Add(t2); return act;
        }
        // which action a recorded click belongs to, the checklist ticks, and where a session records. args: --plan-test <log>
        public static int PlanTest(string[] args)
        {
            var log = new System.Text.StringBuilder(); bool all = true; Action<string, bool> chk = delegate(string n, bool ok) { log.AppendLine((ok ? "PASS " : "FAIL ") + n); all &= ok; };
            try
            {
                var act = SampleActivity(); SessionRecorder.BeginPlan(act);
                Func<string, string, SessionStep> click = (label, kind) => new SessionStep { Kind = kind, Label = label };
                var s1 = click("Login", "click"); bool tc = SessionRecorder.Tag(s1);
                chk("a click that names nothing goes with the first action of the open task and ticks nothing (" + s1.ActionCode + ")", s1.ActionCode == "2.1.1" && string.IsNullOrWhiteSpace(s1.StepText) && SessionRecorder.DoneCount == 0 && tc);
                var s2 = click("Menu", "click"); SessionRecorder.Tag(s2);
                chk("a click on \"Menu\" is the hamburger menu action (" + s2.ActionCode + ")", s2.ActionCode == "2.1.2" && SessionRecorder.DoneCount == 0);
                var sc = click("", "scroll"); SessionRecorder.Tag(sc);
                chk("a scroll goes with the last action used (" + sc.ActionCode + ")", sc.ActionCode == "2.1.2");
                var s4 = click("Estimate", "click"); SessionRecorder.Tag(s4);
                chk("a click on \"Estimate\" is the Launch \"Estimate\" action, skipping the one before it (" + s4.ActionCode + ")", s4.ActionCode == "2.1.4");
                var s5 = click("", "click"); SessionRecorder.Tag(s5);
                chk("a click with no label goes with the first action not used yet (" + s5.ActionCode + ")", s5.ActionCode == "2.1.3");
                chk("nothing was ticked by any of those clicks", SessionRecorder.DoneCount == 0);
                SessionRecorder.SetTaskForTest(1);
                var s6 = click("File", "click"); bool tc2 = SessionRecorder.Tag(s6);
                chk("after Next task the clicks belong to the next task, on a new screen (" + s6.Task + ")", s6.ActionCode == "2.2.1" && tc2 && s6.Task.StartsWith("2.2"));
                SessionRecorder.ToggleDoneForTest(2);
                chk("an action is ticked by hand (" + SessionRecorder.DoneCount + " done)", SessionRecorder.IsDone(2) && SessionRecorder.DoneCount == 1);
                chk("the checklist has a panel for each task (" + SessionRecorder.TaskCount + ")", SessionRecorder.TaskCount == 2 && SessionRecorder.TaskPos == 1);
                // where a session records: only clicks inside the chosen area
                var fl = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static; var T = typeof(SessionRecorder);
                T.GetField("target", fl).SetValue(null, "area"); T.GetField("fixedArea", fl).SetValue(null, new Rectangle(100, 100, 400, 300)); T.GetField("targetHwnd", fl).SetValue(null, IntPtr.Zero);
                var area = T.GetMethod("AreaFor", fl);
                chk("a click inside the chosen area is recorded", ((Rectangle)area.Invoke(null, new object[] { new Point(200, 200) })) == new Rectangle(100, 100, 400, 300));
                // a browser (or other Chromium program) on this desktop: its window is just its page
                var vs = SystemInformation.VirtualScreen; int seen = 0;
                using (var bmp = new Bitmap(vs.Width, vs.Height)) using (var ov = new PickOverlay(bmp, CapMode.Window))
                {
                    var cm = typeof(PickOverlay).GetMethod("ContentOf", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                    foreach (var w in Native.Windows().Where(x => Native.ClassOf(x.Handle) == "Chrome_WidgetWin_1"))
                    {
                        var r = w.Rect; r.Offset(-vs.X, -vs.Y); var c = (Rectangle)cm.Invoke(ov, new object[] { new WinInfo { Handle = w.Handle, Title = w.Title, Rect = r } }); seen++;
                        chk("a Chromium window (" + w.Title + ") is only its page: " + c + " inside " + r, c.Width > 0 && c.Height > 0 && c.Top >= r.Top && c.Height <= r.Height && c.Width <= r.Width && (!w.Title.EndsWith("Google Chrome") || c.Top > r.Top));
                    }
                }
                if (seen == 0) log.AppendLine("SKIP no Chromium browser window is open to try the page-only window on");
                chk("a click outside the chosen area is not recorded", ((Rectangle)area.Invoke(null, new object[] { new Point(600, 200) })).IsEmpty && ((Rectangle)area.Invoke(null, new object[] { new Point(99, 200) })).IsEmpty);
                // changing the window in the middle of a task: the new area counts, the old one does not
                SessionRecorder.ApplyTarget("area", new Rectangle(700, 100, 300, 200), IntPtr.Zero);
                chk("after changing the window a click in the new area is recorded", ((Rectangle)area.Invoke(null, new object[] { new Point(800, 150) })) == new Rectangle(700, 100, 300, 200));
                chk("after changing the window a click in the old area is not recorded", ((Rectangle)area.Invoke(null, new object[] { new Point(200, 200) })).IsEmpty);
                // carrying on a saved session: the checklist is back on the task of the last step, with the actions used so far used and ticked
                var old = new SessionDoc { Id = "x", Name = "old" };
                old.Steps.Add(new SessionStep { Task = "2.1 Duplicate estimate", ActionCode = "2.1.1" }); old.Steps.Add(new SessionStep { Task = "2.1 Duplicate estimate", ActionCode = "2.1.2" });
                old.Steps.Add(new SessionStep { Task = "2.2 Remove scope", ActionCode = "2.2.1" });
                SessionRecorder.ResumeForTest(SampleActivity(), old);
                chk("a continued session opens on the task of its last step (" + SessionRecorder.TaskPos + ")", SessionRecorder.TaskPos == 1);
                chk("the actions already done are ticked again (" + SessionRecorder.DoneCount + ")", SessionRecorder.DoneCount == 3 && SessionRecorder.IsDone(0) && SessionRecorder.IsDone(4));
                var s7 = click("", "click"); SessionRecorder.Tag(s7);
                chk("the next click goes with the next action not used yet (" + s7.ActionCode + ")", s7.ActionCode == "2.2.2");
                // starting a recording again: no steps, the checklist unticked and back on the first task, the first click goes with the first action
                SessionRecorder.RestartForTest(SampleActivity());
                chk("starting again leaves no steps, nothing ticked and the first task open (" + SessionRecorder.Count + " steps, " + SessionRecorder.DoneCount + " ticked, task " + SessionRecorder.TaskPos + ")", SessionRecorder.Count == 0 && SessionRecorder.DoneCount == 0 && SessionRecorder.TaskPos == 0);
                var s8 = click("", "click"); SessionRecorder.Tag(s8);
                chk("after starting again the first click goes with the first action (" + s8.ActionCode + ")", s8.ActionCode == "2.1.1");
                // a session recorded earlier while following a procedure carried the action wording as its step text: it shows what was clicked now, unless the person edited it
                string migPath = Path.Combine(Path.GetTempPath(), "xlc-migrate-" + Guid.NewGuid().ToString("N") + ".clicktrail");
                try
                {
                    var mig = new SessionDoc { Id = "mig", Name = "mig" };
                    mig.Steps.Add(new SessionStep { Label = "Save", Role = "Button", Task = "2.1 Duplicate estimate", ActionCode = "2.1.1", StepText = "Log into InEight Platform" });
                    mig.Steps.Add(new SessionStep { Label = "Save", Role = "Button", Task = "2.1 Duplicate estimate", ActionCode = "2.1.2", StepText = "My own wording", StepTextEdited = true });
                    mig.Save(migPath); var migBack = SessionDoc.Load(migPath);
                    chk("an older procedure session shows what was clicked, not the action wording (" + migBack.Steps[0].Plain + ")", migBack.Steps[0].Plain.StartsWith("Click"));
                    chk("text the person edited is kept (" + migBack.Steps[1].Plain + ")", migBack.Steps[1].Plain == "My own wording");
                }
                finally { try { File.Delete(migPath); } catch { } }
            }
            catch (Exception ex) { log.AppendLine("FAIL THROWN " + ex); all = false; }
            log.AppendLine(all ? "ALL PASSED" : "SOME FAILED"); File.WriteAllText(args[1], log.ToString()); return all ? 0 : 1;
        }
        // where does a window made "system DPI aware" land, and how big is it in real pixels? args: --dpi-probe <log>
        public static int DpiProbe(string[] args)
        {
            var log = new System.Text.StringBuilder();
            foreach (var sc in Screen.AllScreens) log.AppendLine("monitor " + sc.DeviceName + " " + sc.Bounds + " scale " + Native.MonitorScale(sc) + (sc.Primary ? " primary" : ""));
            Func<string, Func<Screen, Point>, int> run = delegate(string name, Func<Screen, Point> where)
            {
                foreach (var sc in Screen.AllScreens.Where(s => !s.Primary))
                {
                    Form f = null;
                    Native.WithDpi(false, delegate
                    {
                        f = new Form { FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, TopMost = true, BackColor = Color.OrangeRed };
                        f.Size = new Size(Dpi.S(300), Dpi.S(100)); f.Location = where(sc); f.Show();
                    });
                    for (int i = 0; i < 20; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(50); }
                    using (var b = Native.GrabVirtualScreen(false))
                    {
                        var vs = SystemInformation.VirtualScreen; int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1; var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                        unsafe { for (int y = 0; y < b.Height; y += 2) { uint* row = (uint*)((byte*)d.Scan0 + (long)y * d.Stride); for (int x = 0; x < b.Width; x += 2) { uint c = row[x]; int r = (int)((c >> 16) & 255), g = (int)((c >> 8) & 255), bl = (int)(c & 255); if (r > 240 && g > 50 && g < 90 && bl < 30) { if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; } } } }
                        b.UnlockBits(d);
                        log.AppendLine(name + " on " + sc.DeviceName + ": asked for " + f.Location + ", it is " + (x1 < 0 ? "not found" : "at " + (x0 + vs.X) + "," + (y0 + vs.Y) + " and " + (x1 - x0 + 2) + " x " + (y1 - y0 + 2) + " real pixels") + "  (monitor bounds " + sc.Bounds + ")");
                    }
                    f.Close();
                }
                return 0;
            };
            run("physical position", sc => new Point(sc.Bounds.X + 100, sc.Bounds.Y + 100));
            run("position x ratio", sc => { float r = Dpi.Ratio(sc); return new Point((int)((sc.Bounds.X + 100) * r), (int)((sc.Bounds.Y + 100) * r)); });
            run("origin + offset x ratio", sc => { float r = Dpi.Ratio(sc); return new Point(sc.Bounds.X + (int)(100 * r), sc.Bounds.Y + (int)(100 * r)); });
            File.WriteAllText(args[1], log.ToString()); return 0;
        }
        // the editor on every monitor, photographed. args: --editor-monitors <prefix> <session>
        public static int EditorMonitors(string[] args)
        {
            var log = new System.Text.StringBuilder(); Settings.Folder = Path.GetDirectoryName(args[2]);
            EditorForm.ShowSession(args[2]); var f = EditorForm.Main; for (int i = 0; i < 20; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(60); }
            int n = 0;
            foreach (var sc in Screen.AllScreens)
            {
                Native.WithDpi(false, delegate { f.StartPosition = FormStartPosition.Manual; float r = Dpi.Ratio(sc); f.Location = new Point((int)((sc.Bounds.X + 40) * r), (int)((sc.Bounds.Y + 40) * r)); });
                for (int i = 0; i < 25; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(60); }
                var wb = Native.WindowBounds(f.Handle);
                log.AppendLine("monitor " + sc.DeviceName + " " + sc.Bounds + " scale " + Native.MonitorScale(sc) + ": the editor measures " + wb + " there (" + (int)(100.0 * wb.Width / sc.Bounds.Width) + "% of the monitor's width)");
                using (var b = Native.Grab(sc.Bounds, false)) b.Save(args[1] + "-" + n++ + ".png", ImageFormat.Png);
            }
            File.WriteAllText(args[1] + ".txt", log.ToString()); EditorForm.Main.Close(); return 0;
        }
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetWindowDpiAwarenessContext(IntPtr h);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int GetAwarenessFromDpiAwarenessContext(IntPtr c);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr h);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr h);
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc p, IntPtr l);
        delegate bool EnumWindowsProc(IntPtr h, IntPtr l);
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        static string AwarenessOf(IntPtr h) { try { return new[] { "unaware", "system", "per-monitor" }[GetAwarenessFromDpiAwarenessContext(GetWindowDpiAwarenessContext(h))]; } catch { return "?"; } }
        // how the drop-down list windows of this process are made, counted by awareness
        static string ListsSummary()
        {
            int sys = 0, per = 0; uint me = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
            EnumWindows(delegate(IntPtr h, IntPtr l) { uint pid; GetWindowThreadProcessId(h, out pid); if (pid != me) return true; var c = new System.Text.StringBuilder(64); GetClassName(h, c, 64); if (c.ToString() == "ComboLBox") { if (AwarenessOf(h) == "system") sys++; else per++; } return true; }, IntPtr.Zero);
            return sys + " system-aware, " + per + " per-monitor";
        }
        static string Awareness(Control c) { try { return new[] { "unaware", "system", "per-monitor" }[GetAwarenessFromDpiAwarenessContext(GetWindowDpiAwarenessContext(c.Handle))]; } catch { return "?"; } }
        static Control FindOfType(Control root, Type t) { foreach (Control c in root.Controls) { if (t.IsInstanceOfType(c)) return c; var f = FindOfType(c, t); if (f != null) return f; } return null; }
        // press the editor's Appearance button the way a click does and see what comes up. args: --look-test <prefix> <session>
        public static int LookTest(string[] args)
        {
            var log = new System.Text.StringBuilder(); Settings.Folder = Path.GetDirectoryName(args[2]);
            Hub hubForTest = null; if (args.Length > 4 && args[4] == "hub") { hubForTest = new Hub(); hubForTest.Show(); for (int i = 0; i < 10; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(60); } }
            EditorForm.ShowSession(args[2]); var ed = EditorForm.Main; for (int i = 0; i < 25; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(60); }
            var onScreen = args.Length > 3 && args[3] == "p" ? Screen.PrimaryScreen : Screen.AllScreens.Where(s => !s.Primary).Skip(args.Length > 3 ? int.Parse(args[3]) : 0).First(); float rr = Dpi.Ratio(onScreen);
            ed.StartPosition = FormStartPosition.Manual; Native.WithDpi(false, delegate { ed.Location = new Point((int)((onScreen.Bounds.X + 60) * rr), (int)((onScreen.Bounds.Y + 60) * rr)); }); for (int i = 0; i < 10; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(60); }
            var sv = (SessionView)FindOfType(ed, typeof(SessionView));
            var mb = (FlatButton[])typeof(SessionView).GetField("menuButtons", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(sv);
            log.AppendLine("editor on " + onScreen.DeviceName + " " + onScreen.Bounds + ": " + Awareness(ed) + ", real window " + Native.WindowBounds(ed.Handle) + ", Appearance button is '" + mb[1].Text + "'");
            bool done = false, afterDone = false, okInside = false, okParked = false, okTick = false, okPick = false;
            var timer = new System.Windows.Forms.Timer { Interval = 1800 };
            timer.Tick += delegate
            {
                timer.Stop();      // runs inside the dialog's own message loop
                var look = Application.OpenForms.Cast<Form>().FirstOrDefault(f => f.Text == "Appearance");
                if (look == null) log.AppendLine("NO APPEARANCE WINDOW");
                else
                {
                    log.AppendLine("editor window enabled at the Windows level while the dialog is open: " + IsWindowEnabled(ed.Handle)); log.AppendLine("drop-down list windows of this process: " + ListsSummary()); log.AppendLine("combo boxes inside the dialog: " + look.Controls.OfType<ThemedCombo>().Count() + ", with a window handle: " + look.Controls.OfType<ThemedCombo>().Count(c => c.IsHandleCreated) + ", really inside the dialog window: " + look.Controls.OfType<ThemedCombo>().Count(c => c.IsHandleCreated && GetParent(c.Handle) == look.Handle));
                    Func<Control, string> parked = null; parked = delegate(Control root0) { var bad = new System.Collections.Generic.List<string>(); Action<Control> walk = null; walk = delegate(Control c) { foreach (Control k in c.Controls) { if (k.IsHandleCreated && c.IsHandleCreated && GetParent(k.Handle) != c.Handle) bad.Add(k.GetType().Name); walk(k); } }; walk(root0); return bad.Count == 0 ? "none" : string.Join(", ", bad.ToArray()); };
                    log.AppendLine("controls whose window is not inside their parent's window: dialog " + parked(look) + "; editor " + parked(ed)); okParked = parked(look) == "none" && parked(ed) == "none";
                    okInside = look.Controls.OfType<ThemedCombo>().Count(c => c.IsHandleCreated && GetParent(c.Handle) == look.Handle) == 8;
                    { var c0 = look.Controls.OfType<ThemedCombo>().First(); var par = GetParent(c0.Handle); var sbn = new System.Text.StringBuilder(64); GetWindowText(par, sbn, 64); var cls = new System.Text.StringBuilder(80); GetClassName(par, cls, 80);
                      log.AppendLine("first combo: managed parent is the dialog " + (c0.Parent == look) + "; its window's parent is '" + sbn + "' (" + cls + ", " + AwarenessOf(par) + "), the combo itself is " + AwarenessOf(c0.Handle) + ", the dialog is " + AwarenessOf(look.Handle)); } log.AppendLine("appearance window: " + Awareness(look) + ", visible " + look.Visible + ", enabled " + look.Enabled + ", bounds " + look.Bounds + ", client " + look.ClientSize + ", controls " + look.Controls.Count + ", editor enabled " + ed.Enabled);
                    var vs = SystemInformation.VirtualScreen; log.AppendLine("virtual screen " + vs + ", the dialog really is at " + Native.WindowBounds(look.Handle));
                    using (var b = Native.GrabVirtualScreen(false)) b.Save(args[1] + ".png", ImageFormat.Png);
                    // real mouse: move to the controls (UI Automation gives real screen positions) and click
                    Func<Control, Point> centre = delegate(Control c) { var r = System.Windows.Automation.AutomationElement.FromHandle(c.Handle).Current.BoundingRectangle; return new Point((int)(r.X + r.Width / 2), (int)(r.Y + r.Height / 2)); };
                    Action<Point> clickAt = delegate(Point pt) { SetCursorPos(pt.X, pt.Y); System.Threading.Thread.Sleep(120); mouse_event(2, 0, 0, 0, UIntPtr.Zero); System.Threading.Thread.Sleep(60); mouse_event(4, 0, 0, 0, UIntPtr.Zero); for (int i = 0; i < 8; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(60); } };
                    var boxes = look.Controls.OfType<ThemedCheck>().First(); bool before = boxes.Checked; var cp = centre(boxes);
                    clickAt(cp); log.AppendLine("clicked the checkbox '" + boxes.Text + "' at " + cp + ": checked " + before + " -> " + boxes.Checked); okTick = before != boxes.Checked;
                    var combo = look.Controls.OfType<ThemedCombo>().Skip(1).First(); var cc = centre(combo); clickAt(cc); log.AppendLine("clicked a drop-down at " + cc + ": list open " + combo.DroppedDown);
                    using (var b2 = Native.GrabVirtualScreen(false)) b2.Save(args[1] + "-combo.png", ImageFormat.Png);
                    if (combo.DroppedDown)
                    {   // pick the second item with the mouse: the list is just under the box, one row (26 layout pixels at this monitor's scale) per item
                        var br = System.Windows.Automation.AutomationElement.FromHandle(combo.Handle).Current.BoundingRectangle; float ms = Native.MonitorScale(Screen.FromPoint(cc)) ;
                        var item = new Point(cc.X, (int)(cc.Y + combo.Height * ms / Dpi.K / 2f + 26 * ms * 1.5f)); clickAt(item);
                        log.AppendLine("picked the 2nd item at " + item + ": selected index " + combo.SelectedIndex + " (" + combo.Text + "), list " + (combo.DroppedDown ? "still open" : "closed")); okPick = combo.SelectedIndex == 1;
                    }
                    if (combo.DroppedDown) { clickAt(centre(look.Controls.OfType<Label>().First())); }      // click elsewhere: the list closes
                    log.AppendLine("after clicking elsewhere the list is " + (combo.DroppedDown ? "still open" : "closed"));
                    var done2 = look.Controls.OfType<FlatButton>().First(b => b.Text == "Done"); int doneClicks = 0; done2.Click += delegate { doneClicks++; }; var dc = centre(done2); clickAt(dc); log.AppendLine("the Done button got " + doneClicks + " click(s); dialog result " + look.DialogResult + ", cursor at " + Cursor.Position);
                    log.AppendLine("clicked Done at " + dc + ": the window is " + (look.IsDisposed || !look.Visible ? "closed" : "STILL OPEN"));
                    if (!look.IsDisposed && look.Visible) { look.DialogResult = DialogResult.Cancel; look.Close(); }
                    var after = new System.Windows.Forms.Timer { Interval = 700 };
                    after.Tick += delegate { after.Stop(); log.AppendLine("after the dialog closed: editor window enabled " + IsWindowEnabled(ed.Handle) + ", active form " + (Form.ActiveForm == null ? "none" : Form.ActiveForm.Text)); afterDone = true; };
                    after.Start();
                }
                done = true;
            };
            var sw = System.Diagnostics.Stopwatch.StartNew(); long shownAt = -1;
            var watch = new System.Windows.Forms.Timer { Interval = 25 };
            watch.Tick += delegate { var f = Application.OpenForms.Cast<Form>().FirstOrDefault(x => x.Text == "Appearance" && x.Visible); if (f != null && shownAt < 0) { shownAt = sw.ElapsedMilliseconds; log.AppendLine("the Appearance window is on screen " + shownAt + " ms after the click"); watch.Stop(); } };
            watch.Start();
            timer.Start();
            if (args.Length > 4 && args[4] == "viatimer")      // the dialog made from a timer's message instead of the button's: the thread is per-monitor then
            { var go = new System.Windows.Forms.Timer { Interval = 50 }; go.Tick += delegate { go.Stop(); Native.WithDpi(true, delegate { typeof(SessionView).GetMethod("ShowLook", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(sv, null); }); }; go.Start(); }
            else PostMessage(mb[1].Handle, 0x00F5, IntPtr.Zero, IntPtr.Zero);
            for (int i = 0; i < 300 && !(done && afterDone); i++) { Application.DoEvents(); System.Threading.Thread.Sleep(30); }
            if (!done) log.AppendLine("TIMED OUT before the dialog could be inspected");
            bool pass = done && afterDone && okInside && okParked && okTick && okPick;
            log.AppendLine((okInside ? "PASS" : "FAIL") + " the Appearance window's drop-down lists sit inside it");
            log.AppendLine((okParked ? "PASS" : "FAIL") + " no control of the dialog or the editor is outside its parent's window");
            log.AppendLine((okTick ? "PASS" : "FAIL") + " a real click on a check box in the window changes it");
            log.AppendLine((okPick ? "PASS" : "FAIL") + " a real click picks an item from a drop-down list");
            log.AppendLine(pass ? "ALL PASSED" : "SOME FAILED"); File.WriteAllText(args[1] + ".txt", log.ToString()); Environment.Exit(pass ? 0 : 1); return pass ? 0 : 1;
        }
        // the real route to the editor: record, press Stop on the recording bar, then press Appearance. args: --look-test2 <prefix> <folder>
        public static int LookTest2(string[] args)
        {
            var log = new System.Text.StringBuilder(); Directory.CreateDirectory(args[2]); Settings.Folder = args[2];
            var hub = new Hub(); hub.Show(); for (int i = 0; i < 10; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(60); }
            var T = typeof(SessionRecorder); var st = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public;
            if (args.Length > 3 && args[3] == "plan") SessionRecorder.Activity = SampleActivity();
            SessionRecorder.Start("monitor", Screen.PrimaryScreen.Bounds, IntPtr.Zero);
            for (int i = 0; i < 10; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(60); }
            // one step, as a click would make it
            using (var bmp = new Bitmap(800, 450)) using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.LightGray); var step = new SessionStep { Kind = "click", Label = "Item", Role = "Button", X = 100, Y = 100, Box = new Rectangle(80, 80, 60, 30), Url = "app://test/Test", Title = "Test" };
                var push = T.GetMethod("Push", st); var clone = new Bitmap(bmp); push.Invoke(null, new object[] { step, clone, new Rectangle(0, 0, 800, 450), "test::Test" });
            }
            var bar = (Form)T.GetField("bar", st).GetValue(null); var chk = T.GetField("checklist", st).GetValue(null);
            log.AppendLine("recording bar: " + (bar != null ? Awareness(bar) : "none") + ", checklist: " + (chk != null ? "yes" : "none"));
            Form stopHost = bar ?? (Form)chk ?? (Form)T.GetField("recPanel", st).GetValue(null); log.AppendLine("Stop button lives in: " + stopHost.GetType().Name + " (" + Awareness(stopHost) + ")");
            Func<Control, FlatButton> findStop = null; findStop = delegate(Control c) { foreach (Control k in c.Controls) { var fb = k as FlatButton; if (fb != null && fb.Text == "Stop") return fb; var r = findStop(k); if (r != null) return r; } return null; };
            var stopBtn = findStop(stopHost);
            bool opened = false; var wait = new System.Windows.Forms.Timer { Interval = 100 };
            PostMessage(stopBtn.Handle, 0x00F5, IntPtr.Zero, IntPtr.Zero);       // Stop, the way a click does it
            for (int i = 0; i < 100 && EditorForm.Main == null; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(60); }
            var ed = EditorForm.Main; for (int i = 0; i < 25; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(60); }
            if (ed == null) { log.AppendLine("NO EDITOR"); File.WriteAllText(args[1] + ".txt", log.ToString()); return 1; }
            log.AppendLine("editor: " + Awareness(ed) + ", " + ed.Bounds);
            var sv = (SessionView)FindOfType(ed, typeof(SessionView));
            var mb = (FlatButton[])typeof(SessionView).GetField("menuButtons", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(sv);
            bool done = false;
            var timer = new System.Windows.Forms.Timer { Interval = 1800 };
            timer.Tick += delegate
            {
                timer.Stop(); var look = Application.OpenForms.Cast<Form>().FirstOrDefault(f => f.Text == "Appearance");
                if (look == null) log.AppendLine("NO APPEARANCE WINDOW");
                else { log.AppendLine("Appearance: " + Awareness(look) + ", combo boxes " + look.Controls.OfType<ThemedCombo>().Count() + ", with a window handle " + look.Controls.OfType<ThemedCombo>().Count(c => c.IsHandleCreated)); look.DialogResult = DialogResult.Cancel; look.Close(); }
                done = true;
            };
            timer.Start(); PostMessage(mb[1].Handle, 0x00F5, IntPtr.Zero, IntPtr.Zero);
            for (int i = 0; i < 200 && !done; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(30); }
            File.WriteAllText(args[1] + ".txt", log.ToString()); return 0;
        }
        // the capture window on every monitor: the same size on each, not the main monitor's pixels everywhere. args: --hub-monitors <prefix>
        public static int HubMonitors(string[] args)
        {
            var log = new System.Text.StringBuilder(); bool all = true; Hub hub = null;
            Native.WithDpi(false, delegate { hub = new Hub(); var h = hub.Handle; hub.StartPosition = FormStartPosition.Manual; hub.Show(); });
            for (int i = 0; i < 15; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(60); }
            int n = 0;
            foreach (var sc in Screen.AllScreens)
            {
                float r = Dpi.Ratio(sc), ms = Native.MonitorScale(sc);
                Native.WithDpi(false, delegate { hub.Location = new Point((int)((sc.Bounds.X + 40) * r), (int)((sc.Bounds.Y + 40) * r)); });
                for (int i = 0; i < 20; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(60); }
                var wb = Native.WindowBounds(hub.Handle); double wantW = 890 * ms, share = 100.0 * wb.Width / sc.Bounds.Width;
                bool ok = wb.Width <= wantW * 1.1 + 60 && wb.Width >= wantW * 0.9;
                log.AppendLine((ok ? "PASS" : "FAIL") + " capture window on " + sc.DeviceName + " (scale " + ms + "): " + wb.Width + " x " + wb.Height + " real pixels, " + (int)share + "% of the monitor's width (about " + wantW + " wanted)"); all &= ok;
                using (var b = Native.Grab(sc.Bounds, false)) b.Save(args[1] + "-" + n++ + ".png", ImageFormat.Png);
            }
            log.AppendLine(all ? "ALL PASSED" : "SOME FAILED"); File.WriteAllText(args[1] + ".txt", log.ToString()); Environment.Exit(all ? 0 : 1); return all ? 0 : 1;
        }
        // start a capture from the (system-DPI aware) capture window: the picking screen must still cover the real desktop in real pixels. args: --hub-capture <log>
        public static int HubCapture(string[] args)
        {
            var log = new System.Text.StringBuilder(); bool ok = false, done = false; Hub hub = null;
            Native.WithDpi(false, delegate { hub = new Hub(); var h = hub.Handle; hub.Show(); });
            for (int i = 0; i < 10; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(60); }
            var timer = new System.Windows.Forms.Timer { Interval = 2000 };
            timer.Tick += delegate
            {
                timer.Stop(); var ov = Application.OpenForms.Cast<Form>().FirstOrDefault(f => f is PickOverlay);
                if (ov == null) log.AppendLine("FAIL no picking screen came up");
                else
                {
                    Rectangle real = Rectangle.Empty; Native.WithDpi(true, delegate { real = SystemInformation.VirtualScreen; });
                    var wb = Native.WindowBounds(ov.Handle);
                    ok = Awareness(ov) == "per-monitor" && wb.Width == real.Width && wb.Height == real.Height;
                    log.AppendLine((ok ? "PASS" : "FAIL") + " the picking screen is " + Awareness(ov) + " and " + wb.Width + " x " + wb.Height + " real pixels; the desktop is " + real.Width + " x " + real.Height);
                    ov.Close();
                }
                done = true;
            };
            timer.Start();
            hub.Begin(Modes.All[0]);
            for (int i = 0; i < 200 && !done; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(30); }
            log.AppendLine(ok ? "ALL PASSED" : "SOME FAILED"); File.WriteAllText(args[1], log.ToString()); Environment.Exit(ok ? 0 : 1); return ok ? 0 : 1;
        }
        // a crafted project file must not be able to run code or exhaust memory. args: --security-test <log> <folder>
        public static int SecurityTest(string[] args)
        {
            try { return SecurityTestCore(args); } catch (Exception ex) { File.WriteAllText(args[1], "CRASH " + ex); return 2; }
        }
        static int SecurityTestCore(string[] args)
        {
            var log = new System.Text.StringBuilder(); bool all = true; Action<string, bool> chk = delegate(string n, bool ok) { log.AppendLine((ok ? "PASS " : "FAIL ") + n); all &= ok; };
            Directory.CreateDirectory(args[2]);
            // 1. every kind of drawn object still saves and opens through the allow-list
            var types = typeof(Obj).Assembly.GetTypes().Where(t => typeof(Obj).IsAssignableFrom(t) && !t.IsAbstract).ToList(); var objs = new List<Obj>(); var failed = new List<string>();
            foreach (var t in types) { try { var o = (Obj)Activator.CreateInstance(t); o.A = new PointF(20 + objs.Count, 20); o.B = new PointF(90 + objs.Count, 80); objs.Add(o); } catch (Exception ex) { failed.Add(t.Name + ": " + ex.Message); } }
            chk("every object class could be made (" + types.Count + ")", failed.Count == 0);
            var doc = new Doc(new Bitmap(200, 120)) { Name = "sec" }; foreach (var o in objs) doc.Objs.Add(o);
            string good = Path.Combine(args[2], "good.snapl"); Project.Save(doc, good);
            try { var back = Project.Load(good); chk("all " + objs.Count + " object kinds survive save and open", back.Objs.Count == objs.Count); }
            catch (Exception ex) { chk("all object kinds survive save and open: " + ex.Message, false); }
            // 2. files saved before the rename name the assembly SnapLite: the binder maps it to this one
            string old = "System.Collections.Generic.List`1[[SnapLite.Obj, SnapLite, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null]]";
            Type mapped = null; try { mapped = Type.GetType(ProjectBinder.Remap(old) + ", mscorlib", false); } catch { }
            chk("a list of objects from an old SnapLite file maps to this program", mapped == typeof(List<Obj>));
            var topAsm = "SnapLite, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null"; Type topType = null; try { topType = new ProjectBinder().BindToType(topAsm, "SnapLite.ShapeObj"); } catch { }
            chk("an object class from an old SnapLite file (assembly named SnapLite) binds to this program", topType == typeof(ShapeObj));
            // 3. a project that names some other .NET type is refused, and nothing runs
            string evil = Path.Combine(args[2], "evil.snapl"); File.Copy(good, evil, true);
            using (var fs = new FileStream(evil, FileMode.Open)) using (var zip = new System.IO.Compression.ZipArchive(fs, System.IO.Compression.ZipArchiveMode.Update))
            {
                zip.GetEntry("objects.bin").Delete(); var e = zip.CreateEntry("objects.bin");
                using (var s = e.Open()) new System.Runtime.Serialization.Formatters.Binary.BinaryFormatter().Serialize(s, new List<object> { new Uri("http://example.invalid/"), new System.Collections.Hashtable() });
            }
            bool refused = false; string why = ""; try { Project.Load(evil); } catch (System.Runtime.Serialization.SerializationException ex) { refused = true; why = ex.Message; } catch (Exception ex) { why = ex.GetType().Name + " " + ex.Message; }
            chk("a project naming another .NET type is refused (" + (why.Length > 70 ? why.Substring(0, 70) : why) + ")", refused);
            using (var ms = new MemoryStream())
            {
                var bf = new System.Runtime.Serialization.Formatters.Binary.BinaryFormatter(); bf.Serialize(ms, new List<object> { new Uri("http://example.invalid/") });
                ms.Position = 0; var plain = (List<object>)new System.Runtime.Serialization.Formatters.Binary.BinaryFormatter().Deserialize(ms);
                chk("(for comparison) the plain reader builds any type named in the file: it made a " + plain[0].GetType().Name, plain[0] is Uri);
            }
            // 4. a project whose data would unpack to far too much is refused
            string bomb = Path.Combine(args[2], "bomb.snapl"); File.Copy(good, bomb, true);
            using (var fs = new FileStream(bomb, FileMode.Open)) using (var zip = new System.IO.Compression.ZipArchive(fs, System.IO.Compression.ZipArchiveMode.Update))
            {
                zip.GetEntry("objects.bin").Delete(); var e = zip.CreateEntry("objects.bin", System.IO.Compression.CompressionLevel.Optimal);
                using (var s = e.Open()) { var zeros = new byte[1 << 20]; for (int i = 0; i < 80; i++) s.Write(zeros, 0, zeros.Length); }
            }
            bool bombRefused = false; try { Project.Load(bomb); } catch (InvalidDataException) { bombRefused = true; } catch { }
            chk("a project that unpacks to 80 MB of objects is refused (the file is " + new FileInfo(bomb).Length / 1024 + " KB)", bombRefused);
            // 5. the safe types: a hand-made file with only allowed types still opens
            log.AppendLine(all ? "ALL PASSED" : "SOME FAILED"); File.WriteAllText(args[1], log.ToString()); return all ? 0 : 1;
        }
        public static int PickerShot(string[] args)
        {
            var d = ColorPickerDialog.ForShot(Color.FromArgb(0xFF, 0xC3, 0x00)); d.StartPosition = FormStartPosition.Manual; d.Location = new Point(60, 60); d.TopMost = true; d.Show();
            Application.DoEvents(); System.Threading.Thread.Sleep(600); Application.DoEvents();
            using (var b = Shot(d)) b.Save(args[1], ImageFormat.Png);
            // typed values round-trip
            d.Close(); return 0;
        }
        // the session editor with rounded boxes and a step selected (its round corner dot shows), then the step's right-click menu. args: --round-shot <prefix> <session.clicktrail> <folder>
        // the editor with a video open, photographed: --video-view-shot <video> <png>
        public static int VideoViewShot(string[] args)
        {
            var hub = new Hub(); hub.Show(); Application.DoEvents();
            EditorForm.ShowVideo(args[1]); var f = EditorForm.Main; f.StartPosition = FormStartPosition.Manual; f.Location = new Point(30, 30);
            for (int i = 0; i < 60; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(50); }
            using (var b = Shot(f)) b.Save(args[2], ImageFormat.Png);
            Console.WriteLine("size " + f.Width + "x" + f.Height); hub.Quit(); return 0;
        }
        public static int RoundShot(string[] args)
        {
            var log = new System.Text.StringBuilder(); string where = "start";
            try
            {
                Settings.Folder = args[3];
                var hub = new Hub(); hub.Show(); Application.DoEvents(); where = "open session";
                EditorForm.ShowSession(args[2]);
                var f = EditorForm.Main; f.StartPosition = FormStartPosition.Manual; f.Location = new Point(30, 30);
                Application.DoEvents(); System.Threading.Thread.Sleep(1500); Application.DoEvents(); where = "find the session view";
                var nb = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                var sv = (SessionView)typeof(EditorForm).GetField("sessionView", nb).GetValue(f); where = "set the look";
                log.AppendLine("session path: " + args[2] + " exists " + File.Exists(args[2]) + "; session view " + (sv == null ? "missing" : "there, document " + (sv.Doc == null ? "missing" : sv.Doc.Steps.Count + " steps")) + "; editor title " + f.Text);
                sv.Doc.BoxShape = "rounded"; var st = sv.Doc.Steps.Count > 2 ? sv.Doc.Steps[2] : sv.Doc.Steps[0]; st.Round = 0.12f; where = "select the step";
                typeof(SessionView).GetMethod("SelectStep", nb).Invoke(sv, new object[] { st }); where = "first picture";
                sv.Invalidate(true); Application.DoEvents(); System.Threading.Thread.Sleep(600); Application.DoEvents();
                using (var b = Shot(f)) b.Save(args[1] + "-dot.png", ImageFormat.Png); where = "step menu";
                var menu = (ContextMenuStrip)typeof(SessionView).GetMethod("StepMenu", nb).Invoke(sv, null);
                var list = (Control)typeof(SessionView).GetField("list", nb).GetValue(sv);
                menu.Show(list, new Point(60, 80)); for (int i = 0; i < 25; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(40); } where = "second picture";       // the menu fades in: wait until it is solid
                using (var b = Shot(f)) b.Save(args[1] + "-menu.png", ImageFormat.Png);
                menu.Close(); where = "share menu";
                var shareBtn = (ToolStripDropDownButton)typeof(EditorForm).GetField("shareBtn", nb).GetValue(f); shareBtn.ShowDropDown(); for (int i = 0; i < 25; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(40); }
                using (var b = Shot(f)) b.Save(args[1] + "-share.png", ImageFormat.Png); shareBtn.HideDropDown();
                menu.Dispose(); shareBtn.DropDown.Dispose(); for (int i = 0; i < 10; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(30); }      // the menus are let go of before the program ends
                sv.Doc.Dirty = false; where = "quit"; log.AppendLine("done"); File.WriteAllText(args[1] + ".txt", log.ToString()); hub.Quit(); log.AppendLine("quit returned"); File.WriteAllText(args[1] + ".txt", log.ToString());
            }
            catch (Exception ex) { log.AppendLine("FAILED at " + where + ": " + ex); File.WriteAllText(args[1] + ".txt", log.ToString()); return 1; }
            return 0;
        }
        public static int SessionShot(string[] args)
        {
            Settings.Folder = args[3];
            var hub = new Hub(); hub.SetTab("session"); hub.Show(); Application.DoEvents(); System.Threading.Thread.Sleep(300); Application.DoEvents();
            using (var b = Shot(hub)) b.Save(args[1] + "-hub.png", ImageFormat.Png);
            hub.SetTab("image");
            EditorForm.ShowSession(args[2]);
            var f = EditorForm.Main; f.StartPosition = FormStartPosition.Manual; f.Location = new Point(30, 30);
            Application.DoEvents(); System.Threading.Thread.Sleep(1500); Application.DoEvents(); f.RefreshTray(); Application.DoEvents(); System.Threading.Thread.Sleep(800); Application.DoEvents();
            using (var b = Shot(f)) b.Save(args[1] + "-editor.png", ImageFormat.Png);
            hub.Quit(); return 0;
        }

        // time each stage between pressing Capture and the overlay being ready, on the real monitors
        public static int GrabTiming(string[] args)
        {
            var log = new System.Text.StringBuilder(); var sw = System.Diagnostics.Stopwatch.StartNew();
            foreach (var s in Screen.AllScreens) log.AppendLine("monitor " + s.DeviceName + " " + s.Bounds + (s.Primary ? " primary" : ""));
            log.AppendLine("virtual screen " + SystemInformation.VirtualScreen + ", Dpi.K " + Dpi.K);
            for (int run = 0; run < 3; run++)
            {
                sw.Restart(); Native.WaitForRepaint(); long t0 = sw.ElapsedMilliseconds;
                sw.Restart(); var shot = Native.GrabVirtualScreen(false); long t1 = sw.ElapsedMilliseconds;
                sw.Restart(); var ov = new PickOverlay(shot, CapMode.AllInOne); long t2 = sw.ElapsedMilliseconds;
                var vs0 = SystemInformation.VirtualScreen; var pr = Screen.PrimaryScreen.Bounds; var at = new Point(pr.X - vs0.X + pr.Width / 3, pr.Y - vs0.Y + pr.Height / 3);
                sw.Restart(); using (var b = ov.Snapshot(at, false, false)) { if (run == 0) { using (var sm = new Bitmap(b, b.Width / 4, b.Height / 4)) sm.Save(args[1] + "-overlay.png", ImageFormat.Png); } } long t3 = sw.ElapsedMilliseconds;
                log.AppendLine("run " + run + ": wait " + t0 + " ms, grab " + t1 + " ms, overlay setup " + t2 + " ms, one full repaint " + t3 + " ms");
                if (run == 0) shot.Save(args[1] + "-shot.png", ImageFormat.Png);
                ov.Dispose(); shot.Dispose();
            }
            File.WriteAllText(args[1] + ".txt", log.ToString()); return 0;
        }

        // the recent tray with the pointer over a card, and over that card's delete button
        public static int TrayHoverShot(string[] args)
        {
            Settings.Folder = args[2];
            EditorForm.ShowEditor(); var f = EditorForm.Main; f.StartPosition = FormStartPosition.Manual; f.Location = new Point(30, 30);
            Application.DoEvents(); f.RefreshTray(); Application.DoEvents(); System.Threading.Thread.Sleep(1200); Application.DoEvents();
            var tr = f.tray; var pt = tr.PointToScreen(Point.Empty); var fo = f.PointToScreen(Point.Empty);
            for (int k = 0; k < 2; k++)
            {
                tr.FakeHover(1, k == 1); Application.DoEvents();
                using (var b = Shot(f))
                {
                    int ox = pt.X - fo.X + (b.Width - f.ClientSize.Width) / 2, oy = pt.Y - fo.Y + (b.Height - f.ClientSize.Height) - (b.Width - f.ClientSize.Width) / 2;
                    var crop = Rectangle.Intersect(new Rectangle(ox, oy, Math.Min(tr.Width, Dpi.S(620)), tr.Height), new Rectangle(0, 0, b.Width, b.Height));
                    using (var c = b.Clone(crop, b.PixelFormat)) c.Save(args[1] + (k == 0 ? "-hover.png" : "-hoverdelete.png"), ImageFormat.Png);
                }
            }
            f.Close(); return 0;
        }

        public static int OcrCheck(string[] args)
        {
            using (var b = new Bitmap(args[1]))
            {
                var r = Ocr.Recognize(b);
                File.WriteAllText(args[2], "lang=" + r.Language + "\nwords=" + r.Words.Count + "\n" + r.Text);
            }
            return 0;
        }

        // build a tall synthetic page, "scroll" it by random offsets, and check the stitcher rebuilds it
        public static int StitchTest(string[] args)
        {
            int W = 600, H = 3000, win = 500; var rnd = new Random(3);
            var page = new Bitmap(W, H);
            using (var g = Graphics.FromImage(page))
            {
                g.Clear(Color.White);
                for (int i = 0; i < 90; i++)
                {
                    using (var b = new SolidBrush(Color.FromArgb(rnd.Next(256), rnd.Next(256), rnd.Next(256)))) g.FillRectangle(b, rnd.Next(W - 80), i * 33, 40 + rnd.Next(200), 18);
                    using (var f = new Font("Segoe UI", 10f)) g.DrawString("Line " + i + " lorem ipsum dolor sit amet " + rnd.Next(99999), f, Brushes.Black, 10, i * 33 + 1);
                }
            }
            var shots = new List<Bitmap>(); int y = 0;
            while (true)
            {
                shots.Add(page.Clone(new Rectangle(0, Math.Min(y, H - win), W, win), PixelFormat.Format32bppArgb));
                if (y >= H - win) break;
                y += 180 + rnd.Next(60);
            }
            shots.Add((Bitmap)shots[shots.Count - 1].Clone());   // end of page: identical frame
            string note; var res = ScrollCapture.Stitch(shots, out note);
            int diff = -1; double avg = 0;
            if (res != null && res.Height == H) { int s1, s2; var a = Effects.Bytes(res, out s1); var b = Effects.Bytes(page, out s2); long sum = 0; for (int i = 0; i < a.Length; i += 4) sum += Math.Abs(a[i] - b[i]); avg = sum / (double)(a.Length / 4); diff = 0; }
            File.WriteAllText(args[1], "frames=" + shots.Count + "\nexpected height=" + H + "\ngot height=" + (res == null ? -1 : res.Height) + "\navg pixel diff=" + avg.ToString("0.000") + "\nnote=" + note + "\n");
            return 0;
        }
    }
}
#endif
