using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SMSModForge.Model;

namespace SMSModForge.Rendering;

/// <summary>
/// A character's face, small, for the Actor picker (the author, 1.8.0: "very
/// small previews in the dropdown options ... maybe adding just the face of the
/// characters but I don't know if we're able to determine what the
/// character's face should really be").
/// <para/>
/// Where the face is, is read off the bust itself: its blink picture is the
/// eyes and nothing else, drawn on the same canvas as the base, so the square
/// around them is the face - for the game's busts and a pack's alike. A blink
/// that does not land on the bust (Evelyn's alien borrows a crocodile-man's,
/// floating above its head) or no blink at all falls back to the top of the
/// visible art, which is a head on every bust that has one and still the
/// creature on one that does not. Nothing visible there at all, or no art: no
/// face, and the picker shows a neutral one.
/// <para/>
/// Safe off the UI thread: everything here works on pixels and hands back a
/// frozen picture. Remembered by file, size and time written.
/// </summary>
public static class CharacterFace
{
    /// <summary>Pixels a side of the face handed back; drawn at half that on
    /// a normal screen, so it stays sharp on a scaled one.</summary>
    public const int Side = 48;

    /// <summary>How wide the bust is decoded to find the face: the game's own
    /// copies are this size, and a pack's two-thousand-pixel bust needs no more
    /// to find a pair of eyes.</summary>
    private const int Work = 256;

    private static readonly object Gate = new();
    private static readonly Dictionary<string, BitmapSource?> Known = new();

    /// <summary>The bust files a character's face is cut from: the outfit
    /// <paramref name="outfitKey"/> names when the character has it, else the
    /// one it wears by default, else its first. Null when it has no bust.</summary>
    public static (string Base, string? Blink)? FilesOf(CharacterDef character, ModPack pack, string? packRoot, string? outfitKey = null)
    {
        var outfit = (string.IsNullOrWhiteSpace(outfitKey) ? null
                         : character.Outfits.FirstOrDefault(o => string.Equals(o.Key, outfitKey, StringComparison.OrdinalIgnoreCase)))
                     ?? character.Outfits.FirstOrDefault(o => string.Equals(o.Key, character.DefaultOutfit, StringComparison.OrdinalIgnoreCase))
                     ?? character.Outfits.FirstOrDefault();
        if (outfit == null || string.IsNullOrEmpty(outfit.GameObjectName)) return null;
        string? basePath = VanillaArtResolver.FindBaseSpritePath(outfit.GameObjectName, pack, packRoot);
        if (basePath == null) return null;
        return (basePath, VanillaArtResolver.FindBlinkSpritePath(outfit, packRoot));
    }

    /// <summary>The face in <paramref name="basePath"/>, using
    /// <paramref name="blinkPath"/> to find it; null when there is none to show.</summary>
    public static BitmapSource? Cut(string basePath, string? blinkPath)
    {
        string key = Stamp(basePath) + "|" + (blinkPath == null ? "" : Stamp(blinkPath));
        lock (Gate)
            if (Known.TryGetValue(key, out var known)) return known;

        BitmapSource? face = null;
        try { face = CutNow(basePath, blinkPath); }
        catch (Exception e) when (e is IOException or NotSupportedException or ArgumentException or InvalidOperationException
                                    or UnauthorizedAccessException or System.Runtime.InteropServices.COMException) { }

        lock (Gate) Known[key] = face;
        return face;
    }

    /// <summary>Pixels across and down of a head and shoulders (<see cref="HeadAndShoulders"/>): the box itself, in
    /// the 256 pixels a bust is read at, so nothing is drawn bigger than it is.</summary>
    public const int BustWidth = 128, BustHeight = 96;

    /// <summary>Pixels across and down of a figure (<see cref="Figure"/>), three wide to four high.</summary>
    public const int FigureWidth = 132, FigureHeight = 176;

    /// <summary>Pixels across and down of a bust to just under the hips (<see cref="ToTheHips"/>), three wide to four
    /// high as the figure is: measured over the game's busts, 176 down from the top is the waist, 200 to 215 the hips'
    /// widest and 224 the top of the legs.</summary>
    public const int HipsWidth = 165, HipsHeight = 220;

    private static readonly Dictionary<string, BitmapSource?> KnownBusts = new();
    private static readonly Dictionary<string, BitmapSource?> KnownFigures = new();
    private static readonly Dictionary<string, BitmapSource?> KnownHips = new();

    /// <summary>
    /// The head and shoulders in <paramref name="basePath"/>, four wide to three high: for the busts behind a
    /// Dialogues row (2.0.0, Arco: "semi-transparent bust up previews of characters involved in dialogues"). Null
    /// when there is none to show. Framed as <see cref="Frame"/> says.
    /// </summary>
    public static BitmapSource? HeadAndShoulders(string basePath, string? blinkPath)
        => Remembered(KnownBusts, basePath, blinkPath, BustWidth, BustHeight);

    /// <summary>
    /// More of the bust than <see cref="HeadAndShoulders"/>: from over the head to about the waist, three wide to four
    /// high - a character's row (2.0.0: an outfit's row first, until Arco asked for "the person preview to be what
    /// the outfit preview currently is"). The same scale and the same top as the head and shoulders.
    /// </summary>
    public static BitmapSource? Figure(string basePath, string? blinkPath)
        => Remembered(KnownFigures, basePath, blinkPath, FigureWidth, FigureHeight);

    /// <summary>
    /// More again: from over the head to just under the hips, three wide to four high - an outfit's row (2.0.0, Arco:
    /// "I was expecting the outfit preview to show just slightly below hip level"). The same top as the others, so
    /// in a row as high as a character's the outfit is drawn smaller, with more of it in sight.
    /// </summary>
    public static BitmapSource? ToTheHips(string basePath, string? blinkPath)
        => Remembered(KnownHips, basePath, blinkPath, HipsWidth, HipsHeight);

    private static BitmapSource? Remembered(Dictionary<string, BitmapSource?> known, string basePath, string? blinkPath, int wide, int high)
    {
        string key = Stamp(basePath) + "|" + (blinkPath == null ? "" : Stamp(blinkPath));
        lock (Gate)
            if (known.TryGetValue(key, out var hit)) return hit;

        BitmapSource? picture = null;
        try
        {
            var bust = Load(basePath);
            if (Frame(bust, blinkPath == null ? null : Load(blinkPath), wide) is { } at)
                picture = Box(bust, at.Left, at.Top, wide, high, wide, high);
        }
        catch (Exception e) when (e is IOException or NotSupportedException or ArgumentException or InvalidOperationException
                                    or UnauthorizedAccessException or System.Runtime.InteropServices.COMException) { }

        lock (Gate) known[key] = picture;
        return picture;
    }

    /// <summary>
    /// Where a box <paramref name="wide"/> pixels across starts, in the 256 a bust is read at.
    /// <para/>
    /// Every bust is drawn at the game's own scale - the game shows them all on the same canvas at the same size - so
    /// the box is the same size on every one, and only WHERE it sits comes from the bust: across, centred on the eyes;
    /// down, a fifth of the canvas over them, never more than a little over the top of what is drawn. Until 2.0.0 the
    /// box's size came from how far apart the blink's eyes are, which is the face's width only when both eyes are
    /// drawn: a bust turned so one eye shows (Cinderella's blink is 14 pixels wide, Naga's 18, where the game's run 22
    /// to 39) was cut as a close-up of half a face (Arco: "Why are different characters trimmed differently").
    /// A blink that does not land on the bust (Evelyn's alien borrows a crocodile-man's, floating above its head) or
    /// no blink at all: the top of what is drawn, centred on what is drawn there.
    /// </summary>
    private static (double Left, double Top)? Frame(Pixels bust, Pixels? blink, int wide)
    {
        var art = Drawn(bust);
        if (art == null) return null;
        var (l, t, r, b) = art.Value;
        double above = bust.Width * 0.19, slack = bust.Width * 0.02;

        if (blink != null && EyesOn(bust, blink) is { } e)
        {
            double eyeY = (e.T + e.B) / 2.0;
            return ((e.L + e.R) / 2.0 - wide / 2.0, Math.Max(eyeY - above, t - slack));
        }
        var band = Drawn(bust, l, t, r, Math.Min(b, t + Math.Max(1, (b - t) * 15 / 100))) ?? art.Value;
        return ((band.L + band.R) / 2.0 - wide / 2.0, t - slack);
    }

    private static string Stamp(string path)
    {
        var info = new FileInfo(path);
        return info.Exists ? $"{path}:{info.Length}:{info.LastWriteTimeUtc.Ticks}" : path;
    }

    private sealed class Pixels
    {
        public int Width, Height;
        public byte[] Bgra = Array.Empty<byte>();
        public byte Alpha(int x, int y) => Bgra[(y * Width + x) * 4 + 3];
    }

    private static Pixels Load(string path)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        image.UriSource = new Uri(path);
        image.DecodePixelWidth = Work;
        image.EndInit();
        image.Freeze();
        var bgra = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        var p = new Pixels { Width = bgra.PixelWidth, Height = bgra.PixelHeight };
        p.Bgra = new byte[p.Width * p.Height * 4];
        bgra.CopyPixels(p.Bgra, p.Width * 4, 0);
        return p;
    }

    /// <summary>The smallest box holding every pixel more than faintly drawn,
    /// or null.</summary>
    private static (int L, int T, int R, int B)? Drawn(Pixels p, int left = 0, int top = 0, int right = -1, int bottom = -1)
    {
        if (right < 0) right = p.Width;
        if (bottom < 0) bottom = p.Height;
        int l = int.MaxValue, t = int.MaxValue, r = -1, b = -1;
        for (int y = top; y < bottom; y++)
            for (int x = left; x < right; x++)
                if (p.Alpha(x, y) > 16)
                {
                    if (x < l) l = x;
                    if (x > r) r = x;
                    if (y < t) t = y;
                    if (y > b) b = y;
                }
        return r < 0 ? null : (l, t, r + 1, b + 1);
    }

    private static BitmapSource? CutNow(string basePath, string? blinkPath)
    {
        var bust = Load(basePath);
        var art = Drawn(bust);
        if (art == null) return null;

        double cx, top, side;
        var eyes = blinkPath == null ? null : EyesOn(bust, Load(blinkPath));
        if (eyes is { } e)
        {
            // A face is the same size on every bust, which is drawn at the game's scale (see Frame): about two and a
            // half eye-spans of a face looking straight out, a little more below the eyes than above them. Not from
            // the blink's width, which is half a face on a bust that shows one eye (2.0.0).
            cx = (e.L + e.R) / 2.0;
            side = bust.Width * 0.28;
            top = (e.T + e.B) / 2.0 - side * 0.42;
        }
        else
        {
            // The top of whatever is drawn, centred on what is drawn in its top
            // band: a head, or the top of something with none.
            var (l, t, r, b) = art.Value;
            side = Math.Min(r - l, b - t) * 0.5;
            var band = Drawn(bust, l, t, r, Math.Min(b, t + Math.Max(1, (b - t) * 15 / 100))) ?? art.Value;
            cx = (band.L + band.R) / 2.0;
            top = t;
        }

        return Square(bust, cx - side / 2, top, side);
    }

    /// <summary>The blink's eyes, in the bust's pixels - or null when they do
    /// not land on anything the bust draws.</summary>
    private static (int L, int T, int R, int B)? EyesOn(Pixels bust, Pixels blink)
    {
        var drawn = Drawn(blink);
        if (drawn is not { } d) return null;
        double sx = (double)bust.Width / blink.Width, sy = (double)bust.Height / blink.Height;
        var eyes = ((int)(d.L * sx), (int)(d.T * sy), (int)Math.Ceiling(d.R * sx), (int)Math.Ceiling(d.B * sy));
        int cx = Math.Clamp((eyes.Item1 + eyes.Item3) / 2, 0, bust.Width - 1);
        int cy = Math.Clamp((eyes.Item2 + eyes.Item4) / 2, 0, bust.Height - 1);
        return bust.Alpha(cx, cy) > 16 ? eyes : null;
    }

    /// <summary>The square from (<paramref name="left"/>, <paramref name="top"/>)
    /// of side <paramref name="side"/>, averaged down to <see cref="Side"/>;
    /// what falls outside the bust is clear. Null when almost nothing in it is
    /// drawn.</summary>
    private static BitmapSource? Square(Pixels bust, double left, double top, double side)
        => Box(bust, left, top, side, side, Side, Side);

    /// <summary>The box from (<paramref name="left"/>, <paramref name="top"/>),
    /// <paramref name="wide"/> by <paramref name="high"/>, averaged down to
    /// <paramref name="outW"/> by <paramref name="outH"/>; as <see cref="Square"/>.</summary>
    private static BitmapSource? Box(Pixels bust, double left, double top, double wide, double high, int outW, int outH)
    {
        var output = new byte[outW * outH * 4];
        double step = high / outH;
        int drawn = 0;
        for (int oy = 0; oy < outH; oy++)
            for (int ox = 0; ox < outW; ox++)
            {
                // Area average over the source pixels this one covers, with
                // alpha weighting so a clear edge does not darken the colour.
                double x0 = left + ox * step, y0 = top + oy * step;
                int xa = (int)Math.Floor(x0), ya = (int)Math.Floor(y0);
                int xb = Math.Max(xa + 1, (int)Math.Ceiling(x0 + step)), yb = Math.Max(ya + 1, (int)Math.Ceiling(y0 + step));
                double a = 0, r = 0, g = 0, bl = 0; int n = 0;
                for (int y = ya; y < yb; y++)
                    for (int x = xa; x < xb; x++)
                    {
                        n++;
                        if (x < 0 || y < 0 || x >= bust.Width || y >= bust.Height) continue;
                        int i = (y * bust.Width + x) * 4;
                        double pa = bust.Bgra[i + 3] / 255.0;
                        a += pa; bl += bust.Bgra[i] * pa; g += bust.Bgra[i + 1] * pa; r += bust.Bgra[i + 2] * pa;
                    }
                int o = (oy * outW + ox) * 4;
                if (a > 0)
                {
                    output[o] = (byte)(bl / a); output[o + 1] = (byte)(g / a); output[o + 2] = (byte)(r / a);
                    output[o + 3] = (byte)Math.Round(255 * a / n);
                    if (output[o + 3] > 16) drawn++;
                }
            }
        if (drawn < outW * outH / 10) return null;
        var bitmap = BitmapSource.Create(outW, outH, 96, 96, PixelFormats.Bgra32, null, output, outW * 4);
        bitmap.Freeze();
        return bitmap;
    }
}
