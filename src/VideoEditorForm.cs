// The video editor window, laid out like Camtasia's (studied with REA): a tool rail on the left (Media, Annotations, Transitions, Animations,
// Cursor effects, Audio, Visual effects) with the chosen tool's panel beside it, the canvas in the middle with the playback controls under it,
// the properties of what is selected on the right, and the timeline along the bottom with its own toolbar. Export makes an MP4.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace SnapLite
{
    class VideoEditorForm : DpiForm
    {
        public static readonly List<VideoEditorForm> Open = new List<VideoEditorForm>();
        VProject project = new VProject(); bool fitSync;
        readonly VTimeline timeline; readonly VCanvas canvas; readonly Panel rail, toolPanel, props, center, timelineBox; readonly FlowLayoutPanel toolFlow, propFlow;
        readonly Label timeLabel, title, status, canvasHint; readonly List<ToolChip> toolChips = new List<ToolChip>(); readonly RoundBtn playBtn; readonly ComboBox fitBox; readonly TrackBar zoomBar;
        readonly List<RailButton> railBtns = new List<RailButton>(); string tool = "media";
        readonly ToolTip tips = new ToolTip { ShowAlways = true };
        readonly List<string> undo = new List<string>(), redo = new List<string>(); bool dirty; DateTime lastPush; string lastPushKey;
        readonly PreviewFrames frames = new PreviewFrames(); bool playing; WavePlayer audio; Playback play; double playFrom; long mixedFrames; double uiT; int uiPending;
        volatile bool mediaChanged; List<VClip> clipboard = new List<VClip>(); List<int> clipboardTracks = new List<int>();

        // ------------------------------------------------------------ opening
        public static VideoEditorForm OpenVideo(string path)
        {
            VideoEditorForm f = null;
            Native.WithDpi(false, delegate { f = new VideoEditorForm(); f.PlaceOnPointerScreen(); f.Show(); });
            f.StartWith(path); f.Activate(); return f;
        }
        // an empty video editor: videos (and pictures and sound) are dragged onto it from File Explorer, or added with Import media
        public static VideoEditorForm OpenBlank()
        {
            VideoEditorForm f = null;
            Native.WithDpi(false, delegate { f = new VideoEditorForm(); f.PlaceOnPointerScreen(); f.Show(); });
            f.Activate(); return f;
        }
        public static VideoEditorForm OpenProject(string path)
        {
            VideoEditorForm f = null;
            Native.WithDpi(false, delegate { f = new VideoEditorForm(); f.PlaceOnPointerScreen(); f.Show(); });
            try { f.LoadProject(VProject.Load(path)); } catch (Exception ex) { MessageBox.Show(f, "The project could not be opened: " + ex.Message, "XL-Capture Video Editor"); }
            f.Activate(); return f;
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] struct MONINFO { public int cbSize; public int ml, mt, mr, mb, wl, wt, wr, wb; public int flags; }
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetCursorPos(out Point p);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point p, int flags);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref MONINFO i);
        // the window opens in the middle of the monitor the pointer is on (where the file was double-clicked, or the menu used), fitting inside it.
        // Worked out in the window's own DPI mode, so the monitor's numbers and the window's are in the same units (CenterScreen got this wrong on a
        // set of monitors with different scales, and put the window on another monitor).
        void PlaceOnPointerScreen()
        {
            try
            {
                Point cp; if (!GetCursorPos(out cp)) return; var mi = new MONINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(MONINFO)) };
                if (!GetMonitorInfo(MonitorFromPoint(cp, 2), ref mi)) return;
                var wa = Rectangle.FromLTRB(mi.wl, mi.wt, mi.wr, mi.wb); if (wa.Width < 200 || wa.Height < 200) return;
                int w = Math.Min(Width, wa.Width - 20), h = Math.Min(Height, wa.Height - 20);
                StartPosition = FormStartPosition.Manual; Bounds = new Rectangle(wa.Left + (wa.Width - w) / 2, wa.Top + (wa.Height - h) / 2, w, h);
            }
            catch { }
        }
        public VideoEditorForm()
        {
            Open.Add(this);
            Text = "XL-Capture Video Editor"; Icon = AppIcon.Get(); KeyPreview = true; Font = Theme.Body(9f); BackColor = Theme.Paper; ForeColor = Theme.Ink;
            var wa = Screen.PrimaryScreen.WorkingArea;
            Size = new Size(Math.Min(wa.Width - Dpi.S(30), Dpi.S(1600)), Math.Min(wa.Height - Dpi.S(30), Dpi.S(980))); StartPosition = FormStartPosition.CenterScreen; MinimumSize = Dpi.S(1100, 700);

            // ---- menu and header
            var menu = BuildMenu(); MainMenuStrip = menu;
            var header = new Panel { Dock = DockStyle.Top, Height = Dpi.S(52), BackColor = Theme.Sheet };
            header.Paint += delegate(object s, PaintEventArgs e) { using (var p = new Pen(Theme.Rule)) e.Graphics.DrawLine(p, 0, header.Height - 1, header.Width, header.Height - 1); };
            title = new Label { AutoSize = false, Font = Theme.Semi(11f), ForeColor = Theme.Ink, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false };
            var imp = HeaderBtn("Import media", Ic.Plus, "Add videos, pictures or sound to the media bin (Ctrl+I)", delegate { ImportMedia(); });
            var save = HeaderBtn("Save project", Ic.Save, "Save this project to keep editing it later (Ctrl+S)", delegate { SaveProject(false); });
            var export = new FlatButton("Export", true) { Icon = Ic.Share, Size = Dpi.S(118, 36), AccessibleName = "Export the video" }; export.Click += delegate { Export(); }; tips.SetToolTip(export, "Make an MP4 of the whole timeline (Ctrl+E)");
            var themeBtn = ThemeSwitch.Button(this, tips);
            header.Controls.AddRange(new Control[] { title, imp, save, themeBtn, export });
            header.Resize += delegate
            {
                int x = Dpi.S(14); foreach (var b in new Control[] { imp, save }) { b.Location = new Point(x, (header.Height - b.Height) / 2); x += b.Width + Dpi.S(6); }
                export.Location = new Point(header.Width - export.Width - Dpi.S(16), (header.Height - export.Height) / 2);
                themeBtn.Location = new Point(export.Left - themeBtn.Width - Dpi.S(10), (header.Height - themeBtn.Height) / 2);
                title.SetBounds(x + Dpi.S(16), 0, Math.Max(10, themeBtn.Left - x - Dpi.S(32)), header.Height); title.TextAlign = ContentAlignment.MiddleCenter;
            };

            // ---- the tool rail and its panel
            rail = new Panel { Dock = DockStyle.Left, Width = Dpi.S(86), BackColor = Theme.Sheet };
            rail.Paint += delegate(object s, PaintEventArgs e) { using (var p = new Pen(Theme.Rule)) e.Graphics.DrawLine(p, rail.Width - 1, 0, rail.Width - 1, rail.Height); };
            int ry = Dpi.S(8);
            foreach (var t in new[] { new[] { "media", "Media" }, new[] { "annotations", "Annotations" }, new[] { "transitions", "Transitions" }, new[] { "animations", "Animations" }, new[] { "cursor", "Cursor effects" }, new[] { "audio", "Audio" }, new[] { "visual", "Visual effects" } })
            {
                var key = t[0]; var b = new RailButton(RailIcon(key), t[1]) { Location = new Point(Dpi.S(4), ry), Size = Dpi.S(78, 66), Tag = key };
                b.Click += delegate { SetTool(key); }; rail.Controls.Add(b); railBtns.Add(b); ry += Dpi.S(70);
            }
            toolPanel = new Panel { Dock = DockStyle.Left, Width = Dpi.S(300), BackColor = Theme.White };
            toolPanel.Paint += delegate(object s, PaintEventArgs e) { using (var p = new Pen(Theme.Rule)) e.Graphics.DrawLine(p, toolPanel.Width - 1, 0, toolPanel.Width - 1, toolPanel.Height); };
            toolFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, AutoScroll = true, BackColor = Theme.White, Padding = Dpi.P(12, 10, 8, 12) };
            toolPanel.Controls.Add(toolFlow);

            // ---- properties
            props = new Panel { Dock = DockStyle.Right, Width = Dpi.S(312), BackColor = Theme.Sheet };
            props.Paint += delegate(object s, PaintEventArgs e) { using (var p = new Pen(Theme.Rule)) e.Graphics.DrawLine(p, 0, 0, 0, props.Height); };
            propFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = Theme.Sheet, Padding = Dpi.P(14, 10, 8, 14) };
            props.Controls.Add(propFlow);

            // ---- canvas and playback bar
            center = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Paper };
            canvas = new VCanvas { Dock = DockStyle.Fill };
            var canvasBar = new Panel { Dock = DockStyle.Top, Height = Dpi.S(44), BackColor = Theme.Sheet };
            canvasBar.Paint += delegate(object s, PaintEventArgs e) { using (var p = new Pen(Theme.Rule)) e.Graphics.DrawLine(p, 0, canvasBar.Height - 1, canvasBar.Width, canvasBar.Height - 1); };
            int cbx = Dpi.S(12);
            foreach (var tt in new[] { new object[] { "select", "Select", Ic.Move, "V" }, new object[] { VKind.Box, "Box", Ic.SelectRect, "B" }, new object[] { VKind.SlideCallout, "Slide-in callout", Ic.Callout, "C" } })
            {
                var key = (string)tt[0]; var chip = new ToolChip((string)tt[1], (Ic)tt[2], (string)tt[3]) { Tag = key, Location = new Point(cbx, Dpi.S(6)) };
                chip.Click += delegate { SetCanvasTool(key); }; canvasBar.Controls.Add(chip); toolChips.Add(chip); cbx += chip.Width + Dpi.S(4);
                tips.SetToolTip(chip, key == "select" ? "Select and move things on the video (V)" : key == VKind.Box ? "Drag on the video to draw a dashed box that fades in (B)" : "Click on the video to place a callout that slides in from the right (C)");
            }
            canvasHint = new Label { AutoSize = false, ForeColor = Theme.Slate, Font = Theme.Body(9f), TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false };
            canvasBar.Controls.Add(canvasHint); canvasBar.Resize += delegate { canvasHint.SetBounds(cbx + Dpi.S(14), 0, Math.Max(10, canvasBar.Width - cbx - Dpi.S(28)), canvasBar.Height); };
            var playBar = new Panel { Dock = DockStyle.Bottom, Height = Dpi.S(58), BackColor = Theme.Paper };
            var prevB = new RoundBtn(Ic.SkipStart, 40) { AccessibleName = "Previous clip" }; prevB.Click += delegate { JumpClip(-1); }; tips.SetToolTip(prevB, "Back to the previous clip edge (Ctrl+Alt+,)");
            var backB = new RoundBtn(Ic.Prev, 40) { AccessibleName = "Back one frame" }; backB.Click += delegate { StepFrame(-1); }; tips.SetToolTip(backB, "Back one frame (,)");
            playBtn = new RoundBtn(Ic.Play, 50, 0.42f) { AccessibleName = "Play" }; playBtn.Click += delegate { TogglePlay(); }; tips.SetToolTip(playBtn, "Play or pause (Space)");
            var fwdB = new RoundBtn(Ic.Next, 40) { AccessibleName = "Forward one frame" }; fwdB.Click += delegate { StepFrame(1); }; tips.SetToolTip(fwdB, "Forward one frame (.)");
            var nextB = new RoundBtn(Ic.SkipEnd, 40) { AccessibleName = "Next clip" }; nextB.Click += delegate { JumpClip(1); }; tips.SetToolTip(nextB, "On to the next clip edge (Ctrl+Alt+.)");
            timeLabel = new Label { AutoSize = false, Font = Theme.Semi(10f), ForeColor = Theme.Ink, TextAlign = ContentAlignment.MiddleLeft, Size = Dpi.S(200, 30) };
            fitBox = new ThemedCombo { Width = Dpi.S(86), Font = Theme.Body(9.5f), AccessibleName = "Canvas zoom" };
            fitBox.Items.AddRange(new object[] { "Fit", "25%", "50%", "75%", "100%", "150%", "200%" }); fitBox.SelectedIndex = 0;
            fitBox.SelectedIndexChanged += delegate
            {
                if (fitSync) return; var s = (string)fitBox.SelectedItem; if (s == null) return;
                if (s == "Fit") { canvas.Zoom = 0; canvas.Pan = PointF.Empty; } else { var k = int.Parse(s.TrimStart('~').TrimEnd('%')) / 100f; canvas.ZoomTo(new Point(canvas.Width / 2, canvas.Height / 2), k); }
                canvas.Invalidate();
            };
            // Ctrl + the wheel (or a pinch on a touchpad) zooms the canvas about the pointer: the box shows the zoom, as a percentage
            canvas.ZoomChanged += delegate
            {
                fitSync = true;
                try
                {
                    foreach (var it in fitBox.Items.Cast<object>().Where(o => ((string)o).StartsWith("~")).ToList()) fitBox.Items.Remove(it);
                    if (canvas.Zoom <= 0) fitBox.SelectedItem = "Fit";
                    else { string t = Math.Round(canvas.CurrentK * 100).ToString("0") + "%"; if (fitBox.Items.Contains(t)) fitBox.SelectedItem = t; else { fitBox.Items.Add("~" + t); fitBox.SelectedItem = "~" + t; } }
                }
                finally { fitSync = false; }
            };
            status = canvasHint;      // messages show in the canvas bar, where there is room for them
            playBar.Controls.AddRange(new Control[] { prevB, backB, playBtn, fwdB, nextB, timeLabel, fitBox });
            playBar.Resize += delegate
            {
                int cx = playBar.Width / 2, cy = playBar.Height / 2;
                playBtn.Location = new Point(cx - playBtn.Width / 2, cy - playBtn.Height / 2);
                backB.Location = new Point(playBtn.Left - Dpi.S(8) - backB.Width, cy - backB.Height / 2); prevB.Location = new Point(backB.Left - Dpi.S(4) - prevB.Width, cy - prevB.Height / 2);
                fwdB.Location = new Point(playBtn.Right + Dpi.S(8), cy - fwdB.Height / 2); nextB.Location = new Point(fwdB.Right + Dpi.S(4), cy - nextB.Height / 2);
                timeLabel.Location = new Point(Dpi.S(14), cy - timeLabel.Height / 2);
                fitBox.Location = new Point(playBar.Width - fitBox.Width - Dpi.S(14), cy - fitBox.Height / 2);
            };
            center.Controls.Add(canvas); center.Controls.Add(canvasBar); center.Controls.Add(playBar);

            // ---- the timeline and its toolbar
            timelineBox = new Panel { Dock = DockStyle.Bottom, Height = Dpi.S(350), BackColor = Theme.Paper };
            var split = new Splitter { Dock = DockStyle.Bottom, Height = Dpi.S(6), BackColor = Theme.Rule, MinExtra = Dpi.S(260), MinSize = Dpi.S(180) };
            var tlBar = new Panel { Dock = DockStyle.Top, Height = Dpi.S(40), BackColor = Theme.Sheet };
            tlBar.Paint += delegate(object s, PaintEventArgs e) { using (var p = new Pen(Theme.Rule)) { e.Graphics.DrawLine(p, 0, 0, tlBar.Width, 0); e.Graphics.DrawLine(p, 0, tlBar.Height - 1, tlBar.Width, tlBar.Height - 1); } };
            var tools = new List<Control>
            {
                TlBtn(Ic.Undo, "Undo (Ctrl+Z)", delegate { Undo(); }), TlBtn(Ic.Redo, "Redo (Ctrl+Y)", delegate { Redo(); }), null,
                TlBtn(Ic.Cut, "Cut (Ctrl+X)", delegate { CopySel(true); }), TlBtn(Ic.Copy, "Copy (Ctrl+C)", delegate { CopySel(false); }), TlBtn(Ic.Open, "Paste at the playhead (Ctrl+V)", delegate { Paste(); }), null,
                TlText("Split", Ic.Line, "Split the selected clip (or every clip) at the playhead (S)", delegate { Split(); }),
                TlText("Join", Ic.Move, "Join the chosen clips end to end, back into one clip where they were split from one (Ctrl+J). With one clip chosen, it joins the next clip on its track.", delegate { Join(); }),
                TlText("Delete", Ic.Trash, "Delete the selected clip, or the green-to-red range on every track (Delete)", delegate { DeleteSel(false); }),
                TlText("Ripple delete", Ic.Trash, "Delete and close the gap (Ctrl+Delete)", delegate { DeleteSel(true); }), null,
                TlBtn(Ic.ZoomOut, "Zoom the timeline out (Ctrl+Shift+-)", delegate { timeline.ZoomBy(1 / 1.3, timeline.Time); SyncZoomBar(); })
            };
            zoomBar = new TrackBar { Minimum = 0, Maximum = 100, TickStyle = TickStyle.None, Width = Dpi.S(140), AutoSize = false, Height = Dpi.S(28), BackColor = Theme.Sheet, AccessibleName = "Timeline zoom" };
            zoomBar.Scroll += delegate { timeline.Pps = 2 * Math.Pow(300, zoomBar.Value / 100.0); timeline.EnsureVisible(timeline.Time); timeline.Invalidate(); };
            tools.Add(zoomBar);
            tools.Add(TlBtn(Ic.ZoomIn, "Zoom the timeline in (Ctrl+Shift+=)", delegate { timeline.ZoomBy(1.3, timeline.Time); SyncZoomBar(); }));
            tools.Add(TlBtn(Ic.Fit, "Fit the whole timeline (Ctrl+Shift+7)", delegate { timeline.ZoomToFit(); SyncZoomBar(); })); tools.Add(null);
            tools.Add(TlText("Add track", Ic.Plus, "Add an empty track on top", delegate { Push("track"); project.Tracks.Add(new VTrack { Name = "Track " + (project.Tracks.Count + 1) }); Changed(); }));
            int tx = Dpi.S(10);
            foreach (var c in tools)
            {
                if (c == null) { var sep = new Panel { BackColor = Theme.Rule, Size = new Size(1, Dpi.S(22)), Location = new Point(tx + Dpi.S(4), Dpi.S(9)) }; tlBar.Controls.Add(sep); tx += Dpi.S(10); continue; }
                c.Location = new Point(tx, (Dpi.S(40) - c.Height) / 2); tlBar.Controls.Add(c); tx += c.Width + Dpi.S(4);
            }
            var hint = new Label { AutoSize = false, ForeColor = Theme.Slate, Font = Theme.Body(8.5f), TextAlign = ContentAlignment.MiddleRight, Text = "Shift+drag on the ruler: range  ·  Alt: no snapping", AutoEllipsis = true };
            tlBar.Controls.Add(hint); tlBar.Resize += delegate { hint.SetBounds(tx + Dpi.S(10), Dpi.S(6), Math.Max(10, tlBar.Width - tx - Dpi.S(24)), Dpi.S(28)); };
            timeline = new VTimeline { Dock = DockStyle.Fill };
            timelineBox.Controls.Add(timeline); timelineBox.Controls.Add(tlBar);

            Controls.Add(center); Controls.Add(props); Controls.Add(toolPanel); Controls.Add(rail); Controls.Add(split); Controls.Add(timelineBox); Controls.Add(header); Controls.Add(menu);

            // ---- wiring
            timeline.Seek += delegate(double t) { if (playing) StopPlay(); SetTime(t, false, true); };
            timeline.BeforeChange += delegate { Push("timeline"); };
            timeline.Changed += delegate { Changed(); };
            timeline.Live += delegate { canvas.Interim(); UpdateTime(); };
            timeline.SelectionChanged += delegate { if (zoomBox != null && !zoomBox.IsDisposed) zoomBox.Invalidate(); canvas.EndEdit(true); canvas.Selected = timeline.Selected; canvas.SelectedZoom = timeline.SelectedZoom; canvas.Invalidate(); BuildPropsSoon(); };      // the click shows at once; the properties follow
            timeline.ClipMenu += ClipMenu; timeline.TrackMenu += TrackMenu; timeline.DropItem += DropItem;
            canvas.Project = () => project; canvas.Time = () => timeline.Time; canvas.Frames = frames;
            canvas.BeforeChange += delegate(string key) { Push(key); };
            canvas.Changed += delegate { MarkDirty(); };      // a drag on the canvas changes nothing the timeline shows; the properties follow once it ends
            canvas.DragEnded += delegate { BuildProps(); timeline.Invalidate(); };
            canvas.Picked += delegate(VClip c) { timeline.Selected = c; timeline.SelectedZoom = null; canvas.SelectedZoom = null; timeline.Invalidate(); BuildPropsSoon(); };
            canvas.EditText += EditText;
            canvas.Create += CreateOnCanvas;
            canvas.TextEdited += delegate(VClip c, List<VRun> runs)
            {
                if (runs.Count == 0) runs.Add(new VRun());
                if (c.Runs != null && c.Runs.Count == runs.Count && c.Runs.Zip(runs, (a, b) => a.Text == b.Text && a.SameStyle(b)).All(x => x)) return;      // nothing changed
                Push("text"); c.Runs = runs; c.Text = VRender.PlainOf(runs); Changed();
            };
            MediaStore.Changed += OnMediaChanged;
            var poll = new Timer { Interval = 400 }; poll.Tick += delegate { if (mediaChanged) { mediaChanged = false; timeline.Invalidate(); canvas.Invalidate(); if (tool == "media") RefreshMediaBin(); UpdateTime(); } }; poll.Start();
            FormClosing += delegate(object s, FormClosingEventArgs e) { if (!ConfirmClose()) e.Cancel = true; };
            soundIdle.Tick += delegate { if (!playing) CloseSound(); else soundIdle.Stop(); };
            Shown += delegate { SoundDevice(); soundIdle.Start(); };      // ready before the first Play
            FormClosed += delegate { StopPlay(); CloseSound(); soundIdle.Dispose(); MediaStore.Changed -= OnMediaChanged; poll.Dispose(); frames.Dispose(); Open.Remove(this); };
            AllowDrop = true;
            DragEnter += delegate(object s, DragEventArgs e) { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            DragDrop += delegate(object s, DragEventArgs e) { if (e.Data.GetDataPresent(DataFormats.FileDrop)) foreach (var f in (string[])e.Data.GetData(DataFormats.FileDrop)) AddToBin(f); };
            timeline.Project = project; SetTool("media"); SetCanvasTool("select"); BuildProps(); UpdateTitle();
            Shown += delegate { timeline.ZoomToFit(); SyncZoomBar(); };
        }
        void OnMediaChanged(MediaEntry m) { mediaChanged = true; }

        // ------------------------------------------------------------ small builders
        FlatButton HeaderBtn(string text, Ic ic, string tip, EventHandler click)
        {
            var b = new FlatButton(text, false) { Icon = ic, Quiet = true, AccessibleName = text.Length > 0 ? text : tip };
            b.Size = text.Length > 0 ? new Size(b.GetPreferredSize(Size.Empty).Width, Dpi.S(36)) : Dpi.S(40, 36);
            b.Click += click; tips.SetToolTip(b, tip); return b;
        }
        Control TlBtn(Ic ic, string tip, EventHandler click) { var b = new FlatButton("", false) { Icon = ic, Quiet = true, Size = Dpi.S(34, 32), AccessibleName = tip }; b.Click += click; tips.SetToolTip(b, tip); return b; }
        Control TlText(string text, Ic ic, string tip, EventHandler click) { var b = new FlatButton(text, false) { Icon = ic, Quiet = true, AccessibleName = text, Font = Theme.Body(9f) }; b.Size = new Size(b.GetPreferredSize(Size.Empty).Width, Dpi.S(32)); b.Click += click; tips.SetToolTip(b, tip); return b; }
        static Ic RailIcon(string k)
        {
            switch (k) { case "media": return Ic.Folder; case "annotations": return Ic.Callout; case "transitions": return Ic.Layers; case "animations": return Ic.ZoomIn; case "cursor": return Ic.Cursor; case "audio": return Ic.Speaker; case "visual": return Ic.Effects; }
            return Ic.Grid;
        }
        void SyncZoomBar() { zoomBar.Value = Math.Max(0, Math.Min(100, (int)Math.Round(Math.Log(timeline.Pps / 2) / Math.Log(300) * 100))); }

        MenuStrip BuildMenu()
        {
            var ms = new MenuStrip { BackColor = Theme.Sheet, Font = Theme.Body(9.5f), Renderer = new ThemeRenderer(), Padding = Dpi.P(6, 2, 0, 2) };
            Func<string, string, EventHandler, ToolStripMenuItem> mi = delegate(string text, string keys, EventHandler click) { var m = new ToolStripMenuItem(text) { ShortcutKeyDisplayString = keys }; m.Click += click; return m; };
            Func<string, ToolStripItem[], ToolStripMenuItem> dd = delegate(string text, ToolStripItem[] items) { var d = new ToolStripMenuItem(text); d.DropDown.Renderer = new ThemeRenderer(); d.DropDown.Font = Theme.Body(9.5f); d.DropDownItems.AddRange(items); return d; };
            ms.Items.Add(dd("&File", new ToolStripItem[] {
                mi("New project", null, delegate { if (ConfirmClose()) LoadProject(new VProject()); }), mi("Open project...", "Ctrl+O", delegate { OpenProjectDialog(); }),
                mi("Save project", "Ctrl+S", delegate { SaveProject(false); }), mi("Save project as...", null, delegate { SaveProject(true); }), new ToolStripSeparator(),
                mi("Import media...", "Ctrl+I", delegate { ImportMedia(); }), mi("Export MP4...", "Ctrl+E", delegate { Export(); }), mi("Export this frame as a picture...", null, delegate { ExportFrame(); }), new ToolStripSeparator(),
                mi("Project settings...", null, delegate { ProjectSettings(); }), new ToolStripSeparator(), mi("Close", null, delegate { Close(); }) }));
            ms.Items.Add(dd("&Edit", new ToolStripItem[] {
                mi("Undo", "Ctrl+Z", delegate { Undo(); }), mi("Redo", "Ctrl+Y", delegate { Redo(); }), new ToolStripSeparator(),
                mi("Cut", "Ctrl+X", delegate { CopySel(true); }), mi("Copy", "Ctrl+C", delegate { CopySel(false); }), mi("Paste", "Ctrl+V", delegate { Paste(); }), mi("Duplicate", "Ctrl+D", delegate { CopySel(false); Paste(); }), new ToolStripSeparator(),
                mi("Split at the playhead", "S", delegate { Split(); }), mi("Delete", "Del", delegate { DeleteSel(false); }), mi("Ripple delete", "Ctrl+Del", delegate { DeleteSel(true); }), new ToolStripSeparator(),
                mi("Select the range of the selected clip", null, delegate { if (timeline.Selected != null) { timeline.SelA = timeline.Selected.Start; timeline.SelB = timeline.Selected.End; timeline.Invalidate(); } }),
                mi("Clear the range", null, delegate { timeline.SelA = timeline.SelB = -1; timeline.Invalidate(); }) }));
            ms.Items.Add(dd("&View", new ToolStripItem[] {
                mi("Zoom the timeline in", "Ctrl+Shift+=", delegate { timeline.ZoomBy(1.3, timeline.Time); SyncZoomBar(); }), mi("Zoom the timeline out", "Ctrl+Shift+-", delegate { timeline.ZoomBy(1 / 1.3, timeline.Time); SyncZoomBar(); }),
                mi("Fit the timeline", "Ctrl+Shift+7", delegate { timeline.ZoomToFit(); SyncZoomBar(); }), new ToolStripSeparator(),
                mi("Canvas: fit", null, delegate { fitBox.SelectedIndex = 0; }), mi("Canvas: 100%", null, delegate { fitBox.SelectedItem = "100%"; }), new ToolStripSeparator(), ThemeSwitch.MenuItem() }));
            ms.Items.Add(dd("&Help", new ToolStripItem[] { mi("Keyboard shortcuts", null, delegate { Shortcuts(); }), mi("Check for updates...", null, delegate { Updates.CheckNow(this); }), mi("Open the App Hub", null, delegate { Updates.OpenAppHub(); }) }));
            return ms;
        }

        // ------------------------------------------------------------ project
        void StartWith(string video)
        {
            var p = new VProject(); var m = MediaStore.Get(video);
            if (m != null && !m.Failed)
            {
                var sz = m.Size; double k = Math.Min(1.0, 1920.0 / Math.Max(sz.Width, sz.Height)); p.Width = Math.Max(16, (int)(sz.Width * k)) & ~1; p.Height = Math.Max(16, (int)(sz.Height * k)) & ~1;
            }
            p.Media.Add(video);
            var tr = new VTrack { Name = "Track 1" }; p.Tracks.Add(tr);
            if (m != null && !m.Failed) tr.Clips.Add(new VClip { Kind = m.IsImage ? VKind.Image : VKind.Media, File = video, Start = 0, Length = Math.Max(0.1, m.Duration) });
            else MessageBox.Show(this, "The video could not be read: " + (m == null ? "" : m.Error), "XL-Capture Video Editor");
            LoadProject(p); dirty = false; UpdateTitle();
        }
        void LoadProject(VProject p)
        {
            StopPlay(); project = p; timeline.Project = p; timeline.Multi.Clear(); timeline.Selected = null; timeline.SelectedZoom = null; canvas.Selected = null; canvas.SelectedZoom = null; timeline.SelA = timeline.SelB = -1;
            if (p.Tracks.Count == 0) p.Tracks.Add(new VTrack { Name = "Track 1" });
            foreach (var f in p.Media.Concat(p.AllClips.Where(c => c.HasMedia).Select(c => c.File)).Distinct().ToList()) { if (!p.Media.Contains(f)) p.Media.Add(f); MediaStore.Get(f); }
            undo.Clear(); redo.Clear(); dirty = false; SetTime(0, false); BuildTool(); BuildProps(); UpdateTitle(); timeline.ZoomToFit(); SyncZoomBar();
        }
        void UpdateTitle()
        {
            string name = project.Path != null ? Path.GetFileNameWithoutExtension(project.Path) : project.Media.Count > 0 ? Path.GetFileNameWithoutExtension(project.Media[0]) : "Untitled project";
            title.Text = name + (dirty ? " *" : "") + "    " + project.Width + " × " + project.Height + ", " + project.Fps + " fps";
            Text = name + (dirty ? " *" : "") + " - XL-Capture Video Editor";
        }
        void MarkDirty() { if (!dirty) { dirty = true; UpdateTitle(); } }

        // undo: the whole project as text before each change (a run of changes to one field within a moment counts as one)
        void Push(string key)
        {
            if (playing) StopPlay();      // playing works from a copy: an edit pauses it

            if (key == lastPushKey && (DateTime.Now - lastPush).TotalMilliseconds < 900 && key != "timeline" && key != "track") { lastPush = DateTime.Now; return; }
            undo.Add(project.ToJson()); if (undo.Count > 200) undo.RemoveAt(0); redo.Clear(); lastPush = DateTime.Now; lastPushKey = key;
        }
        void Restore(string json)
        {
            var p = VProject.FromJson(json); p.Path = project.Path; project = p; timeline.Project = p; timeline.Multi.Clear();
            timeline.Selected = null; timeline.SelectedZoom = null; canvas.Selected = null; canvas.SelectedZoom = null; frames.Trim(p);
            MarkDirty(); BuildProps(); timeline.Invalidate(); canvas.Invalidate(); UpdateTime();
        }
        void Undo() { if (undo.Count == 0) { Say("Nothing to undo."); return; } redo.Add(project.ToJson()); var s = undo[undo.Count - 1]; undo.RemoveAt(undo.Count - 1); lastPushKey = null; Restore(s); }
        void Redo() { if (redo.Count == 0) { Say("Nothing to redo."); return; } undo.Add(project.ToJson()); var s = redo[redo.Count - 1]; redo.RemoveAt(redo.Count - 1); lastPushKey = null; Restore(s); }
        void Changed()
        {
            foreach (var t in project.Tracks) t.Clips.Sort((a, b) => a.Start.CompareTo(b.Start));
            if (timeline.Selected != null && project.TrackOf(timeline.Selected) == null) { timeline.Selected = null; canvas.Selected = null; }
            timeline.Multi.RemoveAll(c => project.TrackOf(c) == null); if (timeline.Multi.Count == 1) timeline.Multi.Clear();
            frames.Trim(project); MarkDirty(); timeline.Invalidate(); canvas.Invalidate(); BuildProps(); UpdateTime();
        }
        void Say(string s) { status.Text = s; }

        bool ConfirmClose()
        {
            if (!dirty || project.AllClips.Count() == 0) return true;
            var r = MessageBox.Show(this, "Save the changes to this video project before closing it?", "XL-Capture Video Editor", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (r == DialogResult.Cancel) return false;
            if (r == DialogResult.Yes) return SaveProject(false);
            return true;
        }
        bool SaveProject(bool askName)
        {
            string path = project.Path;
            if (askName || path == null)
            {
                using (var d = new SaveFileDialog { Filter = "XL-Capture video project|*" + VProject.Ext, InitialDirectory = Settings.Folder, FileName = (project.Media.Count > 0 ? Path.GetFileNameWithoutExtension(project.Media[0]) + " edit" : "Video project") + VProject.Ext })
                { if (d.ShowDialog(this) != DialogResult.OK) return false; path = d.FileName; }
            }
            try { project.Save(path); dirty = false; UpdateTitle(); Say("Saved " + Path.GetFileName(path)); return true; }
            catch (Exception ex) { MessageBox.Show(this, "The project could not be saved: " + ex.Message, "XL-Capture Video Editor"); return false; }
        }
        void OpenProjectDialog()
        {
            if (!ConfirmClose()) return;
            using (var d = new OpenFileDialog { Filter = "XL-Capture video project|*" + VProject.Ext, InitialDirectory = Settings.Folder })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try { LoadProject(VProject.Load(d.FileName)); } catch (Exception ex) { MessageBox.Show(this, "The project could not be opened: " + ex.Message, "XL-Capture Video Editor"); }
            }
        }
        void ProjectSettings()
        {
            using (var f = new Form { Text = "Project settings", FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, StartPosition = FormStartPosition.CenterParent, BackColor = Theme.Sheet, Font = Theme.Body(9.5f), ClientSize = Dpi.S(380, 230), Icon = AppIcon.Get() })
            {
                var size = new ThemedCombo { Location = new Point(Dpi.S(140), Dpi.S(20)), Width = Dpi.S(220) };
                var sizes = new[] { new Size(project.Width, project.Height), new Size(3840, 2160), new Size(2560, 1440), new Size(1920, 1080), new Size(1280, 720), new Size(1080, 1920), new Size(1080, 1080) };
                foreach (var s in sizes) size.Items.Add(s.Width + " × " + s.Height + (s == sizes[0] ? " (now)" : "")); size.SelectedIndex = 0;
                var fps = new ThemedCombo { Location = new Point(Dpi.S(140), Dpi.S(62)), Width = Dpi.S(120) }; foreach (var v in new[] { 15, 24, 25, 30, 60 }) fps.Items.Add(v + " fps"); fps.SelectedItem = project.Fps + " fps"; if (fps.SelectedIndex < 0) { fps.Items.Add(project.Fps + " fps"); fps.SelectedItem = project.Fps + " fps"; }
                var bg = new ColorChip(Color.FromArgb(project.Background), false, "Background colour") { Location = new Point(Dpi.S(140), Dpi.S(102)) };
                bg.PickRequested += delegate { Color c; if (ColorPickerDialog.Pick(f, bg.Value, "Background colour", out c)) bg.Value = c; };
                f.Controls.Add(new Label { Text = "Canvas size", Location = new Point(Dpi.S(20), Dpi.S(24)), AutoSize = true });
                f.Controls.Add(new Label { Text = "Frame rate", Location = new Point(Dpi.S(20), Dpi.S(66)), AutoSize = true });
                f.Controls.Add(new Label { Text = "Background", Location = new Point(Dpi.S(20), Dpi.S(108)), AutoSize = true });
                var ok = new FlatButton("OK", true) { Size = Dpi.S(100, 36), Location = new Point(Dpi.S(150), Dpi.S(176)), DialogResult = DialogResult.OK };
                var cancel = new FlatButton("Cancel", false) { Size = Dpi.S(100, 36), Location = new Point(Dpi.S(260), Dpi.S(176)), DialogResult = DialogResult.Cancel };
                f.Controls.AddRange(new Control[] { size, fps, bg, ok, cancel }); f.AcceptButton = ok; f.CancelButton = cancel;
                if (f.ShowDialog(this) != DialogResult.OK) return;
                Push("settings"); var sz = sizes[size.SelectedIndex]; project.Width = sz.Width & ~1; project.Height = sz.Height & ~1; project.Fps = int.Parse(((string)fps.SelectedItem).Split(' ')[0]); project.Background = bg.Value.ToArgb();
                Changed(); UpdateTitle();
            }
        }

        // ------------------------------------------------------------ media
        void ImportMedia()
        {
            using (var d = new OpenFileDialog { Multiselect = true, InitialDirectory = Settings.Folder, Filter = "Media|*.mp4;*.mov;*.wmv;*.avi;*.m4v;*.mkv;*.webm;*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.wav;*.mp3;*.m4a;*.wma;*.aac|All files|*.*" })
                if (d.ShowDialog(this) == DialogResult.OK) foreach (var f in d.FileNames) AddToBin(f);
        }
        void AddToBin(string f)
        {
            if (Path.GetExtension(f).Equals(VProject.Ext, StringComparison.OrdinalIgnoreCase)) { if (ConfirmClose()) try { LoadProject(VProject.Load(f)); } catch (Exception ex) { MessageBox.Show(this, ex.Message, "XL-Capture Video Editor"); } return; }
            if (!MediaStore.Accepts(f)) { Say(Path.GetFileName(f) + " is not a video, picture or sound file."); return; }
            if (!project.Media.Contains(f, StringComparer.OrdinalIgnoreCase)) { project.Media.Add(f); MarkDirty(); }
            var m = MediaStore.Get(f); if (m.Failed) Say(Path.GetFileName(f) + " could not be read: " + m.Error); else Say("Added " + Path.GetFileName(f) + " to the media bin. Drag it onto the timeline.");
            SetTool("media");
        }
        // a media file on the timeline at t: on the track asked for if it is free there, else the first free track from the bottom, else a new one
        VClip AddMediaClip(string f, int trackIndex, double t)
        {
            var m = MediaStore.Get(f); if (m == null || m.Failed) { Say("That file cannot be read."); return null; }
            if (!project.Media.Contains(f, StringComparer.OrdinalIgnoreCase)) project.Media.Add(f);
            var c = new VClip { Kind = m.IsImage ? VKind.Image : VKind.Media, File = f, Start = t, Length = Math.Max(0.1, m.Duration) };
            Place(c, trackIndex); return c;
        }
        void Place(VClip c, int trackIndex)
        {
            Func<VTrack, bool> free = tr => !tr.Lock && !tr.Clips.Any(o => o.Start < c.End - 0.001 && o.End > c.Start + 0.001);
            VTrack target = trackIndex >= 0 && trackIndex < project.Tracks.Count && free(project.Tracks[trackIndex]) ? project.Tracks[trackIndex] : null;
            if (target == null && !VKind.IsAnnotation(c.Kind)) target = project.Tracks.FirstOrDefault(free);
            if (target == null && VKind.IsAnnotation(c.Kind)) target = Enumerable.Reverse(project.Tracks).FirstOrDefault(tr => free(tr) && !tr.Clips.Any(o => o.HasMedia));
            if (target == null) { target = new VTrack { Name = "Track " + (project.Tracks.Count + 1) }; project.Tracks.Add(target); }
            target.Clips.Add(c);
        }
        VClip NewAnnotation(string kind, double t)
        {
            var c = new VClip { Kind = kind, Start = t, Length = 4, TransIn = "fade", TransOut = "fade", TransInLen = 0.3, TransOutLen = 0.3 };
            double u = project.Height / 1080.0;      // sizes are set for a 1080-high canvas and scaled to this one
            switch (kind)
            {
                case VKind.Callout: c.Text = "Your text here"; c.W = 520 * u; c.H = 150 * u; c.FontSize = 40 * u; c.Fill = Color.White.ToArgb(); c.Color = Theme.Accent.ToArgb(); c.TextColor = Theme.Ink.ToArgb(); c.Thickness = 6 * u; break;
                case VKind.Text: c.Text = "Title"; c.W = 900 * u; c.H = 160 * u; c.FontSize = 84 * u; c.TextColor = Color.White.ToArgb(); c.Y = -project.Height * 0.3; break;
                case VKind.Keystroke: c.Text = "Ctrl + S"; c.W = 300 * u; c.H = 110 * u; c.FontSize = 44 * u; c.Fill = Color.FromArgb(235, 28, 31, 34).ToArgb(); c.TextColor = Color.White.ToArgb(); c.Y = project.Height * 0.36; break;
                case VKind.Arrow: c.X = -460 * u; c.Y = -280 * u; c.X2 = -160 * u; c.Y2 = -110 * u; c.Thickness = 10 * u; c.Color = Theme.Mark.ToArgb(); break;
                case VKind.Rect: c.W = 420 * u; c.H = 240 * u; c.Thickness = 8 * u; c.Color = Theme.Mark.ToArgb(); c.Fill = 0; break;
                case VKind.Ellipse: c.W = 420 * u; c.H = 260 * u; c.Thickness = 8 * u; c.Color = Theme.Mark.ToArgb(); break;
                case VKind.Highlight: c.W = 520 * u; c.H = 90 * u; c.Color = Color.FromArgb(255, 230, 0).ToArgb(); break;
                case VKind.Blur: c.W = 420 * u; c.H = 200 * u; c.X = project.Width * 0.25; c.Y = -project.Height * 0.25; c.Thickness = 10 * u; c.TransIn = c.TransOut = ""; break;
                case VKind.Spotlight: c.W = 460 * u; c.H = 300 * u; c.X = -project.Width * 0.2; break;
                case VKind.Box: c.W = 520 * u; c.H = 260 * u; c.Color = Color.FromArgb(0xE0, 0x1A, 0x3A).ToArgb(); c.Thickness = Math.Max(3, Math.Round(project.Width / 430.0)); c.TransIn = c.TransOut = ""; c.Length = 3; break;
                case VKind.SlideCallout:
                    // as in the example video: a square red panel against the right edge, about half the width of the video, its white text centred
                    c.Runs = new List<VRun> { new VRun { Text = "Your text here" } };
                    c.Text = "Your text here"; c.FontName = CoType.Body; c.Bold = false; c.FontSize = 32 * 4 / 3.0 * project.Width / 1920; c.Fill = Color.FromArgb(0xF0, 0x0F, 0x2E).ToArgb(); c.TextColor = Color.White.ToArgb();
                    c.TextCenter = true; c.CoW = Math.Round(project.Width * 0.514); c.CoH = Math.Round(project.Height * 0.196); c.TypeSpeed = 60;
                    c.Y = project.Height * 0.15; c.TransIn = c.TransOut = ""; c.Length = VRender.CalloutLength(project, c); break;
            }
            // the person's own default for these two (set from the clip's properties) replaces the built-in look
            if (VKind.Animates(kind) && VDefaults.Has(kind)) { VDefaults.Apply(c, project); if (kind == VKind.SlideCallout) c.Length = VRender.CalloutLength(project, c); }
            return c;
        }

        // ------------------------------------------------------------ the tool panels
        void SetTool(string key)
        {
            tool = key; foreach (var b in railBtns) { b.Selected = (string)b.Tag == key; b.Invalidate(); }
            BuildTool();
        }
        ZoomPanBox zoomBox;
        // the video the Zoom-n-Pan panel works on: the selected one when the playhead is over it, else the top video under the playhead
        VClip ZoomTarget()
        {
            if (project == null) return null; double t = timeline.Time; var c = timeline.Selected;
            if (c != null && c.Kind == VKind.Media && t >= c.Start - 0.001 && t <= c.End + 0.001) { var m = MediaStore.Get(c.File); if (m != null && m.HasVideo) return c; }
            for (int i = project.Tracks.Count - 1; i >= 0; i--) { var tr = project.Tracks[i]; if (tr.Hidden) continue; foreach (var o in tr.Clips) if (o.Kind == VKind.Media && t >= o.Start && t < o.End) { var m = MediaStore.Get(o.File); if (m != null && m.HasVideo) return o; } }
            return null;
        }
        // a move for the box: it ends at the playhead, leading in from up to 0.7 s before it (no further back than the move before it), and arrives where the box is now
        void AddBoxMove(VClip c)
        {
            double local = Math.Max(0, Math.Min(c.Length - 0.05, timeline.Time - c.Start));
            double prevEnd = c.Moves.Where(o => o.End <= local + 0.001).Select(o => o.End).DefaultIfEmpty(0).Max(), at = Math.Max(prevEnd, local - 0.7), len = local - at;
            if (len < 0.1) { at = local; len = 0.7; }
            if (c.Moves.Any(o => at < o.End - 0.001 && at + len > o.At + 0.001)) { Say("There is already a move here. Moves cannot sit on top of each other."); return; }
            Push("move"); var r = VRender.BoxAt(project, c, c.Start + at + len);
            var mv = new VMove { At = at, Len = len, X = r.X + r.Width / 2 - project.Width / 2.0, Y = r.Y + r.Height / 2 - project.Height / 2.0, W = r.Width / Math.Max(0.01, c.Scale), H = r.Height / Math.Max(0.01, c.Scale) };
            c.Moves.Add(mv); c.Moves.Sort((a, b) => a.At.CompareTo(b.At)); Changed();
            Say("Move added, ending at the playhead. Drag the box on the canvas to where it should arrive.");
        }
        // the zoom the panel changes, as in Camtasia: the one over the playhead, else a new one ending at the playhead that starts from what is shown there
        VZoom ZoomAtPlayhead(VClip c)
        {
            double local = Math.Max(0, Math.Min(c.Length, timeline.Time - c.Start));
            var over = c.Zooms.FirstOrDefault(o => local >= o.At - 0.001 && local <= o.End + 0.001); if (over != null) return over;
            double prevEnd = c.Zooms.Where(o => o.End <= local + 0.001).Select(o => o.End).DefaultIfEmpty(0).Max(), nextAt = c.Zooms.Where(o => o.At >= local - 0.001).Select(o => o.At).DefaultIfEmpty(c.Length).Min();
            double zAt = Math.Max(prevEnd, local - VZoom.DefaultLen), zEnd = local;
            if (zEnd - zAt < VTrans.Frame) { zAt = local; zEnd = Math.Min(nextAt, local + VZoom.DefaultLen); }
            if (zEnd - zAt < VTrans.Frame) { Say("There is no room for a zoom here."); return null; }
            double s, cx, cy; VRender.ZoomAt(c, local, out s, out cx, out cy);
            var z = new VZoom { At = zAt, Len = zEnd - zAt, Scale = s, Cx = cx, Cy = cy }; c.Zooms.Add(z); c.Zooms.Sort((a, b) => a.At.CompareTo(b.At)); return z;
        }
        // media still being read (its pictures, its sound) changes only how its tile looks: the tiles are redrawn, and the panel is built again only when the
        // list of media itself changes (rebuilding it every few tenths of a second while a video loaded made the whole panel, Import media included, blink)
        string mediaBinShown;
        void RefreshMediaBin()
        {
            if (string.Join("|", project.Media) != mediaBinShown) { BuildTool(); return; }
            foreach (Control c in toolFlow.Controls) if (c is MediaTile) c.Invalidate();
        }
        void BuildTool()
        {
            zoomBox = null;
            toolFlow.SuspendLayout();
            foreach (Control c in toolFlow.Controls.Cast<Control>().ToList()) c.Dispose();
            toolFlow.Controls.Clear();
            int w = toolPanel.Width - toolFlow.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth - Dpi.S(4);
            switch (tool)
            {
                case "media":
                {
                    mediaBinShown = string.Join("|", project.Media);
                    Head("Media bin", w); Note("Drag onto the timeline, or double-click to add it at the playhead.", w);
                    var b = new FlatButton("Import media...", false) { Icon = Ic.Plus, Size = new Size(w, Dpi.S(36)) }; b.Click += delegate { ImportMedia(); }; toolFlow.Controls.Add(b); toolFlow.SetFlowBreak(b, true);
                    foreach (var f in project.Media) toolFlow.Controls.Add(new MediaTile(f, (w - Dpi.S(18)) / 2, this));
                    if (project.Media.Count > 0) toolFlow.SetFlowBreak(toolFlow.Controls[toolFlow.Controls.Count - 1], true);
                    var rec = Recent(); if (rec.Count > 0) { Head("Recent recordings", w); foreach (var f in rec) toolFlow.Controls.Add(new MediaTile(f, (w - Dpi.S(18)) / 2, this)); }
                    break;
                }
                case "annotations":
                    Head("Animated", w); Note("Click one, then draw on the video. Box is a dashed box round an area, which fades in and out; Slide-in callout slides in from the right and types itself.", w);
                    Tile("anno:" + VKind.Box, "Box", Ic.SelectRect, w); Tile("anno:" + VKind.SlideCallout, "Slide-in callout", Ic.Callout, w);
                    Head("Annotations", w); Note("Drag onto the timeline or the canvas, or double-click to add at the playhead. Double-click text on the canvas to change it.", w);
                    foreach (var k in new[] { VKind.Callout, VKind.Text, VKind.Keystroke, VKind.Arrow, VKind.Rect, VKind.Ellipse, VKind.Highlight, VKind.Blur, VKind.Spotlight }) Tile("anno:" + k, VKind.Name(k), AnnoIcon(k), w);
                    break;
                case "transitions":
                    Head("Transitions", w); Note("Drag onto the start or the end of a clip; between two clips that touch, it goes across the cut. Double-click to put it on both ends of the selected clip. Drag its edge on the timeline to change its length.", w);
                    foreach (var t in new[] { new[] { "fade", "Fade" }, new[] { "slide-left", "Slide from left" }, new[] { "slide-right", "Slide from right" }, new[] { "slide-up", "Slide up" }, new[] { "wipe", "Wipe" }, new[] { "zoom", "Zoom" }, new[] { "pop", "Pop" } }) Tile("trans:" + t[0], t[1], Ic.Layers, w);
                    ActionButton("Remove the selected clip's transitions", w, delegate { var c = Sel(); if (c == null) return; Push("trans"); VTrans.Remove(project, c, true); VTrans.Remove(project, c, false); timeline.SelTrans = null; Changed(); });
                    break;
                case "animations":
                {
                    Head("Zoom-n-Pan", w); Note("As in Camtasia: put the playhead where the zoom should end, then drag the frame on this copy of the video, or its corners to zoom in or out (the mouse wheel zooms too). It adds a zoom ending at the playhead, or changes the one already there.", w);
                    zoomBox = new ZoomPanBox { Size = new Size(w, (int)(w * 0.62)), Margin = Dpi.P(0, 0, 0, 8), Frames = frames, Clip = ZoomTarget, Time = () => timeline.Time };
                    VZoom editing = null; VClip editingClip = null;
                    zoomBox.Begin += delegate
                    {
                        var c = ZoomTarget(); editing = null; editingClip = c; if (c == null) return;
                        Push("zoompanel"); editing = ZoomAtPlayhead(c);
                        if (editing != null) { timeline.Selected = c; timeline.SelectedZoom = editing; canvas.Selected = c; canvas.SelectedZoom = null; }
                    };
                    zoomBox.Changing += delegate(double zs, double zx, double zy) { if (editing == null) return; editing.Scale = zs; editing.Cx = zx; editing.Cy = zy; MarkDirty(); canvas.Invalidate(); timeline.Invalidate(); };
                    zoomBox.Done += delegate { if (editing == null) return; Changed(); Say("Zoom-n-Pan at " + (editing.Scale * 100).ToString("0") + "%, ending at " + VTimeline.Clock(editingClip.Start + editing.End) + ". Drag the arrow's ends on the timeline to change its timing."); editing = null; };
                    toolFlow.Controls.Add(zoomBox); toolFlow.SetFlowBreak(zoomBox, true);
                    foreach (var z in new[] { 1.5, 2.0, 3.0 }) { var zz = z; Tile("zoom:" + zz.ToString(System.Globalization.CultureInfo.InvariantCulture), "Zoom to " + (zz * 100) + "%", Ic.ZoomIn, w); }
                    Tile("zoom:1", "Zoom back out", Ic.ZoomOut, w);
                    Head("Behaviors", w); Note("How the selected annotation comes in and goes out.", w);
                    foreach (var t in new[] { new[] { "fade", "Fade" }, new[] { "pop", "Pop up" }, new[] { "slide-left", "Slide in" }, new[] { "slide-up", "Fly up" }, new[] { "wipe", "Reveal" }, new[] { "zoom", "Scale" } }) Tile("beh:" + t[0], t[1], Ic.Wand, w);
                    break;
                }
                case "cursor":
                {
                    Head("Cursor effects", w);
                    var c = Sel(); var m = c != null && c.Kind == VKind.Media ? MediaStore.Get(c.File) : null;
                    if (m == null) Note("Select a video on the timeline first.", w);
                    else if (m.Cursor == null) Note("This video has no cursor path. Recordings made with this version of XL-Capture keep one, so their cursor can be highlighted, magnified and its clicks shown.", w);
                    else if (m.OwnPointer)
                    {
                        Note("For the selected video. XL-Capture draws this recording's pointer, so you can hide it, resize it or change its effects. Its size and colours are in the properties.", w);
                        Check("Show the pointer", !c.PointerHidden, v => c.PointerHidden = !v, w);
                        Check("Highlight", HighlightOn(m, c), v => SetHighlight(m, c, v), w); Check("Click animation", ClicksOn(m, c), v => SetClicks(m, c, v), w);
                        Check("Magnify around the cursor", c.CursorMagnify, v => c.CursorMagnify = v, w);
                    }
                    else
                    {
                        Note("For the selected video. Its pointer is part of the picture, so it cannot be hidden or resized; recordings made with this version keep a copy without it.", w);
                        Check("Highlight the cursor", c.CursorHighlight, v => c.CursorHighlight = v, w); Check("Show clicks as rings", c.ClickRings, v => c.ClickRings = v, w); Check("Magnify around the cursor", c.CursorMagnify, v => c.CursorMagnify = v, w);
                    }
                    break;
                }
                case "audio":
                    Head("Audio effects", w); Note("Drag onto a clip, or double-click for the selected clip.", w);
                    Tile("fx:fadein", "Fade in", Ic.ZoomIn, w); Tile("fx:fadeout", "Fade out", Ic.ZoomOut, w); Tile("fx:mute", "Mute clip", Ic.Mute, w); Tile("fx:louder", "Louder (+50%)", Ic.Speaker, w);
                    break;
                case "visual":
                    Head("Visual effects", w); Note("Drag onto a clip, or double-click for the selected clip. Change them in the properties on the right.", w);
                    foreach (var t in new[] { new object[] { "shadow", "Drop shadow", Ic.Layers }, new object[] { "border", "Border", Ic.Shape }, new object[] { "corners", "Rounded corners", Ic.SelectRect }, new object[] { "gray", "Black and white", Ic.Image }, new object[] { "sepia", "Sepia", Ic.Fill }, new object[] { "color", "Colour adjustment", Ic.Effects }, new object[] { "speed2", "Speed 2x", Ic.Next }, new object[] { "speed05", "Slow motion 0.5x", Ic.Clock }, new object[] { "clear", "Remove effects", Ic.Reset } })
                        Tile("fx:" + t[0], (string)t[1], (Ic)t[2], w);
                    break;
            }
            toolFlow.ResumeLayout();
        }
        static Ic AnnoIcon(string k) { switch (k) { case VKind.Arrow: return Ic.Arrow; case VKind.Rect: return Ic.Shape; case VKind.Ellipse: return Ic.Shape; case VKind.Highlight: return Ic.Marker; case VKind.Blur: return Ic.Blur; case VKind.Spotlight: return Ic.Spotlight; case VKind.Text: return Ic.Text; case VKind.Keystroke: return Ic.Grid; } return Ic.Callout; }
        List<string> Recent()
        {
            try { return Directory.Exists(Settings.Folder) ? new DirectoryInfo(Settings.Folder).GetFiles("*.mp4").OrderByDescending(f => f.LastWriteTime).Take(10).Select(f => f.FullName).Where(f => !project.Media.Contains(f, StringComparer.OrdinalIgnoreCase)).ToList() : new List<string>(); }
            catch { return new List<string>(); }
        }
        void Head(string text, int w) { var l = new Label { Text = text, Font = Theme.Semi(10.5f), ForeColor = Theme.Ink, AutoSize = false, Size = new Size(w, Dpi.S(30)), TextAlign = ContentAlignment.BottomLeft, Margin = Dpi.P(0, 6, 0, 2) }; toolFlow.Controls.Add(l); toolFlow.SetFlowBreak(l, true); }
        void Note(string text, int w)
        {
            var l = new Label { Text = text, Font = Theme.Body(8.5f), ForeColor = Theme.Slate, AutoSize = false, Margin = Dpi.P(0, 0, 0, 8) };
            l.Size = new Size(w, TextRenderer.MeasureText(text, l.Font, new Size(w, 1000), TextFormatFlags.WordBreak).Height + Dpi.S(4)); toolFlow.Controls.Add(l); toolFlow.SetFlowBreak(l, true);
        }
        void Tile(string payload, string text, Ic ic, int w)
        {
            var t = new ItemTile(payload, text, ic) { Size = new Size((w - Dpi.S(18)) / 2, Dpi.S(72)), Margin = Dpi.P(0, 0, 8, 8) };
            t.DoubleClick += delegate { Apply(payload, -1, timeline.Time, null); SetCanvasTool("select"); };
            if (payload == "anno:" + VKind.Box || payload == "anno:" + VKind.SlideCallout) t.Click += delegate { SetCanvasTool(payload.Substring(5)); };
            toolFlow.Controls.Add(t);
        }
        void ActionButton(string text, int w, EventHandler click) { var b = new FlatButton(text, false) { Quiet = true, Font = Theme.Body(9f), Size = new Size(w, Dpi.S(34)) }; b.Click += click; toolFlow.Controls.Add(b); toolFlow.SetFlowBreak(b, true); }
        void Check(string text, bool on, Action<bool> set, int w)
        {
            var cb = new CheckBox { Text = text, Checked = on, AutoSize = false, Size = new Size(w, Dpi.S(30)), Font = Theme.Body(9.5f), ForeColor = Theme.Ink };
            cb.CheckedChanged += delegate { Push("check:" + text); set(cb.Checked); MarkDirty(); canvas.Invalidate(); timeline.Invalidate(); };
            toolFlow.Controls.Add(cb); toolFlow.SetFlowBreak(cb, true);
        }
        // XL-Capture's own highlight and click animation on a pointer the editor draws: on as recorded unless turned off, or turned on when the recording had them off
        static bool HighlightOn(MediaEntry m, VClip c) { return (m.Cursor.RecHighlight && !c.HighlightOff) || c.CursorHighlight; }
        static void SetHighlight(MediaEntry m, VClip c, bool v) { if (m.Cursor.RecHighlight) { c.HighlightOff = !v; c.CursorHighlight = false; } else c.CursorHighlight = v; }
        static bool ClicksOn(MediaEntry m, VClip c) { return (m.Cursor.RecClicks && !c.ClicksOff) || c.ClickRings; }
        static void SetClicks(MediaEntry m, VClip c, bool v) { if (m.Cursor.RecClicks) { c.ClicksOff = !v; c.ClickRings = false; } else c.ClickRings = v; }
        // where a zoom may go on its clip: after the one before it and before the next, inside the clip
        static void ZoomRoom(VClip c, VZoom z, out double lo, out double hi) { lo = 0; hi = c.Length; foreach (var o in c.Zooms) { if (o == z) continue; if (o.At < z.At) lo = Math.Max(lo, o.End); else hi = Math.Min(hi, o.At); } }
        VClip Sel() { var c = timeline.Selected; if (c == null) Say("Select a clip on the timeline first."); return c; }

        // something from a panel (or a file) dropped on the timeline (track, time, clip under the pointer) or double-clicked (-1, playhead, null)
        void DropItem(string payload, int ti, double t, VClip under) { Apply(payload, ti, t, under); }
        internal void Apply(string payload, int ti, double t, VClip under)
        {
            int colon = payload.IndexOf(':'); string kind = colon < 0 ? payload : payload.Substring(0, colon), arg = colon < 0 ? "" : payload.Substring(colon + 1);
            var target = under ?? timeline.Selected;
            switch (kind)
            {
                case "file": AddToBin(arg); if (MediaStore.Accepts(arg)) { Push("add"); var c = AddMediaClip(arg, ti, t); Select(c); Changed(); } break;
                case "media": { Push("add"); var c = AddMediaClip(arg, ti, t); Select(c); Changed(); break; }
                case "anno": { Push("add"); var c = NewAnnotation(arg, t); Place(c, ti >= 0 ? ti : project.Tracks.Count); Select(c); Changed(); break; }
                case "trans":
                {
                    if (target == null) { Say("Drop a transition on a clip, or select a clip first."); return; }
                    if (VKind.Animates(target.Kind)) { Say("This annotation has its own animation."); return; }
                    // as in Camtasia: on the end of the clip it was dropped nearer to (across the cut when another clip touches that end), or on both ends of the selected clip
                    Push("trans"); Select(target);
                    if (under == null) { VTrans.Add(project, target, true, arg); VTrans.Add(project, target, false, arg); }
                    else
                    {
                        bool start = timeline.NearStart(under, Cursor.Position); VTrans.Add(project, target, start, arg);
                        if (start && VTrans.SpansIn(project, target)) { timeline.SelTrans = VTrans.Neighbour(project, target, false); timeline.SelTransStart = false; } else { timeline.SelTrans = target; timeline.SelTransStart = start; }
                    }
                    Changed(); Say("Transition added. Drag its edge on the timeline to change its length; Delete removes it."); break;
                }
                case "beh":
                    if (target == null || !VKind.IsAnnotation(target.Kind)) { Say("Select an annotation first."); return; }
                    if (VKind.Animates(target.Kind)) { Say("This annotation has its own animation."); return; }
                    Push("beh"); target.TransIn = target.TransOut = arg; Select(target); Changed(); break;
                case "zoom":
                {
                    if (target == null || target.Kind != VKind.Media) { Say("Select a video on the timeline first, then add the zoom."); return; }
                    double local = Math.Max(0, Math.Min(target.Length - 0.1, (under != null ? t : timeline.Time) - target.Start)); double scale = double.Parse(arg, System.Globalization.CultureInfo.InvariantCulture);
                    double s, cx, cy; VRender.ZoomAt(target, local, out s, out cx, out cy);
                    var m = MediaStore.Get(target.File); PointF cur; if (scale > 1 && m != null && m.Cursor != null && m.Cursor.At(target.SrcAt(local), out cur)) { cx = cur.X / m.Size.Width; cy = cur.Y / m.Size.Height; }
                    // as in Camtasia: an animation already over the playhead is changed rather than another put on top of it; a new one ends at the playhead and
                    // leads in from up to a second before it (no further back than the animation before it); right at the start of the clip it runs forwards instead
                    var over = target.Zooms.FirstOrDefault(o => local >= o.At - 0.001 && local <= o.End + 0.001);
                    if (over != null)
                    {
                        Push("zoom"); over.Scale = scale; if (scale <= 1.001) { over.Cx = over.Cy = 0.5; } Select(target); timeline.SelectedZoom = over; canvas.SelectedZoom = over; Changed();
                        Say("There is already a zoom here, so it was changed to " + (scale * 100).ToString("0") + "%. Zooms cannot sit on top of each other."); break;
                    }
                    double prevEnd = target.Zooms.Where(o => o.End <= local + 0.001).Select(o => o.End).DefaultIfEmpty(0).Max(), nextAt = target.Zooms.Where(o => o.At >= local - 0.001).Select(o => o.At).DefaultIfEmpty(target.Length).Min();
                    double zAt = Math.Max(prevEnd, local - VZoom.DefaultLen), zEnd = local;
                    if (zEnd - zAt < VTrans.Frame) { zAt = local; zEnd = Math.Min(nextAt, local + VZoom.DefaultLen); }
                    if (zEnd - zAt < VTrans.Frame) { Say("There is no room for a zoom here."); break; }
                    double s1, cx1, cy1; VRender.ZoomAt(target, zEnd, out s1, out cx1, out cy1); if (scale > 1 && m != null && m.Cursor != null && m.Cursor.At(target.SrcAt(zEnd), out cur)) { cx = cur.X / m.Size.Width; cy = cur.Y / m.Size.Height; } else if (scale <= 1.001) { cx = cy = 0.5; }
                    Push("zoom"); var z = new VZoom { At = zAt, Len = zEnd - zAt, Scale = scale, Cx = cx, Cy = cy }; target.Zooms.Add(z); target.Zooms.Sort((a, b) => a.At.CompareTo(b.At));
                    Select(target); timeline.SelectedZoom = z; canvas.SelectedZoom = z; Changed(); Say("Zoom added, ending at the playhead. Drag the frame on the canvas to choose what it shows; drag the arrow's ends on the timeline to change its timing."); break;
                }
                case "fx":
                {
                    if (target == null) { Say("Drop an effect on a clip, or select a clip first."); return; }
                    Push("fx");
                    switch (arg)
                    {
                        case "fadein": target.FadeIn = 1; break; case "fadeout": target.FadeOut = 1; break; case "mute": target.Volume = 0; break; case "louder": target.Volume = Math.Min(4, target.Volume * 1.5); break;
                        case "shadow": target.Shadow = true; break; case "border": target.Border = Math.Max(4, target.Border); break; case "corners": target.Corners = Math.Max(24, target.Corners); break;
                        case "gray": target.Gray = true; target.Sepia = false; break; case "sepia": target.Sepia = true; target.Gray = false; break; case "color": target.Brightness = 10; target.Contrast = 15; break;
                        case "speed2": SetSpeed(target, 2); break; case "speed05": SetSpeed(target, 0.5); break;
                        case "clear": target.Shadow = target.Gray = target.Sepia = target.CursorHighlight = target.ClickRings = target.CursorMagnify = false; target.Border = target.Corners = target.Brightness = target.Contrast = 0; target.FadeIn = target.FadeOut = 0; break;
                    }
                    Select(target); Changed(); break;
                }
            }
        }
        void Select(VClip c) { timeline.Multi.Clear(); timeline.Selected = c; timeline.SelectedZoom = null; timeline.SelTrans = null; canvas.Selected = c; canvas.SelectedZoom = null; timeline.EnsureClipVisible(c); }
        // the canvas tools: Select, or draw a Box, or place a Slide-in callout
        void SetCanvasTool(string key)
        {
            canvas.Tool = key; foreach (var c in toolChips) { c.Selected = (string)c.Tag == key; c.Invalidate(); }
            canvas.Cursor = key == "select" ? Cursors.Default : Cursors.Cross;
            Say(key == VKind.Box ? "Drag on the video to draw a box. It starts at the playhead." : key == VKind.SlideCallout ? "Click on the video at the height the callout should sit. It slides in from the right edge." : "");
        }
        // something drawn or dropped on the canvas: a size (a drawn box), or none (placed at the point with its usual size)
        void CreateOnCanvas(string kind, RectangleF r)
        {
            if (project.Duration <= 0.05 && project.AllClips.Count() == 0) { Say("Add a video to the timeline first."); return; }
            Push("add"); var c = NewAnnotation(kind, timeline.Time); double cx = project.Width / 2.0, cy = project.Height / 2.0;
            if (r.Width > 0 && r.Height > 0) { c.W = r.Width; c.H = r.Height; c.X = r.X + r.Width / 2 - cx; c.Y = r.Y + r.Height / 2 - cy; }
            else if (kind == VKind.Arrow) { double mx = (c.X + c.X2) / 2, my = (c.Y + c.Y2) / 2, dx = r.X - cx - mx, dy = r.Y - cy - my; c.X += dx; c.X2 += dx; c.Y += dy; c.Y2 += dy; }
            else if (kind == VKind.SlideCallout) c.Y = r.Y - cy;
            else { c.X = r.X - cx; c.Y = r.Y - cy; }
            Place(c, project.Tracks.Count); Select(c); SetCanvasTool("select"); Changed();
            if (kind == VKind.SlideCallout) BeginInvoke((Action)delegate { canvas.BeginEdit(c); });      // straight on to typing its text
        }
        // a new speed keeps the same part of the media: the clip gets longer or shorter
        void SetSpeed(VClip c, double speed)
        {
            if (c.Kind != VKind.Media) return; speed = Math.Max(0.1, Math.Min(8, speed));
            double srcLen = c.PlayLen * c.Speed; c.Speed = speed; c.Length = c.HoldStart + c.HoldEnd + Math.Max(0.05, srcLen / speed);
            var tr = project.TrackOf(c); var next = tr == null ? null : tr.Clips.Where(o => o != c && o.Start >= c.Start).OrderBy(o => o.Start).FirstOrDefault();
            if (next != null && c.End > next.Start + 0.001) { double shift = c.End - next.Start; foreach (var o in tr.Clips.Where(o => o != c && o.Start >= next.Start - 0.001)) o.Start += shift; }
        }

        // ------------------------------------------------------------ editing on the timeline
        void Split()
        {
            double t = timeline.Time; var targets = new List<VClip>();
            if (timeline.Selected != null && t > timeline.Selected.Start + 0.02 && t < timeline.Selected.End - 0.02) targets.Add(timeline.Selected);
            else foreach (var tr in project.Tracks) if (!tr.Lock) targets.AddRange(tr.Clips.Where(c => t > c.Start + 0.02 && t < c.End - 0.02));
            if (targets.Count == 0) { Say("Put the playhead over a clip to split it."); return; }
            Push("split");
            foreach (var c in targets)
            {
                var tr = project.TrackOf(c); double cut = t - c.Start;
                // what the zoom was at the cut carries on in the second part
                double s, cx, cy; VRender.ZoomAt(c, cut, out s, out cx, out cy);
                var b = c.SplitOff(cut); if (s > 1.001) b.Zooms.Insert(0, new VZoom { At = 0, Len = 0, Scale = s, Cx = cx, Cy = cy });
                tr.Clips.Add(b);
            }
            Changed(); Say("Split at " + VTimeline.Clock(t) + ".");
        }
        // Join: the chosen clips go end to end on the first one's track, in time order. Two parts of one video that were split apart (the second starting in the video
        // where the first ends) become one clip again. With one clip chosen, it is joined with the next clip on its track.
        void Join()
        {
            var sel = timeline.SelectedClips.OrderBy(c => c.Start).ToList();
            if (sel.Count == 1)
            {
                var tr1 = project.TrackOf(sel[0]); var next = tr1 == null ? null : tr1.Clips.Where(o => !ReferenceEquals(o, sel[0]) && o.Start >= sel[0].End - 0.001).OrderBy(o => o.Start).FirstOrDefault();
                if (next == null) { Say("There is no clip after this one on its track. Ctrl+click another clip to join them."); return; }
                sel.Add(next);
            }
            if (sel.Count < 2) { Say("Choose the clips to join: click one, then Ctrl+click the others."); return; }
            if (sel.Any(c => project.TrackOf(c) == null || project.TrackOf(c).Lock)) { Say("Clips on a locked track cannot be joined."); return; }
            Push("join"); var track = project.TrackOf(sel[0]); var prev = sel[0]; int merged = 0;
            foreach (var c in sel.Skip(1))
            {
                project.TrackOf(c).Clips.Remove(c); c.Start = prev.End;
                // whatever is in the way on the track moves later, to make room
                var inWay = track.Clips.Where(o => !ReferenceEquals(o, prev) && o.Start < c.End - 0.001 && o.End > c.Start + 0.001).ToList();
                if (inWay.Count > 0) { double push = c.End - inWay.Min(o => o.Start); foreach (var o in track.Clips.Where(o => !ReferenceEquals(o, prev) && o.Start >= prev.End - 0.001)) o.Start += push; }
                if (Mergeable(prev, c)) { MergeInto(prev, c); merged++; }
                else { track.Clips.Add(c); prev = c; }
            }
            project.Tracks.RemoveAll(t => t.Clips.Count == 0 && project.Tracks.Count > 1 && !ReferenceEquals(t, track));
            Select(sel[0]); Changed();
            Say(merged == sel.Count - 1 ? "Joined into one clip." : merged > 0 ? "Joined: " + merged + " joined into one, the rest put end to end." : "Put end to end. (Only parts of one video that were split apart become one clip.)");
        }
        // two parts of one video, the second carrying on where the first stops
        static bool Mergeable(VClip a, VClip b)
        {
            return a.Kind == VKind.Media && b.Kind == VKind.Media && string.Equals(a.File, b.File, StringComparison.OrdinalIgnoreCase) && Math.Abs(a.Speed - b.Speed) < 0.001
                && a.HoldEnd <= 0.001 && b.HoldStart <= 0.001 && Math.Abs(b.In - (a.In + a.PlayLen * a.Speed)) < 0.06 && Math.Abs(a.Volume - b.Volume) < 0.001;
        }
        static void MergeInto(VClip a, VClip b)
        {
            double off = a.Length;
            // the zoom Split adds to the start of the second part (the zoom carried on) is not needed once they are one
            foreach (var z in b.Zooms) { if (z.At <= 0.001 && z.Len <= 0.001) continue; var y = z.Copy(); y.At += off; a.Zooms.Add(y); }
            foreach (var m in b.Moves) { var y = m.Copy(); y.At += off; a.Moves.Add(y); }
            a.Length += b.Length; a.HoldEnd = b.HoldEnd; a.TransOut = b.TransOut; a.TransOutLen = b.TransOutLen; a.TransOutSpan = b.TransOutSpan; a.FadeOut = b.FadeOut;
        }
        void DeleteSel(bool ripple)
        {
            if (timeline.SelA >= 0 && timeline.SelB > timeline.SelA) { DeleteRange(timeline.SelA, timeline.SelB); return; }
            if (timeline.SelTrans != null && project.TrackOf(timeline.SelTrans) != null) { Push("trans"); VTrans.Remove(project, timeline.SelTrans, timeline.SelTransStart); timeline.SelTrans = null; Changed(); Say("Transition removed."); return; }
            if (timeline.SelectedZoom != null && timeline.Selected != null) { Push("zoom"); timeline.Selected.Zooms.Remove(timeline.SelectedZoom); timeline.SelectedZoom = null; canvas.SelectedZoom = null; Changed(); return; }
            if (timeline.Multi.Count > 1)
            {
                // several chosen: each goes (with Ctrl, the clips after it on its track close up), the last first so the shifts add up right
                var list = timeline.Multi.Where(o => project.TrackOf(o) != null && !project.TrackOf(o).Lock).OrderByDescending(o => o.Start).ToList(); if (list.Count == 0) return;
                Push("delete");
                foreach (var o in list) { var otr = project.TrackOf(o); otr.Clips.Remove(o); if (ripple) foreach (var q in otr.Clips.Where(q => q.Start >= o.End - 0.001)) q.Start -= o.Length; }
                timeline.Multi.Clear(); timeline.Selected = null; canvas.Selected = null; Changed(); Say(list.Count + " clips deleted."); return;
            }
            var c = timeline.Selected; if (c == null) { Say("Select a clip, or Shift+drag on the ruler to choose a range."); return; }
            var tr = project.TrackOf(c); if (tr == null || tr.Lock) return;
            Push("delete"); tr.Clips.Remove(c);
            if (ripple) foreach (var o in tr.Clips.Where(o => o.Start >= c.End - 0.001)) o.Start -= c.Length;
            timeline.Selected = null; canvas.Selected = null; Changed();
        }
        // take a stretch of time out of every unlocked track and close the gap
        void DeleteRange(double a, double b)
        {
            Push("range"); double len = b - a;
            foreach (var tr in project.Tracks.Where(t => !t.Lock))
            {
                foreach (var c in tr.Clips.ToList())
                {
                    if (c.End <= a + 0.001) continue;
                    if (c.Start >= b - 0.001) { c.Start -= len; continue; }
                    if (c.Start >= a - 0.001 && c.End <= b + 0.001) { tr.Clips.Remove(c); continue; }
                    if (c.Start < a && c.End > b)
                    {
                        // the range is inside the clip: keep both sides, joined
                        var tail = c.SplitOff(b - c.Start); c.SplitOff(a - c.Start); tail.Start = a; tr.Clips.Add(tail); continue;
                    }
                    if (c.Start < a) { c.SplitOff(a - c.Start); continue; }
                    // starts inside the range: its first part goes
                    var rest = c.SplitOff(b - c.Start); rest.Start = a; tr.Clips.Remove(c); tr.Clips.Add(rest);
                }
            }
            timeline.SelA = timeline.SelB = -1; SetTime(a, false); Changed(); Say("Took out " + len.ToString("0.00") + " s and closed the gap.");
        }
        void CopySel(bool cut)
        {
            var list = timeline.SelectedClips.OrderBy(o => o.Start).ToList(); if (list.Count == 0) { Say("Select a clip first."); return; }
            clipboard = list.Select(o => o.Copy()).ToList(); clipboardTracks = list.Select(o => project.Tracks.IndexOf(project.TrackOf(o))).ToList();
            if (cut)
            {
                var gone = list.Where(o => project.TrackOf(o) != null && !project.TrackOf(o).Lock).ToList();
                if (gone.Count > 0) { Push("cut"); foreach (var o in gone) project.TrackOf(o).Clips.Remove(o); timeline.Multi.Clear(); timeline.Selected = null; canvas.Selected = null; Changed(); }
            }
            else Say(list.Count > 1 ? list.Count + " clips copied." : "Copied.");
        }
        void Paste()
        {
            if (clipboard.Count == 0) { Say("Copy a clip first."); return; }
            Push("paste");
            if (clipboard.Count > 1)
            {
                // several: from the playhead, as far apart as they were, each on the track it came from where there is room
                double first = clipboard.Min(o => o.Start); var added = new List<VClip>();
                for (int i = 0; i < clipboard.Count; i++) { var o = clipboard[i].Copy(); o.Start = timeline.Time + (clipboard[i].Start - first); Place(o, i < clipboardTracks.Count ? clipboardTracks[i] : -1); added.Add(o); }
                Select(added[added.Count - 1]); foreach (var o in added) timeline.Multi.Add(o); Changed(); return;
            }
            var c = clipboard[0].Copy(); c.Start = timeline.Time;
            var tr = timeline.Selected != null ? project.TrackOf(timeline.Selected) : null; Place(c, tr == null ? -1 : project.Tracks.IndexOf(tr)); Select(c); Changed();
        }

        void ClipMenu(VClip c, Point at)
        {
            var m = new ContextMenuStrip { Renderer = new ThemeRenderer(), Font = Theme.Body(9.5f) };
            m.Items.Add("Split at the playhead", null, delegate { Split(); });
            m.Items.Add(timeline.Multi.Count > 1 ? "Join the chosen clips" : "Join with the next clip", null, delegate { Join(); });
            m.Items.Add("Copy", null, delegate { CopySel(false); }); m.Items.Add("Cut", null, delegate { CopySel(true); }); m.Items.Add("Duplicate", null, delegate { CopySel(false); Paste(); });
            m.Items.Add("Delete", null, delegate { DeleteSel(false); }); m.Items.Add("Ripple delete", null, delegate { DeleteSel(true); });
            m.Items.Add(new ToolStripSeparator());
            if (c.Kind == VKind.Media)
            {
                m.Items.Add("Add a zoom here (200%)", null, delegate { Apply("zoom:2", -1, timeline.Time, null); });
                var speed = new ToolStripMenuItem("Clip speed"); foreach (var s in new[] { 0.5, 1.0, 1.5, 2.0, 4.0 }) { var ss = s; speed.DropDownItems.Add(ss + "x", null, delegate { Push("speed"); SetSpeed(c, ss); Changed(); }); } speed.DropDown.Renderer = new ThemeRenderer(); m.Items.Add(speed);
                m.Items.Add("Export this frame as a picture...", null, delegate { ExportFrame(); });
            }
            var tr = new ToolStripMenuItem("Transitions"); tr.DropDown.Renderer = new ThemeRenderer();
            tr.DropDownItems.Add("Fade in and out", null, delegate { Push("trans"); c.TransIn = c.TransOut = "fade"; Changed(); });
            tr.DropDownItems.Add("Remove", null, delegate { Push("trans"); c.TransIn = c.TransOut = ""; Changed(); }); m.Items.Add(tr);
            m.Items.Add("Select its range (green to red)", null, delegate { timeline.SelA = c.Start; timeline.SelB = c.End; timeline.Invalidate(); });
            m.Show(at);
        }
        void TrackMenu(int ti, Point at)
        {
            var tr = project.Tracks[ti]; var m = new ContextMenuStrip { Renderer = new ThemeRenderer(), Font = Theme.Body(9.5f) };
            m.Items.Add("Insert a track above", null, delegate { Push("track"); project.Tracks.Insert(ti + 1, new VTrack { Name = "Track " + (project.Tracks.Count + 1) }); Changed(); });
            m.Items.Add("Insert a track below", null, delegate { Push("track"); project.Tracks.Insert(ti, new VTrack { Name = "Track " + (project.Tracks.Count + 1) }); Changed(); });
            m.Items.Add("Rename...", null, delegate { var s = Prompt("Rename the track", "Name", tr.Name); if (s != null) { Push("track"); tr.Name = s; Changed(); } });
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Select all its clips' range", null, delegate { if (tr.Clips.Count > 0) { timeline.SelA = tr.Clips.Min(c => c.Start); timeline.SelB = tr.Clips.Max(c => c.End); timeline.Invalidate(); } });
            m.Items.Add("Remove empty tracks", null, delegate { Push("track"); project.Tracks.RemoveAll(t => t.Clips.Count == 0); if (project.Tracks.Count == 0) project.Tracks.Add(new VTrack { Name = "Track 1" }); Changed(); });
            var del = new ToolStripMenuItem("Remove this track" + (tr.Clips.Count > 0 ? " and its clips" : "")); del.Click += delegate { Push("track"); project.Tracks.RemoveAt(ti); if (project.Tracks.Count == 0) project.Tracks.Add(new VTrack { Name = "Track 1" }); Changed(); }; m.Items.Add(del);
            m.Show(at);
        }
        string Prompt(string title, string label, string value)
        {
            using (var f = new Form { Text = title, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, StartPosition = FormStartPosition.CenterParent, BackColor = Theme.Sheet, Font = Theme.Body(9.5f), ClientSize = Dpi.S(380, 130), Icon = AppIcon.Get() })
            {
                f.Controls.Add(new Label { Text = label, Location = new Point(Dpi.S(16), Dpi.S(18)), AutoSize = true });
                var tb = new TextBox { Text = value, Location = new Point(Dpi.S(16), Dpi.S(42)), Width = Dpi.S(348) }; f.Controls.Add(tb);
                var ok = new FlatButton("OK", true) { Size = Dpi.S(90, 34), Location = new Point(Dpi.S(170), Dpi.S(82)), DialogResult = DialogResult.OK }; var cancel = new FlatButton("Cancel", false) { Size = Dpi.S(90, 34), Location = new Point(Dpi.S(272), Dpi.S(82)), DialogResult = DialogResult.Cancel };
                f.Controls.Add(ok); f.Controls.Add(cancel); f.AcceptButton = ok; f.CancelButton = cancel;
                return f.ShowDialog(this) == DialogResult.OK ? tb.Text : null;
            }
        }
        void EditText(VClip c)
        {
            using (var f = new Form { Text = "Text", FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, StartPosition = FormStartPosition.CenterParent, BackColor = Theme.Sheet, Font = Theme.Body(9.5f), ClientSize = Dpi.S(440, 220), Icon = AppIcon.Get() })
            {
                var tb = new TextBox { Text = c.Text.Replace("\n", "\r\n"), Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical, Location = new Point(Dpi.S(16), Dpi.S(16)), Size = Dpi.S(408, 140), Font = Theme.Body(11f) }; f.Controls.Add(tb);
                var ok = new FlatButton("OK", true) { Size = Dpi.S(90, 34), Location = new Point(Dpi.S(232), Dpi.S(172)), DialogResult = DialogResult.OK }; var cancel = new FlatButton("Cancel", false) { Size = Dpi.S(90, 34), Location = new Point(Dpi.S(334), Dpi.S(172)), DialogResult = DialogResult.Cancel };
                f.Controls.Add(ok); f.Controls.Add(cancel); f.CancelButton = cancel; tb.SelectAll();
                if (f.ShowDialog(this) != DialogResult.OK) return;
                Push("text"); c.Text = tb.Text.Replace("\r\n", "\n"); Changed();
            }
        }

        // ------------------------------------------------------------ properties
        bool propsSoon;
        void BuildPropsSoon() { if (propsSoon) return; propsSoon = true; BeginInvoke((Action)delegate { propsSoon = false; BuildProps(); }); }
        void BuildProps()
        {
            propFlow.SuspendLayout(); propFlow.Visible = false;      // hidden while it is filled: no layout or painting for each new control
            var scroll = propFlow.VerticalScroll.Value;
            foreach (Control c in propFlow.Controls.Cast<Control>().ToList()) c.Dispose();
            propFlow.Controls.Clear();
            int w = props.Width - Dpi.S(46); var c0 = timeline.Selected; var z = timeline.SelectedZoom;
            if (timeline.Multi.Count > 1)
            {
                var many = timeline.Multi.ToList();
                PHead(many.Count + " clips chosen", w);
                PNote("Drag any of them on the timeline to move them all together. Ctrl+click a clip to add it or take it out; drag a box on an empty part of the tracks to choose the clips it touches.", w);
                PButton("Join them", w, delegate { Join(); });
                PButton("Delete them", w, delegate { DeleteSel(false); }); PButton("Delete them and close the gaps", w, delegate { DeleteSel(true); });
                PSub("All of them", w);
                Num("Opacity %", many.Average(o => o.Opacity) * 100, 0, 100, 0, v => many.ForEach(o => o.Opacity = v / 100), w);
                double moved = 0; Num("Move later by (s)", 0, -3600, 3600, 2, v => { double d = Math.Max(v - moved, -many.Min(o => o.Start)); many.ForEach(o => o.Start += d); moved += d; }, w);      // the box shows the whole move so far
                PNote("Move later by moves all of them at once; use a minus number to move them earlier.", w);
            }
            else if (c0 != null && z != null && c0.Zooms.Contains(z))
            {
                PHead("Zoom-n-Pan", w); PNote("Drag the frame on the canvas to choose what the zoom shows. Drag its arrow on the timeline to change when.", w);
                Num("Zoom %", z.Scale * 100, 100, 800, 0, v => z.Scale = v / 100, w); Num("Centre across %", z.Cx * 100, 0, 100, 0, v => z.Cx = v / 100, w); Num("Centre down %", z.Cy * 100, 0, 100, 0, v => z.Cy = v / 100, w);
                Choice("Easing", z.Ease ?? VEase.Default, VEase.Codes, VEase.Names, v => z.Ease = v, w);
                Num("Takes (seconds)", z.Len, 0.03, 10, 2, v => { double lo, hi; ZoomRoom(c0, z, out lo, out hi); z.Len = Math.Max(VTrans.Frame, Math.Min(v, hi - z.At)); }, w);
                Num("Starts at (s into the clip)", z.At, 0, c0.Length, 2, v => { double lo, hi; ZoomRoom(c0, z, out lo, out hi); z.At = Math.Max(lo, Math.Min(v, hi - z.Len)); }, w);
                PButton("Remove this zoom", w, delegate { Push("zoom"); c0.Zooms.Remove(z); timeline.SelectedZoom = null; canvas.SelectedZoom = null; Changed(); });
                PButton("Back to the clip's properties", w, delegate { timeline.SelectedZoom = null; canvas.SelectedZoom = null; BuildProps(); timeline.Invalidate(); canvas.Invalidate(); });
            }
            else if (c0 != null)
            {
                var c = c0; var m = c.HasMedia ? MediaStore.Get(c.File) : null;
                PHead(VKind.Name(c.Kind) + (m != null && !m.HasVideo ? " (sound)" : ""), w);
                PNote((c.HasMedia ? Path.GetFileName(c.File) + "\n" : "") + "On the timeline " + VTimeline.Clock(c.Start) + " to " + VTimeline.Clock(c.End), w);
                Num("Duration (s)", c.Length, 0.1, c.Kind == VKind.Media && m != null && m.Duration > 0 ? Math.Max(0.1, c.HoldStart + c.HoldEnd + (m.Duration - c.In) / c.Speed) : 3600, 2, v => c.Length = v, w);
                if (c.Kind == VKind.Media) { Num("Hold first frame (s)", c.HoldStart, 0, 600, 2, v => { c.Length += v - c.HoldStart; c.HoldStart = v; }, w); Num("Hold last frame (s)", c.HoldEnd, 0, 600, 2, v => { c.Length += v - c.HoldEnd; c.HoldEnd = v; }, w); PNote("Alt+drag either end of the clip on the timeline to hold its first or last frame.", w); }
                if (VKind.IsAnnotation(c.Kind) && c.Kind != VKind.Blur && c.Kind != VKind.Spotlight && c.Kind != VKind.Arrow && c.Kind != VKind.Rect && c.Kind != VKind.Ellipse && c.Kind != VKind.Highlight && c.Kind != VKind.Box)
                {
                    PSub("Text", w);
                    if (c.Kind == VKind.SlideCallout)
                    {
                        PButton("Type the text on the canvas", w, delegate { canvas.BeginEdit(c); });
                        PNote("Double-click the callout to type in it. Select words there to make a heading, bold, italic or underlined, or to change their font, size or colour.", w);
                        FontCombo("Font", c.FontName, v => c.FontName = v, w);
                        Num("Body text size", c.FontSize, 8, 400, 0, v => c.FontSize = v, w);
                    }
                    else {
                    var tb = new TextBox { Text = c.Text.Replace("\n", "\r\n"), Multiline = true, AcceptsReturn = true, Size = new Size(w, Dpi.S(64)), Font = Theme.Body(10f), Margin = Dpi.P(0, 0, 0, 6) };
                    tb.TextChanged += delegate { Push("text"); c.Text = tb.Text.Replace("\r\n", "\n"); MarkDirty(); canvas.Invalidate(); timeline.Invalidate(); };
                    propFlow.Controls.Add(tb);
                    Num("Text size", c.FontSize, 8, 400, 0, v => c.FontSize = v, w); Bool("Bold", c.Bold, v => c.Bold = v, w);
                    }
                    Colour("Text colour", c.TextColor, v => c.TextColor = v, w);
                    if (c.Kind != VKind.Text) Colour(c.Kind == VKind.SlideCallout ? "Background" : "Box colour", c.Fill, v => c.Fill = v, w);
                    if (c.Kind == VKind.SlideCallout)
                    {
                        PButton("Fit its length to the text", w, delegate { Push("fitlen"); c.Length = VRender.CalloutLength(project, c); Changed(); });
                        PSub("Size", w); PNote("0 fits the text. Or drag its left corners on the canvas.", w);
                        Num("Width (px)", c.CoW, 0, project.Width, 0, v => c.CoW = v, w); Num("Height (px)", c.CoH, 0, project.Height, 0, v => c.CoH = v, w);
                    }
                    if (c.Kind == VKind.Callout) Colour("Edge colour", c.Color, v => c.Color = v, w);
                }
                if (c.Kind == VKind.Arrow || c.Kind == VKind.Rect || c.Kind == VKind.Ellipse || c.Kind == VKind.Highlight || c.Kind == VKind.Box) { PSub("Look", w); Colour("Colour", c.Color, v => c.Color = v, w); if (c.Kind != VKind.Highlight) Num(c.Kind == VKind.Box ? "Line width" : "Thickness", c.Thickness, 1, 80, 0, v => c.Thickness = v, w);
                    if (c.Kind == VKind.Box) { var br = VRender.BoxOf(project, c); double auto = Math.Min(Math.Max(0, Math.Min(c.Thickness * 3.9, Math.Min(br.Width, br.Height) / 2 - c.Thickness)), Math.Min(br.Width, br.Height) / 2) / Math.Max(1.0, Math.Min(br.Width, br.Height) / 2); Num("Corner roundness (%)", (c.Roundness >= 0 ? c.Roundness : auto) * 100, 0, 100, 0, v => c.Roundness = v / 100, w); PNote("0 is square corners, 100 is the ends fully round.", w); } if (c.Kind == VKind.Rect) Colour("Fill", c.Fill, v => c.Fill = v, w, true); }
                if (c.Kind == VKind.Blur) { PSub("Blur", w); Num("Strength", c.Thickness, 2, 60, 0, v => c.Thickness = v, w); }
                PSub("Position", w);
                if (c.HasMedia) Num("Scale %", c.Scale * 100, 5, 800, 0, v => c.Scale = v / 100, w);
                if (c.Kind != VKind.SlideCallout) Num("Across (px)", c.X, -project.Width * 2, project.Width * 2, 0, v => c.X = v, w);
                Num("Down (px)", c.Y, -project.Height * 2, project.Height * 2, 0, v => c.Y = v, w);
                if (c.Kind == VKind.Arrow) { Num("End across (px)", c.X2, -project.Width * 2, project.Width * 2, 0, v => c.X2 = v, w); Num("End down (px)", c.Y2, -project.Height * 2, project.Height * 2, 0, v => c.Y2 = v, w); }
                else if (!c.HasMedia && c.Kind != VKind.SlideCallout) { Num("Width (px)", c.W, 10, project.Width * 3, 0, v => c.W = v, w); Num("Height (px)", c.H, 10, project.Height * 3, 0, v => c.H = v, w); }
                if (c.Kind != VKind.Blur && c.Kind != VKind.Spotlight && !VKind.Animates(c.Kind)) Num("Rotation (degrees)", c.Rotation, -360, 360, 0, v => c.Rotation = v, w);
                Num("Opacity %", c.Opacity * 100, 0, 100, 0, v => c.Opacity = v / 100, w);
                if (c.HasMedia) PButton("Fit to the canvas", w, delegate { Push("fit"); c.X = c.Y = c.Rotation = 0; c.Scale = 1; Changed(); });
                if (c.Kind == VKind.Box)
                {
                    PSub("Animation", w); PNote("Fades in, its dashes keep moving round it counter-clockwise, then it fades out at its end.", w);
                    Num("Fades in and out over (s)", c.DrawTime, 0, 10, 2, v => c.DrawTime = v, w); Num("Dashes move (laps a second)", c.Spin, 0, 5, 2, v => c.Spin = v, w); PNote("0 keeps the dashes still once it is drawn.", w);
                    PSub("Moves", w); PNote("A move carries the box, and its size, to somewhere else. Put the playhead where it should arrive, add a move, then drag the box (or its corners) on the canvas to where it should be.", w);
                    PButton("Add a move ending at the playhead", w, delegate { AddBoxMove(c); });
                    for (int mi = 0; mi < c.Moves.Count; mi++)
                    {
                        var mv = c.Moves[mi]; int idx = mi;
                        Num("Move " + (mi + 1) + " starts (s)", mv.At, 0, 3600, 2, v => mv.At = v, w); Num("Move " + (mi + 1) + " takes (s)", mv.Len, 0, 60, 2, v => mv.Len = v, w);
                        Choice("Move " + (mi + 1) + " easing", mv.Ease, VEase.Codes, VEase.Names, v => mv.Ease = v, w);
                        PButton("Delete move " + (mi + 1), w, delegate { Push("move"); c.Moves.RemoveAt(idx); Changed(); });
                    }
                }
                else if (c.Kind == VKind.SlideCallout)
                {
                    PSub("Animation", w); PNote("Slides in from the right edge, types its text, and slides back out at its end. Drag it up or down on the canvas.", w);
                    Num("Slides in over (s)", c.SlideTime, 0, 5, 2, v => c.SlideTime = v, w); Num("Typing (letters a second)", c.TypeSpeed, 0, 200, 0, v => c.TypeSpeed = v, w);
                    PNote("Typing 0 shows the whole text at once.", w);
                }
                else
                {
                    PSub(VKind.IsAnnotation(c.Kind) ? "Behavior (in and out)" : "Transitions", w);
                    Combo(VTrans.SpansIn(project, c) ? "In (across the cut)" : "In", c.TransIn, v => VTrans.SetKind(project, c, true, v), w); Num("In takes (s)", c.TransInLen, 0.03, 10, 2, v => VTrans.SetLen(project, c, true, v), w);
                    Combo(VTrans.SpansOut(project, c) ? "Out (across the cut)" : "Out", c.TransOut, v => VTrans.SetKind(project, c, false, v), w); Num("Out takes (s)", c.TransOutLen, 0.03, 10, 2, v => VTrans.SetLen(project, c, false, v), w);
                }
                if (c.Kind == VKind.Box || c.Kind == VKind.SlideCallout)
                {
                    string what = c.Kind == VKind.Box ? "boxes" : "slide-in callouts";
                    PSub("Default", w); PNote("Every new " + (c.Kind == VKind.Box ? "box" : "slide-in callout") + " will start with this one's look and timing" + (c.Kind == VKind.SlideCallout ? " (not its text)" : "") + ". Ones already in a video do not change.", w);
                    PButton("Set as the default for new " + what, w, delegate { VDefaults.Save(c, project); Say("Saved. New " + what + " will look like this one."); BuildProps(); });
                    if (VDefaults.Has(c.Kind)) PButton("Go back to the built-in look", w, delegate { VDefaults.Reset(c.Kind); Say("New " + what + " use the built-in look again."); BuildProps(); });
                }
                if (c.Kind == VKind.Media)
                {
                    PSub("Speed and sound", w);
                    Num("Speed (x)", c.Speed, 0.1, 8, 2, v => SetSpeed(c, v), w);
                    if (m != null && m.HasAudio) { Num("Volume %", c.Volume * 100, 0, 400, 0, v => c.Volume = v / 100, w); Num("Fade in (s)", c.FadeIn, 0, 30, 1, v => c.FadeIn = v, w); Num("Fade out (s)", c.FadeOut, 0, 30, 1, v => c.FadeOut = v, w); }
                    if (m != null && m.Cursor != null && m.OwnPointer)
                    {
                        PSub("Cursor", w);
                        Bool("Show the pointer", !c.PointerHidden, v => c.PointerHidden = !v, w);
                        Num("Pointer size %", c.PointerSize * 100, 25, 400, 0, v => c.PointerSize = v / 100, w);
                        Bool("Highlight", HighlightOn(m, c), v => SetHighlight(m, c, v), w);
                        Colour("Highlight colour", c.HighlightColor != 0 ? c.HighlightColor : m.Cursor.RecHighlightColor, v => c.HighlightColor = v, w);
                        Bool("Click animation", ClicksOn(m, c), v => SetClicks(m, c, v), w);
                        Colour("Click colour", c.ClickColor != 0 ? c.ClickColor : m.Cursor.RecClickColor, v => c.ClickColor = v, w);
                        Bool("Magnify around the cursor", c.CursorMagnify, v => c.CursorMagnify = v, w);
                    }
                    else if (m != null && m.Cursor != null) { PSub("Cursor effects", w); Bool("Highlight the cursor", c.CursorHighlight, v => c.CursorHighlight = v, w); Bool("Show clicks as rings", c.ClickRings, v => c.ClickRings = v, w); Bool("Magnify around the cursor", c.CursorMagnify, v => c.CursorMagnify = v, w); }
                    if (c.Zooms.Count > 0) { PSub("Zoom-n-Pan", w); PNote(c.Zooms.Count + (c.Zooms.Count == 1 ? " zoom" : " zooms") + ". Click an arrow on the clip to change it.", w); }
                }
                if (c.HasMedia)
                {
                    PSub("Visual effects", w);
                    Bool("Drop shadow", c.Shadow, v => c.Shadow = v, w); Num("Border (px)", c.Border, 0, 80, 0, v => c.Border = v, w); if (c.Border > 0) Colour("Border colour", c.BorderColor, v => c.BorderColor = v, w);
                    Num("Rounded corners (px)", c.Corners, 0, 400, 0, v => c.Corners = v, w);
                    Bool("Black and white", c.Gray, v => { c.Gray = v; if (v) c.Sepia = false; }, w); Bool("Sepia", c.Sepia, v => { c.Sepia = v; if (v) c.Gray = false; }, w);
                    Num("Brightness", c.Brightness, -100, 100, 0, v => c.Brightness = v, w); Num("Contrast", c.Contrast, -100, 100, 0, v => c.Contrast = v, w);
                }
            }
            else
            {
                PHead("Project", w);
                PNote(project.Width + " × " + project.Height + ", " + project.Fps + " frames a second.\nLength " + VTimeline.Clock(project.Duration) + ", " + project.AllClips.Count() + " clips on " + project.Tracks.Count + " tracks.", w);
                Colour("Canvas background", project.Background, v => project.Background = v, w);
                PButton("Project settings...", w, delegate { ProjectSettings(); });
                PSub("Getting started", w);
                PNote("• Drag media, annotations, transitions and effects from the panel on the left onto the timeline.\n• Click a clip to see its properties here.\n• Space plays. S splits at the playhead. Shift+drag on the ruler chooses a range; Delete takes it out of every track.\n• Export makes an MP4 of the whole timeline.", w);
            }
            propFlow.ResumeLayout(); propFlow.Visible = true;
            try { propFlow.VerticalScroll.Value = Math.Min(scroll, propFlow.VerticalScroll.Maximum); propFlow.PerformLayout(); } catch { }
        }
        void PHead(string text, int w) { propFlow.Controls.Add(new Label { Text = text, Font = Theme.Semi(11f), ForeColor = Theme.Ink, AutoSize = false, Size = new Size(w, Dpi.S(30)), TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false }); }
        void PSub(string text, int w) { propFlow.Controls.Add(new Label { Text = text, Font = Theme.Semi(9.5f), ForeColor = Theme.AccentDark, AutoSize = false, Size = new Size(w, Dpi.S(30)), TextAlign = ContentAlignment.BottomLeft, Margin = Dpi.P(0, 8, 0, 2), UseMnemonic = false }); }
        void PNote(string text, int w) { var l = new Label { Text = text, Font = Theme.Body(8.5f), ForeColor = Theme.Slate, AutoSize = false, UseMnemonic = false, Margin = Dpi.P(0, 0, 0, 6) }; int th = 0; foreach (var para in text.Split((char)10)) th += TextRenderer.MeasureText(para.Length == 0 ? " " : para, l.Font, new Size(w, 2000), TextFormatFlags.WordBreak).Height; l.Size = new Size(w, th + Dpi.S(4)); propFlow.Controls.Add(l); }
        void PButton(string text, int w, EventHandler click) { var b = new FlatButton(text, false) { Size = new Size(w, Dpi.S(34)), Font = Theme.Body(9f), Margin = Dpi.P(0, 4, 0, 4) }; b.Click += click; propFlow.Controls.Add(b); }
        Panel Row(string label, int w, Control input)
        {
            var p = new Panel { Size = new Size(w, Dpi.S(34)), Margin = Dpi.P(0, 0, 0, 2), BackColor = Theme.Sheet };
            p.Controls.Add(new Label { Text = label, AutoSize = false, Location = new Point(0, 0), Size = new Size(w - input.Width - Dpi.S(6), Dpi.S(34)), TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.InkSoft, Font = Theme.Body(9f), AutoEllipsis = true, UseMnemonic = false });
            input.Location = new Point(w - input.Width, (Dpi.S(34) - input.Height) / 2); p.Controls.Add(input); propFlow.Controls.Add(p); return p;
        }
        void Num(string label, double value, double min, double max, int decimals, Action<double> set, int w)
        {
            var n = new NumericUpDown { DecimalPlaces = decimals, Minimum = (decimal)min, Maximum = (decimal)Math.Max(min, max), Increment = decimals == 0 ? 1 : decimals == 1 ? 0.1m : 0.05m, Width = Dpi.S(96), Font = Theme.Body(9.5f), TextAlign = HorizontalAlignment.Right, AccessibleName = label };
            n.Value = (decimal)Math.Max(min, Math.Min(Math.Max(min, max), Math.Round(value, decimals)));
            n.ValueChanged += delegate { Push("num:" + label); set((double)n.Value); MarkDirty(); canvas.Invalidate(); timeline.Invalidate(); UpdateTime(); };
            Row(label, w, n);
        }
        void Bool(string label, bool value, Action<bool> set, int w)
        {
            var cb = new CheckBox { Text = label, Checked = value, AutoSize = false, Size = new Size(w, Dpi.S(30)), Font = Theme.Body(9.5f), ForeColor = Theme.Ink };
            cb.CheckedChanged += delegate { Push("bool:" + label); set(cb.Checked); MarkDirty(); canvas.Invalidate(); timeline.Invalidate(); };
            propFlow.Controls.Add(cb);
        }
        void Colour(string label, int argb, Action<int> set, int w, bool allowNone = false)
        {
            var chip = new ColorChip(Color.FromArgb(argb), allowNone, label);
            chip.PickRequested += delegate { Color c; if (ColorPickerDialog.Pick(this, chip.Value, label, out c)) { Push("colour:" + label); chip.Value = c; set(c.ToArgb()); MarkDirty(); canvas.Invalidate(); } };
            chip.ColorChanged += delegate { Push("colour:" + label); set(chip.Value.ToArgb()); MarkDirty(); canvas.Invalidate(); };
            Row(label, w, chip);
        }
        void FontCombo(string label, string value, Action<string> set, int w)
        {
            var cb = new ThemedCombo { Width = Dpi.S(150), Font = Theme.Body(9.5f), AccessibleName = label };
            cb.Items.AddRange(CalloutEditor.Fonts); cb.SelectedItem = CalloutEditor.Fonts.Contains(value) ? value : "Segoe UI";
            cb.SelectedIndexChanged += delegate { Push("font:" + label); set((string)cb.SelectedItem); MarkDirty(); canvas.Invalidate(); timeline.Invalidate(); };
            Row(label, w, cb);
        }
        static readonly string[] TransKeys = { "", "fade", "slide-left", "slide-right", "slide-up", "wipe", "zoom", "pop" };
        static readonly string[] TransNames = { "None", "Fade", "Slide from left", "Slide from right", "Slide up", "Wipe", "Zoom", "Pop" };
        internal static string[] TransKeysPublic { get { return TransKeys; } } internal static string[] TransNamesPublic { get { return TransNames; } }
        void Combo(string label, string value, Action<string> set, int w) { Choice(label, value, TransKeys, TransNames, set, w); }
        void Choice(string label, string value, string[] keys, string[] names, Action<string> set, int w)
        {
            var cb = new ThemedCombo { Width = Dpi.S(140), Font = Theme.Body(9.5f), AccessibleName = label };
            cb.Items.AddRange(names); cb.SelectedIndex = Math.Max(0, Array.IndexOf(keys, value ?? ""));
            cb.SelectedIndexChanged += delegate { Push("combo:" + label); set(keys[cb.SelectedIndex]); MarkDirty(); canvas.Invalidate(); timeline.Invalidate(); };
            Row(label, w, cb);
        }

        // ------------------------------------------------------------ playback
        void SetTime(double t, bool keepPlaying, bool dragging = false)
        {
            timeline.MoveTime(t); if (dragging) canvas.Interim(); else canvas.Invalidate(); UpdateTime();
        }
        void UpdateTime() { timeLabel.Text = VTimeline.Clock(timeline.Time) + " / " + VTimeline.Clock(project.Duration); if (zoomBox != null && !zoomBox.IsDisposed) zoomBox.Invalidate(); }
        void TogglePlay() { if (playing) StopPlay(); else StartPlay(); }
        bool uiTickWired;
        void StartPlay()
        {
            double d = project.Duration; if (d <= 0.05) { Say("Add something to the timeline first."); return; }
            if (timeline.Time >= d - 0.05) timeline.Time = 0;
            canvas.EndEdit(true);
            playFrom = timeline.Time; mixedFrames = 0; playing = true; playBtn.Icon = Ic.Pause; playBtn.Invalidate(); playBtn.AccessibleName = "Pause";
            // what plays is the project as it is now (an edit stops playing), so the drawing threads and the sound read a copy that nothing changes
            var snap = VProject.FromJson(project.ToJson()); double from = playFrom; int rw, rh; canvas.RenderSize(out rw, out rh);
            var started = Stopwatch.StartNew(); WavePlayer wp = null;
            // seconds since the first picture: the sound's own position (what is being heard), or the clock when there is no sound device
            play = new Playback(snap, from, rw, rh, delegate { var w = wp; double s = started.Elapsed.TotalSeconds; if (w == null) return s; double e = w.Position; return e <= 0 && s > 0.3 ? s : e; });
            play.Presented += OnPresented; play.Ended += OnPlayEnded;
            play.Start(); play.WaitReady(800);      // the first pictures are drawn before the sound starts
            WaitForSound(snap, 2000);      // a video just opened may still be having its sound read: wait a moment rather than play the start silent
            wp = SoundDevice();
            if (wp != null) wp.Restart(delegate(float[] buf, int n)
            {
                lock (this) { VRender.Mix(snap, from + mixedFrames / (double)AudioDecoder.Rate, buf, n); mixedFrames += n; }
                return n;
            });
            audio = wp; started.Restart(); play.StartPresenting();
            if (!uiTickWired) { uiTickWired = true; uiTick.Tick += delegate { UiShow(); }; } uiTick.Start();
        }
        // a new picture is on screen (called on the presenter thread): the playhead, the time and the canvas follow on the window's own thread, once for however many arrived
#if DEVCHECKS
        public readonly List<double> PresentStamps = new List<double>(), UiStamps = new List<double>(); static double Now() { return Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency; }
#endif
        void OnPresented(double t)
        {
#if DEVCHECKS
            lock (PresentStamps) PresentStamps.Add(Now());
#endif
            uiT = t;
            uiPending = 1;      // shown by uiTick: a timer's message waits behind clicks and keys, where a posted one (BeginInvoke) goes before them and Pause could never be clicked
        }
        readonly Timer uiTick = new Timer { Interval = 15 };
        void UiShow()
        {
            if (System.Threading.Interlocked.Exchange(ref uiPending, 0) == 0 || !playing || play == null) return;
#if DEVCHECKS
            UiStamps.Add(Now());
#endif
#if DEVCHECKS
            long q0 = Stopwatch.GetTimestamp(); canvas.Live = play; timeline.MoveTime(uiT); long q1 = Stopwatch.GetTimestamp(); UpdateTime(); long q2 = Stopwatch.GetTimestamp(); canvas.PresentLive(); long q3 = Stopwatch.GetTimestamp();
            double f1 = 1000.0 / Stopwatch.Frequency; lock (VRender.Cost) { Add("UI.moveTime", (q1 - q0) * f1); Add("UI.label", (q2 - q1) * f1); Add("UI.canvasPaint", (q3 - q2) * f1); }
#else
            canvas.Live = play; timeline.MoveTime(uiT); UpdateTime(); canvas.PresentLive();
#endif
        }
#if DEVCHECKS
        static void Add(string k, double ms) { double o; VRender.Cost.TryGetValue(k, out o); VRender.Cost[k] = o + ms; }
#endif
        void OnPlayEnded() { try { BeginInvoke((Action)delegate { if (!playing) return; StopPlay(); SetTime(project.Duration, false); }); } catch (Exception) { } }
        void StopPlay()
        {
            if (!playing) return; playing = false; canvas.Live = null; uiTick.Stop();
            var pb = play; play = null; if (pb != null) { pb.Presented -= OnPresented; pb.Ended -= OnPlayEnded; pb.Dispose(); }      // the pictures first: its threads read the sound's position
            if (audio != null) { audio.Restart(null); audio = null; soundIdle.Stop(); soundIdle.Start(); }      // silent at once; the device stays open a while for the next Play
            playBtn.Icon = Ic.Play; playBtn.AccessibleName = "Play"; playBtn.Invalidate(); canvas.Invalidate();
        }
        // The sound device is opened once and kept open (playing silence) while the editor is being used: opening one can take a moment, and a Bluetooth or USB
        // headset can take a second or more to wake, which is the start of the sound being lost. It is closed after a minute without playing.
        WavePlayer soundDev; readonly Timer soundIdle = new Timer { Interval = 60000 };
        WavePlayer SoundDevice()
        {
            soundIdle.Stop();
            if (soundDev == null) { var d = new WavePlayer(null); if (d.Start()) soundDev = d; }
            return soundDev;
        }
        void CloseSound() { soundIdle.Stop(); if (soundDev != null) { soundDev.Dispose(); soundDev = null; } }
        static void WaitForSound(VProject p, int ms)
        {
            var waiting = p.AllClips.Where(c => c.Kind == VKind.Media).Select(c => MediaStore.Get(c.File)).Where(m => m != null && m.HasAudio).Distinct().ToList();
            var sw = Stopwatch.StartNew(); while (waiting.Any(m => !m.SoundDone) && sw.ElapsedMilliseconds < ms) System.Threading.Thread.Sleep(10);
        }
        void StepFrame(int dir) { if (playing) StopPlay(); SetTime(Math.Max(0, Math.Round(timeline.Time * project.Fps + dir) / project.Fps), false); }
        void JumpClip(int dir)
        {
            if (playing) StopPlay();
            var edges = project.AllClips.SelectMany(c => new[] { c.Start, c.End }).Concat(new[] { 0.0 }).Distinct().OrderBy(x => x).ToList(); double t = timeline.Time;
            double target = dir < 0 ? edges.Where(x => x < t - 0.01).DefaultIfEmpty(0).Max() : edges.Where(x => x > t + 0.01).DefaultIfEmpty(project.Duration).Min();
            SetTime(target, false);
        }

        // ------------------------------------------------------------ export
        void Export()
        {
            if (playing) StopPlay();
            if (project.Duration <= 0.05) { MessageBox.Show(this, "The timeline is empty: drag a video onto it first.", "XL-Capture Video Editor"); return; }
            string name = project.Path != null ? Path.GetFileNameWithoutExtension(project.Path) : (project.Media.Count > 0 ? Path.GetFileNameWithoutExtension(project.Media[0]) + " edited" : "Video");
            string path;
            using (var d = new SaveFileDialog { Filter = "MP4 video|*.mp4", InitialDirectory = Settings.Folder, FileName = name + ".mp4", OverwritePrompt = true })
            { if (d.ShowDialog(this) != DialogResult.OK) return; path = d.FileName; }
            if (project.Media.Any(f => string.Equals(f, path, StringComparison.OrdinalIgnoreCase))) { MessageBox.Show(this, "That file is used in this project. Choose another name.", "XL-Capture Video Editor"); return; }
            var snap = VProject.FromJson(project.ToJson()); bool ok = false; string err = null; double prog = 0; volatile_cancel = false;
            using (var f = new ExportForm(() => prog, () => volatile_cancel = true))
            {
                var th = new Thread(delegate()
                {
                    try { ok = VExport.Run(snap, path, p => prog = p, () => volatile_cancel); }
                    catch (Exception ex) { err = ex.Message; }
                    finally { try { f.BeginInvoke((Action)delegate { f.Close(); }); } catch { } }
                }) { IsBackground = true };
                f.Shown += delegate { th.Start(); };
                f.ShowDialog(this); th.Join();
            }
            if (err != null) { MessageBox.Show(this, "The video could not be exported: " + err, "XL-Capture Video Editor"); return; }
            if (!ok) { Say("Export cancelled."); return; }
            if (Hub.Instance != null) Hub.Instance.RefreshRecent();
            Say("Exported " + Path.GetFileName(path) + ".");
            var r = MessageBox.Show(this, "The video is ready:\n" + path + "\n\nShow it in its folder?", "XL-Capture Video Editor", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (r == DialogResult.Yes) try { Process.Start("explorer.exe", "/select,\"" + path + "\""); } catch { }
        }
        volatile bool volatile_cancel;
        void ExportFrame()
        {
            using (var d = new SaveFileDialog { Filter = "PNG picture|*.png", InitialDirectory = Settings.Folder, FileName = "Frame " + VTimeline.Clock(timeline.Time).Replace(":", ".") + ".png" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                using (var b = new Bitmap(project.Width, project.Height))
                {
                    // the full-size picture, read from the files
                    var readers = new List<VideoReader>();
                    try
                    {
                        Func<VClip, double, Bitmap> get = delegate(VClip c, double src)
                        {
                            var m = MediaStore.Get(c.File); if (m == null) return null; if (m.IsImage) return m.Picture;
                            var r = new VideoReader(m.Pic ?? c.File); readers.Add(r); r.Seek(Math.Max(0, src - 0.5)); Bitmap best = null, x;
                            while ((x = r.Next()) != null) { if (r.Time <= src + 0.001 || best == null) { if (best != null) best.Dispose(); best = x; if (r.Time >= src - 0.001) break; } else { x.Dispose(); break; } }
                            return best;
                        };
                        VRender.Render(b, project, timeline.Time, get, false);
                    }
                    finally { foreach (var r in readers) r.Dispose(); }
                    b.Save(d.FileName, System.Drawing.Imaging.ImageFormat.Png);
                }
                Say("Saved " + Path.GetFileName(d.FileName) + "."); if (Hub.Instance != null) Hub.Instance.RefreshRecent();
            }
        }

        void Shortcuts()
        {
            MessageBox.Show(this, "Space  play or pause\n,  .  one frame back or forward\nCtrl+Alt+,  Ctrl+Alt+.  previous or next clip edge\nHome / End  start or end\n\nS  split at the playhead\nDelete  delete (the range, when there is one)\nCtrl+Delete  ripple delete\nCtrl+X / C / V  cut, copy, paste\nCtrl+D  duplicate\nCtrl+Z / Y  undo, redo\n\nShift+drag on the ruler  choose a range\nAlt while dragging  no snapping\nCtrl+wheel  zoom the timeline\nCtrl+Shift+= / -  zoom the timeline\nCtrl+Shift+7  fit the timeline\n\nCtrl+I  import media\nCtrl+S  save the project\nCtrl+E  export MP4", "Keyboard shortcuts");
        }

#if DEVCHECKS      // what the dev check drives
        internal VProject ProjectForTest { get { return project; } }
        internal VClip NewAnnotationForTest(string kind, double t) { return NewAnnotation(kind, t); }
        internal void SeekForTest(double t) { SetTime(t, false); }
        internal void SelectForTest(VClip c, VZoom z) { canvas.EndEdit(true); Select(c); timeline.SelectedZoom = z; canvas.SelectedZoom = z; BuildProps(); timeline.Invalidate(); canvas.Invalidate(); }
        internal void ToolForTest(string k) { SetTool(k); }
        internal void SplitForTest() { Split(); }
        internal Control ImportButtonForTest { get { return toolFlow.Controls.OfType<FlatButton>().FirstOrDefault(); } }
        internal VTimeline TimelineForTest { get { return timeline; } } internal void JoinForTest() { Join(); } internal void DeleteForTest(bool ripple) { DeleteSel(ripple); }
        // the kept-open sound device: after Restart its position starts again from 0 at once, and moves on (no waiting for what was queued before)
        internal string SoundRestartProbe()
        {
            var d = SoundDevice(); if (d == null) return "SOUND no sound device";
            System.Threading.Thread.Sleep(400); d.Restart(delegate(float[] b, int n) { return n; }); double p0 = d.Position; System.Threading.Thread.Sleep(300); double p1 = d.Position; d.Restart(null);
            return string.Format("SOUND position just after Restart {0:0.000} s, 0.3 s later {1:0.000} s", p0, p1);
        }
        internal void UndoForTest() { Undo(); }
        internal void CleanForTest() { dirty = false; }
        internal void RestoreForTest() { if (WindowState == FormWindowState.Minimized) { WindowState = FormWindowState.Normal; Application.DoEvents(); } }
        internal bool PlayingForTest { get { return playing; } } internal double TimeForTest { get { return timeline.Time; } } internal void TogglePlayForTest() { TogglePlay(); } internal void EditForTest() { Push("test"); }
        internal string StateForTest(string tag) { return "STATE " + tag + ": " + WindowState + " " + Size.Width + "x" + Size.Height + " visible=" + Visible + " canvas " + canvas.Width + "x" + canvas.Height + " playing=" + playing; }
        // how finely the sound device's position advances: sampled every millisecond for a second while silence plays
        internal string AudioClockProbe()
        {
            var wp = new WavePlayer(delegate(float[] buf, int n) { return n; }); if (!wp.Start()) return "CLOCK no sound device";
            var sw = Stopwatch.StartNew(); var seen = new List<double[]>(); double last = -1;
            while (sw.ElapsedMilliseconds < 1200) { double pos = wp.Position; if (pos != last) { seen.Add(new double[] { sw.Elapsed.TotalMilliseconds, pos }); last = pos; } System.Threading.Thread.Sleep(1); }
            wp.Dispose();
            var steps = new List<double>(); for (int i = 1; i < seen.Count; i++) steps.Add((seen[i][1] - seen[i - 1][1]) * 1000);
            steps.Sort(); if (steps.Count == 0) return "CLOCK never moved";
            return string.Format("CLOCK {0} different positions in 1.2 s; step between them: median {1:0.0} ms, largest {2:0.0} ms; position at 1.2 s = {3:0.000} s", seen.Count, steps[steps.Count / 2], steps[steps.Count - 1], seen[seen.Count - 1][1]);
        }
        // play for a while the way the Play button does, and say how steadily the pictures arrived
        internal string PlayTestForTest(double seconds, string tag)
        {
            if (WindowState == FormWindowState.Minimized) { WindowState = FormWindowState.Maximized; Application.DoEvents(); }
            canvas.PaintLog.Clear(); timeline.Time = 0; canvas.Invalidate(); Application.DoEvents(); canvas.PaintLog.Clear(); lock (VRender.Cost) VRender.Cost.Clear(); lock (PresentStamps) PresentStamps.Clear(); UiStamps.Clear();
            StartPlay(); var sw = Stopwatch.StartNew(); while (sw.Elapsed.TotalSeconds < seconds) { Application.DoEvents(); System.Threading.Thread.Sleep(1); }
            int dropped = play != null ? play.Dropped : -1; bool interrupted = WindowState == FormWindowState.Minimized; StopPlay(); Application.DoEvents();
            var log = canvas.PaintLog.ToList();
            if (interrupted) return tag + ": INTERRUPTED (the window was minimized while playing: something else on this PC minimized it)";
            if (log.Count < 3) return tag + ": only " + log.Count + " paints";
            var gaps = new List<double>(); for (int i = 1; i < log.Count; i++) gaps.Add(log[i][0] - log[i - 1][0]); gaps.Sort();
            double span = (log[log.Count - 1][0] - log[0][0]) / 1000.0, avgCost = log.Average(x => x[2]), maxCost = log.Max(x => x[2]);
            // how many different pictures of the video were shown (a 15 picture a second recording can show at most 15 a second)
            var vc = project.AllClips.FirstOrDefault(c => c.Kind == VKind.Media); int distinct = 0;
            if (vc != null) { var m = MediaStore.Get(vc.File); distinct = log.Select(x => m.FrameIndex(vc.SrcAt(x[1] - vc.Start))).Distinct().Count(); }
            double shownT = log[log.Count - 1][1] - log[0][1];
            Func<List<double>, string> spread = delegate(List<double> st) { if (st.Count < 3) return "n/a"; var gg = new List<double>(); for (int i = 1; i < st.Count; i++) gg.Add(st[i] - st[i - 1]); gg.Sort(); return string.Format("{0} events, gap median {1:0.0} 95% {2:0.0} worst {3:0.0} ms", st.Count, gg[gg.Count / 2], gg[(int)(gg.Count * 0.95)], gg[gg.Count - 1]); };
            List<double> ps; lock (PresentStamps) ps = PresentStamps.ToList(); var us = UiStamps.ToList();
            Console.WriteLine("PRESENTER " + spread(ps)); Console.WriteLine("WINDOW " + spread(us));
            { var slow = new List<string>(); for (int i = 1; i < us.Count; i++) if (us[i] - us[i - 1] > 55) slow.Add(((us[i - 1] - us[0]) / 1000).ToString("0.00") + "s:" + (us[i] - us[i - 1]).ToString("0") + "ms"); Console.WriteLine("SLOW window gaps (when:length): " + string.Join(" ", slow)); }
            lock (VRender.Cost) Console.WriteLine("UI per picture (ms): " + string.Join("  ", VRender.Cost.Where(kv => kv.Key.StartsWith("UI.") || kv.Key.StartsWith("PAINT.")).Select(kv => kv.Key + "=" + (kv.Value / Math.Max(1, us.Count)).ToString("0.0"))));
            return string.Format("{0}: {1} paints in {2:0.0}s = {3:0.0}/s, gap median {4:0.0} ms, 95% {5:0.0} ms, worst {6:0.0} ms, paint cost avg {7:0.0} ms worst {8:0.0} ms, video pictures shown {9} ({10:0.0}/s), clock advanced {11:0.00}s, pictures never shown {12}", tag, log.Count, span, log.Count / Math.Max(0.001, span), gaps[gaps.Count / 2], gaps[(int)(gaps.Count * 0.95)], gaps[gaps.Count - 1], avgCost, maxCost, distinct, distinct / Math.Max(0.001, span), shownT, dropped);
        }
        [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr o);
        [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
        [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
        [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, uint rop);
        [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr hdc, int mode);
        // how long it takes to put pictures of different sizes on the canvas with GDI (ms each, 20 times)
        internal string BlitProbe()
        {
            var sb = new System.Text.StringBuilder("BLIT canvas " + canvas.Width + "x" + canvas.Height + ": ");
            using (var g = canvas.CreateGraphics())
            {
                IntPtr hdc = g.GetHdc();
                try
                {
                    IntPtr mem = CreateCompatibleDC(hdc);
                    foreach (var sz in new[] { new Size(1280, 636), new Size(1920, 954), new Size(2408, 1194) })
                    {
                        using (var d = new Dib(sz.Width, sz.Height))
                        {
                            var old = SelectObject(mem, d.H);
                            var sw = Stopwatch.StartNew(); for (int i = 0; i < 20; i++) BitBlt(hdc, 0, 0, sz.Width, sz.Height, mem, 0, 0, 0x00CC0020); sb.Append(" bitblt " + sz.Width + "=" + (sw.Elapsed.TotalMilliseconds / 20).ToString("0.0"));
                            foreach (int mode in new[] { 3, 4 }) { SetStretchBltMode(hdc, mode); sw.Restart(); for (int i = 0; i < 20; i++) StretchBlt(hdc, 0, 0, 2408, 1194, mem, 0, 0, sz.Width, sz.Height, 0x00CC0020); sb.Append(" stretch" + mode + " " + sz.Width + "->2408=" + (sw.Elapsed.TotalMilliseconds / 20).ToString("0.0")); }
                            SelectObject(mem, old);
                        }
                    }
                    DeleteDC(mem);
                }
                finally { g.ReleaseHdc(hdc); }
            }
            return sb.ToString();
        }
        internal void CanvasToolForTest(string k) { SetCanvasTool(k); }
        internal VCanvas CanvasForTest { get { return canvas; } }
        // how long the canvas, the timeline and the properties take to draw (ms each), and one canvas drag step (a move plus its redraw)
        internal string TimingForTest()
        {
            VRender.Cost.Clear(); var sw = Stopwatch.StartNew(); for (int i = 0; i < 20; i++) canvas.Refresh(); double cv = sw.Elapsed.TotalMilliseconds / 20;
            string parts = string.Join(", ", VRender.Cost.Select(kv => kv.Key + " " + (kv.Value / 20).ToString("0.0")));
            sw.Restart(); for (int i = 0; i < 20; i++) timeline.Refresh(); double tl = sw.Elapsed.TotalMilliseconds / 20;
            sw.Restart(); for (int i = 0; i < 10; i++) BuildProps(); propFlow.Refresh(); double pr = sw.Elapsed.TotalMilliseconds / 10;
            var c = timeline.Selected; double step = 0;
            if (c != null) { sw.Restart(); for (int i = 0; i < 20; i++) { c.Y += 1; canvas.MoveForTest(); Application.DoEvents(); canvas.Refresh(); } step = sw.Elapsed.TotalMilliseconds / 20; c.Y -= 20; }
            // drags on the timeline, step by step as the mouse would send them; each step waits for what it caused to be drawn
            Func<Action, double> steps = delegate(Action stepOnce) { var w = Stopwatch.StartNew(); for (int i = 0; i < 30; i++) { stepOnce(); timeline.Update(); canvas.Update(); Application.DoEvents(); } return w.Elapsed.TotalMilliseconds / 30; };
            Func<string> costs = () => string.Join(" ", VRender.Cost.Where(kv => !kv.Key.StartsWith("SIZE")).Select(kv => kv.Key + "=" + (kv.Value / 30).ToString("0.0")));
            var a0 = timeline.RulerPoint(0.5); timeline.SimDown(a0); int k = 0; VRender.Cost.Clear();
            double scrub = steps(() => { k++; timeline.SimMove(new Point(a0.X + k * 9, a0.Y)); }); timeline.SimUp(new Point(a0.X + k * 9, a0.Y)); string scrubParts = costs(); VRender.Cost.Clear();
            double move = 0; var mc = project.AllClips.FirstOrDefault(x => x.Kind == VKind.Box) ?? project.AllClips.FirstOrDefault(x => x.Kind != VKind.Media);
            if (mc != null) { var keepStart = mc.Start; var keepTrack = project.TrackOf(mc); var b0 = timeline.ClipPoint(mc); timeline.SimDown(b0); k = 0; move = steps(() => { k++; timeline.SimMove(new Point(b0.X + (k % 2 == 0 ? k * 6 : k * 6 + 3), b0.Y)); }); timeline.SimUp(new Point(b0.X + k * 6, b0.Y)); var now = project.TrackOf(mc); if (now != null) now.Clips.Remove(mc); keepTrack.Clips.Add(mc); mc.Start = keepStart; project.Tracks.RemoveAll(tr => tr.Clips.Count == 0 && tr != keepTrack); Changed(); }
            return string.Format("canvas {0:0.0} ms ({4}), timeline {1:0.0} ms, properties {2:0.0} ms, drag step {3:0.0} ms, scrub step {5:0.0} ms [{9}], clip drag step {6:0.0} ms [{10}], window {7}x{8}", cv, tl, pr, step, parts, scrub, move, Width, Height, scrubParts, costs());
        }
#endif
#if DEVCHECKS
        internal void Dummy() { }
#endif

        // ------------------------------------------------------------ keys
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // typing a callout's text: its own keys (Ctrl+B, I, U, Esc), Ctrl+S, and everything else to the text box
            if (canvas.Editing) { if (canvas.EditorKey(keyData)) return true; if (keyData == (Keys.Control | Keys.S)) { canvas.EndEdit(true); SaveProject(false); return true; } return base.ProcessCmdKey(ref msg, keyData); }
            var ac = ActiveControl; while (ac is ContainerControl && ((ContainerControl)ac).ActiveControl != null) ac = ((ContainerControl)ac).ActiveControl;
            bool typing = ac is TextBoxBase || ac is NumericUpDown || ac is ComboBox || (ac != null && ac.Parent is NumericUpDown);
            switch (keyData)
            {
                case Keys.Control | Keys.S: SaveProject(false); return true;
                case Keys.Control | Keys.E: Export(); return true;
                case Keys.Control | Keys.I: ImportMedia(); return true;
                case Keys.Control | Keys.O: OpenProjectDialog(); return true;
                case Keys.Control | Keys.Shift | Keys.Oemplus: timeline.ZoomBy(1.3, timeline.Time); SyncZoomBar(); return true;
                case Keys.Control | Keys.Shift | Keys.OemMinus: timeline.ZoomBy(1 / 1.3, timeline.Time); SyncZoomBar(); return true;
                case Keys.Control | Keys.Shift | Keys.D7: timeline.ZoomToFit(); SyncZoomBar(); return true;
            }
            if (!typing)
            {
                switch (keyData)
                {
                    case Keys.Space: TogglePlay(); return true;
                    case Keys.S: Split(); return true;
                    case Keys.Delete: case Keys.Back: DeleteSel(false); return true;
                    case Keys.Control | Keys.Delete: case Keys.Control | Keys.Back: DeleteSel(true); return true;
                    case Keys.Control | Keys.Z: Undo(); return true;
                    case Keys.Control | Keys.Y: case Keys.Control | Keys.Shift | Keys.Z: Redo(); return true;
                    case Keys.Control | Keys.C: CopySel(false); return true;
                    case Keys.Control | Keys.X: CopySel(true); return true;
                    case Keys.Control | Keys.V: Paste(); return true;
                    case Keys.Control | Keys.D: CopySel(false); Paste(); return true;
                    case Keys.Control | Keys.J: Join(); return true;
                    case Keys.Control | Keys.A: { var all = project.AllClips.ToList(); if (all.Count == 0) return true; Select(all[all.Count - 1]); if (all.Count > 1) timeline.Multi.AddRange(all); canvas.Selected = timeline.Selected; timeline.Invalidate(); canvas.Invalidate(); BuildProps(); return true; }
                    case Keys.Oemcomma: case Keys.Left: StepFrame(-1); return true;
                    case Keys.OemPeriod: case Keys.Right: StepFrame(1); return true;
                    case Keys.Shift | Keys.Left: if (playing) StopPlay(); SetTime(timeline.Time - 1, false); return true;
                    case Keys.Shift | Keys.Right: if (playing) StopPlay(); SetTime(timeline.Time + 1, false); return true;
                    case Keys.Control | Keys.Alt | Keys.Oemcomma: JumpClip(-1); return true;
                    case Keys.Control | Keys.Alt | Keys.OemPeriod: JumpClip(1); return true;
                    case Keys.Home: case Keys.Control | Keys.Home: if (playing) StopPlay(); SetTime(0, false); return true;
                    case Keys.End: case Keys.Control | Keys.End: if (playing) StopPlay(); SetTime(project.Duration, false); return true;
                    case Keys.V: SetCanvasTool("select"); return true;
                    case Keys.B: SetCanvasTool(VKind.Box); return true;
                    case Keys.C: SetCanvasTool(VKind.SlideCallout); return true;
                    case Keys.Escape: SetCanvasTool("select"); timeline.SelA = timeline.SelB = -1; Select(null); BuildProps(); timeline.Invalidate(); canvas.Invalidate(); return true;
                }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // ------------------------------------------------------------ the tiles in the tool panel
        class MediaTile : Control
        {
            readonly string path; readonly VideoEditorForm owner; bool hover;
            public MediaTile(string path, int w, VideoEditorForm owner)
            {
                this.path = path; this.owner = owner; Size = new Size(w, Dpi.S(108)); Margin = Dpi.P(0, 0, 8, 8); Cursor = Theme.Hand; DoubleBuffered = true;
                AccessibleName = Path.GetFileName(path); new ToolTip().SetToolTip(this, path + "\nDrag onto the timeline, or double-click to add it at the playhead.");
            }
            protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); }
            Point down;
            protected override void OnMouseDown(MouseEventArgs e) { down = e.Location; }
            protected override void OnMouseMove(MouseEventArgs e) { if (e.Button == MouseButtons.Left && (Math.Abs(e.X - down.X) > 4 || Math.Abs(e.Y - down.Y) > 4)) DoDragDrop("media:" + path, DragDropEffects.Copy); }
            protected override void OnDoubleClick(EventArgs e) { owner.Apply("media:" + path, -1, owner.timeline.Time, null); }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics; g.Clear(Theme.White); g.SmoothingMode = SmoothingMode.AntiAlias;
                var m = MediaStore.Get(path); var pic = new Rectangle(0, 0, Width, Width * 9 / 16);
                using (var b = new SolidBrush(Theme.Charcoal)) g.FillRectangle(b, pic);
                Image img = null; Bitmap tmp = null;
                if (m != null && m.IsImage) img = m.Picture;
                else if (m != null) { var bytes = m.FrameBytes(Math.Min(m.Frames.Count - 1, 2)); if (bytes != null) using (var ms = new MemoryStream(bytes)) { tmp = new Bitmap(ms); img = tmp; } }
                if (img != null) { float k = Math.Min(pic.Width / (float)img.Width, pic.Height / (float)img.Height); int w = (int)(img.Width * k), h = (int)(img.Height * k); g.DrawImage(img, pic.X + (pic.Width - w) / 2, pic.Y + (pic.Height - h) / 2, w, h); }
                else g.DrawImage(Icons.Get(m != null && m.HasAudio && !m.HasVideo ? Ic.Speaker : Ic.Video, Dpi.S(28), Theme.Mist), pic.X + (pic.Width - Dpi.S(28)) / 2, pic.Y + (pic.Height - Dpi.S(28)) / 2);
                if (tmp != null) tmp.Dispose();
                if (m != null && !m.IsImage && m.Info != null) { string d = VTimeline.Clock(m.Duration, false); using (var f = Theme.BodyBold(7.5f)) { var sz = TextRenderer.MeasureText(d, f); var r = new Rectangle(pic.Right - sz.Width - Dpi.S(8), pic.Bottom - Dpi.S(20), sz.Width + Dpi.S(4), Dpi.S(16)); using (var b = new SolidBrush(Color.FromArgb(180, 0, 0, 0))) g.FillRectangle(b, r); TextRenderer.DrawText(g, d, f, r, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding); } }
                using (var f = Theme.Body(8.5f)) TextRenderer.DrawText(g, Path.GetFileNameWithoutExtension(path), f, new Rectangle(0, pic.Bottom + Dpi.S(4), Width, Height - pic.Bottom - Dpi.S(4)), m != null && m.Failed ? Theme.Mark : Theme.Ink, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak);
                using (var p = new Pen(hover ? Theme.Accent : Theme.Rule, hover ? 2 : 1)) g.DrawRectangle(p, 0, 0, Width - 1, pic.Bottom);
            }
        }
        class ItemTile : Control
        {
            readonly string payload, text; readonly Ic icon; bool hover; Point down;
            public ItemTile(string payload, string text, Ic icon) { this.payload = payload; this.text = text; this.icon = icon; Cursor = Theme.Hand; DoubleBuffered = true; AccessibleName = text; }
            protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); }
            protected override void OnMouseDown(MouseEventArgs e) { down = e.Location; }
            protected override void OnMouseMove(MouseEventArgs e) { if (e.Button == MouseButtons.Left && (Math.Abs(e.X - down.X) > 4 || Math.Abs(e.Y - down.Y) > 4)) DoDragDrop(payload, DragDropEffects.Copy); }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics; g.Clear(Theme.White); g.SmoothingMode = SmoothingMode.AntiAlias;
                var r = new Rectangle(0, 0, Width - 1, Height - 1);
                using (var path = Theme.RoundRect(r, Dpi.S(8))) { using (var b = new SolidBrush(hover ? Theme.AccentTint : Theme.Sheet)) g.FillPath(b, path); using (var p = new Pen(hover ? Theme.Accent : Theme.Rule)) g.DrawPath(p, path); }
                g.DrawImage(Icons.Get(icon, Dpi.S(26), hover ? Theme.AccentDark : Theme.InkSoft), (Width - Dpi.S(26)) / 2, Dpi.S(12));
                using (var f = Theme.Body(8.5f)) TextRenderer.DrawText(g, text, f, new Rectangle(Dpi.S(4), Dpi.S(42), Width - Dpi.S(8), Height - Dpi.S(44)), Theme.Ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            }
        }
        class RailButton : Control
        {
            readonly Ic icon; public bool Selected; bool hover;
            public RailButton(Ic icon, string text) { this.icon = icon; Text = text; Cursor = Theme.Hand; DoubleBuffered = true; AccessibleName = text; AccessibleRole = AccessibleRole.PageTab; }
            protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics; g.Clear(Theme.Sheet); g.SmoothingMode = SmoothingMode.AntiAlias;
                if (Selected || hover) using (var path = Theme.RoundRect(new Rectangle(1, 1, Width - 3, Height - 3), Dpi.S(10))) { using (var b = new SolidBrush(Selected ? Theme.White : Theme.Hover)) g.FillPath(b, path); if (Selected) using (var p = new Pen(Theme.Rule)) g.DrawPath(p, path); }
                g.DrawImage(Icons.Get(icon, Dpi.S(24), Selected ? Theme.Accent : Theme.InkSoft), (Width - Dpi.S(24)) / 2, Dpi.S(9));
                using (var f = Selected ? Theme.Semi(8f) : Theme.Body(8f)) TextRenderer.DrawText(g, Text, f, new Rectangle(0, Dpi.S(36), Width, Height - Dpi.S(36)), Selected ? Theme.Ink : Theme.InkSoft, TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            }
        }
        // a tool in the canvas bar: icon, name and its key; the chosen one is tinted with the accent, like a chosen tab
        internal class ToolChip : Control
        {
            readonly Ic icon; readonly string key; public bool Selected; bool hover;
            public ToolChip(string text, Ic icon, string key)
            {
                Text = text; this.icon = icon; this.key = key; Font = Theme.Body(9.5f); Cursor = Theme.Hand; DoubleBuffered = true; AccessibleName = text; AccessibleRole = AccessibleRole.RadioButton;
                Size = new Size(Dpi.S(12 + 18 + 8) + TextRenderer.MeasureText(text, Theme.Semi(9.5f)).Width + Dpi.S(8 + 22 + 10), Dpi.S(32));
            }
            protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics; g.Clear(Parent != null ? Parent.BackColor : Theme.Sheet); g.SmoothingMode = SmoothingMode.AntiAlias;
                var r = new Rectangle(0, 0, Width - 1, Height - 1);
                if (Selected || hover) using (var path = Theme.RoundRect(r, Dpi.S(8))) { using (var b = new SolidBrush(Selected ? Theme.AccentTint : Theme.Hover)) g.FillPath(b, path); if (Selected) using (var p = new Pen(Theme.AccentSoft)) g.DrawPath(p, path); }
                g.DrawImage(Icons.Get(icon, Dpi.S(18), Selected ? Theme.Accent : Theme.InkSoft), Dpi.S(12), (Height - Dpi.S(18)) / 2);
                using (var f = Selected ? Theme.Semi(9.5f) : Theme.Body(9.5f)) TextRenderer.DrawText(g, Text, f, new Rectangle(Dpi.S(38), 0, Width, Height), Selected ? Theme.Ink : Theme.InkSoft, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                // the key, as a small keycap
                var kr = new Rectangle(Width - Dpi.S(30), (Height - Dpi.S(20)) / 2, Dpi.S(20), Dpi.S(20));
                using (var path = Theme.RoundRect(kr, Dpi.S(4))) { using (var b = new SolidBrush(Theme.White)) g.FillPath(b, path); using (var p = new Pen(Theme.Line)) g.DrawPath(p, path); }
                using (var f = Theme.Body(8f)) TextRenderer.DrawText(g, key, f, kr, Theme.Slate, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
        }
        class ExportForm : DpiForm
        {
            readonly Timer t = new Timer { Interval = 200 }; readonly ProgressBar bar; readonly Label label; readonly Stopwatch sw = Stopwatch.StartNew();
            public ExportForm(Func<double> progress, Action cancel)
            {
                DesignPixels = true; Text = "Exporting"; Icon = AppIcon.Get(); BackColor = Theme.Sheet; ForeColor = Theme.Ink; Font = Theme.Body(9f); FormBorderStyle = FormBorderStyle.FixedDialog; ControlBox = false; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
                StartPosition = FormStartPosition.CenterParent; AutoScaleDimensions = new SizeF(96f, 96f); AutoScaleMode = AutoScaleMode.Dpi; ClientSize = new Size(520, 150);
                Controls.Add(new Label { Text = "Making the MP4...", Location = new Point(20, 18), Size = new Size(480, 26), Font = Theme.Semi(11f) });
                label = new Label { Text = "Starting", Location = new Point(20, 50), Size = new Size(480, 22), ForeColor = Theme.Slate, Font = Theme.Body(10f) }; Controls.Add(label);
                bar = new ProgressBar { Location = new Point(20, 80), Size = new Size(370, 18), Maximum = 1000 }; Controls.Add(bar);
                var c = new FlatButton("Cancel", false) { Location = new Point(400, 72), Size = new Size(100, 34) }; c.Click += delegate { cancel(); c.Enabled = false; label.Text = "Stopping..."; }; Controls.Add(c);
                t.Tick += delegate
                {
                    double p = progress(); bar.Value = Math.Max(0, Math.Min(1000, (int)(p * 1000)));
                    if (p > 0.02 && c.Enabled) { double left = sw.Elapsed.TotalSeconds * (1 - p) / p; label.Text = (p * 100).ToString("0") + "% done, about " + (left < 60 ? Math.Ceiling(left) + " s" : Math.Ceiling(left / 60) + " min") + " left"; }
                };
                Shown += delegate { t.Start(); }; FormClosed += delegate { t.Dispose(); };
            }
        }
    }

    // ------------------------------------------------------------------ the canvas: the project at the playhead, and handles to move what is selected
    class VCanvas : Control
    {
        public Func<VProject> Project; public Func<double> Time; public PreviewFrames Frames; public VClip Selected; public VZoom SelectedZoom; public float Zoom; public PointF Pan; public event Action ZoomChanged;      // Zoom 0: fit; Pan: how far the picture is moved from the middle when zoomed in
        public event Action<string> BeforeChange; public event Action Changed, DragEnded; public event Action<VClip> Picked, EditText;
        public string Tool = "select"; public event Action<string, RectangleF> Create; bool drawing; PointF drawA, drawB;
        // typing a slide-in callout's text in place
        CalloutEditor editor; public bool Editing { get { return editor != null; } } public event Action<VClip, List<VRun>> TextEdited;
        public void BeginEdit(VClip c)
        {
            EndEdit(true); var p = Project(); if (p == null || c == null || c.Kind != VKind.SlideCallout) return;
            Selected = c; var b = VRender.BoxOf(p, c); var a = ToScreen(b.Location); var z = ToScreen(new PointF(b.Right, b.Bottom));
            var rect = Rectangle.Round(RectangleF.FromLTRB(a.X, a.Y, z.X, z.Y));
            editor = new CalloutEditor(c, rect, K, (int)Math.Round(p.Width * 0.4 * K));
            editor.DoneClicked += delegate { BeginInvoke((Action)delegate { EndEdit(true); }); };
            Controls.Add(editor.Host); Controls.Add(editor.Bar); editor.PlaceBar(ClientSize);
            editor.Host.SizeChanged += delegate { if (editor != null) editor.PlaceBar(ClientSize); };
            editor.Begin(); Invalidate();
        }
        public void EndEdit(bool commit)
        {
            if (editor == null) return; var e = editor; editor = null;
            var runs = commit ? CoType.Enforce(e.ReadRuns()) : null;
            Controls.Remove(e.Bar); Controls.Remove(e.Host); e.Dispose();
            if (runs != null && TextEdited != null) TextEdited(e.Clip, runs);
            Invalidate(); Focus();
        }
        public bool EditorKey(Keys k) { return editor != null && editor.HandleKey(k); }
#if DEVCHECKS
        internal CalloutEditor EditorForTest { get { return editor; } }
#endif
        protected override void OnResize(EventArgs e) { EndEdit(true); base.OnResize(e); }
        protected override void OnDragOver(DragEventArgs e) { base.OnDragOver(e); var s = e.Data.GetData(DataFormats.StringFormat) as string; e.Effect = s != null && s.StartsWith("anno:") ? DragDropEffects.Copy : DragDropEffects.None; }
        protected override void OnDragDrop(DragEventArgs e)
        {
            base.OnDragDrop(e); var s = e.Data.GetData(DataFormats.StringFormat) as string; if (s == null || !s.StartsWith("anno:") || Create == null) return;
            Create(s.Substring(5), new RectangleF(ToProject(PointToClient(new Point(e.X, e.Y))), SizeF.Empty));
        }
        public Playback Live;      // while playing: the pictures come from here, already drawn
        bool DrawLiveTimed(Graphics g, RectangleF fr)
        {
#if DEVCHECKS
            long a = Stopwatch.GetTimestamp(); bool ok = Live.Draw(g, fr); double ms = (Stopwatch.GetTimestamp() - a) * 1000.0 / Stopwatch.Frequency; lock (VRender.Cost) { double o; VRender.Cost.TryGetValue("PAINT.blit", out o); VRender.Cost["PAINT.blit"] = o + ms; } return ok;
#else
            return Live.Draw(g, fr);
#endif
        }
        // show the playing picture now: only its own area is painted again, and at once (the margins round it never change while playing)
        public void PresentLive()
        {
            if (Live == null || !IsHandleCreated || Project() == null) return;
            // one GDI copy of the picture to the window (the paint cycle would copy it twice, through a buffer as big as the window)
            var fr = Frame(); if (!Live.Fits(fr)) { Invalidate(); Update(); return; }
#if DEVCHECKS
            var sw0 = Stopwatch.StartNew(); long st = Stopwatch.GetTimestamp();
#endif
            using (var g = CreateGraphics()) Live.Draw(g, fr);
#if DEVCHECKS
            PaintLog.Add(new double[] { st * 1000.0 / Stopwatch.Frequency, Time(), sw0.Elapsed.TotalMilliseconds });
#endif
        }
        // the size the project's pictures are drawn at for the canvas as it is now (the size they are shown at, up to 2560 across)
        public void RenderSize(out int rw, out int rh)
        {
            var p = Project(); var fr = Frame(); int bw = Math.Max(2, (int)Math.Round(fr.Width)), bh = Math.Max(2, (int)Math.Round(fr.Height)); rw = Math.Min(bw, Playback.MaxW); rh = Math.Max(2, bh * rw / bw);      // playing: no wider than the preview pictures are worth; the window stretches it (see Playback)
        }
        Bitmap buf; bool draft; readonly Timer settle = new Timer { Interval = 160 };
        // while something is being dragged the preview is drawn quickly, and once more properly a moment after it stops
        public void Interim() { draft = true; settle.Stop(); settle.Start(); Invalidate(); }
        public VCanvas() { settle.Tick += delegate { settle.Stop(); draft = false; Invalidate(); }; SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true); BackColor = Theme.Stage; TabStop = true; AllowDrop = true; }
        // where the project's frame sits on screen, and project pixels per screen pixel
        RectangleF Frame()
        {
            var p = Project(); float pad = Dpi.S(20); float k = Zoom > 0 ? Zoom : Math.Min((Width - pad * 2) / p.Width, (Height - pad * 2) / p.Height);
            k = Math.Max(0.02f, k); float w = p.Width * k, h = p.Height * k;
            var pn = Zoom > 0 ? new PointF(Math.Max(-Math.Max(0, (w - Width) / 2 + Dpi.S(40)), Math.Min(Math.Max(0, (w - Width) / 2 + Dpi.S(40)), Pan.X)), Math.Max(-Math.Max(0, (h - Height) / 2 + Dpi.S(40)), Math.Min(Math.Max(0, (h - Height) / 2 + Dpi.S(40)), Pan.Y))) : PointF.Empty;
            return new RectangleF((Width - w) / 2 + pn.X, (Height - h) / 2 + pn.Y, w, h);
        }
        float FitK() { var p = Project(); float pad = Dpi.S(20); return Math.Max(0.02f, Math.Min((Width - pad * 2) / p.Width, (Height - pad * 2) / p.Height)); }
        // zoom to `newK` (screen pixels per project pixel), keeping the point under `at` where it is; close to the fit size it goes back to Fit
        public void ZoomTo(Point at, float newK)
        {
            var p = Project(); if (p == null) return; newK = Math.Max(0.05f, Math.Min(8f, newK));
            var pp = ToProject(at); float fit = FitK();
            if (Math.Abs(newK - fit) < fit * 0.03f) { Zoom = 0; Pan = PointF.Empty; }
            else { Zoom = newK; Pan = new PointF(at.X - pp.X * newK - (Width - p.Width * newK) / 2, at.Y - pp.Y * newK - (Height - p.Height * newK) / 2); }
            Invalidate(); if (ZoomChanged != null) ZoomChanged();
        }
        public float CurrentK { get { return Project() == null ? 1 : K; } }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (Project() == null || editor != null) { base.OnMouseWheel(e); return; }
            if ((ModifierKeys & Keys.Control) != 0) { ZoomTo(e.Location, K * (float)Math.Pow(1.1, e.Delta / 120.0)); return; }
            if (Zoom > 0) { if ((ModifierKeys & Keys.Shift) != 0) Pan = new PointF(Pan.X + e.Delta, Pan.Y); else Pan = new PointF(Pan.X, Pan.Y + e.Delta); Invalidate(); return; }
            base.OnMouseWheel(e);
        }
        bool panning; Point panFrom; PointF panStart;
        float K { get { var f = Frame(); return f.Width / Project().Width; } }
        PointF ToScreen(PointF pp) { var f = Frame(); float k = f.Width / Project().Width; return new PointF(f.X + pp.X * k, f.Y + pp.Y * k); }
        PointF ToProject(Point sp) { var f = Frame(); float k = f.Width / Project().Width; return new PointF((sp.X - f.X) / k, (sp.Y - f.Y) / k); }

#if DEVCHECKS
        protected override void OnPaint(PaintEventArgs e) { try { PaintCore(e); } catch (Exception ex) { Console.WriteLine("PAINT EXCEPTION " + ex); throw; } }
        void PaintCore(PaintEventArgs e)
#else
        protected override void OnPaint(PaintEventArgs e)
#endif
        {
#if DEVCHECKS
            var swPaint = Stopwatch.StartNew(); long stamp0 = Stopwatch.GetTimestamp();
#endif
            var g = e.Graphics; var p = Project(); if (p == null) { g.Clear(BackColor); return; }
            var fr = Frame();
            // playing: the picture covers its area, so only the margins are cleared (and only when this paint reaches them)
            bool livePaint = Live != null && !(Selected != null && SelectedZoom != null);
            if (!livePaint || !RectangleF.Inflate(fr, 2, 2).Contains(e.ClipRectangle)) g.Clear(BackColor); int bw = Math.Max(2, (int)Math.Round(fr.Width)), bh = Math.Max(2, (int)Math.Round(fr.Height));
            // the preview is drawn at the size it is shown, so it goes to the screen without being scaled again (scaling is GDI+'s slowest step)
            int rw = Math.Min(bw, 2560), rh = Math.Max(2, bh * rw / bw);
            if (buf == null || buf.Width != rw || buf.Height != rh) { if (buf != null) buf.Dispose(); buf = new Bitmap(rw, rh, System.Drawing.Imaging.PixelFormat.Format32bppPArgb); }
            double t = Time();
            bool zoomEdit = Selected != null && SelectedZoom != null && Selected.Zooms.Contains(SelectedZoom);
            if (zoomEdit) DrawZoomEditor(g, p, fr);
            else if (Live != null && DrawLiveTimed(g, fr)) { }      // playing: the picture was drawn ahead of time on another thread
            else
            {
#if DEVCHECKS
                var swp = Stopwatch.StartNew();
#endif
                Frames.WantSharp = !draft && Live == null; Frames.Refresh = delegate { try { if (IsHandleCreated && !IsDisposed) BeginInvoke((MethodInvoker)delegate { Invalidate(); }); } catch { } };
                VRender.Render(buf, p, t, (c, src) => Frames.Get(c, src), true, draft);
#if DEVCHECKS
                double rq; VRender.Cost.TryGetValue("RENDER", out rq); VRender.Cost["RENDER"] = rq + swp.Elapsed.TotalMilliseconds; swp.Restart();
#endif
                if (rw == bw) { g.InterpolationMode = InterpolationMode.NearestNeighbor; g.DrawImageUnscaled(buf, (int)Math.Round(fr.X), (int)Math.Round(fr.Y)); } else { g.InterpolationMode = InterpolationMode.Bilinear; g.DrawImage(buf, fr); }
                // a video whose small copy is not ready yet
                bool waiting = p.AllClips.Any(c => c.Kind == VKind.Media && t >= c.Start && t < c.End && MediaStore.Get(c.File) != null && MediaStore.Get(c.File).HasVideo && MediaStore.Get(c.File).FrameIndex(c.SrcAt(t - c.Start)) < 0 && !MediaStore.Get(c.File).FramesDone);
                if (waiting) using (var f = Theme.Body(10f)) TextRenderer.DrawText(g, "Preparing the preview...", f, Rectangle.Round(fr), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                if (Selected != null && t >= Selected.Start && t < Selected.End) DrawHandles(g, p);
#if DEVCHECKS
                VRender.Cost.TryGetValue("SHOW", out rq); VRender.Cost["SHOW"] = rq + swp.Elapsed.TotalMilliseconds;
                VRender.Cost["SIZE " + Width + "x" + Height + " buf " + rw + "x" + rh] = 0;
#endif
            }
            using (var pen = new Pen(Color.FromArgb(90, 255, 255, 255))) g.DrawRectangle(pen, fr.X - 1, fr.Y - 1, fr.Width + 1, fr.Height + 1);
            if (drawing)
            {
                // the box being drawn, dotted like the box it will be
                var a = ToScreen(drawA); var b = ToScreen(drawB); var r = RectangleF.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var pen = new Pen(Color.FromArgb(0xE0, 0x1A, 0x3A), Math.Max(2f, (float)Math.Round(p.Width / 430.0) * K)) { DashCap = DashCap.Flat }) { pen.DashPattern = new[] { 4.05f, 2.75f }; g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height); }
            }
            Frames.AfterPaint();
#if DEVCHECKS
            PaintLog.Add(new double[] { stamp0 * 1000.0 / Stopwatch.Frequency, Time(), swPaint.Elapsed.TotalMilliseconds });
#endif
        }
#if DEVCHECKS
        public readonly List<double[]> PaintLog = new List<double[]>();      // when each paint started (ms), the timeline time it showed, and how long it took (ms)
#endif
        RectangleF SelBox() { var b = VRender.BoxAt(Project(), Selected, Time()); var a = ToScreen(b.Location); var z = ToScreen(new PointF(b.Right, b.Bottom)); return RectangleF.FromLTRB(a.X, a.Y, z.X, z.Y); }
        PointF[] ArrowEnds() { var p = Project(); return new[] { ToScreen(new PointF((float)(p.Width / 2.0 + Selected.X), (float)(p.Height / 2.0 + Selected.Y))), ToScreen(new PointF((float)(p.Width / 2.0 + Selected.X2), (float)(p.Height / 2.0 + Selected.Y2))) }; }
        void DrawHandles(Graphics g, VProject p)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (Selected.Kind == VKind.Arrow) { foreach (var q in ArrowEnds()) Knob(g, q); return; }
            var r = SelBox(); using (var pen = new Pen(Theme.Accent, 2) { DashStyle = DashStyle.Dash }) g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
            var cs = Corners(r); for (int i = 0; i < 4; i++) if (Selected.Kind != VKind.SlideCallout || i == 0 || i == 3) Knob(g, cs[i]);      // a slide-in callout sits on the right edge: it is sized from its left side
        }
        static PointF[] Corners(RectangleF r) { return new[] { new PointF(r.Left, r.Top), new PointF(r.Right, r.Top), new PointF(r.Right, r.Bottom), new PointF(r.Left, r.Bottom) }; }
        void Knob(Graphics g, PointF q) { float s = Dpi.S(6); using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, q.X - s, q.Y - s, s * 2, s * 2); using (var pen = new Pen(Theme.Accent, 2)) g.DrawEllipse(pen, q.X - s, q.Y - s, s * 2, s * 2); }

        // a zoom chosen: the clip's whole picture, with the part the zoom shows as a frame to drag (and resize from its corners)
        RectangleF zoomPic;
        void DrawZoomEditor(Graphics g, VProject p, RectangleF fr)
        {
            var c = Selected; var m = MediaStore.Get(c.File); double src = c.SrcAt(Math.Min(c.Length, SelectedZoom.End)); var bmp = Frames.Get(c, src);
            var sz = m != null ? m.Size : new Size(16, 9); float k = Math.Min(fr.Width / sz.Width, fr.Height / sz.Height); zoomPic = new RectangleF(fr.X + (fr.Width - sz.Width * k) / 2, fr.Y + (fr.Height - sz.Height * k) / 2, sz.Width * k, sz.Height * k);
            if (bmp != null) { g.InterpolationMode = InterpolationMode.HighQualityBilinear; g.DrawImage(bmp, zoomPic); }
            var zr = ZoomRect();
            using (var reg = new Region(zoomPic)) { reg.Exclude(zr); using (var b = new SolidBrush(Color.FromArgb(140, 0, 0, 0))) g.FillRegion(b, reg); }
            g.SmoothingMode = SmoothingMode.AntiAlias; using (var pen = new Pen(Theme.Mark, 3)) g.DrawRectangle(pen, zr.X, zr.Y, zr.Width, zr.Height);
            foreach (var q in Corners(zr)) Knob(g, q);
            using (var f = Theme.Semi(9.5f)) TextRenderer.DrawText(g, "Zoom " + (SelectedZoom.Scale * 100).ToString("0") + "%: drag the frame to choose what it shows", f, new Point((int)zoomPic.X + Dpi.S(8), (int)zoomPic.Y + Dpi.S(8)), Color.White);
        }
        RectangleF ZoomRect() { var z = SelectedZoom; float w = (float)(zoomPic.Width / z.Scale), h = (float)(zoomPic.Height / z.Scale); return new RectangleF((float)(zoomPic.X + z.Cx * zoomPic.Width - w / 2), (float)(zoomPic.Y + z.Cy * zoomPic.Height - h / 2), w, h); }

        enum Grab { None, Move, Corner, End1, End2, ZoomMove, ZoomCorner }
        Grab grab; Point downAt; VClip downClip; double ox, oy, ox2, oy2, ow, oh, os; int corner; bool started;
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (editor != null) { EndEdit(true); return; }      // a click away from the text being typed finishes it
            Focus(); var p = Project(); if (p != null && e.Button == MouseButtons.Middle && Zoom > 0) { panning = true; panFrom = e.Location; panStart = Pan; Cursor = Cursors.SizeAll; return; }
            if (p == null || e.Button != MouseButtons.Left) return; downAt = e.Location; started = false; grab = Grab.None;
            if (Tool != "select")
            {
                var at = ToProject(e.Location);
                if (Tool == VKind.SlideCallout) { if (Create != null) Create(Tool, new RectangleF(at, SizeF.Empty)); return; }
                drawing = true; drawA = drawB = at; return;
            }
            if (Selected != null && SelectedZoom != null && Selected.Zooms.Contains(SelectedZoom))
            {
                var zr = ZoomRect(); var cs = Corners(zr);
                for (int i = 0; i < 4; i++) if (Near(cs[i], e.Location)) { grab = Grab.ZoomCorner; corner = i; os = SelectedZoom.Scale; ox = SelectedZoom.Cx; oy = SelectedZoom.Cy; return; }
                if (zr.Contains(e.Location)) { grab = Grab.ZoomMove; ox = SelectedZoom.Cx; oy = SelectedZoom.Cy; }
                return;
            }
            double t = Time();
            if (Selected != null && t >= Selected.Start && t < Selected.End)
            {
                if (Selected.Kind == VKind.Arrow) { var en = ArrowEnds(); if (Near(en[0], e.Location)) { Begin(Grab.End1); return; } if (Near(en[1], e.Location)) { Begin(Grab.End2); return; } }
                else { var cs = Corners(SelBox()); for (int i = 0; i < 4; i++) if (Near(cs[i], e.Location) && (Selected.Kind != VKind.SlideCallout || i == 0 || i == 3)) { corner = i; Begin(Grab.Corner); return; } }
            }
            // what is under the pointer: the topmost clip showing now
            var pp = ToProject(e.Location); VClip hit = null;
            foreach (var tr in p.Tracks) if (!tr.Hidden) foreach (var c in tr.Clips) if (t >= c.Start && t < c.End && Hit(p, c, pp, t)) hit = c;
            if (hit == null) return;
            if (!ReferenceEquals(hit, Selected)) { Selected = hit; if (Picked != null) Picked(hit); Invalidate(); }
            var track = p.TrackOf(hit); if (track != null && track.Lock) return;
            Begin(Grab.Move);
        }
        RectangleF obox;
        void Begin(Grab g) { grab = g; downClip = Selected; ox = Selected.X; oy = Selected.Y; ox2 = Selected.X2; oy2 = Selected.Y2; ow = Selected.W; oh = Selected.H; os = Selected.Scale; obox = VRender.BoxAt(Project(), Selected, Time()); }
        bool Near(PointF q, Point e) { return Math.Abs(q.X - e.X) <= Dpi.S(9) && Math.Abs(q.Y - e.Y) <= Dpi.S(9); }
        static bool Hit(VProject p, VClip c, PointF pp, double t)
        {
            var b = VRender.BoxAt(p, c, t);
            if (c.Kind == VKind.Arrow) { b.Inflate((float)c.Thickness * 2 + 10, (float)c.Thickness * 2 + 10); }
            return b.Contains(pp);
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            var p = Project(); if (p == null) return;
            if (panning) { Pan = new PointF(panStart.X + e.X - panFrom.X, panStart.Y + e.Y - panFrom.Y); Invalidate(); return; }
            if (drawing) { drawB = ToProject(e.Location); Invalidate(); return; }
            if (grab == Grab.None) { Cursor = Tool == "select" ? Cursors.Default : Cursors.Cross; return; }
            if (!started && Math.Abs(e.X - downAt.X) < 3 && Math.Abs(e.Y - downAt.Y) < 3) return;
            if (!started) { started = true; if (BeforeChange != null) BeforeChange("canvas"); }
            float k = K; double dx = (e.X - downAt.X) / k, dy = (e.Y - downAt.Y) / k; var c = Selected;
            switch (grab)
            {
                case Grab.Move: if (c.Kind == VKind.SlideCallout) { c.Y = oy + dy; break; } if (c.Kind == VKind.Box) { VRender.SetBoxRect(p, c, Time(), new RectangleF((float)(obox.X + dx), (float)(obox.Y + dy), obox.Width, obox.Height)); break; } c.X = ox + dx; c.Y = oy + dy; if (c.Kind == VKind.Arrow) { c.X2 = ox2 + dx; c.Y2 = oy2 + dy; } if ((ModifierKeys & Keys.Alt) == 0) SnapCentre(p, c); break;
                case Grab.End1: c.X = ox + dx; c.Y = oy + dy; break;
                case Grab.End2: c.X2 = ox2 + dx; c.Y2 = oy2 + dy; break;
                case Grab.Corner:
                {
                    if (c.Kind == VKind.SlideCallout)
                    {
                        // the width from its left edge to the right edge of the video; the height from the corner held to the opposite one
                        var at = ToProject(e.Location); var L = VRender.CalloutLayout(p, c);
                        c.CoW = Math.Max(L.Px * 3, p.Width - at.X);
                        double top = corner == 0 ? at.Y : obox.Top, bottom = corner == 0 ? obox.Bottom : at.Y; if (bottom < top + 20) { if (corner == 0) top = bottom - 20; else bottom = top + 20; }
                        c.CoH = bottom - top; c.Y = (top + bottom) / 2 - p.Height / 2.0;
                        break;
                    }
                    if (c.Kind == VKind.Box)
                    {
                        // the opposite corner stays where it is
                        var at2 = ToProject(e.Location); float fx = corner == 0 || corner == 3 ? obox.Right : obox.Left, fy = corner == 0 || corner == 1 ? obox.Bottom : obox.Top;
                        float nx = Math.Abs(at2.X - fx) < 10 ? fx + (at2.X < fx ? -10 : 10) : at2.X, ny = Math.Abs(at2.Y - fy) < 10 ? fy + (at2.Y < fy ? -10 : 10) : at2.Y;
                        VRender.SetBoxRect(p, c, Time(), RectangleF.FromLTRB(Math.Min(fx, nx), Math.Min(fy, ny), Math.Max(fx, nx), Math.Max(fy, ny))); break;
                    }
                    double sx = corner == 1 || corner == 2 ? 1 : -1, sy = corner >= 2 ? 1 : -1;
                    if (c.HasMedia)
                    {
                        var b = VRender.BoxOf(p, c); double w0 = b.Width / c.Scale * os, grow = (sx * dx * 2) / Math.Max(1, w0); c.Scale = Math.Max(0.05, os * (1 + grow));
                    }
                    else
                    {
                        // the opposite corner stays where it is
                        double nw = Math.Max(10, ow * c.Scale + sx * dx), nh = Math.Max(10, oh * c.Scale + sy * dy);
                        c.W = nw / c.Scale; c.H = nh / c.Scale; c.X = ox + sx * (nw - ow * c.Scale) / 2; c.Y = oy + sy * (nh - oh * c.Scale) / 2;
                    }
                    break;
                }
                case Grab.ZoomMove: { var z = SelectedZoom; z.Cx = Math.Max(0, Math.Min(1, ox + (e.X - downAt.X) / zoomPic.Width)); z.Cy = Math.Max(0, Math.Min(1, oy + (e.Y - downAt.Y) / zoomPic.Height)); break; }
                case Grab.ZoomCorner:
                {
                    var z = SelectedZoom; float cxs = (float)(zoomPic.X + oy * 0 + z.Cx * zoomPic.Width), cys = (float)(zoomPic.Y + z.Cy * zoomPic.Height);
                    double halfW = Math.Max(Math.Abs(e.X - cxs), Math.Abs(e.Y - cys) * zoomPic.Width / zoomPic.Height); z.Scale = Math.Max(1, Math.Min(8, zoomPic.Width / (halfW * 2)));
                    break;
                }
            }
            Interim(); if (Changed != null) Changed();
        }
        // a clip dragged near the canvas centre lines up with it
        void SnapCentre(VProject p, VClip c) { double tol = Dpi.S(8) / K; if (Math.Abs(c.X) < tol && c.Kind != VKind.Arrow) c.X = 0; if (Math.Abs(c.Y) < tol && c.Kind != VKind.Arrow) c.Y = 0; }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (panning) { panning = false; Cursor = Cursors.Default; return; }
            if (drawing)
            {
                drawing = false; var r = RectangleF.FromLTRB(Math.Min(drawA.X, drawB.X), Math.Min(drawA.Y, drawB.Y), Math.Max(drawA.X, drawB.X), Math.Max(drawA.Y, drawB.Y));
                if (r.Width * K < 8 || r.Height * K < 8) r = new RectangleF(drawA, SizeF.Empty);      // a click: the usual size, centred there
                Invalidate(); if (Create != null) Create(Tool, r); return;
            }
            MouseUpSelect(e);
        }
        void MouseUpSelect(MouseEventArgs e) { bool was = started && grab != Grab.None; grab = Grab.None; started = false; if (was && DragEnded != null) DragEnded(); }
#if DEVCHECKS
        internal Point ScreenOf(PointF projectPoint) { return Point.Round(ToScreen(projectPoint)); }
        internal void SimDown(Point p) { OnMouseDown(new MouseEventArgs(MouseButtons.Left, 1, p.X, p.Y, 0)); }
        internal void SimMove(Point p) { OnMouseMove(new MouseEventArgs(MouseButtons.Left, 0, p.X, p.Y, 0)); }
        internal void SimUp(Point p) { OnMouseUp(new MouseEventArgs(MouseButtons.Left, 1, p.X, p.Y, 0)); }
        internal void MoveForTest() { Invalidate(); if (Changed != null) Changed(); }      // what one step of a drag does
#endif
        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            if (Selected != null && Selected.Kind == VKind.SlideCallout) { BeginEdit(Selected); return; }
            if (Selected != null && (Selected.Kind == VKind.Text || Selected.Kind == VKind.Callout || Selected.Kind == VKind.Keystroke) && EditText != null) EditText(Selected);
        }
        protected override void Dispose(bool disposing) { if (disposing) { settle.Dispose(); if (buf != null) { buf.Dispose(); buf = null; } } base.Dispose(disposing); }
    }

    // Camtasia's Zoom-n-Pan panel: a small copy of the video at the playhead, with a frame round what the zoom shows. Dragging the frame pans; dragging a corner
    // (or the mouse wheel) zooms in or out about its centre. The editor turns the change into the zoom ending at the playhead (or the one already there).
    class ZoomPanBox : Control
    {
        public Func<VClip> Clip; public Func<double> Time; public PreviewFrames Frames;
        public event Action Begin, Done; public event Action<double, double, double> Changing;
        enum G { None, Move, Corner } G grab; int corner; Point down; double os, ox, oy; bool started; double ls = 1, lcx = 0.5, lcy = 0.5; RectangleF pic; bool wheeling; readonly Timer wheelEnd = new Timer { Interval = 500 };
        public ZoomPanBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Theme.Sheet; AccessibleName = "Zoom-n-Pan: a copy of the video with the frame the zoom shows"; Cursor = Cursors.Default;
            wheelEnd.Tick += delegate { wheelEnd.Stop(); if (wheeling) { wheeling = false; if (Done != null) Done(); } };
        }
        bool State(out VClip c, out double local, out double s, out double cx, out double cy)
        {
            c = Clip == null ? null : Clip(); local = 0; s = 1; cx = cy = 0.5; if (c == null) return false;
            local = Math.Max(0, Math.Min(c.Length, Time() - c.Start));
            if (grab != G.None || wheeling) { s = ls; cx = lcx; cy = lcy; } else VRender.ZoomAt(c, local, out s, out cx, out cy);
            return true;
        }
        RectangleF FrameRect(double s, double cx, double cy) { float w = (float)(pic.Width / s), h = (float)(pic.Height / s); return new RectangleF((float)(pic.X + cx * pic.Width - w / 2), (float)(pic.Y + cy * pic.Height - h / 2), w, h); }
        PointF[] Corners(RectangleF r) { return new[] { new PointF(r.Left, r.Top), new PointF(r.Right, r.Top), new PointF(r.Right, r.Bottom), new PointF(r.Left, r.Bottom) }; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Theme.Sheet); g.SmoothingMode = SmoothingMode.AntiAlias;
            var area = new Rectangle(0, 0, Width - 1, Height - 1); using (var p = Theme.RoundRect(area, Dpi.S(8))) { using (var b = new SolidBrush(Theme.Ink)) g.FillPath(b, p); }
            VClip c; double local, s, cx, cy;
            if (!State(out c, out local, out s, out cx, out cy)) { TextRenderer.DrawText(g, "Put the playhead over a video\n(or select one) to zoom and pan it here.", Theme.Body(9f), area, Theme.Paper, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak); pic = RectangleF.Empty; return; }
            var m = MediaStore.Get(c.File); var sz = m != null ? m.Size : new Size(16, 9); int pad = Dpi.S(10);
            float k = Math.Min((Width - pad * 2f) / sz.Width, (Height - pad * 2f - Dpi.S(18)) / sz.Height); pic = new RectangleF((Width - sz.Width * k) / 2, pad, sz.Width * k, sz.Height * k);
            var bmp = Frames != null ? Frames.Get(c, c.SrcAt(local)) : null;
            if (bmp != null) { g.InterpolationMode = InterpolationMode.HighQualityBilinear; g.DrawImage(bmp, pic); } else using (var b = new SolidBrush(Theme.InkSoft)) g.FillRectangle(b, pic);
            var fr = FrameRect(s, cx, cy);
            using (var reg = new Region(pic)) { reg.Exclude(fr); using (var b = new SolidBrush(Color.FromArgb(150, 0, 0, 0))) g.FillRegion(b, reg); }
            using (var pen = new Pen(Color.White, Dpi.F(2f))) g.DrawRectangle(pen, fr.X, fr.Y, fr.Width, fr.Height);
            foreach (var q in Corners(fr)) { float hs = Dpi.S(5); using (var b = new SolidBrush(Color.White)) g.FillRectangle(b, q.X - hs, q.Y - hs, hs * 2, hs * 2); using (var pen = new Pen(Theme.Ink)) g.DrawRectangle(pen, q.X - hs, q.Y - hs, hs * 2, hs * 2); }
            TextRenderer.DrawText(g, "Zoom " + (s * 100).ToString("0") + "%   ·   at " + VTimeline.Clock(Time()), Theme.Semi(8.5f), new Rectangle(0, (int)pic.Bottom + Dpi.S(2), Width, Dpi.S(18)), Theme.Paper, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
        }
        void Start() { if (started) return; started = true; if (Begin != null) Begin(); }
        void Send(double s, double cx, double cy)
        {
            s = Math.Max(1, Math.Min(8, s)); double hx = 0.5 / s; cx = Math.Max(hx, Math.Min(1 - hx, cx)); cy = Math.Max(hx, Math.Min(1 - hx, cy));
            ls = s; lcx = cx; lcy = cy; if (Changing != null) Changing(s, cx, cy); Invalidate();
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus(); VClip c; double local, s, cx, cy; if (e.Button != MouseButtons.Left || !State(out c, out local, out s, out cx, out cy) || pic.IsEmpty) return;
            var fr = FrameRect(s, cx, cy); var cs = Corners(fr); down = e.Location; os = s; ox = cx; oy = cy; ls = s; lcx = cx; lcy = cy; started = false;
            for (int i = 0; i < 4; i++) if (Math.Abs(cs[i].X - e.X) <= Dpi.S(9) && Math.Abs(cs[i].Y - e.Y) <= Dpi.S(9)) { grab = G.Corner; corner = i; return; }
            if (fr.Contains(e.Location)) grab = G.Move;
            else if (pic.Contains(e.Location)) { grab = G.Move; ox = (e.X - pic.X) / pic.Width; oy = (e.Y - pic.Y) / pic.Height; down = e.Location; Start(); Send(os, ox, oy); }      // a click outside the frame centres it there
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (grab == G.None)
            {
                VClip c; double local, s, cx, cy; Cursor cur = Cursors.Default;
                if (State(out c, out local, out s, out cx, out cy) && !pic.IsEmpty) { var fr = FrameRect(s, cx, cy); var cs = Corners(fr); for (int i = 0; i < 4; i++) if (Math.Abs(cs[i].X - e.X) <= Dpi.S(9) && Math.Abs(cs[i].Y - e.Y) <= Dpi.S(9)) cur = i % 2 == 0 ? Cursors.SizeNWSE : Cursors.SizeNESW; if (cur == Cursors.Default && fr.Contains(e.Location)) cur = Cursors.SizeAll; else if (cur == Cursors.Default && pic.Contains(e.Location)) cur = Cursors.Hand; }
                Cursor = cur; return;
            }
            if (!started && Math.Abs(e.X - down.X) < 2 && Math.Abs(e.Y - down.Y) < 2) return;
            Start();
            if (grab == G.Move) Send(os, ox + (e.X - down.X) / pic.Width, oy + (e.Y - down.Y) / pic.Height);
            else
            {
                // a corner: the frame keeps its centre and its shape; how far the corner is from the centre sets the zoom
                double fcx = pic.X + ox * pic.Width, fcy = pic.Y + oy * pic.Height;
                double kx = Math.Abs(e.X - fcx) / (pic.Width / 2), ky = Math.Abs(e.Y - fcy) / (pic.Height / 2), kk = Math.Max(0.125, Math.Max(kx, ky));
                Send(1 / kk, ox, oy);
            }
        }
        protected override void OnMouseUp(MouseEventArgs e) { var was = grab; grab = G.None; if (was != G.None && started) { started = false; if (Done != null) Done(); } Invalidate(); }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            VClip c; double local, s, cx, cy; if (!State(out c, out local, out s, out cx, out cy)) return;
            if (!wheeling) { started = false; Start(); wheeling = true; }
            Send(s * Math.Pow(1.1, e.Delta / 120.0), cx, cy); wheelEnd.Stop(); wheelEnd.Start();
            var he = e as HandledMouseEventArgs; if (he != null) he.Handled = true;
        }
        protected override void Dispose(bool disposing) { if (disposing) wheelEnd.Dispose(); base.Dispose(disposing); }
    }
}
