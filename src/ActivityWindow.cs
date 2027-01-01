using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Airhand;

/// The pages of one window: the conversation, what was done, how fast it was, routines and reminders, and what the app remembers.
sealed partial class ActivityWindow(Memory memory, Settings settings, Plans plans, Action<string> run)
{
    static readonly (string Label, string Value)[] Tabs = [("Conversation", "talk"), ("What was done", "done"), ("Performance", "speed"), ("Routines and reminders", "plans"), ("Memory", "memory")];
    static readonly (string Kind, string Label, SolidColorBrush Colour)[] Kinds = [("model", "Model", Look.One), ("tool", "Tools", Look.Two), ("speech", "Speech", Look.Three), ("wait", "Waiting", Look.Rest)];

    Window? window;
    readonly ContentControl body = new() { Focusable = false };
    string tab = "done", show = "all";
    int days = 7;
    readonly HashSet<DateTime> opened = [];
    /// For drawing the pages without the person's own data.
    internal List<Entry>? Sample;

    public void Open(string which)
    {
        tab = which;
        if (window is null)
        {
            window = Look.Window($"{Product.Name} – Activity", 880, 760, Page(which));
            Action again = () => window?.Dispatcher.BeginInvoke(() => { if (window?.IsVisible == true && !(tab is "memory" or "plans" && body.IsKeyboardFocusWithin)) Fill(); });
            Activity.Changed += again;
            memory.Changed += again;
            plans.Changed += again;
            window.Closed += (_, _) => { Activity.Changed -= again; memory.Changed -= again; plans.Changed -= again; window = null; };
        }
        else window.Content = Page(which);
        Look.Front(window);
    }

    internal FrameworkElement Page(string which)
    {
        tab = which;
        // The old frame lets go of the body first.
        if (body.Parent is Border was) was.Child = null;
        var head = new DockPanel { Margin = new(22, 16, 18, 12) };
        var logo = Look.Logo(34);
        logo.Margin = new(0, 0, 12, 0);
        head.Children.Add(logo);
        var tabs = Look.Choice(Tabs, tab, v => { tab = v; Fill(); });
        tabs.VerticalAlignment = VerticalAlignment.Center;
        tabs.Margin = new(0, 6, 0, 0);
        head.Children.Add(tabs);
        var all = new DockPanel { Background = Look.Back };
        DockPanel.SetDock(head, Dock.Top);
        all.Children.Add(head);
        all.Children.Add(new Border { Child = body });
        Fill();
        return all;
    }

    void Fill()
    {
        if (tab == "talk") { Talk(); return; }
        talk = null;
        var page = new StackPanel { Margin = new(22, 0, 18, 22) };
        switch (tab) { case "plans": Planned(page); break; case "speed": Speed(page); break; case "memory": Remember(page); break; default: Done(page); break; }
        body.Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = page, Focusable = false };
    }

    List<Entry> All => Sample ?? Activity.Load();

    // --- Small parts

    internal static string Time(double s) => s < 9.95 ? $"{s:0.0} s" : s < 90 ? $"{s:0} s" : s < 5400 ? $"{(int)s / 60} min {(int)s % 60} s" : $"{s / 3600:0.0} h";
    static string Day(DateTime t) => t.Date == DateTime.Today ? "Today" : t.Date == DateTime.Today.AddDays(-1) ? "Yesterday" : t.ToString("d MMM");
    static TextBlock Say(StackPanel to, string s, double below = 8) { var t = Look.Words(s, 13, Look.Quiet); t.Margin = new(0, 0, 0, below); to.Children.Add(t); return t; }
    static void Title(StackPanel to, string s) { var t = Look.Words(s, 16, null, true); t.Margin = new(0, 16, 0, 8); to.Children.Add(t); }
    static Border Card(UIElement child) => new() { Background = Look.Card, CornerRadius = new(10), Padding = new(14, 10, 14, 11), Margin = new(0, 0, 0, 8), Child = child };
    static FrameworkElement Dot(Brush colour, double size = 9) => new System.Windows.Shapes.Ellipse { Width = size, Height = size, Fill = colour, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 8, 0) };

    /// One bar, split by where the time went. The gaps show the background.
    static Grid Strip(Func<string, double> of, double height)
    {
        var g = new Grid { Height = height };
        double total = Kinds.Sum(k => of(k.Kind));
        if (total <= 0) return g;
        int n = 0;
        var parts = Kinds.Where(k => of(k.Kind) / total > 0.004).ToList();
        foreach (var (kind, label, colour) in parts)
        {
            g.ColumnDefinitions.Add(new() { Width = new(of(kind), GridUnitType.Star), MinWidth = 3 });
            var b = new Border { Background = colour, Margin = new(0, 0, n < parts.Count - 1 ? 2 : 0, 0), CornerRadius = new(n == 0 ? 3 : 0, n == parts.Count - 1 ? 3 : 0, n == parts.Count - 1 ? 3 : 0, n == 0 ? 3 : 0), ToolTip = $"{label}: {Time(of(kind))}, {of(kind) / total:0%}" };
            Grid.SetColumn(b, n++);
            g.Children.Add(b);
        }
        return g;
    }

    static WrapPanel Legend(Func<string, double>? of = null)
    {
        var row = new WrapPanel { Margin = new(0, 8, 0, 2) };
        double total = of is null ? 0 : Kinds.Sum(k => of(k.Kind));
        foreach (var (kind, label, colour) in Kinds)
        {
            var one = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 0, 22, 4) };
            one.Children.Add(Dot(colour));
            one.Children.Add(Look.Words(of is null ? label : $"{label}  {Time(of(kind))}{(total > 0 ? $", {of(kind) / total:0%}" : "")}", 13, of is null ? Look.Quiet : Look.Text));
            row.Children.Add(one);
        }
        return row;
    }

    static Grid Table(string[] heads, IEnumerable<string[]> rows)
    {
        var g = new Grid();
        for (int i = 0; i < heads.Length; i++) g.ColumnDefinitions.Add(new() { Width = i == 0 ? new(1, GridUnitType.Star) : GridLength.Auto });
        void Row(string[] cells, bool head)
        {
            int at = g.RowDefinitions.Count;
            g.RowDefinitions.Add(new() { Height = GridLength.Auto });
            for (int i = 0; i < cells.Length; i++)
            {
                var t = Look.Words(cells[i], head ? 12.5 : 13.5, head ? Look.Quiet : Look.Text);
                t.TextAlignment = i == 0 ? TextAlignment.Left : TextAlignment.Right;
                t.Margin = new(i == 0 ? 0 : 22, 5, 0, 5);
                if (i > 0) t.TextWrapping = TextWrapping.NoWrap;
                Grid.SetRow(t, at);
                Grid.SetColumn(t, i);
                g.Children.Add(t);
            }
            if (head) { var line = new Border { Height = 1, Background = Look.Edge, VerticalAlignment = VerticalAlignment.Bottom }; Grid.SetRow(line, at); Grid.SetColumnSpan(line, heads.Length); g.Children.Add(line); }
        }
        Row(heads, true);
        foreach (var r in rows) Row(r, false);
        return g;
    }

    static string Who(Entry e) => e.Engine switch { "local" => e.Model.Length > 0 ? e.Model : "This computer, no model", "none" => e.Model.Length > 0 ? e.Model : "No model needed", "chatgpt" => "ChatGPT " + e.Model, _ => e.Engine + " add-in" };

    // --- What was done

    void Done(StackPanel page)
    {
        var all = All;
        var row = Look.Choice([("All", "all"), ("Worked", "Done"), ("Not sure", "Unsure"), ("Failed", "Failed"), ("Stopped", "Cancelled")], show, v => { show = v; Fill(); });
        page.Children.Add(row);
        var some = all.Where(e => show == "all" || e.State == show).Take(150).ToList();
        if (some.Count == 0) { Say(page, settings.KeepLog || Sample is not null ? all.Count == 0 ? "Nothing yet. Everything you ask for from now on is listed here." : "Nothing of this kind." : "Keeping a history is off. Turn it on in the settings under “History”.").Margin = new(0, 8, 0, 0); return; }
        page.Children.Add(Legend());
        foreach (var e in some)
        {
            var name = Look.Words(e.Request.Length > 160 ? e.Request[..158] + "…" : e.Request, 14, null, true);
            var time = Look.Words(Time(e.Busy), 14);
            time.Margin = new(14, 0, 0, 0);
            var top = new DockPanel();
            DockPanel.SetDock(time, Dock.Right);
            var dot = Dot(e.State switch { "Done" => Look.Green, "Unsure" => Look.Amber, "Failed" => Look.Red, _ => Look.Quiet });
            dot.VerticalAlignment = VerticalAlignment.Top;
            dot.Margin = new(0, 6, 9, 0);
            top.Children.Add(time);
            top.Children.Add(dot);
            top.Children.Add(name);
            var state = e.State switch { "Done" => "Worked", "Unsure" => "Not sure", "Failed" => "Failed", _ => "Stopped" };
            var under = Look.Words($"{state}  ·  {Day(e.When)} {e.When:HH:mm}  ·  {Who(e)}{(e.App.Length > 0 ? "  ·  in " + Apps.Called(e.App) : "")}", 12.5, Look.Quiet);
            under.Margin = new(18, 2, 0, 0);
            var strip = Strip(e.Of, 5);
            strip.Margin = new(18, 8, 0, 0);
            var more = new StackPanel { Margin = new(18, 10, 0, 0), Visibility = opened.Contains(e.When) ? Visibility.Visible : Visibility.Collapsed };
            var card = Card(new StackPanel { Children = { top, under, strip, more } });
            card.Cursor = Cursors.Hand;
            card.ToolTip = "Click for every step";
            void Detail()
            {
                if (more.Children.Count > 0) return;
                var note = Look.Words(e.Note, 13.5);
                note.Margin = new(0, 0, 0, 6);
                more.Children.Add(note);
                if (e.Notes.Count > 0) { var n = Look.Words("Used from memory: " + string.Join(" ", e.Notes), 13, Look.Quiet); n.Margin = new(0, 0, 0, 6); more.Children.Add(n); }
                foreach (var p in e.Parts)
                {
                    var line = new DockPanel { Margin = new(0, 2, 0, 2) };
                    var took = Look.Words(Time(p.Seconds), 12.5, Look.Quiet);
                    took.Margin = new(12, 0, 0, 0);
                    DockPanel.SetDock(took, Dock.Right);
                    line.Children.Add(took);
                    line.Children.Add(Dot(Kinds.FirstOrDefault(k => k.Kind == p.Kind).Colour ?? Look.Rest, 7));
                    var tokens = p.Read + p.Wrote > 0 ? $", read {p.Read:N0} and wrote {p.Wrote:N0} tokens" : "";
                    line.Children.Add(Look.Words($"{p.Name}{(p.Where.Length > 0 ? p.Kind == "model" ? $" ({p.Where})" : " in " + Apps.Called(p.Where) : "")}{(p.Failed ? ", failed" : "")}{(p.Note.Length > 0 ? ": " + p.Note : "")}{tokens}", 12.5));
                    more.Children.Add(line);
                }
            }
            if (opened.Contains(e.When)) Detail();
            card.MouseLeftButtonUp += (_, _) =>
            {
                Detail();
                bool open = more.Visibility != Visibility.Visible;
                more.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                if (open) opened.Add(e.When); else opened.Remove(e.When);
            };
            page.Children.Add(card);
        }
        if (all.Count > 150) Say(page, "Only the newest 150 are shown.");
    }

    internal void Unfold(DateTime which) => opened.Add(which);

    // --- Performance

    void Speed(StackPanel page)
    {
        page.Children.Add(Look.Choice([("Today", "1"), ("7 days", "7"), ("30 days", "30"), ("All", "0")], days.ToString(), v => { days = int.Parse(v); Fill(); }));
        var some = All.Where(e => days == 0 || e.When.Date > DateTime.Today.AddDays(-days)).ToList();
        if (some.Count == 0) { Say(page, "No requests in this time.").Margin = new(0, 8, 0, 0); return; }
        var f = Figures.Of(some);

        var tiles = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new(0, 6, 0, 0) };
        void Tile(string label, string value, string more)
        {
            var c = Card(new StackPanel { Children = { Look.Words(label, 12.5, Look.Quiet), Look.Words(value, 24, null, true), Look.Words(more, 12.5, Look.Quiet) } });
            c.Margin = new(0, 0, 8, 0);
            tiles.Children.Add(c);
        }
        int over = f.Done + f.Failed + f.Unsure;
        double work = f.Time["model"] + f.Time["tool"];
        Tile("Requests", f.Tasks.ToString("N0"), $"{f.Done} worked, {f.Failed} failed{(f.Unsure > 0 ? $", {f.Unsure} not sure" : "")}");
        Tile("Worked", over == 0 ? "–" : $"{(double)f.Done / over:0%}", "without the ones you stopped");
        Tile("Usual time", f.Done == 0 ? "–" : Time(f.Median), "half were faster, without waiting");
        Tile("Model's share", work <= 0 ? "–" : $"{f.Time["model"] / work:0%}", "of model and tools");
        page.Children.Add(tiles);

        Title(page, "Where the time goes");
        page.Children.Add(Card(new StackPanel { Children = { Strip(k => f.Time[k], 20), Legend(k => f.Time[k]) } }));
        Say(page, "Model is reading, thinking and writing. Tools are looking at the screen, clicking, typing and building files. They can overlap: a file grows while the model writes.");

        if (f.Days.Count > 1)
        {
            Title(page, "Requests each day");
            page.Children.Add(Card(Columns(f.Days.ToList())));
        }

        Title(page, "Models");
        if (f.Models.Count == 0) Say(page, "No model was needed.");
        else page.Children.Add(Card(Table(["Model", "Requests", "Worked", "Per answer", "Reads", "Writes", "Tokens", "Time"],
            f.Models.Select(m => new[] { m.Name, m.Tasks.ToString("N0"), $"{(double)m.Done / Math.Max(1, m.Tasks):0%}", m.Answers == 0 ? "–" : Time(m.PerAnswer), m.ReadSpeed > 0 ? $"{m.ReadSpeed:0}/s" : "–", m.WriteSpeed > 0 ? $"{m.WriteSpeed:0}/s" : "–", m.Tokens.ToString("N0"), Time(m.Seconds) }))));
        Say(page, "Reads and Writes are tokens a second. A token is about three quarters of a word.");

        Title(page, "Tools");
        if (f.Tools.Count == 0) Say(page, "No tool was used.");
        else page.Children.Add(Card(Table(["Tool", "Times", "Failed", "Each", "Time"], f.Tools.Take(14).Select(t => new[] { char.ToUpper(t.Name[0]) + t.Name[1..].Replace('_', ' '), t.Times.ToString("N0"), t.Failed.ToString("N0"), Time(t.Average), Time(t.Seconds) }))));
    }

    static UIElement Columns(List<DayLine> days)
    {
        const double High = 110;
        int most = Math.Max(1, days.Max(d => d.Done + d.Failed + d.Stopped + d.Unsure));
        var g = new Grid();
        for (int i = 0; i < days.Count; i++)
        {
            var d = days[i];
            g.ColumnDefinitions.Add(new());
            var column = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Width = 22 };
            (int N, SolidColorBrush Colour)[] parts = [(d.Stopped, Look.Rest), (d.Failed, Look.Red), (d.Unsure, Look.Amber), (d.Done, Look.Green)];
            bool top = true;
            foreach (var (n, colour) in parts.Where(p => p.N > 0))
            {
                column.Children.Add(new Border { Background = colour, Height = Math.Max(3, High * n / most - 2), Margin = new(0, 0, 0, 2), CornerRadius = top ? new(4, 4, 0, 0) : new(0) });
                top = false;
            }
            int all = d.Done + d.Failed + d.Stopped + d.Unsure;
            var number = Look.Words(all.ToString(), 12);
            number.HorizontalAlignment = HorizontalAlignment.Center;
            var day = Look.Words(d.Day.ToString("d MMM"), 11.5, Look.Quiet);
            day.HorizontalAlignment = HorizontalAlignment.Center;
            var slot = new StackPanel { Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Bottom, ToolTip = $"{d.Day:d MMMM}: {d.Done} worked, {d.Unsure} not sure, {d.Failed} failed, {d.Stopped} stopped", Children = { number, column, day } };
            Grid.SetColumn(slot, i);
            g.Children.Add(slot);
        }
        var legend = new WrapPanel { Margin = new(0, 10, 0, 0) };
        foreach (var (label, colour) in new[] { ("Worked", Look.Green), ("Not sure", Look.Amber), ("Failed", Look.Red), ("Stopped by you", Look.Rest) }) legend.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 0, 22, 0), Children = { Dot(colour), Look.Words(label, 13, Look.Quiet) } });
        return new StackPanel { Children = { g, legend } };
    }

    // --- Memory

    void Remember(StackPanel page)
    {
        Say(page, "Say “remember that …”, “when I say … I mean …” or “forget …”. Notes that fit a request go to the model that does it. Everything is in one file on this computer.");
        void Switch(string text, bool now, Action<bool> set)
        {
            var b = new CheckBox { Content = Look.Words(text, 14), IsChecked = now, Margin = new(0, 0, 0, 8), VerticalContentAlignment = VerticalAlignment.Center };
            b.Click += (_, _) => { set(b.IsChecked == true); settings.Save(); memory.Learns = settings.Learn; };
            page.Children.Add(b);
        }
        Switch("Remember my requests for 30 days, and learn names, apps and habits from them", settings.Learn, v => settings.Learn = v);
        Switch("Also give fitting notes to ChatGPT or an add-in when it does the task", settings.ShareNotes, v => settings.ShareNotes = v);

        Say(page, "Something new to remember, or names separated by commas:", 0).Margin = new(0, 6, 0, 0);
        var field = Look.Field("A note, or names separated by commas");
        field.Margin = new(0, 4, 0, 8);
        field.MaxLength = 400;
        page.Children.Add(field);
        var row = new WrapPanel { Margin = new(0, 0, 0, 4) };
        var said = Look.Words("", 13, Look.Quiet);
        async void Add(bool names)
        {
            var text = field.Text.Trim();
            if (text.Length < 2) { said.Text = "Write something first."; return; }
            var end = names ? $"Added: {memory.Names(text)}" : await memory.LearnAsync(Memory.Told(text) ?? text, Apps.Open().Select(w => (w.Process, w.Title)).ToList(), null, CancellationToken.None);
            tab = "memory";
            Fill();
            if (body.Content is ScrollViewer { Content: StackPanel p } && p.Children.OfType<TextBlock>().FirstOrDefault(t => (string?)t.Tag == "said") is { } line) line.Text = end;
        }
        var note = Look.Button("Add as a note", Look.Accent, () => Add(false), 13);
        note.Margin = new(0);
        row.Children.Add(note);
        row.Children.Add(Look.Button("Add as names to recognise", Look.Raised, () => Add(true), 13));
        page.Children.Add(row);
        said.Tag = "said";
        said.Margin = new(0, 4, 0, 0);
        page.Children.Add(said);

        if (memory.Often.Take(12).ToList() is { Count: > 0 } habits)
        {
            Title(page, "What you often do");
            Say(page, "Counted from your requests. Something gets on this list after three times on at least two days, and it stays when the requests themselves are gone.");
            foreach (var h in habits)
            {
                var line = new DockPanel();
                var gone = Look.Button("✕", Brushes.Transparent, () => { memory.Remove(h); Fill(); }, 12, "Forget this habit");
                DockPanel.SetDock(gone, Dock.Right);
                line.Children.Add(gone);
                if (h.Kind == "pair")
                {
                    var make = Look.Button("Make it a routine", Look.Raised, () => { plans.Put(new Routine { Name = h.What, Steps = [h.What, h.Then!] }); tab = "plans"; if (window is not null) window.Content = Page("plans"); }, 13);
                    DockPanel.SetDock(make, Dock.Right);
                    line.Children.Add(make);
                }
                line.Children.Add(new StackPanel { Children = { Look.Words(Habits.Say(h), 14), Look.Words($"{h.Times} times, last {Day(h.Last).ToLowerInvariant()}", 12.5, Look.Quiet) } });
                page.Children.Add(Card(line));
            }
        }

        void Group(string title, IEnumerable<Memo> memos, Func<Memo, string> text)
        {
            var list = memos.OrderByDescending(m => m.Last).ToList();
            if (list.Count == 0) return;
            Title(page, title);
            foreach (var m in list)
            {
                var line = new DockPanel();
                var gone = Look.Button("✕", Brushes.Transparent, () => { memory.Remove(m); Fill(); }, 12, "Forget this");
                gone.VerticalAlignment = VerticalAlignment.Top;
                DockPanel.SetDock(gone, Dock.Right);
                line.Children.Add(gone);
                line.Children.Add(new StackPanel { Children = { Look.Words(text(m), 14), Look.Words(m.Uses == 0 ? $"Not used yet, since {Day(m.Made).ToLowerInvariant()}" : $"Used {m.Uses} time{(m.Uses == 1 ? "" : "s")}, last {Day(m.Last).ToLowerInvariant()}", 12.5, Look.Quiet) } });
                page.Children.Add(Card(line));
            }
        }
        var all = memory.All;
        Group("What you told me", all.Where(m => !m.Learned && m.Kind != "name"), m => m.Process is null ? char.ToUpper(m.Text[0]) + m.Text[1..] : $"“{m.Term}” means your open {Apps.Called(m.Process)} window");
        if (all.Where(m => m.Kind == "name").OrderByDescending(m => m.Last).ToList() is { Count: > 0 } people)
        {
            Title(page, "Names I listen for");
            var names = new WrapPanel();
            foreach (var m in people)
            {
                var b = Look.Button(m.Term + "  ✕", Look.Raised, () => { memory.Remove(m); Fill(); }, 13, $"Forget {m.Term}");
                b.Margin = new(0, 0, 6, 6);
                names.Children.Add(b);
            }
            page.Children.Add(names);
        }
        Group("Noticed by myself", all.Where(m => m.Learned && m.Kind != "name"), m => m.Process is null ? m.Text : $"“{m.Term}” opens {Apps.Called(m.Process)}");
        if (memory.History.All is { Count: > 0 } asked)
        {
            Title(page, "Your requests");
            Say(page, $"{asked.Count:N0} request{(asked.Count == 1 ? "" : "s")} since {Day(asked[0].When).ToLowerInvariant()}, with the answers and steps. Older ones than 30 days are deleted. They stay on this computer. ChatGPT only ever gets back what it did itself.");
            var requests = new WrapPanel();
            var read = Look.Button("Read them", Look.Raised, () => { if (window is not null) window.Content = Page("talk"); else { tab = "talk"; Fill(); } }, 13);
            read.Margin = new(0);
            requests.Children.Add(read);
            requests.Children.Add(Look.Button("Delete the requests", Look.Raised, () =>
            {
                if (MessageBox.Show(window!, "Delete all requests and answers? Notes, names and habits stay. This can't be undone.", Product.Name, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes) memory.ClearRequests();
                Fill();
            }, 13));
            page.Children.Add(requests);
        }
        var clear = Look.Button("Forget everything", Look.Red, () =>
        {
            if (MessageBox.Show(window!, "Forget all notes, names, habits and earlier requests? This can't be undone.", Product.Name, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            memory.Clear();
            Fill();
        }, 13);
        clear.HorizontalAlignment = HorizontalAlignment.Left;
        clear.Margin = new(0, 18, 0, 0);
        page.Children.Add(clear);
    }
}
