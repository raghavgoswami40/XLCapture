// Light and dark: one choice for the whole app, made from any window (the sun/moon button or View > Dark mode) and remembered. Switching
// re-colours every open window at once: each control's colours are looked up in the old palette and given the new one, icons already drawn
// into buttons are re-tinted, and the title bars and scroll bars follow Windows' own dark look. Windows opened later are made in the theme,
// and the system's own boxes (text boxes, number boxes, lists) are brought into it as they appear.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SnapLite
{
    static class ThemeSwitch
    {
        public static event Action Changed;      // after a switch: windows update their own toggles
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string idList);
        static readonly ConditionalWeakTable<Control, object> fitted = new ConditionalWeakTable<Control, object>();

        public static void Toggle() { Set(!Theme.Dark); }
        public static void Set(bool dark)
        {
            if (dark == Theme.Dark) return;
            var before = Theme.Tokens(); Theme.Use(dark); var after = Theme.Tokens();
            var map = new Dictionary<int, Color>();
            for (int i = 0; i < before.Length; i++) if (!map.ContainsKey(before[i].ToArgb())) map[before[i].ToArgb()] = after[i];
            // the system's defaults, which every native box starts with, go to the theme's surface and text
            if (dark) { Add(map, SystemColors.Window, Theme.White); Add(map, SystemColors.WindowText, Theme.Ink); Add(map, SystemColors.Control, Theme.Paper); Add(map, SystemColors.ControlText, Theme.Ink); }
            Settings.DarkMode = dark; Settings.Save();
            foreach (Form f in Application.OpenForms.Cast<Form>().ToList()) { Recolor(f, map); TitleBar(f); f.Invalidate(true); }
            var h = Changed; if (h != null) h();
        }
        static void Add(Dictionary<int, Color> m, Color from, Color to) { if (!m.ContainsKey(from.ToArgb())) m[from.ToArgb()] = to; }

        // re-colour a control and everything in it
        static void Recolor(Control c, Dictionary<int, Color> map)
        {
            Color to;
            if (map.TryGetValue(c.BackColor.ToArgb(), out to) && c.BackColor.A == 255) { try { c.BackColor = to; } catch { } }
            if (map.TryGetValue(c.ForeColor.ToArgb(), out to)) { try { c.ForeColor = to; } catch { } }
            var b = c as ButtonBase; if (b != null && b.Image != null) b.Image = Retint(b.Image, map);

            var l = c as Label; if (l != null && l.Image != null) l.Image = Retint(l.Image, map);
            var ts = c as ToolStrip; if (ts != null) foreach (ToolStripItem it in ts.Items) RecolorItem(it, map);
            Scrollbars(c);
            foreach (Control k in c.Controls) Recolor(k, map);
        }
        static void RecolorItem(ToolStripItem it, Dictionary<int, Color> map)
        {
            Color to;
            if (map.TryGetValue(it.ForeColor.ToArgb(), out to)) it.ForeColor = to;
            if (it.Image != null) it.Image = Retint(it.Image, map);
            var dd = it as ToolStripDropDownItem; if (dd != null) { if (map.TryGetValue(dd.DropDown.BackColor.ToArgb(), out to)) dd.DropDown.BackColor = to; foreach (ToolStripItem k in dd.DropDownItems) RecolorItem(k, map); }
        }
        // an icon drawn in one theme colour is drawn again in that colour's new value (the icons are one colour on transparent)
        static Image Retint(Image img, Dictionary<int, Color> map)
        {
            var bmp = img as Bitmap; if (bmp == null || bmp.Width > 128 || bmp.Height > 128) return img;
            try
            {
                Ic k; int size;
                if (Icons.What(img, out k, out size))
                {
                    // one of the app's icons: drawn again, exactly, in the new value of the colour it was drawn in
                    // its colour from a fully solid pixel (the soft edge pixels are a shade off), else the nearest colour the map knows
                    Color was = Color.Empty; for (int y = 0; y < bmp.Height && was.IsEmpty; y++) for (int x = 0; x < bmp.Width; x++) { var p = bmp.GetPixel(x, y); if (p.A == 255) { was = p; break; } }
                    if (was.IsEmpty) return img;
                    Color now; if (map.TryGetValue(was.ToArgb(), out now)) return Icons.Get(k, size, now);
                    int best = 13; foreach (var kv in map) { var c = Color.FromArgb(kv.Key); int d = Math.Abs(c.R - was.R) + Math.Abs(c.G - was.G) + Math.Abs(c.B - was.B); if (d < best) { best = d; now = kv.Value; } }
                    return best < 13 ? Icons.Get(k, size, now) : img;
                }
                Color ink = Color.Empty; int seen = 0;
                for (int y = 0; y < bmp.Height && seen < 40; y++) for (int x = 0; x < bmp.Width && seen < 40; x++) { var p = bmp.GetPixel(x, y); if (p.A > 200) { if (ink.IsEmpty) ink = p; else if (Math.Abs(p.R - ink.R) + Math.Abs(p.G - ink.G) + Math.Abs(p.B - ink.B) > 30) return img; seen++; } }
                Color to; if (ink.IsEmpty || !map.TryGetValue(Color.FromArgb(255, ink).ToArgb(), out to)) return img;
                var o = new Bitmap(bmp.Width, bmp.Height, PixelFormat.Format32bppArgb);
                for (int y = 0; y < bmp.Height; y++) for (int x = 0; x < bmp.Width; x++) { var p = bmp.GetPixel(x, y); o.SetPixel(x, y, Color.FromArgb(p.A, to)); }
                return o;
            }
            catch { return img; }
        }

        // a window being made or shown: in dark, its native boxes take the theme's colours (once each, and for any added later)
        public static void Fit(Control c)
        {
            object o; if (fitted.TryGetValue(c, out o)) return;      // once each: later changes come through Set, and new boxes through ControlAdded
            fitted.Add(c, new object()); c.ControlAdded += delegate(object s, ControlEventArgs e) { Fit(e.Control); }; c.HandleCreated += delegate { Scrollbars(c); var ff = c as Form; if (ff != null) TitleBar(ff); };
            if (Theme.Dark)
            {
                var map = new Dictionary<int, Color>(); Add(map, SystemColors.Window, Theme.White); Add(map, SystemColors.WindowText, Theme.Ink); Add(map, SystemColors.Control, Theme.Paper); Add(map, SystemColors.ControlText, Theme.Ink);
                Color to;
                if (map.TryGetValue(c.BackColor.ToArgb(), out to) && !(c is Form && c.BackColor != SystemColors.Control)) { try { c.BackColor = to; } catch { } }
                if (map.TryGetValue(c.ForeColor.ToArgb(), out to)) { try { c.ForeColor = to; } catch { } }
            }
            { var cb = c as ComboBox; if (cb != null && cb.DrawMode == DrawMode.Normal && cb.DropDownStyle == ComboBoxStyle.DropDownList) { Theme.Combo(cb); if (cb.IsHandleCreated) cb.ItemHeight = Dpi.S(30); } }
            if (c.IsHandleCreated) { Scrollbars(c); var f = c as Form; if (f != null) TitleBar(f); }
            foreach (Control k in c.Controls) Fit(k);
        }
        // Windows' dark title bar (attribute 20; 19 on early Windows 10)
        public static void TitleBar(Form f)
        {
            if (!f.IsHandleCreated) return; int on = Theme.Dark ? 1 : 0;
            try { if (DwmSetWindowAttribute(f.Handle, 20, ref on, 4) != 0) DwmSetWindowAttribute(f.Handle, 19, ref on, 4); } catch { }
        }
        // the scroll bars of the system's own scrolling boxes
        static void Scrollbars(Control c)
        {
            if (!c.IsHandleCreated) return;
            bool scrolls = c is TextBoxBase || c is ListBox || c is ListView || c is TreeView || (c is ScrollableControl && ((ScrollableControl)c).AutoScroll);
            if (!scrolls) return;
            try { SetWindowTheme(c.Handle, Theme.Dark ? "DarkMode_Explorer" : "Explorer", null); } catch { }
        }

        // ---- the toggles
        public static ToolStripMenuItem MenuItem()
        {
            var m = new ToolStripMenuItem("Dark mode") { Checked = Theme.Dark };
            m.Click += delegate { Toggle(); };
            Action sync = delegate { m.Checked = Theme.Dark; };
            Changed += sync; m.Disposed += delegate { Changed -= sync; };
            return m;
        }
        public static string Tip { get { return Theme.Dark ? "Switch to light mode" : "Switch to dark mode"; } }
        // the sun/moon button for a window's menu bar (the sun shows in dark mode: what a click turns to)
        public static ToolStripButton StripButton(Form owner, int size)
        {
            var b = new ToolStripButton { Alignment = ToolStripItemAlignment.Right, DisplayStyle = ToolStripItemDisplayStyle.Image, ImageScaling = ToolStripItemImageScaling.None, AccessibleName = "Dark mode", Margin = Dpi.P(0, 0, 8, 0), Padding = Dpi.P(4, 2, 4, 2) };
            Action sync = delegate { b.Image = Icons.Get(Icon, size, Theme.InkSoft); b.ToolTipText = Tip; b.AccessibleDescription = Theme.Dark ? "On" : "Off"; };
            b.Click += delegate { Toggle(); }; sync();
            Changed += sync; owner.FormClosed += delegate { Changed -= sync; };
            return b;
        }
        // the same as a quiet button, for a window's own header
        public static FlatButton Button(Form owner, ToolTip tips)
        {
            var b = new FlatButton("", false) { Quiet = true, Size = Dpi.S(40, 36), AccessibleName = "Dark mode" };
            Action sync = delegate { b.Icon = Icon; tips.SetToolTip(b, Tip); b.AccessibleDescription = Theme.Dark ? "On" : "Off"; b.Invalidate(); };
            b.Click += delegate { Toggle(); }; sync();
            Changed += sync; owner.FormClosed += delegate { Changed -= sync; };
            return b;
        }
        public static Ic Icon { get { return Theme.Dark ? Ic.Sun : Ic.Moon; } }
    }
}
