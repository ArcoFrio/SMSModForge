using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SMSModForge.Model;
using SMSModForge.View;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// A level picked in a Level active condition shows the place's name in the box, not the identifier the pack stores
/// (2.0.0, Arco's visual round: "after selecting, the text should display the place's name rather than the identifier
/// like it is currently"). What the pack holds is unchanged: <c>vanilla:&lt;level&gt;</c> or <c>place:&lt;key&gt;</c>.
/// Read off the box's drawn text and the saved condition, in both looks.
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class LevelPickerShowsNameTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-levelname-" + Guid.NewGuid().ToString("N"));

    public LevelPickerShowsNameTests(ITestOutputHelper o) { _out = o; Directory.CreateDirectory(_dir); }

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

    private static bool IsUnder(DependencyObject d, DependencyObject ancestor)
    {
        for (var up = d; up != null; up = VisualTreeHelper.GetParent(up))
            if (ReferenceEquals(up, ancestor)) return true;
        return false;
    }

    /// <summary>The words the box draws: its edit field's.</summary>
    private static string Drawn(ComboBox box)
        => ((TextBox)box.Template.FindName("PART_EditableTextBox", box)).Text;

    /// <summary>
    /// The Kitchen, held as "vanilla:2_Kitchen", reads "Kitchen"; the pack's Cave picked from the list is stored as
    /// "place:cave" and reads "Cave"; the Kitchen typed by its name is stored by its identifier again; a placeholder
    /// typed for a rule stays what was typed. Controls: none of the names is drawn red, and a level the list does not
    /// have reads as stored, in red.
    /// </summary>
    [Theory]
    [InlineData("Light")]
    [InlineData("Neon")]
    public void ALevelReadsAsItsPlacesName(string theme)
    {
        var pack = PackRepository.CreateEmpty("levelname.pack");
        pack.Places.Add(new PlaceDef { Key = "cave", DisplayName = "Cave" });
        var d = new DialogueDef { Key = "chat", DisplayName = "Chat" };
        d.Nodes.Add(new DialogueNodeDef { Id = 1, Text = "Hi!" });
        d.Nodes[0].Conditions.Add(new NodeConditionDef { Type = NodeConditionTypes.LevelActive, Params = { ["level"] = "vanilla:2_Kitchen" } });
        d.RootNodeIds.Add(1);
        pack.Dialogues.Add(d);
        PackRepository.Save(pack, _dir);

        WindowHarness.Run(window =>
        {
            var before = Services.ThemeManager.Current;
            try
            {
                Services.ThemeManager.Apply(Services.ThemeManager.All.First(t => t.Name == theme));
                var vm = (MainViewModel)window.DataContext;
                vm.OpenPackFromPath(_dir);
                vm.SelectedTabIndex = MainTab.Dialogues;
                vm.SelectedDialogue = vm.Dialogues.Single();
                vm.SelectedNode = vm.SelectedDialogue.Nodes.Single();
                WindowHarness.Pump(); window.UpdateLayout(); WindowHarness.Pump();
                var condition = vm.SelectedNode.Model.Conditions.Single();
                var boxes = Descendants<ComboBox>(window).Where(c => c.IsVisible && c.DataContext is ParamRowViewModel { Key: "level" }).ToList();
                // The line's own condition, in the node's editor (the start box above it lists the same rows).
                var pane = (FrameworkElement)window.FindName("NodeEditorPane");
                var box = boxes.Single(b => IsUnder(b, pane));

                Assert.Equal("Kitchen", Drawn(box));
                Assert.False(KnownValue.GetIsWrong(box), "the Kitchen's name is drawn as wrong");

                // Picked from the list.
                box.SelectedItem = vm.LevelOptions.Single(o => o.Token == "place:cave");
                WindowHarness.Pump();
                Assert.Equal("place:cave", condition.Params["level"]);
                Assert.Equal("Cave", Drawn(box));
                Assert.False(KnownValue.GetIsWrong(box), "the Cave's name is drawn as wrong");

                // Typed, by name, then left.
                void TypeAndLeave(string text)
                {
                    var field = (TextBox)box.Template.FindName("PART_EditableTextBox", box);
                    field.Focus();
                    field.SelectAll();
                    WindowHarness.Pump();
                    foreach (char c in text)
                    {
                        TextCompositionManager.StartComposition(new TextComposition(InputManager.Current, field, c.ToString()));
                        WindowHarness.Pump();
                    }
                    box.IsDropDownOpen = false;
                    // Left: the harness window cannot hold the keyboard, so the box is told it lost it, as the
                    // other window tests leave a box; the box's text is written on leaving.
                    field.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
                    WindowHarness.Pump();
                }
                TypeAndLeave("Kitchen");
                Assert.Equal("vanilla:2_Kitchen", condition.Params["level"]);
                Assert.Equal("Kitchen", Drawn(box));

                TypeAndLeave("{level}");
                Assert.Equal("{level}", condition.Params["level"]);
                Assert.Equal("{level}", Drawn(box));

                // Control: a level nobody has.
                ((ParamRowViewModel)box.DataContext).Value = "vanilla:99_Nowhere";
                WindowHarness.Pump();
                Assert.Equal("vanilla:99_Nowhere", Drawn(box));
                Assert.True(KnownValue.GetIsWrong(box), "a level the list does not have is not drawn as wrong");
            }
            finally { Services.ThemeManager.Apply(before); }
        });
    }
}
