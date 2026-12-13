using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SMSModForge.Model;
using SMSModForge.Rendering;
using SMSModForge.Services;
using SMSModForge.View.Controls;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// The Map tab's picture of the World Map (2.0.0, Arco's visual round, M2: "the full map sprite with its animation,
/// every map button; clicking a button opens its sub-items with the game's little animation"). Measured in the drawn
/// window: the colours the picture is drawn in, where the rings' buttons are, what the card says. Its clock is the
/// test's (<see cref="WorldMapPreview.Advance"/>): under the tests it stands still until moved.
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class WorldMapPreviewTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-mappreview-" + Guid.NewGuid().ToString("N"));

    public WorldMapPreviewTests(ITestOutputHelper o)
    {
        _out = o;
        Directory.CreateDirectory(_dir);
        var pack = PackRepository.CreateEmpty("mappreview.pack");
        pack.Places.Add(new PlaceDef { Key = "cave", DisplayName = "Cave" });
        pack.MapButtons.Add(new MapButtonDef { Label = "To the cave", Target = "self:cave", District = "Seaside" });
        pack.MapButtons.Add(new MapButtonDef { Label = "Pier at night", Target = "vanilla:14_Beach", District = "Foundry" });
        PackRepository.Save(pack, _dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    private static void Settle(Window window)
    {
        for (int i = 0; i < 3; i++) { WindowHarness.Pump(); window.UpdateLayout(); }
        WindowHarness.Idle();
        window.UpdateLayout();
    }

    private static void Themed(string theme, Action body)
    {
        var was = ThemeManager.Current;
        try
        {
            ThemeManager.Apply(ThemeManager.All.First(t => t.Name == theme));
            body();
        }
        finally { ThemeManager.Apply(was); }
    }

    private static (MainViewModel Vm, WorldMapPreview Map) Open(Window window, string dir)
    {
        var vm = (MainViewModel)window.DataContext;
        window.Width = 1600; window.Height = 1000;
        vm.OpenPackFromPath(dir);
        vm.SelectedTabIndex = MainTab.MapButtons;
        Settle(window);
        var map = (WorldMapPreview)window.FindName("MapPreview");
        Assert.True(map.IsVisible, "the map's picture is not on the Map tab");
        return (vm, map);
    }

    /// <summary>The control as the window draws it, its own top left at the picture's. Rendered on its own, a
    /// control is drawn where it stands in its parent (its margin and the heading above it): every point measured
    /// was off by that, so the window is drawn and the control's part of it cut out.</summary>
    private static BitmapSource Shot(FrameworkElement e)
    {
        var window = Window.GetWindow(e)!;
        window.UpdateLayout();
        var rtb = new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth), (int)Math.Ceiling(window.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        rtb.Render(window);
        var at = e.TransformToAncestor(window).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));
        int x = (int)Math.Round(at.X), y = (int)Math.Round(at.Y);
        return new CroppedBitmap(rtb, new Int32Rect(x, y, Math.Min((int)Math.Round(at.Width), rtb.PixelWidth - x),
                                                          Math.Min((int)Math.Round(at.Height), rtb.PixelHeight - y)));
    }

    /// <summary>The average colour drawn in a small square round a point.</summary>
    private static (double R, double G, double B) At(BitmapSource shot, Point p, int half = 2)
    {
        int x0 = Math.Clamp((int)p.X - half, 0, shot.PixelWidth - 1), y0 = Math.Clamp((int)p.Y - half, 0, shot.PixelHeight - 1);
        int w = Math.Min(half * 2 + 1, shot.PixelWidth - x0), h = Math.Min(half * 2 + 1, shot.PixelHeight - y0);
        var px = new byte[w * h * 4];
        shot.CopyPixels(new Int32Rect(x0, y0, w, h), px, w * 4, 0);
        double r = 0, g = 0, b = 0;
        for (int i = 0; i < w * h; i++) { b += px[i * 4]; g += px[i * 4 + 1]; r += px[i * 4 + 2]; }
        int n = w * h;
        return (r / n, g / n, b / n);
    }

    private static double Distance((double R, double G, double B) a, (double R, double G, double B) b)
        => Math.Sqrt((a.R - b.R) * (a.R - b.R) + (a.G - b.G) * (a.G - b.G) + (a.B - b.B) * (a.B - b.B));

    private static double Bright((double R, double G, double B) c) => (c.R + c.G + c.B) / 3;

    [Theory]
    [InlineData("Light")]
    [InlineData("Neon")]
    public void TheMapIsDrawnInTheGamesTint_AndOpensFromNothingWithAPaleGlow(string theme)
    {
        WindowHarness.Run(window => Themed(theme, () =>
        {
            var (vm, map) = Open(window, _dir);
            // Over black, as the game's screen is: the preview has nothing behind the map (round 2), so the page would
            // show through the fade and be measured instead of the map's own glow.
            map.Background = Brushes.Black;
            // A new fade length plays the fade again (so the author sees it): past it, the map as it rests.
            vm.MapLook.FadeSeconds = 2;
            Settle(window);
            map.Advance(3);
            Settle(window);

            // A point of the map's south-west, clear of every district's button (the buttons are not the picture,
            // and do not fade with it).
            var inside = map.OnScreen(566, 770);
            var rest = At(Shot(map), inside);
            _out.WriteLine($"inside {rest}");
            Assert.True(Bright(rest) > 15, "no map is drawn where the game's map is");
            // The game's tint: its two dark colours, the art a trace in them.
            Assert.True(Bright(rest) < 120, $"the map is not drawn in the game's dark tint: {rest}");

            // Opened again: from nothing, through the pale glow, to where it rests.
            map.Reopen();
            Settle(window);
            var start = At(Shot(map), inside);
            map.Advance(1.0);
            Settle(window);
            var half = At(Shot(map), inside);
            map.Advance(1.5);
            Settle(window);
            var end = At(Shot(map), inside);
            _out.WriteLine($"opening: {start} -> {half} -> {end}");
            Assert.True(Bright(start) < 1, "the map is drawn before its fade begins");
            Assert.True(Bright(half) > Bright(rest) + 20, "half way in, the map does not glow pale as the game's material does");
            Assert.True(Distance(end, rest) < 3, "once faded in, the map is not as it rests");

            // No fade: there at once.
            vm.MapLook.FadeSeconds = 0;
            Settle(window);
            map.Reopen();
            Settle(window);
            Assert.True(Distance(At(Shot(map), inside), rest) < 3, "with no fade the map is not there at once");
        }));
    }

    [Fact]
    public void ADistrictClickedOpensItsRingAsTheGameDoes_AndReturnGoesBack()
    {
        WindowHarness.Run(window =>
        {
            var (vm, map) = Open(window, _dir);
            Assert.Null(map.RingShown);
            Assert.Equal(1, map.CoreScale);

            // Seaside's part at rest: the game's dark tint over it.
            var restColour = At(Shot(map), map.OnScreen(map.PartCentre("Part1 (2)").X, map.PartCentre("Part1 (2)").Y), 3);
            Assert.Equal(0.96f, map.BlendOfPart("Part1 (2)"), 3);

            map.Click(map.DistrictHit("Seaside")!);
            map.Advance(0.5);
            // The zoom and the ring start with the click, and half a second in the zoom is half done (the game's
            // screen at 0.5 s, 2026-12-10; its list in the order it runs).
            Assert.Equal("Seaside", map.RingShown);
            Assert.InRange(map.CoreScale, 1.3, 1.7);
            map.Advance(3);
            Settle(window);
            Assert.Equal("Seaside", map.RingShown);
            Assert.Equal(2, map.CoreScale, 3);
            // The game's buttons in their order, then the pack's, every one round the ring.
            Assert.Equal(new[] { "Beach", "Sofia", "Return", "cave" }, map.RingButtonNames("Seaside"));

            // The district's part is lit from the first click: it remembers which district it is, then lights it
            // (the game lights Seaside on the first click, its screen at 0.5 s). Return puts its tint back.
            Assert.Equal(0f, map.BlendOfPart("Part1 (2)"), 3);
            var lit = At(Shot(map), map.RingCentre("Seaside")!.Value, 3);
            _out.WriteLine($"Seaside's middle: at rest {restColour}, opened {lit}");
            Assert.True(Distance(lit, restColour) > 40, "the district's part is drawn the same lit and at rest");
            Assert.True(Bright(lit) > Bright(restColour), "the district's part is not brighter lit");
            map.Click(map.RingButtonHit("Seaside", "Return")!);
            map.Advance(5);
            Settle(window);
            Assert.Null(map.RingShown);
            Assert.Equal(1, map.CoreScale, 3);
            Assert.Equal(0.96f, map.BlendOfPart("Part1 (2)"), 3);
        });
    }

    /// <summary>
    /// The map goes through the game's post-processing, as the game's does: it is drawn by the game's camera like any
    /// place, under Beautify's look in the player's room. Measured in the test copy (2026-12-10, 1.8E): the map at
    /// rest over nothing (the room switched off, as the preview draws it), the game's screen (960 x 540) averaged over
    /// 12 x 12 pixels at three points inside parts nothing shows through - and the same points with the game's volume
    /// switched off (<c>Core_Volume</c>), which is what the preview drew before it had the look: the control (it drew
    /// Badlands (81, 64, 77)). With the room shown its sunset window's bloom adds red near it (Foundry's red 56, not
    /// 42; Evergreen's, far from it, 28): the room is not in this picture.
    /// </summary>
    [Fact]
    public void TheMapIsDrawnThroughTheGamesLook_AsTheGameShowsIt()
    {
        var was = PreviewQualityManager.Current;
        try
        {
            PreviewQualityManager.Apply(PreviewQualityManager.All.First(q => q.Name == "Ultra"));
            WindowHarness.Run(window =>
            {
                var (vm, map) = Open(window, _dir);
                map.Advance(3);
                Settle(window);
                var shot = Shot(map);
                int half = (int)Math.Round(6 * 2 * map.Scale);
                foreach (var (name, x, y, game, noLook) in new[]
                         {
                             ("Badlands", 760, 300, (53.0, 37.0, 50.0), (81.0, 62.0, 76.0)),
                             ("Evergreen", 520, 500, (27.0, 16.0, 30.0), (55.0, 40.0, 57.0)),
                             ("Foundry", 560, 50, (42.0, 18.0, 34.0), (70.0, 42.0, 61.0)),
                             ("the middle", 480, 270, (31.0, 14.0, 32.0), (59.0, 37.0, 59.0)),
                         })
                {
                    var drawn = At(shot, map.OnScreen(x * 2, y * 2), half);
                    _out.WriteLine($"{name}: drawn {drawn}, the game's screen {game}, without its look {noLook}");
                    Assert.True(Distance(drawn, game) < 5, $"{name} is drawn {drawn}, the game shows {game}");
                    Assert.True(Distance(drawn, noLook) > 20, $"{name} is drawn as without the game's look: {drawn}");
                }
            });
        }
        finally { PreviewQualityManager.Apply(was); }
    }

    /// <summary>
    /// The whole map, top to bottom, with nothing behind it (2.0.0, Arco's visual round 2: "The map preview shouldn't
    /// be on a frame, and more like actually integrated on the UI. So I wanted it to not have the black background it
    /// shows currently for example, and for it to show the actual full map from top to bottom"). The game's screen cut
    /// Foundry's top and Evergreen's bottom off; every part is now drawn whole inside the preview, and where no part is
    /// the page behind shows, as it does beside the preview.
    /// </summary>
    [Theory]
    [InlineData("Light")]
    [InlineData("Neon")]
    public void TheWholeMapIsShownTopToBottom_WithNothingBehindIt(string theme)
    {
        WindowHarness.Run(window => Themed(theme, () =>
        {
            var (_, map) = Open(window, _dir);
            map.Advance(3);
            Settle(window);
            var room = new Rect(0, 0, map.ActualWidth, map.ActualHeight);
            var parts = map.PartRects();
            Assert.Equal(12, parts.Count);
            foreach (var (name, r) in parts)
            {
                _out.WriteLine($"{name}: {r}");
                Assert.True(r.Left >= -1 && r.Top >= -1 && r.Right <= room.Right + 1 && r.Bottom <= room.Bottom + 1,
                            $"{name} is cut off: drawn at {r}, the preview is {room}");
            }

            // The corner of the space the parts take together, where none of them is, and the page just left of the
            // preview, in the same row.
            var all = parts.Select(p => p.Rect).Aggregate(Rect.Union);
            var shot = WindowShot(window);
            var corner = map.TranslatePoint(new Point(all.Left + 3, all.Top + 3), window);
            var beside = map.TranslatePoint(new Point(-4, all.Top + 3), window);
            var there = At(shot, corner);
            var page = At(shot, beside);
            _out.WriteLine($"where no part is {there}, the page beside {page}");
            Assert.True(Distance(there, page) < 3, $"something is drawn behind the map: {there}, the page is {page}");
        }));
    }

    /// <summary>
    /// Only the game's map and what the Map tab adds to it (2.0.0, Arco's visual round 2: "no unnecessary renders other
    /// than just the vanilla map system plus what we add to it ... I see for example the schedule system for Androids
    /// showing on it"). A pack's own objects on the map's screen - a UI of its own over the districts, made in the UI
    /// tab - are left out; a restyle of the game's own objects is the map's look, and stays.
    /// </summary>
    [Fact]
    public void APacksOwnObjectsOnTheMapsScreenAreLeftOut_ARestyleOfTheGamesStays()
    {
        string dir = Path.Combine(_dir, "screen");
        var pack = PackRepository.CreateEmpty("mapscreen.pack");
        pack.MapButtons.Add(new MapButtonDef { Label = "To the beach", Target = "vanilla:14_Beach", District = "Seaside" });
        var screen = VanillaUiCatalog.Find(MainViewModel.MapButtonsScreen)!;
        var root = VanillaUiSeed.FromBase(VanillaUiLibrary.Node(screen)!);
        static IEnumerable<UiNodeDef> All(UiNodeDef n) => new[] { n }.Concat(n.Children.SelectMany(All));
        var seaside = All(root).First(n => n.Bind == "District_Buttons/Seaside");
        // The game's own label of Seaside's button, in green: a restyle.
        var label = All(seaside).First(n => n.Text != null);
        label.Text!.Color = "#00FF00FF";
        // An object of the pack's own under it, in magenta, where the map is.
        seaside.Children.Add(new UiNodeDef
        {
            Name = "PackBadge",
            Rect = new UiRectDef { Size = new[] { 400f, 120f }, Position = new[] { 0f, -150f } },
            Text = new UiTextDef { Value = "PACK BADGE", Size = 60f, Color = "#FF00FFFF", Font = label.Text.Font },
        });
        pack.Uis.Add(new UiDef { Id = "mapbadge", Name = "Map badge", Source = screen.Token, Nodes = { root } });
        PackRepository.Save(pack, dir);

        WindowHarness.Run(window =>
        {
            var (_, map) = Open(window, dir);
            map.Advance(3);
            Settle(window);
            var shot = Shot(map);
            int magenta = Count(shot, (r, g, b) => r > 120 && b > 120 && g < 70);
            int green = Count(shot, (r, g, b) => g > 120 && r < 90 && b < 90);
            _out.WriteLine($"magenta pixels {magenta}, green pixels {green}");
            Assert.True(green > 30, "the game's own label restyled in the UI tab is not drawn green");
            Assert.Equal(0, magenta);
        });
    }

    /// <summary>
    /// The map is built again only while it is shown (2.0.0, Arco's visual round 2: "The preview is extremely laggy").
    /// It followed every step of the pack's history, wherever it was made, and built itself again each time - about a
    /// third of a second with a pack that puts a lot on the map's screen - with the Map tab not even open. A change
    /// made elsewhere now waits until the map is shown, and is there when it is.
    /// </summary>
    [Fact]
    public void TheMapIsBuiltAgainOnlyWhileItIsShown()
    {
        WindowHarness.Run(window =>
        {
            var (vm, map) = Open(window, _dir);
            int built = map.Builds;
            vm.SelectedTabIndex = MainTab.Characters;
            Settle(window);
            Assert.False(map.IsVisible);
            vm.MapButtons[0].Label = "Renamed while away";
            vm.MapLook.RingRadius = 140;
            Settle(window);
            Assert.Equal(built, map.Builds);

            vm.SelectedTabIndex = MainTab.MapButtons;
            Settle(window);
            Assert.Equal(built + 1, map.Builds);
            Assert.Equal(140, map.RingRadiusDrawn);
        });
    }

    /// <summary>
    /// Each part of the map is known by the district whose button lights it (Arco's visual round 2, MA3: "or just the
    /// individual district ones as well"): in 1.8E every part is one district's, each district has one, and each is
    /// called by the words on its button - The Line's too, whose button stands where two parts meet.
    /// </summary>
    [Fact]
    public void EachPartOfTheMapIsKnownByTheDistrictItIsLitFor()
    {
        var parts = WorldMapDistrictParts.All;
        foreach (var p in parts) _out.WriteLine($"{p.Part}: {p.District ?? "-"} ({p.Words}) {p.Width}x{p.Height}");
        Assert.Equal(WorldMapData.Game!.Parts.Count, parts.Count);
        Assert.All(parts, p => Assert.NotNull(p.District));
        Assert.Equal(parts.Count, parts.Select(p => p.District).Distinct().Count());
        Assert.All(parts, p => Assert.False(string.IsNullOrWhiteSpace(p.Words)));
        Assert.Equal("Part1 (2)", parts.Single(p => p.District == "Seaside").Part);   // the part the preview lights
        Assert.Equal("The Line", parts.Single(p => p.Part == "Part1 (9)").Words);
    }

    /// <summary>
    /// A district's own picture is drawn in its part of the map, as the district is drawn - lit when it is opened -
    /// over the pack's whole picture when there is one too, and saved by the part's name (Arco's visual round 2, MA3).
    /// Measured where the opened district's middle is drawn; control: the same point with the game's art.
    /// </summary>
    [Fact]
    public void ADistrictsOwnPictureIsDrawnInItsPart_OverTheWholePicture_AndSavedByThePartsName()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "Art"));
        Solid(Path.Combine(_dir, "Art", "seaside.png"), 64, 40, Color.FromRgb(255, 0, 255));
        Solid(Path.Combine(_dir, "Art", "whole.png"), 96, 54, Color.FromRgb(0, 200, 0));
        static bool Magenta((double R, double G, double B) c) => c.R > c.G + 60 && c.B > c.G + 60;
        WindowHarness.Run(window =>
        {
            var (vm, map) = Open(window, _dir);
            var seaside = vm.MapLook.Parts.Single(p => p.Part.District == "Seaside");
            Assert.Equal("Part1 (2)", seaside.Part.Part);   // the part the game lights for Seaside (the test above)

            (double R, double G, double B) Lit()
            {
                map.Click(map.DistrictHit("Seaside")!);
                map.Advance(3);
                Settle(window);
                var c = At(Shot(map), map.RingCentre("Seaside")!.Value, 3);
                map.Click(map.RingButtonHit("Seaside", "Return")!);
                map.Advance(5);
                Settle(window);
                return c;
            }

            var game = Lit();
            Assert.False(Magenta(game), $"the game's Seaside already reads as the test's picture: {game}");   // control

            seaside.Picture = "Art/seaside.png";
            Settle(window);
            var mine = Lit();
            _out.WriteLine($"Seaside opened: the game's {game}, the pack's picture {mine}");
            Assert.True(Magenta(mine), $"the pack's picture is not drawn in Seaside's part: {mine}");

            // Under the pack's whole picture too: the district's own is drawn over it.
            vm.MapLook.Picture = "Art/whole.png";
            Settle(window);
            var over = Lit();
            _out.WriteLine($"with a whole picture as well: {over}");
            Assert.True(Magenta(over), $"the district's picture is not drawn over the whole picture: {over}");

            // Saved by the part's name, and read back.
            PackRepository.Save(vm.Pack, _dir);
            var saved = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(Path.Combine(_dir, "modpack.json")));
            Assert.Equal("Art/seaside.png", (string?)saved["mapLook"]?["partPictures"]?["Part1 (2)"]);
            Assert.Equal("Art/seaside.png", PackRepository.Load(_dir).MapLook.PartPictures["Part1 (2)"]);

            // Emptied, it is the game's again and nothing is written.
            seaside.Picture = "";
            vm.MapLook.Picture = "";
            PackRepository.Save(vm.Pack, _dir);
            Assert.Null(Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(Path.Combine(_dir, "modpack.json")))["mapLook"]);
        });
    }

    private static void Solid(string path, int w, int h, Color c)
    {
        var px = new byte[w * h * 4];
        for (int i = 0; i < w * h; i++) { px[i * 4] = c.B; px[i * 4 + 1] = c.G; px[i * 4 + 2] = c.R; px[i * 4 + 3] = 255; }
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4)));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    private static BitmapSource WindowShot(Window window)
    {
        window.UpdateLayout();
        var rtb = new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth), (int)Math.Ceiling(window.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        rtb.Render(window);
        return rtb;
    }

    private static int Count(BitmapSource shot, Func<int, int, int, bool> which)
    {
        var px = new byte[shot.PixelWidth * shot.PixelHeight * 4];
        new FormatConvertedBitmap(shot, PixelFormats.Bgra32, null, 0).CopyPixels(px, shot.PixelWidth * 4, 0);
        int n = 0;
        for (int i = 0; i < px.Length; i += 4) if (which(px[i + 2], px[i + 1], px[i])) n++;
        return n;
    }

    [Fact]
    public void PointingAtARingsButtonShowsWhereItGoes_TheGamesAndThePacks()
    {
        WindowHarness.Run(window =>
        {
            var (vm, map) = Open(window, _dir);
            vm.SelectedMapButton = vm.MapButtons[1];   // Foundry's
            Settle(window);
            Assert.Equal("Foundry", map.RingShown);
            Assert.False(map.CardShown);

            var harbor = map.RingButtonHit("Foundry", "Harbor")!;
            var before = Shot(map);
            map.PointAt(harbor, true);
            Settle(window);
            Assert.True(map.CardShown, "no card while the pointer is on a ring's button");
            Assert.Equal(VanillaPlaces.FindByGoName("133_HarborDistrict")!.DisplayName, map.CardName);
            Assert.NotNull(map.CardPicture);
            // The words turn the game's pink under the pointer.
            var c = map.CentreOf(harbor);
            Assert.True(Distance(At(before, c, 6), At(Shot(map), c, 6)) > 2, "the button looks the same under the pointer");
            // Beside it, clear of the ring's other buttons.
            foreach (var other in map.RingButtonNames("Foundry").Where(b => b != "Harbor"))
            {
                var o = map.CentreOf(map.RingButtonHit("Foundry", other)!);
                Assert.False(map.CardBounds.Contains(o), $"the card covers the ring's {other} button");
            }
            map.PointAt(harbor, false);
            Settle(window);
            Assert.False(map.CardShown);

            var mine = map.RingButtonHit("Foundry", "14_Beach")!;
            map.PointAt(mine, true);
            Settle(window);
            Assert.Equal(vm.MapButtons[1].TargetDisplay, map.CardName);
            Assert.NotNull(map.CardPicture);
        });
    }

    /// <summary>
    /// The card in the same place for every button of a ring: straight above it, its middle over the button's, the
    /// same gap (2.0.0, Arco: "the place previews for it can appear in random places, can we make sure they always
    /// appear at the same position relative to the button?"). Until then it went beside each button on the side away
    /// from the ring's middle - above one, beside the next.
    /// </summary>
    [Fact]
    public void TheCardIsStraightAboveEveryButtonOfTheRing_TheSameGapForEach()
    {
        WindowHarness.Run(window =>
        {
            var (vm, map) = Open(window, _dir);
            vm.SelectedMapButton = vm.MapButtons[1];   // Foundry's
            Settle(window);
            var placed = new List<(string Button, double Off, double Gap)>();
            foreach (var name in map.RingButtonNames("Foundry"))
            {
                var hit = map.RingButtonHit("Foundry", name)!;
                map.PointAt(hit, true);
                Settle(window);
                Assert.True(map.CardShown, $"no card on {name}");
                var c = map.CentreOf(hit);
                var card = map.CardBounds;
                // Held inside the picture at its edges: not where the rule puts it, so not measured.
                bool heldIn = card.Left <= 4.5 || card.Right >= map.ActualWidth - 4.5 || card.Top <= 4.5;
                if (!heldIn) placed.Add((name, card.Left + card.Width / 2 - c.X, c.Y - card.Bottom));
                _out.WriteLine($"{name}: the card's middle {card.Left + card.Width / 2 - c.X:0.0} from the button's, its bottom {c.Y - card.Bottom:0.0} above the button's middle{(heldIn ? " (held in at the edge)" : "")}");
                map.PointAt(hit, false);
                Settle(window);
            }
            Assert.True(placed.Count >= 3, $"only {placed.Count} of the ring's buttons had their card where the rule puts it");
            foreach (var p in placed) Assert.True(Math.Abs(p.Off) <= 1, $"the card over {p.Button} is {p.Off:0.0} px aside of it");
            Assert.True(placed.All(p => p.Gap > 0), "a card is not above its button");
            Assert.True(placed.Max(p => p.Gap) - placed.Min(p => p.Gap) <= 1,
                        "the gap under the card differs: " + string.Join(", ", placed.Select(p => $"{p.Button} {p.Gap:0.0}")));
        });
    }

    /// <summary>
    /// The map moves with the display's frames while anything moves, and at rest stops asking for them (2.0.0, Arco:
    /// "The world map still feels very laggy"): it moved on a 16 ms timer, which Windows fired about every 32 ms -
    /// measured 32 ticks in 2 seconds against 124 frames drawn. Control: at rest it takes no frames at all.
    /// </summary>
    [Fact]
    public void WhileTheMapMovesItMovesWithEveryFrame_AndAtRestItStops()
    {
        WindowHarness.Run(window =>
        {
            var (_, map) = Open(window, _dir);
            int frames = 0;
            EventHandler count = (_, _) => frames++;
            WorldMapPreview.LiveClockForTests = true;
            System.Windows.Media.CompositionTarget.Rendering += count;
            try
            {
                Assert.False(map.EveryFrame, "the map takes every frame before anything moves");
                int ticks = map.Ticks;
                frames = 0;
                map.Reopen();   // the game's fade in, a second long
                WindowHarness.Wait(TimeSpan.FromMilliseconds(600));
                int moved = map.Ticks - ticks, drawn = frames;
                _out.WriteLine($"fading in: the map moved on {moved} times in {drawn} frames");
                Assert.True(drawn >= 15, $"the display drew {drawn} frames in 0.6 s: nothing to compare with");
                Assert.True(moved >= drawn * 0.8, $"while it fades the map moved on {moved} times in {drawn} frames");

                Assert.True(WindowHarness.Until(() => !map.EveryFrame, TimeSpan.FromSeconds(5)), "the fade over, the map still takes every frame");
                ticks = map.Ticks;
                frames = 0;
                WindowHarness.Wait(TimeSpan.FromMilliseconds(500));
                _out.WriteLine($"at rest: the map moved on {map.Ticks - ticks} times in {frames} frames");
                Assert.True(frames >= 10, "the display drew nothing at rest: nothing to compare with");
                Assert.Equal(ticks, map.Ticks);
            }
            finally
            {
                System.Windows.Media.CompositionTarget.Rendering -= count;
                WorldMapPreview.LiveClockForTests = false;
            }
        });
    }

    [Fact]
    public void PickingACardOpensItsRingAndMarksItsButton_AndClickingYourButtonPicksItsCard()
    {
        WindowHarness.Run(window =>
        {
            var (vm, map) = Open(window, _dir);
            vm.SelectedMapButton = vm.MapButtons[1];
            Settle(window);
            Assert.Equal("Foundry", map.RingShown);
            Assert.True(map.ButtonMarked(vm.MapButtons[1]));
            Assert.False(map.ButtonMarked(vm.MapButtons[0]));

            // Another card: the map goes back and over to its ring.
            vm.SelectedMapButton = vm.MapButtons[0];
            Settle(window);
            Assert.Equal("Seaside", map.RingShown);
            Assert.True(map.ButtonMarked(vm.MapButtons[0]));

            // The pack's button clicked on the map: its card picked, and matted.
            vm.SelectedMapButton = null;
            Settle(window);
            Assert.Equal("Seaside", map.RingShown);
            map.Click(map.RingButtonHit("Seaside", "cave")!);
            Settle(window);
            Assert.Same(vm.MapButtons[0], vm.SelectedMapButton);
            var list = (ItemsControl)window.FindName("MapButtonList");
            var card = (ContentPresenter)list.ItemContainerGenerator.ContainerFromItem(vm.MapButtons[0]);
            var matted = FindCard(card);
            Assert.Equal("Flair", matted.Tag);
            Assert.Null(FindCard((ContentPresenter)list.ItemContainerGenerator.ContainerFromItem(vm.MapButtons[1])).Tag);

            // A game button clicked picks its row under the pack's cards (2.0.0, R4), and lets go of yours.
            map.Click(map.RingButtonHit("Seaside", "Beach")!);
            Settle(window);
            Assert.Null(vm.SelectedMapButton);
            Assert.Equal("Radial_Buttons/Seaside/Beach", vm.GameMap.Selected?.Game.Source);
        });
    }

    private static ContentControl FindCard(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ContentControl c && c.Style == (Style)c.FindResource("Theme.Card")) return c;
            if (FindCard(child) is { } found) return found;
        }
        return null!;
    }

    [Fact]
    public void TheRingsFollowThePacksRadius_AndAButtonAddedOrRenamedShowsAtOnce()
    {
        WindowHarness.Run(window =>
        {
            var (vm, map) = Open(window, _dir);
            vm.SelectedMapButton = vm.MapButtons[0];
            Settle(window);
            double Radius()
            {
                var centre = map.RingCentre("Seaside")!.Value;
                var beach = map.CentreOf(map.RingButtonHit("Seaside", "Beach")!);
                return (beach - centre).Length / map.Scale;
            }
            double game = Radius();
            vm.MapLook.RingRadius = 160;
            Settle(window);
            double wide = Radius();
            vm.MapLook.RingRadius = 100;
            Settle(window);
            double back = Radius();
            _out.WriteLine($"radius drawn (screen pixels): {game:0.0} at the game's, {wide:0.0} at 160, {back:0.0} back at 100");
            Assert.True(game > 20, "the ring's buttons are not round it");
            Assert.Equal(1.6, wide / game, 2);
            Assert.Equal(game, back, 1);

            // A button added to the ring: there, every button spaced round it again.
            vm.AddMapButtonCommand.Execute(null);
            var added = vm.MapButtons[^1];
            added.District = "Seaside";
            added.Target = "vanilla:83_SofiaHome";
            Settle(window);
            Assert.Equal(new[] { "Beach", "Sofia", "Return", "cave", "83_SofiaHome" }, map.RingButtonNames("Seaside"));

            // Renamed: its picture drawn again with the new words.
            vm.SelectedMapButton = added;
            Settle(window);
            var hit = map.RingButtonHit("Seaside", "83_SofiaHome")!;
            var at = map.CentreOf(hit);
            var was = At(Shot(map), at, 10);
            added.Label = "A much longer name";
            Settle(window);
            var now = At(Shot(map), map.CentreOf(map.RingButtonHit("Seaside", "83_SofiaHome")!), 10);
            _out.WriteLine($"button before {was}, after {now}");
            Assert.True(Distance(was, now) > 2, "the button's words did not change on the map");
        });
    }
}
