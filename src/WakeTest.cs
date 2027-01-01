using System.Diagnostics;
using System.IO;
using System.Text;

namespace Airhand;

static partial class SelfTest
{
    /// Plays recordings into the wake word, as if they came from the microphone. Names that start with "yes" must wake it, the others must not.
    public static async Task WakeAsync(string output, string[] files)
    {
        try
        {
            Check("Wake word: this Windows can do it", Wake.Available);
            var tried = new List<string>();
            byte[]? heard = null;
            var clock = Stopwatch.StartNew();
            using var wake = new Wake();
            Log.AppendLine($"      ready in {clock.ElapsedMilliseconds} ms");
            wake.Tried += (rule, sure) => { lock (tried) tried.Add($"{rule} {sure:0.00}"); };
            wake.Heard += s => heard = s;
            using var voice = files.Any(f => Path.GetFileName(f).StartsWith("yes")) ? new Voice() : null;
            foreach (var f in files)
            {
                var sound = (await File.ReadAllBytesAsync(f))[44..];
                heard = null;
                lock (tried) tried.Clear();
                clock.Restart();
                // Faster than real time is fine for the recogniser. A second of silence follows, as in a room.
                wake.Put(new byte[16000]);
                wake.Put(sound);
                wake.Put(new byte[32000]);
                for (int i = 0; i < 30 && heard is null; i++) await Task.Delay(100);
                long took = clock.ElapsedMilliseconds;
                bool want = Path.GetFileName(f).StartsWith("yes");
                string more;
                lock (tried) more = string.Join(", ", tried);
                if (tried.Count == 0) more = "nothing came; " + wake.State;
                if (want && heard is not null)
                {
                    clock.Restart();
                    voice!.Calling = true;
                    var text = await voice!.RecognizeAsync(heard, CancellationToken.None);
                    more += $"; then {clock.ElapsedMilliseconds} ms: “{text}” → {(text is null ? "nothing" : Wake.After(text) is { } rest ? $"“{rest}”" : "not the phrase")}";
                }
                Check($"Wake word, {Path.GetFileNameWithoutExtension(f)}", heard is not null == want, $"{took} ms: {more}");
            }
        }
        catch (Exception e) { Check("Wake word", false, e.ToString()); }
        await File.WriteAllTextAsync(output, Log.ToString(), new UTF8Encoding(false));
    }
}
