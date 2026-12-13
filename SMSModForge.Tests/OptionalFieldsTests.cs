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
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.View;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// Optional fields behind a tick (2.0.0, Arco's visual round, G5: "Every field that is optional shows only when a
/// tick/toggle is on, so we're not cluttering the UI with empty fields" - the field BESIDE the tick, not under it).
/// Walked through the window: ticks pressed, a box typed in, the step undone, another record picked; and every tick
/// in the window held to showing its field on its own row, to its right.
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class OptionalFieldsTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-optional-" + Guid.NewGuid().ToString("N"));

    public OptionalFieldsTests(ITestOutputHelper o)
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

    private static void Press(Window window, ToggleButton tick)
    {
        Assert.True(tick.IsVisible && tick.IsEnabled, "the tick is not there to press");
        ((IToggleProvider)new ToggleButtonAutomationPeer(tick).GetPattern(PatternInterface.Toggle)!).Toggle();
        Settle(window);
    }

    /// <summary>Where an element is drawn in the window.</summary>
    private static Rect Box(Window window, FrameworkElement e)
        => e.TransformToAncestor(window).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));

    [Fact]
    public void AnOptionalFieldShowsBesideItsTick_TickingOpensIt_TakingItOffEmptiesIt_AndUndoBringsItBack()
    {
        var pack = PackRepository.CreateEmpty("optional.pack");
        pack.Variables.Add(new PackVariableDef { Name = "plain", Type = PackVariableType.Int });
        pack.Variables.Add(new PackVariableDef { Name = "noted", Type = PackVariableType.Int, Description = "Counts the visits" });
        PackRepository.Save(pack, _dir);

        WindowHarness.Run(window =>
        {
            var vm = (MainViewModel)window.DataContext;
            vm.OpenPackFromPath(_dir);
            vm.SelectedTabIndex = MainTab.Variables;
            vm.SelectedVariable = vm.Variables.Single(v => v.Name == "plain");
            Settle(window);

            var tick = (CheckBox)window.FindName("VariableMinTick");
            var box = Descendants<TextBox>(window).Single(b => b.GetBindingExpression(TextBox.TextProperty)?.ParentBinding.Path.Path == "MinValue");
            var noteTick = (CheckBox)window.FindName("VariableDescriptionTick");
            var note = Descendants<TextBox>(window).Single(b => b.GetBindingExpression(TextBox.TextProperty)?.ParentBinding.Path.Path == "Description"
                                                                && ReferenceEquals(b.DataContext, vm.SelectedVariable));

            // Empty: the tick off, no box.
            Assert.True(tick.IsVisible, "the Min value tick is not drawn");
            Assert.False(tick.IsChecked == true, "the tick is on with nothing in the field");
            Assert.False(box.IsVisible, "an empty optional field is drawn");
            Assert.False(note.IsVisible, "an empty description is drawn");

            // Ticked: the box, beside the tick.
            Press(window, tick);
            Assert.True(box.IsVisible, "ticking does not show the field");
            Rect t = Box(window, tick), b = Box(window, box);
            _out.WriteLine($"tick {t}, box {b}");
            Assert.True(b.Left >= t.Right - 1, "the field is not beside its tick");
            Assert.True(b.Top < t.Bottom && b.Bottom > t.Top, "the field is not on its tick's row");
            Assert.Equal("", vm.SelectedVariable!.MinValue ?? "");   // ticking writes nothing

            box.Text = "3";
            Settle(window);
            vm.Undo.Checkpoint();
            Assert.Equal("3", vm.SelectedVariable.Model.MinValue);

            // Taken off: emptied, hidden.
            Press(window, tick);
            vm.Undo.Checkpoint();
            Assert.True(string.IsNullOrEmpty(vm.SelectedVariable.Model.MinValue), "taking the tick off left the value");
            Assert.False(box.IsVisible, "taking the tick off left the field drawn");

            // Undone: the value, the tick and the field back.
            vm.UndoCommand.Execute(null);
            Settle(window);
            var plain = vm.Variables.Single(v => v.Name == "plain");
            box = Descendants<TextBox>(window).Single(x => x.GetBindingExpression(TextBox.TextProperty)?.ParentBinding.Path.Path == "MinValue");
            Assert.Equal("3", plain.Model.MinValue);
            Assert.True(tick.IsChecked == true && box.IsVisible && box.Text == "3", "undo did not bring the field back");

            // A record with something in its optional field shows it, ticked.
            vm.SelectedVariable = vm.Variables.Single(v => v.Name == "noted");
            Settle(window);
            note = Descendants<TextBox>(window).Single(x => x.GetBindingExpression(TextBox.TextProperty)?.ParentBinding.Path.Path == "Description"
                                                            && ReferenceEquals(x.DataContext, vm.SelectedVariable));
            Assert.True(noteTick.IsChecked == true && note.IsVisible, "a filled optional field is hidden");

            // Ticked open and left empty: open on the next record and back, as a fold is, until it is taken off.
            Assert.False(tick.IsChecked == true, "the noted variable's empty Min value is ticked");
            Press(window, tick);
            Assert.True(tick.IsChecked == true);
            vm.SelectedVariable = vm.Variables.Single(v => v.Name == "plain");
            Settle(window);
            vm.SelectedVariable = vm.Variables.Single(v => v.Name == "noted");
            Settle(window);
            box = Descendants<TextBox>(window).Single(x => x.GetBindingExpression(TextBox.TextProperty)?.ParentBinding.Path.Path == "MinValue");
            Assert.True(tick.IsChecked == true && box.IsVisible, "a field ticked open closed when another record was picked");
            Press(window, tick);
            Settle(window);
            Assert.False(tick.IsChecked == true || box.IsVisible, "taken off, the empty field is still shown");
            Assert.True(string.IsNullOrEmpty(vm.SelectedVariable!.Model.MinValue), "taking an empty field off wrote something");
        });
    }

    [Fact]
    public void EveryOptionalFieldInTheWindowIsBesideItsTick()
    {
        PackRepository.Save(UndoCrawlPack.Make(_dir), _dir);
        WindowHarness.Run(window =>
        {
            var vm = (MainViewModel)window.DataContext;
            vm.OpenPackFromPath(_dir);
            var tabs = (TabControl)window.FindName("MainTabs");
            var seen = new List<string>();
            var wrong = new List<string>();
            foreach (int tab in new[] { MainTab.Places, MainTab.MapButtons, MainTab.Music, MainTab.Wallpapers, MainTab.Variables, MainTab.Integration })
            {
                tabs.SelectedIndex = tab;
                Settle(window);
                var page = (FrameworkElement)((TabItem)tabs.Items[tab]).Content;
                var ticks = Descendants<ToggleButton>(page)
                    .Where(t => t.IsVisible && t.ReadLocalValue(Optional.ValueProperty) != DependencyProperty.UnsetValue).ToList();
                foreach (var tick in ticks)
                {
                    if (!Optional.IsOpen(tick)) Optional.Open(tick);
                    Settle(window);
                    var shown = Descendants<FrameworkElement>(page).Where(e => ReferenceEquals(Optional.GetShownBy(e), tick)).ToList();
                    string name = tab + ":" + (tick.Content as string ?? tick.Name);
                    seen.Add(name);
                    if (shown.Count == 0) { wrong.Add(name + ": shows nothing"); continue; }
                    Rect t = Box(window, tick);
                    var first = shown.Where(e => e.IsVisible).OrderBy(e => Box(window, e).Top).FirstOrDefault();
                    if (first == null) { wrong.Add(name + ": ticked, nothing drawn"); continue; }
                    Rect b = Box(window, first);
                    if (b.Left < t.Right - 1 || b.Top >= t.Bottom || b.Bottom <= t.Top)
                        wrong.Add($"{name}: the field at {b} is not beside the tick at {t}");
                }
            }
            _out.WriteLine(string.Join("\n", seen));
            Assert.True(seen.Count >= 8, $"only {seen.Count} optional fields found");
            Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        });
    }
}
