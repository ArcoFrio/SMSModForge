using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SMSModForge.Model;
using SMSModForge.View.Controls;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;
using FX = SMSModForge.Shared.Effects;

namespace SMSModForge.Tests;

/// <summary>
/// The game's own effects on the FX tab, in the drawn window (2.0.0, Arco's visual round 2): the list under the pack's, the
/// card beside it, the effect its button makes, and the way back to the game's own. In both looks. With
/// SMSMODFORGE_SHOT_DIR set, pictures of each to look at.
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class GameEffectTabTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-gamefx-" + Guid.NewGuid().ToString("N"));

    public GameEffectTabTests(ITestOutputHelper o) { _out = o; Directory.CreateDirectory(_dir); }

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

    /// <summary>The search box answers a moment after the typing stops.</summary>
    private static void Wait(int ms)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms) { WindowHarness.Pump(); System.Threading.Thread.Sleep(10); }
    }

    private static void Shot(Window window, string name)
    {
        string? dir = Environment.GetEnvironmentVariable("SMSMODFORGE_SHOT_DIR");
        if (string.IsNullOrWhiteSpace(dir)) return;
        Directory.CreateDirectory(dir);
        foreach (var p in Under<EffectPreview>(window).Where(p => p.IsVisible)) { p.ShowAt(4); p.UpdateLayout(); }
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
    public void PickOne_SeeIt_ChangeIt_AndTheGamesIsBackWhenItGoes(string theme)
    {
        var pack = PackRepository.CreateEmpty("gamefx.pack");
        pack.Effects.Add(new EffectDef { Key = "mine", DisplayName = "Mine", Template = FX.VanillaPrefix + "campfire" });
        PackRepository.Save(pack, _dir);
        WindowHarness.Run(window =>
        {
            var before = Services.ThemeManager.Current;
            try
            {
                Services.ThemeManager.Apply(Services.ThemeManager.All.First(t => t.Name == theme));
                var vm = (MainViewModel)window.DataContext;
                window.Width = 1600; window.Height = 1000;
                vm.OpenPackFromPath(_dir);
                var opening = System.Diagnostics.Stopwatch.StartNew();
                int known = VanillaEffects.All.Count;
                _out.WriteLine($"{theme}: {known} effects read in {opening.ElapsedMilliseconds} ms");
                vm.SelectedTabIndex = MainTab.Fx;
                Settle(window);
                _out.WriteLine($"{theme}: the tab opened in {opening.ElapsedMilliseconds} ms");

                T Named<T>(string name) where T : FrameworkElement => (T)window.FindName(name);
                var list = Named<ListBox>("GameEffectListBox");
                var card = Named<FrameworkElement>("GameEffectCard");
                var changes = Named<FrameworkElement>("ChangedGameEffectBox");
                var picker = Named<ComboBox>("EffectTemplateBox");

                // Drawn: rows under headings, and only as many made as there is room for.
                int made = Under<ListBoxItem>(list).Count(i => i.IsVisible);
                _out.WriteLine($"{theme}: {list.Items.Count} effects, {made} rows made, the list {list.ActualWidth:0} x {list.ActualHeight:0}");
                Assert.True(list.Items.Count > 300);
                Assert.InRange(made, 3, 80);
                Assert.Equal("mine", vm.SelectedEffect?.Key);
                Assert.False(card.IsVisible);
                Assert.False(changes.IsVisible);        // control: one that plays a copy changes nothing
                Assert.True(picker.IsVisible);

                // Narrowed by typing in its own box; the pack's list stays as it is.
                var search = Under<TextBox>(Named<FrameworkElement>("GameEffectSearch")).First();
                search.Text = "club";
                Wait(400);
                Settle(window);
                Assert.InRange(list.Items.Count, 1, 12);
                Assert.Equal(1, vm.Effects.Count);

                // Picked: its card takes the pane, playing it over its own level; the pack's record and its row let go.
                var row = vm.GameEffects.Rows.First(r => r.Where == "Club" && r.TemplateId.StartsWith(FX.GamePrefix, StringComparison.Ordinal));
                list.SelectedItem = row;
                Settle(window);
                Assert.True(card.IsVisible && card.ActualHeight > 100);
                Assert.Null(vm.SelectedEffect);
                Assert.False(Named<FrameworkElement>("EffectUsesBox").IsVisible);
                var preview = Named<EffectPreview>("GameEffectPreview");
                preview.ShowAt(6);
                Assert.True(preview.Alive > 0, "the card's preview plays nothing");
                Shot(window, $"gamefx-card-{theme}");
                Assert.Empty(vm.Pack.Effects.Where(e => e.ChangesGame));   // looking changes nothing

                // The button makes the effect that changes it, and its record takes the pane.
                var button = Named<Button>("ChangeGameEffectButton");
                button.Command.Execute(button.CommandParameter);
                Settle(window);
                var def = Assert.Single(vm.Pack.Effects, e => e.ChangesGame);
                Assert.Equal(row.TemplateId, def.Template);
                Assert.Equal(row.NameAndPlace, def.DisplayName);
                Assert.Same(def, vm.SelectedEffect?.Model);
                Assert.False(card.IsVisible);
                Assert.True(changes.IsVisible);
                Assert.Contains(Under<TextBlock>(changes), t => t.Text == row.NameAndPlace);
                Assert.Contains(Under<TextBlock>(changes), t => t.Text == row.Path);
                Assert.False(picker.IsVisible);                         // nothing copies this one
                Assert.DoesNotContain(def.Key, vm.EffectKeyOptions);    // the game plays it, an action does not
                Assert.Contains("mine", vm.EffectKeyOptions);
                Assert.Same(row, list.SelectedItem);
                Assert.Contains(Under<TextBlock>(list), t => t.IsVisible && t.Text.Contains(def.DisplayName));
                Shot(window, $"gamefx-record-{theme}");

                // Elsewhere and back by the row: to the effect that changes it.
                vm.SelectedEffect = vm.Effects.First(e => e.Key == "mine");
                Settle(window);
                Assert.Null(list.SelectedItem);
                list.SelectedItem = row;
                Settle(window);
                Assert.Same(def, vm.SelectedEffect?.Model);

                // Saved, it is all in the manifest, and read back the same.
                PackRepository.Save(vm.Pack, _dir);
                var again = PackRepository.Load(_dir).Effects.Single(e => e.ChangesGame);
                Assert.Equal(row.TemplateId, again.Template);

                // Removed: the game's own again, and a click brings its card.
                vm.RemoveEffectCommand.Execute(null);
                Settle(window);
                Assert.False(row.IsChanged);
                Assert.Null(list.SelectedItem);
                list.SelectedItem = row;
                Settle(window);
                Assert.True(card.IsVisible);

                // One of the two flashes: only its colour is there to set, and only where the game has it.
                search.Text = "";
                Wait(400);
                var flash = vm.GameEffects.Rows.First(r => r.TemplateId == FX.PinkFlash);
                list.SelectedItem = flash;
                Settle(window);
                button.Command.Execute(null);
                Settle(window);
                Assert.True(vm.SelectedEffect!.ShowColor);
                Assert.True(picker.IsVisible);
                vm.SelectedEffect.ChangesGame = false;
                Settle(window);
                Assert.False(vm.SelectedEffect!.ShowColor);             // played as it is, there is nothing to set
                Assert.False(flash.IsChanged);
                typeof(MainViewModel).GetMethod("MarkSaved", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(vm, null);
            }
            finally { Services.ThemeManager.Apply(before); }
        });
    }

    /// <summary>A wide effect stays in the preview's frame: until 2.0.0 was finished the club's lights were drawn over the
    /// record around it, the game's systems being visuals of their own that no drawing clip cut.</summary>
    [Fact]
    public void NothingIsDrawnOutsideThePreview()
    {
        WindowHarness.Run(_ =>
        {
            int Outside(bool cut)
            {
                var p = new EffectPreview { Width = 160, Height = 90, Effect = new EffectDef { Key = "a", Template = FX.VanillaPrefix + "lightOrbs", ChangesGame = true } };
                if (!cut) p.ClipToBounds = false;
                var around = new Canvas { Width = 400, Height = 300 };
                Canvas.SetLeft(p, 120);
                Canvas.SetTop(p, 105);
                around.Children.Add(p);
                around.Measure(new Size(400, 300));
                around.Arrange(new Rect(0, 0, 400, 300));
                int most = 0;
                foreach (double t in new[] { 3.0, 6, 9, 12 })
                {
                    p.ShowAt(t);
                    around.UpdateLayout();
                    var bmp = new RenderTargetBitmap(400, 300, 96, 96, PixelFormats.Pbgra32);
                    bmp.Render(around);
                    var px = new byte[400 * 300 * 4];
                    bmp.CopyPixels(px, 1600, 0);
                    int n = 0;
                    for (int y = 0; y < 300; y++)
                        for (int x = 0; x < 400; x++)
                            if ((x < 119 || x > 280 || y < 104 || y > 195) && px[(y * 400 + x) * 4 + 3] > 2) n++;
                    most = Math.Max(most, n);
                }
                return most;
            }
            Assert.Equal(0, Outside(cut: true));
            Assert.True(Outside(cut: false) > 0, "control: uncut, the lights leave the frame");
        });
    }

    /// <summary>The ones the card says draw nothing here are those that draw nothing, and no others.</summary>
    [Fact]
    public void TheOnesSaidToDrawNothingAreTheOnesThatDo()
    {
        WindowHarness.Run(_ =>
        {
            var wrong = new List<string>();
            int played = 0;
            foreach (var e in VanillaEffects.All)
            {
                bool silent = GameEffectList.Silent.Contains(e.Path);
                // Every silent one, and one in six of the rest (all of them with SMSMODFORGE_EVERY_EFFECT set: most of a minute).
                if (!silent && Environment.GetEnvironmentVariable("SMSMODFORGE_EVERY_EFFECT") == null && played++ % 6 != 0) continue;
                var p = new EffectPreview { Effect = new EffectDef { Key = "a", Template = e.TemplateId, ChangesGame = true } };
                p.Measure(new Size(320, 180));
                p.Arrange(new Rect(0, 0, 320, 180));
                int most = 0;
                // The count is of what was drawn: each time is laid out first.
                foreach (double t in new[] { 0.1, 0.35, 0.8, 1.5, 4, 8 }) { p.ShowAt(t); p.UpdateLayout(); most = Math.Max(most, p.Alive); }
                if (most > 0 == silent) wrong.Add($"{e.Path}: {most} particles, said to draw {(silent ? "nothing" : "something")}");
            }
            _out.WriteLine(string.Join("\n", wrong));
            Assert.Empty(wrong);
        });
        Assert.All(GameEffectList.Silent, p => Assert.NotNull(VanillaEffects.Find(p)));
    }
}
