// Library: every capture in the captures folder, with search, favourites, tags, combine and PDF export.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace SnapLite
{
    class LibEntry { public string Path; public bool Fav; public List<string> Tags = new List<string>(); }

    static class LibraryStore
    {
        static readonly Dictionary<string, LibEntry> map = new Dictionary<string, LibEntry>(StringComparer.OrdinalIgnoreCase);
        static bool loaded;
        public static string DevFile;      // the test builds keep their list here, never in the person's own file
        static string FilePath { get { return DevFile ?? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SnapLite", "library.txt"); } }

        static void Load()
        {
            if (loaded) return; loaded = true;
            try
            {
                if (!File.Exists(FilePath)) return;
                foreach (var line in File.ReadAllLines(FilePath))
                {
                    var p = line.Split('\t'); if (p.Length < 3) continue;
                    map[p[0]] = new LibEntry { Path = p[0], Fav = p[1] == "1", Tags = p[2].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).ToList() };
                }
            }
            catch { }
        }
        public static void Save()
        {
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(FilePath));
                File.WriteAllLines(FilePath, map.Values.Where(e => e.Fav || e.Tags.Count > 0).Select(e => e.Path + "\t" + (e.Fav ? "1" : "0") + "\t" + string.Join(",", e.Tags)));
            }
            catch { }
        }
        public static LibEntry Get(string path) { Load(); LibEntry e; if (!map.TryGetValue(path, out e)) { e = new LibEntry { Path = path }; map[path] = e; } return e; }
        public static void Touch(string path) { Get(path); }
        public static void Rename(string from, string to) { Load(); LibEntry e; if (map.TryGetValue(from, out e)) { map.Remove(from); e.Path = to; map[to] = e; Save(); } }
        public static void Forget(string path) { Load(); map.Remove(path); Save(); }
        public static IEnumerable<string> AllTags() { Load(); return map.Values.SelectMany(e => e.Tags).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(t => t); }
    }

    // tile pictures kept on disk, so the Library does not read and shrink every screenshot each time it opens
    static class ThumbCache
    {
        public static string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SnapLite", "thumbs");
        static string FileFor(string path)
        {
            var fi = new FileInfo(path); string key = path.ToLowerInvariant() + "|" + (fi.Exists ? fi.Length : 0) + "|" + (fi.Exists ? fi.LastWriteTimeUtc.Ticks : 0);
            using (var sha = System.Security.Cryptography.SHA1.Create()) return Path.Combine(Dir, BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(key))).Replace("-", "") + ".png");
        }
        public static bool Has(string path) { try { return File.Exists(FileFor(path)); } catch { return false; } }
        // the cached picture when there is one, else made and kept
        public static Bitmap Get(string path)
        {
            string f = null;
            try { f = FileFor(path); if (File.Exists(f)) using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) using (var im = Image.FromStream(fs, false, false)) return new Bitmap(im); } catch { }
            var th = LibraryView.MakeThumb(path);
            if (th != null && f != null)
            {
                try { Directory.CreateDirectory(Dir); string tmp = f + "." + Guid.NewGuid().ToString("N") + ".tmp"; th.Save(tmp, ImageFormat.Png); try { File.Move(tmp, f); } catch { try { File.Delete(tmp); } catch { } } } catch { }
            }
            return th;
        }
        // fills the cache for the whole captures folder in the background, a little after start, so the first time the Library opens is quick too
        public static void Warm()
        {
            var t = new Thread(delegate()
            {
                try
                {
                    Thread.Sleep(4000);
                    if (Directory.Exists(Dir)) foreach (var old in Directory.GetFiles(Dir)) try { if (File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-90)) File.Delete(old); } catch { }
                    if (!Directory.Exists(Settings.Folder)) return;
                    foreach (var p in Directory.GetFiles(Settings.Folder).OrderByDescending(x => File.GetLastWriteTime(x)))
                    {
                        if (!LibraryView.IsListed(p) || Has(p)) continue;
                        using (var b = Get(p)) { }
                        Thread.Sleep(30);
                    }
                }
                catch { }
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
            t.Start();
        }
    }

    // the library's tiles: while choosing several items (or on a tile's tick) a click ticks or unticks a tile instead of selecting only it
    class TileList : ListView
    {
        public bool SelectMode;
        public static Rectangle TickRect(Rectangle item) { int d = Dpi.S(24); return new Rectangle(item.X + Dpi.S(12), item.Y + Dpi.S(12), d, d); }
        protected override void WndProc(ref Message m)
        {
            const int WM_LBUTTONDOWN = 0x201, WM_LBUTTONDBLCLK = 0x203;
            if (m.Msg == WM_LBUTTONDOWN || (m.Msg == WM_LBUTTONDBLCLK && SelectMode))
            {
                var pt = new Point((short)(m.LParam.ToInt64() & 0xFFFF), (short)((m.LParam.ToInt64() >> 16) & 0xFFFF)); var hit = HitTest(pt).Item;
                if (hit != null && (SelectMode || (hit.Selected && SelectedItems.Count > 1 && TickRect(hit.Bounds).Contains(pt))) && (ModifierKeys & (Keys.Shift | Keys.Control)) == 0)
                {
                    Focus(); hit.Selected = !hit.Selected; hit.Focused = true; Invalidate(hit.Bounds); return;
                }
            }
            base.WndProc(ref m);
        }
    }

    class LibraryView : UserControl
    {

        static readonly string[] ImgExt = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff" };
        static readonly string[] VidExt = { ".mp4", ".avi" };
        internal static bool IsListed(string f) { var e = Path.GetExtension(f).ToLowerInvariant(); return ImgExt.Contains(e) || VidExt.Contains(e) || e == Project.Ext || SessionDoc.IsSessionExt(e); }

        readonly TileList list; readonly FlatButton selectBtn, allBtn, delBtn;
        readonly TextBox search;
        readonly ComboBox filter, sort;
        readonly Label count;
        readonly Dictionary<string, Bitmap> thumbs = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, DateTime> stamps = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> loading = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        List<string> files = new List<string>();
        FileSystemWatcher watcher;
        int tileW = Dpi.S(212), tileH = Dpi.S(176);

        public event Action<string> OpenRequested;
        public LibraryView()
        {
            BackColor = Theme.Paper; ForeColor = Theme.Ink; Font = Theme.Body(9f);


            // the bar: finding and sorting on the left; choosing several items and deleting them on the right, where a narrow window never hides them
            var top = new Panel { Dock = DockStyle.Top, Height = Dpi.S(52), BackColor = Theme.Sheet };
            top.Paint += delegate(object s, PaintEventArgs e) { using (var p = new Pen(Theme.Rule)) e.Graphics.DrawLine(p, 0, top.Height - 1, top.Width, top.Height - 1); };
            var bar = new FlowLayoutPanel { Dock = DockStyle.Fill, BackColor = Theme.Sheet, Padding = Dpi.P(12, 10, 0, 0), WrapContents = false };
            var right = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = Theme.Sheet, Padding = Dpi.P(8, 10, 4, 0), WrapContents = false };
            top.Controls.Add(bar); top.Controls.Add(right);
            search = new TextBox { Width = Dpi.S(240), Font = Theme.Body(10f), BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0, 0, Dpi.S(10), 0), BackColor = Theme.White };
            search.TextChanged += delegate { RefreshList(); };
            filter = new ThemedCombo { Width = Dpi.S(160), Margin = new Padding(0, 0, Dpi.S(8), 0), Font = Theme.Body(9.5f) };
            sort = new ThemedCombo { Width = Dpi.S(140), Margin = new Padding(0, 0, Dpi.S(8), 0), Font = Theme.Body(9.5f) };
            sort.Items.AddRange(new object[] { "Newest first", "Oldest first", "Name", "Size" }); sort.SelectedIndex = 0;
            sort.SelectedIndexChanged += delegate { RefreshList(); }; filter.SelectedIndexChanged += delegate { RefreshList(); };
            var refresh = new FlatButton("Refresh", false) { Margin = new Padding(0, 0, Dpi.S(8), 0), Width = Dpi.S(78) }; refresh.Click += delegate { thumbs.Clear(); RefreshList(); };
            var open = new FlatButton("Open folder", false) { Width = Dpi.S(100) }; open.Click += delegate { Directory.CreateDirectory(Settings.Folder); System.Diagnostics.Process.Start("explorer.exe", Settings.Folder); };
            count = new Label { AutoSize = true, ForeColor = Theme.Slate, Margin = new Padding(Dpi.S(14), Dpi.S(7), 0, 0) };
            // choosing several items: Select turns on ticks on the tiles (a click ticks or unticks one); Ctrl+click and Shift+click work as well
            selectBtn = new FlatButton("Select", false) { Icon = Ic.Check, AutoSize = true, Margin = new Padding(0, 0, Dpi.S(8), 0), AccessibleName = "Select several items" };
            selectBtn.Click += delegate { list.SelectMode = !list.SelectMode; if (!list.SelectMode) list.SelectedItems.Clear(); UpdateSelectBar(); list.Invalidate(); };
            allBtn = new FlatButton("Select all", false) { AutoSize = true, Margin = new Padding(0, 0, Dpi.S(8), 0), Visible = false };
            allBtn.Click += delegate { bool all = list.SelectedItems.Count < list.Items.Count; list.BeginUpdate(); foreach (ListViewItem i in list.Items) i.Selected = all; list.EndUpdate(); UpdateSelectBar(); };
            delBtn = new FlatButton("Delete", false) { Icon = Ic.Trash, AutoSize = true, Margin = new Padding(0, 0, Dpi.S(8), 0), Visible = false, AccessibleName = "Delete the selected items" };
            delBtn.Click += delegate { DeleteSelected(); };
            bar.Controls.AddRange(new Control[] { search, filter, sort, refresh, open, count });
            right.Controls.AddRange(new Control[] { delBtn, allBtn, selectBtn });

            list = new TileList { Dock = DockStyle.Fill, View = View.Tile, OwnerDraw = true, MultiSelect = true, BackColor = Theme.Paper, BorderStyle = BorderStyle.None, HideSelection = false, Margin = Padding.Empty };
            list.TileSize = new Size(tileW, tileH);
            list.DrawItem += DrawTile; list.ItemActivate += delegate { if (!list.SelectMode) OpenSelected(); };
            list.ItemSelectionChanged += delegate { UpdateSelectBarSoon(); };
            list.KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Delete) DeleteSelected(); else if (e.KeyCode == Keys.Enter) OpenSelected(); else if (e.Control && e.KeyCode == Keys.A) { list.BeginUpdate(); foreach (ListViewItem i in list.Items) i.Selected = true; list.EndUpdate(); } else if (e.KeyCode == Keys.Escape && list.SelectMode) { list.SelectMode = false; list.SelectedItems.Clear(); UpdateSelectBar(); list.Invalidate(); } };
            list.MouseClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Right) ShowMenu(e.Location); };
            Controls.Add(list); Controls.Add(top);

            Directory.CreateDirectory(Settings.Folder);
            try
            {
                watcher = new FileSystemWatcher(Settings.Folder) { EnableRaisingEvents = true };
                Action ping = delegate { try { BeginInvoke((Action)RefreshList); } catch { } };
                watcher.Created += delegate { ping(); }; watcher.Deleted += delegate { ping(); }; watcher.Renamed += delegate { ping(); };
            }
            catch { }
            Disposed += delegate { if (watcher != null) watcher.Dispose(); foreach (var b in thumbs.Values) b.Dispose(); };
            BuildFilter(); RefreshList();
        }

        public string DebugBounds() { return string.Join(" | ", list.Items.Cast<ListViewItem>().Select(i => i.Bounds.ToString())) + " tile=" + list.TileSize + " view=" + list.View + " client=" + list.ClientSize; }

        void BuildFilter()
        {
            string keep = filter.SelectedItem as string;
            filter.Items.Clear(); filter.Items.AddRange(new object[] { "Everything", "Favourites", "Pictures", "Videos", "Sessions", "Projects" });
            foreach (var t in LibraryStore.AllTags()) filter.Items.Add("Tag: " + t);
            int i = keep == null ? 0 : filter.Items.IndexOf(keep); filter.SelectedIndex = i < 0 ? 0 : i;
        }

        public void RefreshList()
        {
            if (list == null || IsDisposed) return;
            Directory.CreateDirectory(Settings.Folder);
            var all = Directory.GetFiles(Settings.Folder).Where(IsListed).ToList();
            string q = search.Text.Trim().ToLowerInvariant(); string flt = filter.SelectedItem as string ?? "Everything";
            Func<string, bool> pass = delegate(string f)
            {
                string ext = Path.GetExtension(f).ToLowerInvariant(); var en = LibraryStore.Get(f);
                if (q.Length > 0 && Path.GetFileNameWithoutExtension(f).ToLowerInvariant().IndexOf(q) < 0 && !en.Tags.Any(t => t.ToLowerInvariant().Contains(q))) return false;
                if (flt == "Favourites") return en.Fav; if (flt == "Pictures") return ImgExt.Contains(ext); if (flt == "Videos") return VidExt.Contains(ext) || ext == ".gif"; if (flt == "Sessions") return ext == SessionDoc.Ext; if (flt == "Projects") return ext == Project.Ext;
                if (flt.StartsWith("Tag: ")) return en.Tags.Contains(flt.Substring(5), StringComparer.OrdinalIgnoreCase);
                return true;
            };
            var sel = all.Where(pass); var when = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase); Func<string, DateTime> stampOf = f => { DateTime d; if (!when.TryGetValue(f, out d)) when[f] = d = File.GetLastWriteTime(f); return d; };
            switch (sort.SelectedIndex)
            {
                case 1: sel = sel.OrderBy(stampOf); break; case 2: sel = sel.OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase); break;
                case 3: sel = sel.OrderByDescending(f => new FileInfo(f).Length); break; default: sel = sel.OrderByDescending(stampOf); break;
            }
            files = sel.ToList();
            list.BeginUpdate(); list.Items.Clear();
            foreach (var f in files) list.Items.Add(new ListViewItem(Path.GetFileNameWithoutExtension(f)) { Tag = f });
            list.EndUpdate();
            count.Text = files.Count + (files.Count == 1 ? " item" : " items") + (all.Count != files.Count ? " of " + all.Count : ""); itemsText = count.Text; UpdateSelectBar();
        }

        void DrawTile(object sender, DrawListViewItemEventArgs e)
        {
            var g = e.Graphics; string path = (string)e.Item.Tag; var r = e.Bounds; bool sel = e.Item.Selected;
            g.SmoothingMode = SmoothingMode.AntiAlias; using (var bgb = new SolidBrush(Theme.Paper)) g.FillRectangle(bgb, r);
            var tile = new Rectangle(r.X + Dpi.S(6), r.Y + Dpi.S(6), r.Width - Dpi.S(12), r.Height - Dpi.S(12));
            using (var p = Theme.RoundRect(tile, Theme.Radius)) { using (var b = new SolidBrush(sel ? Theme.CobaltTint : Theme.Sheet)) g.FillPath(b, p); using (var pen = new Pen(sel ? Theme.Cobalt : Theme.Rule, sel ? 2f : 1f)) g.DrawPath(pen, p); }
            var area = new Rectangle(tile.X + Dpi.S(8), tile.Y + Dpi.S(8), tile.Width - Dpi.S(16), tile.Height - Dpi.S(46));
            Bitmap th; if (thumbs.TryGetValue(path, out th) && th != null)
            {
                float k = Math.Min(area.Width / (float)th.Width, area.Height / (float)th.Height); int w = (int)(th.Width * k), h = (int)(th.Height * k);
                var dr = new Rectangle(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);
                Theme.Checker(g, dr, 6); g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(th, dr);
                using (var p = new Pen(Theme.Rule)) g.DrawRectangle(p, dr);
            }
            else
            {
                Queue(path);
            }
            var en = LibraryStore.Get(path);
            using (var f = Theme.Body(8.5f)) using (var b = new SolidBrush(Theme.Ink))
            {
                var sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
                g.DrawString(e.Item.Text, f, b, new RectangleF(tile.X + Dpi.S(8), tile.Bottom - Dpi.S(36), tile.Width - Dpi.S(32), Dpi.S(16)), sf);
                string meta = Path.GetExtension(path).TrimStart('.').ToUpperInvariant() + "  " + File.GetLastWriteTime(path).ToString("d MMM HH:mm") + (en.Tags.Count > 0 ? "  #" + string.Join(" #", en.Tags) : "");
                using (var b2 = new SolidBrush(Theme.Slate)) g.DrawString(meta, f, b2, new RectangleF(tile.X + Dpi.S(8), tile.Bottom - Dpi.S(20), tile.Width - Dpi.S(12), Dpi.S(16)), sf);
            }
            if (en.Fav) Icons.Draw(g, Ic.Star, new RectangleF(tile.Right - Dpi.S(26), tile.Bottom - Dpi.S(38), Dpi.S(18), Dpi.S(18)), Theme.Mark);
            // the tick: shown while choosing several items, and on each selected one
            if (list.SelectMode || (sel && list.SelectedItems.Count > 1))
            {
                var c = TileList.TickRect(r);
                using (var b = new SolidBrush(sel ? Theme.Cobalt : Color.FromArgb(225, Theme.White))) g.FillEllipse(b, c);
                using (var p = new Pen(sel ? Theme.Cobalt : Theme.Slate, Dpi.F(1.5f))) g.DrawEllipse(p, c);
                if (sel) Icons.Draw(g, Ic.Check, RectangleF.Inflate(c, -Dpi.S(3), -Dpi.S(3)), Color.White);
            }
        }

        void Queue(string path)
        {
            if (loading.Contains(path)) return; loading.Add(path);
            ThreadPool.QueueUserWorkItem(delegate
            {
                Bitmap th = null;
                try { th = ThumbCache.Get(path); } catch { }
                try { BeginInvoke((Action)delegate { thumbs[path] = th; loading.Remove(path); list.Invalidate(); }); } catch { }
            });
        }
        // the small picture a tile shows, made from the file itself (the slow part: a whole screenshot or video picture is read and shrunk)
        internal static Bitmap MakeThumb(string path)
        {
            Bitmap src = null, th = null;
            try
            {
                string ext = Path.GetExtension(path).ToLowerInvariant();
                src = VidExt.Contains(ext) ? FirstFrame(path) : path.EndsWith(Project.Ext, StringComparison.OrdinalIgnoreCase) ? Project.ReadPreview(path) : SessionDoc.IsSessionFile(path) ? SessionDoc.ReadThumbnail(path, 400) : LoadSafe(path);
                if (src != null) { float k = Math.Min(1f, 360f / Math.Max(src.Width, src.Height)); th = k < 1 ? Effects.Resize(src, Math.Max(1, (int)(src.Width * k)), Math.Max(1, (int)(src.Height * k))) : src; if (!ReferenceEquals(th, src)) src.Dispose(); }
            }
            catch { }
            return th;
        }
        static Bitmap FirstFrame(string p) { try { return MediaBridge.Frame(p, TimeSpan.Zero); } catch { return null; } }      // a video shows its first picture
        static Bitmap LoadSafe(string p)
        {
            try { using (var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) using (var im = Image.FromStream(fs, false, false)) return new Bitmap(im); } catch { return null; }
        }

        List<string> Selected() { return list.SelectedItems.Cast<ListViewItem>().Select(i => (string)i.Tag).ToList(); }
        string itemsText = ""; bool barPending;
        void UpdateSelectBarSoon() { if (barPending || !IsHandleCreated) { if (!IsHandleCreated) UpdateSelectBar(); return; } barPending = true; BeginInvoke((Action)delegate { barPending = false; UpdateSelectBar(); }); }      // once for a whole Select all, not once per item
        void UpdateSelectBar()
        {
            if (selectBtn == null) return; int n = list.SelectedItems.Count; bool show = list.SelectMode || n > 1;
            selectBtn.Text = list.SelectMode ? "Done" : "Select"; selectBtn.Icon = list.SelectMode ? (Ic?)null : Ic.Check;
            allBtn.Visible = list.SelectMode; allBtn.Text = n > 0 && n == list.Items.Count ? "Select none" : "Select all";
            delBtn.Visible = show; delBtn.Enabled = n > 0; delBtn.Text = n > 0 ? "Delete " + n : "Delete";
            count.Text = n > 0 ? n + " of " + itemsText + " selected" : itemsText;
            list.Invalidate();
        }
        void OpenSelected()
        {
            foreach (var p in Selected())
            {
                var ext = Path.GetExtension(p).ToLowerInvariant();
                if (VidExt.Contains(ext)) { EditorForm.ShowVideo(p); continue; }
                if (SessionDoc.IsSessionExt(ext)) { EditorForm.ShowSession(p); continue; }
                try { EditorForm.Show(EditorForm.LoadAny(p)); if (OpenRequested != null) OpenRequested(p); } catch (Exception ex) { MessageBox.Show(this, "Could not open " + Path.GetFileName(p) + ": " + ex.Message); }
            }
        }
        void DeleteSelected()
        {
            var sel = Selected(); if (sel.Count == 0) return;
            if (!Dialogs.ConfirmDelete(this, "Delete", "Move " + (sel.Count == 1 ? Path.GetFileName(sel[0]) : sel.Count + " items") + " to the Recycle Bin?", "Move to Recycle Bin")) return;
            foreach (var p in sel)
            {
                try
                {
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(p, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin); LibraryStore.Forget(p); thumbs.Remove(p);
                    // a recording's companions: its cursor path and the copy without the pointer
                    foreach (var side in new[] { CursorTrack.FileFor(p), CursorTrack.CleanFor(p) }) try { if (File.Exists(side)) Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(side, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin); } catch { }
                }
                catch (Exception ex) { MessageBox.Show(this, ex.Message); }
            }
            list.SelectMode = false; RefreshList();
        }

        void ShowMenu(Point at)
        {
            var m = new ContextMenuStrip { Renderer = new ThemeRenderer(), BackColor = Theme.Sheet, Font = Theme.Body(9f) };
            var sel = Selected(); bool any = sel.Count > 0;
            Func<string, EventHandler, ToolStripMenuItem> it = delegate(string t, EventHandler h) { var i = new ToolStripMenuItem(t) { Enabled = any }; i.Click += h; return i; };
            m.Items.Add(it("Open", delegate { OpenSelected(); }));
            m.Items.Add(it("Favourite on / off", delegate { foreach (var p in sel) { var e = LibraryStore.Get(p); e.Fav = !e.Fav; } LibraryStore.Save(); BuildFilter(); list.Invalidate(); }));
            m.Items.Add(it("Edit tags...", delegate { EditTags(sel); }));
            m.Items.Add(it("Rename...", delegate { Rename(sel[0]); }));
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(it("Copy picture", delegate { var b = LoadSafe(sel[0]); if (b == null && sel[0].EndsWith(Project.Ext)) b = Project.ReadPreview(sel[0]); if (b != null) Clipboard.SetImage(b); }));
            m.Items.Add(new ToolStripMenuItem("Combine into one picture...") { Enabled = sel.Count > 1 }); m.Items[m.Items.Count - 1].Click += delegate { Combine(sel); };
            m.Items.Add(new ToolStripMenuItem("Export as one PDF...") { Enabled = any }); m.Items[m.Items.Count - 1].Click += delegate { PdfExport(sel); };
            m.Items.Add(it("Show in folder", delegate { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + sel[0] + "\""); }));
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(new ToolStripMenuItem("Select several...") { ToolTipText = "Tick several items to delete or combine them" }); m.Items[m.Items.Count - 1].Click += delegate { list.SelectMode = true; UpdateSelectBar(); };
            m.Items.Add(it(sel.Count > 1 ? "Delete " + sel.Count + " items" : "Delete", delegate { DeleteSelected(); }));
            m.Show(list, at);
        }

        void EditTags(List<string> sel)
        {
            var cur = LibraryStore.Get(sel[0]).Tags;
            var s = Dialogs.Prompt(this, "Tags (separate with commas)", string.Join(", ", cur)); if (s == null) return;
            var tags = s.Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries).Select(t => t.Trim().TrimStart('#')).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var p in sel) LibraryStore.Get(p).Tags = tags.ToList();
            LibraryStore.Save(); BuildFilter(); list.Invalidate();
        }
        void Rename(string path)
        {
            var s = Dialogs.Prompt(this, "Rename", Path.GetFileNameWithoutExtension(path)); if (string.IsNullOrWhiteSpace(s)) return;
            s = string.Join("_", s.Trim().Split(Path.GetInvalidFileNameChars()));
            string np = Path.Combine(Path.GetDirectoryName(path), s + Path.GetExtension(path));
            if (File.Exists(np)) { MessageBox.Show(this, "A file with that name already exists."); return; }
            try { File.Move(path, np); LibraryStore.Rename(path, np); thumbs.Remove(path); RefreshList(); } catch (Exception ex) { MessageBox.Show(this, ex.Message); }
        }

        Bitmap Pic(string p)
        {
            if (p.EndsWith(Project.Ext, StringComparison.OrdinalIgnoreCase)) { try { var d = Project.Load(p); return d.Render(); } catch { return null; } }
            return LoadSafe(p);
        }
        public void Combine(List<string> sel)
        {
            var r = Dialogs.Form(this, "Combine pictures", "Combine",
                new Dialogs.Field { Label = "Layout", Kind = "choice", Choices = new[] { "Row", "Column", "Grid" }, Value = "Grid" },
                new Dialogs.Field { Label = "Columns (grid)", Kind = "int", Value = 2, Min = 1, Max = 12 },
                new Dialogs.Field { Label = "Spacing (px)", Kind = "int", Value = 24, Min = 0, Max = 200 },
                new Dialogs.Field { Label = "Match sizes", Kind = "check", Value = true },
                new Dialogs.Field { Label = "Show file names", Kind = "check", Value = false },
                new Dialogs.Field { Label = "Background", Kind = "color", Value = Color.White });
            if (r == null) return;
            var pics = sel.Select(Pic).Where(b => b != null).ToList(); if (pics.Count < 2) return;
            string layout = (string)r["Layout"]; int cols = layout == "Row" ? pics.Count : layout == "Column" ? 1 : Math.Max(1, (int)r["Columns (grid)"]);
            int gap = (int)r["Spacing (px)"]; bool same = (bool)r["Match sizes"]; bool names = (bool)r["Show file names"]; var bg = (Color)r["Background"];
            int cellW = same ? (int)pics.Average(p => p.Width) : 0;
            var scaled = pics.Select(p => same ? Effects.Resize(p, cellW, Math.Max(1, (int)(p.Height * (cellW / (double)p.Width)))) : p).ToList();
            int rows = (scaled.Count + cols - 1) / cols; int cap = names ? 26 : 0;
            var colW = new int[cols]; var rowH = new int[rows];
            for (int i = 0; i < scaled.Count; i++) { colW[i % cols] = Math.Max(colW[i % cols], scaled[i].Width); rowH[i / cols] = Math.Max(rowH[i / cols], scaled[i].Height + cap); }
            int W = colW.Sum() + gap * (cols + 1), H = rowH.Sum() + gap * (rows + 1);
            var res = new Bitmap(W, H, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(res))
            {
                g.Clear(bg); g.SmoothingMode = SmoothingMode.AntiAlias; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                for (int i = 0; i < scaled.Count; i++)
                {
                    int cx = gap + colW.Take(i % cols).Sum() + gap * (i % cols), cy = gap + rowH.Take(i / cols).Sum() + gap * (i / cols);
                    g.DrawImage(scaled[i], cx, cy, scaled[i].Width, scaled[i].Height);
                    if (names) using (var f = Theme.Body(11f)) using (var b = new SolidBrush(Theme.Ink)) g.DrawString(Path.GetFileNameWithoutExtension(sel[i]), f, b, cx, cy + scaled[i].Height + 4);
                }
            }
            var doc = new Doc(res) { Name = "Combined " + DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss"), Dirty = true };
            EditorForm.Show(doc);
        }
        public void PdfExport(List<string> sel)
        {
            using (var d = new SaveFileDialog { Filter = "PDF document|*.pdf", FileName = "XL-Capture " + DateTime.Now.ToString("yyyy-MM-dd"), InitialDirectory = Settings.Folder })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                var pics = sel.Select(Pic).Where(b => b != null).ToList();
                try { Pdf.Write(d.FileName, pics, 90); MessageBox.Show(this, "Saved " + pics.Count + " page" + (pics.Count == 1 ? "" : "s") + " to " + d.FileName); }
                catch (Exception ex) { MessageBox.Show(this, ex.Message); }
            }
        }
    }
    class LibraryForm : DpiForm
    {
        public readonly LibraryView View;
        public LibraryForm()
        {
            Text = "XL-Capture - Library"; Icon = AppIcon.Get(); BackColor = Theme.Paper; StartPosition = FormStartPosition.CenterScreen;
            var wa = Screen.PrimaryScreen.WorkingArea; ClientSize = new Size(Math.Min(wa.Width - 80, Dpi.S(1180)), Math.Min(wa.Height - 100, Dpi.S(740)));
            View = new LibraryView { Dock = DockStyle.Fill }; Controls.Add(View);
        }
        public string DebugBounds() { return View.DebugBounds(); }
    }
}