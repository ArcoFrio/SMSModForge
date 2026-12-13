using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SMSModForge.Model;
using SMSModForge.View.Controls;
using SMSModForge.ViewModel;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// The Map tab's list has "+ Map button" and nothing else (2.0.0, Arco's visual round: "The top buttons other than +
/// Map button currently do nothing ... we can already click on the delete button directly on the record"). The list
/// shows no button as chosen, so Duplicate, Copy, Paste and Remove acted on one nobody could see.
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class MapTabBarTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-mapbar-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var inner in Descendants<T>(child)) yield return inner;
        }
    }

    /// <summary>One thing after the cards, the add; and it adds. Control: each map button's own box has a Remove that
    /// removes that one.</summary>
    [Fact]
    public void TheListOnlyAdds()
    {
        var pack = PackRepository.CreateEmpty("mapbar.pack");
        PackRepository.Save(pack, _dir);
        WindowHarness.Run(window =>
        {
            var vm = (MainViewModel)window.DataContext;
            window.Width = 1600; window.Height = 1000;
            vm.OpenPackFromPath(_dir);
            vm.SelectedTabIndex = MainTab.MapButtons;
            WindowHarness.Pump(); window.UpdateLayout(); WindowHarness.Pump();
            var list = (FrameworkElement)window.FindName("MapButtonList");
            var bar = Descendants<NavigatorBar>(window).Single(b => b.IsVisible && ReferenceEquals(b.List, list));
            var buttons = Descendants<NavigatorFoot>(window).Single(f => f.Head == bar).Buttons.Where(b => b.IsVisible && b.ActualWidth > 0).ToList();
            Assert.Single(buttons);
            // Pressed as a click is: through its automation peer, which runs its command.
            ((System.Windows.Automation.Provider.IInvokeProvider)new System.Windows.Automation.Peers.ButtonAutomationPeer(buttons[0])
                .GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke)).Invoke();
            WindowHarness.Pump(); window.UpdateLayout(); WindowHarness.Pump();
            Assert.Single(vm.Pack.MapButtons);

            var remove = Descendants<Button>(list).Single(b => b.IsVisible && b.Command == vm.MapButtons.Single().RemoveCommand);
            remove.Command.Execute(remove.CommandParameter);
            WindowHarness.Pump();
            Assert.Empty(vm.Pack.MapButtons);
        });
    }
}
