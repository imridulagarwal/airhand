using System.IO;

namespace Airhand;

/// Tests for the memory, the numbers, pausing, and the rules that came from real failures. No AI, no screen, nothing of the person's own files.
static partial class SelfTest
{
    static async Task MemoryAsync()
    {
        var place = Path.Combine(Path.GetTempPath(), $"airhand-memory-{Guid.NewGuid():N}.json");
        try
        {
            foreach (var (say, want) in new (string, string?)[]
            {
                ("Remember that I like short mails", "I like short mails"), ("remember, when I say Outlook I mean my open inbox", "when I say Outlook I mean my open inbox"), ("When I say Outlook, use the open Inbox window", "When I say Outlook, use the open Inbox window"),
                ("save this to memory: budgets are in lakh", "budgets are in lakh"), ("From now on answer in one sentence", "From now on answer in one sentence"), ("always write dates as day month", "always write dates as day month"),
                ("open Outlook", null), ("make a budget for the offsite", null), ("find mails from Nadia", null), ("what does EBITDA mean", null),
            }) Check("Memory, is it a note: " + say, Memory.Told(say) == want, Memory.Told(say) ?? "no");
            Check("Memory: questions about it", Memory.Asks("what do you remember about me") && Memory.Asks("show my memory") && !Memory.Asks("show my calendar"));

            (string, string)[] windows = [("chrome", "Mail - Outlook - Google Chrome"), ("OUTLOOK", "Inbox - person@example.com - Outlook"), ("EXCEL", "Budget.xlsx - Excel")];
            var m = new Memory(place);
            var said = await m.LearnAsync("when I say Outlook I mean my open Inbox window", windows, null, CancellationToken.None);
            Check("Memory: a word means an open window", m.ProcessOf("outlook", false) == "OUTLOOK", said);
            await m.LearnAsync("budgets are always in lakh", windows, null, CancellationToken.None);
            await m.LearnAsync("I sign emails with Regards, M", windows, null, CancellationToken.None);
            Check("Memory: names", m.Names("Nadia, Priya and Rohit") == "Nadia, Priya, Rohit" && m.Expect().Contains("Nadia"), m.Expect());
            string again0;
            string For(string ask, string kind) => string.Join(" | ", m.For(ask, kind));
            Check("Memory: the fitting note for a budget", For("make a budget for the offsite", "budget") == "budgets are always in lakh", For("make a budget for the offsite", "budget"));
            Check("Memory: the fitting note for a mail", For("write to Priya about Monday", "email") == "I sign emails with Regards, M", For("write to Priya about Monday", "email"));
            Check("Memory: the fitting note for a word", For("find the invoice in Outlook", "screen").Contains("Inbox"), For("find the invoice in Outlook", "screen"));
            Check("Memory: nothing for the rest", For("what does EBITDA mean", "question") == "", For("what does EBITDA mean", "question"));
            await m.LearnAsync("our vendor trackers always have a GST number column", windows, null, CancellationToken.None);
            Check("Memory: small words don't make a note fit", For("create a budget for our team offsite", "budget") == "budgets are always in lakh" && For("make a tracker for our vendors", "table").Contains("GST"), For("create a budget for our team offsite", "budget"));
            await m.LearnAsync("always answer in one sentence", windows, null, CancellationToken.None);
            Check("Memory: a rule for everything", For("what does this mean", "question") == "always answer in one sentence", For("what does this mean", "question"));
            again0 = m.Forget("sentence");
            var no = await m.LearnAsync("my password is hunter2", windows, null, CancellationToken.None);
            Check("Memory: keeps no passwords", !File.ReadAllText(place).Contains("hunter2"), no);

            Check("Memory: names in requests", string.Join(",", Memory.PeopleIn("Find Nadia's mails and tell Rohit Sen about Excel")) == "Nadia,Rohit Sen", string.Join(",", Memory.PeopleIn("Find Nadia's mails and tell Rohit Sen about Excel")));
            static Turn T(string ask, bool spoken, string app, string? file) => new(DateTime.Now, ask, "Done.", "done", app, file, [], spoken);
            m.Used(T("write a mail to Anita about the budget", true, "OUTLOOK", null));
            bool once = m.Expect().Contains("Anita");
            m.Used(T("make a tracker for vendors", false, "EXCEL", "Vendors.xlsx"));
            m.Used(T("mail from Anita", true, "OUTLOOK", null));
            Check("Memory: a spoken name counts from the second time", !once && m.Expect().Contains("Anita"));
            Check("Memory: earlier requests only when they are meant", m.Before("add a column to that file").Contains("Vendors.xlsx") && m.Before("open Excel") == "", m.Before("do it again").ReplaceLineEndings(" "));
            m.Opened("notes", "ONENOTE");
            Check("Memory: learns which app a word opens", m.ProcessOf("notes", true) == "ONENOTE" && m.ProcessOf("notes", false) is null);
            m.Learns = false;
            m.Used(T("mail from Kiran", false, "OUTLOOK", null));
            Check("Memory: learning can be off", !m.Expect().Contains("Kiran") && m.History.All.All(p => !p.Ask.Contains("Kiran")));

            var again = new Memory(place);
            Check("Memory: still there after a restart", again.All.Count == m.All.Count && again.History.All.Count == 3, $"{again.All.Count} entries");
            var gone = again.Forget("lakh");
            Check("Memory: forgets", again.For("make a budget", "budget").Count == 0 && again.All.Count == m.All.Count - 1, gone);
            again.Clear();
            Check("Memory: forgets everything", new Memory(place).All.Count == 0);
            File.WriteAllText(place, "{ broken");
            Check("Memory: a damaged file doesn't stop the app", new Memory(place).All.Count == 0);
        }
        catch (Exception e) { Check("Memory", false, e.ToString()); }
        finally { foreach (var f in Directory.GetFiles(Path.GetTempPath(), Path.GetFileNameWithoutExtension(place) + "*")) File.Delete(f); }
    }

    static async Task RulesAsync()
    {
        foreach (var (ask, want) in new[]
        {
            ("Find Nadia's emails", "Nadia/"), ("search for emails from Nadia about the budget in Outlook", "Nadia/budget"), ("show me mails from the travel desk", "travel desk/"), ("find the mail about site visits", "/site visits"), ("find Nadia's latest mail please", "Nadia/"),
            ("write an email to Nadia", ""), ("search YouTube for guitar lessons", ""), ("reply to the mail from Nadia", ""), ("open the latest mail", ""),
        })
        {
            var got = Mail.Wanted(ask) is var (from, about) ? $"{from}/{about}" : "";
            Check("Mail search: " + ask, got == want, got);
        }
        foreach (var (ask, want) in new[] { ("Open Outlook and find Nadia's emails", "Outlook/find Nadia's emails"), ("open excel, then make a new sheet", "excel/make a new sheet"), ("in Outlook, search for the invoice", "Outlook/search for the invoice"), ("open the latest mail", ""), ("click save and close", "") })
        {
            var got = Brain.Split(ask) is var (app, rest) ? $"{app}/{rest}" : "";
            Check("App first: " + ask, got == want, got);
        }

        IntPtr A = 11, B = 12, C = 13, D = 14;
        (IntPtr, string, string)[] open = [(A, "chrome", "Outlook tips - Google Chrome"), (B, "OUTLOOK", "Re: Budget - Message (HTML)"), (C, "OUTLOOK", "Inbox - person@example.com - Outlook"), (D, "olk", "Mail - Outlook")];
        Check("Open window: classic Outlook's main window wins", Apps.Running("Outlook", open) == C && Apps.Running("chrome", open) == A && Apps.Running("excel", open) == IntPtr.Zero);
        Check("Open window: the new Outlook if it's the only one", Apps.Running("outlook", open[3..]) == D);
        var before = Apps.Remembered;
        Apps.Remembered = (t, learned) => t == "Outlook" && !learned ? "olk" : null;
        Check("Open window: what the person said wins", Apps.Running("Outlook", open) == D);
        Apps.Remembered = before;

        Check("Close: only if asked", Controls.Closes("Close") && Controls.Closes("Close Tab") && !Controls.Closes("Closed deals") && Controls.AsksToClose("close this window") && !Controls.AsksToClose("open Outlook and find Nadia's mail"));
        var map = Practice();
        var list = new ControlMap(map.Window, [new("c9001", "button", "Close", new(1900, 0, 20, 20), false, null!), .. map.Items], map.Rest);
        Check("Close: not in the list for the model", !Controls.Brief(list, Blank, "find the invoice", Brain.Short).Text.Contains("\"Close\"") && Controls.Brief(list, Blank, "close this", Brain.Short).Text.Contains("\"Close\""));

        foreach (var (say, pause, go) in new[] { ("Pause.", true, false), ("hold on", true, false), ("Continue", false, true), ("carry on please", false, true), ("pause the video", false, false), ("continue the document with a summary", false, false) })
            Check("Pause words: " + say, LocalCommands.IsPause(say) == pause && LocalCommands.IsContinue(say) == go);

        using var watch = new InputWatch { IsDown = _ => false };
        var hands = new Hands(watch);
        Check("Own window left open: a task waits only a moment", hands.InUse(true, Environment.TickCount64 - 1000) && !hands.InUse(true, Environment.TickCount64 - 7000) && !hands.InUse(false, Environment.TickCount64));
        hands.Hold(true);
        var held = hands.HeldAsync(CancellationToken.None);
        await Task.Delay(400);
        bool waits = !held.IsCompleted && hands.Busy;
        hands.Hold(false);
        await Task.WhenAny(held, Task.Delay(1000));
        Check("Pause button: waits, then goes on", waits && held.IsCompleted);
        using var stop = new CancellationTokenSource();
        hands.Hold(true);
        held = hands.HeldAsync(stop.Token);
        stop.Cancel();
        await Task.WhenAny(held, Task.Delay(1000));
        Check("Pause button: a paused task can be stopped", held.IsCanceled);

        foreach (var (name, keys, want) in new (string, int[], int)[] { ("a short press", [0xA3, -0xA3], 1), ("a shortcut", [0xA3, 0x43, -0x43, -0xA3], 0), ("talking", [0xA3, 0, -0xA3], 0) })
        {
            var down = new HashSet<int>();
            using var w = new InputWatch { Talk = [0xA3], IsDown = down.Contains };
            int taps = 0;
            w.Tapped += () => Interlocked.Increment(ref taps);
            foreach (var k in keys) { if (k == 0) { await Task.Delay(420); continue; } w.Handle(Math.Abs(k), k < 0, false); if (k < 0) down.Remove(-k); else down.Add(k); await Task.Delay(15); }
            await Task.Delay(80);
            Check("Talk key shows the bar after " + name + (want == 1 ? "" : ": no"), taps == want, taps.ToString());
        }

        // A failure is a failure, and it stays one when nobody picks another model.
        Jobs jobs = null!;
        jobs = new Jobs { Run = j => { j.State = JobState.Choice; j.Failure = "The button wasn't there."; return Task.FromResult(""); } };
        Job? ended = null;
        jobs.Ended += j => ended = j;
        var one = jobs.Add("find it", false, IntPtr.Zero);
        jobs.Ready(one);
        await Task.Delay(30);
        bool asks = one.State == JobState.Choice && ended is null;
        jobs.GiveUp(one);
        Check("Failure: asks who tries next, else it stays failed", asks && ended?.State == JobState.Failed && one.Note.Contains("button"));
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint what);

    /// The bar goes by itself and comes back, and the settings lie in front of it. With real windows.
    static async Task WindowsAsync(IntPtr behind)
    {
        static bool Above(IntPtr a, IntPtr b) { for (var x = GetWindow(b, 3); x != IntPtr.Zero; x = GetWindow(x, 3)) if (x == a) return true; return false; }
        static IntPtr Of(System.Windows.Window w) => new System.Windows.Interop.WindowInteropHelper(w).Handle;
        Settings.Forget = true;
        var bar = new Bar();
        bar.Open(false);
        bar.Finished("Done.", true);
        bool shown = bar.IsVisible;
        await Task.Delay(5500);
        Check("Bar: leaves by itself", shown && !bar.IsVisible);
        bar.Peek("Here.");
        bool back = bar.IsVisible;
        bar.Working("Working…");
        await Task.Delay(7500);
        Check("Bar: a short press brings it back, and it leaves while a task runs", back && !bar.IsVisible);
        bar.Open(false);
        bar.Listening("Listening…");
        await Task.Delay(5000);
        Check("Bar: stays while somebody talks", bar.IsVisible);
        bar.Finished("Ready.", true);
        bar.AutoHide = false;
        bar.Finished("Ready.", true);
        using var watch = new InputWatch();
        var set = new SettingsWindow { Settings = new(), Watch = watch, SetKeys = (_, _) => null, Changed = () => { }, OpenModels = () => { }, OpenMemory = () => { }, OpenActivity = () => { }, ChatGptModels = () => Task.FromResult(new List<Codex.Model>()), SignIn = () => Task.CompletedTask };
        set.Open();
        await Task.Delay(500);
        var page = System.Windows.Application.Current.Windows.OfType<System.Windows.Window>().First(w => w.Title.EndsWith("Settings"));
        bar.Working("Working…");
        await Task.Delay(300);
        Check("Settings: in front of the bar", Above(Of(page), Of(bar)));
        page.Close();
        bar.Close();
    }

    internal static List<Entry> Samples()
    {
        var t = DateTime.Now;
        Part M(string who, string what, double s, int read, double rs, int wrote, double ws) => new("model", who, what, 0, s, "", false, read, rs, wrote, ws);
        Part T(string name, string where, double s, bool failed = false, string note = "") => new("tool", name, where, 0, s, note, failed);
        const string four = "Qwen3.5-4B";
        return
        [
            new(t.AddMinutes(-4), "Open Outlook and find Nadia's mails about the site visit", "Nadia's mails", "screen", "local", "Done", "Outlook now shows the mails from Nadia about site visit.", true, "OUTLOOK", 3.1, [new("speech", "Whisper", "", 0, 1.1), T("open", "OUTLOOK", 0.3), T("search mail", "OUTLOOK", 0.9)], ["By Outlook the user means the open Inbox."]),
            new(t.AddMinutes(-22), "Build a financial model with revenue 250 crore growing 12 percent and EBITDA margin 18 percent for 5 years", "Financial model", "financial_model", "local", "Done", "The model is ready. The balance sheet balances.", true, "EXCEL", 21.4, [new("speech", "Whisper", "", 0, 1.8), M(four, "understand", 4.2, 310, 2.4, 40, 1.8), new("wait", "Your choice", "", 0, 6), T("build", "EXCEL", 9.2)], []),
            new(t.AddMinutes(-50), "Click the export button", "Export", "screen", "local", "Failed", "That didn't work: there is no button with that name.", false, "chrome", 9.6, [T("look", "chrome", 1.4), M(four, "decide", 6.1, 620, 4.9, 22, 1.2), T("click", "chrome", 0.2, true, "not found")], []),
            new(t.AddDays(-1).AddMinutes(-9), "Make 5 slides about our store expansion", "Store expansion", "slides", "chatgpt", "Done", "The slides are ready.", false, "POWERPNT", 17.5, [M("gpt-6-luna", "answer", 11.8, 2900, 0, 640, 0), T("build", "POWERPNT", 7.4)], ["Slides are in the company blue."]),
            new(t.AddDays(-1).AddMinutes(-90), "Write an email to Priya that the board meeting moves to Monday", "Email to Priya", "email", "local", "Done", "The draft is open in Outlook.", true, "OUTLOOK", 14.9, [new("speech", "Whisper", "", 0, 1.3), M(four, "understand", 3.9, 300, 2.2, 38, 1.7), M(four, "write", 7.8, 220, 1.7, 130, 6.0), T("draft", "OUTLOOK", 1.2)], ["I sign emails with Regards."]),
            new(t.AddDays(-3), "Summarise this page", "Summary", "question", "local", "Cancelled", "Stopped", false, "chrome", 5, [T("look", "chrome", 1.1), M(four, "write", 3.6, 500, 3.6, 0, 0)], []),
        ];
    }

    static void ActivityOffline()
    {
        var (place, on) = (Activity.Place, Activity.On);
        try
        {
            Activity.Place = Path.Combine(Path.GetTempPath(), $"airhand-activity-{Guid.NewGuid():N}.jsonl");
            Activity.On = false;
            Activity.Add(Samples()[0]);
            bool off = !File.Exists(Activity.Place);
            Activity.On = true;
            foreach (var e in Samples().AsEnumerable().Reverse()) Activity.Add(e);
            File.AppendAllText(Activity.Place, "{ half a line\n");
            var all = Activity.Load();
            Check("Activity: kept, newest first, only when it's on", off && all.Count == 6 && all[0].Request.Contains("Nadia") && all[0].Parts.Count == 3, $"{all.Count} entries");
            var f = Figures.Of(all);
            Check("Activity: counts", f is { Tasks: 6, Done: 4, Failed: 1 }, $"{f.Tasks}, {f.Done}, {f.Failed}");
            var four = f.Models.First(m => m.Name.StartsWith("Qwen"));
            Check("Activity: model numbers", four is { Tasks: 4, Done: 2, Answers: 5 } && Math.Abs(four.ReadSpeed - 1950 / 14.8) < 0.1 && Math.Abs(four.WriteSpeed - 230 / 10.7) < 0.1, four.ToString());
            Check("Activity: tools", f.Tools.First(t => t.Name == "click").Failed == 1 && f.Tools[0].Name == "build", string.Join(", ", f.Tools.Select(t => t.Name)));
            Check("Activity: quiet days are shown", f.Days.Count == 4 && f.Days[1].Done == 0, string.Join(", ", f.Days.Select(d => $"{d.Done}/{d.Failed}/{d.Stopped}")));
            Check("Activity: usual time without waiting", Math.Abs(f.Median - 15.4) < 0.01, f.Median.ToString());
            Check("Activity: no numbers without requests", Figures.Of([]) is { Tasks: 0, Median: 0 });
            Activity.Clear();
            Check("Activity: can be deleted", Activity.Load().Count == 0);
        }
        catch (Exception e) { Check("Activity", false, e.ToString()); }
        finally { File.Delete(Activity.Place); (Activity.Place, Activity.On) = (place, on); }

        Track.Now = new Track();
        using (Track.Start("tool", "outer", "x")) { using (Track.Start("wait", "you")) Thread.Sleep(300); Thread.Sleep(60); }
        var parts = Track.Now!.Parts;
        Check("Activity: waiting isn't the tool's time", parts.First(p => p.Kind == "tool").Seconds < 0.2 && parts.First(p => p.Kind == "wait").Seconds >= 0.28, string.Join(", ", parts.Select(p => $"{p.Kind} {p.Seconds}")));
        Track.Now = null;
    }
}
