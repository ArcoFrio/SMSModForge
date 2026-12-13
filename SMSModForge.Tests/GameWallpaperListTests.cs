using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SMSModForge.Localization;
using SMSModForge.Model;
using SMSModForge.Rendering;
using SMSModForge.Services;
using SMSModForge.Validation;
using SMSModForge.View;
using SMSModForge.View.Controls;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>The game's own wallpapers on the Wallpapers tab (2.0.0, Arco's visual round 2, R4): the fourteen, what the list
/// says of them, and what the pack's checks say of the wallpapers that change one.</summary>
public sealed class GameWallpaperListTests
{
    [Fact]
    public void TheFourteenAreTheOnesTheGameHas()
    {
        if (!VanillaUiLibrary.IsAvailable) return;
        var has = VanillaUiLibrary.Surface(GameDesktop.Surface)!.Root.Children.First(c => c.Name == "Desktop")
            .Children.First(c => c.Name == "Wallpaper").Children.Select(c => c.Name).Where(n => n.StartsWith("Wallpaper (", StringComparison.Ordinal)).ToList();
        Assert.Equal(has.OrderBy(n => n, StringComparer.Ordinal), GameWallpapers.All.Select(g => g.Source).OrderBy(n => n, StringComparer.Ordinal));
        Assert.Equal(Enumerable.Range(0, 14), GameWallpapers.All.Select(g => g.Number));

        // Each its own picture, as wide as the screen's shape.
        var pictures = GameWallpapers.All.Select(g => GameWallpapers.Picture(g.Source)).ToList();
        Assert.All(pictures, p => Assert.InRange(p!.Width / (double)p.Height, 1.7, 1.85));
        Assert.Equal(14, pictures.Select(p => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(p!.Pixels))).Distinct().Count());
        Assert.Null(GameWallpapers.Picture("Wallpaper (14)"));   // control
        Assert.Null(GameWallpapers.Picture(null));
    }

    [Fact]
    public void WhatUnlocksEachIsSaid()
    {
        var list = new GameWallpaperList(() => Array.Empty<WallpaperViewModel>(), _ => { }, _ => { }, () => { });
        list.Refresh();
        Assert.Equal(14, list.Rows.Count);
        Assert.Equal(14, list.Rows.Select(r => r.Name).Distinct().Count());
        Assert.Equal(5, list.Rows.Count(r => !r.Game.Locked));
        foreach (var r in list.Rows)
        {
            Assert.DoesNotContain("wallpapers.game.", r.Name + r.Note + r.Opens);   // a key with no text shows as itself
            // The variable hints know each one's variable; where one says which wallpaper it is for, by the same number.
            foreach (string v in r.Game.Opens)
            {
                string hint = VanillaVariableHints.For(v) ?? "";
                Assert.True(hint.Length > 20, v);
                Assert.Contains(hint, r.Opens);
                foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(hint, @"wallpaper (\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                    Assert.Equal(r.Game.Number.ToString(), m.Groups[1].Value);
            }
            Assert.Equal(r.Game.Locked, r.Note.Length > 0);
        }
        Assert.Equal(12, Assert.Single(list.Rows, r => r.Game.NeverOffered).Game.Number);
        Assert.Contains("wallpapers.game.", Loc.T("wallpapers.game.nothingLikeThis"));   // control
        list.FilterText = "story";
        Assert.Equal(8, list.View!.Cast<object>().Count());
    }

    private static List<string> Codes(params WallpaperDef[] wallpapers)
    {
        var pack = new ModPack { PackId = "wall.pack" };
        pack.Wallpapers.AddRange(wallpapers);
        return PackValidator.Validate(pack, "").Where(i => i.Code.StartsWith("wallpaper.", StringComparison.Ordinal)).Select(i => i.Code).ToList();
    }

    [Fact]
    public void ThePacksChecksKnowThem()
    {
        static WallpaperDef Change(string key, int number) => new() { Key = key, DisplayName = key, Changes = $"Wallpaper ({number})" };
        Assert.Empty(Codes(Change("a", 3), Change("b", 12)));                                           // no picture: the game's is kept
        Assert.Equal(new[] { "wallpaper.noImage" }, Codes(new WallpaperDef { Key = "a", DisplayName = "a" }));   // control: one of its own needs one
        Assert.Equal(new[] { "wallpaper.noGameWallpaper" }, Codes(Change("a", 14)));
        Assert.Equal(new[] { "wallpaper.changedTwice" }, Codes(Change("a", 3), Change("b", 3)));
    }

    [Fact]
    public void AWallpaperOfThePacksOwnIsWrittenAsBefore()
    {
        string Of(WallpaperDef w) => Newtonsoft.Json.JsonConvert.SerializeObject(w);
        string own = Of(new WallpaperDef { Key = "a", SpritePath = "a.png" });
        Assert.DoesNotContain("changes", own);
        Assert.DoesNotContain("hidden", own);
        Assert.DoesNotContain("ignoreLock", own);
        string changed = Of(new WallpaperDef { Key = "a", Changes = "Wallpaper (3)", Hidden = true, IgnoreLock = true });   // control
        Assert.Contains("\"changes\":\"Wallpaper (3)\",\"hidden\":true,\"ignoreLock\":true", changed);
        Assert.DoesNotContain("spritePath", changed);
    }
}

/// <summary>The same in the drawn window, in both looks: the list under the pack's, the card, the wallpaper its button makes,
/// and the way back. With SMSMODFORGE_SHOT_DIR set, pictures of each to look at.</summary>
[Trait("Speed", "Slow")]   // builds a real window
public sealed class GameWallpaperTabTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-gamewall-" + Guid.NewGuid().ToString("N"));
    public GameWallpaperTabTests(ITestOutputHelper o) { _out = o; Directory.CreateDirectory(_dir); }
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

    private static byte[] Drawn(Window window, FrameworkElement on, string? name = null)
    {
        var root = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
        var bmp = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(root);
        if (name != null && Environment.GetEnvironmentVariable("SMSMODFORGE_SHOT_DIR") is { Length: > 0 } dir)
        {
            Directory.CreateDirectory(dir);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using var f = File.Create(Path.Combine(dir, name + ".png"));
            png.Save(f);
        }
        var at = on.TransformToAncestor(root).TransformBounds(new Rect(0, 0, on.ActualWidth, on.ActualHeight));
        at.Intersect(new Rect(0, 0, bmp.PixelWidth, bmp.PixelHeight));
        var box = new Int32Rect((int)at.X, (int)at.Y, (int)at.Width, (int)at.Height);
        var px = new byte[box.Width * box.Height * 4];
        bmp.CopyPixels(box, px, box.Width * 4, 0);
        return px;
    }

    /// <summary>The share of two pictures' pixels that differ plainly.</summary>
    private static double Differ(byte[] a, byte[] b)
    {
        Assert.Equal(a.Length, b.Length);
        int n = 0;
        for (int i = 0; i < a.Length; i += 4)
            if (Math.Abs(a[i] - b[i]) + Math.Abs(a[i + 1] - b[i + 1]) + Math.Abs(a[i + 2] - b[i + 2]) > 40) n++;
        return n / (a.Length / 4.0);
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Neon")]
    public void PickOne_SeeIt_ChangeIt_AndTheGamesIsBackWhenItGoes(string theme)
    {
        if (!VanillaUiLibrary.IsAvailable) return;
        Directory.CreateDirectory(Path.Combine(_dir, "Wallpapers"));
        var flat = new byte[192 * 108 * 4];
        for (int i = 0; i < flat.Length; i += 4) { flat[i] = 40; flat[i + 1] = 90; flat[i + 2] = 200; flat[i + 3] = 255; }
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(BitmapSource.Create(192, 108, 96, 96, PixelFormats.Bgra32, null, flat, 192 * 4)));
        using (var f = File.Create(Path.Combine(_dir, "Wallpapers", "plain.png"))) png.Save(f);
        var pack = PackRepository.CreateEmpty("gamewall.pack");
        pack.Wallpapers.Add(new WallpaperDef { Key = "mine", DisplayName = "Mine", SpritePath = "Wallpapers/plain.png" });
        PackRepository.Save(pack, _dir);
        WindowHarness.Run(window =>
        {
            var before = ThemeManager.Current;
            try
            {
                ThemeManager.Apply(ThemeManager.All.First(t => t.Name == theme));
                var vm = (MainViewModel)window.DataContext;
                window.Width = 1600; window.Height = 1000;
                vm.OpenPackFromPath(_dir);
                vm.SelectedTabIndex = MainTab.Wallpapers;
                Settle(window);

                T Named<T>(string name) where T : FrameworkElement => (T)window.FindName(name);
                var list = Under<ListBox>(Named<FrameworkElement>("GameWallpapersPanel")).Single();
                var card = Named<FrameworkElement>("GameWallpaperCard");
                var changes = Named<FrameworkElement>("ChangedGameWallpaperBox");
                var preview = Named<WallpaperPreview>("WallpaperOnDesktop");
                var shown = Named<WallpaperPreview>("GameWallpaperOnDesktop");

                // The list: the fourteen, each with its picture behind its row.
                Assert.Equal(14, list.Items.Count);
                var rows = Under<ListBoxItem>(list).Where(r => r.IsVisible).ToList();
                _out.WriteLine($"{theme}: {rows.Count} rows drawn, the list {list.ActualWidth:0} x {list.ActualHeight:0}");
                Assert.True(rows.Count >= 4);
                Assert.All(rows, r => Assert.NotNull(PlaceArt.GetPicture(r)));
                Assert.Equal("mine", vm.SelectedWallpaper?.Key);
                Assert.False(card.IsVisible);
                Assert.False(changes.IsVisible);      // control: one of the pack's own changes nothing
                byte[] mine = Drawn(window, preview);

                // Picked: its card takes the pane, with it on the desktop; nothing of the pack's is picked or changed.
                GameWallpaperRow Row(int number) => vm.GameWallpapers.Rows.Single(r => r.Game.Number == number);
                list.SelectedItem = Row(0);
                Settle(window);
                Assert.True(card.IsVisible && card.ActualHeight > 200);
                Assert.Null(vm.SelectedWallpaper);
                Assert.Single(vm.Pack.Wallpapers);
                byte[] first = Drawn(window, shown, "gamewall-card-" + theme);
                list.SelectedItem = Row(8);
                Settle(window);
                byte[] eighth = Drawn(window, shown);
                Assert.True(Differ(first, eighth) > 0.4, $"two of the game's wallpapers look the same: {Differ(first, eighth):0.00}");
                Assert.Equal(0, Differ(eighth, Drawn(window, shown)));     // control
                Assert.Equal(Row(8).Opens, Named<TextBlock>("GameWallpaperOpens").Text);

                // Its button makes the wallpaper that changes it: the game's picture still, until it is given another.
                var button = Named<Button>("ChangeGameWallpaperButton");
                button.Command.Execute(button.CommandParameter);
                Settle(window);
                var def = Assert.Single(vm.Pack.Wallpapers, w => w.Changes != null);
                Assert.Equal("Wallpaper (8)", def.Changes);
                Assert.Equal(Row(8).Name, def.DisplayName);
                Assert.Same(def, vm.SelectedWallpaper?.Model);
                Assert.False(card.IsVisible);
                Assert.True(changes.IsVisible);
                Assert.Same(Row(8), list.SelectedItem);
                Assert.True(Row(8).IsChanged);
                var tree = Named<TreeView>("WallpaperTreeView");
                TreeViewItem Leaf() => Under<TreeViewItem>(tree).Single(r => r.DataContext is UnitLeafNode { Item: WallpaperViewModel w } && w.Model == def);
                Assert.True(WindowHarness.Until(() => PlaceArt.GetPicture(Leaf()) != null, TimeSpan.FromSeconds(10)), "its row in the pack's list has no picture");
                byte[] kept = Drawn(window, preview);
                Assert.True(Differ(mine, kept) > 0.4);
                Assert.True(Named<CheckBox>("GameWallpaperIgnoreLock").IsVisible);

                // Its own picture in the game's place, and taken away again.
                vm.SelectedWallpaper!.SpritePath = "Wallpapers/plain.png";
                Settle(window);
                Assert.True(Differ(mine, Drawn(window, preview, "gamewall-record-" + theme)) < 0.02);
                vm.SelectedWallpaper!.SpritePath = null;
                Settle(window);
                Assert.True(Differ(kept, Drawn(window, preview)) < 0.02);

                // Never offered: when is not asked any more.
                Named<CheckBox>("GameWallpaperHidden").IsChecked = true;
                Settle(window);
                Assert.True(def.Hidden);
                Assert.False(Named<CheckBox>("GameWallpaperIgnoreLock").IsEnabled);
                Named<CheckBox>("GameWallpaperHidden").IsChecked = false;
                Settle(window);
                Assert.True(Named<CheckBox>("GameWallpaperIgnoreLock").IsEnabled);

                // A copy of it is a wallpaper of the pack's own: two cannot change the same one.
                typeof(MainViewModel).GetMethod("DuplicateActiveItem", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(vm, null);
                Settle(window);
                Assert.Single(vm.Pack.Wallpapers, w => w.Changes != null);
                Assert.Equal(3, vm.Pack.Wallpapers.Count);
                vm.Pack.Wallpapers.Remove(vm.Wallpapers.Last().Model);
                vm.Wallpapers.RemoveAt(2);

                // Elsewhere and back by the row; saved and read back; removed, and the game's is its own again.
                vm.SelectedWallpaper = vm.Wallpapers.First(w => w.Key == "mine");
                Settle(window);
                Assert.Null(list.SelectedItem);
                list.SelectedItem = Row(8);
                Settle(window);
                Assert.Same(def, vm.SelectedWallpaper?.Model);
                PackRepository.Save(vm.Pack, _dir);
                Assert.Equal("Wallpaper (8)", PackRepository.Load(_dir).Wallpapers.Single(w => w.Key != "mine").Changes);
                vm.RemoveWallpaperCommand.Execute(null);
                Settle(window);
                Assert.False(Row(8).IsChanged);
                Assert.Null(list.SelectedItem);

                // One that is offered from the start has no lock to lift.
                list.SelectedItem = Row(2);
                button.Command.Execute(null);
                Settle(window);
                Assert.Equal("Wallpaper (2)", vm.SelectedWallpaper!.Changes);
                Assert.False(Named<CheckBox>("GameWallpaperIgnoreLock").IsVisible);
            }
            finally { ThemeManager.Apply(before); }
        });
    }
}
