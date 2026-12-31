using System.Windows;
using System.Windows.Controls;

namespace Airhand;

/// A practice window for the self-test. It runs in its own process and says what happened to it in its title.
sealed class Fixture : Window
{
    readonly TextBox field = new() { Height = 90, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
    int count, sent, scrolled;

    public Fixture()
    {
        Width = 620; Height = 620; Left = 120; Top = 120; Topmost = true;
        var up = new Button { Content = "Count up", Height = 40, Margin = new(0, 8, 0, 0) };
        up.Click += (_, _) => { count++; Say(); };
        var send = new Button { Content = "Send message", Height = 40, Margin = new(0, 8, 0, 0) };
        send.Click += (_, _) => { sent++; Say(); };
        var secret = new PasswordBox { Height = 32, Margin = new(0, 8, 0, 0) };
        System.Windows.Automation.AutomationProperties.SetName(field, "Notes");
        System.Windows.Automation.AutomationProperties.SetName(secret, "Secret");
        var list = new ListBox { Height = 200, Margin = new(0, 8, 0, 0) };
        for (int i = 1; i <= 200; i++) list.Items.Add("Row " + i);
        list.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) => { scrolled = (int)e.VerticalOffset; Say(); }));
        field.TextChanged += (_, _) => Say();
        Content = new StackPanel { Margin = new(20), Children = { field, up, send, secret, list } };
        Loaded += (_, _) => { Say(); Activate(); };
    }

    void Say() => Title = $"Airhand practice|{count}|{sent}|{scrolled}|{field.Text.Length}|{field.Text.ReplaceLineEndings("/")}";
}
