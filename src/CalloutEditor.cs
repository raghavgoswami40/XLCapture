// Typing a slide-in callout's text on the canvas: a rich text box laid over the callout, in its colours and at its size on screen, and a bar
// above it to style what is selected (Heading, Body, bold, italic, underline, font, size, colour). Done (or Esc, or a click elsewhere) puts
// the text back on the callout as formatted runs.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SnapLite
{
    class CalloutEditor : IDisposable
    {
        public readonly VClip Clip; public readonly Panel Host, Bar; readonly RichTextBox box; readonly float k; readonly double basePx; readonly int textColor;
        readonly ComboBox fontBox, sizeBox; readonly Label rules; readonly ColorChip colour; bool syncing;
        public event Action DoneClicked;
        public static readonly string[] Fonts = Brand().Concat(new[] { "Segoe UI", "Segoe UI Semibold", "Arial", "Calibri", "Cambria", "Georgia", "Tahoma", "Trebuchet MS", "Verdana", "Consolas" }).ToArray();
        static string[] Brand() { return CoType.Have ? new[] { CoType.TitleName, CoType.SentenceName, CoType.BodyName } : new string[0]; }
        static readonly double[] Scales = { 0.75, 0.9, 1, 1.15, 1.35, 1.6, 2 };
        public const double HeadingScale = 1.35;
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

        // screen: where the callout sits on the canvas; k: screen pixels per project pixel; maxW: the widest it can wrap to on screen
        public CalloutEditor(VClip c, Rectangle screen, float k, int maxW)
        {
            Clip = c; this.k = k; basePx = Math.Max(6, c.FontSize); textColor = c.TextColor;
            var fill = Color.FromArgb(255, Color.FromArgb(c.Fill)); int pad = (int)Math.Round(basePx * 0.7 * k);
            // as wide as it can wrap to while typing (a fitted callout narrows again afterwards); flush right like the callout
            int w = c.CoW > 0 ? screen.Width : Math.Max(screen.Width, maxW);
            Host = new Panel { Bounds = new Rectangle(screen.Right - w, screen.Top, w, Math.Max(screen.Height, pad * 2 + (int)(basePx * k * 1.4))), BackColor = fill, Padding = new Padding(pad) };
            box = new RichTextBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = fill, ForeColor = Color.FromArgb(255, Color.FromArgb(textColor)), ScrollBars = RichTextBoxScrollBars.None, WordWrap = true, DetectUrls = false, AcceptsTab = false, AccessibleName = "Callout text" };
            Host.Controls.Add(box);
            box.ContentsResized += delegate(object s, ContentsResizedEventArgs e) { int want = Math.Max(screen.Height, e.NewRectangle.Height + Host.Padding.Vertical + 4); if (Host.Height != want) Host.Height = want; };
            box.SelectionChanged += delegate { SyncBar(); };
            box.KeyDown += delegate(object s, KeyEventArgs e) { if (HandleKey(e.KeyData)) { e.Handled = e.SuppressKeyPress = true; } };

            // the bar above it
            Bar = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, BackColor = Theme.White, Padding = Dpi.P(6, 4, 6, 4) };
            Bar.Paint += delegate(object s, PaintEventArgs e) { using (var p = new Pen(Theme.Line)) e.Graphics.DrawRectangle(p, 0, 0, Bar.Width - 1, Bar.Height - 1); };
            Bar.Controls.Add(Btn("Title", "Larger, in Demi Bold: a callout's title (Title Case)", delegate { Style(true, HeadingScale); }, 82));
            Bar.Controls.Add(Btn("Body", "Normal weight, at the callout's text size: for bullets", delegate { Style(false, 1); }, 62));
            Bar.Controls.Add(Sep());
            Bar.Controls.Add(Btn("B", "Bold (Ctrl+B)", delegate { Toggle(FontStyle.Bold); }, 34, Theme.BodyBold(10f)));
            Bar.Controls.Add(Btn("I", "Italic (Ctrl+I)", delegate { Toggle(FontStyle.Italic); }, 34, new Font(Theme.Body(10f), FontStyle.Italic)));
            Bar.Controls.Add(Btn("U", "Underline (Ctrl+U)", delegate { Toggle(FontStyle.Underline); }, 34, new Font(Theme.Body(10f), FontStyle.Underline)));
            Bar.Controls.Add(Sep());
            fontBox = new ThemedCombo { Width = Dpi.S(150), Font = Theme.Body(9.5f), AccessibleName = "Font", Margin = Dpi.P(2, 3, 2, 0) };
            fontBox.Items.AddRange(Fonts); fontBox.SelectedIndexChanged += delegate { if (!syncing && fontBox.SelectedItem != null) Apply(f => Make((string)fontBox.SelectedItem, Px(f), f.Style)); };
            sizeBox = new ThemedCombo { Width = Dpi.S(78), Font = Theme.Body(9.5f), AccessibleName = "Size", Margin = Dpi.P(2, 3, 2, 0) };
            foreach (var s in Scales) sizeBox.Items.Add((int)Math.Round(s * 100) + "%");
            sizeBox.SelectedIndexChanged += delegate { if (!syncing && sizeBox.SelectedIndex >= 0) { float px = (float)(basePx * Scales[sizeBox.SelectedIndex] * k); Apply(f => Make(f.FontFamily.Name, px, f.Style)); } };
            Bar.Controls.Add(fontBox); Bar.Controls.Add(sizeBox);
            colour = new ColorChip(Color.FromArgb(255, Color.FromArgb(textColor)), false, "Text colour") { Margin = Dpi.P(4, 2, 4, 0) };
            colour.PickRequested += delegate { Color cc; if (ColorPickerDialog.Pick(Host.FindForm(), colour.Value, "Text colour", out cc)) { colour.Value = cc; Recolour(cc); } };
            colour.ColorChanged += delegate { Recolour(colour.Value); };
            Bar.Controls.Add(colour);
            Bar.Controls.Add(Sep());
            rules = new Label { AutoSize = true, ForeColor = Theme.Slate, Font = Theme.Body(9f), Margin = Dpi.P(4, 8, 8, 0), AccessibleName = "Text rules" };
            Bar.Controls.Add(rules); box.TextChanged += delegate { UpdateRules(); };
            var done = new FlatButton("Done", true) { Size = Dpi.S(70, 30), Margin = Dpi.P(2, 1, 0, 0) }; done.Click += delegate { if (DoneClicked != null) DoneClicked(); };
            Bar.Controls.Add(done);
            SyncBar();
        }
        Control Btn(string text, string tip, EventHandler click, int w, Font f = null)
        {
            var b = new FlatButton(text, false) { Quiet = true, Size = Dpi.S(w, 30), Font = f ?? Theme.Body(9.5f), Margin = Dpi.P(1, 1, 1, 0), AccessibleName = tip }; b.Click += click; new ToolTip().SetToolTip(b, tip); return b;
        }
        static Control Sep() { return new Panel { Size = new Size(1, Dpi.S(22)), BackColor = Theme.Rule, Margin = Dpi.P(4, 5, 4, 0) }; }

        // once the box is on the canvas (its window exists): the text with its formatting, all selected, ready to type over or style
        public void Begin() { Load(VRender.RunsOf(Clip)); SyncBar(); UpdateRules(); box.Focus(); box.SelectAll(); }
        // place the bar above the callout (below it when there is no room), inside the canvas
        public void PlaceBar(Size canvas)
        {
            int x = Math.Max(4, Math.Min(canvas.Width - Bar.Width - 4, Host.Right - Bar.Width)), y = Host.Top - Bar.Height - Dpi.S(6);
            if (y < 4) y = Math.Min(canvas.Height - Bar.Height - 4, Host.Bottom + Dpi.S(6));
            Bar.Location = new Point(x, y);
        }

        // the box gives its fonts back in points whatever they were set in: their size in screen pixels
        float dpi;
        float Px(Font f) { if (f.Unit == GraphicsUnit.Pixel) return f.Size; if (dpi <= 0) using (var g = box.CreateGraphics()) dpi = g.DpiY; return f.SizeInPoints * dpi / 72f; }
        Font Make(string family, float px, FontStyle st) { try { return new Font(family, px, st, GraphicsUnit.Pixel); } catch { return new Font("Segoe UI", px, st, GraphicsUnit.Pixel); } }
        Font FontOf(VRun r) { return VRender.RunFont(Clip, r, k); }
        void Load(List<VRun> runs)
        {
            box.Clear();
            foreach (var r in runs)
            {
                box.SelectionStart = box.TextLength; box.SelectionLength = 0;
                box.SelectionFont = FontOf(r); box.SelectionColor = Color.FromArgb(255, Color.FromArgb(r.Color != 0 ? r.Color : textColor));
                box.SelectedText = (r.Text ?? "").Replace("\r", "");
            }
            box.SelectionStart = 0;
        }

        // ---- styling what is selected (or what is typed next, when nothing is)
        void Apply(Func<Font, Font> change)
        {
            int s = box.SelectionStart, n = box.SelectionLength;
            if (n == 0 || box.SelectionFont != null) { var f = box.SelectionFont ?? FontOf(new VRun()); box.SelectionFont = change(f); }
            else
            {
                // mixed fonts: each character in turn keeps what the change does not touch
                Freeze(true);
                try { for (int i = s; i < s + n; i++) { box.Select(i, 1); var f = box.SelectionFont; if (f != null) box.SelectionFont = change(f); } box.Select(s, n); }
                finally { Freeze(false); }
            }
            box.Focus(); SyncBar();
        }
        void Toggle(FontStyle st)
        {
            bool on = SelectionHas(st);
            Apply(f => Make(f.FontFamily.Name, Px(f), on ? f.Style & ~st : f.Style | st));
        }
        bool SelectionHas(FontStyle st)
        {
            if (box.SelectionFont != null) return (box.SelectionFont.Style & st) != 0;
            int s = box.SelectionStart, n = box.SelectionLength; bool all = true; Freeze(true);
            try { for (int i = s; i < s + n && all; i++) { box.Select(i, 1); if (box.SelectionFont == null || (box.SelectionFont.Style & st) == 0) all = false; } box.Select(s, n); }
            finally { Freeze(false); }
            return all;
        }
        // Heading: bold and larger; Body: regular at the callout's size (both keep the font family)
        void Style(bool heading, double scale)
        {
            float px = (float)(basePx * scale * k);
            if (CoType.Have) { Apply(f => Make(heading ? CoType.TitleName : CoType.BodyName, px, f.Style & FontStyle.Underline)); return; }      // Demi Bold for a title, Normal for the rest: no synthetic bold
            Apply(f => Make(f.FontFamily.Name, px, heading ? (f.Style | FontStyle.Bold) & ~FontStyle.Italic : f.Style & ~FontStyle.Bold & ~FontStyle.Italic));
        }
        // the rules for the text, live: a sentence of at most 20 words, or a title with at most 3 bullets
        void UpdateRules() { bool over; rules.Text = CoType.Describe(box.Text, out over); rules.ForeColor = over ? Theme.Warn : Theme.Slate; }
        void Recolour(Color c) { box.SelectionColor = c; box.Focus(); }
        void Freeze(bool on) { SendMessage(box.Handle, 0x0B, on ? IntPtr.Zero : (IntPtr)1, IntPtr.Zero); if (!on) box.Invalidate(); }
        void SyncBar()
        {
            syncing = true;
            try
            {
                var f = box.SelectionFont;
                fontBox.SelectedItem = f != null && Fonts.Contains(f.FontFamily.Name) ? f.FontFamily.Name : null;
                if (f != null) { double sc = Px(f) / k / basePx; int best = 0; for (int i = 1; i < Scales.Length; i++) if (Math.Abs(Scales[i] - sc) < Math.Abs(Scales[best] - sc)) best = i; sizeBox.SelectedIndex = best; } else sizeBox.SelectedIndex = -1;
                var col = box.SelectionColor; if (col.A > 0) colour.Value = col;
            }
            finally { syncing = false; }
        }
        public bool HandleKey(Keys k)
        {
            switch (k)
            {
                case Keys.Control | Keys.B: Toggle(FontStyle.Bold); return true;
                case Keys.Control | Keys.I: Toggle(FontStyle.Italic); return true;
                case Keys.Control | Keys.U: Toggle(FontStyle.Underline); return true;
                case Keys.Escape: if (DoneClicked != null) DoneClicked(); return true;
            }
            return false;
        }
#if DEVCHECKS
        internal RichTextBox BoxForTest { get { return box; } }
        internal void BoldForTest() { Toggle(FontStyle.Bold); }
        internal void HeadingForTest() { Style(true, HeadingScale); }
#endif

        // ---- the text back as runs: each change of font or colour starts a new one; sizes are kept relative to the callout's text size
        public List<VRun> ReadRuns()
        {
            var runs = new List<VRun>(); string text = box.Text; if (text.Length == 0) return runs;
            Freeze(true);
            try
            {
                VRun cur = null; var sb = new System.Text.StringBuilder();
                for (int i = 0; i < text.Length; i++)
                {
                    box.Select(i, 1); var f = box.SelectionFont; var col = box.SelectionColor;
                    var r = new VRun
                    {
                        Bold = f != null && f.Bold, Italic = f != null && f.Italic, Underline = f != null && f.Underline,
                        Scale = f == null ? 1 : Math.Round(Px(f) / k / basePx / 0.05) * 0.05,
                        Color = col.ToArgb() == Color.FromArgb(255, Color.FromArgb(textColor)).ToArgb() ? 0 : col.ToArgb(),
                        Font = f == null || f.FontFamily.Name == (Clip.FontName ?? "Segoe UI") ? null : f.FontFamily.Name
                    };
                    if (Math.Abs(r.Scale - 1) < 0.026) r.Scale = 1;
                    if (cur != null && cur.SameStyle(r)) { sb.Append(text[i]); continue; }
                    if (cur != null) { cur.Text = sb.ToString(); runs.Add(cur); }
                    cur = r; sb.Clear(); sb.Append(text[i]);
                }
                if (cur != null) { cur.Text = sb.ToString(); runs.Add(cur); }
            }
            finally { Freeze(false); }
            return runs;
        }
        public void Dispose() { Bar.Dispose(); Host.Dispose(); }
    }
}
