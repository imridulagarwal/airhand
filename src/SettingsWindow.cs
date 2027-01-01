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
    public Action OpenPlans { get; init; } = () => { };
    public Action ClearRequests { get; init; } = () => { };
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
        CheckBox Switch(string text, bool now, Action<bool> set)
        {
            var b = new CheckBox { Content = Look.Words(text, 14), IsChecked = now, Margin = new(0, 2, 0, 6), VerticalContentAlignment = VerticalAlignment.Center };
            b.Click += (_, _) => { set(b.IsChecked == true); Changed(); };
            page.Children.Add(b);
            return b;
        }
        Button Press(string text, Action act) { var b = Look.Button(text, Look.Raised, act, 13); b.HorizontalAlignment = HorizontalAlignment.Left; b.Margin = new(0, 0, 0, 4); page.Children.Add(b); return b; }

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
        page.Children.Add(Keys("Hold to dictate into any app", "dictate", () => Settings.DictateKeys));
        page.Children.Add(Keys("Open the bar to type", "open", () => Settings.OpenKeys));
        page.Children.Add(Keys("Stop the running task", "stop", () => Settings.StopKeys));

        Title("How I work");
        Say("Show the steps and wait for your okay, by button or by voice:");
        page.Children.Add(Look.Choice([("Before bigger tasks", "bigger"), ("Before every task", "always"), ("Never", "never")], Settings.Preview, v => { Settings.Preview = v; Changed(); }));
        Say("Risky steps, such as sending, always wait for your okay.");
        Switch("Show-me mode: point at each step and let me do it", Settings.ShowMe, v => Settings.ShowMe = v);
        Press("Routines and reminders", OpenPlans);

        Title("Private apps");
        Say("I never look at these, read them or touch them. Write names of apps, or words from a window's title, such as the name of your bank. Separate them with commas. Password managers are always private.");
        var hidden = Look.Field("Private apps, separated by commas");
        hidden.Text = string.Join(", ", Settings.Private);
        hidden.Margin = new(0, 0, 0, 8);
        void Keep() { var now = hidden.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(); if (now.SequenceEqual(Settings.Private)) return; Settings.Private = now; Changed(); }
        hidden.LostFocus += (_, _) => Keep();
        hidden.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) Keep(); };
        hidden.Unloaded += (_, _) => Keep();
        page.Children.Add(hidden);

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
        bool can = Wake.Available;
        var wake = Switch($"Listen for “{Wake.Phrase}”, without a key", Settings.WakeWord && can, v => Settings.WakeWord = v);
        wake.IsEnabled = can;
        // It goes off again if the microphone can't be used.
        wake.Click += (_, _) => wake.IsChecked = Settings.WakeWord;
        Say(can ? "The microphone is then always on, which uses a little more battery. Nothing is written down or saved before the phrase: until then only Windows listens, and only for these words. The last seconds of sound are kept in memory and overwritten. It doesn't listen while the computer is locked." : "This needs the English speech recognition of Windows, which isn't on this computer.");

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
        var clear = Look.Button("Delete the history", Look.Raised, () => { Diary.Clear(); Activity.Clear(); ClearRequests(); }, 13);
        clear.Margin = new(8, 0, 0, 0);
        log.Children.Add(clear);
        foreach (FrameworkElement b in log.Children) b.Margin = new(0, 0, 8, 6);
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

        Title("Claude, Codex and other AI tools");
        Say("They can give me tasks. I ask you before each one starts, and they get only my answer to it, never your history. To connect one, run its line once in a terminal:");
        Switch("Let other AI tools on this computer give me tasks", Settings.Remote, v => Settings.Remote = v);
        foreach (var tool in new[] { "claude", "codex" })
        {
            var line = Look.Field($"Line for {tool}");
            line.Text = $"{tool} mcp add airhand -- \"{Environment.ProcessPath}\" --mcp";
            line.IsReadOnly = true;
            line.FontSize = 12.5;
            line.Margin = new(0, 0, 0, 6);
            page.Children.Add(line);
        }

        Title("Updates");
        Say("Once a day I ask GitHub for the number of the newest version. Nothing about you is sent, and nothing installs by itself.");
        Switch("Tell me when there is a newer version", Settings.Updates, v => Settings.Updates = v);
        var news = new TextBlock();
        Press("Look now", async () =>
        {
            news.Text = "Asking GitHub…";
            var (newer, asked) = await Updates.LookAsync();
            news.Text = newer is not null ? $"Version {newer} is out. The page is open in your browser." : asked ? "You have the newest version." : "GitHub didn't answer. Try again later.";
            if (newer is not null) Updates.OpenPage();
        });
        news.FontSize = 13;
        news.Foreground = Look.Quiet;
        page.Children.Add(news);
        return page;
    }

    UIElement Keys(string what, string id, Func<int[]> now)
    {
        string Name() => now().Length == 0 ? "Off" : id == "stop" && now() is [0x1B] ? "Esc twice" : TalkKeys.Name(now());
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
        var standard = Look.Button("Reset", Look.Raised, () => { var no = SetKeys(id, id switch { "talk" => TalkKeys.Default, "dictate" => new Settings().DictateKeys, "open" => new Settings().OpenKeys, _ => new Settings().StopKeys }); Note(no ?? "Back to the usual keys.", no is not null); End(); }, 13, "Reset: " + what);
        var row = new DockPanel();
        DockPanel.SetDock(standard, Dock.Right);
        DockPanel.SetDock(record, Dock.Right);
        DockPanel.SetDock(box, Dock.Right);
        if (id == "dictate")
        {
            var off = Look.Button("Off", Look.Raised, () => { SetKeys(id, []); Note("Dictating is off."); End(); }, 13, "Off: " + what);
            DockPanel.SetDock(off, Dock.Right);
            row.Children.Add(off);
        }
        row.Children.Add(standard);
        row.Children.Add(record);
        row.Children.Add(box);
        var label = Look.Words(what, 14);
        label.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(label);
        return new StackPanel { Margin = new(0, 0, 0, 8), Children = { row, note } };
    }
}
