using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using SMSModForge.Localization;
using SMSModForge.Model;
using SMSModForge.Shared;
using SMSModForge.View.Controls;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// The heads of the lists (the author, 2026-10-21: one control for every tab's), and what they leave to the list
/// itself (2.0.0, Arco's visual round 2: "completely get rid of the separate buttons and instead try to make this as
/// integrated with the record lists as possible, making sure none of the removed buttons' functionalities are
/// completely lost"): a + and a new folder beside the name, the adds in words after the last row, the rest on the
/// rows, and every key in a tip. Measured on the window as drawn.
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class NavigatorBarTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir;

    public NavigatorBarTests(ITestOutputHelper o)
    {
        _out = o;
        _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-navigators-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private const int TabNpcs = MainTab.Npcs, TabScenes = MainTab.Scenes, TabQuests = MainTab.Quests;

    private MainViewModel Opened(MainWindow window)
    {
        var pack = PackRepository.CreateEmpty("navigators.pack");
        pack.Scenes.Add(new SceneDef { Key = "BeachDay", DisplayName = "Beach Day" });
        pack.Npcs.Add(new NpcDef { Key = "Guard", DisplayName = "Guard" });
        // A row in the Map tab's list, so its own Remove is drawn (EveryListsBarHasTheSameButtonsInTheSameOrder).
        pack.MapButtons.Add(new MapButtonDef { Label = "Pier", Target = "pier", District = "Seaside" });
        // A record in every other list with a bar, so each list's rows are measured for what the bar left to them.
        pack.Places.Add(new PlaceDef { Key = "Dock", InternalName = "Dock", DisplayName = "Dock" });
        pack.VanillaExtensions.Add(new VanillaPlaceExtensionDef { Source = "vanilla:26_Downtown" });
        pack.Dialogues.Add(new DialogueDef { Key = "Chat", Nodes = { new DialogueNodeDef { Id = 1, Text = "Hi." } } });
        pack.Dialogues.Add(new DialogueDef { Key = "Hello", Source = "Dialogues/Anna/Hello" });
        pack.Scenes.Add(new SceneDef { Source = "4_CG_Manager-Sexy/ameliajog", Key = "Jog" });
        pack.Music.Add(new MusicDef { Key = "Theme", DisplayName = "Theme" });
        pack.Sfx.Add(new SfxDef { Key = "Boom", DisplayName = "Boom" });
        pack.Wallpapers.Add(new WallpaperDef { Key = "Sky", DisplayName = "Sky" });
        pack.Effects.Add(new EffectDef { Key = "Rain" });
        pack.Uis.Add(new UiDef { Id = "Hud" });
        pack.Quests.Add(new QuestDef { Key = "Errand", Tasks = { new QuestTaskDef { Key = "a", Name = "A" } } });
        pack.Quests.Add(new QuestDef { Key = "Theirs", Source = "SomeQuest" });
        pack.Variables.Add(new PackVariableDef { Name = "Mood" });
        pack.IntegrationRules.Add(new UpdateRuleDef { Key = "Rule" });
        pack.ActionSets.Add(new ActionSetDef { Key = "Greet", DisplayName = "Greet" });
        PackRepository.Save(pack, _dir);
        var vm = (MainViewModel)window.DataContext;
        vm.OpenPackFromPath(_dir);
        WindowHarness.Pump();
        return vm;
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

    private static NavigatorBar BarOver(MainWindow window, string list)
        => Descendants<NavigatorBar>(window).Single(b => b.IsVisible && (b.List as FrameworkElement)?.Name == list);

    /// <summary>
    /// The buttons a record's row shows while the mouse is over it (RowTools, its template's hover trigger made to
    /// hold): their roles, "rename" for "row:rename". Null when the list draws no record's row (a folder's has no
    /// Duplicate, so a folder is not one).
    /// </summary>
    private static List<string>? RowToolsShown(MainWindow window, object? list)
    {
        if (list is not ItemsControl items) return null;
        foreach (var row in Descendants<Control>(items).Where(c => c is TreeViewItem or ListBoxItem && c.IsVisible))
        {
            if (row.DataContext is IRenamableFolder) continue;
            if (row.Template?.FindName("rowTools", row) is not RowTools tools) continue;
            // The tools of this row's own words, not of a row inside it.
            tools.Visibility = Visibility.Visible;
            window.UpdateLayout();
            var shown = tools.Children.OfType<Button>().Where(b => b.IsVisible)
                             .Select(b => ((string)b.Tag).Substring("row:".Length)).ToList();
            tools.ClearValue(UIElement.VisibilityProperty);
            return shown;
        }
        return null;
    }

    /// <summary>Every row of the list drawn with a Remove of its own showing (the red X), and at least one row.</summary>
    private static bool RowsHaveTheirOwnDelete(MainWindow window, object? list)
    {
        if (list is not ItemsControl items || items.Items.Count == 0) return false;
        var style = window.TryFindResource("DeleteButton");
        var rows = Enumerable.Range(0, items.Items.Count)
                             .Select(i => items.ItemContainerGenerator.ContainerFromIndex(i) as FrameworkElement)
                             .Where(r => r != null && r.IsVisible).ToList();
        return rows.Count > 0 && rows.All(r => Descendants<Button>(r!).Any(b => b.IsVisible && b.Style == style));
    }

    /// <summary>What is drawn and can be clicked of a button, in the window's own places.</summary>
    private static Rect Where(FrameworkElement of, MainWindow window)
        => of.TransformToAncestor(window).TransformBounds(new Rect(0, 0, of.ActualWidth, of.ActualHeight));

    private static bool Drawn(FrameworkElement? f) => f is { IsVisible: true, ActualWidth: > 0, ActualHeight: > 0 };

    [Fact]
    public void EveryListHasNoBarAndLosesNothing()
    {
        WindowHarness.Run(window =>
        {
            var vm = Opened(window);
            var tabs = (TabControl)window.FindName("MainTabs");
            var seen = new List<string>();
            var wrong = new List<string>();
            var rowsMeasured = new List<string>();
            for (int i = 0; i < tabs.Items.Count; i++)
            {
                vm.SelectedTabIndex = i;
                WindowHarness.Pump();
                window.UpdateLayout();
                WindowHarness.Pump();
                foreach (var bar in Descendants<NavigatorBar>(window).Where(b => b.IsVisible))
                {
                    string name = $"tab {i} / {(bar.List as FrameworkElement)?.Name}";
                    if (bar.List == null) { wrong.Add($"{name} governs no list, so its keys do nothing"); continue; }

                    // No bar: none of the buttons it was made of is drawn.
                    foreach (var b in bar.Buttons.Where(Drawn)) wrong.Add($"{name} still draws {b.Content} as a button of its own");

                    // Beside the name: the + and the new folder.
                    if (bar.Heading != null)
                    {
                        if (!Drawn(bar.PlusShown)) wrong.Add($"{name} has no + beside its name");
                        if (Drawn(bar.FolderShown) != (bar.FolderCommand != null)) wrong.Add($"{name}'s new folder: drawn {Drawn(bar.FolderShown)}, command {bar.FolderCommand != null}");
                    }

                    // In words at its end: the adds, all but the one that adds inside a row.
                    var foot = Descendants<NavigatorFoot>(window).SingleOrDefault(f => f.Head == bar);
                    var words = foot?.Buttons.Where(Drawn).Select(b => b.Content as string ?? "?").ToList() ?? new();
                    var wantedWords = new[] { bar.Role("add")! }.Concat(bar.Variants.OfType<Button>().Where(v => !NavigatorBar.GetRowAdd(v)))
                                                                .Select(b => b.Content as string).ToList();
                    seen.Add($"{name}: {string.Join(", ", words)}");
                    if (!words.SequenceEqual(wantedWords!)) wrong.Add($"{name} ends with [{string.Join(", ", words)}], not [{string.Join(", ", wantedWords)}]");

                    // On the records' rows: each thing the list can do to one, so none of them is lost.
                    var onRows = RowToolsShown(window, bar.List);
                    if (onRows == null)
                    {
                        seen.Add($"  (no record's row drawn in {name})");
                        // The map's cards: no rows, each its own Remove.
                        if (!RowsHaveTheirOwnDelete(window, bar.List)) wrong.Add($"{name} lacks Delete");
                        continue;
                    }
                    rowsMeasured.Add(name);
                    foreach (var (role, there) in new[]
                             {
                                 ("addInside", bar.RowAdd is { } inside && inside.For == null),
                                 ("rename", bar.RenameCommand != null), ("duplicate", bar.DuplicateCommand != null),
                                 ("delete", (bar.DeleteCommand ?? bar.DeleteKeyCommand) != null),
                             })
                        if (there && !onRows.Contains(role)) wrong.Add($"{name}'s rows lack {role} [{string.Join(" ", onRows)}]");
                    if (!onRows.Contains("delete")) wrong.Add($"{name} lacks Delete");
                    if (bar.RenameCommand != null && bar.DuplicateCommand == null) wrong.Add($"{name} has Rename but no Duplicate");
                }
            }
            _out.WriteLine(string.Join("\n", seen));
            _out.WriteLine("rows measured: " + string.Join(", ", rowsMeasured));
            // The control: the lists were really found - the tabs', and the game's places, conversations, scenes and
            // quests under four of them - and their rows measured.
            Assert.True(seen.Count >= 16, $"only {seen.Count} lists found");
            Assert.True(rowsMeasured.Count >= 12, $"only {rowsMeasured.Count} lists' rows measured");
            Assert.Empty(wrong);
        });
    }

    /// <summary>The words that add sit right after the last row, and on the list's bottom edge when the rows do not all
    /// fit - with the last of them never under the words once scrolled to.</summary>
    [Fact]
    public void TheListsEndIsAfterItsLastRowAndAlwaysInSight()
    {
        WindowHarness.Run(window =>
        {
            var vm = Opened(window);
            vm.SelectedTabIndex = TabScenes;
            WindowHarness.Pump();
            window.UpdateLayout();
            WindowHarness.Pump();
            var list = (TreeView)window.FindName("SceneTreeView");
            var foot = BarOver(window, "SceneTreeView").Foot!;
            Rect LastRow() => Where(Descendants<TreeViewItem>(list).OrderBy(r => Where(r, window).Bottom).Last(), window);

            double gap = Where(foot, window).Top - LastRow().Bottom, under = Where(list, window).Bottom - Where(foot, window).Bottom;
            _out.WriteLine($"one scene: {gap:0.#} px after its row, {under:0.#} px of list under it");
            Assert.InRange(gap, -0.5, 8);
            Assert.True(under > 40, "the control: a short list, with room under its last line");

            for (int n = 0; n < 80; n++) vm.AddSceneCommand.Execute(null);
            WindowHarness.Pump(); window.UpdateLayout(); WindowHarness.Pump();
            under = Where(list, window).Bottom - Where(foot, window).Bottom;
            _out.WriteLine($"81 scenes: {under:0.#} px of list under it");
            Assert.InRange(under, -0.5, 8);

            Descendants<ScrollViewer>(list).First().ScrollToEnd();
            WindowHarness.Pump(); window.UpdateLayout(); WindowHarness.Pump();
            _out.WriteLine($"scrolled to the end: last row ends at {LastRow().Bottom:0.#}, the words start at {Where(foot, window).Top:0.#}");
            Assert.True(LastRow().Bottom <= Where(foot, window).Top + 0.5, "the last row is under the words");
        });
    }

    /// <summary>The +'s beside a list's name do what their words do.</summary>
    [Fact]
    public void ThePlusesBesideTheNameAddAndMakeAFolder()
    {
        WindowHarness.Run(window =>
        {
            var vm = Opened(window);
            vm.SelectedTabIndex = TabScenes;
            WindowHarness.Pump();
            window.UpdateLayout();
            var bar = BarOver(window, "SceneTreeView");

            int scenes = vm.Scenes.Count, folders = vm.SceneTree.Tree.OfType<UnitFolderNode>().Count();
            Click((Button)bar.PlusShown!);
            Assert.Equal(scenes + 1, vm.Scenes.Count);
            Click(bar.FolderShown!);
            Assert.Equal(folders + 1, vm.SceneTree.Tree.OfType<UnitFolderNode>().Count());
            Assert.Contains(Loc.T("scenes.addScene"), bar.PlusShown!.ToolTip as string);
            Assert.Contains(Loc.T("navigator.addKeys"), bar.PlusShown!.ToolTip as string);
            Assert.Contains(Loc.T("scenes.unitAddFolder"), bar.FolderShown!.ToolTip as string);

            // More than one thing to add: a menu, with every one of them, and each adds.
            vm.SelectedTabIndex = MainTab.Characters;
            WindowHarness.Pump();
            window.UpdateLayout();
            var plus = (MenuItem)((Menu)BarOver(window, "CharacterTree").PlusShown!).Items[0]!;
            var entries = plus.Items.OfType<MenuItem>().ToList();
            _out.WriteLine("the characters' +: " + string.Join(", ", entries.Select(e => e.Header)));
            Assert.Equal(new[] { Loc.T("characters.addCharacter"), Loc.T("characters.addVoiceCharacter"), Loc.T("characters.addOutfit") },
                         entries.Select(e => e.Header as string));
            int characters = vm.Characters.Count;
            entries[1].Command.Execute(entries[1].CommandParameter);
            Assert.Equal(characters + 1, vm.Characters.Count);
        });
    }

    private static void Click(Button button)
    {
        ((System.Windows.Automation.Provider.IInvokeProvider)new System.Windows.Automation.Peers.ButtonAutomationPeer(button)
            .GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke)!).Invoke();
        WindowHarness.Pump();
    }

    /// <summary>A row's + adds inside that row, whichever is picked: an outfit in its character, not on an outfit's row.</summary>
    [Fact]
    public void ARowsPlusAddsInsideThatRow()
    {
        WindowHarness.Run(window =>
        {
            var vm = Opened(window);
            vm.SelectedTabIndex = MainTab.Characters;
            vm.AddCharacterCommand.Execute(null);
            var one = vm.Characters.Last(c => !c.Model.IsVanillaCharacter && !c.IsPlayer);
            vm.AddCharacterCommand.Execute(null);
            var two = vm.SelectedCharacter!;
            Assert.NotSame(one, two);
            for (int n = 0; n < 4; n++) { WindowHarness.Pump(); window.UpdateLayout(); }
            var tree = (TreeView)window.FindName("CharacterTree");
            RowTools ToolsOf(object record)
            {
                var row = Descendants<TreeViewItem>(tree).First(r => ReferenceEquals(r.DataContext, record));
                var tools = (RowTools)row.Template.FindName("rowTools", row);
                tools.Visibility = Visibility.Visible;
                window.UpdateLayout();
                return tools;
            }
            (int, int) before = (one.Outfits.Count, two.Outfits.Count);
            var plus = ToolsOf(one).Children.OfType<Button>().Single(b => (string)b.Tag == "row:addInside");
            _out.WriteLine("its tip: " + plus.ToolTip);
            Assert.Contains(Loc.T("characters.addOutfit"), plus.ToolTip as string);
            plus.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WindowHarness.Pump();
            Assert.Equal((before.Item1 + 1, before.Item2), (one.Outfits.Count, two.Outfits.Count));

            // Control: an outfit's row has no + - nothing goes in an outfit.
            for (int n = 0; n < 4; n++) { WindowHarness.Pump(); window.UpdateLayout(); }
            Assert.DoesNotContain(ToolsOf(one.Outfits.Last()).Children.OfType<Button>(), b => (string)b.Tag == "row:addInside");

            // And its key, on the row picked.
            vm.PickCharacterRow(two);
            WindowHarness.Pump();
            Assert.True(tree.Focus() || tree.IsKeyboardFocusWithin);
            RealKeys.Press(tree, Key.Insert, ModifierKeys.Shift);
            WindowHarness.Pump();
            Assert.Equal((before.Item1 + 1, before.Item2 + 1), (one.Outfits.Count, two.Outfits.Count));
        });
    }

    [Fact]
    public void EachKeyIsInTheTipOfWhatItDoesAndInTheSearchBoxs()
    {
        WindowHarness.Run(window =>
        {
            var vm = Opened(window);
            vm.SelectedTabIndex = TabScenes;
            WindowHarness.Pump();
            window.UpdateLayout();
            var bar = BarOver(window, "SceneTreeView");
            vm.SelectedScene = vm.Scenes.Single(s => s.Key == "BeachDay");
            WindowHarness.Pump();
            window.UpdateLayout();
            var row = Descendants<TreeViewItem>((DependencyObject)window.FindName("SceneTreeView")).First(r => r.DataContext is UnitLeafNode);
            var tools = (RowTools)row.Template.FindName("rowTools", row);
            tools.Visibility = Visibility.Visible;
            window.UpdateLayout();

            // The search box over the list says every key, when its tip opens.
            var search = Descendants<TextBox>(bar).Single(b => b.IsVisible);
            string before = search.ToolTip as string ?? "";
            OpenTip(search);
            string keysTip = search.ToolTip as string ?? "";
            _out.WriteLine(keysTip);
            Assert.DoesNotContain("F2:", before);   // the control: they come with the opening

            foreach (var (role, keys) in new[] { ("rename", "F2"), ("duplicate", Loc.T("menu.duplicateItem.keys")), ("delete", Loc.T("menu.deleteItem.keys")) })
            {
                var button = tools.Children.OfType<Button>().Single(b => (string)b.Tag == "row:" + role);
                string tip = button.ToolTip as string ?? "";
                _out.WriteLine($"row {role}: '{tip}'");
                Assert.Contains(keys, tip);
                Assert.Contains(keys + ":", keysTip);
            }
            var add = bar.Foot!.Buttons.First();
            _out.WriteLine($"{add.Content}: '{add.ToolTip}'");
            Assert.Contains(Loc.T("navigator.addKeys"), add.ToolTip as string);
            Assert.Contains(Loc.T("navigator.addKeys") + ":", keysTip);

            // A list with no search box: its last line says them.
            vm.SelectedTabIndex = TabQuests;
            WindowHarness.Pump();
            window.UpdateLayout();
            var games = BarOver(window, "VanillaQuestList").Foot!.Buttons.First();
            OpenTip(games);
            _out.WriteLine($"{games.Content}: '{games.ToolTip}'");
            Assert.Contains(Loc.T("menu.deleteItem.keys") + ":", games.ToolTip as string);
        });
    }

    /// <summary>The tip about to open, as WPF asks for it.</summary>
    private static void OpenTip(FrameworkElement on)
    {
        var opening = (ToolTipEventArgs)Activator.CreateInstance(typeof(ToolTipEventArgs), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
                                                                 null, new object[] { true }, null)!;
        on.RaiseEvent(opening);
        WindowHarness.Pump();
    }

    private static void Press(UIElement list, Key key)
    {
        list.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(list), 0, key)
        { RoutedEvent = Keyboard.KeyDownEvent });
        WindowHarness.Pump();
    }

    [Fact]
    public void TheKeysInTheTipsAreTheKeysTheListAnswers()
    {
        WindowHarness.Run(window =>
        {
            var vm = Opened(window);
            vm.SelectedTabIndex = TabScenes;
            WindowHarness.Pump();
            var list = (UIElement)window.FindName("SceneTreeView");

            int before = vm.Scenes.Count;
            Press(list, Key.Insert);
            Assert.Equal(before + 1, vm.Scenes.Count);

            vm.SelectedScene = vm.Scenes.Single(s => s.Key == "BeachDay");
            string? asked = null;
            vm.PromptForText = (_, label, _) => { asked = label; return null; };
            Press(list, Key.F2);
            Assert.Equal(Loc.T("rename.displayName"), asked);

            // The NPCs' list answered no key at all before it had a bar.
            vm.SelectedTabIndex = TabNpcs;
            WindowHarness.Pump();
            vm.SelectedNpc = vm.Npcs.Single();
            WindowHarness.Pump();
            Press((UIElement)window.FindName("NpcTreeView"), Key.Delete);
            Assert.Empty(vm.Npcs);
        });
    }

    [Fact]
    public void TheKeysListedAreOnlyThoseTheListHas()
    {
        WindowHarness.Run(window =>
        {
            var vm = Opened(window);
            vm.SelectedTabIndex = TabQuests;
            WindowHarness.Pump();
            window.UpdateLayout();

            string own = BarOver(window, "QuestTreeView").KeysText();
            string games = BarOver(window, "VanillaQuestList").KeysText();
            _out.WriteLine(own + "\n--\n" + games);

            Assert.Contains(Loc.T("navigator.moreKeys.copyPaste"), own);
            Assert.Contains(Loc.T("navigator.moreKeys.f12"), own);
            Assert.DoesNotContain(Loc.T("navigator.moreKeys.copyPaste"), games);
            Assert.DoesNotContain(Loc.T("navigator.moreKeys.f12"), games);
            Assert.Contains(Loc.T("navigator.moreKeys.undo"), games);
        });
    }
}
