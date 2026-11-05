// The video view in the editor, laid out like Snagit's (studied with REA: its editor's VideoPlayerControls, SelectionPlayhead and Combine Videos): the video where a
// picture would be, and under it one card with a plain timeline and its pointer, the transport (sound, frame back, play, frame forward), Shape, Cut and Save frame,
// and Add videos on the right. Cut puts a green marker and a red marker next to the pointer; drag them round the part, then cut it out, keep only it, or save it as a
// new video. Edits change the file itself, as Snagit does (it saves videos as it goes), and Undo puts the earlier version back.
//
// The video is shown on the picture editor's own canvas: a MediaPlayer plays it and each picture is copied onto the canvas, so everything drawn on it (shapes, arrows,
// text, blurs) shows over the playing video. Each mark shows for its own part of the video, which the green and red markers on the timeline set when the mark is
// selected. The marks are put on the video itself when the video is left or on request (Share).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using System.Drawing.Imaging;
using WM = System.Windows.Media;
using WMI = System.Windows.Media.Imaging;

using Timer = System.Windows.Forms.Timer;

namespace SnapLite
{
    enum EditKind { Keep, Cut, NewVideo, Combine, Marks }

    // A change made to the video, shown as a vertical line on the timeline (a span for marks that show for a while): "cut", "join" or "marks".
    class EditMark { public double Time, End; public string Kind, Tip; }

    class VideoView : Panel
    {
        public string Path { get; private set; }
        public bool Saving { get { return saving; } }
        public event Action<string> Message;
        public event Action FileChanged, HistoryChanged;
        public event Action<Bitmap, string> FrameToEditor;
        public event Action<bool> AnnotateChanged;      // the Shape button was pressed: the drawing tools switch on (or off)
        public event Action EditRequested;              // Edit video: open it in the video editor (tracks, transitions, zooms, annotations)
        readonly FlatButton editBtn;
        readonly Panel stage, bar; readonly PlayerCard card; readonly Scroller scroll; WM.MediaPlayer player; bool muted; readonly TrimTimeline timeline;
        Doc doc; DocCanvas canvas; Bitmap frame; WMI.RenderTargetBitmap rtb; WM.DrawingVisual dv; int pumpBurst; bool annotating, objMarkers; Obj selObj;      // the canvas the video is shown on, and the picture copied onto it
        public string LastMessage = "";
        readonly RoundBtn play, prev, next, mute, cutBtn, frameBtn, shapeBtn; readonly AddTile addTile; readonly FlatButton btnCutOut, btnKeep, btnNew, btnCancel, openOutside; readonly Label note, cutInfo;
        readonly Timer tick = new Timer { Interval = 33 };
        readonly ToolTip tips = new ToolTip { ShowAlways = true };
        double dur; int fps = 15; Size natural; bool playing, opened, busy, resumeAfterScrub, cutting, saving; int loadId; string shown; double exact = -1;      // shown: the copy the player has open; exact: the length read by the media composer, once known
        // the versions before each edit (copies in the temp folder), and the ones undone
        class Ver { public string File; public List<EditMark> Edits; public List<Obj> Objs; }      // an earlier version of the file, and the lines and marks it had then
        readonly List<Ver> undo = new List<Ver>(), redo = new List<Ver>();
        List<EditMark> edits = new List<EditMark>();                         // what has been changed in this video, as lines on the timeline (kept with undo and redo)
        double pendA, pendB, joinOffset; string pendWhat = ""; List<double> joinCuts = new List<double>();      // what the edit under way is, for its line
        public bool CanUndo { get { return undo.Count > 0 && !busy; } }
        public bool CanRedo { get { return redo.Count > 0 && !busy; } }
        public List<EditMark> CopyEditMarks() { return CloneEdits(edits); }
        public bool Annotating { get { return annotating; } }
        public bool HasMarks { get { return doc != null && doc.Objs.Count > 0; } }
        public bool Busy { get { return busy; } }
        public Doc Doc { get { return doc; } }
        static List<Obj> CloneObjs(List<Obj> l) { return l.Select(o => o.Clone()).ToList(); }
        static List<EditMark> CloneEdits(List<EditMark> l) { return l.Select(e => new EditMark { Time = e.Time, End = e.End, Kind = e.Kind, Tip = e.Tip }).ToList(); }
        const int CardH = 176, CardHCut = 232, AddW = 196;

        public VideoView()
        {
            BackColor = Theme.Paper; SetStyle(ControlStyles.Selectable, true); TabStop = true;
            // ---- the stage: the video at its own size, or smaller to fit, on the editor's ground
            stage = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Paper };
            scroll = new Scroller { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Paper };
            scroll.Resize += delegate { FitCanvas(); };
            note = new Label { AutoSize = false, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Theme.Slate, Font = Theme.Body(10.5f), Visible = false, Size = Dpi.S(520, 48), AccessibleRole = AccessibleRole.StatusBar };
            openOutside = new FlatButton("Open in video player", false) { Size = Dpi.S(190, 36), Visible = false }; openOutside.Click += delegate { OpenOutside(); };
            stage.Controls.Add(note); stage.Controls.Add(openOutside); stage.Controls.Add(scroll);
            stage.Resize += delegate { LayoutStage(); };
            stage.MouseDown += delegate { Focus(); };

            // ---- the card under it
            bar = new Panel { Dock = DockStyle.Bottom, Height = Dpi.S(CardH + 24), BackColor = Theme.Paper };
            bar.MouseDown += delegate { Focus(); };
            card = new PlayerCard(Dpi.S(AddW));
            timeline = new TrimTimeline { TabStop = false };
            timeline.Seek += delegate(double t) { Seek(t); };
            timeline.ScrubStart += delegate { Focus(); resumeAfterScrub = playing; if (playing) Pause(); };
            timeline.ScrubEnd += delegate { if (resumeAfterScrub) Play(); resumeAfterScrub = false; };
            timeline.RangeChanged += delegate { OnRangeChanged(); };
            mute = new RoundBtn(Ic.Speaker, 44) { AccessibleName = "Mute" }; mute.Click += delegate { Focus(); ToggleMute(); };
            prev = new RoundBtn(Ic.SkipStart, 44) { AccessibleName = "Back one frame" }; prev.Click += delegate { Focus(); Step(-1); };
            play = new RoundBtn(Ic.Play, 60, 0.42f) { AccessibleName = "Play" }; play.Click += delegate { Focus(); TogglePlay(); };
            next = new RoundBtn(Ic.SkipEnd, 44) { AccessibleName = "Forward one frame" }; next.Click += delegate { Focus(); Step(1); };
            cutBtn = new RoundBtn(Ic.Cut, 44) { AccessibleName = "Cut" }; cutBtn.Click += delegate { Focus(); if (cutting) ExitCut(); else EnterCut(); };
            frameBtn = new RoundBtn(Ic.Camera, 44) { AccessibleName = "Take this frame as a picture" }; frameBtn.Click += delegate { Focus(); FrameAsPicture(); };
            shapeBtn = new RoundBtn(Ic.Shape, 44) { AccessibleName = "Shape and blur: draw on the video" }; shapeBtn.Click += delegate { Focus(); SetAnnotating(!annotating); };
            tips.SetToolTip(shapeBtn, "Draw on the video: the tools above switch on. Whatever you draw shows over the video for the part set by the green and red markers on the timeline, and plays with it");
            tips.SetToolTip(mute, "Sound on: click to mute"); tips.SetToolTip(prev, "Back one frame (Left arrow; Shift: one second)"); tips.SetToolTip(play, "Play or pause (Space)");
            tips.SetToolTip(next, "Forward one frame (Right arrow; Shift: one second)"); tips.SetToolTip(cutBtn, "Cut: put a green and a red marker next to the pointer, then drag them round the part (I and O set them at the pointer)");
            tips.SetToolTip(frameBtn, "Take this frame as a picture to edit");
            editBtn = new FlatButton("Edit video", false) { Icon = Ic.EditBox, AccessibleName = "Edit video in the video editor" }; editBtn.Size = new Size(editBtn.GetPreferredSize(Size.Empty).Width, Dpi.S(36));
            editBtn.Click += delegate { Focus(); if (Path != null && !busy && EditRequested != null) EditRequested(); };
            tips.SetToolTip(editBtn, "Open this video in the video editor: tracks, transitions, zoom-and-pan, annotations, cursor effects and more");
            addTile = new AddTile { AccessibleName = "Add videos" }; addTile.Click += delegate { Focus(); AddVideos(); };
            tips.SetToolTip(addTile, "Join more videos to this one, from the XL-Capture library or from this computer");
            // what Cut offers: the part between the markers
            cutInfo = new Label { AutoSize = false, ForeColor = Theme.Ink, Font = Theme.Semi(10f), TextAlign = ContentAlignment.MiddleLeft, Visible = false, AccessibleRole = AccessibleRole.StatusBar };
            btnCutOut = new FlatButton("Cut out", false) { Icon = Ic.Cut, Visible = false }; btnCutOut.Click += delegate { Edit(EditKind.Cut); };
            btnKeep = new FlatButton("Keep only this", false) { Icon = Ic.Crop, Visible = false }; btnKeep.Click += delegate { Edit(EditKind.Keep); };
            btnNew = new FlatButton("Save as new video", false) { Icon = Ic.Save, Visible = false }; btnNew.Click += delegate { Edit(EditKind.NewVideo); };
            btnCancel = new FlatButton("Cancel", false) { Quiet = true, Visible = false }; btnCancel.Click += delegate { ExitCut(); };
            tips.SetToolTip(btnCutOut, "Take the part between the markers out of the video (Delete)"); tips.SetToolTip(btnKeep, "Keep only the part between the markers");
            tips.SetToolTip(btnNew, "Save the part between the markers as a new video, and leave this one as it is"); tips.SetToolTip(btnCancel, "Put the markers away (Esc)");
            foreach (var b in new FlatButton[] { btnCutOut, btnKeep, btnNew, btnCancel }) b.Size = b.GetPreferredSize(Size.Empty);
            card.Controls.AddRange(new Control[] { timeline, mute, editBtn, prev, play, next, shapeBtn, cutBtn, frameBtn, addTile, cutInfo, btnCutOut, btnKeep, btnNew, btnCancel });
            bar.Controls.Add(card); bar.Resize += delegate { LayoutBar(); };

            Controls.Add(stage); Controls.Add(bar);
            // while playing, and for a moment after a seek or a pause (a new picture takes a moment to come), the picture is copied onto the canvas
            tick.Tick += delegate
            {
                if (!opened || player == null) return;
                if (playing) { double t = Math.Min(dur, player.Position.TotalSeconds); timeline.Position = t; if (doc != null) doc.Time = t; }
                Pump(); if (pumpBurst > 0) pumpBurst--;
                if (!playing && pumpBurst <= 0) tick.Stop();
                SyncTime();
            };
            SyncButtons();
        }
        void Say(string s) { LastMessage = s; if (Message != null) Message(s); }
        // A fresh player for every video: Windows' video renderer crashed (once in a run of back-to-back trims and undos) when one player was given file after file.
        WM.MediaPlayer MakePlayer()
        {
            var m = new WM.MediaPlayer { ScrubbingEnabled = true, IsMuted = muted };
            m.MediaOpened += delegate { if (ReferenceEquals(m, player)) Opened(); };
            m.MediaEnded += delegate { if (ReferenceEquals(m, player)) { Pause(); Seek(dur); } };
            m.MediaFailed += delegate(object snd, WM.ExceptionEventArgs e) { if (ReferenceEquals(m, player)) Failed(e.ErrorException != null ? e.ErrorException.Message : ""); };
            return m;
        }
        // the canvas and its picture belong to the editor; the view shows the video on them
        public void Attach(Doc d, DocCanvas c)
        {
            doc = d; canvas = c; doc.IsVideo = true; canvas.ReadOnly = true;
            canvas.PlainClick += delegate { Focus(); TogglePlay(); };       // a click on the video plays or pauses it, when it is not being drawn on
            scroll.Controls.Add(canvas);
            doc.Changed += delegate { RefreshLines(); if (objMarkers && selObj != null) { if (!doc.Objs.Contains(selObj)) { selObj = null; objMarkers = false; timeline.Cutting = cutting; timeline.MarkerLabels = false; SyncButtons(); } else if (selObj.TEnd > selObj.TStart) { timeline.In = selObj.TStart; timeline.Out = selObj.TEnd; } } timeline.Invalidate(); };
        }
        // copy the picture the player is showing onto the canvas (the picture is the canvas's base; the marks draw over it)
        void Pump()
        {
            if (player == null || !opened || natural.IsEmpty || frame == null || doc == null || canvas == null) return;
            try
            {
                int w = natural.Width, h = natural.Height;
                if (rtb == null || rtb.PixelWidth != w || rtb.PixelHeight != h) { rtb = new WMI.RenderTargetBitmap(w, h, 96, 96, WM.PixelFormats.Pbgra32); dv = new WM.DrawingVisual(); }
                rtb.Clear(); using (var dc = dv.RenderOpen()) dc.DrawVideo(player, new System.Windows.Rect(0, 0, w, h)); rtb.Render(dv);
                var bd = frame.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                try { rtb.CopyPixels(System.Windows.Int32Rect.Empty, bd.Scan0, bd.Stride * h, bd.Stride); } finally { frame.UnlockBits(bd); }
                canvas.Invalidate();
            }
            catch { }
        }
        void RequestFrames() { pumpBurst = 8; tick.Start(); }
        // the video, as large as fits but never larger than it was recorded: a small area stays sharp
        void FitCanvas()
        {
            if (canvas == null || doc == null || doc.Base == null || scroll.ClientSize.Width < 10) return;
            float z = Math.Min((scroll.ClientSize.Width - DocCanvas.Margin * 2f) / doc.Width, (scroll.ClientSize.Height - DocCanvas.Margin * 2f) / doc.Height);
            canvas.RefreshSize(); canvas.SetZoom(Math.Max(0.05f, Math.Min(1f, z))); CentreCanvas();
        }
        void CentreCanvas()
        {
            if (canvas == null) return;
            int x = Math.Max(0, (scroll.ClientSize.Width - canvas.Width) / 2), y = Math.Max(0, (scroll.ClientSize.Height - canvas.Height) / 2);
            if (canvas.Width >= scroll.ClientSize.Width) x = scroll.AutoScrollPosition.X; if (canvas.Height >= scroll.ClientSize.Height) y = scroll.AutoScrollPosition.Y;
            canvas.Location = new Point(x, y);
        }

        // ------------------------------------------------------------ layout
        void LayoutStage()
        {
            note.Location = new Point((stage.ClientSize.Width - note.Width) / 2, stage.ClientSize.Height / 2 - note.Height);
            openOutside.Location = new Point((stage.ClientSize.Width - openOutside.Width) / 2, stage.ClientSize.Height / 2 + Dpi.S(8));
            FitCanvas();
        }
        void LayoutBar()
        {
            int cardH = Dpi.S(cutting ? CardHCut : CardH), want = cardH + Dpi.S(24);
            if (bar.Height != want) { bar.Height = want; return; }      // the resize comes back here
            int m = Dpi.S(24); card.SetBounds(m, Dpi.S(8), Math.Max(100, bar.ClientSize.Width - 2 * m), cardH);
            int addW = Dpi.S(AddW), lw = card.Width - addW, pad = Dpi.S(28);
            timeline.SetBounds(Dpi.S(12), Dpi.S(10), lw - Dpi.S(24), Dpi.S(92));
            int row = Dpi.S(106), cx = lw / 2;
            play.Location = new Point(cx - play.Width / 2, row);
            int cy = row + play.Height / 2, gap = Dpi.S(14);
            prev.Location = new Point(play.Left - gap - prev.Width, cy - prev.Height / 2); next.Location = new Point(play.Right + gap, cy - next.Height / 2);
            mute.Location = new Point(pad, cy - mute.Height / 2);
            editBtn.Location = new Point(mute.Right + Dpi.S(14), cy - editBtn.Height / 2); editBtn.Visible = editBtn.Right < prev.Left - Dpi.S(8);
            frameBtn.Location = new Point(lw - pad - frameBtn.Width, cy - frameBtn.Height / 2); cutBtn.Location = new Point(frameBtn.Left - Dpi.S(12) - cutBtn.Width, cy - cutBtn.Height / 2);
            shapeBtn.Location = new Point(cutBtn.Left - Dpi.S(12) - shapeBtn.Width, cy - shapeBtn.Height / 2);
            addTile.SetBounds(lw, 1, addW - 1, card.Height - 2);      // inside the card's edge
            foreach (Control c in new Control[] { cutInfo, btnCutOut, btnKeep, btnNew, btnCancel }) c.Visible = cutting;
            if (cutting)
            {
                int y = Dpi.S(172), x = lw - pad;
                foreach (var b in new[] { btnCancel, btnNew, btnKeep, btnCutOut }) { x -= b.Width; b.Location = new Point(x, y); x -= Dpi.S(8); }
                cutInfo.SetBounds(pad, y, Math.Max(Dpi.S(60), x - pad - Dpi.S(4)), btnCutOut.Height); UpdateCutInfo();
            }
            card.Invalidate(true);
        }
        protected override void OnLayout(LayoutEventArgs e) { base.OnLayout(e); LayoutStage(); LayoutBar(); }

        // ------------------------------------------------------------ opening
        public void Load(string path)
        {
            if (Path == null || !string.Equals(System.IO.Path.GetFullPath(Path), System.IO.Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)) ClearHistory();
            Path = path; Reopen();
        }
        // a recording that is still being saved: the editor is open and says so
        public void ShowSaving(string text)
        {
            Unload(); ClearHistory(); Path = null; saving = true; dur = 0; exact = -1; natural = Size.Empty;
            timeline.Reset(); scroll.Visible = false; openOutside.Visible = false; note.Text = text; note.Visible = true;
            SyncPlay(); SyncTime(); SyncButtons(); LayoutStage(); LayoutBar();
        }
        public void SavingText(string text) { if (saving) note.Text = text; }
        void Reopen()
        {
            loadId++; opened = false; playing = false; tick.Stop(); dur = 0; exact = -1; natural = Size.Empty; saving = false; cutting = false; timeline.Cutting = false; SyncNewRange();
            timeline.Reset(); RefreshLines(); note.Visible = openOutside.Visible = false; scroll.Visible = true; SyncPlay(); SyncTime(); SyncButtons(); LayoutStage(); LayoutBar();
            CloseShown(); Tidy();
            try { shown = Snapshot(Path); } catch (Exception ex) { Failed(ex.Message); return; }
            Recorder.Mark("copy made, player asked to open it"); player = MakePlayer(); player.Open(new Uri(shown)); player.Pause();      // opens it; the first picture is copied onto the canvas when it is open
            ReadLength(Path, loadId);
        }
        void Opened()
        {
            dur = exact > 0 ? exact : player.NaturalDuration.HasTimeSpan ? player.NaturalDuration.TimeSpan.TotalSeconds : 0;
            natural = new Size(Math.Max(0, player.NaturalVideoWidth), Math.Max(0, player.NaturalVideoHeight)); if (natural.Width == 0 || natural.Height == 0) natural = Size.Empty;
            timeline.Duration = dur; timeline.In = 0; timeline.Out = dur; timeline.Position = 0; timeline.MinGap = 2.0 / fps;
            opened = true; player.Position = TimeSpan.Zero; Recorder.Mark("player shows the first frame");
            if (doc != null && !natural.IsEmpty)
            {
                // the picture the canvas shows is the frame: same size as the video (a bitmap of its own, copied into at every picture)
                if (frame == null || frame.Width != natural.Width || frame.Height != natural.Height) { var old = frame; frame = new Bitmap(natural.Width, natural.Height, PixelFormat.Format32bppArgb); doc.Base = frame; if (old != null && !ReferenceEquals(old, frame)) old.Dispose(); }
                doc.VideoLength = dur; doc.Time = 0; FitCanvas(); canvas.Invalidate(); RequestFrames();
            }
            LayoutStage(); SyncTime(); SyncButtons(); timeline.Invalidate();
            if (FileChanged != null) FileChanged();
        }
        // the exact length (WPF's player rounds it down to whole seconds) and frame rate, read in the background; an older video's answer is thrown away
        void ReadLength(string path, int id)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                int rate = 15; double len = 0; string snap = null;
                try { snap = Snapshot(path); len = MediaBridge.Info(snap, out rate).TotalSeconds; } catch { }
                GC.Collect(); GC.WaitForPendingFinalizers(); TryDelete(snap);
                try { BeginInvoke((Action)delegate { if (id == loadId && !IsDisposed) Exact(len, rate); }); } catch { }
            });
        }
        // the exact length arrives: the timeline takes it, and a selection reaching the end still reaches it
        void Exact(double len, int rate)
        {
            fps = rate; timeline.MinGap = 2.0 / fps; Recorder.Mark("exact length known");
            if (len <= 0) { exact = 0; if (opened && HistoryChanged != null) HistoryChanged(); return; }
            exact = len; if (doc != null) doc.VideoLength = len; if (!opened) return;
            bool toEnd = timeline.Out >= dur - 0.01; dur = len; timeline.Duration = len;
            if (toEnd || timeline.Out > len) timeline.Out = len; if (timeline.In > timeline.Out - timeline.MinGap) timeline.In = 0;
            if (timeline.Position > len) timeline.Position = len;
            SyncTime(); SyncButtons(); if (FileChanged != null) FileChanged();
        }
        void Failed(string why)
        {
            opened = false; saving = false; scroll.Visible = false; note.Visible = openOutside.Visible = true;
            note.Text = "This video cannot be played in the editor." + (string.IsNullOrEmpty(why) ? "" : "\n" + why);
            LayoutStage(); SyncButtons(); Say("This video cannot be played in the editor. " + why);
        }
        // stop playing and let go of the file (when the editor shows something else)
        public void Unload()
        {
            Pause(); loadId++; opened = false; cutting = false; timeline.Cutting = false;
            CloseShown();
        }

        // ------------------------------------------------------------ playing
        double Pos { get { return timeline.Position; } }
        public void TogglePlay() { if (playing) Pause(); else Play(); }
        void Play()
        {
            if (!opened || busy) return;
            if (Pos >= dur - 0.05) Seek(0);
            player.Play(); playing = true; tick.Start(); SyncPlay();
        }
        void Pause()
        {
            if (!playing) return;
            player.Pause(); playing = false;
            if (opened) { timeline.Position = Math.Min(dur, player.Position.TotalSeconds); if (doc != null) doc.Time = timeline.Position; RequestFrames(); }
            SyncPlay(); SyncTime();
        }
        void Seek(double t)
        {
            if (!opened) return;
            t = Math.Max(0, Math.Min(dur, t)); player.Position = TimeSpan.FromSeconds(t); timeline.Position = t; if (doc != null) doc.Time = t; RequestFrames(); if (canvas != null) canvas.Invalidate(); SyncTime();
        }
        void Step(int frames) { if (playing) Pause(); Seek((Math.Round(Pos * fps) + frames) / fps); }
        void ToggleMute() { muted = !muted; if (player != null) player.IsMuted = muted; mute.Icon = muted ? Ic.Mute : Ic.Speaker; mute.AccessibleName = muted ? "Turn the sound on" : "Mute"; tips.SetToolTip(mute, muted ? "Sound off: click to turn it on" : "Sound on: click to mute"); mute.Invalidate(); }
        void SyncPlay() { play.Icon = playing ? Ic.Pause : Ic.Play; play.AccessibleName = playing ? "Pause" : "Play"; play.Invalidate(); }
        void SyncTime() { timeline.Invalidate(); }
        void SyncButtons()
        {
            bool ok = opened && !busy;
            foreach (var b in new Control[] { play, prev, next, mute, frameBtn, cutBtn, shapeBtn, addTile, timeline }) b.Enabled = ok;
            cutBtn.Pressed = cutting; shapeBtn.Pressed = annotating;
            bool part = cutting && ok && timeline.Out - timeline.In >= timeline.MinGap - 1e-6, whole = timeline.In <= 0.02 && timeline.Out >= dur - 0.02;
            btnCutOut.Enabled = part && !whole; btnKeep.Enabled = part && !whole; btnNew.Enabled = part; btnCancel.Enabled = !busy;
            if (HistoryChanged != null) HistoryChanged();
        }
        void UpdateCutInfo() { if (cutting) cutInfo.Text = "Selected  " + Fmt(timeline.In) + " to " + Fmt(timeline.Out) + "  (" + Fmt(timeline.Out - timeline.In) + ")"; }
        public static string Fmt(double s)
        {
            s = Math.Max(0, Math.Floor(s * 10 + 1e-6) / 10); int m = (int)(s / 60); double r = s - m * 60;
            return m + ":" + r.ToString("00.0", System.Globalization.CultureInfo.CurrentCulture);
        }
        // for the checks
        internal bool IsOpen { get { return opened && exact >= 0 && !busy; } }
        internal double Length { get { return dur; } }
        internal bool Cutting { get { return cutting; } }
        internal void SeekTo(double t) { Seek(t); }
        internal void Choose(double a, double b) { if (!cutting) EnterCut(); timeline.In = a; timeline.Out = b; timeline.Invalidate(); SyncButtons(); UpdateCutInfo(); }
        internal void ApplyEdit(bool keep) { Edit(keep ? EditKind.Keep : EditKind.Cut); }
        internal void SaveSelectionAsNew() { Edit(EditKind.NewVideo); }
        internal void CombineWith(IList<string> others) { var order = new List<string> { Path }; order.AddRange(others); Combine(order); }
        public string Summary { get { return opened ? Fmt(dur) + (natural.IsEmpty ? "" : "  ·  " + natural.Width + " × " + natural.Height) : ""; } }

        // ------------------------------------------------------------ drawing on the video
        // the Shape button: the tools switch on and the canvas takes the mouse; pressed again, the video is only shown (the marks stay)
        public void SetAnnotating(bool on)
        {
            if (on && (!opened || busy)) return;
            if (annotating == on) return;
            annotating = on; if (canvas != null) { canvas.ReadOnly = !on; if (!on) canvas.ClearSelection(); }
            SyncButtons(); if (AnnotateChanged != null) AnnotateChanged(on);
        }
        // a mark was picked (or let go): the green and red markers show when it shows, and dragging them changes that
        public void ObjectsSelected(IList<Obj> sel)
        {
            var o = sel != null && sel.Count == 1 && doc != null && doc.IsVideo ? sel[0] : null;
            if (o != null && cutting) ExitCut();
            bool was = objMarkers; selObj = o; objMarkers = o != null;
            if (objMarkers) { timeline.In = o.TEnd > o.TStart ? o.TStart : 0; timeline.Out = o.TEnd > o.TStart ? o.TEnd : dur; }
            else if (was && !cutting) { timeline.In = 0; timeline.Out = dur; }
            timeline.Cutting = cutting || objMarkers; timeline.MarkerLabels = objMarkers; timeline.Invalidate(); SyncButtons();
        }
        void OnRangeChanged()
        {
            if (objMarkers && selObj != null) { selObj.TStart = timeline.In; selObj.TEnd = timeline.Out; doc.Raise(); return; }
            SyncButtons(); UpdateCutInfo(); SyncNewRange();
        }
        // new marks show for the part between Cut's markers when those are out
        void SyncNewRange() { if (doc == null) return; if (cutting && timeline.Out - timeline.In >= 0.2) { doc.NewStart = timeline.In; doc.NewEnd = timeline.Out; } else { doc.NewStart = doc.NewEnd = -1; } }
        // the lines on the timeline: what was cut or joined, and the part of the video each mark shows for
        void RefreshLines()
        {
            var l = new List<EditMark>(edits);
            if (doc != null) foreach (var o in doc.Objs) if (o.TEnd > o.TStart) l.Add(new EditMark { Time = o.TStart, End = o.TEnd, Kind = "marks", Tip = (o is BlurObj ? "Blur" : o is ShapeObj ? "Shape" : o.Label) + " shows from " + Fmt(o.TStart) + " to " + Fmt(o.TEnd) });
            timeline.Edits = l; timeline.Invalidate();
        }

        // ------------------------------------------------------------ cut mode: a green marker and a red marker next to the pointer
        void EnterCut()
        {
            if (!opened || busy) return;
            Pause(); if (objMarkers && canvas != null) canvas.ClearSelection(); cutting = true; timeline.Cutting = true;
            double w = Math.Max(0.5, dur * 0.06), a = Pos - w, b = Pos + w;
            if (a < 0) { b = Math.Min(dur, b - a); a = 0; }
            if (b > dur) { a = Math.Max(0, a - (b - dur)); b = dur; }
            timeline.In = a; timeline.Out = b; SyncNewRange();
            LayoutBar(); SyncButtons(); timeline.Invalidate(); Say("Drag the green and red markers round a part. Esc puts them away.");
        }
        void ExitCut() { if (!cutting) return; cutting = false; timeline.Cutting = objMarkers; timeline.In = 0; timeline.Out = dur; SyncNewRange(); LayoutBar(); SyncButtons(); timeline.Invalidate(); }

        // keys while the video is shown: Space plays, the arrows step a frame (Shift: a second), Home and End, I and O put the markers at the pointer, Delete cuts, Esc puts the markers away
        public bool HandleKey(Keys k)
        {
            if (!opened || busy) return false;
            switch (k)
            {
                case Keys.Space: TogglePlay(); return true;
                case Keys.Left: Step(-1); return true;
                case Keys.Right: Step(1); return true;
                case Keys.Shift | Keys.Left: Step(-fps); return true;
                case Keys.Shift | Keys.Right: Step(fps); return true;
                case Keys.Home: if (playing) Pause(); Seek(0); return true;
                case Keys.End: if (playing) Pause(); Seek(dur); return true;
                case Keys.I: if (!cutting) EnterCut(); timeline.SetIn(Pos); SyncButtons(); return true;
                case Keys.O: if (!cutting) EnterCut(); timeline.SetOut(Pos); SyncButtons(); return true;
                case Keys.Delete: if (cutting && btnCutOut.Enabled) { Edit(EditKind.Cut); return true; } return false;
                case Keys.Escape: if (cutting) { ExitCut(); return true; } return false;
            }
            return false;
        }

        // ------------------------------------------------------------ editing, in place, with undo
        void Edit(EditKind kind)
        {
            if (!opened || busy) return;
            double a = timeline.In, b = timeline.Out; string src = Path;
            bool whole = a <= 0.02 && b >= dur - 0.02;
            if (b - a < timeline.MinGap - 1e-6) return;
            if (whole && kind != EditKind.NewVideo) { Say(kind == EditKind.Cut ? "That is the whole video. Drag the markers round a shorter part to cut." : "That is the whole video. Drag the markers round the part to keep."); return; }
            Pause(); pendA = a; pendB = b;
            var from = TimeSpan.FromSeconds(a); var to = TimeSpan.FromSeconds(b);
            if (kind == EditKind.Cut)
                Run(kind, "Cutting the video", b - a, delegate(string tmp, Action<double> progress)
                {
                    string snap = Snapshot(src); try { string e; return MediaBridge.Cut(snap, tmp, from, to, progress, out e) ? null : e; } finally { TryDelete(snap); }
                });
            else
                Run(kind, kind == EditKind.Keep ? "Trimming the video" : "Saving the part", b - a, delegate(string tmp, Action<double> progress)
                {
                    string snap = Snapshot(src); try { string e; return MediaBridge.TrimFast(snap, tmp, from, to, progress, out e) ? null : e; } finally { TryDelete(snap); }
                });
        }
        // Put the marks on the video itself: each shape or arrow or text as a transparent picture shown for its own part, and each blur as the video blurred over its
        // rectangle for its own part. They are taken off the canvas afterwards (Undo brings them back). Magnify and Spotlight change the picture under them, so they cannot go on.
        public bool BakeMarks()
        {
            if (!opened || busy || doc == null || doc.Objs.Count == 0) { if (doc != null && doc.Objs.Count == 0) Say("There are no shapes or blurs to put on the video."); return false; }
            Pause();
            var shapes = new List<MediaBridge.MarkShape>(); var blurs = new List<MediaBridge.MarkBlur>(); var pngs = new List<string>(); var skipped = new List<string>();
            foreach (var o in doc.Objs)
            {
                double a = o.TEnd > o.TStart ? o.TStart : 0, z2 = o.TEnd > o.TStart ? Math.Min(o.TEnd, dur) : dur; var from = TimeSpan.FromSeconds(a); var to = TimeSpan.FromSeconds(z2);
                var bo = o as BlurObj;
                if (bo != null) { var r = Rectangle.Round(bo.Bounds()); r.Intersect(new Rectangle(0, 0, doc.Width, doc.Height)); if (r.Width >= 4 && r.Height >= 4) blurs.Add(new MediaBridge.MarkBlur { Rect = r, Size = bo.Strength, From = from, To = to }); continue; }
                if (o is SpotlightObj || o is MagnifyObj) { skipped.Add(o.Label); continue; }
                using (var layer = new Bitmap(doc.Width, doc.Height, PixelFormat.Format32bppArgb))
                {
                    using (var g = Graphics.FromImage(layer)) { g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.Half; g.Clear(Color.Transparent); o.Render(g, doc.Base); }
                    string png = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "xlcapture-marks-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".png"); layer.Save(png, ImageFormat.Png); pngs.Add(png);
                    shapes.Add(new MediaBridge.MarkShape { Png = png, From = from, To = to });
                }
            }
            if (shapes.Count == 0 && blurs.Count == 0) { Say("Magnify and Spotlight cannot be put on a video. Draw a shape, an arrow, text or a blur."); return false; }
            pendWhat = shapes.Count > 0 && blurs.Count > 0 ? "Shapes and blurs" : shapes.Count > 0 ? "Shapes" : "Blurs";
            string src = Path;
            Run(EditKind.Marks, "Putting the shapes and blurs on the video", dur, delegate(string tmp, Action<double> progress)
            {
                string snap = Snapshot(src);
                try { string e; return MediaBridge.Overlay(snap, tmp, shapes, blurs, progress, out e) ? null : e; } finally { TryDelete(snap); foreach (var p in pngs) TryDelete(p); }
            });
            if (skipped.Count > 0) Say("Putting the shapes and blurs on the video... (" + string.Join(" and ", skipped.Distinct()) + " cannot go on a video, so it was left off.)");
            return true;
        }
        // the videos to join, in order (this video's place is its own path)
        void Combine(IList<string> order)
        {
            if (!opened || busy || order.Count < 2) return;
            Pause(); var paths = order.ToList(); int ci = Math.Max(0, paths.IndexOf(Path));
            Run(EditKind.Combine, "Joining " + paths.Count + " videos", 0, delegate(string tmp, Action<double> progress)
            {
                var snaps = new List<string>();
                try
                {
                    foreach (var p in paths) snaps.Add(Snapshot(p));
                    // where each video will start in the joined one, for the lines on the timeline
                    var cuts = new List<double>(); double acc = 0, offset = 0;
                    for (int i = 0; i < snaps.Count; i++) { if (i == ci) offset = acc; int fr; double len = 0; try { len = MediaBridge.Info(snaps[i], out fr).TotalSeconds; } catch { } acc += len; if (i < snaps.Count - 1) cuts.Add(acc); }
                    joinCuts = cuts; joinOffset = offset;
                    string e; return MediaBridge.Combine(snaps, tmp, progress, out e) ? null : e;
                }
                finally { foreach (var s in snaps) TryDelete(s); }
            });
        }
        // work(tmp, progress) makes the new version at tmp and returns null, or what went wrong
        void Run(EditKind kind, string verb, double len, Func<string, Action<double>, string> work)
        {
            string src = Path, tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "xlcapture-edit-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".mp4");
            bool mp4 = src.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase);
            busy = true; SyncButtons(); Say(verb + "...");
            ThreadPool.QueueUserWorkItem(delegate
            {
                Action<double> progress = delegate(double pc) { try { BeginInvoke((Action)delegate { Say(verb + "... " + (int)pc + "%"); }); } catch { } };
                string err; try { err = work(tmp, progress); } catch (Exception ex) { err = ex.Message; }
                GC.Collect(); GC.WaitForPendingFinalizers();
                try { BeginInvoke((Action)delegate { Edited(err == null, err, src, tmp, mp4, kind, len); }); } catch { }
            });
        }
        void Edited(bool ok, string err, string src, string tmp, bool mp4, EditKind kind, double len)
        {
            busy = false;
            if (!ok) { TryDelete(tmp); SyncButtons(); Say("The video could not be changed. " + err); return; }
            if (!mp4 || kind == EditKind.NewVideo)
            {
                // a new video beside this one, which stays as it was (always so for a recording kept as AVI, when MP4 encoding failed as it was made)
                string tag = kind == EditKind.Keep ? " (trimmed)" : kind == EditKind.Cut ? " (cut)" : kind == EditKind.Combine ? " (joined)" : kind == EditKind.Marks ? " (marked)" : " (part)";
                string dst = Free(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(src), System.IO.Path.GetFileNameWithoutExtension(src) + tag + ".mp4"));
                try { File.Move(tmp, dst); } catch (Exception ex) { TryDelete(tmp); SyncButtons(); Say("Could not save the new video: " + ex.Message); return; }
                LibraryStore.Touch(dst); Load(dst); Say("Saved as a new video, " + System.IO.Path.GetFileName(dst) + ".");
                return;
            }
            string backup = TempCopyName();
            Release();
            try
            {
                File.Copy(src, backup, true);
                Replace(tmp, src);
            }
            catch (Exception ex) { TryDelete(backup); TryDelete(tmp); Reopen(); Say("Could not save the change: " + ex.Message); return; }
            TryDelete(tmp);
            undo.Add(new Ver { File = backup, Edits = CloneEdits(edits), Objs = doc == null ? new List<Obj>() : CloneObjs(doc.Objs) }); foreach (var r in redo) TryDelete(r.File); redo.Clear();
            ApplyEditMarks(kind);
            LibraryStore.Touch(src);
            Reopen();
            Say(kind == EditKind.Keep ? "Trimmed to " + Fmt(len) + ". Undo (Ctrl+Z) puts the full video back." : kind == EditKind.Cut ? "Cut " + Fmt(len) + " out. Undo (Ctrl+Z) puts it back." : kind == EditKind.Marks ? "The shapes and blurs are on the video. Undo (Ctrl+Z) takes them off." : "The videos are joined. Undo (Ctrl+Z) puts the earlier video back.");
        }
        public void UndoEdit() { Swap(undo, redo, "Undone."); }
        public void RedoEdit() { Swap(redo, undo, "Redone."); }
        void Swap(List<Ver> from, List<Ver> to, string said)
        {
            if (from.Count == 0 || busy || Path == null) return;
            Pause(); var ver = from[from.Count - 1]; string now = TempCopyName();
            Release();
            try { File.Copy(Path, now, true); Replace(ver.File, Path); }
            catch (Exception ex) { TryDelete(now); Reopen(); Say("Could not change the video back: " + ex.Message); return; }
            from.RemoveAt(from.Count - 1); TryDelete(ver.File); to.Add(new Ver { File = now, Edits = CloneEdits(edits), Objs = doc == null ? new List<Obj>() : CloneObjs(doc.Objs) }); edits = ver.Edits;
            if (doc != null && ver.Objs != null) { doc.Objs = ver.Objs; doc.ClearHistory(); if (canvas != null) canvas.ClearSelection(); }
            LibraryStore.Touch(Path); Reopen(); Say(said);
        }
        // The lines on the timeline follow a change: a cut closes the gap and leaves a line where it was, a trim moves everything to the new start, a join leaves a line
        // where each video starts, and marks leave a line (and a bar for as long as they show) where they begin.
        void ApplyEditMarks(EditKind kind)
        {
            var n = new List<EditMark>(); double a = pendA, b = pendB;
            Func<EditMark, EditMark> copy = delegate(EditMark e) { return new EditMark { Time = e.Time, End = e.End, Kind = e.Kind, Tip = e.Tip }; };
            if (kind == EditKind.Cut)
            {
                double gap = b - a; Func<double, double> map = delegate(double t) { return t <= a ? t : t >= b ? t - gap : a; };
                foreach (var e in edits)
                {
                    bool span = e.End > e.Time + 0.001; if (!span && e.Time > a && e.Time < b) continue;
                    var c = copy(e); c.Time = map(e.Time); c.End = span ? map(e.End) : c.Time; if (span && c.End - c.Time < 0.05) continue; n.Add(c);
                }
                n.Add(new EditMark { Time = a, End = a, Kind = "cut", Tip = "Cut here: " + Fmt(gap) + " was taken out" });
            }
            else if (kind == EditKind.Keep)
            {
                foreach (var e in edits)
                {
                    var c = copy(e);
                    if (e.End > e.Time + 0.001) { double s0 = Math.Max(e.Time, a), t0 = Math.Min(e.End, b); if (t0 - s0 < 0.05) continue; c.Time = s0 - a; c.End = t0 - a; }
                    else { if (e.Time < a || e.Time > b) continue; c.Time = e.Time - a; c.End = c.Time; }
                    n.Add(c);
                }
            }
            else if (kind == EditKind.Combine)
            {
                foreach (var e in edits) { var c = copy(e); c.Time += joinOffset; c.End += joinOffset; n.Add(c); }
                foreach (var t in joinCuts) n.Add(new EditMark { Time = t, End = t, Kind = "join", Tip = "Another video starts here" });
            }
            else if (kind == EditKind.Marks)
            {
                foreach (var e in edits) n.Add(copy(e));
                if (doc != null) foreach (var o in doc.Objs) n.Add(new EditMark { Time = o.TEnd > o.TStart ? o.TStart : 0, End = o.TEnd > o.TStart ? o.TEnd : dur, Kind = "marks", Tip = (o is BlurObj ? "Blur" : o is ShapeObj ? "Shape" : o.Label) + " put on the video, from " + Fmt(o.TEnd > o.TStart ? o.TStart : 0) + " to " + Fmt(o.TEnd > o.TStart ? o.TEnd : dur) });
                if (doc != null) { doc.Objs = new List<Obj>(); doc.ClearHistory(); if (canvas != null) canvas.ClearSelection(); }      // they are on the video now
            }
            else foreach (var e in edits) n.Add(copy(e));
            if (doc != null && (kind == EditKind.Cut || kind == EditKind.Keep || kind == EditKind.Combine))
            {
                // the marks keep their place in the video: a cut closes up over them, a trim moves them to the new start, a join moves them to where this video now starts
                foreach (var o in doc.Objs.ToList())
                {
                    if (!(o.TEnd > o.TStart)) continue;
                    if (kind == EditKind.Cut) { double gap = b - a; Func<double, double> map = delegate(double t) { return t <= a ? t : t >= b ? t - gap : a; }; double ns = map(o.TStart), ne = map(o.TEnd); if (ne - ns < 0.05) doc.Objs.Remove(o); else { o.TStart = ns; o.TEnd = ne; } }
                    else if (kind == EditKind.Keep) { double s0 = Math.Max(o.TStart, a), t0 = Math.Min(o.TEnd, b); if (t0 - s0 < 0.05) doc.Objs.Remove(o); else { o.TStart = s0 - a; o.TEnd = t0 - a; } }
                    else { o.TStart += joinOffset; o.TEnd += joinOffset; }
                }
                doc.ClearHistory(); if (canvas != null) canvas.ClearSelection();
            }
            edits = n; RefreshLines();
        }
        // the player keeps the file open; it is closed before the file is replaced
        void Release() { loadId++; opened = false; CloseShown(); GC.Collect(); GC.WaitForPendingFinalizers(); }
        // the player plays a copy, not the file itself: Windows' player remembers what it read from a path (an undone trim showed the old length), and the
        // file stays free to be trimmed, moved or deleted while it is shown
        void CloseShown()
        {
            var old = player; player = null;
            if (old != null) try { old.Stop(); old.Close(); } catch { }
            TryDelete(shown); shown = null;
        }
        static void Replace(string from, string to)
        {
            for (int i = 0; ; i++)
            {
                try { File.Copy(from, to, true); File.SetLastWriteTime(to, DateTime.Now); return; }
                catch (IOException) { if (i >= 20) throw; Thread.Sleep(100); GC.Collect(); GC.WaitForPendingFinalizers(); }
            }
        }
        // Windows' media composer remembers what it read from a path, even after the file there is replaced (an undo puts back a file of the same size), so
        // it only ever reads a copy under a new name. The copy also keeps the composer from holding the real file open.
        internal static string Snapshot(string path)
        {
            string p = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "xlcapture-read-" + Guid.NewGuid().ToString("N").Substring(0, 8) + System.IO.Path.GetExtension(path));
            File.Copy(path, p); return p;
        }
        static string TempCopyName() { return System.IO.Path.Combine(System.IO.Path.GetTempPath(), "xlcapture-undo-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".mp4"); }
        // a copy the player has only just let go of may not delete at once: it is tried again later, and copies left by a run that ended suddenly go after a day
        static readonly List<string> leftOver = new List<string>();
        internal static void TryDelete(string p) { try { if (p != null && File.Exists(p)) File.Delete(p); } catch { lock (leftOver) if (!leftOver.Contains(p)) leftOver.Add(p); } }
        static void Tidy()
        {
            lock (leftOver) for (int i = leftOver.Count - 1; i >= 0; i--) { try { if (File.Exists(leftOver[i])) File.Delete(leftOver[i]); leftOver.RemoveAt(i); } catch { } }
        }
        static VideoView()
        {
            try { foreach (var f in Directory.GetFiles(System.IO.Path.GetTempPath(), "xlcapture-*.mp4")) if (File.GetLastWriteTime(f) < DateTime.Now.AddDays(-1)) try { File.Delete(f); } catch { } } catch { }
            Application.ApplicationExit += delegate { Tidy(); };
        }
        static string Free(string p)
        {
            string dir = System.IO.Path.GetDirectoryName(p), name = System.IO.Path.GetFileNameWithoutExtension(p), ext = System.IO.Path.GetExtension(p); int n = 1;
            while (File.Exists(p)) p = System.IO.Path.Combine(dir, name + " " + (++n) + ext);
            return p;
        }
        void ClearHistory() { foreach (var v in undo) TryDelete(v.File); foreach (var v in redo) TryDelete(v.File); undo.Clear(); redo.Clear(); edits.Clear(); if (doc != null) { doc.Objs = new List<Obj>(); doc.ClearHistory(); } if (canvas != null) canvas.ClearSelection(); if (HistoryChanged != null) HistoryChanged(); }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { tick.Dispose(); try { CloseShown(); } catch { } ClearHistory(); if (frame != null && doc != null && !ReferenceEquals(doc.Base, frame)) frame.Dispose(); }
            base.Dispose(disposing);
        }

        // ------------------------------------------------------------ add videos
        void AddVideos()
        {
            if (!opened || busy) return;
            var m = new ContextMenuStrip { Renderer = new ThemeRenderer(), Font = Theme.Body(9.5f) };
            m.Items.Add("From the XL-Capture library...", Icons.Get(Ic.Library, Dpi.S(18), Theme.Ink), delegate { AddFromLibrary(); });
            m.Items.Add("From this computer...", Icons.Get(Ic.Folder, Dpi.S(18), Theme.Ink), delegate { AddFromComputer(); });
            m.Show(addTile, new Point(Dpi.S(16), Dpi.S(16)));
        }
        void AddFromLibrary()
        {
            using (var d = new LibraryVideoPicker(Path)) { if (d.ShowDialog(FindForm()) != DialogResult.OK || d.Chosen.Count == 0) return; ArrangeAndJoin(d.Chosen); }
        }
        void AddFromComputer()
        {
            using (var d = new OpenFileDialog { Title = "Add videos", Multiselect = true, InitialDirectory = Settings.Folder, Filter = "Videos|*.mp4;*.m4v;*.mov;*.wmv;*.avi|All files|*.*" })
                if (d.ShowDialog(FindForm()) == DialogResult.OK && d.FileNames.Length > 0) ArrangeAndJoin(d.FileNames.ToList());
        }
        // a list of the videos, this one first, to put in order before they are joined
        void ArrangeAndJoin(List<string> added)
        {
            using (var f = new CombineForm(Path, dur, added)) { if (f.ShowDialog(FindForm()) == DialogResult.OK && f.Order.Count >= 2) Combine(f.Order); }
        }

        // ------------------------------------------------------------ frames and files
        // leave the marks off the video
        public void DiscardMarks() { if (doc == null) return; doc.Objs = new List<Obj>(); doc.ClearHistory(); if (canvas != null) canvas.ClearSelection(); RefreshLines(); }
        // the frame under the pointer as it shows on the canvas (with the marks that show at that moment)
        public void CopyFrame() { if (!opened || doc == null) return; Pause(); try { using (var b = doc.Render()) Clipboard.SetImage(b); Say("Frame at " + Fmt(Pos) + " copied."); } catch (Exception ex) { Say(ex.Message); } }
        public void FrameAsPicture()
        {
            if (!opened || doc == null) return; Pause();
            string name = System.IO.Path.GetFileNameWithoutExtension(Path) + " frame " + Fmt(Pos).Replace(':', '.');
            var b = doc.Render(); if (FrameToEditor != null) FrameToEditor(b, name); else b.Dispose();
        }
        void OpenOutside() { try { Process.Start(Path); } catch (Exception ex) { Say(ex.Message); } }
        void SaveCopy()
        {
            if (Path == null) return;
            using (var d = new SaveFileDialog { InitialDirectory = System.IO.Path.GetDirectoryName(Path), FileName = System.IO.Path.GetFileNameWithoutExtension(Path) + " copy" + System.IO.Path.GetExtension(Path), Filter = "Video|*" + System.IO.Path.GetExtension(Path) })
            {
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                try { File.Copy(Path, d.FileName, true); LibraryStore.Touch(d.FileName); Say("Saved " + d.FileName); if (FileChanged != null) FileChanged(); } catch (Exception ex) { Say("Could not save: " + ex.Message); }
            }
        }
        ToolStripItem[] shareItems;
        // what the Share button offers while a video is open
        public ToolStripItem[] ShareItems
        {
            get
            {
                if (shareItems != null) return shareItems;
                Func<string, Ic, Action, ToolStripMenuItem> mi = delegate(string text, Ic icon, Action a) { var it = new ToolStripMenuItem(text, Icons.Get(icon, Dpi.S(18), Theme.Ink)); it.Click += delegate { a(); }; return it; };
                shareItems = new ToolStripItem[]
                {
                    mi("Save a copy...", Ic.Save, SaveCopy),
                    mi("Frame as a picture to edit", Ic.Image, FrameAsPicture),
                    mi("Copy this frame", Ic.Copy, CopyFrame),
                    mi("Put the shapes and blurs on the video now", Ic.Shape, delegate { BakeMarks(); }),
                    new ToolStripSeparator(),
                    mi("Open in video player", Ic.Video, OpenOutside),
                    mi("Show in folder", Ic.Folder, delegate { if (Path != null) Process.Start("explorer.exe", "/select,\"" + Path + "\""); }),
                };
                return shareItems;
            }
        }
    }

    // The white card that holds the player's controls (the same card as the capture window's), with a rule before the Add videos area.
    class PlayerCard : Card
    {
        readonly int addW;
        public PlayerCard(int addW) { this.addW = addW; }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var p = new Pen(Theme.Rule)) e.Graphics.DrawLine(p, Width - addW, Dpi.S(14), Width - addW, Height - Dpi.S(14));
        }
    }

    // A round button: white with a thin edge, the icon inside (Snagit's transport buttons). Pressed shows it as chosen.
    class RoundBtn : Button
    {
        public Ic Icon; public bool Pressed; bool hover, down; readonly float iconK;
        public RoundBtn(Ic icon, int size, float iconK = 0.46f)
        {
            Icon = icon; this.iconK = iconK; Size = Dpi.S(size, size); FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; Cursor = Theme.Hand; UseVisualStyleBackColor = false; TabStop = true; UseMnemonic = false;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            Theme.Backdrop(g, Parent != null ? Parent.BackColor : Color.White, ClientRectangle);
            var r = new RectangleF(1, 1, Width - 3, Height - 3);
            Color fill = !Enabled ? Theme.White : Pressed ? Theme.AccentTint : down ? Theme.Press : hover ? Theme.Hover : Theme.White;
            Color line = !Enabled ? Theme.Rule : Pressed ? Theme.Accent : hover || down ? Theme.Mist : Theme.Line;
            Color ink = !Enabled ? Theme.Mist : Pressed ? Theme.AccentDark : Theme.Ink;
            using (var b = new SolidBrush(fill)) g.FillEllipse(b, r);
            using (var p = new Pen(line, 1f)) g.DrawEllipse(p, r);
            if (Focused && ShowFocusCues) using (var p = new Pen(Theme.Accent, Dpi.F(1.5f))) g.DrawEllipse(p, r.X + 2.5f, r.Y + 2.5f, r.Width - 5, r.Height - 5);
            int s = (int)(Math.Min(Width, Height) * iconK * 1.25f);
            Icons.Draw(g, Icon, new RectangleF((Width - s) / 2f, (Height - s) / 2f, s, s), ink);
        }
    }

    // The Add videos area on the right of the card: an accent tile with a film and a plus, and its name under it.
    class AddTile : Button
    {
        bool hover, down;
        public AddTile()
        {
            FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; Cursor = Theme.Hand; UseVisualStyleBackColor = false; TabStop = true; UseMnemonic = false;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.Clear(down ? Theme.Press : hover && Enabled ? Theme.AccentTint : Theme.White);
            int tw = Dpi.S(96), th = Dpi.S(78), gap = Dpi.S(10), lh = Dpi.S(24), total = th + gap + lh, y0 = Math.Max(Dpi.S(8), (Height - total) / 2);
            var tile = new RectangleF((Width - tw) / 2f + 0.5f, y0, tw, th);
            using (var gp = Theme.RoundRect(tile, Dpi.F(10))) using (var b = new SolidBrush(Enabled ? (hover || down ? Theme.AccentDark : Theme.Accent) : Theme.Mist)) g.FillPath(b, gp);
            int s = Dpi.S(52); Icons.Draw(g, Ic.AddVideo, new RectangleF(tile.X + (tw - s) / 2f, tile.Y + (th - s) / 2f, s, s), Color.White);
            using (var f = Theme.Semi(11f)) TextRenderer.DrawText(g, "Add videos", f, new Rectangle(0, y0 + th + gap, Width, lh), Enabled ? Theme.Ink : Theme.Mist, TextFormatFlags.NoPadding | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            if (Focused && ShowFocusCues) using (var p = new Pen(Theme.Accent, Dpi.F(1.5f))) g.DrawRectangle(p, 3, 3, Width - 7, Height - 7);
        }
    }

    // The timeline, as Snagit draws it: a plain track, the pointer above it (drag it, or click the track, to move), and the time at each end. While cutting, a green
    // marker (where the part starts) and a red marker (where it ends) sit on the track with the part between them shaded.
    class TrimTimeline : Control
    {
        public double Duration, Position, In, Out, MinGap = 0.15; public bool Cutting;
        public bool RangeMode, RangeVisible = true, ShowPointer, MarkerLabels;      // RangeMode: only choosing a range: a click moves the nearer marker (when RangeVisible), and the pointer shows only with ShowPointer
        public List<EditMark> Edits;      // lines for the changes made to the video
        readonly ToolTip editTip = new ToolTip(); string lastTip = "";
        bool Markers { get { return Cutting || (RangeMode && RangeVisible); } }
        public event Action<double> Seek; public event Action ScrubStart, ScrubEnd, RangeChanged;
        int drag, hover;       // 0 nothing, 1 the green marker, 2 the red marker, 3 the pointer
        public TrimTimeline()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.White; AccessibleName = "Timeline"; AccessibleRole = AccessibleRole.Slider;
        }
        public bool HasSelection { get { return Duration > 0 && (In > 0.02 || Out < Duration - 0.02); } }
        public void Reset() { Duration = Position = In = Out = 0; Cutting = false; Invalidate(); }      // (the lines for earlier changes stay: they are the view's)
        public void SetIn(double t) { In = Math.Max(0, Math.Min(t, Out - MinGap)); Invalidate(); if (RangeChanged != null) RangeChanged(); }
        public void SetOut(double t) { Out = Math.Min(Duration, Math.Max(t, In + MinGap)); Invalidate(); if (RangeChanged != null) RangeChanged(); }
        int HW { get { return Dpi.S(20); } }                 // a marker's width: it hangs outside the part it marks
        int Pad { get { return Dpi.S(26); } }                // room at each end for a marker at 0 or at the end
        Rectangle Track { get { return new Rectangle(Pad, Dpi.S(46), Math.Max(10, Width - 2 * Pad), Dpi.S(12)); } }
        float X(double t) { var r = Track; return r.X + (float)(Duration <= 0 ? 0 : Math.Max(0, Math.Min(1, t / Duration)) * r.Width); }
        double T(int x) { var r = Track; return Duration <= 0 ? 0 : Math.Max(0, Math.Min(Duration, (x - r.X) / (double)r.Width * Duration)); }
        Rectangle HandleRect(bool green) { var r = Track; float x = X(green ? In : Out); int h = Dpi.S(38); return new Rectangle((int)(green ? x - HW : x), r.Y + r.Height / 2 - h / 2, HW, h); }
        int Hit(Point p)
        {
            if (Duration <= 0) return 0;
            if (Markers)
            {
                var gr = HandleRect(true); gr.Inflate(Dpi.S(3), Dpi.S(2)); var rr = HandleRect(false); rr.Inflate(Dpi.S(3), Dpi.S(2));
                if (gr.Contains(p)) return 1; if (rr.Contains(p)) return 2;
            }
            if (!RangeMode && p.Y < Track.Y && Math.Abs(p.X - X(Position)) <= Dpi.S(11)) return 3;
            return 0;
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e); if (e.Button != MouseButtons.Left || Duration <= 0 || !Enabled) return;
            drag = Hit(e.Location);
            if (RangeMode)
            {
                if (!RangeVisible) { drag = 0; return; }
                if (drag == 0) { double t = T(e.X); drag = Math.Abs(t - In) <= Math.Abs(t - Out) ? 1 : 2; if (drag == 1) SetIn(t); else SetOut(t); }
                Capture = true; Invalidate(); return;
            }
            if (drag == 0 || drag == 3) { drag = 3; if (ScrubStart != null) ScrubStart(); if (Seek != null) Seek(T(e.X)); }
            Capture = true; Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (drag == 1) SetIn(T(e.X));
            else if (drag == 2) SetOut(T(e.X));
            else if (drag == 3) { if (Seek != null) Seek(T(e.X)); }
            else
            {
                int h = Hit(e.Location); if (h != hover) { hover = h; Invalidate(); } Cursor = h == 1 || h == 2 ? Cursors.SizeWE : Theme.Hand;
                string tip = ""; var r = Track;
                if (h == 0 && Edits != null && e.Y >= r.Y - Dpi.S(14) && e.Y <= r.Bottom + Dpi.S(14)) foreach (var ed in Edits.ToArray()) if (Math.Abs(e.X - X(ed.Time)) <= Dpi.S(5) || (ed.End > ed.Time + 0.05 && e.X >= X(ed.Time) && e.X <= X(ed.End) && e.Y > r.Bottom)) { tip = ed.Tip; break; }
                if (tip != lastTip) { lastTip = tip; editTip.SetToolTip(this, tip); }
            }
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e); int was = drag; drag = 0; Capture = false; Invalidate();
            if (was == 3 && ScrubEnd != null) ScrubEnd();
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (hover != 0) { hover = 0; Invalidate(); } }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit; g.Clear(BackColor);
            var r = Track; float rad = r.Height / 2f;
            float xp = X(Position);
            using (var path = Theme.RoundRect(r, rad))
            {
                using (var b = new SolidBrush(Theme.Rule)) g.FillPath(b, path);
                var keep = g.Clip; g.SetClip(path, CombineMode.Intersect);
                if (Duration > 0)
                {
                    if (!RangeMode) using (var b = new SolidBrush(Enabled ? Theme.AccentSoft : Theme.Rule)) g.FillRectangle(b, r.X, r.Y, xp - r.X, r.Height);            // what has played
                    if (Markers) using (var b = new SolidBrush(RangeMode ? Theme.AccentSoft : Color.FromArgb(64, Theme.Ink))) g.FillRectangle(b, X(In), r.Y, X(Out) - X(In), r.Height);   // the part between the markers
                }
                g.Clip = keep;
            }
            var flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
            int ty = r.Bottom + Dpi.S(RangeMode ? 8 : 14);
            using (var f = Theme.Semi(10f))
            {
                TextRenderer.DrawText(g, VideoView.Fmt(RangeMode ? 0 : Position), f, new Rectangle(Pad - Dpi.S(2), ty, Dpi.S(100), Dpi.S(20)), RangeMode ? Theme.Slate : Enabled ? Theme.Ink : Theme.Mist, flags | TextFormatFlags.Left);
                TextRenderer.DrawText(g, VideoView.Fmt(Duration), f, new Rectangle(Width - Pad - Dpi.S(98), ty, Dpi.S(100), Dpi.S(20)), RangeMode ? Theme.Slate : Enabled ? Theme.Ink : Theme.Mist, flags | TextFormatFlags.Right);
            }
            if (Duration <= 0) return;
            DrawEdits(g, r);
            if (Markers) { DrawMarker(g, HandleRect(true), true, Theme.Ok, drag == 1 || hover == 1); DrawMarker(g, HandleRect(false), false, Theme.Mark, drag == 2 || hover == 2); }
            if (RangeMode && RangeVisible)
            {
                // when each marker is, above it: green's time ends at its marker, red's begins at its marker, and they are kept apart
                using (var f = Theme.Semi(10f))
                {
                    string si = VideoView.Fmt(In), so = VideoView.Fmt(Out); int y = Dpi.S(14);
                    var szi = TextRenderer.MeasureText(g, si, f, Size.Empty, flags); var szo = TextRenderer.MeasureText(g, so, f, Size.Empty, flags);
                    int li = (int)Math.Max(0, Math.Min(Width - szi.Width, X(In) - HW / 2f - szi.Width / 2f)), lo = (int)Math.Max(0, Math.Min(Width - szo.Width, X(Out) + HW / 2f - szo.Width / 2f));
                    if (lo < li + szi.Width + Dpi.S(10)) lo = Math.Min(Width - szo.Width, li + szi.Width + Dpi.S(10));
                    TextRenderer.DrawText(g, si, f, new Point(li, y), Theme.Ok, flags); TextRenderer.DrawText(g, so, f, new Point(lo, y), Theme.Mark, flags);
                }
            }
            if (MarkerLabels && Markers && !RangeMode)
            {
                // when a mark shows, under its markers: green's time ends at its marker, red's begins at its marker
                using (var f = Theme.Semi(10f))
                {
                    string si = VideoView.Fmt(In), so = VideoView.Fmt(Out); int y = r.Bottom + Dpi.S(14);
                    var szi = TextRenderer.MeasureText(g, si, f, Size.Empty, flags); var szo = TextRenderer.MeasureText(g, so, f, Size.Empty, flags);
                    int li = (int)Math.Max(0, Math.Min(Width - szi.Width, X(In) - HW / 2f - szi.Width / 2f)), lo = (int)Math.Max(0, Math.Min(Width - szo.Width, X(Out) + HW / 2f - szo.Width / 2f));
                    if (lo < li + szi.Width + Dpi.S(10)) lo = Math.Min(Width - szo.Width, li + szi.Width + Dpi.S(10));
                    using (var bg = new SolidBrush(BackColor)) { g.FillRectangle(bg, li - 2, y - 1, szi.Width + 4, szi.Height + 2); g.FillRectangle(bg, lo - 2, y - 1, szo.Width + 4, szo.Height + 2); }
                    TextRenderer.DrawText(g, si, f, new Point(li, y), Theme.Ok, flags); TextRenderer.DrawText(g, so, f, new Point(lo, y), Theme.Mark, flags);
                }
            }
            if (!RangeMode || ShowPointer) DrawPointer(g, xp, r);
        }
        // a line down through the track where a change was made (a bar under it for as long as marks show): amber for a cut, teal for marks, grey for a join
        void DrawEdits(Graphics g, Rectangle r)
        {
            if (Edits == null) return;
            foreach (var ed in Edits.ToArray())
            {
                Color c = ed.Kind == "cut" ? Theme.Warn : ed.Kind == "marks" ? Theme.Accent : Theme.Slate; float x = X(ed.Time);
                if (ed.End > ed.Time + 0.05) using (var b = new SolidBrush(Color.FromArgb(190, c))) g.FillRectangle(b, x, r.Bottom + Dpi.F(4), Math.Max(2, X(ed.End) - x), Dpi.F(3));
                using (var p = new Pen(c, Dpi.F(2))) g.DrawLine(p, x, r.Y - Dpi.F(9), x, r.Bottom + Dpi.F(9));
                using (var b = new SolidBrush(c)) g.FillEllipse(b, x - Dpi.F(3.5f), r.Y - Dpi.F(13), Dpi.F(7), Dpi.F(7));
            }
        }
        // the pointer: a white pin above the track, its point on the track, and a line through it so the exact place can be read
        void DrawPointer(Graphics g, float x, Rectangle r)
        {
            float w = Dpi.F(20), top = Dpi.F(8), body = Dpi.F(20), tip = r.Y + Dpi.F(2);
            using (var p = new Pen(Theme.Ink, Dpi.F(2))) g.DrawLine(p, x, tip, x, r.Bottom + Dpi.F(3));
            using (var gp = new GraphicsPath())
            {
                float rad = Dpi.F(5);
                gp.AddArc(x - w / 2, top, rad * 2, rad * 2, 180, 90); gp.AddArc(x + w / 2 - rad * 2, top, rad * 2, rad * 2, 270, 90);
                gp.AddLine(x + w / 2, top + rad, x + w / 2, top + body - Dpi.F(2)); gp.AddLine(x + w / 2, top + body - Dpi.F(2), x, tip); gp.AddLine(x, tip, x - w / 2, top + body - Dpi.F(2)); gp.AddLine(x - w / 2, top + body - Dpi.F(2), x - w / 2, top + rad);
                gp.CloseFigure();
                using (var b = new SolidBrush(Color.White)) g.FillPath(b, gp);
                using (var p = new Pen(drag == 3 ? Theme.Slate : Theme.Mist, 1f)) g.DrawPath(p, gp);
                using (var p = new Pen(Theme.Line, 1f)) { g.DrawLine(p, x - Dpi.F(3), top + Dpi.F(6), x - Dpi.F(3), top + Dpi.F(13)); g.DrawLine(p, x + Dpi.F(3), top + Dpi.F(6), x + Dpi.F(3), top + Dpi.F(13)); }
            }
        }
        // a marker: a coloured tab hanging outside the part it marks, rounded on the outside, with two grip lines
        static void DrawMarker(Graphics g, Rectangle h, bool left, Color tone, bool hot)
        {
            float rad = Dpi.F(6);
            using (var gp = new GraphicsPath())
            {
                if (left) { gp.AddArc(h.X, h.Y, rad * 2, rad * 2, 180, 90); gp.AddLine(h.X + rad, h.Y, h.Right, h.Y); gp.AddLine(h.Right, h.Bottom, h.X + rad, h.Bottom); gp.AddArc(h.X, h.Bottom - rad * 2, rad * 2, rad * 2, 90, 90); }
                else { gp.AddLine(h.X, h.Y, h.Right - rad, h.Y); gp.AddArc(h.Right - rad * 2, h.Y, rad * 2, rad * 2, 270, 90); gp.AddArc(h.Right - rad * 2, h.Bottom - rad * 2, rad * 2, rad * 2, 0, 90); gp.AddLine(h.Right - rad, h.Bottom, h.X, h.Bottom); }
                gp.CloseFigure();
                using (var b = new SolidBrush(hot ? Theme.Mix(tone, Color.Black, 0.18f) : tone)) g.FillPath(b, gp);
            }
            float cx = h.X + h.Width / 2f, cy = h.Y + h.Height / 2f;
            using (var p = new Pen(Color.White, Dpi.F(1.6f))) { g.DrawLine(p, cx - Dpi.F(2.5f), cy - Dpi.F(7), cx - Dpi.F(2.5f), cy + Dpi.F(7)); g.DrawLine(p, cx + Dpi.F(2.5f), cy - Dpi.F(7), cx + Dpi.F(2.5f), cy + Dpi.F(7)); }
        }
    }
}
