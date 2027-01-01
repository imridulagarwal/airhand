using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace Airhand;

/// A card at the lower right edge that stays until somebody answers it. For reminders. Never takes the keyboard.
sealed class Notice : Window
{
    static readonly List<Notice> open = [];

    public Notice(string head, string text, params (string Label, Action Do)[] buttons)
    {
        Title = Product.Name + " reminder";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = ShowActivated = false;
        SizeToContent = SizeToContent.Height;
        Width = 360;
        FontFamily = new("Segoe UI");
        UseLayoutRounding = true;
        var row = new WrapPanel { Margin = new(0, 12, 0, 0) };
        foreach (var (label, act) in buttons)
        {
            var b = Look.Button(label, row.Children.Count == 0 ? Look.Accent : Look.Raised, () => { Close(); act(); }, 13);
            b.Margin = new(0, 0, 6, 0);
            row.Children.Add(b);
        }
        var said = Look.Words(text, 16, null, true);
        said.Margin = new(0, 3, 0, 0);
        var card = new Border { Background = Look.Back, BorderBrush = Look.Accent, BorderThickness = new(1.5), CornerRadius = new(14), Padding = new(18, 14, 16, 15), Child = new StackPanel { Children = { Look.Words(head, 12.5, Look.Quiet), said, row } } };
        Content = card;
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            Native.SetWindowLong(h, Native.GWL_EXSTYLE, Native.GetWindowLong(h, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
            Native.SetWindowDisplayAffinity(h, Native.WDA_EXCLUDEFROMCAPTURE);
        };
        Loaded += (_, _) => { open.Add(this); Stack(); Look.Arrive(card, 0, 30); };
        Closed += (_, _) => { open.Remove(this); Stack(); };
    }

    /// Several lie on top of each other, the oldest at the bottom.
    static void Stack()
    {
        double y = 14;
        foreach (var n in open)
        {
            var (_, work, scale) = Native.MonitorOf(Native.GetForegroundWindow());
            int w = (int)(n.ActualWidth * scale), h = (int)(n.ActualHeight * scale);
            Native.SetWindowPos(new WindowInteropHelper(n).Handle, Native.HWND_TOPMOST, work.Right - w - (int)(14 * scale), work.Bottom - h - (int)(y * scale), 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            y += n.ActualHeight + 10;
        }
    }
}
