using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.ViewModel;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// The marker is an outline of the selection (2.0.0; Arco, 2026-12-09: "an outline of the current selection instead of
/// a loose circle"): inside its bounds whatever the row's size - a neighbour's words and a list's edges are never
/// crossed or cut - closed, and round at its corners as the row is. Control: with no radius the corner is square, so
/// the corner point is on the line.
/// </summary>
public sealed class MarkerRingShapeTests
{
    [Theory]
    [InlineData(300, 32, 3)]
    [InlineData(64, 18, 3)]
    [InlineData(14, 12, 3)]
    [InlineData(300, 22, 0)]
    public void TheOutlineStaysInside_AndCloses(double width, double height, double radius)
    {
        const double thick = 2;
        var pts = SMSModForge.View.MarkerRing.Outline(new Size(width, height), thick, radius, 0);
        foreach (var p in pts)
        {
            Assert.InRange(p.X, thick / 2 - 0.01, width - thick / 2 + 0.01);
            Assert.InRange(p.Y, thick / 2 - 0.01, height - thick / 2 + 0.01);
        }
        Assert.Equal(pts[0], pts[^1]);
        // It runs the whole edge: as far right and down as the line goes.
        Assert.Equal(width - thick / 2, pts.Max(p => p.X), 2);
        Assert.Equal(height - thick / 2, pts.Max(p => p.Y), 2);
    }

    [Fact]
    public void ARoundedRowsOutlineIsRoundAtTheCorners_ASquareOnesSquare()
    {
        const double thick = 2;
        var size = new Size(200, 30);
        var corner = new Point(thick / 2, thick / 2);
        double Nearest(Point[] pts) => pts.Min(p => (p - corner).Length);

        Assert.True(Nearest(SMSModForge.View.MarkerRing.Outline(size, thick, 6, 0)) > 1,
                    "a 6 px corner's outline goes through the corner point");
        Assert.True(Nearest(SMSModForge.View.MarkerRing.Outline(size, thick, 0, 0)) < 0.01,
                    "a square row's outline misses its own corner (the control)");
    }
}

/// <summary>
/// The chosen row is circled in the marker (2.0.0) - measured in what is drawn, in both looks.
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class MarkerRingTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-ring-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    /// <summary>
    /// A bust picked and then the look changed, Classic to EX and back: the finish review's capture of EX showed the
    /// character tree with nothing circled and nothing lit, Sarah's swim outfit picked all the while. A new look's
    /// templates build the tree's rows again, and the new rows are not selected; nothing lit the picked one again,
    /// since the pick itself had not changed. Measured in the drawn window: marker-coloured pixels round the picked
    /// row and round its character's (outlined with it since 2.0.0), and none round her other outfit's row just
    /// under it (the control).
    /// </summary>
    [Fact]
    public void ThePickedBustStaysCircled_WhenTheLookChanges()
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
                ThemeManager.Apply(ThemeManager.All.First(t => t.Name == "Light"));
                ((TabControl)window.FindName("MainTabs")).SelectedIndex = MainTab.Characters;
                WindowHarness.Pump();
                vm.SelectedCharacter = vm.Characters.First(c => c.Key == "sarah");
                WindowHarness.Pump(); window.UpdateLayout(); WindowHarness.Pump();
                Assert.Equal("swim", vm.SelectedOutfit?.Key);

                foreach (string theme in new[] { "Light", "Neon", "Light" })
                {
                    ThemeManager.Apply(ThemeManager.All.First(t => t.Name == theme));
                    WindowHarness.Pump(); window.UpdateLayout(); WindowHarness.Pump();
                    var (swim, sarah, party) = (MarkerAround(window, r => r is OutfitViewModel { Key: "swim" }),
                                                MarkerAround(window, r => r is CharacterViewModel { Key: "sarah" }),
                                                MarkerAround(window, r => r is OutfitViewModel { Key: "party" }));
                    Assert.True(swim >= 8, $"{theme}: {swim} marker pixels round the picked outfit's row");
                    Assert.True(sarah >= 8, $"{theme}: {sarah} marker pixels round her character's row");
                    Assert.True(party == 0, $"{theme}: {party} marker pixels round her other outfit's row");
                }
            }
            finally { ThemeManager.Apply(before); }
        });
    }

    /// <summary>
    /// A character and the outfit they are showing in are "virtually the same thing" (Arco, 2.0.0): choosing the
    /// character's row outlines the outfit they enter in too, and shows it, even when another of theirs was showing;
    /// choosing another outfit outlines it and the character, and not the first. Clicked as a person does (the rows
    /// selected), in both looks, and measured in the drawn window.
    /// </summary>
    [Fact]
    public void ACharacterAndTheOutfitTheyAreShowingAreOutlinedTogether()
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
                    var sarah = vm.Characters.First(c => c.Key == "sarah");
                    sarah.IsExpanded = true;
                    WindowHarness.Pump(); window.UpdateLayout(); WindowHarness.Pump();
                    TreeViewItem Row(Func<object, bool> isRow) => Descend((TreeView)window.FindName("CharacterTree")).OfType<TreeViewItem>().First(i => isRow(i.DataContext));
                    void Click(Func<object, bool> isRow) { Row(isRow).IsSelected = true; WindowHarness.Pump(); window.UpdateLayout(); WindowHarness.Pump(); }
                    bool IsSarah(object r) => r is CharacterViewModel { Key: "sarah" };
                    bool IsSwim(object r) => r is OutfitViewModel { Key: "swim" };
                    bool IsParty(object r) => r is OutfitViewModel { Key: "party" };

                    // Her other outfit first, then her own row: the row stands for the bust she enters in.
                    Click(IsParty);
                    Click(IsSarah);
                    Assert.Equal("swim", vm.SelectedOutfit?.Key);
                    int onSarah = MarkerAround(window, IsSarah), onSwim = MarkerAround(window, IsSwim), onParty = MarkerAround(window, IsParty);
                    Assert.True(onSarah >= 8, $"{theme}: {onSarah} marker pixels round the chosen character's row");
                    Assert.True(onSwim >= 8, $"{theme}: {onSwim} marker pixels round the outfit she enters in");
                    Assert.True(onParty == 0, $"{theme}: {onParty} marker pixels round her other outfit");

                    Click(IsParty);
                    Assert.Equal("party", vm.SelectedOutfit?.Key);
                    onSarah = MarkerAround(window, IsSarah); onSwim = MarkerAround(window, IsSwim); onParty = MarkerAround(window, IsParty);
                    Assert.True(onParty >= 8, $"{theme}: {onParty} marker pixels round the chosen outfit");
                    Assert.True(onSarah >= 8, $"{theme}: {onSarah} marker pixels round its character's row");
                    Assert.True(onSwim == 0, $"{theme}: {onSwim} marker pixels round the outfit no longer showing");
                }
            }
            finally { ThemeManager.Apply(before); }
        });
    }

    /// <summary>
    /// Pixels drawn in the marker down the two sides of the row asked for (its own line, not its children's): the
    /// row's outline element's left and right edges, three pixels in and one out, over the middle third of its height
    /// - clear of the next rows, whose outline glows 9 pixels round it in EX over the 2 between them, and of the row's
    /// number in edge print, which on some themes is near the marker's colour. Those at least a third of the way from
    /// the list's ground to the marker and on that line (within 40) rather than the words' colour. A selection in a
    /// list without the keyboard is outlined thinner and at six tenths, so none is the marker's own colour.
    /// </summary>
    private static int MarkerAround(Window window, Func<object, bool> isRow)
    {
        var tree = (TreeView)window.FindName("CharacterTree");
        var row = Descend(tree).OfType<TreeViewItem>().First(i => isRow(i.DataContext));
        var ring = (FrameworkElement)row.Template.FindName("ring", row);
        var root = (FrameworkElement)window.Content;
        var box = ring.TransformToAncestor(root).TransformBounds(new Rect(ring.RenderSize));
        double top = box.Top + box.Height / 3, high = box.Height / 3;
        var sides = new[] { new Rect(box.Left - 1, top, 4, high), new Rect(box.Right - 3, top, 4, high) };
        var marker = ((SolidColorBrush)window.FindResource(ThemeManager.KeyMarker)).Color;

        var bmp = (BitmapSource)ThemeSnapshotTests.Render(root, window.Background);
        int w = bmp.PixelWidth, h = bmp.PixelHeight;
        var px = new byte[w * h * 4];
        bmp.CopyPixels(px, w * 4, 0);
        // The ground: the list's own colour, at the right of the list beside the tree's top row - nothing drawn there.
        var treeBox = tree.TransformToAncestor(root).TransformBounds(new Rect(tree.RenderSize));
        int g = ((int)(treeBox.Top + 6) * w + (int)(treeBox.Right - 24)) * 4;
        double gr = px[g + 2], gg = px[g + 1], gb = px[g];
        double mr = marker.R - gr, mg = marker.G - gg, mb = marker.B - gb, len2 = mr * mr + mg * mg + mb * mb;
        int found = 0;
        foreach (var area in sides)
            for (int y = Math.Max(0, (int)area.Top); y < Math.Min(h, (int)Math.Ceiling(area.Bottom)); y++)
                for (int x = Math.Max(0, (int)Math.Floor(area.Left)); x < Math.Min(w, (int)Math.Ceiling(area.Right)); x++)
                {
                    int i = (y * w + x) * 4;
                    double r = px[i + 2] - gr, gn = px[i + 1] - gg, b = px[i] - gb;
                    double t = (r * mr + gn * mg + b * mb) / len2;
                    double off = Math.Sqrt(Math.Pow(r - t * mr, 2) + Math.Pow(gn - t * mg, 2) + Math.Pow(b - t * mb, 2));
                    if (t >= 0.33 && off <= 40) found++;
                }
        return found;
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
