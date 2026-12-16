// A video of a session recording: while the clicks are turned into steps, the screen being recorded is also filmed, and when the session is saved the film is
// saved beside it as an MP4 (same name as the session). It pauses with the session; starting the session again starts the film again; cancelling throws it away.
// The pointer is drawn in, with the same highlight and click rings as a video recording. The recording bar and panels keep themselves out of the picture.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace SnapLite
{
    static class SessionVideo
    {
        const int Fps = 15, MaxWidth = 1920;      // a 4K screen is filmed at 1920 across: small files, and the capture keeps up while the session takes its screenshots
        static Thread th; static volatile bool stop; static AviWriter avi; static string tmp; static Rectangle area; static int w, h;
        static readonly Stopwatch clock = new Stopwatch(); static TimeSpan pausedFor; static readonly object gate = new object();
        public static bool Running { get { return th != null; } }
        static Mic mic; static SystemAudio sys; static string wavMic, wavSys; static bool haveMic, haveSys;      // the sound, when the session tab says so

        // what to film: the window or the part of the screen chosen, otherwise the whole monitor the recording starts on
        public static Rectangle AreaFor(string mode, Rectangle chosen, IntPtr window)
        {
            Rectangle r;
            if ((mode == "area" || mode == "monitor") && chosen.Width > 16 && chosen.Height > 16) r = chosen;
            else r = (window != IntPtr.Zero ? Screen.FromHandle(window) : Screen.FromPoint(Cursor.Position)).Bounds;
            return r;
        }

        public static void Start(Rectangle r)
        {
            Discard();
            lock (gate)
            {
                area = new Rectangle(r.X, r.Y, Math.Max(2, r.Width & ~1), Math.Max(2, r.Height & ~1));
                float k = Math.Min(1f, MaxWidth / (float)area.Width); w = Math.Max(2, (int)(area.Width * k) & ~1); h = Math.Max(2, (int)(area.Height * k) & ~1);
                tmp = Path.Combine(Path.GetTempPath(), "xlcapture-session-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".avi");
                try { avi = new AviWriter(tmp, w, h, Fps); } catch { avi = null; return; }
                haveMic = haveSys = false; wavMic = Path.ChangeExtension(tmp, ".mic.wav"); wavSys = Path.ChangeExtension(tmp, ".sys.wav");
                mic = null; sys = null;
                if (Settings.SesVideoMic && Mic.Available) { var m = new Mic(); if (m.Start(wavMic)) mic = m; }
                if (Settings.SesVideoSys && SystemAudio.Available) { var a = new SystemAudio(); if (a.Start(wavSys)) sys = a; }
                stop = false; pausedFor = TimeSpan.Zero; clock.Restart(); CursorFx.Start();
                th = new Thread(Loop) { IsBackground = true, Name = "session video", Priority = ThreadPriority.BelowNormal }; th.Start();
            }
        }

        // the film's own clock: it does not run while the session is paused
        static double Seconds() { return (clock.Elapsed - pausedFor).TotalSeconds; }

        static void Loop()
        {
            long tick = 0; byte[] last = null; Bitmap small = w == area.Width && h == area.Height ? null : new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            try
            {
                while (!stop)
                {
                    if (SessionRecorder.Paused)
                    {
                        var p0 = clock.Elapsed; if (mic != null) mic.Pause(true); if (sys != null) sys.Pause(true);
                        while (SessionRecorder.Paused && !stop) Thread.Sleep(30); pausedFor += clock.Elapsed - p0;
                        if (mic != null) mic.Pause(false); if (sys != null) sys.Pause(false); continue;
                    }
                    long want = (long)(Seconds() * Fps);
                    if (want < tick) { Thread.Sleep(4); continue; }
                    try
                    {
                        using (var bmp = Native.Grab(area, false))
                        {
                            Native.DrawCursor(bmp, area.Location); CursorFx.Draw(bmp, area);
                            if (small != null)
                            {
                                using (var g = Graphics.FromImage(small)) { g.InterpolationMode = InterpolationMode.HighQualityBilinear; g.PixelOffsetMode = PixelOffsetMode.Half; g.DrawImage(bmp, 0, 0, w, h); }
                                last = avi.Encode(small);
                            }
                            else last = avi.Encode(bmp);
                        }
                    }
                    catch { if (last == null) { Thread.Sleep(30); continue; } }
                    // late? the last picture is repeated so the film keeps real time
                    do { avi.Add(last); tick++; } while (tick < (long)(Seconds() * Fps) && !stop && tick - want < 4);
                }
            }
            finally { if (small != null) small.Dispose(); }
        }

        static void Halt()
        {
            var t = th; if (t == null) return; stop = true; t.Join(3000); th = null; CursorFx.Stop(); clock.Stop();
            if (mic != null) { try { mic.Stop(); haveMic = mic.HasAudio; } catch { } mic = null; }
            if (sys != null) { try { sys.Stop(); haveSys = sys.HasAudio; } catch { } sys = null; }
        }

        // the session was cancelled or started again: the film so far goes
        public static void Discard()
        {
            lock (gate)
            {
                Halt();
                if (avi != null) { try { avi.Finish(null, 0); } catch { } avi = null; }
                if (tmp != null) { try { File.Delete(tmp); File.Delete(wavMic); File.Delete(wavSys); } catch { } tmp = null; }
            }
        }

        // the session was saved at sessionPath: the film becomes an MP4 beside it, made on another thread (done says where it went, or null when it could not be made)
        public static string VideoPathFor(string sessionPath) { return Path.ChangeExtension(sessionPath, ".mp4"); }
        public static void Finish(string mp4, Action<string, string> done)
        {
            AviWriter a; string t; int fw, fh; var wavs = new System.Collections.Generic.List<string>();
            lock (gate) { Halt(); a = avi; t = tmp; avi = null; tmp = null; fw = w; fh = h; if (haveMic) wavs.Add(wavMic); if (haveSys) wavs.Add(wavSys); }
            if (a == null || t == null) { if (done != null) done(null, "no film was recorded"); return; }
            bool any = a.Frames > 0; string mix = null; long mixBytes = 0;
            try { if (wavs.Count > 0) { mix = t + ".pcm"; mixBytes = WavMix.Mix(wavs, mix); if (mixBytes < 4) mix = null; } } catch { mix = null; }      // the microphone and system audio, mixed
            try { a.Finish(mix, mixBytes); } catch (Exception ex) { if (done != null) done(null, ex.Message); return; }
            foreach (var wv in wavs) try { File.Delete(wv); } catch { }
            if (mix != null) try { File.Delete(mix); } catch { }
            if (!any) { try { File.Delete(t); } catch { } if (done != null) done(null, "no film was recorded"); return; }
            new Thread(delegate()
            {
                string err = null, part = Path.Combine(Path.GetTempPath(), "xlcapture-session-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".mp4");      // made in the temp folder, then moved: the encoder may not write into every folder
                try
                {
                    bool ok = MediaBridge.Fast(t, part, fw, fh, Fps, mix != null, out err) || MediaBridge.Mp4(t, null, part, fw, fh, Fps, delegate(double pc) { }, out err);
                    if (ok && File.Exists(part)) { if (File.Exists(mp4)) File.Delete(mp4); File.Move(part, mp4); err = null; }
                    else if (string.IsNullOrEmpty(err)) err = "the video could not be made";
                }
                catch (Exception ex) { err = ex.Message; }
                finally { try { File.Delete(t); } catch { } try { if (File.Exists(part)) File.Delete(part); } catch { } }
                if (done != null) done(err == null ? mp4 : null, err);
            }) { IsBackground = true, Name = "session video save" }.Start();
        }
    }
}
