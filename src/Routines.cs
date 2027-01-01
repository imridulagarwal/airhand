using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Airhand;

/// Several requests behind one sentence.
sealed partial class Routine
{
    public string Name { get; set; } = "";
    public List<string> Steps { get; set; } = [];
    public int Uses { get; set; }
    public DateTime Made { get; set; } = DateTime.Now;
    public DateTime Last { get; set; }

    const string Verb = @"(?:open|launch|start|close|search|play|watch|go\s+to|show|write|make|create|build|prepare|draft|remind|click|press|type|scroll|find|look|check|read|switch|turn|mute|unmute|pause|minimi[sz]e|maximi[sz]e|tell|reply|send|add|save|copy|paste|summari[sz]e|google|set|delete|move|rename|sort|format|email|mail)\b";

    /// The single things in one sentence. "Open Outlook, Teams and my tracker" is three.
    public static List<string> Parts(string text)
    {
        text = text.Trim().TrimEnd('.', '!', '?');
        var parts = new List<string>();
        foreach (Match m in Regex.Matches(text, @"(?<sep>^|\s*(?:[,;]\s*(?:and\s+then\b|and\b|then\b)?|\band\s+then\b|\bthen\b|\band\b|\n)\s*)(?<what>.+?)(?=\s*(?:[,;\n]|\band\b|\bthen\b)|$)", RegexOptions.IgnoreCase | RegexOptions.Singleline))
        {
            var what = m.Groups["what"].Value.Trim();
            if (what.Length == 0) continue;
            if (parts.Count == 0 || Regex.IsMatch(what, "^(?:please\\s+)?" + Verb, RegexOptions.IgnoreCase)) { parts.Add(what); continue; }
            // "Teams" alone goes on with the verb before it. "Priya and Rohit" in a mail doesn't.
            if (Regex.Match(parts[^1], @"^(?:\w+\s+){0,3}?(open|launch|start|close)\b", RegexOptions.IgnoreCase) is { Success: true } verb && what.Split(' ').Length <= 5) parts.Add(verb.Groups[1].Value.ToLowerInvariant() + " " + what);
            else parts[^1] += (m.Groups["sep"].Value.Contains(',') ? ", " : " ") + Regex.Replace(m.Groups["sep"].Value, @"[,;\s]+", " ").Trim() + (m.Groups["sep"].Value.Trim() is "," or ";" ? "" : " ") + what;
        }
        // "Open YouTube and play …" is one search.
        for (int i = 0; i + 1 < parts.Count; i++) if (Web.Find(parts[i] + " and " + parts[i + 1]) is not null) { parts[i] += " and " + parts[i + 1]; parts.RemoveAt(i + 1); }
        return parts.Select(p => Regex.Replace(p, @"\s+", " ").Trim()).Where(p => p.Length > 1).ToList();
    }

    [GeneratedRegex(@"^\W*(?:please\s+)?when(?:ever)?\s+i\s+say\s+[""“']?(?<name>[^,:""”]{2,40}?)[""”']?\s*(?:[,:]|\s-)\s*(?:then\s+|please\s+|you\s+(?:should\s+)?)*(?<steps>(?:" + Verb + @").+)$", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Saying();
    // Speech has no commas, so the next verb ends the name.
    [GeneratedRegex(@"^\W*(?:please\s+)?when(?:ever)?\s+i\s+say\s+[""“']?(?<name>\S+(?:\s\S+){0,4}?)[""”']?\s+(?:then\s+|please\s+)?(?<steps>(?:" + Verb + @").+)$", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Spoken();
    [GeneratedRegex(@"^\W*(?:please\s+)?(?:make|create|add|set\s+up|build|new)\s+(?:an?\s+|my\s+|the\s+)?(?:new\s+)?routine\s+(?:called\s+|named\s+|for\s+)?[""“']?(?<name>[^,:""”]{2,40}?)[""”']?\s*(?:[,:]|\bthat\b|\bwhich\b|\bto\b|\bwith\b)\s*(?:will\s+|should\s+|then\s+)*(?<steps>.+)$", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Making();
    [GeneratedRegex(@"^\W*(?:please\s+)?(?:save|keep|store)\s+(?:that|this|it|the\s+last\s+(?<n>\d|two|three|four|five)?\s*(?:tasks?|requests?|things?|steps?|ones?))\s+as\s+(?:an?\s+|the\s+|my\s+)?(?:new\s+)?(?:routine\s*)?(?:called\s+|named\s+)?[""“']?(?<name>[^""”]{2,40}?)[""”']?\W*$", RegexOptions.IgnoreCase)]
    private static partial Regex Saving();
    [GeneratedRegex(@"^\W*(?:please\s+)?(?:delete|remove|forget|drop)\s+(?:the\s+|my\s+)?(?:routine\s+(?:called\s+|named\s+)?[""“']?(?<name>.{2,40}?)[""”']?|(?<name>.{2,40}?)\s+routine)\W*$", RegexOptions.IgnoreCase)]
    private static partial Regex Dropping();

    /// A new routine in this sentence, or null. `last` gives the newest requests for "save that as …".
    public static Routine? Read(string text, Func<int, IReadOnlyList<string>> last)
    {
        if (Saving().Match(text) is { Success: true } s && !s.Groups["name"].Value.Contains("memory", StringComparison.OrdinalIgnoreCase))
        {
            var n = s.Groups["n"].Value is { Length: > 0 } many ? int.TryParse(many, out var x) ? x : Array.IndexOf(["", "", "two", "three", "four", "five"], many.ToLowerInvariant()) : 1;
            var some = last(Math.Clamp(n, 1, 9));
            return some.Count == 0 ? null : new() { Name = s.Groups["name"].Value.Trim(), Steps = [.. some] };
        }
        foreach (var m in new[] { Saying().Match(text), Making().Match(text), Spoken().Match(text) })
            // "When I say Outlook I mean my open inbox" is about a word, not something to do.
            if (m.Success && !Regex.IsMatch(m.Groups["name"].Value, @"\b(?:i|it|that)\s+(?:mean|means|is)\b", RegexOptions.IgnoreCase) && Parts(m.Groups["steps"].Value) is { Count: > 0 } steps) return new() { Name = m.Groups["name"].Value.Trim(), Steps = steps };
        return null;
    }

    public static string? ToDrop(string text) => Dropping().Match(text) is { Success: true } m ? m.Groups["name"].Value : null;

    internal static string Bare(string s) => Regex.Replace(Regex.Replace(s.ToLowerInvariant(), @"[^\p{L}\p{N}\s]", ""), @"\s+", " ").Trim();

    public bool Means(string text)
    {
        string t = Bare(text), n = Bare(Name);
        return t == n || Regex.IsMatch(t, $@"^(?:please )?(?:(?:run|do|start|play|begin) (?:the |my )?)?{Regex.Escape(n)}(?: routine)?(?: please| now)?$");
    }
}

/// A reminder, or a request that runs at a time. Every is "", "days:1,3" with Monday as 1, or "minutes:30".
sealed class Timed
{
    public string Text { get; set; } = "";
    public bool Task { get; set; }
    public DateTime Next { get; set; }
    public string Every { get; set; } = "";

    static readonly string[] Names = ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"];

    /// The next time after `now`, or null if it happens only once.
    public DateTime? After(DateTime now)
    {
        if (Every.StartsWith("minutes:")) { var step = TimeSpan.FromMinutes(Math.Max(1, int.Parse(Every[8..]))); var n = Next + step; return n > now ? n : now + step; }
        if (!Every.StartsWith("days:")) return null;
        var days = Every[5..].Split(',').Select(int.Parse).ToHashSet();
        for (int i = 0; i < 9; i++) if (now.Date.AddDays(i) + Next.TimeOfDay is var t && t > now && t > Next && days.Contains((int)t.DayOfWeek)) return t;
        return null;
    }

    public string When => Every.StartsWith("minutes:") ? int.Parse(Every[8..]) is var m && m % 60 == 0 ? m == 60 ? "every hour" : $"every {m / 60} hours" : $"every {m} minutes"
        : Every.StartsWith("days:") ? (Every[5..] switch { "0,1,2,3,4,5,6" => "every day", "1,2,3,4,5" => "every weekday", var d => "every " + string.Join(" and ", d.Split(',').Select(x => Names[int.Parse(x)])) }) + $" at {Next:H:mm}"
        : Next.Date == DateTime.Today ? $"today at {Next:H:mm}" : Next.Date == DateTime.Today.AddDays(1) ? $"tomorrow at {Next:H:mm}" : $"on {Next:dddd d MMMM} at {Next:H:mm}";

    // --- Understanding

    const string Number = @"(?:\d{1,3}|an?|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|fifteen|twenty|thirty|forty|forty.five|half\s+an)";
    const string Day = @"(?:mon|tues|wednes|thurs|fri|satur|sun)days?";
    static double Count(string s) => s.ToLowerInvariant() is var w && double.TryParse(w, out var n) ? n : w.StartsWith("half") ? 0.5 : w.Replace('-', ' ') switch { "a" or "an" or "one" => 1, "two" => 2, "three" => 3, "four" => 4, "five" => 5, "six" => 6, "seven" => 7, "eight" => 8, "nine" => 9, "ten" => 10, "eleven" => 11, "twelve" => 12, "fifteen" => 15, "twenty" => 20, "thirty" => 30, "forty" => 40, "forty five" => 45, _ => 1 };
    static int DayOf(string s) => Array.FindIndex(Names, n => s.StartsWith(n[..3], StringComparison.OrdinalIgnoreCase));

    /// What is in this sentence, or null if it is an ordinary request. "The meeting is at 5" must not become a timed task.
    public static Timed? Read(string text, DateTime now)
    {
        var s = Regex.Replace(Regex.Replace(text.Trim().TrimEnd('.', '!', '?'), @"^\W*(?:(?:please|can you|could you|okay|ok|hey)[,\s]+)+", "", RegexOptions.IgnoreCase), @"\s+", " ");
        bool remind = Regex.IsMatch(s, @"\b(?:remind me|(?:set|make|add|create|give me) (?:a |an )?(?:\w+ )?reminder)\b", RegexOptions.IgnoreCase);
        const string Clock = @"(?:at |by )?\d{1,2}(?:[:.]\d{2})?\s*(?:[ap]\.?m\b\.?|o'?clock)?";
        bool leads = Regex.IsMatch(s, $@"^(?:every|each|daily|hourly|on weekdays|tomorrow|tonight|in {Number} (?:min|hour|day|week)|at (?:\d|noon|midnight|half|quarter|{Number}\b)|(?:on |next )?{Day}\b|today at)", RegexOptions.IgnoreCase);
        // "Open Teams at 5 pm": a short command with the time at its end.
        bool trails = Regex.IsMatch(s, $@"^(?:open|launch|start|play|close)\b.{{2,50}}\b(?:at {Clock}|in {Number} (?:minutes?|hours?)|every (?:day|morning|evening|weekday|{Day}).*)$", RegexOptions.IgnoreCase) && s.Split(' ').Length <= 12;
        if (!remind && !leads && !trails) return null;

        string Take(string pattern, out Match m)
        {
            m = Regex.Match(s, pattern, RegexOptions.IgnoreCase);
            if (m.Success) s = Regex.Replace(s.Remove(m.Index, m.Length).Insert(m.Index, " "), @"\s+", " ").Trim(' ', ',');
            return m.Value;
        }
        string every = "";
        DateTime? day = null;
        TimeSpan? time = null;
        DateTime? exact = null;

        if (Take($@"\b(?:every|each)\s+(?:(?<n>{Number}|other)\s+)?(?<unit>minutes?|hours?)\b|\bhourly\b", out var r).Length > 0)
            every = "minutes:" + (int)Math.Max(1, (r.Groups["n"].Success ? r.Groups["n"].Value == "other" ? 2 : Count(r.Groups["n"].Value) : 1) * (r.Groups["unit"].Value.StartsWith("min", StringComparison.OrdinalIgnoreCase) ? 1 : 60));
        else if (Take($@"\b(?:every|each)\s+(?<d>{Day}(?:(?:\s*,\s*(?:and\s+)?|\s+and\s+){Day})*)\b|\bon\s+(?<d>(?:mon|tues|wednes|thurs|fri|satur|sun)days(?:(?:\s*,\s*|\s+and\s+){Day})*)\b", out r).Length > 0)
            every = "days:" + string.Join(",", Regex.Matches(r.Groups["d"].Value, Day, RegexOptions.IgnoreCase).Select(m => DayOf(m.Value)).Distinct().Order());
        else if (Take(@"\b(?:(?:every|each)\s+(?:week|working\s+|work\s+|business\s+)day|(?:on\s+)?weekdays)\b", out r).Length > 0) every = "days:1,2,3,4,5";
        else if (Take(@"\b(?:every|each)\s+(?<p>day|morning|afternoon|evening|night)\b|\b(?<p>daily)\b", out r).Length > 0) { every = "days:0,1,2,3,4,5,6"; time = Part(r.Groups["p"].Value); }

        if (every.Length == 0 && Take($@"\bin\s+(?<n>{Number})\s+(?<u>seconds?|minutes?|mins?|hours?|days?|weeks?)(?<h>\s+and\s+a\s+half)?\b|\bin\s+half\s+an\s+hour\b", out r).Length > 0)
        {
            double n = r.Groups["n"].Success ? Count(r.Groups["n"].Value) + (r.Groups["h"].Success ? 0.5 : 0) : 0.5;
            var u = r.Groups["u"].Value.ToLowerInvariant();
            if (u.StartsWith('d') || u.StartsWith('w')) day = now.Date.AddDays(n * (u.StartsWith('w') ? 7 : 1)); else exact = now + (u.StartsWith('s') ? TimeSpan.FromSeconds(n) : u.StartsWith('m') ? TimeSpan.FromMinutes(n) : TimeSpan.FromHours(n));
        }
        if (Take(@"\b(?:the\s+)?day\s+after\s+tomorrow\b", out _).Length > 0) day = now.Date.AddDays(2);
        else if (Take(@"\btomorrow(?:\s+(?<p>morning|afternoon|evening|night))?\b", out r).Length > 0) { day = now.Date.AddDays(1); time = Part(r.Groups["p"].Value); }
        else if (Take(@"\b(?:today|this\s+(?<p>morning|afternoon|evening)|(?<p>tonight))\b", out r).Length > 0) { day = now.Date; time = Part(r.Groups["p"].Value); }
        else if (every.Length == 0 && Take($@"\b(?:(?:on|this|next|coming)\s+)?(?<d>{Day})(?:\s+(?<p>morning|afternoon|evening))?\b", out r).Length > 0) { day = now.Date.AddDays(((DayOf(r.Groups["d"].Value) - (int)now.DayOfWeek + 6) % 7) + 1); time = Part(r.Groups["p"].Value); }
        else if (Take(@"\bon\s+(?:the\s+)?(?<n>\d{1,2})(?:st|nd|rd|th)?(?:\s+(?:of\s+)?(?<m>jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec)\w*)?\b(?!\s*[:.]\d|\s*[ap]\.?m)", out r).Length > 0)
        {
            int month = r.Groups["m"].Success ? Array.IndexOf(["jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec"], r.Groups["m"].Value.ToLowerInvariant()) + 1 : now.Month;
            if (!DateTime.TryParse($"{now.Year}-{month}-{r.Groups["n"].Value}", out var on)) return null;
            if (on < now.Date) on = r.Groups["m"].Success ? on.AddYears(1) : on.AddMonths(1);
            day = on;
        }

        bool sure = false;
        if (exact is null)
        {
            if (Take(@"\b(?:at\s+)?(?<w>noon|midday|midnight)\b", out r).Length > 0) { time = TimeSpan.FromHours(r.Groups["w"].Value.Equals("midnight", StringComparison.OrdinalIgnoreCase) ? 24 : 12); sure = true; }
            else if (Take($@"\b(?:at\s+)?(?<q>half|quarter)\s+(?<to>past|to)\s+(?<h>{Number})(?:\s*(?<ap>[ap])\.?m\b\.?)?", out r).Length > 0)
                time = Clocked((int)Count(r.Groups["h"].Value), 0, r.Groups["ap"].Value) + TimeSpan.FromMinutes(r.Groups["q"].Value.Equals("half", StringComparison.OrdinalIgnoreCase) ? 30 : r.Groups["to"].Value.Equals("to", StringComparison.OrdinalIgnoreCase) ? -15 : 15);
            else if (Take(@"\b(?:(?:at|by|around)\s+)?(?<h>\d{1,2})(?:[:.](?<m>\d{2}))?\s*(?<ap>[ap])\.?\s?m\b\.?|\b(?:at|by|around)\s+(?<h>\d{1,2})(?:[:.](?<m>\d{2}))?(?:\s*o'?\s?clock)?(?!\s*(?:percent|%|lakh|crore|people|minutes|hours))\b|\b(?<h>\d{1,2}):(?<m>\d{2})\b|\bat\s+(?<h>one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve)(?:\s*(?<ap>[ap])\.?m\b\.?|\s*o'?\s?clock)?\b", out r).Length > 0)
                time = Clocked((int)Count(r.Groups["h"].Value), r.Groups["m"].Success ? int.Parse(r.Groups["m"].Value) : 0, r.Groups["ap"].Value);
            if (time is { } half && Take(@"\bin\s+the\s+(?<p>morning|afternoon|evening)\b|\bat\s+night\b", out r).Length > 0 && half.TotalHours is var h0) time = r.Groups["p"].Value.Equals("morning", StringComparison.OrdinalIgnoreCase) ? h0 >= 12 ? half - TimeSpan.FromHours(12) : half : h0 < 12 ? half + TimeSpan.FromHours(12) : half;
            if (time is null && day is null && every.Length == 0) return null;
        }

        TimeSpan Clocked(int h, int m, string ap)
        {
            if (h > 24 || m > 59) return TimeSpan.FromHours(9);
            sure = ap.Length > 0 || h > 12;
            if (ap.Equals("p", StringComparison.OrdinalIgnoreCase) && h < 12) h += 12;
            else if (ap.Equals("a", StringComparison.OrdinalIgnoreCase) && h == 12) h = 0;
            // Nobody wants to be called at 4 in the morning by accident.
            else if (ap.Length == 0 && h is >= 1 and <= 6) h += 12;
            return new(h, m, 0);
        }

        DateTime next;
        if (exact is { } e) next = e;
        else if (every.StartsWith("minutes:")) next = now.AddMinutes(int.Parse(every[8..]));
        else
        {
            var t = time ?? TimeSpan.FromHours(9);
            next = (day ?? now.Date) + t;
            if (every.Length > 0) next = new Timed { Every = every, Next = now.Date.AddDays(-1) + t }.After(now) ?? next;
            else if (next <= now && day is null)
                // "At 9" said in the afternoon is tonight, if that isn't too late.
                next = !sure && next.AddHours(12) is var later && later > now && later.Date == now.Date && later.Hour <= 22 ? later : next.AddDays(1);
            else if (next <= now && day == now.Date) next = !sure && next.AddHours(12) is var later2 && later2 > now && later2.Date == now.Date ? later2 : now.AddMinutes(1);
        }

        s = Regex.Replace(s, @"\b(?:remind me|(?:set|make|add|create|give me) (?:a |an )?(?:\w+ )?reminder)\b(?:\s+(?:again|please))?", " ", RegexOptions.IgnoreCase);
        // What is left over where the time was.
        for (string was = ""; was != s;) { was = s; s = Regex.Replace(s.Trim(' ', ',', ':', '-'), @"^(?:to|that|about|for|of|and|then|at|on|please)\s+|\s+(?:at|on|by|in)$", "", RegexOptions.IgnoreCase); }
        s = Regex.Replace(s, @"\s+", " ").Trim(' ', ',');
        if (s.Length < 2) { if (!remind) return null; s = "Your reminder"; }
        return new() { Text = s, Task = !remind, Next = exact is null ? next : next.AddTicks(-(next.Ticks % TimeSpan.TicksPerSecond)), Every = every };
    }

    static TimeSpan? Part(string p) => p.ToLowerInvariant() switch { "morning" => TimeSpan.FromHours(9), "afternoon" => TimeSpan.FromHours(14), "evening" => TimeSpan.FromHours(18), "night" or "tonight" => TimeSpan.FromHours(20), _ => null };

    public static bool Asks(string s) => Regex.IsMatch(s, @"^\W*(?:what|which|show|list|open|do i have)\b.{0,25}\b(?:reminders?|timed tasks?|scheduled tasks?|routines?)\b", RegexOptions.IgnoreCase);
    /// "Delete the reminder about Priya". "all" means all of them.
    public static string? ToDrop(string s) => Regex.Match(s, @"^\W*(?:please\s+)?(?:delete|cancel|remove|drop|clear|stop)\s+(?:(?<all>all|every)\s+)?(?:of\s+)?(?:the\s+|my\s+)?(?:(?<all>all)\s+)?(?:(?<what>.{2,40}?)\s+)?reminders?(?:\s+(?:about|to|for|that)\s+(?<what>.+?))?\W*$", RegexOptions.IgnoreCase) is { Success: true } m ? m.Groups["all"].Success ? "all" : m.Groups["what"].Value : null;
}

/// Routines and reminders, in one file on this computer.
sealed class Plans
{
    sealed class Kept { public List<Routine> Routines { get; set; } = []; public List<Timed> Timed { get; set; } = []; }

    readonly string place;
    readonly object gate = new();
    readonly Kept kept;
    public event Action? Changed;

    public static string Usual => Path.Combine(Product.Local, "routines.json");

    public Plans(string place)
    {
        this.place = place;
        try { kept = JsonSerializer.Deserialize<Kept>(File.ReadAllText(place)) ?? new(); } catch (Exception) { kept = new(); }
    }

    public IReadOnlyList<Routine> Routines { get { lock (gate) return [.. kept.Routines]; } }
    public IReadOnlyList<Timed> Timed { get { lock (gate) return [.. kept.Timed.OrderBy(t => t.Next)]; } }

    public void Save()
    {
        lock (gate)
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(place)!);
                File.WriteAllText(place + ".new", JsonSerializer.Serialize(kept, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
                File.Move(place + ".new", place, true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        Changed?.Invoke();
    }

    public Routine? Find(string text) { lock (gate) return kept.Routines.FirstOrDefault(r => r.Means(text)); }

    /// A name that is taken gets the new steps.
    public void Put(Routine r, Routine? instead = null)
    {
        lock (gate) { if (instead is not null) kept.Routines.Remove(instead); kept.Routines.RemoveAll(x => Routine.Bare(x.Name) == Routine.Bare(r.Name)); kept.Routines.Add(r); }
        Save();
    }

    public void Put(Timed t) { lock (gate) kept.Timed.Add(t); Save(); }
    public void Remove(Routine r) { lock (gate) kept.Routines.Remove(r); Save(); }
    public void Remove(Timed t) { lock (gate) kept.Timed.Remove(t); Save(); }

    public string DropRoutine(string name)
    {
        Routine? r;
        lock (gate) r = kept.Routines.FirstOrDefault(x => Routine.Bare(x.Name) == Routine.Bare(name));
        if (r is null) return $"There is no routine called “{name}”.";
        Remove(r);
        return $"Deleted the routine “{r.Name}”.";
    }

    public string DropReminder(string what)
    {
        List<Timed> hits;
        lock (gate)
        {
            var words = Routine.Bare(what).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w is not ("the" or "my" or "last")).ToList();
            hits = what == "all" ? [.. kept.Timed] : kept.Timed.Where(t => words.Count == 0 ? kept.Timed.Count == 1 : words.All(w => Routine.Bare(t.Text + " " + t.When).Contains(w))).ToList();
            if (hits.Count == 0) return kept.Timed.Count == 0 ? "You have no reminders." : "Which reminder do you mean? You can delete it on the routines page.";
            foreach (var h in hits) kept.Timed.Remove(h);
        }
        Save();
        return hits.Count == 1 ? $"Deleted: {hits[0].Text}, {hits[0].When}." : $"Deleted {hits.Count} reminders.";
    }

    /// What is due now. `Late` is how long ago it should have been. Each one is set to its next time, or goes.
    public List<(Timed What, TimeSpan Late)> Due(DateTime now)
    {
        var due = new List<(Timed, TimeSpan)>();
        lock (gate)
            foreach (var t in kept.Timed.Where(t => t.Next <= now).ToList())
            {
                due.Add((new() { Text = t.Text, Task = t.Task, Next = t.Next, Every = t.Every }, now - t.Next));
                if (t.After(now) is { } next) t.Next = next; else kept.Timed.Remove(t);
            }
        if (due.Count > 0) Save();
        return due;
    }
}
