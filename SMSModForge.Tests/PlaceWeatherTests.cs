using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Newtonsoft.Json.Linq;
using SMSModForge.Localization;
using SMSModForge.Model;
using SMSModForge.Rendering;
using SMSModForge.Rendering.Gpu;
using SMSModForge.Services;
using SMSModForge.View.Controls;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// The place preview's weather (2026-11-29, the author: "We could add weather in as toggleable as well, with a button
/// directly on the preview instead that changes between the weathers on the top right").
/// <para/>
/// Its colour: a weather plays its form's Volume through the preview's look, each part of it under the look's box for
/// that part of the level's own post-processing (the controller's ruling, 2026-11-30: the Volume changes the bloom as
/// well as the colour). Measured from the look's picture, on the graphics card and on the processor, Rain Outside
/// against Clear: with only the Colour box ticked the mean colour differs by more than two levels; with only the Bloom
/// box ticked it differs where the bloom shows; with the box unticked the two are the same to the byte (each test's
/// control). The place has a plain white base light, so the look is drawn with every post-processing box unticked too
/// (its lamps alone, which change nothing here) and the controls are read from the look's own picture.
/// <para/>
/// Its button (Task 9a): over the picture's top right, under the game's interface's day and mood (none of the
/// interface's pixels under it), only for a pack place whose Weather is Inside or Outside; pressed (its own click
/// handler), it goes Clear, Rain, Snow, Clear. The weather it shows plays its form's particle systems (the layers and
/// what they count; how each particle looks is Task 9b's), its sound in the editor's one player under the Ambient sound
/// tick, and its colour through the look (LookWeather). It is the session's: a new window starts Clear, another place
/// keeps it, and the pack is never touched. Each with a control that comes out the other way.
/// <para/>
/// How each particle looks (Task 9b), measured from the scene's picture as the card draws it and as WPF draws it (what the
/// processor's look takes): the rain drawn along its fall, the snow's glow added to what is there and never darkening it,
/// an unlit particle's light untouched by the place's lights, each picture read as the game reads it, the wind drawing no
/// square of its own, and WPF's form of each blend within its stated bound of the card's. The weather does not drift with
/// the cursor, the Ambient effects tick leaves it, a preview without the button plays none, and over the placeholder the
/// button still says what is heard.
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed partial class PlaceWeatherTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-weather-" + Guid.NewGuid().ToString("N"));

    public PlaceWeatherTests(ITestOutputHelper o)
    {
        _out = o;
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    /// <summary>A place set to Outside over a picture of every hue across and every brightness down, as large as
    /// the game's screen and past it, with a white base light of strength 1 (it keeps every colour as it is).</summary>
    private void WritePack()
    {
        const int w = 2048, h = 1136;
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                double hue = x * 6.0 / w, level = 1.0 - (double)y / h;
                double f = hue - Math.Floor(hue);
                double r = 0, g = 0, b = 0;
                switch ((int)hue % 6)
                {
                    case 0: r = 1; g = f; break;
                    case 1: r = 1 - f; g = 1; break;
                    case 2: g = 1; b = f; break;
                    case 3: g = 1 - f; b = 1; break;
                    case 4: r = f; b = 1; break;
                    default: r = 1; b = 1 - f; break;
                }
                // Toward grey as well as down, so the picture has dark, middle and light, saturated and not.
                double grey = 0.35 * (double)y / h;
                int i = (y * w + x) * 4;
                px[i] = (byte)Math.Round(255 * level * (b * (1 - grey) + grey * 0.5));
                px[i + 1] = (byte)Math.Round(255 * level * (g * (1 - grey) + grey * 0.5));
                px[i + 2] = (byte)Math.Round(255 * level * (r * (1 - grey) + grey * 0.5));
                px[i + 3] = 255;
            }
        Directory.CreateDirectory(Path.Combine(_dir, "Places"));
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4)));
        using (var fs = File.Create(Path.Combine(_dir, "Places", "front.png"))) enc.Save(fs);
        var pack = PackRepository.CreateEmpty("weather.pack");
        var place = new PlaceDef
        {
            Key = "street", InternalName = "Street", DisplayName = "Street", BaseSprite = "Places/front.png", WeatherType = WeatherType.Outside,
        };
        place.GameObjects.Add(new GameObjectDef { Name = "Daylight", Light = new LightDef { Shape = LightDef.ShapeAmbient, Strength = 1f, Color = "#FFFFFF" } });
        pack.Places.Add(place);
        PackRepository.Save(pack, _dir);
    }

    private static void MarkSaved(MainViewModel vm)
        => typeof(MainViewModel).GetMethod("MarkSaved", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(vm, null);

    /// <summary>The look's picture once a look made after <paramref name="change"/> has come in (<see cref="LookShots.After"/>):
    /// the flares box switched and switched back. The flares stay as they were: off in these tests, and drawn only with the
    /// bloom anyway.</summary>
    private static LookShots.Shot LookAfter(PlacePreview p, Action change, string what)
    {
        bool was = p.LookFlares;
        return LookShots.After(p, change, what, flares => p.LookFlares = flares, !was, was);
    }

    /// <summary>The picture's mean level of each channel (red, green, blue).</summary>
    private static (double R, double G, double B) Mean(LookShots.Shot s)
    {
        double r = 0, g = 0, b = 0;
        int n = s.W * s.H;
        for (int i = 0; i < s.Px.Length; i += 4) { b += s.Px[i]; g += s.Px[i + 1]; r += s.Px[i + 2]; }
        return (r / n, g / n, b / n);
    }

    /// <summary>The largest channel difference at pixel <paramref name="i"/> (its first byte).</summary>
    private static int Apart(LookShots.Shot a, LookShots.Shot b, int i)
        => Math.Max(Math.Abs(a.Px[i] - b.Px[i]), Math.Max(Math.Abs(a.Px[i + 1] - b.Px[i + 1]), Math.Abs(a.Px[i + 2] - b.Px[i + 2])));

    private static int Differing(LookShots.Shot a, LookShots.Shot b)
        => a.Px.Length == b.Px.Length ? Enumerable.Range(0, a.Px.Length).Count(i => a.Px[i] != b.Px[i]) : -1;

    private sealed class Scene
    {
        public PlacePreview Preview = null!;
        public CheckBox Bloom = null!, Flares = null!, Colour = null!;
    }

    /// <summary>The pack open on the Places tab at Ultra, the body run once on the card and once on the processor
    /// (the look's two ways), the boxes and the weather put back after.</summary>
    private void Run(Action<Scene, string> body)
    {
        WritePack();
        Assert.NotNull(PreviewBackdropManager.All.First(d => !d.IsNone).SceneWaited());
        Assert.True(GpuDevice.Shared != null, "no graphics card device: " + GpuDevice.SharedFailure);
        var wasQuality = PreviewQualityManager.Current;
        var wasRenderer = PreviewRendererManager.Current;
        try
        {
            WindowHarness.Run(window =>
            {
                var vm = (MainViewModel)window.DataContext;
                window.Width = 1600;
                window.Height = 1000;
                var s = new Scene
                {
                    Preview = (PlacePreview)window.FindName("PlacePreviewMain"),
                    Bloom = (CheckBox)window.FindName("PlaceLookBloom"), Flares = (CheckBox)window.FindName("PlaceLookFlares"),
                    Colour = (CheckBox)window.FindName("PlaceLookColour"),
                };
                try
                {
                    vm.OpenPackFromPath(_dir);
                    ((TabControl)window.FindName("MainTabs")).SelectedIndex = MainTab.Places;
                    WindowHarness.Pump();
                    vm.SelectedPlace = vm.Places.First();
                    WindowHarness.Pump();
                    window.UpdateLayout();
                    Assert.NotNull(s.Preview.PlaceLightsNow);
                    PreviewQualityManager.Apply(PreviewQualityManager.All.First(q => q.Name == "Ultra"));
                    foreach (var renderer in new[] { "Card", "Processor" })
                    {
                        PreviewRendererManager.Apply(PreviewRendererManager.All.First(r => r.Name == renderer));
                        s.Preview.LookWeather = null;
                        body(s, renderer);
                        Assert.Equal(renderer == "Card", s.Preview.LookOnCard);
                    }
                }
                finally
                {
                    s.Preview.LookWeather = null;
                    s.Bloom.IsChecked = s.Flares.IsChecked = s.Colour.IsChecked = true;
                    MarkSaved(vm);
                }
            });
        }
        finally
        {
            PreviewQualityManager.Apply(wasQuality);
            PreviewRendererManager.Apply(wasRenderer);
        }
    }

    /// <summary>The colour part alone (the Bloom and Flares boxes unticked): Rain Outside's exposure, brightness,
    /// colour temperature and LUT move the picture's mean colour by more than two levels with the Colour box ticked;
    /// with it unticked the look (the lamps alone) is the clear one to the byte - and unticking it does change the
    /// look, or the control would see nothing.</summary>
    [Fact]
    public void TheWeatherChangesTheColourOnlyWithTheColourBox() => Run((s, renderer) =>
    {
        var p = s.Preview;
        s.Bloom.IsChecked = false;
        s.Flares.IsChecked = false;
        s.Colour.IsChecked = true;
        var clear = LookAfter(p, () => p.LookWeather = null, renderer + ", clear");
        var rain = LookAfter(p, () => p.LookWeather = ("Outside", "Rain"), renderer + ", rain outside");
        var (cr, cg, cb) = Mean(clear);
        var (rr, rg, rb) = Mean(rain);
        double apart = new[] { Math.Abs(rr - cr), Math.Abs(rg - cg), Math.Abs(rb - cb) }.Max();
        _out.WriteLine($"{renderer}, the Colour box alone: clear mean {cr:F2},{cg:F2},{cb:F2}; rain outside {rr:F2},{rg:F2},{rb:F2} - {apart:F2} levels apart at most ({clear.W}x{clear.H})");
        Assert.True(apart > 2, $"{renderer}: with the Colour box ticked, rain outside is the clear look ({apart:F2} levels apart at most)");

        // The control: the Colour box unticked too, the weather changes nothing - to the byte.
        var clearOff = LookAfter(p, () => { p.LookWeather = null; s.Colour.IsChecked = false; }, renderer + ", clear, nothing ticked");
        var rainOff = LookAfter(p, () => p.LookWeather = ("Outside", "Rain"), renderer + ", rain outside, nothing ticked");
        int differing = Differing(clearOff, rainOff);
        _out.WriteLine($"{renderer}, the Colour box unticked: rain outside against clear, {differing} bytes differ");
        Assert.True(differing == 0, $"{renderer}: with the Colour box unticked the weather still changes the look ({differing} bytes differ)");
        Assert.False(clearOff.Px.SequenceEqual(clear.Px), $"{renderer}: unticking the Colour box changed nothing - the control sees nothing");
    });

    /// <summary>The bloom part alone (the Colour and Flares boxes unticked): where the bloom shows - the pixels the
    /// clear look's bloom moves by two levels or more, measured from its picture with the Bloom box ticked and not -
    /// Rain Outside's bloom (its intensity, threshold, tint and soft knee) moves the picture by more than two levels on
    /// average; with the Bloom box unticked too the look is the clear one to the byte.</summary>
    [Fact]
    public void TheWeathersBloomFollowsTheBloomBox() => Run((s, renderer) =>
    {
        var p = s.Preview;
        s.Colour.IsChecked = false;
        s.Flares.IsChecked = false;
        s.Bloom.IsChecked = true;
        var clear = LookAfter(p, () => p.LookWeather = null, renderer + ", clear, bloom");
        var rain = LookAfter(p, () => p.LookWeather = ("Outside", "Rain"), renderer + ", rain outside, bloom");
        var clearOff = LookAfter(p, () => { p.LookWeather = null; s.Bloom.IsChecked = false; }, renderer + ", clear, nothing ticked");
        var rainOff = LookAfter(p, () => p.LookWeather = ("Outside", "Rain"), renderer + ", rain outside, nothing ticked");

        // Where the bloom shows: the clear look with its bloom against without.
        int region = 0;
        double sum = 0;
        for (int i = 0; i < clear.Px.Length; i += 4)
        {
            if (Apart(clear, clearOff, i) < 2) continue;
            region++;
            sum += Apart(rain, clear, i);
        }
        double mean = region > 0 ? sum / region : 0;
        int differing = Differing(clearOff, rainOff);
        _out.WriteLine($"{renderer}, the Bloom box alone: the bloom shows at {region} of {clear.W * clear.H} pixels; there rain outside is {mean:F2} levels from clear on average"
                       + $" (all over: {Differing(clear, rain)} bytes differ); the Bloom box unticked too: {differing} bytes differ");
        Assert.True(region > clear.W * clear.H / 100, $"{renderer}: the bloom shows at only {region} pixels - the picture has nothing bright enough to measure it");
        Assert.True(mean > 2, $"{renderer}: with the Bloom box ticked, rain outside's bloom is the clear one where the bloom shows ({mean:F2} levels apart on average)");
        // The control: the Bloom box unticked too, the weather changes nothing - to the byte.
        Assert.True(differing == 0, $"{renderer}: with the Bloom box unticked the weather still changes the look ({differing} bytes differ)");
    });

    // ── The button (Task 9a) ────────────────────────────────────────────

    public static IEnumerable<object[]> Looks => new[] { new object[] { "Light" }, new object[] { "Neon" } };

    private static void Grey(string path, int w, int h)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var px = new byte[w * h * 4];
        for (int i = 0; i < px.Length; i += 4) { px[i] = px[i + 1] = px[i + 2] = 150; px[i + 3] = 255; }
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4)));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    /// <summary>A picture of the place's size, each pixel what <paramref name="at"/> gives it (straight BGRA).</summary>
    private static void Picture(string path, Func<int, int, (byte R, byte G, byte B, byte A)> at)
    {
        const int w = 2048, h = 1136;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var (r, g, b, a) = at(x, y);
                int i = (y * w + x) * 4;
                px[i] = b; px[i + 1] = g; px[i + 2] = r; px[i + 3] = a;
            }
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4)));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    /// <summary>Where the Hall's window is in its picture: nothing drawn there, so the inside weather behind it shows.</summary>
    private static readonly Int32Rect HallWindow = new(624, 268, 800, 600);

    /// <summary>The place's base light in the Lamp: a strong red-orange, every lit pixel's green and blue nearly gone.</summary>
    private const string LampColour = "#FF4020";

    /// <summary>
    /// Places over pictures as large as the game's screen and past it: Street (its Weather Outside), Attic (Inside) and
    /// Plain (None) over one grey; Hall (Inside) over the grey with a window in its middle where nothing is drawn; Night
    /// (Outside) dark on its left half and white on its right; Lamp (Outside) dark, under a red-orange base light - and Lost
    /// (Outside), whose picture is not there, when asked; and the game's Beach extended, when asked. None keeps the beach's
    /// audio or its seagulls: what plays is the weather's alone.
    /// </summary>
    private void WritePlaces(bool extendsTheBeach = false, bool lost = false, bool standIn = false)
    {
        Grey(Path.Combine(_dir, "Places", "grey.png"), 2048, 1136);
        Picture(Path.Combine(_dir, "Places", "window.png"), (x, y) =>
            x >= HallWindow.X && x < HallWindow.X + HallWindow.Width && y >= HallWindow.Y && y < HallWindow.Y + HallWindow.Height
                ? ((byte)0, (byte)0, (byte)0, (byte)0) : ((byte)150, (byte)150, (byte)150, (byte)255));
        Picture(Path.Combine(_dir, "Places", "night.png"), (x, _) => x < 1024 ? ((byte)20, (byte)20, (byte)20, (byte)255) : ((byte)255, (byte)255, (byte)255, (byte)255));
        Picture(Path.Combine(_dir, "Places", "dark.png"), (_, _) => ((byte)40, (byte)40, (byte)40, (byte)255));
        var pack = PackRepository.CreateEmpty("weather-button.pack");
        foreach (var (key, name, weather, art) in new[]
                 {
                     ("street", "Street", WeatherType.Outside, "grey"), ("attic", "Attic", WeatherType.Inside, "grey"), ("plain", "Plain", WeatherType.None, "grey"),
                     ("hall", "Hall", WeatherType.Inside, "window"), ("night", "Night", WeatherType.Outside, "night"), ("lamp", "Lamp", WeatherType.Outside, "dark"),
                     ("glass", "Glass", WeatherType.Inside, "window"), ("dusk", "Dusk", WeatherType.Outside, "dark"),
                 })
            pack.Places.Add(new PlaceDef { Key = key, InternalName = name, DisplayName = name, BaseSprite = $"Places/{art}.png", WeatherType = weather });
        // Glass (Inside): the Hall's window with the grey picture behind the inside weather (order -20, the weather's -13): the drops'
        // trails seen against grey through the window. Dusk (Outside): dark, with no light - only the weather is bright there.
        pack.Places.Single(p => p.Key == "glass").GameObjects.Add(new GameObjectDef { Name = "Behind", Sprite = "Places/grey.png", SortingOrder = -20 });
        // Night has a back picture as well (behind its opaque front): the place's back picture drifts with the cursor.
        pack.Places.Single(p => p.Key == "night").SecondarySprite = "Places/grey.png";
        pack.Places.Single(p => p.Key == "lamp").GameObjects.Add(new GameObjectDef
        {
            Name = "Lamplight", Light = new LightDef { Shape = LightDef.ShapeAmbient, Strength = 1f, Color = LampColour },
        });
        if (lost) pack.Places.Add(new PlaceDef { Key = "lost", InternalName = "Lost", DisplayName = "Lost", BaseSprite = "Places/not-there.png", WeatherType = WeatherType.Outside });
        if (standIn)
        {
            // A character to stand in a place (PlaceStandInTests' figure).
            int size = InGameSuitePacks.Looks.Size;
            string figure = InGameSuitePacks.PngOf(_dir, "Busts/figure.png", size, size,
                                                   (x, y) => Color.FromArgb(InGameSuitePacks.Looks.FigureAt(x, y).A, 170, 170, 170));
            var outfit = new OutfitDef { Key = "plain", GameObjectName = "StandInFigure", BlinkEnabled = false, BaseSprite = figure,
                                         Mouth = { Enabled = false }, Expression = { Enabled = false } };
            outfit.Particles.Clear();
            pack.Characters.Add(new CharacterDef { Key = "fig", Name = "Fig", DisplayName = "Fig", Pronouns = Pronouns.Neutral,
                                                   BustSource = BustSource.Pack, Outfits = { outfit } });
        }
        if (extendsTheBeach) pack.VanillaExtensions.Add(new VanillaPlaceExtensionDef { Source = "vanilla:14_Beach" });
        PackRepository.Save(pack, _dir);
    }

    private sealed class Room
    {
        public MainWindow Window = null!;
        public MainViewModel Vm = null!;
        public PlacePreview Preview = null!;
        public Button Button => Preview.WeatherButtonForTests;

        /// <summary>The pack place of that key on the page.</summary>
        public void Show(string key)
        {
            Vm.SelectedPlace = Vm.Places.First(p => p.Key == key);
            Settle(Window);
        }

        /// <summary>The weather button pressed: the method a mouse's click on it calls, which raises its Click - the
        /// button's own handler, nothing else.</summary>
        public void Press()
        {
            Assert.True(Button.IsVisible, "the weather button is not on screen to press");
            typeof(ButtonBase).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Button, null);
            Settle(Window);
        }

        /// <summary>The button pressed until it shows <paramref name="weather"/>.</summary>
        public void PressTo(PreviewWeather weather)
        {
            for (int i = 0; i < 3 && Vm.PlaceWeather != weather; i++) Press();
            Assert.Equal(weather, Vm.PlaceWeather);
        }
    }

    private static void Settle(Window window)
    {
        WindowHarness.Pump();
        window.UpdateLayout();
        WindowHarness.Pump();
    }

    /// <summary>The pack open on the Places tab with Street shown, in the look named, the Ambient sound and effects ticks
    /// on; what opening it filled in counted as saved, so only what the test does is unsaved.</summary>
    private void InRoom(string look, Action<Room> body, bool extendsTheBeach = false, bool lost = false, bool standIn = false)
    {
        WritePlaces(extendsTheBeach, lost, standIn);
        bool wasSound = EditorPrefs.PlaceAmbientSound, wasEffects = EditorPrefs.PlaceAmbientEffects;
        EditorPrefs.PlaceAmbientSound = true;
        EditorPrefs.PlaceAmbientEffects = true;
        try
        {
            WindowHarness.Run(window =>
            {
                var before = ThemeManager.Current;
                var vm = (MainViewModel)window.DataContext;
                window.Width = 1600;
                window.Height = 1000;
                try
                {
                    ThemeManager.Apply(ThemeManager.All.Single(t => t.Name == look));
                    vm.OpenPackFromPath(_dir);
                    ((TabControl)window.FindName("MainTabs")).SelectedIndex = MainTab.Places;
                    WindowHarness.Pump();
                    var room = new Room { Window = window, Vm = vm, Preview = (PlacePreview)window.FindName("PlacePreviewMain") };
                    room.Show("street");
                    MarkSaved(vm);
                    WindowHarness.Pump();
                    body(room);
                }
                finally
                {
                    window.LeaveFullScreen();
                    ThemeManager.Apply(before);
                    MarkSaved(vm);
                }
            });
        }
        finally
        {
            EditorPrefs.PlaceAmbientSound = wasSound;
            EditorPrefs.PlaceAmbientEffects = wasEffects;
        }
    }

    /// <summary>The words on the button, as it draws them.</summary>
    private static string Words(Button b)
    {
        var words = new List<string>();
        void Walk(object node)
        {
            if (node is TextBlock t && !string.IsNullOrWhiteSpace(t.Text)) words.Add(t.Text);
            if (node is DependencyObject d)
                foreach (object child in LogicalTreeHelper.GetChildren(d)) Walk(child);
        }
        Walk(b);
        return string.Join(" ", words);
    }

    private static string[] Ids(PlacePreview p) => p.WeatherLayers.Select(l => l.System.Id).ToArray();

    private static Rect BoundsIn(FrameworkElement e, Visual ancestor)
        => e.TransformToAncestor(ancestor).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));

    /// <summary>A rectangle of the picture (in the preview's own pixels) on the canvas - the game's 1920x1080 screen - by
    /// where the canvas's corners are drawn in the picture.</summary>
    private static Rect OnCanvas(PlacePreview p, Rect inPreview)
    {
        var picture = p.PanelsDrawnAt.Picture;
        var (tl, br) = p.ViewDrawnAt;
        double sx = 1920 / (br.X - tl.X), sy = 1080 / (br.Y - tl.Y);
        return new Rect((inPreview.X - picture.X - tl.X) * sx, (inPreview.Y - picture.Y - tl.Y) * sy, inPreview.Width * sx, inPreview.Height * sy);
    }

    /// <summary>How many of the game's interface's pixels (drawn over the preview: its alpha above 16) are under a
    /// rectangle of the canvas.</summary>
    private static int InterfaceUnder(BitmapSource hud, Rect canvas)
    {
        var pbgra = new FormatConvertedBitmap(hud, PixelFormats.Pbgra32, null, 0);
        int w = pbgra.PixelWidth, h = pbgra.PixelHeight;
        var px = new byte[w * h * 4];
        pbgra.CopyPixels(px, w * 4, 0);
        double sx = w / 1920.0, sy = h / 1080.0;
        int x0 = Math.Max(0, (int)Math.Floor(canvas.Left * sx)), x1 = Math.Min(w, (int)Math.Ceiling(canvas.Right * sx));
        int y0 = Math.Max(0, (int)Math.Floor(canvas.Top * sy)), y1 = Math.Min(h, (int)Math.Ceiling(canvas.Bottom * sy));
        int n = 0;
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
                if (px[(y * w + x) * 4 + 3] > 16) n++;
        return n;
    }

    /// <summary>The button on screen at the picture's top right - the right edge within 16 pixels of
    /// <paramref name="rightEdge"/> (the picture's, or the panel over its right side), its top in the picture's top
    /// quarter - over none of the game's interface. Control: the interface is in the button's columns above it (the day and
    /// the mood): standing at the picture's top, it would cover some.</summary>
    private void AssertAtTheTopRight(Room r, string where, double? rightEdge = null)
    {
        var p = r.Preview;
        Assert.True(r.Button.IsVisible && r.Button.ActualWidth > 0, $"{where}: the weather button is not on screen");
        var picture = p.PanelsDrawnAt.Picture;
        var button = BoundsIn(r.Button, p);
        double right = rightEdge ?? picture.Right;
        _out.WriteLine($"{where}: the button at ({button.X:F0},{button.Y:F0} {button.Width:F0}x{button.Height:F0}) in the picture ({picture.X:F0},{picture.Y:F0} {picture.Width:F0}x{picture.Height:F0}), its right edge against {right:F0}");
        Assert.True(picture.Contains(button), $"{where}: the button is not inside the picture");
        Assert.True(Math.Abs(button.Right - right) <= 16, $"{where}: the button's right edge is at {button.Right:F0}, not at {right:F0}");
        Assert.True(button.Top < picture.Top + picture.Height / 4, $"{where}: the button is not in the picture's top quarter");
        var hud = p.InterfacePicture ?? throw new Xunit.Sdk.XunitException(where + ": no interface drawn over the preview");
        int under = InterfaceUnder(hud, OnCanvas(p, button));
        var above = new Rect(button.X, picture.Top, button.Width, button.Bottom - picture.Top);
        int overIt = InterfaceUnder(hud, OnCanvas(p, above));
        _out.WriteLine($"{where}: the game's interface under the button: {under} pixels; in its columns from the picture's top down to it: {overIt}");
        Assert.True(overIt > 0, $"{where}: the control sees nothing - no interface in the button's columns above it");
        Assert.True(under == 0, $"{where}: the button covers {under} pixels of the game's interface");
    }

    [Theory, MemberData(nameof(Looks))]
    public void TheButtonIsThereOnlyForInsideOrOutside(string look) => InRoom(look, r =>
    {
        // Outside: at the picture's top right, saying Clear.
        AssertAtTheTopRight(r, look + ", Outside");
        Assert.Equal(PreviewWeather.Clear, r.Vm.PlaceWeather);
        Assert.Contains(Loc.T("preview.place.weather.clear"), Words(r.Button));
        Assert.False(string.IsNullOrEmpty(r.Button.ToolTip as string), "the button has no tooltip");

        // Inside: there too.
        r.Show("attic");
        AssertAtTheTopRight(r, look + ", Inside");

        // The control: None hides it, and its weather plays nothing there.
        r.Show("plain");
        Assert.False(r.Button.IsVisible, "the weather button is shown for a place whose Weather is None");

        // A place's Weather set to None while it is shown: gone at once; and back.
        r.Show("street");
        r.PressTo(PreviewWeather.Rain);
        Assert.NotEmpty(r.Preview.WeatherLayers);
        r.Vm.SelectedPlace!.WeatherType = WeatherType.None;
        Settle(r.Window);
        Assert.False(r.Button.IsVisible, "the place's Weather set to None, and the button is still shown");
        Assert.Empty(r.Preview.WeatherLayers);
        Assert.Null(r.Preview.LookWeather);
        r.Vm.SelectedPlace!.WeatherType = WeatherType.Outside;
        Settle(r.Window);
        Assert.True(r.Button.IsVisible, "the place's Weather set to Outside again, and the button is not back");
        Assert.Equal(new[] { "rainOutside" }, Ids(r.Preview));
    });

    [Theory, MemberData(nameof(Looks))]
    public void ItCyclesClearRainSnow(string look) => InRoom(look, r =>
    {
        Assert.Equal(PreviewWeather.Clear, r.Vm.PlaceWeather);
        Assert.Equal(PreviewWeather.Clear, r.Preview.Weather);
        foreach (var (want, key) in new[] { (PreviewWeather.Rain, "rain"), (PreviewWeather.Snow, "snow"), (PreviewWeather.Clear, "clear") })
        {
            string before = Words(r.Button);
            r.Press();
            _out.WriteLine($"{look}: pressed, \"{before}\" became \"{Words(r.Button)}\"");
            Assert.Equal(want, r.Vm.PlaceWeather);
            Assert.Equal(want, r.Preview.Weather);
            Assert.Contains(Loc.T("preview.place.weather." + key), Words(r.Button));
            Assert.NotEqual(before, Words(r.Button));
        }
        // A way of looking: the pack is as it was.
        WindowHarness.Pump();
        Assert.False(r.Vm.HasUnsavedChanges, "pressing the weather button changed the pack");
    });

    /// <summary>Whether particles were drawn in each eighth of the game's screen across, and in its top half and its
    /// bottom half: the weather falls over the whole of what the player sees.</summary>
    private void AssertAcrossTheScreen(PlacePreview.GameParticleLayer layer, string what)
    {
        var screen = new Rect(0, 0, 1920, 1080);
        var boxes = layer.DrawnBoxes.Where(b => b.IntersectsWith(screen)).ToList();
        int columns = Enumerable.Range(0, 8).Count(i => boxes.Any(b => b.IntersectsWith(new Rect(i * 240, 0, 240, 1080))));
        bool top = boxes.Any(b => b.IntersectsWith(new Rect(0, 0, 1920, 540))), bottom = boxes.Any(b => b.IntersectsWith(new Rect(0, 540, 1920, 540)));
        _out.WriteLine($"{what}: {layer.DrawnCount} drawn, {layer.OutCount} out, {boxes.Count} on the screen, in {columns} of its 8 columns, top half {top}, bottom half {bottom}");
        Assert.True(columns == 8 && top && bottom, $"{what} does not fall over the whole screen ({columns} of 8 columns, top {top}, bottom {bottom})");
    }

    /// <summary>Where the layer's particles are in the scene's list against the place's picture (the grey 2048x1136): the
    /// first and last of its items, and the picture's.</summary>
    private static (int First, int Last, int Picture) InTheScene(PlacePreview p, PlacePreview.GameParticleLayer layer)
    {
        var frame = p.DescribeNowForTests() ?? throw new Xunit.Sdk.XunitException("the scene could not be described");
        var items = frame.Items.Take(frame.Count).ToList();
        int picture = Enumerable.Range(0, items.Count).Single(i => items[i].Bitmap is { PixelWidth: 2048, PixelHeight: 1136 });
        var mine = Enumerable.Range(0, items.Count).Where(i => items[i].Kind == PlaceItemKind.Particle).ToList();
        Assert.NotEmpty(mine);
        return (mine.Min(), mine.Max(), picture);
    }

    [Theory, MemberData(nameof(Looks))]
    public void RainOutsideDrawsTheOutsideRain(string look) => InRoom(look, r =>
    {
        Assert.Empty(r.Preview.WeatherLayers);
        r.PressTo(PreviewWeather.Rain);
        Assert.Equal(new[] { "rainOutside" }, Ids(r.Preview));
        var rain = r.Preview.WeatherLayers.Single();
        Assert.True(WindowHarness.Until(() => rain.DrawnCount > 0, TimeSpan.FromSeconds(10)), "Rain outside, and no drop is drawn");
        AssertAcrossTheScreen(rain, look + ", rain outside");
        // At its sorting order, -1: in front of the place's picture (its front, at the place's order).
        var (first, last, picture) = InTheScene(r.Preview, rain);
        _out.WriteLine($"{look}: the place's picture (order {r.Vm.SelectedPlace!.BaseSortingOrder}) is item {picture}; the rain's order {rain.System.SortingOrder}, items {first}-{last}");
        Assert.True(first > picture, $"the outside rain (order {rain.System.SortingOrder}) is not drawn after the place's picture (order {r.Vm.SelectedPlace!.BaseSortingOrder})");
    });

    [Theory, MemberData(nameof(Looks))]
    public void RainInsideDrawsBothInsideSystems(string look) => InRoom(look, r =>
    {
        r.Show("attic");
        r.PressTo(PreviewWeather.Rain);
        Assert.Equal(new[] { "rainInside", "rainInsideDrops" }, Ids(r.Preview));
        var rain = r.Preview.WeatherLayers[0];
        var drops = r.Preview.WeatherLayers[1];
        Assert.True(WindowHarness.Until(() => rain.DrawnCount > 0, TimeSpan.FromSeconds(10)), "Rain inside, and no streak is drawn");
        AssertAcrossTheScreen(rain, look + ", rain inside");
        // The drops are out (they draw through their trails: Task 9b).
        Assert.True(WindowHarness.Until(() => drops.OutCount > 0, TimeSpan.FromSeconds(10)), "Rain inside, and the drops' system has none out");
        _out.WriteLine($"{look}: the drops' system: {drops.OutCount} out, {drops.DrawnCount} drawing themselves");
        // At their sorting order, -13: behind the place's picture - seen through its windows.
        var (first, last, picture) = InTheScene(r.Preview, rain);
        _out.WriteLine($"{look}: the place's picture (order {r.Vm.SelectedPlace!.BaseSortingOrder}) is item {picture}; the inside rain's order {rain.System.SortingOrder}, items {first}-{last}");
        Assert.True(last < picture, $"the inside rain (order {rain.System.SortingOrder}) is not drawn before the place's picture (order {r.Vm.SelectedPlace!.BaseSortingOrder})");
    });

    /// <summary>The layer drawn at moments a quarter of a second apart from <paramref name="from"/> until it has
    /// particles out near the screen (a system that sends one a second, without a start in full, has none at some): the
    /// moment, or NaN when it has none by <paramref name="to"/>.</summary>
    private static double FirstMomentWithSomeOut(PlacePreview p, PlacePreview.GameParticleLayer layer, double from, double to)
    {
        try
        {
            for (int k = 0; from + k * 0.25 <= to; k++)
            {
                double t = from + k * 0.25;
                p.AmbientClockForTests = () => t;
                layer.InvalidateVisual();
                Assert.True(WindowHarness.Until(() => layer.DrawnAt == p.AmbientStep, TimeSpan.FromSeconds(10)), $"the layer was not drawn at {t:F2} s");
                if (layer.OutCount > 0) return t;
            }
            return double.NaN;
        }
        finally { p.AmbientClockForTests = null; }
    }

    [Theory, MemberData(nameof(Looks))]
    public void SnowDrawsSnowAndWind(string look) => InRoom(look, r =>
    {
        foreach (var (key, form) in new[] { ("street", "Outside"), ("attic", "Inside") })
        {
            r.Show(key);
            r.PressTo(PreviewWeather.Snow);
            Assert.Equal(new[] { "snow" + form, "wind" + form }, Ids(r.Preview));
            var snow = r.Preview.WeatherLayers[0];
            var wind = r.Preview.WeatherLayers[1];
            Assert.True(WindowHarness.Until(() => snow.DrawnCount > 0, TimeSpan.FromSeconds(10)), $"Snow {form}, and no flake is drawn");
            AssertAcrossTheScreen(snow, $"{look}, snow {form}");
            // The wind: its sweeps counted when it has some out (how they look, Task 9b).
            double at = FirstMomentWithSomeOut(r.Preview, wind, PlacePreview.AmbientTestTime, PlacePreview.AmbientTestTime + 10);
            _out.WriteLine($"{look}, snow {form}: the wind has {wind.OutCount} out at {at:F2} s");
            Assert.False(double.IsNaN(at), $"Snow {form}: in ten seconds the wind had nothing out near the screen");
        }
    });

    [Fact]
    public void ClearDrawsNone() => InRoom("Light", r =>
    {
        void None(string what)
        {
            Assert.Empty(r.Preview.WeatherLayers);
            var frame = r.Preview.DescribeNowForTests() ?? throw new Xunit.Sdk.XunitException("the scene could not be described");
            int particles = frame.Items.Take(frame.Count).Count(i => i.Kind == PlaceItemKind.Particle);
            Assert.True(particles == 0, $"{what}: the scene holds {particles} particles");
            Assert.Null(r.Preview.LookWeather);
            Assert.Empty(r.Vm.AmbiencePlayer.Playing);
        }
        None("Clear");
        // The control: Rain has all of it.
        r.PressTo(PreviewWeather.Rain);
        Assert.NotEmpty(r.Preview.WeatherLayers);
        var frame = r.Preview.DescribeNowForTests()!;
        Assert.True(frame.Items.Take(frame.Count).Any(i => i.Kind == PlaceItemKind.Particle), "Rain, and the scene holds no particle");
        Assert.NotNull(r.Preview.LookWeather);
        Assert.NotEmpty(r.Vm.AmbiencePlayer.Playing);
        // Round to Clear again: none.
        r.PressTo(PreviewWeather.Clear);
        None("Clear again");
    });

    [Fact]
    public void ItsSoundIsInTheLoopsUnderTheSoundTick() => InRoom("Light", r =>
    {
        (string Id, float Gain) Loop(string form, string kind) => (form + kind, GameLoudness.Ambience(AmbientSound.Vanilla(kind.ToLowerInvariant() + form)!));
        Assert.Empty(r.Vm.AmbiencePlayer.Playing);   // Clear: none
        foreach (var (key, form, weather) in new[] { ("street", "Outside", PreviewWeather.Rain), ("street", "Outside", PreviewWeather.Snow),
                                                     ("attic", "Inside", PreviewWeather.Snow), ("attic", "Inside", PreviewWeather.Rain) })
        {
            r.Show(key);
            r.PressTo(weather);
            var want = Loop(form, weather.ToString());
            var playing = Assert.Single(r.Vm.AmbiencePlayer.Playing);
            _out.WriteLine($"{form} {weather}: playing {playing.Id} at {playing.Gain:F5} (the game's {want.Gain:F5})");
            Assert.Equal(want, playing);
        }
        // The control: the Ambient sound tick off, none; on again, back.
        var tick = (CheckBox)r.Window.FindName("PlaceAmbientSound");
        typeof(ButtonBase).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(tick, null);
        Settle(r.Window);
        Assert.False(r.Vm.PlaceAmbientSound);
        Assert.Empty(r.Vm.AmbiencePlayer.Playing);
        typeof(ButtonBase).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(tick, null);
        Settle(r.Window);
        Assert.Equal(Loop("Inside", "Rain"), Assert.Single(r.Vm.AmbiencePlayer.Playing));
        // A place whose Weather is None plays none, whatever the button was left at.
        r.Show("plain");
        Assert.Empty(r.Vm.AmbiencePlayer.Playing);
        Assert.Equal(PreviewWeather.Rain, r.Vm.PlaceWeather);
    });

    [Fact]
    public void ItsColourReachesTheLook() => InRoom("Light", r =>
    {
        Assert.Null(r.Preview.LookWeather);   // Clear
        r.PressTo(PreviewWeather.Rain);
        Assert.Equal(("Outside", "Rain"), r.Preview.LookWeather);
        r.PressTo(PreviewWeather.Snow);
        Assert.Equal(("Outside", "Snow"), r.Preview.LookWeather);
        r.Show("attic");
        Assert.Equal(("Inside", "Snow"), r.Preview.LookWeather);
        // The control: None gives none, and Clear does.
        r.Show("plain");
        Assert.Null(r.Preview.LookWeather);
        r.Show("attic");
        Assert.Equal(("Inside", "Snow"), r.Preview.LookWeather);
        r.PressTo(PreviewWeather.Clear);
        Assert.Null(r.Preview.LookWeather);
    });

    [Theory, MemberData(nameof(Looks))]
    public void AtFullScreenTooAndInBothLooks(string look) => InRoom(look, r =>
    {
        var p = r.Preview;
        r.Window.EnterFullScreen(p);
        Settle(r.Window);
        Assert.Same(p, r.Window.FullScreenPreview);
        var (hierarchy, settings, picture) = p.PanelsDrawnAt;
        Assert.False(settings.IsEmpty, "over the whole screen the settings panel is not shown");
        // Over the picture's top right that the panels leave: beside the settings over its right side, under neither.
        AssertAtTheTopRight(r, look + ", full screen", settings.Left - 8);
        var button = BoundsIn(r.Button, p);
        Assert.False(button.IntersectsWith(settings) || button.IntersectsWith(hierarchy), "over the whole screen the button is under a panel");

        // It works there: rain, its layer, its colour, its sound.
        r.PressTo(PreviewWeather.Rain);
        var rain = Assert.Single(p.WeatherLayers);
        Assert.Equal("rainOutside", rain.System.Id);
        Assert.True(WindowHarness.Until(() => rain.DrawnCount > 0, TimeSpan.FromSeconds(10)), "over the whole screen no drop is drawn");
        Assert.Equal(("Outside", "Rain"), p.LookWeather);
        Assert.Equal("OutsideRain", Assert.Single(r.Vm.AmbiencePlayer.Playing).Id);

        // Back on the page: the button where it was, the weather kept.
        r.Window.LeaveFullScreen();
        Settle(r.Window);
        Assert.Null(r.Window.FullScreenPreview);
        AssertAtTheTopRight(r, look + ", back on the page");
        Assert.Equal(PreviewWeather.Rain, p.Weather);
        Assert.Contains(Loc.T("preview.place.weather.rain"), Words(r.Button));
        Assert.Equal(new[] { "rainOutside" }, Ids(p));
    });

    [Fact]
    public void ItStaysAcrossPlacesAndStartsClear()
    {
        InRoom("Light", r =>
        {
            r.PressTo(PreviewWeather.Rain);
            Assert.Equal(new[] { "rainOutside" }, Ids(r.Preview));
            // Another place with a weather: still Rain, in its form.
            r.Show("attic");
            Assert.Equal(PreviewWeather.Rain, r.Preview.Weather);
            Assert.Contains(Loc.T("preview.place.weather.rain"), Words(r.Button));
            Assert.Equal(new[] { "rainInside", "rainInsideDrops" }, Ids(r.Preview));
            // One without: none there, and the choice kept for the next.
            r.Show("plain");
            Assert.Empty(r.Preview.WeatherLayers);
            Assert.Equal(PreviewWeather.Rain, r.Vm.PlaceWeather);
            r.Show("street");
            Assert.Equal(new[] { "rainOutside" }, Ids(r.Preview));
        });
        // A new window, as ModForge opened again: Clear.
        InRoom("Light", r =>
        {
            Assert.Equal(PreviewWeather.Clear, r.Vm.PlaceWeather);
            Assert.Equal(PreviewWeather.Clear, r.Preview.Weather);
            Assert.Contains(Loc.T("preview.place.weather.clear"), Words(r.Button));
            Assert.Empty(r.Preview.WeatherLayers);
        });
    }

    /// <summary>The place preview in the mask studio, beside the art being painted, has no weather button and plays no
    /// weather, whatever the session's is (DESIGN-PREVIEW-AMBIENCE, non-goals: any other preview). Control: the Places tab's
    /// preview of the same place has the button, and the rain.</summary>
    [Fact]
    public void TheMaskStudiosPreviewHasNoButton() => InRoom("Light", r =>
    {
        // The control: the Places preview of Street, set to Outside, has it - and Rain on.
        r.PressTo(PreviewWeather.Rain);
        Assert.True(r.Button.IsVisible, "the Places preview has no weather button");
        Assert.NotEmpty(r.Preview.WeatherLayers);

        var edit = (Button)r.Window.FindName("EditPlaceMaskButton");
        edit.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        WindowHarness.Pump();
        var studio = r.Window.CurrentMaskStudio ?? throw new Xunit.Sdk.XunitException("the mask studio did not open");
        try
        {
            Assert.True(WindowHarness.Until(() => ((FrameworkElement)studio.FindName("CanvasHost")).ActualWidth > 0, TimeSpan.FromSeconds(10)), "the mask studio was not laid out");
            Settle(r.Window);
            var preview = PreviewIn(studio) ?? throw new Xunit.Sdk.XunitException("the mask studio shows no place preview");
            Assert.True(preview.IsVisible, "the mask studio's place preview is not on screen");
            Assert.Same(r.Vm.SelectedPlace, preview.DataContext);   // the same place, set to Outside
            Assert.False(preview.WeatherButtonForTests.IsVisible, "the mask studio's place preview shows the weather button");
            Assert.False(preview.HasWeatherButton, "the mask studio's place preview offers the weather button");
            Assert.Empty(preview.WeatherLayers);
            Assert.Null(preview.LookWeather);
        }
        finally
        {
            studio.AnswerUnsaved = () => MessageBoxResult.No;
            studio.TryClose();
            WindowHarness.Pump();
        }
    });

    private static PlacePreview? PreviewIn(DependencyObject root)
    {
        if (root is PlacePreview p) return p;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (PreviewIn(VisualTreeHelper.GetChild(root, i)) is { } found) return found;
        if (root is ContentControl { Content: DependencyObject content }) return PreviewIn(content);
        return null;
    }

    [Fact]
    public void AGameLevelYouExtendHasNoButton() => InRoom("Light", r =>
    {
        // The control: the pack place has it, and its rain.
        r.PressTo(PreviewWeather.Rain);
        Assert.NotEmpty(r.Preview.WeatherLayers);

        r.Vm.SelectedVanillaExtension = r.Vm.VanillaExtensions.Single();
        Settle(r.Window);
        var level = (PlacePreview)r.Window.FindName("ExtPreview");
        Assert.True(level.IsVisible, "the game level's preview is not on screen");
        Assert.True(WindowHarness.Until(() => level.LookPasses > 0, TimeSpan.FromSeconds(20)), "the game level's preview drew nothing");
        Assert.False(level.WeatherButtonForTests.IsVisible, "a game level the pack extends shows the weather button");
        Assert.Empty(level.WeatherLayers);
        Assert.Null(level.LookWeather);
        Assert.Empty(r.Vm.AmbiencePlayer.Playing);
    }, extendsTheBeach: true);

    // ── How each particle looks (Task 9b) ───────────────────────────────

    /// <summary>The weather's layers drawn by WPF at the moment <paramref name="t"/> - the moment the look and the card
    /// describe them at too (the ambience's clock set).</summary>
    private static void At(PlacePreview p, double t)
    {
        p.AmbientClockForTests = () => t;
        // Drawn anew even at the moment last drawn (a system changed since: a control).
        foreach (var layer in p.WeatherLayers) { layer.DrawnAt = double.NaN; layer.InvalidateVisual(); }
        Assert.True(WindowHarness.Until(() => p.WeatherLayers.All(l => l.DrawnAt == p.AmbientStep), TimeSpan.FromSeconds(10)),
                    $"the weather's layers were not drawn at {t:F2} s");
    }

    /// <summary>The scene at the game's 1920x1080 as the card draws it for the look, without the look's post (lit when
    /// asked; a part of the canvas over the same size when given: zoomed in): BGRA, rows from the top.</summary>
    private static byte[] Card(PlacePreview p, bool lights = false, Rect? part = null)
        => p.RenderStillOnCard(look: false, lights: lights, part: part) ?? throw new Xunit.Sdk.XunitException("the card drew nothing (" + p.CardFailure + ")");

    /// <summary>The scene at the game's 1920x1080 as WPF draws it - what the processor's look takes - premultiplied as the
    /// look takes it (the still without lights is handed out straight: where nothing is drawn behind, what is drawn over
    /// it counts for its alpha alone, as on the card).</summary>
    private static byte[] Wpf(PlacePreview p, bool lights = false, Rect? part = null)
    {
        var px = p.RenderStill(look: false, lights: lights, part: part) ?? throw new Xunit.Sdk.XunitException("WPF drew nothing");
        for (int i = 0; i < px.Length; i += 4)
            for (int c = 0; c < 3; c++) px[i + c] = (byte)Math.Round(px[i + c] * px[i + 3] / 255.0);
        return px;
    }

    /// <summary>The same scene drawn with one layer hidden, then shown again.</summary>
    private static byte[] Without(PlacePreview p, PlacePreview.GameParticleLayer layer, Func<PlacePreview, byte[]> draw)
    {
        layer.Visibility = Visibility.Collapsed;
        try
        {
            WindowHarness.Pump();
            return draw(p);
        }
        finally
        {
            layer.Visibility = Visibility.Visible;
            WindowHarness.Pump();
        }
    }

    /// <summary>A system made again from its description changed - a control: the same weather drawn another way.</summary>
    private static GameParticleSystem Changed(GameParticleSystem s, Action<JObject> change)
    {
        var d = (JObject)s.Description.DeepClone();
        change(d);
        return GameParticleSystem.From(d);
    }

    private static int DifferingBytes(byte[] a, byte[] b) => a.Length == b.Length ? Enumerable.Range(0, a.Length).Count(i => a[i] != b[i]) : -1;

    private static double Lin(byte v)
    {
        double c = v / 255.0;
        return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }

    /// <summary>
    /// The rain's streaks as the card drew them, against how each drop falls: each drop the layer drew whose box stands apart
    /// from every other's (by three pixels) and wholly on the screen, its pixels the card brightened against the scene without
    /// the rain - their spread's long axis (degrees, the canvas's x right and y down, 0 to 180) and how much longer than wide
    /// they lie (the square root of the two spreads' ratio, a pixel's own spread added to each). The drop's fall is the
    /// player's: where it is a ten-thousandth of a second later (the same drops: none born or dying between).
    /// </summary>
    private (int Count, double Elongation, double Along) Streaks(PlacePreview p, PlacePreview.GameParticleLayer layer, string what)
    {
        At(p, 4.0);
        var with = Card(p);
        var without = Without(p, layer, q => Card(q));
        var now = new List<GameParticle>();
        var next = new List<GameParticle>();
        GameParticles.At(layer.System, p.AmbientStep, layer.Seed, now);
        GameParticles.At(layer.System, p.AmbientStep + 1e-4, layer.Seed, next);
        // The drops the layer drew, each with which of the player's it is.
        var quads = layer.DrawnQuads;
        Assert.True(now.Count == next.Count && quads.Count == layer.DrawnCount && quads.All(q => q.Index >= 0 && q.Index < now.Count),
                    $"{what}: the {layer.DrawnCount} drops drawn are not the player's ({now.Count} now, {next.Count} a moment later)");
        var boxes = layer.DrawnBoxes;
        var screen = new Rect(2, 2, 1916, 1076);
        var elongations = new List<double>();
        int along = 0, measured = 0;
        for (int k = 0; k < boxes.Count; k++)
        {
            var box = boxes[k];
            if (!screen.Contains(box) || box.Width * box.Height < 1) continue;
            var apart = Rect.Inflate(box, 3, 3);
            bool alone = true;
            for (int j = 0; j < boxes.Count && alone; j++) alone = j == k || !apart.IntersectsWith(boxes[j]);
            if (!alone) continue;
            double sw = 0, sx = 0, sy = 0, sxx = 0, syy = 0, sxy = 0;
            for (int y = (int)Math.Floor(box.Top) - 1; y <= (int)Math.Ceiling(box.Bottom) + 1; y++)
                for (int x = (int)Math.Floor(box.Left) - 1; x <= (int)Math.Ceiling(box.Right) + 1; x++)
                {
                    int i = (y * 1920 + x) * 4 + 1;
                    double w = Math.Max(0, with[i] - without[i]);
                    if (w <= 0) continue;
                    double cx = x + 0.5, cy = y + 0.5;
                    sw += w; sx += w * cx; sy += w * cy; sxx += w * cx * cx; syy += w * cy * cy; sxy += w * cx * cy;
                }
            if (sw < 10) continue;   // a drop the card drew too faint to measure
            double mx = sx / sw, my = sy / sw;
            double vxx = sxx / sw - mx * mx + 1 / 12.0, vyy = syy / sw - my * my + 1 / 12.0, vxy = sxy / sw - mx * my;
            double half = (vxx + vyy) / 2, root = Math.Sqrt((vxx - vyy) * (vxx - vyy) / 4 + vxy * vxy);
            double longest = half + root, widest = Math.Max(1e-9, half - root);
            double axis = 0.5 * Math.Atan2(2 * vxy, vxx - vyy) * 180 / Math.PI;
            var a = now[quads[k].Index]; var b = next[quads[k].Index];
            double fall = Math.Atan2(-(b.Y - a.Y), b.X - a.X) * 180 / Math.PI;
            double off = Math.Abs(((axis - fall) % 180 + 180) % 180);
            off = Math.Min(off, 180 - off);
            measured++;
            elongations.Add(Math.Sqrt(longest / widest));
            if (off <= 10) along++;
        }
        elongations.Sort();
        double median = elongations.Count > 0 ? elongations[elongations.Count / 2] : 0;
        double share = measured > 0 ? (double)along / measured : 0;
        _out.WriteLine($"{what}: {measured} drops apart on the screen measured; their streaks {median:F2} times as long as wide (median), {share:P0} along their fall within 10 degrees");
        return (measured, median, share);
    }

    /// <summary>
    /// The rain is drawn along its fall, as the game draws it (a stretched billboard, Task 7's measured quad): in the picture
    /// the card draws, each drop's streak lies along the way it falls and is long and thin - measured from the drawn pixels'
    /// spread against the player's motion of that drop. Control: the same system drawn unstretched draws round dots.
    /// </summary>
    [Theory, MemberData(nameof(Looks))]
    public void TheRainIsDrawnAlongItsFall(string look) => InRoom(look, r =>
    {
        var p = r.Preview;
        r.PressTo(PreviewWeather.Rain);
        var rain = Assert.Single(p.WeatherLayers);
        var (count, elongation, along) = Streaks(p, rain, look + ", the outside rain");
        Assert.True(count >= 20, $"only {count} drops stood apart to measure");
        Assert.True(elongation >= 4, $"the drops are drawn {elongation:F2} times as long as wide: not streaks");
        Assert.True(along >= 0.9, $"only {along:P0} of the streaks lie along their drop's fall");
        // Control: the same rain unstretched (a plain billboard) draws dots, as round as long.
        rain.System = Changed(rain.System, d => d["renderer"]!["renderMode"] = "Billboard");
        var (dots, round, _) = Streaks(p, rain, look + ", the same rain unstretched");
        Assert.True(dots >= 20, $"only {dots} unstretched drops stood apart to measure");
        Assert.True(round <= 2, $"unstretched, the drops are still drawn {round:F2} times as long as wide - the check sees no difference");
    });

    /// <summary>
    /// The snow's glow is added to what is there, as the game's additive material adds it, in linear light: over the dark half
    /// of Night the card's picture is brighter where a flake is - its middle much brighter - and nowhere is any pixel darker,
    /// the white half staying white. Controls: Clear draws none of it (the picture is the one without the snow, to the byte);
    /// the same snow blended over instead of added darkens the white (its grey colour drawn over it).
    /// </summary>
    [Theory, MemberData(nameof(Looks))]
    public void TheSnowGlowsAdditively(string look) => InRoom(look, r =>
    {
        var p = r.Preview;
        r.Show("night");
        r.PressTo(PreviewWeather.Snow);
        var snow = p.WeatherLayers.Single(l => l.System.Id == "snowOutside");
        Assert.Equal(ParticleBlend.Additive, snow.System.Blend);
        At(p, 4.0);
        var with = Card(p);
        var without = Without(p, snow, q => Card(q));
        int brighter = 0, most = 0, least = 0, whiteChanged = 0, dark = 0, white = 0;
        for (int i = 0; i < with.Length; i += 4)
        {
            for (int c = 0; c < 3; c++) least = Math.Min(least, with[i + c] - without[i + c]);
            int g = with[i + 1] - without[i + 1];
            if (without[i + 1] <= 30) { dark++; if (g >= 8) brighter++; most = Math.Max(most, g); }
            if (without[i + 1] >= 254) { white++; if (with[i] != without[i] || with[i + 1] != without[i + 1] || with[i + 2] != without[i + 2]) whiteChanged++; }
        }
        _out.WriteLine($"{look}: over {dark} dark pixels the snow brightens {brighter} by 8 levels or more, at most {most}; the least change anywhere {least}; "
                       + $"{whiteChanged} of {white} white pixels changed");
        Assert.True(dark > 100_000 && white > 100_000, "Night's picture does not have its dark and white halves on the screen");
        Assert.True(brighter > 50 && most >= 40, $"over the dark the snow brightens {brighter} pixels by 8 levels or more, at most {most}");
        Assert.True(least >= 0, $"the snow darkens a pixel by {-least} levels: it is not added");
        Assert.True(whiteChanged == 0, $"the snow changed {whiteChanged} white pixels");

        // Control: Clear draws none of it - nor of the snow's wind, whose sweeps it draws (Task 9c).
        var noWeather = Without(p, p.WeatherLayers.Single(l => l.System.Id == "windOutside"), q => Without(q, snow, z => Card(z)));
        r.PressTo(PreviewWeather.Clear);
        var clear = Card(p);
        Assert.Equal(0, DifferingBytes(clear, noWeather));
        Assert.True(DifferingBytes(clear, with) > 0, "control: the snow's picture is the clear one - nothing was measured");

        // Control: the same snow blended over darkens the white.
        r.PressTo(PreviewWeather.Snow);
        snow = p.WeatherLayers.Single(l => l.System.Id == "snowOutside");
        snow.System = Changed(snow.System, d => d["renderer"]!["material"]!["blend"] = "alpha");
        At(p, 4.0);
        var over = Card(p);
        int darkened = 0;
        for (int i = 0; i < over.Length; i += 4)
            if (without[i + 1] >= 254 && without[i + 1] - over[i + 1] >= 5) darkened++;
        _out.WriteLine($"{look}: the same snow blended over darkens {darkened} white pixels by 5 levels or more");
        Assert.True(darkened > 0, "control: the snow blended over darkens no white pixel - the check could not tell added from over");
    });

    /// <summary>The added light of a layer, each channel in linear light, summed over the pixels it brightens by 8 levels or
    /// more without the lights: under the place's lights against without them, in the scene <paramref name="draw"/> draws (the
    /// card's or the processor's, without the post; its lights or none).</summary>
    private (double R, double G, double B) AddedUnderTheLights(PlacePreview p, PlacePreview.GameParticleLayer layer, string what,
                                                              Func<PlacePreview, bool, byte[]> draw)
    {
        At(p, 4.0);
        var plain = draw(p, false);
        var plainWithout = Without(p, layer, q => draw(q, false));
        var lit = draw(p, true);
        var litWithout = Without(p, layer, q => draw(q, true));
        var off = new double[3];
        var on = new double[3];
        int pixels = 0;
        for (int i = 0; i < plain.Length; i += 4)
        {
            if (plain[i + 1] - plainWithout[i + 1] < 8) continue;
            pixels++;
            for (int c = 0; c < 3; c++)
            {
                off[c] += Lin(plain[i + c]) - Lin(plainWithout[i + c]);
                on[c] += Lin(lit[i + c]) - Lin(litWithout[i + c]);
            }
        }
        Assert.True(pixels > 50, $"{what}: only {pixels} pixels brightened to measure");
        var ratio = (on[2] / off[2], on[1] / off[1], on[0] / off[0]);
        _out.WriteLine($"{what}: over {pixels} pixels, the light it adds under the lamp against without: red {ratio.Item1:F3}, green {ratio.Item2:F3}, blue {ratio.Item3:F3}");
        return ratio;
    }

    /// <summary>
    /// A particle whose material is unlit (the snow's Cartoon FX glow, as the game's data says) adds the same light under the
    /// place's lights as without them: under the Lamp's red-orange base light, which takes nearly all the green and blue from
    /// what it lights, the snow's added light on the card is the same in every channel (each within 5%: the card keeps an unlit
    /// particle's light from the lights exactly). On the processor too (the review of Task 9b), within its own tolerance
    /// (<see cref="ProcessorLitShare"/>): its lit mask has the particle in black as solid as WPF draws it, so the lights light
    /// the light it gives only by the part of each pixel it leaves - the faint rim of a flake. Measured as the share of the
    /// snow's light the lamp takes its own colour's part of, per channel: (1 - kept) / (1 - the lamp's), in green and blue (red,
    /// the lamp's 1, says nothing). Control, both ways: the same snow made lit (its shader Sprite-Lit-Default) is lit by the lamp
    /// - all of its light taken so, its green and blue nearly gone.
    /// </summary>
    [Theory, MemberData(nameof(Looks))]
    public void AnUnlitParticleIgnoresThePlacesLights(string look) => InRoom(look, r =>
    {
        var p = r.Preview;
        r.Show("lamp");
        // The Lamp's own light is the place's base light: the template's light (the Beach's, which every pack place starts
        // with) left out, so it does not stand in its place.
        foreach (var node in r.Vm.SelectedPlace!.Model.GameObjects.Where(TemplateLight.Is)) node.RemoveLight = true;
        r.Show("street");
        r.Show("lamp");
        var lights = p.PlaceLightsNow ?? throw new Xunit.Sdk.XunitException("the Lamp has no lights in the look");
        _out.WriteLine($"{look}: the Lamp's base light {lights.Global}");
        Assert.True(lights.Global.Item2 < 0.5f * lights.Global.Item1 && lights.Global.Item3 < 0.5f * lights.Global.Item1, $"the Lamp's base light is not its red-orange: {lights.Global}");
        r.PressTo(PreviewWeather.Snow);
        var snow = p.WeatherLayers.Single(l => l.System.Id == "snowOutside");
        Assert.False(snow.System.Lit);
        var own = snow.System;
        var madeLit = Changed(own, d => d["renderer"]!["material"]!["shader"] = "Universal Render Pipeline/2D/Sprite-Lit-Default");
        Assert.True(madeLit.Lit);
        // The share of the light the lamp took its colour's part of: 0 kept whole, 1 lit as a lit picture is.
        double Share(double kept, float lamp) => (1 - kept) / (1 - lamp);
        foreach (var (way, draw, most) in new (string, Func<PlacePreview, bool, byte[]>, double)[]
                 {
                     ("the card", (q, lit) => Card(q, lights: lit), 0.05),
                     ("the processor", (q, lit) => Wpf(q, lights: lit), ProcessorLitShare),
                 })
        {
            snow.System = own;
            var (red, green, blue) = AddedUnderTheLights(p, snow, $"{look}, {way}, the snow (unlit)", draw);
            double gs = Share(green, lights.Global.Item2), bs = Share(blue, lights.Global.Item3);
            _out.WriteLine($"{look}, {way}: the share of the unlit snow's light the lamp lit: green {gs:F3}, blue {bs:F3} (at most {most:F3})");
            Assert.True(Math.Abs(red - 1) <= 0.05, $"{way}: under the Lamp the unlit snow adds {red:F3} of its red light");
            Assert.True(gs <= most && bs <= most, $"{way}: the lamp lit {gs:F3} (green) and {bs:F3} (blue) of the unlit snow's light, past {most:F3}");

            // Control: the snow's material lit - its light lit whole.
            snow.System = madeLit;
            var (litRed, litGreen, litBlue) = AddedUnderTheLights(p, snow, $"{look}, {way}, the snow made lit", draw);
            double lgs = Share(litGreen, lights.Global.Item2), lbs = Share(litBlue, lights.Global.Item3);
            Assert.True(lgs >= 0.9 && lbs >= 0.9, $"{way}, control: the lamp lit only {lgs:F3} (green) and {lbs:F3} (blue) of the lit snow's light");
            Assert.True(litRed > 0.5, $"{way}, control: the lit snow's red is {litRed:F3} under the Lamp");
        }
        snow.System = own;
    });

    /// <summary>
    /// The backdrop of a character standing in the place (made from the scene as the card draws it, then lit on the processor:
    /// PlacePreview.BuildStandInScene) keeps an unlit particle's light from the place's lights, as the look does (the review of
    /// Task 9b: there the rain was lit - the lit mask under it kept as what it covers). Under the Lamp's red-orange base light, the
    /// light the rain adds to the backdrop's room is, in each channel, what it adds without the place's lights (within 5%: its
    /// blend over the dark place takes back a little of what is behind). Control: the same rain made lit is lit by the lamp there
    /// - its green and blue nearly gone.
    /// </summary>
    [Fact]
    public void TheStandInsBackdropKeepsTheUnlitLightFromTheLights() => InRoom("Light", r =>
    {
        var p = r.Preview;
        var wasRenderer = PreviewRendererManager.Current;
        bool wasLights = p.LookLights;
        try
        {
            PreviewRendererManager.Apply(PreviewRendererManager.All.First(x => x.Name == "Card"));
            r.Show("lamp");
            foreach (var node in r.Vm.SelectedPlace!.Model.GameObjects.Where(TemplateLight.Is)) node.RemoveLight = true;
            r.Show("street");
            r.Show("lamp");
            Assert.NotNull(p.PlaceLightsNow);
            r.PressTo(PreviewWeather.Rain);
            var rain = Assert.Single(p.WeatherLayers);
            At(p, 4.0);
            p.SetStandIn(r.Vm.Characters.Single(c => c.Key == "fig").Outfits.Single());
            float[] Room(bool lights, bool withRain)
            {
                p.LookLights = lights;
                rain.Visibility = withRain ? Visibility.Visible : Visibility.Collapsed;
                WindowHarness.Pump();
                int built = p.StandInBuilt;
                p.RebuildStandInForTests();
                Assert.True(WindowHarness.Until(() => p.StandInBuilt > built, TimeSpan.FromSeconds(30)), "the character's place was not made again");
                return p.StandInScene?.Backdrop.RoomHdr ?? throw new Xunit.Sdk.XunitException("the character's place has no backdrop");
            }
            (double R, double G, double B) Ratios(string what)
            {
                var plain = Room(false, true);
                var plainWithout = Room(false, false);
                var lit = Room(true, true);
                var litWithout = Room(true, false);
                rain.Visibility = Visibility.Visible;
                var on = new double[3];
                var off = new double[3];
                int pixels = 0;
                for (int i = 0; i < plain.Length; i += 3)
                {
                    if (plain[i + 1] - plainWithout[i + 1] < 0.02f) continue;
                    pixels++;
                    for (int c = 0; c < 3; c++) { off[c] += plain[i + c] - plainWithout[i + c]; on[c] += lit[i + c] - litWithout[i + c]; }
                }
                Assert.True(pixels > 50, $"{what}: only {pixels} pixels of the backdrop brightened to measure");
                var ratios = (on[0] / off[0], on[1] / off[1], on[2] / off[2]);
                _out.WriteLine($"{what}: over {pixels} pixels of the backdrop, the light it adds under the lamp against without: red {ratios.Item1:F3}, green {ratios.Item2:F3}, blue {ratios.Item3:F3}");
                return ratios;
            }
            var (red, green, blue) = Ratios("the rain (unlit)");
            foreach (var (name, ratio) in new[] { ("red", red), ("green", green), ("blue", blue) })
                Assert.True(Math.Abs(ratio - 1) <= 0.05, $"under the Lamp the unlit rain adds {ratio:F3} of its {name} light to the backdrop");
            // Control: the rain made lit.
            rain.System = Changed(rain.System, d => d["renderer"]!["material"]!["shader"] = "Universal Render Pipeline/2D/Sprite-Lit-Default");
            Assert.True(rain.System.Lit);
            var (litRed, litGreen, litBlue) = Ratios("the rain made lit");
            Assert.True(litGreen < 0.5 && litBlue < 0.5 && litRed > 0.5,
                        $"control: under the Lamp the lit rain adds {litRed:F3}, {litGreen:F3}, {litBlue:F3} of its light to the backdrop - the lights do not light it");
        }
        finally
        {
            p.LookLights = wasLights;
            PreviewRendererManager.Apply(wasRenderer);
        }
    }, standIn: true);

    /// <summary>How much of an unlit particle's light the processor's lights may take their colour's part of: a third. Its lit mask
    /// lights each pixel of the particle by the part the particle leaves there (one minus its alpha as WPF draws it), so the solid
    /// middle of a flake is kept unlit and its faint rim lit: the snow's rim holds about 31% of its light (measured before fix
    /// round 1: green 0.771 and blue 0.730 kept under the Lamp's quarter and eighth). The card keeps all of it (its own light
    /// target).</summary>
    private const double ProcessorLitShare = 1.0 / 3;

    /// <summary>
    /// Each picture is read on the card as the game reads it (its data: EachPictureIsSampledAsTheGameDoes). The outside rain's
    /// picture (64 x 8, Bilinear, 7 copies) drawn six times its size is a smooth ramp - between texels: no level held for more
    /// than a few pixels; drawn as the seagulls' (Point, none smaller), steps a texel wide (the control). Drawn at an eighth of
    /// its size (8 x 1) it is read from its fourth copy, each pixel the mean of the 8 x 8 texels it covers (as Unity's copies and
    /// the card's are made); read from the picture itself (no copies, the control) it is the texels at its middle, far brighter.
    /// The particle is white at alpha 1 over black, unlit, so each pixel is the picture's alpha there in the screen's bytes.
    /// </summary>
    [Fact]
    public void TheCardReadsEachPictureAsTheGameDoes()
    {
        var scene = PreviewBackdropManager.All.First(d => !d.IsNone).SceneWaited() ?? throw new Xunit.Sdk.XunitException("the game's look did not load");
        Assert.True(GpuDevice.Shared != null, "no graphics card device: " + GpuDevice.SharedFailure);
        var rain = GameParticleSystem.Vanilla("rainOutside");
        var gulls = GameParticleSystem.Vanilla("seagulls");
        var picture = rain.Texture ?? throw new Xunit.Sdk.XunitException("the rain's picture is not there");
        var black = BitmapSource.Create(16, 16, 96, 96, PixelFormats.Pbgra32, null, Enumerable.Range(0, 16 * 16 * 4).Select(i => (byte)(i % 4 == 3 ? 255 : 0)).ToArray(), 16 * 4);
        black.Freeze();
        const int W = 480, H = 270;
        byte[] Draw(PlaceSampling sampling, int mips, double w, double h)
        {
            using var card = GpuPlaceScene.TryCreate();
            using var post = GpuPost.TryCreate();
            Assert.True(card != null && post != null, "no graphics card device: " + GpuDevice.SharedFailure);
            var f = new PlaceFrame();
            {
                ref var item = ref f.Add();
                item.Bitmap = black; item.Kind = PlaceItemKind.Picture; item.Sampling = PlaceSampling.Nearest; item.Lit = 1; item.Opacity = 1f;
                item.M11 = W; item.M22 = H;
            }
            {
                ref var item = ref f.Add();
                item.Bitmap = picture; item.Kind = PlaceItemKind.Particle; item.Blend = ParticleBlend.Alpha; item.Lit = 2; item.Opacity = 1f;
                item.Sampling = sampling; item.Mips = (byte)mips;
                item.R = item.G = item.B = item.A = 1f;
                item.M11 = w; item.M22 = h; item.OffsetX = 40; item.OffsetY = 40;
            }
            f.ViewX = 0; f.ViewY = 0; f.ViewW = W; f.ViewH = H; f.Vw = W; f.Vh = H;
            f.CanvasW = 1920; f.CanvasH = 1080;
            f.Parts = new BackdropRender.PostParts(false, false, false);
            f.Scene = scene;
            var output = new byte[W * H * 4];
            card!.Draw(f, post!, output);
            return output;
        }
        static int Green(byte[] px, int x, int y) => px[(y * W + x) * 4 + 1];

        // Six times its size: the mean run of one level along its middle row, over its first twenty texels (its alpha rising
        // from 0 to 245 there; past them it is flat).
        double Runs(byte[] px)
        {
            int y = 40 + 4 * 6 - 3, runs = 1;
            for (int x = 41; x < 40 + 120; x++) if (Green(px, x, y) != Green(px, x - 1, y)) runs++;
            return 120.0 / runs;
        }
        var asTheGame = PlacePreview.CardSamplingOf(rain);
        double smooth = Runs(Draw(asTheGame, rain.TextureMips, 384, 48));
        double steps = Runs(Draw(PlacePreview.CardSamplingOf(gulls), gulls.TextureMips, 384, 48));
        _out.WriteLine($"the rain's picture six times its size, as the game reads it ({asTheGame}): one level held {smooth:F2} pixels on average; as the seagulls' (Point): {steps:F2}");
        Assert.True(smooth <= 3, $"read as the game reads the rain's picture, a level is held {smooth:F2} pixels: not between texels");
        Assert.True(steps >= 5, $"control: read as the seagulls' picture, a level is held only {steps:F2} pixels - the check sees no texels");

        // An eighth of its size: each pixel against the mean of the texels it covers.
        var alpha = new byte[64 * 8 * 4];
        new FormatConvertedBitmap(picture, PixelFormats.Pbgra32, null, 0).CopyPixels(alpha, 64 * 4, 0);
        double Srgb(double l) => 255 * (l <= 0.0031308 ? 12.92 * l : 1.055 * Math.Pow(l, 1 / 2.4) - 0.055);
        double Apart(byte[] px)
        {
            double sum = 0;
            for (int i = 0; i < 8; i++)
            {
                double mean = 0;
                for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++) mean += alpha[(y * 64 + i * 8 + x) * 4 + 3];
                sum += Math.Abs(Green(px, 40 + i, 40) - Srgb(mean / 64 / 255));
            }
            return sum / 8;
        }
        double copies = Apart(Draw(asTheGame, rain.TextureMips, 8, 1));
        double itself = Apart(Draw(PlaceSampling.Linear, 1, 8, 1));
        _out.WriteLine($"the rain's picture at an eighth of its size, as the game reads it: {copies:F2} levels from its texels' means on average; from the picture itself: {itself:F2}");
        Assert.True(copies <= 4, $"at an eighth of its size, as the game reads it, the rain's picture is {copies:F2} levels from the copy the game would read");
        Assert.True(itself > copies + 10, $"control: read from the picture itself it is {itself:F2} levels from the means - the copies show nothing");
    }

    /// <summary>
    /// The wind draws no square of its own (its material clips every pixel at the wind's alpha of 0.2: Task 7's DrawsParticles
    /// false) - it is seen through its trails alone (Task 9c): at a moment it has sweeps out, its layer draws nothing in WPF and
    /// puts no item in the card's scene, and both pictures are the ones without it, to the byte. Control: the same wind with its
    /// material clipping at 0.1 draws its squares - drawn, described and seen on both.
    /// </summary>
    [Theory, MemberData(nameof(Looks))]
    public void TheWindDrawsNoSquares(string look) => InRoom(look, r =>
    {
        // Its trails, which it does draw (Task 9c: TheWindDrawsItsTrails), left out here: the squares alone are held.
        PlacePreview.DrawTrails = false;
        try { WindSquares(look, r); }
        finally { PlacePreview.DrawTrails = true; }
    });

    private void WindSquares(string look, Room r)
    {
        var p = r.Preview;
        r.PressTo(PreviewWeather.Snow);
        var wind = p.WeatherLayers.Single(l => l.System.Id == "windOutside");
        var own = wind.System;
        Assert.False(own.DrawsParticles);
        var drawing = Changed(own, d => d["renderer"]!["material"]!["properties"]!["_Cutoff"] = 0.1);
        Assert.True(drawing.DrawsParticles);
        // A moment with some of its sweeps on the screen: found with the control's squares, which show where they are.
        wind.System = drawing;
        double at = double.NaN;
        var screen = new Rect(0, 0, 1920, 1080);
        for (double t = 3; t <= 13 && double.IsNaN(at); t += 0.25)
        {
            At(p, t);
            if (wind.DrawnBoxes.Any(b => b.IntersectsWith(screen))) at = t;
        }
        Assert.False(double.IsNaN(at), "in ten seconds the wind had nothing on the screen");
        int Items() => (p.DescribeNowForTests() ?? throw new Xunit.Sdk.XunitException("the scene could not be described")).Count;

        // As the game has it.
        wind.System = own;
        At(p, at);
        _out.WriteLine($"{look}: at {at:F2} s the wind has {wind.OutCount} out, {wind.DrawnCount} drawn");
        Assert.True(wind.OutCount > 0, "the wind has nothing out");
        Assert.Equal(0, wind.DrawnCount);
        int items = Items(), itemsWithout = -1;
        Without(p, wind, _ => { itemsWithout = Items(); return Array.Empty<byte>(); });
        Assert.Equal(itemsWithout, items);
        Assert.Equal(0, DifferingBytes(Card(p), Without(p, wind, q => Card(q))));
        Assert.Equal(0, DifferingBytes(Wpf(p), Without(p, wind, q => Wpf(q))));

        // Control: its squares drawn.
        wind.System = drawing;
        At(p, at);
        int drawnItems = Items();
        int cardApart = DifferingBytes(Card(p), Without(p, wind, q => Card(q)));
        int wpfApart = DifferingBytes(Wpf(p), Without(p, wind, q => Wpf(q)));
        _out.WriteLine($"{look}: control, the wind's squares drawn: {wind.DrawnCount} drawn, {drawnItems - items} more items in the scene, {cardApart} bytes of the card's picture and {wpfApart} of WPF's differ");
        Assert.True(wind.DrawnCount > 0 && drawnItems > items && cardApart > 0 && wpfApart > 0, "control: the wind made to draw its squares draws none - the check sees nothing");
    }

    /// <summary>How far inside a quad a point of the pixels is, in pixels, from each of its four sides (negative outside): its unit
    /// square put on the pixels by a matrix whose inverse is <paramref name="inverse"/> - along u from u's two sides, along v from
    /// v's, each over its own step a pixel, as the card works its cover out (PlaceScene.hlsl's Pixel: min(u, 1 - u) over u's step).</summary>
    private static (double U0, double U1, double V0, double V1) SidesFrom(Matrix inverse, Point at)
    {
        var uv = inverse.Transform(at);
        double perU = Math.Sqrt(inverse.M11 * inverse.M11 + inverse.M21 * inverse.M21), perV = Math.Sqrt(inverse.M12 * inverse.M12 + inverse.M22 * inverse.M22);
        return (uv.X / perU, (1 - uv.X) / perU, uv.Y / perV, (1 - uv.Y) / perV);
    }

    /// <summary>
    /// A quad against one pixel's square (<paramref name="x"/>, <paramref name="y"/> its top left): covered whole - every point of
    /// the square half a pixel or more inside the quad, where both ways lay all of the pixel on (the card's ramp is a pixel wide,
    /// half of it inside; measured: <see cref="WpfAndTheCardLayAPixelsCoverWithinTheSlack"/>) - and touched, some point of it
    /// within a pixel of the quad's sides (where either way can lay some of it on). Its sides are straight, so the square's
    /// corners are its nearest and furthest points.
    /// </summary>
    private static (bool Whole, bool Touched) PixelAgainst(Matrix inverse, int x, int y)
    {
        double least = double.MaxValue, u0 = double.MinValue, u1 = double.MinValue, v0 = double.MinValue, v1 = double.MinValue;
        for (int c = 0; c < 4; c++)
        {
            var s = SidesFrom(inverse, new Point(x + (c & 1), y + (c >> 1)));
            least = Math.Min(least, Math.Min(Math.Min(s.U0, s.U1), Math.Min(s.V0, s.V1)));
            u0 = Math.Max(u0, s.U0); u1 = Math.Max(u1, s.U1); v0 = Math.Max(v0, s.V0); v1 = Math.Max(v1, s.V1);
        }
        return (least >= 0.5, u0 > -1 && u1 > -1 && v0 > -1 && v1 > -1);
    }

    /// <summary>
    /// How far apart WPF and the card lay the part of a pixel a particle covers, measured (Task 9b fix round 2: the slack was
    /// stated): white quads a twentieth of a pixel to three wide (the rain's narrowest drawn at the game's screen is 0.07) and twelve long, at angles from 0 to 90 degrees and sub-pixel
    /// offsets, each alone on nothing at a pixel to a unit of the canvas - on the card as a particle (an unlit flat quad blended
    /// over, as DescribeParticles puts one in the scene, read back by GpuPlaceScene.Capture), in WPF as DrawQuad draws a picture
    /// (a white picture under the quad's transform, read Linear, at one and at four of its texels to a pixel: RenderTargetBitmap,
    /// as RenderStill captures). Opaque white over nothing, each pixel's alpha is its cover, both ways. The most apart over every
    /// pixel is WpfParticleForm.CoverSlack, to a 32nd (no less: it holds; no more: it is not padded). Every pixel whose square is
    /// half a pixel or more inside its quad (<see cref="PixelAgainst"/>: the whole class the systems are held at) is covered whole
    /// both ways, to the byte. Controls: WPF's edges aliased (EdgeMode.Aliased) are past the slack; the whole class as fix round 1
    /// had it (sixteen points of the square inside) takes in pixels covered less than whole.
    /// </summary>
    [Fact]
    public void WpfAndTheCardLayAPixelsCoverWithinTheSlack() => WindowHarness.Run(_ =>
    {
        const int W = 640, H = 360, Cell = 24, Length = 12;
        var widths = new[] { 0.05, 0.1, 0.25, 0.5, 0.75, 1, 1.5, 2, 3 };
        var angles = new[] { 0, 10, 22.5, 30, 45, 60, 77.5, 90 };
        var offsets = new[] { (0.0, 0.0), (0.25, 0.5), (0.5, 0.125), (0.75, 0.875) };
        var quads = new List<(Matrix M, int Width)>();
        int col = 0, row = 0;
        for (int wi = 0; wi < widths.Length; wi++)
            foreach (double angle in angles)
                foreach (var (ox, oy) in offsets)
                {
                    double cos = Math.Cos(angle * Math.PI / 180), sin = Math.Sin(angle * Math.PI / 180), w = widths[wi];
                    var m = new Matrix(Length * cos, Length * sin, -w * sin, w * cos, 0, 0);
                    m.OffsetX = col * Cell + Cell / 2.0 + ox - (m.M11 + m.M21) / 2;
                    m.OffsetY = row * Cell + Cell / 2.0 + oy - (m.M12 + m.M22) / 2;
                    quads.Add((m, wi));
                    if (++col == W / Cell) { col = 0; row++; }
                }
        Assert.True(row < H / Cell, "the quads do not fit");

        // On the card: each a particle as the scene has one.
        using var card = GpuPlaceScene.TryCreate();
        Assert.True(card != null, "no graphics card to measure on");
        var f = new PlaceFrame { Vw = W, Vh = H, ViewX = 0, ViewY = 0, ViewW = W, ViewH = H, CanvasW = 1920, CanvasH = 1080 };
        foreach (var (m, _) in quads)
        {
            ref var item = ref f.Add();
            item.BuiltIn = PlaceBuiltIn.Solid;
            item.Kind = PlaceItemKind.Particle;
            item.Blend = ParticleBlend.Alpha;
            item.Lit = 2;
            item.Opacity = 1f;
            item.R = item.G = item.B = item.A = 1f;
            item.M11 = m.M11; item.M12 = m.M12; item.M21 = m.M21; item.M22 = m.M22; item.OffsetX = m.OffsetX; item.OffsetY = m.OffsetY;
        }
        var onCard = new byte[W * H * 4];
        card!.Capture(f, onCard, null);

        // In WPF: each a white picture under its transform, as DrawQuad draws one.
        byte[] InWpf(EdgeMode edges, double texelsAPixel)
        {
            // The options on a group of the drawings (a DrawingVisual's own attached ones are not read - set there, aliased drew the
            // same picture; on the weather's layer, a UIElement, they are).
            var group = new DrawingGroup();
            RenderOptions.SetBitmapScalingMode(group, BitmapScalingMode.Linear);
            RenderOptions.SetEdgeMode(group, edges);
            using (var dc = group.Open())
                foreach (var (m, wi) in quads)
                {
                    int tw = Math.Max(1, (int)Math.Round(Length * texelsAPixel)), th = Math.Max(1, (int)Math.Round(widths[wi] * texelsAPixel));
                    var white = BitmapSource.Create(tw, th, 96, 96, PixelFormats.Pbgra32, null, Enumerable.Repeat((byte)255, tw * th * 4).ToArray(), tw * 4);
                    white.Freeze();
                    dc.PushTransform(new MatrixTransform(m));
                    dc.DrawImage(white, new Rect(0, 0, 1, 1));
                    dc.Pop();
                }
            var shot = new DrawingVisual();
            using (var dc = shot.RenderOpen()) dc.DrawDrawing(group);
            var capture = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
            capture.Render(shot);
            var px = new byte[W * H * 4];
            capture.CopyPixels(px, W * 4, 0);
            return px;
        }

        // The most apart over every pixel, and by width; the whole class's pixels (and fix round 1's) not covered whole.
        (double Most, double[] ByWidth, int Whole, int WholeShort, int OldWhole, int OldWholeShort) Measure(byte[] wpf)
        {
            double most = 0;
            for (int i = 3; i < wpf.Length; i += 4) most = Math.Max(most, Math.Abs(onCard[i] - wpf[i]) / 255.0);
            var byWidth = new double[widths.Length];
            int whole = 0, wholeShort = 0, oldWhole = 0, oldWholeShort = 0;
            foreach (var (m, wi) in quads)
            {
                var inverse = m;
                inverse.Invert();
                var box = new Rect(m.Transform(new Point(0, 0)), m.Transform(new Point(1, 1)));
                box.Union(new Rect(m.Transform(new Point(1, 0)), m.Transform(new Point(0, 1))));
                for (int y = (int)Math.Floor(box.Top) - 2; y <= (int)Math.Ceiling(box.Bottom) + 2; y++)
                    for (int x = (int)Math.Floor(box.Left) - 2; x <= (int)Math.Ceiling(box.Right) + 2; x++)
                    {
                        int i = (y * W + x) * 4 + 3;
                        byWidth[wi] = Math.Max(byWidth[wi], Math.Abs(onCard[i] - wpf[i]) / 255.0);
                        bool full = onCard[i] == 255 && wpf[i] == 255;
                        if (PixelAgainst(inverse, x, y).Whole) { whole++; if (!full) wholeShort++; }
                        int inside = 0;
                        for (int k = 0; k < 16; k++)
                        {
                            var uv = inverse.Transform(new Point(x + (k % 4 + 0.5) / 4, y + (k / 4 + 0.5) / 4));
                            if (uv.X >= 0 && uv.X <= 1 && uv.Y >= 0 && uv.Y <= 1) inside++;
                        }
                        if (inside == 16) { oldWhole++; if (!full) oldWholeShort++; }
                    }
            }
            return (most, byWidth, whole, wholeShort, oldWhole, oldWholeShort);
        }

        double slack = WpfParticleForm.CoverSlack, measured = 0;
        var smooth = new double[widths.Length];
        foreach (double texels in new[] { 1.0, 4.0 })
        {
            var m = Measure(InWpf(EdgeMode.Unspecified, texels));
            measured = Math.Max(measured, m.Most);
            for (int k = 0; k < widths.Length; k++) smooth[k] = Math.Max(smooth[k], m.ByWidth[k]);
            _out.WriteLine($"WPF's picture at {texels} texels a pixel: the covers at most {m.Most:F3} apart (by width {string.Join(", ", widths.Select((w, k) => $"{w}: {m.ByWidth[k]:F3}"))}); "
                           + $"the whole class {m.Whole} pixels, {m.WholeShort} not covered whole; fix round 1's {m.OldWhole}, {m.OldWholeShort} not covered whole");
            Assert.True(m.Whole > 100 && m.WholeShort == 0, $"at {texels} texels a pixel, {m.WholeShort} of the {m.Whole} pixels half a pixel inside a quad are not covered whole both ways");
            Assert.True(m.OldWholeShort > 0, $"control: fix round 1's whole class ({m.OldWhole} pixels) has none covered less than whole - the class's edge shows nothing");
        }
        _out.WriteLine($"measured slack {measured:F4} ({Math.Ceiling(measured * 32)}/32); stated {slack:F4}");
        Assert.True(measured <= slack && slack <= Math.Ceiling(measured * 32) / 32, $"measured the covers {measured:F4} apart at most; the stated slack is {slack:F4} - it must be that to a 32nd, rounded up");
        // Control: aliased, the edges of the quads a pixel wide or more (where the slack is not the thin quads') are far apart.
        var aliased = Measure(InWpf(EdgeMode.Aliased, 4.0));
        _out.WriteLine($"control, WPF's edges aliased: the covers at most {aliased.Most:F3} apart (by width {string.Join(", ", widths.Select((w, k) => $"{w}: {aliased.ByWidth[k]:F3}"))})");
        for (int k = 0; k < widths.Length; k++)
            if (widths[k] >= 1)
                Assert.True(aliased.ByWidth[k] > 2 * smooth[k], $"control: quads {widths[k]} pixels wide with WPF's edges aliased are only {aliased.ByWidth[k]:F3} apart, smoothed {smooth[k]:F3} - the measure shows nothing");
    });

    /// <summary>
    /// How far apart the two ways' copies of a particle's picture are, measured (Task 9b fix round 2: the slack was stated): the
    /// rain's picture at each copy the game has, and a picture of noise 256 across at each of its nine, on the card, each drawn
    /// as a particle reading the nearest texel of that copy (Sampling
    /// GamePoint) at one of its texels to a pixel, its quad on whole pixels, white, alpha 1, over nothing - each pixel's alpha is
    /// that texel's, as the card made the copy (GpuPlaceScene.Keep: GenerateMips) - against WPF's (WpfParticleForm.HalfCopy, from
    /// the same bytes, GpuPlaceScene.Pbgra). The full-size copy is the picture itself both ways: 0 apart. The most apart over
    /// the smaller ones is WpfParticleForm.Resampling, to a byte (no less: it holds; no more: it is not padded). Control: read
    /// against the full-size picture at the same points instead, each smaller copy is far more apart - the measure sees which
    /// copy is read.
    /// </summary>
    [Fact]
    public void TheCardsCopiesOfAPictureAreWpfsWithinResampling() => WindowHarness.Run(_ =>
    {
        // The rain's picture, and one of noise (every alpha byte, no two neighbours alike: the halvings' rounding as unlike as
        // a picture makes it) with more copies than any of the weather's.
        var rain = GameParticleSystem.Vanilla("rainOutside");
        const int N = 256;
        var random = new Random(9);
        var noisePx = new byte[N * N * 4];
        for (int i = 0; i < N * N; i++)
        {
            byte a = (byte)random.Next(256);
            noisePx[i * 4] = noisePx[i * 4 + 1] = noisePx[i * 4 + 2] = noisePx[i * 4 + 3] = a;   // white, premultiplied
        }
        var noise = BitmapSource.Create(N, N, 96, 96, PixelFormats.Pbgra32, null, noisePx, N * 4);
        noise.Freeze();
        using var card = GpuPlaceScene.TryCreate();
        Assert.True(card != null, "no graphics card to measure on");
        const int W = N + 8, H = N + 8, At = 4;
        var apart = new List<int>();
        int controlLeast = int.MaxValue;
        foreach (var (name, picture, mips) in new[] { ("the rain's", rain.Texture!, rain.TextureMips), ("noise", (BitmapSource)noise, 0) })
        {
            var full = GpuPlaceScene.Pbgra(picture, out int pw, out int ph);
            var copies = new List<(byte[] Px, int W, int H)> { (full, pw, ph) };
            int count = mips > 0 ? mips : (int)Math.Log2(Math.Max(pw, ph)) + 1;
            for (int l = 1; l < count; l++) copies.Add(WpfParticleForm.HalfCopy(copies[^1].Px, copies[^1].W, copies[^1].H));
            for (int l = 0; l < copies.Count; l++)
            {
                var (cp, cw, ch) = copies[l];
                var f = new PlaceFrame { Vw = W, Vh = H, ViewX = 0, ViewY = 0, ViewW = W, ViewH = H, CanvasW = 1920, CanvasH = 1080 };
                ref var item = ref f.Add();
                item.Bitmap = picture;
                item.Kind = PlaceItemKind.Particle;
                item.Blend = ParticleBlend.Alpha;
                item.Sampling = PlaceSampling.GamePoint;
                item.Mips = (byte)mips;
                item.Lit = 2;
                item.Opacity = 1f;
                item.R = item.G = item.B = item.A = 1f;
                item.M11 = cw; item.M22 = ch; item.OffsetX = At; item.OffsetY = At;
                var onCard = new byte[W * H * 4];
                card!.Capture(f, onCard, null);
                int most = 0, control = 0;
                for (int y = 0; y < ch; y++)
                    for (int x = 0; x < cw; x++)
                    {
                        int a = onCard[((At + y) * W + At + x) * 4 + 3];
                        most = Math.Max(most, Math.Abs(a - cp[(y * cw + x) * 4 + 3]));
                        // The full-size picture's nearest texel to this pixel's middle.
                        int fx = Math.Min(pw - 1, (int)((x + 0.5) / cw * pw)), fy = Math.Min(ph - 1, (int)((y + 0.5) / ch * ph));
                        control = Math.Max(control, Math.Abs(a - full[(fy * pw + fx) * 4 + 3]));
                    }
                _out.WriteLine($"{name} copy {l} ({cw}x{ch}): the card's alpha at most {most} bytes from WPF's; from the full-size picture's {control}");
                while (apart.Count <= l) apart.Add(0);
                apart[l] = Math.Max(apart[l], most);
                if (l > 0) controlLeast = Math.Min(controlLeast, control);
            }
        }
        double stated = WpfParticleForm.Resampling * 255;
        int smaller = apart.Skip(1).Max();
        _out.WriteLine($"by copy, at most {string.Join(", ", apart)} bytes apart: the full-size copy {apart[0]}, the smaller ones {smaller} (stated {stated:F2}); control at least {controlLeast}");
        Assert.Equal(0, apart[0]);
        Assert.True(Math.Abs(smaller - stated) < 1e-9, $"the smaller copies are at most {smaller} bytes apart; WpfParticleForm.Resampling states {stated:F2}");
        Assert.True(controlLeast > 2 * apart.Max(), $"control: read against the full-size picture, a smaller copy is only {controlLeast} bytes apart - the measure does not see which copy is read");
    });

    /// <summary>Where a layer's particles are, as WPF drew them (their quads: the card draws the same) on a picture of
    /// <paramref name="outW"/> x <paramref name="outH"/> pixels of the canvas's <paramref name="part"/>: at each pixel how many
    /// quads cover it whole and how many touch it (<see cref="PixelAgainst"/>).</summary>
    private static (int[] Whole, int[] Touching) CoverOf(PlacePreview.GameParticleLayer layer, Rect part, int outW, int outH)
    {
        var whole = new int[outW * outH];
        var touching = new int[outW * outH];
        double kx = outW / part.Width, ky = outH / part.Height;
        var toPixels = new Matrix(kx, 0, 0, ky, -part.X * kx, -part.Y * ky);
        foreach (var q in layer.DrawnQuads)
        {
            var m = q.M;
            m.Append(toPixels);
            if (!m.HasInverse) continue;
            var inverse = m;
            inverse.Invert();
            var box = new Rect(m.Transform(new Point(0, 0)), m.Transform(new Point(1, 1)));
            box.Union(new Rect(m.Transform(new Point(1, 0)), m.Transform(new Point(0, 1))));
            int x0 = Math.Max(0, (int)Math.Floor(box.Left) - 2), x1 = Math.Min(outW - 1, (int)Math.Ceiling(box.Right) + 2);
            int y0 = Math.Max(0, (int)Math.Floor(box.Top) - 2), y1 = Math.Min(outH - 1, (int)Math.Ceiling(box.Bottom) + 2);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    var (w, t) = PixelAgainst(inverse, x, y);
                    if (w) whole[y * outW + x]++;
                    if (t) touching[y * outW + x]++;
                }
        }
        return (whole, touching);
    }

    /// <summary>What a layer changes in a picture, WPF's against the card's (green, each the picture with the layer against
    /// without it), over the pixels one of its particles covers whole and no other touches, and over every pixel they touch:
    /// how many, the most apart; and the most the card's picture changes there (the light the system gives).</summary>
    private sealed record Spread(int Whole, int WholeMost, int Any, int AnyMost, int Light);

    private static Spread Against(byte[] wpf, byte[] wpfWithout, byte[] card, byte[] cardWithout, (int[] Whole, int[] Touching) where)
    {
        int whole = 0, wholeMost = 0, any = 0, anyMost = 0, light = 0;
        for (int px = 0; px < where.Touching.Length; px++)
        {
            if (where.Touching[px] == 0) continue;
            int i = px * 4 + 1;
            int apart = Math.Abs((wpf[i] - wpfWithout[i]) - (card[i] - cardWithout[i]));
            any++;
            anyMost = Math.Max(anyMost, apart);
            light = Math.Max(light, Math.Abs(card[i] - cardWithout[i]));
            if (where.Whole[px] != 1 || where.Touching[px] != 1) continue;
            whole++;
            wholeMost = Math.Max(wholeMost, apart);
        }
        return new Spread(whole, wholeMost, any, anyMost, light);
    }

    /// <summary>The bound WPF's drawing of a system is held to at a pixel its particles cover whole (WpfParticleForm.WholeOverBound,
    /// WholeAddedBound).</summary>
    private static double WholeBound(GameParticleSystem s)
        => s.Blend == ParticleBlend.Additive ? PlacePreview.WpfWholeAddedBound : PlacePreview.WpfWholeOverBound;

    /// <summary>
    /// The systems held both ways: outside over Night (its dark half and its white), inside through the Hall's window over nothing
    /// - each with where on the canvas the particle zoomed in on may be: the part shown about it inside Night's dark half (over
    /// its white the rain and the snow change almost nothing) and inside the Hall's window.
    /// </summary>
    private static readonly (string Place, PreviewWeather Weather, string Id, Rect Within)[] HeldSystems =
    {
        ("night", PreviewWeather.Rain, "rainOutside", new Rect(140, 90, 600, 900)), ("night", PreviewWeather.Snow, "snowOutside", new Rect(140, 90, 600, 900)),
        ("hall", PreviewWeather.Rain, "rainInside", new Rect(760, 360, 400, 360)), ("hall", PreviewWeather.Snow, "snowInside", new Rect(760, 360, 400, 360)),
    };

    /// <summary>
    /// Where the class of any pixel a system's particles touch is held at all: where the most light it gives is past the cover
    /// bound (below it, nothing WPF draws of it can be past the bound - it is no check, and is said so). Pinned, each system, way
    /// and size, so that one moving in or out is seen rather than passed: worked out from what the card draws. With the cover
    /// slack measured (WpfAndTheCardLayAPixelsCoverWithinTheSlack) the bound is 194, past every light the rain gives (185 at
    /// most): the rain's touched pixels are not held at all. The snow's are, its light past 194 everywhere.
    /// </summary>
    private static readonly HashSet<string> AnyClassHeld = new()
    {
        "snowOutside, scene, 1:1", "snowOutside, scene, 8x", "snowInside, scene, 1:1", "snowInside, scene, 8x",
        "snowOutside, look, 1:1", "snowOutside, look, 8x", "snowInside, look, 1:1", "snowInside, look, 8x",
    };

    /// <summary>
    /// One system held: WPF's picture (<paramref name="wpfDraw"/>) against the card's (<paramref name="cardDraw"/>), each with the
    /// system against without it, at the pixels its particles touch - at the game's screen (1920x1080) and zoomed in as far as the
    /// preview goes (8 times: a 240x135 part of the canvas over the same 1920x1080) about the brightest of its particles in
    /// <paramref name="within"/>, where both read the full-size copy of its picture (the rain's; the snow's glow has none) - the
    /// most apart where one of them covers a pixel whole (and no other touches it: where several overlap, each one's distance is
    /// on top of the one before's) within <see cref="WholeBound"/>, and at any pixel they touch within PlacePreview.WpfCoverBound
    /// where that is held (<see cref="AnyClassHeld"/>). Controls on the same measures: WPF's own over at the particle's alpha
    /// (Task 3's drawing) is past the whole bound; and on the any class, the two defects a drawing of the edges could plausibly
    /// have - that own over, and the particles' edges aliased (EdgeMode.Aliased: none of a pixel or all of it) - each said, and
    /// held past the cover bound or within it as <see cref="AnyClassCatches"/> pins it.
    /// </summary>
    private void HoldTheSystem(PlacePreview p, PlacePreview.GameParticleLayer layer, string key, string what, Rect within,
                               Func<PlacePreview, Rect?, byte[]> wpfDraw, Func<PlacePreview, Rect?, byte[]> cardDraw, List<string> failures)
    {
        void Check(bool holds, string otherwise) { if (!holds) failures.Add(otherwise); }
        const double t = 4.0;
        At(p, t);
        var brightest = layer.DrawnQuads.Select(q => (q.A, Middle: q.M.Transform(new Point(0.5, 0.5)))).Where(q => within.Contains(q.Middle))
                             .OrderByDescending(q => q.A).FirstOrDefault();
        Assert.True(brightest.A > 0, $"{what}: none of its particles in view to zoom in on");
        var zoomed = new Rect(brightest.Middle.X - 120, brightest.Middle.Y - 67.5, 240, 135);
        foreach (var (part, size) in new (Rect?, string)[] { (null, "1:1"), (zoomed, "8x") })
        {
            At(p, t);
            var shown = part ?? new Rect(0, 0, 1920, 1080);
            var cover = CoverOf(layer, shown, 1920, 1080);
            var card = cardDraw(p, part);
            var cardWithout = Without(p, layer, q => cardDraw(q, part));
            (Spread Spread, byte[] Picture) WpfNow()
            {
                At(p, t);
                var wpf = wpfDraw(p, part);
                var wpfWithout = Without(p, layer, q => wpfDraw(q, part));
                return (Against(wpf, wpfWithout, card, cardWithout, cover), wpf);
            }
            double whole = WholeBound(layer.System), any = PlacePreview.WpfCoverBound;
            string at = $"{what}, {size}", which = $"{key}, {size}";
            var (form, formPicture) = WpfNow();
            // The controls: WPF's own over; the particles' edges aliased.
            (Spread Spread, byte[] Picture) plain, aliased;
            PlacePreview.PlainWpfBlendForTests = true;
            try { plain = WpfNow(); }
            finally { PlacePreview.PlainWpfBlendForTests = false; }
            RenderOptions.SetEdgeMode(layer, EdgeMode.Aliased);
            try { aliased = WpfNow(); }
            finally { layer.ClearValue(RenderOptions.EdgeModeProperty); }
            At(p, t);
            bool anyHeld = form.Light > any;
            // How wide its particles are drawn here (their quads' narrower side, in the picture's pixels).
            double k = 1920 / shown.Width;
            var inView = layer.DrawnQuads.Where(q => shown.Contains(q.M.Transform(new Point(0.5, 0.5)))).ToList();
            var drawnWidths = inView.Select(q => k * Math.Min(Math.Sqrt(q.M.M11 * q.M.M11 + q.M.M12 * q.M.M12), Math.Sqrt(q.M.M21 * q.M.M21 + q.M.M22 * q.M.M22)))
                                    .OrderBy(v => v).ToList();
            // Which copies of its picture are read here (PlaceItem.CopyAt: both ways pick by it).
            var s = layer.System;
            var copiesRead = s.Texture == null ? new List<int>()
                : inView.Select(q => PlaceItem.CopyAt(PlaceItem.CopyLod(q.M.M11 * k, q.M.M21 * k, q.M.M12 * k, q.M.M22 * k,
                                                                         s.Texture.PixelWidth / Math.Max(1, s.TilesX), s.Texture.PixelHeight / Math.Max(1, s.TilesY)), s.TextureMips))
                        .Distinct().OrderBy(c => c).ToList();
            _out.WriteLine($"{at}: {drawnWidths.Count} particles in view, {(drawnWidths.Count > 0 ? $"{drawnWidths[0]:F2} to {drawnWidths[^1]:F2} pixels wide (median {drawnWidths[drawnWidths.Count / 2]:F2})" : "none")}, "
                           + $"{(s.Texture == null ? "no picture (a glow)" : "its picture's copies " + string.Join(", ", copiesRead) + " read")}; its light at most {form.Light}");
            if (part != null && s.Texture != null) Check(copiesRead.Contains(0), $"{at}: zoomed in, no particle reads its picture's full-size copy (copies {string.Join(", ", copiesRead)})");
            _out.WriteLine($"{at}: covered whole by one {form.Whole} pixels, {form.WholeMost} levels apart at most (bound {whole}); touched {form.Any}, {form.AnyMost} at most "
                           + (anyHeld ? $"(bound {any})" : $"(its light at most {form.Light}, within the cover bound {any}: no check)"));
            _out.WriteLine($"{at}, controls: WPF's own over {plain.Spread.WholeMost} covered whole, {plain.Spread.AnyMost} touched; edges aliased {aliased.Spread.WholeMost} covered whole, "
                           + $"{aliased.Spread.AnyMost} touched ({DifferingBytes(aliased.Picture, formPicture)} bytes of the picture changed)");
            Check(form.Whole > 20, $"{at}: only {form.Whole} pixels covered whole to hold");
            Check(form.WholeMost <= whole, $"{at}: where one of its particles covers a pixel whole WPF is {form.WholeMost} levels from the card, past {whole}");
            Check(plain.Spread.WholeMost > whole, $"{at}, control: WPF's own over is within the whole bound too ({plain.Spread.WholeMost} levels)");
            // A picture's particles have edges to alias; the snow's glow is nothing at its quad's sides (it fades out before them).
            if (layer.System.Texture != null)
                Check(DifferingBytes(aliased.Picture, formPicture) > 0, $"{at}, control: the particles' edges aliased drew the same picture - the control did nothing");
            else
                Check(aliased.Spread.WholeMost == form.WholeMost && aliased.Spread.AnyMost == form.AnyMost,
                      $"{at}: the glow drawn with its edges aliased is held otherwise ({aliased.Spread.WholeMost}, {aliased.Spread.AnyMost}) - it is something at its quad's sides");
            Check(anyHeld == AnyClassHeld.Contains(which),
                        $"{at}: its light at most {form.Light} is {(anyHeld ? "past" : "within")} the cover bound {any}, but the any class is pinned as {(AnyClassHeld.Contains(which) ? "held" : "not held")} there");
            if (!anyHeld) continue;
            Check(form.AnyMost <= any, $"{at}: at a pixel its particles touch WPF is {form.AnyMost} levels from the card, past {any}");
            // What the any class sees of the plausible defects, pinned both ways: what it is pinned to see is past the bound, what not
            // within it.
            var catches = AnyClassCatches.TryGetValue(which, out var pinned) ? pinned : Array.Empty<string>();
            Check(plain.Spread.AnyMost > any == catches.Contains("over"),
                  $"{at}, control: WPF's own over is {plain.Spread.AnyMost} levels at most, {(plain.Spread.AnyMost > any ? "past" : "within")} the cover bound - pinned as {(catches.Contains("over") ? "" : "not ")}seen");
            Check(aliased.Spread.AnyMost > any == catches.Contains("aliased"),
                  $"{at}, control: the edges aliased are {aliased.Spread.AnyMost} levels at most, {(aliased.Spread.AnyMost > any ? "past" : "within")} the cover bound - pinned as {(catches.Contains("aliased") ? "" : "not ")}seen");
        }
    }

    /// <summary>
    /// Of the systems, ways and sizes whose any class is held (<see cref="AnyClassHeld"/>), the plausible defects that class sees past
    /// the cover bound - "over" (WPF's own over), "aliased" (the edges aliased) - measured, pinned; where it sees neither, it is a
    /// gross check only (it would see the particles drawn somewhere else, not drawn wrong). Measured: the snow's sees WPF's own over
    /// (205 to 231 levels) - as its whole class does, its glow covering whole nearly every pixel it touches - and nothing of its
    /// edges (its glow is nothing at its quad's sides: aliased draws the same). So the any class is a gross check: past what the
    /// whole class holds, it holds nothing a plausible defect would show.
    /// </summary>
    private static readonly Dictionary<string, string[]> AnyClassCatches = AnyClassHeld.ToDictionary(k => k, _ => new[] { "over" });

    /// <summary>
    /// The processor's look takes the weather as WPF draws it, and WPF's drawing is within its stated bounds of the card's, per
    /// system, the most apart at each class of pixel (Task 9b fix rounds 1 and 2): where its particles cover a pixel whole, the
    /// form's bound with what WPF does to the alpha, the bytes and what it reads between texels (WpfParticleForm.WholeOverBound,
    /// WholeAddedBound); at any pixel they touch, the cover's (WpfParticleForm.CoverBound: WPF lays part of a pixel on in the
    /// screen's bytes, and the two lay it up to the measured CoverSlack apart). GameParticlesTests.TheDrawingsBoundsAreWorkedOut
    /// works both out. The scene as each draws it, no lights, no post, at the game's screen and zoomed in eight times. Outside
    /// over Night (dark and white), inside through the Hall's window over nothing. Controls on the same measures
    /// (<see cref="HoldTheSystem"/>).
    /// </summary>
    [Theory, MemberData(nameof(Looks))]
    public void TheProcessorDrawsTheWeatherAsTheCardDoes(string look) => InRoom(look, r =>
    {
        var p = r.Preview;
        var failures = new List<string>();
        foreach (var (key, weather, id, within) in HeldSystems)
        {
            r.Show(key);
            r.PressTo(weather);
            HoldTheSystem(p, p.WeatherLayers.Single(l => l.System.Id == id), $"{id}, scene", $"{look}, {id}", within, (q, part) => Wpf(q, part: part), (q, part) => Card(q, part: part), failures);
        }
        Assert.True(failures.Count == 0, string.Join(" | ", failures));
    });

    /// <summary>
    /// The look path too (the review of Task 9b): the place's lights and the game's look - its colour under the weather, its bloom,
    /// its flares - on both ways, the processor's (GamePost over WPF's captures, the lit mask with the weather's particles in it) and
    /// the card's, held as <see cref="TheProcessorDrawsTheWeatherAsTheCardDoes"/> holds the scene: at the pixels the particles touch
    /// only, under rain and under snow, outside and inside, at the game's screen and zoomed in, with the same controls.
    /// </summary>
    [Theory, MemberData(nameof(Looks))]
    public void TheProcessorsLookDrawsTheWeatherAsTheCardsDoes(string look) => InRoom(look, r =>
    {
        var p = r.Preview;
        Assert.True(p.LookLights, "the look's Lights box is not ticked");
        var failures = new List<string>();
        foreach (var (key, weather, id, within) in HeldSystems)
        {
            r.Show(key);
            r.PressTo(weather);
            Assert.NotNull(p.LookWeather);
            HoldTheSystem(p, p.WeatherLayers.Single(l => l.System.Id == id), $"{id}, look", $"{look}, {id}, the look", within, LookOnTheProcessor, LookOnTheCard, failures);
        }
        Assert.True(failures.Count == 0, string.Join(" | ", failures));
    });

    /// <summary>The look as the processor works it out from WPF's captures, and as the card does (BGRA, opaque, the game's screen
    /// or a part of it over the same size).</summary>
    private static byte[] LookOnTheProcessor(PlacePreview p, Rect? part)
        => p.RenderStill(look: true, lights: true, part: part) ?? throw new Xunit.Sdk.XunitException("the processor drew no look");

    private static byte[] LookOnTheCard(PlacePreview p, Rect? part)
        => p.RenderStillOnCard(look: true, lights: true, part: part) ?? throw new Xunit.Sdk.XunitException("the card drew no look (" + p.CardFailure + ")");

    /// <summary>
    /// The snow is its material's procedural glow, worked out from the game's numbers for it (GlowOf: power 4, from 0 to 1.5, at
    /// most 2): each flake a disc brightest at its middle and fading out before its quad's sides - on the card (the glow worked
    /// out at each pixel's middle) and in WPF (its picture of the glow). Measured on each flake that stands apart over Night's
    /// dark half: where its quad is a fifth of the way in from a corner, the brightening is a tenth of its middle's at most.
    /// Control: the same snow with its material made flat (no glow) draws squares, as bright at those points as in the middle.
    /// </summary>
    [Theory, MemberData(nameof(Looks))]
    public void TheSnowIsAGlowFromItsMiddleOut(string look) => InRoom(look, r =>
    {
        var p = r.Preview;
        r.Show("night");
        r.PressTo(PreviewWeather.Snow);
        var snow = p.WeatherLayers.Single(l => l.System.Id == "snowOutside");
        Assert.NotNull(snow.System.Glow);
        // The brightening a fifth of the way in from its quad's corners against its middle's, over each flake apart on the dark.
        (int Flakes, double Corners) Shape(Func<PlacePreview, byte[]> draw, string how)
        {
            At(p, 4.0);
            var with = draw(p);
            var without = Without(p, snow, draw);
            var boxes = snow.DrawnBoxes;
            var quads = snow.DrawnQuads;
            var ratios = new List<double>();
            for (int k = 0; k < boxes.Count; k++)
            {
                var box = boxes[k];
                if (box.Width < 6 || box.Right > 900 || box.Left < 2 || box.Top < 2 || box.Bottom > 1078) continue;   // the dark half, whole
                var apart = Rect.Inflate(box, 2, 2);
                bool alone = true;
                for (int j = 0; j < boxes.Count && alone; j++) alone = j == k || !apart.IntersectsWith(boxes[j]);
                if (!alone) continue;
                int Brightening(double u, double v)
                {
                    var pt = quads[k].M.Transform(new Point(u, v));
                    int i = ((int)pt.Y * 1920 + (int)pt.X) * 4 + 1;
                    return with[i] - without[i];
                }
                int middle = Brightening(0.5, 0.5);
                if (middle < 20) continue;   // too faint a flake to measure
                double corners = (Brightening(0.2, 0.2) + Brightening(0.8, 0.2) + Brightening(0.2, 0.8) + Brightening(0.8, 0.8)) / 4.0;
                ratios.Add(corners / middle);
            }
            ratios.Sort();
            double median = ratios.Count > 0 ? ratios[ratios.Count / 2] : double.NaN;
            _out.WriteLine($"{look}, {how}: {ratios.Count} flakes apart measured; a fifth in from the corners {median:P0} of the middle's brightening (median)");
            return (ratios.Count, median);
        }
        foreach (var (how, draw) in new (string, Func<PlacePreview, byte[]>)[] { ("the card", q => Card(q)), ("WPF", q => Wpf(q)) })
        {
            var (flakes, corners) = Shape(draw, how + ", the glow");
            Assert.True(flakes >= 5, $"{how}: only {flakes} flakes stood apart to measure");
            Assert.True(corners <= 0.1, $"{how}: a fifth in from its corners a flake is {corners:P0} as bright as its middle - not the glow's disc");
        }
        // Control: the same snow, its material flat - a plain square of its colour.
        snow.System = Changed(snow.System, d => { d["renderer"]!["material"]!["procedural"] = false; d["renderer"]!["material"]!["flat"] = true; });
        Assert.Null(snow.System.Glow);
        var (squares, flat) = Shape(q => Card(q), "the card, the snow made flat");
        Assert.True(squares >= 5 && flat >= 0.7, $"control: the flat snow's squares are {flat:P0} as bright a fifth in from their corners ({squares} measured) - the check sees no disc");
    });

    /// <summary>
    /// The weather does not drift with Preview parallax (its systems are at the scene's root, not under the level): with the
    /// cursor at the screen's edge, the rain's quads in the card's scene and as WPF drew them are where they were. Control: the
    /// place's back picture moves with the cursor.
    /// </summary>
    [Fact]
    public void TheWeatherDoesNotDriftWithPreviewParallax() => InRoom("Light", r =>
    {
        var p = r.Preview;
        r.Show("night");
        r.PressTo(PreviewWeather.Rain);
        var rain = Assert.Single(p.WeatherLayers);
        var tick = (CheckBox)r.Window.FindName("PlaceParallaxPreview");
        bool was = tick.IsChecked == true;
        try
        {
            tick.IsChecked = true;
            Settle(r.Window);
            var screen = new Rect(-1920, 0, 1920, 1080);
            p.FollowCursor(-960, 540, screen);   // the middle: the place as it was made
            WindowHarness.Pump();
            (List<PlaceItem> Pictures, List<PlaceItem> Drops, List<Rect> Boxes, Point Origin) Now()
            {
                At(p, 4.0);
                var f = p.DescribeNowForTests() ?? throw new Xunit.Sdk.XunitException("the scene could not be described");
                var items = f.Items.Take(f.Count).ToList();
                return (items.Where(i => i.Kind == PlaceItemKind.Picture).ToList(), items.Where(i => i.Kind == PlaceItemKind.Particle).ToList(),
                        rain.DrawnBoxes.ToList(), rain.DrawnOrigin);
            }
            var made = Now();
            p.FollowCursor(-1920, 540, screen);  // the left edge
            WindowHarness.Pump();
            var drifted = Now();
            Assert.NotNull(p.Drift);
            double pictureMoved = made.Pictures.Zip(drifted.Pictures, (a, b) => Math.Max(Math.Abs(a.OffsetX - b.OffsetX), Math.Abs(a.OffsetY - b.OffsetY))).Max();
            double dropsMoved = made.Drops.Zip(drifted.Drops, (a, b) => Math.Max(Math.Abs(a.OffsetX - b.OffsetX), Math.Abs(a.OffsetY - b.OffsetY))).DefaultIfEmpty(0).Max();
            _out.WriteLine($"the cursor at the screen's edge: the place's pictures moved {pictureMoved:F2} px at most; the rain's {made.Drops.Count} drops {dropsMoved:F4} px; "
                           + $"WPF's origin of the rain {made.Origin} then {drifted.Origin}");
            Assert.True(pictureMoved > 1, "control: the place's back picture does not move with the cursor - the check sees no drift");
            Assert.NotEmpty(made.Drops);
            Assert.Equal(made.Drops.Count, drifted.Drops.Count);
            Assert.Equal(0, dropsMoved);
            Assert.Equal(made.Origin, drifted.Origin);
            Assert.Equal(made.Boxes, drifted.Boxes);
            Assert.True(rain.RenderTransform == null || rain.RenderTransform.Value.IsIdentity, "the rain's layer is moved");
        }
        finally
        {
            tick.IsChecked = was;
            Settle(r.Window);
        }
    });

    /// <summary>
    /// The Ambient effects tick is the place's own ambience's (its seagulls), never the weather's - the button is the weather's
    /// switch: unticked, the rain stays and draws. Control: it takes the seagulls away. Each read as the game reads its picture
    /// (the seagulls' by the nearest texel, the rain's between the texels of the copy its size reads).
    /// </summary>
    [Fact]
    public void TheAmbientEffectsTickDoesNotHideTheWeather() => InRoom("Light", r =>
    {
        var p = r.Preview;
        r.Vm.SelectedPlace!.KeepSeagulls = true;
        Settle(r.Window);
        r.PressTo(PreviewWeather.Rain);
        var gulls = Assert.Single(p.AmbientLayers);
        var rain = Assert.Single(p.WeatherLayers);
        Assert.Equal(BitmapScalingMode.NearestNeighbor, RenderOptions.GetBitmapScalingMode(gulls));
        Assert.Equal(BitmapScalingMode.Linear, RenderOptions.GetBitmapScalingMode(rain));
        var tick = (CheckBox)r.Window.FindName("PlaceAmbientEffects");
        typeof(ButtonBase).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(tick, null);
        Settle(r.Window);
        try
        {
            Assert.False(p.AmbientEffects);
            Assert.Empty(p.AmbientLayers);   // control: the seagulls go
            rain = Assert.Single(p.WeatherLayers);
            At(p, 4.0);
            Assert.True(rain.DrawnCount > 0, "with Ambient effects off the rain draws nothing");
            var f = p.DescribeNowForTests() ?? throw new Xunit.Sdk.XunitException("the scene could not be described");
            var particles = f.Items.Take(f.Count).Where(i => i.Kind == PlaceItemKind.Particle).ToList();
            Assert.Contains(particles, i => i.Blend == ParticleBlend.Alpha);
            Assert.DoesNotContain(particles, i => i.Blend == ParticleBlend.Multiply);
        }
        finally
        {
            typeof(ButtonBase).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(tick, null);
            Settle(r.Window);
        }
    });

    /// <summary>A preview that does not offer the weather button plays no weather at all (Task 9a's review): the Places
    /// preview with Rain on, its button taken away, has no layers and no weather in its look. Control: given back, the rain is
    /// back.</summary>
    [Fact]
    public void WithoutItsButtonAPreviewPlaysNoWeather() => InRoom("Light", r =>
    {
        var p = r.Preview;
        r.PressTo(PreviewWeather.Rain);
        Assert.NotEmpty(p.WeatherLayers);
        try
        {
            p.HasWeatherButton = false;
            Settle(r.Window);
            Assert.False(r.Button.IsVisible);
            Assert.Empty(p.WeatherLayers);
            Assert.Null(p.LookWeather);
            var f = p.DescribeNowForTests() ?? throw new Xunit.Sdk.XunitException("the scene could not be described");
            Assert.DoesNotContain(f.Items.Take(f.Count), i => i.Kind == PlaceItemKind.Particle);
        }
        finally
        {
            p.HasWeatherButton = true;
            Settle(r.Window);
        }
        Assert.Equal(new[] { "rainOutside" }, Ids(p));
        Assert.Equal(("Outside", "Rain"), p.LookWeather);
    });

    /// <summary>
    /// Over the placeholder (a place whose picture is not there) the button is still shown, saying the weather that is heard
    /// (Task 9a's review: the loop played while the button was hidden there; the beach's loop plays there too) - and it
    /// works there. Control: a place whose Weather is None has neither.
    /// </summary>
    [Fact]
    public void OverThePlaceholderTheButtonSaysWhatIsHeard() => InRoom("Light", r =>
    {
        var p = r.Preview;
        r.Show("lost");
        Assert.True(p.PlaceholderShown, "the place whose picture is not there shows its picture");
        Assert.True(r.Button.IsVisible, "over the placeholder the weather button is not shown");
        r.PressTo(PreviewWeather.Rain);
        Assert.Equal("OutsideRain", Assert.Single(r.Vm.AmbiencePlayer.Playing).Id);
        Assert.Contains(Loc.T("preview.place.weather.rain"), Words(r.Button));
        // Control: None - no button, nothing heard.
        r.Show("plain");
        Assert.False(r.Button.IsVisible);
        Assert.Empty(r.Vm.AmbiencePlayer.Playing);
        r.Show("lost");
        Assert.True(r.Button.IsVisible);
        Assert.Equal("OutsideRain", Assert.Single(r.Vm.AmbiencePlayer.Playing).Id);
    }, lost: true);
}
