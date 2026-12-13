using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using SMSModForge.Model;
using SMSModForge.View;
using SMSModForge.View.Controls;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// A quest's tasks put in order by dragging their rows, or with Alt and the arrows (2.0.0, Arco's visual round 2: the
/// up and down buttons over the list went, "making sure none of the removed buttons' functionalities are completely
/// lost"), and the UI tree's Copy, Paste, up and down on its right-click menu. The drag is handed to the list as
/// Windows hands it one.
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class RowDragTests
{
    private readonly ITestOutputHelper _out;
    public RowDragTests(ITestOutputHelper o) => _out = o;

    private static void Settle(MainWindow window)
    {
        for (int n = 0; n < 3; n++) { WindowHarness.Pump(); window.UpdateLayout(); }
        WindowHarness.Pump();
    }

    /// <summary>A quest of four tasks, the second with two subtasks: One, Two (Two A, Two B), Three, Four.</summary>
    private static (MainViewModel Vm, QuestViewModel Quest, ListBox List) FourTasks(MainWindow window)
    {
        var vm = (MainViewModel)window.DataContext;
        vm.SelectedTabIndex = MainTab.Quests;
        vm.AddQuestCommand.Execute(null);
        var quest = vm.SelectedQuest!;
        foreach (string name in new[] { "One", "Two", "Two A", "Two B", "Three", "Four" })
        {
            if (name.StartsWith("Two ", StringComparison.Ordinal)) { quest.SelectedTask = quest.TaskRows.First(t => t.Model.Name == "Two"); quest.AddSubtaskCommand.Execute(null); }
            else if (name == "Three") { quest.SelectedTask = quest.TaskRows.First(t => t.Model.Name == "Two"); quest.AddTaskCommand.Execute(null); }
            else quest.AddTaskCommand.Execute(null);
            quest.SelectedTask!.Model.Name = name;
        }
        Settle(window);
        return (vm, quest, (ListBox)window.FindName("QuestTaskList"));
    }

    private static string Order(QuestViewModel quest) => string.Join(" ", quest.TaskRows.Select(t => new string('.', t.Depth) + t.Model.Name));

    private static QuestTaskViewModel Task(QuestViewModel quest, string name) => quest.TaskRows.First(t => t.Model.Name == name);

    private static FrameworkElement RowOf(ListBox list, object row)
    {
        list.ScrollIntoView(row);
        list.UpdateLayout();
        return (FrameworkElement)list.ItemContainerGenerator.ContainerFromItem(row);
    }

    /// <summary>A drag over or a drop on a row, as Windows tells the window of one.</summary>
    private static DragEventArgs Drag(RoutedEvent what, FrameworkElement on, string format, object data)
    {
        var args = (DragEventArgs)typeof(DragEventArgs).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single()
            .Invoke(new object[] { new DataObject(format, data), DragDropKeyStates.LeftMouseButton, DragDropEffects.Move, on, new Point(4, on.ActualHeight / 2) });
        args.RoutedEvent = what;
        on.RaiseEvent(args);
        return args;
    }

    /// <summary>The marks of where a dragged row would go, drawn now: whose, and at which edge.</summary>
    private static List<NodeDropAdorner> Marks(DependencyObject root)
    {
        var found = new List<NodeDropAdorner>();
        void Walk(DependencyObject at)
        {
            if (at is NodeDropAdorner mark) found.Add(mark);
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++) Walk(VisualTreeHelper.GetChild(at, i));
        }
        Walk(root);
        return found;
    }

    [Fact]
    public void ATaskDraggedOntoAnotherTakesItsPlace()
    {
        WindowHarness.Run(window =>
        {
            var (vm, quest, list) = FourTasks(window);
            Assert.Equal("One Two .Two A .Two B Three Four", Order(quest));
            _out.WriteLine("made:                 " + Order(quest));

            // The mark: a drop of Four on Two goes over Two; of One on Two, under Two's last subtask.
            var over = Drag(DragDrop.DragOverEvent, RowOf(list, Task(quest, "Two")), "QuestTaskRow", Task(quest, "Four"));
            window.UpdateLayout();
            Assert.Equal(DragDropEffects.Move, over.Effects);
            Assert.Same(RowOf(list, Task(quest, "Two")), Assert.Single(Marks(window)).AdornedElement);
            Assert.Equal((Task(quest, "Two"), false), (quest.DropPlace(Task(quest, "Four"), Task(quest, "Two"))!.Value.Row, quest.DropPlace(Task(quest, "Four"), Task(quest, "Two"))!.Value.After));
            Drag(DragDrop.DragOverEvent, RowOf(list, Task(quest, "Two")), "QuestTaskRow", Task(quest, "One"));
            window.UpdateLayout();
            Assert.Same(RowOf(list, Task(quest, "Two B")), Assert.Single(Marks(window)).AdornedElement);

            // Dropped.
            Drag(DragDrop.DropEvent, RowOf(list, Task(quest, "Two")), "QuestTaskRow", Task(quest, "Four"));
            Settle(window);
            _out.WriteLine("Four dropped on Two:  " + Order(quest));
            Assert.Equal("One Four Two .Two A .Two B Three", Order(quest));
            Assert.Equal("Four", quest.SelectedTask!.Model.Name);
            Assert.Empty(Marks(window));
            // On a subtask of Two's: past Two, whose subtask it is.
            Drag(DragDrop.DropEvent, RowOf(list, Task(quest, "Two A")), "QuestTaskRow", Task(quest, "One"));
            Settle(window);
            _out.WriteLine("One dropped on Two A: " + Order(quest));
            Assert.Equal("Four Two .Two A .Two B One Three", Order(quest));

            // Each drop a step of undo of its own.
            vm.UndoCommand.Execute(null);
            Settle(window);
            _out.WriteLine("undone:               " + Order(vm.SelectedQuest!));
            Assert.Equal("One Four Two .Two A .Two B Three", Order(vm.SelectedQuest!));
            vm.UndoCommand.Execute(null);
            Settle(window);
            Assert.Equal("One Two .Two A .Two B Three Four", Order(vm.SelectedQuest!));
        });
    }

    /// <summary>The control: a drop that would make it another task's subtask, or is of nothing of this list's, changes
    /// nothing and marks nothing.</summary>
    [Fact]
    public void ATaskIsNotDroppedIntoAnotherParent()
    {
        WindowHarness.Run(window =>
        {
            var (_, quest, list) = FourTasks(window);
            string before = Order(quest);
            void Refused(string what, object data, string format, string on)
            {
                var over = Drag(DragDrop.DragOverEvent, RowOf(list, Task(quest, on)), format, data);
                window.UpdateLayout();
                _out.WriteLine($"{what}: {over.Effects}, {Marks(window).Count} mark(s)");
                Assert.Equal(DragDropEffects.None, over.Effects);
                Assert.Empty(Marks(window));
                Drag(DragDrop.DropEvent, RowOf(list, Task(quest, on)), format, data);
                Settle(window);
                Assert.Equal(before, Order(quest));
            }
            Refused("a subtask onto a top-level task", Task(quest, "Two A"), "QuestTaskRow", "Three");
            Refused("a task onto itself", Task(quest, "Two"), "QuestTaskRow", "Two");
            Refused("a task onto its own subtask", Task(quest, "Two"), "QuestTaskRow", "Two B");
            Refused("a file", "C:/somewhere", DataFormats.FileDrop, "Two");
            // And one that may: the same two subtasks among themselves.
            Drag(DragDrop.DropEvent, RowOf(list, Task(quest, "Two A")), "QuestTaskRow", Task(quest, "Two B"));
            Settle(window);
            Assert.Equal("One Two .Two B .Two A Three Four", Order(quest));
        });
    }

    [Fact]
    public void AltAndAnArrowMoveTheTaskPicked()
    {
        WindowHarness.Run(window =>
        {
            var (_, quest, list) = FourTasks(window);
            quest.SelectedTask = Task(quest, "Three");
            Settle(window);
            Assert.True(list.Focus() || list.IsKeyboardFocusWithin);
            RealKeys.Press(list, Key.Up, ModifierKeys.Alt);
            Settle(window);
            _out.WriteLine("Three, Alt+Up:   " + Order(quest));
            Assert.Equal("One Three Two .Two A .Two B Four", Order(quest));
            RealKeys.Press(list, Key.Down, ModifierKeys.Alt);
            RealKeys.Press(list, Key.Down, ModifierKeys.Alt);
            Settle(window);
            _out.WriteLine("Three, Alt+Down twice: " + Order(quest));
            Assert.Equal("One Two .Two A .Two B Four Three", Order(quest));
        });
    }

    /// <summary>One of the pack's tasks among the game's: past them, and the game's stay where they are.</summary>
    [Fact]
    public void ATaskOfThePacksIsDraggedPastTheGames()
    {
        WindowHarness.Run(window =>
        {
            var vm = (MainViewModel)window.DataContext;
            vm.SelectedTabIndex = MainTab.Quests;
            vm.AddVanillaQuestCommand.Execute(null);
            var quest = vm.SelectedQuest!;
            quest.Source = VanillaQuests.All.First(q => q.Tasks.Count(t => t.IsTopLevel) >= 2 && q.Tasks.Any(t => !t.IsTopLevel)).Name;
            quest.AddTaskCommand.Execute(null);
            Settle(window);
            var list = (ListBox)window.FindName("VanillaTaskList");
            var mine = quest.ExtensionRows.OfType<QuestTaskViewModel>().Single();
            var games = quest.ExtensionRows.OfType<VanillaTaskRowViewModel>().Where(r => r.Depth == 0).ToList();
            List<object> Tops() => quest.ExtensionRows.Where(r => r is QuestTaskViewModel || r is VanillaTaskRowViewModel { Depth: 0 }).ToList();
            var gamesOrder = games.Cast<object>().ToList();

            Drag(DragDrop.DropEvent, RowOf(list, games[0]), "QuestTaskRow", mine);
            Settle(window);
            mine = quest.ExtensionRows.OfType<QuestTaskViewModel>().Single();
            _out.WriteLine("dropped on the game's first: at " + Tops().IndexOf(mine));
            Assert.Equal(0, Tops().IndexOf(mine));
            Assert.Equal(gamesOrder.Select(g => ((VanillaTaskRowViewModel)g).Game.Id), Tops().OfType<VanillaTaskRowViewModel>().Select(g => g.Game.Id));

            // The control: one of the game's does not move.
            var game = quest.ExtensionRows.OfType<VanillaTaskRowViewModel>().Last(r => r.Depth == 0);
            var refused = Drag(DragDrop.DragOverEvent, RowOf(list, mine), "QuestTaskRow", game);
            Assert.Equal(DragDropEffects.None, refused.Effects);
        });
    }

    /// <summary>What the bar over a screen's objects had that a row's own buttons do not: on the right-click menu of the
    /// tree, for the object clicked.</summary>
    [Fact]
    public void TheObjectsRightClickMenuCopiesPastesAndMoves()
    {
        WindowHarness.Run(window =>
        {
            var vm = (MainViewModel)window.DataContext;
            vm.SelectedTabIndex = MainTab.Ui;
            vm.AddOwnUiCommand.Execute(null);
            var ui = vm.SelectedUi!;
            Settle(window);
            var root = ui.Nodes.First();
            foreach (string name in new[] { "First", "Second" })
            {
                root.IsSelected = true;
                Settle(window);
                ui.AddChildCommand.Execute(null);
                ui.SelectedNode!.Name = name;
            }
            root.IsExpanded = true;
            Settle(window);
            var tree = (TreeView)window.FindName("UiTree");
            string Names() => string.Join(" ", root.Children.Select(c => c.Name));
            Assert.Equal("First Second", Names());

            // The right button picks the row it is pressed on, whichever was picked.
            var row = Below(tree).OfType<TreeViewItem>().First(r => r.DataContext is UiNodeViewModel { Name: "First" });
            Assert.False(row.IsSelected);
            row.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Right) { RoutedEvent = Mouse.PreviewMouseDownEvent });
            Settle(window);
            Assert.True(row.IsSelected, "the right button did not pick its row");

            var menu = tree.ContextMenu!;
            menu.DataContext = tree.DataContext;   // what opening it on the tree gives it
            Settle(window);
            var items = menu.Items.OfType<MenuItem>().ToList();
            _out.WriteLine(string.Join(" | ", items.Select(i => $"{i.Header} ({i.InputGestureText}) {i.Command?.CanExecute(null)}")));
            Assert.Equal(new[] { Loc("ui.copyNode"), Loc("ui.pasteNode"), Loc("ui.moveUp"), Loc("ui.moveDown") }, items.Select(i => i.Header as string));
            Assert.All(items, i => Assert.NotNull(i.Command));
            Assert.False(items[2].Command.CanExecute(null), "the first of them has nowhere up to go");   // the control

            items[3].Command.Execute(null);
            Settle(window);
            _out.WriteLine("moved down: " + Names());
            Assert.Equal("Second First", Names());

            items[0].Command.Execute(null);
            root.IsSelected = true;
            Settle(window);
            items[1].Command.Execute(null);
            Settle(window);
            _out.WriteLine("copied, pasted into the panel: " + Names());
            Assert.Equal(3, root.Children.Count);
        });
    }

    private static string Loc(string key) => SMSModForge.Localization.Loc.T(key);

    private static IEnumerable<DependencyObject> Below(DependencyObject at)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
        {
            var child = VisualTreeHelper.GetChild(at, i);
            yield return child;
            foreach (var deeper in Below(child)) yield return deeper;
        }
    }
}
