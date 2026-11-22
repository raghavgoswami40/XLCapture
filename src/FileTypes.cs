// Opening XL-Capture's own files from File Explorer. A video project (.xlvideo) and a shared session (.xlsession) are registered for the person
// (no administrator rights needed), so a double-click opens them in XL-Capture. When XL-Capture is already running, the new copy hands the file to the running one and closes.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SnapLite
{
    static class FileTypes
    {
        public const string ProgId = "XLCapture.VideoProject", SessionProgId = "XLCapture.Session";
        [DllImport("shell32.dll")] static extern void SHChangeNotify(int eventId, uint flags, IntPtr a, IntPtr b);

        // .xlvideo and .xlsession open with this copy of XL-Capture (written again only when they point somewhere else, e.g. after a move or an update).
        // A .clicktrail belongs to ClickTrail as well: XL-Capture is added to its "Open with" list and whatever opens it now is left as it is.
        public static void Register()
        {
            bool changed = Associate(VProject.Ext, ProgId, "XL-Capture video project", "Open in the XL-Capture video editor", "application/x-xlcapture-video-project", true);
            changed |= Associate(SessionDoc.ShareExt, SessionProgId, "XL-Capture session", "Open in XL-Capture", "application/x-xlcapture-session", true);
            changed |= Associate(SessionDoc.Ext, SessionProgId, "XL-Capture session", "Open in XL-Capture", null, false);
            if (changed) SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);      // Explorer shows the new icon and opens with it at once
        }
        // true when something was written
        static bool Associate(string ext, string progId, string name, string verb, string contentType, bool makeDefault)
        {
            try
            {
                string exe = Application.ExecutablePath, cmd = "\"" + exe + "\" \"%1\"";
                bool progOk, extOk;
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + progId + @"\shell\open\command")) progOk = k != null && string.Equals(k.GetValue("") as string, cmd, StringComparison.OrdinalIgnoreCase);
                using (var e = Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + ext))
                using (var o = e == null ? null : e.OpenSubKey("OpenWithProgids"))
                    extOk = e != null && (!makeDefault || (e.GetValue("") as string) == progId) && o != null && Array.IndexOf(o.GetValueNames(), progId) >= 0;
                if (progOk && extOk) return false;
                using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ext))
                {
                    if (makeDefault) { k.SetValue("", progId); if (contentType != null) k.SetValue("Content Type", contentType); }
                    using (var o = k.CreateSubKey("OpenWithProgids")) o.SetValue(progId, new byte[0], RegistryValueKind.None);
                }
                using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + progId))
                {
                    k.SetValue("", name);
                    using (var i = k.CreateSubKey("DefaultIcon")) i.SetValue("", "\"" + exe + "\",0");
                    using (var o = k.CreateSubKey(@"shell\open")) o.SetValue("", verb);
                    using (var c = k.CreateSubKey(@"shell\open\command")) c.SetValue("", cmd);
                }
                return true;
            }
            catch { return false; }
        }

        // ---- handing files to the copy that is already running
        static string PipeName { get { return "XL-Capture.Open." + Environment.UserName; } }
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);

        // false: nothing is listening (an older copy is running), or it could not be reached
        public static bool Send(IList<string> files)
        {
            try
            {
                AllowSetForegroundWindow(-1);      // the running copy may bring its window to the front
                using (var c = new NamedPipeClientStream(".", PipeName, PipeDirection.Out))
                {
                    c.Connect(1500);
                    using (var w = new StreamWriter(c)) foreach (var f in files) w.WriteLine(Path.GetFullPath(f));
                }
                return true;
            }
            catch { return false; }
        }
        // the running copy: each file another copy hands over is opened (on the window thread, through `open`)
        public static void Listen(Action<string> open)
        {
            new Thread(delegate()
            {
                while (true)
                {
                    try
                    {
                        using (var s = new NamedPipeServerStream(PipeName, PipeDirection.In, 1))
                        {
                            s.WaitForConnection();
                            using (var r = new StreamReader(s)) { string line; while ((line = r.ReadLine()) != null) if (line.Length > 0 && File.Exists(line)) open(line); }
                        }
                    }
                    catch { Thread.Sleep(500); }
                }
            }) { IsBackground = true, Name = "open files" }.Start();
        }
    }
}
