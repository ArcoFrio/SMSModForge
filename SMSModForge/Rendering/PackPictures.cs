using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SMSModForge.Rendering;

/// <summary>
/// The game's interface pictures with the pack's own beside them, for a preview that draws one of the game's screens
/// with a pack's picture on one of its objects (2.0.0, the Map tab's buttons). A pack's picture is named by its file and
/// when it was written (<see cref="NameOf"/>), so one painted over is read again.
/// </summary>
internal sealed class PackPictures : IUiAssets
{
    public static readonly PackPictures Instance = new();

    private const string Prefix = "forge:file:";
    private static readonly Dictionary<string, UiSprite?> Read = new(StringComparer.Ordinal);

    /// <summary>What an image names the picture at <paramref name="path"/> by, or null when there is none to read.</summary>
    public static string? NameOf(string path)
    {
        if (!File.Exists(path)) return null;
        string name = Prefix + File.GetLastWriteTimeUtc(path).Ticks + "|" + path;
        return Of(name) != null ? name : null;
    }

    private static UiSprite? Of(string name)
    {
        lock (Read)
        {
            if (Read.TryGetValue(name, out var kept)) return kept;
            if (Read.Count > 60) Read.Clear();
            return Read[name] = Load(name[(name.IndexOf('|') + 1)..]);
        }
    }

    private static UiSprite? Load(string path)
    {
        try
        {
            // Read whole and let go of, so the author can save over it while the preview is up.
            var image = new BitmapImage();
            using (var file = File.OpenRead(path))
            {
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = file;
                image.EndInit();
            }
            var picture = new FormatConvertedBitmap(image, PixelFormats.Pbgra32, null, 0);
            var pixels = new byte[picture.PixelWidth * picture.PixelHeight * 4];
            picture.CopyPixels(pixels, picture.PixelWidth * 4, 0);
            return new UiSprite(pixels, picture.PixelWidth, picture.PixelHeight);
        }
        catch (Exception e) when (e is IOException or NotSupportedException or UnauthorizedAccessException or FileFormatException or ArgumentException)
        {
            return null;
        }
    }

    public UiSprite? Sprite(string key) => VanillaUiLibrary.Assets.Sprite(key);
    public UiSprite? SpriteByName(string name) => name.StartsWith(Prefix, StringComparison.Ordinal) ? Of(name) : VanillaUiLibrary.Assets.SpriteByName(name);
    public UiFontSet? Font(string name) => VanillaUiLibrary.Assets.Font(name);
}
