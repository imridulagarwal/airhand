using System.Text.RegularExpressions;

namespace Airhand;

/// Where a step would land.
sealed record Target(string Process, string Title, string? Control, Controls.Focus? Focus);

/// Decides whether a step needs the person's yes. The model says what a step causes, but
/// isn't trusted to be right, so names, keys and apps are checked too.
static partial class Safety
{
    [GeneratedRegex(@"\b(send|reply all|post|publish|tweet|share|invite|submit|sign|approve|confirm|accept|agree|buy|pay|purchase|order|checkout|check out|subscribe|transfer|donate|book now|delete|remove|erase|discard|empty|format|reset|uninstall|unsubscribe|revoke|log ?out|sign ?out|shut ?down|restart|don['’]t save|senden|löschen|kaufen|bezahlen|enviar|eliminar|borrar|comprar|pagar|envoyer|supprimer|acheter|payer|invia|elimina|acquista|excluir)\b|भेज|हटा|मिटा|खरीद|भुगतान", RegexOptions.IgnoreCase)]
    private static partial Regex Risky();

    static readonly HashSet<string> Terminals = new(StringComparer.OrdinalIgnoreCase)
        { "cmd", "powershell", "pwsh", "WindowsTerminal", "conhost", "OpenConsole", "wt", "wsl", "bash", "mintty", "regedit", "mmc", "putty", "powershell_ise" };
    static readonly HashSet<string> Chats = new(StringComparer.OrdinalIgnoreCase)
        { "ms-teams", "Teams", "slack", "WhatsApp", "WhatsApp.Root", "Telegram", "Discord", "Signal", "olk", "OUTLOOK" };
    static readonly HashSet<string> PasswordApps = new(StringComparer.OrdinalIgnoreCase)
        { "1Password", "Bitwarden", "KeePass", "KeePassXC", "Dashlane", "LastPass", "ProtonPass", "CredentialUIBroker" };

    static readonly HashSet<string> Editors = new(StringComparer.OrdinalIgnoreCase) { "EXCEL", "WINWORD", "POWERPNT", "notepad" };

    /// Something we never do. Null if it's allowed.
    public static string? Refuse(Step s, Target t)
    {
        if (s.Draws || s.Action is "wait" or "open") return null;
        if (PasswordApps.Contains(t.Process)) return "I don't act in password managers.";
        if (s.Action == "type" && t.Focus?.Password == true) return "I don't type into password fields. Please enter it yourself.";
        return null;
    }

    /// A question for the person, or null if the step can just run.
    public static string? Ask(Step s, Target t)
    {
        if (s.Draws || s.Action == "wait") return null;
        var where = t.Title.Length > 0 ? $" in “{Short(t.Title, 50)}”" : "";
        var what = Describe(s, t);

        if (s.Action == "open") return OpensTerminal(s.Text!) ? $"Open {s.Text}? Commands there can change your computer." : null;
        if (s.Effect is not (null or "none")) return $"{what}{where}?";
        if (s.Action is "click" or "double_click" && t.Control is not null && Risky().IsMatch(t.Control)) return $"{what}{where}?";

        if (s.Action == "key")
        {
            var keys = Plain(s.Text!);
            bool typing = t.Focus?.Role is "field" or "document" or "combo";
            if (keys is "win+r" or "win+x") return $"{what}? This opens a place to run commands.";
            if (keys is "alt+f4" or "shift+delete" or "ctrl+enter" or "alt+s" or "ctrl+w" or "ctrl+f4") return $"{what}{where}?";
            // In Office, Delete clears a cell or a shape and can be undone. Elsewhere it can remove a file or a message.
            if (keys is "delete" or "del" or "ctrl+d" && !typing && !Editors.Contains(t.Process)) return $"Delete what's selected{where}?";
            if (keys is "enter" or "return" && (Chats.Contains(t.Process) || Terminals.Contains(t.Process))) return $"Press Enter{where}? This may send or run it.";
        }
        if (s.Action == "type")
        {
            if (Terminals.Contains(t.Process)) return $"Type “{Short(s.Text!, 120)}” into a command window?";
            if (s.Text!.Contains('\n') && Chats.Contains(t.Process) && !t.Process.Equals("OUTLOOK", StringComparison.OrdinalIgnoreCase)) return $"{what}{where}? The line breaks may send it.";
        }
        return null;
    }

    /// One spelling for each shortcut, so "control+return" and "ctrl+enter" are the same to the rules here.
    internal static string Plain(string keys)
    {
        string[] order = ["ctrl", "alt", "shift", "win"];
        var parts = keys.ToLowerInvariant().Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(k => k switch { "control" or "ctl" => "ctrl", "windows" or "super" or "meta" or "cmd" => "win", "option" or "menu" => "alt", "return" => "enter", "del" => "delete", _ => k }).Distinct();
        return string.Join("+", parts.OrderBy(k => Array.IndexOf(order, k) is var i && i < 0 ? 9 : i));
    }

    static bool OpensTerminal(string name) =>
        Regex.IsMatch(name, @"\b(cmd|command prompt|powershell|terminal|regedit|registry editor|wsl|ubuntu|bash|run)\b", RegexOptions.IgnoreCase);

    public static string Describe(Step s, Target t) => s.Action switch
    {
        "click" => t.Control is { Length: > 0 } c ? $"Click “{c}”" : "Click here",
        "double_click" => t.Control is { Length: > 0 } c ? $"Double-click “{c}”" : "Double-click here",
        "right_click" => "Right-click",
        "drag" => "Drag this",
        "scroll" => s.Amount > 0 ? "Scroll down" : "Scroll up",
        "type" => $"Type “{Short(s.Text!, 80)}”",
        "key" => $"Press {s.Text}",
        "open" => $"Open {s.Text}",
        "wait" => "Wait",
        _ => "Draw on screen",
    };

    static string Short(string s, int n)
    {
        s = s.ReplaceLineEndings(" ");
        return s.Length > n ? s[..(n - 1)] + "…" : s;
    }
}
