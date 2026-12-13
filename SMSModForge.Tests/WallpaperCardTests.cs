using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SMSModForge.Model;
using SMSModForge.Rendering;
using SMSModForge.Services;
using SMSModForge.View;
using SMSModForge.View.Controls;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>The wallpaper's card with what it does while it is up (2.0.0, WA1.2-7), in both looks: each box changes what the
/// preview draws, and the pack; what is only looked at changes neither the pack nor its history.</summary>
[Trait("Speed", "Slow")]   // builds a real window
public sealed class WallpaperCardTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-wallcard-" + Guid.NewGuid().ToString("N"));
    public WallpaperCardTests(ITestOutputHelper o) { _out = o; Directory.CreateDirectory(_dir); }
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

    private static void Settle(Window window) { window.UpdateLayout(); WindowHarness.Pump(); window.UpdateLayout(); WindowHarness.Pump(); }

    private static RenderTargetBitmap Shot(Window window, string name)
    {
        var root = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
        var bmp = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(root);
        string? dir = Environment.GetEnvironmentVariable("SMSMODFORGE_SHOT_DIR");
        if (string.IsNullOrWhiteSpace(dir)) return bmp;
        Directory.CreateDirectory(dir);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bmp));
        using var f = File.Create(Path.Combine(dir, name + ".png"));
        png.Save(f);
        return bmp;
    }

    /// <summary>The colour drawn at a point of the preview (0 to 1 across and down).</summary>
    private static Color Drawn(Window window, FrameworkElement on, double x, double y)
    {
        var shot = Shot(window, "wallcard-last");
        var p = on.TransformToAncestor((Visual)VisualTreeHelper.GetChild(window, 0)).Transform(new Point(on.ActualWidth * x, on.ActualHeight * y));
        var px = new byte[4];
        shot.CopyPixels(new Int32Rect((int)p.X, (int)p.Y, 1, 1), px, 4, 0);
        return Color.FromRgb(px[2], px[1], px[0]);
    }

    private static bool Near(Color a, Color b, int by = 12) => Math.Abs(a.R - b.R) <= by && Math.Abs(a.G - b.G) <= by && Math.Abs(a.B - b.B) <= by;

    private static void Press(Window window, ButtonBase button)
    {
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        if (button.Command is { } command && command.CanExecute(button.CommandParameter)) command.Execute(button.CommandParameter);
        Settle(window);
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Neon")]
    public void EachBoxChangesWhatIsDrawn_AndThePack(string theme)
    {
        if (!VanillaUiLibrary.IsAvailable) return;
        Color day = Color.FromRgb(220, 120, 60), night = Color.FromRgb(30, 40, 90), front = Color.FromRgb(60, 200, 90);
        // The left half is one colour and the right another, so that where it has gone to shows.
        InGameSuitePacks.Painted(_dir, "Wallpapers/day.png", 640, 360, (x, _) => x < 0.5 ? day : Color.FromRgb(200, 200, 200));
        InGameSuitePacks.Png(_dir, "Wallpapers/night.png", 64, 36, night);
        InGameSuitePacks.Painted(_dir, "Wallpapers/front.png", 640, 360, (_, y) => y > 0.8 ? front : Color.FromArgb(0, 0, 0, 0));
        InGameSuitePacks.Gif(_dir, "Wallpapers/moving.gif", 64, 36, Colors.Red, Colors.Blue);
        InGameSuitePacks.Png(_dir, "Wallpapers/star.png", 64, 64, Colors.Lime);
        var pack = PackRepository.CreateEmpty("wall.card");
        pack.Variables.Add(new PackVariableDef { Name = "dark", Type = PackVariableType.Bool, DefaultValue = "false" });
        pack.Wallpapers.Add(new WallpaperDef { Key = "a", DisplayName = "Card", SpritePath = "Wallpapers/day.png" });
        pack.Wallpapers.Add(new WallpaperDef { Key = "far", DisplayName = "Far", SpritePath = "Wallpapers/day.png", Move = 240 });
        PackRepository.Save(pack, _dir);
        WindowHarness.Run(window =>
        {
            var before = ThemeManager.Current;
            try
            {
                ThemeManager.Apply(ThemeManager.All.First(t => t.Name == theme));
                var vm = (MainViewModel)window.DataContext;
                vm.OpenPackFromPath(_dir);
                vm.SelectedTabIndex = MainTab.Wallpapers;
                // One set further than its slider goes keeps what it was given, opened and looked at.
                vm.SelectedWallpaper = vm.Wallpapers.Single(x => x.Key == "far");
                Settle(window);
                Assert.Equal(240, vm.SelectedWallpaper!.Model.Move);
                Assert.False(vm.HasUnsavedChanges);
                vm.SelectedWallpaper = vm.Wallpapers.Single(w => w.Key == "a");
                Settle(window);
                var w = vm.SelectedWallpaper!;
                var preview = (WallpaperPreview)window.FindName("WallpaperOnDesktop");
                T Named<T>(string name) where T : FrameworkElement => (T)window.FindName(name);
                foreach (string box in new[] { "WallpaperPicturesBox", "WallpaperDepthBox", "WallpaperLookBox", "WallpaperSoundBox" }) Assert.True(Named<GroupBox>(box).IsVisible, box);
                Assert.False(preview.IsMoving);
                Assert.True(Near(Drawn(window, preview, 0.4, 0.5), day), "the picture");

                // The look: the bar's colour written in its box is on the bar, and only there; the way back is the game's grey.
                var bar = Named<ColorField>("WallpaperBarColor");
                Under<TextBox>(bar).Single().Text = "#304060";
                Settle(window);
                Assert.Equal("#304060", w.Model.Desktop!.Bar);
                Assert.True(Near(Drawn(window, preview, 0.03, 0.02), Color.FromRgb(0x30, 0x40, 0x60)), "the bar in its colour");
                Assert.True(Near(Drawn(window, preview, 0.4, 0.5), day), "the picture under it");
                Shot(window, "wallcard-look-" + theme);
                w.BarColor = "";
                Settle(window);
                Assert.Null(w.Model.Desktop);   // nothing said: nothing is written
                Assert.True(Near(Drawn(window, preview, 0.03, 0.02), Color.FromRgb(0xD6, 0xD6, 0xD6)), "the game's bar");

                // An icon of the pack's: one box for each of the game's icons, named as the game has them.
                Named<Expander>("WallpaperIconPictures").IsExpanded = true;
                Settle(window);
                Assert.Equal(GameDesktop.Icons.Count, Under<PathPickerBox>(Named<Expander>("WallpaperIconPictures")).Count());
                int greens() { var shot = Shot(window, "wallcard-last"); var at = preview.TransformToAncestor((Visual)VisualTreeHelper.GetChild(window, 0)).Transform(new Point(0, 0));
                    var px = new byte[(int)preview.ActualWidth * (int)preview.ActualHeight * 4]; shot.CopyPixels(new Int32Rect((int)at.X, (int)at.Y, (int)preview.ActualWidth, (int)preview.ActualHeight), px, (int)preview.ActualWidth * 4, 0);
                    return Enumerable.Range(0, px.Length / 4).Count(i => px[i * 4 + 1] > 200 && px[i * 4] < 60 && px[i * 4 + 2] < 60); }
                Assert.Equal(0, greens());
                w.Icons.Single(i => i.Name == GameDesktop.Icons.Single(g => g.Name == "Star").Words).SpritePath = "Wallpapers/star.png";
                Settle(window);
                double side = 100 * preview.ActualWidth / 1920;   // a hundred of the screen's 1920, as the game draws it (E6 holds the two together)
                Assert.InRange(greens(), side * side * 0.85, side * side * 1.15);
                Press(window, Under<Button>(Named<GroupBox>("WallpaperLookBox")).Single(b => b.Command == w.ResetDesktopCommand));
                Assert.Equal(0, greens());

                // With no sound and no track, the two lists say what that means, and stop once there is one.
                foreach (var (name, none, some, set) in new (string, string, string, Action<string>)[]
                         { ("WallpaperSound", "wallpapers.sound.put.none", "kiss1", v => w.Sound = v), ("WallpaperMusic", "wallpapers.sound.music.none", VanillaMusic.All[0], v => w.Music = v) })
                {
                    var typed = Under<TextBox>(Named<ComboBox>(name)).Single(t => t.Name == "PART_EditableTextBox");
                    Assert.Equal(Localization.Loc.T(none), EmptyNote.GetText(typed));
                    Assert.False(EmptyNote.DrawnOn(typed).IsEmpty, name + " says nothing while it is empty");
                    set(some);
                    Settle(window);
                    Assert.True(EmptyNote.DrawnOn(typed).IsEmpty, name + " says so over its choice");
                    set("");
                    Settle(window);
                    Assert.False(EmptyNote.DrawnOn(typed).IsEmpty, name + " says nothing once emptied");
                }

                // Another picture: shown when asked for, which is neither in the pack nor in its history.
                Press(window, Named<Button>("AddWallpaperPicture"));
                var other = Assert.Single(w.Pictures);
                other.SpritePath = "Wallpapers/night.png";
                other.Model.Conditions.Add(InGameSuitePacks.Is("dark", "true"));
                Settle(window);
                string saved = PackRepository.SerializeAsSaved(vm.Pack);
                Assert.True(Near(Drawn(window, preview, 0.4, 0.5), day), "its own picture while the other is not asked for");
                other.Shown = true;
                Settle(window);
                Assert.True(Near(Drawn(window, preview, 0.4, 0.5), night), "the other picture");
                Shot(window, "wallcard-other-" + theme);
                Assert.Equal(saved, PackRepository.SerializeAsSaved(vm.Pack));
                other.Shown = false;
                Settle(window);
                Assert.True(Near(Drawn(window, preview, 0.4, 0.5), day), "its own again");

                // A layer: over the picture, under nothing else, and it goes the other way from the mouse.
                Press(window, Named<Button>("AddWallpaperLayer"));
                var layer = Assert.Single(w.Layers);
                layer.SpritePath = "Wallpapers/front.png";
                w.Own.Move = 100;
                Settle(window);
                Assert.True(preview.IsMoving);
                Assert.True(Near(Drawn(window, preview, 0.4, 0.9), front), "the layer");
                Assert.True(Near(Drawn(window, preview, 0.46, 0.5), day), "the picture's left half with the mouse in the middle");
                preview.MouseAt(1, 0.5);
                Settle(window);
                Assert.False(Near(Drawn(window, preview, 0.46, 0.5), day), "the picture gone left, with the mouse on the right");   // its middle, 100 of 1920 left: at 0.448
                Assert.True(Near(Drawn(window, preview, 0.43, 0.5), day));
                Shot(window, "wallcard-layer-" + theme);
                preview.MouseAt(0.5, 0.5);

                // A GIF goes from picture to picture.
                layer.RemoveCommand.Execute(null);
                w.Own.Move = 0;
                w.SpritePath = "Wallpapers/moving.gif";
                Settle(window);
                Assert.True(preview.IsMoving);
                var first = Drawn(window, preview, 0.5, 0.5);
                preview.Step(1000);
                Settle(window);
                var second = Drawn(window, preview, 0.5, 0.5);
                Assert.True(Near(first, Colors.Red) && Near(second, Colors.Blue), $"{first} then {second}");
                Assert.True(vm.HasUnsavedChanges);   // control for the one only looked at
            }
            finally { ThemeManager.Apply(before); }
        });
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Neon")]
    public void NothingOfTheCardIsCutOff(string theme)
    {
        if (!VanillaUiLibrary.IsAvailable) return;
        InGameSuitePacks.Painted(_dir, "Wallpapers/day.png", 640, 360, InGameSuitePacks.BusyPicture);
        var pack = PackRepository.CreateEmpty("wall.cut");
        pack.Wallpapers.Add(new WallpaperDef
        {
            Key = "a", DisplayName = "Card", SpritePath = "Wallpapers/day.png", JiggleMask = "Wallpapers/mask.png", Move = 20,
            Pictures = { new WallpaperPictureDef { SpritePath = "Wallpapers/day.png", Conditions = { InGameSuitePacks.Is("dark", "true") } } },
            Layers = { new WallpaperLayerDef { SpritePath = "Wallpapers/day.png", JiggleMask = "Wallpapers/mask.png" } }, Desktop = InGameSuitePacks.BusyLook(_dir),
        });
        PackRepository.Save(pack, _dir);
        WindowHarness.Run(window =>
        {
            var before = ThemeManager.Current;
            var (width, height) = (window.Width, window.Height);
            try
            {
                ThemeManager.Apply(ThemeManager.All.First(t => t.Name == theme));
                var vm = (MainViewModel)window.DataContext;
                vm.OpenPackFromPath(_dir);
                vm.SelectedTabIndex = MainTab.Wallpapers;
                vm.SelectedWallpaper = vm.Wallpapers.Single();
                ((Expander)window.FindName("WallpaperIconPictures")).IsExpanded = true;
                foreach (double at in new[] { 1180.0, 1600.0 })
                {
                    window.Width = at;
                    window.Height = 1000;
                    Settle(window);
                    var cut = new List<string>();
                    foreach (string name in new[] { "WallpaperPicturesBox", "WallpaperDepthBox", "WallpaperLookBox", "WallpaperSoundBox" })
                    {
                        var box = (GroupBox)window.FindName(name);
                        foreach (var e in Under<FrameworkElement>(box).Where(e => e.IsVisible && e is ButtonBase or TextBox or ComboBox or Slider or CheckBox or TextBlock))
                        {
                            var bounds = e.TransformToAncestor(box).TransformBounds(new Rect(e.RenderSize));
                            if (bounds.Right > box.ActualWidth + 0.5) cut.Add($"{name} at {at}: {e.GetType().Name} '{(e as TextBlock)?.Text ?? (e as ContentControl)?.Content ?? e.Name}' ends {bounds.Right:0} of {box.ActualWidth:0}");
                        }
                        _out.WriteLine($"{theme} {at}: {name} {box.ActualWidth:0} x {box.ActualHeight:0}");
                    }
                    Shot(window, $"wallcard-{at}-{theme}");
                    for (int page = 1; page <= 4; page++)
                    {
                        var target = (FrameworkElement)window.FindName(new[] { "WallpaperPicturesBox", "WallpaperDepthBox", "WallpaperLookBox", "WallpaperSoundBox" }[page - 1]);
                        target.BringIntoView();
                        Settle(window);
                        Shot(window, $"wallcard-{at}-{theme}-{page}");
                    }
                    Assert.True(cut.Count == 0, string.Join("\n", cut));
                }
            }
            finally { ThemeManager.Apply(before); window.Width = width; window.Height = height; }
        });
    }
}
