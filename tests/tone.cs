// Plays a faint test tone (1000 Hz left, 10000 Hz right) on one audio output, so tests don't disturb the one in use.
// tone.exe list            shows "id<TAB>name" for each output
// tone.exe <id> <seconds>  prints the time it started, in milliseconds
using System;
using System.Runtime.InteropServices;
using System.Threading;

static class Tone
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)]
    struct Caps { public short mid, pid; public int version; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string name; public int formats; public short channels, reserved; public int support; }
    [StructLayout(LayoutKind.Sequential)] struct Header { public IntPtr data; public int length, recorded; public IntPtr user; public int flags, loops; public IntPtr next, reserved; }
    [DllImport("winmm")] static extern int waveOutGetNumDevs();
    [DllImport("winmm", CharSet = CharSet.Unicode)] static extern int waveOutGetDevCapsW(IntPtr id, out Caps caps, int size);
    [DllImport("winmm")] static extern int waveOutMessage(IntPtr id, int message, IntPtr a, IntPtr b);
    [DllImport("winmm")] static extern int waveOutOpen(out IntPtr handle, int id, byte[] format, IntPtr callback, IntPtr instance, int flags);
    [DllImport("winmm")] static extern int waveOutPrepareHeader(IntPtr handle, IntPtr header, int size);
    [DllImport("winmm")] static extern int waveOutWrite(IntPtr handle, IntPtr header, int size);

    static string Id(int n)
    {
        IntPtr b = Marshal.AllocHGlobal(1024);
        return waveOutMessage((IntPtr)n, 0x0811, b, (IntPtr)1024) == 0 ? Marshal.PtrToStringUni(b) : "";
    }

    static int Main(string[] args)
    {
        for (int i = 0; i < waveOutGetNumDevs(); i++)
        {
            if (args[0] == "list") { Caps c; waveOutGetDevCapsW((IntPtr)i, out c, Marshal.SizeOf(typeof(Caps))); Console.WriteLine(Id(i) + "\t" + c.name); continue; }
            if (!string.Equals(Id(i), args[0], StringComparison.OrdinalIgnoreCase)) continue;
            int seconds = int.Parse(args[1]), rate = 48000;
            byte[] format = new byte[18];
            BitConverter.GetBytes((short)1).CopyTo(format, 0); BitConverter.GetBytes((short)2).CopyTo(format, 2);
            BitConverter.GetBytes(rate).CopyTo(format, 4); BitConverter.GetBytes(rate * 4).CopyTo(format, 8);
            BitConverter.GetBytes((short)4).CopyTo(format, 12); BitConverter.GetBytes((short)16).CopyTo(format, 14);
            IntPtr handle;
            int error = waveOutOpen(out handle, i, format, IntPtr.Zero, IntPtr.Zero, 0);
            if (error != 0) { Console.WriteLine("error " + error); return 1; }
            short[] s = new short[rate * 2 * seconds];
            for (int f = 0; f < rate * seconds; f++) { s[f * 2] = (short)(1600 * Math.Sin(2 * Math.PI * 1000 * f / rate)); s[f * 2 + 1] = (short)(1600 * Math.Sin(2 * Math.PI * 10000 * f / rate)); }
            Header h = new Header(); h.length = s.Length * 2; h.data = Marshal.AllocHGlobal(h.length); Marshal.Copy(s, 0, h.data, s.Length);
            IntPtr p = Marshal.AllocHGlobal(Marshal.SizeOf(h)); Marshal.StructureToPtr(h, p, false);
            waveOutPrepareHeader(handle, p, Marshal.SizeOf(h));
            Console.WriteLine("started " + (DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds.ToString("0"));
            waveOutWrite(handle, p, Marshal.SizeOf(h));
            Thread.Sleep(seconds * 1000 + 300);
            return 0;
        }
        return args[0] == "list" ? 0 : 2;
    }
}
