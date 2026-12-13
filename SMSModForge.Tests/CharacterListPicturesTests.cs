using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.View;
using SMSModForge.View.Controls;
using SMSModForge.ViewModel;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// The pictures at the head of the Characters list's rows (2.0.0, Arco's visual round): twice the look's own row at
/// first, a slider over the list to change it ("We can go with default of 2x for both, but now I feel like we could
/// have a slider up top to change that as well"), and their sides faded where a wide bust is cut ("some horizontal
/// fade, for characters like bigfoot that have a wider frame"). Measured in the drawn window, in both looks.
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class CharacterListPicturesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-listpictures-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    /// <summary>
    /// The slider moved as a person moves it - the keyboard on it, the arrow keys - and the pictures and their rows
    /// grow with it: two presses from twice the row to two and a half times is a quarter again, as drawn. The editor
    /// keeps it for next time. Two presses back and they are as they were (the control: what the first presses
    /// measured is against the pictures before them).
    /// </summary>
    [Fact]
    public void TheSliderOverTheListSizesItsPictures()
    {
        string packDir = Path.Combine(_dir, "pack");
        PackRepository.Save(ThemeSnapshotTests.Fixture(), packDir);
        WindowHarness.Run(window =>
        {
            var vm = (MainViewModel)window.DataContext;
            var before = ThemeManager.Current;
            double kept = ListPictures.Scale;
            window.Width = 1600; window.Height = 1000;
            vm.OpenPackFromPath(packDir);
            WindowHarness.Pump();
            try
            {
                foreach (string theme in new[] { "Light", "Neon" })
                {
                    ThemeManager.Apply(ThemeManager.All.First(t => t.Name == theme));
                    ((TabControl)window.FindName("MainTabs")).SelectedIndex = MainTab.Characters;
                    WindowHarness.Pump(); window.UpdateLayout(); WindowHarness.Pump();
                    var slider = (Slider)window.FindName("CharacterPictureSize");
                    Assert.True(slider.IsVisible, $"{theme}: the slider is not shown over the list");
                    Assert.Equal(2.0, slider.Value);

                    var (picture, row) = Measure(window);
                    slider.Focus();
                    WindowHarness.Pump();
                    RealKeys.Press(slider, Key.Right);
                    RealKeys.Press(slider, Key.Right);
                    WindowHarness.Pump(); window.UpdateLayout(); WindowHarness.Pump();
                    var (bigger, biggerRow) = Measure(window);
                    Assert.Equal(2.5, slider.Value);
                    Assert.Equal(2.5, EditorPrefs.ListPictureScale);
                    Assert.InRange(bigger / picture, 1.22, 1.28);
                    Assert.True(biggerRow - row >= bigger - picture - 1,
                        $"{theme}: the picture grew by {bigger - picture:0.#} and its row by {biggerRow - row:0.#}");

                    RealKeys.Press(slider, Key.Left);
                    RealKeys.Press(slider, Key.Left);
                    WindowHarness.Pump(); window.UpdateLayout(); WindowHarness.Pump();
                    var (back, backRow) = Measure(window);
                    Assert.Equal(2.0, EditorPrefs.ListPictureScale);
                    Assert.InRange(back, picture - 0.5, picture + 0.5);
                    Assert.InRange(backRow, row - 0.5, row + 0.5);
                }
            }
            finally
            {
                ListPictures.Scale = kept;
                ThemeManager.Apply(before);
            }
        });
    }

    /// <summary>
    /// Bigfoot, wider than his picture's box: his own picture reaches both its sides, his arms down a third of them (else
    /// this proves nothing), and those sides are faded to the row under them while the middle is the art at full strength.
    /// </summary>
    [Fact]
    public void AWideBustFadesOutAtItsPicturesSides()
    {
        string packDir = Path.Combine(_dir, "pack");
        PackRepository.Save(ThemeSnapshotTests.Fixture(), packDir);
        WindowHarness.Run(window =>
        {
            var vm = (MainViewModel)window.DataContext;
            var before = ThemeManager.Current;
            window.Width = 1600; window.Height = 1000;
            vm.OpenPackFromPath(packDir);
            WindowHarness.Pump();
            try
            {
                foreach (string theme in new[] { "Light", "Neon" })
                {
                    ThemeManager.Apply(ThemeManager.All.First(t => t.Name == theme));
                    ((TabControl)window.FindName("MainTabs")).SelectedIndex = MainTab.Characters;
                    WindowHarness.Pump();
                    var tree = (TreeView)window.FindName("CharacterTree");
                    foreach (var group in Descend(tree).OfType<GroupItem>())
                        if (Equals((group.DataContext as CollectionViewGroup)?.Name, BustSource.Vanilla)) group.Tag = true;
                    WindowHarness.Pump(); window.UpdateLayout();
                    var bigfoot = Descend(tree).OfType<TreeViewItem>()
                        .First(i => i.DataContext is CharacterViewModel { Display: "BigFoot" });
                    bigfoot.BringIntoView();
                    WindowHarness.Pump(); window.UpdateLayout(); WindowHarness.Idle();
                    var thumb = Descend(bigfoot).OfType<BustThumb>().First(t => t.Outfit == null);
                    var art = Assert.IsType<ImageBrush>(thumb.Background);

                    // His picture alone, its alpha down a column one pixel in from each side and down the middle.
                    int w = (int)Math.Round(thumb.ActualWidth), h = (int)Math.Round(thumb.ActualHeight);
                    var alone = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                    var dv = new DrawingVisual();
                    using (var dc = dv.RenderOpen()) dc.DrawRectangle(art, null, new Rect(0, 0, w, h));
                    alone.Render(dv);
                    var a = Pixels(alone);
                    double Alpha(int x) => Enumerable.Range(0, h).Average(y => a[(y * w + x) * 4 + 3] / 255.0);
                    double artEdge = Math.Min(Alpha(1), Alpha(w - 2)), artMiddle = Alpha(w / 2);
                    Assert.True(artEdge >= 0.25 * artMiddle, $"{theme}: Bigfoot's picture does not reach its sides ({artEdge:0.00} against {artMiddle:0.00})");

                    // The list as drawn: how far each column is from the row's own colour beside the picture.
                    var root = (FrameworkElement)window.Content;
                    var box = thumb.TransformToAncestor(root).TransformBounds(new Rect(thumb.RenderSize));
                    var shot = ThemeSnapshotTests.Render(root, window.Background);
                    int sw = shot.PixelWidth;
                    var s = Pixels(shot);
                    int top = (int)Math.Ceiling(box.Top), left = (int)Math.Ceiling(box.Left), right = (int)Math.Floor(box.Right) - 1;
                    int g = ((top + h / 2) * sw + (int)box.Right + 4) * 4;
                    double Off(int x) => Enumerable.Range(top, h - 1).Average(y =>
                    {
                        int i = (y * sw + x) * 4;
                        return Math.Abs(s[i] - s[g]) + Math.Abs(s[i + 1] - s[g + 1]) + Math.Abs(s[i + 2] - s[g + 2]);
                    });
                    double drawnEdge = Math.Max(Off(left + 1), Off(right - 1)), drawnMiddle = Off((left + right) / 2);
                    Assert.True(drawnMiddle > 30, $"{theme}: the middle of Bigfoot's picture is not drawn ({drawnMiddle:0})");
                    Assert.True(drawnEdge / drawnMiddle < 0.5 * artEdge / artMiddle,
                        $"{theme}: Bigfoot's picture is not faded at its sides: {drawnEdge:0} against {drawnMiddle:0} in the middle; the art alone {artEdge:0.00} against {artMiddle:0.00}");
                }
            }
            finally { ThemeManager.Apply(before); }
        });
    }

    /// <summary>The picture at the head of Sarah's row and her row's strip, as laid out to be drawn.</summary>
    private static (double Picture, double Row) Measure(Window window)
    {
        var tree = (TreeView)window.FindName("CharacterTree");
        var row = Descend(tree).OfType<TreeViewItem>().First(i => i.DataContext is CharacterViewModel { Key: "sarah" });
        var strip = (FrameworkElement)row.Template.FindName("Bd", row);
        var thumb = Descend(strip).OfType<BustThumb>().First();
        Assert.True(thumb.IsVisible, "Sarah's row shows no picture");
        return (thumb.ActualHeight, strip.ActualHeight);
    }

    private static byte[] Pixels(BitmapSource bmp)
    {
        var px = new byte[bmp.PixelWidth * bmp.PixelHeight * 4];
        bmp.CopyPixels(px, bmp.PixelWidth * 4, 0);
        return px;
    }

    private static System.Collections.Generic.IEnumerable<DependencyObject> Descend(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var deeper in Descend(child)) yield return deeper;
        }
    }
}
