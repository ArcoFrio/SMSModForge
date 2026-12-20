using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SMSModForge.Model;

namespace SMSModForge.Services;

/// <summary>
/// The square icon a pack shows before its name, made from the picture its
/// author chose and how they framed it (<see cref="PackIconDef"/>, 2.1.0).
/// <para/>
/// Plain arithmetic on the picture's pixels rather than WPF drawing, so it
/// gives the same pixels on any thread - the save makes the game's file with
/// it, and the icon editor and the ModForge tab show what it makes, so what the
/// author sees is what the game gets. Each pixel is the average of 4x4 points
/// inside it, so a turned edge and the rounded corners come out smooth: the
/// game draws the icon small, and a hard edge there would step.
/// </summary>
public static class PackIconRender
{
    /// <summary>A picture's pixels, premultiplied BGRA, top row first.</summary>
    public sealed class Picture
    {
        public int Width { get; init; }
        public int Height { get; init; }
        public byte[] Pixels { get; init; } = Array.Empty<byte>();
    }

    /// <summary>The longest side a chosen picture is kept at: plenty for an icon
    /// framed closely, and a photo of several megabytes is not carried in the pack.</summary>
    public const int LongestKept = 1024;

    /// <summary>How many points a side each pixel averages.</summary>
    private const int Samples = 4;

    /// <summary>Read a picture file; null when it is not one.</summary>
    public static Picture? Load(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile,
                                               BitmapCacheOption.OnLoad);
            if (decoder.Frames.Count == 0) return null;
            return FromBitmap(decoder.Frames[0]);
        }
        catch (Exception e) when (e is IOException or NotSupportedException or FileFormatException
                                       or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>A bitmap's pixels as a <see cref="Picture"/>.</summary>
    public static Picture FromBitmap(BitmapSource source)
    {
        var converted = new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
        int w = converted.PixelWidth, h = converted.PixelHeight;
        var pixels = new byte[w * h * 4];
        converted.CopyPixels(pixels, w * 4, 0);
        return new Picture { Width = w, Height = h, Pixels = pixels };
    }

    /// <summary>
    /// <paramref name="picture"/> no longer than <see cref="LongestKept"/> on its
    /// longer side, each new pixel the average of the ones it covers; the
    /// picture itself when it is already small enough.
    /// </summary>
    public static Picture Shrunk(Picture picture)
    {
        int longest = Math.Max(picture.Width, picture.Height);
        if (longest <= LongestKept) return picture;
        double f = (double)longest / LongestKept;
        int w = Math.Max(1, (int)Math.Round(picture.Width / f)), h = Math.Max(1, (int)Math.Round(picture.Height / f));
        var output = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            int y0 = (int)(y * f), y1 = Math.Min(picture.Height, Math.Max(y0 + 1, (int)((y + 1) * f)));
            for (int x = 0; x < w; x++)
            {
                int x0 = (int)(x * f), x1 = Math.Min(picture.Width, Math.Max(x0 + 1, (int)((x + 1) * f)));
                long b = 0, g = 0, r = 0, a = 0; int n = 0;
                for (int sy = y0; sy < y1; sy++)
                    for (int sx = x0; sx < x1; sx++)
                    {
                        int i = (sy * picture.Width + sx) * 4;
                        b += picture.Pixels[i]; g += picture.Pixels[i + 1]; r += picture.Pixels[i + 2]; a += picture.Pixels[i + 3]; n++;
                    }
                int o = (y * w + x) * 4;
                output[o] = (byte)(b / n); output[o + 1] = (byte)(g / n); output[o + 2] = (byte)(r / n); output[o + 3] = (byte)(a / n);
            }
        }
        return new Picture { Width = w, Height = h, Pixels = output };
    }

    /// <summary>The zoom at which the whole picture shows in the frame: its longer
    /// side spans it (<see cref="PackIconDef.Zoom"/> is 1 when the shorter does).</summary>
    public static double WholeZoom(Picture picture)
        => (double)Math.Min(picture.Width, picture.Height) / Math.Max(picture.Width, picture.Height);

    /// <summary>
    /// The icon, <paramref name="size"/> pixels a side, premultiplied BGRA: the
    /// picture framed as <paramref name="framing"/> says, inside a square with
    /// rounded corners (<see cref="Shared.PackIcon.CornerRadius"/>). Outside the
    /// picture, and outside the corners, it is clear.
    /// </summary>
    public static byte[] Render(Picture picture, PackIconDef framing, int size = Shared.PackIcon.Pixels)
    {
        var output = new byte[size * size * 4];
        if (picture.Width <= 0 || picture.Height <= 0 || size <= 0) return output;

        // Frame units per picture pixel, and the turn - undone for each point:
        // a point of the frame goes back through the move, the turn and the size
        // to the picture's own pixels.
        double zoom = framing.Zoom > 0 && double.IsFinite(framing.Zoom) ? framing.Zoom : 1;
        double perPixel = zoom / Math.Min(picture.Width, picture.Height);
        double angle = (double.IsFinite(framing.Rotation) ? framing.Rotation : 0) * Math.PI / 180;
        double cos = Math.Cos(angle), sin = Math.Sin(angle);
        double cx = picture.Width / 2.0, cy = picture.Height / 2.0;
        double radius = Shared.PackIcon.CornerRadius;
        int points = Samples * Samples;

        for (int py = 0; py < size; py++)
            for (int px = 0; px < size; px++)
            {
                double b = 0, g = 0, r = 0, a = 0;
                for (int sy = 0; sy < Samples; sy++)
                    for (int sx = 0; sx < Samples; sx++)
                    {
                        double fx = (px + (sx + 0.5) / Samples) / size - 0.5;
                        double fy = (py + (sy + 0.5) / Samples) / size - 0.5;
                        if (!InsideRounded(fx, fy, radius)) continue;
                        double dx = fx - framing.X, dy = fy - framing.Y;
                        // Turned back: the inverse of a clockwise turn on a y-down frame.
                        double ux = (cos * dx + sin * dy) / perPixel + cx;
                        double uy = (-sin * dx + cos * dy) / perPixel + cy;
                        Sample(picture, ux, uy, ref b, ref g, ref r, ref a);
                    }
                int o = (py * size + px) * 4;
                output[o] = (byte)Math.Round(b / points);
                output[o + 1] = (byte)Math.Round(g / points);
                output[o + 2] = (byte)Math.Round(r / points);
                output[o + 3] = (byte)Math.Round(a / points);
            }
        return output;
    }

    /// <summary>Whether a point of the frame is inside its rounded square.</summary>
    private static bool InsideRounded(double x, double y, double radius)
    {
        double qx = Math.Abs(x) - (0.5 - radius), qy = Math.Abs(y) - (0.5 - radius);
        if (qx <= 0 || qy <= 0) return Math.Abs(x) <= 0.5 && Math.Abs(y) <= 0.5;
        return qx * qx + qy * qy <= radius * radius;
    }

    /// <summary>The picture at a point between its pixels, blended from the four
    /// around it; clear past its edges, so its edge is soft rather than stepped.</summary>
    private static void Sample(Picture p, double x, double y, ref double b, ref double g, ref double r, ref double a)
    {
        double gx = x - 0.5, gy = y - 0.5;
        int x0 = (int)Math.Floor(gx), y0 = (int)Math.Floor(gy);
        double tx = gx - x0, ty = gy - y0;
        for (int j = 0; j < 2; j++)
            for (int i = 0; i < 2; i++)
            {
                int sx = x0 + i, sy = y0 + j;
                if (sx < 0 || sy < 0 || sx >= p.Width || sy >= p.Height) continue;
                double w = (i == 0 ? 1 - tx : tx) * (j == 0 ? 1 - ty : ty);
                int k = (sy * p.Width + sx) * 4;
                b += p.Pixels[k] * w; g += p.Pixels[k + 1] * w; r += p.Pixels[k + 2] * w; a += p.Pixels[k + 3] * w;
            }
    }

    /// <summary>Pixels from <see cref="Render"/> as an image to show.</summary>
    public static BitmapSource ToBitmap(byte[] pixels, int size = Shared.PackIcon.Pixels)
    {
        var bitmap = BitmapSource.Create(size, size, 96, 96, PixelFormats.Pbgra32, null, pixels, size * 4);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>Pixels as PNG bytes.</summary>
    public static byte[] ToPng(byte[] pixels, int size = Shared.PackIcon.Pixels)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(ToBitmap(pixels, size)));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    /// <summary>The pack's icon as it would be saved, or null when it has none
    /// or its picture cannot be read.</summary>
    public static byte[]? Make(ModPack pack, string packRoot, int size = Shared.PackIcon.Pixels)
    {
        var icon = pack?.Icon;
        if (icon == null || string.IsNullOrWhiteSpace(icon.Picture) || string.IsNullOrEmpty(packRoot)) return null;
        var picture = Load(Path.Combine(packRoot, icon.Picture.Replace('/', Path.DirectorySeparatorChar)));
        return picture == null ? null : Render(picture, icon, size);
    }

    /// <summary>
    /// Write the game's icon beside the manifest, or take it away when the pack
    /// has none: what the save does, after the manifest. A picture that cannot
    /// be read leaves no icon rather than an old one.
    /// </summary>
    public static void Write(ModPack pack, string packRoot)
    {
        string path = Path.Combine(packRoot, Shared.PackIcon.File);
        var pixels = Make(pack, packRoot);
        try
        {
            if (pixels == null) { if (File.Exists(path)) File.Delete(path); return; }
            File.WriteAllBytes(path, ToPng(pixels));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>
    /// Keep a chosen picture in the pack's folder, at most <see cref="LongestKept"/>
    /// on its longer side, named by what is in it - so choosing the same picture
    /// twice keeps one copy, and an earlier one is still there for Undo to go back
    /// to. Returns its path in the pack, or null when the file is not a picture.
    /// </summary>
    public static string? Keep(string file, string packRoot)
    {
        var picture = Load(file);
        if (picture == null) return null;
        picture = Shrunk(picture);
        byte[] png;
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(picture.Width, picture.Height, 96, 96,
                                                                       PixelFormats.Pbgra32, null, picture.Pixels, picture.Width * 4)));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            png = stream.ToArray();
        }
        string name = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(png))[..12].ToLowerInvariant() + ".png";
        string folder = Path.Combine(packRoot, Shared.PackIcon.SourceFolder);
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, name);
        if (!File.Exists(path)) File.WriteAllBytes(path, png);
        return Shared.PackIcon.SourceFolder + "/" + name;
    }
}
