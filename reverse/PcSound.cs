// Listens to what this PC is playing (WASAPI loopback) and hands it on as 16-bit stereo.
// Nothing is recorded or stored: each piece is sent and forgotten.
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

class PcSound
{
    public event Action<byte[]> Piece;       // little-endian 16-bit stereo
    public event Action FormatChanged;       // the sample rate is different from now on
    public volatile int Rate = 48000;
    readonly string deviceId;                // null = whatever Windows plays through
    Thread thread;
    volatile bool stop;

    public PcSound(string deviceId) { this.deviceId = deviceId; }

    public void Start()
    {
        if (thread != null) return;
        stop = false;
        thread = new Thread(Run) { IsBackground = true, Name = "PC sound", Priority = ThreadPriority.AboveNormal };
        thread.Start();
    }

    public void Stop()
    {
        Thread t = thread;
        thread = null;
        stop = true;
        if (t != null && t != Thread.CurrentThread) t.Join(2000);
    }

    void Run()
    {
        while (!stop)
        {
            try { Capture(); }
            catch (Exception ex)        // for example headphones unplugged: pick up the new output
            {
                Log.Write("PC sound: " + ex.Message);
                for (int i = 0; i < 10 && !stop; i++) Thread.Sleep(50);
            }
        }
    }

    void Capture()
    {
        IMMDeviceEnumerator list = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        IMMDevice device;
        if (deviceId == null) Check(list.GetDefaultAudioEndpoint(0, 0, out device)); else Check(list.GetDevice(deviceId, out device));
        string id;
        Check(device.GetId(out id));
        Guid clientId = typeof(IAudioClient).GUID, captureId = typeof(IAudioCaptureClient).GUID;
        object o;
        Check(device.Activate(ref clientId, 23, IntPtr.Zero, out o));
        IAudioClient client = (IAudioClient)o;
        IntPtr format;
        Check(client.GetMixFormat(out format));
        try
        {
            int channels = Marshal.ReadInt16(format, 2), rate = Marshal.ReadInt32(format, 4), frame = Marshal.ReadInt16(format, 12), bits = Marshal.ReadInt16(format, 14);
            Check(client.Initialize(0, 0x00020000, 2000000, 0, format, IntPtr.Zero));      // shared, loopback, 200 ms
            Check(client.GetService(ref captureId, out o));
            IAudioCaptureClient capture = (IAudioCaptureClient)o;
            if (rate != Rate) { Rate = rate; Action changed = FormatChanged; if (changed != null) changed(); }
            Check(client.Start());
            try { Pump(list, id, capture, channels, rate, frame, bits); }
            finally { client.Stop(); }
        }
        finally { Marshal.FreeCoTaskMem(format); }
    }

    void Pump(IMMDeviceEnumerator list, string id, IAudioCaptureClient capture, int channels, int rate, int frame, int bits)
    {
        Stopwatch clock = Stopwatch.StartNew();
        long sent = 0, nextLook = 1000;
        while (!stop)
        {
            int frames;
            Check(capture.GetNextPacketSize(out frames));
            while (frames > 0)
            {
                IntPtr data; int flags; long a, b;
                Check(capture.GetBuffer(out data, out frames, out flags, out a, out b));
                byte[] piece = (flags & 2) != 0 ? new byte[frames * 4] : Convert(data, frames, channels, frame, bits);
                Check(capture.ReleaseBuffer(frames));
                sent += frames;
                Send(piece);
                Check(capture.GetNextPacketSize(out frames));
            }
            // Windows hands over nothing while the PC is quiet. Fill in silence so the phone's timing stays steady.
            long due = clock.ElapsedMilliseconds * rate / 1000;
            if (due - sent > rate / 10)
            {
                int missing = (int)(due - sent - rate / 20);
                sent += missing;
                Send(new byte[missing * 4]);
            }
            else if (sent > due + rate / 10) sent = due;
            if (deviceId == null && clock.ElapsedMilliseconds > nextLook)
            {
                nextLook = clock.ElapsedMilliseconds + 1000;
                IMMDevice now; string nowId;
                if (list.GetDefaultAudioEndpoint(0, 0, out now) != 0 || now.GetId(out nowId) != 0 || nowId != id) return;
            }
            Thread.Sleep(5);
        }
    }

    void Send(byte[] piece) { Action<byte[]> p = Piece; if (p != null && piece.Length > 0) p(piece); }

    static byte[] Convert(IntPtr data, int frames, int channels, int frame, int bits)
    {
        byte[] result = new byte[frames * 4];
        int count = frames * channels;
        float[] s = new float[count];
        if (bits == 32) Marshal.Copy(data, s, 0, count);
        else if (bits == 16) { short[] w = new short[count]; Marshal.Copy(data, w, 0, count); for (int i = 0; i < count; i++) s[i] = w[i] / 32768f; }
        else return result;
        for (int f = 0; f < frames; f++)
        {
            int at = f * channels;
            float left = s[at], right = channels > 1 ? s[at + 1] : left;
            if (channels >= 6)      // surround: fold the centre and side speakers in
            {
                left = (left + 0.7f * s[at + 2] + 0.7f * s[at + 4]) * 0.6f;
                right = (right + 0.7f * s[at + 2] + 0.7f * s[at + 5]) * 0.6f;
            }
            Put(result, f * 4, left);
            Put(result, f * 4 + 2, right);
        }
        return result;
    }

    static void Put(byte[] to, int at, float v)
    {
        int n = (int)Math.Round(Math.Max(-1f, Math.Min(1f, v)) * 32767f);
        to[at] = (byte)n;
        to[at + 1] = (byte)(n >> 8);
    }

    static void Check(int result) { if (result < 0) Marshal.ThrowExceptionForHR(result); }
}

[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDeviceEnumerator
{
    [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IntPtr devices);
    [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDevice
{
    [PreserveSig] int Activate(ref Guid id, int context, IntPtr options, [MarshalAs(UnmanagedType.IUnknown)] out object result);
    [PreserveSig] int OpenPropertyStore(int access, out IntPtr store);
    [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
}

[ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioClient
{
    [PreserveSig] int Initialize(int shareMode, int flags, long buffer, long period, IntPtr format, IntPtr session);
    [PreserveSig] int GetBufferSize(out int frames);
    [PreserveSig] int GetStreamLatency(out long latency);
    [PreserveSig] int GetCurrentPadding(out int frames);
    [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
    [PreserveSig] int GetMixFormat(out IntPtr format);
    [PreserveSig] int GetDevicePeriod(out long normal, out long minimum);
    [PreserveSig] int Start();
    [PreserveSig] int Stop();
    [PreserveSig] int Reset();
    [PreserveSig] int SetEventHandle(IntPtr handle);
    [PreserveSig] int GetService(ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object service);
}

[ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioCaptureClient
{
    [PreserveSig] int GetBuffer(out IntPtr data, out int frames, out int flags, out long position, out long time);
    [PreserveSig] int ReleaseBuffer(int frames);
    [PreserveSig] int GetNextPacketSize(out int frames);
}
