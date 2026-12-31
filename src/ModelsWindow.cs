using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Airhand;

/// Which model runs on this computer, and where to get others.
sealed class ModelsWindow
{
    readonly Settings settings;
    readonly Action changed;
    readonly Window window;
    readonly StackPanel here = new(), offers = new();
    readonly TextBlock place, news = Look.Words("", 12.5, Look.Quiet), progress = Look.Words("", 13);
    readonly Border bar = new() { Height = 6, CornerRadius = new(3), Background = Look.Accent, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
    readonly Border loading;
    readonly Button stopLoading;
    readonly TextBox search = Look.Field("Search Hugging Face");
    CancellationTokenSource? asking;
    static CancellationTokenSource? loadingNow;
    List<Offer> list = [];

    internal Window Window => window;
    internal bool Listed => list.Count > 0 && !news.Text.StartsWith("Asking");
    internal void Show(bool active) { window.ShowActivated = active; window.Show(); }

    /// Closing only hides it, so a download goes on and is still shown later.
    public void Open()
    {
        if (!window.IsVisible) { ShowHere(); if (ModelStore.IsOld && search.Text.Length == 0) _ = SuggestAsync(true); }
        Look.Front(window);
    }

    public ModelsWindow(Settings settings, Action changed)
    {
        this.settings = settings;
        this.changed = changed;
        place = Look.Words("", 13, Look.Quiet);

        stopLoading = Look.Button("Stop", Look.Red, () => loadingNow?.Cancel(), 13);
        var load = new DockPanel();
        DockPanel.SetDock(stopLoading, Dock.Right);
        load.Children.Add(stopLoading);
        load.Children.Add(new StackPanel { Children = { progress, new Border { Height = 6, CornerRadius = new(3), Background = Look.Raised, Margin = new(0, 6, 0, 0), Child = bar } } });
        loading = new Border { Background = Look.Card, CornerRadius = new(10), Padding = new(12), Margin = new(0, 0, 0, 12), Child = load, Visibility = Visibility.Collapsed };

        var folder = new DockPanel { Margin = new(0, 0, 0, 14) };
        var change = Look.Button("Change folder…", Look.Raised, () => PickFolder(), 13);
        DockPanel.SetDock(change, Dock.Right);
        folder.Children.Add(change);
        folder.Children.Add(place);
        place.VerticalAlignment = VerticalAlignment.Center;

        var hint = Look.Words("Search by name, such as “mistral”, or paste a link to a model page on huggingface.co.", 13, Look.Quiet);
        news.Margin = new(0, 0, 0, 8);
        var find = new DockPanel { Margin = new(0, 6, 0, 6) };
        var go = Look.Button("Search", Look.Accent, () => _ = SearchAsync(), 13);
        var back = Look.Button("Suggestions", Look.Raised, () => { search.Clear(); _ = SuggestAsync(false); }, 13);
        DockPanel.SetDock(back, Dock.Right);
        DockPanel.SetDock(go, Dock.Right);
        find.Children.Add(back);
        find.Children.Add(go);
        find.Children.Add(search);
        search.KeyDown += (_, e) => { if (e.Key == Key.Enter) _ = SearchAsync(); };
        search.ToolTip = "A name such as “mistral”, or a link to a model page on huggingface.co";

        TextBlock Title(string s) { var t = Look.Words(s, 16, null, true); t.Margin = new(0, 4, 0, 8); return t; }
        var all = new StackPanel
        {
            Margin = new(22, 16, 18, 20),
            Children =
            {
                Title("What is this?"),
                Look.Words("A local model is the brain that runs on your laptop. It sorts your requests, fills in templates for Excel, writes documents and emails, and finds buttons on the screen. It is one big file. Once it is here, it works without internet and nothing you say leaves the computer.", 13.5, Look.Quiet),
                Spaced(Look.Words("Bigger models understand and write better, but need more memory and answer more slowly. The formulas in your spreadsheets are always made by the app itself, so they are right with any model. Files come from Hugging Face, the site that Bionic uses too. Each one is checked after the download.", 13.5, Look.Quiet)),
                loading,
                Title("On this computer"), here, folder,
                Title("Get another one"), hint, find, news, offers,
            },
        };
        window = Look.Window($"{Product.Name} – Models", 760, 760, new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = all });
        window.Closing += (_, e) => { e.Cancel = true; window.Hide(); };
        ShowHere();
        list = ModelStore.Known() ?? [];
        ShowOffers();
        if (ModelStore.IsOld || list.Count == 0) _ = SuggestAsync(true);
        else News();

        static UIElement Spaced(TextBlock t) { t.Margin = new(0, 8, 0, 14); return t; }
    }

    void News() => news.Text = ModelStore.Updated is { } u ? $"Checked {u.ToLocalTime():d MMMM, HH:mm}. The list renews itself every 3 days. Sizes are for the version that suits this laptop." : "";

    string Folder => settings.ModelFolder ?? ModelStore.Suggested;

    bool PickFolder()
    {
        var d = new Microsoft.Win32.OpenFolderDialog { Title = "Where should models be saved?", InitialDirectory = Directory.Exists(Folder) ? Folder : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) };
        if (d.ShowDialog(window) != true) return false;
        settings.ModelFolder = d.FolderName;
        settings.Save();
        ShowHere();
        ShowOffers();
        return true;
    }

    static Border Row(string title, string right, string what, string fit, System.Windows.Media.Brush colour, params UIElement[] buttons)
    {
        var top = new DockPanel();
        var size = Look.Words(right, 13, Look.Quiet);
        DockPanel.SetDock(size, Dock.Right);
        top.Children.Add(size);
        top.Children.Add(Look.Words(title, 14.5, null, true));
        var act = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var b in buttons) act.Children.Add(b);
        var bottom = new DockPanel { Margin = new(0, 6, 0, 0) };
        DockPanel.SetDock(act, Dock.Right);
        bottom.Children.Add(act);
        var how = Look.Words(fit, 12.5, colour);
        how.VerticalAlignment = VerticalAlignment.Center;
        bottom.Children.Add(how);
        var about = Look.Words(what, 13, Look.Quiet);
        about.Margin = new(0, 3, 0, 0);
        return new Border { Background = Look.Card, CornerRadius = new(10), Padding = new(12, 10, 12, 10), Margin = new(0, 0, 0, 8), Child = new StackPanel { Children = { top, about, bottom } } };
    }

    static System.Windows.Media.Brush Colour(ModelStore.Fit f) => f switch { ModelStore.Fit.Good => Look.Green, ModelStore.Fit.Slow => Look.Amber, _ => Look.Red };

    void ShowHere()
    {
        here.Children.Clear();
        place.Text = settings.ModelFolder is null ? $"New models go to {ModelStore.Short(Folder)}" : $"Your model folder: {ModelStore.Short(Folder)}";
        var used = ModelStore.Choose(settings.LocalModel, settings.ModelFolder);
        foreach (var m in ModelStore.Installed(settings.ModelFolder))
        {
            var (fit, words) = ModelStore.Judge(m.Name, m.Bytes);
            bool now = m.File == used?.File;
            var buttons = new List<UIElement>();
            if (now) buttons.Add(Look.Words("In use", 13, Look.Green, true));
            else if (fit != ModelStore.Fit.TooBig) buttons.Add(Look.Button("Use this", Look.Accent, () => { settings.LocalModel = m.From == Product.Name ? null : m.File; settings.Save(); changed(); ShowHere(); }, 13));
            if (m.Ours && !now) buttons.Add(Look.Button("Delete", Look.Raised, () => Delete(m), 13));
            here.Children.Add(Row(m.Name, $"{m.Bytes / 1e9:0.0} GB", $"From {m.From}. {(m.Eyes is null ? "Reads names of buttons and cells, but can't see pictures." : "Can also see the screen.")}", words, Colour(fit), [.. buttons]));
        }
        if (here.Children.Count == 0) here.Children.Add(Look.Words("There is no model here yet. Pick one below.", 13.5, Look.Amber));
    }

    void Delete(LocalModel m)
    {
        if (MessageBox.Show(window, $"Delete {m.Name} ({m.Bytes / 1e9:0.0} GB) from your model folder? You can download it again.", Product.Name, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try { ModelStore.Remove(m, Folder); } catch (Exception e) { Tell(e.Message); }
        ShowHere();
        ShowOffers();
    }

    void ShowOffers()
    {
        offers.Children.Clear();
        bool title = false;
        foreach (var o in list)
        {
            if (!o.Picked && !title && list[0].Picked) { title = true; var t = Look.Words("New and popular", 14, Look.Quiet, true); t.Margin = new(0, 8, 0, 8); offers.Children.Add(t); }
            var (fit, words) = ModelStore.Judge(o.File, o.Bytes);
            var page = Look.Button("Page", Look.Raised, () => Process.Start(new ProcessStartInfo("https://huggingface.co/" + o.Repo) { UseShellExecute = true }), 13, "Open its page in the browser");
            var get = Look.Button("Download", fit == ModelStore.Fit.TooBig ? Look.Raised : Look.Accent, () => _ = LoadAsync(o), 13);
            bool built = ModelStore.Installed(null).Any(m => m.From == Product.Name && m.Name.EndsWith(o.Name)), have = built || File.Exists(ModelStore.PlaceOf(o, Folder));
            get.IsEnabled = !have && fit != ModelStore.Fit.TooBig && loadingNow is null;
            if (have) get.Content = built ? "Built in" : "Downloaded";
            offers.Children.Add(Row(o.Name, $"{o.Total / 1e9:0.0} GB", $"{o.What} {(o.EyesFile is null ? "Can't see pictures. " : "Can see the screen. ")}Licence: {(o.Licence.Length > 0 ? o.Licence : "see its page")}. From {o.Repo}.", words, Colour(fit), page, get));
        }
    }

    void Tell(string text) { loading.Visibility = Visibility.Visible; stopLoading.Visibility = Visibility.Collapsed; progress.Text = text; bar.Width = 0; }

    async Task AskAsync(string busy, Func<CancellationToken, Task<List<Offer>>> get, Action done)
    {
        asking?.Cancel();
        var mine = asking = new CancellationTokenSource();
        news.Text = busy;
        try
        {
            var got = await get(mine.Token);
            if (asking != mine) return;
            list = got;
            ShowOffers();
            done();
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { if (asking == mine) news.Text = e is StepFailed ? e.Message : "Hugging Face can't be reached now. " + (list.Count > 0 ? "This is the list from last time." : "Check the internet connection."); }
    }

    async Task SuggestAsync(bool renew)
    {
        if (!renew && ModelStore.Known() is { Count: > 0 } known) { asking?.Cancel(); asking = null; list = known; ShowOffers(); News(); return; }
        await AskAsync("Asking Hugging Face what is new…", ModelStore.RefreshAsync, News);
    }

    async Task SearchAsync()
    {
        var words = search.Text.Trim();
        if (words.Length < 2) return;
        await AskAsync($"Searching Hugging Face for “{words}”…", s => ModelStore.SearchAsync(words, s), () => news.Text = list.Count == 0 ? $"Nothing found for “{words}” that this app can use." : $"{list.Count} found for “{words}”, the most downloaded first.");
    }

    /// One click from the welcome window: the suggested model, into the usual folder.
    internal async Task GetFirstAsync()
    {
        if (loadingNow is not null || ModelStore.MemoryGb <= 7) return;
        Tell($"{ModelStore.First.Name}: asking Hugging Face…");
        if (await ModelStore.FirstAsync(CancellationToken.None) is not { } o) { Tell("Hugging Face can't be reached now. Check the internet connection, then press Download below."); return; }
        settings.ModelFolder ??= ModelStore.Suggested;
        settings.Save();
        await LoadAsync(o);
    }

    async Task LoadAsync(Offer o)
    {
        if (loadingNow is not null) return;
        // The first download asks where to put it. After that it is one click.
        if (settings.ModelFolder is null && !PickFolder()) return;
        var folder = Folder;
        var stop = loadingNow = new CancellationTokenSource();
        loading.Visibility = stopLoading.Visibility = Visibility.Visible;
        ShowOffers();
        ((ScrollViewer)window.Content).ScrollToTop();
        var clock = Stopwatch.StartNew();
        long first = -1;
        double wide = 1;
        void Show(long n, string note) => window.Dispatcher.BeginInvoke(() =>
        {
            if (loadingNow != stop) return;
            if (first < 0) { first = n; clock.Restart(); }
            wide = ((FrameworkElement)bar.Parent).ActualWidth;
            double speed = (n - first) / Math.Max(1, clock.Elapsed.TotalSeconds), left = speed > 1000 ? (o.Total - n) / speed : 0;
            progress.Text = $"{o.Name}: {(note.Length > 0 ? note : $"{n / 1e9:0.00} of {o.Total / 1e9:0.00} GB{(clock.Elapsed.TotalSeconds > 3 && left > 0 ? $", about {(left > 90 ? $"{left / 60:0} minutes" : $"{left:0} seconds")} left" : "")}")}";
            Look.Animate(bar, FrameworkElement.WidthProperty, null, wide * Math.Clamp((double)n / o.Total, 0, 1), 250);
        });
        try
        {
            progress.Text = $"{o.Name}: starting…";
            await Task.Run(() => ModelStore.DownloadAsync(o, folder, Show, stop.Token));
            loadingNow = null;
            settings.LocalModel = ModelStore.PlaceOf(o, folder);
            settings.Save();
            changed();
            Tell($"{o.Name} is ready, and I use it from now on. You can switch back below.");
        }
        catch (OperationCanceledException) { loadingNow = null; Tell("Stopped. What was downloaded is kept, so Download continues from there."); }
        catch (Exception e) { loadingNow = null; Tell(e is StepFailed ? e.Message : "The download failed: " + e.Message); }
        ShowHere();
        ShowOffers();
    }
}
