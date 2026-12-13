using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.View;
using SMSModForge.View.Controls;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// Arco's visual round 2, the Places tab: "could you make it so the BG display of the record is a bit bigger? I wanted
/// it at least 2.5x as big as it is, not saying I want you to increase the actual button size, just the art. Again, no
/// stretching here and we should keep the strip approach." It was a strip three of its row's heights long, the picture
/// fitted to it. Measured on the row as drawn: the size of the picture's squares there, against their size in the
/// picture itself.
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class PlaceRowArtTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-placerowart-" + Guid.NewGuid().ToString("N"));

    public PlaceRowArtTests(ITestOutputHelper o)
    {
        _out = o;
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var inner in Descendants<T>(child)) yield return inner;
        }
    }

    private static void Settle(Window window) { WindowHarness.Pump(); window.UpdateLayout(); WindowHarness.Pump(); }

    private static void InLook(string theme, Action body)
    {
        var was = ThemeManager.Current;
        try
        {
            ThemeManager.Apply(ThemeManager.All.First(t => t.Name == theme));
            body();
        }
        finally { ThemeManager.Apply(was); }
    }

    private static (byte[] Pixels, int W, int H) Shot(FrameworkElement e)
    {
        int w = (int)Math.Ceiling(e.ActualWidth), h = (int)Math.Ceiling(e.ActualHeight);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
            dc.DrawRectangle(new VisualBrush(e) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, w, h) },
                             null, new Rect(0, 0, w, h));
        var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var pixels = new byte[w * h * 4];
        bitmap.CopyPixels(pixels, w * 4, 0);
        return (pixels, w, h);
    }

    private static readonly Color Red = Color.FromRgb(220, 30, 30), Blue = Color.FromRgb(30, 30, 220);

    private void Png(string name, int w, int h, Func<int, int, Color> at)
    {
        var pixels = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var c = at(x, y);
                int i = (y * w + x) * 4;
                pixels[i] = c.B; pixels[i + 1] = c.G; pixels[i + 2] = c.R; pixels[i + 3] = c.A;
            }
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4)));
        Directory.CreateDirectory(Path.Combine(_dir, "Art"));
        using var file = File.Create(Path.Combine(_dir, "Art", name));
        encoder.Save(file);
    }

    /// <summary>The middle length of the runs of red and of blue along a line of pixels, its two cut ends left out.</summary>
    private static double Run(IReadOnlyList<(byte B, byte G, byte R)> line)
    {
        var redness = line.Select(p => p.R - (double)p.B).ToList();
        double mid = (redness.Max() + redness.Min()) / 2;
        var runs = new List<int>();
        int length = 1;
        for (int i = 1; i < redness.Count; i++)
        {
            if (redness[i] > mid == redness[i - 1] > mid) { length++; continue; }
            runs.Add(length);
            length = 1;
        }
        runs.Add(length);
        var whole = runs.Skip(1).Take(runs.Count - 2).OrderBy(r => r).ToList();
        Assert.True(whole.Count > 0, $"no whole run of a colour along the line ({string.Join(",", runs)})");
        return whole[whole.Count / 2];
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Neon")]
    public void APlacesPicture_IsDrawnTwoAndAHalfTimesAsBig_AtItsOwnShape_InARowNoTaller(string theme)
    {
        // Squares, red and blue, over the game's whole screen: drawn as wide as they are high, the picture is not stretched.
        Png("checker.png", 1920, 1080, (x, y) => ((x / 60) + (y / 60)) % 2 == 0 ? Red : Blue);
        var pack = PackRepository.CreateEmpty("round2.places");
        pack.Places.Add(new PlaceDef { Key = "checked", DisplayName = "Checked", InternalName = "Checked", BaseSprite = "Art/checker.png" });
        pack.Places.Add(new PlaceDef { Key = "bare", DisplayName = "Bare", InternalName = "Bare" });
        PackRepository.Save(pack, _dir);

        WindowHarness.Run(window => InLook(theme, () =>
        {
            window.Width = 1600; window.Height = 1000;
            var vm = (MainViewModel)window.DataContext;
            vm.OpenPackFromPath(_dir);
            vm.SelectedTabIndex = MainTab.Places;
            vm.SelectedPlace = vm.Places.Single(p => p.Key == "bare");
            WindowHarness.Pump();
            WindowHarness.Idle();
            var grid = Descendants<Grid>(window).Single(g => Dividers.GetKey(g) == "places" && g.IsVisible);
            grid.ColumnDefinitions[0].Width = new GridLength(460);
            Settle(window);

            var place = vm.Places.Single(p => p.Key == "checked");
            var row = Descendants<TreeViewItem>((TreeView)window.FindName("PlaceTreeView"))
                .Single(i => i.DataContext is UnitLeafNode { Item: PlaceViewModel { Key: "checked" } });
            var strip = (FrameworkElement)row.Template.FindName("Bd", row);
            var art = (FrameworkElement)row.Template.FindName("art", row);
            var picture = Assert.IsType<ImageBrush>(PlaceArt.PictureOf(place));
            var made = (BitmapSource)picture.ImageSource;

            // The squares in the picture as made, along its middle.
            var source = new byte[made.PixelWidth * made.PixelHeight * 4];
            new FormatConvertedBitmap(made, PixelFormats.Bgra32, null, 0).CopyPixels(source, made.PixelWidth * 4, 0);
            int middle = made.PixelHeight / 2;
            double madeRun = Run(Enumerable.Range(0, made.PixelWidth)
                .Select(x => { int i = (middle * made.PixelWidth + x) * 4; return (source[i], source[i + 1], source[i + 2]); }).ToList());

            // And on the row as drawn, in the part the fade has reached: across, along the strip's middle, and down.
            var shot = Shot(strip);
            var box = art.TransformToAncestor(strip).TransformBounds(new Rect(0, 0, art.ActualWidth, art.ActualHeight));
            int x0 = (int)Math.Ceiling(Math.Max(0, box.Left + box.Width / 2)) + 1, x1 = (int)Math.Floor(Math.Min(shot.W, box.Right)) - 1;
            int y0 = (int)Math.Ceiling(Math.Max(0, box.Top)) + 1, y1 = (int)Math.Floor(Math.Min(shot.H, box.Bottom)) - 1;
            (byte, byte, byte) At(int x, int y) { int i = (y * shot.W + x) * 4; return (shot.Pixels[i], shot.Pixels[i + 1], shot.Pixels[i + 2]); }
            double across = Run(Enumerable.Range(x0, x1 - x0).Select(x => At(x, (y0 + y1) / 2)).ToList());
            double down = Run(Enumerable.Range(y0, y1 - y0).Select(y => At((x0 + x1) / 2, y)).ToList());

            double drawnWidth = made.PixelWidth * across / madeRun;
            var heightOf = (PictureRow)row.Template.FindName("pictureRow", row);
            _out.WriteLine($"{theme}: squares {madeRun} px in the {made.PixelWidth}-px picture, {across} x {down} on the row; " +
                           $"picture drawn {drawnWidth:F0} wide on a row {art.ActualHeight:F0} high (strip {strip.ActualHeight:F0}, picture row {heightOf.RowHeight:F0})");
            // At its own shape: a square is a square.
            Assert.InRange(down, across - 1.5, across + 1.5);
            // Two and a half times the three of its row's heights it was.
            Assert.True(drawnWidth >= 7.5 * art.ActualHeight * 0.95,
                $"the picture is drawn {drawnWidth:F0} wide, {drawnWidth / art.ActualHeight:F2} of its row's {art.ActualHeight:F0}: not 2.5 times the 3 it was");
            // The row no taller than a picture row: only the art grew.
            Assert.True(strip.ActualHeight <= heightOf.RowHeight + 12, $"the row grew to {strip.ActualHeight:F0}");

            // Nor wider: in a list narrower than the strip, the strip goes under the list's edge and the list does
            // not scroll sideways to show the rest of it.
            grid.ColumnDefinitions[0].Width = new GridLength(280);
            Settle(window);
            var scroller = Descendants<ScrollViewer>((TreeView)window.FindName("PlaceTreeView")).First();
            _out.WriteLine($"{theme}: in a 280 list, the rows are {scroller.ExtentWidth:F0} wide in a view {scroller.ViewportWidth:F0} wide, strip {art.ActualWidth:F0}");
            Assert.True(art.ActualWidth > scroller.ViewportWidth, "the strip is no longer than the list is wide: nothing to hold");
            Assert.True(scroller.ExtentWidth <= scroller.ViewportWidth + 0.5,
                $"the list scrolls sideways: rows {scroller.ExtentWidth:F0} wide in {scroller.ViewportWidth:F0}");
        }));
    }
}
