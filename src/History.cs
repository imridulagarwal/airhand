using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Airhand;

/// One request with everything that came of it. End is "done", "unsure", "failed" or "stopped".
sealed record Turn(DateTime When, string Ask, string Answer, string End, string App, string? File, List<string> Steps, bool Spoken = false, string Kind = "", string Engine = "local");

/// Something the person does again and again. Kind is "do", "app", "make", "site" or "pair", where `Then` follows `What`.
sealed class Habit
{
    public string Kind { get; set; } = "do";
    public string What { get; set; } = "";
    public string? Then { get; set; }
    public int Times { get; set; }
    /// On how many different days.
    public int Days { get; set; }
    public DateTime First { get; set; } = DateTime.Now;
    public DateTime Last { get; set; } = DateTime.Now;
    /// Three times in one hour is one job, not a habit.
    public bool Often => Times >= 3 && Days >= 2;
}

/// What was asked and what was done in the last 30 days. One line for each request, in a file on this computer.
sealed partial class History
{
    public const int Days = 30;
    const int Most = 6000;

    readonly string place;
    readonly object gate = new();
    readonly List<Turn> turns = [];

    public History(string place)
    {
        this.place = place;
        try
        {
            if (File.Exists(place)) foreach (var l in File.ReadLines(place)) try { if (JsonSerializer.Deserialize<Turn>(l) is { Ask: not null, Steps: not null } t) turns.Add(t); } catch (JsonException) { }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        if (Old() > 0) Write();
    }

    int Old() => turns.RemoveAll(t => t.When < DateTime.Now.AddDays(-Days)) + (turns.Count > Most ? Cut() : 0);
    int Cut() { int n = turns.Count - Most; turns.RemoveRange(0, n); return n; }

    public IReadOnlyList<Turn> All { get { lock (gate) return [.. turns]; } }

    void Write()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(place)!);
            File.WriteAllLines(place + ".new", turns.Select(t => JsonSerializer.Serialize(t)), new UTF8Encoding(false));
            File.Move(place + ".new", place, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public void Add(Turn t)
    {
        lock (gate)
        {
            turns.Add(t);
            // Once in a while the old ones go. Usually one line at the end is enough.
            if (Old() > 0) { Write(); return; }
            try { Directory.CreateDirectory(Path.GetDirectoryName(place)!); File.AppendAllText(place, JsonSerializer.Serialize(t) + "\n", new UTF8Encoding(false)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    public void Remove(Turn t) { lock (gate) { if (turns.Remove(t)) Write(); } }
    public void Clear() { lock (gate) { turns.Clear(); try { File.Delete(place); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } } }

    // --- Questions about the past

    const string Hello = @"^\W*(?:(?:please|hey|okay|ok|so|and|but|wait|no|then|can you|could you|would you|will you)[,\s]+)*";
    const string Did = @"(?:ask|tell|told|said|say|do|done|doing|click|press|open|type|search|make|made|create|write|wrote|request|want|give|gave|play|talk|start|finish|answer|work|change|close|find|found|put|send|sent)\w*";

    [GeneratedRegex(Hello + @"(?:"
        + @"(?:what|which)\b.{0,40}?\b(?:did|have|had|has|were|was)\s+(?:i|you|we)\b(?:\s+\w+){0,4}?\s*\b" + Did + @"\b"
        + @"|(?:what|which)\b.{0,30}?\b(?:i|we|you)(?:'ve| have| had)?\s+(?:just\s+|already\s+)?(?:asked|told|said|did|done|gave|requested|wanted|made|opened|clicked)\b"
        + @"|what\s+(?:was|were|is)\s+(?:that|my|your|the|our)\s+(?:very\s+)?(?:last|previous|earlier|first|recent|latest|original)\s+(?:task|request|question|command|answer|instruction|conversation|thing|job|step|message)s?"
        + @"|why\s+(?:did|didn'?t|did\s+not|have|haven'?t|were|are|would)\s+you\b"
        + @"|when\s+did\s+(?:i|you|we)\b|how\s+many\s+(?:times|tasks|requests|things)\s+(?:did|have)\s+(?:i|you|we)\b"
        + @"|(?:did|have|had)\s+you\s+(?:really\s+|actually\s+|already\s+|ever\s+)?" + Did + @"\b"
        + @"|(?:did|have)\s+i\s+(?:already\s+|ever\s+)?(?:ask|tell|told|say|said|mention)\w*"
        + @"|(?:go\s+(?:through|over)|list|summari[sz]e|show|tell|give|repeat|recap|remind|read|walk)\b.{0,50}?\b(?:i|you|we)(?:'ve| have| had| just| already)*\s+(?:asked|told|said|did|done|gave|requested|wanted|made|do)\b"
        + @"|(?:go\s+(?:through|over)|list|summari[sz]e|show|tell|give|repeat|recap)\b.{0,30}?\b(?:my|your|our|the)\s+(?:last|previous|earlier|first|recent|past|old|today'?s|yesterday'?s)\s+(?:\d+\s+|few\s+)?(?:task|request|question|command|answer|instruction|conversation|thing|job|step)s?\b"
        + @"|do\s+you\s+(?:still\s+)?(?:remember|recall|know)\b.{0,60}?\b(?:asked|told|said|earlier|yesterday|last|before|previous(?:ly)?|did|talked)\b"
        + @"|what\s+(?:were\s+we|was\s+i|were\s+you)\s+\w+ing\b|where\s+(?:were\s+we|did\s+we\s+(?:stop|leave))"
        + @"|what\s+(?:did\s+you\s+(?:just\s+)?|have\s+you\s+(?:just\s+)?)\w+"
        + @"|what\s+do\s+i\s+(?:usually|often|normally|always|mostly)\b"
        + @")", RegexOptions.IgnoreCase)]
    private static partial Regex Asking();
    // "What did I do in this sheet" is about the sheet. "What did I spend" isn't about us either, and doesn't match anyway.
    [GeneratedRegex(@"\b(?:in|on|with)\s+(?:this|the)\s+(?:sheet|file|page|document|mail|slide|cell|email|table)\b|\bdid\s+you\s+(?:get|see|hear)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Elsewhere();

    /// Whether this is about what was asked or done before. Then the screen doesn't matter.
    public static bool Asks(string request) => Asking().IsMatch(request) && !Elsewhere().IsMatch(request) || Usually(request);
    public static bool Usually(string request) => Regex.IsMatch(request, @"\bwhat\b.{0,20}\bi\s+(?:usually|often|normally|mostly|always)\b|\bmy\s+habits\b|\bdo\s+i\s+(?:usually|often)\s+(?:do|ask)\b", RegexOptions.IgnoreCase);

    [GeneratedRegex(@"^\W*(?:(?:please|okay|ok|now|can you|could you)[,\s]+)*(?:(?:do|try|run|start|play|open|repeat)\s+)?(?:(?:it|that|this|the\s+same(?:\s+(?:thing|task))?|(?:the|my)\s+(?:last|previous)\s+(?:one|task|thing|request|command))\s*)?(?:again|once\s+more|one\s+more\s+time)\W*(?:please)?\W*$|^\W*(?:please\s+)?(?:repeat|redo|rerun|run|do)\s+(?:(?:the|my)\s+(?:last|previous)\s+(?:one|task|thing|request|command)|the\s+same(?:\s+thing)?)\W*$", RegexOptions.IgnoreCase)]
    private static partial Regex Repeating();

    /// "Do it again": the request that is meant, or null.
    public Turn? Again(string request)
    {
        if (!Repeating().IsMatch(request)) return null;
        lock (gate) return turns.LastOrDefault(t => t.Kind is not ("recall" or "memory" or "dictation" or "reminder") && !Repeating().IsMatch(t.Ask) && DateTime.Now - t.When < TimeSpan.FromHours(24));
    }

    [GeneratedRegex(@"^\W*(?:no|nope|nah|not)\b|^\W*(?:and|also|then|now)\s+(?!open|close|go|start|launch)|\b(?:instead|the\s+same|the\s+other\s+(?:one|file|tab|mail|video)|that\s+one|like\s+(?:before|last\s+time)|as\s+before|you\s+(?:just\s+)?(?:said|did|made|opened|wrote|created|found)|i\s+(?:just\s+)?(?:said|told|asked|meant)|i\s+mean|previous\s+(?:one|file|task)|last\s+time)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Following();

    /// Whether it only makes sense together with what was said just before. `Last` is then not null.
    public bool Follows(string request) => Following().IsMatch(request) && Latest(TimeSpan.FromMinutes(20)) is not null;

    public Turn? Newest { get { lock (gate) return turns.LastOrDefault(t => t.Kind is not ("recall" or "memory" or "dictation")); } }
    public Turn? Latest(TimeSpan within) { lock (gate) return turns.LastOrDefault(t => DateTime.Now - t.When < within && t.Kind is not ("recall" or "memory" or "dictation")); }

    static readonly HashSet<string> Small = ["the", "and", "for", "with", "this", "that", "then", "from", "into", "please", "can", "could", "you", "your", "what", "where", "how", "why", "when", "which", "was", "were", "are", "did", "does", "done", "have", "had", "has", "told", "tell", "ask", "asked", "said", "say", "task", "tasks", "request", "through", "start", "last", "first", "point", "click", "clicked", "open", "opened", "earlier", "before", "today", "yesterday", "week", "remember", "our", "about", "things", "thing", "didn", "not", "all", "any", "just", "now", "the", "there", "them", "they", "want", "wanted", "give", "gave", "make", "made", "list", "show", "previous", "recent", "again", "morning", "afternoon", "times", "many", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday", "few", "really", "already", "actually", "been", "doing", "work", "worked", "conversation", "question", "answer", "command", "job", "step", "steps", "summarise", "summarize", "recap", "repeat"];
    static List<string> Words(string s) => Regex.Matches(s.ToLowerInvariant(), @"[\p{L}\p{N}]{3,}").Select(m => m.Value).Where(w => !Small.Contains(w)).Distinct().ToList();

    /// Requests without a gap of three hours belong to one sitting.
    List<Turn> Sitting()
    {
        var all = turns.Where(t => t.Kind != "recall").ToList();
        int from = all.Count;
        while (from > 0 && (from == all.Count ? DateTime.Now : all[from].When) - all[from - 1].When < TimeSpan.FromHours(3)) from--;
        return from < all.Count ? all[from..] : all.TakeLast(5).ToList();
    }

    /// The requests that a question is about, the oldest first.
    public List<Turn> Pick(string question)
    {
        lock (gate)
        {
            var q = question.ToLowerInvariant();
            var all = turns.Where(t => t.Kind != "recall").ToList();
            IEnumerable<Turn> some = all;
            DateTime now = DateTime.Now, today = now.Date;
            bool timed = true, first = Regex.IsMatch(q, @"\b(at the (start|beginning)|first|initially|originally|to begin with)\b");
            if (q.Contains("yesterday")) some = all.Where(t => t.When.Date == today.AddDays(-1));
            else if (q.Contains("this morning")) some = all.Where(t => t.When.Date == today && t.When.Hour < 12);
            else if (Regex.IsMatch(q, @"\b(today|this (afternoon|evening))\b")) some = all.Where(t => t.When.Date == today);
            else if (q.Contains("last week")) { var monday = today.AddDays(-((int)today.DayOfWeek + 6) % 7); some = all.Where(t => t.When >= monday.AddDays(-7) && t.When < monday); }
            else if (q.Contains("this week")) some = all.Where(t => t.When >= today.AddDays(-((int)today.DayOfWeek + 6) % 7));
            else if (Regex.Match(q, @"\bon (monday|tuesday|wednesday|thursday|friday|saturday|sunday)\b") is { Success: true } d && Enum.TryParse<DayOfWeek>(d.Groups[1].Value, true, out var day)) { int back = ((int)today.DayOfWeek - (int)day + 7) % 7; some = all.Where(t => t.When.Date == today.AddDays(-(back == 0 ? 7 : back))); }
            else timed = false;
            // A name or a thing in the question finds its request, however old it is.
            var words = Words(question);
            if (words.Count > 0)
            {
                int Hits(Turn t) { var s = (t.Ask + " " + t.Answer + " " + string.Join(" ", t.Steps) + " " + t.File + " " + t.App).ToLowerInvariant(); return words.Count(s.Contains); }
                var hits = some.Select(t => (Turn: t, N: Hits(t))).Where(x => x.N > 0).ToList();
                if (hits.Count > 0) { int best = hits.Max(x => x.N); return hits.Where(x => x.N == best).TakeLast(4).Select(x => x.Turn).ToList(); }
            }
            if (timed) return first ? some.Take(1).ToList() : some.TakeLast(8).ToList();
            var now1 = Sitting();
            if (first) return now1.Take(1).ToList();
            if (Regex.IsMatch(q, @"\blast\s+(task|request|question|command|one|thing|step|answer)\b|\bprevious\s+\w+\b(?<!s)|\bjust\b|\bwhy\b")) return now1.TakeLast(q.Contains("why") ? 2 : 1).ToList();
            int n = Regex.Match(q, @"\blast\s+(\d{1,2}|two|three|four|five)\b") is { Success: true } m ? int.TryParse(m.Groups[1].Value, out var x1) ? x1 : Array.IndexOf(["", "", "two", "three", "four", "five"], m.Groups[1].Value) : 6;
            return now1.TakeLast(n).ToList();
        }
    }

    static string At(DateTime t) => t.Date == DateTime.Today ? $"at {t:H:mm}" : t.Date == DateTime.Today.AddDays(-1) ? $"yesterday at {t:H:mm}" : $"on {t:dddd d MMMM} at {t:H:mm}";
    static string Cut(string s, int n) => s.Length > n ? s[..(n - 1)].TrimEnd() + "…" : s;
    static string Ending(Turn t) => t.End switch { "done" => "It worked.", "failed" => "It didn't work.", "stopped" => "You stopped it.", _ => "I wasn't sure whether it worked." };

    /// "I clicked “Save”" from "Clicked “Save”.".
    static string Steps(Turn t, int most)
    {
        // Nobody wants to read a whole web address.
        var s = t.Steps.Select(x => Regex.Replace(x.Trim().TrimEnd('.'), @"https?://(?:www\.)?([^/\s?”]+)[^\s”]*", "$1")).Where(x => x.Length > 0).ToList();
        if (s.Count == 0) return "";
        var shown = s.Take(most).Select(x => char.ToLowerInvariant(x[0]) + x[1..]).ToList();
        return "I " + (shown.Count == 1 ? shown[0] : string.Join(", ", shown.SkipLast(1)) + " and " + shown[^1]) + (s.Count > most ? $", and {s.Count - most} more step{(s.Count - most == 1 ? "" : "s")}" : "") + ".";
    }

    /// Whether the record itself is the answer, so nobody has to wait for a model.
    static bool Plain(string question) => !Regex.IsMatch(question, @"\b(why|how|did\s+you|have\s+you|should|mistake|wrong|correct)\b", RegexOptions.IgnoreCase) || Regex.IsMatch(question, @"\b(what|which)\b.{0,60}\b(did|have)\s+(i|you|we)\b|\bgo\s+(through|over)\b|\blist\b|\brecap\b", RegexOptions.IgnoreCase) && !Regex.IsMatch(question, @"\bwhy\b", RegexOptions.IgnoreCase);

    /// "Why did you click X": a model would make up a reason. The record shows whether X had anything to do with the request.
    static string? Reason(string question, List<Turn> some)
    {
        if (Regex.Match(question, @"\bwhy\s+(?:did|have|were|are)\s+you\s+(?:click|press|open|go|select|choos|pick|type|writ)\w*\s+(?:on\s+|to\s+|in\s+|into\s+)?(?<what>[^.?!,]{2,60})", RegexOptions.IgnoreCase) is not { Success: true } m) return null;
        var words = Words(m.Groups["what"].Value);
        if (words.Count == 0) return null;
        foreach (var t in some.AsEnumerable().Reverse())
        {
            int at = t.Steps.FindIndex(s => words.All(w => s.Contains(w, StringComparison.OrdinalIgnoreCase)));
            if (at < 0) continue;
            var step = t.Steps[at].TrimEnd('.');
            // Only for something with a name. "Pressed enter" means nothing without the steps around it.
            if (!Regex.Match(step, "“([^”]+)”").Value.Contains(words[0], StringComparison.OrdinalIgnoreCase)) return null;
            var did = $"I {char.ToLowerInvariant(step[0])}{step[1..]}, step {at + 1} of “{Cut(t.Ask, 140)}”";
            if (words.Any(w => t.Ask.Contains(w, StringComparison.OrdinalIgnoreCase))) return $"{did}, because you asked for it there.";
            // Ordinary controls help with many things. About those the model may say something.
            if (Regex.IsMatch(step, @"\b(search|address|menu|play|next|back|ok|okay|save|home|new|more|open|close|continue|filter|inbox|file|settings)\b", RegexOptions.IgnoreCase) && !step.StartsWith("Open", StringComparison.OrdinalIgnoreCase)) return null;
            return $"{did}. It has nothing to do with what you asked for, so it was most likely a mistake: I picked the wrong thing on the screen.{(t.End == "done" ? "" : " " + Ending(t))}";
        }
        // Asked about something that isn't there, a model agrees that it did it.
        var what = m.Groups["what"].Value.Trim();
        if (!Regex.IsMatch(what, @"\b(wrong|button|link|tab|window|browser|app|page|that|this|it|there|here|other|another|random|something|new|instead|twice|again|so)\b", RegexOptions.IgnoreCase)
            && !some.Any(t => words.Any(w => (t.Ask + " " + string.Join(" ", t.Steps)).Contains(w, StringComparison.OrdinalIgnoreCase)))) return $"My record has no step with “{what}”, so I can't say why.";
        return null;
    }

    /// The answer in words, without a model. Null if the question needs one. `always` is for when there is none.
    public string? Tell(string question, bool always = false)
    {
        var some = Pick(question);
        if (some.Count == 0) return "I have nothing noted about that. I keep requests for 30 days, from the time when this was switched on.";
        if (Reason(question, some) is { } why) return why;
        if (!always && !Plain(question)) return null;
        if (some.Count == 1)
        {
            var t = some[0];
            var steps = Steps(t, 5);
            // The answer often only repeats the steps.
            var said = t.Answer.Length > 0 && !t.Steps.Any(x => t.Answer.Contains(x.TrimEnd('.'), StringComparison.OrdinalIgnoreCase)) ? (steps.Length > 0 ? " Then I said: " : " I said: ") + "“" + Cut(t.Answer, 220).TrimEnd('.') + "”." : "";
            return $"{char.ToUpper(At(t.When)[0])}{At(t.When)[1..]} you asked: “{Cut(t.Ask, 200)}”. {steps}{(t.File is null || steps.Contains(t.File) ? "" : $" The file is {t.File}.")}{said}{(t.End == "done" && steps.Length + said.Length > 0 ? "" : " " + Ending(t))}".Replace("  ", " ").Replace("”. .", "”.");
        }
        return $"You asked for {some.Count} things:\n" + string.Join("\n", some.Select((t, i) => $"{i + 1}. {char.ToUpper(At(t.When)[0])}{At(t.When)[1..]}: “{Cut(t.Ask, 110)}” {(t.End switch { "done" => "– done", "failed" => "– didn't work", "stopped" => "– you stopped it", _ => "– not sure if it worked" })}{(t.File is null ? "" : $" ({t.File})")}"));
    }

    /// The same for a model, in few words.
    public static string Lines(IEnumerable<Turn> some, int each = 420) => string.Concat(some.Select(t =>
    {
        var s = $"- {At(t.When)} the user asked: “{Cut(t.Ask, 180)}”{(t.App.Length > 0 ? $" in {t.App}" : "")}. ";
        if (t.Steps.Count > 0) s += "You did: " + string.Join(" ", t.Steps.Take(8).Select(x => Cut(x, 90))) + " ";
        if (t.File is not null) s += $"File: {t.File}. ";
        return Cut(s + $"Result: {t.End}. {Cut(t.Answer, 200)}", each) + "\n";
    }));

    [GeneratedRegex(@"\b(it|that|this|those|these|them|same|again|last|previous|earlier|before|the file|the one|there|also|too|instead)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Pointing();

    /// The last exchanges for the model, if this request may mean one of them. Short, because reading takes time.
    public string Before(string request, bool question = false)
    {
        bool points = Pointing().IsMatch(request);
        // A question in the middle of a talk often goes on from the last answer without saying so.
        if (!points && !(question && Latest(TimeSpan.FromMinutes(10)) is not null)) return "";
        List<Turn> last;
        lock (gate) last = turns.Where(t => DateTime.Now - t.When < TimeSpan.FromHours(points ? 12 : 1) && t.Kind is not ("memory" or "dictation")).TakeLast(points ? 3 : 2).ToList();
        return last.Count == 0 ? "" : "The conversation before this, the newest last:\n" + Lines(last, points ? 300 : 220);
    }

    /// What may go to ChatGPT again after its conversation was cleared: only what it did itself.
    public string BeforeWith(string engine, string request)
    {
        if (!Pointing().IsMatch(request) && !Asks(request)) return "";
        List<Turn> last;
        lock (gate) last = turns.Where(t => t.Engine == engine && DateTime.Now - t.When < TimeSpan.FromHours(12)).TakeLast(4).ToList();
        return last.Count == 0 ? "" : "Earlier in this conversation:\n" + Lines(last, 300);
    }
}

/// Counts what comes up again and again, and the parts of it. Stays longer than the history.
static partial class Habits
{
    static readonly Dictionary<string, string> Files = new() { ["financial_model"] = "financial models", ["budget"] = "budgets", ["loan"] = "loan schedules", ["table"] = "tables and trackers", ["document"] = "documents", ["slides"] = "slides", ["email"] = "emails" };

    static string Plain(string s) => Regex.Replace(Regex.Replace(s.Trim().TrimEnd('.', '!', '?'), @"^(?:(?:please|can you|could you|okay|ok|hey|now|then|and)[, ]+)+", "", RegexOptions.IgnoreCase), @"\s+", " ");

    /// The parts of one request that could be a habit.
    public static List<(string Kind, string What)> In(Turn t)
    {
        var found = new List<(string, string)>();
        if (t.End is not ("done" or "unsure") || t.Kind is "recall" or "memory" or "reminder" or "dictation" or "question") return found;
        if (t.Kind != "routine" && !Files.ContainsKey(t.Kind))
            foreach (var part in Routine.Parts(t.Ask))
            {
                var p = Plain(part);
                // A long sentence is never said the same way twice.
                if (p.Length < 4 || p.Split(' ').Length > 9) continue;
                found.Add(("do", p));
                if (Memory.PeopleIn(part) is { Count: > 0 } people) { foreach (var n in people) p = Regex.Replace(p, @"\b" + Regex.Escape(n) + @"\b", "someone", RegexOptions.IgnoreCase); found.Add(("shape", p)); }
            }
        if (Files.TryGetValue(t.Kind, out var files)) found.Add(("make", files));
        if (t.App.Length > 0 && !t.App.Equals("explorer", StringComparison.OrdinalIgnoreCase)) found.Add(("app", Apps.Called(t.App)));
        if (Web.Find(t.Ask) is { } web) found.Add(("site", web.Site));
        return found.Distinct().ToList();
    }

    public static void Count(List<Habit> all, Turn t, Turn? before)
    {
        void One(string kind, string what, string? then = null)
        {
            var h = all.FirstOrDefault(x => x.Kind == kind && x.What.Equals(what, StringComparison.OrdinalIgnoreCase) && string.Equals(x.Then, then, StringComparison.OrdinalIgnoreCase));
            if (h is null) all.Add(h = new() { Kind = kind, What = what, Then = then, First = t.When, Last = t.When.AddDays(-1) });
            h.Times++;
            // Speech writes "youtube" on one day and "YouTube" on another.
            if (what.Count(char.IsUpper) > h.What.Count(char.IsUpper)) h.What = what;
            if (h.Last.Date != t.When.Date) h.Days++;
            h.Last = t.When;
        }
        var now = In(t);
        foreach (var (kind, what) in now) One(kind, what);
        // One request soon after another, on several days, could be one routine.
        if (before is not null && t.When - before.When < TimeSpan.FromMinutes(10) && now.FirstOrDefault(x => x.Kind == "do").What is { } b && In(before).LastOrDefault(x => x.Kind == "do").What is { } a && !a.Equals(b, StringComparison.OrdinalIgnoreCase)) One("pair", a, b);
        // What came up once and not again in a month wasn't a habit.
        if (all.Count > 250) { all.RemoveAll(h => !h.Often && h.Last < t.When.AddDays(-30)); if (all.Count > 400) foreach (var h in all.Where(h => !h.Often).OrderBy(h => h.Last).Take(all.Count - 300).ToList()) all.Remove(h); }
    }

    public static string Say(Habit h) => h.Kind switch { "app" => $"Work in {h.What}", "make" => $"Make {h.What}", "site" => $"Search on {h.What}", "pair" => $"{Up(h.What)}, then {h.Then}", _ => Up(h.What) };
    static string Up(string s) => s.Length > 0 ? char.ToUpper(s[0]) + s[1..] : s;
}
