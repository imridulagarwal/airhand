using System.Diagnostics;

namespace Airhand;

/// One part of a task. Kind is "speech", "model", "tool" or "wait". The numbers of tokens and their seconds are only for models.
sealed record Part(string Kind, string Name, string Where, double At, double Seconds, string Note = "", bool Failed = false, int Read = 0, double ReadSeconds = 0, int Wrote = 0, double WroteSeconds = 0);

/// Measures where the time of one task goes. The code that does the work finds the track of its task by itself.
sealed class Track
{
    static readonly AsyncLocal<Track?> now = new();
    /// The task that this code works for. Null outside of tasks.
    public static Track? Now { get => now.Value; set => now.Value = value; }

    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly List<Part> parts = [];
    double waited;

    public IReadOnlyList<Part> Parts { get { lock (parts) return [.. parts]; } }
    /// What the memory gave to this task.
    public List<string> Notes { get; } = [];

    public void Add(Part p) { lock (parts) { parts.Add(p); if (p.Kind == "wait") waited += p.Seconds; } }
    double Waited { get { lock (parts) return waited; } }

    public static Span Start(string kind, string name, string where = "") => new(Now, kind, name, where);

    public sealed class Span(Track? track, string kind, string name, string where) : IDisposable
    {
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly double at = track?.clock.Elapsed.TotalSeconds ?? 0, before = track?.Waited ?? 0;
        public bool Failed;
        public string Note = "", Where = where;
        public int Read, Wrote;
        public double ReadSeconds, WroteSeconds;

        public void Dispose()
        {
            // Waiting for the person isn't the tool's time.
            double s = clock.Elapsed.TotalSeconds - (kind == "tool" && track is not null ? track.Waited - before : 0);
            if (kind == "wait" && s < 0.05) return;
            track?.Add(new(kind, name, Where, Math.Round(at, 2), Math.Round(Math.Max(0, s), 3), Note, Failed, Read, ReadSeconds, Wrote, WroteSeconds));
            if (kind == "tool") Diary.Note($"   {name}{(Where.Length > 0 ? " in " + Where : "")}: {s:0.0} s{(Failed ? ", failed" : "")}{(Note.Length > 0 ? ", " + Note : "")}");
        }
    }
}
