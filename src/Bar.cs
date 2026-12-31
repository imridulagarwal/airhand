using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Airhand;

/// The small bar at the top of the screen: type here, read answers, allow or stop.
sealed class Bar : Window
{
    static readonly Brush Back = Look.Back, Edge = Look.Edge, Text = Look.Text, Quiet = Look.Quiet, Accent = Look.Accent, Raised = Look.Raised, Red = Look.Red, Green = Look.Green;

    readonly System.Windows.Shapes.Ellipse dot = new() { Width = 10, Height = 10, Margin = new(2, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center, Fill = Look.Quiet };
    readonly TextBox field = new() { Background = Brushes.Transparent, Foreground = Text, CaretBrush = Text, BorderThickness = new(0), FontSize = 16, VerticalContentAlignment = VerticalAlignment.Center };
    readonly TextBlock hint = new() { Text = "Ask or tell me what to do", Foreground = Quiet, FontSize = 16, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new(3, 0, 0, 0) };
    readonly Button stop, pause, activity, settings;
    readonly TextBlock message = new() { Foreground = Text, FontSize = 14.5, TextWrapping = TextWrapping.Wrap, LineHeight = 21 };
    readonly TextBlock words = new() { Foreground = Text, FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, LineHeight = 23, Margin = new(0, 0, 0, 6), Visibility = Visibility.Collapsed };
    /// A wave that moves with the voice.
    readonly StackPanel level = new() { Orientation = Orientation.Horizontal, Height = 34, Margin = new(0, 8, 0, 2), Visibility = Visibility.Collapsed };
    readonly double[] waves = new double[56];
    readonly Border line;
    readonly Action<bool> run;
    readonly Border card;
    readonly TextBlock cost = new() { Foreground = Quiet, FontSize = 12, Margin = new(0, 6, 0, 0), Visibility = Visibility.Collapsed };
    readonly StackPanel choices = new() { Orientation = Orientation.Horizontal, Margin = new(0, 12, 0, 2), Visibility = Visibility.Collapsed };
    readonly Border below;
    TaskCompletionSource<bool>? question;
    IntPtr handle, previous;

    public event Action<string>? Asked;
    public event Action? Stopped, PausePressed, SettingsWanted, ActivityWanted, Typing;

    // --- Going away by itself

    /// Leaves the screen a few seconds after there is nothing new to read.
    public bool AutoHide { get; set; } = true;
    /// For a question: the answer comes here, so the bar waits for it.
    public bool Stay { get; set; }
    readonly System.Windows.Threading.DispatcherTimer away = new();
    /// When they last wanted to type.
    long typing = -100000;
    /// Fading out. Anything that opens the bar meanwhile wins.
    bool leaving;

    void Leave(double seconds, bool again = true)
    {
        if (!again && away.IsEnabled) return;
        away.Stop();
        if (!AutoHide) return;
        away.Interval = TimeSpan.FromSeconds(seconds);
        away.Start();
    }

    void Away()
    {
        away.Stop();
        if (!IsVisible) return;
        // Not while somebody reads, types or has to decide.
        if (Stay || question is not null || IsMouseOver || field.Text.Length > 0 || IsActive && Environment.TickCount64 - typing < 20000) { Leave(3); return; }
        if (IsActive) GiveBack();
        leaving = true;
        Look.Animate(card, OpacityProperty, 1, 0, 220, () => { if (leaving) Hide(); leaving = false; card.BeginAnimation(OpacityProperty, null); card.Opacity = 1; });
    }

    /// `state` is null when nothing runs, else whether it is held.
    public void Holding(bool? held)
    {
        pause.Visibility = held is null ? Visibility.Collapsed : Visibility.Visible;
        pause.Content = held == true ? "Continue" : "Pause";
        Look.Repaint(pause, held == true ? Accent : Raised);
    }

    public Bar()
    {
        Title = Product.Name;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        SizeToContent = SizeToContent.Height;
        Width = 560;
        FontFamily = new("Segoe UI");
        System.Windows.Automation.AutomationProperties.SetName(field, "Ask " + Product.Name);
        away.Tick += (_, _) => Away();

        stop = Look.Button("Stop", Red, () => Stopped?.Invoke());
        stop.Visibility = Visibility.Collapsed;
        pause = Look.Button("Pause", Raised, () => PausePressed?.Invoke());
        pause.Visibility = Visibility.Collapsed;
        activity = Look.Sign(Look.Chart, Brushes.Transparent, () => ActivityWanted?.Invoke(), 15, "What was done, and how fast");
        settings = Look.Sign(Look.Gear, Brushes.Transparent, () => SettingsWanted?.Invoke(), 15, "Settings");
        settings.Margin = new(0);

        var row = new DockPanel { LastChildFill = true, Height = 40 };
        DockPanel.SetDock(dot, Dock.Left);
        DockPanel.SetDock(settings, Dock.Right);
        foreach (var b in new[] { stop, pause, activity }) DockPanel.SetDock(b, Dock.Right);
        row.Children.Add(dot);
        row.Children.Add(settings);
        row.Children.Add(activity);
        row.Children.Add(stop);
        row.Children.Add(pause);
        row.Children.Add(new Grid { Children = { hint, field } });

        below = new Border
        {
            Visibility = Visibility.Collapsed, BorderBrush = Edge, BorderThickness = new(0, 1, 0, 0), Margin = new(0, 8, 0, 0), Padding = new(2, 10, 2, 4),
            Child = new StackPanel { Children = { words, new ScrollViewer { MaxHeight = 260, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = message }, level, choices, cost } },
        };
        (line, run) = Look.Runner(520);
        line.Margin = new(2, 6, 2, 0);
        for (int i = 0; i < waves.Length; i++) level.Children.Add(new Border { Width = 5, Height = 4, CornerRadius = new(2.5), Margin = new(0, 0, 4, 0), Background = Green, VerticalAlignment = VerticalAlignment.Center });
        card = new Border { Background = Back, BorderBrush = Edge, BorderThickness = new(1), CornerRadius = new(14), Padding = new(14, 8, 10, 8), Child = new StackPanel { Children = { row, line, below } } };
        card.MouseLeftButtonDown += (_, e) => { if (e.OriginalSource is not TextBox) try { DragMove(); } catch (InvalidOperationException) { } };
        Content = card;

        field.TextChanged += (_, _) =>
        {
            hint.Visibility = field.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (field.Text.Length == 1) Typing?.Invoke();
        };
        field.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && field.Text.Trim().Length > 0) { var t = field.Text.Trim(); field.Clear(); e.Handled = true; GiveBack(); Asked?.Invoke(t); }
            else if (e.Key == Key.Escape) { e.Handled = true; if (field.Text.Length > 0) field.Clear(); else { GiveBack(); if (stop.Visibility != Visibility.Visible) Hide(); } }
        };
        // Clicking the field is the only way the bar takes the keyboard. Its buttons don't.
        field.PreviewMouseLeftButtonDown += (_, _) => TakeKeyboard();
        SourceInitialized += (_, _) =>
        {
            handle = new WindowInteropHelper(this).Handle;
            Quieten(true);
            Native.SetWindowLong(handle, Native.GWL_EXSTYLE, Native.GetWindowLong(handle, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW);
            Native.SetWindowDisplayAffinity(handle, Native.WDA_EXCLUDEFROMCAPTURE);
        };
    }

    void Quieten(bool on)
    {
        int s = Native.GetWindowLong(handle, Native.GWL_EXSTYLE);
        Native.SetWindowLong(handle, Native.GWL_EXSTYLE, on ? s | Native.WS_EX_NOACTIVATE : s & ~Native.WS_EX_NOACTIVATE);
    }

    void TakeKeyboard()
    {
        typing = Environment.TickCount64;
        var now = Native.GetForegroundWindow();
        if (!Native.IsOurs(now)) previous = now;
        Quieten(false);
        Activate();
        Native.SetForegroundWindow(handle);
        field.Focus();
    }

    /// Hands the keyboard back to the app they were in, so the next step lands there.
    void GiveBack()
    {
        Quieten(true);
        if (previous != IntPtr.Zero && Native.IsWindow(previous)) Native.SetForegroundWindow(previous);
    }

    public void Open(bool typing)
    {
        var at = Native.GetForegroundWindow();
        leaving = false;
        if (!IsVisible)
        {
            Show();
            var (_, work, scale) = Native.MonitorOf(at);
            Native.SetWindowPos(handle, Native.HWND_TOPMOST, work.X + (work.Width - (int)(Width * scale)) / 2, work.Y + (int)(14 * scale), 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
            Look.Arrive(card, 0, -24);
        }
        card.BeginAnimation(OpacityProperty, null);
        card.Opacity = 1;
        if (typing) { TakeKeyboard(); Leave(20); }
    }

    /// After a short press of the talk key: shows the bar, or takes it away.
    public void Peek(string text)
    {
        if (IsVisible) { away.Stop(); if (IsActive) GiveBack(); Hide(); return; }
        Open(false);
        if (text.Length > 0) Say(text);
        Leave(6);
    }

    public void Toggle()
    {
        if (IsVisible && IsActive) { GiveBack(); Hide(); } else Open(true);
    }

    /// `ours` is false while a message is shown that nobody can stop.
    public void Working(string text, bool ours = true) { dot.Fill = Accent; Look.Breathe(dot, true); run(true); stop.Visibility = ours ? Visibility.Visible : Visibility.Collapsed; Cost(""); Say(text); if (ours) Leave(4, false); else away.Stop(); }
    public void Waiting(string text) { dot.Fill = Look.Amber; Look.Breathe(dot, false); run(false); stop.Visibility = Visibility.Visible; Say(text); Leave(4, false); }
    public void Listening(string text) { away.Stop(); dot.Fill = Red; Look.Breathe(dot, true); run(false); Cost(""); Say(text); }
    /// How loud the microphone is, 0 to 1. Null hides it.
    public void Level(double? now)
    {
        if (now is not { } n) { level.Visibility = Visibility.Collapsed; Array.Clear(waves); return; }
        level.Visibility = Visibility.Visible;
        // The newest sound is on the right and moves away to the left.
        Array.Copy(waves, 1, waves, 0, waves.Length - 1);
        waves[^1] = n;
        for (int i = 0; i < waves.Length; i++) ((Border)level.Children[i]).Height = 4 + 30 * waves[i];
    }
    /// What they said, as it is recognised and while it runs. Empty hides it.
    public void Words(string text) { words.Text = text; words.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed; }
    public void Finished(string text, bool good) { dot.Fill = good ? Green : Red; Look.Breathe(dot, false); run(false); stop.Visibility = Visibility.Collapsed; Say(text); Stay = false; Leave(Math.Clamp((good ? 3 : 5) + text.Length / 16.0, 4, 25)); }
    public void Cost(string text) { cost.Text = text; cost.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed; }

    public static async Task DrawAsync(string folder)
    {
        var bar = new Bar { Left = 200, Top = 200 };
        bar.Show();
        async Task Save(string name, FrameworkElement? of = null)
        {
            await Task.Delay(400);
            var v = of ?? (FrameworkElement)bar.Content;
            var picture = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(v.ActualWidth * 1.5), (int)(v.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
            picture.Render(v);
            var png = new System.Windows.Media.Imaging.PngBitmapEncoder { Frames = { System.Windows.Media.Imaging.BitmapFrame.Create(picture) } };
            using var f = System.IO.File.Create(System.IO.Path.Combine(folder, name + ".png"));
            png.Save(f);
        }
        bar.Finished("Ready. Hold Left Alt and talk, or press Ctrl+Shift+Space to type. Press Esc twice to stop me.", true);
        await Save("1-ready");
        bar.Working("Opening Excel…");
        bar.Holding(false);
        await Save("2-working");
        bar.Waiting("Task 1 is paused.");
        bar.Holding(true);
        await Save("2-paused");
        bar.Holding(null);
        bar.Words("Open Excel and make a monthly");
        bar.Listening("Let go of the key to run this. Press Esc to cancel.");
        for (int i = 0; i < 60; i++) bar.Level(0.15 + 0.8 * Math.Abs(Math.Sin(i * 0.45) * Math.Sin(i * 0.13)));
        await Save("4-listening");
        bar.Level(null);
        bar.Words("Click send");
        _ = bar.AskAsync("Click “Send” in “Quarterly review - Message (HTML)”?", CancellationToken.None);
        await Save("3-question");
        bar.Close();

        // The task list in every state, without running anything.
        TaskCompletionSource<string> hold = new(), first = new();
        var jobs = new Jobs { Run = j => j.Number == 1 ? first.Task : hold.Task };
        var panel = new TaskPanel(jobs);
        var one = jobs.Add("Slides about our new branch", false, IntPtr.Zero); one.File = ("powerpoint", "x"); jobs.Ready(one);
        var two = jobs.Add("Build a financial model, revenue 250 crore growing 12 percent", false, IntPtr.Zero); jobs.Ready(two);
        var three = jobs.Add("Write an email to Priya about Monday", false, IntPtr.Zero); jobs.Ready(three);
        var four = jobs.Add("EMI schedule for 25 lakh at 8.5 percent", false, IntPtr.Zero); jobs.Ready(four);
        var five = jobs.Add("Budget for the team offsite", false, IntPtr.Zero); five.State = JobState.Choice; five.Question = ("Who should make this in Excel?", [("Claude add-in", "Claude"), ("This computer", "local")]);
        first.SetResult("The slides are ready. Please read them before you use them.");
        await Task.Delay(50);
        two.Note = "Building “P&L”…";
        jobs.Tell();
        await Save("5-tasks", (FrameworkElement)panel.Content);
        jobs.First(four);
        await Save("6-tasks-moved", (FrameworkElement)panel.Content);
        panel.Close();

        using var watch = new InputWatch();
        var set = new SettingsWindow { Settings = new(), Watch = watch, SetKeys = (_, _) => null, Changed = () => { }, OpenModels = () => { }, OpenMemory = () => { }, OpenActivity = () => { }, ChatGptModels = () => Task.FromResult(new List<Codex.Model>()), SignIn = () => Task.CompletedTask };
        var page = Look.Window("Settings", 640, 1000, new Border { Background = Look.Back, Child = set.Page() });
        page.ShowActivated = false;
        page.Show();
        await Save("7-settings", (FrameworkElement)page.Content);
        page.Close();

        var hello = new Welcome { Settings = new(), GetModel = () => { }, UseChatGpt = () => { } };
        var greet = Look.Window("Welcome", 620, 610, new Border { Background = Look.Back, Child = hello.Page() });
        greet.ShowActivated = false;
        greet.Show();
        await Save("0-welcome", (FrameworkElement)greet.Content);
        greet.Close();

        // The activity window in every theme, with made-up requests.
        var place = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "airhand-shot-memory.json");
        System.IO.File.Delete(place);
        var memory = new Memory(place);
        await memory.LearnAsync("when I say Outlook I mean my open Inbox window", [("OUTLOOK", "Inbox - person@example.com - Outlook")], null, CancellationToken.None);
        await memory.LearnAsync("budgets are always in lakh", [], null, CancellationToken.None);
        memory.Names("Nadia, Priya, Rohit");
        memory.Opened("notes", "ONENOTE");
        memory.Used("make a tracker for our vendors", false, "EXCEL", "Vendors.xlsx", "done");
        Settings.Forget = true;
        foreach (var (theme, _, _) in Look.Themes)
        {
            Look.Use(theme);
            var activity = new ActivityWindow(memory, new Settings { Theme = theme }) { Sample = SelfTest.Samples() };
            activity.Unfold(activity.Sample[1].When);
            foreach (var tab in new[] { "done", "speed", "memory" })
            {
                var w = Look.Window("Activity", 880, tab == "speed" ? 1150 : 900, activity.Page(tab));
                w.ShowActivated = false;
                w.Show();
                await Save($"9-{theme}-{tab}", (FrameworkElement)w.Content);
                w.Content = null;
                w.Close();
            }
            var small = new Bar { Left = 200, Top = 200 };
            small.Show();
            small.Words("Open Excel and make a monthly budget");
            small.Working("Opening Excel…");
            small.Holding(false);
            await Save($"9-{theme}-bar", (FrameworkElement)small.Content);
            small.Close();
        }
        System.IO.File.Delete(place);
        Look.Use(null);
        ModelStore.OnlyOurs = true;
        var models = new ModelsWindow(new Settings(), () => { });
        models.Window.Height = 1000;
        models.Show(false);
        for (int i = 0; i < 40 && !models.Listed; i++) await Task.Delay(500);
        ((ScrollViewer)models.Window.Content).Background = Look.Back;
        await Save("8-models", (FrameworkElement)models.Window.Content);
    }

    void Say(string text)
    {
        if (question is not null) return;
        if (message.Text != text && IsVisible) Look.Animate(message, OpacityProperty, 0.35, 1, 160);
        message.Text = text;
        below.Visibility = Visibility.Visible;
    }

    /// Shows a question. Only a click on Allow, or Stop, answers it.
    public async Task<bool> AskAsync(string text, CancellationToken stop)
    {
        Open(false);
        var q = question = new(TaskCreationOptions.RunContinuationsAsynchronously);
        message.Text = text;
        below.Visibility = Visibility.Visible;
        choices.Children.Add(Look.Button("Allow", Accent, () => q.TrySetResult(true)));
        choices.Children.Add(Look.Button("Don't", Raised, () => q.TrySetResult(false)));
        ((Button)choices.Children[0]).Margin = new(0);
        choices.Visibility = Visibility.Visible;
        using var r = stop.Register(() => q.TrySetCanceled(stop));
        try { return await q.Task; }
        finally { choices.Children.Clear(); choices.Visibility = Visibility.Collapsed; question = null; }
    }
}
