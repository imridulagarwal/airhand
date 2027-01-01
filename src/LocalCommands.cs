using System.Text.RegularExpressions;

namespace Airhand;

/// Short requests that need no AI. Only a whole match counts, so "scroll down to the prices" still goes to the model.
static partial class LocalCommands
{
    static readonly Dictionary<string, Step> Exact = new(StringComparer.OrdinalIgnoreCase)
    {
        ["scroll down"] = new() { Action = "scroll", Amount = 5 }, ["scroll up"] = new() { Action = "scroll", Amount = -5 },
        ["down"] = new() { Action = "scroll", Amount = 5 }, ["up"] = new() { Action = "scroll", Amount = -5 },
        ["page down"] = Key("pagedown"), ["page up"] = Key("pageup"), ["go to the top"] = Key("ctrl+home"), ["go to the bottom"] = Key("ctrl+end"),
        ["scroll to the top"] = Key("ctrl+home"), ["scroll to the bottom"] = Key("ctrl+end"),
        ["go back"] = Key("alt+left"), ["go forward"] = Key("alt+right"), ["new tab"] = Key("ctrl+t"), ["next tab"] = Key("ctrl+tab"),
        ["previous tab"] = Key("ctrl+shift+tab"), ["refresh"] = Key("f5"), ["reload"] = Key("f5"), ["copy"] = Key("ctrl+c"), ["copy that"] = Key("ctrl+c"),
        ["paste"] = Key("ctrl+v"), ["undo"] = Key("ctrl+z"), ["undo that"] = Key("ctrl+z"), ["redo"] = Key("ctrl+y"), ["select all"] = Key("ctrl+a"),
        ["save"] = Key("ctrl+s"), ["save this"] = Key("ctrl+s"), ["zoom in"] = Key("ctrl+="), ["zoom out"] = Key("ctrl+-"),
        ["show desktop"] = Key("win+d"), ["show the desktop"] = Key("win+d"), ["minimize"] = Key("win+down"), ["maximize"] = Key("win+up"),
        ["volume up"] = Key("volumeup"), ["volume down"] = Key("volumedown"), ["mute"] = Key("mute"), ["play"] = Key("playpause"), ["pause"] = Key("playpause"),
        ["clear"] = new() { Action = "clear" }, ["clear drawings"] = new() { Action = "clear" }, ["clear the drawings"] = new() { Action = "clear" }, ["clear the screen"] = new() { Action = "clear" },
    };

    static Step Key(string keys) => new() { Action = "key", Text = keys, Effect = "none" };

    [GeneratedRegex(@"^(?:open|launch|start)(?: up)?(?: the| my)? (?<what>[\w .+&'-]{2,40}?)(?: app| application)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Open();

    static string Tidy(string s)
    {
        s = Regex.Replace(s.Trim().TrimEnd('.', '!', '?', ','), @"\s+", " ");
        s = Regex.Replace(s, @"^(?:please|can you|could you|hey|okay|ok)[, ]+", "", RegexOptions.IgnoreCase);
        return Regex.Replace(s, @"[, ]+please$", "", RegexOptions.IgnoreCase);
    }

    public static bool IsStop(string s) => Tidy(s).ToLowerInvariant() is "stop" or "cancel" or "never mind" or "nevermind";

    public static bool IsPause(string s) => Regex.IsMatch(Tidy(s), @"^(pause|hold on|wait)( (it|this|that|the task|the work|for now|a moment))?$", RegexOptions.IgnoreCase);
    public static bool IsContinue(string s) => Regex.IsMatch(Tidy(s), @"^(continue|resume|go on|carry on|keep going)( (it|this|that|the task|the work|now|please))?$", RegexOptions.IgnoreCase);

    public static bool IsUndo(string s) => Tidy(s).ToLowerInvariant() is "undo" or "undo that" or "undo it" or "undo this";

    public static async Task<Step?> MatchAsync(string text)
    {
        var s = Tidy(text);
        if (Exact.TryGetValue(s, out var step)) return step;
        var m = Open().Match(s);
        if (!m.Success) return null;
        var what = m.Groups["what"].Value;
        // "Open Excel and make a budget" has more to do. Only a name that's really installed counts.
        if (Regex.IsMatch(what, @"\b(and|then|to|in|with|for|from)\b", RegexOptions.IgnoreCase)) return null;
        if (what.ToLowerInvariant() is "downloads" or "documents" or "desktop" or "pictures" || await Apps.FindAsync(what) is not null)
            return new Step { Action = "open", Text = what, Effect = "none" };
        // "Open my tracker" is a file. "Open the report" could also be a link on the page, so that one is looked for there.
        if (Regex.IsMatch(what, @"^my\s|\s(?:file|sheet|workbook|deck|pdf)$", RegexOptions.IgnoreCase) && await Task.Run(() => Apps.Recent(what)) is not null)
            return new Step { Action = "open", Text = what, Effect = "none" };
        return null;
    }
}
