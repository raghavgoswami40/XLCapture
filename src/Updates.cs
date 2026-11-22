// Telling people when a newer XL-Capture is out. The releases live on the App Hub SharePoint site (a folder per version), which needs a sign-in, so the
// app reads one small file instead: latest.json, kept on the App Hub and shared with "Anyone with the link". It says the newest version (and a line or two
// of what is new). When it is newer than this copy, a notice offers to open the App Hub, where the person downloads and runs the new setup.
// tools\release.ps1 writes latest.json into dist\ with each release: upload it over the old one (same name, so its share link keeps working).
using System;
using System.Drawing;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace SnapLite
{
    static class Updates
    {
        public const string AppHubUrl = "https://xlyour.sharepoint.com/sites/AppHub/SitePages/CollabHome.aspx";
        // the "Anyone with the link" share link to latest.json on the App Hub. Empty: no automatic check (Help > Check for updates opens the App Hub).
        public const string LatestUrl = "";

        public static void OpenAppHub() { try { System.Diagnostics.Process.Start(AppHubUrl); } catch { } }

        // once a day, a little after XL-Capture starts, quietly
        public static void CheckLater(Control ui)
        {
            if (LatestUrl.Length == 0) return;
            new Thread(delegate()
            {
                Thread.Sleep(20000);
                string today = DateTime.Now.ToString("yyyy-MM-dd"); if (Settings.UpdateCheckedDay == today) return;
                string v, notes, err; if (!Read(LatestUrl, out v, out notes, out err)) return;
                Settings.UpdateCheckedDay = today; Settings.Save();
                if (Newer(v, Brand.Version) && v != Settings.UpdateSkip) try { ui.BeginInvoke((Action)delegate { Prompt(null, v, notes, true); }); } catch { }
            }) { IsBackground = true, Name = "update check" }.Start();
        }
        // Help > Check for updates
        public static void CheckNow(IWin32Window owner)
        {
            if (LatestUrl.Length == 0) { OpenAppHub(); return; }
            string v = null, notes = null, err = null; bool ok = false;
            var th = new Thread(delegate() { ok = Read(LatestUrl, out v, out notes, out err); }) { IsBackground = true }; th.Start();
            var sw = System.Diagnostics.Stopwatch.StartNew(); Cursor.Current = Cursors.WaitCursor;
            while (th.IsAlive && sw.ElapsedMilliseconds < 12000) { Application.DoEvents(); Thread.Sleep(20); }
            Cursor.Current = Cursors.Default;
            if (!ok)
            {
                if (MessageBox.Show(owner, "XL-Capture could not find out about new versions" + (string.IsNullOrEmpty(err) ? "." : " (" + err + ").") + "\n\nOpen the App Hub to look?", "Check for updates", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes) OpenAppHub();
                return;
            }
            Settings.UpdateCheckedDay = DateTime.Now.ToString("yyyy-MM-dd"); Settings.Save();
            if (Newer(v, Brand.Version)) Prompt(owner, v, notes, false);
            else MessageBox.Show(owner, "You have the latest version of XL-Capture (" + Brand.Version + ").", "Check for updates", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        // latest.json: {"version": "1.6.0", "notes": "what is new"}. What it says is only shown, never run.
        internal static bool Read(string from, out string version, out string notes, out string error)
        {
            version = notes = error = null;
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                string url = from;
                if (url.IndexOf("sharepoint.com", StringComparison.OrdinalIgnoreCase) >= 0 && url.IndexOf("download=1", StringComparison.OrdinalIgnoreCase) < 0) url += (url.Contains("?") ? "&" : "?") + "download=1";      // the file itself, not SharePoint's page about it
                string text;
                using (var wc = new WebClient()) { wc.Encoding = System.Text.Encoding.UTF8; wc.Headers[HttpRequestHeader.UserAgent] = "XL-Capture/" + Brand.Version; text = wc.DownloadString(url); }
                if (text.Length > 20000) { error = "the version file is too big"; return false; }
                var d = new System.Web.Script.Serialization.JavaScriptSerializer().DeserializeObject(text) as System.Collections.Generic.Dictionary<string, object>;
                if (d == null || !d.ContainsKey("version")) { error = "the version file could not be read"; return false; }
                version = Convert.ToString(d["version"]).Trim(); if (!Regex.IsMatch(version, @"^\d+(\.\d+){1,3}$")) { error = "the version file has no version number"; version = null; return false; }
                object n; notes = d.TryGetValue("notes", out n) ? Convert.ToString(n) : ""; if (notes.Length > 700) notes = notes.Substring(0, 700) + "...";
                return true;
            }
            catch (WebException ex) { error = ex.Response is HttpWebResponse ? "the App Hub answered " + (int)((HttpWebResponse)ex.Response).StatusCode : "no connection"; return false; }
            catch (Exception) { error = "the version file could not be read"; return false; }
        }
        public static bool Newer(string a, string b)
        {
            Version va, vb; return Version.TryParse(a, out va) && Version.TryParse(b, out vb) && va > vb;
        }

        static void Prompt(IWin32Window owner, string v, string notes, bool automatic)
        {
            using (var f = new Form
            {
                Text = "XL-Capture update", FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = owner == null, TopMost = owner == null,
                StartPosition = owner == null ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent, BackColor = Theme.White, ForeColor = Theme.Ink, Font = Theme.Body(10f), Icon = AppIcon.Get(), ClientSize = Dpi.S(500, 300)
            })
            {
                var head = new Label { Text = "XL-Capture " + v + " is available", AutoSize = false, Location = new Point(Dpi.S(28), Dpi.S(22)), Size = Dpi.S(444, 30), ForeColor = Theme.Ink, Font = Theme.Semi(13f) };
                var sub = new Label { Text = "You have version " + Brand.Version + ". Download the new setup from the App Hub (the " + v + " folder) and run it. Your captures, sessions and settings are kept.", AutoSize = false, Location = new Point(Dpi.S(28), Dpi.S(58)), Size = Dpi.S(444, 46), ForeColor = Theme.Slate, Font = Theme.Body(9.5f) };
                var what = new TextBox { Text = string.IsNullOrEmpty(notes) ? "" : notes.Replace("\r\n", "\n").Replace("\n", "\r\n"), Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None, BackColor = Theme.Sheet, ForeColor = Theme.Ink, Location = new Point(Dpi.S(28), Dpi.S(110)), Size = Dpi.S(444, 120), Font = Theme.Body(9.5f), TabStop = false, Visible = !string.IsNullOrEmpty(notes) };
                var open = new FlatButton("Open the App Hub", true) { Location = new Point(Dpi.S(28), Dpi.S(246)), Size = Dpi.S(190, 38), DialogResult = DialogResult.OK };
                var later = new FlatButton("Later", false) { Location = new Point(Dpi.S(226), Dpi.S(246)), Size = Dpi.S(100, 38), DialogResult = DialogResult.Cancel };
                var skip = new FlatButton("Skip this version", false) { Location = new Point(Dpi.S(334), Dpi.S(246)), Size = Dpi.S(138, 38), DialogResult = DialogResult.Ignore };
                f.Controls.AddRange(new Control[] { head, sub, what, open, later, skip }); f.AcceptButton = open; f.CancelButton = later;
                var r = f.ShowDialog(owner);
                if (r == DialogResult.OK) OpenAppHub();
                else if (r == DialogResult.Ignore) { Settings.UpdateSkip = v; Settings.Save(); }
            }
        }
    }
}
