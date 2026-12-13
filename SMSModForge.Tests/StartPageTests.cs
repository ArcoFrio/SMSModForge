using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// Where File ▸ New puts a pack (Model.NewPackPlace, 1.10.0): the chosen folder when it is empty or not there yet,
/// else a folder of the pack's name inside it - numbered when that one is taken too.
/// </summary>
public sealed class NewPackPlaceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-newpack-" + Guid.NewGuid().ToString("N"));

    public NewPackPlaceTests() => Directory.CreateDirectory(_dir);

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    [Fact]
    public void AnEmptyFolderIsThePacksOwn_AndOneWithAnythingInItGetsAFolderOfThePacksName()
    {
        string empty = Path.Combine(_dir, "empty");
        Directory.CreateDirectory(empty);
        Assert.Equal(empty, NewPackPlace.Where(empty, "Dummy Days"));

        string notYet = Path.Combine(_dir, "not yet");
        Assert.Equal(notYet, NewPackPlace.Where(notYet, "Dummy Days"));

        string busy = Path.Combine(_dir, "busy");
        Directory.CreateDirectory(busy);
        File.WriteAllText(Path.Combine(busy, "notes.txt"), "something else");
        Assert.Equal(Path.Combine(busy, "Dummy Days"), NewPackPlace.Where(busy, "Dummy Days"));

        // A folder holding another pack is never written over.
        string packs = Path.Combine(_dir, "packs");
        Directory.CreateDirectory(packs);
        File.WriteAllText(Path.Combine(packs, PackRepository.ManifestFileName), "{}");
        Assert.Equal(Path.Combine(packs, "Dummy Days"), NewPackPlace.Where(packs, "Dummy Days"));

        // The pack's name taken by a folder with something in it: numbered. An empty one of that name is used.
        Directory.CreateDirectory(Path.Combine(busy, "Dummy Days"));
        Assert.Equal(Path.Combine(busy, "Dummy Days"), NewPackPlace.Where(busy, "Dummy Days"));
        File.WriteAllText(Path.Combine(busy, "Dummy Days", "x.txt"), "x");
        Assert.Equal(Path.Combine(busy, "Dummy Days 2"), NewPackPlace.Where(busy, "Dummy Days"));
    }

    [Fact]
    public void ANameWindowsWouldNotTakeAsAFolderIsCleaned()
    {
        Assert.Equal("Bad name", NewPackPlace.FolderName("Bad: name?"));
        Assert.Equal("Modpack", NewPackPlace.FolderName("<>|"));
        Assert.Equal("Dots", NewPackPlace.FolderName("Dots..."));
    }
}

/// <summary>
/// The editor with no pack open (1.10.0, the author: "Locking the UI until there's a modpack open ... 2 big
/// buttons, one for creating a new modpack ... and one for loading an existing one, as well as recent ones shown on
/// a list below"). Held in the real window, started as a person starts it:
/// <list type="bullet">
/// <item>the start page and nothing of the tabs; Save and Validate cannot run, Options and Help can - control: the
/// harness's usual start has the tabs and no start page;</item>
/// <item>both buttons are on screen, side by side, whole;</item>
/// <item>New with a folder that has other things in it: the pack made in a folder of its name inside it, saved,
/// open, the tabs back;</item>
/// <item>the recent list: a pack that is there opens; one that is gone is greyed, says so, and its ✕ takes it off
/// the list while its folder stays.</item>
/// </list>
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class StartPageTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-start-" + Guid.NewGuid().ToString("N"));

    public StartPageTests(ITestOutputHelper o)
    {
        _out = o;
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    private static void AsAPersonStartsIt(Action<MainWindow> body)
    {
        TestMode.StartsWithNoPack = true;
        try { WindowHarness.Run(body); }
        finally { TestMode.StartsWithNoPack = false; }
    }

    private static IEnumerable<T> Under<T>(DependencyObject root) where T : DependencyObject
    {
        int n = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T hit) yield return hit;
            foreach (var deeper in Under<T>(child)) yield return deeper;
        }
    }

    private static Rect OnWindow(FrameworkElement e, Window w)
        => e.TransformToAncestor(w).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));

    /// <summary>The mean of a pixel's red, green and blue in a BGRA picture.</summary>
    private static double Brightness(byte[] px, int width, int x, int y)
    {
        int i = (y * width + x) * 4;
        return (px[i] + px[i + 1] + px[i + 2]) / 3.0;
    }

    [Fact]
    public void WithNoPackOpenThereIsTheStartPageAndNothingOfTheTabs()
    {
        AsAPersonStartsIt(window =>
        {
            var vm = (MainViewModel)window.DataContext;
            var start = (FrameworkElement)window.FindName("StartPage");
            var tabs = (FrameworkElement)window.FindName("MainTabs");
            window.UpdateLayout();
            Assert.False(vm.IsPackOpen);
            Assert.True(start.IsVisible, "the start page is not shown");
            Assert.False(tabs.IsVisible, "the tabs are shown with no pack open");
            Assert.False(vm.SavePackCommand.CanExecute(null));
            Assert.False(vm.ValidateCommand.CanExecute(null));
            Assert.False(vm.ExportPackCommand.CanExecute(null));
            Assert.True(vm.NewPackCommand.CanExecute(null));
            Assert.True(vm.OpenPackCommand.CanExecute(null));

            // The menus stay: every top menu can be opened.
            var menu = Under<Menu>(window).First();
            var tops = menu.Items.OfType<MenuItem>().ToList();
            Assert.True(tops.Count >= 4);
            Assert.All(tops, m => Assert.True(m.IsEnabled, $"the {m.Header} menu is greyed"));

            // The two buttons: on screen, side by side, whole.
            var newButton = (FrameworkElement)start.FindName("StartNewButton");
            var openButton = (FrameworkElement)start.FindName("StartOpenButton");
            var a = OnWindow(newButton, window);
            var b = OnWindow(openButton, window);
            var page = OnWindow(start, window);
            _out.WriteLine($"New at {a}, Open at {b}, the page {page}");
            Assert.True(a.Width > 150 && a.Height > 80 && b.Width > 150 && b.Height > 80, "the buttons are not big");
            Assert.True(page.Contains(a) && page.Contains(b), "a button is cut by the page");
            Assert.True(Math.Abs(a.Top - b.Top) < 1 && b.Left >= a.Right, "the buttons are not side by side");
        });

        // Control: the harness's own start - an untitled pack ready to edit - has the tabs and no start page.
        WindowHarness.Run(window =>
        {
            window.UpdateLayout();
            Assert.True(((MainViewModel)window.DataContext).IsPackOpen);
            Assert.False(((FrameworkElement)window.FindName("StartPage")).IsVisible);
            Assert.True(((FrameworkElement)window.FindName("MainTabs")).IsVisible);
        });
    }

    /// <summary>
    /// ModForge's logo (2026-12-08) heads the start page, drawn whole: the star's pink, the outline's navy and the white
    /// rim are all there, and every side of its picture is clear, so nothing of it is cut. The control: the empty
    /// page round it has none of the star's pink.
    /// </summary>
    [Fact]
    public void TheStartPageIsHeadedByTheLogoDrawnWhole()
    {
        AsAPersonStartsIt(window =>
        {
            var start = (FrameworkElement)window.FindName("StartPage");
            window.UpdateLayout();
            var logo = (Image)start.FindName("StartLogo");
            Assert.True(logo.IsVisible, "the logo is not shown");
            var title = start.FindName("StartNewButton") as FrameworkElement;
            Assert.True(OnWindow(logo, window).Bottom <= OnWindow(title!, window).Top, "the logo is not above the buttons");

            // An Image whose picture did not load is drawn 0 wide whatever its Width says (the first run: its address
            // named no assembly, which the editor finds and the harness did not).
            Assert.True(logo.ActualWidth > 0 && logo.ActualHeight > 0, "the logo's picture did not load");
            // The window as drawn, once, and the logo's square read out of it. Not RenderTargetBitmap.Render(logo):
            // that draws an element at its own place in its parent, so a 96 px bitmap of it held nothing (the
            // second run: the logo loaded and read as empty).
            var root = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
            int W = (int)Math.Ceiling(root.ActualWidth), H = (int)Math.Ceiling(root.ActualHeight);
            var shot = new System.Windows.Media.Imaging.RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
            shot.Render(root);
            var all = new byte[W * H * 4];
            shot.CopyPixels(all, W * 4, 0);
            var at = logo.TransformToAncestor(root).TransformBounds(new Rect(0, 0, logo.ActualWidth, logo.ActualHeight));
            int x0 = (int)Math.Round(at.Left), y0 = (int)Math.Round(at.Top), w = (int)Math.Round(at.Width), h = (int)Math.Round(at.Height);
            Assert.True(x0 > w && x0 + 2 * w < W && y0 >= 0 && y0 + h <= H, $"the logo at {at} is not inside the window {W}x{H} with room beside it");
            if (Environment.GetEnvironmentVariable("SMSMODFORGE_SHOT_DIR") is { Length: > 0 } shots)
            {
                Directory.CreateDirectory(shots);
                var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
                png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(shot));
                using var f = File.Create(Path.Combine(shots, $"start-page-{Environment.GetEnvironmentVariable("SMSMODFORGE_TEST_THEME") ?? "Light"}.png"));
                png.Save(f);
            }

            (int Pink, int Navy, int White) Count(int left)
            {
                int pink = 0, navy = 0, white = 0;
                for (int y = y0; y < y0 + h; y++)
                    for (int x = left; x < left + w; x++)
                    {
                        int i = (y * W + x) * 4;
                        byte b = all[i], g = all[i + 1], r = all[i + 2];
                        if (r > 180 && g < 110 && b > 110) pink++;      // the star's lit pink and its magenta
                        else if (r < 50 && g < 50 && b > 60 && b < 110) navy++;
                        else if (r > 245 && g > 245 && b > 245) white++;
                    }
                return (pink, navy, white);
            }
            var (pinkOn, navyOn, whiteOn) = Count(x0);
            _out.WriteLine($"logo {w}x{h} at {at}: pink {pinkOn}, navy {navyOn}, white {whiteOn}");
            Assert.True(pinkOn > w * h / 60, "the star's pink is missing");
            Assert.True(navyOn > w * h / 40, "the navy outline is missing");
            Assert.True(whiteOn > w * h / 80 || Brightness(all, W, x0 - 4, y0 + h / 2) > 235,
                        "the white rim is missing");   // on a white page the rim is the page's own white

            // Drawn whole: the logo's picture has a clear edge all round, so the Image shows it uncut.
            var src = (System.Windows.Media.Imaging.BitmapSource)logo.Source;
            var conv = new System.Windows.Media.Imaging.FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
            int sw = conv.PixelWidth, sh = conv.PixelHeight;
            var sp = new byte[sw * sh * 4];
            conv.CopyPixels(sp, sw * 4, 0);
            int edge = 0;
            for (int k = 0; k < sw; k++)
                edge += (sp[k * 4 + 3] > 0 ? 1 : 0) + (sp[((sh - 1) * sw + k) * 4 + 3] > 0 ? 1 : 0);
            for (int k = 0; k < sh; k++)
                edge += (sp[(k * sw) * 4 + 3] > 0 ? 1 : 0) + (sp[(k * sw + sw - 1) * 4 + 3] > 0 ? 1 : 0);
            Assert.Equal(0, edge);

            // The control: the page beside the logo, as wide, has none of the star's pink.
            Assert.Equal(0, Count(x0 - w - 8).Pink);
            Assert.Equal(0, Count(x0 + w + 8).Pink);
        });
    }

    /// <summary>
    /// The editor's icon holds every size Windows asks for, the small ones drawn for their size (no sparks, thicker
    /// lines) rather than shrunk, and nothing touching an edge. The control: the 16 px frame is not the 256 px one
    /// shrunk.
    /// </summary>
    [Fact]
    public void TheIconHoldsEverySizeDrawnForItWithNothingCut()
    {
        string ico = Path.Combine(GameRun.RepoRoot(), "SMSModForge", "Resources", "SMSModForge.ico");
        using var fs = File.OpenRead(ico);
        var frames = new System.Windows.Media.Imaging.IconBitmapDecoder(fs, System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,
                                                                        System.Windows.Media.Imaging.BitmapCacheOption.OnLoad).Frames;
        var sizes = frames.Select(f => f.PixelWidth).OrderBy(s => s).ToList();
        _out.WriteLine("sizes: " + string.Join(", ", sizes));
        Assert.Equal(new[] { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 }, sizes);

        byte[] Pixels(System.Windows.Media.Imaging.BitmapSource f)
        {
            var c = new System.Windows.Media.Imaging.FormatConvertedBitmap(f, PixelFormats.Bgra32, null, 0);
            var p = new byte[c.PixelWidth * c.PixelHeight * 4];
            c.CopyPixels(p, c.PixelWidth * 4, 0);
            return p;
        }
        foreach (var f in frames)
        {
            int s = f.PixelWidth;
            var p = Pixels(f);
            for (int k = 0; k < s; k++)
                foreach (int i in new[] { k * 4, ((s - 1) * s + k) * 4, (k * s) * 4, (k * s + s - 1) * 4 })
                    Assert.True(p[i + 3] == 0, $"the {s} px icon touches its edge");
        }

        // The control: 256 shrunk to 16 is another picture than the 16 drawn for it.
        var big = frames.Single(f => f.PixelWidth == 256);
        var shrunk = new System.Windows.Media.Imaging.TransformedBitmap(big, new ScaleTransform(16.0 / 256, 16.0 / 256));
        var a = Pixels(shrunk);
        var b = Pixels(frames.Single(f => f.PixelWidth == 16));
        int differ = 0;
        for (int i = 0; i < a.Length; i++) if (Math.Abs(a[i] - b[i]) > 40) differ++;
        Assert.True(differ > 40, $"the 16 px icon is the big one shrunk ({differ} values differ)");
    }

    [Fact]
    public void NewInAFolderWithOtherThingsInItMakesThePackInAFolderOfItsName_AndOpensIt()
    {
        string folder = Path.Combine(_dir, "My mods");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "readme.txt"), "not a pack");
        AsAPersonStartsIt(window =>
        {
            var vm = (MainViewModel)window.DataContext;
            vm.ChooseNewPack = () => (folder, "Dummy Days");
            vm.NewPackCommand.Execute(null);
            WindowHarness.Pump();
            window.UpdateLayout();

            string expected = Path.Combine(folder, "Dummy Days");
            _out.WriteLine($"made in {vm.PackRoot}");
            Assert.Equal(expected, vm.PackRoot);
            Assert.True(File.Exists(Path.Combine(expected, PackRepository.ManifestFileName)), "the pack was not saved");
            Assert.Equal("Dummy Days", vm.PackName);
            Assert.True(vm.IsPackOpen);
            Assert.True(((FrameworkElement)window.FindName("MainTabs")).IsVisible);
            Assert.False(((FrameworkElement)window.FindName("StartPage")).IsVisible);
            Assert.False(vm.HasUnsavedChanges);
            Assert.True(File.Exists(Path.Combine(folder, "readme.txt")), "what was in the folder was touched");
            Assert.Contains(expected, vm.RecentFiles, StringComparer.OrdinalIgnoreCase);

            // Control: cancelled, nothing is made.
            vm.ChooseNewPack = () => null;
            vm.NewPackCommand.Execute(null);
            WindowHarness.Pump();
            Assert.Equal(expected, vm.PackRoot);
        });
    }

    [Fact]
    public void ThePacksOpenedLatelyAreListed_AGoneOneGreyedAndTakenOffByItsX()
    {
        string here = Path.Combine(_dir, "Here");
        Directory.CreateDirectory(here);
        PackRepository.Save(PackRepository.CreateEmpty("Still here"), here);
        string gone = Path.Combine(_dir, "Gone");
        RecentFilesService.Add(gone);
        RecentFilesService.Add(here);
        try
        {
            AsAPersonStartsIt(window =>
            {
                var vm = (MainViewModel)window.DataContext;
                window.UpdateLayout();
                var start = (FrameworkElement)window.FindName("StartPage");
                var list = (ItemsControl)start.FindName("StartRecentList");
                Assert.True(list.IsVisible);
                var rows = vm.RecentPacks;
                var there = rows.Single(r => r.Path == here);
                var missing = rows.Single(r => r.Path == gone);
                Assert.Equal("Still here", there.Name);
                Assert.True(there.Exists);
                Assert.False(missing.Exists);

                // On screen: the gone one's button greyed, with its line saying so; the other one live.
                var buttons = Under<Button>(list).Where(b => b.CommandParameter is string).ToList();
                var openHere = buttons.Single(b => (string)b.CommandParameter == here && b.Content is StackPanel);
                var openGone = buttons.Single(b => (string)b.CommandParameter == gone && b.Content is StackPanel);
                Assert.True(openHere.IsEnabled);
                Assert.False(openGone.IsEnabled);
                Assert.Contains(Under<TextBlock>(openGone), t => t.IsVisible && t.Text == SMSModForge.Localization.Loc.T("start.recent.missing"));
                Assert.DoesNotContain(Under<TextBlock>(openHere), t => t.IsVisible && t.Text == SMSModForge.Localization.Loc.T("start.recent.missing"));

                // Its x: off the list.
                var x = buttons.Single(b => (string)b.CommandParameter == gone && b.Content is string);
                x.Command.Execute(x.CommandParameter);
                WindowHarness.Pump();
                Assert.DoesNotContain(vm.RecentPacks, r => r.Path == gone);

                // The one that is there: opened.
                openHere.Command.Execute(openHere.CommandParameter);
                WindowHarness.Pump();
                window.UpdateLayout();
                Assert.Equal(here, vm.PackRoot);
                Assert.Equal("Still here", vm.PackName);
                Assert.True(((FrameworkElement)window.FindName("MainTabs")).IsVisible);
                typeof(MainViewModel).GetMethod("MarkSaved", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(vm, null);
            });
        }
        finally
        {
            RecentFilesService.Remove(here);
            RecentFilesService.Remove(gone);
        }
    }
}
