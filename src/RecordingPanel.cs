// A session recorded without a procedure, on another monitor when there is one: the step count (the one big thing), the last step, Pause and Stop.
// Like the recording bar it never takes focus and is kept out of every screenshot.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SnapLite
{
    class RecordingPanel : Form
    {
        public static int? PreviewSteps; public static string PreviewLast;     // for the pictures the checks take
        readonly FlatButton pause, stop; readonly Timer blink = new Timer { Interval = 600 }; bool on = true;
        public RecordingPanel(Screen screen)
        {
            Text = "Recording"; FormBorderStyle = FormBorderStyle.FixedToolWindow; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual; BackColor = Theme.Charcoal; DoubleBuffered = true;
            ClientSize = Dpi.S(360, 376);
            // laid out in the startup scale; Windows stretches it to this monitor's, so the monitor's work area is measured in layout pixels
            var wa = Dpi.WorkAreaV(screen);
            Location = new Point(wa.Right - Width - Dpi.S(12), wa.Y + Dpi.S(12));
            var swap = new FlatButton("Switch window", false) { Location = new Point(Dpi.S(24), Dpi.S(212)), Size = Dpi.S(312, 40), Icon = Ic.Fit, OnDark = true };
            swap.FlatAppearance.BorderColor = Theme.Slate; swap.FlatAppearance.MouseOverBackColor = Theme.Slate; swap.Click += delegate { SessionRecorder.SwitchWindow(); };
            pause = new FlatButton("Pause", false) { Location = new Point(Dpi.S(24), Dpi.S(264)), Size = Dpi.S(150, 40), Icon = Ic.Pause, OnDark = true };
            pause.FlatAppearance.BorderColor = Theme.Slate; pause.FlatAppearance.MouseOverBackColor = Theme.Slate;
            stop = new FlatButton("Stop", true) { Location = new Point(Dpi.S(186), Dpi.S(264)), Size = Dpi.S(150, 40), Icon = Ic.Stop, Tone = Theme.Mark };
            pause.Click += delegate { SessionRecorder.TogglePause(); }; stop.Click += delegate { SessionRecorder.Stop(); };
            var again = new FlatButton("Start again", false) { Location = new Point(Dpi.S(24), Dpi.S(316)), Size = Dpi.S(150, 40), Icon = Ic.Reset, OnDark = true };
            var cancel = new FlatButton("Cancel", false) { Location = new Point(Dpi.S(186), Dpi.S(316)), Size = Dpi.S(150, 40), Icon = Ic.Close, OnDark = true };
            again.Click += delegate { SessionRecorder.Restart(); }; cancel.Click += delegate { SessionRecorder.Cancel(); };
            var tip = new ToolTip { ShowAlways = true }; tip.SetToolTip(again, "Throw away the steps so far and start again"); tip.SetToolTip(cancel, "Throw this recording away: nothing is saved");
            Controls.AddRange(new Control[] { swap, pause, stop, again, cancel });
            blink.Tick += delegate { on = !on; Invalidate(new Rectangle(0, 0, Width, Dpi.S(56))); };
            Shown += delegate { if (Environment.GetEnvironmentVariable("XLC_SHOW_STATUS") == null) Native.ExcludeFromCapture(Handle); blink.Start(); Refresh2(); };      // the checks photograph it, so they ask for it to be visible
            FormClosed += delegate { blink.Dispose(); };
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000; return cp; } }
        public void Refresh2() { pause.Text = SessionRecorder.Paused ? "Resume" : "Pause"; pause.Icon = SessionRecorder.Paused ? Ic.Record : Ic.Pause; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            int steps = PreviewSteps ?? SessionRecorder.Count; string last = PreviewLast ?? SessionRecorder.LastStep; bool paused = SessionRecorder.Paused;
            // the state, with a dot that breathes while recording
            var dot = new RectangleF(Dpi.S(24), Dpi.S(26), Dpi.F(12), Dpi.F(12));
            using (var b = new SolidBrush(paused ? Theme.Mist : on ? Theme.Mark : Color.FromArgb(110, Theme.Mark))) g.FillEllipse(b, dot);
            using (var f = Theme.Body(10.5f)) TextRenderer.DrawText(g, paused ? "Paused" : "Recording", f, new Rectangle(Dpi.S(44), Dpi.S(20), Dpi.S(200), Dpi.S(24)), Color.White, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            // the step count
            string n = steps.ToString();
            using (var f = new Font(Theme.LabelFamily, Dpi.F(66f), FontStyle.Bold, GraphicsUnit.Pixel))
            {
                var sz = TextRenderer.MeasureText(g, n, f, new Size(2000, 200), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
                TextRenderer.DrawText(g, n, f, new Point(Dpi.S(20), Dpi.S(52)), Theme.Accent, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
                using (var f2 = Theme.Body(12f)) TextRenderer.DrawText(g, steps == 1 ? "step" : "steps", f2, new Point(Dpi.S(20) + sz.Width + Dpi.S(10), Dpi.S(52) + sz.Height - Dpi.S(34)), Theme.Mist, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            }
            // what was recorded last
            using (var p = new Pen(Theme.InkSoft)) g.DrawLine(p, Dpi.S(24), Dpi.S(150), Width - Dpi.S(24) - 16, Dpi.S(150));
            using (var f = Theme.Body(9.5f)) TextRenderer.DrawText(g, "Last step", f, new Point(Dpi.S(24), Dpi.S(160)), Theme.Slate, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            using (var f = Theme.Body(10.5f)) TextRenderer.DrawText(g, string.IsNullOrEmpty(last) ? "Nothing yet. Click in the window you are recording." : last, f, new Rectangle(Dpi.S(24), Dpi.S(180), ClientSize.Width - Dpi.S(48), Dpi.S(22)), string.IsNullOrEmpty(last) ? Theme.Mist : Color.White, TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        }
    }
}

namespace SnapLite
{
    // A video being recorded, with the controls on another monitor when there is one (as for a session): the time recorded (the one big thing), what is being
    // recorded, the microphone's level, Pause / Resume, Stop, Start again and Cancel. It never takes focus and is kept out of the video.
    class VideoPanel : Form
    {
        public static TimeSpan? PreviewTime;      // for the pictures the checks take
        readonly FlatButton pause, stop; readonly Timer tick = new Timer { Interval = 250 }; bool on = true; int blinkCount;
        public VideoPanel(Screen screen)
        {
            Text = "Recording video"; FormBorderStyle = FormBorderStyle.FixedToolWindow; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual; BackColor = Theme.Charcoal; DoubleBuffered = true;
            ClientSize = Dpi.S(360, 344);
            // laid out in the startup scale; Windows stretches it to this monitor's, so the monitor's work area is measured in layout pixels
            var wa = Dpi.WorkAreaV(screen);
            Location = new Point(wa.Right - Width - Dpi.S(12), wa.Y + Dpi.S(12));
            var tip = new ToolTip { ShowAlways = true };
            pause = new FlatButton("Pause", false) { Location = new Point(Dpi.S(24), Dpi.S(228)), Size = Dpi.S(150, 40), Icon = Ic.Pause, OnDark = true };
            stop = new FlatButton("Stop", true) { Location = new Point(Dpi.S(186), Dpi.S(228)), Size = Dpi.S(150, 40), Icon = Ic.Stop, Tone = Theme.Mark };
            pause.Click += delegate { Recorder.TogglePause(); }; stop.Click += delegate { Recorder.Stop(); };
            tip.SetToolTip(stop, "Stop and open the video in the editor");
            var again = new FlatButton("Start again", false) { Location = new Point(Dpi.S(24), Dpi.S(280)), Size = Dpi.S(150, 40), Icon = Ic.Reset, OnDark = true };
            var cancel = new FlatButton("Cancel", false) { Location = new Point(Dpi.S(186), Dpi.S(280)), Size = Dpi.S(150, 40), Icon = Ic.Close, OnDark = true };
            again.Click += delegate { Recorder.Restart(); }; cancel.Click += delegate { Recorder.Cancel(); };
            tip.SetToolTip(again, "Throw away what was recorded so far and start again from 00:00"); tip.SetToolTip(cancel, "Throw this recording away: nothing is saved");
            Controls.AddRange(new Control[] { pause, stop, again, cancel });
            // the time and the level change four times a second; the dot breathes at its own pace
            tick.Tick += delegate { if (++blinkCount % 3 == 0) on = !on; Invalidate(new Rectangle(0, 0, ClientSize.Width, Dpi.S(216))); };
            Shown += delegate { if (Environment.GetEnvironmentVariable("XLC_SHOW_STATUS") == null) Native.ExcludeFromCapture(Handle); tick.Start(); Refresh2(); };      // the checks photograph it, so they ask for it to be visible
            FormClosed += delegate { tick.Dispose(); };
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000; return cp; } }
        public void Refresh2() { pause.Text = Recorder.Paused ? "Resume" : "Pause"; pause.Icon = Recorder.Paused ? Ic.Play : Ic.Pause; pause.Invalidate(); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            bool paused = Recorder.Paused; var flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
            // the state, with a dot that breathes while recording
            var dot = new RectangleF(Dpi.S(24), Dpi.S(26), Dpi.F(12), Dpi.F(12));
            using (var b = new SolidBrush(paused ? Theme.Mist : on ? Theme.Mark : Color.FromArgb(110, Theme.Mark))) g.FillEllipse(b, dot);
            using (var f = Theme.Body(10.5f)) TextRenderer.DrawText(g, paused ? "Paused" : "Recording video", f, new Rectangle(Dpi.S(44), Dpi.S(20), Dpi.S(280), Dpi.S(24)), Color.White, flags);
            // the time recorded: white while it runs, grey while it waits
            string t = Recorder.Clock(PreviewTime ?? Recorder.Elapsed);
            using (var f = new Font(Theme.LabelFamily, Dpi.F(66f), FontStyle.Bold, GraphicsUnit.Pixel)) TextRenderer.DrawText(g, t, f, new Point(Dpi.S(20), Dpi.S(52)), paused ? Theme.Mist : Color.White, flags);
            // what is being recorded
            using (var p = new Pen(Theme.InkSoft)) g.DrawLine(p, Dpi.S(24), Dpi.S(148), ClientSize.Width - Dpi.S(24), Dpi.S(148));
            var a = PreviewTime.HasValue ? new Rectangle(0, 0, 1920, 1080) : Recorder.Area;
            string what = a.Width + " × " + a.Height + (Recorder.IsGif ? "  ·  GIF" : Recorder.HasMic || PreviewTime.HasValue ? "  ·  microphone on" : "  ·  no microphone");
            using (var f = Theme.Body(9.5f)) TextRenderer.DrawText(g, "Area", f, new Point(Dpi.S(24), Dpi.S(160)), Theme.Mist, flags);
            using (var f = Theme.Body(10.5f)) TextRenderer.DrawText(g, what, f, new Rectangle(Dpi.S(24), Dpi.S(180), ClientSize.Width - Dpi.S(48), Dpi.S(22)), Color.White, flags | TextFormatFlags.EndEllipsis);
            // the microphone's level, a thin bar that moves with the voice
            if (Recorder.HasMic || PreviewTime.HasValue)
            {
                var track = new RectangleF(Dpi.S(24), Dpi.S(206), ClientSize.Width - Dpi.S(48), Dpi.F(4));
                using (var b = new SolidBrush(Theme.InkSoft)) g.FillRectangle(b, track);
                float lv = PreviewTime.HasValue ? 0.42f : (float)Math.Min(1.0, Recorder.MicLevel / 12000.0);
                if (!paused) using (var b = new SolidBrush(Theme.Ok)) g.FillRectangle(b, track.X, track.Y, track.Width * lv, track.Height);
            }
        }
    }
}

namespace SnapLite
{
    // The countdown before a video starts, shown on the screen or window that will be recorded: an accent frame round the area (red means live, so not red yet)
    // and a dark badge in the middle with the seconds left. Click starts now, Esc cancels. Blocks until it ends; true = go ahead and record.
    class VideoCountdown : Form
    {
        int left; bool go; readonly Timer tick = new Timer { Interval = 1000 }, keys = new Timer { Interval = 40 }; readonly FrameForm frame;
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        public static bool Run(Rectangle area, int seconds)
        {
            bool ok;
            using (var f = new VideoCountdown(area, seconds)) { f.frame.Show(); f.ShowDialog(); ok = f.go; f.frame.Close(); }
            Application.DoEvents(); System.Threading.Thread.Sleep(220);      // the badge and the frame are off the screen before the first frame is taken
            return ok;
        }
        VideoCountdown(Rectangle area, int seconds)
        {
            left = seconds; frame = new FrameForm(area, Theme.Accent);
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual; BackColor = Theme.Ink; DoubleBuffered = true;
            // sized for the monitor it is on, and never more than most of a small area
            float k = Native.MonitorScale(Screen.FromRectangle(area));
            int size = (int)Math.Max(72 * k, Math.Min(168 * k, Math.Min(area.Width, area.Height) * 0.6f));
            Size = new Size(size, size); Location = new Point(area.X + (area.Width - size) / 2, area.Y + (area.Height - size) / 2);
            using (var gp = Theme.RoundRect(new RectangleF(0, 0, size, size), 14 * k)) Region = new Region(gp);
            Text = "Recording starts in " + left; AccessibleName = Text; AccessibleRole = AccessibleRole.Alert;
            tick.Tick += delegate { left--; if (left <= 0) { go = true; Close(); } else { Text = AccessibleName = "Recording starts in " + left; Invalidate(); } };
            keys.Tick += delegate { if ((GetAsyncKeyState(0x1B) & 0x8000) != 0) { go = false; Close(); } };
            Click += delegate { go = true; Close(); };
            Shown += delegate { tick.Start(); keys.Start(); };
            FormClosed += delegate { tick.Dispose(); keys.Dispose(); };
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x80; return cp; } }      // never takes focus from what is being recorded
        protected override void OnShown(EventArgs e) { base.OnShown(e); Cursor = Theme.Hand; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit; g.Clear(Theme.Ink);
            bool hint = Width >= (int)(140 * Native.MonitorScale(Screen.FromControl(this)));      // a small area gets the number alone
            var numArea = new Rectangle(0, 0, Width, hint ? (int)(Height * 0.68) : Height);
            using (var f = new Font(Theme.LabelFamily, Width * (hint ? 0.40f : 0.50f), FontStyle.Bold, GraphicsUnit.Pixel))
                TextRenderer.DrawText(g, left.ToString(), f, numArea, Color.White, TextFormatFlags.NoPadding | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            if (!hint) return;
            float k = Width / 168f;
            using (var f = new Font(Theme.LabelFamily, 11.5f * k, FontStyle.Regular, GraphicsUnit.Pixel))
            {
                TextRenderer.DrawText(g, "Click to start now", f, new Rectangle(0, (int)(Height * 0.70), Width, (int)(Height * 0.13)), Theme.Mist, TextFormatFlags.NoPadding | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
                TextRenderer.DrawText(g, "Esc to cancel", f, new Rectangle(0, (int)(Height * 0.83), Width, (int)(Height * 0.13)), Theme.Mist, TextFormatFlags.NoPadding | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            }
        }
    }
}
