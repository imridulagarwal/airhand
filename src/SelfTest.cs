using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Threading;
using Point = System.Drawing.Point;

namespace Airhand;

/// Tries the real mouse, keyboard, capture and drawing on a practice window. Uses no AI unless asked to.
static partial class SelfTest
{
    static readonly StringBuilder Log = new();
    static int failed;

    static void Check(string name, bool ok, string more = "")
    {
        if (!ok) failed++;
        Log.AppendLine($"{(ok ? "PASS" : "FAIL")}  {name}{(more.Length > 0 ? "  [" + more + "]" : "")}");
    }

    static string[] State(IntPtr h) => Native.Title(h).Split('|', 6);

    static async Task<IntPtr> FrontAsync(Func<IntPtr> find)
    {
        for (int i = 0; i < 80; i++)
        {
            var h = find();
            if (h != IntPtr.Zero)
            {
                // Windows lets a program bring a window forward only right after input. A lone Alt counts.
                if (Native.GetForegroundWindow() != h) { Input.Press("alt"); Input.Press("alt"); Native.SetForegroundWindow(h); await Task.Delay(150); }
                if (Native.GetForegroundWindow() == h) { await Task.Delay(300); return h; }
            }
            await Task.Delay(100);
        }
        throw new StepFailed("The practice window didn't come to the front.");
    }

    public static async Task<int> RunAsync(Dispatcher ui, string output, string? task)
    {
        Process? fixture = null;
        var overlay = new Overlay();
        using var watch = new InputWatch();
        int asked = 0;
        using var person = new CancellationTokenSource();
        bool answer = false;
        // Whoever is using the computer goes first. The test ends the moment they do anything.
        watch.UserActed += person.Cancel;
        Controls.Warm();
        var desktop = new Desktop(ui, overlay, (q, _) => { asked++; Log.AppendLine("      asked: " + q); return Task.FromResult(answer); });
        try
        {
            for (int i = 0; Native.IdleMs() < 6000; i++)
            {
                if (i > 90) { Log.AppendLine("SKIPPED  Somebody is using the computer."); return 2; }
                await Task.Delay(500);
            }
            if (task?.StartsWith("real:") == true)
            {
                // Like a person would use it: starts from whatever is in front.
                await WithModelAsync(desktop, task[5..], IntPtr.Zero, person.Token);
                await File.WriteAllBytesAsync(Path.ChangeExtension(output, ".jpg"), Screen.Take(desktop.Follow()).Jpeg);
                return failed;
            }
            // Replays exact steps without AI: "steps:PROCESS|json|json". Names in <> become refs.
            if (task?.StartsWith("steps:") == true)
            {
                var parts = task[6..].Split('|');
                await FrontAsync(() => Process.GetProcessesByName(parts[0]).Select(p => p.MainWindowHandle).FirstOrDefault(x => x != IntPtr.Zero));
                foreach (var batch in parts[1..])
                {
                    var view = await desktop.LookAsync();
                    if (batch == "list") { Log.AppendLine(Controls.Describe(view.Map, view.Shot)); continue; }
                    var json = System.Text.RegularExpressions.Regex.Replace(batch, "<(.+?)>", m => view.Map.Items.FirstOrDefault(c => c.Name.StartsWith(m.Groups[1].Value))?.Ref ?? "c999").Replace('\'', '"');
                    Log.AppendLine(json + "\n" + await desktop.RunAsync(Steps.Parse(System.Text.Json.JsonDocument.Parse("{\"steps\":" + json + "}").RootElement), view, person.Token));
                }
                Log.AppendLine(Controls.Describe((await desktop.LookAsync()).Map, Screen.Take(desktop.Window)));
                await File.WriteAllBytesAsync(Path.ChangeExtension(output, ".jpg"), Screen.Take(desktop.Window).Jpeg);
                return failed;
            }
            fixture = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--fixture") { UseShellExecute = false })!;
            var h = await FrontAsync(() => { fixture.Refresh(); return fixture.MainWindowHandle; });
            Check("Input watch installed", watch.Working);

            if (task is not null) { answer = false; await WithModelAsync(desktop, task, h, person.Token); }
            else { await OfflineAsync(desktop, overlay, h, () => asked, v => answer = v, person.Token); await WindowsAsync(h); }
            Check("Our own input isn't mistaken for the person's", !person.IsCancellationRequested);
        }
        catch (Exception) when (person.IsCancellationRequested) { failed++; Log.AppendLine("ENDED EARLY  Somebody used the computer, so the test let go."); }
        catch (Exception e) { Check("Finished", false, e.GetType().Name + ": " + e.Message); }
        finally
        {
            try { fixture?.Kill(); } catch (Exception) { }
            Log.AppendLine($"{failed} failed");
            await File.WriteAllTextAsync(output, Log.ToString(), new UTF8Encoding(false));
        }
        return failed;
    }

    /// Plays a sentence, records it with the microphone and shows what arrived. Leaves the recording beside the log, to be deleted after use.
    public static async Task MicAsync(string output, string play)
    {
        try
        {
            using var voice = new Voice { Language = "en" };
            var ways = new List<(string Name, ISound Sound)>();
            void Add(string name, Func<ISound> open) { try { ways.Add((name, open())); } catch (Exception e) { Log.AppendLine($"{name}: can't open, {e.Message}"); } }
            Add("old", () => new Recorder(16000, TimeSpan.FromSeconds(20)));
            foreach (var m in Enum.GetValues<Microphone.Mode>()) Add(m.ToString(), () => { var x = new Microphone(16000, TimeSpan.FromSeconds(20), m); x.Begin(); return x; });
            await Task.Delay(500);
            using (var player = new System.Media.SoundPlayer(play)) player.Play();
            await Task.Delay(4000);
            var sounds = ways.Select(w => (w.Name, Sound: w.Sound.SoFar())).ToList();
            foreach (var w in ways) w.Sound.Dispose();
            foreach (var (name, sound) in sounds)
            {
                var s = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(sound).ToArray();
                Log.AppendLine($"{name}: {sound.Length / 32} ms; levels: " + string.Join(" ", s.Chunk(3200).Select(c => Math.Sqrt(c.Average(v => (double)v * v)) / 32768).Select(v => v.ToString("0.0000"))));
                if (name == "Raw") await File.WriteAllBytesAsync(Path.ChangeExtension(output, ".wav"), Voice.Wav(sound));
                Log.AppendLine("   recognised: " + (await voice.RecognizeAsync(sound, CancellationToken.None) ?? "(nothing)"));
            }
        }
        catch (Exception e) { Log.AppendLine(e.ToString()); }
        await File.WriteAllTextAsync(output, Log.ToString(), new UTF8Encoding(false));
    }

    /// Builds in a file of its own, without looking at the screen or touching the mouse and keyboard, then saves it beside the log and closes it.
    /// "lines:…" builds from those lines without AI, with ; ; between them. Otherwise it is a request, with an optional model in front as in WithModelAsync.
    public static async Task BuildAsync(string output, string wish, string? model)
    {
        await BuildOnceAsync(output, wish, model);
        // Without AI there is no agent to do this. The pause lets the build's own calls end first, as in the agent.
        if (wish.StartsWith("lines:")) { await Task.Delay(1000); Office.Release(); }
        await ExcelLeavesAsync();
        await File.WriteAllTextAsync(output, Log.ToString(), new UTF8Encoding(false));
    }

    static uint lastExcel;

    // Excel must leave when its window closes. It stays while we still hold on to it. The agent lets go 1 s after its answer.
    static async Task ExcelLeavesAsync()
    {
        if (lastExcel == 0) return;
        bool gone;
        try
        {
            using var p = Process.GetProcessById((int)lastExcel);
            gone = await Task.Run(() => p.WaitForExit(9000));
        }
        catch (ArgumentException) { gone = true; }
        Check("Excel leaves when it is closed", gone);
    }

    static async Task BuildOnceAsync(string output, string wish, string? model)
    {
        Office.Separate = true;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(100));
        void Keep(IBuilder b)
        {
            var clock = Stopwatch.StartNew();
            if (b is ExcelBuilder x) { lastExcel = ExcelPid(x); Log.AppendLine("      " + x.Checked); }
            Log.AppendLine("      " + Office.SaveAndClose(b, Path.ChangeExtension(output, null)));
        }
        try
        {
            if (wish.StartsWith("lines:"))
            {
                var clock = Stopwatch.StartNew();
                var b = new Build(IntPtr.Zero, null, limit.Token);
                b.Started += () => Log.AppendLine($"      first line after {clock.ElapsedMilliseconds} ms");
                b.Add((await File.ReadAllTextAsync(wish[6..])).Replace("\r", ""));
                var wrong = await b.FinishAsync();
                Log.AppendLine($"      {b.Lines} lines in {clock.ElapsedMilliseconds} ms. Said: {b.Said}");
                foreach (var w in wrong) Log.AppendLine("      problem: " + w);
                // A second file of lines goes into the same workbook as "here", and is then undone.
                if (model is not null && b.Builder is ExcelBuilder first)
                {
                    dynamic a = first.Parts.App;
                    var h = new IntPtr((int)a.Hwnd);
                    var before = await ExcelBuilder.DescribeAsync(h);
                    Log.AppendLine(before);
                    var more = new Build(h, null, limit.Token);
                    more.Add((await File.ReadAllTextAsync(model)).Replace("\r", ""));
                    foreach (var w in await more.FinishAsync()) Log.AppendLine("      problem: " + w);
                    var after = await ExcelBuilder.DescribeAsync(h);
                    Log.AppendLine("--- changed\n" + after);
                    Log.AppendLine("      undo: " + ExcelBuilder.UndoLast(h));
                    var back = await ExcelBuilder.DescribeAsync(h);
                    Check("Changing a workbook", after != before);
                    string Cells(string x) => x.IndexOf("Visible") is var at and >= 0 ? x[at..] : "";
                    Check("Undoing it", Cells(back) == Cells(before), back == before ? "" : back);
                }
                if (b.Builder is { } made) Keep(made);
            }
            else
            {
                using var agent = new Agent(null!) { Blind = true, Built = Keep };
                if (model is not null) { var p = model.Split(','); agent.Model = p[0]; agent.Tier = p.Length > 1 && p[1].Length > 0 ? p[1] : null; if (p.Length > 2) agent.Effort = p[2]; }
                agent.Used += u => Log.AppendLine($"      {agent.Model} {agent.Tier} {agent.Effort}: {u.Seconds:0.0} s, tokens: {u.Input} in ({u.Cached} cached), {u.Output} out");
                agent.Timed += x => Log.AppendLine("        " + x);
                await agent.WarmAsync();
                Log.AppendLine("  » " + wish);
                Log.AppendLine("  « " + await agent.AskAsync(wish, limit.Token));
                await File.WriteAllTextAsync(Path.ChangeExtension(output, ".lines"), agent.LastAnswer);
            }
        }
        catch (Exception e) { Log.AppendLine("FAIL  " + e.Message); }
    }

    static uint ExcelPid(ExcelBuilder b) { dynamic a = b.Parts.App; return Native.ProcessId(new IntPtr((int)a.Hwnd)); }

    /// The rules for the talk key, without touching the keyboard.
    static async Task TalkKeyAsync()
    {
        const int alt = 0xA4, ctrl = 0xA3, wait = 0;
        // Negative is up. The last text says which keys must not reach the app in front.
        foreach (var (name, talk, keys, want, kept) in new (string, int[], int[], string, string)[]
        {
            ("Left Alt: hold and let go", [alt], [alt, wait, -alt], "maybe,start,run", ""),
            ("Left Alt: a tap does nothing", [alt], [alt, -alt], "", ""),
            ("Left Alt: Alt+Tab still works", [alt], [alt, 0x09, -0x09, wait, -alt], "", ""),
            ("Left Alt: slow Alt+Tab", [alt], [alt, wait, 0x09, -0x09, wait, -alt], "maybe,start,cancel", ""),
            ("Left Alt: Ctrl+Alt isn't it", [alt], [0xA2, alt, wait, -alt, -0xA2], "", ""),
            ("Copilot key as right Ctrl, repeating as F23", [ctrl], [ctrl, wait, 0x86, 0x86, 0x86, -ctrl], "maybe,start,run", ""),
            ("Right Ctrl: held key repeats, Shift is touched", [ctrl], [ctrl, wait, ctrl, 0xA0, ctrl, -0xA0, -ctrl], "maybe,start,run", ""),
            ("Right Ctrl: a shortcut isn't speech", [ctrl], [ctrl, 0x43, -0x43, wait, -ctrl], "maybe,never", ""),
            ("Typing while talking cancels once", [ctrl], [ctrl, wait, 0x43, ctrl, wait, -ctrl], "maybe,start,cancel", ""),
            ("Esc cancels and stays with us", [alt], [alt, wait, 0x1B, -0x1B, -alt], "maybe,start,cancel", "Esc,Esc"),
            ("F9 doesn't reach the app", [0x78], [0x78, wait, 0x78, -0x78], "maybe,start,run", "F9,F9,F9"),
            ("Ctrl+Windows", [0xA2, 0x5B], [0xA2, 0x5B, wait, -0x5B, -0xA2], "maybe,start,run", ""),
            ("Ctrl+Windows: only Ctrl isn't it", [0xA2, 0x5B], [0xA2, wait, -0xA2], "", ""),
            ("Alt+Q: Q alone still types", [alt, 0x51], [0x51, -0x51, alt, 0x51, wait, -0x51, -alt], "maybe,start,run", "Q,Q"),
        })
        {
            var down = new HashSet<int>();
            using var watch = new InputWatch { Talk = talk, IsDown = down.Contains };
            var seen = new List<string>();
            var ours = new List<string>();
            void See(string what) { lock (seen) seen.Add(what); }
            watch.TalkMaybe += () => See("maybe");
            watch.TalkNever += () => See("never");
            watch.TalkStart += () => See("start");
            watch.TalkEnd += whole => See(whole ? "run" : "cancel");
            foreach (var key in keys)
            {
                if (key == wait) { await Task.Delay(420); continue; }
                int vk = Math.Abs(key);
                if (watch.Handle(vk, key < 0, false)) ours.Add(TalkKeys.Name(vk));
                if (key < 0) down.Remove(vk); else down.Add(vk);
                await Task.Delay(15);
            }
            await Task.Delay(40);
            string got = string.Join(",", seen), kept2 = string.Join(",", ours);
            Check("Talk key: " + name, got == want && kept2 == kept, got + (kept2.Length > 0 ? "; kept from the app: " + kept2 : ""));
        }
        foreach (var (press, want) in new (int[], string)[] { ([0xA2, 0x20, -0x20, -0xA2], "Left Ctrl + Space"), ([0x78, -0x78], "F9"), ([ctrl, 0x86, -ctrl], "Right Ctrl"), ([0x1B, -0x1B], "none") })
        {
            using var watch = new InputWatch();
            var answer = new TaskCompletionSource<int[]?>();
            watch.Choose(k => answer.TrySetResult(k));
            bool all = true;
            foreach (var key in press) all &= watch.Handle(Math.Abs(key), key < 0, false);
            var got = await answer.Task.WaitAsync(TimeSpan.FromSeconds(2));
            var name = got is null ? "none" : TalkKeys.Name(got);
            Check("Choose a talk key: " + want, name == want && all, name + (all ? "" : ", a key slipped through"));
        }
        foreach (var (keys, ok) in new (int[], bool)[] { ([0x41], false), ([0x20], false), ([0x14], true), ([alt], true), ([0xA2, 0x41], true), ([0xA2, 0xA0, 0x20], true), ([0x41, 0x42], false) })
            Check($"Talk key allowed: {TalkKeys.Name(keys)}", (TalkKeys.Problem(keys) is null) == ok, TalkKeys.Problem(keys) ?? "yes");
    }

    /// Recognizes sound files, and records one second to see that the microphone opens. Keeps nothing.
    public static async Task<int> VoiceAsync(string output, string[] files)
    {
        using var voice = new Voice();
        try
        {
            foreach (var f in files)
            {
                // "names:Nadia, Priya" is what the memory would give to the speech recognition from here on.
                if (f.StartsWith("names:")) { voice.Expect = () => f[6..]; continue; }
                var clock = Stopwatch.StartNew();
                var sound = (await File.ReadAllBytesAsync(f))[44..];
                void Show(string t) => Log.AppendLine($"        {clock.ElapsedMilliseconds,5} ms  {t}");
                voice.Heard += Show;
                var text = await voice.PretendAsync(sound, CancellationToken.None);
                voice.Heard -= Show;
                Log.AppendLine($"      spoke for {sound.Length / 32} ms, final text {clock.ElapsedMilliseconds - sound.Length / 32} ms after letting go");
                Check(Path.GetFileName(f), text is not null, $"{clock.ElapsedMilliseconds} ms: {text}");
            }
            await TalkKeyAsync();
            await JobsAsync();
            await HandsAsync();
            await DownloadsAsync();
            await MemoryAsync();
            await RulesAsync();
            await MoreAsync();
            ActivityOffline();
            RecipesOffline();
            BriefOffline();
            voice.Start();
            await Task.Delay(1000);
            int got = voice.Received;
            voice.Cancel();
            Check("Microphone delivers sound", got >= 700, $"{got} ms of the first second");
        }
        catch (Exception e) { Check("Voice", false, e.Message); }
        await File.WriteAllTextAsync(output, Log.ToString(), new UTF8Encoding(false));
        return failed;
    }

    /// What the local model decides about the made-up window from tools\bench-local.ps1. Touches nothing.
    public static async Task<int> LocalAsync(string output, string picture)
    {
        using var local = new LocalAi { Model = PickModel(Environment.GetEnvironmentVariable("AIRHAND_MODEL")) };
        var brain = new Brain(local, null);
        const string list = """
            Front window: Budget - Practice
            Controls in the front window (ref role "name" x,y):
            c1 edit "Search" 500,31
            c2 button "Comments" 885,31
            c3 button "Share" 955,31
            c4 button "Save" 46,82
            c5 button "Undo" 110,82
            c6 button "Redo" 174,82
            c7 button "Bold" 240,82
            c8 button "Italic" 268,82
            c9 button "Underline" 296,82
            c10 listitem "Home" 81,176
            c11 listitem "Inbox" 81,220
            c12 listitem "Drafts" 81,264
            c13 listitem "Sent" 81,309
            c14 listitem "Archive" 81,353
            c15 listitem "Settings" 81,398
            c16 button "Close tips" 963,171
            c17 button "Cancel" 854,953
            c18 button "OK" 938,953
            """;
        try
        {
            var clock = Stopwatch.StartNew();
            await local.WarmAsync();
            Log.AppendLine($"      started in {clock.ElapsedMilliseconds} ms");
            var url = "data:image/png;base64," + Convert.ToBase64String(await File.ReadAllBytesAsync(picture));
            foreach (var (ask, want) in new[]
            {
                ("press share", "click c3"), ("make it bold", "click c7|key ctrl+b"), ("search for travel costs", "click c1, type travel costs"), ("open my inbox", "click c11"),
                ("where do I change the settings?", "circle c15"), ("open Excel", "open Excel"), ("close the tips panel", "click c16"),
                ("undo that", "click c5|key ctrl+z"), ("scroll down a bit", "scroll"),
            })
            {
                clock.Restart();
                string got;
                try
                {
                    var steps = await brain.DecideAsync(null, list, ask, [], CancellationToken.None);
                    got = steps.Count == 0 ? "nothing" : string.Join(", ", steps.Select(s => $"{s.Action} {s.Ref ?? s.Text ?? (s.X is null ? s.Amount.ToString() : $"{s.X},{s.Y}")}"));
                }
                catch (StepFailed e) { got = "unusable: " + e.Message; }
                Check(ask, want.Split('|').Any(w => got.StartsWith(w, StringComparison.OrdinalIgnoreCase)), $"{clock.ElapsedMilliseconds} ms: {got}");
            }
        }
        catch (Exception e) { Check("Local AI", false, e.Message); }
        await File.WriteAllTextAsync(output, Log.ToString(), new UTF8Encoding(false));
        return failed;
    }

    static async Task OfflineAsync(Desktop desktop, Overlay overlay, IntPtr h, Func<int> asked, Action<bool> answer, CancellationToken none)
    {
        var clock = Stopwatch.StartNew();
        var view = await desktop.LookAsync();
        Log.AppendLine($"      look: {clock.ElapsedMilliseconds} ms, picture {view.Shot.Jpeg.Length / 1024} KB, {view.Map.Items.Count} controls, scale {Native.MonitorOf(h).Scale}");
        clock.Restart();
        view = await desktop.LookAsync();
        Log.AppendLine($"      look again: {clock.ElapsedMilliseconds} ms, control list {Controls.Describe(view.Map, view.Shot).Length} characters");

        string Ref(string name) => view.Map.Items.First(c => c.Name == name).Ref;
        Task<string> Do(params Step[] s) => desktop.RunAsync([.. s], view, none);

        await Do(new Step { Action = "click", Ref = Ref("Count up") });
        Check("Press a button by name", State(h)[1] == "1", State(h)[1]);

        var c = view.Map.Items.First(x => x.Name == "Count up").Center;
        var (mx, my) = view.Shot.ToModel(c);
        Native.GetCursorPos(out var before);
        await Do(new Step { Action = "click", X = mx, Y = my });
        Native.GetCursorPos(out var after);
        Check("Click a place in the picture", State(h)[1] == "2", State(h)[1]);
        Check("Pointer is back where it was", Math.Abs(before.X - after.X) <= 2 && Math.Abs(before.Y - after.Y) <= 2, $"{before.X},{before.Y} to {after.X},{after.Y}");

        const string text = "Hello, world! Budget: ₹12,500 (25%) naïve café नमस्ते";
        await Do(new Step { Action = "click", Ref = Ref("Notes") }, new Step { Action = "type", Text = text });
        Check("Type, with other alphabets", State(h)[5] == text, State(h)[5]);

        await Do(new Step { Action = "key", Text = "ctrl+a" });
        var longer = string.Concat(Enumerable.Repeat("The quick brown fox jumps 0123456789. ", 8));
        clock.Restart();
        await Do(new Step { Action = "type", Text = longer });
        Check("Type a long text without losing any", State(h)[5] == longer, $"{State(h)[4]} of {longer.Length} characters in {clock.ElapsedMilliseconds} ms");

        var said = await Do(new Step { Action = "click", Ref = Ref("Secret") }, new Step { Action = "type", Text = "nope" });
        Check("Refuse to type in a password field", said.Contains("password"), said.Split('\n')[^1]);

        int n = asked();
        try { await Do(new Step { Action = "click", Ref = Ref("Send message"), Effect = "none" }); } catch (OperationCanceledException) when (!none.IsCancellationRequested) { }
        Check("Ask before Send, even if the model says it's harmless", asked() == n + 1 && State(h)[2] == "0");
        answer(true);
        await Do(new Step { Action = "click", Ref = Ref("Send message"), Effect = "send" });
        Check("Send after a yes", State(h)[2] == "1");
        answer(false);

        var row = view.Map.Items.First(x => x.Name.StartsWith("Row"));
        var (rx, ry) = view.Shot.ToModel(row.Center);
        await Do(new Step { Action = "scroll", X = rx, Y = ry, Amount = 5 });
        Check("Scroll", int.Parse(State(h)[3]) > 0, "row " + State(h)[3]);

        // Only the still area around the button. Elsewhere a video or a see-through title bar can change by itself.
        var near = view.Map.Items.First(x => x.Name == "Count up").Box;
        near.Inflate(14, 14);
        var plain = Screen.HashArea(near);
        await Do(new Step { Action = "circle", Ref = Ref("Count up"), Text = "Press here" }, new Step { Action = "arrow", X = mx + 60, Y = my + 120, X2 = mx, Y2 = my }, new Step { Action = "label", X = mx, Y = my + 200, Text = "A label" });
        await Task.Delay(400);
        var marked = Screen.HashArea(near);
        // Without the protection the circle must show up, or this check couldn't notice a leak.
        var top = new System.Windows.Interop.WindowInteropHelper(overlay).Handle;
        Native.SetWindowDisplayAffinity(top, 0);
        await Task.Delay(200);
        var leaked = Screen.HashArea(near);
        Native.SetWindowDisplayAffinity(top, Native.WDA_EXCLUDEFROMCAPTURE);
        Check("Draw a circle, arrow and labels", overlay.MarkCount == 4, overlay.MarkCount + " shapes");
        Check("Drawings stay out of the model's picture", overlay.Hidden && plain == marked && leaked != plain, $"left out: {overlay.Hidden}, same picture: {plain == marked}, unprotected would show: {leaked != plain}");
        await Do(new Step { Action = "clear" });
        Check("Clear drawings", overlay.MarkCount == 0);

        foreach (var (line, action) in new[] { ("Scroll down.", "scroll"), ("can you go back", "key"), ("open notepad", "open"), ("Open Excel and make a budget", null), ("scroll down to the prices", null) })
            Check($"Local command: {line}", (await LocalCommands.MatchAsync(line))?.Action == action);

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(none);
        bool stopped = false;
        await Do(new Step { Action = "click", Ref = Ref("Notes") }, new Step { Action = "key", Text = "ctrl+a" });
        clock.Restart();
        stop.CancelAfter(900);
        try { await desktop.RunAsync([new Step { Action = "type", Text = longer }], view, stop.Token); } catch (OperationCanceledException) { stopped = true; }
        Check("Stop in the middle of typing", stopped && State(h)[5].Length > 5 && State(h)[5].Length < longer.Length, $"{State(h)[4]} characters after {clock.ElapsedMilliseconds} ms");

        // The flaw found in the first run: another window comes forward between two steps.
        using var other = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--fixture") { UseShellExecute = false })!;
        try
        {
            var o = await FrontAsync(() => { other.Refresh(); return other.MainWindowHandle; });
            var kept = State(o)[5];
            var refused = await desktop.RunAsync([new Step { Action = "type", Text = "lost" }], view, none);
            var pressed = await desktop.RunAsync([new Step { Action = "click", X = mx, Y = my }], view, none);
            Check("Never act in a window that came forward by itself", State(o)[5] == kept && State(o)[1] == "0" && refused.Contains("didn't run") && pressed.Contains("didn't run"), refused);
        }
        finally { try { other.Kill(); } catch (Exception) { } }
    }

    static async Task WithModelAsync(Desktop desktop, string task, IntPtr h, CancellationToken person)
    {
        if (task.StartsWith("local|"))
        {
            using var local = new LocalAi { Model = PickModel(Environment.GetEnvironmentVariable("AIRHAND_MODEL")) };
            var brain = new Brain(local, desktop);
            await local.WarmAsync();
            foreach (var one in task[6..].Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                var clock = Stopwatch.StartNew();
                string said;
                try { desktop.Follow(); said = (await brain.SortAsync(one, Native.ProcessName(desktop.Window), "", person)).Kind == "question" ? await brain.AnswerAsync(one, person) : (await brain.DoAsync(one, person)).Text; }
                catch (OperationCanceledException) when (!person.IsCancellationRequested) { said = "(the person said no)"; }
                Log.AppendLine($"  » {one}\n  « {said}\n      {clock.Elapsed.TotalSeconds:0.0} s, window: {Native.Title(h == IntPtr.Zero ? desktop.Window : h)}");
            }
            return;
        }
        using var agent = new Agent(desktop);
        // What this test builds goes into its own Excel and is closed again.
        Office.Separate = true;
        agent.Built = b => { if (b is ExcelBuilder x) lastExcel = ExcelPid(x); Log.AppendLine("      " + Office.SaveAndClose(b, Path.Combine(Path.GetTempPath(), "airhand-built"))); };
        agent.Used += u => Log.AppendLine($"      {u.Seconds:0.0} s, {u.Rounds} rounds, {u.Pictures} pictures, tokens: {u.Input} in ({u.Cached} cached), {u.Output} out");
        agent.Timed += x => Log.AppendLine("        " + x);
        // For comparing: "model=gpt-6-luna,priority|the requests"
        if (task.StartsWith("model=") && task.IndexOf('|') is var bar and > 0)
        {
            var parts = task[6..bar].Split(',');
            agent.Model = parts[0];
            agent.Tier = parts.Length > 1 ? parts[1] : null;
            task = task[(bar + 1)..];
            Log.AppendLine($"      using {agent.Model} {agent.Tier}");
        }
        bool signedIn = await agent.ConnectAsync();
        Check("Signed in with ChatGPT", signedIn, agent.Plan ?? "nobody");
        if (!signedIn) return;
        Log.AppendLine("      models: " + string.Join(", ", (await agent.ModelsAsync()).Select(m => m.Id)));
        foreach (var one in task.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            person.ThrowIfCancellationRequested();
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(person);
            limit.CancelAfter(TimeSpan.FromSeconds(h == IntPtr.Zero ? 85 : 40));
            Log.AppendLine("  » " + one);
            try { Log.AppendLine("  « " + await agent.AskAsync(one, limit.Token)); }
            catch (Exception e) { Check(one, false, e.Message); }
            Log.AppendLine("      window: " + Native.Title(h == IntPtr.Zero ? desktop.Window : h));
        }
        await ExcelLeavesAsync();
    }
}
