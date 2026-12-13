using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Newtonsoft.Json.Linq;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// The World Map's own look on the Map tab (2.0.0, Arco's visual round, M5: "Customize every major aspect of the map,
/// including the animation and the buttons' look, as a retexture mod would want"). Walked through the window: the
/// "The map" card above the buttons' cards, its fields set as a person sets them, saved by the editor's own save,
/// the manifest read back from the disk.
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class MapLookTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-maplook-" + Guid.NewGuid().ToString("N"));

    public MapLookTests(ITestOutputHelper o)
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

    private static void Themed(string theme, Action body)
    {
        var was = ThemeManager.Current;
        try
        {
            ThemeManager.Apply(ThemeManager.All.First(t => t.Name == theme));
            body();
        }
        finally { ThemeManager.Apply(was); }
    }

    private static Rect Box(Window window, FrameworkElement e)
        => e.TransformToAncestor(window).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));

    private JObject? SavedLook()
    {
        var saved = JObject.Parse(File.ReadAllText(Path.Combine(_dir, PackRepository.ManifestFileName)));
        return saved["mapLook"] as JObject;
    }

    private static Slider SliderOf(DependencyObject page, string path)
        => Descendants<Slider>(page).Single(s => s.IsVisible && s.GetBindingExpression(RangeBase.ValueProperty)?.ParentBinding.Path.Path == path);

    [Theory]
    [InlineData("Light")]
    [InlineData("Neon")]
    public void TheMapsCardIsAboveTheButtons_WhatIsSetIsSaved_AndWhatIsLeftAtTheGamesIsNot(string theme)
    {
        var pack = PackRepository.CreateEmpty("maplook.pack");
        pack.MapButtons.Add(new MapButtonDef { Label = "Old Pier", District = WorldMapDistricts.All[0].GoName, Target = "vanilla:Beach" });
        PackRepository.Save(pack, _dir);
        File.WriteAllBytes(Path.Combine(_dir, "map.png"), Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="));

        WindowHarness.Run(window => Themed(theme, () =>
        {
            var vm = (MainViewModel)window.DataContext;
            window.Width = 1600; window.Height = 1000;
            vm.OpenPackFromPath(_dir);
            vm.SelectedTabIndex = MainTab.MapButtons;
            Settle(window);

            var card = (FrameworkElement)window.FindName("MapLookCard");
            var buttons = (ItemsControl)window.FindName("MapButtonList");
            var map = (FrameworkElement)window.FindName("MapPreview");
            Assert.True(card.IsVisible, "the map's card is not drawn");
            Assert.True(Box(window, card).Bottom <= Box(window, buttons).Top + 1, "the map's card is not above the buttons'");

            var fade = SliderOf(card, "FadeSeconds");
            var radius = SliderOf(card, "RingRadius");
            Assert.True(Box(window, fade).Right < Box(window, map).Left, "the map's fields are not on the cards' side");
            Assert.Equal(1, fade.Value);       // the game's
            Assert.Equal(100, radius.Value);   // the game's

            // Left at the game's: nothing written.
            Assert.True(vm.SavePack());
            Assert.Null(SavedLook());

            // Set: written, and only what was set.
            fade.Value = 0.4;
            radius.Value = 160;
            var tick = (CheckBox)window.FindName("MapPictureTick");
            ((IToggleProvider)new CheckBoxAutomationPeer(tick).GetPattern(PatternInterface.Toggle)!).Toggle();
            Settle(window);
            var path = Descendants<SMSModForge.View.Controls.PathPickerBox>(card).Single(p => p.IsVisible);
            Assert.True(Box(window, path).Left >= Box(window, tick).Right - 1, "the picture's field is not beside its tick");
            path.PathText = "map.png";
            Settle(window);
            Assert.True(vm.SavePack());
            var look = SavedLook();
            _out.WriteLine(look?.ToString() ?? "(none)");
            Assert.NotNull(look);
            Assert.Equal("map.png", (string?)look!["picture"]);
            Assert.Equal(0.4, (double)look["fadeSeconds"]!, 3);
            Assert.Equal(160, (double)look["ringRadius"]!, 3);
            Assert.Null(look["ringFlat"]);

            // Put back to the game's with the Default buttons: gone from the file again.
            foreach (var d in Descendants<SMSModForge.View.Controls.DefaultButton>(card).Where(d => d.IsVisible).ToList())
                ((IInvokeProvider)new ButtonAutomationPeer(d).GetPattern(PatternInterface.Invoke)!).Invoke();
            ((IToggleProvider)new CheckBoxAutomationPeer(tick).GetPattern(PatternInterface.Toggle)!).Toggle();
            Settle(window);
            Assert.True(vm.SavePack());
            Assert.Null(SavedLook());
        }));
    }

    [Fact]
    public void RestylingTheButtonsOpensTheMapsScreenInTheUiTab_MadeOnce()
    {
        PackRepository.Save(PackRepository.CreateEmpty("maplook.restyle"), _dir);
        WindowHarness.Run(window =>
        {
            var vm = (MainViewModel)window.DataContext;
            window.Width = 1600; window.Height = 1000;
            vm.OpenPackFromPath(_dir);
            vm.SelectedTabIndex = MainTab.MapButtons;
            Settle(window);

            var tab = (FrameworkElement)((TabItem)((TabControl)window.FindName("MainTabs")).Items[MainTab.MapButtons]).Content;
            var restyle = Descendants<Button>(tab).Single(b => b.IsVisible && b.Command == vm.RestyleMapButtonsCommand);
            ((IInvokeProvider)new ButtonAutomationPeer(restyle).GetPattern(PatternInterface.Invoke)!).Invoke();
            Settle(window);
            Assert.Equal(MainTab.Ui, vm.SelectedTabIndex);
            var ui = Assert.Single(vm.Uis);
            Assert.Same(ui, vm.SelectedUi);
            Assert.Equal(MainViewModel.MapButtonsScreen, ui.Source);
            Assert.True(ui.IsKnown, "the map's screen is not one the UI tab knows");

            // Again: the same one, not a second.
            vm.SelectedTabIndex = MainTab.MapButtons;
            Settle(window);
            vm.RestyleMapButtonsCommand.Execute(null);
            Settle(window);
            Assert.Single(vm.Uis);
            Assert.Equal(MainTab.Ui, vm.SelectedTabIndex);
        });
    }
}
