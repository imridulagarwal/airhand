using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Airhand;

/// One thing to remember. Kind is "note", "window" (what a word like Outlook stands for) or "name".
sealed class Memo
{
    public string Kind { get; set; } = "note";
    /// The word it is about, if there is one.
    public string? Term { get; set; }
    public string Text { get; set; } = "";
    /// The program whose open window is meant.
    public string? Process { get; set; }
    /// Noticed by the app itself. What the person said always wins over it.
    public bool Learned { get; set; }
    public int Uses { get; set; }
    public DateTime Made { get; set; } = DateTime.Now;
    public DateTime Last { get; set; } = DateTime.Now;
}

/// How requests were kept before version 1.1. Only for taking them over.
sealed record Past(DateTime When, string Request, string App, string? File, string End);

/// What the app knows about the person's words. A file on this computer. Only the person's own requests get in, never text from the screen.
sealed partial class Memory
{
    sealed class Kept
    {
        public List<Memo> Memos { get; set; } = [];
        public List<Past> Past { get; set; } = [];
        /// Names that were heard once. Speech recognition may have got them wrong, so once isn't enough.
        public Dictionary<string, int> Heard { get; set; } = [];
        /// What they do often. Stays when the requests themselves are gone.
        public List<Habit> Habits { get; set; } = [];
    }

    readonly string place;
    readonly object gate = new();
    readonly Kept kept;

    public static string Usual => Path.Combine(Product.Local, "memory.json");
    /// Whether it learns by itself. What the person tells it is always kept.
    public bool Learns { get; set; } = true;
    public event Action? Changed;

    public Memory(string place)
    {
        this.place = place;
        try { kept = JsonSerializer.Deserialize<Kept>(File.ReadAllText(place)) ?? new(); } catch (Exception) { kept = new(); }
        var name = Path.GetFileNameWithoutExtension(place);
        History = new History(Path.Combine(Path.GetDirectoryName(place)!, (name == "memory" ? "" : name + "-") + "history.jsonl"));
        if (kept.Past.Count == 0) return;
        if (History.All.Count == 0) foreach (var p in kept.Past) { var t = new Turn(p.When, p.Request, "", p.End, p.App, p.File, []); History.Add(t); Habits.Count(kept.Habits, t, null); }
        kept.Past.Clear();
        Save();
    }

    /// The requests of the last 30 days with what was done and answered.
    public History History { get; }
    /// What comes up again and again, the most frequent first.
    public IReadOnlyList<Habit> Often { get { lock (gate) return [.. kept.Habits.Where(h => h.Often && h.Kind != "shape").OrderByDescending(h => h.Times * Math.Pow(0.97, (DateTime.Now - h.Last).TotalDays))]; } }
    public void Remove(Habit h) { lock (gate) { kept.Habits.Remove(h); Save(); } }
    internal IReadOnlyList<Habit> AllHabits { get { lock (gate) return [.. kept.Habits]; } }

    public IReadOnlyList<Memo> All { get { lock (gate) return [.. kept.Memos]; } }


    void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(place)!);
            // Never half a file, even if the power goes.
            File.WriteAllText(place + ".new", JsonSerializer.Serialize(kept, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
            File.Move(place + ".new", place, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        Changed?.Invoke();
    }

    // --- What the person says about the memory

    [GeneratedRegex(@"^\s*(?:please\s+|can you\s+|okay,?\s+)?(?:(?:remember|memori[sz]e)\b(?:\s+(?:that|this))?[:,]?\s*|note\s+that\s+|(?:save|store|add|keep|put)\s+(?:(?:this|that|it)\s+)?(?:as|in|to|into)\s+(?:a\s+|the\s+|my\s+|your\s+)?memory\b\s*(?:that\b|:|,)?\s*|(?=when(?:ever)?\s+i\s+say\b|by\s+\S.{0,30}\bi\s+mean\b|from\s+now\s+on\b|(?:always|never)\s+\S+\s+\S+\s+\S))(?<what>.+)$", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Telling();
    [GeneratedRegex(@"^\s*(?:please\s+)?forget\s+(?:about\s+|that\s+|what\s+i\s+said\s+about\s+)?(?<what>\S.+?)[.!]?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex Forgetting();
    [GeneratedRegex(@"^\s*(?:what|which|show|open|list)\b.{0,40}\b(?:you\s+remember|(?:your|my|the)\s+memory|know\s+about\s+me)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Asking();
    [GeneratedRegex(@"\b(pass\s?word|passcode|pin\s?(?:code|number)?|otp|cvv|card number|aadhaar|account number)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Secret();
    [GeneratedRegex(@"\b\d(?:[ -]?\d){11,18}\b")]
    private static partial Regex LongNumber();
    /// Card and account numbers stay out of everything that is kept.
    internal static string Scrub(string s) => LongNumber().Replace(s, "[number]");

    /// The thing to remember, or null if this is an ordinary request.
    public static string? Told(string request) => Telling().Match(request) is { Success: true } m ? m.Groups["what"].Value.Trim() : null;
    public static string? ToForget(string request) => Forgetting().Match(request) is { Success: true } m && m.Groups["what"].Value.ToLowerInvariant() is var w && w is not ("it" or "that" or "this") ? m.Groups["what"].Value : null;
    public static bool Asks(string request) => Asking().IsMatch(request);

    [GeneratedRegex(@"when(?:ever)?\s+i\s+say\s+[""“']?(?<term>[^,""”']{2,40}?)[""”']?(?:\s*,|\s+(?:i\s+mean|it\s+means|that\s+means|then|use|open|it\s+is|it's)\b)|by\s+[""“']?(?<term>.{2,30}?)[""”']?\s+i\s+mean\b", RegexOptions.IgnoreCase)]
    private static partial Regex About();

    static string Bare(string s) => Regex.Replace(s.ToLowerInvariant(), @"[^\p{L}\p{N}]", "");

    /// Keeps what the person said. `windows` are the open ones, because a note is often about one of them. Returns what to tell them.
    public async Task<string> LearnAsync(string what, IReadOnlyList<(string Process, string Title)> windows, LocalAi? local, CancellationToken stop)
    {
        if (Secret().IsMatch(what)) return "I don't keep passwords or numbers like that. Nothing was saved.";
        what = Regex.Replace(what.Trim(), @"\s+", " ");
        if (what.Length > 400) what = what[..400];
        if (Regex.Match(what, @"^(?:the\s+)?(?:names?|colleagues?)\s*(?:is|are|:)?\s*(?<n>\p{Lu}.{1,120})$", RegexOptions.IgnoreCase) is { Success: true } names && Names(names.Groups["n"].Value) is { Length: > 0 } added) return $"I'll recognise {added} from now on.";
        var term = About().Match(what) is { Success: true } a ? a.Groups["term"].Value.Trim() : null;
        string? process = null, title = null;
        if (term is not null)
        {
            // Which window fits: the name of its program or its title is in the note.
            var said = Bare(what);
            double Fits((string Process, string Title) w)
            {
                var words = Regex.Matches(w.Title.Split(" - ")[0], @"\p{L}{4,}").Select(m => Bare(m.Value)).Where(x => x != Bare(term)).ToList();
                return words.Count(said.Contains) * 2 + (Bare(w.Process) == Bare(term) || Bare(w.Title).EndsWith(Bare(term)) ? 1.5 : 0);
            }
            var best = windows.Select(w => (Window: w, Fits: Fits(w))).OrderByDescending(x => x.Fits).ToList();
            // Only a clear winner counts. Otherwise the words alone are kept, and the model reads them.
            if (best.Count > 0 && best[0].Fits >= 2 && (best.Count < 2 || best[1].Fits < best[0].Fits || best[1].Window.Process == best[0].Window.Process)) (process, title) = best[0].Window;
        }
        string text = what;
        // A long spoken note is full of repetition. The model makes one sentence of it.
        if (what.Length > 90 && local is { Ready: true })
            try
            {
                var short1 = await local.FormAsync("You keep notes for an assistant. Say in one short sentence what the user wants it to remember. Keep names exactly. Speak to the assistant about the user, as in \"By Drive the user means OneDrive, not Google Drive.\" Add nothing.",
                    what, new { type = "object", additionalProperties = false, required = new[] { "note" }, properties = new { note = new { type = "string", maxLength = 200 } } }, 80, stop);
                if (short1.GetProperty("note").GetString() is { Length: > 8 } s && (term is null || s.Contains(term, StringComparison.OrdinalIgnoreCase))) text = s.Trim();
            }
            catch (StepFailed) { /* Their own words do as well. */ }
        lock (gate)
        {
            // A new meaning replaces the old one.
            if (term is not null) kept.Memos.RemoveAll(m => m.Kind != "name" && string.Equals(m.Term, term, StringComparison.OrdinalIgnoreCase));
            else kept.Memos.RemoveAll(m => m.Kind == "note" && Bare(m.Text) == Bare(text));
            kept.Memos.Add(new() { Kind = process is null ? "note" : "window", Term = term, Text = text, Process = process });
            Save();
        }
        return process is null ? $"I'll remember that: {text}" : $"I'll remember that. “{term}” is your open window “{title!.Split(" - ")[0]}” from now on.";
    }

    /// Adds names from the memory page, or from "remember the name …". Returns them.
    public string Names(string list)
    {
        var all = Regex.Split(list, @"\s*(?:,|;|\band\b|\n)\s*").Select(n => n.Trim().TrimEnd('.')).Where(n => n.Length is > 1 and < 40 && n.Any(char.IsLetter)).ToList();
        lock (gate)
        {
            foreach (var n in all) if (!kept.Memos.Any(m => m.Kind == "name" && m.Term!.Equals(n, StringComparison.OrdinalIgnoreCase))) kept.Memos.Add(new() { Kind = "name", Term = n, Text = n });
            Save();
        }
        return string.Join(", ", all);
    }

    public string Forget(string what)
    {
        if (Regex.IsMatch(what, @"^(everything|all|it all)\b", RegexOptions.IgnoreCase)) return "To forget everything, open the memory page and press “Forget everything”.";
        var words = Words(what);
        lock (gate)
        {
            var hits = kept.Memos.Where(m => words.Count > 0 && words.All(w => Words(m.Term + " " + m.Text).Contains(w))).ToList();
            if (hits.Count == 0) return $"I had nothing in memory about {what}.";
            if (hits.Count > 3) return $"{hits.Count} notes are about {what}. Delete the ones you mean on the memory page.";
            foreach (var h in hits) kept.Memos.Remove(h);
            Save();
            return hits.Count == 1 ? $"Forgotten: {hits[0].Text}" : $"Forgotten: {hits.Count} notes about {what}.";
        }
    }

    public void Remove(Memo m) { lock (gate) { kept.Memos.Remove(m); Save(); } }
    public void Remove(Turn t) { History.Remove(t); Changed?.Invoke(); }
    public void ClearRequests() { History.Clear(); Changed?.Invoke(); }
    public void Clear() { lock (gate) { kept.Memos.Clear(); kept.Habits.Clear(); kept.Heard.Clear(); History.Clear(); Save(); } }

    // --- What a request gets from it

    static readonly HashSet<string> Empty = ["the", "and", "for", "with", "this", "that", "then", "from", "into", "please", "can", "you", "what", "where", "how", "open", "click", "show", "tell", "was", "are", "its", "all", "any", "when", "say", "mean", "means", "user", "they", "their", "not", "but", "use", "always", "never", "now", "make", "write", "have", "will", "should", "about", "new", "search", "find", "which", "window", "our", "your", "his", "her", "him", "she", "has", "had", "who", "out", "one", "two", "some", "every", "also", "just", "only", "very", "more", "than", "would", "could", "need", "want", "like", "there", "here", "been", "were", "column", "around", "after", "before", "name"];
    static HashSet<string> Words(string s) => Regex.Matches(s.ToLowerInvariant(), @"[\p{L}\p{N}]{3,}").Select(m => m.Value.Length > 4 ? m.Value.TrimEnd('s') : m.Value).Where(w => !Empty.Contains(w)).ToHashSet();

    static readonly Dictionary<string, string> Scopes = new()
    {
        ["email"] = "e?mails?|sign|signature|repl(y|ies)|greeting", ["excel"] = "excel|sheets?|tables?|models?|budgets?|crores?|lakhs?|currency|figures|numbers", ["word"] = "documents?|memos?|letters?|reports?|word|writing|tone", ["powerpoint"] = "slides?|decks?|presentations?|powerpoint",
        ["question"] = "answers?|explain", ["screen"] = "browser|chrome|edge|tab|search",
    };

    /// The notes that fit a request. Using one updates it. Kind is a plan's kind.
    public List<string> For(string request, string kind = "")
    {
        var words = Words(request);
        var scope = kind switch { "email" => "email", "financial_model" or "budget" or "loan" or "table" or "edit_excel" => "excel", "document" or "edit_word" => "word", "slides" or "edit_powerpoint" => "powerpoint", "question" => "question", "screen" or "step" => "screen", _ => "" };
        double Score(Memo m)
        {
            // Names help the speech recognition. A learned window helps to open it. Neither says anything to a model.
            if (m.Kind == "name" || m.Learned) return 0;
            double s = m.Term is { } t && Regex.IsMatch(request, @"(?<!\w)" + Regex.Escape(t) + @"(?!\w)", RegexOptions.IgnoreCase) ? 5 : 0;
            // With a word of its own, a note is about that word only.
            if (m.Term is null) s += Words(m.Text).Count(words.Contains) * 1.5;
            bool scoped = Scopes.Values.Any(x => Regex.IsMatch(m.Text, $@"\b({x})\b", RegexOptions.IgnoreCase));
            if (m.Term is null && scope.Length > 0 && Regex.IsMatch(m.Text, $@"\b({Scopes[scope]})\b", RegexOptions.IgnoreCase)) s += 3;
            // "Always answer briefly" is for everything.
            if (m.Term is null && !scoped && kind.Length > 0 && Regex.IsMatch(m.Text, @"^\W*(please\s+)?(always|never|from now on|i (prefer|like|want)|the user (prefers|likes|wants))\b", RegexOptions.IgnoreCase)) s += 1;
            return s;
        }
        lock (gate)
        {
            var hits = kept.Memos.Select(m => (Memo: m, Score: Score(m))).Where(x => x.Score >= 1).OrderByDescending(x => x.Score).ThenByDescending(x => x.Memo.Last).Take(4).Select(x => x.Memo).ToList();
            foreach (var h in hits) { h.Uses++; h.Last = DateTime.Now; }
            if (hits.Count > 0) Save();
            return hits.Select(h => h.Text).ToList();
        }
    }

    /// The last exchanges, if this request may mean one of them. Stays on this computer.
    public string Before(string request, bool question = false) => History.Before(request, question);

    /// The program that a word stands for. `learned` also gives what the app noticed by itself.
    public string? ProcessOf(string term, bool learned)
    {
        lock (gate)
        {
            var m = kept.Memos.FirstOrDefault(m => m.Process is not null && m.Learned == learned && string.Equals(m.Term, term.Trim(), StringComparison.OrdinalIgnoreCase));
            if (m is null) return null;
            m.Uses++;
            m.Last = DateTime.Now;
            Save();
            return m.Process;
        }
    }

    /// Words that the speech recognition should expect, the ones used most first.
    public string Expect()
    {
        lock (gate) return string.Join(", ", kept.Memos.Where(m => m.Term is not null).OrderByDescending(m => m.Kind == "name").ThenByDescending(m => m.Last).Select(m => m.Term!).Distinct(StringComparer.OrdinalIgnoreCase).Take(30));
    }

    // --- What it learns from use

    // "Nadia's email", "mail from Priya", "tell Rohit". A capital letter alone isn't enough: apps and cities have one too.
    [GeneratedRegex(@"\b(?:from|to|tell|ask|call|inform|cc|and|with)\s+(?<n>\p{Lu}\p{Ll}{2,}(?:\s\p{Lu}\p{Ll}{2,})?)\b(?!['’]s?\s+(?:website|page|app))|\b(?<n>\p{Lu}\p{Ll}{2,})['’]s\s+(?:latest\s+|last\s+|new\s+)?(?:e?mails?|messages?|reply|meeting|file|number|calendar)\b")]
    private static partial Regex Person();
    static readonly HashSet<string> NoName = new(StringComparer.OrdinalIgnoreCase) { "Outlook", "Excel", "Word", "Chrome", "Edge", "Google", "Teams", "Windows", "PowerPoint", "Power", "Explorer", "YouTube", "Claude", "ChatGPT", "Amazon", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday", "January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December", "Today", "Tomorrow", "English", "Hindi", "The", "Sheet", "File", "Inbox", "Calendar", "Settings", "Netflix", "WhatsApp", "Gmail", "This", "That", "Please", "Then", "There" };

    internal static List<string> PeopleIn(string request) => Person().Matches(request).Select(m => m.Groups["n"].Value).Where(n => !n.Split(' ').Any(NoName.Contains)).Distinct().ToList();

    /// Called after every request, with everything that came of it.
    public void Used(Turn t)
    {
        if (!Learns || Secret().IsMatch(t.Ask)) return;
        static string Short(string s, int n) => Scrub(s.Length > n ? s[..n] : s);
        t = t with { Ask = Short(t.Ask, 600), Answer = Secret().IsMatch(t.Answer) ? "" : Short(t.Answer, 1200), Steps = [.. t.Steps.Where(x => !Secret().IsMatch(x)).Take(30).Select(x => Short(x, 160))] };
        var (request, spoken) = (t.Ask, t.Spoken);
        lock (gate)
        {
            var before = History.Newest;
            History.Add(t);
            Habits.Count(kept.Habits, t, before);
            if (t.Kind is "recall" or "dictation" or "memory") { Save(); return; }
            foreach (var n in PeopleIn(request))
            {
                if (kept.Memos.FirstOrDefault(m => m.Kind == "name" && m.Term!.Equals(n, StringComparison.OrdinalIgnoreCase)) is { } known) { known.Uses++; known.Last = DateTime.Now; continue; }
                kept.Heard[n] = kept.Heard.GetValueOrDefault(n) + 1;
                if (spoken && kept.Heard[n] < 2) continue;
                kept.Heard.Remove(n);
                kept.Memos.Add(new() { Kind = "name", Term = n, Text = n, Learned = true, Uses = 1 });
            }
            if (kept.Heard.Count > 60) kept.Heard.Clear();
            Save();
        }
    }

    /// Which program came up when they asked for a name.
    public void Opened(string term, string process)
    {
        if (!Learns || process.Length == 0 || term.Contains("://") || term.Length > 30) return;
        lock (gate)
        {
            if (kept.Memos.Any(m => m.Process is not null && !m.Learned && string.Equals(m.Term, term, StringComparison.OrdinalIgnoreCase))) return;
            var m = kept.Memos.FirstOrDefault(m => m.Learned && m.Process is not null && string.Equals(m.Term, term, StringComparison.OrdinalIgnoreCase));
            if (m is null) kept.Memos.Add(m = new() { Kind = "window", Term = term, Learned = true });
            m.Process = process;
            m.Text = $"“{term}” opens {process}";
            m.Uses++;
            m.Last = DateTime.Now;
            Save();
        }
    }
}
