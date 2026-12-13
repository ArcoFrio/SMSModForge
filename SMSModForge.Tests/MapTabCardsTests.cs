using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SMSModForge.Model;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// The Map tab as open cards beside one large picture of the World Map (2.0.0, Arco's visual round, M1-M2: "closer
/// to what it was before, just touched up and with the one large map preview"). Measured in the drawn window: a card
/// a button with every field open, its words over where it is and where it leads, the picked one matted, and the map
/// to the right of them going to the picked card's ring.
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class MapTabCardsTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-mapcards-" + Guid.NewGuid().ToString("N"));

    public MapTabCardsTests(ITestOutputHelper o)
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

    private static void Settle(Window window)
    {
        for (int i = 0; i < 3; i++) { WindowHarness.Pump(); window.UpdateLayout(); }
        WindowHarness.Idle();
        window.UpdateLayout();
    }

    private static Rect Box(Window window, FrameworkElement e)
        => e.TransformToAncestor(window).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));

    private static string Words(DependencyObject root)
        => string.Join(" ", Descendants<TextBlock>(root).Where(t => t.IsVisible && !string.IsNullOrWhiteSpace(t.Text)).Select(t => t.Text));

    private static void Themed(string theme, Action body)
    {
        var was = SMSModForge.Services.ThemeManager.Current;
        try
        {
            SMSModForge.Services.ThemeManager.Apply(SMSModForge.Services.ThemeManager.All.First(t => t.Name == theme));
            body();
        }
        finally { SMSModForge.Services.ThemeManager.Apply(was); }
    }

    /// <summary>A button's card: the themed card its row of the list is drawn as.</summary>
    private static ContentControl CardOf(ItemsControl list, MapButtonViewModel button)
    {
        var holder = (DependencyObject)list.ItemContainerGenerator.ContainerFromItem(button);
        return Descendants<ContentControl>(holder).First(c => c.Style == (Style)c.FindResource("Theme.Card"));
    }

    private static string LabelIn(DependencyObject card)
        => Descendants<TextBox>(card).Single(b => b.IsVisible && b.GetBindingExpression(TextBox.TextProperty)?.ParentBinding.Path.Path == "Label").Text;

    [Theory]
    [InlineData("Light")]
    [InlineData("Neon")]
    public void EachButtonIsAnOpenCard_ThePickedOneMatted_WithTheMapBesideThem(string theme)
    {
        var pack = PackRepository.CreateEmpty("mapcards.pack");
        pack.MapButtons.Add(new MapButtonDef { Label = "Old Pier", District = WorldMapDistricts.All[0].GoName, Target = "vanilla:14_Beach" });
        pack.MapButtons.Add(new MapButtonDef { Label = "Night Market", District = WorldMapDistricts.All[4].GoName, Target = "vanilla:14_Beach" });
        pack.MapButtons.Add(new MapButtonDef { Label = "", District = WorldMapDistricts.All[4].GoName, Target = "vanilla:14_Beach" });
        PackRepository.Save(pack, _dir);

        WindowHarness.Run(window => Themed(theme, () =>
        {
            var vm = (MainViewModel)window.DataContext;
            window.Width = 1600; window.Height = 1000;
            vm.OpenPackFromPath(_dir);
            vm.SelectedTabIndex = MainTab.MapButtons;
            Settle(window);

            var list = (ItemsControl)window.FindName("MapButtonList");
            var look = (FrameworkElement)window.FindName("MapLookCard");
            var map = (SMSModForge.View.Controls.WorldMapPreview)window.FindName("MapPreview");
            // The cards as a person reads them: top to bottom where they are drawn.
            var cards = vm.MapButtons.Select(b => CardOf(list, b)).OrderBy(c => Box(window, c).Top).ToList();
            Assert.Equal(3, cards.Count);
            string[] words = cards.Select(Words).ToArray();
            _out.WriteLine(string.Join("\n", words));
            Assert.Contains("Old Pier", words[0], StringComparison.OrdinalIgnoreCase);   // Neon writes names in capitals
            Assert.Contains(WorldMapDistricts.All[0].DisplayName, words[0]);   // where it shows
            Assert.Contains("Night Market", words[1], StringComparison.OrdinalIgnoreCase);
            Assert.Contains(SMSModForge.Localization.Loc.T("mapButtons.noLabel"), words[2], StringComparison.OrdinalIgnoreCase);

            // Every card's fields open at once, as before: its own words in its own box.
            Assert.Equal(new[] { "Old Pier", "Night Market", "" }, cards.Select(LabelIn).ToArray());
            // The map's own card first, above the buttons'; the map's picture to the right of them all.
            Assert.True(Box(window, look).Bottom <= Box(window, cards[0]).Top + 1, "the map's card is not above the buttons'");
            Assert.True(map.IsVisible && map.ActualWidth > 300, "the World Map's picture is not drawn");
            Assert.True(Box(window, map).Left > Box(window, cards[0]).Right, "the World Map is not beside the cards");
            Assert.All(cards, c => Assert.Null(c.Tag));

            // A card clicked anywhere: picked, matted, and the map goes to its ring.
            var second = cards[1];
            second.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseDownEvent });
            Settle(window);
            Assert.Same(vm.MapButtons[1], vm.SelectedMapButton);
            Assert.Equal("Flair", second.Tag);
            Assert.Null(cards[0].Tag);
            Assert.Equal(WorldMapDistricts.All[4].GoName, map.RingShown);

            // Its words written: its heading follows.
            Descendants<TextBox>(second).Single(b => b.IsVisible && b.GetBindingExpression(TextBox.TextProperty)?.ParentBinding.Path.Path == "Label")
                .Text = "Night Bazaar";
            Settle(window);
            Assert.Contains("Night Bazaar", Words(CardOf(list, vm.MapButtons[1])), StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Night Market", Words(CardOf(list, vm.MapButtons[1])), StringComparison.OrdinalIgnoreCase);
        }));
    }

    [Fact]
    public void AButtonPickedOnTheMapBringsItsCardIntoSight()
    {
        var pack = PackRepository.CreateEmpty("mapcards.scroll");
        for (int i = 0; i < 8; i++)
            pack.MapButtons.Add(new MapButtonDef { Label = "Button " + i, District = WorldMapDistricts.All[0].GoName, Target = "vanilla:14_Beach" });
        PackRepository.Save(pack, _dir);

        WindowHarness.Run(window =>
        {
            var vm = (MainViewModel)window.DataContext;
            window.Width = 1600; window.Height = 1000;
            vm.OpenPackFromPath(_dir);
            vm.SelectedTabIndex = MainTab.MapButtons;
            Settle(window);
            var list = (ItemsControl)window.FindName("MapButtonList");
            var scroller = (ScrollViewer)window.FindName("MapCards");
            bool InSight(MapButtonViewModel b)
            {
                var at = Box(window, CardOf(list, b));
                var view = Box(window, scroller);
                return at.Bottom > view.Top && at.Top < view.Bottom;
            }
            var last = vm.MapButtons[^1];
            Assert.False(InSight(last), "the last card is in sight already: nothing to measure");

            vm.SelectedMapButton = last;
            Settle(window);
            _out.WriteLine($"scrolled to {scroller.VerticalOffset:0}");
            Assert.True(InSight(last), "the picked card was not brought into sight");

            // One partly in sight - its top scrolled off, the rest of it there to be clicked into - is left where
            // it is: the page does not jump under the pointer.
            var other = vm.MapButtons[0];
            scroller.ScrollToVerticalOffset(0);
            Settle(window);
            double past = Box(window, CardOf(list, other)).Top - Box(window, scroller).Top + 40;
            scroller.ScrollToVerticalOffset(past);
            Settle(window);
            Assert.True(InSight(other) && Box(window, CardOf(list, other)).Top < Box(window, scroller).Top, "the card is not partly in sight");
            double at = scroller.VerticalOffset;
            vm.SelectedMapButton = other;
            Settle(window);
            Assert.Equal(at, scroller.VerticalOffset, 1);
        });
    }
}
