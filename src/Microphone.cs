using System.IO;
using System.Runtime.InteropServices;

namespace Airhand;

/// Where recorded sound comes from.
interface ISound : IDisposable { byte[] SoFar(); }

/// The microphone through the modern Windows way, which can leave out the laptop's own sound processing.
sealed class Microphone : ISound
{
    public enum Mode { Normal, Speech, Raw }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Enumerator { }
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEnumerator { void EnumAudioEndpoints(); void GetDefaultAudioEndpoint(int flow, int role, out IDevice device); }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevice
    {
        void Activate(in Guid id, int context, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        void OpenPropertyStore(int access, out IntPtr store);
        void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }
    [ComImport, Guid("726778CD-F60A-4EDA-82DE-E47610CD78AA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IClient
    {
        void Initialize(int share, uint flags, long duration, long period, IntPtr format, IntPtr session);
        void GetBufferSize(out uint n); void GetStreamLatency(out long n); void GetCurrentPadding(out uint n);
        void IsFormatSupported(); void GetMixFormat(out IntPtr f); void GetDevicePeriod(out long a, out long b);
        void Start(); void Stop(); void Reset(); void SetEventHandle(IntPtr h);
        void GetService(in Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        void IsOffloadCapable(int category, out int yes);
        void SetClientProperties(in Properties p);
    }
    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICapture
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong a, out ulong b);
        void ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }
    [StructLayout(LayoutKind.Sequential)] struct Properties { public int size, offload, category, options; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct Format { public short tag, channels; public int rate, bytes; public short align, bits, extra; }

    readonly IClient client;
    readonly ICapture capture;
    readonly MemoryStream all = new();
    System.Threading.Timer? timer;
    readonly string id;
    readonly int most;
    bool gone;

    static IDevice Default() { ((IEnumerator)new Enumerator()).GetDefaultAudioEndpoint(1, 0, out var d); return d; }

    /// False after somebody plugs in or chooses another microphone.
    public bool StillDefault { get { try { Default().GetId(out var now); return now == id; } catch (Exception) { return false; } } }

    /// Gets it ready, which is the slow part. It doesn't record until Begin.
    public Microphone(int rate, TimeSpan longest, Mode mode)
    {
        most = (int)(rate * 2 * longest.TotalSeconds);
        var device = Default();
        device.GetId(out id);
        device.Activate(typeof(IClient).GUID, 23, IntPtr.Zero, out var o);
        client = (IClient)o;
        if (mode != Mode.Normal) client.SetClientProperties(new Properties { size = 16, category = mode == Mode.Speech ? 9 : 0, options = mode == Mode.Raw ? 1 : 0 });
        var f = Marshal.AllocHGlobal(Marshal.SizeOf<Format>());
        try
        {
            Marshal.StructureToPtr(new Format { tag = 1, channels = 1, rate = rate, bytes = rate * 2, align = 2, bits = 16 }, f, false);
            // Windows converts to our format. Half a second of buffer, in case we are late.
            client.Initialize(0, 0x80000000 | 0x08000000, 5_000_000, 0, f, IntPtr.Zero);
        }
        finally { Marshal.FreeHGlobal(f); }
        client.GetService(typeof(ICapture).GUID, out var c);
        capture = (ICapture)c;
    }

    public void Begin()
    {
        client.Start();
        timer = new System.Threading.Timer(_ => Collect(), null, 30, 30);
    }

    void Collect()
    {
        lock (all)
        {
            if (gone) return;
            while (capture.GetNextPacketSize(out var ready) == 0 && ready > 0 && capture.GetBuffer(out var data, out var frames, out var flags, out _, out _) == 0)
            {
                var bytes = new byte[frames * 2];
                if ((flags & 2) == 0) Marshal.Copy(data, bytes, 0, bytes.Length); // 2 means silence
                capture.ReleaseBuffer(frames);
                if (all.Length < most) all.Write(bytes);
            }
        }
    }

    public byte[] SoFar() { Collect(); lock (all) return all.ToArray(); }

    /// The sound since the last time. It isn't kept any longer here.
    public byte[] Take() { Collect(); lock (all) { var some = all.ToArray(); all.SetLength(0); return some; } }

    public void Dispose()
    {
        lock (all)
        {
            if (gone) return;
            gone = true;
            timer?.Dispose();
            try { client.Stop(); } catch (COMException) { }
            Marshal.ReleaseComObject(capture);
            Marshal.ReleaseComObject(client);
        }
    }
}
