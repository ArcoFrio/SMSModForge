using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.View;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// The pack icon studio (2.1.0, asked by the author): opened from the square
/// before the pack's name on the ModForge tab, in place of the tabs as the mask
/// studio is; a picture chosen, framed and used becomes the pack's icon, shown on
/// the tab, written by the save, taken back by Undo. Measured on what is drawn.
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class PackIconStudioTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir;
    private readonly string _pictures;

    public PackIconStudioTests(ITestOutputHelper o)
    {
        _out = o;
        string root = Path.Combine(Path.GetTempPath(), "smsmodforge-iconstudio-" + Guid.NewGuid().ToString("N"));
        _dir = Path.Combine(root, "pack");
        _pictures = Path.Combine(root, "pictures");
        Directory.CreateDirectory(_dir);
        Directory.CreateDirectory(_pictures);
        PackRepository.Save(PackRepository.CreateEmpty("icon.pack"), _dir);
    }

    public void Dispose() { try { Directory.Delete(Path.GetDirectoryName(_dir)!, true); } catch (IOException) { } }

    /// <summary>A picture twice as wide as tall, its left half red and its right half blue, outside the pack.</summary>
    private string RedBlue()
    {
        const int w = 200, h = 100;
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                bool red = x < w / 2;
                px[i] = (byte)(red ? 0 : 255); px[i + 2] = (byte)(red ? 255 : 0); px[i + 3] = 255;
            }
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, px, w * 4)));
        string path = Path.Combine(_pictures, "red-blue.png");
        using (var f = File.Create(path)) encoder.Save(f);
        return path;
    }

    /// <summary>The colour of a picture at a point given as a share of its width and height.</summary>
    private static string ColourAt(BitmapSource? picture, double fx, double fy)
    {
        Assert.NotNull(picture);
        var p = new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0);
        int x = (int)(fx * (p.PixelWidth - 1)), y = (int)(fy * (p.PixelHeight - 1));
        var b = new byte[4];
        p.CopyPixels(new Int32Rect(x, y, 1, 1), b, 4, 0);
        if (b[3] < 128) return "clear";
        if (b[2] > 200 && b[0] < 60) return "red";
        if (b[0] > 200 && b[2] < 60) return "blue";
        return $"#{b[3]:X2}{b[2]:X2}{b[1]:X2}{b[0]:X2}";
    }

    /// <summary>The picture an Image element shows, drawn as it is on screen.</summary>
    private static BitmapSource Drawn(FrameworkElement element)
    {
        element.UpdateLayout();
        int w = Math.Max(1, (int)Math.Round(element.ActualWidth)), h = Math.Max(1, (int)Math.Round(element.ActualHeight));
        var target = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        target.Render(element);
        return target;
    }

    private static PackIconStudio OpenFromTheTab(MainWindow window)
    {
        var button = (Button)window.FindName("PackIconButton");
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        WindowHarness.Pump();
        var studio = window.CurrentPackIconStudio;
        Assert.NotNull(studio);
        Assert.Same(studio, ((ContentControl)window.FindName("MaskStudioHost")).Content);
        return studio!;
    }

    [Fact]
    public void APictureFramedAndUsed_IsThePacksIcon_OnTheTabInTheSaveAndGoneOnUndo()
    {
        string picture = RedBlue();
        WindowHarness.Run(window =>
        {
            var vm = (MainViewModel)window.DataContext;
            vm.OpenPackFromPath(_dir);
            WindowHarness.Pump();
            var tabIcon = (Image)window.FindName("PackIconImage");
            Assert.Equal(Visibility.Collapsed, tabIcon.Visibility);

            var studio = OpenFromTheTab(window);
            Assert.False(studio.HasPicture);
            Assert.True(studio.UsePicture(picture));
            WindowHarness.Pump();

            // Filling the square: the middle of the wide picture, red on the left and blue on the right, its corners
            // rounded away.
            var big = (Image)studio.FindName("BigIcon");
            var shown = Drawn(big);
            _out.WriteLine($"filled: {ColourAt(shown, 0.25, 0.5)} | {ColourAt(shown, 0.75, 0.5)} corner {ColourAt(shown, 0, 0)}");
            Assert.Equal("red", ColourAt(shown, 0.25, 0.5));
            Assert.Equal("blue", ColourAt(shown, 0.75, 0.5));
            Assert.Equal("clear", ColourAt(shown, 0, 0));

            // A quarter turn clockwise puts the red on top.
            studio.Turn(1);
            WindowHarness.Pump();
            shown = Drawn(big);
            _out.WriteLine($"turned: {ColourAt(shown, 0.5, 0.25)} over {ColourAt(shown, 0.5, 0.75)}");
            Assert.Equal("red", ColourAt(shown, 0.5, 0.25));
            Assert.Equal("blue", ColourAt(shown, 0.5, 0.75));

            Assert.True(studio.Apply());
            WindowHarness.Pump();
            Assert.Null(window.CurrentPackIconStudio);

            // The pack has it, its picture kept in the pack's folder; the tab shows it as the game will.
            var icon = vm.Pack.Icon;
            Assert.NotNull(icon);
            _out.WriteLine($"icon: {icon!.Picture} x {icon.X} y {icon.Y} zoom {icon.Zoom} turn {icon.Rotation}");
            Assert.StartsWith(Shared.PackIcon.SourceFolder + "/", icon.Picture);
            Assert.True(File.Exists(Path.Combine(_dir, icon.Picture)));
            Assert.Equal(90, icon.Rotation, 6);
            Assert.Equal(Visibility.Visible, tabIcon.Visibility);
            var onTab = Drawn(tabIcon);
            Assert.Equal("red", ColourAt(onTab, 0.5, 0.25));
            Assert.Equal("blue", ColourAt(onTab, 0.5, 0.75));

            // The save writes the game's picture.
            Assert.True(vm.SavePack());
            var written = BitmapFrame.Create(new MemoryStream(File.ReadAllBytes(Path.Combine(_dir, Shared.PackIcon.File))));
            Assert.Equal(Shared.PackIcon.Pixels, written.PixelWidth);
            Assert.Equal("red", ColourAt(written, 0.5, 0.25));
            Assert.Equal("blue", ColourAt(written, 0.5, 0.75));

            // Undo takes the icon away, and the tab with it.
            vm.UndoCommand.Execute(null);
            WindowHarness.Pump();
            Assert.Null(vm.Pack.Icon);
            Assert.Equal(Visibility.Collapsed, tabIcon.Visibility);
            vm.RedoCommand.Execute(null);
            WindowHarness.Pump();
            Assert.NotNull(vm.Pack.Icon);
            Assert.Equal(Visibility.Visible, tabIcon.Visibility);
        });
    }

    [Fact]
    public void LeavingWithoutUsing_ChangesNothing_AndRemoveTakesTheIconAway()
    {
        string picture = RedBlue();
        WindowHarness.Run(window =>
        {
            var vm = (MainViewModel)window.DataContext;
            vm.OpenPackFromPath(_dir);
            WindowHarness.Pump();

            // Framed and left with No: the pack is as it was.
            var studio = OpenFromTheTab(window);
            Assert.True(studio.UsePicture(picture));
            Assert.True(studio.IsDirty);
            studio.AnswerUnsaved = () => MessageBoxResult.No;
            Assert.True(studio.TryClose());
            WindowHarness.Pump();
            Assert.Null(window.CurrentPackIconStudio);
            Assert.Null(vm.Pack.Icon);

            // Cancel stays; Yes uses it (the control: the same leaving, the other answer).
            studio = OpenFromTheTab(window);
            Assert.True(studio.UsePicture(picture));
            studio.AnswerUnsaved = () => MessageBoxResult.Cancel;
            Assert.False(studio.TryClose());
            Assert.Same(studio, window.CurrentPackIconStudio);
            studio.AnswerUnsaved = () => MessageBoxResult.Yes;
            Assert.True(studio.TryClose());
            WindowHarness.Pump();
            Assert.NotNull(vm.Pack.Icon);
            Assert.Equal(0, vm.Pack.Icon!.Rotation, 6);

            // Opened again, it shows the icon the pack has; Remove takes it away.
            studio = OpenFromTheTab(window);
            Assert.True(studio.HasPicture);
            Assert.False(studio.IsDirty);
            studio.Remove();
            WindowHarness.Pump();
            Assert.Null(vm.Pack.Icon);
            Assert.Equal(Visibility.Collapsed, ((Image)window.FindName("PackIconImage")).Visibility);
        });
    }

    [Fact]
    public void AFileThatIsNotAPicture_IsRefusedWithANotice()
    {
        string text = Path.Combine(_pictures, "notes.png");
        File.WriteAllText(text, "not a picture");
        string picture = RedBlue();
        WindowHarness.Run(window =>
        {
            var vm = (MainViewModel)window.DataContext;
            vm.OpenPackFromPath(_dir);
            WindowHarness.Pump();
            var studio = OpenFromTheTab(window);

            Assert.False(studio.UsePicture(text));
            Assert.False(studio.HasPicture);
            Assert.Equal(Localization.Loc.T("packIcon.notPicture"), studio.LastNotice);
            Assert.False(((Button)studio.FindName("ApplyButton")).IsEnabled);

            // The control: a picture is taken, and Use icon can be pressed.
            Assert.True(studio.UsePicture(picture));
            Assert.True(studio.HasPicture);
            Assert.True(((Button)studio.FindName("ApplyButton")).IsEnabled);
        });
    }
}
