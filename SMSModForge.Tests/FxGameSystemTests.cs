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
using SMSModForge.Rendering;
using SMSModForge.View.Controls;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;
using FX = SMSModForge.Shared.Effects;

namespace SMSModForge.Tests;

/// <summary>
/// An object's effect that IS one of the game's measured particle systems (2026-11-29, the author: "Switch them too"): the
/// FX template vanilla:seagulls is drawn by the same player as a place's Keep seagulls - in a place's preview at its
/// object, and in the FX tab's preview - with the effect's settings on it as the plugin puts them on the game's copy
/// (EffectSettingsOnSystem), where it used to be a preset's guess at a flock. Measured from what is drawn (the layers,
/// their counts and boxes), each with a control that must come out the other way.
/// </summary>
[Trait("Speed", "Slow")]   // builds real windows; see CLAUDE.md
public sealed class FxGameSystemTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-fxgame-" + Guid.NewGuid().ToString("N"));

    public FxGameSystemTests(ITestOutputHelper o)
    {
        _out = o;
        Directory.CreateDirectory(_dir);
    }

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

    private static void Png(string path, int w, int h)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var px = new byte[w * h * 4];
        for (int i = 0; i < px.Length; i += 4) { px[i] = px[i + 1] = px[i + 2] = 150; px[i + 3] = 255; }
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4)));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    private static void MarkSaved(MainViewModel vm)
        => typeof(MainViewModel).GetMethod("MarkSaved", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(vm, null);

    private static void Settle(Window window)
    {
        WindowHarness.Pump();
        window.UpdateLayout();
        WindowHarness.Pump();
    }

    /// <summary>A pack with the place Beach over a plain picture, Keep seagulls as asked, and the objects given.</summary>
    private void WritePack(bool keepSeagulls, params GameObjectDef[] objects)
    {
        Png(Path.Combine(_dir, "Places", "front.png"), 2048, 1136);
        var pack = PackRepository.CreateEmpty("fxgame.pack");
        var place = new PlaceDef
        {
            Key = "beach", InternalName = "Beach", DisplayName = "Beach", BaseSprite = "Places/front.png", KeepSeagulls = keepSeagulls,
        };
        foreach (var o in objects) place.GameObjects.Add(o);
        pack.Places.Add(place);
        PackRepository.Save(pack, _dir);
    }

    private static GameObjectDef Object(string name, string template, float x, float y, Action<EffectDef>? set = null)
    {
        var def = EffectDef.ForAPlace(template);
        set?.Invoke(def);
        return new GameObjectDef { Name = name, X = x, Y = y, Effect = def };
    }

    private void Run(Action<MainWindow, MainViewModel, PlacePreview> body)
    {
        Assert.NotNull(Services.PreviewBackdropManager.All.First(d => !d.IsNone).SceneWaited());
        WindowHarness.Run(window =>
        {
            window.Width = 1600;
            window.Height = 1000;
            var vm = (MainViewModel)window.DataContext;
            try
            {
                vm.OpenPackFromPath(_dir);
                ((TabControl)window.FindName("MainTabs")).SelectedIndex = MainTab.Places;
                WindowHarness.Pump();
                vm.SelectedPlace = vm.Places.First();
                Settle(window);
                body(window, vm, (PlacePreview)window.FindName("PlacePreviewMain"));
            }
            finally { MarkSaved(vm); }
        });
    }

    /// <summary>The layer drawn afresh at the moment <paramref name="t"/> (the test's own clock), and how many it drew.</summary>
    private static int DrawnAt(PlacePreview p, PlacePreview.GameParticleLayer layer, double t)
    {
        p.AmbientClockForTests = () => t;
        layer.DrawnAt = double.NaN;
        layer.InvalidateVisual();
        Assert.True(WindowHarness.Until(() => layer.DrawnAt == p.AmbientStep, TimeSpan.FromSeconds(10)), "the layer was not drawn at the moment set");
        return layer.DrawnCount;
    }

    private static double Mean(PlacePreview p, PlacePreview.GameParticleLayer layer, int moments = 20)
    {
        double sum = 0;
        for (int i = 0; i < moments; i++) sum += DrawnAt(p, layer, 10 + i * 1.37);
        return sum / moments;
    }

    [Fact]
    public void ASeagullEffectIsTheGamesSeagulls()
    {
        WritePack(keepSeagulls: true,
            Object("Gulls", "vanilla:seagulls", -3, 2),
            Object("Mist", "vanilla:fog", 3, -2));
        Run((window, vm, p) =>
        {
            var layer = Assert.Single(p.ObjectEffectLayers);
            var ambient = Assert.Single(p.AmbientLayers);
            Assert.Equal("seagulls", layer.System.Id);
            // The same system as Keep seagulls: the game's seagulls, with the same picture.
            Assert.Equal(ambient.System.Id, layer.System.Id);
            Assert.Same(ambient.System.Texture, layer.System.Texture);
            Assert.NotNull(layer.System.Texture);
            Assert.NotNull(VisualTreeHelper.GetParent(layer));
            Assert.True(DrawnAt(p, layer, 4.0) > 0, "the seagull effect drew no bird");

            // Control: the fog is not one of the measured systems - its preview is still the preset's, and no layer.
            var view = Assert.Single(p.EffectLayer.Children.OfType<EffectPreview>());
            Assert.Equal("vanilla:fog", view.Effect?.Template);
            Assert.Null(view.GameLayer);
            Assert.Null(p.EffectLayerOf(vm.SelectedPlace!.GameObjects.First(o => o.Name == "Mist")));
            Assert.NotNull(p.EffectLayerOf(vm.SelectedPlace!.GameObjects.First(o => o.Name == "Gulls")));
            // The Ambient effects tick does not hide an effect the author put on an object: off, the ambience's birds are gone
            // (the control) and the object's still fly.
            p.AmbientEffects = false;
            Settle(window);
            Assert.Empty(p.AmbientLayers);
            var still = Assert.Single(p.ObjectEffectLayers);
            Assert.True(DrawnAt(p, still, 4.0) > 0, "the Ambient effects tick hid an effect the author put on an object");
            p.AmbientEffects = true;
            Settle(window);
            Assert.Single(p.AmbientLayers);
            Assert.Null(FX.GameSystemOf("vanilla:fog"));
            Assert.Equal("seagulls", FX.GameSystemOf("vanilla:seagulls"));
        });
    }

    /// <summary>
    /// Amount 2 on the seagulls draws twice as many, as the game does since the plugin scales the whole rate (both constants of
    /// theirs, random between 2 and 1 a second: S32, after 1.10.1 - through Unity's multiplier it was a third more), and Amount 0
    /// draws none.
    /// </summary>
    [Fact]
    public void AmountTwoDrawsTwiceAsMany()
    {
        WritePack(keepSeagulls: false);
        Run((window, vm, p) =>
        {
            Assert.Empty(p.ObjectEffectLayers);
            p.AddEffectHere();
            Settle(window);
            var made = vm.SelectedPlace!.GameObjects.Last(o => o.HasEffect);
            // The panel's own path: the template picked, then Amount - each change drawn at once.
            made.Effect!.TemplateOption = EffectViewModel.TemplateOptions.First(t => t.Id == "vanilla:seagulls");
            Settle(window);
            var layer = Assert.Single(p.ObjectEffectLayers);

            double one = Mean(p, layer);
            made.Effect!.Amount = 2;
            Settle(window);
            Assert.Same(layer, p.EffectLayerOf(made));
            double two = Mean(p, layer);
            made.Effect!.Amount = 0;
            Settle(window);
            double none = Mean(p, layer);
            made.Effect!.Amount = 1;
            Settle(window);
            double again = Mean(p, layer);
            _out.WriteLine($"mean birds drawn over 20 moments: Amount 1 {one:F2}, Amount 2 {two:F2} ({two / one:F2}x), Amount 0 {none:F2}, back to 1 {again:F2}");
            Assert.True(one > 1, "Amount 1 draws hardly any birds: " + one);
            Assert.InRange(two / one, 1.8, 2.2);
            // Controls: none of them draws none; taken back, the same as the first.
            Assert.Equal(0, none);
            Assert.Equal(one, again, 6);
        });
    }

    [Fact]
    public void AnEffectFliesWhereItsObjectIs()
    {
        WritePack(keepSeagulls: true, Object("Gulls", "vanilla:seagulls", -4, 1));
        Run((window, vm, p) =>
        {
            var node = vm.SelectedPlace!.GameObjects.Single(o => o.Name == "Gulls");
            var layer = p.EffectLayerOf(node)!;
            Assert.NotNull(layer);

            Point Centre(PlacePreview.GameParticleLayer l)
            {
                double sx = 0, sy = 0; int n = 0;
                for (int i = 0; i < 20; i++)
                {
                    DrawnAt(p, l, 10 + i * 1.37);
                    foreach (var b in l.DrawnBoxes) { sx += b.X + b.Width / 2; sy += b.Y + b.Height / 2; n++; }
                }
                Assert.True(n > 0, "no bird was drawn");
                return new Point(sx / n, sy / n);
            }

            var at = layer.Anchor!.Value;
            var c1 = Centre(layer);
            // The place's own ambience (Keep seagulls) stands elsewhere: at the level root's place.
            var ambient = Assert.Single(p.AmbientLayers);
            var cAmbient = Centre(ambient);
            double near = (c1 - at).Length;
            _out.WriteLine($"object's anchor {at.X:F0},{at.Y:F0}; its birds' centre {c1.X:F0},{c1.Y:F0} ({near:F0} px away); the ambience's centre {cAmbient.X:F0},{cAmbient.Y:F0}");
            // The flock flies left from its object, about 9.7 world units over a bird's life at 100 pixels a unit (a Local system's
            // particles are in the world's units, S28): its middle about half that from the object.
            Assert.True(near < 650, $"the birds' centre is {near:F0} px from the object");
            Assert.True((cAmbient - c1).Length > 150, "control: the ambience's birds fly where the object's do");

            // Control: the object moved - the birds go with it, by as much.
            node.X = 4;
            Settle(window);
            var layer2 = p.EffectLayerOf(node)!;
            var at2 = layer2.Anchor!.Value;
            var c2 = Centre(layer2);
            _out.WriteLine($"moved: anchor {at2.X:F0},{at2.Y:F0}; birds' centre {c2.X:F0},{c2.Y:F0}");
            double moveAnchor = at2.X - at.X, moveBirds = c2.X - c1.X;
            Assert.True(moveAnchor > 300, "the object's anchor did not move with it: " + moveAnchor);
            Assert.InRange(moveBirds / moveAnchor, 0.8, 1.2);
        });
    }

    [Fact]
    public void SwitchingBehindAndFrontMovesTheLayerAtOnce()
    {
        Png(Path.Combine(_dir, "Places", "prop.png"), 64, 64);
        WritePack(keepSeagulls: false, new GameObjectDef { Name = "Prop", Sprite = "Places/prop.png", SortingOrder = 5 });
        Run((window, vm, p) =>
        {
            p.AddEffectHere();
            Settle(window);
            var made = vm.SelectedPlace!.GameObjects.Last(o => o.HasEffect);
            made.Effect!.TemplateOption = EffectViewModel.TemplateOptions.First(t => t.Id == "vanilla:seagulls");
            Settle(window);
            var layer = p.EffectLayerOf(made)!;
            Assert.NotNull(layer);
            int Index(UIElement e) => ((Panel)VisualTreeHelper.GetParent(e)).Children.IndexOf(e);
            Image prop() => Under<Image>(((Panel)VisualTreeHelper.GetParent(layer))).First(i => i.ToolTip is string t && t.StartsWith("Prop"));
            // The seagulls are behind by default: under the prop (order 5).
            Assert.True(Index(layer) < Index(prop()), "a Behind effect is not behind an object of order 5");
            made.Effect!.Layer = EffectViewModel.LayerChoices.First(c => c.Value == FX.Front);
            Settle(window);
            layer = p.EffectLayerOf(made)!;
            Assert.True(Index(layer) > Index(prop()), "switching to Front left the effect behind the object");
            made.Effect!.Layer = EffectViewModel.LayerChoices.First(c => c.Value == FX.Behind);
            Settle(window);
            layer = p.EffectLayerOf(made)!;
            Assert.True(Index(layer) < Index(prop()), "switching back to Behind left the effect in front");
        });
    }

    [Fact]
    public void EachObjectsFlockIsItsOwn()
    {
        WritePack(keepSeagulls: true, Object("A", "vanilla:seagulls", -3, 1), Object("B", "vanilla:seagulls", 3, 1));
        Run((window, vm, p) =>
        {
            var place = vm.SelectedPlace!;
            var a = p.EffectLayerOf(place.GameObjects.Single(o => o.Name == "A"))!;
            var b = p.EffectLayerOf(place.GameObjects.Single(o => o.Name == "B"))!;
            var ambient = Assert.Single(p.AmbientLayers);
            List<GameParticle> Flock(PlacePreview.GameParticleLayer l)
            {
                var list = new List<GameParticle>();
                GameParticles.At(l.System, 10, l.Seed, list);
                return list;
            }
            Assert.NotEmpty(Flock(a));
            Assert.NotEqual(Flock(a), Flock(ambient));
            Assert.NotEqual(Flock(a), Flock(b));
            // Control: the same object keeps its own birds - the same flock at the same moment, and after the scene is built again.
            var before = Flock(a);
            Assert.Equal(before, Flock(a));
            uint seed = a.Seed;
            place.GameObjects.Single(o => o.Name == "B").X = 1;
            Settle(window);
            Assert.Equal(seed, p.EffectLayerOf(place.GameObjects.Single(o => o.Name == "A"))!.Seed);
            Assert.Equal(before, Flock(p.EffectLayerOf(place.GameObjects.Single(o => o.Name == "A"))!));
        });
    }

    [Fact]
    public void TheBoxIsTheEmitterShapeAndDoublesWithScale()
    {
        WritePack(keepSeagulls: false, Object("Mist", "vanilla:fog", 3, -2));
        Run((window, vm, p) =>
        {
            p.AddEffectHere();
            Settle(window);
            var made = vm.SelectedPlace!.GameObjects.Last(o => o.HasEffect && o.Name == "Effect");
            p.SetObjectPart(PlacePreview.ObjectPart.Effect);
            Settle(window);
            // Control: the preset's own (fog) keeps the preset's box.
            var fogBox = p.EffectBoxDrawn;
            Assert.NotNull(fogBox);
            made.Effect!.TemplateOption = EffectViewModel.TemplateOptions.First(t => t.Id == "vanilla:seagulls");
            Settle(window);
            var s = GameParticleSystem.Vanilla("seagulls");
            Assert.Equal("Sphere", s.ShapeType);
            // A Local system's particles are in the world's units, the level root's scale not in them (S28): 100 a unit.
            Assert.Equal("Local", s.ScalingMode);
            double ppu = 100.0;
            double want1 = 2 * s.ShapeRadius * s.ShapeScale[0] * s.ScaleX * ppu;
            var box1 = p.EffectBoxDrawn!.Value;
            _out.WriteLine($"fog box {fogBox!.Value.Width:F0}x{fogBox.Value.Height:F0}; seagull box {box1.Width:F1}x{box1.Height:F1}, the shape's extent {want1:F1}");
            Assert.NotEqual(fogBox.Value.Width, box1.Width);
            Assert.Equal(want1, box1.Width, 1);
            Assert.Equal(want1, box1.Height, 1);
            made.Effect!.Scale = 2;
            Settle(window);
            var box2 = p.EffectBoxDrawn!.Value;
            Assert.Equal(2 * want1, box2.Width, 1);
            Assert.Equal(2 * want1, box2.Height, 1);
        });
    }

    /// <summary>
    /// A game effect's area dragged (after 1.10.1, the author: "I wanted to be able to change their effective area by dragging"):
    /// the game's falling rain starts along a line - a rectangle laid flat, its height going into the screen - so its box has two
    /// sides and no top, bottom or corner. Its left side dragged in by a quarter of the box: the rain is three quarters as wide in
    /// the game's own shape (its Area width), its right side where it was, its drops falling over the box drawn before and after.
    /// Control: the seagulls' sphere spreads both ways, four sides and four corners.
    /// </summary>
    [Fact]
    public void TheRainsAreaIsALineToWidenOrNarrow()
    {
        // At half the game's Scale: the whole line on the canvas, where its drops are drawn.
        WritePack(keepSeagulls: false, Object("Rain", "vanilla:rain", 0, -1, d => d.Scale = 0.5f), Object("Gulls", "vanilla:seagulls", 3, -2));
        Run((window, vm, p) =>
        {
            var node = (string name) => vm.SelectedPlace!.GameObjects.First(o => o.Name == name);
            void PickEffect(string name)
            {
                Assert.True(p.PickNode(node(name)));
                Settle(window);
                p.SetObjectPart(PlacePreview.ObjectPart.Effect);
                Settle(window);
            }
            PickEffect("Gulls");
            _out.WriteLine($"the seagulls' area {p.EffectAreaDrawn}, {p.EffectGripsDrawn.Length} grips");
            Assert.True(p.EffectAreaDrawn!.Value.Wide && p.EffectAreaDrawn.Value.Tall, "control: the seagulls do not spread both ways");
            Assert.Equal(8, p.EffectGripsDrawn.Length);

            PickEffect("Rain");
            var area = p.EffectAreaDrawn!.Value;
            _out.WriteLine($"the rain's area {area}, grips at {string.Join(" ", p.EffectGripsDrawn)}");
            Assert.True(area.Wide, "the rain's line has no width");
            Assert.False(area.Tall, "the rain's line has a height on the screen");
            Assert.Equal(2, p.EffectGripsDrawn.Length);
            Assert.All(p.EffectGripsDrawn, g => Assert.Equal(area.Box.Y + area.Box.Height / 2, g.Y, 3));

            // Where its drops are across, at a moment well into its fall: over the box drawn, from one side to the other.
            (double Left, double Right) Drops()
            {
                var falling = p.EffectLayersOf(node("Rain"))[0];
                Assert.True(DrawnAt(p, falling, 12) > 50, "the rain drew too few drops to measure");
                var xs = falling.DrawnQuads.Select(q => q.M.Transform(new Point(0.5, 0.5)).X).ToList();
                return (xs.Min(), xs.Max());
            }
            // The drops start along the box and drift right as they fall (the game's rain slants): the leftmost is one just born at
            // its left end, the rightmost one that has drifted from its right end.
            var before = Drops();
            _out.WriteLine($"as the game's: drops from {before.Left:F0} to {before.Right:F0} px, the box from {area.Box.Left:F0} to {area.Box.Right:F0}");
            Assert.InRange(before.Left, area.Box.Left - area.Box.Width * 0.05, area.Box.Left + area.Box.Width * 0.05);
            Assert.True(before.Right > area.Box.Right - area.Box.Width * 0.05, "the drops do not reach the box's right side");

            var rain = node("Rain").Effect!;
            var left = p.EffectGripsDrawn.OrderBy(g => g.X).First();
            p.BeginHandle(PlacePreview.GizmoHandle.EffectSize, left);
            p.DragHandleTo(left + new Vector(area.Box.Width / 4, 0));
            p.EndHandle();
            Settle(window);
            var narrowed = p.EffectAreaDrawn!.Value;
            _out.WriteLine($"its left side dragged in a quarter: Area {rain.AreaWidth} x {rain.AreaHeight}, the box {narrowed.Box}");
            Assert.Equal(0.75, rain.AreaWidth, 2);
            Assert.Equal(1, rain.AreaHeight, 3);
            Assert.InRange(narrowed.Box.Width, area.Box.Width * 0.75 - 1, area.Box.Width * 0.75 + 1);
            Assert.InRange(narrowed.Box.Right, area.Box.Right - 1, area.Box.Right + 1);
            // The game's own shape is what narrowed: its x, the screen's width; its depth as it was.
            var game = GameParticleSystem.Vanilla("rainInside");
            var drawn = p.EffectLayersOf(node("Rain"))[0].System;
            Assert.Equal(game.ShapeScale[0] * 0.75, drawn.ShapeScale[0], 6);
            Assert.Equal(game.ShapeScale[1], drawn.ShapeScale[1], 6);
            // Drifting as before: the drops' left end a quarter of the box farther right, their right end where it was.
            var after = Drops();
            _out.WriteLine($"three quarters as wide: drops from {after.Left:F0} to {after.Right:F0} px, the box from {narrowed.Box.Left:F0} to {narrowed.Box.Right:F0}");
            double tolerance = area.Box.Width * 0.05;
            Assert.InRange(after.Left - before.Left, area.Box.Width / 4 - tolerance, area.Box.Width / 4 + tolerance);
            Assert.InRange(after.Right - before.Right, -tolerance, tolerance);
        });
    }

    [Fact]
    public void AsTheGameShowsAnObjectLeftOutOnArrivalHasNoEffect()
    {
        var off = Object("Gulls", "vanilla:seagulls", -3, 1);
        WritePack(keepSeagulls: false, off);
        Run((window, vm, p) =>
        {
            var node = vm.SelectedPlace!.GameObjects.First(o => o.Name == "Gulls");
            node.StartActive = false;
            Settle(window);
            Assert.Single(p.ObjectEffectLayers);   // the editing view still shows it
            p.AsTheGameShows = true;
            Settle(window);
            Assert.Empty(p.ObjectEffectLayers);
            // Control: the same object switched on has its effect.
            node.StartActive = true;
            Settle(window);
            Assert.Single(p.ObjectEffectLayers);
        });
    }

    [Fact]
    public void TheFxTabShowsTheSame()
    {
        var pack = PackRepository.CreateEmpty("fxgame.pack");
        pack.Effects.Add(new EffectDef { Key = "gulls", Template = "vanilla:seagulls" });
        pack.Effects.Add(new EffectDef { Key = "mist", Template = "vanilla:fog" });
        PackRepository.Save(pack, _dir);
        WindowHarness.Run(window =>
        {
            window.Width = 1700;
            window.Height = 1000;
            var vm = (MainViewModel)window.DataContext;
            try
            {
                vm.OpenPackFromPath(_dir);
                WindowHarness.Pump();
                ((TabControl)window.FindName("MainTabs")).SelectedIndex = MainTab.Fx;
                WindowHarness.Pump();
                var tabs = (TabControl)window.FindName("MainTabs");
                var page = (DependencyObject)tabs.Template.FindName("PART_SelectedContentHost", tabs);

                vm.SelectedEffect = vm.Effects.First(e => e.Key == "gulls");
                Settle(window);
                var preview = Under<EffectPreview>(page).First(v => v.IsVisible);
                var layer = preview.GameLayer;
                Assert.NotNull(layer);
                Assert.Equal("seagulls", layer!.System.Id);
                Assert.Same(GameParticleSystem.Vanilla("seagulls").Texture, layer.System.Texture);
                Assert.True(WindowHarness.Until(() => layer.DrawnCount > 0, TimeSpan.FromSeconds(10)), "the FX tab's seagulls drew no bird");
                _out.WriteLine($"FX tab: {layer.DrawnCount} birds drawn");

                // Control: another template is the preset's, with no layer.
                vm.SelectedEffect = vm.Effects.First(e => e.Key == "mist");
                Settle(window);
                var other = Under<EffectPreview>(page).First(v => v.IsVisible);
                Assert.Null(other.GameLayer);
            }
            finally { MarkSaved(vm); }
        });
    }

    /// <summary>
    /// The game's rain, snow and speed lines are the game's too (after 1.10.1, the author: "Switch them too"): each template is
    /// every measured system its game object holds - the rain the inside weather's falling rain and its drops, the snow the
    /// driving scene's snow and its wind, the speed lines the car's wind trails - in the place preview at the object, each
    /// system where it stands in the copy, and in the FX tab, trails and all. Controls: the fog stays the preset's; a system
    /// the template IS stands at the effect's place (the seagulls' and the drops'), one under it stands off it by its place
    /// in the copy, which the effect's Scale doubles.
    /// </summary>
    [Fact]
    public void TheGamesRainSnowAndSpeedLinesAreTheGames()
    {
        Assert.Equal(new[] { "rainInside", "rainInsideDrops" }, FX.GameSystemsOf("vanilla:rain"));
        Assert.Equal(new[] { "snowDriving", "windDriving" }, FX.GameSystemsOf("vanilla:snow"));
        Assert.Equal(new[] { "windCar" }, FX.GameSystemsOf("vanilla:speedLines"));
        Assert.Null(FX.GameSystemsOf("vanilla:fog"));

        WritePack(keepSeagulls: false, Object("Rain", "vanilla:rain", 3, -2), Object("Gulls", "vanilla:seagulls", 3, -2),
                  Object("Snow", "vanilla:snow", -3, -2), Object("Lines", "vanilla:speedLines", 0, 2));
        Run((window, vm, p) =>
        {
            var node = (string name) => vm.SelectedPlace!.GameObjects.First(o => o.Name == name);
            var rain = p.EffectLayersOf(node("Rain"));
            Assert.Equal(new[] { "rainInside", "rainInsideDrops" }, rain.Select(l => l.System.Id));
            var gulls = p.EffectLayersOf(node("Gulls")).Single();
            // The drops are at Rain_Core's own place, as the seagulls are at theirs: both objects stand at the same spot.
            Assert.Equal(gulls.Anchor!.Value.X, rain[1].Anchor!.Value.X, 1);
            Assert.Equal(gulls.Anchor!.Value.Y, rain[1].Anchor!.Value.Y, 1);
            // The falling rain is above them, where it is in the copy; twice as far at Scale 2.
            double gap1 = rain[1].Anchor!.Value.Y - rain[0].Anchor!.Value.Y;
            Assert.True(gap1 > 50, $"the falling rain stands {gap1:F1} px above the drops");
            // Edited as an author edits it: its object picked, its panel's Scale changed.
            Assert.True(p.PickNode(node("Rain")));
            Settle(window);
            node("Rain").Effect!.Scale = 2;
            Settle(window);
            rain = p.EffectLayersOf(node("Rain"));
            double gap2 = rain[1].Anchor!.Value.Y - rain[0].Anchor!.Value.Y;
            _out.WriteLine($"the rain above its drops: {gap1:F1} px at Scale 1, {gap2:F1} at Scale 2");
            Assert.Equal(2.0, gap2 / gap1, 2);

            // What each draws: the falling rain its drops, the drops and the winds their trails.
            Assert.True(DrawnAt(p, rain[0], 12) > 0, "the game's rain drew no drop");
            DrawnAt(p, rain[1], 12);
            Assert.True(rain[1].TrailCount > 0, "the rain's drops drew no trail");
            var snow = p.EffectLayersOf(node("Snow"));
            Assert.Equal(new[] { "snowDriving", "windDriving" }, snow.Select(l => l.System.Id));
            Assert.True(DrawnAt(p, snow[0], 12) > 0, "the game's snow drew no flake");
            DrawnAt(p, snow[1], 12);
            Assert.True(snow[1].TrailCount > 0, "the snow's wind drew no trail");
            var lines = p.EffectLayersOf(node("Lines")).Single();
            Assert.Equal("windCar", lines.System.Id);
            DrawnAt(p, lines, 12);
            _out.WriteLine($"rain {rain[0].DrawnCount} drops + {rain[1].TrailCount} trails; snow {snow[0].DrawnCount} + wind {snow[1].TrailCount}; speed lines {lines.TrailCount}");
            Assert.True(lines.TrailCount > 0, "the game's speed lines drew no line");
        });
    }

    /// <summary>The FX tab plays every system of the game's rain and the speed lines' trails (control: the fog, the preset's).</summary>
    [Fact]
    public void TheFxTabPlaysTheGamesRainAndSpeedLines()
    {
        var pack = PackRepository.CreateEmpty("fxgame.pack");
        pack.Effects.Add(new EffectDef { Key = "rain", Template = "vanilla:rain" });
        pack.Effects.Add(new EffectDef { Key = "lines", Template = "vanilla:speedLines" });
        pack.Effects.Add(new EffectDef { Key = "mist", Template = "vanilla:fog" });
        PackRepository.Save(pack, _dir);
        WindowHarness.Run(window =>
        {
            window.Width = 1700;
            window.Height = 1000;
            var vm = (MainViewModel)window.DataContext;
            try
            {
                vm.OpenPackFromPath(_dir);
                WindowHarness.Pump();
                var tabs = (TabControl)window.FindName("MainTabs");
                tabs.SelectedIndex = MainTab.Fx;
                WindowHarness.Pump();
                var page = (DependencyObject)tabs.Template.FindName("PART_SelectedContentHost", tabs);

                vm.SelectedEffect = vm.Effects.First(e => e.Key == "rain");
                Settle(window);
                var rain = Under<EffectPreview>(page).First(v => v.IsVisible);
                Assert.Equal(new[] { "rainInside", "rainInsideDrops" }, rain.GameLayers.Select(l => l.System.Id));
                Assert.True(WindowHarness.Until(() => rain.GameLayers[0].DrawnCount > 0 && rain.GameLayers[1].TrailCount > 0, TimeSpan.FromSeconds(10)),
                            "the FX tab's rain drew no drop or no trail");
                string rainSaid = $"rain {rain.GameLayers[0].DrawnCount} drops + {rain.GameLayers[1].TrailCount} trails";

                vm.SelectedEffect = vm.Effects.First(e => e.Key == "lines");
                Settle(window);
                var lines = Under<EffectPreview>(page).First(v => v.IsVisible);
                Assert.Equal("windCar", lines.GameLayer!.System.Id);
                Assert.True(WindowHarness.Until(() => lines.GameLayer!.TrailCount > 0, TimeSpan.FromSeconds(10)), "the FX tab's speed lines drew no line");
                _out.WriteLine($"FX tab: {rainSaid}, speed lines {lines.GameLayer!.TrailCount}");

                vm.SelectedEffect = vm.Effects.First(e => e.Key == "mist");
                Settle(window);
                Assert.Empty(Under<EffectPreview>(page).First(v => v.IsVisible).GameLayers);
            }
            finally { MarkSaved(vm); }
        });
    }
}
