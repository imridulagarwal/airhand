using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Point = System.Drawing.Point;
using Rectangle = System.Drawing.Rectangle;

namespace Airhand;

/// A see-through window over one monitor with our pointer and drawings. Clicks go straight through it.
sealed class Overlay : Window
{
    static readonly Brush Accent = Look.Accent, Dark = Frozen(0xF0, 0x14, 0x18, 0x22);

    readonly Canvas canvas = new();
    readonly Canvas marks = new();
    readonly Polygon pointer;
    readonly TranslateTransform place = new();
    Rectangle monitor;
    double scale = 1;
    bool shown;

    /// Whether Windows keeps this window out of screen pictures.
    public bool Hidden { get; private set; }

    public Overlay()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        IsHitTestVisible = false;
        Title = Product.Name + " overlay";
        pointer = new Polygon
        {
            Points = [new(0, 0), new(0, 22), new(6, 17), new(10, 26), new(14, 24), new(10, 15.5), new(18, 15.5)],
            Fill = Accent, Stroke = Brushes.White, StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round,
            RenderTransform = place, Visibility = Visibility.Collapsed,
        };
        canvas.Children.Add(marks);
        canvas.Children.Add(pointer);
        Content = canvas;
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            Native.SetWindowLong(h, Native.GWL_EXSTYLE, Native.GetWindowLong(h, Native.GWL_EXSTYLE)
                | Native.WS_EX_TRANSPARENT | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
            Hidden = Native.SetWindowDisplayAffinity(h, Native.WDA_EXCLUDEFROMCAPTURE);
        };
    }

    static SolidColorBrush Frozen(byte a, byte r, byte g, byte b)
    {
        var x = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        x.Freeze();
        return x;
    }

    void Cover(int x, int y)
    {
        var (bounds, _, s) = Native.MonitorAt(x, y);
        if (!shown) { Show(); shown = true; }
        if (bounds == monitor) return;
        marks.Children.Clear();
        monitor = bounds;
        scale = s;
        var h = new WindowInteropHelper(this).Handle;
        // Twice, because crossing to a monitor with another scale resizes the window by itself.
        for (int i = 0; i < 2; i++)
            Native.SetWindowPos(h, Native.HWND_TOPMOST, bounds.X, bounds.Y, bounds.Width, bounds.Height, Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
        Hidden = Native.SetWindowDisplayAffinity(h, Native.WDA_EXCLUDEFROMCAPTURE);
    }

    System.Windows.Point Local(Point p) => new((p.X - monitor.X) / scale, (p.Y - monitor.Y) / scale);

    /// Glides to a place on screen. Returns when it gets there.
    public async Task PointAsync(Point p, bool press)
    {
        Cover(p.X, p.Y);
        var to = Local(p);
        bool first = pointer.Visibility != Visibility.Visible;
        if (first) { place.X = to.X + 60; place.Y = to.Y + 60; pointer.Visibility = Visibility.Visible; }
        double far = Math.Sqrt(Math.Pow(to.X - place.X, 2) + Math.Pow(to.Y - place.Y, 2));
        var time = TimeSpan.FromMilliseconds(Math.Clamp(90 + far / 6, 100, 240));
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        place.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(to.X, time) { EasingFunction = ease });
        place.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(to.Y, time) { EasingFunction = ease });
        await Task.Delay(time);
        if (press) Ripple(to);
    }

    void Ripple(System.Windows.Point at)
    {
        var ring = new Ellipse { Width = 36, Height = 36, Stroke = Accent, StrokeThickness = 3, RenderTransformOrigin = new(0.5, 0.5), RenderTransform = new ScaleTransform(0.3, 0.3) };
        Canvas.SetLeft(ring, at.X - 18);
        Canvas.SetTop(ring, at.Y - 18);
        canvas.Children.Add(ring);
        var t = TimeSpan.FromMilliseconds(320);
        var fade = new DoubleAnimation(1, 0, t);
        fade.Completed += (_, _) => canvas.Children.Remove(ring);
        ring.RenderTransform.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.2, t));
        ring.RenderTransform.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.2, t));
        ring.BeginAnimation(OpacityProperty, fade);
    }

    public void Box(Rectangle r, bool round, string? text)
    {
        Cover(r.X + r.Width / 2, r.Y + r.Height / 2);
        r.Inflate(8, 8);
        var a = Local(r.Location);
        double w = r.Width / scale, h = r.Height / scale;
        Shape s = round ? new Ellipse() : new System.Windows.Shapes.Rectangle { RadiusX = 8, RadiusY = 8 };
        s.Width = w; s.Height = h; s.Stroke = Accent; s.StrokeThickness = 4;
        Canvas.SetLeft(s, a.X);
        Canvas.SetTop(s, a.Y);
        Appear(s);
        if (!string.IsNullOrWhiteSpace(text)) Caption(new(a.X, a.Y + h + 8), text);
    }

    public void Arrow(Point from, Point to, string? text)
    {
        Cover(to.X, to.Y);
        var a = Local(from);
        var b = Local(to);
        var v = b - a;
        if (v.Length < 1) return;
        v.Normalize();
        var side = new Vector(-v.Y, v.X);
        var neck = b - v * 16;
        var g = new GeometryGroup();
        g.Children.Add(new LineGeometry(a, neck));
        g.Children.Add(new PathGeometry([new PathFigure(b, [new PolyLineSegment([neck + side * 9, neck - side * 9], true)], true)]));
        Appear(new System.Windows.Shapes.Path { Data = g, Stroke = Accent, Fill = Accent, StrokeThickness = 5, StrokeStartLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round });
        if (!string.IsNullOrWhiteSpace(text)) Caption(new(a.X, a.Y + 8), text);
    }

    public void Label(Point at, string text)
    {
        Cover(at.X, at.Y);
        Caption(Local(at), text);
    }

    void Caption(System.Windows.Point at, string text)
    {
        var b = new Border
        {
            Background = Dark, CornerRadius = new(8), Padding = new(12, 7, 12, 8), MaxWidth = 340,
            Child = new TextBlock { Text = text, Foreground = Brushes.White, FontSize = 15, FontFamily = new("Segoe UI"), TextWrapping = TextWrapping.Wrap },
        };
        b.Measure(new Size(340, double.PositiveInfinity));
        // Keep it on the screen.
        Canvas.SetLeft(b, Math.Clamp(at.X, 6, Math.Max(6, monitor.Width / scale - b.DesiredSize.Width - 6)));
        Canvas.SetTop(b, Math.Clamp(at.Y, 6, Math.Max(6, monitor.Height / scale - b.DesiredSize.Height - 6)));
        Appear(b);
    }

    void Appear(UIElement e)
    {
        marks.Children.Add(e);
        e.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
    }

    public int MarkCount => marks.Children.Count;
    public void ClearMarks() => marks.Children.Clear();
    public void HidePointer() => pointer.Visibility = Visibility.Collapsed;
}
