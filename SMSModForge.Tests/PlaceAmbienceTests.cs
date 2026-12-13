using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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
/// A pack place's own ambience in its preview (2026-11-29, the author: "on the secret beach seeing the seagulls and
/// hearing the effects. Should also be togglable, as both are a bit intrusive, but default to on"): the game's
/// seagulls, played from the game's own description, drawn only for a pack place whose Keep seagulls is ticked and
/// with the Ambient effects tick on; sorted with the place's pictures at the system's order; described to the look on
/// the card and on the processor (never the slow captures alone), and drawn by WPF with the look off as dark as the
/// card draws them. A game level the pack extends and the place pictures export show none. The two ticks start
/// ticked, are remembered, and never touch the pack. Measured from what is drawn: the layer's own count and boxes,
/// the look's frame and picture; each with a control that must come out the other way.
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class PlaceAmbienceTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-ambience-" + Guid.NewGuid().ToString("N"));

    public PlaceAmbienceTests(ITestOutputHelper o)
    {
        _out = o;
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    public static IEnumerable<object[]> Looks => new[] { new object[] { "Light" }, new object[] { "Neon" } };

    private static void Png(string path, int w, int h, byte r, byte g, byte b)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var px = new byte[w * h * 4];
        for (int i = 0; i < px.Length; i += 4) { px[i] = b; px[i + 1] = g; px[i + 2] = r; px[i + 3] = 255; }
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4)));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    /// <summary>A pack with the place Beach over a plain grey picture (as large as the game's screen and past it, so the
    /// birds fly over it), Keep seagulls as asked, the objects given, and a game level it extends when asked.</summary>
    private void WritePack(bool keepSeagulls, bool extendsTheBeach = false, params GameObjectDef[] objects)
    {
        Png(Path.Combine(_dir, "Places", "front.png"), 2048, 1136, 150, 150, 150);
        var pack = PackRepository.CreateEmpty("ambience.pack");
        var place = new PlaceDef
        {
            Key = "beach", InternalName = "Beach", DisplayName = "Beach", BaseSprite = "Places/front.png", KeepSeagulls = keepSeagulls,
        };
        foreach (var o in objects) place.GameObjects.Add(o);
        pack.Places.Add(place);
        if (extendsTheBeach) pack.VanillaExtensions.Add(new VanillaPlaceExtensionDef { Source = "vanilla:14_Beach" });
        PackRepository.Save(pack, _dir);
    }

    private sealed class Scene
    {
        public MainWindow Window = null!;
        public MainViewModel Vm = null!;
        public PlacePreview Preview = null!;
        public CheckBox Effects = null!, Sound = null!;
        /// <summary>The place shown (the view model the window holds now: an undo can make it again).</summary>
        public PlaceViewModel Place => Vm.SelectedPlace!;
    }

    private static void MarkSaved(MainViewModel vm)
        => typeof(MainViewModel).GetMethod("MarkSaved", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(vm, null);

    private static void Settle(Window window)
    {
        WindowHarness.Pump();
        window.UpdateLayout();
        WindowHarness.Pump();
    }

    /// <summary>A tick box clicked: the method a mouse's click on it calls, which toggles it and raises its Click.</summary>
    private static void Click(ToggleButton tick)
        => typeof(ButtonBase).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(tick, null);

    /// <summary>The pack open on the Places tab with Beach shown, in the look named; the ticks put back after.</summary>
    private void Run(string look, Action<Scene> body)
    {
        Assert.NotNull(PreviewBackdropManager.All.First(d => !d.IsNone).SceneWaited());
        bool wasEffects = EditorPrefs.PlaceAmbientEffects, wasSound = EditorPrefs.PlaceAmbientSound;
        EditorPrefs.PlaceAmbientEffects = true;
        EditorPrefs.PlaceAmbientSound = true;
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
                    vm.SelectedPlace = vm.Places.First();
                    Settle(window);
                    body(new Scene
                    {
                        Window = window, Vm = vm, Preview = (PlacePreview)window.FindName("PlacePreviewMain"),
                        Effects = (CheckBox)window.FindName("PlaceAmbientEffects"), Sound = (CheckBox)window.FindName("PlaceAmbientSound"),
                    });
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
            EditorPrefs.PlaceAmbientEffects = wasEffects;
            EditorPrefs.PlaceAmbientSound = wasSound;
        }
    }

    /// <summary>How many birds the preview's layers drew the last time they were drawn (none when there is no layer).</summary>
    private static int Drawn(PlacePreview p)
    {
        WindowHarness.Pump();
        return p.AmbientLayers.Sum(l => l.DrawnCount);
    }

    // ── Who gets them ───────────────────────────────────────────────────

    [Theory, MemberData(nameof(Looks))]
    public void SeagullsFlyOnlyWithKeepSeagullsAndTheEffectsTick(string look)
    {
        WritePack(keepSeagulls: true);
        Run(look, s =>
        {
            Assert.True(s.Effects.IsChecked == true, "the Ambient effects tick is not ticked to begin with");
            var layer = Assert.Single(s.Preview.AmbientLayers);
            Assert.Equal("seagulls", layer.System.Id);
            Assert.True(WindowHarness.Until(() => layer.DrawnCount > 0, TimeSpan.FromSeconds(10)), "no seagull was drawn with Keep seagulls and Ambient effects on");
            _out.WriteLine($"{look}: {layer.DrawnCount} seagulls drawn at {layer.DrawnAt:F3} s, in {string.Join(" ", layer.DrawnBoxes.Select(b => $"({b.X:F0},{b.Y:F0} {b.Width:F0}x{b.Height:F0})"))}");

            // Keep seagulls off: the layer leaves the scene, and nothing draws a bird.
            s.Place.KeepSeagulls = false;
            WindowHarness.Pump();
            Assert.Equal(0, Drawn(s.Preview));
            Assert.Empty(s.Preview.AmbientLayers);
            Assert.Null(VisualTreeHelper.GetParent(layer));

            // On again: drawn again - so the tick below is held against birds that were there.
            s.Place.KeepSeagulls = true;
            Assert.True(WindowHarness.Until(() => Drawn(s.Preview) > 0, TimeSpan.FromSeconds(10)), "Keep seagulls ticked again, and no bird is drawn");

            // The Ambient effects tick off: none, though the place keeps them.
            Click(s.Effects);
            Settle(s.Window);
            Assert.False(s.Preview.AmbientEffects, "unticked, and the preview still shows the ambient effects");
            Assert.Equal(0, Drawn(s.Preview));
            Assert.Empty(s.Preview.AmbientLayers);
            Assert.True(s.Place.KeepSeagulls, "the tick changed the place");
        });
    }

    [Fact]
    public void AGameLevelYouExtendShowsNone()
    {
        WritePack(keepSeagulls: true, extendsTheBeach: true);
        Run("Light", s =>
        {
            // The control first: the pack place, built on the very same level, has them.
            Assert.Single(s.Preview.AmbientLayers);

            s.Vm.SelectedVanillaExtension = s.Vm.VanillaExtensions.Single();
            Settle(s.Window);
            var level = (PlacePreview)s.Window.FindName("ExtPreview");
            Assert.True(level.IsVisible, "the game level's preview is not on screen");
            Assert.True(WindowHarness.Until(() => level.LookPasses > 0, TimeSpan.FromSeconds(20)), "the game level's preview drew nothing");
            Assert.Empty(level.AmbientLayers);
        });
    }

#if DEBUG   // the export is compiled only in Debug (see PlaceExport)
    [Fact]
    public void ThePlacePicturesExportHasNone()
    {
        WritePack(keepSeagulls: true);
        Run("Light", s =>
        {
            // The control: the same place's preview on its page has them.
            Assert.Single(s.Preview.AmbientLayers);

            var place = new PlaceViewModel(PackRepository.Load(_dir).Places.Single());
            Assert.True(place.KeepSeagulls);
            var export = PlaceExport.PackPreview(place, _dir, null);
            PlaceExport.Still(export);
            Assert.True(export.AsTheGameShows, "the export's preview is not drawn as the game shows the place");
            Assert.Same(place, export.DataContext);
            Assert.Empty(export.AmbientLayers);
        });
    }
#endif

    // ── In the game's order, and in the look ────────────────────────────

    [Fact]
    public void TheyTakeTheirPlaceInTheSortingOrder()
    {
        Png(Path.Combine(_dir, "Art", "front.png"), 40, 40, 255, 0, 0);
        Png(Path.Combine(_dir, "Art", "behind.png"), 30, 30, 0, 0, 255);
        WritePack(keepSeagulls: true, extendsTheBeach: false,
                  new GameObjectDef { Name = "InFront", Sprite = "Art/front.png", SortingOrder = 5 },
                  new GameObjectDef { Name = "Behind", Sprite = "Art/behind.png", SortingOrder = -5 });
        Run("Light", s =>
        {
            Assert.Equal(0, Assert.Single(s.Preview.AmbientLayers).System.SortingOrder);
            var frame = s.Preview.DescribeNowForTests() ?? throw new Xunit.Sdk.XunitException("the scene could not be described");
            var items = frame.Items.Take(frame.Count).ToList();
            var birds = Enumerable.Range(0, items.Count).Where(i => items[i].Kind == PlaceItemKind.Particle && items[i].Blend == ParticleBlend.Multiply).ToList();
            int Of(int size) => Enumerable.Range(0, items.Count).Single(i => items[i].Bitmap is { } b && b.PixelWidth == size && b.PixelHeight == size);
            int front = Of(40), behind = Of(30);
            _out.WriteLine($"{items.Count} items: behind at {behind}, seagulls {string.Join(",", birds)}, in front at {front}");
            Assert.NotEmpty(birds);
            Assert.True(front > birds.Max(), $"the object at order 5 (item {front}) is not drawn after the seagulls (items {birds.Min()}-{birds.Max()})");
            Assert.True(behind < birds.Min(), $"the object at order -5 (item {behind}) is not drawn before the seagulls (items {birds.Min()}-{birds.Max()})");
        });
    }

    /// <summary>A new look, after <paramref name="change"/>: the bloom put off and on, each a new pass, so it is drawn
    /// anew whether the change alone made it so or not (<see cref="LookShots.After"/>).</summary>
    private static LookShots.Shot NewLook(Scene s, Action change, string what)
        => LookShots.After(s.Preview, () => { change(); Settle(s.Window); }, what, bloom => s.Preview.LookBloom = bloom, false, true);

    /// <summary>Until no look is being worked out and none has come in for a while (a still place, under tests).</summary>
    private static void Quiet(Scene s) => LookShots.Quiet(s.Preview);

    /// <summary>The mean and the largest difference of the green channel between two looks inside the birds' boxes
    /// (canvas units), and how many of the look's pixels that is.</summary>
    private static (double Mean, int Most, int Pixels) InBoxes(LookShots.Shot a, LookShots.Shot b, IEnumerable<Rect> boxes)
    {
        double sum = 0;
        int n = 0, most = 0;
        foreach (var box in boxes)
        {
            int x0 = (int)Math.Floor((box.Left - a.View.X) / a.View.Width * a.W), x1 = (int)Math.Ceiling((box.Right - a.View.X) / a.View.Width * a.W);
            int y0 = (int)Math.Floor((box.Top - a.View.Y) / a.View.Height * a.H), y1 = (int)Math.Ceiling((box.Bottom - a.View.Y) / a.View.Height * a.H);
            for (int y = Math.Max(0, y0); y < Math.Min(a.H, y1); y++)
                for (int x = Math.Max(0, x0); x < Math.Min(a.W, x1); x++)
                {
                    int i = (y * a.W + x) * 4 + 1;
                    sum += Math.Abs(a.Px[i] - b.Px[i]);
                    most = Math.Max(most, Math.Abs(a.Px[i] - b.Px[i]));
                    n++;
                }
        }
        return (n > 0 ? sum / n : 0, most, n);
    }

    [Theory, MemberData(nameof(Looks))]
    public void TheLookDescribesTheSeagulls(string look)
    {
        WritePack(keepSeagulls: true);
        Assert.True(GpuDevice.Shared != null, "no graphics card device: " + GpuDevice.SharedFailure);
        var wasQuality = PreviewQualityManager.Current;
        var wasRenderer = PreviewRendererManager.Current;
        try
        {
            Run(look, s =>
            {
                PreviewQualityManager.Apply(PreviewQualityManager.All.First(q => q.Name == "Ultra"));
                ((CheckBox)s.Window.FindName("PlaceShaders")).IsChecked = false;
                foreach (var renderer in new[] { "Card", "Processor" })
                {
                    PreviewRendererManager.Apply(PreviewRendererManager.All.First(r => r.Name == renderer));
                    bool card = renderer == "Card";
                    var with = NewLook(s, () => { }, renderer + ", with the seagulls");
                    if (card) Assert.True(WindowHarness.Until(() => s.Preview.CardDrawsScene, TimeSpan.FromSeconds(60)), "the card does not draw the place's scene (" + s.Preview.CardFailure + ")");
                    else Assert.False(s.Preview.CardDrawsScene, "on the processor the card still draws the scene");
                    Assert.True(s.Preview.LookDescribed, $"{renderer}: the look was worked out from captures alone - the scene with the seagulls could not be described");
                    int multiply = s.Preview.LookItemsOf(ParticleBlend.Multiply);
                    var boxes = s.Preview.AmbientLayers.Single().DrawnBoxes.ToList();
                    _out.WriteLine($"{look}, {renderer}: {multiply} multiplied items in the look's frame, {boxes.Count} birds drawn");
                    Assert.True(multiply > 0, $"{renderer}: the look's frame holds no multiplied item");

                    var without = NewLook(s, () => s.Place.KeepSeagulls = false, renderer + ", Keep seagulls off");
                    Assert.Equal(0, s.Preview.LookItemsOf(ParticleBlend.Multiply));
                    var (band, most, pixels) = InBoxes(with, without, boxes);
                    _out.WriteLine($"{look}, {renderer}: with against without, {band:F1} levels apart on average and {most} at most over {pixels} pixels of the birds' boxes");
                    Assert.True(pixels > 0, "no bird's box is in the look's picture");
                    // A bird covers little of its box: the mean is a level or two, its middle tens of levels.
                    Assert.True(band > 1 && most > 15, $"{renderer}: the look with the seagulls is the look without them in their band ({band:F2} levels apart on average, {most} at most)");

                    // The control: Keep seagulls on with the tick off is the look without them, to the byte.
                    var tickOff = NewLook(s, () => { s.Place.KeepSeagulls = true; Click(s.Effects); }, renderer + ", the tick off");
                    Assert.False(s.Preview.AmbientEffects);
                    Assert.Equal(0, s.Preview.LookItemsOf(ParticleBlend.Multiply));
                    int differing = Enumerable.Range(0, Math.Min(tickOff.Px.Length, without.Px.Length)).Count(i => tickOff.Px[i] != without.Px[i]);
                    Assert.True(tickOff.Px.Length == without.Px.Length && differing == 0,
                                $"{renderer}: with the tick off the look is not the look without seagulls ({differing} bytes differ)");
                    Click(s.Effects);
                    Settle(s.Window);
                    Assert.Single(s.Preview.AmbientLayers);
                }
            });
        }
        finally
        {
            PreviewQualityManager.Apply(wasQuality);
            PreviewRendererManager.Apply(wasRenderer);
        }
    }

    /// <summary>
    /// The card blends the game's particles in linear light, as the game's URP does: over a flat sRGB 128, a bird's pixel
    /// of alpha a comes out srgb(lin(128) x (1 - a)), within a level - in the picture the look gives (the scene drawn,
    /// lit, through the post with none of its parts). The bird is the seagulls' own item - their blend, the colour the
    /// player gives them - over a picture of alpha 1, so its a is the colour's alpha. Control: the same darkening as an
    /// item that is not a particle (a tint) is the scene's own blending in the screen's bytes, 128 x (1 - a), unchanged.
    /// </summary>
    [Fact]
    public void TheCardDarkensInLinearLight()
    {
        var scene = PreviewBackdropManager.All.First(d => !d.IsNone).SceneWaited() ?? throw new Xunit.Sdk.XunitException("the game's look did not load");
        Assert.True(GpuDevice.Shared != null, "no graphics card device: " + GpuDevice.SharedFailure);
        var seagulls = GameParticleSystem.Vanilla("seagulls");
        var birds = new List<GameParticle>();
        GameParticles.At(seagulls, PlacePreview.AmbientTestTime, 1u, birds);
        var bird = birds.OrderByDescending(b => b.A).First();
        double a = bird.A;
        Assert.True(a > 0.3 && bird.R == 0f && bird.G == 0f && bird.B == 0f, $"the seagulls' colour is not the black of alpha about 0.64 this test was written for: {bird}");

        var grey = new byte[16 * 16 * 4];
        for (int i = 0; i < grey.Length; i += 4) { grey[i] = grey[i + 1] = grey[i + 2] = 128; grey[i + 3] = 255; }
        var flat = BitmapSource.Create(16, 16, 96, 96, PixelFormats.Pbgra32, null, grey, 16 * 4);
        flat.Freeze();

        // The flat grey over the screen's top left, and over its middle the darkening drawn as a particle or as a tint.
        byte[] Drawn(bool particle)
        {
            using var card = GpuPlaceScene.TryCreate();
            using var post = GpuPost.TryCreate();
            Assert.True(card != null && post != null, "no graphics card device: " + GpuDevice.SharedFailure);
            var f = new PlaceFrame();
            {
                ref var item = ref f.Add();
                item.Bitmap = flat; item.Kind = PlaceItemKind.Picture; item.Sampling = PlaceSampling.Nearest; item.Lit = 1; item.Opacity = 1f;
                item.M11 = 400; item.M22 = 400; item.OffsetX = 0; item.OffsetY = 0;
            }
            {
                ref var item = ref f.Add();
                item.BuiltIn = PlaceBuiltIn.Solid; item.Sampling = PlaceSampling.Smooth; item.Opacity = 1f;
                item.R = bird.R; item.G = bird.G; item.B = bird.B; item.A = bird.A;
                if (particle) { item.Kind = PlaceItemKind.Particle; item.Blend = seagulls.Blend; item.Lit = 2; }
                else item.Kind = PlaceItemKind.Tint;
                item.M11 = 200; item.M22 = 200; item.OffsetX = 100; item.OffsetY = 100;
            }
            f.ViewX = 0; f.ViewY = 0; f.ViewW = 480; f.ViewH = 270; f.Vw = 480; f.Vh = 270;
            f.CanvasW = 1920; f.CanvasH = 1080;
            f.Parts = new BackdropRender.PostParts(false, false, false);
            f.Scene = scene;
            var output = new byte[f.Vw * f.Vh * 4];
            card!.Draw(f, post!, output);
            return output;
        }

        static int Green(byte[] px, int x, int y) => px[(y * 480 + x) * 4 + 1];
        double Srgb(double l) => 255 * (l <= 0.0031308 ? 12.92 * l : 1.055 * Math.Pow(l, 1 / 2.4) - 0.055);
        double Lin(double bytes)
        {
            double c = bytes / 255;
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        var asParticle = Drawn(particle: true);
        var asTint = Drawn(particle: false);
        int grounds = Green(asParticle, 50, 50), groundControl = Green(asTint, 50, 50);
        int linear = Green(asParticle, 200, 200), plain = Green(asTint, 200, 200);
        double wantLinear = Srgb(Lin(128) * (1 - a)), wantPlain = 128 * (1 - a);
        _out.WriteLine($"a {a:F4}: the grey drawn {grounds} (control {groundControl}); as a particle {linear}, srgb(lin(128) x (1 - a)) = {wantLinear:F2}; "
                       + $"as a tint {plain}, 128 x (1 - a) = {wantPlain:F2}");
        Assert.True(Math.Abs(grounds - 128) <= 1 && Math.Abs(groundControl - 128) <= 1, $"the flat grey comes out {grounds} / {groundControl}, not 128");
        Assert.True(Math.Abs(linear - wantLinear) <= 1, $"the bird's pixel is {linear}, the game's linear blend gives {wantLinear:F2}");
        Assert.True(Math.Abs(plain - wantPlain) <= 1, $"control: the same darkening as a tint is {plain}, the scene's own blending gives {wantPlain:F2}");
        Assert.True(linear - plain > 10, $"the particle's darkening ({linear}) is not lighter than the screen-bytes one ({plain}): the two blends are not told apart");
    }

    [Theory, MemberData(nameof(Looks))]
    public void TheWpfSeagullsDarkenAsTheCardsDo(string look)
    {
        WritePack(keepSeagulls: true);
        Assert.True(GpuDevice.Shared != null, "no graphics card device: " + GpuDevice.SharedFailure);
        Run(look, s =>
        {
            // One moment for both ways.
            s.Preview.AmbientClockForTests = () => 4.0;
            var layer = Assert.Single(s.Preview.AmbientLayers);
            layer.InvalidateVisual();
            Assert.True(WindowHarness.Until(() => layer.DrawnAt == s.Preview.AmbientStep, TimeSpan.FromSeconds(10)), "the layer was not drawn at the moment set");
            var boxes = layer.DrawnBoxes.Where(b => b.IntersectsWith(new Rect(0, 0, 1920, 1080))).ToList();
            Assert.NotEmpty(boxes);
            // The birds drawn about as wide as high: the game turns each into a card in 3D (S28), and a narrow one is read from
            // the picture's smaller copies by the card as by the game's own sampling, which WPF does not do - its darkest pixel
            // is a matter of sampling, not of the blend this holds (the game's own darkness is S31's).
            var square = new HashSet<Rect>(layer.DrawnBoxes.Zip(layer.DrawnQuads, (b, q) => (b, q))
                .Where(x =>
                {
                    double rw = Math.Sqrt(x.q.M.M11 * x.q.M.M11 + x.q.M.M12 * x.q.M.M12), uh = Math.Sqrt(x.q.M.M21 * x.q.M.M21 + x.q.M.M22 * x.q.M.M22);
                    return Math.Min(rw, uh) >= 0.75 * Math.Max(rw, uh);
                })
                .Select(x => x.b));
            // The scene as WPF draws it (the look off), and as the card draws it, without the look, lights or post.
            var wpfWith = s.Preview.RenderStill(look: false, lights: false) ?? throw new Xunit.Sdk.XunitException("WPF drew nothing");
            var cardWith = s.Preview.RenderStillOnCard(look: false, lights: false) ?? throw new Xunit.Sdk.XunitException("the card drew nothing (" + s.Preview.CardFailure + ")");
            Click(s.Effects);
            Settle(s.Window);
            Assert.Empty(s.Preview.AmbientLayers);
            var wpfWithout = s.Preview.RenderStill(look: false, lights: false)!;
            var cardWithout = s.Preview.RenderStillOnCard(look: false, lights: false)!;
            Click(s.Effects);
            Settle(s.Window);

            // The darkening in each bird's box, each way: the mean of (without - with), green, over its pixels.
            double wpfSum = 0, cardSum = 0;
            int n = 0, worstDarkest = 0, squares = 0;
            foreach (var box in boxes)
            {
                double w = 0, c = 0;
                int k = 0, wMax = 0, cMax = 0;
                for (int y = Math.Max(0, (int)Math.Floor(box.Top)); y < Math.Min(1080, (int)Math.Ceiling(box.Bottom)); y++)
                    for (int x = Math.Max(0, (int)Math.Floor(box.Left)); x < Math.Min(1920, (int)Math.Ceiling(box.Right)); x++)
                    {
                        int i = (y * 1920 + x) * 4 + 1;
                        w += wpfWithout[i] - wpfWith[i];
                        c += cardWithout[i] - cardWith[i];
                        wMax = Math.Max(wMax, wpfWithout[i] - wpfWith[i]);
                        cMax = Math.Max(cMax, cardWithout[i] - cardWith[i]);
                        k++;
                    }
                if (k == 0) continue;
                bool squareOne = square.Contains(box);
                _out.WriteLine($"{look}: box ({box.X:F0},{box.Y:F0} {box.Width:F0}x{box.Height:F0}){(squareOne ? "" : " narrow")}: mean WPF {w / k:F2}, card {c / k:F2}; darkest WPF {wMax}, card {cMax}");
                wpfSum += w; cardSum += c; n += k;
                if (squareOne) { worstDarkest = Math.Max(worstDarkest, Math.Abs(wMax - cMax)); squares++; }
            }
            double wpf = wpfSum / n, onCard = cardSum / n;
            _out.WriteLine($"{look}: the mean darkening over {n} pixels - WPF {wpf:F2} levels, the card {onCard:F2}");
            // (A bird covers little of its box: in linear light its mean darkening there is a few levels, its middle about 57.)
            Assert.True(wpf > 1 && onCard > 1, $"the seagulls darken nothing (WPF {wpf:F2}, the card {onCard:F2}): the comparison would prove nothing");
            Assert.True(Math.Abs(wpf - onCard) <= 2, $"WPF darkens the seagulls' boxes by {wpf:F2} levels, the card by {onCard:F2}");
            // And each bird's darkest pixel, where the two forms differ most: WPF's 2.2 power against the card's exact sRGB
            // curve is a level or two lighter there over this grey (56 against 58 measured), never more than 3.
            Assert.True(squares > 0, "no bird drawn about as wide as high at this moment: the darkest pixels were not compared");
            Assert.True(worstDarkest <= 3, $"a bird's darkest pixel is {worstDarkest} levels apart between WPF and the card");
        });
    }

    // ── Flying, frame by frame ──────────────────────────────────────────

    /// <summary>The middle of what the layer drew last, on the canvas.</summary>
    private static Point Centroid(IReadOnlyList<Rect> boxes)
        => boxes.Count == 0 ? new Point(double.NaN, double.NaN)
                            : new Point(boxes.Average(b => b.X + b.Width / 2), boxes.Average(b => b.Y + b.Height / 2));

    /// <summary>The look's picture in the rows of the canvas from <paramref name="top"/> to <paramref name="bottom"/>, as
    /// a hash - or null when no look is on screen.</summary>
    private static ulong? BandOfLook(PlacePreview p, double top, double bottom)
    {
        var bmp = p.LookPicture();
        if (bmp == null) return null;
        var view = p.LookViewRect;
        int y0 = Math.Clamp((int)Math.Floor((top - view.Y) / view.Height * bmp.PixelHeight), 0, bmp.PixelHeight - 1);
        int y1 = Math.Clamp((int)Math.Ceiling((bottom - view.Y) / view.Height * bmp.PixelHeight), y0 + 1, bmp.PixelHeight);
        var px = new byte[bmp.PixelWidth * (y1 - y0) * 4];
        new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(0, y0, bmp.PixelWidth, y1 - y0), px, bmp.PixelWidth * 4, 0);
        ulong h = 14695981039346656037UL;
        foreach (byte b in px) h = (h ^ b) * 1099511628211UL;
        return h;
    }

    /// <summary>The different looks of the band that came in while real frames ran for <paramref name="seconds"/> of
    /// ambient time (and at least as long on the wall clock), going on up to ten seconds until <paramref name="want"/> have
    /// come: how many, over how many passes.</summary>
    private static (int Distinct, int Passes) LooksWhileFlying(PlacePreview p, double top, double bottom, double seconds, int want)
    {
        var seen = new HashSet<ulong>();
        int passes = p.LookPasses, first = passes;
        if (BandOfLook(p, top, bottom) is { } now) seen.Add(now);
        double from = p.AmbientTime;
        var wall = System.Diagnostics.Stopwatch.StartNew();
        while (p.AmbientTime - from < seconds || wall.Elapsed.TotalSeconds < seconds || (seen.Count < want && wall.Elapsed < TimeSpan.FromSeconds(10)))
        {
            WindowHarness.Wait(TimeSpan.FromMilliseconds(20));
            if (p.LookPasses == passes) continue;
            passes = p.LookPasses;
            if (BandOfLook(p, top, bottom) is { } band) seen.Add(band);
        }
        return (seen.Count, passes - first);
    }

    /// <summary>
    /// The birds fly in the editor as it runs (the review of Task 3: every other test set a moment and drew it by hand):
    /// the ambience's own clock ticks under the test (<see cref="PlacePreview.AmbientTicksUnderTestsForTests"/> - the
    /// editor's very Rendering handler, which tests otherwise keep still), the moment following the wall clock, real
    /// frames pumped. (a) The look off: the layer moves by itself. (b) The look on the card: its pictures of the birds'
    /// band change, and the layer under it is not drawn again for nobody. (c) The look on the processor: its pictures
    /// change; and with the clock's handler off and a moment set, the look's own tick draws the layer at that moment
    /// before it takes it. (d) The control: Ambient effects off, the handler is not running and nothing changes.
    /// </summary>
    [Theory, MemberData(nameof(Looks))]
    public void TheSeagullsFlyFrameByFrame(string look)
    {
        WritePack(keepSeagulls: true);
        Assert.True(GpuDevice.Shared != null, "no graphics card device: " + GpuDevice.SharedFailure);
        var wasQuality = PreviewQualityManager.Current;
        var wasRenderer = PreviewRendererManager.Current;
        try
        {
            Run(look, s =>
            {
                var p = s.Preview;
                var lookTicks = new[] { "PlaceLookLights", "PlaceLookBloom", "PlaceLookFlares", "PlaceLookColour" }.Select(n => (CheckBox)s.Window.FindName(n)).ToList();
                PreviewQualityManager.Apply(PreviewQualityManager.All.First(q => q.Name == "Ultra"));
                ((CheckBox)s.Window.FindName("PlaceShaders")).IsChecked = false;
                var layer = Assert.Single(p.AmbientLayers);
                Assert.False(p.AmbientTicking, "the ambience's clock ticks under tests without being asked to");
                var wall = System.Diagnostics.Stopwatch.StartNew();
                p.AmbientClockForTests = () => PlacePreview.AmbientTestTime + wall.Elapsed.TotalSeconds;
                p.AmbientTicksUnderTestsForTests = true;
                Assert.True(p.AmbientTicking, "asked to, the ambience's clock does not tick");

                // (a) The look off: nothing but the clock's own handler draws the layer again.
                foreach (var tick in lookTicks) tick.IsChecked = false;
                Settle(s.Window);
                Assert.False(p.LookShown, "the look is still drawn over the place");
                var start = Centroid(layer.DrawnBoxes);
                double startAt = layer.DrawnAt;
                Assert.True(WindowHarness.Until(() => layer.DrawnAt - startAt >= 1.0, TimeSpan.FromSeconds(20)),
                            $"the layer was not drawn again a second later by itself (drawn at {startAt:F3}, now {layer.DrawnAt:F3}, the clock at {p.AmbientTime:F3})");
                var end = Centroid(layer.DrawnBoxes);
                double moved = (end - start).Length;
                _out.WriteLine($"{look}: (a) the look off, the birds' middle from ({start.X:F1},{start.Y:F1}) at {startAt:F2} s to ({end.X:F1},{end.Y:F1}) at {layer.DrawnAt:F2} s: {moved:F1} px");
                Assert.True(moved > 5, $"the birds did not move by themselves ({moved:F1} px in {layer.DrawnAt - startAt:F2} s)");
                Assert.True(layer.DrawnCount > 0, "the layer flies no bird");

                // The band the birds fly in, with room for where they fly next.
                var boxes = layer.DrawnBoxes.ToList();
                double top = boxes.Min(b => b.Top) - 120, bottom = boxes.Max(b => b.Bottom) + 120;

                // (b) The look on the card: its picture of the band changes as they fly; the layer under it is left.
                foreach (var tick in lookTicks) tick.IsChecked = true;
                PreviewRendererManager.Apply(PreviewRendererManager.All.First(r => r.Name == "Card"));
                Settle(s.Window);
                Assert.True(WindowHarness.Until(() => p.CardDrawsScene && p.LookShown, TimeSpan.FromSeconds(60)), "the card does not draw the place's scene (" + p.CardFailure + ")");
                int coveredFrom = p.LookPasses;
                Assert.True(WindowHarness.Until(() => p.LookPasses > coveredFrom + 1, TimeSpan.FromSeconds(30)), "no look came in on the card");
                double underCard = layer.DrawnAt;
                var (onCard, cardPasses) = LooksWhileFlying(p, top, bottom, 1.0, want: 3);
                _out.WriteLine($"{look}: (b) on the card, {onCard} different looks of the band in {cardPasses} passes; the layer under it drawn at {underCard:F3} then, {layer.DrawnAt:F3} after");
                Assert.True(onCard >= 2, $"on the card the look of the birds' band did not change as they flew ({onCard} looks in {cardPasses} passes)");
                Assert.True(p.CardDrawsScene, "the card stopped drawing the scene");
                Assert.Equal(underCard, layer.DrawnAt);   // the card's picture has them: the layer under it is not drawn again

                // (c) The look on the processor: its pictures change as they fly (it takes the layer, drawn again).
                PreviewRendererManager.Apply(PreviewRendererManager.All.First(r => r.Name == "Processor"));
                int toProcessor = p.LookPasses;
                Assert.True(WindowHarness.Until(() => p.LookPasses > toProcessor && !p.CardDrawsScene, TimeSpan.FromSeconds(30)), "no look came in on the processor");
                double processorFrom = layer.DrawnAt;
                var (onProcessor, processorPasses) = LooksWhileFlying(p, top, bottom, 1.0, want: 3);
                _out.WriteLine($"{look}: (c) on the processor, {onProcessor} different looks of the band in {processorPasses} passes; the layer drawn from {processorFrom:F3} to {layer.DrawnAt:F3}");
                Assert.True(onProcessor >= 2, $"on the processor the look of the birds' band did not change as they flew ({onProcessor} looks in {processorPasses} passes)");
                Assert.True(layer.DrawnAt - processorFrom >= 0.5, "on the processor the layer the look takes was not drawn again as they flew");

                // ... and with the clock's handler off and a moment set, the look's tick draws the layer at that moment
                // itself, before it takes it (else it would take the birds where they were).
                p.AmbientTicksUnderTestsForTests = false;
                Assert.False(p.AmbientTicking);
                p.AmbientClockForTests = () => 8.0;   // still, so the look comes to rest
                Quiet(s);
                int setFrom = p.LookPasses;
                p.AmbientClockForTests = () => 9.0;
                Assert.True(WindowHarness.Until(() => p.LookPasses > setFrom, TimeSpan.FromSeconds(30)), "no look came in for the moment set");
                Quiet(s);
                _out.WriteLine($"{look}: (c) the moment set to {p.AmbientStep:F3}: the layer drawn at {layer.DrawnAt:F3}");
                Assert.Equal(p.AmbientStep, layer.DrawnAt);

                // (d) The control: Ambient effects off - the clock's handler is not running, and over the same frames the
                // look of the band stays as it is.
                p.AmbientClockForTests = () => PlacePreview.AmbientTestTime + wall.Elapsed.TotalSeconds;
                p.AmbientTicksUnderTestsForTests = true;
                Click(s.Effects);
                Settle(s.Window);
                Assert.Empty(p.AmbientLayers);
                Assert.False(p.AmbientTicking, "with Ambient effects off the ambience's clock still ticks");
                Quiet(s);
                var (still, stillPasses) = LooksWhileFlying(p, top, bottom, 1.0, want: 1);
                _out.WriteLine($"{look}: (d) Ambient effects off, {still} look of the band in {stillPasses} passes");
                Assert.True(still == 1 && stillPasses == 0, $"with Ambient effects off the look still changed ({still} looks in {stillPasses} passes)");
                Click(s.Effects);
                p.AmbientTicksUnderTestsForTests = false;
            });
        }
        finally
        {
            PreviewQualityManager.Apply(wasQuality);
            PreviewRendererManager.Apply(wasRenderer);
        }
    }

    // ── The ticks ───────────────────────────────────────────────────────

    /// <summary>The two ticks as a new session has them: never set.</summary>
    private static void ForgetTheTicks()
    {
        var cache = (Dictionary<string, object>?)typeof(EditorPrefs).GetField("_cache", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null);
        if (cache == null) return;
        foreach (var name in new[] { "KeyPlaceAmbientEffects", "KeyPlaceAmbientSound" })
            cache.Remove((string)typeof(EditorPrefs).GetField(name, BindingFlags.Static | BindingFlags.NonPublic)!.GetRawConstantValue()!);
    }

    [Fact]
    public void TheTicksStartTickedAndAreRemembered()
    {
        WritePack(keepSeagulls: true);
        Assert.NotNull(PreviewBackdropManager.All.First(d => !d.IsNone).SceneWaited());
        ForgetTheTicks();
        try
        {
            (PlacePreview Preview, CheckBox Effects, CheckBox Sound, MainViewModel Vm) Open(MainWindow window)
            {
                var vm = (MainViewModel)window.DataContext;
                vm.OpenPackFromPath(_dir);
                ((TabControl)window.FindName("MainTabs")).SelectedIndex = MainTab.Places;
                WindowHarness.Pump();
                vm.SelectedPlace = vm.Places.First();
                Settle(window);
                MarkSaved(vm);   // whatever opening the pack filled in is behind it: only the ticks are held to the pack
                return ((PlacePreview)window.FindName("PlacePreviewMain"), (CheckBox)window.FindName("PlaceAmbientEffects"),
                        (CheckBox)window.FindName("PlaceAmbientSound"), vm);
            }

            WindowHarness.Run(window =>
            {
                var (preview, effects, sound, vm) = Open(window);
                try
                {
                    Assert.True(effects.IsChecked == true && sound.IsChecked == true, $"fresh, the ticks are effects {effects.IsChecked}, sound {sound.IsChecked}");
                    Assert.True(preview.AmbientEffects);
                    Assert.Single(preview.AmbientLayers);
                    Click(effects);
                    Click(sound);
                    Settle(window);
                    Assert.False(EditorPrefs.PlaceAmbientEffects || EditorPrefs.PlaceAmbientSound, "unticked, and not remembered so");
                    Assert.False(preview.AmbientEffects);
                    Assert.Empty(preview.AmbientLayers);
                    Assert.False(vm.HasUnsavedChanges, "unticking them changed the pack");
                }
                finally { MarkSaved(vm); }
            });

            // A new window, as the next session: unticked, and the pack still unchanged.
            WindowHarness.Run(window =>
            {
                var (preview, effects, sound, vm) = Open(window);
                try
                {
                    Assert.True(effects.IsChecked == false && sound.IsChecked == false, $"the next window has effects {effects.IsChecked}, sound {sound.IsChecked}");
                    Assert.False(preview.AmbientEffects);
                    Assert.Empty(preview.AmbientLayers);
                    // Ticked here: shown again (the control - the box drives it either way), and the pack unchanged.
                    Click(effects);
                    Settle(window);
                    Assert.True(preview.AmbientEffects);
                    Assert.Single(preview.AmbientLayers);
                    Assert.True(EditorPrefs.PlaceAmbientEffects);
                    Assert.False(vm.HasUnsavedChanges, "ticking it changed the pack");
                }
                finally { MarkSaved(vm); }
            });
        }
        finally
        {
            EditorPrefs.PlaceAmbientEffects = true;
            EditorPrefs.PlaceAmbientSound = true;
        }
    }

    /// <summary>The place editor's Keep seagulls box.</summary>
    private static CheckBox KeepSeagullsBox(DependencyObject root)
    {
        IEnumerable<DependencyObject> All(DependencyObject d)
        {
            int n = VisualTreeHelper.GetChildrenCount(d);
            for (int i = 0; i < n; i++)
            {
                var c = VisualTreeHelper.GetChild(d, i);
                yield return c;
                foreach (var below in All(c)) yield return below;
            }
        }
        return All(root).OfType<CheckBox>().Single(c => BindingOperations.GetBinding(c, ToggleButton.IsCheckedProperty)?.Path?.Path == nameof(PlaceViewModel.KeepSeagulls));
    }

    [Theory, MemberData(nameof(Looks))]
    public void TickingKeepSeagullsShowsThemAtOnceAndUndoTakesThemAway(string look)
    {
        WritePack(keepSeagulls: false);
        Run(look, s =>
        {
            RealKeys.Watch(s.Window);   // so a press says whether the key itself was taken
            Assert.Empty(s.Preview.AmbientLayers);
            var keep = KeepSeagullsBox(s.Window);
            Assert.False(keep.IsChecked == true);

            s.Vm.Undo.Checkpoint();
            Click(keep);
            WindowHarness.Pump();
            Assert.True(s.Place.KeepSeagulls, "the box did not tick Keep seagulls");
            var layer = Assert.Single(s.Preview.AmbientLayers);
            Assert.True(WindowHarness.Until(() => layer.DrawnCount > 0, TimeSpan.FromSeconds(10)), "Keep seagulls ticked, and no bird is drawn");

            s.Vm.Undo.Checkpoint();
            RealKeys.Elsewhere(s.Window);
            Assert.True(RealKeys.Press(s.Window, Key.Z, ModifierKeys.Control), "nothing took Ctrl+Z");
            WindowHarness.Pump();
            Assert.False(s.Vm.Pack.Places.Single().KeepSeagulls, "Ctrl+Z did not untick Keep seagulls");
            Assert.Equal(0, Drawn(s.Preview));
            Assert.Empty(s.Preview.AmbientLayers);

            // And Ctrl+Y brings them back: the preview follows the step both ways.
            Assert.True(RealKeys.Press(s.Window, Key.Y, ModifierKeys.Control), "nothing took Ctrl+Y");
            WindowHarness.Pump();
            Assert.True(s.Vm.Pack.Places.Single().KeepSeagulls);
            Assert.True(WindowHarness.Until(() => Drawn(s.Preview) > 0, TimeSpan.FromSeconds(10)), "Ctrl+Y ticked Keep seagulls again, and no bird is drawn");
        });
    }

    [Theory, MemberData(nameof(Looks))]
    public void AtFullScreenToo(string look)
    {
        WritePack(keepSeagulls: true);
        Run(look, s =>
        {
            // On the page the ticks are under the preview, not in it (the control of the moved row below).
            Assert.False(s.Effects.IsDescendantOf(s.Preview) || s.Sound.IsDescendantOf(s.Preview), "on the page the ticks are inside the preview");
            s.Window.EnterFullScreen(s.Preview);
            Settle(s.Window);
            Assert.Same(s.Preview, s.Window.FullScreenPreview);
            Assert.True(s.Effects.IsDescendantOf(s.Preview) && s.Sound.IsDescendantOf(s.Preview), "over the whole screen the ticks are not in the row moved there");
            Assert.True(s.Effects.IsVisible && s.Sound.IsVisible, "over the whole screen the ticks are not shown");

            // Another moment over the whole screen: the layer draws it, and the look's frame has the birds.
            var layer = Assert.Single(s.Preview.AmbientLayers);
            int passes = s.Preview.LookPasses;
            s.Preview.AmbientClockForTests = () => 5.0;
            layer.InvalidateVisual();
            Assert.True(WindowHarness.Until(() => layer.DrawnAt == s.Preview.AmbientStep, TimeSpan.FromSeconds(10)), "over the whole screen the layer was not drawn again");
            Assert.True(layer.DrawnCount > 0, "over the whole screen the layer draws no bird");
            Assert.True(WindowHarness.Until(() => s.Preview.LookPasses > passes, TimeSpan.FromSeconds(30)), "over the whole screen no new look came in");
            Assert.True(s.Preview.LookItemsOf(ParticleBlend.Multiply) > 0, "over the whole screen the look's frame has no seagull");

            // The tick there works: off, none; on, back.
            Click(s.Effects);
            Settle(s.Window);
            Assert.Empty(s.Preview.AmbientLayers);
            Click(s.Effects);
            Settle(s.Window);
            Assert.Single(s.Preview.AmbientLayers);
            s.Window.LeaveFullScreen();
            Settle(s.Window);
            Assert.False(s.Effects.IsDescendantOf(s.Preview), "back on the page the tick stayed in the preview");
        });
    }
}
