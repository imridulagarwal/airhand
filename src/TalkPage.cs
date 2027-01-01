using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Airhand;

/// The conversation, and the routines and reminders.
sealed partial class ActivityWindow
{
    /// The list in the middle. Null while another page is open.
    StackPanel? talk;
    ScrollViewer? scroll;
    string find = "";
    int most = 40;
    readonly HashSet<Turn> unfolded = [];

    void Talk()
    {
        // While somebody writes in the field, only the list gets new.
        if (talk is not null && body.Content is DockPanel) { Turns(); return; }
        most = 40;
        var all = new DockPanel { Margin = new(22, 0, 18, 16) };
        var search = Look.Field("Find in the conversation");
        search.Text = find;
        search.Margin = new(0, 4, 0, 10);
        var hint = Look.Words("Find in the conversation", 14, Look.Quiet);
        hint.Margin = new(11, 11, 0, 0);
        hint.IsHitTestVisible = false;
        hint.Visibility = find.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        search.TextChanged += (_, _) => { find = search.Text.Trim(); hint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; Turns(); };
        var top = new Grid { Children = { search, hint } };
        DockPanel.SetDock(top, Dock.Top);
        all.Children.Add(top);

        var ask = Look.Field("Ask or tell me something");
        void Send() { var t = ask.Text.Trim(); if (t.Length == 0) return; ask.Text = ""; run(t); }
        ask.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Send(); } };
        var send = Look.Button("Send", Look.Accent, Send);
        DockPanel.SetDock(send, Dock.Right);
        var invite = Look.Words("Ask or tell me something", 14, Look.Quiet);
        invite.Margin = new(11, 0, 0, 0);
        invite.VerticalAlignment = VerticalAlignment.Center;
        invite.IsHitTestVisible = false;
        ask.TextChanged += (_, _) => invite.Visibility = ask.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var bottom = new DockPanel { Margin = new(0, 12, 0, 0), Children = { send, new Grid { Children = { ask, invite } } } };
        DockPanel.SetDock(bottom, Dock.Bottom);
        all.Children.Add(bottom);

        talk = new StackPanel { Margin = new(0, 0, 8, 0) };
        scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = talk, Focusable = false };
        all.Children.Add(scroll);
        body.Content = all;
        Turns();
        scroll.Loaded += (_, _) => scroll.ScrollToEnd();
    }

    void Turns()
    {
        if (talk is null || scroll is null) return;
        bool end = scroll.VerticalOffset >= scroll.ScrollableHeight - 30;
        talk.Children.Clear();
        var words = find.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var some = memory.History.All.Where(t => words.All(w => (t.Ask + " " + t.Answer + " " + t.File + " " + string.Join(" ", t.Steps)).Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();
        if (some.Count == 0) { Say(talk, find.Length > 0 ? "Nothing found." : settings.Learn ? "Nothing yet. What you ask and what I do is listed here for 30 days." : "Remembering requests is off. Turn it on on the memory page.").Margin = new(0, 8, 0, 0); return; }
        if (some.Count > most)
        {
            var more = Look.Button($"Show earlier ({some.Count - most:N0} more)", Look.Raised, () => { most += 60; Turns(); }, 13);
            more.HorizontalAlignment = HorizontalAlignment.Center;
            more.Margin = new(0, 4, 0, 8);
            talk.Children.Add(more);
        }
        DateTime day = default;
        foreach (var t in some.TakeLast(most))
        {
            if (t.When.Date != day)
            {
                day = t.When.Date;
                var d = Look.Words(day == DateTime.Today ? "Today" : day == DateTime.Today.AddDays(-1) ? "Yesterday" : day.ToString("dddd, d MMMM"), 12.5, Look.Quiet);
                d.HorizontalAlignment = HorizontalAlignment.Center;
                d.Margin = new(0, 12, 0, 8);
                talk.Children.Add(d);
            }
            talk.Children.Add(new Border { Background = Look.Raised, CornerRadius = new(14, 14, 4, 14), Padding = new(14, 8, 14, 9), Margin = new(90, 0, 0, 6), HorizontalAlignment = HorizontalAlignment.Right, Child = Look.Words(t.Ask, 14) });

            var said = new StackPanel();
            var head = new StackPanel { Orientation = Orientation.Horizontal };
            head.Children.Add(Dot(t.End switch { "done" => Look.Green, "unsure" => Look.Amber, "failed" => Look.Red, _ => Look.Quiet }));
            head.Children.Add(Look.Words($"{t.When:H:mm}  ·  {t.End switch { "done" => "Worked", "unsure" => "Not sure", "failed" => "Didn't work", _ => "Stopped" }}{(t.Engine == "chatgpt" ? "  ·  ChatGPT" : "")}{(t.File is null ? "" : "  ·  " + t.File)}", 12.5, Look.Quiet));
            said.Children.Add(head);
            if (t.Answer.Length > 0) { var a = Look.Words(t.Answer, 14); a.Margin = new(0, 4, 0, 0); said.Children.Add(a); }
            var steps = Look.Words(string.Join("\n", t.Steps.Select((s, i) => $"{i + 1}. {s}")), 13, Look.Quiet);
            steps.Margin = new(0, 6, 0, 0);
            steps.Visibility = unfolded.Contains(t) ? Visibility.Visible : Visibility.Collapsed;
            var row = new WrapPanel { Margin = new(-8, 4, 0, 0) };
            void Small(string label, Action act, string? says = null) { var b = Look.Button(label, Brushes.Transparent, act, 12.5, says); b.Margin = new(0); row.Children.Add(b); }
            if (t.Steps.Count > 0) Small(t.Steps.Count == 1 ? "1 step" : $"{t.Steps.Count} steps", () => { bool open = unfolded.Add(t); if (!open) unfolded.Remove(t); steps.Visibility = open ? Visibility.Visible : Visibility.Collapsed; });
            if (t.Kind is not ("recall" or "memory" or "setting" or "reminder" or "rewrite")) Small("Do it again", () => run(t.Ask), "Do it again: " + t.Ask);
            Small("Copy", () => { try { Clipboard.SetText(t.Answer.Length > 0 ? t.Answer : t.Ask); } catch (System.Runtime.InteropServices.COMException) { } }, "Copy the answer");
            Small("Delete", () => memory.Remove(t), "Delete this request");
            said.Children.Add(steps);
            said.Children.Add(row);
            var card = Card(said);
            card.HorizontalAlignment = HorizontalAlignment.Left;
            card.CornerRadius = new(14, 14, 14, 4);
            card.Padding = new(14, 10, 14, 5);
            card.Margin = new(0, 0, 90, 12);
            talk.Children.Add(card);
        }
        if (end) scroll.Dispatcher.BeginInvoke(scroll.ScrollToEnd, System.Windows.Threading.DispatcherPriority.Background);
    }

    // --- Routines and reminders

    Routine? changing;

    void Planned(StackPanel page)
    {
        Say(page, "A routine is one sentence for several things. Say for example “When I say start my day, open Outlook, Teams and my tracker”, or write it here.");
        Title(page, changing is null ? "New routine" : "Change the routine");
        var name = Look.Field("What you will say");
        name.Text = changing?.Name ?? "";
        name.MaxLength = 40;
        var steps = Look.Field("What I do, one thing on each line");
        steps.AcceptsReturn = true;
        steps.TextWrapping = TextWrapping.Wrap;
        steps.MinHeight = 76;
        steps.Text = string.Join("\n", changing?.Steps ?? []);
        steps.Margin = new(0, 0, 0, 8);
        name.Margin = new(0, 0, 0, 8);
        Say(page, "When I say:", 3);
        page.Children.Add(name);
        Say(page, "Do this, one thing on each line:", 3);
        page.Children.Add(steps);
        var bad = Look.Words("", 13, Look.Red);
        var row = new WrapPanel();
        var save = Look.Button("Save", Look.Accent, () =>
        {
            var list = steps.Text.Split('\n').Select(s => s.Trim()).Where(s => s.Length > 1).ToList();
            if (name.Text.Trim().Length < 2 || list.Count == 0) { bad.Text = "It needs a sentence and at least one thing to do."; return; }
            var old = changing;
            changing = null;
            plans.Put(new Routine { Name = name.Text.Trim(), Steps = list, Uses = old?.Uses ?? 0, Made = old?.Made ?? DateTime.Now, Last = old?.Last ?? default }, old);
            Fill();
        }, 13);
        save.Margin = new(0);
        row.Children.Add(save);
        if (changing is not null) row.Children.Add(Look.Button("Cancel", Look.Raised, () => { changing = null; Fill(); }, 13));
        page.Children.Add(row);
        page.Children.Add(bad);

        void Line(string head, string under, params (string Label, Brush Back, Action Do, string Says)[] buttons)
        {
            var line = new DockPanel();
            foreach (var (label, back, act, says) in buttons.Reverse()) { var b = Look.Button(label, back, act, 13, says); b.VerticalAlignment = VerticalAlignment.Top; DockPanel.SetDock(b, Dock.Right); line.Children.Add(b); }
            line.Children.Add(new StackPanel { Children = { Look.Words(head, 14, null, true), Look.Words(under, 13, Look.Quiet) } });
            page.Children.Add(Card(line));
        }
        if (plans.Routines is { Count: > 0 } routines)
        {
            Title(page, "Your routines");
            foreach (var r in routines.OrderByDescending(r => r.Uses))
                Line($"“{r.Name}”", string.Join("  ·  ", r.Steps.Select(s => char.ToUpper(s[0]) + s[1..])) + (r.Uses > 0 ? $"\nUsed {r.Uses} time{(r.Uses == 1 ? "" : "s")}, last {Day(r.Last).ToLowerInvariant()}" : ""),
                    ("Run", Look.Raised, () => run(r.Name), "Run " + r.Name), ("Change", Look.Raised, () => { changing = r; Fill(); }, "Change " + r.Name), ("✕", Brushes.Transparent, () => { plans.Remove(r); Fill(); }, "Delete " + r.Name));
        }

        Title(page, "Reminders and timed tasks");
        Say(page, "“Remind me at 4 to call Priya” reminds you. “Every Monday at 9 open my tracker” does it. Both need the computer to be on. Reminders that were missed come later.");
        var when = Look.Field("A new reminder or timed task");
        when.Margin = new(0, 0, 0, 8);
        var no = Look.Words("", 13, Look.Red);
        void Add()
        {
            if (Timed.Read(when.Text, DateTime.Now) is not { } t) { no.Text = "I don't see a time in this. Write for example “Remind me tomorrow at 10 to send the report”."; return; }
            plans.Put(t);
            Fill();
        }
        when.KeyDown += (_, e) => { if (e.Key == Key.Enter) Add(); };
        page.Children.Add(when);
        var add = Look.Button("Add", Look.Accent, Add, 13);
        add.HorizontalAlignment = HorizontalAlignment.Left;
        add.Margin = new(0, 0, 0, 8);
        page.Children.Add(add);
        page.Children.Add(no);
        foreach (var t in plans.Timed) Line(char.ToUpper(t.Text[0]) + t.Text[1..], $"{(t.Task ? "I do this" : "I remind you")} {t.When}", ("✕", Brushes.Transparent, () => { plans.Remove(t); Fill(); }, "Delete " + t.Text));
    }
}
