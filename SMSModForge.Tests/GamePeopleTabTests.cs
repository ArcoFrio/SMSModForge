using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.View;
using SMSModForge.View.Controls;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>The game's people in the drawn window, in both looks (2.0.0, R4): the list under the pack's NPCs, the card, its button
/// to the person in its room, and there the picture, the reflection that follows it and the fields. With SMSMODFORGE_SHOT_DIR
/// set, pictures of each to look at.</summary>
[Trait("Speed", "Slow")]   // builds a real window
public sealed class GamePeopleTabTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-peopletab-" + Guid.NewGuid().ToString("N"));
    public GamePeopleTabTests(ITestOutputHelper o) { _out = o; Directory.CreateDirectory(Path.Combine(_dir, "People")); }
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
        if (Environment.GetEnvironmentVariable("SMSMODFORGE_SHOT_DIR") is not { Length: > 0 } dir) return;
        Directory.CreateDirectory(dir);
        var root = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
        var bmp = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(root);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bmp));
        using var f = File.Create(Path.Combine(dir, name + ".png"));
        png.Save(f);
    }

    /// <summary>A figure of one colour, of any size, in the pack.</summary>
    private void Figure(string name, int w, int h, byte b, byte g, byte r)
    {
        var flat = new byte[w * h * 4];
        for (int i = 0; i < flat.Length; i += 4) { flat[i] = b; flat[i + 1] = g; flat[i + 2] = r; flat[i + 3] = 255; }
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, flat, w * 4)));
        using var f = File.Create(Path.Combine(_dir, "People", name));
        png.Save(f);
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Neon")]
    public void PickOne_OpenItInItsRoom_GiveItAPicture(string theme)
    {
        Figure("new.png", 200, 600, 60, 200, 60);
        PackRepository.Save(PackWithAnNpc(), _dir);
        WindowHarness.Run(window =>
        {
            var before = ThemeManager.Current;
            try
            {
                ThemeManager.Apply(ThemeManager.All.First(t => t.Name == theme));
                var vm = (MainViewModel)window.DataContext;
                window.Width = 1600; window.Height = 1000;
                vm.OpenPackFromPath(_dir);
                vm.SelectedTabIndex = MainTab.Npcs;
                Settle(window);

                T Named<T>(string name) where T : FrameworkElement => (T)window.FindName(name);
                var list = Under<ListBox>(Named<FrameworkElement>("GamePeoplePanel")).Single();
                var card = Named<FrameworkElement>("GamePersonCard");
                Assert.Equal(152, list.Items.Count);
                var rows = Under<ListBoxItem>(list).Where(r => r.IsVisible).ToList();
                _out.WriteLine($"{theme}: {rows.Count} rows drawn, the list {list.ActualWidth:0} x {list.ActualHeight:0}");
                Assert.True(rows.Count >= 3);
                Assert.True(WindowHarness.Until(() => rows.All(r => PlaceArt.GetPicture(r) != null), TimeSpan.FromSeconds(10)), "a row has no picture");
                Assert.Equal("mine", vm.SelectedNpc?.Key);
                Assert.False(card.IsVisible);
                Assert.True(Named<FrameworkElement>("NpcPreviewPane").IsVisible);

                // Picked: its card in place of the pack's NPC and its preview; nothing of the pack's is made.
                const string id = "25_Mall/NPCs/Group_1/NPC (2)";
                GamePersonRow Row() => vm.GamePeople.Rows.Single(r => r.Id == id);
                list.SelectedItem = Row();
                Settle(window);
                Assert.True(card.IsVisible && card.ActualHeight > 200);
                Assert.Null(vm.SelectedNpc);
                Assert.False(Named<FrameworkElement>("NpcPreviewPane").IsVisible);
                Assert.False(Named<FrameworkElement>("NpcPreviewSplitter").IsVisible);
                Assert.True(Named<Button>("OpenGamePersonButton").IsEnabled);
                Assert.Empty(vm.Pack.VanillaExtensions);
                var picture = Named<Image>("GamePersonPicture");
                Assert.True(picture.ActualHeight > 100);
                var games = picture.Source;
                Shot(window, "people-card-" + theme);

                // Its button: its room, on the Places tab, with it picked there.
                var button = Named<Button>("OpenGamePersonButton");
                button.Command.Execute(button.CommandParameter);
                Settle(window); Settle(window);
                Assert.Equal(MainTab.Places, vm.SelectedTabIndex);
                Assert.Equal("vanilla:25_Mall", Assert.Single(vm.Pack.VanillaExtensions).Source);
                var preview = Under<PlacePreview>(window).First(p => p.IsVisible);
                var person = GamePersonList.Find(vm.SelectedVanillaExtension!.GameObjects, Row().Game.Path)!;
                Assert.Same(person, preview.SelectedObjectForTests);

                // Its fields there: what moves it is "as the game has it", and the place's own back layer is not offered.
                var sprite = Under<PathPickerBox>(window).Where(b => b.IsVisible && ReferenceEquals(b.DataContext, person)).ToList();
                Assert.Equal(2, sprite.Count);   // the picture's and the blink's
                var moves = Under<ComboBox>(window).Single(c => c.IsVisible && ReferenceEquals(c.DataContext, person) && c.SelectedValuePath == "Tag" && Equals(c.SelectedValue, "none"));
                Assert.Equal(Localization.Loc.T("gameObject.maskKind.asGame"), moves.Text);
                Assert.Equal(Visibility.Collapsed, moves.Items.OfType<ComboBoxItem>().Single(i => Equals(i.Tag, "backLayer")).Visibility);
                Assert.Equal(Visibility.Visible, moves.Items.OfType<ComboBoxItem>().Single(i => Equals(i.Tag, "jiggle")).Visibility);
                WindowHarness.Wait(TimeSpan.FromSeconds(2));
                Shot(window, "people-place-" + theme);

                // Picked, it is drawn in full though its group is one the game may not pick; the rest of the group stays faded, and
                // so does it once something else is picked.
                double Alpha(GameObjectViewModel o) => preview.ObjectImageOf(o)!.Opacity;
                var faded = vm.SelectedVanillaExtension.GameObjects.Single(o => o.Name == "NPCs").Children.Single(o => o.Name == "Group_1").Children.Single(o => o.Name == "NPC (9)");
                Assert.Equal(1.0, Alpha(person), 2);
                Assert.InRange(Alpha(faded), 0.01, 0.2);
                preview.PickRow(faded);
                Settle(window);
                Assert.Equal(1.0, Alpha(faded), 2);
                Assert.InRange(Alpha(person), 0.01, 0.2);
                var whole = vm.SelectedVanillaExtension.GameObjects.Single(o => o.Name == "NPCs");
                preview.PickRow(whole.Children.Single(o => o.Name == "Group_1"));
                Settle(window);
                Assert.Equal((1.0, 1.0), (Math.Round(Alpha(person), 2), Math.Round(Alpha(faded), 2)));      // a group: everyone in it
                Assert.InRange(Alpha(whole.Children.Single(o => o.Name == "Group_2").Children.First(o => o.IsGameNpc)), 0.01, 0.2);
                preview.PickRow(whole);                                                                      // what is on already lifts nothing
                Settle(window);
                Assert.InRange(Alpha(person), 0.01, 0.2);
                preview.PickRow(person);
                Settle(window);

                // Given a picture: drawn as tall as the game's, its feet where they were, and its reflection with it.
                var group = vm.SelectedVanillaExtension.GameObjects.Single(o => o.Name == "NPCs").Children.Single(o => o.Name == "Group_1");
                var beside = group.Children.Single(o => o.Name == "NPC (18)");
                var under = person.Children.First(o => o.Model.Baseline!.ScaleY < 0f);
                var stranger = group.Children.Single(o => o.Name == "NPC (9)");
                Rect Box(GameObjectViewModel o) { var i = preview.ObjectImageOf(o)!; return i.RenderTransform.TransformBounds(new Rect(0, 0, i.Width, i.Height)); }
                ImageSource Of(GameObjectViewModel o) => preview.ObjectImageOf(o)!.Source;
                var (was, wasBeside, wasUnder) = (Box(person), Box(beside), Box(under));
                var strangers = Of(stranger);
                person.Sprite = "People/new.png";
                Settle(window); Settle(window);
                var now = Box(person);
                _out.WriteLine($"{theme}: drawn {was} before, {now} now; beside {wasBeside} -> {Box(beside)}; under {wasUnder} -> {Box(under)}");
                Assert.InRange(now.Height / was.Height, 0.99, 1.01);
                Assert.InRange(Math.Abs(now.Bottom - was.Bottom), 0, 1.5);
                Assert.InRange(Math.Abs(now.X + now.Width / 2 - was.X - was.Width / 2), 0, 1.5);
                Assert.Equal((200, 600), (((BitmapSource)Of(person)).PixelWidth, ((BitmapSource)Of(person)).PixelHeight));
                Assert.Same(Of(person), Of(beside));
                Assert.Same(Of(person), Of(under));
                Assert.InRange(Math.Abs(Box(beside).Top - wasBeside.Top) + Math.Abs(Box(beside).Bottom - wasBeside.Bottom), 0, 3);
                Assert.Same(strangers, Of(stranger));      // control: nobody else's
                WindowHarness.Wait(TimeSpan.FromSeconds(2));      // the lit picture is worked out off the screen's thread
                Shot(window, "people-given-" + theme);

                // Back on the NPCs tab: the row says so, and the card shows the new picture.
                vm.SelectedTabIndex = MainTab.Npcs;
                Settle(window);
                Assert.Equal("changed: picture", Row().ChangedBy);
                Shot(window, "people-changed-" + theme);
                Assert.Same(Row(), list.SelectedItem);
                Assert.True(card.IsVisible);
                Assert.Equal((200, 600), (((BitmapSource)picture.Source).PixelWidth, ((BitmapSource)picture.Source).PixelHeight));
                Assert.NotSame(games, picture.Source);

                // The fields as they look, a mask and a blink given too.
                button.Command.Execute(button.CommandParameter);
                person.MaskKind = GameObjectDef.MaskJiggle;
                person.Mask = "People/new.png";
                person.BlinkSprite = "People/new.png";
                Settle(window); Settle(window);
                var fields = Under<PathPickerBox>(window).Where(b => b.IsVisible && ReferenceEquals(b.DataContext, person)).ToList();
                Assert.Equal(3, fields.Count);
                var holds = Under<TextBox>(window).Where(b => b.IsVisible && ReferenceEquals(b.DataContext, person) && b.ActualWidth < 50 && b.Text is "2" or "5" or "0.2" or "0,2").ToList();
                Assert.True(holds.Count >= 3, $"{holds.Count} of the blink's times are there");
                fields[0].BringIntoView();
                Settle(window);
                foreach (var f in fields.Concat<FrameworkElement>(holds))
                {
                    double Right(FrameworkElement e) => e.TransformToAncestor(window).Transform(new Point(e.ActualWidth, 0)).X;
                    Assert.True(Right(f) <= Right(fields[0]) + 0.5, $"a field is cut: {Right(f):0} past {Right(fields[0]):0}");
                }
                Shot(window, "people-fields-" + theme);
                fields[^1].BringIntoView();
                holds[^1].BringIntoView();
                Settle(window);
                Shot(window, "people-fields2-" + theme);
                vm.SelectedTabIndex = MainTab.Npcs;
                Settle(window);
                Assert.Equal("changed: picture, movement, blink", Row().ChangedBy);

                // The pack's own again: the card goes, and the list lets go.
                vm.SelectedNpc = vm.Npcs[0];
                Settle(window);
                Assert.False(card.IsVisible);
                Assert.Null(list.SelectedItem);
                Assert.True(Named<FrameworkElement>("NpcPreviewPane").IsVisible);
                Assert.True(Named<FrameworkElement>("NpcPreviewSplitter").IsVisible);
            }
            finally { ThemeManager.Apply(before); }
        });
    }

    private static ModPack PackWithAnNpc()
    {
        var pack = PackRepository.CreateEmpty("people.pack");
        pack.Npcs.Add(new NpcDef { Key = "mine", DisplayName = "Mine" });
        return pack;
    }
}
