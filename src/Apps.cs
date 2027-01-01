using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace Airhand;

/// Opens apps by the name they have in the Start menu, plus web addresses and folders.
static class Apps
{
    static readonly Lazy<Task<List<(string Name, string Id)>>> Installed = new(() =>
    {
        // The shell objects need a thread of this kind.
        var done = new TaskCompletionSource<List<(string, string)>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var t = new Thread(() =>
        {
            var list = new List<(string, string)>();
            try
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
                foreach (dynamic item in shell.NameSpace("shell:AppsFolder").Items()) list.Add(((string)item.Name, (string)item.Path));
            }
            catch (Exception) { /* Without the list, only addresses and folders open. */ }
            done.SetResult(list);
        }) { IsBackground = true };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        return done.Task;
    });

    static readonly Dictionary<string, string> Nicknames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chrome"] = "Google Chrome", ["edge"] = "Microsoft Edge", ["browser"] = "Microsoft Edge", ["vscode"] = "Visual Studio Code",
        ["vs code"] = "Visual Studio Code", ["teams"] = "Microsoft Teams", ["explorer"] = "File Explorer", ["files"] = "File Explorer",
        ["control center"] = "Settings", ["windows settings"] = "Settings", ["calc"] = "Calculator",
    };

    static readonly Dictionary<string, Func<string>> Folders = new(StringComparer.OrdinalIgnoreCase)
    {
        ["downloads"] = () => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
        ["documents"] = () => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        ["desktop"] = () => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        ["pictures"] = () => Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        ["home folder"] = () => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
    };

    /// The programs behind a name, the usual one first. Classic Outlook comes before the new one, because mails are written there too.
    static readonly Dictionary<string, string[]> Programs = new(StringComparer.OrdinalIgnoreCase)
    {
        ["outlook"] = ["OUTLOOK", "olk"], ["mail"] = ["OUTLOOK", "olk"], ["excel"] = ["EXCEL"], ["word"] = ["WINWORD"], ["powerpoint"] = ["POWERPNT"], ["onenote"] = ["ONENOTE"], ["chrome"] = ["chrome"], ["google chrome"] = ["chrome"], ["edge"] = ["msedge"], ["microsoft edge"] = ["msedge"],
        ["browser"] = ["chrome", "msedge", "firefox"], ["teams"] = ["ms-teams", "Teams"], ["microsoft teams"] = ["ms-teams", "Teams"], ["vs code"] = ["Code"], ["vscode"] = ["Code"], ["visual studio code"] = ["Code"], ["explorer"] = ["explorer"], ["file explorer"] = ["explorer"], ["files"] = ["explorer"],
    };

    /// What the memory says a word stands for: its program. The second value also allows what the app noticed by itself.
    public static Func<string, bool, string?> Remembered = (_, _) => null;
    /// A name was opened, and this program came up.
    public static Action<string, string>? Came;

    delegate bool EachWindow(IntPtr h, IntPtr l);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool EnumWindows(EachWindow f, IntPtr l);
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int value, int size);

    /// Windows keeps some windows that nobody can see.
    public static bool Hidden(IntPtr h) => DwmGetWindowAttribute(h, 14, out var cloaked, 4) == 0 && cloaked != 0;

    /// The windows that a person sees in the taskbar, the front one first.
    public static List<(IntPtr Window, string Process, string Title)> Open()
    {
        var all = new List<(IntPtr, string, string)>();
        EnumWindows((h, _) =>
        {
            if (Native.IsWindowVisible(h) && !Native.IsOurs(h) && (Native.GetWindowLong(h, Native.GWL_EXSTYLE) & Native.WS_EX_TOOLWINDOW) == 0
                && Native.Title(h) is { Length: > 0 } title && !Hidden(h)
                && Native.ProcessName(h) is { Length: > 0 } process && title != "Program Manager") all.Add((h, process, title));
            return true;
        }, IntPtr.Zero);
        return all;
    }

    /// The open window that a name means, or zero. What the person told us comes first.
    public static IntPtr Running(string name, IReadOnlyList<(IntPtr Window, string Process, string Title)>? among = null)
    {
        name = name.Trim();
        var all = among ?? Open();
        IntPtr Of(string process)
        {
            var mine = all.Where(w => w.Process.Equals(process, StringComparison.OrdinalIgnoreCase)).ToList();
            // A mail in a window of its own isn't "my Outlook".
            return (mine.FirstOrDefault(w => process.Equals("OUTLOOK", StringComparison.OrdinalIgnoreCase) && w.Title.EndsWith("Outlook")) is { Process: not null } main ? main : mine.FirstOrDefault()).Window;
        }
        if (Remembered(name, false) is { } told && Of(told) is var a && a != IntPtr.Zero) return a;
        foreach (var p in Programs.GetValueOrDefault(name) ?? []) if (Of(p) is var b && b != IntPtr.Zero) return b;
        if (Remembered(name, true) is { } seen && Of(seen) is var c && c != IntPtr.Zero) return c;
        if (Programs.ContainsKey(name) || name.Length < 3) return IntPtr.Zero;
        return all.FirstOrDefault(w => w.Process.Equals(name.Replace(" ", ""), StringComparison.OrdinalIgnoreCase) || w.Title.Equals(name, StringComparison.OrdinalIgnoreCase) || w.Title.EndsWith(" - " + name, StringComparison.OrdinalIgnoreCase)).Window;
    }

    /// Whether a name surely means an app here, so "open X and …" can start without asking the model.
    public static async Task<bool> KnowsAsync(string name) => Running(name) != IntPtr.Zero || (await Installed.Value).Any(a => a.Name.Equals(Nicknames.GetValueOrDefault(name.Trim(), name.Trim()), StringComparison.OrdinalIgnoreCase)) || Programs.ContainsKey(name.Trim()) && await FindAsync(name) is not null;

    /// The program's name for people.
    public static string Called(string process) => process.ToUpperInvariant() switch
    {
        "OUTLOOK" => "Outlook", "OLK" => "the new Outlook", "EXCEL" => "Excel", "WINWORD" => "Word", "POWERPNT" => "PowerPoint", "ONENOTE" => "OneNote", "CHROME" => "Chrome", "MSEDGE" => "Edge", "MS-TEAMS" => "Teams", "EXPLORER" => "File Explorer", _ => process,
    };

    public static bool IsBrowser(IntPtr h) => Native.ProcessName(h).ToLowerInvariant() is "chrome" or "msedge" or "firefox" or "brave" or "opera";

    public static void Warm() => _ = Installed.Value;

    public static async Task<string?> FindAsync(string name)
    {
        var all = await Installed.Value;
        var want = Nicknames.GetValueOrDefault(name.Trim(), name.Trim());
        // Two apps have this name. The classic one is the one that this app writes mails with.
        if (want.Equals("Outlook", StringComparison.OrdinalIgnoreCase) && all.FirstOrDefault(a => a.Name.Equals("Outlook (classic)", StringComparison.OrdinalIgnoreCase)).Id is { } classic) return classic;
        // The exact name, then one that starts with it, then one that has it. Shortest first, so "Excel" isn't "Excel Help".
        var hit = all.Where(a => a.Name.Equals(want, StringComparison.OrdinalIgnoreCase))
            .Concat(all.Where(a => a.Name.StartsWith(want, StringComparison.OrdinalIgnoreCase)).OrderBy(a => a.Name.Length))
            .Concat(want.Length > 3 ? all.Where(a => a.Name.Contains(want, StringComparison.OrdinalIgnoreCase)).OrderBy(a => a.Name.Length) : [])
            .FirstOrDefault();
        return hit.Id;
    }

    public static bool IsPlace(string what) => what.Contains("://") || Folders.ContainsKey(what.Trim().Replace(" folder", "", StringComparison.OrdinalIgnoreCase)) || Path.IsPathFullyQualified(what) || what.Contains('.') && !what.Contains(' ');

    /// Starts it. If a window of that app is open already, nothing starts and that window is returned.
    public static async Task<IntPtr> OpenAsync(string what, string? browser = null)
    {
        what = what.Trim().Trim('"');
        if (browser is not null && Uri.TryCreate(what, UriKind.Absolute, out var page) && page.Scheme is "https")
        {
            // If that browser isn't there, the usual one does it.
            try { Start(browser switch { "edge" => "msedge.exe", "firefox" => "firefox.exe", _ => "chrome.exe" }, page.AbsoluteUri); return IntPtr.Zero; } catch (StepFailed) { }
        }
        if (Private.Which(what, what) is { } no) throw new StepFailed($"“{no}” is on your list of private apps, so I don't open it.");
        if (!IsPlace(what) && Running(what) is var open && open != IntPtr.Zero) { Private.Check(open); return open; }
        await StartAsync(what);
        return IntPtr.Zero;
    }

    static async Task StartAsync(string what)
    {
        if (Folders.TryGetValue(what.Replace(" folder", "", StringComparison.OrdinalIgnoreCase), out var folder)) { Start(folder()); return; }
        if (Uri.TryCreate(what, UriKind.Absolute, out var url) && url.Scheme is "https" or "http") { Start(url!.AbsoluteUri); return; }
        // Folders only. Opening a file could run it.
        if (Path.IsPathFullyQualified(what))
        {
            if (!Directory.Exists(what)) throw new StepFailed("I can open folders by path, but not files. Open the folder first.");
            Start(what);
            return;
        }
        if (await FindAsync(what) is { } id) { Start("explorer.exe", "shell:AppsFolder\\" + id); return; }
        // A file that they had open lately. Programs and scripts are never among these.
        if (Recent(what) is { } file) { Start(file); return; }
        if (what.Contains('.') && !what.Contains(' ') && Uri.TryCreate("https://" + what, UriKind.Absolute, out url)) { Start(url.AbsoluteUri); return; }
        throw new StepFailed($"I couldn't find an app called “{what}”.");
    }

    static readonly HashSet<string> Papers = new(StringComparer.OrdinalIgnoreCase) { ".xlsx", ".xls", ".xlsb", ".csv", ".docx", ".doc", ".pptx", ".ppt", ".pdf", ".txt", ".one" };

    /// "My tracker" is the newest file with that word in its name, from what Windows lists as used lately.
    public static string? Recent(string name, string? folder = null)
    {
        name = Regex.Replace(name.Trim(), @"^(?:the|my|our|a)\s+|\s+(?:file|sheet|workbook|document|deck|pdf)$", "", RegexOptions.IgnoreCase);
        static List<string> Words(string s) => Regex.Matches(s.ToLowerInvariant(), @"[\p{L}\p{N}]{2,}").Select(m => m.Value).ToList();
        var want = Words(name);
        if (want.Count == 0) return null;
        try
        {
            var all = new DirectoryInfo(folder ?? Environment.GetFolderPath(Environment.SpecialFolder.Recent)).EnumerateFiles("*.lnk").Where(f => Papers.Contains(Path.GetExtension(Path.GetFileNameWithoutExtension(f.Name))))
                .Where(f => Words(Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(f.Name))) is var has && want.All(w => has.Any(h => h == w || w.Length > 3 && h.StartsWith(w)))).OrderByDescending(f => f.LastWriteTime).Take(8).ToList();
            if (all.Count == 0) return null;
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            foreach (var f in all) if ((string)shell.CreateShortcut(f.FullName).TargetPath is { Length: > 0 } to && Papers.Contains(Path.GetExtension(to)) && File.Exists(to)) return to;
        }
        catch (Exception) { /* Then there is no such file. */ }
        return null;
    }

    static void Start(string file, string? argument = null)
    {
        var info = new ProcessStartInfo(file) { UseShellExecute = true };
        if (argument is not null) info.ArgumentList.Add(argument);
        try { using var p = Process.Start(info); }
        catch (Exception) { throw new StepFailed("Windows couldn't open that."); }
    }
}
