using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.ViewModel;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// The buttons under a list of conditions or actions (2.0.0): in a narrow column Copy all, Paste and Overwrite go on a
/// line of their own. They were on one line with the adds, and at a window 1180 wide the Dialogues tab cut them off.
/// </summary>
[Trait("Speed", "Slow")]
public class ListFootersTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("smsmf-footers-").FullName;

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    [Theory]
    [InlineData("Light")]
    [InlineData("Neon")]
    public void InANarrowDialogue_NoButtonUnderTheStartConditionsIsCutOff(string theme)
    {
        var pack = PackRepository.CreateEmpty("footers");
        pack.Dialogues.Add(new DialogueDef { Key = "talk", DisplayName = "Talk" });
        PackRepository.Save(pack, _dir);
        WindowHarness.Run(window =>
        {
            var before = ThemeManager.Current;
            var (width, height) = (window.Width, window.Height);
            try
            {
                ThemeManager.Apply(ThemeManager.All.First(t => t.Name == theme));
                window.Width = 1180;
                window.Height = 900;
                var vm = (MainViewModel)window.DataContext;
                vm.OpenPackFromPath(_dir);
                vm.SelectedTabIndex = MainTab.Dialogues;
                vm.SelectedDialogue = vm.Dialogues.Single();
                vm.SelectedDialogue!.StartOpen = true;
                window.UpdateLayout();
                WindowHarness.Pump();
                window.UpdateLayout();

                var box = (GroupBox)window.FindName("DialogueStartBox");
                var foot = Under<WrapPanel>(box).Single(p => p.Children.OfType<Button>().Any(b => Equals(b.Content, Localization.Loc.T("dialogues.addDialogueStartCondition"))));
                var buttons = Under<Button>(foot).ToList();
                Assert.Equal(5, buttons.Count);
                // The check would pass on a column wide enough for one line: here it is not.
                double oneLine = foot.Children.OfType<FrameworkElement>().Sum(c => c.DesiredSize.Width);
                Assert.True(oneLine > foot.ActualWidth || foot.ActualHeight < buttons[0].ActualHeight * 1.5, "the buttons went under each other with room for one line");
                foreach (var b in buttons)
                {
                    var at = b.TransformToAncestor(box).TransformBounds(new Rect(b.RenderSize));
                    Assert.True(at.Right <= box.ActualWidth + 0.5, $"'{b.Content}' ends at {at.Right:0} in a box {box.ActualWidth:0} wide ({theme})");
                    Assert.True(VisualTreeHelper.GetClip(b) == null && LayoutInformation.GetLayoutClip(b) == null, $"'{b.Content}' is cut off ({theme})");
                }
                Assert.True(oneLine > box.ActualWidth, $"the column is {box.ActualWidth:0} wide and one line takes {oneLine:0}: this no longer tests anything");
            }
            finally { ThemeManager.Apply(before); window.Width = width; window.Height = height; }
        });
    }

    private static IEnumerable<T> Under<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t) yield return t;
            foreach (var d in Under<T>(c)) yield return d;
        }
    }
}
