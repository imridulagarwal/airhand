using System.Windows.Threading;
using Point = System.Drawing.Point;
using Rectangle = System.Drawing.Rectangle;

namespace Airhand;

/// What the model sees at one moment, and what its places and refs mean.
sealed record View(Shot Shot, ControlMap Map);

/// Looks at the desktop and carries out steps on it.
sealed class Desktop(Dispatcher ui, Overlay overlay, Func<string, CancellationToken, Task<bool>> approve)
{
    /// The window to work in. Our own windows never count. It only changes when we look, or because of our own step.
    public IntPtr Window { get; private set; }

    /// Lets tasks wait while the person uses the mouse or keyboard. Null in tests that have the computer to themselves.
    public Hands? Hands { get; init; }
    public const string Interrupted = "The person used the computer";

    /// Goes back to the task's own window once the person is quiet.
    public async Task UseAsync(IntPtr window, CancellationToken stop)
    {
        if (Hands is not null) await Hands.WaitAsync(stop);
        if (window != IntPtr.Zero && Native.IsWindow(window)) { Window = window; await BringAsync(window); }
        else Follow();
    }

    /// Where the next look or step happens, without bringing it forward.
    public void Point(IntPtr window) { if (window != IntPtr.Zero && Native.IsWindow(window)) Window = window; }

    public static async Task BringAsync(IntPtr h)
    {
        if (h == IntPtr.Zero || !Native.IsWindow(h) || Native.GetForegroundWindow() == h) return;
        if (Native.IsIconic(h)) Native.ShowWindow(h, 9);
        for (int i = 0; i < 3 && Native.GetForegroundWindow() != h; i++)
        {
            // Windows lets a program bring a window forward only right after input. A key that no app uses counts.
            if (i > 0) Input.Nothing();
            Native.SetForegroundWindow(h);
            await Task.Delay(120);
        }
    }

    /// A window that came forward by itself, or because the person switched, must never get our input.
    void MustBeInFront()
    {
        var now = Native.GetForegroundWindow();
        if (now == Window || (now != IntPtr.Zero && Native.ProcessId(now) == Native.ProcessId(Window))) return;
        throw new StepFailed("Another window came to the front, so I didn't touch it.");
    }

    public IntPtr Follow()
    {
        var h = Native.GetForegroundWindow();
        if (h != IntPtr.Zero && !Native.IsOurs(h)) Window = h;
        return Window;
    }

    /// How long an app may take to name its buttons. Outlook needs about 1.6 seconds, most need a tenth of that.
    const int Patience = 5000;

    /// Whether the request allows closing windows. Set for each request.
    public bool MayClose { get; set; } = true;

    /// Shows each step and lets the person do it. Null when the app does it.
    public Coach? Coach { get; set; }

    public async Task<View> LookAsync(int longSide = Screen.LongSide)
    {
        var window = Follow();
        Private.Check(window);
        using var time = Track.Start("tool", "look", Native.ProcessName(window));
        Hands?.Looked();
        // At the same time, because reading a big window can take longer than the picture.
        var map = Controls.ReadAsync(window, Patience);
        var shot = await Task.Run(() => Screen.Take(window, longSide));
        var view = new View(shot, await map);
        time.Note = $"{view.Map.All.Count()} controls";
        return view;
    }

    /// The name of the button that the person said, if they said one.
    public string? Meant { get; set; }

    /// Runs steps until one can't. Returns what happened, for the model.
    public async Task<string> RunAsync(List<Step> steps, View view, CancellationToken stop)
    {
        var log = new List<string>();
        bool acted = false;
        for (int i = 0; i < steps.Count; i++)
        {
            stop.ThrowIfCancellationRequested();
            var s = steps[i];
            try
            {
                if (Hands is not null && Coach is null && !s.Draws && s.Action != "wait" && await Hands.WaitAsync(stop))
                {
                    await BringAsync(Window);
                    log.Add($"{Interrupted} meanwhile, so {(i == 0 ? "nothing ran" : $"the steps from number {i + 1} on didn't happen")}. The screen may have changed. Decide again.");
                    break;
                }
                using (var time = Track.Start("tool", s.Action, Native.ProcessName(Window)))
                {
                    try { log.Add(await StepAsync(s, view, stop)); time.Note = log[^1]; }
                    catch (StepFailed e) { time.Failed = true; time.Note = e.Message; throw; }
                    if (s.Action == "open") time.Where = Native.ProcessName(Window);
                }
                if (s.Draws || s.Action == "wait") continue;
                acted = true;
                // Give the app a moment before the next step relies on this one. A dialog that it opened is where we go on.
                if (i < steps.Count - 1 && s.Action != "type") await Screen.SettleAsync(Window, s.Action == "open" ? 4000 : 700, stop);
                stop.ThrowIfCancellationRequested();
                if (s.Action != "type") Follow();
            }
            catch (StepFailed e)
            {
                log.Add($"Step {i + 1} ({s.Action}) didn't run: {e.Message}" + (i < steps.Count - 1 ? " Later steps were skipped." : ""));
                break;
            }
        }
        if (acted) await Screen.SettleAsync(Window, steps[^1].Action == "open" ? 4000 : 1500, stop);
        return string.Join("\n", log);
    }

    async Task<string> StepAsync(Step s, View view, CancellationToken stop)
    {
        var control = view.Map.Find(s.Ref);
        if (s.Ref is not null && control is null) throw new StepFailed($"{s.Ref} isn't in the latest control list.");
        if (s.Draws) { await ui.InvokeAsync(() => Draw(s, view, control)); return "Drawn."; }
        if (s.Action == "wait") { await Task.Delay(Math.Clamp(s.Amount ?? 500, 50, 5000), stop); return "Waited."; }

        if (s.Action != "open") MustBeInFront();
        Point? at = control is not null ? await PlaceOf(control) : s.X is double x && s.Y is double y ? view.Shot.ToScreen(x, y) : null;
        // A place without a ref still gets the name of the control there, so its label can be checked.
        var named = control ?? (at is Point p ? view.Map.Items.Where(c => c.Box.Contains(p)).OrderBy(c => c.Box.Width * c.Box.Height).FirstOrDefault() : null);
        bool keys = s.Action is "type" or "key";
        var landing = at is Point q && !keys ? Native.GetAncestor(Native.WindowFromPoint(new() { X = q.X, Y = q.Y }), 2) : Window;
        if (landing == IntPtr.Zero) landing = Window;
        if (s.Action != "open") Private.Check(landing);
        if (at is not null && Native.IsOurs(landing)) throw new StepFailed($"That place is covered by the {Product.Name} bar.");
        if (!MayClose && (s.Action is "click" or "double_click" && named is not null && Controls.Closes(named.Name) || s.Action == "key" && Safety.Plain(s.Text!) is "alt+f4" or "ctrl+w" or "ctrl+f4"))
            throw new StepFailed("That would close a window, and you didn't ask for that.");
        var target = new Target(Native.ProcessName(landing), Native.Title(landing), named?.Name, keys ? await Controls.FocusedAsync() : null);

        if (Safety.Refuse(s, target) is { } no) throw new StepFailed(no);
        // A model always picks something, also when the thing that was asked for isn't there.
        if (Meant is { } meant && s.Action is "click" or "double_click" or "right_click" && named is { Name.Length: > 0 } && !Brain.Fits(meant!, named.Name))
        {
            if (at is Point there2) await ui.InvokeAsync(() => overlay.PointAsync(there2, false)).Task.Unwrap();
            using (Track.Start("wait", "Your answer")) if (!await approve($"I can't see “{meant}” here. Should I click “{named.Name}” instead?", stop)) throw new OperationCanceledException("declined");
            if (Native.IsOurs(Native.GetForegroundWindow())) { Native.SetForegroundWindow(Window); await Task.Delay(120, stop); }
            MustBeInFront();
            if (control is not null) at = await PlaceOf(control);
        }
        if (s.Action == "type" && target.Focus?.CantType == true) throw new StepFailed($"A {target.Focus.Role} has the keyboard, not a field, so there was nowhere to type.");
        if (Coach is not null && s.Action != "open" && await Coach.ShowAsync(s, control is not null ? control.Box : at is Point spot ? new Rectangle(spot.X - 24, spot.Y - 24, 48, 48) : null, named?.Name, stop) is { } shown) return shown;
        if (Safety.Ask(s, target) is { } question)
        {
            if (at is Point show) await ui.InvokeAsync(() => overlay.PointAsync(show, false)).Task.Unwrap();
            using (Track.Start("wait", "Your answer")) if (!await approve(question, stop)) throw new OperationCanceledException("declined");
            // They may have looked elsewhere while deciding.
            if (Native.IsOurs(Native.GetForegroundWindow())) { Native.SetForegroundWindow(Window); await Task.Delay(120, stop); }
            if (s.Action != "open") MustBeInFront();
            if (control is not null) at = await PlaceOf(control);
        }

        switch (s.Action)
        {
            case "click" or "double_click" or "right_click":
                await ui.InvokeAsync(() => overlay.PointAsync(at!.Value, true)).Task.Unwrap();
                stop.ThrowIfCancellationRequested();
                MustBeInFront();
                if (s.Action == "click" && control is not null && await Controls.PressAsync(control)) return $"Pressed “{control.Name}”.";
                await Input.ClickAsync(at!.Value, s.Action == "right_click", s.Action == "double_click" ? 2 : 1, stop);
                return named is null ? "Clicked." : $"Clicked “{named.Name}”.";
            case "drag":
                var end = view.Shot.ToScreen(s.X2!.Value, s.Y2!.Value);
                await ui.InvokeAsync(() => overlay.PointAsync(at!.Value, true)).Task.Unwrap();
                var glide = ui.InvokeAsync(() => overlay.PointAsync(end, false)).Task.Unwrap();
                await Input.DragAsync(at!.Value, end, stop);
                await glide;
                return "Dragged.";
            case "scroll":
                var r = Native.VisibleRect(Window);
                await Input.ScrollAsync(at ?? new Point(r.X + r.Width / 2, r.Y + r.Height / 2), s.Amount!.Value, stop);
                return "Scrolled.";
            case "type":
                var begun = Environment.TickCount64;
                await Input.TypeAsync(s.Text!, Native.GetForegroundWindow(), stop, Hands is null ? null : () => Hands.ActedSince(begun));
                return $"Typed “{(s.Text!.Length > 60 ? s.Text[..58] + "…" : s.Text).ReplaceLineEndings(" ")}”.";
            case "key":
                stop.ThrowIfCancellationRequested();
                Input.Press(s.Text!);
                return $"Pressed {s.Text}.";
            case "open":
                var before = Native.GetForegroundWindow();
                var title = Native.Title(before);
                bool place = Apps.IsPlace(s.Text!);
                if (await Apps.OpenAsync(s.Text!, s.With) is var there && there != IntPtr.Zero)
                {
                    await BringAsync(there);
                    if (Native.ProcessId(Native.GetForegroundWindow()) != Native.ProcessId(there)) throw new StepFailed($"{s.Text} is open, but Windows didn't let me bring it to the front. Click it once, then ask again.");
                    Follow();
                    return $"Went to the open {s.Text} window.";
                }
                // Wait for its window, so the next step doesn't go to the old one.
                for (int i = 0; i < 100; i++)
                {
                    await Task.Delay(100, stop);
                    var now = Native.GetForegroundWindow();
                    // Office shows a splash picture first. Real windows can be resized. Some small apps can't, so after 5 seconds anything counts.
                    bool real = i > 50 || (Native.GetWindowLong(now, -16) & 0x40000) != 0;
                    // A web page can come as a tab in the browser that is in front already.
                    bool tab = place && now == before && Native.Title(now) != title;
                    if (real && (now != before || tab) && now != IntPtr.Zero && !Native.IsOurs(now) && Native.Title(now).Length > 0)
                    {
                        Follow();
                        if (!place) Apps.Came?.Invoke(s.Text!, Native.ProcessName(now));
                        return $"Opened {s.Text}.";
                    }
                }
                if (place && Apps.IsBrowser(Native.GetForegroundWindow())) { Follow(); return $"Opened {s.Text}."; }
                throw new StepFailed($"I asked Windows to open {s.Text}, but no window came up.");
        }
        throw new StepFailed("Unknown action.");
    }

    static async Task<Point> PlaceOf(Control c)
    {
        if (await Controls.LocateAsync(c) is not { } box) throw new StepFailed($"“{c.Name}” is no longer there.");
        // A tall document or a wide field can reach outside the window. Its visible part was measured before.
        var seen = Rectangle.Intersect(box, c.Box);
        if (seen.Width > 2 && seen.Height > 2) box = seen;
        return new Point(box.X + box.Width / 2, box.Y + box.Height / 2);
    }

    void Draw(Step s, View view, Control? c)
    {
        Rectangle Area()
        {
            if (c is not null) return c.Box;
            Point a = view.Shot.ToScreen(s.X!.Value, s.Y!.Value), b = view.Shot.ToScreen(s.X2!.Value, s.Y2!.Value);
            return Rectangle.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
        }
        switch (s.Action)
        {
            case "circle": overlay.Box(Area(), true, s.Text); break;
            case "box": overlay.Box(Area(), false, s.Text); break;
            case "arrow": overlay.Arrow(view.Shot.ToScreen(s.X!.Value, s.Y!.Value), view.Shot.ToScreen(s.X2!.Value, s.Y2!.Value), s.Text); break;
            case "label": overlay.Label(view.Shot.ToScreen(s.X!.Value, s.Y!.Value), s.Text!); break;
            default: overlay.ClearMarks(); break;
        }
    }
}
