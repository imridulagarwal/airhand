using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text.RegularExpressions;
using System.Windows.Threading;

namespace Airhand;

/// What Windows' recogniser calls. These must be public, or Windows can't see them.
[ComImport, Guid("7B8FCB42-0E9D-4F00-A048-7B04D6179D3D"), InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
public interface IWakeEvents { [DispId(7)] void Recognition(int stream, object position, int kind, [MarshalAs(UnmanagedType.IDispatch)] object result); }

[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
public sealed class WakeSink(Action<object> heard) : IWakeEvents { public void Recognition(int stream, object position, int kind, object result) => heard(result); }

/// Waits for "Hey Airhand". Windows' own recogniser only knows this phrase and a few that sound like it, so nothing else ever becomes text.
/// The last seconds of sound stay in memory, are overwritten all the time and are never saved or sent.
sealed partial class Wake : IDisposable
{
    public const string Phrase = "Hey Airhand";
    const int Rate = 16000;
    /// How much sound is kept for the words after the phrase.
    const int Ring = Rate * 2 * 8;


    /// Hands sound to Windows as it comes in. Reading waits until there is some.
    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    public sealed class Feed : IStream
    {
        readonly object gate = new();
        readonly Queue<byte[]> parts = [];
        int used;
        long read;
        internal long Taken;
        bool over;

        public void Put(byte[] some) { lock (gate) { if (parts.Count < 400) parts.Enqueue(some); Monitor.PulseAll(gate); } }
        public void End() { lock (gate) { over = true; Monitor.PulseAll(gate); } }

        public void Read(byte[] to, int count, IntPtr got)
        {
            int n = 0;
            lock (gate)
                while (n < count)
                {
                    while (parts.Count == 0 && !over) Monitor.Wait(gate);
                    if (parts.Count == 0) break;
                    var p = parts.Peek();
                    int take = Math.Min(count - n, p.Length - used);
                    Buffer.BlockCopy(p, used, to, n, take);
                    n += take;
                    used += take;
                    if (used == p.Length) { parts.Dequeue(); used = 0; }
                }
            read += n;
            Taken = read;
            if (got != IntPtr.Zero) Marshal.WriteInt32(got, n);
        }
        public void Seek(long move, int origin, IntPtr at) { if (at != IntPtr.Zero) Marshal.WriteInt64(at, read); }
        public void Stat(out System.Runtime.InteropServices.ComTypes.STATSTG s, int flag) => s = new() { type = 2, cbSize = long.MaxValue / 2 };
        public void Clone(out IStream s) => throw new NotImplementedException();
        public void Commit(int flags) { }
        public void CopyTo(IStream to, long n, IntPtr read, IntPtr written) => throw new NotImplementedException();
        public void LockRegion(long a, long b, int c) => throw new NotImplementedException();
        public void Revert() { }
        public void SetSize(long n) { }
        public void UnlockRegion(long a, long b, int c) => throw new NotImplementedException();
        public void Write(byte[] b, int n, IntPtr w) => throw new NotImplementedException();
    }

    /// The phrase was heard. Gets the sound of the last seconds, which also has what was said right after it.
    public event Action<byte[]>? Heard;
    /// How sure Windows was. For the self-test.
    internal double Sure { get; private set; }
    internal string State => $"Windows took {feed.Taken} bytes of {came}";
    internal const double Enough = 0.62;

    readonly Feed feed = new();
    readonly byte[] ring = new byte[Ring];
    readonly object gate = new();
    long came;
    Dispatcher? loop;
    dynamic? recognizer, context, grammar;
    object? sink;
    Microphone? microphone;
    System.Threading.Timer? pump;
    bool gone;

    /// Whether this Windows can do it. It needs an English recogniser, which most have.
    public static bool Available
    {
        get
        {
            try { dynamic r = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpInprocRecognizer")!)!; int n = r.GetRecognizers("Language=409").Count; if (n == 0) n = r.GetRecognizers("Language=809").Count; Marshal.ReleaseComObject(r); return n > 0; }
            catch (Exception) { return false; }
        }
    }

    public Wake()
    {
        var ready = new TaskCompletionSource();
        var t = new Thread(() =>
        {
            try { Prepare(); ready.SetResult(); }
            catch (Exception e) { ready.SetException(new StepFailed($"The wake word can't be used on this Windows (0x{e.HResult:X8}).")); return; }
            loop = Dispatcher.CurrentDispatcher;
            Dispatcher.Run();
        }) { IsBackground = true, Name = "wake word" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        ready.Task.GetAwaiter().GetResult();
    }

    void Prepare()
    {
        recognizer = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpInprocRecognizer")!)!;
        dynamic english = recognizer.GetRecognizers("Language=409");
        if (english.Count == 0) english = recognizer.GetRecognizers("Language=809");
        recognizer.Recognizer = english.Item(0);
        dynamic format = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpAudioFormat")!)!;
        format.Type = 18; // 16 kHz, 16 bit, one channel
        dynamic stream = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpCustomStream")!)!;
        stream.BaseStream = new UnknownWrapper(feed);
        stream.Format = format;
        recognizer.AudioInputStream = stream;
        context = recognizer.CreateRecoContext();
        var id = typeof(IWakeEvents).GUID;
        ((IConnectionPointContainer)context).FindConnectionPoint(ref id, out var point);
        sink = new WakeSink(Said);
        point!.Advise(sink, out _);
        grammar = context.CreateGrammar(1);
        foreach (var (name, words) in new[] { ("wake", new[] { "hey air hand", "hey airhand", "hi air hand", "hey, air, hand", "air hand" }), ("wake more", ["hey air hand ...", "hey airhand ..."]),
            // What people say all day and what sounds close. These win against the phrase, and are thrown away.
            ("other", ["hey", "hey man", "hey Andrew", "hey and", "hey Aaron", "hey how are you", "hey there", "hey everyone", "hair band", "the other hand", "on the other hand", "in the end", "airplane", "here and", "hey can you", "okay and", "they are", "headband", "hey Alexa", "hey Siri", "okay Google", "a pair of", "air and", "her hand", "hey I am", "hey Anna", "..."]) })
        {
            // Without "active by default" (2), switching all rules on leaves them off.
            dynamic rule = grammar.Rules.Add(name, 1 | 2 | 32, 0);
            foreach (var w in words) rule.InitialState.AddWordTransition(null, w, " ", 1);
        }
        grammar.Rules.Commit();
        grammar.CmdSetRuleState("", 1);
    }

    void Said(object result)
    {
        try
        {
            dynamic r = result;
            string rule = r.PhraseInfo.Rule.Name;
            double sure = r.PhraseInfo.Rule.EngineConfidence;
            Tried?.Invoke(rule, sure);
            if (!rule.StartsWith("wake") || sure < Enough) return;
            Sure = sure;
            long from = Convert.ToInt64(r.PhraseInfo.AudioStreamPosition);
            byte[] last;
            lock (gate)
            {
                // What was said before the phrase is left out. A quarter of a second more, so that its start isn't cut off.
                int n = (int)Math.Clamp(came - from + Rate / 2, Rate, Math.Min(came, Ring)), at = (int)((came - n) % Ring);
                last = new byte[n];
                int first = Math.Min(n, Ring - at);
                Buffer.BlockCopy(ring, at, last, 0, first);
                Buffer.BlockCopy(ring, 0, last, first, n - first);
            }
            ThreadPool.QueueUserWorkItem(_ => Heard?.Invoke(last));
        }
        catch (Exception) { /* A result that it can't describe isn't the phrase. */ }
    }
    internal event Action<string, double>? Tried;

    /// For the microphone, and for recordings in the self-test.
    internal void Put(byte[] some)
    {
        lock (gate) foreach (var b in some) ring[came++ % Ring] = b;
        feed.Put(some);
    }

    /// Opens the microphone. Nothing is recorded to a file.
    public void Listen()
    {
        microphone = new Microphone(Rate, TimeSpan.FromMinutes(1), Microphone.Mode.Normal);
        microphone.Begin();
        pump = new System.Threading.Timer(_ =>
        {
            lock (pump!)
            {
                if (gone) return;
                if (microphone.Take() is { Length: > 0 } some) Put(some);
                // Somebody plugged in another one.
                if (++ticks % 50 == 0 && !microphone.StillDefault)
                    try { var now = new Microphone(Rate, TimeSpan.FromMinutes(1), Microphone.Mode.Normal); now.Begin(); microphone.Dispose(); microphone = now; } catch (Exception) { }
            }
        }, null, Timeout.Infinite, Timeout.Infinite);
        pump.Change(100, 100);
    }
    int ticks;

    /// The sound that came in after the phrase until now, and then no longer: whoever asks takes over.
    public void Dispose()
    {
        if (gone) return;
        gone = true;
        if (pump is not null) lock (pump) pump.Dispose();
        microphone?.Dispose();
        feed.End();
        loop?.BeginInvoke(() =>
        {
            try { grammar!.CmdSetRuleState("", 0); } catch (Exception) { }
            foreach (object? o in new object?[] { grammar, context, recognizer }) if (o is not null) try { Marshal.ReleaseComObject(o); } catch (Exception) { }
            Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
        });
        Array.Clear(ring);
    }

    // "Airhand" isn't a word, so the recogniser writes it in many ways.
    [GeneratedRegex(@"^\W*(?:(?:hey|hi|hay|hate|a|eh|ok|okay|they|here|heya)\W+)?(?:(?:air|er|ear|heir|hair|are|her|error|your|heyer|heyear|hayer|hare)\W*(?:hand|hands|and|end|hen|ant|hound|ham|had|head)|ayrhand|erhand|airhead|airhan|airman|aerhand|arahand|iron\s*hand|arrowhand|airhorn)\b[\s,.!?:;-]*(?<rest>.*)$", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Called();

    /// What was said after the phrase. Empty if nothing was, null if it wasn't the phrase after all.
    public static string? After(string text)
    {
        // The sound before the phrase can have other words in it. Those are thrown away.
        for (int at = 0; at >= 0 && at < text.Length; at = text.IndexOf(' ', at) is var n && n >= 0 ? n + 1 : -1)
            if (Called().Match(text[at..]) is { Success: true } m) return m.Groups["rest"].Value.Trim();
        return null;
    }
}
