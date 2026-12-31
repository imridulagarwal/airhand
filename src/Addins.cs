using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Automation;
using Rectangle = System.Drawing.Rectangle;

namespace Airhand;

/// Hands a request to an AI add-in inside Excel, Word or PowerPoint. Only when the person chose that for this task.
/// The add-ins have no way in for other programs, so this opens the pane, types the request into it and presses Enter.
static class Addins
{
    public static readonly string[] Apps = ["excel", "word", "powerpoint"];

    static readonly Lazy<string> Manifests = new(() =>
    {
        // Office keeps a description of each add-in that the person has.
        var place = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Office\16.0\Wef");
        try
        {
            return string.Join("\n", Directory.EnumerateDirectories(place, "Manifests", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true })
                .SelectMany(Directory.EnumerateFiles).Where(f => new FileInfo(f).Length < 3_000_000)
                .Select(f => Regex.Match(File.ReadAllText(f), "<DisplayName[^>]*DefaultValue=\"([^\"]+)\"").Groups[1].Value));
        }
        catch (Exception) { return ""; }
    });

    public static bool HasChatGpt => Regex.IsMatch(Manifests.Value, "chatgpt|openai", RegexOptions.IgnoreCase);

    public static string AppName(string app) => app switch { "excel" => "Excel", "word" => "Word", "powerpoint" => "PowerPoint", _ => "Outlook" };

    /// Opens the pane and finds its text field. Null in `Field` if there is none.
    public static async Task<(IntPtr Window, AutomationElement? Field)> OpenAsync(string name, string app, IntPtr window, Hands hands, Action<string> status, CancellationToken stop)
    {
        var process = app switch { "excel" => "EXCEL", "word" => "WINWORD", _ => "POWERPNT" };
        if (!Native.ProcessName(window).Equals(process, StringComparison.OrdinalIgnoreCase) || !Native.IsWindow(window))
        {
            status($"Opening {AppName(app)}…");
            window = await Task.Run(() => Office.NewFile(app, stop), stop);
        }
        await hands.WaitAsync(stop);
        await Desktop.BringAsync(window);
        status($"Looking for {name}…");
        if (await FieldAsync(name, window, false) is { } open) return (window, open);

        // Already open, but on another page, such as the log-in.
        bool shown = PageOf(name, window) != IntPtr.Zero;
        if (name == "Claude" && !shown) { MustBeInFront(window); Input.Press("ctrl+alt+c"); }
        for (int i = 0; i < 40; i++)
        {
            await Task.Delay(500, stop);
            if (await FieldAsync(name, window, i > 3) is { } field) return (window, field);
            // Not every version knows the shortcut. The button on the Home tab always works.
            if (!shown && PageOf(name, window) == IntPtr.Zero && i == (name == "Claude" ? 6 : 0) && await ButtonAsync(name, window) is { } button) { status($"Opening {name}…"); await Task.Run(() => Press(button)); }
        }
        return (window, null);
    }

    public static async Task<string> HandOverAsync(string name, string app, string request, IntPtr window, Hands hands, Action<string> status, CancellationToken stop)
    {
        using var time = Track.Start("tool", $"hand over to {name}", AppName(app));
        (window, var field) = await OpenAsync(name, app, window, hands, status, stop);
        if (field is null) throw new StepFailed($"I can't find {name}'s text box in {AppName(app)}. Check that the {name} add-in is installed there and that you are signed in to it.");
        await hands.WaitAsync(stop);
        await Desktop.BringAsync(window);
        MustBeInFront(window);
        status($"Passing it to {name}…");
        await Task.Run(field.SetFocus, stop);
        await Task.Delay(250, stop);
        // The keys must land in the pane, never in the person's sheet.
        if (!await Task.Run(() => Same(AutomationElement.FocusedElement, field), stop)) throw new StepFailed($"{name}'s text box didn't take the keyboard. Click into it, then try again.");
        // In the box, a line break would send too early.
        var begun = Environment.TickCount64;
        await Input.TypeAsync(request.ReplaceLineEndings(" "), Native.GetForegroundWindow(), stop, () => hands.ActedSince(begun));
        await Task.Delay(200, stop);
        MustBeInFront(window);
        Input.Press("enter");
        return $"{name} has it now. Follow it in the pane in {AppName(app)}. It may ask you before it changes something.";
    }

    static void MustBeInFront(IntPtr window)
    {
        var now = Native.GetForegroundWindow();
        if (Native.ProcessId(now) != Native.ProcessId(window) && Native.ClassOf(now) != "Chrome_WidgetWin_1") throw new StepFailed("Another window came to the front, so I didn't type anything. Try again.");
    }

    static bool Same(AutomationElement a, AutomationElement b)
    {
        // The focus can be on a part inside the box.
        try { for (int i = 0; a is not null && i < 5; i++) { if (Automation.Compare(a, b)) return true; a = TreeWalker.ControlViewWalker.GetParent(a); } } catch (Exception) { }
        return false;
    }

    static void Press(AutomationElement e) { try { if (e.TryGetCurrentPattern(InvokePattern.Pattern, out var p)) ((InvokePattern)p).Invoke(); else if (e.TryGetCurrentPattern(TogglePattern.Pattern, out var t)) ((TogglePattern)t).Toggle(); } catch (Exception) { } }

    static Task<AutomationElement?> ButtonAsync(string name, IntPtr window) => QuickAsync(() => AutomationElement.FromHandle(window).FindFirst(TreeScope.Descendants, new AndCondition(
        new PropertyCondition(AutomationElement.NameProperty, name), new PropertyCondition(AutomationElement.IsOffscreenProperty, false),
        new OrCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button), new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.SplitButton)))));

    delegate bool EachWindow(IntPtr h, IntPtr l);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool EnumWindows(EachWindow f, IntPtr l);

    /// The page of a pane is a window of the browser inside Office. Windows shows it exactly over the pane.
    static IntPtr PageOf(string name, IntPtr window)
    {
        var frame = Native.VisibleRect(window);
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            if (Native.IsWindowVisible(h) && Native.ClassOf(h) == "Chrome_WidgetWin_1" && Native.Title(h).Contains(name, StringComparison.OrdinalIgnoreCase)
                && Native.ProcessName(h).Equals("msedgewebview2", StringComparison.OrdinalIgnoreCase) && Native.GetWindowRect(h, out var r) && frame.Contains(Rectangle.Intersect(r.ToRectangle(), frame)) && Rectangle.Intersect(r.ToRectangle(), frame).Width > 100)
            { found = h; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    /// The box to write in. If the page asks for a log-in instead, the person has to do that.
    static async Task<AutomationElement?> FieldAsync(string name, IntPtr window, bool complain)
    {
        bool login = false;
        var field = await QuickAsync(() =>
        {
            var page = PageOf(name, window);
            if (page == IntPtr.Zero) return null;
            AutomationElement? best = null;
            double low = 0;
            foreach (AutomationElement e in AutomationElement.FromHandle(page).FindAll(TreeScope.Descendants, new AndCondition(new PropertyCondition(AutomationElement.FrameworkIdProperty, "Chrome"), new PropertyCondition(AutomationElement.IsKeyboardFocusableProperty, true))))
            {
                var c = e.Current;
                if (c.ControlType == ControlType.Button && Regex.IsMatch(c.Name, @"^(log|sign) ?in$|^continue with", RegexOptions.IgnoreCase)) login = true;
                if (c.ControlType != ControlType.Edit && !(c.ControlType == ControlType.Group && Regex.IsMatch(c.Name + c.ClassName, "prosemirror|message|prompt|ask|reply|write", RegexOptions.IgnoreCase))) continue;
                // A log-in page also has fields. Those get nothing from us.
                if (c.IsPassword || Regex.IsMatch(c.Name, "mail|password|code|phone|search", RegexOptions.IgnoreCase)) continue;
                // The box to write in is at the bottom.
                if (c.BoundingRectangle.Bottom > low) { low = c.BoundingRectangle.Bottom; best = e; }
            }
            return best;
        });
        if (field is null && login && complain) throw new StepFailed($"You aren't logged in to {name} here. I opened its pane. Log in there once, then choose the add-in again.");
        return field;
    }
    static async Task<AutomationElement?> QuickAsync(Func<AutomationElement?> f)
    {
        var work = Task.Run(() => { try { return f(); } catch (Exception) { return null; } });
        return await Task.WhenAny(work, Task.Delay(6000)) == work ? await work : null;
    }
}
