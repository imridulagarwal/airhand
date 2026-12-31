using System.Windows;
using System.Windows.Controls;

namespace Airhand;

/// Everything that can be changed, on one page.
sealed class SettingsWindow
{
    public required Settings Settings { get; init; }
    public required InputWatch Watch { get; init; }
    /// Puts recorded keys to use. Returns what's wrong with them, or null.
    public required Func<string, int[], string?> SetKeys { get; init; }
    public required Action Changed { get; init; }
    public required Action OpenModels { get; init; }
    public required Action OpenMemory { get; init; }
    public required Action OpenActivity { get; init; }
    public required Func<Task<List<Codex.Model>>> ChatGptModels { get; init; }
    public required Func<Task> SignIn { get; init; }

    Window? window;

    public static readonly (string Label, string Value)[] Office = [("Ask me each time", "ask"), ("This computer", "local"), ("Claude add-in", "Claude")];

    public void Open()
    {
        if (window is null)
        {
            window = Look.Window($"{Product.Name} – Settings", 640, 720, new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = Page() });
            window.Closed += (_, _) => { window = null; Watch.ChooseNothing(); };
            // Clicking elsewhere while recording must not leave the keyboard with us.
            window.Deactivated += (_, _) => Watch.ChooseNothing();
        }
        Look.Front(window);
    }

    internal UIElement Page()
    {
        var page = new StackPanel { Margin = new(22, 14, 18, 20) };
        void Title(string s) { var t = Look.Words(s, 16, null, true); t.Margin = new(0, 12, 0, 6); page.Children.Add(t); }
        void Say(string s) { var t = Look.Words(s, 13, Look.Quiet); t.Margin = new(0, 0, 0, 8); page.Children.Add(t); }
        void Switch(string text, bool now, Action<bool> set)
        {
            var b = new CheckBox { Content = Look.Words(text, 14), IsChecked = now, Margin = new(0, 2, 0, 6), VerticalContentAlignment = VerticalAlignment.Center };
            b.Click += (_, _) => { set(b.IsChecked == true); Changed(); };
            page.Children.Add(b);
        }

        var head = new DockPanel { Margin = new(0, 2, 0, 4) };
        var logo = Look.Logo(40);
        logo.Margin = new(0, 0, 12, 0);
        head.Children.Add(logo);
        head.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { Look.Words(Product.Name, 18, null, true), Look.Words("Version " + Product.Version, 12.5, Look.Quiet) } });
        page.Children.Add(head);

        Title("Look");
        page.Children.Add(Look.Choice(Look.Themes.Select(t => (t.Name, t.Name)), Settings.Theme, v => { Settings.Theme = v; Changed(); }));
        Switch("Hide the bar by itself. The talk key brings it back", Settings.AutoHide, v => Settings.AutoHide = v);

        Title("Your keys");
        Say("Press Record, then press the key or the keys together, and let go. Press Esc to keep the old ones.");
        page.Children.Add(Keys("Hold to talk, tap to see the bar", "talk", () => Settings.TalkKeys));
        page.Children.Add(Keys("Open the bar to type", "open", () => Settings.OpenKeys));
        page.Children.Add(Keys("Stop the running task", "stop", () => Settings.StopKeys));

        Title("Who does the work");
        Say("The model on this computer reads every request, keeps the task list and does what it can. When it can't, it asks you before anything goes to Claude or ChatGPT.");
        var used = ModelStore.Choose(Settings.LocalModel, Settings.ModelFolder);
        var row = new DockPanel { Margin = new(0, 0, 0, 10) };
        var open = Look.Button("Choose or download…", Look.Accent, OpenModels, 13);
        DockPanel.SetDock(open, Dock.Right);
        row.Children.Add(open);
        var name = Look.Words(used is null ? "No model on this computer yet" : "Model: " + used.Name, 14);
        name.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(name);
        page.Children.Add(row);
        Say("Excel, Word and PowerPoint files:");
        page.Children.Add(Look.Choice(Office, Settings.OfficeBy, v => { Settings.OfficeBy = v; Changed(); }));

        Title("Voice");
        Say("I speak:");
        page.Children.Add(Look.Choice([("English", "en"), ("Hindi", "hi"), ("Work it out each time (slower)", "auto")], Settings.Language, v => { Settings.Language = v; Changed(); }));
        Switch("Read answers aloud when I asked by voice", Settings.Speak, v => Settings.Speak = v);

        Title("Memory");
        Say("Notes, names and what you mean by your words. Every model that works for you uses the notes that fit.");
        var memory = Look.Button("Open the memory", Look.Raised, OpenMemory, 13);
        memory.HorizontalAlignment = HorizontalAlignment.Left;
        memory.Margin = new(0, 0, 0, 4);
        page.Children.Add(memory);

        Title("History");
        Say("Keeps your requests, the replies and the times, for the activity window and to find out why something was slow or went wrong. It stays on this computer and is never sent. Don't say passwords while it is on.");
        Switch("Keep a history on this computer", Settings.KeepLog, v => Settings.KeepLog = v);
        var log = new WrapPanel();
        var seen = Look.Button("What was done, and how fast", Look.Raised, OpenActivity, 13);
        seen.Margin = new(0, 0, 8, 6);
        log.Children.Add(seen);
        log.Children.Add(Look.Button("Open the detailed log", Look.Raised, () => { if (System.IO.File.Exists(Diary.Place)) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("notepad.exe", $"\"{Diary.Place}\"")); }, 13));
        var clear = Look.Button("Delete the history", Look.Raised, () => { Diary.Clear(); Activity.Clear(); }, 13);
        clear.Margin = new(8, 0, 0, 0);
        log.Children.Add(clear);
        page.Children.Add(log);

        Title("ChatGPT");
        Say("Only used when you pick it for a task. It then gets your request, pictures of your screen and the notes that fit, and uses your ChatGPT plan.");
        Switch("Let ChatGPT do every task (the model here still keeps the list)", Settings.Model != LocalAi.Id, v => Settings.Model = v ? Settings.ChatGptModel : LocalAi.Id);
        Switch("Faster answers (uses more of your plan)", Settings.Fast, v => Settings.Fast = v);
        var which = new StackPanel();
        which.Children.Add(Look.Button("Choose the ChatGPT model…", Look.Raised, async () =>
        {
            var note = Look.Words("Asking ChatGPT…", 13, Look.Quiet);
            which.Children.Clear();
            which.Children.Add(note);
            try
            {
                var list = await ChatGptModels();
                if (list.Count == 0) { note.Text = "Sign in first."; return; }
                which.Children.Clear();
                which.Children.Add(Look.Choice(list.Select(m => (m.Name, m.Id)), Settings.ChatGptModel, v => { Settings.ChatGptModel = v; if (Settings.Model != LocalAi.Id) Settings.Model = v; Changed(); }));
            }
            catch (Exception e) { note.Text = e.Message; }
        }, 13));
        ((Button)which.Children[0]).Margin = new(0, 0, 0, 6);
        ((Button)which.Children[0]).HorizontalAlignment = HorizontalAlignment.Left;
        page.Children.Add(which);
        var sign = Look.Button("Sign in with ChatGPT", Look.Raised, () => _ = SignIn(), 13);
        sign.Margin = new(0, 2, 0, 0);
        sign.HorizontalAlignment = HorizontalAlignment.Left;
        page.Children.Add(sign);
        return page;
    }

    UIElement Keys(string what, string id, Func<int[]> now)
    {
        string Name() => id == "stop" && now() is [0x1B] ? "Esc twice" : TalkKeys.Name(now());
        var keys = Look.Words(Name(), 14, null, true);
        keys.HorizontalAlignment = HorizontalAlignment.Center;
        var box = new Border { Background = Look.Raised, BorderBrush = Look.Edge, BorderThickness = new(1), CornerRadius = new(8), Padding = new(12, 6, 12, 7), MinWidth = 190, Child = keys };
        var note = Look.Words("", 12.5, Look.Quiet);
        note.Visibility = Visibility.Collapsed;
        void Note(string s, bool bad = false) { note.Text = s; note.Foreground = bad ? Look.Red : Look.Green; note.Visibility = s.Length > 0 ? Visibility.Visible : Visibility.Collapsed; }
        void End() { box.BorderBrush = Look.Edge; Look.Breathe(box, false); keys.Text = Name(); keys.Foreground = Look.Text; }
        var record = Look.Button("Record", Look.Accent, () =>
        {
            Note("");
            box.BorderBrush = Look.Red;
            keys.Text = "Press your keys…";
            keys.Foreground = Look.Quiet;
            Watch.Choose(k => box.Dispatcher.BeginInvoke(() =>
            {
                if (k is not null) { var no = SetKeys(id, k); Note(no ?? "Saved. It works from now on.", no is not null); }
                End();
            }), held => box.Dispatcher.BeginInvoke(() => { if (box.BorderBrush == Look.Red) { keys.Text = TalkKeys.Name(held); keys.Foreground = Look.Text; } }));
        }, 13, "Record keys: " + what);
        var standard = Look.Button("Reset", Look.Raised, () => { var no = SetKeys(id, id switch { "talk" => TalkKeys.Default, "open" => new Settings().OpenKeys, _ => new Settings().StopKeys }); Note(no ?? "Back to the usual keys.", no is not null); End(); }, 13, "Reset: " + what);
        var row = new DockPanel();
        DockPanel.SetDock(standard, Dock.Right);
        DockPanel.SetDock(record, Dock.Right);
        DockPanel.SetDock(box, Dock.Right);
        row.Children.Add(standard);
        row.Children.Add(record);
        row.Children.Add(box);
        var label = Look.Words(what, 14);
        label.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(label);
        return new StackPanel { Margin = new(0, 0, 0, 8), Children = { row, note } };
    }
}
