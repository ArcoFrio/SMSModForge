using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using SMSModForge.Localization;
using SMSModForge.Model;
using SMSModForge.View.Controls;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// - Character and - Outfit greyed for what the game owns (the author, 1.6.3):
/// its own characters, the player, and its own busts - never an outfit the
/// pack added to one of them. Measured on the buttons as drawn.
/// <para/>
/// And the red X on a row, and Del, take what the row is (Arco's visual round
/// 2): a character's row the character, an outfit's the outfit.
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class CharacterRemoveButtonsTests
{
    private readonly ITestOutputHelper _out;
    public CharacterRemoveButtonsTests(ITestOutputHelper o) => _out = o;

    [Fact]
    public void OnlyWhatThePackOwnsCanBeRemoved()
    {
        WindowHarness.Run(window =>
        {
            var vm = (MainViewModel)window.DataContext;
            var tabs = (TabControl)window.FindName("MainTabs");
            for (int i = 0; i < tabs.Items.Count; i++)
                if (tabs.Items[i] is TabItem t && (t.Header as string) == "Characters") { tabs.SelectedIndex = i; break; }
            WindowHarness.Pump();

            // What a row's red X and Del run, for a row of each kind.
            var (removeCharacter, removeOutfit) = (vm.RemoveCharacterCommand, vm.RemoveOutfitCommand);
            void Settle() { CommandManager.InvalidateRequerySuggested(); WindowHarness.Pump(); }

            // One of the game's characters, on one of its own busts.
            var theirs = vm.Characters.First(c => c.Model.IsVanillaCharacter && c.Outfits.Any(o => o.IsVanillaBust));
            vm.SelectedCharacter = theirs;
            vm.SelectedOutfit = theirs.Outfits.First(o => o.IsVanillaBust);
            Settle();
            _out.WriteLine($"{theirs.Key}, the game's bust: - Character {removeCharacter.CanExecute(null)}, - Outfit {removeOutfit.CanExecute(null)}");
            Assert.False(removeCharacter.CanExecute(null));
            Assert.False(removeOutfit.CanExecute(null));

            // An outfit the pack added to them: that one is the pack's.
            var added = theirs.AddOutfit();
            vm.SelectedOutfit = added;
            Settle();
            _out.WriteLine($"{theirs.Key}, an added bust: - Character {removeCharacter.CanExecute(null)}, - Outfit {removeOutfit.CanExecute(null)}");
            Assert.False(removeCharacter.CanExecute(null));
            Assert.True(removeOutfit.CanExecute(null));

            // The player.
            var player = vm.Characters.First(c => c.IsPlayer);
            vm.SelectedCharacter = player;
            Settle();
            Assert.False(removeCharacter.CanExecute(null));

            // A character of the pack's own: both.
            vm.AddCharacterCommand.Execute(null);
            var mine = vm.Characters.Last(c => !c.Model.IsVanillaCharacter && !c.IsPlayer);
            vm.SelectedCharacter = mine;
            vm.SelectedOutfit = mine.Outfits.FirstOrDefault() ?? mine.AddOutfit();
            Settle();
            _out.WriteLine($"{mine.Key}: - Character {removeCharacter.CanExecute(null)}, - Outfit {removeOutfit.CanExecute(null)}");
            Assert.True(removeCharacter.CanExecute(null));
            Assert.True(removeOutfit.CanExecute(null));
        });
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

    [Fact]
    public void ARowsRedXAndDel_TakeWhatTheRowIs()
    {
        WindowHarness.Run(window =>
        {
            var vm = (MainViewModel)window.DataContext;
            var tabs = (TabControl)window.FindName("MainTabs");
            for (int i = 0; i < tabs.Items.Count; i++)
                if (tabs.Items[i] is TabItem t && (t.Header as string) == "Characters") { tabs.SelectedIndex = i; break; }
            WindowHarness.Pump();
            var tree = (TreeView)window.FindName("CharacterTree");

            CharacterViewModel Mine()
            {
                vm.AddCharacterCommand.Execute(null);
                var made = vm.Characters.Last(c => !c.Model.IsVanillaCharacter && !c.IsPlayer);
                while (made.Outfits.Count < 2) made.AddOutfit();
                return made;
            }
            // The row drawn for a record, picked as a click picks it.
            TreeViewItem Row(CharacterViewModel character, object record)
            {
                vm.SelectedCharacter = character;
                vm.SelectedOutfit = character.Outfits.First();
                for (int i = 0; i < 5; i++) { WindowHarness.Pump(); window.UpdateLayout(); }
                var row = Descendants<TreeViewItem>(tree).First(r => ReferenceEquals(r.DataContext, record));
                row.IsSelected = true;
                WindowHarness.Pump();
                return row;
            }
            void Click(TreeViewItem row)
            {
                var tools = (RowTools)row.Template.FindName("rowTools", row);
                tools.Visibility = Visibility.Visible;
                window.UpdateLayout();
                var x = tools.Children.OfType<Button>().Single(b => (string)b.Tag == "row:delete" && b.IsVisible);
                _out.WriteLine($"the X's tip: {x.ToolTip}");
                x.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                WindowHarness.Pump();
            }

            // An outfit's X: that outfit goes, its character stays.
            var first = Mine();
            var second = first.Outfits[1];
            Click(Row(first, second));
            _out.WriteLine($"{first.Key} after an outfit's X: {first.Outfits.Count} outfits, kept {vm.Characters.Contains(first)}");
            Assert.Contains(first, vm.Characters);
            Assert.DoesNotContain(second, first.Outfits);

            // A character's X: the character goes.
            Click(Row(first, first));
            Assert.DoesNotContain(first, vm.Characters);

            // Del on a character's row: the character goes - not the bust they enter in, which their row shows.
            var other = Mine();
            int outfits = other.Outfits.Count;
            Row(other, other);
            _out.WriteLine($"{other.Key}'s row picked: showing {vm.SelectedOutfit?.Key}");
            tree.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(tree), 0, Key.Delete)
            { RoutedEvent = Keyboard.KeyDownEvent });
            WindowHarness.Pump();
            _out.WriteLine($"after Del: kept {vm.Characters.Contains(other)}, {other.Outfits.Count} of {outfits} outfits");
            Assert.DoesNotContain(other, vm.Characters);
            Assert.Equal(outfits, other.Outfits.Count);
        });
    }
}
