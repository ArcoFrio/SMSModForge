using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SMSModForge.Services;

/// <summary>
/// A material's grain (2026-12-09): the proof sheet's paper, the cyanotype's fibre, a darkroom's film - on the film
/// border round the previews only. Laid over the whole window's background it made the editor too busy (Arco). The
/// border is one small tile of its colour with the grain in it, made once per theme and repeated by the card; the
/// picture of the game inside it is never grained, and nothing is drawn over anything.
/// <para/>
/// Cheap by construction: one opaque 128-pixel tile, frozen; nothing is drawn per frame.
/// </summary>
internal static class Grain
{
    private const int Size = 128;
    private static readonly Dictionary<(int, Color), Brush> Made = new();

    /// <summary>A surface of <paramref name="window"/> with grain of <paramref name="strength"/> 0-1 in it: darker
    /// specks on a light colour, lighter on a dark. A plain brush of the colour when there is none.</summary>
    public static Brush Surface(double strength, Color window)
    {
        int steps = (int)Math.Round(Math.Clamp(strength, 0, 1) * 20);
        if (Made.TryGetValue((steps, window), out var made)) return made;
        Brush brush = steps == 0 ? new SolidColorBrush(window) : Tile(steps / 20.0, window);
        brush.Freeze();
        Made[(steps, window)] = brush;
        return brush;
    }

    /// <summary>The furthest a speck of <see cref="Surface"/>'s grain goes from <paramref name="window"/>: what
    /// words printed on it must read on as well as on the colour itself. Paper's edge print, worked out on the plain
    /// rebate, measured 4.1 to 1 on its specks (2.0.0).</summary>
    public static Color Furthest(double strength, Color window)
    {
        double steps = Math.Round(Math.Clamp(strength, 0, 1) * 20) / 20.0;
        if (steps <= 0) return window;
        var (ink, most) = Speck(steps, window);
        return Color.FromRgb(Mix(window.R, ink, most), Mix(window.G, ink, most), Mix(window.B, ink, most));
    }

    private static (byte Ink, double Most) Speck(double strength, Color window)
    {
        bool dark = 0.2126 * window.R + 0.7152 * window.G + 0.0722 * window.B < 128;
        return (dark ? (byte)255 : (byte)0, strength * (dark ? 0.13 : 0.16));
    }

    private static Brush Tile(double strength, Color window)
    {
        // The same specks every time (a fixed seed): a theme looks the same at every start.
        var random = new Random(20261209);
        var (ink, most) = Speck(strength, window);
        var pixels = new byte[Size * Size * 4];
        for (int i = 0; i < Size * Size; i++)
        {
            // Most pixels nearly untouched, a few further: paper rather than static.
            double v = random.NextDouble();
            double a = most * v * v * v;
            pixels[i * 4] = Mix(window.B, ink, a);
            pixels[i * 4 + 1] = Mix(window.G, ink, a);
            pixels[i * 4 + 2] = Mix(window.R, ink, a);
            pixels[i * 4 + 3] = 255;
        }
        var tile = BitmapSource.Create(Size, Size, 96, 96, PixelFormats.Bgra32, null, pixels, Size * 4);
        tile.Freeze();
        var brush = new ImageBrush(tile)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, Size, Size),
            ViewportUnits = BrushMappingMode.Absolute,
            Stretch = Stretch.None,
            AlignmentX = AlignmentX.Left,
            AlignmentY = AlignmentY.Top,
        };
        RenderOptions.SetCachingHint(brush, CachingHint.Cache);
        return brush;
    }

    private static byte Mix(byte from, byte to, double t) => (byte)Math.Round(from + (to - from) * t);
}
