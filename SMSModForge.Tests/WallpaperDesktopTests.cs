using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SMSModForge.Model;
using SMSModForge.Rendering;
using SMSModForge.Services;
using SMSModForge.View;
using SMSModForge.View.Controls;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>A wallpaper on the game's PC desktop (2.0.0): each part shown where the game has it and nowhere else.</summary>
public sealed class WallpaperDesktopTests
{
    private readonly ITestOutputHelper _out;
    public WallpaperDesktopTests(ITestOutputHelper o) => _out = o;

    private const int W = 1920, H = 1080;

    private static UiSprite Plain(byte r, byte g, byte b, int w = 64, int h = 64)
    {
        var px = new byte[w * h * 4];
        for (int i = 0; i < px.Length; i += 4) { px[i] = b; px[i + 1] = g; px[i + 2] = r; px[i + 3] = 255; }
        return new UiSprite(px, w, h);
    }

    private static byte[] Draw(DesktopParts parts, int ads = 1)
    {
        var px = GameDesktop.Render(Plain(200, 40, 160), parts, ads, out int w, out int h);
        Assert.NotNull(px);
        Assert.Equal((W, H), (w, h));
        return px!;
    }

    private static (byte R, byte G, byte B) At(byte[] px, int x, int y) { int i = (y * W + x) * 4; return (px[i + 2], px[i + 1], px[i]); }

    /// <summary>How many pixels of a box two pictures differ in.</summary>
    private static int Differ(byte[] a, byte[] b, int x0, int y0, int x1, int y1)
    {
        int n = 0;
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
                if (At(a, x, y) != At(b, x, y)) n++;
        return n;
    }

    [Fact]
    public void EachPartIsDrawnWhereTheGameHasIt()
    {
        if (!VanillaUiLibrary.IsAvailable) { _out.WriteLine("no extraction"); return; }
        var bare = Draw(DesktopParts.None);
        // A square picture fills the screen: the game stretches it. The control for all that follows.
        Assert.Equal(0, Differ(bare, bare.ToArray(), 0, 0, W, H));
        foreach (var (x, y) in new[] { (0, 0), (W - 1, 0), (0, H - 1), (W - 1, H - 1), (960, 540) }) Assert.Equal((200, 40, 160), At(bare, x, y));

        // The icons: two columns on the left and one on the right, as measured on the game's own screen; nothing in the middle.
        var icons = Draw(DesktopParts.Icons);
        Assert.True(Differ(bare, icons, 50, 90, 280, 480) > 3000);
        Assert.True(Differ(bare, icons, 1780, 90, 1890, 350) > 1500);
        Assert.Equal(0, Differ(bare, icons, 300, 0, 1770, H));

        // The bar: 46 rows of the game's grey (#D6D6D6) across the top, a plain box with no picture.
        var bar = Draw(DesktopParts.Bar);
        Assert.Equal((0xD6, 0xD6, 0xD6), At(bar, 40, 20));
        Assert.Equal((0xD6, 0xD6, 0xD6), At(bar, 1500, 5));
        Assert.Equal(0, Differ(bare, bar, 0, 50, W, H));

        // The ads: three, not always the same.
        var one = Draw(DesktopParts.Ads, 1);
        Assert.True(Differ(bare, one, 0, 0, W, H) > 200_000);
        Assert.Equal(0, Differ(one, Draw(DesktopParts.Ads, 1), 0, 0, W, H));
        Assert.True(Enumerable.Range(2, 4).Any(n => Differ(one, Draw(DesktopParts.Ads, n), 0, 0, W, H) > 50_000));
    }

    [Fact]
    public void ItIsDrawnInAMoment()
    {
        if (!VanillaUiLibrary.IsAvailable) return;
        var picture = Plain(200, 40, 160, W, H);
        GameDesktop.Render(picture, DesktopParts.Icons | DesktopParts.Bar, 1, out _, out _);   // the game's pictures read once
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < 5; i++) GameDesktop.Render(picture, DesktopParts.Icons | DesktopParts.Bar, 1, out _, out _);
        _out.WriteLine($"{sw.ElapsedMilliseconds / 5.0:0} ms a picture");
        Assert.True(sw.ElapsedMilliseconds / 5 < 400);
    }
}

/// <summary>The same on the Wallpapers tab, in both looks, and the pictures behind its rows (WA2).</summary>
[Trait("Speed", "Slow")]   // builds a real window
public sealed class WallpaperTabTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-wall-" + Guid.NewGuid().ToString("N"));
    public WallpaperTabTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    private static IEnumerable<T> Under<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t) yield return t;
            foreach (var d in Under<T>(c)) yield return d;
        }
    }

    private static void Settle(Window window) { window.UpdateLayout(); WindowHarness.Pump(); window.UpdateLayout(); }

    /// <summary>A sky over a sea: two halves, so a strip says which part of the picture it is.</summary>
    private void Picture(string name, int w, int h, Color top, Color bottom)
    {
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var c = y < h / 2 ? top : bottom;
                int i = (y * w + x) * 4;
                px[i] = c.B; px[i + 1] = c.G; px[i + 2] = c.R; px[i + 3] = 255;
            }
        Directory.CreateDirectory(Path.Combine(_dir, "Wallpapers"));
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4)));
        using var f = File.Create(Path.Combine(_dir, "Wallpapers", name));
        png.Save(f);
    }

    private static RenderTargetBitmap Shot(Window window, string name)
    {
        var root = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
        var bmp = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(root);
        string? dir = Environment.GetEnvironmentVariable("SMSMODFORGE_SHOT_DIR");
        if (string.IsNullOrWhiteSpace(dir)) return bmp;
        Directory.CreateDirectory(dir);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bmp));
        using var f = File.Create(Path.Combine(dir, name + ".png"));
        png.Save(f);
        return bmp;
    }

    /// <summary>The colour drawn at a point of the preview (0 to 1 across and down).</summary>
    private static Color Drawn(Window window, FrameworkElement on, double x, double y)
    {
        var shot = Shot(window, "wallpaper-last");
        var p = on.TransformToAncestor((Visual)VisualTreeHelper.GetChild(window, 0)).Transform(new Point(on.ActualWidth * x, on.ActualHeight * y));
        var px = new byte[4];
        shot.CopyPixels(new Int32Rect((int)p.X, (int)p.Y, 1, 1), px, 4, 0);
        return Color.FromRgb(px[2], px[1], px[0]);
    }

    private static bool Near(Color a, Color b, int by) => Math.Abs(a.R - b.R) <= by && Math.Abs(a.G - b.G) <= by && Math.Abs(a.B - b.B) <= by;

    [Theory]
    [InlineData("Light")]
    [InlineData("Neon")]
    public void ThePreviewIsTheDesktop_AndEachRowShowsItsPicture(string theme)
    {
        if (!VanillaUiLibrary.IsAvailable) return;
        Color sky = Color.FromRgb(240, 150, 90), sea = Color.FromRgb(30, 70, 120);
        Picture("sunset.png", 1920, 1080, sky, sea);
        Picture("square.png", 600, 600, Color.FromRgb(60, 160, 90), Color.FromRgb(20, 60, 40));
        var pack = PackRepository.CreateEmpty("wall.pack");
        pack.Wallpapers.Add(new WallpaperDef { Key = "sunset", DisplayName = "Sunset", SpritePath = "Wallpapers/sunset.png" });
        pack.Wallpapers.Add(new WallpaperDef { Key = "square", DisplayName = "Square", SpritePath = "Wallpapers/square.png" });
        pack.Wallpapers.Add(new WallpaperDef { Key = "none", DisplayName = "Without a picture" });
        PackRepository.Save(pack, _dir);
        WindowHarness.Run(window =>
        {
            var before = ThemeManager.Current;
            try
            {
                ThemeManager.Apply(ThemeManager.All.First(t => t.Name == theme));
                var vm = (MainViewModel)window.DataContext;
                vm.OpenPackFromPath(_dir);
                vm.SelectedTabIndex = MainTab.Wallpapers;
                vm.SelectedWallpaper = vm.Wallpapers.Single(w => w.Key == "sunset");
                Settle(window);
                var preview = (WallpaperPreview)window.FindName("WallpaperOnDesktop");
                var tree = (TreeView)window.FindName("WallpaperTreeView");
                TreeViewItem Row(string name) => Under<TreeViewItem>(tree).Single(r => r.DataContext is UnitLeafNode { Item: WallpaperViewModel w } && w.DisplayName == name);
                Assert.True(WindowHarness.Until(() => PlaceArt.GetPicture(Row("Sunset")) != null && PlaceArt.GetPicture(Row("Square")) != null, TimeSpan.FromSeconds(10)));
                Settle(window);

                // The rows: each its own picture, a strip as long as a place's; none for one without a picture.
                Assert.Null(PlaceArt.GetPicture(Row("Without a picture")));
                Assert.Equal(PlaceArt.PlaceShare, PlaceArt.GetShare(Row("Sunset")));
                var strip = Under<System.Windows.Shapes.Rectangle>(Row("Sunset")).Single(r => r.Name == "art");
                Assert.InRange(strip.ActualWidth / strip.ActualHeight, 7, 8);
                Assert.Same(PlaceArt.GetPicture(Row("Sunset")), strip.Fill);

                // The preview: the bar's grey, the picture under it, the icons over it.
                Assert.True(preview.IsVisible);
                Assert.True(Near(Drawn(window, preview, 0.03, 0.02), Color.FromRgb(0xD6, 0xD6, 0xD6), 10), "the browser bar");
                Assert.True(Near(Drawn(window, preview, 0.5, 0.3), sky, 12), "the sky");
                Assert.True(Near(Drawn(window, preview, 0.5, 0.8), sea, 12), "the sea");
                Shot(window, "wallpaper-" + theme);
                Assert.Equal("1920 × 1080", ((TextBlock)window.FindName("WallpaperSizeNote")).Text);

                // Each part off by its box: the bar's place is the sky's.
                ((CheckBox)window.FindName("WallpaperBar")).IsChecked = false;
                Settle(window);
                Assert.True(Near(Drawn(window, preview, 0.03, 0.02), sky, 12), "the sky where the bar was");
                ((CheckBox)window.FindName("WallpaperAds")).IsChecked = true;
                Settle(window);
                Shot(window, "wallpaper-ads-" + theme);

                // Another shape is stretched, and says so; no picture, and there is no desktop.
                vm.SelectedWallpaper = vm.Wallpapers.Single(w => w.Key == "square");
                ((CheckBox)window.FindName("WallpaperAds")).IsChecked = false;
                Settle(window);
                Assert.True(Near(Drawn(window, preview, 0.99, 0.25), Color.FromRgb(60, 160, 90), 12), "the square picture at the screen's edge");
                Assert.StartsWith("600 × 600, stretched", ((TextBlock)window.FindName("WallpaperSizeNote")).Text);
                vm.SelectedWallpaper = vm.Wallpapers.Single(w => w.Key == "none");
                Settle(window);
                Assert.Equal("", preview.SizeNote);

                // Given a picture, its row shows it.
                vm.SelectedWallpaper!.SpritePath = "Wallpapers/square.png";
                Assert.True(WindowHarness.Until(() => PlaceArt.GetPicture(Row("Without a picture")) != null, TimeSpan.FromSeconds(10)));
            }
            finally { ThemeManager.Apply(before); }
        });
    }
}
