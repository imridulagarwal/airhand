using System.Windows.Threading;
using Rectangle = System.Drawing.Rectangle;

namespace Airhand;

/// Show-me mode: points at the next thing and waits until the person has done it.
sealed class Coach(Dispatcher ui, Overlay overlay, InputWatch watch, Func<string, (string Label, string Value)[], CancellationToken, Task<string?>> ask)
{
    /// Keys by the names on the keyboard.
    static string Keys(string combo) => string.Join(" + ", Safety.Plain(combo).Split('+').Select(k => k.Length == 1 ? k.ToUpperInvariant() : char.ToUpperInvariant(k[0]) + k[1..]));

    /// Returns what the person did, or null if the app should do this step.
    public async Task<string?> ShowAsync(Step s, Rectangle? place, string? name, CancellationToken stop)
    {
        var thing = name is { Length: > 0 } ? $"“{name}”" : "here";
        var (say, short1, did) = s.Action switch
        {
            "click" => ($"Click {thing}.", "Click here", name is null ? "The user clicked there." : $"The user clicked {thing}."),
            "double_click" => ($"Double-click {thing}.", "Double-click here", $"The user double-clicked {thing}."),
            "right_click" => ($"Right-click {thing}.", "Right-click here", $"The user right-clicked {thing}."),
            "drag" => ("Drag this to where it belongs.", "Drag this", "The user dragged it."),
            "scroll" => (s.Amount > 0 ? "Scroll down." : "Scroll up.", "", "The user scrolled."),
            "type" => ($"Type “{s.Text}”.", "", $"The user typed “{s.Text}”."),
            "key" => ($"Press {Keys(s.Text!)}.", "", $"The user pressed {s.Text}."),
            _ => ("", "", ""),
        };
        if (say.Length == 0) return null;

        using var done = CancellationTokenSource.CreateLinkedTokenSource(stop);
        bool seen = false;
        void Seen() { seen = true; try { done.Cancel(); } catch (ObjectDisposedException) { } }
        void Click(System.Drawing.Point p) { if (place is { } r && Rectangle.Inflate(r, 8, 8).Contains(p)) Seen(); }
        bool clicks = s.Action is "click" or "double_click" or "right_click";
        if (clicks) watch.Clicked += Click;
        try
        {
            if (place is { } box) await ui.InvokeAsync(() => { overlay.ClearMarks(); overlay.Box(box, false, short1); });
            _ = WaitAsync();
            var answer = await ask(say, [("I did it", "next"), ("Do it for me", "me")], done.Token);
            return answer == "me" ? null : did;
        }
        catch (OperationCanceledException) when (seen && !stop.IsCancellationRequested) { return did; }
        finally
        {
            if (clicks) watch.Clicked -= Click;
            try { done.Cancel(); } catch (ObjectDisposedException) { }
            await ui.InvokeAsync(overlay.ClearMarks);
        }

        // Typing and shortcuts are noticed too, so nobody has to press a button after each one.
        async Task WaitAsync()
        {
            try
            {
                if (s.Action == "key")
                {
                    var codes = Input.Parse(s.Text!);
                    while (!codes.All(k => (Native.GetAsyncKeyState(k) & 0x8000) != 0)) await Task.Delay(25, done.Token);
                    Seen();
                }
                else if (s.Action == "type")
                {
                    while (await Controls.WrittenAsync() is not { } now || !now.Contains(s.Text!.Trim(), StringComparison.OrdinalIgnoreCase)) await Task.Delay(300, done.Token);
                    Seen();
                }
            }
            catch (OperationCanceledException) { }
            catch (StepFailed) { /* A key that doesn't exist here. The button still works. */ }
        }
    }

    /// "Show me how to …": what they want to learn, or null.
    public static string? Wanted(string request) => System.Text.RegularExpressions.Regex.Match(request, @"^\W*(?:please\s+|can you\s+|could you\s+)*(?:show me how (?:to|i can|i)|teach me (?:how )?to|guide me (?:through|to)|walk me through|help me learn (?:how )?to|show me step by step how to)\s+(?<what>.{3,}?)\W*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase) is { Success: true } m ? m.Groups["what"].Value : null;
}
