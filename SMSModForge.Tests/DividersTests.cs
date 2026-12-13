using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using SMSModForge.Model;
using SMSModForge.View;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// The dividers a person drags, kept for each pack as shares of the room (2.0.0, Arco's visual round: "Every divider
/// a person drags, kept per pack ... going for a percent approach might be the answer here"). Measured from where the
/// columns are drawn, after a real drag of the divider.
/// </summary>
[Trait("Speed", "Slow")]
public sealed class DividersTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _a = Path.Combine(Path.GetTempPath(), "smsmodforge-dividers-a-" + Guid.NewGuid().ToString("N"));
    private readonly string _b = Path.Combine(Path.GetTempPath(), "smsmodforge-dividers-b-" + Guid.NewGuid().ToString("N"));

    public DividersTests(ITestOutputHelper o)
    {
        _out = o;
        Make(_a, "dividers.a");
        Make(_b, "dividers.b");
    }

    public void Dispose()
    {
        foreach (var d in new[] { _a, _b }) try { Directory.Delete(d, true); } catch (IOException) { }
    }

    private static void Make(string dir, string id)
    {
        Directory.CreateDirectory(dir);
        var pack = PackRepository.CreateEmpty(id);
        var d = new DialogueDef { Key = "chat", DisplayName = "Chat" };
        d.Nodes.Add(new DialogueNodeDef { Id = 1, Text = "Hi." });
        d.RootNodeIds.Add(1);
        pack.Dialogues.Add(d);
        PackRepository.Save(pack, dir);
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

    private static void Settle(Window window) { WindowHarness.Pump(); window.UpdateLayout(); WindowHarness.Pump(); }

    /// <summary>The list column's share of the three the Dialogues tab's dividers share, as drawn.</summary>
    private static double ListShare(Grid grid)
    {
        double list = grid.ColumnDefinitions[0].ActualWidth;
        double all = list + grid.ColumnDefinitions[2].ActualWidth + grid.ColumnDefinitions[4].ActualWidth;
        Assert.True(all > 0, "the Dialogues tab was never laid out");
        return list / all;
    }

    /// <summary>A drag as the mouse makes it: the divider's own start, move and let-go.</summary>
    private static void Drag(GridSplitter splitter, double by)
    {
        splitter.RaiseEvent(new DragStartedEventArgs(0, 0));
        splitter.RaiseEvent(new DragDeltaEventArgs(by, 0));
        splitter.RaiseEvent(new DragCompletedEventArgs(by, 0, false));
    }

    private static Grid DialoguesGrid(Window window, MainViewModel vm)
    {
        vm.SelectedTabIndex = MainTab.Dialogues;
        Settle(window);
        return Assert.Single(Descendants<Grid>(window).Where(g => Dividers.GetKey(g) == "dialogues" && g.IsVisible));
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Neon")]
    public void APackKeepsItsOwnDividers_AsSharesOfTheWindow(string theme)
    {
        double before = 0, dragged = 0;
        WindowHarness.Run(window =>
        {
            var was = Services.ThemeManager.Current;
            try
            {
                Services.ThemeManager.Apply(Services.ThemeManager.All.First(t => t.Name == theme));
                window.Width = 1600; window.Height = 1000;
                var vm = (MainViewModel)window.DataContext;
                vm.OpenPackFromPath(_a);
                var grid = DialoguesGrid(window, vm);
                var splitter = grid.Children.OfType<GridSplitter>().Single(s => Grid.GetColumn(s) == 1);

                before = ListShare(grid);
                Drag(splitter, 160);
                Settle(window);
                dragged = ListShare(grid);
                _out.WriteLine($"{theme}: the list {before:P1} of the room, dragged to {dragged:P1}");
                Assert.True(dragged > before + 0.05, $"the drag did not widen the list ({before:P1} -> {dragged:P1})");

                // A wider window: the same share, not the same pixels. (Wider, not narrower: the drag leaves the
                // middle column at its least width, and no share can hold it under that.)
                window.Width = 2000;
                Settle(window);
                Assert.InRange(ListShare(grid), dragged - 0.01, dragged + 0.01);

                // Another pack: the window's own sizes. Control: one memory for every pack shows the drag here.
                vm.OpenPackFromPath(_b);
                Settle(window);
                Assert.InRange(ListShare(grid), before - 0.01, before + 0.01);

                // And the first again: as it was left in it.
                vm.OpenPackFromPath(_a);
                Settle(window);
                Assert.InRange(ListShare(grid), dragged - 0.01, dragged + 0.01);
            }
            finally { Services.ThemeManager.Apply(was); }
        });

        // A window of its own, as the editor started again: the pack opens as it was left.
        WindowHarness.Run(window =>
        {
            window.Width = 1600; window.Height = 1000;
            var vm = (MainViewModel)window.DataContext;
            vm.OpenPackFromPath(_a);
            var grid = DialoguesGrid(window, vm);
            Assert.InRange(ListShare(grid), dragged - 0.01, dragged + 0.01);
        });
    }
}

/// <summary>Every divider of the window is kept (2.0.0): one dropped into a grid without a key would be the one
/// divider that forgets, so each grid that holds one names itself.</summary>
public sealed class DividersKeyedTests
{
    private static string Window([CallerFilePath] string here = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "SMSModForge", "MainWindow.xaml"));

    [Fact]
    public void EveryDividerOfTheWindowIsInAGridThatRemembersIt()
    {
        var xaml = System.Xml.Linq.XDocument.Load(Window(), System.Xml.Linq.LoadOptions.SetLineInfo);
        var splitters = xaml.Descendants().Where(e => e.Name.LocalName == "GridSplitter").ToList();
        Assert.True(splitters.Count >= 17, $"only {splitters.Count} dividers found: the scan is not reading the window");
        var keys = new List<string>();
        foreach (var s in splitters)
        {
            var grid = s.Parent!;
            var key = grid.Attributes().FirstOrDefault(a => a.Name.LocalName == "Dividers.Key")?.Value;
            Assert.True(grid.Name.LocalName == "Grid" && !string.IsNullOrEmpty(key),
                $"the divider on line {((System.Xml.IXmlLineInfo)s).LineNumber} is in a grid without view:Dividers.Key");
            keys.Add(key!);
        }
        // One key a grid: two grids under one key would take each other's shares.
        var grids = splitters.Select(s => s.Parent!).Distinct().ToList();
        Assert.Equal(grids.Count, grids.Select(g => g.Attributes().First(a => a.Name.LocalName == "Dividers.Key").Value).Distinct().Count());
    }
}
