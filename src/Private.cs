using System.Drawing;
using System.Text.RegularExpressions;

namespace Airhand;

/// Apps and pages that are never looked at, read or touched. The person makes the list.
static class Private
{
    /// Always private, whatever the list says.
    static readonly string[] Always = ["1Password", "Bitwarden", "KeePass", "KeePassXC", "Dashlane", "LastPass", "ProtonPass", "CredentialUIBroker"];
    static string[] list = [];

    /// Names of programs, or words in the title of a window.
    public static IReadOnlyList<string> List { get => list; set => list = [.. value.Select(x => x.Trim()).Where(x => x.Length > 1).Distinct(StringComparer.OrdinalIgnoreCase)]; }

    static bool Same(string a, string b) => a.Replace(" ", "").Equals(b.Replace(" ", ""), StringComparison.OrdinalIgnoreCase);

    /// Which entry makes it private. Null if none does.
    public static string? Which(string process, string title) =>
        Always.FirstOrDefault(x => Same(x, process)) ?? list.FirstOrDefault(x => Same(x, process) || Same(x, Apps.Called(process)) || Regex.IsMatch(title, @"(?<![\p{L}\p{N}])" + Regex.Escape(x) + @"(?![\p{L}\p{N}])", RegexOptions.IgnoreCase));

    public static string? Which(IntPtr window) => window == IntPtr.Zero ? null : Which(Native.ProcessName(window), Native.Title(window));

    public static void Check(IntPtr window)
    {
        if (Which(window) is { } name) throw new StepFailed($"“{name}” {No}, so I don't look at it or touch it.");
    }

    const string No = "is on your list of private apps";
    /// Nobody else may try it either.
    public static bool Refused(string message) => message.Contains(No);

    delegate bool EachWindow(IntPtr h, IntPtr l);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool EnumWindows(EachWindow f, IntPtr l);

    /// The parts of the screen where something private can be seen, for painting them over.
    public static Region? Seen(Rectangle bounds)
    {
        Region? found = null;
        using var above = new Region(Rectangle.Empty);
        // From the front to the back. What another window covers can't be seen.
        EnumWindows((h, _) =>
        {
            if (!Native.IsWindowVisible(h) || Native.IsIconic(h) || Native.IsOurs(h) || Apps.Hidden(h)) return true;
            var r = Rectangle.Intersect(Native.VisibleRect(h), bounds);
            if (r.Width < 8 || r.Height < 8) return true;
            if (Native.Title(h).Length > 0 && Which(h) is not null)
            {
                var mine = new Region(r);
                mine.Exclude(above);
                if (found is null) found = mine; else { found.Union(mine); mine.Dispose(); }
            }
            // Windows that only let the mouse through, such as drawings, hide nothing.
            if ((Native.GetWindowLong(h, Native.GWL_EXSTYLE) & (Native.WS_EX_TRANSPARENT | 0x80000)) == 0) above.Union(r);
            return true;
        }, IntPtr.Zero);
        return found;
    }
}
