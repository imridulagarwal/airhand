using System.Text.RegularExpressions;

namespace Airhand;

/// What came with version 1.1: dictation, other wordings, routines, timed tasks, the wake word, and tasks from other programs.
sealed partial class Main
{
    bool locked;

    /// Nobody may give spoken orders to a locked computer, and the microphone rests meanwhile.
    void Locked(object? _, Microsoft.Win32.SessionSwitchEventArgs e)
    {
        if (e.Reason is not (Microsoft.Win32.SessionSwitchReason.SessionLock or Microsoft.Win32.SessionSwitchReason.SessionUnlock or Microsoft.Win32.SessionSwitchReason.ConsoleDisconnect or Microsoft.Win32.SessionSwitchReason.ConsoleConnect)) return;
        bool now = e.Reason is Microsoft.Win32.SessionSwitchReason.SessionLock or Microsoft.Win32.SessionSwitchReason.ConsoleDisconnect;
        app.Dispatcher.BeginInvoke(() => { locked = now; UseMore(); });
    }

    /// Puts the newer settings to use.
    void UseMore()
    {
        Private.List = settings.Private;
        try { remote.On = settings.Remote; } catch (Exception e) { Diary.Note("   other programs can't connect: " + e.Message); }
        bool want = settings.WakeWord && Voice.Available && !locked;
        if (want == wake is not null) return;
        if (!want) { wake!.Dispose(); wake = null; return; }
        try
        {
            wake = new Wake();
            wake.Heard += sound => app.Dispatcher.BeginInvoke(() => _ = WokenAsync(sound));
            wake.Listen();
        }
        catch (Exception e)
        {
            wake?.Dispose();
            wake = null;
            settings.WakeWord = false;
            settings.Save();
            bar.Finished(e is StepFailed ? e.Message : "I can't use the microphone for the wake word. Check Windows Settings, Privacy, Microphone.", false);
        }
    }

    /// "Turn on the wake word." Returns what to say, or null if this is about something else.
    string? Toggle(string text)
    {
        if (Regex.Match(text, @"^\W*(?:please\s+|can you\s+)?(?:(?:turn|switch)\s+(?<on>on|off)\s+(?:the\s+)?(?<what>wake word|show[- ]me mode|guide mode|previews?)|(?:turn|switch)\s+(?:the\s+)?(?<what>wake word|show[- ]me mode|guide mode|previews?)\s+(?<on>on|off)|(?<on>start|stop)\s+(?<what>show[- ]me mode|guide mode))\W*$", RegexOptions.IgnoreCase) is not { Success: true } m) return null;
        bool on = m.Groups["on"].Value.ToLowerInvariant() is "on" or "start";
        var what = m.Groups["what"].Value.ToLowerInvariant();
        string said;
        if (what.StartsWith("wake")) { settings.WakeWord = on; said = on ? $"The wake word is on. Say “{Wake.Phrase}”. The microphone stays on for that, and nothing you say before it is written down." : "The wake word is off. The microphone is only on while you hold the key."; }
        else if (what.StartsWith("preview")) { settings.Preview = on ? "bigger" : "never"; said = on ? "I show the steps before bigger tasks." : "I start at once, without showing the steps. Risky steps still wait for your okay."; }
        else { settings.ShowMe = on; said = on ? "Show-me mode is on. I point at each step, and you do it." : "Show-me mode is off. I do the steps again."; }
        settings.Save();
        UseMore();
        if (what.StartsWith("wake") && on && wake is null) return "The wake word can't be used on this computer.";
        return said;
    }

    /// What they often ask for, for the bar.
    List<string> Suggestions() => memory.Often.Where(h => h.Kind == "do").Take(3).Select(h => h.What).ToList();

    // --- Dictation

    /// Types what was said where the cursor is. The words are not kept anywhere.
    async Task WriteDownAsync(string said, IntPtr window)
    {
        bar.Words("");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var where = Native.ProcessName(window);
        string text = Dictation.For(where, Dictation.Clean(said)), end;
        bool good = false;
        int words = text.Split([' ', '\n'], StringSplitOptions.RemoveEmptyEntries).Length;
        try
        {
            if (window == IntPtr.Zero || words == 0) throw new StepFailed("There was nothing to write.");
            Private.Check(window);
            if (Native.GetForegroundWindow() != window) throw new StepFailed("Another window came to the front, so I wrote nothing.");
            var focus = await Controls.FocusedAsync();
            if (focus?.Password == true) throw new StepFailed("I don't write into password fields. Please type it yourself.");
            if (focus?.CantType == true) { await Selection.CopyAsync(app.Dispatcher, text); throw new StepFailed("No text field has the cursor. Click into one and press Ctrl+V: the text is on the clipboard."); }
            // A task that is using the screen waits until this is written.
            hands.Talking = true;
            try { await Input.TypeAsync(text, window, CancellationToken.None); } finally { hands.Talking = false; }
            good = true;
            end = $"{words} word{(words == 1 ? "" : "s")} written.";
        }
        catch (Exception e) { end = e is StepFailed ? e.Message : "Something went wrong: " + e.Message; }
        bar.Finished(end, good);
        Back();
        Diary.Note($"» dictated {words} words in {where}: {(good ? "written" : end)}");
        Activity.Add(new(DateTime.Now, $"Dictated {words} words", "Dictation", "dictation", "none", good ? "Done" : "Failed", end, true, Private.Which(window) is null ? where : "", Math.Round(clock.Elapsed.TotalSeconds, 2), [], []));
    }

    // --- Another wording

    async Task<string> RewordAsync(Job j, CancellationToken stop)
    {
        Doing("Writing it in other words…");
        var old = j.Selection!;
        var text = await Rewrite.WriteAsync(local, old, j.Text, memory.For(j.Text, "rewrite") is { Count: > 0 } notes ? "The user told you before: " + string.Join(" ", notes) + "\n" : "", stop);
        if (text.Trim() == old.Trim()) return "I wouldn't change anything there.";
        var odd = Rewrite.Changed(old, text);
        var answer = await app.Dispatcher.InvokeAsync(() => bar.PickAsync(text + (odd.Count > 0 ? $"\n\nLook at the numbers: {string.Join(", ", odd.Take(4))} {(odd.Count == 1 ? "isn't" : "aren't")} in both texts." : "") + (Rewrite.LostNot(old, text) ? "\n\nLook at the meaning: your text says “not”, this one doesn't." : ""), [("Replace", "yes"), ("Copy", "copy"), ("Keep mine", "no")], stop)).Task.Unwrap();
        using var time = Track.Start("tool", "replace text", Native.ProcessName(j.Window));
        if (answer == "copy") { await Selection.CopyAsync(app.Dispatcher, text); time.Note = "Copied the new text."; return "The new text is on the clipboard."; }
        if (answer != "yes") { time.Note = "The user kept the old text."; return "Your text is unchanged."; }
        await hands.HeldAsync(stop);
        await Selection.ReplaceAsync(app.Dispatcher, j.Window, text);
        time.Note = "Replaced the selected text.";
        return "Replaced. Ctrl+Z brings the old text back.";
    }

    // --- Several things in one request

    /// The parts of a request with more than one thing to do on the screen. Null if it is only one.
    internal static List<string>? Several(string text)
    {
        if (Web.Find(text) is not null || Mail.Wanted(text) is not null || Brain.Split(text) is var (_, rest) && Mail.Wanted(rest) is not null) return null;
        var parts = Routine.Parts(text);
        return parts.Count is >= 2 and <= 8 ? parts : null;
    }

    /// Shows what will happen and waits for a yes, by button or by voice.
    async Task PreviewAsync(Job j, Plan plan, CancellationToken stop)
    {
        // A program asked for this, not the person. So the person decides, whatever the settings say.
        if (j.From is { } who)
        {
            if (!await app.Dispatcher.InvokeAsync(() => bar.AskAsync($"{who} asks me to do this:\n“{j.Text}”\nIt also gets my answer. Is that okay?", stop)).Task.Unwrap()) throw new OperationCanceledException();
            return;
        }
        if (settings.Preview == "never" || j.Guided || !(plan.Kind is "screen" or "step" || plan.Kind == "routine" && settings.Preview == "always")) return;
        var parts = plan.Kind == "routine" ? j.Routine!.Steps : Several(j.Meant);
        if (parts is null && settings.Preview != "always") return;
        parts ??= [j.Meant];
        var text = (parts.Count == 1 ? "I'll do this:\n" : $"I'll do these {parts.Count} things:\n") + string.Join("\n", parts.Select((p, i) => $"{i + 1}. {char.ToUpper(p[0])}{p[1..]}")) + $"\nPress the button, or hold {TalkName} and say “okay”.";
        if (await app.Dispatcher.InvokeAsync(() => bar.PickAsync(text, [("Okay, go on", "yes"), ("Don't", "no")], stop)).Task.Unwrap() != "yes") throw new OperationCanceledException();
        if (!listening) bar.Working("Starting…");
    }

    /// One after the other. What doesn't work stops a request, but not a routine, whose parts don't need each other.
    async Task<string> AllAsync(Job j, List<string> parts, CancellationToken stop)
    {
        var (good, bad) = (new List<string>(), new List<string>());
        bool routine = j.Routine is not null;
        for (int i = 0; i < parts.Count; i++)
        {
            stop.ThrowIfCancellationRequested();
            await hands.HeldAsync(stop);
            var part = parts[i];
            Doing($"{i + 1} of {parts.Count}: {char.ToUpper(part[0])}{part[1..]}…");
            try
            {
                if (!j.Guided && await LocalCommands.MatchAsync(part) is { } step)
                {
                    if (i == 0 && Native.GetForegroundWindow() != j.Window) await desktop.UseAsync(j.Window, stop); else desktop.Follow();
                    string said = "";
                    // When the person was in between, it is simply tried again.
                    for (int n = 0; n < 4 && (n == 0 || said.Contains(Desktop.Interrupted)); n++) said = await desktop.RunAsync([step], new View(new Shot([], 0, Native.MonitorOf(desktop.Window).Bounds, desktop.Window), ControlMap.Empty), stop);
                    if (said.Contains("didn't run") || said.Contains(Desktop.Interrupted)) throw new StepFailed(Regex.Replace(said, @"^Step \d+ \(\w+\) didn't run: ", ""));
                    good.Add(said);
                }
                else if (routine)
                {
                    var plan = await brain.SortAsync(part, $"{Native.ProcessName(desktop.Window)}, {Native.Title(desktop.Window)}", "", stop);
                    if (plan.Kind is "routine" or "rewrite" or "prioritize" or "cancel") throw new StepFailed("I can't do this inside a routine.");
                    good.Add(plan.Kind is "screen" or "step" ? await OneAsync(part, null) : await HereAsync(j, plan, part, stop));
                }
                else good.Add(await OneAsync(part, j.Meant));
            }
            catch (StepFailed e) when (!stop.IsCancellationRequested)
            {
                if (!routine) throw new StepFailed($"“{part}” didn't work: {e.Message}{(good.Count > 0 ? " Before that: " + string.Join(" ", good) : "")}");
                bad.Add($"“{part}”: {e.Message}");
            }
        }
        if (routine)
        {
            if (good.Count == 0) throw new StepFailed(string.Join(" ", bad));
            j.Routine!.Uses++;
            j.Routine.Last = DateTime.Now;
            plans.Save();
            if (bad.Count > 0) { j.Sure = false; return $"{good.Count} of {parts.Count} worked. Not this: {string.Join(" ", bad)}"; }
            return $"“{j.Routine.Name}” is done, {parts.Count} step{(parts.Count == 1 ? "" : "s")}.";
        }
        return j.Guided && j.Sure ? "That's it. You did it." : string.Join(" ", good);

        async Task<string> OneAsync(string part, string? whole)
        {
            desktop.Follow();
            var done = await brain.DoAsync(part, stop, whole);
            j.Sure &= done.Sure;
            return done.Text;
        }
    }

    // --- Reminders and timed tasks

    bool looking;

    void Tick()
    {
        foreach (var (what, late) in plans.Due(DateTime.Now))
        {
            bool missed = late > TimeSpan.FromMinutes(3);
            Diary.Note($"   due: {(what.Task ? "task" : "reminder")} for {what.Next:HH:mm}{(missed ? ", late" : "")}: {what.Text}");
            // Behind the lock screen nothing can be clicked, so a task is offered afterwards.
            if (what.Task && !missed && !locked) { bar.Open(false); _ = SubmitAsync(what.Text, false); continue; }
            // A task that repeats comes again. One that came only once is offered now.
            if (what.Task && missed && what.Every.Length > 0) continue;
            void Again(int minutes) => plans.Put(new Timed { Text = what.Text, Task = what.Task, Next = DateTime.Now.AddMinutes(minutes) });
            System.Media.SystemSounds.Asterisk.Play();
            var head = missed ? $"This was for {(what.Next.Date == DateTime.Today ? "" : what.Next.ToString("dddd") + ", ")}{what.Next:H:mm}, when the computer was off" : what.Task ? "Timed task" : $"Reminder, {what.Next:H:mm}";
            new Notice(head, char.ToUpper(what.Text[0]) + what.Text[1..], what.Task ? [("Do it now", () => { bar.Open(false); _ = SubmitAsync(what.Text, false); }), ("Leave it", () => { })] : [("Done", () => { }), ("In 10 minutes", () => Again(10)), ("In an hour", () => Again(60))]).Show();
            if (!what.Task && settings.Speak && !listening && !locked) speaker.Say("Reminder: " + what.Text);
        }
        if (settings.Updates && !looking && DateTime.Now - settings.UpdateAsked > TimeSpan.FromHours(24) && Product.Apart is null) _ = LookForNewerAsync();
    }

    async Task LookForNewerAsync()
    {
        looking = true;
        try
        {
            settings.UpdateAsked = DateTime.Now;
            settings.Save();
            if ((await Updates.LookAsync()).Newer is not { } newer || newer == settings.UpdateTold) return;
            settings.UpdateTold = newer;
            settings.Save();
            new Notice("There is a newer version", $"{Product.Name} {newer} is out. You have {Product.Version}.", ("See what's new", Updates.OpenPage), ("Later", () => { })).Show();
        }
        finally { looking = false; }
    }

    // --- "Hey Airhand"

    async Task WokenAsync(byte[] sound)
    {
        if (listening || wake is null) return;
        Voice.Note("the wake phrase was heard");
        speaker.Hush();
        wasOpen = bar.IsVisible;
        // They may go on talking at once, so the microphone for the request is on before anything else.
        try { voice.Writing = false; voice.Begin(); } catch (Exception) { return; }
        (listening, woken, dictating) = (true, true, false);
        hands.Talking = true;
        bar.Open(false);
        bar.Words("");
        bar.Listening("Yes?");
        bool began = false;
        try
        {
            string? text;
            voice.Calling = true;
            try { text = await voice.RecognizeAsync(sound, CancellationToken.None); } finally { voice.Calling = false; }
            var rest = text is null ? null : Wake.After(text);
            if (!listening) return;
            if (rest is null)
            {
                // Something only sounded like it. It is gone from here on.
                Voice.Note("but it was something else");
                End();
                voice.Cancel();
                if (!wasOpen) bar.Hide(); else bar.Finished("Ready.", true);
                Back();
                return;
            }
            if (rest.Count(char.IsLetter) >= 3)
            {
                // Everything was said in one go.
                End();
                voice.Cancel();
                await SubmitAsync(rest, true, Front());
                return;
            }
            voice.Start();
            began = true;
            meterTicks = 0;
            meter.Start();
            System.Media.SystemSounds.Asterisk.Play();
            bar.Listening("Listening… I start when you stop talking.");
            while (listening && woken)
            {
                await Task.Delay(100);
                var (spoke, quiet, all) = voice.Pause();
                if (spoke && quiet > 1300 && all > 900 || !spoke && all > 7000 || all > 60000) break;
            }
            hands.Talking = false;
            await HeardAsync(true);
        }
        catch (Exception e) { End(); voice.Cancel(); bar.Finished(e is StepFailed ? e.Message : "Something went wrong: " + e.Message, false); }

        void End() { listening = false; hands.Talking = false; if (began) { meter.Stop(); bar.Level(null); } }
    }

    // --- Tasks from Claude, Codex and others

    Task<string> ErrandAsync(Errand e, CancellationToken stop) => app.Dispatcher.InvokeAsync(async () =>
    {
        // The name comes from the other program, so it is only shown.
        var who = Regex.Replace(e.From, @"[^\w .-]", "").Trim() is { Length: > 1 } n ? n.Contains("claude", StringComparison.OrdinalIgnoreCase) ? "Claude" : n.Contains("codex", StringComparison.OrdinalIgnoreCase) ? "Codex" : n : "Another program";
        if (e.Cancel is { } number)
        {
            if (!int.TryParse(number, out var x) || jobs.All.FirstOrDefault(j => j.Number == x && !j.Over) is not { From: not null } mine) return "Error: There is no such task of another program. I only cancel those.";
            jobs.Cancel(mine);
            return $"Cancelled task {x}.";
        }
        if (e.Do is null) return jobs.All.Where(j => !j.Over).ToList() is { Count: > 0 } open ? string.Join("\n", open.Select(j => $"{j.Number}. {(j.From is null ? "A task of the user" : j.Title)}: {(j.State == JobState.Waiting ? "in line" : j.State == JobState.Choice ? "waits for the user" : "running")}")) : "No open tasks.";
        if (jobs.All.Count(j => j.From is not null && !j.Over) >= 5) return "Error: Five tasks of other programs are open already. Wait until one is done.";
        Diary.Note($"» {who} asks: {e.Do}");
        var over = new TaskCompletionSource<Job>(TaskCreationOptions.RunContinuationsAsynchronously);
        var job = jobs.Add(e.Do, false, Front());
        job.From = who;
        void Ended(Job j) { if (j == job) over.TrySetResult(j); }
        jobs.Ended += Ended;
        using var gone = stop.Register(() => app.Dispatcher.BeginInvoke(() => jobs.Cancel(job)));
        try
        {
            bar.Open(false);
            bar.Working($"{who} gave me a task.");
            await SortAsync(job);
            if (!jobs.All.Contains(job)) return "Error: I can't change the order of the user's tasks for another program.";
            await over.Task;
            return job.State switch { JobState.Done => (job.Sure ? "Done. " : "Not sure if it worked. ") + job.Note, JobState.Cancelled => "Error: The user didn't want this, or stopped it.", _ => "Error: " + job.Note };
        }
        finally { jobs.Ended -= Ended; }
    }).Task.Unwrap();
}
