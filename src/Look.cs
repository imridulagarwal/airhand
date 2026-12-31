using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Airhand;

/// Colours, buttons and movement that all windows share.
static class Look
{
    /// Not frozen, so a change of theme shows at once in everything that uses them. Only the window thread may touch them.
    static SolidColorBrush Paint() => new(Colors.Black);
    public static readonly SolidColorBrush Back = Paint(), Card = Paint(), Edge = Paint(), Text = Paint(), Quiet = Paint(), Accent = Paint(), OnAccent = Paint(), Raised = Paint(), Red = Paint(), Green = Paint(), Amber = Paint(),
        // For charts: the model, the tools, speech and waiting. People who see few colours can tell them apart too.
        One = Paint(), Two = Paint(), Three = Paint(), Rest = Paint();

    static readonly SolidColorBrush[] Order = [Back, Card, Edge, Text, Quiet, Accent, OnAccent, Raised, Red, Green, Amber, One, Two, Three, Rest];
    public static readonly (string Name, bool Dark, string Colours)[] Themes =
    [
        ("Midnight", true, "171A21 20242D 3A404D F2F4F8 A6AEBD 2F7BFF FFFFFF 2A2F3A E5484D 3DD68C F5A524 338CED E76624 00A888 6B7385"),
        ("Paper", false, "F7F5F0 FFFFFF D9D4C8 23262D 5B606B 0E7C66 FFFFFF E9E5DB C8363B 1B8A55 B0700A 257DE0 F47230 00B894 A39D90"),
        ("Marigold", true, "2A1A2E 35233A 553A5C FFF3E0 D2BECE FFA62B 2A1A2E 452F4B F0625F 5BD69A FFE08A 338CED E76624 00A888 8A7391"),
    ];

    public static string Theme { get; private set; } = "";
    static bool dark = true;

    static Look()
    {
        Use(null);
        // Thin scroll bars in our colours. The ones of Windows are white in every theme.
        if (Application.Current is not { } app) return;
        var style = (Style)System.Windows.Markup.XamlReader.Parse("""
            <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ScrollBar">
              <Setter Property="Width" Value="12"/><Setter Property="MinWidth" Value="0"/>
              <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ScrollBar">
                <Track x:Name="PART_Track" IsDirectionReversed="True">
                  <Track.DecreaseRepeatButton><RepeatButton Command="ScrollBar.PageUpCommand" Opacity="0" Focusable="False"/></Track.DecreaseRepeatButton>
                  <Track.IncreaseRepeatButton><RepeatButton Command="ScrollBar.PageDownCommand" Opacity="0" Focusable="False"/></Track.IncreaseRepeatButton>
                  <Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType="Thumb"><Border Background="Transparent"><Border Margin="3,2" CornerRadius="3" Background="{DynamicResource ScrollThumb}"/></Border></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
                </Track></ControlTemplate></Setter.Value></Setter>
              <Style.Triggers><Trigger Property="Orientation" Value="Horizontal"><Setter Property="Width" Value="Auto"/><Setter Property="Height" Value="12"/></Trigger></Style.Triggers>
            </Style>
            """);
        app.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = style;
    }

    public static void Use(string? theme)
    {
        var (name, isDark, colours) = Themes.FirstOrDefault(t => t.Name == theme) is { Name: not null } hit ? hit : Themes[0];
        (Theme, dark) = (name, isDark);
        var all = colours.Split(' ');
        for (int i = 0; i < Order.Length; i++) Order[i].Color = (Color)ColorConverter.ConvertFromString("#" + all[i]);
        if (Application.Current is not { } app) return;
        // Windows freezes brushes in this list, so it gets a new one.
        app.Resources["ScrollThumb"] = new SolidColorBrush(Rest.Color);
        foreach (Window w in app.Windows) Frame(w);
    }

    /// The title bar belongs to Windows. It only knows light and dark.
    static void Frame(Window w)
    {
        int on = dark ? 1 : 0;
        if (new WindowInteropHelper(w).Handle is var h && h != IntPtr.Zero) Native.DwmSetWindowAttribute(h, 20, ref on, 4);
    }

    /// Buttons in a strong colour have their own text colour.
    static Brush Ink(Brush back) => back == Accent || back == Red ? OnAccent : Text;
    public static void Repaint(Button b, Brush back) { b.Background = back; b.Foreground = Ink(back); }

    /// The app's sign: a pointer with a voice. The colours follow the theme.
    public static FrameworkElement Logo(double size)
    {
        var c = new Canvas { Width = 96, Height = 96 };
        c.Children.Add(new Border { Width = 96, Height = 96, CornerRadius = new(22), Background = Raised });
        c.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse("M30,22 L30,74 L43,62 L52,81 L62,77 L53,58 L70,56 Z"), Fill = Text });
        c.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse("M61,28 Q73,37 72,49 M63,14 Q87,26 85,50"), Stroke = Accent, StrokeThickness = 6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
        return new Viewbox { Width = size, Height = size, Child = c };
    }

    /// Signs from the font that comes with Windows.
    public const string Pause = "\uE769", Play = "\uE768", Gear = "\uE713", Chart = "\uE9D2";
    public static Button Sign(string sign, Brush back, Action click, double size, string says)
    {
        var b = Button(sign, back, click, size, says);
        b.FontFamily = new("Segoe Fluent Icons, Segoe MDL2 Assets");
        return b;
    }

    public static Button Button(string text, Brush back, Action click, double size = 14, string? says = null)
    {
        var face = new FrameworkElementFactory(typeof(Border), "face");
        face.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        face.SetValue(Border.PaddingProperty, size < 13.5 ? new Thickness(9, 4, 9, 5) : new Thickness(12, 6, 12, 7));
        face.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(System.Windows.Controls.Control.BackgroundProperty));
        var inside = new FrameworkElementFactory(typeof(ContentPresenter));
        inside.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        inside.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        face.AppendChild(inside);
        var look = new ControlTemplate(typeof(Button)) { VisualTree = face };
        var over = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        over.Setters.Add(new Setter(UIElement.OpacityProperty, 0.78, "face"));
        look.Triggers.Add(over);
        var off = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        off.Setters.Add(new Setter(UIElement.OpacityProperty, 0.4, "face"));
        look.Triggers.Add(off);
        var b = new Button { Content = text, Background = back, Foreground = Ink(back), FontSize = size, Template = look, Margin = new(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Focusable = false, Cursor = Cursors.Hand };
        if (says is not null) { System.Windows.Automation.AutomationProperties.SetName(b, says); b.ToolTip = says; }
        b.Click += (_, _) => click();
        return b;
    }

    public static TextBlock Words(string text, double size = 14, Brush? colour = null, bool bold = false) => new() { Text = text, FontSize = size, Foreground = colour ?? Text, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap };

    /// Buttons of which one is chosen.
    public static WrapPanel Choice(IEnumerable<(string Label, string Value)> all, string now, Action<string> chosen)
    {
        var row = new WrapPanel();
        foreach (var (label, value) in all)
        {
            Button b = null!;
            b = Button(label, value == now ? Accent : Raised, () => { foreach (Button x in row.Children) Repaint(x, Raised); Repaint(b, Accent); chosen(value); }, 13);
            b.Margin = new(0, 0, 6, 6);
            row.Children.Add(b);
        }
        return row;
    }

    public static TextBox Field(string says)
    {
        var f = new TextBox { Background = Raised, Foreground = Text, CaretBrush = Text, BorderBrush = Edge, BorderThickness = new(1), Padding = new(8, 6, 8, 6), FontSize = 14 };
        System.Windows.Automation.AutomationProperties.SetName(f, says);
        return f;
    }

    /// An ordinary window in our colours.
    public static Window Window(string title, double width, double height, UIElement content)
    {
        var w = new Window
        {
            Title = title, Width = width, Height = height, MinWidth = 460, MinHeight = 360, Background = Back, FontFamily = new("Segoe UI"), WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Content = content, UseLayoutRounding = true,
        };
        w.SourceInitialized += (_, _) => Frame(w);
        // The bar and the task list lie on top of everything. A window that somebody works in must lie on top of those.
        w.Activated += (_, _) => w.Topmost = true;
        w.Deactivated += (_, _) => w.Topmost = false;
        return w;
    }

    /// Shows a window in front of everything, also when the click came from the bar, which never has the keyboard.
    public static void Front(Window w)
    {
        w.Topmost = true;
        w.Show();
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
        Native.SetForegroundWindow(new WindowInteropHelper(w).Handle);
    }

    // --- Movement. Few pictures a second and only while something happens, so it costs next to nothing.

    public static bool Moves => SystemParameters.ClientAreaAnimation;

    static DoubleAnimation Way(double? from, double to, int ms, bool forever = false)
    {
        var a = new DoubleAnimation { From = from, To = to, Duration = TimeSpan.FromMilliseconds(ms), EasingFunction = forever ? new SineEase { EasingMode = EasingMode.EaseInOut } : new CubicEase { EasingMode = EasingMode.EaseOut }, AutoReverse = forever };
        if (forever) a.RepeatBehavior = RepeatBehavior.Forever;
        Timeline.SetDesiredFrameRate(a, forever ? 20 : 45);
        return a;
    }

    public static void Animate(UIElement e, DependencyProperty p, double? from, double to, int ms, Action? then = null)
    {
        if (!Moves) { e.BeginAnimation(p, null); e.SetValue(p, to); then?.Invoke(); return; }
        var a = Way(from, to, ms);
        if (then is not null) a.Completed += (_, _) => then();
        e.BeginAnimation(p, a);
    }

    /// Comes in from a little way off and fades in.
    public static void Arrive(FrameworkElement e, double x, double y)
    {
        if (!Moves) return;
        var t = new TranslateTransform();
        e.RenderTransform = t;
        t.BeginAnimation(TranslateTransform.XProperty, Way(x, 0, 220));
        t.BeginAnimation(TranslateTransform.YProperty, Way(y, 0, 220));
        e.BeginAnimation(UIElement.OpacityProperty, Way(0, 1, 180));
    }

    /// Grows and shrinks slowly, like breathing. Off stops it completely.
    public static void Breathe(FrameworkElement e, bool on)
    {
        if (e.RenderTransform is not ScaleTransform s) { e.RenderTransformOrigin = new(0.5, 0.5); e.RenderTransform = s = new ScaleTransform(1, 1); }
        if (on == s.HasAnimatedProperties) return;
        var a = on && Moves ? Way(0.72, 1.25, 620, true) : null;
        s.BeginAnimation(ScaleTransform.ScaleXProperty, a);
        s.BeginAnimation(ScaleTransform.ScaleYProperty, a);
    }

    /// A strip of light that runs along a line while something is being done.
    public static (Border Line, Action<bool> Run) Runner(double width)
    {
        var light = new Border { Width = width * 0.3, Height = 3, CornerRadius = new(1.5), Background = Accent, HorizontalAlignment = HorizontalAlignment.Left };
        var line = new Border { Height = 3, CornerRadius = new(1.5), Background = Raised, ClipToBounds = true, Child = light, Visibility = Visibility.Collapsed };
        var t = new TranslateTransform();
        light.RenderTransform = t;
        return (line, on =>
        {
            if (on == (line.Visibility == Visibility.Visible)) return;
            line.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            t.BeginAnimation(TranslateTransform.XProperty, on && Moves ? Way(0, width * 0.7, 1100, true) : null);
        });
    }
}
