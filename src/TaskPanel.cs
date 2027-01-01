using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Airhand;

/// The list of tasks that floats at the right edge of the screen. Never takes the keyboard.
sealed class TaskPanel : Window
{
    const double Wide = 312;

    readonly Jobs jobs;
    readonly StackPanel cards = new();
    readonly TextBlock head = Look.Words("Tasks", 13, Look.Quiet, true);
    readonly Button fold;
    readonly Border frame;
    readonly Dictionary<Job, Card> shown = [];
    readonly DispatcherTimer clean = new() { Interval = TimeSpan.FromSeconds(2) };
    bool folded, placed;
    IntPtr handle;

    public event Action<Job, string>? Chosen;
    public event Action<Job>? Cancelled, Sooner, Opened, PausePressed;
    /// Whether the person holds the running task.
    public Func<bool> Held { get; init; } = () => false;

    public TaskPanel(Jobs jobs)
    {
        this.jobs = jobs;
        Title = Product.Name + " tasks";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = ShowActivated = false;
        SizeToContent = SizeToContent.Height;
        Width = Wide;
        FontFamily = new("Segoe UI");
        UseLayoutRounding = true;

        fold = Look.Button("–", Brushes.Transparent, () => { folded = !folded; Refresh(); }, 13, "Fold the list");
        var top = new DockPanel { Margin = new(4, 0, 0, 6), Background = Brushes.Transparent, Cursor = Cursors.SizeAll };
        DockPanel.SetDock(fold, Dock.Right);
        top.Children.Add(fold);
        head.VerticalAlignment = VerticalAlignment.Center;
        top.Children.Add(head);
        top.MouseLeftButtonDown += (_, _) => { try { DragMove(); } catch (InvalidOperationException) { } };
        frame = new Border { Background = Look.Back, BorderBrush = Look.Edge, BorderThickness = new(1), CornerRadius = new(14), Padding = new(10, 6, 8, 10), Child = new StackPanel { Children = { top, new ScrollViewer { MaxHeight = 520, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = cards } } } };
        Content = frame;
        SourceInitialized += (_, _) =>
        {
            handle = new WindowInteropHelper(this).Handle;
            Native.SetWindowLong(handle, Native.GWL_EXSTYLE, Native.GetWindowLong(handle, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
            Native.SetWindowDisplayAffinity(handle, Native.WDA_EXCLUDEFROMCAPTURE);
        };
        jobs.Changed += Refresh;
        clean.Tick += (_, _) => Clean();
    }

    /// Finished tasks leave after a while, but not while somebody is looking at them.
    void Clean()
    {
        if (IsMouseOver) return;
        // A failed task that nobody gives to another model doesn't stay on the screen for ever.
        foreach (var j in jobs.All.Where(j => j.State == JobState.Choice && j.Failure is not null && DateTime.UtcNow - j.Since > TimeSpan.FromMinutes(2)).ToList()) jobs.GiveUp(j);
        foreach (var j in jobs.All.Where(j => j.Over && DateTime.UtcNow - j.Ended > TimeSpan.FromSeconds(j.State == JobState.Failed ? 90 : j.File is not null ? 45 : 14)).ToList()) jobs.Dismiss(j);
        if (jobs.All.Count == 0) clean.Stop();
    }

    void Refresh()
    {
        foreach (var gone in shown.Keys.Except(jobs.All).ToList()) { cards.Children.Remove(shown[gone].View); shown.Remove(gone); }
        if (jobs.All.Count == 0) { Hide(); return; }
        clean.Start();
        for (int i = 0; i < jobs.All.Count; i++)
        {
            var j = jobs.All[i];
            bool fresh = !shown.TryGetValue(j, out var card);
            if (fresh) shown[j] = card = new Card(this, j);
            int at = cards.Children.IndexOf(card!.View);
            if (at != i)
            {
                if (at >= 0) cards.Children.RemoveAt(at);
                cards.Children.Insert(Math.Min(i, cards.Children.Count), card.View);
                Look.Arrive(card.View, fresh ? 40 : 0, fresh ? 0 : at > i ? 26 : -26);
            }
            card.Update(jobs);
        }
        int open = jobs.All.Count(j => !j.Over), line = jobs.All.Count(j => j.State == JobState.Waiting), asks = jobs.All.Count(j => j.State == JobState.Choice);
        head.Text = open == 0 ? "All done" : jobs.Running is { } now ? $"Working on task {now.Number}{(line > 0 ? $", {line} in line" : "")}{(asks > 0 ? $", {asks} for you" : "")}" : asks > 0 ? "Waiting for your answer" : "Tasks";
        fold.Content = folded ? "+" : "–";
        cards.Visibility = folded ? Visibility.Collapsed : Visibility.Visible;
        if (!IsVisible)
        {
            Show();
            if (!placed)
            {
                placed = true;
                var (_, work, scale) = Native.MonitorOf(Native.GetForegroundWindow());
                Native.SetWindowPos(handle, Native.HWND_TOPMOST, work.Right - (int)((Wide + 14) * scale), work.Y + (int)(work.Height * 0.16), 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
            }
            Look.Arrive(frame, 40, 0);
        }
    }

    sealed class Card
    {
        public Border View { get; }
        readonly TaskPanel panel;
        readonly Job job;
        readonly System.Windows.Shapes.Ellipse dot = new() { Width = 9, Height = 9, Margin = new(0, 6, 9, 0), VerticalAlignment = VerticalAlignment.Top };
        readonly TextBlock title = Look.Words("", 13.5, null, true), note = Look.Words("", 12.5, Look.Quiet);
        readonly Button sooner, cancel, pause;
        readonly WrapPanel options = new() { Margin = new(0, 8, 0, 0), Visibility = Visibility.Collapsed };
        readonly Border line;
        readonly Action<bool> run;
        object? asked;

        public Card(TaskPanel panel, Job job)
        {
            this.panel = panel;
            this.job = job;
            sooner = Look.Button("↑", Brushes.Transparent, () => panel.Sooner?.Invoke(job), 13, $"Do task {job.Number} next");
            cancel = Look.Button("✕", Brushes.Transparent, () => panel.Cancelled?.Invoke(job), 12, $"Cancel task {job.Number}");
            pause = Look.Sign(Look.Pause, Brushes.Transparent, () => panel.PausePressed?.Invoke(job), 12, $"Pause task {job.Number}");
            sooner.Margin = cancel.Margin = pause.Margin = new(0);
            sooner.VerticalAlignment = cancel.VerticalAlignment = pause.VerticalAlignment = VerticalAlignment.Top;
            (line, run) = Look.Runner(Wide - 60);
            line.Margin = new(0, 8, 0, 0);
            title.TextWrapping = TextWrapping.NoWrap;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            var row = new DockPanel();
            DockPanel.SetDock(dot, Dock.Left);
            DockPanel.SetDock(cancel, Dock.Right);
            DockPanel.SetDock(sooner, Dock.Right);
            DockPanel.SetDock(pause, Dock.Right);
            row.Children.Add(dot);
            row.Children.Add(cancel);
            row.Children.Add(pause);
            row.Children.Add(sooner);
            row.Children.Add(new StackPanel { Children = { title, note, options, line } });
            View = new Border { Background = Look.Card, CornerRadius = new(10), Padding = new(10, 7, 4, 9), Margin = new(0, 0, 2, 6), Child = row };
            View.MouseLeftButtonUp += (_, _) => { if (job.File is not null) panel.Opened?.Invoke(job); };
            View.ToolTip = job.Text;
        }

        public void Update(Jobs jobs)
        {
            title.Text = $"{job.Number}. {job.Title}";
            int place = jobs.All.Where(j => j.State == JobState.Waiting).ToList().IndexOf(job);
            note.Text = job.State == JobState.Waiting ? (place == 0 && jobs.Running is null ? "Starting…" : place == 0 ? "Next in line" : $"Number {place + 1} in line") : job.Question?.Text ?? (job.Note.Length > 170 ? job.Note[..168] + "…" : job.Note);
            dot.Fill = job.State switch { JobState.Running => Look.Accent, JobState.Paused or JobState.Choice => Look.Amber, JobState.Done => job.Sure ? Look.Green : Look.Amber, JobState.Failed => Look.Red, _ => Look.Quiet };
            Look.Breathe(dot, job.State is JobState.Running or JobState.Sorting or JobState.Choice);
            run(job.State is JobState.Running or JobState.Sorting);
            sooner.Visibility = job.State == JobState.Waiting && place > 0 ? Visibility.Visible : Visibility.Collapsed;
            bool runs = job.State is JobState.Running or JobState.Paused, held = runs && panel.Held();
            pause.Visibility = runs ? Visibility.Visible : Visibility.Collapsed;
            pause.Content = held ? Look.Play : Look.Pause;
            pause.ToolTip = held ? "Continue" : "Pause";
            System.Windows.Automation.AutomationProperties.SetName(pause, (held ? "Continue task " : "Pause task ") + job.Number);
            // On a finished task, the cross only takes the card away.
            System.Windows.Automation.AutomationProperties.SetName(cancel, job.Over ? "Hide" : $"Cancel task {job.Number}");
            cancel.ToolTip = job.Over ? "Hide" : "Cancel";
            View.Cursor = job.File is not null ? Cursors.Hand : null;
            View.Opacity = job.State == JobState.Cancelled ? 0.6 : 1;
            if (Equals(asked, job.Question)) return;
            asked = job.Question;
            options.Children.Clear();
            foreach (var (label, value) in job.Question?.Options ?? [])
            {
                var b = Look.Button(label, options.Children.Count == 0 ? Look.Accent : Look.Raised, () => panel.Chosen?.Invoke(job, value), 12.5);
                b.Margin = new(0, 0, 6, 4);
                options.Children.Add(b);
            }
            options.Visibility = options.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
