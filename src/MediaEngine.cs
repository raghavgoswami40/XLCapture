// The video editor's own media engine, on Windows' Media Foundation: read any video's pictures (as plain 32-bit bitmaps) and its sound (as 48 kHz stereo),
// write an MP4 (H.264 and AAC) one picture at a time, and play sound for the preview. The editor composes every picture itself (zooms, transitions,
// annotations), so it needs the pictures one by one, which the media composer used elsewhere in the app cannot give.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;

namespace SnapLite
{
    static class Mf
    {
        // ---- the COM interfaces, in vtable order (only the slots used have real signatures)
        [ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IMFAttributes
        {
            void GetItem(); void GetItemType(); void CompareItem(); void Compare();
            [PreserveSig] int GetUINT32(ref Guid key, out uint v);
            [PreserveSig] int GetUINT64(ref Guid key, out ulong v);
            void GetDouble();
            [PreserveSig] int GetGUID(ref Guid key, out Guid v);
            void GetStringLength(); void GetString(); void GetAllocatedString(); void GetBlobSize();
            [PreserveSig] int GetBlob(ref Guid key, IntPtr buf, int size, out int got);
            void GetAllocatedBlob(); void GetUnknown(); void SetItem(); void DeleteItem(); void DeleteAllItems();
            void SetUINT32(ref Guid key, uint v);
            void SetUINT64(ref Guid key, ulong v);
            void SetDouble();
            void SetGUID(ref Guid key, ref Guid v);
            void SetString(); void SetBlob(); void SetUnknown(); void LockStore(); void UnlockStore(); void GetCount(); void GetItemByIndex(); void CopyAllItems();
        }
        [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IMFMediaType
        {
            void GetItem(); void GetItemType(); void CompareItem(); void Compare();
            [PreserveSig] int GetUINT32(ref Guid key, out uint v);
            [PreserveSig] int GetUINT64(ref Guid key, out ulong v);
            void GetDouble();
            [PreserveSig] int GetGUID(ref Guid key, out Guid v);
            void GetStringLength(); void GetString(); void GetAllocatedString(); void GetBlobSize();
            [PreserveSig] int GetBlob(ref Guid key, IntPtr buf, int size, out int got);
            void GetAllocatedBlob(); void GetUnknown(); void SetItem(); void DeleteItem(); void DeleteAllItems();
            void SetUINT32(ref Guid key, uint v);
            void SetUINT64(ref Guid key, ulong v);
            void SetDouble();
            void SetGUID(ref Guid key, ref Guid v);
            void SetString(); void SetBlob(); void SetUnknown(); void LockStore(); void UnlockStore(); void GetCount(); void GetItemByIndex(); void CopyAllItems();
            void GetMajorType(); void IsCompressedFormat(); void IsEqual(); void GetRepresentation(); void FreeRepresentation();
        }
        [ComImport, Guid("045FA593-8799-42b8-BC8D-8968C6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IMFMediaBuffer
        {
            void Lock(out IntPtr buf, out int max, out int cur);
            void Unlock();
            void GetCurrentLength(out int len);
            void SetCurrentLength(int len);
            void GetMaxLength(out int len);
        }
        [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IMFSample
        {
            void GetItem(); void GetItemType(); void CompareItem(); void Compare(); void GetUINT32(); void GetUINT64(); void GetDouble(); void GetGUID();
            void GetStringLength(); void GetString(); void GetAllocatedString(); void GetBlobSize(); void GetBlob(); void GetAllocatedBlob(); void GetUnknown();
            void SetItem(); void DeleteItem(); void DeleteAllItems(); void SetUINT32(); void SetUINT64(); void SetDouble(); void SetGUID(); void SetString(); void SetBlob();
            void SetUnknown(); void LockStore(); void UnlockStore(); void GetCount(); void GetItemByIndex(); void CopyAllItems();
            void GetSampleFlags(out uint f); void SetSampleFlags(uint f);
            void GetSampleTime(out long t); void SetSampleTime(long t);
            void GetSampleDuration(out long d); void SetSampleDuration(long d);
            void GetBufferCount(out int n); void GetBufferByIndex(int i, out IMFMediaBuffer b);
            void ConvertToContiguousBuffer(out IMFMediaBuffer b);
            void AddBuffer(IMFMediaBuffer b);
        }
        [ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IMFSourceReader
        {
            void GetStreamSelection(uint stream, [MarshalAs(UnmanagedType.Bool)] out bool selected);
            void SetStreamSelection(uint stream, [MarshalAs(UnmanagedType.Bool)] bool selected);
            [PreserveSig] int GetNativeMediaType(uint stream, uint index, out IMFMediaType type);
            [PreserveSig] int GetCurrentMediaType(uint stream, out IMFMediaType type);
            [PreserveSig] int SetCurrentMediaType(uint stream, IntPtr reserved, IMFMediaType type);
            void SetCurrentPosition(ref Guid format, IntPtr position);
            void ReadSample(uint stream, uint control, out uint actual, out uint flags, out long time, out IMFSample sample);
            void Flush(uint stream);
            void GetServiceForStream();
            [PreserveSig] int GetPresentationAttribute(uint stream, ref Guid key, IntPtr value);
        }
        [ComImport, Guid("3137f1cd-fe5e-4805-a5d8-fb477448cb3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IMFSinkWriter
        {
            void AddStream(IMFMediaType type, out uint index);
            [PreserveSig] int SetInputMediaType(uint index, IMFMediaType type, IMFAttributes encoding);
            void BeginWriting();
            void WriteSample(uint index, IMFSample sample);
            void SendStreamTick(uint index, long time);
            void PlaceMarker(); void NotifyEndOfSegment(); void Flush();
            void Finish();      // IMFSinkWriter::Finalize
        }

        [DllImport("mfplat.dll")] static extern int MFStartup(uint version, uint flags);
        [DllImport("mfplat.dll")] public static extern int MFCreateAttributes(out IMFAttributes a, int size);
        [DllImport("mfplat.dll")] public static extern int MFCreateMediaType(out IMFMediaType t);
        [DllImport("mfplat.dll")] public static extern int MFCreateSample(out IMFSample s);
        [DllImport("mfplat.dll")] public static extern int MFCreateMemoryBuffer(int size, out IMFMediaBuffer b);
        [DllImport("mfreadwrite.dll")] public static extern int MFCreateSourceReaderFromURL([MarshalAs(UnmanagedType.LPWStr)] string url, IMFAttributes a, out IMFSourceReader r);
        [DllImport("mfreadwrite.dll")] public static extern int MFCreateSinkWriterFromURL([MarshalAs(UnmanagedType.LPWStr)] string url, IntPtr stream, IMFAttributes a, out IMFSinkWriter w);
        [DllImport("kernel32.dll", EntryPoint = "RtlMoveMemory")] public static extern void Copy(IntPtr dst, IntPtr src, IntPtr n);

        // ---- the GUIDs
        public static Guid MajorType = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), SubType = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
        public static Guid Video = new Guid("73646976-0000-0010-8000-00AA00389B71"), Audio = new Guid("73647561-0000-0010-8000-00AA00389B71");
        public static Guid RGB32 = new Guid("00000016-0000-0010-8000-00AA00389B71"), H264 = new Guid("34363248-0000-0010-8000-00AA00389B71");
        public static Guid PCM = new Guid("00000001-0000-0010-8000-00AA00389B71"), Float = new Guid("00000003-0000-0010-8000-00AA00389B71"), AAC = new Guid("00001610-0000-0010-8000-00AA00389B71");
        public static Guid FrameSize = new Guid("1652c33d-d6b2-4012-b834-72030849a37d"), FrameRate = new Guid("c459a2e8-3d2c-4e44-b132-fee5156c7bb0"), PixelAspect = new Guid("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6");
        public static Guid Interlace = new Guid("e2724bb8-e676-4806-b4b2-a8d6efb44ccd"), Bitrate = new Guid("20332624-fb0d-4d9e-bd0d-cbf6786c102e"), Stride = new Guid("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
        public static Guid Aperture = new Guid("d7388766-18fe-48c6-a177-ee894867c8c4"), KeySpacing = new Guid("c16eb52b-73a1-476f-8d62-839d6a020652");
        public static Guid Channels = new Guid("37e48bf5-645e-4c5b-89de-ada9e29b696a"), Rate = new Guid("5faeeae7-0290-4c31-9e8a-c534f68d9dba"), Bits = new Guid("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
        public static Guid BlockAlign = new Guid("322de230-9eeb-43bd-ab7a-ff412251541d"), BytesPerSec = new Guid("1aab75c8-cfef-451c-ab95-ac034b8e1731");
        public static Guid AdvancedProcessing = new Guid("0f81da2c-b537-4672-a8b2-a681b17307a3");      // lets the reader change the size of what it gives
        public static Guid VideoProcessing = new Guid("fb394f3d-ccf1-42ee-bbb3-f9b845d5681d"), Hardware = new Guid("a634a91c-822b-41b9-a494-4de4643612b0"), Duration = new Guid("6c990d33-bb8e-477a-8598-0d5d96fcd88a");
        public const uint FirstVideo = 0xFFFFFFFC, FirstAudio = 0xFFFFFFFD, AllStreams = 0xFFFFFFFE, Source = 0xFFFFFFFF;
        public const uint EndOfStream = 2, ReadError = 1;

        static bool started;
        static readonly object gate = new object();
        public static void Start() { lock (gate) { if (started) return; int hr = MFStartup(0x20070, 0); if (hr < 0) throw new COMException("Media Foundation could not start", hr); started = true; } }
        public static void Release(object o) { if (o != null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o); }
        public static void Check(int hr, string what) { if (hr < 0) throw new COMException(what + " (0x" + hr.ToString("X8") + ")", hr); }
        public static IMFMediaType NewType() { IMFMediaType t; Check(MFCreateMediaType(out t), "media type"); return t; }
        public static ulong Pack(int hi, int lo) { return ((ulong)(uint)hi << 32) | (uint)lo; }

        // a PROPVARIANT holding a 64-bit number (VT_I8), for seeking
        public static IntPtr Var64(long v) { var p = Marshal.AllocCoTaskMem(24); for (int i = 0; i < 24; i += 8) Marshal.WriteInt64(p, i, 0); Marshal.WriteInt16(p, 0, 20); Marshal.WriteInt64(p, 8, v); return p; }
    }

    // What a media file holds: its length, picture size, frame rate, and whether it has pictures and sound.
    class MediaInfo
    {
        public double Duration; public int Width, Height; public double Fps = 30; public bool HasVideo, HasAudio;
        public static MediaInfo Read(string path)
        {
            Mf.Start(); var info = new MediaInfo(); Mf.IMFSourceReader r;
            Mf.Check(Mf.MFCreateSourceReaderFromURL(path, null, out r), "open " + System.IO.Path.GetFileName(path));
            try
            {
                var p = Marshal.AllocCoTaskMem(24);
                try
                {
                    for (int i = 0; i < 24; i += 8) Marshal.WriteInt64(p, i, 0);
                    var key = Mf.Duration; if (r.GetPresentationAttribute(Mf.Source, ref key, p) >= 0) info.Duration = Marshal.ReadInt64(p, 8) / 1e7;
                }
                finally { Marshal.FreeCoTaskMem(p); }
                Mf.IMFMediaType t;
                if (r.GetNativeMediaType(Mf.FirstVideo, 0, out t) >= 0)
                {
                    info.HasVideo = true; ulong v; var k = Mf.FrameSize;
                    if (t.GetUINT64(ref k, out v) >= 0) { info.Width = (int)(v >> 32); info.Height = (int)(v & 0xFFFFFFFF); }
                    var ap = VideoReader.ApertureOf(t); if (!ap.IsEmpty) { info.Width = ap.Width; info.Height = ap.Height; }
                    k = Mf.FrameRate; if (t.GetUINT64(ref k, out v) >= 0 && (v & 0xFFFFFFFF) != 0) info.Fps = Math.Max(1, Math.Min(120, (v >> 32) / (double)(v & 0xFFFFFFFF)));
                    Mf.Release(t);
                }
                if (r.GetNativeMediaType(Mf.FirstAudio, 0, out t) >= 0) { info.HasAudio = true; Mf.Release(t); }
            }
            finally { Mf.Release(r); }
            return info;
        }
    }

    // Reads a video's pictures in order, from any point, as 32-bit bitmaps at the video's own size. Use it on one thread only.
    class VideoReader : IDisposable
    {
        Mf.IMFSourceReader r; int w, h, stride; Rectangle crop; bool ended; double skipUntil = -1;
        public int Width { get { return crop.Width; } }
        public int Height { get { return crop.Height; } }
        public double Time { get; private set; }      // the time of the picture last read, in seconds
        // maxWidth > 0: pictures no wider than that. Windows' video processor makes the smaller picture as it decodes, which is far less work than converting a
        // whole 4K picture and shrinking it afterwards (6 ms a picture instead of 130). Whatever is asked, the picture keeps its proportions.
        public VideoReader(string path, int maxWidth = 0) : this(path, maxWidth, 0) { }
        // width and height both given: pictures of exactly that size (for drawing a clip 1:1, which is the cheapest way to draw it)
        public VideoReader(string path, int width, int height)
        {
            Mf.Start();
            if (width > 0 && Open(path, width, height)) { ReadType(); return; }
            Release();
            Open(path, 0, 0); ReadType();
        }
        bool Open(string path, int maxWidth, int exactHeight)
        {
            Mf.IMFAttributes a; Mf.Check(Mf.MFCreateAttributes(out a, 2), "attributes");
            var k = maxWidth > 0 ? Mf.AdvancedProcessing : Mf.VideoProcessing; a.SetUINT32(ref k, 1);
            Mf.Check(Mf.MFCreateSourceReaderFromURL(path, a, out r), "open " + System.IO.Path.GetFileName(path)); Mf.Release(a);
            r.SetStreamSelection(Mf.AllStreams, false); r.SetStreamSelection(Mf.FirstVideo, true);
            int tw = 0, th = 0;
            if (maxWidth > 0)
            {
                Mf.IMFMediaType nt;
                if (r.GetNativeMediaType(Mf.FirstVideo, 0, out nt) >= 0)
                {
                    ulong fv; var fk = Mf.FrameSize; nt.GetUINT64(ref fk, out fv); int nw = (int)(fv >> 32), nh = (int)(fv & 0xFFFFFFFF); var ap = ApertureOf(nt); if (!ap.IsEmpty) { nw = ap.Width; nh = ap.Height; }
                    Mf.Release(nt);
                    if (exactHeight > 0) { if (nw > maxWidth || nh > exactHeight) { tw = maxWidth; th = exactHeight; } }
                    else if (nw > maxWidth + 1 && nh > 0) { tw = Math.Max(2, maxWidth & ~1); th = Math.Max(2, (int)Math.Round(nh * (double)tw / nw) & ~1); }
                }
                if (tw == 0) return false;      // already small enough: the plain reader
            }
            var t = Mf.NewType(); var g = Mf.MajorType; var v = Mf.Video; t.SetGUID(ref g, ref v); g = Mf.SubType; v = Mf.RGB32; t.SetGUID(ref g, ref v);
            if (tw > 0) { var fs = Mf.FrameSize; t.SetUINT64(ref fs, Mf.Pack(tw, th)); }
            int hr = r.SetCurrentMediaType(Mf.FirstVideo, IntPtr.Zero, t); Mf.Release(t);
            if (hr < 0) { if (tw > 0) return false; Mf.Check(hr, "pictures as RGB"); }
            return true;
        }
        void Release() { Mf.Release(r); r = null; }
        void ReadType()
        {
            Mf.IMFMediaType t; Mf.Check(r.GetCurrentMediaType(Mf.FirstVideo, out t), "picture format");
            ulong v; var k = Mf.FrameSize; t.GetUINT64(ref k, out v); w = (int)(v >> 32); h = (int)(v & 0xFFFFFFFF);
            uint s; k = Mf.Stride; stride = t.GetUINT32(ref k, out s) >= 0 ? (int)s : w * 4;
            var ap = ApertureOf(t); crop = ap.IsEmpty ? new Rectangle(0, 0, w, h) : Rectangle.Intersect(ap, new Rectangle(0, 0, w, h));
            Mf.Release(t);
        }
        public static Rectangle ApertureOf(Mf.IMFMediaType t)
        {
            var b = new byte[16]; int got; var k = Mf.Aperture; var p = Marshal.AllocCoTaskMem(16);
            try { if (t.GetBlob(ref k, p, 16, out got) < 0 || got < 16) return Rectangle.Empty; Marshal.Copy(p, b, 0, 16); } finally { Marshal.FreeCoTaskMem(p); }
            int x = BitConverter.ToInt16(b, 2), y = BitConverter.ToInt16(b, 6), cw = BitConverter.ToInt32(b, 8), ch = BitConverter.ToInt32(b, 12);
            return cw > 0 && ch > 0 ? new Rectangle(x, y, cw, ch) : Rectangle.Empty;
        }
        public void Seek(double seconds)
        {
            var p = Mf.Var64((long)(Math.Max(0, seconds) * 1e7));
            try { var g = Guid.Empty; r.SetCurrentPosition(ref g, p); } finally { Marshal.FreeCoTaskMem(p); }
            ended = false; skipUntil = seconds - 0.002;      // Windows goes to the key picture before the time asked for: the ones before it are skipped
        }
        // the next picture (null at the end); the caller owns it
        public Bitmap Next()
        {
            while (!ended)
            {
                uint idx, flags; long ts; Mf.IMFSample s;
                r.ReadSample(Mf.FirstVideo, 0, out idx, out flags, out ts, out s);
                if ((flags & (Mf.EndOfStream | Mf.ReadError)) != 0) { ended = true; Mf.Release(s); return null; }
                if ((flags & 0x20) != 0) ReadType();      // the picture format changed
                if (s == null) continue;
                if (ts / 1e7 < skipUntil) { Mf.Release(s); continue; }
                skipUntil = -1;
                try { Time = ts / 1e7; return ToBitmap(s); } finally { Mf.Release(s); }
            }
            return null;
        }
        Bitmap ToBitmap(Mf.IMFSample s)
        {
            Mf.IMFMediaBuffer b; s.ConvertToContiguousBuffer(out b);
            try
            {
                IntPtr p; int max, cur; b.Lock(out p, out max, out cur);
                try
                {
                    var bmp = new Bitmap(crop.Width, crop.Height, PixelFormat.Format32bppRgb);
                    var d = bmp.LockBits(new Rectangle(0, 0, crop.Width, crop.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
                    try
                    {
                        int st = Math.Abs(stride); long top = stride < 0 ? (long)st * (h - 1) : 0;      // a negative stride: the rows are stored bottom first
                        for (int y = 0; y < crop.Height; y++)
                        {
                            long row = stride < 0 ? top - (long)st * (y + crop.Y) : (long)st * (y + crop.Y);
                            long off = row + crop.X * 4; if (off < 0 || off + crop.Width * 4 > cur) break;
                            Mf.Copy(d.Scan0 + y * d.Stride, p + (int)off, (IntPtr)(crop.Width * 4));
                        }
                    }
                    finally { bmp.UnlockBits(d); }
                    return bmp;
                }
                finally { b.Unlock(); }
            }
            finally { Mf.Release(b); }
        }
        public void Dispose() { Release(); }
    }

    // A file's whole sound as 48 kHz stereo floats (interleaved), whatever it was recorded at. null when it has none.
    static class AudioDecoder
    {
        public const int Rate = 48000;
        public static float[] Read(string path, Func<bool> cancelled = null)
        {
            Mf.Start(); Mf.IMFSourceReader r;
            Mf.Check(Mf.MFCreateSourceReaderFromURL(path, null, out r), "open " + System.IO.Path.GetFileName(path));
            try
            {
                Mf.IMFMediaType nt; if (r.GetNativeMediaType(Mf.FirstAudio, 0, out nt) < 0) return null; Mf.Release(nt);
                r.SetStreamSelection(Mf.AllStreams, false); r.SetStreamSelection(Mf.FirstAudio, true);
                var t = Mf.NewType(); var g = Mf.MajorType; var v = Mf.Audio; t.SetGUID(ref g, ref v); g = Mf.SubType; v = Mf.Float; t.SetGUID(ref g, ref v);
                Mf.Check(r.SetCurrentMediaType(Mf.FirstAudio, IntPtr.Zero, t), "sound as floats"); Mf.Release(t);
                Mf.IMFMediaType ct; Mf.Check(r.GetCurrentMediaType(Mf.FirstAudio, out ct), "sound format");
                uint ch, rate; var k = Mf.Channels; ct.GetUINT32(ref k, out ch); k = Mf.Rate; ct.GetUINT32(ref k, out rate); Mf.Release(ct);
                if (ch < 1 || rate < 1000) return null;
                var raw = new List<float>(1 << 20); var tmp = new float[0];
                while (true)
                {
                    if (cancelled != null && cancelled()) return null;
                    uint idx, flags; long ts; Mf.IMFSample s; r.ReadSample(Mf.FirstAudio, 0, out idx, out flags, out ts, out s);
                    if ((flags & (Mf.EndOfStream | Mf.ReadError)) != 0) { Mf.Release(s); break; }
                    if (s == null) continue;
                    Mf.IMFMediaBuffer b; s.ConvertToContiguousBuffer(out b);
                    IntPtr p; int max, cur; b.Lock(out p, out max, out cur);
                    int n = cur / 4; if (tmp.Length < n) tmp = new float[n]; Marshal.Copy(p, tmp, 0, n);
                    b.Unlock(); Mf.Release(b); Mf.Release(s);
                    for (int i = 0; i < n; i++) raw.Add(tmp[i]);
                }
                return ToStereo48(raw, (int)ch, (int)rate);
            }
            finally { Mf.Release(r); }
        }
        // any channel count and rate to 48 kHz stereo (linear interpolation; the first two channels, or the one copied to both)
        static float[] ToStereo48(List<float> raw, int ch, int rate)
        {
            long frames = raw.Count / ch; if (frames == 0) return null;
            long outFrames = (long)Math.Floor(frames * (double)Rate / rate); var o = new float[outFrames * 2];
            double step = rate / (double)Rate;
            for (long i = 0; i < outFrames; i++)
            {
                double pos = i * step; long a = (long)pos; double f = pos - a; long b = Math.Min(frames - 1, a + 1);
                float l0 = raw[(int)(a * ch)], l1 = raw[(int)(b * ch)];
                float r0 = ch > 1 ? raw[(int)(a * ch + 1)] : l0, r1 = ch > 1 ? raw[(int)(b * ch + 1)] : l1;
                o[i * 2] = (float)(l0 + (l1 - l0) * f); o[i * 2 + 1] = (float)(r0 + (r1 - r0) * f);
            }
            return o;
        }
    }

    // Writes an MP4 one picture at a time (H.264), with 48 kHz stereo sound (AAC). Pictures are 32-bit bitmaps of the video's size.
    class Mp4Writer : IDisposable
    {
        Mf.IMFSinkWriter w; uint vs, au; readonly int width, height, fps; readonly bool audio; long frames, audioFrames;
        public Mp4Writer(string path, int width, int height, int fps, bool audio)
        {
            this.width = width & ~1; this.height = height & ~1; this.fps = fps; this.audio = audio;
            Mf.Start();
            try { Open(path, true); } catch (Exception) { Mf.Release(w); w = null; Open(path, false); }      // the graphics card's encoder first, Windows' own if it refuses
        }
        void Open(string path, bool hardware)
        {
            Mf.IMFAttributes a; Mf.Check(Mf.MFCreateAttributes(out a, 1), "attributes"); var hk = Mf.Hardware; a.SetUINT32(ref hk, hardware ? 1u : 0u);
            Mf.Check(Mf.MFCreateSinkWriterFromURL(path, IntPtr.Zero, a, out w), "create " + System.IO.Path.GetFileName(path)); Mf.Release(a);
            var o = Mf.NewType(); Set(o, Mf.MajorType, Mf.Video); Set(o, Mf.SubType, Mf.H264);
            uint br = (uint)Math.Max(1500000, Math.Min(16000000, (long)width * height * fps / 3));
            U32(o, Mf.Bitrate, br); U32(o, Mf.Interlace, 2); U64(o, Mf.FrameSize, Mf.Pack(width, height)); U64(o, Mf.FrameRate, Mf.Pack(fps, 1)); U64(o, Mf.PixelAspect, Mf.Pack(1, 1));
            U32(o, Mf.KeySpacing, (uint)(fps * 2));      // a key picture every two seconds, so the video can be jumped about in quickly
            w.AddStream(o, out vs); Mf.Release(o);
            var i = Mf.NewType(); Set(i, Mf.MajorType, Mf.Video); Set(i, Mf.SubType, Mf.RGB32);
            U32(i, Mf.Interlace, 2); U64(i, Mf.FrameSize, Mf.Pack(width, height)); U64(i, Mf.FrameRate, Mf.Pack(fps, 1)); U64(i, Mf.PixelAspect, Mf.Pack(1, 1)); U32(i, Mf.Stride, (uint)(width * 4));
            Mf.Check(w.SetInputMediaType(vs, i, null), "picture input"); Mf.Release(i);
            if (audio)
            {
                var ao = Mf.NewType(); Set(ao, Mf.MajorType, Mf.Audio); Set(ao, Mf.SubType, Mf.AAC);
                U32(ao, Mf.Bits, 16); U32(ao, Mf.Rate, AudioDecoder.Rate); U32(ao, Mf.Channels, 2); U32(ao, Mf.BytesPerSec, 24000);
                w.AddStream(ao, out au); Mf.Release(ao);
                var ai = Mf.NewType(); Set(ai, Mf.MajorType, Mf.Audio); Set(ai, Mf.SubType, Mf.PCM);
                U32(ai, Mf.Bits, 16); U32(ai, Mf.Rate, AudioDecoder.Rate); U32(ai, Mf.Channels, 2); U32(ai, Mf.BlockAlign, 4); U32(ai, Mf.BytesPerSec, AudioDecoder.Rate * 4);
                Mf.Check(w.SetInputMediaType(au, ai, null), "sound input"); Mf.Release(ai);
            }
            w.BeginWriting();
        }
        static void Set(Mf.IMFMediaType t, Guid k, Guid v) { t.SetGUID(ref k, ref v); }
        static void U32(Mf.IMFMediaType t, Guid k, uint v) { t.SetUINT32(ref k, v); }
        static void U64(Mf.IMFMediaType t, Guid k, ulong v) { t.SetUINT64(ref k, v); }

        public int Width { get { return width; } }
        public int Height { get { return height; } }
        // the next picture; it must be width x height
        public void AddFrame(Bitmap bmp)
        {
            int size = width * height * 4; Mf.IMFMediaBuffer b; Mf.Check(Mf.MFCreateMemoryBuffer(size, out b), "picture buffer"); Mf.IMFSample s = null;
            try
            {
                IntPtr p; int max, cur; b.Lock(out p, out max, out cur);
                var d = bmp.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
                try { for (int y = 0; y < height; y++) Mf.Copy(p + y * width * 4, d.Scan0 + y * d.Stride, (IntPtr)(width * 4)); }
                finally { bmp.UnlockBits(d); b.Unlock(); }
                b.SetCurrentLength(size);
                Mf.Check(Mf.MFCreateSample(out s), "sample"); s.AddBuffer(b);
                long dur = 10000000L / fps; s.SetSampleTime(frames * dur); s.SetSampleDuration(dur);
                w.WriteSample(vs, s); frames++;
            }
            finally { Mf.Release(s); Mf.Release(b); }
        }
        // the next stretch of sound: interleaved stereo floats at 48 kHz
        public void AddAudio(float[] st, int offset, int count)
        {
            if (!audio || count <= 0) return;
            int n = count / 2, size = n * 4; Mf.IMFMediaBuffer b; Mf.Check(Mf.MFCreateMemoryBuffer(size, out b), "sound buffer"); Mf.IMFSample s = null;
            try
            {
                var pcm = new short[n * 2]; for (int i = 0; i < n * 2; i++) { float f = st[offset + i]; pcm[i] = (short)(f >= 1f ? 32767 : f <= -1f ? -32768 : f * 32767f); }
                IntPtr p; int max, cur; b.Lock(out p, out max, out cur); Marshal.Copy(pcm, 0, p, n * 2); b.Unlock(); b.SetCurrentLength(size);
                Mf.Check(Mf.MFCreateSample(out s), "sample"); s.AddBuffer(b);
                s.SetSampleTime(audioFrames * 10000000L / AudioDecoder.Rate); s.SetSampleDuration(n * 10000000L / AudioDecoder.Rate);
                w.WriteSample(au, s); audioFrames += n;
            }
            finally { Mf.Release(s); Mf.Release(b); }
        }
        public void Finish() { if (w == null) return; try { w.Finish(); } finally { Mf.Release(w); w = null; } }
        public void Dispose() { Mf.Release(w); w = null; }
    }

    // Plays sound for the preview: 48 kHz stereo floats pulled from a source as it plays. Position says how far it has got.
    class WavePlayer : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)] struct WAVEFORMATEX { public ushort wFormatTag, nChannels; public uint nSamplesPerSec, nAvgBytesPerSec; public ushort nBlockAlign, wBitsPerSample, cbSize; }
        [StructLayout(LayoutKind.Sequential)] struct WAVEHDR { public IntPtr lpData; public uint dwBufferLength, dwBytesRecorded; public IntPtr dwUser; public uint dwFlags, dwLoops; public IntPtr lpNext, reserved; }
        [StructLayout(LayoutKind.Sequential)] struct MMTIME { public uint wType; public uint u; public uint pad; }
        [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr h, int dev, ref WAVEFORMATEX f, IntPtr cb, IntPtr inst, int flags);
        [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveOutReset(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveOutClose(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveOutGetPosition(IntPtr h, ref MMTIME t, int size);

        const int Frames = 4800, Count = 4;      // 0.1 s per buffer
        IntPtr dev; readonly IntPtr[] hdrs = new IntPtr[Count], bufs = new IntPtr[Count]; Thread th; volatile bool run; volatile Func<float[], int, int> fill; bool open; readonly object devLock = new object();
        // fill(buffer, frames): writes up to that many stereo frames, returns how many (0 = nothing more)
        public WavePlayer(Func<float[], int, int> fill) { this.fill = fill; }
        public bool Start()
        {
            var f = new WAVEFORMATEX { wFormatTag = 1, nChannels = 2, nSamplesPerSec = AudioDecoder.Rate, wBitsPerSample = 16, nBlockAlign = 4, nAvgBytesPerSec = AudioDecoder.Rate * 4 };
            if (waveOutOpen(out dev, -1, ref f, IntPtr.Zero, IntPtr.Zero, 0) != 0) return false;
            open = true; int hs = Marshal.SizeOf(typeof(WAVEHDR));
            for (int i = 0; i < Count; i++) { bufs[i] = Marshal.AllocHGlobal(Frames * 4); hdrs[i] = Marshal.AllocHGlobal(hs); var h = new WAVEHDR { lpData = bufs[i], dwBufferLength = Frames * 4, dwFlags = 1 }; Marshal.StructureToPtr(h, hdrs[i], false); }
            run = true; th = new Thread(Loop) { IsBackground = true, Priority = ThreadPriority.AboveNormal }; th.Start();
            return true;
        }
        void Loop()
        {
            int hs = Marshal.SizeOf(typeof(WAVEHDR)); var fl = new float[Frames * 2]; var pcm = new short[Frames * 2]; var prepared = new bool[Count];
            while (run)
            {
                bool any = false;
                for (int i = 0; i < Count && run; i++)
                {
                    lock (devLock)
                    {
                        var h = (WAVEHDR)Marshal.PtrToStructure(hdrs[i], typeof(WAVEHDR));
                        if ((h.dwFlags & 1) == 0) continue;      // still playing
                        if (prepared[i]) { waveOutUnprepareHeader(dev, hdrs[i], hs); prepared[i] = false; }
                        Array.Clear(fl, 0, fl.Length); var f = fill; int n = f != null ? f(fl, Frames) : 0;      // no fill: silence
                        for (int k = 0; k < Frames * 2; k++) { float v = fl[k]; pcm[k] = (short)(v >= 1f ? 32767 : v <= -1f ? -32768 : v * 32767f); }
                        Marshal.Copy(pcm, 0, bufs[i], Frames * 2);
                        h = new WAVEHDR { lpData = bufs[i], dwBufferLength = Frames * 4 }; Marshal.StructureToPtr(h, hdrs[i], false);
                        waveOutPrepareHeader(dev, hdrs[i], hs); prepared[i] = true; waveOutWrite(dev, hdrs[i], hs); any = true;
                    }
                }
                if (!any) Thread.Sleep(10);
            }
        }
        // play something else from now on (null: silence): what is queued is dropped, so it is heard at once, and the position starts again from 0
        public void Restart(Func<float[], int, int> f)
        {
            lock (devLock) { fill = f; lock (sync) { if (open) waveOutReset(dev); } }
        }
        // seconds played since Start (or the last Restart)
        readonly object sync = new object();      // the position is read from another thread: never while the device is being closed
        public double Position
        {
            get { lock (sync) { if (!open) return 0; var t = new MMTIME { wType = 4 }; if (waveOutGetPosition(dev, ref t, Marshal.SizeOf(typeof(MMTIME))) != 0 || t.wType != 4) return 0; return t.u / (double)(AudioDecoder.Rate * 4); } }
        }
        public void Dispose()
        {
            lock (sync) { if (!open) return; open = false; }
            run = false; if (th != null) th.Join(500);
            waveOutReset(dev); int hs = Marshal.SizeOf(typeof(WAVEHDR));
            for (int i = 0; i < Count; i++) { waveOutUnprepareHeader(dev, hdrs[i], hs); Marshal.FreeHGlobal(hdrs[i]); Marshal.FreeHGlobal(bufs[i]); }
            waveOutClose(dev);
        }
    }
}
