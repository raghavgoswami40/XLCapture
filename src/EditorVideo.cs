// The editor showing a video: opened straight after a recording stops, or from the tray, the library or Video > Open. It takes the centre like a session does.
using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace SnapLite
{
    partial class EditorForm
    {
        bool videoMode, annotating; VideoView videoView; Session vsess, beforeVideo;
        public static void ShowVideo(string path) { ShowEditor(); Main.OpenVideo(path); }
        // the recording is still being saved: the editor opens at once and says so; ShowVideo then fills it in
        public static void ShowVideoSaving() { ShowEditor(); Main.OpenVideoSaving(); }
        public static void SavingText(string text) { if (Main != null && !Main.IsDisposed && Main.videoView != null) Main.videoView.SavingText(text); }
        // saving failed: back to what the editor showed
        public static void EndVideoSaving() { if (Main != null && !Main.IsDisposed && Main.videoMode && Main.videoView != null && Main.videoView.Saving) Main.SetVideoMode(false); }
        VideoView MakeVideoView()
        {
            if (videoView != null) return videoView;
            videoView = new VideoView { Dock = DockStyle.Fill, Visible = false };
            // the video is shown on a canvas like a picture's, so that every picture tool works on it
            vsess = NewSession(new Doc(new System.Drawing.Bitmap(2, 2)) { Name = "Video" });
            videoView.Attach(vsess.Doc, vsess.Canvas);
            videoView.Message += Info;
            videoView.FileChanged += delegate { RecentTray.Forget(videoView.Path); RefreshTray(); UpdateSessionLabel(); };
            videoView.HistoryChanged += delegate { SyncHistoryButtons(); };
            videoView.AnnotateChanged += delegate(bool on) { OnVideoAnnotate(on); };
            videoView.EditRequested += delegate { EditInVideoEditor(); };
            videoView.FrameToEditor += delegate(System.Drawing.Bitmap b, string name) { OpenDoc(new Doc(b) { Name = name, Dirty = true }); Info("The frame is open as a picture. The video is in the recent tray."); };
            center.Controls.Add(videoView); return videoView;
        }
        public void OpenVideoSaving()
        {
            if (sessionMode) { if (!LeaveSession()) return; SetSessionMode(false); }
            if (videoMode && !LeaveVideo()) return;
            if (libraryMode) SetMode(false);
            MakeVideoView().ShowSaving("Saving your recording...");
            SetVideoMode(true);
            tray.CurrentDoc = null; tray.CurrentPath = null; tray.Invalidate();
            Info("Your recording is being saved. It opens here as soon as it is ready."); Activate();
        }
        public void OpenVideo(string path)
        {
            // a GIF opens as a picture, as it always has
            if (path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase)) { try { OpenDoc(LoadAny(path)); } catch (Exception ex) { Info("Could not open " + Path.GetFileName(path) + ": " + ex.Message); } return; }
            if (sessionMode) { if (!LeaveSession()) return; SetSessionMode(false); }
            if (videoMode && videoView != null && videoView.Path != null && !Same(videoView.Path, path) && !LeaveVideo()) return;
            if (libraryMode) SetMode(false);
            MakeVideoView().Load(path); vsess.Doc.Name = Path.GetFileNameWithoutExtension(path); vsess.Doc.Path = path;
            SetVideoMode(true);
            tray.CurrentDoc = null; tray.CurrentPath = path; tray.Invalidate(); tray.ScrollToCurrent();
            Info("Space plays. Shape draws on the video. The scissors cut. Add videos joins more.");
            Activate(); videoView.Focus();
        }
        // The Shape button (or the Video menu): the tools above switch on and the canvas takes the mouse. Whatever is drawn shows over the video for the part set by the
        // green and red markers on the timeline, and plays with it.
        void OnVideoAnnotate(bool on)
        {
            annotating = on; SyncRibbonEnabled(); ApplyRight();
            if (on) { showEffects = false; SelectTool(Tool.Shape); RebuildRight(); Info("Draw on the video. Click a mark to set when it shows with the green and red markers on the timeline. Play to see how it looks."); }
            else { if (canvas != null) canvas.SetTool(Tool.Select); Info("The marks stay on the video. Press Shape to draw more."); }
            SyncHistoryButtons();
        }
        void DrawOnVideo(Tool tool)
        {
            if (!videoMode || videoView == null || videoView.Path == null) { Info("Open a video first, then draw on it."); return; }
            videoView.SetAnnotating(true); if (annotating) SelectTool(tool);
        }
        // the tools above are for pictures; on a video they draw (Fill, the raster selections, Crop, Cut Out and the like change the picture's pixels, which are the video's)
        void SyncRibbonEnabled()
        {
            bool tools = !libraryMode && !sessionMode && (!videoMode || annotating);
            foreach (ToolStripItem it in ribbon.Items) if (it != modeEditor && it != modeLibrary && !(it.Text == "Capture") && !(it.Text == "Create") && !(it is ToolStripSeparator) && it != spacer) it.Enabled = tools;
            bool limited = videoMode && annotating;
            if (toolBtns.ContainsKey(Tool.Fill)) toolBtns[Tool.Fill].Enabled = tools && !limited;
            if (toolBtns.ContainsKey(Tool.SelRect)) toolBtns[Tool.SelRect].Enabled = tools && !limited;
            var pixelTools = new[] { Tool.Crop, Tool.Cut, Tool.SmartMove, Tool.SelEllipse, Tool.Lasso, Tool.Wand, Tool.Magnify, Tool.Spotlight };
            foreach (ToolStripItem it in moreBtn.DropDownItems) { bool px = limited && (pixelTools.Any(t => NameOf(t) == it.Text) || it.Text == "Grab text (OCR)"); it.Enabled = !px; }
            foreach (ToolStripItem it in menu.Items) if (it.Text == "&Image") it.Enabled = !videoMode;
            ShowPictureTools();
            if (videoMode) SyncHistoryButtons();
        }
        // Undo and Redo: while drawing, the marks' own history first; then the video's (cuts, joins and the like)
        void UndoVideoStep() { if (annotating && Doc != null && Doc.CanUndo) { Doc.Undo(); canvas.Sel.Clear(); OnSelectionChanged(); } else videoView.UndoEdit(); }
        void RedoVideoStep() { if (annotating && Doc != null && Doc.CanRedo) { Doc.Redo(); canvas.Sel.Clear(); OnSelectionChanged(); } else videoView.RedoEdit(); }
        // Leaving a video that has shapes or blurs not yet on it: ask. false = stay.
        bool LeaveVideo()
        {
            if (!videoMode || videoView == null || !videoView.HasMarks) return true;
            var r = MessageBox.Show(this, "Put the shapes and blurs on the video before leaving it?\n\nYes puts them on the video (it takes about as long as the video is long). No leaves them off.", "XL-Capture Editor", MessageBoxButtons.YesNoCancel);
            if (r == DialogResult.Cancel) return false;
            if (r == DialogResult.No) { videoView.DiscardMarks(); return true; }
            return BakeAndWait();
        }
        bool BakeAndWait()
        {
            if (!videoView.BakeMarks()) return false;
            using (var f = new BusyForm("Putting the shapes and blurs on the video...", delegate { return !videoView.Busy; }, delegate { return videoView.LastMessage; })) f.ShowDialog(this);
            return !videoView.HasMarks;
        }
        void SetVideoMode(bool on)
        {
            if (!on && !videoMode) return;
            videoMode = on;
            if (on) { if (!ReferenceEquals(cur, vsess)) beforeVideo = cur; cur = vsess; }
            else
            {
                if (videoView != null) { videoView.SetAnnotating(false); videoView.Unload(); }      // stops playing and lets go of the file
                cur = beforeVideo != null && sessions.Contains(beforeVideo) ? beforeVideo : sessions.LastOrDefault(); beforeVideo = null; annotating = false;
            }
            if (videoView != null) { videoView.Visible = on; if (on) videoView.BringToFront(); }
            modeEditor.Checked = !libraryMode; modeLibrary.Checked = libraryMode;
            scroller.Visible = !on && !libraryMode && !sessionMode && cur != null; empty.Visible = !on && !libraryMode && !sessionMode && cur == null;
            SyncRibbonEnabled();
            shareBtn.Enabled = copyAllBtn.Enabled = !libraryMode;
            SwapShare(on ? "video" : "image");
            if (on) SyncHistoryButtons();
            ApplyRight(); ApplyTray();
            Text = on ? (videoView.Path == null ? "Saving your recording" : Path.GetFileNameWithoutExtension(videoView.Path)) + " - XL-Capture Editor" : TitleText();
            UpdateSessionLabel();
            if (!on) { tray.CurrentDoc = Doc; tray.CurrentPath = Doc == null ? null : (Doc.ProjectPath ?? Doc.Path); tray.Invalidate(); RebuildRight(); UpdateStatus(); }
        }
        bool IsOpenVideo(string path) { return videoMode && videoView != null && Same(videoView.Path, path); }
        // the open video in the video editor; shapes and blurs not yet on it are put on it (or left off) first, as when leaving it
        void EditInVideoEditor()
        {
            if (!videoMode || videoView == null || videoView.Path == null) { Info("Open a video first."); return; }
            if (videoView.Busy) { Info("One moment: the video is still being changed."); return; }
            var path = videoView.Path; if (!LeaveVideo()) return;
            VideoEditorForm.OpenVideo(path);
        }
    }

    // A small modal "please wait" while something runs in the background (putting the shapes and blurs on a video before leaving it). It closes itself when done() is true.
    class BusyForm : DpiForm
    {
        readonly Timer t = new Timer { Interval = 150 }; readonly Func<bool> done; readonly Func<string> text; readonly Label label;
        public BusyForm(string title, Func<bool> done, Func<string> text)
        {
            DesignPixels = true; this.done = done; this.text = text;
            Text = "XL-Capture Editor"; Icon = AppIcon.Get(); BackColor = Theme.Sheet; ForeColor = Theme.Ink; Font = Theme.Body(9f); FormBorderStyle = FormBorderStyle.FixedDialog; ControlBox = false; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent; AutoScaleDimensions = new System.Drawing.SizeF(96f, 96f); AutoScaleMode = AutoScaleMode.Dpi; ClientSize = new System.Drawing.Size(520, 130);
            Controls.Add(new Label { Text = title, Location = new System.Drawing.Point(20, 18), Size = new System.Drawing.Size(480, 26), Font = Theme.Semi(11f) });
            label = new Label { Text = "One moment...", Location = new System.Drawing.Point(20, 52), Size = new System.Drawing.Size(480, 22), ForeColor = Theme.Slate, Font = Theme.Body(10f), AccessibleRole = AccessibleRole.StatusBar }; Controls.Add(label);
            Controls.Add(new ProgressBar { Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 30, Location = new System.Drawing.Point(20, 86), Size = new System.Drawing.Size(480, 14) });
            t.Tick += delegate { string m = this.text(); if (!string.IsNullOrEmpty(m)) label.Text = m; if (this.done()) { t.Stop(); Close(); } };
            Shown += delegate { t.Start(); }; FormClosed += delegate { t.Dispose(); };
        }
    }
}
