using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.View.Controls;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;
using Path = System.IO.Path;

namespace SMSModForge.Tests;

/// <summary>
/// The place preview shows its look straight from the card (after 1.10.1, the author: "what's so different between
/// full screen and normal previews that I get such an FPS drop on full screen, even with a powerful GPU?"), in the
/// page's box and over the whole window, and what it shows is exactly the look it was given back before - every
/// byte, read off the window's own picture. Control: the same place with the bloom off is another picture, so the
/// comparison sees a difference when there is one; and the way before (<see cref="PlacePreview.SharedLookOffForTests"/>)
/// is not shown from the card.
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class PlaceSharedLookTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-sharedlook-" + Guid.NewGuid().ToString("N"));

    public PlaceSharedLookTests(ITestOutputHelper o)
    {
        _out = o;
        Directory.CreateDirectory(Path.Combine(_dir, "Art"));
    }

    public void Dispose()
    {
        PlacePreview.SharedLookOffForTests = false;
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private void Png(string rel, int w, int h)
    {
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                px[i] = (byte)(x * 255 / w); px[i + 1] = (byte)(y * 255 / h); px[i + 2] = (byte)((x / 32 + y / 32) % 2 * 200 + 30); px[i + 3] = 255;
            }
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4)));
        using var fs = File.Create(Path.Combine(_dir, rel));
        enc.Save(fs);
    }

    private static byte[] Bytes(BitmapSource picture)
    {
        var converted = picture.Format == PixelFormats.Bgra32 ? picture : new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0);
        var px = new byte[converted.PixelWidth * converted.PixelHeight * 4];
        converted.CopyPixels(px, converted.PixelWidth * 4, 0);
        return px;
    }

    private static int Differ(byte[] a, byte[] b) => a.Length != b.Length ? int.MaxValue : Enumerable.Range(0, a.Length).Count(i => a[i] != b[i]);

    /// <summary>A monitor plugged into another card than the previews', and one plugged into theirs: where each is
    /// on the desktop, in pixels; null for none.</summary>
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public int Left, Top, Right, Bottom;
        public int WorkLeft, WorkTop, WorkRight, WorkBottom;
        public uint Flags;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    /// <summary>As WPF finds them: Direct3D 9's adapters, one a monitor - where each is, its HMONITOR, and whether
    /// its card is the previews'.</summary>
    private System.Collections.Generic.List<(Rect At, IntPtr Monitor, bool Mine)> Monitors(SMSModForge.Rendering.Gpu.GpuDevice gpu)
    {
        var found = new System.Collections.Generic.List<(Rect, IntPtr, bool)>();
        var card = gpu.AdapterLuid!.Value;
        foreach (var (ordinal, low, high, monitor) in SMSModForge.Rendering.Gpu.GpuSharedPicture.Adapters9())
        {
            var info = new MonitorInfo { Size = System.Runtime.InteropServices.Marshal.SizeOf<MonitorInfo>() };
            if (!GetMonitorInfo(monitor, ref info)) continue;
            var r = new Rect(info.Left, info.Top, info.Right - info.Left, info.Bottom - info.Top);
            bool mine = low == card.LowPart && high == card.HighPart;
            _out.WriteLine($"Direct3D 9 adapter {ordinal}: the monitor at {r}, its card {high:X}:{low:X}{(mine ? ", the previews'" : "")}");
            found.Add((r, monitor, mine));
        }
        return found;
    }

    /// <summary>
    /// The look is shown straight from the card on every monitor WPF draws with the previews' card, and handed over
    /// the way before on one it draws with another card (which cannot take the previews' picture) - shown either way.
    /// WPF picks the card by Direct3D 9's adapter of the window's monitor. On the author's PC that is the graphics card
    /// for all three monitors, the two plugged into the processor's own graphics included (Windows draws for them on
    /// the card and copies), so the window is moved to each and the look must be the card's on each. Control: asked
    /// about Windows' software renderer, which no monitor is on, every monitor is "another card".
    /// </summary>
    [Fact]
    public void TheLookIsShownFromTheCardOnEveryMonitorItsCardDraws()
    {
        var gpu = SMSModForge.Rendering.Gpu.GpuDevice.Shared;
        Assert.True(gpu != null, "no graphics card device: " + SMSModForge.Rendering.Gpu.GpuDevice.SharedFailure);
        var monitors = Monitors(gpu!);
        Assert.NotEmpty(monitors);
        using var software = SMSModForge.Rendering.Gpu.GpuDevice.TryCreate(true, out string? why) ?? throw new Xunit.Sdk.XunitException("no software device: " + why);
        foreach (var (at, monitor, mine) in monitors)
        {
            Assert.Equal(mine, SMSModForge.Rendering.Gpu.GpuSharedPicture.OnMonitor(gpu!, monitor));
            Assert.False(SMSModForge.Rendering.Gpu.GpuSharedPicture.OnMonitor(software, monitor),
                         $"the monitor at {at} is taken for one of the software renderer's - the question sees no card");
        }
        Png("Art/base.png", 1024, 568);
        var pack = PackRepository.CreateEmpty("sharedlook.pack");
        pack.Places.Add(new PlaceDef { Key = "p", InternalName = "P", DisplayName = "P", BaseSprite = "Art/base.png" });
        PackRepository.Save(pack, _dir);
        Assert.NotNull(PreviewBackdropManager.All.First(d => !d.IsNone).SceneWaited());
        var wasQuality = PreviewQualityManager.Current;
        var wasRenderer = PreviewRendererManager.Current;
        try
        {
            WindowHarness.Run(window =>
            {
                var vm = (MainViewModel)window.DataContext;
                vm.OpenPackFromPath(_dir);
                ((TabControl)window.FindName("MainTabs")).SelectedIndex = MainTab.Places;
                WindowHarness.Pump();
                vm.SelectedPlace = vm.Places.First();
                WindowHarness.Pump();
                var place = (PlacePreview)window.FindName("PlacePreviewMain");
                PreviewQualityManager.Apply(PreviewQualityManager.All.First(q => q.Name == "Ultra"));
                PreviewRendererManager.Apply(PreviewRendererManager.All.First(r => r.Name == "Card"));
                ((CheckBox)window.FindName("PlaceShaders")).IsChecked = false;
                foreach (var n in new[] { "PlaceLookBloom", "PlaceLookFlares", "PlaceLookColour", "PlaceLookLights" })
                    ((CheckBox)window.FindName(n)).IsChecked = true;

                // The window inside a monitor, and a look drawn there (the bloom put off and on: each a new look).
                bool SharedOn(Rect monitor)
                {
                    var dpi = VisualTreeHelper.GetDpi(window);
                    window.Left = (monitor.X + 40) / dpi.DpiScaleX; window.Top = (monitor.Y + 40) / dpi.DpiScaleY;
                    window.Width = Math.Min(1400, monitor.Width - 80) / dpi.DpiScaleX; window.Height = Math.Min(900, monitor.Height - 80) / dpi.DpiScaleY;
                    WindowHarness.Pump();
                    // The monitor is read again every few seconds.
                    WindowHarness.Wait(TimeSpan.FromSeconds(3.5));
                    foreach (bool bloom in new[] { false, true })
                    {
                        int from = place.LookPasses;
                        place.LookBloom = bloom;
                        Assert.True(WindowHarness.Until(() => place.LookPasses > from, TimeSpan.FromSeconds(20)), "no new look came in");
                    }
                    Assert.True(place.LookShown, "the look is not drawn over the place");
                    var picture = place.LookPicture();
                    Assert.True(picture != null && picture.PixelWidth > 100, "the look on screen has no picture");
                    return place.LookShared;
                }

                Assert.True(WindowHarness.Until(() => place.CardDrawsScene, TimeSpan.FromSeconds(60)), "the card does not draw the place's scene (" + place.CardFailure + ")");
                foreach (var (at, _, mine) in monitors)
                {
                    bool shared = SharedOn(at);
                    _out.WriteLine($"the window on the monitor at {at}: the look shown from the card {shared}");
                    Assert.True(shared == mine, $"on the monitor at {at} the look is shown from the card: {shared}; its card is the previews': {mine} ({place.SharedFailure})");
                }
            });
        }
        finally
        {
            PreviewQualityManager.Apply(wasQuality);
            PreviewRendererManager.Apply(wasRenderer);
        }
    }

    [Fact]
    public void TheLookIsShownStraightFromTheCardAndIsTheLookAsBefore()
    {
        Png("Art/base.png", 1024, 568);
        var pack = PackRepository.CreateEmpty("sharedlook.pack");
        pack.Places.Add(new PlaceDef { Key = "p", InternalName = "P", DisplayName = "P", BaseSprite = "Art/base.png" });
        PackRepository.Save(pack, _dir);
        Assert.NotNull(PreviewBackdropManager.All.First(d => !d.IsNone).SceneWaited());
        Assert.True(SMSModForge.Rendering.Gpu.GpuDevice.Shared != null, "no graphics card device: " + SMSModForge.Rendering.Gpu.GpuDevice.SharedFailure);
        var wasQuality = PreviewQualityManager.Current;
        var wasRenderer = PreviewRendererManager.Current;
        try
        {
            WindowHarness.Run(window =>
            {
                var vm = (MainViewModel)window.DataContext;
                vm.OpenPackFromPath(_dir);
                ((TabControl)window.FindName("MainTabs")).SelectedIndex = MainTab.Places;
                WindowHarness.Pump();
                vm.SelectedPlace = vm.Places.First();
                WindowHarness.Pump();
                var place = (PlacePreview)window.FindName("PlacePreviewMain");
                PreviewQualityManager.Apply(PreviewQualityManager.All.First(q => q.Name == "Ultra"));
                PreviewRendererManager.Apply(PreviewRendererManager.All.First(r => r.Name == "Card"));
                // A still place: the shaders off, so each look of it is the same picture.
                ((CheckBox)window.FindName("PlaceShaders")).IsChecked = false;
                foreach (var n in new[] { "PlaceLookBloom", "PlaceLookFlares", "PlaceLookColour", "PlaceLookLights" })
                    ((CheckBox)window.FindName(n)).IsChecked = true;
                WindowHarness.Pump();
                Assert.True(WindowHarness.Until(() => place.CardDrawsScene, TimeSpan.FromSeconds(60)), "the card does not draw the place's scene (" + place.CardFailure + ")");

                // A new look, with the bloom as asked: changed to it (through the other way when it is already so), each
                // change drawing the look anew.
                byte[] Look(bool bloom)
                {
                    int from = place.LookPasses;
                    if (place.LookBloom == bloom)
                    {
                        place.LookBloom = !bloom;
                        Assert.True(WindowHarness.Until(() => place.LookPasses > from, TimeSpan.FromSeconds(20)), "no new look came in");
                    }
                    from = place.LookPasses;
                    place.LookBloom = bloom;
                    Assert.True(WindowHarness.Until(() => place.LookPasses > from, TimeSpan.FromSeconds(20)), "no new look came in");
                    WindowHarness.Wait(TimeSpan.FromMilliseconds(200));
                    return Bytes(place.LookPicture() ?? throw new Xunit.Sdk.XunitException("no look on screen to read"));
                }

                foreach (bool fullScreen in new[] { false, true })
                {
                    if (fullScreen)
                    {
                        window.EnterFullScreen(place);
                        WindowHarness.Pump();
                    }
                    PlacePreview.SharedLookOffForTests = false;
                    var shared = Look(true);
                    Assert.True(place.LookShared, $"the look is not shown straight from the card ({place.SharedFailure})");
                    var picture = place.LookPicture()!;
                    var viewport = (FrameworkElement)typeof(PlacePreview).GetField("_viewport", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(place)!;
                    var dpi = VisualTreeHelper.GetDpi(place);
                    _out.WriteLine($"{(fullScreen ? "full screen" : "the page's box")}: the card's picture {picture.PixelWidth} x {picture.PixelHeight}, the view {viewport.ActualWidth * dpi.DpiScaleX:0} x {viewport.ActualHeight * dpi.DpiScaleY:0} px");
                    Assert.Equal((int)Math.Round(viewport.ActualWidth * dpi.DpiScaleX), picture.PixelWidth);

                    var noBloom = Look(false);
                    PlacePreview.SharedLookOffForTests = true;
                    var before = Look(true);
                    Assert.False(place.LookShared, "with the way before asked for, the look is still shown straight from the card");
                    int off = Differ(shared, before), control = Differ(noBloom, before);
                    _out.WriteLine($"   bytes not the look as before: {off} of {before.Length}; with the bloom off: {control}");
                    Assert.True(control > before.Length / 100, $"the look without its bloom differs from the look at only {control} bytes - the comparison sees nothing");
                    Assert.True(off == 0, $"{off} of {before.Length} bytes of the look shown from the card are not the look as before");
                    PlacePreview.SharedLookOffForTests = false;
                }
                window.LeaveFullScreen();
                WindowHarness.Pump();
            });
        }
        finally
        {
            PlacePreview.SharedLookOffForTests = false;
            PreviewQualityManager.Apply(wasQuality);
            PreviewRendererManager.Apply(wasRenderer);
        }
    }
}
