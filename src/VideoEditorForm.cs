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
        VProject project = new VProject();
        readonly VTimeline timeline; readonly VCanvas canvas; readonly Panel rail, toolPanel, props, center, timelineBox; readonly FlowLayoutPanel toolFlow, propFlow;
        readonly Label timeLabel, title, status, canvasHint; readonly List<ToolChip> toolChips = new List<ToolChip>(); readonly RoundBtn playBtn; readonly ComboBox fitBox; readonly TrackBar zoomBar;
        readonly List<RailButton> railBtns = new List<RailButton>(); string tool = "media";
        readonly ToolTip tips = new ToolTip { ShowAlways = true };
        readonly List<string> undo = new List<string>(), redo = new List<string>(); bool dirty; DateTime lastPush; string lastPushKey;
        readonly PreviewFrames frames = new PreviewFrames(); readonly Timer tick = new Timer { Interval = 33 }; bool playing; WavePlayer audio; Stopwatch clock = new Stopwatch(); double playFrom; long mixedFrames;
        volatile bool mediaChanged; List<VClip> clipboard = new List<VClip>();

        // ------------------------------------------------------------ opening
        public static VideoEditorForm OpenVideo(string path)
        {
            VideoEditorForm f = null;
            Native.WithDpi(false, delegate { f = new VideoEditorForm(); f.Show(); });
            f.StartWith(path); f.Activate(); return f;
        }
        public static VideoEditorForm OpenProject(string path)
        {
            VideoEditorForm f = null;
            Native.WithDpi(false, delegate { f = new VideoEditorForm(); f.Show(); });
            try { f.LoadProject(VProject.Load(path)); } catch (Exception ex) { MessageBox.Show(f, "The project could not be opened: " + ex.Message, "XL-Capture Video Editor"); }
            f.Activate(); return f;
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
                tips.SetToolTip(chip, key == "select" ? "Select and move things on the video (V)" : key == VKind.Box ? "Drag on the video to draw a box that draws itself (B)" : "Click on the video to place a callout that slides in from the right (C)");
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
            fitBox.SelectedIndexChanged += delegate { var s = (string)fitBox.SelectedItem; canvas.Zoom = s == "Fit" ? 0 : int.Parse(s.TrimEnd('%')) / 100f; canvas.Invalidate(); };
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
            timeline.SelectionChanged += delegate { canvas.EndEdit(true); canvas.Selected = timeline.Selected; canvas.SelectedZoom = timeline.SelectedZoom; canvas.Invalidate(); BuildPropsSoon(); };      // the click shows at once; the properties follow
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
            tick.Tick += delegate { OnTick(); };
            MediaStore.Changed += OnMediaChanged;
            var poll = new Timer { Interval = 400 }; poll.Tick += delegate { if (mediaChanged) { mediaChanged = false; timeline.Invalidate(); canvas.Invalidate(); if (tool == "media") BuildTool(); UpdateTime(); } }; poll.Start();
            FormClosing += delegate(object s, FormClosingEventArgs e) { if (!ConfirmClose()) e.Cancel = true; };
            FormClosed += delegate { StopPlay(); MediaStore.Changed -= OnMediaChanged; poll.Dispose(); tick.Dispose(); frames.Dispose(); Open.Remove(this); };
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
            ms.Items.Add(dd("&Help", new ToolStripItem[] { mi("Keyboard shortcuts", null, delegate { Shortcuts(); }) }));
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
            StopPlay(); project = p; timeline.Project = p; timeline.Selected = null; timeline.SelectedZoom = null; canvas.Selected = null; canvas.SelectedZoom = null; timeline.SelA = timeline.SelB = -1;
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
            if (key == lastPushKey && (DateTime.Now - lastPush).TotalMilliseconds < 900 && key != "timeline" && key != "track") { lastPush = DateTime.Now; return; }
            undo.Add(project.ToJson()); if (undo.Count > 200) undo.RemoveAt(0); redo.Clear(); lastPush = DateTime.Now; lastPushKey = key;
        }
        void Restore(string json)
        {
            var p = VProject.FromJson(json); p.Path = project.Path; project = p; timeline.Project = p;
            timeline.Selected = null; timeline.SelectedZoom = null; canvas.Selected = null; canvas.SelectedZoom = null; frames.Trim(p);
            MarkDirty(); BuildProps(); timeline.Invalidate(); canvas.Invalidate(); UpdateTime();
        }
        void Undo() { if (undo.Count == 0) { Say("Nothing to undo."); return; } redo.Add(project.ToJson()); var s = undo[undo.Count - 1]; undo.RemoveAt(undo.Count - 1); lastPushKey = null; Restore(s); }
        void Redo() { if (redo.Count == 0) { Say("Nothing to redo."); return; } undo.Add(project.ToJson()); var s = redo[redo.Count - 1]; redo.RemoveAt(redo.Count - 1); lastPushKey = null; Restore(s); }
        void Changed()
        {
            foreach (var t in project.Tracks) t.Clips.Sort((a, b) => a.Start.CompareTo(b.Start));
            if (timeline.Selected != null && project.TrackOf(timeline.Selected) == null) { timeline.Selected = null; canvas.Selected = null; }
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
                case VKind.Box: c.W = 520 * u; c.H = 260 * u; c.Color = Color.FromArgb(0xFF, 0x3B, 0x30).ToArgb(); c.Thickness = Math.Max(3, Math.Round(project.Width / 320.0)); c.TransIn = c.TransOut = ""; c.Length = 3; break;
                case VKind.SlideCallout:
                    c.Runs = new List<VRun> { new VRun { Text = "Heading", Bold = true, Scale = CalloutEditor.HeadingScale }, new VRun { Text = "\nYour text here" } };
                    c.Text = "Heading\nYour text here"; c.FontName = "Segoe UI"; c.Bold = false; c.FontSize = 32 * 4 / 3.0 * project.Width / 1920; c.Fill = Color.FromArgb(0xE3, 0x19, 0x37).ToArgb(); c.TextColor = Color.White.ToArgb();
                    c.Y = -project.Height * 0.3; c.TransIn = c.TransOut = ""; c.Length = VRender.CalloutLength(project, c); break;
            }
            return c;
        }

        // ------------------------------------------------------------ the tool panels
        void SetTool(string key)
        {
            tool = key; foreach (var b in railBtns) { b.Selected = (string)b.Tag == key; b.Invalidate(); }
            BuildTool();
        }
        void BuildTool()
        {
            toolFlow.SuspendLayout();
            foreach (Control c in toolFlow.Controls.Cast<Control>().ToList()) c.Dispose();
            toolFlow.Controls.Clear();
            int w = toolPanel.Width - toolFlow.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth - Dpi.S(4);
            switch (tool)
            {
                case "media":
                {
                    Head("Media bin", w); Note("Drag onto the timeline, or double-click to add it at the playhead.", w);
                    var b = new FlatButton("Import media...", false) { Icon = Ic.Plus, Size = new Size(w, Dpi.S(36)) }; b.Click += delegate { ImportMedia(); }; toolFlow.Controls.Add(b); toolFlow.SetFlowBreak(b, true);
                    foreach (var f in project.Media) toolFlow.Controls.Add(new MediaTile(f, (w - Dpi.S(18)) / 2, this));
                    if (project.Media.Count > 0) toolFlow.SetFlowBreak(toolFlow.Controls[toolFlow.Controls.Count - 1], true);
                    var rec = Recent(); if (rec.Count > 0) { Head("Recent recordings", w); foreach (var f in rec) toolFlow.Controls.Add(new MediaTile(f, (w - Dpi.S(18)) / 2, this)); }
                    break;
                }
                case "annotations":
                    Head("Animated", w); Note("Click one, then draw on the video. Box draws itself round an area; Slide-in callout slides in from the right and types itself.", w);
                    Tile("anno:" + VKind.Box, "Box", Ic.SelectRect, w); Tile("anno:" + VKind.SlideCallout, "Slide-in callout", Ic.Callout, w);
                    Head("Annotations", w); Note("Drag onto the timeline or the canvas, or double-click to add at the playhead. Double-click text on the canvas to change it.", w);
                    foreach (var k in new[] { VKind.Callout, VKind.Text, VKind.Keystroke, VKind.Arrow, VKind.Rect, VKind.Ellipse, VKind.Highlight, VKind.Blur, VKind.Spotlight }) Tile("anno:" + k, VKind.Name(k), AnnoIcon(k), w);
                    break;
                case "transitions":
                    Head("Transitions", w); Note("Drag onto the start or the end of a clip. Double-click to put it on both ends of the selected clip.", w);
                    foreach (var t in new[] { new[] { "fade", "Fade" }, new[] { "slide-left", "Slide from left" }, new[] { "slide-right", "Slide from right" }, new[] { "slide-up", "Slide up" }, new[] { "wipe", "Wipe" }, new[] { "zoom", "Zoom" }, new[] { "pop", "Pop" } }) Tile("trans:" + t[0], t[1], Ic.Layers, w);
                    ActionButton("Remove the selected clip's transitions", w, delegate { var c = Sel(); if (c == null) return; Push("trans"); c.TransIn = c.TransOut = ""; Changed(); });
                    break;
                case "animations":
                    Head("Zoom-n-Pan", w); Note("Adds a zoom on the selected video at the playhead. Click its arrow on the timeline, then drag the frame on the canvas to choose what it shows.", w);
                    foreach (var z in new[] { 1.5, 2.0, 3.0 }) { var zz = z; Tile("zoom:" + zz.ToString(System.Globalization.CultureInfo.InvariantCulture), "Zoom to " + (zz * 100) + "%", Ic.ZoomIn, w); }
                    Tile("zoom:1", "Zoom back out", Ic.ZoomOut, w);
                    Head("Behaviors", w); Note("How the selected annotation comes in and goes out.", w);
                    foreach (var t in new[] { new[] { "fade", "Fade" }, new[] { "pop", "Pop up" }, new[] { "slide-left", "Slide in" }, new[] { "slide-up", "Fly up" }, new[] { "wipe", "Reveal" }, new[] { "zoom", "Scale" } }) Tile("beh:" + t[0], t[1], Ic.Wand, w);
                    break;
                case "cursor":
                {
                    Head("Cursor effects", w);
                    var c = Sel(); var m = c != null && c.Kind == VKind.Media ? MediaStore.Get(c.File) : null;
                    if (m == null) Note("Select a video on the timeline first.", w);
                    else if (m.Cursor == null) Note("This video has no cursor path. Recordings made with this version of XL-Capture keep one, so their cursor can be highlighted, magnified and its clicks shown.", w);
                    else
                    {
                        Note("For the selected video.", w);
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
                    Push("trans"); bool start = under == null || timeline.NearStart(under, Cursor.Position);
                    if (under == null) { target.TransIn = target.TransOut = arg; } else if (start) target.TransIn = arg; else target.TransOut = arg;
                    Select(target); Changed(); Say("Transition added. Change its length in the properties."); break;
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
                    Push("zoom"); var z = new VZoom { At = local, Len = 0.8, Scale = scale, Cx = cx, Cy = cy }; target.Zooms.Add(z); target.Zooms.Sort((a, b) => a.At.CompareTo(b.At));
                    Select(target); timeline.SelectedZoom = z; canvas.SelectedZoom = z; Changed(); Say("Zoom added. Drag the frame on the canvas to choose what it shows."); break;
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
        void Select(VClip c) { timeline.Selected = c; timeline.SelectedZoom = null; canvas.Selected = c; canvas.SelectedZoom = null; timeline.EnsureClipVisible(c); }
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
        void DeleteSel(bool ripple)
        {
            if (timeline.SelA >= 0 && timeline.SelB > timeline.SelA) { DeleteRange(timeline.SelA, timeline.SelB); return; }
            if (timeline.SelectedZoom != null && timeline.Selected != null) { Push("zoom"); timeline.Selected.Zooms.Remove(timeline.SelectedZoom); timeline.SelectedZoom = null; canvas.SelectedZoom = null; Changed(); return; }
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
            var c = timeline.Selected; if (c == null) { Say("Select a clip first."); return; }
            clipboard = new List<VClip> { c.Copy() };
            if (cut) { var tr = project.TrackOf(c); if (tr != null && !tr.Lock) { Push("cut"); tr.Clips.Remove(c); timeline.Selected = null; canvas.Selected = null; Changed(); } }
            else Say("Copied.");
        }
        void Paste()
        {
            if (clipboard.Count == 0) { Say("Copy a clip first."); return; }
            Push("paste"); var c = clipboard[0].Copy(); c.Start = timeline.Time;
            var tr = timeline.Selected != null ? project.TrackOf(timeline.Selected) : null; Place(c, tr == null ? -1 : project.Tracks.IndexOf(tr)); Select(c); Changed();
        }

        void ClipMenu(VClip c, Point at)
        {
            var m = new ContextMenuStrip { Renderer = new ThemeRenderer(), Font = Theme.Body(9.5f) };
            m.Items.Add("Split at the playhead", null, delegate { Split(); });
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
            if (c0 != null && z != null && c0.Zooms.Contains(z))
            {
                PHead("Zoom-n-Pan", w); PNote("Drag the frame on the canvas to choose what the zoom shows. Drag its arrow on the timeline to change when.", w);
                Num("Zoom %", z.Scale * 100, 100, 800, 0, v => z.Scale = v / 100, w); Num("Centre across %", z.Cx * 100, 0, 100, 0, v => z.Cx = v / 100, w); Num("Centre down %", z.Cy * 100, 0, 100, 0, v => z.Cy = v / 100, w);
                Num("Takes (seconds)", z.Len, 0, 10, 2, v => z.Len = v, w); Num("Starts at (s into the clip)", z.At, 0, c0.Length, 2, v => z.At = v, w);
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
                if (c.Kind == VKind.Arrow || c.Kind == VKind.Rect || c.Kind == VKind.Ellipse || c.Kind == VKind.Highlight || c.Kind == VKind.Box) { PSub("Look", w); Colour("Colour", c.Color, v => c.Color = v, w); if (c.Kind != VKind.Highlight) Num(c.Kind == VKind.Box ? "Line width" : "Thickness", c.Thickness, 1, 80, 0, v => c.Thickness = v, w); if (c.Kind == VKind.Rect) Colour("Fill", c.Fill, v => c.Fill = v, w, true); }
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
                    PSub("Animation", w); PNote("Draws itself clockwise from the top-left corner, then its dots keep moving round it until it ends.", w);
                    Num("Draws in over (s)", c.DrawTime, 0, 10, 2, v => c.DrawTime = v, w); Num("Dots move (dots a second)", c.Spin, 0, 30, 1, v => c.Spin = v, w); PNote("0 keeps the dots still once it is drawn.", w);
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
                    Combo("In", c.TransIn, v => c.TransIn = v, w); Num("In takes (s)", c.TransInLen, 0.1, 5, 2, v => c.TransInLen = v, w);
                    Combo("Out", c.TransOut, v => c.TransOut = v, w); Num("Out takes (s)", c.TransOutLen, 0.1, 5, 2, v => c.TransOutLen = v, w);
                }
                if (c.Kind == VKind.Media)
                {
                    PSub("Speed and sound", w);
                    Num("Speed (x)", c.Speed, 0.1, 8, 2, v => SetSpeed(c, v), w);
                    if (m != null && m.HasAudio) { Num("Volume %", c.Volume * 100, 0, 400, 0, v => c.Volume = v / 100, w); Num("Fade in (s)", c.FadeIn, 0, 30, 1, v => c.FadeIn = v, w); Num("Fade out (s)", c.FadeOut, 0, 30, 1, v => c.FadeOut = v, w); }
                    if (m != null && m.Cursor != null) { PSub("Cursor effects", w); Bool("Highlight the cursor", c.CursorHighlight, v => c.CursorHighlight = v, w); Bool("Show clicks as rings", c.ClickRings, v => c.ClickRings = v, w); Bool("Magnify around the cursor", c.CursorMagnify, v => c.CursorMagnify = v, w); }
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
                PButton("Project settings...", w, delegate { ProjectSettings(); });
                PSub("Getting started", w);
                PNote("• Drag media, annotations, transitions and effects from the panel on the left onto the timeline.\n• Click a clip to see its properties here.\n• Space plays. S splits at the playhead. Shift+drag on the ruler chooses a range; Delete takes it out of every track.\n• Export makes an MP4 of the whole timeline.", w);
            }
            propFlow.ResumeLayout(); propFlow.Visible = true;
            try { propFlow.VerticalScroll.Value = Math.Min(scroll, propFlow.VerticalScroll.Maximum); propFlow.PerformLayout(); } catch { }
        }
        void PHead(string text, int w) { propFlow.Controls.Add(new Label { Text = text, Font = Theme.Semi(11f), ForeColor = Theme.Ink, AutoSize = false, Size = new Size(w, Dpi.S(30)), TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false }); }
        void PSub(string text, int w) { propFlow.Controls.Add(new Label { Text = text, Font = Theme.Semi(9.5f), ForeColor = Theme.AccentDark, AutoSize = false, Size = new Size(w, Dpi.S(30)), TextAlign = ContentAlignment.BottomLeft, Margin = Dpi.P(0, 8, 0, 2), UseMnemonic = false }); }
        void PNote(string text, int w) { var l = new Label { Text = text, Font = Theme.Body(8.5f), ForeColor = Theme.Slate, AutoSize = false, UseMnemonic = false, Margin = Dpi.P(0, 0, 0, 6) }; l.Size = new Size(w, TextRenderer.MeasureText(text, l.Font, new Size(w, 2000), TextFormatFlags.WordBreak).Height + Dpi.S(4)); propFlow.Controls.Add(l); }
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
        void Combo(string label, string value, Action<string> set, int w)
        {
            var cb = new ThemedCombo { Width = Dpi.S(140), Font = Theme.Body(9.5f), AccessibleName = label };
            cb.Items.AddRange(TransNames); cb.SelectedIndex = Math.Max(0, Array.IndexOf(TransKeys, value ?? ""));
            cb.SelectedIndexChanged += delegate { Push("combo:" + label); set(TransKeys[cb.SelectedIndex]); MarkDirty(); canvas.Invalidate(); timeline.Invalidate(); };
            Row(label, w, cb);
        }

        // ------------------------------------------------------------ playback
        void SetTime(double t, bool keepPlaying, bool dragging = false)
        {
            timeline.MoveTime(t); if (dragging) canvas.Interim(); else canvas.Invalidate(); UpdateTime();
        }
        void UpdateTime() { timeLabel.Text = VTimeline.Clock(timeline.Time) + " / " + VTimeline.Clock(project.Duration); }
        void TogglePlay() { if (playing) StopPlay(); else StartPlay(); }
        void StartPlay()
        {
            double d = project.Duration; if (d <= 0.05) { Say("Add something to the timeline first."); return; }
            if (timeline.Time >= d - 0.05) timeline.Time = 0;
            canvas.EndEdit(true);
            playFrom = timeline.Time; mixedFrames = 0; playing = true; playBtn.Icon = Ic.Pause; playBtn.Invalidate(); playBtn.AccessibleName = "Pause";
            var snap = project; double from = playFrom;
            audio = new WavePlayer(delegate(float[] buf, int n)
            {
                lock (this) { VRender.Mix(snap, from + mixedFrames / (double)AudioDecoder.Rate, buf, n); mixedFrames += n; }
                return n;
            });
            if (!audio.Start()) { audio = null; }
            clock.Restart(); tick.Start();
        }
        void StopPlay()
        {
            if (!playing) return; playing = false; tick.Stop(); if (audio != null) { audio.Dispose(); audio = null; }
            playBtn.Icon = Ic.Play; playBtn.AccessibleName = "Play"; playBtn.Invalidate(); canvas.Invalidate();
        }
        void OnTick()
        {
            if (!playing) return;
            double el = audio != null ? audio.Position : clock.Elapsed.TotalSeconds; if (audio != null && el <= 0 && clock.Elapsed.TotalSeconds > 0.3) el = clock.Elapsed.TotalSeconds;
            double t = playFrom + el;
            if (t >= project.Duration) { StopPlay(); SetTime(project.Duration, false); return; }
            timeline.MoveTime(t); canvas.Invalidate(); UpdateTime();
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
                            var r = new VideoReader(c.File); readers.Add(r); r.Seek(Math.Max(0, src - 0.5)); Bitmap best = null, x;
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
        internal void SeekForTest(double t) { SetTime(t, false); }
        internal void SelectForTest(VClip c, VZoom z) { canvas.EndEdit(true); Select(c); timeline.SelectedZoom = z; canvas.SelectedZoom = z; BuildProps(); timeline.Invalidate(); canvas.Invalidate(); }
        internal void ToolForTest(string k) { SetTool(k); }
        internal void SplitForTest() { Split(); }
        internal void UndoForTest() { Undo(); }
        internal void CleanForTest() { dirty = false; }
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
        public Func<VProject> Project; public Func<double> Time; public PreviewFrames Frames; public VClip Selected; public VZoom SelectedZoom; public float Zoom;      // Zoom 0: fit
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
            var runs = commit ? e.ReadRuns() : null;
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
        Bitmap buf; bool draft; readonly Timer settle = new Timer { Interval = 160 };
        // while something is being dragged the preview is drawn quickly, and once more properly a moment after it stops
        public void Interim() { draft = true; settle.Stop(); settle.Start(); Invalidate(); }
        public VCanvas() { settle.Tick += delegate { settle.Stop(); draft = false; Invalidate(); }; SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true); BackColor = Theme.Stage; TabStop = true; AllowDrop = true; }
        // where the project's frame sits on screen, and project pixels per screen pixel
        RectangleF Frame()
        {
            var p = Project(); float pad = Dpi.S(20); float k = Zoom > 0 ? Zoom : Math.Min((Width - pad * 2) / p.Width, (Height - pad * 2) / p.Height);
            k = Math.Max(0.02f, k); float w = p.Width * k, h = p.Height * k; return new RectangleF((Width - w) / 2, (Height - h) / 2, w, h);
        }
        float K { get { var f = Frame(); return f.Width / Project().Width; } }
        PointF ToScreen(PointF pp) { var f = Frame(); float k = f.Width / Project().Width; return new PointF(f.X + pp.X * k, f.Y + pp.Y * k); }
        PointF ToProject(Point sp) { var f = Frame(); float k = f.Width / Project().Width; return new PointF((sp.X - f.X) / k, (sp.Y - f.Y) / k); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor); var p = Project(); if (p == null) return;
            var fr = Frame(); int bw = Math.Max(2, (int)Math.Round(fr.Width)), bh = Math.Max(2, (int)Math.Round(fr.Height));
            // the preview is drawn at the size it is shown, so it goes to the screen without being scaled again (scaling is GDI+'s slowest step)
            int rw = Math.Min(bw, 2560), rh = Math.Max(2, bh * rw / bw);
            if (buf == null || buf.Width != rw || buf.Height != rh) { if (buf != null) buf.Dispose(); buf = new Bitmap(rw, rh, System.Drawing.Imaging.PixelFormat.Format32bppPArgb); }
            double t = Time();
            bool zoomEdit = Selected != null && SelectedZoom != null && Selected.Zooms.Contains(SelectedZoom);
            if (zoomEdit) DrawZoomEditor(g, p, fr);
            else
            {
#if DEVCHECKS
                var swp = Stopwatch.StartNew();
#endif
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
                using (var pen = new Pen(Color.FromArgb(0xFF, 0x3B, 0x30), Math.Max(2f, (float)Math.Round(p.Width / 320.0) * K)) { DashCap = DashCap.Round, StartCap = LineCap.Round, EndCap = LineCap.Round }) { pen.DashPattern = new[] { 0.001f, 2.2f }; g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height); }
            }
            Frames.AfterPaint();
        }
        RectangleF SelBox() { var b = VRender.BoxOf(Project(), Selected); var a = ToScreen(b.Location); var z = ToScreen(new PointF(b.Right, b.Bottom)); return RectangleF.FromLTRB(a.X, a.Y, z.X, z.Y); }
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
            var c = Selected; var m = MediaStore.Get(c.File); double src = c.SrcAt(SelectedZoom.At); var bmp = Frames.Get(c, src);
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
            Focus(); var p = Project(); if (p == null || e.Button != MouseButtons.Left) return; downAt = e.Location; started = false; grab = Grab.None;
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
            foreach (var tr in p.Tracks) if (!tr.Hidden) foreach (var c in tr.Clips) if (t >= c.Start && t < c.End && Hit(p, c, pp)) hit = c;
            if (hit == null) return;
            if (!ReferenceEquals(hit, Selected)) { Selected = hit; if (Picked != null) Picked(hit); Invalidate(); }
            var track = p.TrackOf(hit); if (track != null && track.Lock) return;
            Begin(Grab.Move);
        }
        RectangleF obox;
        void Begin(Grab g) { grab = g; downClip = Selected; ox = Selected.X; oy = Selected.Y; ox2 = Selected.X2; oy2 = Selected.Y2; ow = Selected.W; oh = Selected.H; os = Selected.Scale; obox = VRender.BoxOf(Project(), Selected); }
        bool Near(PointF q, Point e) { return Math.Abs(q.X - e.X) <= Dpi.S(9) && Math.Abs(q.Y - e.Y) <= Dpi.S(9); }
        static bool Hit(VProject p, VClip c, PointF pp)
        {
            var b = VRender.BoxOf(p, c);
            if (c.Kind == VKind.Arrow) { b.Inflate((float)c.Thickness * 2 + 10, (float)c.Thickness * 2 + 10); }
            return b.Contains(pp);
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            var p = Project(); if (p == null) return;
            if (drawing) { drawB = ToProject(e.Location); Invalidate(); return; }
            if (grab == Grab.None) { Cursor = Tool == "select" ? Cursors.Default : Cursors.Cross; return; }
            if (!started && Math.Abs(e.X - downAt.X) < 3 && Math.Abs(e.Y - downAt.Y) < 3) return;
            if (!started) { started = true; if (BeforeChange != null) BeforeChange("canvas"); }
            float k = K; double dx = (e.X - downAt.X) / k, dy = (e.Y - downAt.Y) / k; var c = Selected;
            switch (grab)
            {
                case Grab.Move: if (c.Kind == VKind.SlideCallout) { c.Y = oy + dy; break; } c.X = ox + dx; c.Y = oy + dy; if (c.Kind == VKind.Arrow) { c.X2 = ox2 + dx; c.Y2 = oy2 + dy; } if ((ModifierKeys & Keys.Alt) == 0) SnapCentre(p, c); break;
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
}
