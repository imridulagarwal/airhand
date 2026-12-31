using System.Net;
using System.Text.RegularExpressions;

namespace Airhand;

/// Email drafts in Outlook. Nothing is ever sent from here. The person presses Send.
static class Mail
{
    static dynamic Outlook()
    {
        try { return Activator.CreateInstance(Type.GetTypeFromProgID("Outlook.Application") ?? throw new StepFailed("Outlook isn't installed on this computer."))!; }
        catch (Exception e) when (e is not StepFailed) { throw new StepFailed("Outlook didn't answer. Open it, then ask again."); }
    }

    public static bool IsAnswer(string request) => Regex.IsMatch(request, @"\b(reply|respond|answer)\b.*\b(mail|email|this|him|her|them|it|to)\b|^\s*(reply|respond)\b", RegexOptions.IgnoreCase);

    const RegexOptions Any = RegexOptions.IgnoreCase;

    /// What to look for, if the request is "find Nadia's mails" or "search for emails from Nadia about the budget". Null for everything else.
    public static (string? From, string? About)? Wanted(string request)
    {
        var s = Regex.Replace(request.Trim().TrimEnd('.', '?', '!'), @"[,\s]+(?:please|now|(?:in|on|using) (?:my |the )?(?:open )?(?:outlook|inbox|mailbox|mail app))\s*$", "", Any);
        if (!Regex.IsMatch(s, @"\b(search|find|look|show|check|see|any)\b", Any) || Regex.IsMatch(s, @"\b(write|draft|send|reply|respond|forward|delete|move|compose)\b", Any)) return null;
        const string mail = @"(?:e-?mails?|mails?|messages?)";
        string? Tidy(Group g) => g.Success && Regex.Replace(g.Value, @"^(?:(?:find|search|show|look|check|see|any|open|get|read)\s+)?(?:the|my|our)\s+|^(?:find|search|show|look|check|see|any|open|get|read)\s+|[""“”]", "", Any).Trim() is { Length: > 1 and < 60 } v ? v : null;
        if (Regex.Match(s, mail + @"\s+(?:(?:that|which)\s+)?(?:i\s+(?:got|received)\s+|sent\s+)?(?:from|by)\s+(?<who>.+?)(?:\s+(?:about|regarding|on|with the subject)\s+(?<what>.+))?$", Any) is { Success: true } a) return (Tidy(a.Groups["who"]), Tidy(a.Groups["what"]));
        if (Regex.Match(s, @"\b(?<who>\p{Lu}[\p{L}]+(?:\s\p{Lu}[\p{L}]+)?)['’]s?\s+(?i:(?:latest|last|new|recent)\s+)?(?i:e-?mails?|mails?|messages?)(?i:\s+(?:about|regarding|on)\s+(?<what>.+))?$") is { Success: true } b) return (Tidy(b.Groups["who"]), Tidy(b.Groups["what"]));
        if (Regex.Match(s, mail + @"\s+(?:about|regarding|with)\s+(?<what>.+)$", Any) is { Success: true } c) return (null, Tidy(c.Groups["what"]));
        return null;
    }

    /// Types a search into the open Outlook through Outlook itself. Only shows mails, opens and changes none. False if it isn't open.
    public static bool Search(string? from, string? about)
    {
        try
        {
            dynamic? view = Outlook().ActiveExplorer();
            if (view is null) return false;
            string Safe(string s) => s.Replace("\"", "");
            view.Search(string.Join(" ", new[] { from is null ? null : $"from:\"{Safe(from)}\"", about is null ? null : $"\"{Safe(about)}\"" }.Where(x => x is not null)), 1); // in all folders
            return true;
        }
        catch (Exception) { return false; }
        finally { Office.Release(); }
    }

    /// For tests: takes the search away again.
    internal static void ClearSearch() { try { Outlook().ActiveExplorer().ClearSearch(); } catch (Exception) { } finally { Office.Release(); } }

    /// The mail that is selected in Outlook, shortened. Stays on this computer.
    public static string? Selected()
    {
        try
        {
            dynamic item = Outlook().ActiveExplorer().Selection[1];
            string body = item.Body;
            return $"From: {(string)item.SenderName}\nSubject: {(string)item.Subject}\n{(body.Length > 3000 ? body[..3000] : body)}";
        }
        catch (StepFailed) { throw; }
        catch (Exception) { return null; }
        finally { Office.Release(); }
    }

    /// Opens a draft, or only saves it if the person is busy with something else.
    public static string Draft(string to, string subject, string body, bool answer, bool all)
    {
        using var time = Track.Start("tool", "draft mail", "OUTLOOK");
        try
        {
            dynamic app = Outlook();
            dynamic item;
            if (answer) { dynamic old = app.ActiveExplorer().Selection[1]; item = all ? old.ReplyAll() : old.Reply(); }
            else { item = app.CreateItem(0); item.Subject = subject; if (to.Length > 0) item.To = to; }
            // Opening it adds the person's own signature. The text goes above that.
            bool later = Office.PersonBusy();
            if (later) _ = item.GetInspector; else item.Display();
            var html = string.Concat(body.ReplaceLineEndings("\n").Split('\n').Select(l => $"<p style='margin:0;font-family:Calibri,sans-serif;font-size:11pt'>{(l.Trim().Length == 0 ? "&nbsp;" : WebUtility.HtmlEncode(l.Trim()))}</p>"));
            string old2 = item.HTMLBody ?? "";
            var start = Regex.Match(old2, @"<body[^>]*>", RegexOptions.IgnoreCase);
            item.HTMLBody = start.Success ? old2.Insert(start.Index + start.Length, html) : html + old2;
            try { item.Recipients.ResolveAll(); } catch (Exception) { }
            if (later) { item.Save(); return "The draft is in your Outlook Drafts folder. Read it, then press Send yourself."; }
            return "The draft is open in Outlook. Read it, check the address, then press Send yourself.";
        }
        catch (StepFailed) { throw; }
        catch (Exception) { throw new StepFailed(answer ? "I couldn't answer that mail. Select it in Outlook, then ask again." : "Outlook didn't make the draft."); }
        finally { Office.Release(); }
    }
}
