using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SMSModForge.Model;
using SMSModForge.View.Controls;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// An action's and a condition's row on screen (2.0.0): its sentence over it with the values standing out, the rest
/// folding away under it, and what opens it again. With SMSMODFORGE_ROW_SHOTS set to a folder it keeps a picture there.
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class RowSentencesOnScreenTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-sentences-" + Guid.NewGuid().ToString("N"));

    public RowSentencesOnScreenTests(ITestOutputHelper o) { _out = o; Directory.CreateDirectory(_dir); }
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        int n = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var deeper in Descendants<T>(child)) yield return deeper;
        }
    }

    private static NodeActionDef Act(string type, params string[] pairs)
    {
        var a = new NodeActionDef { Type = type };
        for (int i = 0; i < pairs.Length; i += 2) a.Params[pairs[i]] = pairs[i + 1];
        return a;
    }

    private static NodeConditionDef If(string type, params string[] pairs)
    {
        var c = new NodeConditionDef { Type = type };
        for (int i = 0; i < pairs.Length; i += 2) c.Params[pairs[i]] = pairs[i + 1];
        return c;
    }

    private static ModPack Pack()
    {
        var pack = PackRepository.CreateEmpty("sentences.pack");
        pack.Variables.Add(new PackVariableDef { Name = "coins", Type = PackVariableType.Int, DefaultValue = "0" });
        var dana = new CharacterDef { Key = "dana", DisplayName = "Dana Vale" };
        dana.Outfits.Add(new OutfitDef { Key = "day", GameObjectName = "DanaDay" });
        pack.Characters.Add(dana);
        pack.Places.Add(new PlaceDef { Key = "lighthouse", DisplayName = "The Lighthouse" });
        var rule = new UpdateRuleDef { Key = "evening" };
        rule.Conditions.Add(If(NodeConditionTypes.LevelActive, "level", "place:lighthouse"));
        rule.Conditions.Add(new NodeConditionDef
        {
            Type = NodeConditionTypes.GroupAny,
            Conditions = new()
            {
                If(NodeConditionTypes.Day, "look", "weekday", "days", "Monday,Friday"),
                If(NodeConditionTypes.VariableCompare, "name", "coins", "comparison", "greater or equal", "value", "10"),
            },
        });
        var wait = Act(NodeActionTypes.Wait, "seconds", "2");
        wait.OnlyIf.Add(If(NodeConditionTypes.VariableCompare, "name", "coins", "value", "5"));
        rule.Actions.Add(Act(NodeActionTypes.Animate, "kind", "Character", "target", "dana", "animation", "hop"));
        rule.Actions.Add(Act(NodeActionTypes.CameraControls, "move", "zoom", "percent", "150", "once", "false"));
        rule.Actions.Add(wait);
        rule.Actions.Add(Act(NodeActionTypes.SetVariable, "name", "coins", "value", "20"));
        pack.IntegrationRules.Add(rule);
        return pack;
    }

    [Fact]
    public void Each_row_says_its_sentence_folds_under_it_and_opens_for_what_is_to_be_shown()
    {
        WindowHarness.Run(window =>
        {
            PackRepository.Save(Pack(), _dir);
            var vm = (MainViewModel)window.DataContext;
            vm.OpenPackFromPath(_dir);
            ((TabControl)window.FindName("MainTabs")).SelectedIndex = MainTab.Integration;
            vm.SelectedIntegrationRule = vm.IntegrationRules.Single();
            WindowHarness.Pump();
            WindowHarness.Idle();
            var rule = vm.SelectedIntegrationRule!;

            RowSentence Heading(object row) => Assert.Single(Descendants<RowSentence>(window), s => ReferenceEquals(s.DataContext, row));
            Expander Fold(object row) => Assert.Single(Descendants<Expander>(window), x => ReferenceEquals(x.DataContext, row));
            string Text(TextBlock t) => new TextRange(t.ContentStart, t.ContentEnd).Text;
            // What a row has under its sentence: its type's box, or a group's.
            bool Open(object row) => Descendants<ComboBox>(Fold(row)).Any(c => c.IsVisible && c.ActualHeight > 0 && ReferenceEquals(c.DataContext, row));

            // ── Said, each over its row, the values in letters of their own ──
            Assert.Equal("The player is in The Lighthouse", Text(Heading(rule.Conditions[0])));
            Assert.Equal("Today is Monday or Friday or coins is at least 10", Text(Heading(rule.Conditions[1])));
            Assert.Equal("Animate Dana Vale: Hop", Text(Heading(rule.Actions[0])));
            Assert.Equal("Camera: Zoom, 150%, until it is cleared", Text(Heading(rule.Actions[1])));
            Assert.Equal("Wait 2 s, only if coins is 5", Text(Heading(rule.Actions[2])));
            foreach (var row in rule.Actions) Assert.True(Heading(row).ActualHeight > 10 && Open(row));
            // Every sentence of one line is as tall, whatever its words: in EX one was 14.4 px or 16.6, the same one
            // either from one layout to the next, and the page moved under the author (found by the walk over every control).
            Assert.Single(rule.Actions.Select(a => Math.Round(Heading(a).ActualHeight, 1)).Append(Math.Round(Heading(rule.Conditions[0]).ActualHeight, 1)).Distinct());
            Assert.InRange(Heading(rule.Actions[0]).ActualHeight, Heading(rule.Actions[0]).FontSize * 1.3, Heading(rule.Actions[0]).FontSize * 1.5);
            var runs = Heading(rule.Actions[0]).Inlines.OfType<Run>().ToList();
            var value = runs.Single(r => r.Text == "Dana Vale");
            var around = runs.Single(r => r.Text == "Animate ");
            Assert.True(value.FontWeight.ToOpenTypeWeight() > around.FontWeight.ToOpenTypeWeight());
            Assert.NotEqual(((SolidColorBrush)around.Foreground).Color, ((SolidColorBrush)value.Foreground).Color);
            Picture(window, "open");
            Fold(rule.Actions[0]).BringIntoView(new Rect(0, 0, 10, 560));
            WindowHarness.Pump(); WindowHarness.Idle();
            Picture(window, "actions");

            // ── Said again as it is edited ──
            rule.Actions[3].SetParam("value", "30");
            WindowHarness.Pump(); WindowHarness.Idle();
            Assert.Equal("Set coins to 30", Text(Heading(rule.Actions[3])));
            vm.Characters.Single(c => c.Model.Key == "dana").Model.DisplayName = "Dana Moor";
            ((TabControl)window.FindName("MainTabs")).SelectedIndex = MainTab.Characters;
            WindowHarness.Pump(); WindowHarness.Idle();
            ((TabControl)window.FindName("MainTabs")).SelectedIndex = MainTab.Integration;
            WindowHarness.Pump(); WindowHarness.Idle();
            Assert.Equal("Animate Dana Moor: Hop", Text(Heading(rule.Actions[0])));

            // ── Folded by a press on it; the buttons beside it stay ──
            int deep = vm.Undo.Depth;
            double tall = Fold(rule.Actions[1]).ActualHeight;
            Assert.Single(Descendants<ToggleButton>(Fold(rule.Actions[1])), t => ReferenceEquals(t.TemplatedParent, Fold(rule.Actions[1]))).IsChecked = false;
            WindowHarness.Pump(); WindowHarness.Idle();
            Assert.False(rule.Actions[1].IsOpen);
            Assert.False(Open(rule.Actions[1]));
            Assert.True(Open(rule.Actions[0]));                          // the control: the one beside it
            Assert.True(Fold(rule.Actions[1]).ActualHeight < tall / 2);
            Assert.Equal(2, Descendants<Button>((DependencyObject)VisualTreeHelper.GetParent(Fold(rule.Actions[1])))
                                .Count(b => b.IsVisible && b.Width == 22 && ReferenceEquals(b.DataContext, rule.Actions[1])));
            Assert.Equal(deep, vm.Undo.Depth);

            // ── The whole list, and nothing but that list ──
            RowFold.FoldListOf(Fold(rule.Actions[1]));
            WindowHarness.Pump(); WindowHarness.Idle();
            Assert.All(rule.Actions, a => Assert.False(Open(a)));
            Assert.All(rule.Conditions, c => Assert.True(Open(c)));
            Fold(rule.Actions[3]).BringIntoView();
            WindowHarness.Pump(); WindowHarness.Idle();
            Picture(window, "folded");

            // ── Opened by what is about to be shown in it ──
            RowFold.Open(Fold(rule.Actions[2]));
            WindowHarness.Pump(); WindowHarness.Idle();
            Assert.True(Open(rule.Actions[2]));
            Assert.False(Open(rule.Actions[0]));
        });
    }

    private void Picture(Window window, string name)
    {
        string? folder = Environment.GetEnvironmentVariable("SMSMODFORGE_ROW_SHOTS");
        if (string.IsNullOrEmpty(folder)) return;
        window.UpdateLayout();
        var bmp = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(window);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bmp));
        Directory.CreateDirectory(folder);
        using var file = File.Create(Path.Combine(folder, (Environment.GetEnvironmentVariable("SMSMODFORGE_TEST_THEME") ?? "Light") + "-" + name + ".png"));
        png.Save(file);
    }
}
