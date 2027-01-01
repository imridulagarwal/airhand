using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;

namespace Airhand;

/// Tests for the history, habits, routines, reminders, dictation, private apps, and tasks from other programs. No AI, no screen.
static partial class SelfTest
{
    static async Task MoreAsync()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"airhand-more-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        try
        {
            HistoryOffline(folder);
            PlansOffline(folder);
            WordsOffline();
            await CoachOfflineAsync();
            await RemoteOfflineAsync();
        }
        catch (Exception e) { Check("More", false, e.ToString()); }
        finally { Directory.Delete(folder, true); }
    }

    static void HistoryOffline(string folder)
    {
        // The requests that it once couldn't remember.
        const string told = "Can you go through what task I told you at the start and what did you do?", why = "Why did you click bandstand? What was the point?";
        foreach (var q in new[] { told, why, "what did I ask you before", "what was my last request", "what did you just do", "did you send the mail?", "when did I ask you about the budget", "what have you done today", "what do I usually do", "list my last 5 requests", "do you remember what I asked yesterday", "What did I tell you to do this morning?" })
            Check("History, a question about it: " + q, History.Asks(q));
        foreach (var q in new[] { "what is on the screen", "open Outlook", "what did I write in this document", "why is the total red", "show me my calendar", "make a list of vendors", "find the mail that Priya sent yesterday", "what does EBITDA mean", "go to the last page", "when is the next meeting" })
            Check("History, not a question about it: " + q, !History.Asks(q));

        var m = new Memory(Path.Combine(folder, "a.json"));
        var now = DateTime.Now;
        void Add(double minutesAgo, string ask, string answer, string end, string app, string[] steps, string kind = "screen") => m.Used(new(now.AddMinutes(-minutesAgo), ask, answer, end, app, null, [.. steps], true, kind));
        Add(60 * 24 * 2, "Make a budget for the offsite", "The budget is ready.", "done", "EXCEL", ["Built Budget.xlsx."], "budget");
        Add(9, "Open YouTube in a browser and play the Lantern Parade video", "Clicked “Bandstand”. Typed “Lantern Parade”.", "done", "chrome", ["Opened YouTube.", "Clicked “Bandstand”.", "Typed “Lantern Parade”."]);
        Add(5, "scroll down", "Scrolled down.", "done", "chrome", ["Scrolled down."], "command");
        var said = m.History.Tell(told);
        Check("History: the first task and what was done, without a model", said is not null && said.Contains("Lantern Parade video") && said.Contains("Bandstand") && !said.Contains("budget"), said ?? "needs a model");
        var some = m.History.Pick(why);
        Check("History: doesn't admit a click that isn't there", m.History.Tell("Why did you click moonbase?") is { } none && none.Contains("no step"), m.History.Tell("Why did you click moonbase?") ?? "needs a model");
        Check("History: finds the request with that click", some.Count == 1 && some[0].Ask.Contains("Lantern") && m.History.Tell(why) is { } reason && reason.Contains("mistake") && reason.Contains("step 2") && m.History.Tell("why did you type lantern parade") is { } asked && asked.Contains("because you asked") && History.Lines(some).Contains("Bandstand"), string.Join(" | ", some.Select(t => t.Ask)));
        Check("History: an old request by its thing", m.History.Tell("when did I ask you about the budget", true) is { } b && b.Contains("offsite"), m.History.Tell("when did I ask you about the budget", true) ?? "");
        Check("History: a list for today", now.Hour == 0 || m.History.Tell("what have you done today") is { } l && l.Contains("Lantern") && l.Contains("scroll down") && !l.Contains("offsite"), m.History.Tell("what have you done today") ?? "");
        Check("History: the last one", m.History.Tell("what was my last request") is { } last && last.Contains("scroll down") && !last.Contains("Lantern"));
        Check("History: do it again", m.History.Again("do it again")?.Ask == "scroll down" && m.History.Again("open it again") is not null && m.History.Again("open Outlook again in Edge") is null && m.History.Again("again")?.Ask == "scroll down");
        Check("History: goes on from before", m.History.Follows("no, the other one") && m.History.Follows("play the second one instead") && !m.History.Follows("open Outlook"));
        Check("History: a talk goes on for a question", m.Before("how long is it").Contains("Lantern") && m.Before("open Excel") == "");
        Check("History: ChatGPT gets only what it did", m.History.BeforeWith("chatgpt", "do that again") == "");
        m.Used(new(now, "my password is hunter2", "ok", "done", "", null, []));
        m.Used(new(now, "pay with 4111 1111 1111 1111 please", "I typed 4111 1111 1111 1111", "done", "", null, ["Typed “4111111111111111”."]));
        Check("History: no passwords and card numbers in the file", !File.ReadAllText(Path.Combine(folder, "a-history.jsonl")) .Contains("hunter2") && !File.ReadAllText(Path.Combine(folder, "a-history.jsonl")).Contains("4111"));
        Check("History: still there after a restart", new Memory(Path.Combine(folder, "a.json")).History.All.Count == 4);

        var old = Path.Combine(folder, "old-history.jsonl");
        File.WriteAllLines(old, [System.Text.Json.JsonSerializer.Serialize(new Turn(now.AddDays(-31), "too old", "", "done", "", null, [])), "{ broken", System.Text.Json.JsonSerializer.Serialize(new Turn(now.AddDays(-29), "still here", "", "done", "", null, []))]);
        var kept = new History(old);
        Check("History: 30 days, and a damaged line doesn't matter", kept.All.Count == 1 && kept.All[0].Ask == "still here" && !File.ReadAllText(old).Contains("too old"));

        // Version 1.0 kept the last requests in the memory itself.
        File.WriteAllText(Path.Combine(folder, "b.json"), $$"""{ "Memos": [], "Past": [ { "When": "{{now.AddHours(-1):s}}", "Request": "open the tracker", "App": "EXCEL", "File": "Vendors.xlsx", "End": "done" } ], "Heard": {} }""");
        Check("History: takes over what 1.0 knew", new Memory(Path.Combine(folder, "b.json")).History.All is [{ Ask: "open the tracker", File: "Vendors.xlsx" }] && new Memory(Path.Combine(folder, "b.json")).History.All.Count == 1);

        var h = new Memory(Path.Combine(folder, "c.json"));
        for (int i = 0; i < 3; i++)
        {
            h.Used(new(now.AddDays(-3 + i), "Open Outlook.", "Done.", "done", "OUTLOOK", null, [], false, "screen"));
            h.Used(new(now.AddDays(-3 + i).AddMinutes(2), "please open my tracker", "Done.", "done", "EXCEL", null, [], false, "screen"));
            h.Used(new(now.AddDays(-3 + i).AddMinutes(5), "play some long song that nobody asks for twice number " + i, "Done.", "failed", "chrome", null, [], false, "screen"));
        }
        for (int i = 0; i < 4; i++) h.Used(new(now.AddMinutes(i), "sort the table", "Done.", "done", "EXCEL", null, [], false, "screen"));
        var often = h.Often.Select(Habits.Say).ToList();
        Check("Habits: what is done often, and the pair", often.Contains("Open Outlook") && often.Contains("Open my tracker") && often.Contains("Work in Outlook") && often.Contains("Open Outlook, then open my tracker"), string.Join(" | ", often));
        Check("Habits: many times in one hour isn't one, and failures don't count", !often.Any(x => x.Contains("Sort") || x.Contains("long song")));
        h.Remove(h.Often.First(x => x.What == "Open Outlook" && x.Kind == "do"));
        Check("Habits: can be deleted and stay deleted", new Memory(Path.Combine(folder, "c.json")).Often.All(x => x.Kind != "do" || !x.What.Equals("open outlook", StringComparison.OrdinalIgnoreCase)));
    }

    static void PlansOffline(string folder)
    {
        static string Show(Routine? r) => r is null ? "no" : $"{r.Name}: {string.Join(" / ", r.Steps)}";
        List<string> Last(int n) => new List<string> { "open Excel", "open my tracker" }.TakeLast(n).ToList();
        foreach (var (say, want) in new[]
        {
            ("When I say start my day, open Outlook, Teams and my tracker.", "start my day: open Outlook / open Teams / open my tracker"),
            ("when I say good night close Outlook and mute the sound", "good night: close Outlook / mute the sound"),
            ("Make a routine called weekly review: open my tracker, then make a summary", "weekly review: open my tracker / make a summary"),
            ("save that as tracker time", "tracker time: open my tracker"), ("save the last two requests as morning", "morning: open Excel / open my tracker"),
            ("When I say Outlook I mean my open inbox", "no"), ("open Outlook and Teams", "no"), ("save this file as budget", "no"), ("save this to memory: budgets are in lakh", "no"),
        }) Check("Routine: " + say, Show(Routine.Read(say, Last)) == want, Show(Routine.Read(say, Last)));
        Check("Routine: what runs it", new Routine { Name = "Start my day" } is var r && r.Means("start my day.") && r.Means("Run start my day please") && !r.Means("start my day with a mail to Priya") && !r.Means("what is my day"));
        foreach (var (say, want) in new[] { ("write a mail to Priya and Rohit", "write a mail to Priya and Rohit"), ("open Excel, sort the table and save it", "open Excel/sort the table/save it"), ("search YouTube for salt and pepper", "search YouTube for salt and pepper"), ("Open YouTube and play the Lantern Parade video", "Open YouTube and play the Lantern Parade video") })
            Check("Parts: " + say, string.Join("/", Routine.Parts(say)) == want, string.Join("/", Routine.Parts(say)));

        var now = new DateTime(2027, 1, 6, 13, 30, 0); // a Wednesday
        static string Said(Timed? t) => t is null ? "no" : $"{(t.Task ? "do" : "say")} {t.Next:ddd d HH:mm} {t.Every}: {t.Text}";
        foreach (var (say, want) in new[]
        {
            ("Remind me at 4 to call Priya", "say Wed 6 16:00 : call Priya"), ("remind me to call Priya at 4 pm tomorrow", "say Thu 7 16:00 : call Priya"), ("Remind me in 20 minutes to check the oven", "say Wed 6 13:50 : check the oven"),
            ("remind me in half an hour about the call", "say Wed 6 14:00 : the call"), ("every Monday at 9 open my tracker", "do Mon 11 09:00 days:1: open my tracker"), ("Open Teams every weekday at 8:45", "do Thu 7 08:45 days:1,2,3,4,5: Open Teams"),
            ("remind me every day at 6 pm to fill the timesheet", "say Wed 6 18:00 days:0,1,2,3,4,5,6: fill the timesheet"), ("remind me every 30 minutes to stand up", "say Wed 6 14:00 minutes:30: stand up"), ("remind me on Friday to send the report", "say Fri 8 09:00 : send the report"),
            ("remind me at 9 to lock the door", "say Wed 6 21:00 : lock the door"), ("at 5 open Outlook", "do Wed 6 17:00 : open Outlook"), ("remind me on 15 Feb at 10 am to renew the lease", "say Mon 15 10:00 : renew the lease"), ("remind me at half past two to leave", "say Wed 6 14:30 : leave"),
            ("remind me to buy milk", "no"), ("write to Priya that the meeting is at 5", "no"), ("make a budget for 12 months", "no"), ("open Outlook", "no"), ("move the meeting to Monday at 9", "no"), ("what happens at 5", "no"),
        }) Check("Timed: " + say, Said(Timed.Read(say, now)) == want, Said(Timed.Read(say, now)));
        Check("Timed: asking and deleting", Timed.Asks("show my reminders") && Timed.Asks("what reminders do I have") && !Timed.Asks("remind me at 4 to call") && Timed.ToDrop("delete the reminder about Priya") == "Priya" && Timed.ToDrop("cancel all reminders") == "all" && Timed.ToDrop("delete the file") is null);

        var plans = new Plans(Path.Combine(folder, "plans.json"));
        plans.Put(new Routine { Name = "Start my day", Steps = ["open Outlook"] });
        plans.Put(new Timed { Text = "call Priya", Next = now.AddMinutes(1) });
        plans.Put(new Timed { Text = "open my tracker", Task = true, Next = now.AddMinutes(2), Every = "days:3" });
        bool early = plans.Due(now).Count == 0;
        var due = plans.Due(now.AddMinutes(1));
        var late = plans.Due(now.AddDays(21));
        Check("Timed: each comes once, and a repeated one gets its next day", early && due is [{ What.Text: "call Priya" }] && late is [{ What.Task: true }] && late[0].Late.TotalDays > 20 && plans.Timed is [{ } left] && left.Next == now.AddDays(21).AddMinutes(2), $"{due.Count}, {late.Count}, {string.Join(";", plans.Timed.Select(t => t.Next))}");
        Check("Plans: still there after a restart", new Plans(Path.Combine(folder, "plans.json")) is { Routines: [{ Name: "Start my day" }], Timed.Count: 1 } p2 && p2.Find("start my day") is not null);
    }

    static void WordsOffline()
    {
        foreach (var (say, want) in new[]
        {
            ("Um, I think we should, uh, meet on Monday.", "I think we should, meet on Monday."), ("so the the plan is good", "So the plan is good"), ("Hello Priya comma new line thank you for the file full stop", "Hello Priya,\nThank you for the file."),
            ("He said that that was fine.", "He said that that was fine."), ("First point. new paragraph second point.", "First point.\n\nSecond point."), ("The number is 12,500.", "The number is 12,500."), ("An umbrella and a hummingbird", "An umbrella and a hummingbird"),
        }) Check("Dictation: " + say, Dictation.Clean(say) == want, Dictation.Clean(say).ReplaceLineEndings("⏎"));
        Check("Dictation: no Enter in a chat", Dictation.For("ms-teams", "a\nb") == "a b " && Dictation.For("WINWORD", "a\nb") == "a\nb ");

        foreach (var s in new[] { "make this shorter", "Make it more formal.", "fix the grammar", "translate this into Hindi", "rewrite this in a friendly tone", "please make that sound more polite", "turn this into bullet points", "shorter", "summarise the selected text" }) Check("Rewrite: " + s, Rewrite.Wants(s));
        foreach (var s in new[] { "make this column wider", "make a budget", "summarise this page", "open Word", "translate", "make it", "fix the error", "make the font bigger" }) Check("Rewrite, not: " + s, !Rewrite.Wants(s));
        foreach (var (a, b, lost) in new[] { ("Hello Priya, we cant meet on Monday?", "Hello Priya, is it possible to meet on Monday?", true), ("We can't come.", "We are unable to attend.", false), ("I don't agree.", "मैं सहमत नहीं हूँ।", false), ("See you soon.", "Looking forward to it.", false), ("Do not pay this.", "Please pay this.", true) }) Check("Rewrite: lost “not”: " + b, Rewrite.LostNot(a, b) == lost);
        Check("Private: nobody else may try", Private.Refused("“Bank” is on your list of private apps, so I don't look at it or touch it.") && !Private.Refused("I couldn't find that in this window."));
        Check("Rewrite: numbers that changed", Rewrite.Changed("We paid 1,200 in 2026.", "In 2026 we paid 1200.").Count == 0 && Rewrite.Changed("We paid 1,200.", "We paid 1,300.").Count == 2);

        foreach (var (s, want) in new[] { ("okay", 1), ("Yes, go ahead.", 1), ("go on", 1), ("Okay, do it please", 1), ("sure", 1), ("no", -1), ("don't", -1), ("No, stop.", -1), ("open Outlook", 0), ("okay open Outlook", 0), ("yes but use Edge", 0), ("no, the other one", 0), ("", 0) }) Check($"Okay by voice: “{s}”", Bar.Meaning(s) == want, Bar.Meaning(s).ToString());

        var was = Private.List.ToArray();
        Private.List = ["HDFC", "Signal"];
        Check("Private apps", Private.Which("chrome", "HDFC Bank - Login - Google Chrome") == "HDFC" && Private.Which("Signal", "Signal") == "Signal" && Private.Which("KeePassXC", "Passwords") is not null && Private.Which("chrome", "Signals and systems - Google Chrome") is null && Private.Which("EXCEL", "Budget.xlsx") is null);
        Private.List = was;

        foreach (var (say, want) in new (string, string?)[] { ("Hey Airhand, open Outlook.", "open Outlook."), ("Hey, air hand. Remind me at four", "Remind me at four"), ("and then we left. Hey Airhand what's the time", "what's the time"), ("Hey Airhand.", ""), ("On Monday we go to the airport", null), ("Hey Andrew, can you send it", null) })
            Check("Wake word, words after it: " + say, Wake.After(say) == want, Wake.After(say) ?? "not the phrase");

        Check("Updates: which is newer", Updates.IsNewer("v1.10.0", "1.9.2") && !Updates.IsNewer("v1.0.0", "1.0.0") && !Updates.IsNewer("v0.9", "1.0.0") && !Updates.IsNewer("latest", "1.0.0") && Updates.Read("""{"tag_name":"v1.2.0","draft":false}""") == "1.2.0" && Updates.Read("<html>") is null);

        foreach (var (s, want) in new (string, string?)[] { ("Show me how to sort this table", "sort this table"), ("teach me how to add a filter", "add a filter"), ("walk me through making a chart", "making a chart"), ("show me the mails", null) }) Check("Show-me: " + s, Coach.Wanted(s) == want, Coach.Wanted(s) ?? "no");

        foreach (var (s, site, what, play) in new (string, string?, string, bool)[] { ("Open YouTube in a browser and play the Lantern Parade video", "YouTube", "Lantern Parade", true), ("Open YouTube in a browser and play the Lantern Parade video which is new on there. I have only seen that video half so. Later.", "YouTube", "Lantern Parade", true), ("search YouTube for guitar lessons", "YouTube", "guitar lessons", false), ("play Mr. Bean on YouTube", "YouTube", "Mr. Bean", true), ("search for office chairs on Amazon", "Amazon", "office chairs", false), ("open YouTube", null, "", false), ("find the invoice", null, "", false) })
        {
            var w = Web.Find(s);
            Check("Web: " + s, site is null ? w is null : w is not null && w.Site == site && w.What.Equals(what, StringComparison.OrdinalIgnoreCase) && w.Play == play, w?.ToString() ?? "no");
        }

        List<Step> both = [new() { Action = "click", Ref = "c12" }, new() { Action = "type", Text = "lantern" }];
        foreach (var (ask, control, fits) in new (string, string, bool?)[] { ("click Count up", "New Tab", false), ("Click Count up", "Count up", true), ("click on the save button", "Save (Ctrl+S)", true), ("click New Email", "New mail", null), ("press the export button", "Export as PDF", true), ("click Export", "Share", false), ("click sign in", "Sign-in", true), ("click the first result", "Anything", null), ("click the latest mail", "Nadia, Site visit", null), ("open Excel", "New Tab", null), ("click it", "New Tab", null), ("click Setings", "Settings", true), ("right-click the budget file", "Budget.xlsx", true), ("click Notes in the practice window", "Notes", true) })
            Check($"Named: {ask} / {control}", (Brain.Named(ask) is { } n ? Brain.Fits(n, control) : (bool?)null) == fits, Brain.Named(ask) ?? "no name");
        Check("No typing after a click on a tab", Brain.Sensible(both, "c12 tab \"Bandstand\"", "play the video").Count == 1 && Brain.Sensible(both, "c12 field \"Search\"", "play the video").Count == 2);
        foreach (var keys in new[] { "alt+f4", "ALT + F4", "menu+f4" }) Check("Closing keys by any name: " + keys, Safety.Plain(keys) == "alt+f4", Safety.Plain(keys));
    }

    static async Task CoachOfflineAsync()
    {
        // The talk key and the dictation key next to each other.
        var down = new HashSet<int>();
        using var w = new InputWatch { Talk = [0xA4], Dictate = [0xA5], IsDown = down.Contains };
        var heard = new List<string>();
        w.TalkStart += () => { lock (heard) heard.Add(w.Dictating ? "write" : "talk"); };
        w.TalkEnd += whole => { lock (heard) heard.Add(whole ? "end" : "off"); };
        foreach (var k in new[] { 0xA4, 0xA5 })
        {
            w.Handle(k, false, false); down.Add(k);
            await Task.Delay(450);
            w.Handle(k, true, false); down.Remove(k);
            await Task.Delay(60);
        }
        string all;
        lock (heard) all = string.Join(",", heard);
        Check("Keys: one asks, the other one dictates", all == "talk,end,write,end", all);
    }

    static async Task RemoteOfflineAsync()
    {
        string name = "";
        var got = new List<Errand>();
        Task<string> Pass(Errand e, CancellationToken _) { got.Add(e); return Task.FromResult(e.Do == "fail" ? "Error: no" : "Done. ok"); }
        async Task<JsonObject?> Ask(string s) => await Remote.AnswerAsync((JsonObject)JsonNode.Parse(s)!, () => name, n => name = n, Pass, CancellationToken.None);
        var hello = await Ask("""{"jsonrpc":"2.0","id":0,"method":"initialize","params":{"protocolVersion":"2025-06-18","clientInfo":{"name":"claude-code","version":"1"}}}""");
        var tools = await Ask("""{"jsonrpc":"2.0","id":"a","method":"tools/list"}""");
        var good = await Ask("""{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"airhand_do","arguments":{"request":"open Outlook"}}}""");
        var bad = await Ask("""{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"airhand_do","arguments":{"request":"fail"}}}""");
        var odd = await Ask("""{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"delete_all","arguments":{}}}""");
        Check("Other tools: the protocol", hello?["result"]?["serverInfo"]?["name"]?.ToString() == "airhand" && name == "claude-code" && tools?["id"]?.ToString() == "a" && tools["result"]?["tools"]?.AsArray().Count == 3 && good?["result"]?["isError"]?.GetValue<bool>() == false && got[0] is { From: "claude-code", Do: "open Outlook" } && bad?["result"]?["isError"]?.GetValue<bool>() == true && odd?["error"] is not null);
        Check("Other tools: a message without a number gets no answer", await Ask("""{"jsonrpc":"2.0","method":"notifications/initialized"}""") is null);

        // The whole way: another process, the pipe, and back. Only with a place of its own, so it never reaches the person's app.
        if (Product.Apart is null) return;
        using var remote = new Remote(async (e, stop) => { if (e.Do == "wait") { await Task.Delay(-1, stop); } return $"{e.From} wants {e.Do ?? "the state"}"; }) { On = true };
        using var other = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--mcp") { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, StandardOutputEncoding = new System.Text.UTF8Encoding(false), StandardInputEncoding = new System.Text.UTF8Encoding(false) })!;
        async Task<string> Line(string s) { await other.StandardInput.WriteLineAsync(s); await other.StandardInput.FlushAsync(); var read = other.StandardOutput.ReadLineAsync(); return await Task.WhenAny(read, Task.Delay(8000)) == read ? await read ?? "" : "no answer"; }
        await Line("""{"jsonrpc":"2.0","id":0,"method":"initialize","params":{"clientInfo":{"name":"codex"}}}""");
        var back = await Line("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"airhand_do","arguments":{"request":"open “Äpfel” 🍎"}}}""");
        Check("Other tools: through another process and back", (JsonNode.Parse(back.StartsWith('{') ? back : "{}")?["result"]?["content"]?[0]?["text"]?.ToString() ?? "") == "codex wants open “Äpfel” 🍎", back);
        remote.On = false;
        await Task.Delay(100);
        var off = await Line("""{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"airhand_status","arguments":{}}}""");
        Check("Other tools: nothing gets through when it is off", (JsonNode.Parse(off.StartsWith('{') ? off : "{}")?["result"]?["content"]?[0]?["text"]?.ToString() ?? "").Contains("can't be reached"), off);
        other.StandardInput.Close();
        Check("Other tools: the helper ends with its program", other.WaitForExit(4000));
        if (!other.HasExited) other.Kill();
    }
}
