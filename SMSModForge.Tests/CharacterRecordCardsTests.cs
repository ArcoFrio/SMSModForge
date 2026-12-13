using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.View;
using SMSModForge.ViewModel;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// The Characters tab's record is two boxes (2.0.0, Arco's visual round): "one box titled with the CHARACTER's name
/// (who they are), one titled with the OUTFIT's name (that outfit's fields) ... extra flair on the character box
/// (maybe an extra outline) so it reads at once as not an outfit"), the outline then "a bit thicker and ... the color
/// chosen for the character ... sync live with that field". Measured in the drawn window, in both looks.
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class CharacterRecordCardsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-cards-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    /// <summary>
    /// Sarah in her swimsuit: her name, pronouns and voice's expressions in the first box, titled "Sarah"; the outfit's
    /// name in the second, titled "swim". The first is matted - a line of her name's pink drawn just outside its side
    /// - and the second is not (the control: the same measure, the same panel). A new colour typed into her Name
    /// colour box mats it in that colour at once, the pink gone. A voice has no outfit, and no second box; with no
    /// colour of his own his box is matted in the theme's accent.
    /// </summary>
    [Fact]
    public void TheCharacterAndTheOutfitEachHaveABoxOfTheirOwn()
    {
        var pack = ThemeSnapshotTests.Fixture();
        pack.Characters.Add(new CharacterDef { Key = "narrator", Name = "narrator", DisplayName = "Narrator", BustSource = BustSource.None, Pronouns = Pronouns.Neutral });
        string packDir = Path.Combine(_dir, "pack");
        PackRepository.Save(pack, packDir);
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
                    vm.SelectedCharacter = vm.Characters.First(c => c.Key == "sarah");
                    WindowHarness.Pump(); window.UpdateLayout(); WindowHarness.Pump();
                    Assert.Equal("swim", vm.SelectedOutfit?.Key);
                    var character = (FrameworkElement)window.FindName("CharacterCard");
                    var outfit = (FrameworkElement)window.FindName("OutfitCard");
                    Assert.True(character.IsVisible && outfit.IsVisible, $"{theme}: the boxes are not both shown");

                    // What is in which.
                    Assert.True(Within(window.FindName("CharacterNameBox"), character), $"{theme}: the character's name is not in her box");
                    Assert.True(Within(window.FindName("PronounsPicker"), character), $"{theme}: her pronouns are not in her box");
                    Assert.True(Within(window.FindName("SpeechExpressionsBox"), character), $"{theme}: her expressions are not in her box");
                    var outfitName = Descend(window).OfType<TextBox>().First(t => TutorialAnchor.GetId(t) == "field:outfitName");
                    Assert.True(Within(outfitName, outfit), $"{theme}: the outfit's name is not in its box");
                    Assert.False(Within(outfitName, character), $"{theme}: the outfit's name is in the character's box");

                    // Titled with their names, as drawn.
                    Assert.Equal("sarah", Title(character));
                    Assert.Equal("swim", Title(outfit));

                    // The character's box matted in her name's colour, the outfit's not.
                    var pink = Color.FromRgb(0xE8, 0xA0, 0xC0);
                    int matted = Beside(window, character, pink), plain = Beside(window, outfit, pink);
                    Assert.True(matted >= 40, $"{theme}: {matted} pixels of her colour beside the character's box");
                    Assert.True(plain == 0, $"{theme}: {plain} pixels of her colour beside the outfit's box");

                    // A new colour typed: the mat follows at once.
                    var colourBox = Descend(window).OfType<TextBox>().First(t => TutorialAnchor.GetId(t) == "field:nameColour");
                    colourBox.Focus();
                    colourBox.SelectAll();
                    WindowHarness.Pump();
                    foreach (char c in "#30C030")
                    {
                        TextCompositionManager.StartComposition(new TextComposition(InputManager.Current, colourBox, c.ToString()));
                        WindowHarness.Pump();
                    }
                    window.UpdateLayout(); WindowHarness.Pump();
                    Assert.Equal("#30C030", vm.SelectedCharacter!.NameColor);
                    var green = Color.FromRgb(0x30, 0xC0, 0x30);
                    int greened = Beside(window, character, green), stillPink = Beside(window, character, pink);
                    Assert.True(greened >= 40, $"{theme}: {greened} pixels of the new colour beside her box");
                    Assert.True(stillPink == 0, $"{theme}: {stillPink} pixels of the old colour still beside her box");
                    vm.SelectedCharacter.NameColor = "#E8A0C0";
                    WindowHarness.Pump();
                }

                vm.SelectedCharacter = vm.Characters.First(c => c.Key == "narrator");
                WindowHarness.Pump(); window.UpdateLayout(); WindowHarness.Pump();
                Assert.True(((FrameworkElement)window.FindName("CharacterCard")).IsVisible, "a voice's own box is not shown");
                Assert.False(((FrameworkElement)window.FindName("OutfitCard")).IsVisible, "a voice, who has no outfit, has an outfit's box");
                var accent = ((SolidColorBrush)window.FindResource(ThemeManager.KeyAccent)).Color;
                int accented = Beside(window, (FrameworkElement)window.FindName("CharacterCard"), accent);
                Assert.True(accented >= 40, $"{accented} accent pixels beside the box of a character with no colour");
            }
            finally { ThemeManager.Apply(before); }
        });
    }

    private static bool Within(object? element, FrameworkElement box)
    {
        for (var d = element as DependencyObject; d != null; d = VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d))
            if (ReferenceEquals(d, box)) return true;
        return false;
    }

    /// <summary>The first large title drawn in the box, its letters only, in lower case (EX sets it in spaced capitals).</summary>
    private static string Title(FrameworkElement box)
    {
        var title = Descend(box).OfType<TextBlock>()
            .First(t => t.IsVisible && t.ActualWidth > 0 && t.FontSize >= 18 && t.FontWeight == FontWeights.Bold);
        return new string(title.Text.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
    }

    /// <summary>
    /// Pixels of <paramref name="colour"/> in a band six pixels wide just outside the box's left side, down the middle
    /// third of what the record's scrolled area shows of it (EX's status bar glows in the accent under it): at least a
    /// third of the way from the panel's own colour (read inside the box, at its top left, where nothing is drawn) to
    /// the colour, and on that line (within 40) rather than another.
    /// </summary>
    private static int Beside(Window window, FrameworkElement box, Color colour)
    {
        var root = (FrameworkElement)window.Content;
        var at = box.TransformToAncestor(root).TransformBounds(new Rect(box.RenderSize));
        DependencyObject up = box;
        while (up is not ScrollViewer) up = VisualTreeHelper.GetParent(up);
        var pane = (ScrollViewer)up;
        var shown = pane.TransformToAncestor(root).TransformBounds(new Rect(pane.RenderSize));
        shown.Intersect(at);
        Assert.True(shown.Height > 60, $"too little of the box is in sight ({shown.Height:0} pixels)");
        var bmp = ThemeSnapshotTests.Render(root, window.Background);
        int w = bmp.PixelWidth, h = bmp.PixelHeight;
        var px = new byte[w * h * 4];
        bmp.CopyPixels(px, w * 4, 0);
        int g = (((int)at.Top + 4) * w + (int)at.Left + 6) * 4;
        double gr = px[g + 2], gg = px[g + 1], gb = px[g];
        double ar = colour.R - gr, ag = colour.G - gg, ab = colour.B - gb, len2 = ar * ar + ag * ag + ab * ab;
        int found = 0;
        for (int y = (int)(shown.Top + shown.Height / 3); y < (int)(shown.Top + shown.Height * 2 / 3) && y < h; y++)
            for (int x = Math.Max(0, (int)at.Left - 6); x < (int)at.Left; x++)
            {
                int i = (y * w + x) * 4;
                double r = px[i + 2] - gr, gn = px[i + 1] - gg, b = px[i] - gb;
                double t = (r * ar + gn * ag + b * ab) / len2;
                double off = Math.Sqrt(Math.Pow(r - t * ar, 2) + Math.Pow(gn - t * ag, 2) + Math.Pow(b - t * ab, 2));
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
