using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.Validation;
using SMSModForge.View.Controls;
using SMSModForge.ViewModel;
using Xunit;
using FX = SMSModForge.Shared.Effects;

namespace SMSModForge.Tests;

/// <summary>Effects that play together (2.0.0, the FX tab): who plays with whom, what a pack keeps, what the checks say.</summary>
public sealed class EffectsTogetherTests
{
    private static EffectViewModel[] Four() => new[] { "a", "b", "c", "d" }
        .Select(k => new EffectViewModel(new EffectDef { Key = k, DisplayName = k.ToUpperInvariant() })).ToArray();

    private static string With(EffectViewModel[] all, EffectViewModel of)
    {
        var box = new EffectPartners(() => all);
        box.Refresh(of);
        return string.Concat(box.Rows.Select(r => r.Effect.Key));
    }

    [Fact]
    public void ItGoesBothWays_OthersJoin_AndOneLeftAloneIsAlone()
    {
        var e = Four();
        EffectPartners.Join(e, e[0], e[1]);
        Assert.Equal(("b", "a", "", ""), (With(e, e[0]), With(e, e[1]), With(e, e[2]), With(e, e[3])));
        // Two pairs made one: each of the four plays with the other three.
        EffectPartners.Join(e, e[2], e[3]);
        Assert.Equal(("b", "d"), (With(e, e[0]), With(e, e[2])));   // control: two pairs until then
        EffectPartners.Join(e, e[0], e[3]);
        Assert.Equal(("bcd", "acd", "abd", "abc"), (With(e, e[0]), With(e, e[1]), With(e, e[2]), With(e, e[3])));
        EffectPartners.Part(e, e[1]);
        Assert.Equal(("cd", "", "ad", "ac"), (With(e, e[0]), With(e, e[1]), With(e, e[2]), With(e, e[3])));
        EffectPartners.Part(e, e[2]);
        EffectPartners.Part(e, e[3]);
        Assert.All(e, x => Assert.Null(x.Model.Together));
    }

    /// <summary>One that changes the game's is the game's to play: it is offered to none, and leaves those it played with.</summary>
    [Fact]
    public void OneThatChangesTheGamesPlaysWithNone()
    {
        var e = Four();
        foreach (var x in e) x.Model.Template = FX.VanillaPrefix + "campfire";
        EffectPartners.Join(e, e[0], e[1]);
        var box = new EffectPartners(() => e);
        box.Refresh(e[2]);
        Assert.Equal("abd", string.Concat(box.Options.Select(o => o.Key)));   // control: all of them
        e[0].ChangesGame = true;
        box.Refresh(e[2]);
        Assert.Equal("bd", string.Concat(box.Options.Select(o => o.Key)));
        Assert.Equal("", With(e, e[1]));
        Assert.Null(e[0].Model.Together);
        box.Refresh(e[0]);
        Assert.False(box.Any || box.CanAdd);
    }

    [Fact]
    public void ThePackKeepsIt_AndOneWithoutItWritesNothing()
    {
        string dir = Path.Combine(Path.GetTempPath(), "smsmodforge-together-" + Guid.NewGuid().ToString("N"));
        try
        {
            var pack = PackRepository.CreateEmpty("together.pack");
            pack.Effects.Add(new EffectDef { Key = "a", Together = "group1" });
            pack.Effects.Add(new EffectDef { Key = "b", Together = "group1" });
            pack.Effects.Add(new EffectDef { Key = "c" });
            PackRepository.Save(pack, dir);
            string json = string.Concat(Directory.GetFiles(dir, "*.json").Select(File.ReadAllText));
            Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(json, "\"" + FX.TogetherField + "\"").Count);
            var back = PackRepository.Load(dir);
            Assert.Equal(new[] { "group1", "group1", null }, back.Effects.Select(x => x.Together));
        }
        finally { Directory.Delete(dir, true); }
    }

    /// <summary>"Nothing plays this effect" is not said of one that plays with one that is played - by an action, a scene or its
    /// own rule. Control: said of each while they are apart.</summary>
    [Fact]
    public void OnePlayedWithAnotherIsPlayed()
    {
        string[] Never(string? word, string how)
        {
            var pack = PackRepository.CreateEmpty("together.pack");
            pack.Effects.Add(new EffectDef { Key = "a", Together = word });
            pack.Effects.Add(new EffectDef { Key = "b", Together = word });
            if (how == "scene") pack.Scenes.Add(new SceneDef { Key = "s", Effect = "a" });
            if (how == "rule") pack.Effects[0].PlayWhen = FX.WhileTrue;
            if (how == "action")
                pack.IntegrationRules.Add(new UpdateRuleDef { Key = "r", Actions = { new NodeActionDef { Type = NodeActionTypes.PlayEffect, Params = { [FX.EffectParam] = "a" } } } });
            return PackValidator.Validate(pack, "").Where(i => i.Code == "effect.neverPlayed").Select(i => i.Where).ToArray();
        }
        Assert.Equal(2, Never("group1", "nothing").Length);
        foreach (string how in new[] { "action", "scene", "rule" })
        {
            Assert.Equal(new[] { "effects[b]" }, Never(null, how));
            Assert.Empty(Never("group1", how));
        }
    }
}

/// <summary>The same on the tab itself, in both looks, and in its preview.</summary>
[Trait("Speed", "Slow")]   // builds a real window
public sealed class EffectsTogetherTabTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-togethertab-" + Guid.NewGuid().ToString("N"));
    public EffectsTogetherTabTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    private static IEnumerable<T> Under<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t) yield return t;
            foreach (var d in Under<T>(c)) yield return d;
        }
    }

    private static void Settle(Window window) { window.UpdateLayout(); WindowHarness.Pump(); window.UpdateLayout(); }

    private static void Shot(Window window, string name)
    {
        string? dir = Environment.GetEnvironmentVariable("SMSMODFORGE_SHOT_DIR");
        if (string.IsNullOrWhiteSpace(dir)) return;
        Directory.CreateDirectory(dir);
        var root = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
        var bmp = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(root);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bmp));
        using var f = File.Create(Path.Combine(dir, name + ".png"));
        png.Save(f);
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Neon")]
    public void AddOne_BothShowIt_ThePreviewPlaysBoth_AndTheButtonPartsThem(string theme)
    {
        var pack = PackRepository.CreateEmpty("together.pack");
        pack.Effects.Add(new EffectDef { Key = "fire", DisplayName = "Fire", Template = FX.ForgePrefix + "rising" });
        pack.Effects.Add(new EffectDef { Key = "sparks", DisplayName = "Sparks", Template = FX.ForgePrefix + "drifting" });
        pack.Effects.Add(new EffectDef { Key = "snow", DisplayName = "Snow", Template = FX.ForgePrefix + "falling" });
        PackRepository.Save(pack, _dir);
        WindowHarness.Run(window =>
        {
            var before = ThemeManager.Current;
            try
            {
                ThemeManager.Apply(ThemeManager.All.First(t => t.Name == theme));
                var vm = (MainViewModel)window.DataContext;
                vm.OpenPackFromPath(_dir);
                vm.SelectedTabIndex = MainTab.Fx;
                vm.SelectedEffect = vm.Effects.Single(e => e.Key == "fire");
                Settle(window);
                var box = (GroupBox)window.FindName("EffectTogetherBox");
                var add = (ComboBox)window.FindName("EffectTogetherAdd");
                var preview = (EffectPreview)window.FindName("EffectPreviewControl");
                var tick = (CheckBox)window.FindName("EffectTogetherInPreview");
                Assert.True(box.IsVisible && add.IsVisible);
                Assert.False(tick.IsVisible);
                Assert.Empty(preview.Partners);
                Assert.Equal(new[] { "Snow", "Sparks" }, add.Items.Cast<EffectViewModel>().Select(e => e.Display));

                add.SelectedItem = vm.Effects.Single(e => e.Key == "sparks");
                Settle(window);
                Assert.Null(add.SelectedItem);
                Assert.Equal(new[] { "Snow" }, add.Items.Cast<EffectViewModel>().Select(e => e.Display));
                Assert.NotNull(vm.Pack.Effects[0].Together);
                Assert.Equal(vm.Pack.Effects[0].Together, vm.Pack.Effects[1].Together);
                Assert.Null(vm.Pack.Effects[2].Together);
                Assert.Single(preview.Partners);
                Assert.True(preview.Partners[0].Alive > 0, "the preview plays the other one");
                Assert.True(preview.Partners[0].ActualWidth > 100 && Math.Abs(preview.Partners[0].ActualWidth - preview.ActualWidth) < 0.5);
                Assert.True(tick.IsVisible);
                box.BringIntoView();
                Settle(window);
                Shot(window, "together-" + theme);

                tick.IsChecked = false;
                Settle(window);
                Assert.Empty(preview.Partners);
                tick.IsChecked = true;

                // From the other side, by the link.
                var link = Under<TextBlock>(box).SelectMany(t => t.Inlines.OfType<Hyperlink>()).Single();
                link.RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent, link));
                Settle(window);
                Assert.Equal("sparks", vm.SelectedEffect!.Key);
                Assert.Equal(new[] { "fire" }, vm.EffectPartners.Rows.Select(r => r.Effect.Key));

                // A copy of it plays alone; deleting one leaves the other alone.
                vm.DuplicateItemCommand.Execute(null);
                Settle(window);
                Assert.Equal(4, vm.Pack.Effects.Count);
                Assert.Null(vm.SelectedEffect!.Together);
                vm.SelectedEffect = vm.Effects.Single(e => e.Key == "sparks");
                Settle(window);
                var part = Under<Button>(box).Single(b => b.Command == vm.EffectPartners.Rows[0].RemoveCommand);
                part.Command.Execute(null);
                Settle(window);
                Assert.Empty(vm.EffectPartners.Rows);
                Assert.All(vm.Pack.Effects, e => Assert.Null(e.Together));
            }
            finally { ThemeManager.Apply(before); }
        });
    }

    /// <summary>Two that run their course, one shorter, start again together once the longer is over. Control: the shorter one by
    /// itself has started again by then.</summary>
    [Fact]
    public void InThePreviewTheyStartAgainTogether()
    {
        WindowHarness.Run(_ =>
        {
            static EffectDef Words(float seconds) => new() { Key = "w", Template = FX.ForgePrefix + "popup", Seconds = seconds };
            var points = new EffectDef { Key = "p", Template = FX.ForgePrefix + "points", FloatSeconds = 2, TravelSeconds = 1 };
            EffectPreview Make(params EffectDef[] with)
            {
                var p = new EffectPreview { Width = 320, Height = 180, Effect = points, With = with };
                p.Measure(new Size(320, 180));
                p.Arrange(new Rect(0, 0, 320, 180));
                return p;
            }
            // The points alone last 3 s and come again after 3.8; with words of 6 s they wait for them.
            int OutAt(EffectPreview p, double seconds)
            {
                for (int i = 0; i < (int)Math.Round(seconds * 60); i++) p.Step(1 / 60.0);
                return p.Alive;
            }
            var alone = Make();
            var together = Make(Words(1));
            var longer = Make(Words(6));
            // 1.2 s have been played already (the preview's still moment); at 4.4 s the first two are at their second go.
            Assert.True(OutAt(alone, 3.2) > 0);
            Assert.True(OutAt(together, 3.2) > 0);
            Assert.Equal(0, OutAt(longer, 3.2));
            Assert.True(OutAt(longer, 3.2) > 0, "at 7.6 s the words are over too, and both are at it again");
        });
    }
}
