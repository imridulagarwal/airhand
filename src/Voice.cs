using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Airhand;

/// Records while the key is held and turns it into text on this computer. The sound is never saved or sent anywhere.
sealed partial class Voice : IDisposable
{
    const int Rate = 16000;
    /// Longer than anybody holds a key for one request.
    static readonly TimeSpan Longest = TimeSpan.FromSeconds(120);
    /// Writing down text for an app, not a request to us. It changes what the recogniser expects.
    public bool Writing { get; set; }
    /// The sound starts with the wake phrase, so the name is expected too.
    public bool Calling { get; set; }

    readonly HttpClient http = new(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(30) };
    readonly SemaphoreSlim starting = new(1, 1);
    Process? server;
    int port;
    ISound? recorder;
    System.Threading.Timer? idle;

    static string? Program => Files.Find(@"voice\whisper-server.exe", "whisper", "Release", "whisper-server.exe");
    static string? Model => Files.Find(@"voice\ggml-small-q5_1.bin", "models", "ggml-small-q5_1.bin");

    public static bool Available => Program is not null && Model is not null;

    /// The words so far, while the key is held.
    public event Action<string>? Heard;
    /// Off means it works out the language itself, which takes twice as long.
    public string Language { get; set; } = "en";
    /// Names and apps that it should expect, such as "Nadia, Outlook".
    public Func<string> Expect { get; set; } = () => "";

    /// Louder than a quiet room on a laptop that already removes noise. Quiet speech must still pass.
    const double Quiet = 0.0015;
    /// Anything above this may be the soft end of a word, so an earlier result doesn't cover it.
    const double Silent = 0.0003;

    CancellationTokenSource? previewing;
    /// The newest recognition, running or done, and how much of the sound it covers.
    (Task<string?> Work, int Length)? latest;

    /// Starts listening, and loads the speech model meanwhile.
    public void Start()
    {
        Begin();
        Note($"listening, microphone on {started} ms after the key");
        previewing?.Cancel();
        latest = null;
        previewing = new();
        _ = PreviewAsync(recorder!.SoFar, previewing.Token).ContinueWith(x => _ = x.Exception, TaskContinuationOptions.OnlyOnFaulted);
    }

    /// Milliseconds of sound received so far.
    public int Received => (recorder?.SoFar().Length ?? 0) / (Rate * 2 / 1000);

    Stopwatch begun = new();

    /// The microphone without the laptop's own noise and echo removal, which can cut speech to pieces. Otherwise whatever opens.
    static Microphone? Prepare()
    {
        foreach (var mode in new[] { Microphone.Mode.Raw, Microphone.Mode.Normal })
            try { return new Microphone(Rate, Longest, mode); }
            catch (Exception e) { Note($"{mode} microphone didn't open: 0x{e.HResult:X8}"); }
        return null;
    }

    Task<Microphone?>? prepared;
    /// Opening takes half a second, enough to lose the first word. This does it ahead, without recording.
    public void GetReady() => prepared ??= Task.Run(Prepare);

    /// Records from the moment the key goes down. Cancel throws it away if that was only a tap.
    public void Begin()
    {
        if (recorder is not null) return;
        begun = Stopwatch.StartNew();
        GetReady();
        var m = (prepared ?? Task.Run(Prepare)).GetAwaiter().GetResult();
        prepared = null;
        try
        {
            if (m is not null && !m.StillDefault) { m.Dispose(); m = Prepare(); }
            m?.Begin();
        }
        catch (Exception e)
        {
            // It went to sleep or was unplugged since we got it ready.
            Note($"prepared microphone didn't start: 0x{e.HResult:X8}");
            m?.Dispose();
            m = Prepare();
            m?.Begin();
        }
        recorder = m is not null ? m : new Recorder(Rate, Longest);
        started = begun.ElapsedMilliseconds;
    }
    long started;

    /// How loud it is now, 0 to 1, and whether anything like speech has come in.
    public (double Level, bool Heard) Hearing()
    {
        if (recorder?.SoFar() is not { Length: >= 3200 } sound) return (0, false);
        return (Math.Clamp(Loudness(sound.AsSpan(sound.Length - 3200)) * 18, 0, 1), SpokenUntil(sound, Quiet, 1.8) > 0);
    }

    /// Whether anything was said, and for how many milliseconds it has been quiet since.
    public (bool Spoke, int Quiet, int All) Pause()
    {
        if (recorder?.SoFar() is not { Length: > 0 } sound) return (false, 0, 0);
        int until = SpokenUntil(sound, Quiet, 1.8);
        return (until > 0, (sound.Length - until) / (Rate * 2 / 1000), sound.Length / (Rate * 2 / 1000));
    }

    /// Times and causes, for finding faults. Never the words or the sound.
    public static void Note(string what)
    {
        try
        {
            var f = Path.Combine(Product.Roaming, "voice.log");
            Directory.CreateDirectory(Path.GetDirectoryName(f)!);
            if (File.Exists(f) && new FileInfo(f).Length > 100_000) File.Delete(f);
            File.AppendAllText(f, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  {what}\n");
        }
        catch (Exception) { }
    }

    public void Cancel()
    {
        previewing?.Cancel();
        previewing = null;
        latest = null;
        recorder?.Dispose();
        recorder = null;
        GetReady();
    }

    /// Recognizes everything so far, again and again, as fast as this computer can.
    async Task PreviewAsync(Func<byte[]> soFar, CancellationToken stop)
    {
        await ReadyAsync();
        while (!stop.IsCancellationRequested)
        {
            var sound = soFar();
            int spoken = SpokenUntil(sound, Quiet, 1.8) == 0 ? 0 : SpokenUntil(sound, Silent, 1.3), had = latest?.Length ?? 0;
            // Wait for half a second of new speech, or for the pause after the last word.
            if (spoken <= had || (spoken - had < Rate && sound.Length - spoken < Rate / 2)) { await Task.Delay(60, stop); continue; }
            var work = RecognizeAsync(sound, stop);
            latest = (work, sound.Length);
            var text = await work;
            if (stop.IsCancellationRequested) return;
            Note($"so far {text?.Split(' ').Length ?? 0} words, {begun.ElapsedMilliseconds} ms after the key");
            if (text is not null) Heard?.Invoke(text);
        }
    }

    /// What was said, or null if nothing was.
    public async Task<string?> FinishAsync(CancellationToken stop)
    {
        if (recorder is not { } r) return null;
        // The last word is often still on its way when the key goes up.
        await Task.Delay(120, stop);
        var sound = r.SoFar();
        recorder = null;
        r.Dispose();
        GetReady();
        return await FinishAsync(sound, stop);
    }

    async Task<string?> FinishAsync(byte[] sound, CancellationToken stop)
    {
        var preview = previewing;
        previewing = null;
        var last = latest;
        latest = null;
        try
        {
            bool any = SpokenUntil(sound, Quiet, 1.8) > 0;
            Note($"let go after {sound.Length / 32} ms, {(any ? "something was loud enough" : "too quiet")}, level {Loudness(sound):0.0000}");
            if (sound.Length < Rate * 2 * 0.3 || !any) return null;
            int spoken = SpokenUntil(sound, Silent, 1.3);
            // It may already know everything that was said.
            if (last is { } l && l.Length >= spoken) try { if (await l.Work.WaitAsync(stop) is { } known) { Note($"all {known.Split(' ').Length} words were known already"); return known; } } catch (Exception) when (!stop.IsCancellationRequested) { }
            preview?.Cancel();
            var clock = Stopwatch.StartNew();
            var text = await RecognizeAsync(sound, stop);
            Note($"recognised {text?.Split(' ').Length ?? 0} words in {clock.ElapsedMilliseconds} ms");
            return text;
        }
        finally { preview?.Cancel(); }
    }

    /// For the self-test: plays a recording into the same path, at the speed it was spoken.
    public async Task<string?> PretendAsync(byte[] sound, CancellationToken stop)
    {
        Cancel();
        var clock = Stopwatch.StartNew();
        byte[] SoFar() => sound[..Math.Min(sound.Length, (int)(clock.ElapsedMilliseconds * Rate / 1000) * 2)];
        previewing = new();
        var p = PreviewAsync(SoFar, previewing.Token);
        _ = p.ContinueWith(x => _ = x.Exception, TaskContinuationOptions.OnlyOnFaulted);
        await Task.Delay(sound.Length * 1000 / 2 / Rate + 120, stop);
        return await FinishAsync(sound, stop);
    }

    static double Loudness(ReadOnlySpan<byte> pcm)
    {
        double sum = 0;
        var s = MemoryMarshal.Cast<byte, short>(pcm);
        foreach (var v in s) sum += (double)v * v;
        return s.Length == 0 ? 0 : Math.Sqrt(sum / s.Length) / 32768;
    }

    /// Where the last loud moment ends, in bytes. 0 if it was quiet all along.
    /// Loud is above `least`, and `times` above the room, which is taken from the quietest fifth of the recording.
    static int SpokenUntil(byte[] pcm, double least, double times)
    {
        var parts = new double[pcm.Length / 3200];
        for (int i = 0; i < parts.Length; i++) parts[i] = Loudness(pcm.AsSpan(i * 3200, 3200));
        if (parts.Length == 0) return 0;
        double room = parts.Order().ElementAt(parts.Length / 5), limit = Math.Max(least, room * times);
        return (Array.FindLastIndex(parts, p => p > limit) + 1) * 3200;
    }

    public async Task<string?> RecognizeAsync(byte[] sound, CancellationToken stop)
    {
        await ReadyAsync();
        double seconds = sound.Length / 2.0 / Rate;
        using var form = new MultipartFormDataContent
        {
            { new ByteArrayContent(Wav(sound)), "file", "speech.wav" },
            { new StringContent("text"), "response_format" },
            { new StringContent("0"), "temperature" },
            { new StringContent(Language), "language" },
            // It normally works on 30 seconds, however short the clip. 50 steps are one second.
            { new StringContent(Math.Clamp((int)(seconds * 50) + 128, 512, 1500).ToString()), "audio_ctx" },
        };
        // It reads this as what was said before, and spells names the same way.
        var names = string.Join(", ", new[] { Calling ? Product.Name : "", Expect() }.Where(x => x.Length > 0));
        if (names.Length > 0) form.Add(new StringContent(Writing ? $"Hello, this is a message with full sentences. It is about {names}." : $"A request to a computer. Names: {names}."), "prompt");
        using var answer = await http.PostAsync($"http://127.0.0.1:{port}/inference", form, stop);
        if (!answer.IsSuccessStatusCode) throw new StepFailed("Speech recognition didn't work. Try again.");
        var text = Noise().Replace(await answer.Content.ReadAsStringAsync(stop), " ");
        text = Regex.Replace(text, @"\s+", " ").Trim();
        // What it writes for a click or a breath.
        if (text.Trim(' ', '.', '!').ToLowerInvariant() is "you" or "thank you" or "thanks for watching" or "bye") return null;
        return text.Any(char.IsLetterOrDigit) ? text : null;
    }

    // Whisper writes sounds as [MUSIC] or (typing).
    [GeneratedRegex(@"\[[^\]]*\]|\([^)]*\)|\*[^*]*\*|♪")]
    private static partial Regex Noise();

    internal static byte[] Wav(byte[] pcm)
    {
        using var m = new MemoryStream();
        using var w = new BinaryWriter(m);
        w.Write("RIFF"u8); w.Write(36 + pcm.Length); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(pcm.Length); w.Write(pcm);
        w.Flush();
        return m.ToArray();
    }

    async Task ReadyAsync()
    {
        await starting.WaitAsync();
        try
        {
            // It holds about 300 MB, so it leaves after ten quiet minutes.
            idle?.Dispose();
            idle = new System.Threading.Timer(_ => Quit(), null, TimeSpan.FromMinutes(10), Timeout.InfiniteTimeSpan);
            if (server is { HasExited: false }) return;
            if (Program is not { } program || Model is not { } model) throw new StepFailed($"The speech files are missing. Install {Product.Name} again.");
            using (var free = new TcpListener(IPAddress.Loopback, 0)) { free.Start(); port = ((IPEndPoint)free.LocalEndpoint).Port; }
            var info = new ProcessStartInfo(program) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(program)! };
            foreach (var a in new[] { "-m", model, "--host", "127.0.0.1", "--port", port.ToString(), "-l", "en", "-nf", "-t", Math.Clamp(Environment.ProcessorCount / 2, 2, 8).ToString() }) info.ArgumentList.Add(a);
            try { server = Process.Start(info); }
            catch (Exception) { throw new StepFailed("Windows didn't let the speech program start. Security software may be blocking it."); }
            Children.Add(server!);
            for (int i = 0; i < 150; i++)
            {
                if (server!.HasExited) throw new StepFailed("The speech program stopped. Security software may be blocking it.");
                try { using var c = new TcpClient(); await c.ConnectAsync(IPAddress.Loopback, port); return; }
                catch (SocketException) { await Task.Delay(100); }
            }
            throw new StepFailed("The speech program didn't start in time.");
        }
        finally { starting.Release(); }
    }

    void Quit()
    {
        try { server?.Kill(); } catch (Exception) { }
        server?.Dispose();
        server = null;
    }

    public void Dispose() { Cancel(); prepared?.GetAwaiter().GetResult()?.Dispose(); idle?.Dispose(); Quit(); http.Dispose(); }
}

/// Reads replies aloud with the voice that Windows uses.
sealed class Speaker
{
    dynamic? voice;

    public void Say(string text)
    {
        try
        {
            voice ??= Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpVoice")!);
            voice!.Speak(text, 1 | 2 | 16); // in the background, instead of what it was saying, as plain text
        }
        catch (Exception) { /* No voice installed. The text is on the bar anyway. */ }
    }

    public void Hush() { if (voice is not null) try { voice.Speak("", 1 | 2); } catch (Exception) { } }
}

/// Programs that we started end with us, even if we crash.
static class Children
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr a, string? name);
    [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int kind, IntPtr info, int size);
    [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

    static readonly Lazy<IntPtr> Job = new(() =>
    {
        var job = CreateJobObject(IntPtr.Zero, null);
        const int size = 144; // JOBOBJECT_EXTENDED_LIMIT_INFORMATION on x64
        var info = Marshal.AllocHGlobal(size);
        for (int i = 0; i < size; i++) Marshal.WriteByte(info, i, 0);
        Marshal.WriteInt32(info, 16, 0x2000); // end them when the job closes
        SetInformationJobObject(job, 9, info, size);
        Marshal.FreeHGlobal(info);
        return job;
    });

    public static void Add(Process p) { try { AssignProcessToJobObject(Job.Value, p.Handle); } catch (Exception) { } }
}

/// The microphone, through the oldest and most widely supported Windows way.
sealed class Recorder : ISound
{
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct Format { public short tag, channels; public int rate, bytes; public short align, bits, extra; }
    [StructLayout(LayoutKind.Sequential)]
    struct Header { public IntPtr data; public int length, recorded; public IntPtr user; public int flags, loops; public IntPtr next, reserved; }
    [DllImport("winmm.dll")] static extern int waveInOpen(out IntPtr h, int device, ref Format f, IntPtr callback, IntPtr instance, int flags);
    [DllImport("winmm.dll")] static extern int waveInPrepareHeader(IntPtr h, IntPtr header, int size);
    [DllImport("winmm.dll")] static extern int waveInUnprepareHeader(IntPtr h, IntPtr header, int size);
    [DllImport("winmm.dll")] static extern int waveInAddBuffer(IntPtr h, IntPtr header, int size);
    [DllImport("winmm.dll")] static extern int waveInStart(IntPtr h);
    [DllImport("winmm.dll")] static extern int waveInReset(IntPtr h);
    [DllImport("winmm.dll")] static extern int waveInClose(IntPtr h);

    readonly IntPtr device;
    readonly IntPtr[] headers;
    readonly int part, most;
    readonly MemoryStream all = new();
    readonly System.Threading.Timer timer;
    static readonly int HeaderSize = Marshal.SizeOf<Header>();
    int next;
    bool gone;

    // Ten short buffers in turn, so the sound so far can be read while recording.
    public Recorder(int rate, TimeSpan longest)
    {
        part = rate * 2 / 10;
        most = (int)(rate * 2 * longest.TotalSeconds);
        var f = new Format { tag = 1, channels = 1, rate = rate, bytes = rate * 2, align = 2, bits = 16 };
        if (waveInOpen(out device, -1, ref f, IntPtr.Zero, IntPtr.Zero, 0) != 0)
            throw new StepFailed("I can't use the microphone. Check Windows Settings, Privacy, Microphone.");
        headers = new IntPtr[10];
        for (int i = 0; i < headers.Length; i++)
        {
            headers[i] = Marshal.AllocHGlobal(HeaderSize);
            Marshal.StructureToPtr(new Header { data = Marshal.AllocHGlobal(part), length = part }, headers[i], false);
            waveInPrepareHeader(device, headers[i], HeaderSize);
            waveInAddBuffer(device, headers[i], HeaderSize);
        }
        waveInStart(device);
        timer = new System.Threading.Timer(_ => Collect(true), null, 50, 50);
    }

    void Collect(bool again)
    {
        lock (all)
        {
            if (gone) return;
            for (int n = 0; n < headers.Length; n++)
            {
                var h = Marshal.PtrToStructure<Header>(headers[next]);
                if ((h.flags & 1) == 0) return; // not full yet
                if (h.recorded > 0 && all.Length < most)
                {
                    var bytes = new byte[Math.Min(h.recorded, part)];
                    Marshal.Copy(h.data, bytes, 0, bytes.Length);
                    all.Write(bytes);
                }
                if (again) waveInAddBuffer(device, headers[next], HeaderSize);
                next = (next + 1) % headers.Length;
            }
        }
    }

    public byte[] SoFar() { Collect(true); lock (all) return all.ToArray(); }

    public void Dispose()
    {
        lock (all)
        {
            if (gone) return;
            gone = true;
            timer.Dispose();
            waveInReset(device);
            foreach (var h in headers)
            {
                var data = Marshal.PtrToStructure<Header>(h).data;
                waveInUnprepareHeader(device, h, HeaderSize);
                Marshal.FreeHGlobal(data);
                Marshal.FreeHGlobal(h);
            }
            waveInClose(device);
        }
    }
}
