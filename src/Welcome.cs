using System.Windows;
using System.Windows.Controls;

namespace Airhand;

/// Shown once, when there is no model on this computer: get one, use ChatGPT, or do without for now.
sealed class Welcome
{
    public required Settings Settings { get; init; }
    /// Starts the download of the suggested model.
    public required Action GetModel { get; init; }
    public required Action UseChatGpt { get; init; }

    Window? window;

    public void Open()
    {
        window ??= Look.Window($"Welcome to {Product.Name}", 620, 650, new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = Page() });
        window.Closed += (_, _) => { window = null; Done(); };
        Look.Front(window);
    }

    void Done() { if (Settings.Welcomed) return; Settings.Welcomed = true; Settings.Save(); }

    internal FrameworkElement Page()
    {
        var page = new StackPanel { Margin = new(24, 16, 20, 22) };
        var head = new DockPanel { Margin = new(0, 0, 0, 14) };
        var logo = Look.Logo(44);
        logo.Margin = new(0, 0, 14, 0);
        head.Children.Add(logo);
        head.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { Look.Words("Who should do the thinking?", 19, null, true), Look.Words("Nothing is downloaded or sent before you choose. You can change it later.", 13, Look.Quiet) } });
        page.Children.Add(head);

        void Way(string title, string what, string button, bool main, Action go)
        {
            var b = Look.Button(button, main ? Look.Accent : Look.Raised, () => { Done(); window?.Close(); go(); }, 14);
            b.HorizontalAlignment = HorizontalAlignment.Left;
            b.Margin = new(0, 10, 0, 0);
            page.Children.Add(new Border { Background = Look.Card, CornerRadius = new(12), Padding = new(16, 13, 16, 15), Margin = new(0, 0, 0, 10), Child = new StackPanel { Children = { Look.Words(title, 15.5, null, true), Look.Words(what, 13.5, Look.Quiet), b } } });
        }

        var (_, name, size) = ModelStore.First;
        bool room = ModelStore.MemoryGb > 7;
        if (room) Way("Open-source AI on this computer", $"Private, free and without internet once it is here. One download from Hugging Face: {name}, about {size}. It goes to {ModelStore.Short(Settings.ModelFolder ?? ModelStore.Suggested)}. You can go on working meanwhile, and stop and continue it.", $"Download {name}", true, GetModel);
        else Way("Open-source AI on this computer", $"This computer has {ModelStore.MemoryGb / 1.0737:0} GB of memory. That is too little for a model that does this job well.", "Look at small models", false, GetModel);
        Way("ChatGPT", "Nothing to download. Uses your own ChatGPT account. You sign in on OpenAI's page in your browser. For each task your request, pictures of your screen and notes that fit go to OpenAI, and it counts towards your plan.", "Sign in with ChatGPT", !room, UseChatGpt);
        Way("Not now", "Small commands, financial models and loan schedules work without any model. The rest asks you first.", "Start without a model", false, () => { });
        page.Children.Add(Look.Words("Your voice is always turned into text on this computer, whichever you pick.", 13, Look.Quiet));
        return page;
    }
}
