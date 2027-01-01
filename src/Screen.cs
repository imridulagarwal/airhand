using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace Airhand;

/// One picture of a monitor. `Wide` and `High` are the scale of the model's points across it.
/// ChatGPT counts in pixels of the picture, even when told otherwise. The local model counts to 1000.
sealed record Shot(byte[] Jpeg, ulong Hash, Rectangle Bounds, IntPtr Window, int Wide = 1000, int High = 1000)
{
    public string DataUrl => "data:image/jpeg;base64," + Convert.ToBase64String(Jpeg);

    public Point ToScreen(double x, double y)
    {
        if (x > Wide || y > High) throw new StepFailed($"That place is outside the picture, which is {Wide} by {High}.");
        return new(
            Bounds.X + Math.Clamp((int)(x * Bounds.Width / Wide), 0, Bounds.Width - 1),
            Bounds.Y + Math.Clamp((int)(y * Bounds.Height / High), 0, Bounds.Height - 1));
    }

    public (int X, int Y) ToModel(Point p) => (
        (int)Math.Round((p.X - Bounds.X) * (double)Wide / Bounds.Width),
        (int)Math.Round((p.Y - Bounds.Y) * (double)High / Bounds.Height));
}

static class Screen
{
    /// Longest side of the picture that is sent. More pixels cost more tokens.
    public const int LongSide = 1440;

    static readonly ImageCodecInfo Codec = ImageCodecInfo.GetImageEncoders().First(c => c.MimeType == "image/jpeg");

    public static Shot Take(IntPtr window, int longSide = LongSide)
    {
        var bounds = Native.MonitorOf(window).Bounds;
        using var full = Copy(bounds);
        // Private apps are painted over before anybody sees the picture.
        using (var hidden = Private.Seen(bounds))
            if (hidden is not null) { using var g = Graphics.FromImage(full); hidden.Translate(-bounds.X, -bounds.Y); g.FillRegion(Brushes.Black, hidden); }
        double scale = Math.Min(1, (double)longSide / Math.Max(bounds.Width, bounds.Height));
        using var small = Resize(full, (int)Math.Round(bounds.Width * scale), (int)Math.Round(bounds.Height * scale), InterpolationMode.HighQualityBilinear);
        using var ms = new MemoryStream();
        using var p = new EncoderParameters(1);
        p.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 80L);
        small.Save(ms, Codec, p);
        return longSide == LongSide ? new Shot(ms.ToArray(), HashOf(small), bounds, window, small.Width, small.Height) : new Shot(ms.ToArray(), HashOf(small), bounds, window);
    }

    /// Waits until the picture stops changing, or gives up. Replaces fixed pauses after each step.
    public static async Task SettleAsync(IntPtr window, int maxMs, CancellationToken stop)
    {
        // Only the window we work in. A video behind it never stops.
        var bounds = Rectangle.Intersect(Native.VisibleRect(window), Native.MonitorOf(window).Bounds);
        if (bounds.Width < 40 || bounds.Height < 40) bounds = Native.MonitorOf(window).Bounds;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await Task.Delay(40, stop);
        var before = Thumb(bounds);
        int calm = 0;
        while (clock.ElapsedMilliseconds < maxMs)
        {
            await Task.Delay(50, stop);
            var now = Thumb(bounds);
            // A blinking caret or a clock is a handful of dots. A page that loads is many.
            calm = Different(before, now) < 0.002 ? calm + 1 : 0;
            if (calm >= 2) return;
            before = now;
        }
    }

    /// For the self-test: whether one part of the screen stayed the same.
    public static ulong HashArea(Rectangle r) { using var b = Copy(r); return HashOf(b); }

    static byte[] Thumb(Rectangle bounds)
    {
        using var full = Copy(bounds);
        using var small = Resize(full, 240, Math.Max(1, 240 * bounds.Height / bounds.Width), InterpolationMode.Low);
        return Pixels(small);
    }

    static double Different(byte[] a, byte[] b)
    {
        if (a.Length != b.Length) return 1;
        int changed = 0;
        for (int i = 0; i < a.Length; i += 4)
            if (Math.Abs(a[i] - b[i]) + Math.Abs(a[i + 1] - b[i + 1]) + Math.Abs(a[i + 2] - b[i + 2]) > 24) changed++;
        return changed * 4.0 / a.Length;
    }

    static Bitmap Copy(Rectangle r)
    {
        var bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppRgb);
        try
        {
            using var g = Graphics.FromImage(bmp);
            g.CopyFromScreen(r.Location, Point.Empty, r.Size, CopyPixelOperation.SourceCopy);
            return bmp;
        }
        catch (Exception)
        {
            bmp.Dispose();
            throw new StepFailed("Windows wouldn't share the screen. It may be locked or showing a security prompt.");
        }
    }

    static Bitmap Resize(Bitmap from, int w, int h, InterpolationMode mode)
    {
        var to = new Bitmap(w, h, PixelFormat.Format32bppRgb);
        using var g = Graphics.FromImage(to);
        g.InterpolationMode = mode;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.CompositingMode = CompositingMode.SourceCopy;
        g.DrawImage(from, new Rectangle(0, 0, w, h));
        return to;
    }

    static byte[] Pixels(Bitmap b)
    {
        var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try
        {
            var bytes = new byte[d.Stride * d.Height];
            Marshal.Copy(d.Scan0, bytes, 0, bytes.Length);
            return bytes;
        }
        finally { b.UnlockBits(d); }
    }

    static ulong HashOf(Bitmap b)
    {
        ulong h = 14695981039346656037;
        foreach (var v in MemoryMarshal.Cast<byte, ulong>(Pixels(b).AsSpan())) h = (h ^ v) * 1099511628211;
        return h;
    }
}
