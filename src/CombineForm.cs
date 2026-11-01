// Add videos: the videos to join to the one open in the editor (from the XL-Capture library or from this computer), shown in the order they will be joined, which
// can be changed here (Snagit's Combine Videos dialog, studied with REA).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace SnapLite
{
    class CombineForm : DpiForm
    {
        public List<string> Order { get { return list.Items.Cast<ListViewItem>().Select(i => (string)i.Tag).ToList(); } }
        readonly ListView list; readonly string current; readonly FlatButton up, down, remove, combine; readonly Label count;
        public CombineForm(string current, double currentLength, List<string> added)
        {
            DesignPixels = true; this.current = current;
            Text = "Add videos"; Icon = AppIcon.Get(); BackColor = Theme.Sheet; ForeColor = Theme.Ink; Font = Theme.Body(9f); FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent; AutoScaleDimensions = new SizeF(96f, 96f); AutoScaleMode = AutoScaleMode.Dpi; ClientSize = new Size(720, 440);
            Controls.Add(new Label { Text = "The videos are joined in this order, the first one first.", Location = new Point(20, 16), Size = new Size(680, 24), ForeColor = Theme.Slate, Font = Theme.Body(10f) });
            list = new ListView { Location = new Point(20, 48), Size = new Size(680, 230), View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false, BorderStyle = BorderStyle.FixedSingle, BackColor = Color.White, ForeColor = Theme.Ink, Font = Theme.Body(10f), AccessibleName = "Videos to join, in order" };
            list.Columns.Add("Video", 410); list.Columns.Add("Length", 120, HorizontalAlignment.Right); list.Columns.Add("Size", 120, HorizontalAlignment.Right);
            list.SelectedIndexChanged += delegate { Sync(); };
            Controls.Add(list);
            AddItem(current, currentLength, true);
            foreach (var p in added) AddItem(p, -1, false);
            var lib = new FlatButton("Add from library...", false) { Location = new Point(20, 292), Size = new Size(176, 36), Icon = Ic.Library }; lib.Click += delegate { FromLibrary(); };
            var pc = new FlatButton("Add from computer...", false) { Location = new Point(204, 292), Size = new Size(190, 36), Icon = Ic.Folder }; pc.Click += delegate { FromComputer(); };
            up = new FlatButton("Move up", false) { Location = new Point(404, 292), Size = new Size(96, 36), Quiet = true }; up.Click += delegate { Move(-1); };
            down = new FlatButton("Move down", false) { Location = new Point(504, 292), Size = new Size(104, 36), Quiet = true }; down.Click += delegate { Move(1); };
            remove = new FlatButton("Remove", false) { Location = new Point(612, 292), Size = new Size(88, 36), Quiet = true }; remove.Click += delegate { Remove(); };
            count = new Label { Location = new Point(20, 392), Size = new Size(430, 24), ForeColor = Theme.Slate, Font = Theme.Body(10f), AccessibleRole = AccessibleRole.StatusBar };
            combine = new FlatButton("Join videos", true) { Location = new Point(468, 384), Size = new Size(130, 38), DialogResult = DialogResult.OK };
            var cancel = new FlatButton("Cancel", false) { Location = new Point(606, 384), Size = new Size(94, 38), DialogResult = DialogResult.Cancel };
            Controls.AddRange(new Control[] { lib, pc, up, down, remove, count, combine, cancel }); AcceptButton = combine; CancelButton = cancel;
            if (list.Items.Count > 1) list.Items[1].Selected = true;
            Sync();
        }
        void AddItem(string path, double length, bool thisOne)
        {
            long bytes = 0; try { bytes = new FileInfo(path).Length; } catch { }
            var it = new ListViewItem(Path.GetFileName(path) + (thisOne ? "  (the video open now)" : "")) { Tag = path };
            it.SubItems.Add(length >= 0 ? VideoView.Fmt(length) : "...");
            it.SubItems.Add(bytes > 1048576 ? (bytes / 1048576.0).ToString("0.0") + " MB" : Math.Max(1, bytes / 1024) + " KB");
            list.Items.Add(it);
            if (length < 0)
                ThreadPool.QueueUserWorkItem(delegate
                {
                    double len = 0; try { int fps; len = MediaBridge.Info(path, out fps).TotalSeconds; } catch { }
                    try { BeginInvoke((Action)delegate { if (!IsDisposed) { it.SubItems[1].Text = len > 0 ? VideoView.Fmt(len) : "?"; Sync(); } }); } catch { }
                });
        }
        void FromLibrary() { using (var d = new LibraryVideoPicker(current)) if (d.ShowDialog(this) == DialogResult.OK) foreach (var p in d.Chosen) AddItem(p, -1, false); Sync(); }
        void FromComputer()
        {
            using (var d = new OpenFileDialog { Title = "Add videos", Multiselect = true, InitialDirectory = Settings.Folder, Filter = "Videos|*.mp4;*.m4v;*.mov;*.wmv;*.avi|All files|*.*" })
                if (d.ShowDialog(this) == DialogResult.OK) foreach (var p in d.FileNames) AddItem(p, -1, false);
            Sync();
        }
        void Move(int d)
        {
            if (list.SelectedItems.Count == 0) return;
            var it = list.SelectedItems[0]; int i = it.Index, j = i + d; if (j < 0 || j >= list.Items.Count) return;
            list.BeginUpdate(); list.Items.RemoveAt(i); list.Items.Insert(j, it); it.Selected = true; list.EndUpdate(); list.Focus(); Sync();
        }
        void Remove()
        {
            if (list.SelectedItems.Count == 0) return;
            var it = list.SelectedItems[0]; if (it.Index == 0 && (string)it.Tag == current && list.Items.Cast<ListViewItem>().Count(x => (string)x.Tag == current) == 1) return;      // the video open now stays
            int i = it.Index; list.Items.Remove(it); if (list.Items.Count > 0) list.Items[Math.Min(i, list.Items.Count - 1)].Selected = true; Sync();
        }
        void Sync()
        {
            int i = list.SelectedItems.Count > 0 ? list.SelectedItems[0].Index : -1;
            up.Enabled = i > 0; down.Enabled = i >= 0 && i < list.Items.Count - 1;
            bool isOpenOne = i >= 0 && (string)list.Items[i].Tag == current && list.Items.Cast<ListViewItem>().Count(x => (string)x.Tag == current) == 1;
            remove.Enabled = i >= 0 && !isOpenOne;
            combine.Enabled = list.Items.Count >= 2;
            count.Text = list.Items.Count + (list.Items.Count == 1 ? " video" : " videos") + ". Undo puts the open video back.";
        }
    }

    // The videos in the XL-Capture library (the recordings folder), newest first, to choose from.
    class LibraryVideoPicker : DpiForm
    {
        public List<string> Chosen = new List<string>();
        readonly ListView list; readonly FlatButton add;
        public LibraryVideoPicker(string exclude)
        {
            DesignPixels = true;
            Text = "Add from the XL-Capture library"; Icon = AppIcon.Get(); BackColor = Theme.Sheet; ForeColor = Theme.Ink; Font = Theme.Body(9f); FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent; AutoScaleDimensions = new SizeF(96f, 96f); AutoScaleMode = AutoScaleMode.Dpi; ClientSize = new Size(640, 430);
            Controls.Add(new Label { Text = "Choose one or more videos (hold Ctrl or Shift to choose several).", Location = new Point(20, 16), Size = new Size(600, 24), ForeColor = Theme.Slate, Font = Theme.Body(10f) });
            list = new ListView { Location = new Point(20, 48), Size = new Size(600, 280), View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = true, BorderStyle = BorderStyle.FixedSingle, BackColor = Color.White, ForeColor = Theme.Ink, Font = Theme.Body(10f), AccessibleName = "Videos in the library" };
            list.Columns.Add("Video", 270); list.Columns.Add("Recorded", 210); list.Columns.Add("Size", 100, HorizontalAlignment.Right);
            try
            {
                if (Directory.Exists(Settings.Folder))
                    foreach (var f in new DirectoryInfo(Settings.Folder).GetFiles().Where(x => { var e = x.Extension.ToLowerInvariant(); return (e == ".mp4" || e == ".avi") && !string.Equals(x.FullName, exclude, StringComparison.OrdinalIgnoreCase); }).OrderByDescending(x => x.LastWriteTime))
                    {
                        var it = new ListViewItem(Path.GetFileNameWithoutExtension(f.Name)) { Tag = f.FullName };
                        it.SubItems.Add(f.LastWriteTime.ToString("d MMM yyyy  h:mm tt")); it.SubItems.Add(f.Length > 1048576 ? (f.Length / 1048576.0).ToString("0.0") + " MB" : Math.Max(1, f.Length / 1024) + " KB");
                        list.Items.Add(it);
                    }
            }
            catch { }
            Controls.Add(list);
            var none = new Label { Text = "There are no other videos in the library yet.", Location = new Point(20, 340), Size = new Size(600, 24), ForeColor = Theme.Slate, Font = Theme.Body(10f), Visible = list.Items.Count == 0 };
            add = new FlatButton("Add", true) { Location = new Point(420, 376), Size = new Size(110, 38), Enabled = false };
            var cancel = new FlatButton("Cancel", false) { Location = new Point(538, 376), Size = new Size(82, 38), DialogResult = DialogResult.Cancel };
            add.Click += delegate { Accept(); };
            list.SelectedIndexChanged += delegate { add.Enabled = list.SelectedItems.Count > 0; add.Text = list.SelectedItems.Count > 1 ? "Add " + list.SelectedItems.Count : "Add"; };
            list.DoubleClick += delegate { Accept(); };
            Controls.AddRange(new Control[] { none, add, cancel }); CancelButton = cancel;
        }
        void Accept() { if (list.SelectedItems.Count == 0) return; Chosen = list.SelectedItems.Cast<ListViewItem>().Select(i => (string)i.Tag).ToList(); DialogResult = DialogResult.OK; Close(); }
    }
}
