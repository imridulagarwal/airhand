using System.IO;
using System.Text;

namespace Airhand;

/// What was asked, what came back and how long each part took. Only on this computer, and only if the person wants it.
static class Diary
{
    public static string Place { get; internal set; } = Path.Combine(Product.Local, "requests.log");
    const long Most = 1_000_000;
    static readonly object gate = new();

    public static bool On { get; set; }

    public static void Note(string what)
    {
        if (!On) return;
        try
        {
            lock (gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Place)!);
                // The older half goes when it gets big.
                if (new FileInfo(Place) is { Exists: true, Length: > Most }) { var all = File.ReadAllLines(Place); File.WriteAllLines(Place, all[(all.Length / 2)..], new UTF8Encoding(false)); }
                File.AppendAllText(Place, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.f}  {what.ReplaceLineEndings(" ")}\n", new UTF8Encoding(false));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public static void Clear() { try { lock (gate) File.Delete(Place); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
}