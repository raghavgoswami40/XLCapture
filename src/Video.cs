// Screen recording: frames -> MJPEG AVI (or GIF), microphone -> WAV, then Windows' media composer makes the MP4.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Windows.Foundation;
using Windows.Media.Editing;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;
using Point = System.Drawing.Point;
using Size = System.Drawing.Size;

using Timer = System.Windows.Forms.Timer;

namespace SnapLite
{
    static class Winrt
    {
        public static T Wait<T>(IAsyncOperation<T> op) { var ev = new ManualResetEvent(false); op.Completed = delegate(IAsyncOperation<T> o, AsyncStatus s) { ev.Set(); }; ev.WaitOne(); return op.GetResults(); }
        public static void Wait(IAsyncAction op) { var ev = new ManualResetEvent(false); op.Completed = delegate(IAsyncAction o, AsyncStatus s) { ev.Set(); }; ev.WaitOne(); op.GetResults(); }
        public static void Wait<P>(IAsyncActionWithProgress<P> op, Action<P> progress)
        {
            var ev = new ManualResetEvent(false);
            if (progress != null) op.Progress = delegate(IAsyncActionWithProgress<P> o, P p) { progress(p); };
            op.Completed = delegate(IAsyncActionWithProgress<P> o, AsyncStatus s) { ev.Set(); }; ev.WaitOne(); op.GetResults();
        }
        public static void Wait<T, P>(IAsyncOperationWithProgress<T, P> op, Action<P> progress)
        {
            var ev = new ManualResetEvent(false);
            if (progress != null) op.Progress = delegate(IAsyncOperationWithProgress<T, P> o, P p) { progress(p); };
            op.Completed = delegate(IAsyncOperationWithProgress<T, P> o, AsyncStatus s) { ev.Set(); }; ev.WaitOne();
        }
    }

    // ------------------------------------------------------------------ microphone
    class Mic
    {
        [StructLayout(LayoutKind.Sequential)] struct WAVEFORMATEX { public ushort wFormatTag, nChannels; public uint nSamplesPerSec, nAvgBytesPerSec; public ushort nBlockAlign, wBitsPerSample, cbSize; }
        [StructLayout(LayoutKind.Sequential)] struct WAVEHDR { public IntPtr lpData; public uint dwBufferLength, dwBytesRecorded; public IntPtr dwUser; public uint dwFlags, dwLoops; public IntPtr lpNext, reserved; }
        [DllImport("winmm.dll")] static extern int waveInGetNumDevs();
        [DllImport("winmm.dll")] static extern int waveInOpen(out IntPtr h, int dev, ref WAVEFORMATEX f, IntPtr cb, IntPtr inst, int flags);
        [DllImport("winmm.dll")] static extern int waveInPrepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveInUnprepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveInAddBuffer(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveInStart(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveInStop(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveInReset(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveInClose(IntPtr h);

        IntPtr dev; readonly IntPtr[] hdrs = new IntPtr[6], bufs = new IntPtr[6]; Thread th; volatile bool run, paused; FileStream fs; long dataBytes;
        const int BufSize = 16384;
        public static bool Available { get { try { return waveInGetNumDevs() > 0; } catch { return false; } } }
        public volatile int Level;

        public bool Start(string wavPath)
        {
            var f = new WAVEFORMATEX { wFormatTag = 1, nChannels = 1, nSamplesPerSec = 44100, wBitsPerSample = 16, nBlockAlign = 2, nAvgBytesPerSec = 88200 };
            if (waveInOpen(out dev, -1, ref f, IntPtr.Zero, IntPtr.Zero, 0) != 0) return false;
            fs = new FileStream(wavPath, FileMode.Create); fs.Write(new byte[44], 0, 44); dataBytes = 0;
            int hs = Marshal.SizeOf(typeof(WAVEHDR));
            for (int i = 0; i < hdrs.Length; i++)
            {
                bufs[i] = Marshal.AllocHGlobal(BufSize); hdrs[i] = Marshal.AllocHGlobal(hs);
                var h = new WAVEHDR { lpData = bufs[i], dwBufferLength = BufSize }; Marshal.StructureToPtr(h, hdrs[i], false);
                waveInPrepareHeader(dev, hdrs[i], hs); waveInAddBuffer(dev, hdrs[i], hs);
            }
            run = true; waveInStart(dev);
            th = new Thread(Loop) { IsBackground = true }; th.Start();
            return true;
        }
        public void Pause(bool p) { paused = p; }
        void Loop()
        {
            int hs = Marshal.SizeOf(typeof(WAVEHDR)); var tmp = new byte[BufSize];
            while (run)
            {
                bool any = false;
                for (int i = 0; i < hdrs.Length; i++)
                {
                    var h = (WAVEHDR)Marshal.PtrToStructure(hdrs[i], typeof(WAVEHDR));
                    if ((h.dwFlags & 1) != 0 && h.dwBytesRecorded > 0)
                    {
                        Marshal.Copy(bufs[i], tmp, 0, (int)h.dwBytesRecorded);
                        int peak = 0; for (int k = 0; k + 1 < h.dwBytesRecorded; k += 64) peak = Math.Max(peak, Math.Abs((short)(tmp[k] | (tmp[k + 1] << 8)))); Level = peak;
                        if (!paused) { fs.Write(tmp, 0, (int)h.dwBytesRecorded); dataBytes += h.dwBytesRecorded; }
                        h.dwFlags &= ~1u; h.dwBytesRecorded = 0; Marshal.StructureToPtr(h, hdrs[i], false); waveInAddBuffer(dev, hdrs[i], hs); any = true;
                    }
                }
                if (!any) Thread.Sleep(15);
            }
        }
        public void Stop()
        {
            if (!run) return; run = false; if (th != null) th.Join(500);
            waveInStop(dev); waveInReset(dev); int hs = Marshal.SizeOf(typeof(WAVEHDR));
            for (int i = 0; i < hdrs.Length; i++) { waveInUnprepareHeader(dev, hdrs[i], hs); Marshal.FreeHGlobal(hdrs[i]); Marshal.FreeHGlobal(bufs[i]); }
            waveInClose(dev);
            fs.Position = 0;
            var w = new BinaryWriter(fs);
            w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write((int)(36 + dataBytes)); w.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16); w.Write((short)1); w.Write((short)1);
            w.Write(44100); w.Write(88200); w.Write((short)2); w.Write((short)16); w.Write(Encoding.ASCII.GetBytes("data")); w.Write((int)dataBytes); w.Flush();
            fs.Dispose();
        }
        public bool HasAudio { get { return dataBytes > 4000; } }
    }

    // ------------------------------------------------------------------ sound for the AVI
    // The microphone's wav and the system sound's wav mixed into one stereo 16-bit 44.1 kHz track (a raw file), so the AVI carries its own sound and one
    // conversion makes the MP4.
    static class WavMix
    {
        public const int Rate = 44100;
        class Src : IDisposable
        {
            readonly FileStream fs; readonly BinaryReader br; int ch, rate; long left; double step, frac; short pl, pr, nl, nr; int zeros;
            public Src(string path)
            {
                fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16); br = new BinaryReader(fs);
                try
                {
                    fs.Position = 12; bool got = false;
                    while (fs.Position + 8 <= fs.Length)
                    {
                        string id = Encoding.ASCII.GetString(br.ReadBytes(4)); long size = br.ReadUInt32(); long next = fs.Position + size + (size & 1);
                        if (id == "fmt ") { int tag = br.ReadInt16(); ch = br.ReadInt16(); rate = br.ReadInt32(); br.ReadInt32(); br.ReadInt16(); int bits = br.ReadInt16(); if (tag != 1 || bits != 16 || ch < 1 || ch > 2 || rate < 8000) throw new InvalidDataException("not 16-bit PCM"); got = true; fs.Position = next; }
                        else if (id == "data") { if (!got) throw new InvalidDataException("no format"); left = Math.Min(size, fs.Length - fs.Position); break; }
                        else fs.Position = next;
                    }
                    if (!got || left <= 0) throw new InvalidDataException("no sound");
                }
                catch { fs.Dispose(); throw; }
                step = rate / (double)Rate; Read(out pl, out pr); Read(out nl, out nr);
            }
            void Read(out short l, out short r)
            {
                if (left < ch * 2) { zeros++; l = r = 0; return; }
                l = br.ReadInt16(); r = ch >= 2 ? br.ReadInt16() : l; left -= ch * 2;
            }
            public bool Done { get { return zeros >= 2; } }
            public void Next(out int l, out int r)
            {
                while (frac >= 1.0) { pl = nl; pr = nr; Read(out nl, out nr); frac -= 1.0; }
                l = (int)(pl + (nl - pl) * frac); r = (int)(pr + (nr - pr) * frac); frac += step;
            }
            public void Dispose() { br.Close(); }
        }
        // returns the bytes written to the raw file (0: no usable sound)
        public static long Mix(IList<string> wavs, string rawPath)
        {
            var srcs = new List<Src>();
            try
            {
                foreach (var w in wavs) { try { if (File.Exists(w)) srcs.Add(new Src(w)); } catch { } }
                if (srcs.Count == 0) return 0;
                long bytes = 0; var buf = new byte[1 << 16]; int n = 0;
                using (var o = new FileStream(rawPath, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                {
                    while (srcs.Any(x => !x.Done))
                    {
                        int l = 0, r = 0;
                        foreach (var x in srcs) { int a, b; x.Next(out a, out b); l += a; r += b; }
                        l = Math.Max(-32768, Math.Min(32767, l)); r = Math.Max(-32768, Math.Min(32767, r));
                        buf[n++] = (byte)(l & 255); buf[n++] = (byte)((l >> 8) & 255); buf[n++] = (byte)(r & 255); buf[n++] = (byte)((r >> 8) & 255);
                        if (n == buf.Length) { o.Write(buf, 0, n); bytes += n; n = 0; }
                    }
                    if (n > 0) { o.Write(buf, 0, n); bytes += n; }
                }
                return bytes;
            }
            finally { foreach (var x in srcs) x.Dispose(); }
        }
    }

    // ------------------------------------------------------------------ MJPEG AVI
    class AviWriter
    {
        readonly string tempFrames, path; readonly FileStream fr; readonly List<int> sizes = new List<int>(); readonly int w, h, fps; readonly ImageCodecInfo jpeg; readonly EncoderParameters ep;
        public AviWriter(string path, int w, int h, int fps)
        {
            this.path = path; this.w = w; this.h = h; this.fps = fps; tempFrames = path + ".frames";
            fr = new FileStream(tempFrames, FileMode.Create); jpeg = Exporter.Codec(ImageFormat.Jpeg);
            ep = new EncoderParameters(1); ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 82L);
        }
        public byte[] Encode(Bitmap frame)
        {
            using (var ms = new MemoryStream()) { frame.Save(ms, jpeg, ep); return ms.ToArray(); }
        }
        public void Add(byte[] jpg) { fr.Write(jpg, 0, jpg.Length); if ((jpg.Length & 1) == 1) { fr.WriteByte(0); sizes.Add(jpg.Length + 1); } else sizes.Add(jpg.Length); realSizes.Add(jpg.Length); }
        readonly List<int> realSizes = new List<int>();
        public int Frames { get { return sizes.Count; } }
        // the file: the pictures and, when there is sound, a stereo 16-bit 44.1 kHz PCM track (from WavMix) cut into one piece per picture
        public void Finish(string pcm = null, long pcmBytes = 0)
        {
            fr.Flush(); fr.Dispose();
            int n = sizes.Count; const int blockAlign = 4; bool aud = pcm != null && pcmBytes >= blockAlign && n > 0;
            long audBytes = aud ? (pcmBytes / blockAlign) * blockAlign : 0;
            var asz = new int[n];
            if (aud) { long done = 0; for (int i = 0; i < n; i++) { long upto = i == n - 1 ? audBytes : (audBytes * (i + 1) / n / blockAlign) * blockAlign; asz[i] = (int)(upto - done); done = upto; } }
            int na = asz.Count(x => x > 0);
            long moviBytes = 4 + sizes.Sum(x => 8L + x) + asz.Where(x => x > 0).Sum(x => 8L + x);
            using (var o = new FileStream(path, FileMode.Create)) using (var bw = new BinaryWriter(o))
            {
                Action<string> cc = delegate(string t) { bw.Write(Encoding.ASCII.GetBytes(t)); };
                int hdrlSize = 4 + 8 + 56 + 8 + 4 + 8 + 56 + 8 + 40 + (aud ? 8 + 4 + 8 + 56 + 8 + 18 : 0);      // 'hdrl' + avih + LIST strl(strh strf) [+ LIST strl(strh strf) for the sound]
                int entries = n + na;
                long riff = 4 + (8 + hdrlSize) + (8 + moviBytes) + (8 + 16L * entries);
                cc("RIFF"); bw.Write((int)riff); cc("AVI ");
                cc("LIST"); bw.Write(hdrlSize); cc("hdrl");
                cc("avih"); bw.Write(56); bw.Write(1000000 / fps); bw.Write(0); bw.Write(0); bw.Write(0x10); bw.Write(n); bw.Write(0); bw.Write(aud ? 2 : 1); bw.Write(w * h * 3); bw.Write(w); bw.Write(h); bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0);
                cc("LIST"); bw.Write(4 + 8 + 56 + 8 + 40); cc("strl");
                cc("strh"); bw.Write(56); cc("vids"); cc("MJPG"); bw.Write(0); bw.Write((short)0); bw.Write((short)0); bw.Write(0); bw.Write(1); bw.Write(fps); bw.Write(0); bw.Write(n); bw.Write(w * h * 3); bw.Write(-1); bw.Write(0); bw.Write((short)0); bw.Write((short)0); bw.Write((short)w); bw.Write((short)h);
                cc("strf"); bw.Write(40); bw.Write(40); bw.Write(w); bw.Write(h); bw.Write((short)1); bw.Write((short)24); cc("MJPG"); bw.Write(w * h * 3); bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0);
                if (aud)
                {
                    cc("LIST"); bw.Write(4 + 8 + 56 + 8 + 18); cc("strl");
                    cc("strh"); bw.Write(56); cc("auds"); bw.Write(0); bw.Write(0); bw.Write((short)0); bw.Write((short)0); bw.Write(0); bw.Write(1); bw.Write(WavMix.Rate); bw.Write(0); bw.Write((int)(audBytes / blockAlign)); bw.Write(WavMix.Rate * blockAlign / 4); bw.Write(-1); bw.Write(blockAlign); bw.Write(0L);
                    cc("strf"); bw.Write(18); bw.Write((short)1); bw.Write((short)2); bw.Write(WavMix.Rate); bw.Write(WavMix.Rate * blockAlign); bw.Write((short)blockAlign); bw.Write((short)16); bw.Write((short)0);
                }
                cc("LIST"); bw.Write((int)moviBytes); cc("movi");
                bw.Flush();
                var idx = new List<long[]>(entries);      // stream (0 picture, 1 sound), offset, size
                long off = 4;
                using (var src = new FileStream(tempFrames, FileMode.Open)) using (var snd = aud ? new FileStream(pcm, FileMode.Open, FileAccess.Read) : null)
                {
                    var buf = new byte[1 << 16];
                    for (int fi = 0; fi < n; fi++)
                    {
                        cc("00dc"); bw.Write(realSizes[fi]); int left = sizes[fi]; while (left > 0) { int r = src.Read(buf, 0, Math.Min(buf.Length, left)); if (r <= 0) break; bw.Write(buf, 0, r); left -= r; }
                        idx.Add(new long[] { 0, off, realSizes[fi] }); off += 8 + sizes[fi];
                        if (asz[fi] > 0)
                        {
                            cc("01wb"); bw.Write(asz[fi]); left = asz[fi]; while (left > 0) { int r = snd.Read(buf, 0, Math.Min(buf.Length, left)); if (r <= 0) break; bw.Write(buf, 0, r); left -= r; }
                            idx.Add(new long[] { 1, off, asz[fi] }); off += 8 + asz[fi];
                        }
                    }
                }
                cc("idx1"); bw.Write(16 * entries);
                foreach (var e in idx) { cc(e[0] == 0 ? "00dc" : "01wb"); bw.Write(0x10); bw.Write((int)e[1]); bw.Write((int)e[2]); }
            }
            try { File.Delete(tempFrames); } catch { }
        }
        public void Abort() { try { fr.Dispose(); File.Delete(tempFrames); } catch { } }
    }

    // ------------------------------------------------------------------ GIF
    class GifWriter
    {
        readonly Stream s; readonly int w, h; readonly byte[] pal = new byte[768]; readonly byte[] lut = new byte[32768];
        public GifWriter(Stream s, int w, int h, IList<byte[]> samples) { this.s = s; this.w = w; this.h = h; BuildPalette(samples); WriteHeader(); }

        class Box { public List<int> Bins; public int Count; }
        void BuildPalette(IList<byte[]> samples)
        {
            var hist = new int[32768];
            foreach (var bgra in samples) for (int i = 0; i + 3 < bgra.Length; i += 4 * 3) hist[((bgra[i + 2] >> 3) << 10) | ((bgra[i + 1] >> 3) << 5) | (bgra[i] >> 3)]++;
            var all = new List<int>(); for (int i = 0; i < 32768; i++) if (hist[i] > 0) all.Add(i);
            if (all.Count == 0) all.Add(0);
            var boxes = new List<Box> { new Box { Bins = all, Count = all.Sum(b => hist[b]) } };
            while (boxes.Count < 256)
            {
                var big = boxes.Where(b => b.Bins.Count > 1).OrderByDescending(b => b.Count).FirstOrDefault(); if (big == null) break;
                int[] mn = { 31, 31, 31 }, mx = { 0, 0, 0 };
                foreach (var b in big.Bins) { int[] c = { b >> 10, (b >> 5) & 31, b & 31 }; for (int k = 0; k < 3; k++) { mn[k] = Math.Min(mn[k], c[k]); mx[k] = Math.Max(mx[k], c[k]); } }
                int ch = 0; for (int k = 1; k < 3; k++) if (mx[k] - mn[k] > mx[ch] - mn[ch]) ch = k;
                int shift = ch == 0 ? 10 : ch == 1 ? 5 : 0;
                var sorted = big.Bins.OrderBy(b => (b >> shift) & 31).ToList(); int half = big.Count / 2, acc = 0, cut = 0;
                for (; cut < sorted.Count - 1; cut++) { acc += hist[sorted[cut]]; if (acc >= half) break; }
                var a = sorted.Take(cut + 1).ToList(); var bb = sorted.Skip(cut + 1).ToList(); if (bb.Count == 0) break;
                boxes.Remove(big); boxes.Add(new Box { Bins = a, Count = a.Sum(x => hist[x]) }); boxes.Add(new Box { Bins = bb, Count = bb.Sum(x => hist[x]) });
            }
            for (int i = 0; i < boxes.Count; i++)
            {
                long r = 0, g = 0, b = 0, n = 0;
                foreach (var bin in boxes[i].Bins) { int c = hist[bin]; r += (bin >> 10) * c; g += ((bin >> 5) & 31) * c; b += (bin & 31) * c; n += c; lut[bin] = (byte)i; }
                n = Math.Max(1, n); pal[i * 3] = (byte)Math.Min(255, (r * 8 / n) + 4); pal[i * 3 + 1] = (byte)Math.Min(255, (g * 8 / n) + 4); pal[i * 3 + 2] = (byte)Math.Min(255, (b * 8 / n) + 4);
            }
            // colours not seen in the samples: nearest palette entry
            int used = boxes.Count; var seen = new bool[32768]; foreach (var bx in boxes) foreach (var bin in bx.Bins) seen[bin] = true;
            for (int bin = 0; bin < 32768; bin++) if (!seen[bin])
                {
                    int r = (bin >> 10) * 8 + 4, g = ((bin >> 5) & 31) * 8 + 4, b = (bin & 31) * 8 + 4, best = 0, bd = int.MaxValue;
                    for (int i = 0; i < used; i++) { int dr = pal[i * 3] - r, dg = pal[i * 3 + 1] - g, db = pal[i * 3 + 2] - b, d = dr * dr + dg * dg + db * db; if (d < bd) { bd = d; best = i; } }
                    lut[bin] = (byte)best;
                }
        }
        void WriteHeader()
        {
            var bw = new BinaryWriter(s);
            bw.Write(Encoding.ASCII.GetBytes("GIF89a")); bw.Write((short)w); bw.Write((short)h); bw.Write((byte)0xF7); bw.Write((byte)0); bw.Write((byte)0);
            bw.Write(pal);
            bw.Write(new byte[] { 0x21, 0xFF, 0x0B }); bw.Write(Encoding.ASCII.GetBytes("NETSCAPE2.0")); bw.Write(new byte[] { 3, 1, 0, 0, 0 });
            bw.Flush();
        }
        public void AddFrame(byte[] bgra, int delayCs)
        {
            var idx = new byte[w * h];
            for (int i = 0, p = 0; p < idx.Length; p++, i += 4) idx[p] = lut[((bgra[i + 2] >> 3) << 10) | ((bgra[i + 1] >> 3) << 5) | (bgra[i] >> 3)];
            var bw = new BinaryWriter(s);
            bw.Write(new byte[] { 0x21, 0xF9, 4, 0 }); bw.Write((short)delayCs); bw.Write((byte)0); bw.Write((byte)0);
            bw.Write((byte)0x2C); bw.Write((short)0); bw.Write((short)0); bw.Write((short)w); bw.Write((short)h); bw.Write((byte)0);
            bw.Write((byte)8); Lzw(idx, bw); bw.Write((byte)0); bw.Flush();
        }
        static void Lzw(byte[] data, BinaryWriter bw)
        {
            const int clear = 256, eoi = 257; int codeSize = 9, next = 258; var dict = new Dictionary<int, int>();
            var block = new List<byte>(255); int bitBuf = 0, bitCnt = 0;
            Action<int> emit = delegate(int code)
            {
                bitBuf |= code << bitCnt; bitCnt += codeSize;
                while (bitCnt >= 8) { block.Add((byte)(bitBuf & 255)); bitBuf >>= 8; bitCnt -= 8; if (block.Count == 255) { bw.Write((byte)255); bw.Write(block.ToArray()); block.Clear(); } }
            };
            emit(clear); int prefix = data[0];
            for (int i = 1; i < data.Length; i++)
            {
                int c = data[i], key = (prefix << 8) | c, v;
                if (dict.TryGetValue(key, out v)) { prefix = v; continue; }
                emit(prefix);
                if (next < 4096) { dict[key] = next++; if (next - 1 == (1 << codeSize) && codeSize < 12) codeSize++; }
                else { emit(clear); dict.Clear(); next = 258; codeSize = 9; }
                prefix = c;
            }
            emit(prefix); emit(eoi);
            if (bitCnt > 0) block.Add((byte)(bitBuf & 255));
            if (block.Count > 0) { bw.Write((byte)block.Count); bw.Write(block.ToArray()); }
        }
        public void Finish() { s.WriteByte(0x3B); s.Flush(); }
    }

    // ------------------------------------------------------------------ MP4 via Windows media composition
    static class MediaBridge
    {
        public static bool Mp4(string video, IEnumerable<string> wavs, string mp4, int w, int h, int fps, Action<double> progress, out string error)
        {
            error = "";
            try
            {
                var vf = Winrt.Wait(StorageFile.GetFileFromPathAsync(video));
                var clip = Winrt.Wait(MediaClip.CreateFromFileAsync(vf));
                var comp = new MediaComposition(); comp.Clips.Add(clip);
                if (wavs != null) foreach (var wav in wavs) if (wav != null && File.Exists(wav)) { var af = Winrt.Wait(StorageFile.GetFileFromPathAsync(wav)); var track = Winrt.Wait(BackgroundAudioTrack.CreateFromFileAsync(af)); comp.BackgroundAudioTracks.Add(track); }
                return Render(comp, mp4, w, h, fps, progress, out error);
            }
            catch (Exception ex) { error = ex.Message; return false; }
        }
        // Windows' transcoder, which uses the graphics card's video encoder: about 15 times faster than the composer (8 seconds of 1080p: 0.4 s, not 7 s) and the same
        // quality. It converts one file (optionally a part of it); the composer is kept for joining and as a fallback.
        static bool Transcode(string src, string dst, int w, int h, int fps, bool audio, TimeSpan? from, TimeSpan? to, Action<double> progress, out string error)
        {
            error = "";
            try
            {
                var vf = Winrt.Wait(StorageFile.GetFileFromPathAsync(src));
                var folder = Winrt.Wait(StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(dst)));
                var outFile = Winrt.Wait(folder.CreateFileAsync(Path.GetFileName(dst), CreationCollisionOption.ReplaceExisting));
                var prof = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD720p);
                prof.Video.Width = (uint)(w & ~1); prof.Video.Height = (uint)(h & ~1); prof.Video.Bitrate = (uint)Math.Max(1500000, Math.Min(12000000, (long)w * h * fps / 3));
                prof.Video.FrameRate.Numerator = (uint)fps; prof.Video.FrameRate.Denominator = 1;
                if (!audio) prof.Audio = null;
                var tc = new MediaTranscoder { HardwareAccelerationEnabled = true };
                if (from.HasValue && from.Value.TotalSeconds > 0) tc.TrimStartTime = from.Value;
                if (to.HasValue && to.Value.TotalSeconds > 0) tc.TrimStopTime = to.Value;
                var prep = Winrt.Wait(tc.PrepareFileTranscodeAsync(vf, outFile, prof));
                if (!prep.CanTranscode) { error = "Windows could not convert the video (" + prep.FailureReason + ")."; return false; }
                Winrt.Wait(prep.TranscodeAsync(), progress);
                return new FileInfo(dst).Length > 1000;
            }
            catch (Exception ex) { error = ex.Message; return false; }
        }
        // a recording's AVI (with its sound inside) to MP4
        public static bool Fast(string avi, string mp4, int w, int h, int fps, bool audio, out string error) { return Transcode(avi, mp4, w, h, fps, audio, null, null, null, out error); }
        // keep the part from..to: the transcoder first, the composer if that cannot
        public static bool TrimFast(string src, string dst, TimeSpan from, TimeSpan to, Action<double> progress, out string error)
        {
            error = "";
            try
            {
                var f = Winrt.Wait(StorageFile.GetFileFromPathAsync(src)); var clip = Winrt.Wait(MediaClip.CreateFromFileAsync(f));
                var pr = clip.GetVideoEncodingProperties(); int w = (int)pr.Width, h = (int)pr.Height, fps = FrameRate(clip); bool audio = true;
                try { audio = Winrt.Wait(MediaEncodingProfile.CreateFromFileAsync(f)).Audio != null; } catch { }
                if (Transcode(src, dst, w, h, fps, audio, from, to, progress, out error)) return true;
            }
            catch (Exception ex) { error = ex.Message; }
            return Trim(src, dst, from, to, progress, out error);
        }
        // join the files, one after another, at the size of the first
        public static bool Combine(IList<string> paths, string dst, Action<double> progress, out string error)
        {
            error = "";
            try
            {
                var comp = new MediaComposition(); int w = 0, h = 0, fps = 15;
                for (int i = 0; i < paths.Count; i++)
                {
                    var clip = Winrt.Wait(MediaClip.CreateFromFileAsync(Winrt.Wait(StorageFile.GetFileFromPathAsync(paths[i]))));
                    if (i == 0) { var pr = clip.GetVideoEncodingProperties(); w = (int)pr.Width; h = (int)pr.Height; fps = FrameRate(clip); }
                    comp.Clips.Add(clip);
                }
                return Render(comp, dst, w, h, fps, progress, out error, true);
            }
            catch (Exception ex) { error = ex.Message; return false; }
        }
        public static TimeSpan Duration(string path)
        {
            var f = Winrt.Wait(StorageFile.GetFileFromPathAsync(path)); var clip = Winrt.Wait(MediaClip.CreateFromFileAsync(f)); return clip.OriginalDuration;
        }
        // the clip's frames per second (15 for XL-Capture's own recordings)
        public static int FrameRate(MediaClip clip)
        {
            var fr = clip.GetVideoEncodingProperties().FrameRate; return fr.Denominator == 0 || fr.Numerator == 0 ? 15 : (int)Math.Max(1, Math.Min(120, Math.Round(fr.Numerator / (double)fr.Denominator)));
        }
        // keep the part from..to
        public static bool Trim(string src, string dst, TimeSpan from, TimeSpan to, Action<double> progress, out string error)
        {
            error = "";
            try
            {
                var f = Winrt.Wait(StorageFile.GetFileFromPathAsync(src)); var clip = Winrt.Wait(MediaClip.CreateFromFileAsync(f));
                var pr = clip.GetVideoEncodingProperties(); int w = (int)pr.Width, h = (int)pr.Height, fps = FrameRate(clip);
                clip.TrimTimeFromStart = from; clip.TrimTimeFromEnd = clip.OriginalDuration - to;
                var comp = new MediaComposition(); comp.Clips.Add(clip);
                return Render(comp, dst, w, h, fps, progress, out error, true);
            }
            catch (Exception ex) { error = ex.Message; return false; }
        }
        // take the part from..to out, and join what was before it to what was after it
        public static bool Cut(string src, string dst, TimeSpan from, TimeSpan to, Action<double> progress, out string error)
        {
            error = "";
            try
            {
                var f = Winrt.Wait(StorageFile.GetFileFromPathAsync(src)); var head = Winrt.Wait(MediaClip.CreateFromFileAsync(f));
                var pr = head.GetVideoEncodingProperties(); int w = (int)pr.Width, h = (int)pr.Height, fps = FrameRate(head);
                var dur = head.OriginalDuration; var tail = head.Clone(); var comp = new MediaComposition();
                if (from.TotalSeconds > 0.05) { head.TrimTimeFromEnd = dur - from; comp.Clips.Add(head); }
                if ((dur - to).TotalSeconds > 0.05) { tail.TrimTimeFromStart = to; comp.Clips.Add(tail); }
                if (comp.Clips.Count == 0) { error = "Nothing would be left of the video."; return false; }
                return Render(comp, dst, w, h, fps, progress, out error, true);
            }
            catch (Exception ex) { error = ex.Message; return false; }
        }
        static byte[] Bytes(Windows.Storage.Streams.IRandomAccessStream s)
        {
            var reader = new Windows.Storage.Streams.DataReader(s.GetInputStreamAt(0)); uint n = Winrt.Wait(reader.LoadAsync((uint)s.Size));
            var bytes = new byte[n]; reader.ReadBytes(bytes); reader.Dispose(); return bytes;
        }
        // one frame at full size
        public static Bitmap Frame(string path, TimeSpan at)
        {
            var f = Winrt.Wait(StorageFile.GetFileFromPathAsync(path)); var clip = Winrt.Wait(MediaClip.CreateFromFileAsync(f));
            var pr = clip.GetVideoEncodingProperties(); var comp = new MediaComposition(); comp.Clips.Add(clip);
            if (at > clip.OriginalDuration) at = clip.OriginalDuration;
            using (var img = Winrt.Wait(comp.GetThumbnailAsync(at, (int)pr.Width, (int)pr.Height, VideoFramePrecision.NearestFrame)))
            using (var st = new MemoryStream(Bytes(img))) using (var b = new Bitmap(st)) return new Bitmap(b);
        }
        // the exact length and frame rate (WPF's player rounds its length down to whole seconds)
        public static TimeSpan Info(string path, out int fps)
        {
            var f = Winrt.Wait(StorageFile.GetFileFromPathAsync(path)); var clip = Winrt.Wait(MediaClip.CreateFromFileAsync(f)); fps = FrameRate(clip); return clip.OriginalDuration;
        }
        static MediaClip Load(string path) { return Winrt.Wait(MediaClip.CreateFromFileAsync(Winrt.Wait(StorageFile.GetFileFromPathAsync(path)))); }
        public class MarkShape { public string Png; public TimeSpan From, To; }                         // a transparent picture shown from..to
        public class MarkBlur { public Rectangle Rect; public int Size; public TimeSpan From, To; }     // a rectangle of the video blurred from..to
        // Draw marks over a video: each shape as a transparent picture shown for its own part, and each blur by blurring its rectangle for its own part. A rectangle is
        // blurred by playing that part of the video again, shrunk to the rectangle's own region and made small, and putting it back over the rectangle: shrinking and
        // stretching blurs it.
        public static bool Overlay(string src, string dst, IList<MarkShape> shapes, IList<MarkBlur> blurs, Action<double> progress, out string error)
        {
            error = ""; var temps = new List<string>();
            try
            {
                var main = Load(src); var pr = main.GetVideoEncodingProperties(); int w = (int)pr.Width, h = (int)pr.Height, fps = FrameRate(main); var length = main.OriginalDuration;
                var comp = new MediaComposition(); comp.Clips.Add(main); var layer = new MediaOverlayLayer(); string dir = Path.GetDirectoryName(dst);
                foreach (var bl in blurs)
                {
                    var from = bl.From; var to = bl.To > length ? length : bl.To; if (to - from < TimeSpan.FromSeconds(0.05)) continue;
                    var r = Rectangle.Intersect(bl.Rect, new Rectangle(0, 0, w, h)); if (r.Width < 4 || r.Height < 4) continue; int k = Math.Max(4, Math.Min(60, bl.Size));
                    int rw = r.Width & ~1, rh = r.Height & ~1, tw = Math.Max(2, (rw / k) & ~1), th = Math.Max(2, (rh / k) & ~1);
                    // 1: the region, shrunk, in the corner of a picture big enough for the video encoder (which refuses small pictures)
                    int cw = Math.Max(256, tw), ch = Math.Max(144, th); cw &= ~1; ch &= ~1; double sx = tw / (double)rw, sy = th / (double)rh;
                    string small = Path.Combine(dir, "xlcapture-blur-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".mp4"), big = Path.ChangeExtension(small, ".wmv"); temps.Add(small); temps.Add(big);
                    var c1 = new MediaComposition(); var under = Load(src); var over = Load(src);
                    foreach (var c in new[] { under, over }) { c.TrimTimeFromStart = from; c.TrimTimeFromEnd = c.OriginalDuration - to; }
                    c1.Clips.Add(under); var l1 = new MediaOverlayLayer(); l1.Overlays.Add(new MediaOverlay(over, new Windows.Foundation.Rect(-r.X * sx, -r.Y * sy, w * sx, h * sy), 1.0) { AudioEnabled = false }); c1.OverlayLayers.Add(l1);
                    if (!Render(c1, small, cw, ch, fps, null, out error, true)) return false;
                    // 2: that corner stretched back to the region's size: blurred
                    var c2 = new MediaComposition(); c2.Clips.Add(Load(small)); var l2 = new MediaOverlayLayer();
                    l2.Overlays.Add(new MediaOverlay(Load(small), new Windows.Foundation.Rect(0, 0, cw * (rw / (double)tw), ch * (rh / (double)th)), 1.0) { AudioEnabled = false }); c2.OverlayLayers.Add(l2);
                    if (!Render(c2, big, rw, rh, fps, null, out error, true)) return false;
                    layer.Overlays.Add(new MediaOverlay(Load(big), new Windows.Foundation.Rect(r.X, r.Y, r.Width, r.Height), 1.0) { Delay = from, AudioEnabled = false });
                }
                foreach (var sh in shapes)
                {
                    var from = sh.From; var to = sh.To > length ? length : sh.To; if (to - from < TimeSpan.FromSeconds(0.05)) continue;
                    var img = Winrt.Wait(MediaClip.CreateFromImageFileAsync(Winrt.Wait(StorageFile.GetFileFromPathAsync(sh.Png)), to - from));
                    layer.Overlays.Add(new MediaOverlay(img, new Windows.Foundation.Rect(0, 0, w, h), 1.0) { Delay = from });
                }
                comp.OverlayLayers.Add(layer);
                return Render(comp, dst, w, h, fps, progress, out error, true);
            }
            catch (Exception ex) { error = ex.Message; return false; }
            finally { GC.Collect(); GC.WaitForPendingFinalizers(); foreach (var t in temps) { try { File.Delete(t); } catch { } } }
        }
        static bool Render(MediaComposition comp, string mp4, int w, int h, int fps, Action<double> progress, out string error, bool precise = false)
        {
            error = "";
            var folder = Winrt.Wait(StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(mp4)));
            var outFile = Winrt.Wait(folder.CreateFileAsync(Path.GetFileName(mp4), CreationCollisionOption.ReplaceExisting));
            bool wmv = string.Equals(Path.GetExtension(mp4), ".wmv", StringComparison.OrdinalIgnoreCase);      // a small file for blurs: the H.264 encoder refuses very small pictures, the WMV one does not
            var prof = wmv ? MediaEncodingProfile.CreateWmv(VideoEncodingQuality.HD720p) : MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD720p);
            if (w > 0 && h > 0) { prof.Video.Width = (uint)(w & ~1); prof.Video.Height = (uint)(h & ~1); prof.Video.Bitrate = (uint)Math.Max(wmv ? 400000 : 1500000, Math.Min(12000000, (long)w * h * fps / 3)); }
            prof.Video.FrameRate.Numerator = (uint)fps; prof.Video.FrameRate.Denominator = 1;
            var op = comp.RenderToFileAsync(outFile, precise ? MediaTrimmingPreference.Precise : MediaTrimmingPreference.Fast, prof);
            Winrt.Wait(op, progress);
            var res = op.GetResults();
            if (res != TranscodeFailureReason.None) { error = "Windows could not encode the video (" + res + ")."; return false; }
            return true;
        }
    }

    // ------------------------------------------------------------------ recording UI
    class FrameForm : Form
    {
        readonly Color tone;      // red while recording; the accent while counting down (red means live)
        public FrameForm(Rectangle area, Color? tone = null)
        {
            this.tone = tone ?? Theme.Mark;
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
            int b = Dpi.S(3); Bounds = new Rectangle(area.X - b, area.Y - b, area.Width + 2 * b, area.Height + 2 * b);
            BackColor = Color.Magenta; TransparencyKey = Color.Magenta; DoubleBuffered = true;
        }
        protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x80020 | 0x08000000; return cp; } }   // click-through + no activate
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override void OnShown(EventArgs e) { base.OnShown(e); Native.ExcludeFromCapture(Handle); }      // never in the video, even where it touches the area
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; int b = Dpi.S(3);
            using (var p = new Pen(tone, b)) g.DrawRectangle(p, b / 2, b / 2, Width - b, Height - b);
        }
    }

    // The small bar beside the area, used when there is no other monitor for the recording panel. Kept out of the video.
    class RecBar : Form
    {
        readonly Label time; readonly FlatButton pause, stop; readonly Timer t = new Timer { Interval = 250 }; readonly CheckBox mic; readonly Panel meter, dot;
        public RecBar(Rectangle area, bool gif)
        {
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual; BackColor = Theme.Ink;
            Size = Dpi.S(gif ? 404 : 524, 54);
            var scr = Screen.FromRectangle(area).WorkingArea;
            int x = Math.Max(scr.Left, Math.Min(scr.Right - Width, area.X + (area.Width - Width) / 2)); int y = area.Bottom + Dpi.S(14); if (y + Height > scr.Bottom) y = Math.Max(scr.Top, area.Top - Height - Dpi.S(14));
            if (y < area.Bottom && y + Height > area.Top) y = scr.Bottom - Height - Dpi.S(16);      // a full-screen area: the bar sits over it, and is kept out of the video
            Location = new Point(x, y);
            dot = new Panel { Location = Dpi.S(14, 19).ToPoint(), Size = Dpi.S(16, 16), BackColor = Theme.Ink }; dot.Paint += delegate(object s, PaintEventArgs e) { e.Graphics.SmoothingMode = SmoothingMode.AntiAlias; using (var b = new SolidBrush(Recorder.Paused ? Theme.Mist : Theme.Mark)) e.Graphics.FillEllipse(b, 0, 0, dot.Width - 1, dot.Height - 1); };
            time = new Label { Location = new Point(Dpi.S(38), Dpi.S(14)), Size = Dpi.S(92, 26), ForeColor = Color.White, Font = new Font(Theme.LabelFamily, 13f, FontStyle.Bold), Text = "00:00", AccessibleRole = AccessibleRole.StatusBar };
            // start again and cancel are small icon buttons (a tooltip says what each does), as on the session bar
            var tip = new ToolTip { ShowAlways = true };
            var again = new FlatButton("", false) { Location = new Point(Dpi.S(136), Dpi.S(11)), Size = Dpi.S(36, 32), OnDark = true, Icon = Ic.Reset, AccessibleName = "Start this recording again" };
            var cancel = new FlatButton("", false) { Location = new Point(Dpi.S(176), Dpi.S(11)), Size = Dpi.S(36, 32), OnDark = true, Icon = Ic.Close, AccessibleName = "Cancel this recording" };
            tip.SetToolTip(again, "Start again: throw away what was recorded so far"); tip.SetToolTip(cancel, "Cancel: throw this recording away");
            again.Click += delegate { Recorder.Restart(); }; cancel.Click += delegate { Recorder.Cancel(); };
            pause = new FlatButton("Pause", false) { Location = new Point(Dpi.S(220), Dpi.S(11)), Size = Dpi.S(84, 32), OnDark = true, Icon = Ic.Pause };
            stop = new FlatButton("Stop", true) { Location = new Point(Dpi.S(310), Dpi.S(11)), Size = Dpi.S(80, 32), OnDark = true, Tone = Theme.Mark, Icon = Ic.Stop };
            pause.Click += delegate { Recorder.TogglePause(); };
            stop.Click += delegate { Recorder.Stop(); };
            Controls.AddRange(new Control[] { dot, time, again, cancel, pause, stop });
            if (!gif)
            {
                mic = new CheckBox { Text = "Mic", Checked = Recorder.MicOn, ForeColor = Color.White, AutoSize = true, Location = new Point(Dpi.S(402), Dpi.S(17)), Enabled = Mic.Available };
                mic.CheckedChanged += delegate { Recorder.MicOn = mic.Checked; };
                meter = new Panel { Location = new Point(Dpi.S(456), Dpi.S(21)), Size = Dpi.S(54, 10), BackColor = Theme.InkSoft };
                meter.Paint += delegate(object s, PaintEventArgs e) { int w = (int)(meter.Width * Math.Min(1.0, Recorder.MicLevel / 12000.0)); using (var b = new SolidBrush(Theme.Ok)) e.Graphics.FillRectangle(b, 0, 0, w, meter.Height); };
                Controls.Add(mic); Controls.Add(meter);
            }
            t.Tick += delegate { time.Text = Recorder.Clock(Recorder.Elapsed); if (meter != null) meter.Invalidate(); };
            t.Start();
            Shown += delegate { if (Environment.GetEnvironmentVariable("XLC_SHOW_STATUS") == null) Native.ExcludeFromCapture(Handle); };
            FormClosed += delegate { t.Dispose(); };
        }
        public void Refresh2() { pause.Text = Recorder.Paused ? "Resume" : "Pause"; pause.Icon = Recorder.Paused ? Ic.Play : Ic.Pause; pause.Invalidate(); dot.Invalidate(); }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000; return cp; } }   // never takes focus from the app being recorded
        protected override void OnPaint(PaintEventArgs e) { using (var p = new Pen(Theme.InkSoft)) e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1); }
    }

    static class SizeExt { public static Point ToPoint(this Size s) { return new Point(s.Width, s.Height); } }

    static class Recorder
    {
        public static bool Active, Paused, MicOn = true; public static int MicLevel { get { return mic != null ? mic.Level : 0; } }
        static Thread worker; static volatile bool stopFlag; static Rectangle area; static bool gif; static Mic mic; static SystemAudio sys; static Camera cam; static string tmpSys; public static string Warning = "";
        static FrameForm frame; static RecBar bar; static VideoPanel panel; static Stopwatch clock = new Stopwatch(); static TimeSpan pausedTotal; static DateTime pauseStart;
        static string name, dir, tmpAvi, tmpWav; static AviWriter avi; static List<byte[]> gifFrames; static int gw, gh;
        static StringBuilder cursorLog; static int lastPresses;
        // a second copy without the pointer (and the pointer's pictures), so the video editor can draw the pointer itself: change it, resize it or take it out
        static AviWriter clean; static string tmpClean; static Dictionary<IntPtr, int> shapeIds; static StringBuilder shapeLines;
        public static TimeSpan Elapsed { get { return clock.Elapsed - pausedTotal - (Paused ? DateTime.Now - pauseStart : TimeSpan.Zero); } }
        public static string Clock(TimeSpan t) { return t.TotalHours >= 1 ? ((int)t.TotalHours) + ":" + t.Minutes.ToString("00") + ":" + t.Seconds.ToString("00") : ((int)t.TotalMinutes).ToString("00") + ":" + t.Seconds.ToString("00"); }
        public static bool HasMic { get { return mic != null; } }
        public static bool IsGif { get { return gif; } }
        public static Rectangle Area { get { return area; } }

        // Start after the delay set on the Video tab. The countdown shows on what is being recorded (Esc cancels it); false when cancelled.
        public static bool StartDelayed(Rectangle screenRect, bool asGif)
        {
            if (Active) return false;
            int d = Settings.VidDelay;
            if (d > 0 && !VideoCountdown.Run(screenRect, d)) { Hub.Toast("Recording cancelled", "The countdown was stopped. Nothing was recorded."); return false; }
            Start(screenRect, asGif); return true;
        }

        public static void Start(Rectangle screenRect, bool asGif)
        {
            if (Active) return;
            area = new Rectangle(screenRect.X, screenRect.Y, screenRect.Width & ~1, screenRect.Height & ~1); gif = asGif;
            Directory.CreateDirectory(Settings.Folder);
            name = (gif ? "Recording " : "Recording ") + DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss"); dir = Settings.Folder;
            tmpAvi = Path.Combine(Path.GetTempPath(), "snaplite-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".avi"); tmpWav = Path.ChangeExtension(tmpAvi, ".wav");
            int fps = gif ? 8 : 15; Paused = false; stopFlag = false; pausedTotal = TimeSpan.Zero;
            if (gif)
            {
                float k = Math.Min(1f, 720f / area.Width); gw = Math.Max(2, (int)(area.Width * k) & ~1); gh = Math.Max(2, (int)(area.Height * k) & ~1); gifFrames = new List<byte[]>();
            }
            else
            {
                avi = new AviWriter(tmpAvi, area.Width, area.Height, fps);
                MicOn = Settings.MicOn; mic = null; if (MicOn && Mic.Available) { var m = new Mic(); if (m.Start(tmpWav)) mic = m; }
                tmpSys = Path.ChangeExtension(tmpAvi, ".sys.wav"); sys = null; Warning = "";
                if (Settings.VidSysAudio) { var s = new SystemAudio(); if (s.Start(tmpSys)) sys = s; else Warning = "System audio could not start. "; }
                cam = null; if (Settings.VidCamera) { var c = new Camera(); if (c.Start()) cam = c; else Warning += c.Error; }
            }
            clean = null; tmpClean = Path.ChangeExtension(tmpAvi, ".clean.avi");
            if (!gif && Settings.VidCursor) { try { clean = new AviWriter(tmpClean, area.Width, area.Height, fps); } catch { clean = null; } }
            shapeIds = new Dictionary<IntPtr, int>(); shapeLines = new StringBuilder();
            CursorFx.Start(); cursorLog = gif ? null : new StringBuilder(); lastPresses = CursorFx.Presses;
            frame = new FrameForm(area); frame.Show();
            // the controls go on another monitor when there is one (never one being recorded), like a session's recording panel; otherwise a small bar beside the area
            Screen other = Screen.AllScreens.Where(sc => !sc.Bounds.IntersectsWith(Rectangle.Inflate(area, -2, -2))).FirstOrDefault();
            if (other != null) Native.WithDpi(false, delegate { panel = new VideoPanel(other); panel.Show(); });
            else { bar = new RecBar(area, gif); bar.Show(); }
            Active = true; clock.Restart();
            if (Warning.Length > 0) Hub.Toast("Recording without everything", Warning.Trim());
            worker = new Thread(delegate() { Loop(fps); }) { IsBackground = true }; worker.Start();
            if (cursorLog != null) { cursorThread = new Thread(SampleCursor) { IsBackground = true, Name = "cursor path" }; cursorThread.Start(); }
        }

        static Thread cursorThread;
        [System.Runtime.InteropServices.DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
        [System.Runtime.InteropServices.DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);
        // The pointer's path is noted about 120 times a second, on its own thread, whatever the picture rate is (a 4K recording manages 10 to 15 pictures a second): so the pointer
        // the editor draws from it moves smoothly, as it does on the screen. A line is "seconds x y clicked shape"; a quiet pointer is noted a few times a second only.
        static void SampleCursor()
        {
            timeBeginPeriod(1);
            try
            {
                var inv = System.Globalization.CultureInfo.InvariantCulture; int lastX = int.MinValue, lastY = int.MinValue, lastShape = -2; double lastT = -1; int pressed = lastPresses;
                while (!stopFlag)
                {
                    if (Paused) { Thread.Sleep(20); continue; }
                    var log = cursorLog; if (log == null) return;
                    double t = Elapsed.TotalSeconds; Point cp; var hc = Native.CursorNow(out cp); int pr = CursorFx.Presses; int shape = -1;
                    if (hc != IntPtr.Zero && !shapeIds.TryGetValue(hc, out shape))
                    {
                        // a pointer picture not seen before in this recording: kept once, as PNG
                        shape = shapeIds.Count; shapeIds[hc] = shape;
                        try { int hx, hy; using (var pic = Native.CursorPicture(hc, out hx, out hy)) using (var ms = new MemoryStream()) { pic.Save(ms, System.Drawing.Imaging.ImageFormat.Png); shapeLines.Append("#shape ").Append(shape).Append(' ').Append(hx).Append(' ').Append(hy).Append(' ').Append(Convert.ToBase64String(ms.ToArray())).Append('\n'); } } catch { }
                    }
                    int x = cp.X - area.X, y = cp.Y - area.Y; bool clicked = pr != pressed;
                    if (clicked || x != lastX || y != lastY || shape != lastShape || t - lastT >= 0.25)
                    {
                        lock (log) log.Append(t.ToString("0.###", inv)).Append(' ').Append(x).Append(' ').Append(y).Append(' ').Append(clicked ? '1' : '0').Append(' ').Append(shape).Append('\n');
                        lastX = x; lastY = y; lastShape = shape; lastT = t; pressed = pr; lastPresses = pr;
                    }
                    Thread.Sleep(8);
                }
            }
            finally { timeEndPeriod(1); }
        }

        static void Loop(int fps)
        {
            long tick = 0; byte[] last = null, lastClean = null; int delayCs = 100 / fps;
            while (!stopFlag)
            {
                if (Paused) { Thread.Sleep(30); tick = (long)(Elapsed.TotalSeconds * fps); continue; }
                long want = (long)(Elapsed.TotalSeconds * fps);
                if (want < tick) { Thread.Sleep(4); continue; }
                using (var bmp = Native.Grab(area, false))
                {
                    Bitmap cf = cam != null ? cam.Frame() : null;
                    try
                    {
                        if (clean != null) { if (cf != null) CursorFx.DrawCamera(bmp, cf); lastClean = clean.Encode(bmp); }
                        if (Settings.VidCursor) { Native.DrawCursor(bmp, area.Location); CursorFx.Draw(bmp, area); }
                        if (cf != null) CursorFx.DrawCamera(bmp, cf);
                    }
                    finally { if (cf != null) cf.Dispose(); }
                    if (gif)
                    {
                        using (var sm = gw == bmp.Width ? (Bitmap)bmp.Clone() : Effects.Resize(bmp, gw, gh))
                        {
                            int stride; var d = Effects.Bytes(sm, out stride); if (stride == gw * 4) gifFrames.Add(d); else { var c = new byte[gw * gh * 4]; for (int y = 0; y < gh; y++) Buffer.BlockCopy(d, y * stride, c, y * gw * 4, gw * 4); gifFrames.Add(c); }
                        }
                        if (gifFrames.Count > 900) { stopFlag = true; }
                    }
                    else last = avi.Encode(bmp);
                }
                if (!gif)
                {
                    // late? repeat the last frame so the clip keeps real time
                    do { avi.Add(last); if (clean != null && lastClean != null) clean.Add(lastClean); tick++; } while (tick < (long)(Elapsed.TotalSeconds * fps) && !stopFlag && tick - want < 4);
                }
                else tick++;
            }
        }

        public static void TogglePause()
        {
            if (!Active) return; Paused = !Paused;
            if (Paused) { pauseStart = DateTime.Now; if (mic != null) mic.Pause(true); if (sys != null) sys.Pause(true); }
            else { pausedTotal += DateTime.Now - pauseStart; if (mic != null) mic.Pause(false); if (sys != null) sys.Pause(false); }
            if (bar != null) bar.Refresh2(); if (panel != null) panel.Refresh2();
        }

        // ends the capture and closes the controls; the frames and the sound are still there, to save or to throw away
        static void Halt(out bool haveAudio, out bool haveSys)
        {
            Active = false; stopFlag = true;
            if (Paused) { pausedTotal += DateTime.Now - pauseStart; Paused = false; }
            worker.Join(2000); if (cursorThread != null) { cursorThread.Join(1000); cursorThread = null; } clock.Stop();
            if (bar != null) { bar.Close(); bar = null; } if (panel != null) { panel.Close(); panel = null; } if (frame != null) { frame.Close(); frame = null; }
            CursorFx.Stop(); haveAudio = false; haveSys = false;
            if (mic != null) { mic.Stop(); haveAudio = mic.HasAudio; mic = null; }
            if (sys != null) { sys.Stop(); haveSys = sys.HasAudio; sys = null; }
            if (cam != null) { cam.Stop(); cam = null; }
        }
        static void Discard()
        {
            if (avi != null) { avi.Abort(); avi = null; } gifFrames = null; if (clean != null) { clean.Abort(); clean = null; } try { File.Delete(tmpClean); } catch { }
            try { File.Delete(tmpAvi); File.Delete(tmpWav); File.Delete(tmpSys); } catch { }
        }
        // Ask before throwing away what was recorded. The recording waits while the question is open, so the question is not in it.
        static bool AskToDiscard(string title, string text, string okText)
        {
            if (Elapsed.TotalSeconds < 3) return true;       // hardly anything to lose
            bool was = Paused; if (!was) TogglePause();
            bool yes = Dialogs.ConfirmAction(null, title, text, okText, "Keep recording");
            if (yes || !Active) return yes;
            if (!was && Paused) TogglePause();
            return false;
        }
        // Stop and throw the recording away: nothing is saved and the editor does not open.
        public static void Cancel()
        {
            if (!Active) return;
            if (!AskToDiscard("Cancel this recording?", "The " + Clock(Elapsed) + " recorded so far will be thrown away. Nothing is saved.", "Cancel recording")) return;
            bool a, b; Halt(out a, out b); Discard();
            Hub.Toast("Recording cancelled", "Nothing was saved.");
        }
        // Throw away what was recorded so far and carry on recording the same area, from 00:00.
        public static void Restart()
        {
            if (!Active) return;
            if (!AskToDiscard("Start this recording again?", "The " + Clock(Elapsed) + " recorded so far will be thrown away, and the recording starts again from 00:00.", "Start again")) return;
            var again = area; bool asGif = gif; bool a, b; Halt(out a, out b); Discard();
            StartDelayed(again, asGif);      // the same delay, so there is time to get ready again
        }

        // how long each stage takes from Stop (read by the timing check)
        public static readonly Stopwatch Since = new Stopwatch(); public static readonly List<string> Marks = new List<string>();
        public static bool Timing;      // only the timing check turns this on
        public static void Mark(string what) { if (Timing) lock (Marks) Marks.Add(what + " " + Since.ElapsedMilliseconds + " ms"); }
        public static void Stop()
        {
            if (!Active) return;
            lock (Marks) Marks.Clear(); Since.Restart();
            bool haveAudio, haveSys; Halt(out haveAudio, out haveSys); Mark("capture ended, microphone and controls closed");
            if (Settings.VidOpenIn == "editor") EditorForm.ShowVideoSaving();      // the editor is open at once, saying what it is waiting for
            ThreadPool.QueueUserWorkItem(delegate { try { Finish(haveAudio, haveSys); } catch (Exception ex) { Post(delegate { EditorForm.EndVideoSaving(); MessageBox.Show("The recording could not be saved: " + ex.Message, "XL-Capture"); }); } });
        }
        // why a copy without the pointer could not be made (the video itself is fine; the editor then works with the pointer in the picture)
        static void CleanLog(string what) { try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "xl-capture-pointer-copy.log"), DateTime.Now.ToString("s") + " " + what + Environment.NewLine); } catch { } }
        static void Post(Action a) { if (Hub.Instance != null) { try { Hub.Instance.BeginInvoke(a); } catch { } } }

        static void Finish(bool haveAudio, bool haveSys)
        {
            string final;
            if (gif)
            {
                final = Path.Combine(dir, name + ".gif");
                using (var fs = new FileStream(final, FileMode.Create))
                {
                    var samples = new List<byte[]>(); for (int i = 0; i < gifFrames.Count; i += Math.Max(1, gifFrames.Count / 12)) samples.Add(gifFrames[i]);
                    var gw2 = new GifWriter(fs, gw, gh, samples);
                    foreach (var f in gifFrames) gw2.AddFrame(f, 12);
                    gw2.Finish();
                }
                gifFrames = null;
            }
            else
            {
                // the microphone's and the system's sound are mixed into the AVI itself, then one conversion (on the graphics card's encoder) makes the MP4
                string mix = null; long mixBytes = 0;
                try { var wavs = new List<string>(); if (haveAudio) wavs.Add(tmpWav); if (haveSys) wavs.Add(tmpSys); if (wavs.Count > 0) { mix = tmpAvi + ".pcm"; mixBytes = WavMix.Mix(wavs, mix); if (mixBytes < 4) mix = null; } } catch { mix = null; }
                avi.Finish(mix, mixBytes); avi = null; Mark("frames and sound written to the AVI");
                final = Path.Combine(dir, name + ".mp4"); string err;
                bool ok = MediaBridge.Fast(tmpAvi, final, area.Width, area.Height, 15, mix != null, out err); Mark("MP4 converted (graphics card encoder: " + ok + ")");
                if (!ok) { Post(delegate { EditorForm.SavingText("Saving your recording... this takes a little longer on this PC"); }); ok = MediaBridge.Mp4(tmpAvi, null, final, area.Width, area.Height, 15, delegate(double pc) { Post(delegate { EditorForm.SavingText("Saving your recording... " + (int)pc + "%"); }); }, out err); Mark("MP4 converted (composer: " + ok + ")"); }
                if (!ok)
                {
                    // fall back to keeping the AVI so nothing is lost
                    final = Path.Combine(dir, name + ".avi"); File.Copy(tmpAvi, final, true);
                    Post(delegate { Hub.Toast("Saved as AVI", "MP4 encoding failed: " + err + " The AVI plays in most players."); });
                }
                try { File.Delete(tmpAvi); File.Delete(tmpWav); File.Delete(tmpSys); if (mix != null) File.Delete(mix); } catch { }
                // the cursor's path beside the video, for the video editor's cursor effects
                // with the pointer's pictures and how XL-Capture drew it, for the copy without the pointer
                bool keepClean = clean != null && ok && shapeLines != null && shapeLines.Length > 0;
                try
                {
                    if (cursorLog != null && cursorLog.Length > 0)
                    {
                        var head = new StringBuilder();
                        if (keepClean) head.Append("#fx hl=").Append(Settings.VidHighlight ? 1 : 0).Append(" cl=").Append(Settings.VidClick ? 1 : 0).Append(" hc=").Append(Settings.VidHighlightColor.ToArgb()).Append(" cc=").Append(Settings.VidClickColor.ToArgb())
                            .Append(" dpi=").Append(Dpi.F(1f).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)).Append(" ptr=").Append(Native.PointerScale.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)).Append('\n').Append(shapeLines);
                        File.WriteAllText(CursorTrack.FileFor(final), head.ToString() + cursorLog.ToString());
                    }
                }
                catch { }
                cursorLog = null; shapeLines = null;
                var cleanAvi = clean; clean = null; string cleanTmp = tmpClean, cleanFinal = final; int cw = area.Width, ch = area.Height;
                if (cleanAvi != null && !keepClean) { cleanAvi.Abort(); cleanAvi = null; try { File.Delete(cleanTmp); } catch { } }
                if (cleanAvi != null)
                {
                    // the copy without the pointer is made after the editor opens, so the wait after Stop stays the same
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        try
                        {
                            cleanAvi.Finish(null, 0); string target = CursorTrack.CleanFor(cleanFinal), part = Path.Combine(Path.GetTempPath(), "xl-capture-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".clean.mp4");      // the Windows encoder may not write into a hidden folder: made in the temp folder, then moved
                            var hid = Directory.CreateDirectory(Path.GetDirectoryName(target)); hid.Attributes |= System.IO.FileAttributes.Hidden;
                            string e2; bool done = MediaBridge.Fast(cleanTmp, part, cw, ch, 15, false, out e2) || MediaBridge.Mp4(cleanTmp, null, part, cw, ch, 15, delegate(double pc) { }, out e2);
                            if (done) { if (File.Exists(target)) File.Delete(target); File.Move(part, target); MediaStore.Forget(cleanFinal); }
                            Mark("copy without the pointer: " + done);
                            if (!done) CleanLog("not converted: " + e2);
                        }
                        catch (Exception ex) { CleanLog(ex.ToString()); }
                        try { File.Delete(cleanTmp); } catch { }
                    });
                }
            }
            LibraryStore.Touch(final);
            string saved = final;
            Post(delegate
            {
                Mark("editor asked to open it"); Hub.Instance.RefreshRecent();
                if (Settings.VidOpenIn == "player") { try { Process.Start(saved); } catch { } }
                else if (Settings.VidOpenIn == "folder") Process.Start("explorer.exe", "/select,\"" + saved + "\"");
                else EditorForm.ShowVideo(saved);      // straight into the editor, ready to play and trim
            });
        }
    }
}
