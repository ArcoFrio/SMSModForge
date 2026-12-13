using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using SMSModForge.Model;
using SMSModForge.Rendering;
using Xunit;
using Xunit.Abstractions;
using FX = SMSModForge.Shared.Effects;

namespace SMSModForge.Tests;

/// <summary>
/// An effect's Area (after 1.10.1, the author: "I wanted to be able to change their effective area by dragging instead, like
/// we already do with the wet effect"): times as wide and as tall on the screen as where its particles start, the emitter's
/// shape stretched along the screen's own width and height - whichever of the shape's axes lies that way once the game has
/// turned it - and the particles as big as they were. Measured on the game's own systems, each against itself without an Area.
/// </summary>
public sealed class EffectAreaTests
{
    private readonly ITestOutputHelper _out;
    public EffectAreaTests(ITestOutputHelper o) => _out = o;

    private static EffectDef Def(string template, float? w, float? h)
    {
        var d = EffectDef.ForAPlace(template);
        d.AreaWidth = w;
        d.AreaHeight = h;
        return d;
    }

    private static (int Wide, int Tall) Axes(GameParticleSystem s)
    {
        var (x, y) = GameParticles.ShapeAxesOnScreen(s);
        FX.AreaAxes(x, y, out int wide, out int tall);
        return (wide, tall);
    }

    [Fact]
    public void TheAxesStretchedAreTheOnesAlongTheScreenOnceTurned()
    {
        // The seagulls' sphere is not turned: its x across, its y up.
        Assert.Equal((0, 1), Axes(GameParticleSystem.Vanilla("seagulls")));
        // The rain's rectangle is laid flat, 90 degrees about x: its y goes into the screen, its z (no size) up it.
        var rain = GameParticleSystem.Vanilla("rainInside");
        Assert.Equal(90, rain.ShapeRot[0], 3);
        Assert.Equal((0, 2), Axes(rain));
        // The wind's box is turned 91 degrees about the vertical (the system's own turn): its depth goes across.
        var wind = GameParticleSystem.Vanilla("windOutside");
        Assert.True(wind.Turned);
        Assert.Equal((2, 1), Axes(wind));
        // A shape turned a quarter about the screen's own axis: its y across, its x up.
        var d = (JObject)GameParticleSystem.Vanilla("seagulls").Description.DeepClone();
        d["shape"]!["rotation"] = new JArray(0.0, 0.0, 90.0);
        Assert.Equal((1, 0), Axes(GameParticleSystem.From(d)));
    }

    [Fact]
    public void AnAreaStretchesTheShapeAcrossAndUpTheScreen_NotTheParticles()
    {
        // The seagulls: their sphere three times as wide and half as tall - an ellipse.
        var gulls = GameParticleSystem.Vanilla("seagulls");
        var wide = EffectSettingsOnSystem.Apply(gulls, Def("vanilla:seagulls", 3, 0.5f));
        Assert.Equal(gulls.ShapeScale[0] * 3, wide.ShapeScale[0], 6);
        Assert.Equal(gulls.ShapeScale[1] * 0.5, wide.ShapeScale[1], 6);
        Assert.Equal(gulls.ShapeScale[2], wide.ShapeScale[2], 6);
        Assert.Equal(gulls.Size.Constant, wide.Size.Constant, 6);
        var (w0, h0, _, _) = GameParticles.SpawnExtent(gulls);
        var (w1, h1, _, _) = GameParticles.SpawnExtent(wide);
        _out.WriteLine($"seagulls: {2 * w0:F3} x {2 * h0:F3} units -> {2 * w1:F3} x {2 * h1:F3}");
        Assert.Equal(w0 * 3, w1, 6);
        Assert.Equal(h0 * 0.5, h1, 6);

        // The rain: its line twice as wide; its height on the screen none, before and after - the Area's height goes into its
        // shape's z, which has no size, never its y, which is depth.
        var rain = GameParticleSystem.Vanilla("rainInside");
        var stretched = EffectSettingsOnSystem.Apply(rain, Def("vanilla:rain", 2, 3));
        Assert.Equal(rain.ShapeScale[0] * 2, stretched.ShapeScale[0], 6);
        Assert.Equal(rain.ShapeScale[1], stretched.ShapeScale[1], 6);
        Assert.Equal(rain.ShapeScale[2] * 3, stretched.ShapeScale[2], 6);
        var (rw0, rh0, _, _) = GameParticles.SpawnExtent(rain);
        var (rw1, rh1, _, _) = GameParticles.SpawnExtent(stretched);
        _out.WriteLine($"rain: {2 * rw0:F3} x {2 * rh0:F3} units -> {2 * rw1:F3} x {2 * rh1:F3}");
        Assert.Equal(rw0 * 2, rw1, 6);
        Assert.Equal(0, rh0, 9);
        Assert.Equal(0, rh1, 9);

        // Control: no Area, the shape as the game's.
        var plain = EffectSettingsOnSystem.Apply(rain, Def("vanilla:rain", null, null));
        Assert.Equal(rain.ShapeScale, plain.ShapeScale);
    }

    [Fact]
    public void TheAreaIsSavedWithTheEffect_AndNothingWhenItIsTheEffectsOwn()
    {
        string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "smsmodforge-area-" + System.Guid.NewGuid().ToString("N"));
        try
        {
            var pack = PackRepository.CreateEmpty("area.pack");
            var place = new PlaceDef { Key = "p", InternalName = "P", DisplayName = "P" };
            place.GameObjects.Add(new GameObjectDef { Name = "Wide", Effect = Def("vanilla:rain", 0.5f, 2) });
            place.GameObjects.Add(new GameObjectDef { Name = "Own", Effect = Def("vanilla:rain", null, null) });
            pack.Places.Add(place);
            pack.Effects.Add(new EffectDef { Key = "screen", Template = "forge:drifting", AreaWidth = 3 });
            PackRepository.Save(pack, dir);

            // As the plugin reads it: the manifest's own fields.
            var manifest = JObject.Parse(System.IO.File.ReadAllText(System.IO.Path.Combine(dir, PackRepository.ManifestFileName)));
            var effects = manifest.Descendants().OfType<JObject>().Where(o => o[FX.TemplateField] != null).ToList();
            var wide = effects.Single(o => (double?)o[FX.AreaHeightField] == 2);
            _out.WriteLine("saved: " + string.Join(" | ", effects.Select(o => o.ToString(Newtonsoft.Json.Formatting.None))));
            Assert.Equal(0.5, (double)wide[FX.AreaWidthField]!, 6);
            Assert.Equal(3, (double)effects.Single(o => (string?)o[FX.KeyField] == "screen")[FX.AreaWidthField]!, 6);
            Assert.Null(effects.Single(o => (string?)o[FX.KeyField] == "screen")[FX.AreaHeightField]);
            // Control: the effect's own area writes nothing.
            var own = effects.Single(o => o[FX.AreaHeightField] == null && (string?)o[FX.TemplateField] == "vanilla:rain");
            Assert.Null(own[FX.AreaWidthField]);

            // And read back as saved.
            var back = PackRepository.Load(dir);
            var objects = back.Places.Single().GameObjects;
            Assert.Equal(0.5f, objects.Single(o => o.Name == "Wide").Effect!.AreaWidth);
            Assert.Equal(2f, objects.Single(o => o.Name == "Wide").Effect!.AreaHeight);
            Assert.Null(objects.Single(o => o.Name == "Own").Effect!.AreaWidth);
            Assert.Equal(3f, back.Effects.Single().AreaWidth);
        }
        finally { try { System.IO.Directory.Delete(dir, true); } catch (System.IO.IOException) { } catch (System.UnauthorizedAccessException) { } }
    }

    [Fact]
    public void TheParticlesStartAsWideAsTheAreaSays()
    {
        // The rain falls straight down: how far across its drops are is how wide it starts them.
        var rain = GameParticleSystem.Vanilla("rainInside");
        static (double Across, double Up, int N) Spread(GameParticleSystem s)
        {
            var list = new List<GameParticle>();
            GameParticles.At(s, 6, 11, list);
            return (list.Max(p => p.X) - list.Min(p => p.X), list.Max(p => p.Y) - list.Min(p => p.Y), list.Count);
        }
        var own = Spread(rain);
        var half = Spread(EffectSettingsOnSystem.Apply(rain, Def("vanilla:rain", 0.5f, null)));
        var taller = Spread(EffectSettingsOnSystem.Apply(rain, Def("vanilla:rain", null, 3)));
        _out.WriteLine($"own {own.Across:F2} across, {own.Up:F2} up ({own.N} drops); half as wide {half.Across:F2} across, {half.Up:F2} up; "
                       + $"three times as tall {taller.Across:F2} across, {taller.Up:F2} up");
        Assert.True(own.N > 100, "control: the rain has too few drops to measure");
        Assert.InRange(half.Across / own.Across, 0.45, 0.55);
        Assert.InRange(half.Up / own.Up, 0.95, 1.05);
        // Its height on the screen is none: three times none.
        Assert.InRange(taller.Across / own.Across, 0.95, 1.05);
        Assert.InRange(taller.Up / own.Up, 0.95, 1.05);
    }
}
