using System.Text.RegularExpressions;

namespace Airhand;

enum JobState { Sorting, Choice, Waiting, Running, Paused, Done, Failed, Cancelled }

/// One thing the person asked for.
sealed class Job(int number, string text, bool spoken, IntPtr window)
{
    public int Number => number;
    public string Text { get; } = text;
    public bool Spoken => spoken;
    /// What was in front when they asked. The task belongs there.
    public IntPtr Window => window;
    /// The request with everything that it points back at written out. Usually the same.
    public string Meant { get; set; } = text;
    /// False if nobody can tell whether it worked. Then it doesn't count as done.
    public bool Sure { get; set; } = true;
    /// What was selected when they asked for another wording of it.
    public string? Selection { get; set; }
    /// Show each step and let the person do it.
    public bool Guided { get; set; }
    /// The other program that gave this task, or null.
    public string? From { get; set; }
    /// The requests of a routine.
    public Routine? Routine { get; set; }
    public string Title { get; set; } = Brain.Tidy(text);
    public Plan? Plan { get; set; }
    /// "local", "chatgpt", "Claude" or another add-in.
    public string Engine { get; set; } = "local";
    public JobState State { get; set; } = JobState.Sorting;
    /// What it is doing, or how it ended.
    public string Note { get; set; } = "Reading your request…";
    /// Asked for first, whatever else is in line.
    public bool First { get; set; }
    public (string Text, (string Label, string Value)[] Options)? Question { get; set; }
    /// The file that was made, to open it with a click.
    public (string App, string Name)? File { get; set; }
    /// Where the time went. A second try with another model gets a new one.
    public Track Track { get; set; } = new();
    /// Why the first try didn't work, while the person decides who tries next.
    public string? Failure { get; set; }
    /// Seconds that the speech recognition took.
    public double Heard { get; set; }
    /// When this try began, and since when it stands in line or waits for an answer.
    public DateTime Begun { get; set; } = DateTime.UtcNow;
    public DateTime Since { get; set; } = DateTime.UtcNow;
    public DateTime Asked { get; } = DateTime.UtcNow;
    /// What the log knows already.
    public string Logged { get; set; } = "";
    public DateTime Ended { get; set; }
    public CancellationTokenSource Stop { get; } = new();

    public bool Over => State is JobState.Done or JobState.Failed or JobState.Cancelled;
}

/// What somebody says about the list itself.
sealed record TaskTalk(string What, int Number)
{
    static readonly string[] Ordinals = ["zeroth", "first", "second", "third", "fourth", "fifth", "sixth", "seventh", "eighth", "ninth", "tenth", "eleventh", "twelfth"];
    static readonly string[] Numbers = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve"];

    /// Understood without the model, so it works at once. Null if this is an ordinary request.
    public static TaskTalk? Read(string s, IReadOnlyList<Job> jobs)
    {
        var open = jobs.Where(j => !j.Over).ToList();
        if (open.Count == 0) return null;
        s = Regex.Replace(s.ToLowerInvariant(), @"[^\w\s']", " ").Trim();
        if (Regex.IsMatch(s, @"^(please )?(cancel|stop|drop|clear|remove|delete) (all|every|everything)( of)?( the| my)?( tasks?| jobs?)?$")) return new("cancel all", 0);
        // One open question can be answered by voice.
        if (open.Where(j => j.State == JobState.Choice).ToList() is [var asking] && Regex.Match(s, @"^(?:please )?(?:use |with |in |on |go with )?(?:the |my )?(claude|chat ?gpt|this computer|this laptop|local(?:ly)?|here|on device)(?: add ?in)?$") is { Success: true } pick)
            return new("choose " + (pick.Groups[1].Value.StartsWith("cl") ? "Claude" : pick.Groups[1].Value.StartsWith("ch") ? "chatgpt" : "local"), asking.Number);

        bool sooner = Regex.IsMatch(s, @"\b(priority|priorit\w+|first|next|sooner|before|top|urgent|ahead|prior)\b"), drop = Regex.IsMatch(s, @"\b(cancel|drop|forget|remove|delete|skip|stop)\b");
        if (!sooner && !drop) return null;
        int? number = null;
        if (Regex.Match(s, @"\b(?:task|job|number|no)\s+(\d{1,2}|" + string.Join('|', Numbers) + @")\b") is { Success: true } m) number = int.TryParse(m.Groups[1].Value, out var n) ? n : Array.IndexOf(Numbers, m.Groups[1].Value);
        else if (Regex.Match(s, @"\b(\d{1,2})(?:st|nd|rd|th)\b") is { Success: true } d) number = int.Parse(d.Groups[1].Value);
        else if (Regex.Match(s, @"\b(" + string.Join('|', Ordinals.Skip(1)) + @")\s+(?:task|job|one|request)\b") is { Success: true } o) number = Array.IndexOf(Ordinals, o.Groups[1].Value);
        // By name: "do the budget first". Only in a short sentence about nothing else.
        else if (s.Split(' ').Length <= 9 && (Regex.IsMatch(s, @"\b(task|job)\b") || Regex.IsMatch(s, @"^(please )?(do|make|move|put|start|finish|cancel|drop|forget|skip|prioriti\w+)\b.*\b(first|next|priority|top)?$")))
        {
            var words = s.Split(' ').Where(w => w.Length > 3 && w is not ("task" or "make" or "move" or "first" or "next" or "priority" or "prioritise" or "prioritize" or "please" or "cancel" or "drop" or "forget" or "skip" or "start" or "finish" or "before" or "prior" or "that" or "this" or "with" or "from" or "should" or "stop" or "delete" or "remove")).ToList();
            var hits = open.Where(j => words.Any(w => Regex.IsMatch(j.Title + " " + j.Text, @"\b" + Regex.Escape(w), RegexOptions.IgnoreCase))).ToList();
            // A new request that only sounds like an old one must not be swallowed.
            if (hits.Count == 1 && words.Count <= 3 && words.All(w => Regex.IsMatch(hits[0].Title + " " + hits[0].Text, @"\b" + Regex.Escape(w), RegexOptions.IgnoreCase))) number = hits[0].Number;
        }
        if (number is not { } x || open.All(j => j.Number != x)) return null;
        return new(drop ? "cancel" : "first", x);
    }
}

/// The tasks in the order they run. One runs at a time. Everything here happens on the window thread.
sealed class Jobs
{
    readonly List<Job> all = [];
    int next = 1;

    public IReadOnlyList<Job> All => all;
    public Job? Running { get; private set; }
    /// Runs one task and returns what to tell the person.
    public required Func<Job, Task<string>> Run { get; init; }
    public event Action? Changed;
    public event Action<Job>? Ended;

    public void Tell() => Changed?.Invoke();

    public Job Add(string text, bool spoken, IntPtr window)
    {
        // Numbers start again when nothing is open, so "the second task" stays easy to say.
        if (all.All(j => j.Over)) { all.Clear(); next = 1; }
        var j = new Job(next++, text, spoken, window);
        all.Add(j);
        Tell();
        return j;
    }

    /// Takes something out that wasn't a task after all. Its number is free again.
    public void Withdraw(Job j)
    {
        if (all.Remove(j) && j.Number == next - 1) next--;
        Tell();
    }

    public void Ready(Job j)
    {
        if (j.Over) return;
        j.State = JobState.Waiting;
        j.Question = null;
        j.Note = "In line";
        j.Since = DateTime.UtcNow;
        Tell();
        _ = PumpAsync();
    }

    /// Next in line. The one that runs is finished first.
    public void First(Job j)
    {
        if (j.Over || j == Running) return;
        foreach (var x in all) x.First = false;
        j.First = true;
        all.Remove(j);
        var at = all.FindIndex(x => !x.Over && x != Running);
        all.Insert(at < 0 ? all.Count : at, j);
        Tell();
    }

    public void Cancel(Job j)
    {
        if (j.Over) return;
        j.Stop.Cancel();
        if (j != Running) End(j, JobState.Cancelled, "Cancelled");
    }

    /// Nobody chose who should try next, so it stays failed.
    public void GiveUp(Job j) { if (j is { State: JobState.Choice, Failure: { } why }) End(j, JobState.Failed, why); }

    public void CancelAll() { foreach (var j in all.Where(x => !x.Over).Reverse().ToList()) Cancel(j); }

    public void Dismiss(Job j) { if (j.Over) { all.Remove(j); Tell(); } }

    void End(Job j, JobState state, string note)
    {
        j.State = state;
        j.Note = note;
        j.Question = null;
        j.Ended = DateTime.UtcNow;
        Tell();
        Ended?.Invoke(j);
    }

    async Task PumpAsync()
    {
        while (Running is null && all.FirstOrDefault(j => j.State == JobState.Waiting) is { } j)
        {
            Running = j;
            j.State = JobState.Running;
            j.Note = "Starting…";
            j.First = false;
            Tell();
            JobState state; string note;
            try { note = await Run(j); state = JobState.Done; }
            catch (OperationCanceledException) when (j.Stop.IsCancellationRequested) { (state, note) = (JobState.Cancelled, "Stopped"); }
            catch (OperationCanceledException) { (state, note) = (JobState.Cancelled, "Okay, I didn't do that."); }

            catch (Exception e) { (state, note) = (JobState.Failed, e is StepFailed ? e.Message : "Something went wrong: " + e.Message); }
            Running = null;
            // It asked the person something instead of ending.
            if (j.State == JobState.Choice && state == JobState.Done) { Tell(); continue; }
            End(j, state, note);
        }
    }
}

/// Knows whether the person is using the mouse or keyboard, and lets a task wait for its turn.
sealed class Hands(InputWatch watch)
{
    /// After a key or click, and after a mere move of the mouse.
    const int Quiet = 3000, Still = 1200;
    /// Longer while they read or type in one of our own windows. But a window that is only left open holds nothing up.
    const int Own = 6000;

    public event Action<bool>? Waiting;

    /// They are talking to us. A held Ctrl would turn our typing into shortcuts.
    public volatile bool Talking;

    /// The person pressed Pause. Nothing goes on until they press Continue.
    public bool Held => held;
    volatile bool held;
    /// What they did before Continue doesn't hold it up again.
    long since = -1000000;
    public void Hold(bool on) { if (!on && held) since = Environment.TickCount64; held = on; }

    bool Fresh(long time, int ms) => time > since && Environment.TickCount64 - time < ms;
    public bool Busy => held || Working;
    /// They use the computer for something else.
    public bool Working => InUse(Native.IsOurs(Native.GetForegroundWindow()), Environment.TickCount64 - Native.IdleMs());
    /// Keys and clicks in our own windows aren't in the watch, so the last input of any kind counts there.
    internal bool InUse(bool ours, long last) => Talking || (ours ? Fresh(last, Own) : Fresh(watch.LastActed, Quiet) || Fresh(watch.LastMoved, Still));

    /// For work without mouse and keyboard, which only stops for the Pause button.
    public async Task HeldAsync(CancellationToken stop)
    {
        if (!held) return;
        using var time = Track.Start("wait", "Paused");
        while (held) await Task.Delay(120, stop);
    }

    long looked;
    /// The task has just looked at the screen. What the person does from now on can change it.
    public void Looked() => looked = Environment.TickCount64;

    public bool ActedSince(long time) => Talking || watch.LastActed > time;

    /// Waits while the person works. True if they did anything since the last look, so the task must look again.
    public async Task<bool> WaitAsync(CancellationToken stop)
    {
        if (!Busy) return watch.LastActed > looked;
        Waiting?.Invoke(true);
        using var time = Track.Start("wait", held ? "Paused" : "You used the computer");
        try { while (Busy) await Task.Delay(150, stop); }
        finally { Waiting?.Invoke(false); }
        // Moving the mouse changes nothing on the screen.
        return watch.LastActed > looked;
    }
}
