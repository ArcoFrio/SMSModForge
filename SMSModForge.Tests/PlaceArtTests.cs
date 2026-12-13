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
using SMSModForge.ViewModel;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// Each place's whole picture, squashed and faint, behind its row in the Places list (2.0.0, Arco: "the full squashed
/// art of the place ... as a very transparent background for each button"). Measured on the rows as drawn: a red
/// place's row comes out red and a blue one's blue, a place without art stays neutral (the control), and a place
/// whose art changes is drawn again after the step.
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class PlaceArtTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-placeart-" + Guid.NewGuid().ToString("N"));

    public PlaceArtTests() => Directory.CreateDirectory(_dir);

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private void Art(string name, Color colour)
    {
        const int w = 2048, h = 1136;
        var pixels = new byte[w * h * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = colour.B; pixels[i + 1] = colour.G; pixels[i + 2] = colour.R; pixels[i + 3] = 255;
        }
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4)));
        Directory.CreateDirectory(Path.Combine(_dir, "Art"));
        using var file = File.Create(Path.Combine(_dir, "Art", name));
        encoder.Save(file);
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var inner in Descendants<T>(child)) yield return inner;
        }
    }

    /// <summary>The mean colour of the place's strip as drawn (red, green, blue).</summary>
    private static (double R, double G, double B) Strip(MainWindow window, string key)
    {
        window.UpdateLayout();
        var tree = (TreeView)window.FindName("PlaceTreeView");
        var row = Descendants<TreeViewItem>(tree).Single(i => i.DataContext is UnitLeafNode { Item: PlaceViewModel p } && p.Key == key);
        var strip = (FrameworkElement)row.Template.FindName("Bd", row);
        int w = (int)Math.Ceiling(strip.ActualWidth), h = (int)Math.Ceiling(strip.ActualHeight);
        Assert.True(w > 40 && h > 10, $"the strip of '{key}' is {w}x{h}");
        var shot = new DrawingVisual();
        using (var dc = shot.RenderOpen())
            dc.DrawRectangle(new VisualBrush(strip), null, new Rect(0, 0, w, h));
        var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(shot);
        var pixels = new byte[w * h * 4];
        bitmap.CopyPixels(pixels, w * 4, 0);
        double r = 0, g = 0, b = 0;
        int n = 0;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i + 3] < 250) continue;
            b += pixels[i]; g += pixels[i + 1]; r += pixels[i + 2]; n++;
        }
        Assert.True(n > w * h / 2, $"the strip of '{key}' is mostly see-through");
        return (r / n, g / n, b / n);
    }

    /// <summary>How much bluer than red the place's row's own background is: none in the light themes, a little in the
    /// dark ones whose panels are tinted (Neon's #16151C).</summary>
    private static double ThemesTint(MainWindow window, string key)
    {
        var tree = (TreeView)window.FindName("PlaceTreeView");
        var row = Descendants<TreeViewItem>(tree).Single(i => i.DataContext is UnitLeafNode { Item: PlaceViewModel p } && p.Key == key);
        return ((Border)row.Template.FindName("Bd", row)).Background is SolidColorBrush b ? b.Color.B - b.Color.R : 0;
    }

    [Fact]
    public void EachPlacesRowShowsItsPicture_AndShowsTheNewOneAfterAnEdit()
    {
        Art("red.png", Color.FromRgb(220, 30, 30));
        Art("blue.png", Color.FromRgb(30, 30, 220));
        var pack = PackRepository.CreateEmpty("placeart.pack");
        pack.Places.Add(new PlaceDef { Key = "redroom", DisplayName = "Red room", InternalName = "RedRoom", BaseSprite = "Art/red.png" });
        pack.Places.Add(new PlaceDef { Key = "blueroom", DisplayName = "Blue room", InternalName = "BlueRoom", BaseSprite = "Art/blue.png" });
        pack.Places.Add(new PlaceDef { Key = "bare", DisplayName = "Bare", InternalName = "Bare" });
        // A row with no art that is not selected, as the red and blue ones are not: what they are drawn over.
        pack.Places.Add(new PlaceDef { Key = "plain", DisplayName = "Plain", InternalName = "Plain" });
        PackRepository.Save(pack, _dir);

        WindowHarness.Run(window =>
        {
            var vm = (MainViewModel)window.DataContext;
            vm.OpenPackFromPath(_dir);
            vm.SelectedTabIndex = MainTab.Places;
            vm.SelectedPlace = vm.Places.Single(p => p.Key == "bare");
            WindowHarness.Pump();
            WindowHarness.Idle();

            var red = Strip(window, "redroom");
            var blue = Strip(window, "blueroom");
            var bare = Strip(window, "bare");
            var plain = Strip(window, "plain");
            Assert.True(red.R - red.B > 12, $"the red place's row is not red: {red}");
            Assert.True(blue.B - blue.R > 12, $"the blue place's row is not blue: {blue}");
            // The control: a place with no art has nothing behind its row, selected or not - no tint but the theme's
            // own (Neon's rows are bluer than red by themselves, 2.0.0).
            foreach (var (key, row) in new[] { ("bare", bare), ("plain", plain) })
            {
                double tint = ThemesTint(window, key);
                Assert.True(Math.Abs(row.B - row.R - tint) < 4, $"the {key} place's row is tinted: {row}, the theme's own row {tint:0.#} bluer than red");
            }
            // Faint: how far the red row has gone from a row without art, not selected either, towards the picture
            // (220, 30, 30) - on the channel with most room between them: green on a light theme, red on a dark one,
            // whose green is already near the picture's.
            var (onRow, under, picture) = new[] { (red.R, plain.R, 220.0), (red.G, plain.G, 30.0), (red.B, plain.B, 30.0) }
                .OrderByDescending(c => Math.Abs(c.Item3 - c.Item2)).First();
            double share = (onRow - under) / (picture - under);
            Assert.True(share > 0.05 && share < 0.35, $"the red place's picture shows {share:P0} of itself, not faintly: {red} over {plain}");

            // The red room repainted blue: its row follows once the step is taken.
            vm.Places.Single(p => p.Key == "redroom").BaseSprite = "Art/blue.png";
            vm.Undo.Checkpoint();
            WindowHarness.Idle();
            var repainted = Strip(window, "redroom");
            Assert.True(repainted.B - repainted.R > 12, $"the repainted place's row still shows the old picture: {repainted}");
        });
    }
}
