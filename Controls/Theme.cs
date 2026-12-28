using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Redline.Controls;

static class Theme
{
    public static readonly Brush Ink = Make("#FFFFFF"), Muted = Make("#BDBDBD"), Line = Make("#3A3A3A"), Panel = Make("#212121"), Raised = Make("#373737"),
        Good = Make("#15F784"), Warm = Make("#FFB020"), Hot = Make("#FF4B4B");
    public static readonly Brush Accent = Gradient(new(0, 0), new(1, 0));
    public static readonly Brush Metal = MakeMetal();
    static readonly Typeface Text1 = new(new FontFamily("Montserrat, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    static readonly Typeface Number1 = new(new FontFamily("Bahnschrift"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    public static Color Hex(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    static Brush Make(string hex)
    {
        var brush = new SolidColorBrush(Hex(hex));
        brush.Freeze();
        return brush;
    }

    static Brush Gradient(Point from, Point to)
    {
        var brush = new LinearGradientBrush([new(Hex("#F15798"), 0), new(Hex("#EE2C40"), 0.38), new(Hex("#F5781C"), 0.72), new(Hex("#FFB010"), 1)], from, to);
        brush.Freeze();
        return brush;
    }

    public static Brush ForTemperature(double t) => t >= 90 ? Hot : t >= 80 ? Warm : Good;

    /// <summary>Dark brushed metal: noise stretched sideways, made once at start-up.</summary>
    static Brush MakeMetal()
    {
        const int w = 2600, h = 256;
        var random = new Random(7);
        var pixels = new byte[w * h];
        for (int y = 0; y < h; y++)
        {
            double streak = random.NextDouble() * 5, run = 0;
            for (int x = 0; x < w; x++)
            {
                run += (random.NextDouble() * 9 - run) * 0.03;
                double light = 4 * Math.Sin(x * 2 * Math.PI / w + 1);   // wraps at the edges
                pixels[y * w + x] = (byte)Math.Clamp(29 + streak + run + light, 0, 255);
            }
        }
        var image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Gray8, null, pixels, w);
        var brush = new ImageBrush(image) { TileMode = TileMode.Tile, Viewport = new(0, 0, w, h), ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.None };
        brush.Freeze();
        return brush;
    }

    public static FormattedText Text(Visual owner, string text, double size, Brush brush) => Format(owner, text, size, brush, Text1);
    public static FormattedText Number(Visual owner, string text, double size, Brush brush) => Format(owner, text, size, brush, Number1);

    static FormattedText Format(Visual owner, string text, double size, Brush brush, Typeface face) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, brush, VisualTreeHelper.GetDpi(owner).PixelsPerDip);
}
