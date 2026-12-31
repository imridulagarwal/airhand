using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Channels;

namespace Airhand;

/// What a build puts its lines into. Every call comes from one thread at a time.
interface IBuilder
{
    void Line(string line);
    /// Shows the lines so far. When they come faster than the app can draw, one picture covers several.
    void Paint();
    /// Looks at what was made. Returns problems in words for the model, or nothing.
    List<string> Check();
    /// The last touches.
    void Finish();
    /// Follow the work on the screen, until the person looks around by themselves.
    bool Follow { get; set; }
    string Doing { get; }
    /// As the app shows it in its title.
    string FileName { get; }
}

/// Makes a workbook, document or slides from lines while ChatGPT is still writing them.
/// Goes through the app's own interface, so it needs no mouse, keyboard or pictures.
sealed partial class Build
{
    [GeneratedRegex(@"^BUILD\s+(excel|word|powerpoint)\s+(new|here)\b", RegexOptions.IgnoreCase)]
    private static partial Regex First();

    /// Whether this could still become a build. The first words of a normal answer can't.
    public static bool Maybe(string reply)
    {
        var s = reply.TrimStart('`', '\r', '\n', ' ');
        return s.Length < 6 ? "BUILD ".StartsWith(s, StringComparison.Ordinal) || reply.StartsWith('`') : s.StartsWith("BUILD ", StringComparison.Ordinal);
    }

    readonly Channel<string> lines = Channel.CreateUnbounded<string>();
    readonly StringBuilder rest = new();
    readonly IntPtr window;
    readonly CancellationToken stop;
    readonly Task worker;
    readonly List<string> problems = [];
    IBuilder? to;
    bool follow = true, shown;
    /// The time spent in the app, without waiting for the model's next line.
    readonly System.Diagnostics.Stopwatch busy = new();
    readonly System.Diagnostics.Stopwatch painted = System.Diagnostics.Stopwatch.StartNew();

    public event Action<string>? Status;
    /// When the first line had run.
    public event Action? Started;
    /// What the model wants to tell the person.
    public string Said { get; private set; } = "";
    public int Lines { get; private set; }

    /// `window` is what was in front. `earlier` goes on with the same file, to put something right.
    public Build(IntPtr window, IBuilder? earlier, CancellationToken stop)
    {
        this.window = window;
        this.stop = stop;
        to = earlier;
        worker = Task.Run(WorkAsync);
    }

    public IBuilder? Builder => to;

    public void LookAway() { follow = false; if (to is { } b) b.Follow = false; }

    /// The next piece of the answer. A piece can end in the middle of a line.
    public void Add(string piece)
    {
        lock (rest)
        {
            rest.Append(piece);
            while (rest.ToString().IndexOf('\n') is var i and >= 0)
            {
                lines.Writer.TryWrite(rest.ToString(0, i).TrimEnd('\r'));
                rest.Remove(0, i + 1);
            }
        }
    }

    /// Waits for every line. Returns what went wrong, for the model.
    public async Task<List<string>> FinishAsync()
    {
        lock (rest) { if (rest.Length > 0) lines.Writer.TryWrite(rest.ToString()); rest.Clear(); }
        lines.Writer.TryComplete();
        await worker;
        return problems;
    }

    async Task WorkAsync()
    {
        try { await ReadAsync(); }
        // Excel must never stay frozen, whatever happens.
        catch (Exception) { to?.Paint(); throw; }
    }

    async Task ReadAsync()
    {
        await foreach (var raw in lines.Reader.ReadAllAsync(stop))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("```")) continue;
            if (First().Match(line) is { Success: true } m)
            {
                await Office.WhilePaused(stop);
                using var opening = to is null ? Track.Start("tool", "open file", m.Groups[1].Value) : null;
                to ??= Office.Open(m.Groups[1].Value.ToLowerInvariant(), m.Groups[2].Value.Equals("new", StringComparison.OrdinalIgnoreCase), window, stop);
                to.Follow = follow;
                continue;
            }
            if (to is null) continue;
            if (Regex.Match(line, @"^END\b[ .:]*(.*)$") is { Success: true } end) { Said = end.Groups[1].Value.Trim(); break; }
            await Office.WhilePaused(stop);
            busy.Start();
            try { to.Line(line); }
            catch (StepFailed e) { if (problems.Count < 12) problems.Add($"\"{(line.Length > 120 ? line[..120] + "…" : line)}\" didn't run: {e.Message}"); }
            Lines++;
            if (lines.Reader.Count == 0 || painted.ElapsedMilliseconds > 350) { to.Paint(); painted.Restart(); if (!shown) { shown = true; Started?.Invoke(); } }
            busy.Stop();
            Status?.Invoke(to.Doing);
        }
        if (to is null) return;
        busy.Start();
        try { to.Finish(); problems.AddRange(to.Check()); }
        finally { to.Paint(); }
        Track.Now?.Add(new("tool", "build", to is ExcelBuilder ? "Excel" : to is WordBuilder ? "Word" : "PowerPoint", 0, Math.Round(busy.Elapsed.TotalSeconds, 2), $"{Lines} lines"));
    }
}

/// Finds and starts the Office apps.
static partial class Office
{
    [DllImport("ole32.dll", CharSet = CharSet.Unicode)] static extern int CLSIDFromProgID(string name, out Guid id);
    [DllImport("oleaut32.dll")] static extern int GetActiveObject(ref Guid id, IntPtr zero, [MarshalAs(UnmanagedType.IUnknown)] out object? found);
    [DllImport("oleacc.dll")] static extern int AccessibleObjectFromWindow(IntPtr h, uint what, ref Guid iid, [MarshalAs(UnmanagedType.IDispatch)] out object? found);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string? title);

    /// Whether the person is working on something else right now. Then a new file opens behind, so their keys don't land in it.
    public static Func<bool> PersonBusy = () => false;
    /// Returns when nobody holds the task with the Pause button.
    public static Func<CancellationToken, Task> WhilePaused = _ => Task.CompletedTask;

    /// Brings a new file forward, or gives the screen back if the app took it from somebody who is working.
    public static void Front(IntPtr made, IntPtr was)
    {
        if (!PersonBusy()) Native.SetForegroundWindow(made);
        else if (was != IntPtr.Zero && Native.GetForegroundWindow() != was) Native.SetForegroundWindow(was);
    }

    /// Opens the app with an empty new file. Returns its window.
    public static IntPtr NewFile(string app, CancellationToken stop)
    {
        try
        {
            var (id, name) = app switch { "excel" => ("Excel.Application", "Excel"), "word" => ("Word.Application", "Word"), _ => ("PowerPoint.Application", "PowerPoint") };
            dynamic a = Start(id, name, out _);
            return Patiently(() =>
            {
                a.Visible = app == "powerpoint" ? (object)-1 : true;
                if (app == "excel") { a.UserControl = true; a.Workbooks.Add(); return new IntPtr(Convert.ToInt64((object)a.Hwnd)); }
                if (app == "word") return new IntPtr(Convert.ToInt64((object)a.Documents.Add().ActiveWindow.Hwnd));
                a.Presentations.Add(-1);
                return FindWindowEx(IntPtr.Zero, IntPtr.Zero, "PPTFrameClass", null); // the one on top
            }, stop);
        }
        finally { Release(); }
    }

    /// Shows a file that was built before. By name, because holding on to it would keep the app in memory.
    public static bool Show(string app, string name)
    {
        try
        {
            if (CLSIDFromProgID(app switch { "excel" => "Excel.Application", "word" => "Word.Application", _ => "PowerPoint.Application" }, out var id) != 0 || GetActiveObject(ref id, IntPtr.Zero, out var found) != 0 || found is null) return false;
            dynamic a = found;
            dynamic window = app switch { "excel" => a.Workbooks[name].Windows[1], "word" => a.Documents[name].ActiveWindow, _ => a.Presentations[name].Windows[1] };
            window.Activate();
            var h = app == "powerpoint" ? FindWindowEx(IntPtr.Zero, IntPtr.Zero, "PPTFrameClass", null) : new IntPtr(Convert.ToInt64((object)window.Hwnd));
            if (Native.IsIconic(h)) Native.ShowWindow(h, 9);
            Native.SetForegroundWindow(h);
            return true;
        }
        catch (Exception) { return false; }
        finally { Release(); }
    }

    /// For tests: never touch an Excel that's already open.
    public static bool Separate;

    public static IBuilder Open(string app, bool fresh, IntPtr window, CancellationToken stop) => app switch
    {
        "excel" => new ExcelBuilder(fresh, window, stop),
        "word" => new WordBuilder(fresh, stop),
        _ => new SlidesBuilder(fresh, stop),
    };

    public static dynamic Start(string progId, string name, out bool started)
    {
        started = true;
        if (CLSIDFromProgID(progId, out var id) != 0) throw new StepFailed($"{name} isn't installed on this computer.");
        lock (gate) if (spare is { } ready && ready.Id == progId) { spare = null; return ready.App; }
        if (!Separate && GetActiveObject(ref id, IntPtr.Zero, out var found) == 0 && found is not null) { started = false; return found; }
        try { return Activator.CreateInstance(Type.GetTypeFromCLSID(id)!)!; }
        catch (Exception) { throw new StepFailed($"{name} didn't start."); }
    }

    static readonly Lock gate = new();
    static (string Id, object App)? spare;

    /// Starts the app that the request is likely to need, out of sight, while ChatGPT still thinks. Not if one is open.
    public static void GetReady(string request)
    {
        bool Has(string words) => Regex.IsMatch(request, $@"\b({words})\b", RegexOptions.IgnoreCase);
        if (!Has("make|create|build|write|draft|prepare|generate|design|do|need|want")) return;
        var (id, process) =
            Has("powerpoint|slides?|deck|presentation") ? ("PowerPoint.Application", "POWERPNT") :
            Has("excel|spreadsheet|workbook|financial|budget|forecast|p&l|balance sheet|cash flow|dcf|valuation|model") ? ("Excel.Application", "EXCEL") :
            Has("word|memo|letter|document|proposal|report|essay") ? ("Word.Application", "WINWORD") : ("", "");
        lock (gate)
        {
            if (id == "" || spare is not null || !(Separate && id[0] == 'E') && System.Diagnostics.Process.GetProcessesByName(process).Length > 0) return;
            try { spare = (id, Activator.CreateInstance(Type.GetTypeFromProgID(id)!)!); } catch (Exception) { /* The build says so if it needs it. */ }
        }
    }

    /// Closes the app that was started ahead, if nothing used it.
    public static void NotNeeded()
    {
        lock (gate)
        {
            if (spare is not { } s) return;
            try { ((dynamic)s.App).Quit(); } catch (Exception) { }
            spare = null;
        }
    }

    /// Excel's own object for the workbook window in front. Null if there is none, or a cell is being edited.
    public static dynamic? SheetWindow(IntPtr window)
    {
        if (window == IntPtr.Zero || Native.ClassOf(window) != "XLMAIN") return null;
        var h = FindWindowEx(FindWindowEx(window, IntPtr.Zero, "XLDESK", null), IntPtr.Zero, "EXCEL7", null);
        var dispatch = new Guid("00020400-0000-0000-C000-000000000046");
        return h != IntPtr.Zero && AccessibleObjectFromWindow(h, 0xFFFFFFF0, ref dispatch, out var found) == 0 ? found : null;
    }

    /// Office refuses calls while a cell is being edited or a dialog is open. That passes.
    public static T Patiently<T>(Func<T> f, CancellationToken stop)
    {
        for (int i = 0; ; i++)
        {
            stop.ThrowIfCancellationRequested();
            try { return f(); }
            catch (COMException e) when ((uint)e.HResult is 0x80010001 or 0x8001010A or 0x800AC472)
            {
                // Somebody is typing in a cell. That can take a while, and the task waits for them.
                if (i > 3000) throw new StepFailed("The app stayed busy. Finish editing the cell or close its open window, then ask again.");
                Thread.Sleep(100);
            }
            catch (COMException e) when ((uint)e.HResult is 0x800706BA or 0x80010108 or 0x800706BE) { throw new OperationCanceledException("The file was closed."); }
            catch (COMException e) { throw new StepFailed(Tidy(e.Message)); }
            catch (Microsoft.CSharp.RuntimeBinder.RuntimeBinderException e) { throw new StepFailed(Tidy(e.Message)); }
        }
    }

    public static void Patiently(Action f, CancellationToken stop) => Patiently(() => { f(); return 0; }, stop);

    /// For calls that take another Office object, without a dynamic argument (see ExcelBuilder.Prepare).
    public static object? Call(object on, string method, params object?[] with)
    {
        try { return on.GetType().InvokeMember(method, System.Reflection.BindingFlags.InvokeMethod, null, on, with, System.Globalization.CultureInfo.GetCultureInfo("en-US")); }
        catch (System.Reflection.TargetInvocationException e) when (e.InnerException is COMException inner) { throw inner; }
    }

    static string Tidy(string s) => s.StartsWith("Exception from HRESULT") ? "The app didn't accept it." : s.ReplaceLineEndings(" ");

    /// An Office app that somebody still holds on to stays in memory after its window closes.
    public static void Release()
    {
        for (int i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
    }

    /// For tests: keeps a copy of what was built as a PDF and a file, and closes only that file.
    public static string SaveAndClose(IBuilder b, string path)
    {
        try
        {
            var (app, file, ending) = b switch { ExcelBuilder x => x.Parts, WordBuilder x => x.Parts, SlidesBuilder x => x.Parts, _ => throw new InvalidOperationException() };
            dynamic f = file, a = app;
            if (b is ExcelBuilder) { a.DisplayAlerts = false; f.SaveAs(path + ending); if (Environment.GetEnvironmentVariable("AIRHAND_PDF") == "1") { foreach (dynamic s in f.Worksheets) { s.PageSetup.Orientation = 2; s.PageSetup.Zoom = false; s.PageSetup.FitToPagesWide = 1; s.PageSetup.FitToPagesTall = 1; } f.ExportAsFixedFormat(0, path + ".pdf"); } f.Close(false); a.Quit(); }
            else if (b is WordBuilder) { f.SaveAs2(path + ending); f.ExportAsFixedFormat(path + ".pdf", 17); f.Close(0); a.Quit(0); }
            else { f.SaveAs(path + ending); f.SaveCopyAs(path + ".pdf", 32); f.Close(); if ((int)a.Presentations.Count == 0) a.Quit(); }
            return "saved " + path + ending;
        }
        catch (Exception e) { return "FAIL  couldn't save: " + e.Message; }
    }

    /// Splits "a | b | c". Inside quotes in a formula, | is text.
    public static List<string> Cells(string s)
    {
        var list = new List<string>();
        var one = new StringBuilder();
        bool quoted = false;
        foreach (var c in s)
        {
            if (c == '"' && one.ToString().TrimStart().StartsWith('=')) quoted = !quoted;
            if (c == '|' && !quoted) { list.Add(one.ToString().Trim()); one.Clear(); }
            else one.Append(c);
        }
        list.Add(one.ToString().Trim());
        return list;
    }
}
