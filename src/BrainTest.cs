using System.Diagnostics;
using System.IO;
using System.Text;

namespace Airhand;

/// Tests for the task list, for what the local model understands, and for the files that it leads to.
static partial class SelfTest
{
    static readonly (string Ask, string Front, string Want, string Detail)[] Requests =
    [
        ("Build a financial model with revenue 250 crore growing 12 percent and EBITDA margin 18 percent for 5 years", "chrome", "financial_model", ""),
        ("make a P&L, balance sheet and cash flow for a company with 80 crore sales", "EXCEL", "financial_model", ""),
        ("I need projections for my startup, sales are 2 million dollars", "chrome", "financial_model", ""),
        ("make an EMI schedule for 25 lakh at 8.5 percent for 10 years", "EXCEL", "loan", ""),
        ("what would the repayment look like for a home loan of 60 lakh, make a table", "EXCEL", "loan", ""),
        ("create a budget for our team offsite in Goa, around 6 lakh", "WINWORD", "budget", ""),
        ("monthly household budget in excel", "chrome", "budget", ""),
        ("make a tracker for our vendors with contact, contract end and status", "EXCEL", "table", ""),
        ("I need an attendance sheet for 20 people", "chrome", "table", ""),
        ("write a memo to staff about the new leave policy", "WINWORD", "document", ""),
        ("draft a proposal for solar panels on our campus", "chrome", "document", ""),
        ("make 5 slides about our store expansion", "POWERPNT", "slides", ""),
        ("presentation on cyber security for new employees", "chrome", "slides", ""),
        ("write an email to Priya that the board meeting moves to Monday 3 pm", "OUTLOOK", "email", "Priya"),
        ("reply to this mail and say that I agree", "OUTLOOK", "email", ""),
        ("add a total row under the table", "EXCEL", "edit_excel", ""),
        ("add a column with the growth in percent", "EXCEL", "edit_excel", ""),
        ("make the second paragraph shorter", "WINWORD", "edit_word", ""),
        ("what is the highest number in this sheet?", "EXCEL", "question", ""),
        ("explain what this error means", "chrome", "question", ""),
        ("where is the export button?", "chrome", "question|screen", ""),
        ("click on the save button", "WINWORD", "screen", ""),
        ("search YouTube for guitar lessons", "chrome", "screen", ""),
        ("turn on bluetooth", "explorer", "screen", ""),
        ("open Outlook and go to my calendar", "chrome", "screen", ""),
        ("please do the budget one before the others", "chrome", "prioritize", "2"),
        ("the email can wait, slides are urgent", "chrome", "prioritize", "3"),
        ("I don't need the vendor thing any more", "chrome", "cancel", "1"),
    ];

    /// A file, a part of a name, or null for the built-in model.
    static LocalModel? PickModel(string? model) =>
        string.IsNullOrEmpty(model) || model == "-" ? ModelStore.Choose(null, null)
        : File.Exists(model) ? new(Path.GetFileNameWithoutExtension(model), model, Directory.EnumerateFiles(Path.GetDirectoryName(model)!, "mmproj*").FirstOrDefault(), new FileInfo(model).Length, "test", false)
        : ModelStore.Installed(null).FirstOrDefault(x => x.File.Contains(model, StringComparison.OrdinalIgnoreCase));

    /// `model` is a file or a part of its name. `what` is "sort", "files" or both, which is the default.
    public static async Task BrainAsync(string output, string? model, string? what)
    {
        try
        {
            var m = PickModel(model);
            using var local = new LocalAi { Model = m };
            var brain = new Brain(local, null);
            Log.AppendLine($"      {m?.Name}, {ModelStore.Judge(m!.Name, m.Bytes).Words}");
            var clock = Stopwatch.StartNew();
            await local.WarmAsync();
            Log.AppendLine($"      started in {clock.ElapsedMilliseconds} ms");
            if (what is null or "sort")
            {
                var all = Stopwatch.StartNew();
                foreach (var (ask, front, want, detail) in Requests)
                {
                    clock.Restart();
                    try
                    {
                        bool list = want is "prioritize" or "cancel";
                        var p = await brain.SortAsync(ask, front, list ? "1 = Vendor tracker; 2 = Offsite budget; 3 = Slides on expansion; 4 = Email to Priya" : "", CancellationToken.None);
                        Check(ask, want.Split('|').Contains(p.Kind) && (detail == "" || p.Details.ToString().Contains(detail)), $"{clock.ElapsedMilliseconds} ms: {p.Kind}, {p.Title}, {p.Details}");
                    }
                    catch (StepFailed e) { Check(ask, false, e.Message); }
                }
                Log.AppendLine($"      sorting took {all.ElapsedMilliseconds / Requests.Length} ms on average, writes {local.Speed:0.0} tokens/s");
            }
            if (what is "files" or "sheets" or "texts" || what?.StartsWith("one:") == true || what is null)
            {
                Office.Separate = true;
                int n = 0;
                foreach (var ask in what?.StartsWith("one:") == true ? [what[4..]] : (string[])new[]
                {
                    "Build a financial model with revenue 250 crore growing 12 percent and EBITDA margin 18 percent for 5 years", "make an EMI schedule for 25 lakh at 8.5 percent for 10 years",
                    "create a budget for our team offsite in Goa, around 6 lakh", "make a tracker for our vendors with contact, contract end and status", "write a short memo to staff about the new leave policy", "make 5 slides about our store expansion",
                }.Where((_, i) => what switch { "sheets" => i < 4, "texts" => i >= 4, _ => true }).ToArray())
                {
                    clock.Restart();
                    n++;
                    var plan = await brain.SortAsync(ask, "explorer", "", CancellationToken.None);
                    long sorted = clock.ElapsedMilliseconds;
                    var b = new Build(IntPtr.Zero, null, CancellationToken.None);
                    long first = 0;
                    b.Started += () => first = clock.ElapsedMilliseconds;
                    var text = new StringBuilder();
                    await brain.BuildAsync(plan, ask, IntPtr.Zero, s => { text.Append(s); b.Add(s); }, CancellationToken.None);
                    var wrong = await b.FinishAsync();
                    long done = clock.ElapsedMilliseconds;
                    if (b.Builder is ExcelBuilder x) lastExcel = ExcelPid(x);
                    Check(ask, wrong.Count == 0 && b.Lines > 2, $"{plan.Kind}; sorted {sorted} ms, first line {first} ms, done {done} ms, {b.Lines} lines. {b.Said} {(b.Builder as ExcelBuilder)?.Checked}" + string.Concat(wrong.Take(4).Select(w => "\n        problem: " + w)));
                    await File.WriteAllTextAsync(Path.ChangeExtension(output, $".{n}.lines"), text.ToString());
                    Log.AppendLine("      " + Office.SaveAndClose(b.Builder!, Path.ChangeExtension(output, null) + "-" + n));
                    b = null;
                    await Task.Delay(300);
                    Office.Release();
                    if (lastExcel != 0) { await ExcelLeavesAsync(); lastExcel = 0; }
                }
            }
            if (what == "recall") await RecallAsync(local, output);
            if (what == "screen") await ScreenAsync(local, brain);
            if (what == "leaves") await LeavesAsync(output);
            async Task EditAsync()
            {
                Office.Separate = true;
                var b = new Build(IntPtr.Zero, null, CancellationToken.None);
                b.Add("BUILD excel new\nsheets: Sales\nA1: Sales by branch\nA3: Branch | 2025 | 2026\nA4: Pune | 120 | 150\nA5: Goa | 80 | 96\nA6: Delhi | 200 | 190\nEND\n");
                await b.FinishAsync();
                var file = (ExcelBuilder)b.Builder!;
                lastExcel = ExcelPid(file);
                var h = new IntPtr((int)((dynamic)file.Parts.App).Hwnd);
                foreach (var (ask, want) in new[] { ("add a total row under the table", "B7:C7: =SUM(B4:B6)"), ("add a column with the growth in percent", "D7: =IF(B7=0,\"\",C7/B7-1)"), ("add a column called Target that is 10 percent more than 2026", "E6: =") })
                {
                    clock.Restart();
                    var plan = await brain.SortAsync(ask, "EXCEL, Book1", "", CancellationToken.None);
                    var text = new StringBuilder();
                    var c = new Build(h, null, CancellationToken.None);
                    await brain.BuildAsync(plan, ask, h, s => { text.Append(s); c.Add(s); }, CancellationToken.None);
                    var wrong = await c.FinishAsync();
                    var after = await ExcelBuilder.DescribeAsync(h);
                    Check("Change: " + ask, plan.Kind == "edit_excel" && wrong.Count == 0 && c.Lines > 0 && after.Contains(want) && !after.Contains("E8"), $"{clock.ElapsedMilliseconds} ms\n" + text + string.Concat(wrong.Select(w => "\nproblem: " + w)));
                }
                Log.AppendLine(await ExcelBuilder.DescribeAsync(h));
                Log.AppendLine("      " + Office.SaveAndClose(file, Path.ChangeExtension(output, null)));
            }
            if (what == "edit") { await EditAsync(); await Task.Delay(300); Office.Release(); }
            if (what is null or "mail" or "texts")
            {
                clock.Restart();
                const string ask = "write an email to Priya that the board meeting moves to Monday 3 pm and ask her to tell the others";
                var (to, subject, body) = await brain.MailAsync(await brain.SortAsync(ask, "OUTLOOK", "", CancellationToken.None), ask, null, CancellationToken.None);
                Check("Email text", to.Contains("Priya") && subject.Length > 3 && body.Contains("Monday") && body.Contains('3'), $"{clock.ElapsedMilliseconds} ms\n        To: {to}\n        Subject: {subject}\n        {body.ReplaceLineEndings("\n        ")}");
            }
        }
        catch (Exception e) { Check("Brain", false, e.ToString()); }
        await File.WriteAllTextAsync(output, Log.ToString(), new UTF8Encoding(false));
    }

    /// The task list, without a screen or a model.
    static async Task JobsAsync()
    {
        var gates = new Dictionary<int, TaskCompletionSource<string>>();
        var order = new List<int>();
        var jobs = new Jobs { Run = j => { order.Add(j.Number); var g = gates[j.Number] = new(); j.Stop.Token.Register(() => g.TrySetCanceled()); return g.Task; } };
        Job New(string text) { var j = jobs.Add(text, false, IntPtr.Zero); jobs.Ready(j); return j; }
        var a = New("Financial model for the board"); var b = New("Email to Priya"); var c = New("Budget for the offsite"); var d = New("Slides about safety"); var e = New("Loan schedule");
        Check("Tasks: one runs, the others wait", jobs.Running == a && b.State == JobState.Waiting && order.SequenceEqual([1]));

        foreach (var (say, want) in new[]
        {
            ("make the fourth task priority", "first 4"), ("Do task five first.", "first 5"), ("move the budget to the top", "first 3"), ("cancel task 2", "cancel 2"), ("drop the third one", "cancel 3"), ("prioritize task 4", "first 4"), ("cancel all tasks", "cancel all 0"),
            ("make a budget for the first quarter", "none"), ("cancel my subscription on this page", "none"), ("write an email to the first customer", "none"), ("remove the third row", "none"), ("open the second mail", "none"), ("make task 9 first", "none"), ("delete the budget column first", "none"),
        })
        {
            var got = TaskTalk.Read(say, jobs.All) is { } t ? $"{t.What} {t.Number}" : "none";
            Check($"Task words: {say}", got == want, got);
        }

        jobs.First(d);
        jobs.Cancel(b);
        gates[1].SetResult("ok");
        await Task.Delay(50);
        Check("Tasks: the one put first runs next", jobs.Running == d && a.State == JobState.Done && b.State == JobState.Cancelled, string.Join(",", order));
        jobs.Cancel(d);
        await Task.Delay(50);
        Check("Tasks: stopping one starts the next", jobs.Running == c && d.State == JobState.Cancelled, string.Join(",", order));
        var f = jobs.Add("Report", false, IntPtr.Zero);
        f.State = JobState.Choice;
        f.Question = ("Who?", [("Claude add-in", "Claude"), ("This computer", "local")]);
        Check("Tasks: a question can be answered by voice", TaskTalk.Read("use Claude", jobs.All) is { What: "choose Claude", Number: 6 } && TaskTalk.Read("on this computer", jobs.All) is { What: "choose local" });
        gates[3].SetException(new StepFailed("no"));
        await Task.Delay(50);
        Check("Tasks: a failure doesn't hold up the rest", jobs.Running == e && c.State == JobState.Failed && f.State == JobState.Choice);
        jobs.CancelAll();
        await Task.Delay(50);
        Check("Tasks: cancel all", jobs.All.All(j => j.Over) && jobs.Running is null);
        Check("Tasks: numbers start again", jobs.Add("New", false, IntPtr.Zero).Number == 1);
    }

    /// Pausing and the recorded keys, without touching the mouse or keyboard.
    static async Task HandsAsync()
    {
        using var watch = new InputWatch { IsDown = _ => false };
        var hands = new Hands(watch);
        var clock = Stopwatch.StartNew();
        hands.Looked();
        await Task.Delay(30);
        watch.LastActed = Environment.TickCount64;
        bool seen = false;
        hands.Waiting += on => seen |= on;
        bool again = await hands.WaitAsync(CancellationToken.None);
        // Somebody using the computer during the test makes it longer, never shorter.
        Check("Pause: waits until the person is quiet, then looks again", again && seen && clock.ElapsedMilliseconds >= 2900, clock.ElapsedMilliseconds + " ms");

        foreach (var (name, keys, press, want) in new (string, int[], int[], int)[]
        {
            ("Esc twice", [0x1B], [0x1B, -0x1B, 0x1B, -0x1B], 1), ("Esc once", [0x1B], [0x1B, -0x1B], 0), ("Ctrl+Q", [0xA2, 0x51], [0xA2, 0x51, 0x51, -0x51, -0xA2], 1), ("Ctrl+Q: Q alone", [0xA2, 0x51], [0x51, -0x51], 0),
            ("F8", [0x77], [0x77, -0x77], 1), ("F8: Esc twice does nothing", [0x77], [0x1B, -0x1B, 0x1B, -0x1B], 0),
        })
        {
            var down = new HashSet<int>();
            int stops = 0;
            using var w = new InputWatch { IsDown = down.Contains, StopKeys = keys, Talk = [0xA3] };
            w.EscTwice += () => Interlocked.Increment(ref stops);
            foreach (var k in press) { w.Handle(Math.Abs(k), k < 0, false); if (k < 0) down.Remove(-k); else down.Add(k); }
            await Task.Delay(60);
            Check("Stop keys: " + name, stops == want, stops + " stops");
        }
        foreach (var (keys, stop, ok) in new (int[], bool, bool)[] { ([0xA2, 0xA0, 0x20], false, true), ([0xA2, 0x5B], false, false), ([0x77], true, true), ([0x1B], true, true), ([0x1B], false, false), ([0x41], true, false) })
            Check($"Press keys allowed: {TalkKeys.Name(keys)}", (TalkKeys.PressProblem(keys, stop) is null) == ok, TalkKeys.PressProblem(keys, stop) ?? "yes");
    }

    /// A download that breaks off, goes on, and one that arrives damaged. From a server on this computer.
    static async Task DownloadsAsync()
    {
        var data = new byte[3_000_000];
        new Random(1).NextBytes(data);
        var folder = Path.Combine(Path.GetTempPath(), "airhand-download-test");
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        using var server = new System.Net.HttpListener();
        int port;
        using (var free = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0)) { free.Start(); port = ((System.Net.IPEndPoint)free.LocalEndpoint).Port; }
        server.Prefixes.Add($"http://localhost:{port}/");
        server.Start();
        var asked = new List<string>();
        _ = Task.Run(async () =>
        {
            while (server.IsListening)
            {
                try
                {
                    var c = await server.GetContextAsync();
                    var range = c.Request.Headers["Range"];
                    lock (asked) asked.Add(range ?? "all");
                    int from = range is null ? 0 : int.Parse(range[6..].TrimEnd('-'));
                    if (from > 0) c.Response.StatusCode = 206;
                    c.Response.ContentLength64 = data.Length - from;
                    // The first answer ends in the middle.
                    int n = asked.Count == 1 ? 1_200_000 : data.Length - from;
                    await c.Response.OutputStream.WriteAsync(data.AsMemory(from, n));
                    await c.Response.OutputStream.FlushAsync();
                    if (asked.Count == 1) { await Task.Delay(300); c.Response.Abort(); } else c.Response.Close();
                }
                catch (Exception) { }
            }
        });
        var site = ModelStore.Site;
        ModelStore.Site = $"http://localhost:{port}";
        try
        {
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data));
            var o = new Offer("me/Test-GGUF", "Test", "", "test-Q4_K_M.gguf", data.Length, hash, null, 0, "", "", 0, false);
            long last = 0;
            await ModelStore.DownloadAsync(o, folder, (n, _) => last = n, CancellationToken.None);
            var place = ModelStore.PlaceOf(o, folder);
            Check("Download: goes on after a break", File.Exists(place) && File.ReadAllBytes(place).AsSpan().SequenceEqual(data) && asked.Count == 2 && asked[1] != "all", string.Join(", ", asked));
            Check("Download: the model is found afterwards", ModelStore.Installed(folder).Any(m => m.Ours && m.File == place) && ModelStore.Choose(place, folder)?.File == place);
            string said = "";
            var bad = o with { Repo = "me/Bad-GGUF", Hash = new string('0', 64) };
            try { await ModelStore.DownloadAsync(bad, folder, (_, _) => { }, CancellationToken.None); } catch (StepFailed e) { said = e.Message; }
            Check("Download: a damaged file is not kept", said.Contains("damaged") && !File.Exists(ModelStore.PlaceOf(bad, folder)) && !Directory.EnumerateFiles(folder, "*.part", SearchOption.AllDirectories).Any(), said);
            var mine = ModelStore.Installed(folder).First(m => m.Ours);
            ModelStore.Remove(mine, folder);
            string refused = "";
            try { ModelStore.Remove(mine with { Ours = false }, folder); } catch (StepFailed e) { refused = e.Message; }
            Check("Download: only own models can be deleted", !File.Exists(place) && refused.Length > 0, refused);
        }
        catch (Exception e) { Check("Download", false, e.Message); }
        finally { ModelStore.Site = site; server.Stop(); try { Directory.Delete(folder, true); } catch (IOException) { } }
    }

    static ControlMap Practice()
    {
        var all = new List<Control>();
        void Add(string role, string name, int x, int y) => all.Add(new("c" + (4100 + all.Count), role, name, new(x, y, 60, 20), false, null!));
        int i = 0;
        foreach (var n in "File|Home|Send / Receive|View|Help|New Email|New Items|Ignore|Clean Up|Junk|Delete|Archive|Reply|Reply All|Forward|Meeting|Share to Teams|Move|Rules|Send to OneNote|Unread/Read|Categorize|Follow Up|Address Book|Filter Email|Read Aloud|Translate|Get Add-ins|Viva Insights|Copilot".Split('|')) Add(i < 5 ? "tab" : "button", n, 20 + 60 * i++, i < 5 ? 40 : 80);
        Add("field", "Search", 700, 10); Add("combo", "Current Mailbox", 900, 10);
        i = 0;
        foreach (var n in "Favourites|Inbox|Sent Items|Drafts|Deleted Items|Junk Email|Outbox|Archive folder|RSS Feeds|Search Folders|Calendar|People|Tasks|Notes".Split('|')) Add("item", n, 20, 160 + 24 * i++);
        for (i = 0; i < 40; i++) Add("item", $"{new[] { "Asha Rao", "Finance Team", "Rohit Sen", "HR Desk", "Travel Desk" }[i % 5]}, {new[] { "Quarterly numbers", "Invoice pending", "Site visit plan", "Leave balance", "Ticket to Pune" }[i % 5]} {i + 1}, Received Mon", 260, 160 + 20 * i);
        Add("button", "Reply", 900, 170); Add("button", "Forward", 980, 170); Add("document", "Message", 700, 220);
        for (i = 0; i < 20; i++) Add("link", "Reference " + (i + 1), 700, 400 + 18 * i);
        return new(IntPtr.Zero, all.Take(60).ToList(), all.Skip(60).ToList());
    }

    static readonly Shot Blank = new([], 0, new(0, 0, 1920, 1200), IntPtr.Zero);

    static void BriefOffline()
    {
        foreach (var (ask, want) in new[] { ("what does EBITDA mean", true), ("What is a balance sheet?", false), ("explain compound interest", true), ("what does this error mean", false), ("what is the total", false), ("what is on my screen", false), ("what is selected", false), ("who is Ada Lovelace", true), ("how do I add a chart", false) })
            Check("Needs no look at the screen: " + ask, Brain.Knowledge(ask) == want, want ? "answers at once" : "looks first");
        var map = Practice();
        foreach (var (ask, want) in new[] { ("click New Email", "New Email"), ("compose a mail", "New Email"), ("open the mail from the travel desk", "Travel Desk"), ("go to my calendar", "Calendar"), ("find the invoice", "Invoice pending"), ("reply to this", "\"Reply\""), ("open reference 17", "Reference 17"), ("search for budget", "\"Search\""), ("open the latest mail", "Asha Rao, Quarterly numbers 1,"), ("read this aloud", "Read Aloud"), ("mark it as unread", "Unread/Read"), ("empty the junk folder", "Junk Email") })
        {
            var (text, hidden) = Controls.Brief(map, Blank, ask, Brain.Short);
            Check("Short list: " + ask, text.Contains(want) && text.Split('\n').Length <= Brain.Short + 3, $"{text.Length} characters instead of {Controls.Describe(map, Blank).Length}, {hidden} left out");
        }
    }

    /// The same requests with the short list and with the long one that was used before.
    static async Task ScreenAsync(LocalAi local, Brain brain)
    {
        var map = Practice();
        await brain.DecideAsync(null, "Front window: none", "scroll down", [], CancellationToken.None);
        foreach (bool brief in new[] { true, false })
        {
            int right = 0, read = 0;
            var asks = new[] { ("click New Email", "New Email"), ("compose a mail", "New Email"), ("open the mail from the travel desk", "Travel Desk"), ("go to my calendar", "Calendar"), ("reply to this", "Reply"), ("open the latest mail", "Quarterly numbers 1,"), ("search for budget", "Search"), ("where is the junk folder", "Junk") };
            if (!brief) asks = asks[..4];
            var all = Stopwatch.StartNew();
            foreach (var (ask, want) in asks)
            {
                var clock = Stopwatch.StartNew();
                var steps = await brain.DecideAsync(null, "Front window: OUTLOOK, Inbox - Outlook\n" + (brief ? Controls.Brief(map, Blank, ask, Brain.Short).Text : Controls.Describe(map, Blank)), ask, [], CancellationToken.None);
                var got = steps.Count == 0 ? "nothing" : map.Find(steps[0].Ref)?.Name ?? steps[0].Action + " " + steps[0].Text;
                read += local.LastRead;
                if (got.Contains(want)) right++;
                Log.AppendLine($"      {(got.Contains(want) ? "ok " : "NO ")} {(brief ? "short" : "long ")} {ask}: {got}, {clock.ElapsedMilliseconds} ms, read {local.LastRead}");
            }
            Check($"Screen steps with the {(brief ? "short" : "long")} list", right >= asks.Length - 1, $"{right} of {asks.Length} right, {all.ElapsedMilliseconds / asks.Length} ms on average, {read / asks.Length} tokens read");
        }
    }

    /// Whatever we did with a sheet, Excel must leave memory when its window closes. No AI.
    static async Task LeavesAsync(string output)
    {
        foreach (var step in new[] { "nothing", "read", "find the table", "change" })
        {
            int pid = await UseSheetAsync(step, Path.ChangeExtension(output, null) + "-" + step.Replace(' ', '-'));
            await Task.Delay(300);
            Office.Release();
            bool gone = false;
            for (int i = 0; i < 40 && !gone; i++) { try { using var p = Process.GetProcessById(pid); gone = p.HasExited; } catch (ArgumentException) { gone = true; } if (!gone) await Task.Delay(200); }
            Check("Excel leaves after: " + step, gone, "process " + pid);
        }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static async Task<int> UseSheetAsync(string step, string path)
    {
        Office.Separate = true;
        var b = new Build(IntPtr.Zero, null, CancellationToken.None);
        b.Add("BUILD excel new\nsheets: Sales\nA3: Branch | 2025 | 2026\nA4: Pune | 120 | 150\nEND\n");
        await b.FinishAsync();
        var file = (ExcelBuilder)b.Builder!;
        int pid = (int)ExcelPid(file);
        var h = new IntPtr((int)((dynamic)file.Parts.App).Hwnd);
        if (step == "read") await ExcelBuilder.DescribeAsync(h);
        if (step == "find the table") await ExcelBuilder.TableAsync(h);
        if (step == "change") { var c = new Build(h, null, CancellationToken.None); c.Add("BUILD excel here\nA5: Goa | 1 | 2\nEND\n"); await c.FinishAsync(); }
        Log.AppendLine("      " + Office.SaveAndClose(file, path));
        return pid;
    }
    /// Opens the add-in's pane in a new file and types into it, but never presses Enter, so nothing is sent. Then takes the text out again.
    public static async Task AddinAsync(string output, string app)
    {
        if (app == "outlook")
        {
            try
            {
                Log.AppendLine("      " + Mail.Draft("", "Airhand test", "Hi,\n\nThis is only a test & nothing is sent.\n\nBest regards,", false, false));
                await Task.Delay(1500);
                dynamic o = Activator.CreateInstance(Type.GetTypeFromProgID("Outlook.Application")!)!;
                bool found = false;
                for (int i = (int)o.Inspectors.Count; i > 0; i--)
                {
                    dynamic item = o.Inspectors[i].CurrentItem;
                    if ((string)item.Subject != "Airhand test") continue;
                    found = true;
                    string body = item.Body;
                    Check("Outlook draft has the text", body.TrimStart().StartsWith("Hi,") && body.Contains("test & nothing"), $"{body.Length} characters with the signature, sent: {(bool)item.Sent}");
                    item.Close(1); // without saving
                }
                Check("Outlook draft opens", found);
            }
            catch (Exception e) { Check("Outlook", false, e.Message); }
            await File.WriteAllTextAsync(output, Log.ToString(), new UTF8Encoding(false));
            return;
        }
        try
        {
            for (int i = 0; Native.IdleMs() < 5000; i++) { if (i > 80) { Log.AppendLine("SKIPPED  Somebody is using the computer."); await File.WriteAllTextAsync(output, Log.ToString()); return; } await Task.Delay(500); }
            using var watch = new InputWatch();
            var hands = new Hands(watch);
            var clock = Stopwatch.StartNew();
            var (window, field) = await Addins.OpenAsync("Claude", app, IntPtr.Zero, hands, s => Log.AppendLine($"      {clock.ElapsedMilliseconds} ms  {s}"), CancellationToken.None);
            Check("Claude pane has a text box", field is not null, $"{clock.ElapsedMilliseconds} ms{(field is null ? "" : $", {field.Current.ControlType.ProgrammaticName} \"{field.Current.Name}\" {field.Current.ClassName}")}");
            if (field is null)
                foreach (System.Windows.Automation.AutomationElement e in System.Windows.Automation.AutomationElement.FromHandle(window).FindAll(System.Windows.Automation.TreeScope.Descendants, new System.Windows.Automation.OrCondition(new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.FrameworkIdProperty, "Chrome"), new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.NameProperty, "Claude"))))
                { var c = e.Current; Log.AppendLine($"        {c.ControlType.ProgrammaticName} \"{(c.Name.Length > 60 ? c.Name[..60] : c.Name)}\" {c.ClassName} focusable {c.IsKeyboardFocusable}"); }
            else
            {
                field.SetFocus();
                await Task.Delay(300);
                bool front = Native.ProcessId(Native.GetForegroundWindow()) == Native.ProcessId(window);
                if (front) { await Input.TypeAsync("test only", Native.GetForegroundWindow(), CancellationToken.None); await Task.Delay(300); }
                string text = field.TryGetCurrentPattern(System.Windows.Automation.TextPattern.Pattern, out var p) ? ((System.Windows.Automation.TextPattern)p).DocumentRange.GetText(200) : field.TryGetCurrentPattern(System.Windows.Automation.ValuePattern.Pattern, out var v) ? ((System.Windows.Automation.ValuePattern)v).Current.Value : "?";
                Check("Typing reaches it", front && text.Contains("test only"), text.Trim());
                if (front) for (int i = 0; i < 9; i++) Input.Press("backspace");
            }
            await File.WriteAllBytesAsync(Path.ChangeExtension(output, ".jpg"), Screen.Take(window).Jpeg);
        }
        catch (Exception e) { Check("Add-in", false, e.Message); }
        await File.WriteAllTextAsync(output, Log.ToString(), new UTF8Encoding(false));
    }

    static void RecipesOffline()
    {
        foreach (var (line, ask, want) in new[]
        {
            ("- Increase capacity by 40% in 3 steps.", "slides on expansion", "- Increase capacity by [figure] in 3 steps."), ("- Hire 200 nurses", "we hire 200 nurses", "- Hire 200 nurses"), ("Budget: ₹12,00,000 in 2027", "budget of 1200000", "Budget: ₹12,00,000 in [figure]"),
            ("Monday at 3 pm, room B12", "Monday 3 pm", "Monday at 3 pm, room B12"),
        }) Check("Invented figures: " + ask, Brain.OnlyGiven(line, ask) == want, Brain.OnlyGiven(line, ask));
        Plan Empty(string kind) => new(kind, "x", Plan.Nothing);
        var sheet = new SheetTable(3, 6, 1, 3, ["Branch", "2025", "2026"], [false, true, true], false);
        foreach (var (ask, t, want) in new (string, SheetTable, string?)[]
        {
            ("add a total row", sheet, "B7: =SUM(B4:B6)"), ("add totals and the growth in percent", sheet, "D4:D7: =IF(B4=0"), ("add a total column", sheet, "D4:D6: =SUM(B4:C4)"), ("show the difference between 2025 and 2026", sheet, "D4:D6: =C4-B4"),
            ("add each branch's share of 2026", sheet, "D4:D6: =IF(SUM(C$4:C$6)=0"), ("add growth column", sheet with { Last = 7, HasTotal = true }, "D4:D7: =IF(B4=0"), ("add a total only for Pune", sheet, null), ("make the header blue", sheet, null), ("add a chart of the totals", sheet, null), ("change Goa to 90", sheet, null),
        })
        {
            var got = Recipes.Change(t, ask);
            Check("Sheet: " + ask, want is null ? got is null : got?.Contains(want) == true, got?.ReplaceLineEndings("; ") ?? "for the model");
        }
        foreach (var (ask, want) in new (string, string[])[]
        {
            ("make an EMI schedule for 25 lakh at 8.5 percent for 10 years", ["amount | 2500000", "a year | 8.5%", "Months | 120"]), ("loan of Rs 12,50,000 at 9% over 36 months, table please", ["amount | 1250000", "| 9%", "Months | 36"]),
            ("60 lakh home loan at 8.75% for 20 years, make the EMI table", ["amount | 6000000", "| 8.75%", "Months | 240"]), ("create an EMI sheet, 5 years, 10.25 percent, 7.5 lakh", ["amount | 750000", "| 10.25%", "Months | 60"]), ("EMI table for a $300,000 mortgage at 6 percent for 30 years", ["amount | 300000", "| 6%", "Months | 360", "($)"]),
        })
        {
            var got = Recipes.Loan(Empty("loan"), ask);
            Check("Loan: " + ask, want.All(got.Contains), string.Join("; ", got.Split('\n').Skip(4).Take(3)));
        }
        foreach (var (ask, want) in new (string, string[])[]
        {
            ("Build a financial model with revenue 250 crore growing 12 percent and EBITDA margin 18 percent for 5 years", ["Revenue | 250 |", "growth | 12%", "margin | 18%", "(₹ crore)", "5 years"]), ("make a P&L, balance sheet and cash flow for a company with 80 crore sales", ["Revenue | 80 |", "(₹ crore)"]),
            ("financial model, revenue growth of 12.5 percent, sales are $40 million, 3 years, margin 22%", ["Revenue | 40 |", "growth | 12.5%", "margin | 22%", "($ million)", "3 years"]), ("financial model with 15% growth and 25% EBITDA for 7 years, turnover of 500 crores", ["Revenue | 500 |", "growth | 15%", "margin | 25%", "7 years"]),
            ("financial model for 4 years at 1200 lakh revenue, up 8% a year", ["Revenue | 1200 |", "growth | 8%", "(₹ lakh)", "4 years"]),
        })
        {
            var got = Recipes.FinancialModel(Empty("financial_model"), ask);
            Check("Model: " + ask, want.All(got.Contains), string.Join("; ", want.Where(w => !got.Contains(w)).Select(w => "missing " + w).Append(got.Split('\n')[^1])));
        }
        foreach (var (text, value, unit) in new[] { ("250 crore", 250.0, "crore"), ("Rs. 2,50,000", 250000, ""), ("$2 million", 2, "million"), ("25 lakhs", 25, "lakh"), ("1.5cr", 1.5, "crore"), ("40k", 40, "thousand") })
            Check("Amount: " + text, Recipes.Sum(text) is { } s && Math.Abs(s.Value - value) < 1e-9 && s.Unit == unit, Recipes.Sum(text)?.ToString() ?? "none");
        foreach (var (name, bytes, want) in new[] { ("Qwen3.5-4B-Q4_K_M", 2.7e9, ModelStore.Fit.Good), ("gpt-oss-20b-Q4_K_S", 11.6e9, ModelStore.Fit.Slow), ("Qwen3.5-2B-Q4_K_M", 1.3e9, ModelStore.Fit.Good), ("Qwen4-35B-A3B-Q8", 34e9, ModelStore.Fit.TooBig), ("Qwen3.5-9B-Q4_K_S", 5.4e9, ModelStore.Fit.Slow) })
            if (ModelStore.MemoryGb is > 28 and < 40) Check("Fits this laptop: " + name, ModelStore.Judge(name, (long)bytes).Fit == want, ModelStore.Judge(name, (long)bytes).Words);
    }
}
