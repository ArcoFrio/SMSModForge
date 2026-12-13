using System.Collections.Generic;
using System.Linq;
using SMSModForge.Model;
using SMSModForge.Rendering;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// An effect's settings on one of the game's particle systems, as the plugin puts them on the game's copy
/// (EffectRuntime.Adjust): measured on the system that comes out, each with the system it came from as the control
/// (it is shared and cached, and must never change).
/// </summary>
public sealed class EffectSettingsOnSystemTests
{
    private readonly ITestOutputHelper _out;
    public EffectSettingsOnSystemTests(ITestOutputHelper o) => _out = o;

    private static GameParticleSystem Seagulls => GameParticleSystem.Vanilla("seagulls");

    private static EffectDef Def(System.Action<EffectDef>? set = null)
    {
        var d = EffectDef.ForAPlace("vanilla:seagulls");
        set?.Invoke(d);
        return d;
    }

    private static List<GameParticle> At(GameParticleSystem s, double t)
    {
        var list = new List<GameParticle>();
        GameParticles.At(s, t, 7, list);
        return list;
    }

    [Fact]
    public void NoSettingsIsTheSameSystem_AndTheOneGivenIsNeverChanged()
    {
        var s = Seagulls;
        string before = s.Description.ToString();
        var plain = EffectSettingsOnSystem.Apply(s, Def());
        var heavy = EffectSettingsOnSystem.Apply(s, Def(d => { d.Amount = 3; d.Size = 2; d.Speed = 2; d.Lifetime = 2; d.Gravity = 1; d.Scale = 2; d.Color = "#FF0000"; }));
        Assert.NotSame(s, plain);
        Assert.NotSame(s, heavy);
        Assert.Equal(before, s.Description.ToString());
        Assert.Equal(s.Size.Constant, Seagulls.Size.Constant);
        // No setting: the same birds at the same moment, number for number.
        var a = At(s, 12.5); var b = At(plain, 12.5);
        Assert.NotEmpty(a);
        Assert.Equal(a, b);
        // Control: settings change them.
        Assert.NotEqual(a, At(heavy, 12.5));
    }

    [Fact]
    public void EachSettingLandsWhereThePluginPutsIt()
    {
        var s = Seagulls;
        // Amount (EffectRuntime.Adjust): times as many - the rate, the cap; the bursts' counts are none here. A rate random between
        // two constants has both doubled, as the game's copy reads back since the plugin's fix (S32): the seagulls' 2..1 is 4..2.
        var amount = EffectSettingsOnSystem.Apply(s, Def(d => d.Amount = 2));
        Assert.Equal("TwoConstants", s.Rate.Mode);
        Assert.Equal(s.Rate.Min * 2, amount.Rate.Min, 6);
        Assert.Equal(s.Rate.Max * 2, amount.Rate.Max, 6);
        Assert.Equal((int)System.Math.Ceiling(s.MaxParticles * 2.0), amount.MaxParticles);
        // Size (463): the start size.
        Assert.Equal(s.Size.Constant * 1.5, EffectSettingsOnSystem.Apply(s, Def(d => d.Size = 1.5f)).Size.Constant, 6);
        // Speed (467-471): the start speed and the velocity over lifetime's x and y.
        var speed = EffectSettingsOnSystem.Apply(s, Def(d => d.Speed = 3));
        Assert.Equal(s.Speed.Constant * 3, speed.Speed.Constant, 6);
        Assert.Equal(s.VelX!.Constant * 3, speed.VelX!.Constant, 6);
        Assert.Equal(s.VelY!.Constant * 3, speed.VelY!.Constant, 6);
        // Lifetime (473).
        Assert.Equal(s.Lifetime.Constant * 0.5, EffectSettingsOnSystem.Apply(s, Def(d => d.Lifetime = 0.5f)).Lifetime.Constant, 6);
        // Size, Speed and Lifetime on curves random between two constants: both constants, as the plugin now scales them (S33:
        // through Unity's multiplier only the upper one moved). Control: the same curves untouched without the settings.
        var pair = (Newtonsoft.Json.Linq.JObject)s.Description.DeepClone();
        foreach (var (field, lo, hi) in new[] { ("startSize", 0.2, 0.6), ("startSpeed", -1.0, 3.0), ("startLifetime", 2.0, 4.0), ("gravityModifier", 0.2, 2.0) })
            pair["main"]![field] = new Newtonsoft.Json.Linq.JObject { ["mode"] = "TwoConstants", ["constantMin"] = lo, ["constantMax"] = hi };
        var paired = GameParticleSystem.From(pair);
        var doubled = EffectSettingsOnSystem.Apply(paired, Def(d => { d.Size = 2; d.Speed = 2; d.Lifetime = 2; d.Gravity = 0.7f; }));
        Assert.Equal((0.4, 1.2), (doubled.Size.Min, doubled.Size.Max));
        Assert.Equal((-2.0, 6.0), (doubled.Speed.Min, doubled.Speed.Max));
        Assert.Equal((4.0, 8.0), (doubled.Lifetime.Min, doubled.Lifetime.Max));
        // Gravity sets every particle's modifier (the rain's drops, 0.2..2, read back as 0.7..0.7 in the game: S33).
        Assert.Equal(0.7, doubled.GravityModifier.Min, 6);
        Assert.Equal(0.7, doubled.GravityModifier.Max, 6);
        var untouched = EffectSettingsOnSystem.Apply(paired, Def());
        Assert.Equal((0.2, 0.6), (untouched.Size.Min, untouched.Size.Max));
        Assert.Equal((0.2, 2.0), (untouched.GravityModifier.Min, untouched.GravityModifier.Max));
        // Gravity (474): set, not multiplied - only when the effect sets one.
        Assert.Equal(s.GravityModifier.Constant, EffectSettingsOnSystem.Apply(s, Def()).GravityModifier.Constant);
        Assert.Equal(0.7, EffectSettingsOnSystem.Apply(s, Def(d => d.Gravity = 0.7f)).GravityModifier.Constant, 6);
        // Colour (475, Tinted): the start colour times the tint, alpha too.
        var tinted = EffectSettingsOnSystem.Apply(s, Def(d => d.Color = "#FF804080")).StartColour;
        var from = Seagulls.StartColour;
        Assert.Equal(from.Max[3] * 0x80 / 255.0, tinted.Max[3], 3);
        var white = EffectSettingsOnSystem.Apply(s, Def(d => d.Color = "#FFFFFFFF")).StartColour;
        Assert.Equal(from.Max[3], white.Max[3], 3);
        // Scale (CopyGames): the system's own scale - and only that for this Local system, whose own scale sizes it already
        // (the plugin multiplied its start size as well until S30 measured Scale 2 drawing the seagulls four times as big).
        var scaled = EffectSettingsOnSystem.Apply(s, Def(d => d.Scale = 2));
        Assert.Equal(s.ScaleX * 2, scaled.ScaleX, 6);
        Assert.Equal(s.ScaleY * 2, scaled.ScaleY, 6);
        Assert.Equal("Local", s.ScalingMode);
        Assert.Equal(s.Size.Constant, scaled.Size.Constant, 6);
        // Control: a Shape system's own scale sizes only its shape, so its start size takes the Scale.
        var shape = (Newtonsoft.Json.Linq.JObject)s.Description.DeepClone();
        shape["main"]!["scalingMode"] = "Shape";
        var shapeScaled = EffectSettingsOnSystem.Apply(GameParticleSystem.From(shape), Def(d => d.Scale = 2));
        Assert.Equal(s.Size.Constant * 2, shapeScaled.Size.Constant, 6);
        // Texture (486-506): a picture of the game's by name replaces the sheet: one picture, no sheet animation.
        Assert.NotNull(s.Sheet);
        var pic = EffectSettingsOnSystem.Apply(s, Def(d => d.GameTexture = "fx_glow1"));
        Assert.NotNull(pic.Texture);
        Assert.NotSame(s.Texture, pic.Texture);
        Assert.Null(pic.Sheet);
        Assert.Equal(1, pic.TilesX);
        _out.WriteLine("every setting landed");
    }

    /// <summary>
    /// Scale on a Local system that is a CHILD of the object the plugin copies - the inside rain's drops, under Rain_Core, which
    /// `vanilla:rain` copies - goes on its start size (EffectRuntime.Adjust 490: every system but a Hierarchy one and the copy's
    /// own Local system, <c>scaledByItsOwn</c>), and not on where its particles are: it ignores the scale of the copy it is
    /// under. Measured on the particles. Control: the copy's own Local system (the seagulls) takes it on its own scale, so its
    /// birds grow AND spread, their start size unchanged.
    /// </summary>
    [Fact]
    public void ALocalChildTakesTheScaleOnItsStartSize()
    {
        var drops = GameParticleSystem.Vanilla("rainInsideDrops");
        Assert.Equal("Local", drops.ScalingMode);
        var rain = EffectDef.ForAPlace("vanilla:rain");
        rain.Scale = 2;
        var child = EffectSettingsOnSystem.Apply(drops, rain);
        Assert.Equal(drops.Size.Constant * 2, child.Size.Constant, 6);       // its start size takes the Scale
        Assert.Equal(drops.ScaleX, child.ScaleX, 6);                         // its own scale does not
        var a = At(drops, 6.5); var b = At(child, 6.5);
        Assert.Equal(a.Count, b.Count);
        for (int i = 0; i < a.Count; i++)
        {
            Assert.Equal(a[i].Width * 2, b[i].Width, 9);   // twice the size...
            Assert.Equal(a[i].X, b[i].X, 9);               // ...where they were
        }
        // Control: the copy's own Local system.
        var own = EffectSettingsOnSystem.Apply(Seagulls, Def(d => d.Scale = 2));
        Assert.Equal(Seagulls.Size.Constant, own.Size.Constant, 6);
        Assert.Equal(Seagulls.ScaleX * 2, own.ScaleX, 6);
        var g = At(Seagulls, 12.5); var h = At(own, 12.5);
        for (int i = 0; i < g.Count; i++) Assert.Equal(g[i].X * 2, h[i].X, 9);
        _out.WriteLine($"drops {drops.Size.Constant} -> {child.Size.Constant}; seagulls' own scale {Seagulls.ScaleX} -> {own.ScaleX}");
    }

    [Fact]
    public void SizeMakesTheBirdsBiggerBySizeAndNothingElse()
    {
        var s = Seagulls;
        var one = At(s, 12.5);
        var two = At(EffectSettingsOnSystem.Apply(s, Def(d => d.Size = 2)), 12.5);
        Assert.Equal(one.Count, two.Count);
        for (int i = 0; i < one.Count; i++)
        {
            Assert.Equal(one[i].Width * 2, two[i].Width, 6);
            Assert.Equal(one[i].X, two[i].X, 6);   // where they are does not change
        }
    }
}
