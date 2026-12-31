using System.IO;

namespace Airhand;

/// The name people see, and where the app keeps its things. To rename the app, change Name here, and the installer.
static class Product
{
    public const string Name = "Airhand";
    const string Before = "SkydiveWin";

    static readonly string RoamingRoot = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), LocalRoot = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    /// For trying it like a new user: everything goes into this folder, and nothing of the usual copy is touched.
    public static readonly string? Apart = Environment.GetEnvironmentVariable("AIRHAND_HOME") is { Length: > 0 } home ? home : null;
    public static readonly string Roaming = Apart ?? Path.Combine(RoamingRoot, Name), Local = Apart ?? Path.Combine(LocalRoot, Name);

    public static string Version => typeof(Product).Assembly.GetName().Version?.ToString(3) ?? "";

    /// Takes over settings and logs from the time when the app had another name.
    public static void MoveIn()
    {
        if (Apart is not null) return;
        foreach (var root in new[] { RoamingRoot, LocalRoot })
        {
            string old = Path.Combine(root, Before), now = Path.Combine(root, Name);
            if (!Directory.Exists(old)) continue;
            if (Directory.Exists(now))
            {
                // Only what isn't there yet. Newer files stay.
                foreach (var f in Directory.EnumerateFiles(old)) if (Path.Combine(now, Path.GetFileName(f)) is var to && !File.Exists(to)) try { File.Move(f, to); } catch (Exception) { }
                continue;
            }
            try { Directory.Move(old, now); }
            catch (Exception)
            {
                // Something has a file open. A copy does as well.
                try { Directory.CreateDirectory(now); foreach (var f in Directory.EnumerateFiles(old)) File.Copy(f, Path.Combine(now, Path.GetFileName(f)), false); } catch (Exception) { }
            }
        }
    }
}
