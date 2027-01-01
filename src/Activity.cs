using System.IO;
using System.Text;
using System.Text.Json;

namespace Airhand;

/// One finished request. Seconds is the whole time, from the key going up to the end.
sealed record Entry(DateTime When, string Request, string Title, string Kind, string Engine, string State, string Note, bool Spoken, string App, double Seconds, List<Part> Parts, List<string> Notes)
{
    public double Of(string kind) => Parts.Where(p => p.Kind == kind).Sum(p => p.Seconds);
    /// Without the time that it waited for the person or for other tasks.
    public double Busy => Math.Max(0, Seconds - Of("wait"));
    /// The models that worked on it. Sorting a request counts too, but the one that did the task comes first.
    public string Model => Parts.Where(p => p.Kind == "model").GroupBy(p => p.Name).OrderByDescending(g => g.Sum(p => p.Seconds)).FirstOrDefault()?.Key ?? "";
}

sealed record ModelLine(string Name, int Tasks, int Done, int Answers, double PerAnswer, double ReadSpeed, double WriteSpeed, long Tokens, double Seconds);
sealed record ToolLine(string Name, int Times, int Failed, double Average, double Seconds);
sealed record DayLine(DateTime Day, int Done, int Failed, int Stopped, int Unsure = 0);

/// The numbers of the performance page.
sealed record Figures(int Tasks, int Done, int Failed, double Median, Dictionary<string, double> Time, List<ModelLine> Models, List<ToolLine> Tools, List<DayLine> Days, int Unsure = 0)
{
    public static Figures Of(IReadOnlyList<Entry> all)
    {
        var seconds = all.Where(e => e.State == "Done").Select(e => e.Busy).Order().ToList();
        var parts = all.SelectMany(e => e.Parts).ToList();
        var models = all.SelectMany(e => e.Parts.Where(p => p.Kind == "model").Select(p => (Entry: e, Part: p))).GroupBy(x => x.Part.Name).Select(g =>
        {
            // Loading isn't answering.
            var answers = g.Where(x => x.Part.Wrote > 0 || x.Part.Note != "loading").Select(x => x.Part).ToList();
            var tasks = g.Select(x => x.Entry).Distinct().ToList();
            double read = answers.Sum(p => p.ReadSeconds), wrote = answers.Sum(p => p.WroteSeconds);
            return new ModelLine(g.Key, tasks.Count, tasks.Count(t => t.State == "Done"), answers.Count, answers.Count == 0 ? 0 : answers.Average(p => p.Seconds),
                read > 0 ? answers.Where(p => p.ReadSeconds > 0).Sum(p => p.Read) / read : 0, wrote > 0 ? answers.Where(p => p.WroteSeconds > 0).Sum(p => p.Wrote) / wrote : 0, answers.Sum(p => (long)p.Read + p.Wrote), g.Sum(x => x.Part.Seconds));
        }).OrderByDescending(m => m.Seconds).ToList();
        var tools = parts.Where(p => p.Kind == "tool").GroupBy(p => p.Name).Select(g => new ToolLine(g.Key, g.Count(), g.Count(p => p.Failed), g.Average(p => p.Seconds), g.Sum(p => p.Seconds))).OrderByDescending(t => t.Seconds).ToList();
        var days = all.GroupBy(e => e.When.Date).OrderBy(g => g.Key).Select(g => new DayLine(g.Key, g.Count(e => e.State == "Done"), g.Count(e => e.State == "Failed"), g.Count(e => e.State == "Cancelled"), g.Count(e => e.State == "Unsure"))).ToList();
        // A day without requests is a gap in the chart, not left out. Two weeks fit.
        if (days.Count > 0) days = Enumerable.Range(0, Math.Min(14, (days[^1].Day - days[0].Day).Days + 1)).Select(i => days[^1].Day.AddDays(-i)).Reverse().Select(d => days.FirstOrDefault(x => x.Day == d) ?? new(d, 0, 0, 0)).ToList();
        return new(all.Count, all.Count(e => e.State == "Done"), all.Count(e => e.State == "Failed"), seconds.Count == 0 ? 0 : seconds[seconds.Count / 2],
            new[] { "speech", "model", "tool", "wait" }.ToDictionary(k => k, k => parts.Where(p => p.Kind == k).Sum(p => p.Seconds)), models, tools, days, all.Count(e => e.State == "Unsure"));
    }
}

/// What was done, one line for each request. Only on this computer, and only if the person wants it.
static class Activity
{
    public static string Place { get; internal set; } = Path.Combine(Product.Local, "activity.jsonl");
    const long Most = 4_000_000;
    static readonly object gate = new();

    public static bool On { get; set; }
    public static event Action? Changed;

    public static void Add(Entry e)
    {
        if (!On) return;
        try
        {
            lock (gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Place)!);
                // The older half goes when it gets big.
                if (new FileInfo(Place) is { Exists: true, Length: > Most }) { var all = File.ReadAllLines(Place); File.WriteAllLines(Place, all[(all.Length / 2)..], new UTF8Encoding(false)); }
                File.AppendAllText(Place, JsonSerializer.Serialize(e) + "\n", new UTF8Encoding(false));
            }
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
        Changed?.Invoke();
    }

    /// Newest first.
    public static List<Entry> Load()
    {
        var all = new List<Entry>();
        try
        {
            string[] lines;
            lock (gate) lines = File.Exists(Place) ? File.ReadAllLines(Place) : [];
            foreach (var l in lines) try { if (JsonSerializer.Deserialize<Entry>(l) is { Parts: not null } e) all.Add(e); } catch (JsonException) { }
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
        all.Reverse();
        return all;
    }

    public static void Clear() { try { lock (gate) File.Delete(Place); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } Changed?.Invoke(); }
}
