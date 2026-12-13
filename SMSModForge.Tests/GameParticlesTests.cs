using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using SMSModForge.Rendering;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// The player for the game's particle systems (GameParticles): what is out at a moment, worked out from the time alone.
/// Each test builds the one description it needs. Particles are told apart by their birth: a system that emits one
/// every four seconds and lives four seconds has exactly one out, whose age is known.
/// </summary>
public sealed partial class GameParticlesTests
{
    private readonly Xunit.Abstractions.ITestOutputHelper _out;
    public GameParticlesTests(Xunit.Abstractions.ITestOutputHelper output) => _out = output;

    private static string Curve(double v) => "{\"mode\":\"Constant\",\"constant\":" + F(v) + ",\"multiplier\":1}";

    private static string F(double v) => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

    private static string Linear01() =>
        "{\"mode\":\"Curve\",\"multiplier\":1,\"keys\":[[0,0,1,1],[1,1,1,1]]}";

    /// <summary>A description: rate per second, lifetime, speed, gravity modifier, an Edge shape pointing +x
    /// (rotated -90 about z, since the edge emits along its +y), and any extra module json.</summary>
    private static JObject Describe(double rate = 0.25, double life = 4, double speed = 0, double gravityMod = 0,
        string modules = "", string colour = "{\"mode\":\"Color\",\"colorMin\":[1,1,1,1],\"colorMax\":[1,1,1,1]}",
        string main = "")
    {
        string json = "{\"gravity\":[0,-9.81,0],"
            + "\"main\":{\"duration\":5,\"loop\":true,\"prewarm\":false,\"startDelay\":" + Curve(0) + ",\"startLifetime\":" + Curve(life)
            + ",\"startSpeed\":" + Curve(speed) + ",\"startSize\":" + Curve(1) + ",\"startRotation\":" + Curve(0)
            + ",\"startColor\":" + colour + ",\"gravityModifier\":" + Curve(gravityMod)
            + ",\"simulationSpeed\":1,\"scalingMode\":\"Local\",\"maxParticles\":1000" + main + "},"
            + "\"emission\":{\"enabled\":true,\"rateOverTime\":" + Curve(rate) + ",\"bursts\":[]},"
            + "\"shape\":{\"enabled\":true,\"shapeType\":\"Edge\",\"radius\":1,\"rotation\":[0,0,-90],\"scale\":[1,1,1],\"position\":[0,0,0],\"arc\":360,\"radiusThickness\":1},"
            + "\"modules\":{" + modules + "},"
            + "\"renderer\":{\"sortingLayer\":\"Default\",\"sortingOrder\":0,\"material\":{\"flat\":true,\"blend\":\"alpha\"}},"
            + "\"transform\":{\"localScale\":[1,1,1]}}";
        return JObject.Parse(json);
    }

    private static List<GameParticle> At(JObject d, double t, uint seed = 1)
    {
        var list = new List<GameParticle>();
        GameParticles.At(GameParticleSystem.From(d), t, seed, list);
        return list;
    }


    /// <summary>Sets a value in a description by its path ("main.maxParticles"); the description is returned for chaining.</summary>
    private static JObject Set(JObject d, string path, object value)
    {
        var token = d.SelectToken(path) ?? throw new InvalidOperationException("no " + path);
        token.Replace(JToken.FromObject(value));
        return d;
    }

    private static JObject Bursts(JObject d, string bursts)
    {
        d["emission"]!["bursts"] = JArray.Parse(bursts);
        return d;
    }

    private static string Burst(double time, int count, int cycles = 1, double interval = 0.01)
        => "{\"time\":" + F(time) + ",\"count\":" + Curve(count) + ",\"cycleCount\":" + cycles + ",\"repeatInterval\":" + F(interval) + ",\"probability\":1}";

    private const string FadeOut = "\"colorOverLifetime\":{\"enabled\":true,\"color\":{\"mode\":\"Gradient\",\"keys\":{\"blend\":\"Blend\","
        + "\"color\":[[0,1,1,1],[1,1,1,1]],\"alpha\":[[0,1],[1,0]]}}}";

    [Fact]
    public void ARateOfTwoForFiveSecondsHasTenOut()
    {
        var s = GameParticleSystem.From(Describe(rate: 2, life: 5));
        var into = new List<GameParticle>();
        Assert.Equal(10, GameParticles.At(s, 20, 1, into));
        Assert.Equal(10, into.Count);
        // control: a rate of three is fifteen, not ten
        Assert.Equal(15, At(Describe(rate: 3, life: 5), 20).Count);
    }

    [Fact]
    public void TheSameMomentIsTheSamePicture()
    {
        var d = Describe(rate: 2, life: 5, speed: 1);
        var a = At(d, 7.3);
        var b = At(d, 7.3);
        Assert.NotEmpty(a);
        Assert.Equal(a, b);
        Assert.NotEqual(a, At(d, 7.3, seed: 2));   // control: another seed is another picture
    }

    [Fact]
    public void AParticleMovesAtItsStartSpeedAlongItsShape()
    {
        var born = At(Describe(speed: 1), 8);       // the one particle, aged 0
        var later = At(Describe(speed: 1), 10);     // the same one, aged 2
        Assert.Single(born);
        Assert.Single(later);
        Assert.Equal(born[0].X + 2, later[0].X, 9);
        Assert.Equal(born[0].Y, later[0].Y, 9);
        // control: at speed 3 the same two seconds are six units
        var fast = At(Describe(speed: 3), 10);
        Assert.Equal(born[0].X + 6, fast[0].X, 9);
    }

    [Fact]
    public void GravityPullsItDown()
    {
        // the description's gravity is read, not assumed: -4 here, then the game's -9.81
        var four = Set(Describe(speed: 1, gravityMod: 1), "gravity[1]", -4.0);
        var flat = At(Describe(speed: 1, gravityMod: 0), 9);
        var with = At(four, 9);
        Assert.Single(with);
        Assert.Equal(flat[0].X, with[0].X, 9);
        Assert.Equal(flat[0].Y - 2.0, with[0].Y, 9);
        var game = At(Describe(speed: 1, gravityMod: 1), 9);
        Assert.Equal(flat[0].Y - 4.905, game[0].Y, 9);
    }

    [Fact]
    public void TheSheetFrameFollowsFrameOverTime()
    {
        string sheet = "\"textureSheetAnimation\":{\"enabled\":true,\"mode\":\"Grid\",\"numTilesX\":4,\"numTilesY\":1,\"animation\":\"WholeSheet\","
            + "\"frameOverTime\":" + Linear01() + ",\"startFrame\":" + Curve(0) + ",\"cycleCount\":1}";
        var d = Describe(modules: sheet);
        var s = GameParticleSystem.From(d);
        Assert.Equal(4, s.TilesX);
        Assert.Equal(1, s.TilesY);
        var p = At(d, 10.4);               // born at 8: 0.6 of its four seconds
        Assert.Single(p);
        Assert.Equal(2, p[0].Frame);
        Assert.Equal(0, At(d, 8.1)[0].Frame);   // control: early in its life it is still the first frame
    }

    [Fact]
    public void ColourOverLifeFades()
    {
        var d = Describe(modules: FadeOut);
        var p = At(d, 10);                 // born at 8: half of its life
        Assert.Single(p);
        Assert.Equal(0.5f, p[0].A, 4);
        // times the start colour
        var half = Describe(modules: FadeOut, colour: "{\"mode\":\"Color\",\"colorMin\":[1,1,1,0.5],\"colorMax\":[1,1,1,0.5]}");
        Assert.Equal(0.25f, At(half, 10)[0].A, 4);
        Assert.Equal(1f, At(d, 8)[0].A, 4);   // control: newly born is opaque
    }

    [Fact]
    public void TheSeagullsReadEveryModuleTheyEnable()
    {
        Assert.Empty(GameParticleSystem.Vanilla("seagulls").UnreadModules);
        var d = Describe(modules: "\"collision\":{\"enabled\":true}");
        Assert.Equal(new[] { "collision" }, GameParticleSystem.From(d).UnreadModules.ToArray());
        // controls: a disabled module is not named; the modules not read yet are named when on (the weather's trails and
        // size over lifetime are read since Task 7; a trail as a ribbon through the particles is not)
        Assert.Empty(GameParticleSystem.From(Describe(modules: "\"collision\":{\"enabled\":false}")).UnreadModules);
        Assert.Equal(new[] { "subEmitters" },
            GameParticleSystem.From(Describe(modules: "\"subEmitters\":{\"enabled\":true}")).UnreadModules.ToArray());
        Assert.Equal(new[] { "trails:Ribbon" },
            GameParticleSystem.From(Describe(modules: "\"trails\":{\"enabled\":true,\"mode\":\"Ribbon\"}")).UnreadModules.ToArray());
        // read since 2.0.0, for the FX tab's list of the game's effects
        Assert.Empty(GameParticleSystem.From(Describe(modules: "\"rotationOverLifetime\":{\"enabled\":true}")).UnreadModules);
        Assert.Equal(new[] { "lights" }, GameParticleSystem.From(Describe(modules: "\"lights\":{\"enabled\":true}")).UnreadModules.ToArray());
        // a shape or render mode it does not draw is named through the same list
        Assert.Equal(new[] { "shape:Donut" }, GameParticleSystem.From(Set(Describe(), "shape.shapeType", "Donut")).UnreadModules.ToArray());
        var mesh = Describe();
        mesh["renderer"]!["renderMode"] = "Mesh";
        Assert.Equal(new[] { "renderMode:Mesh" }, GameParticleSystem.From(mesh).UnreadModules.ToArray());
        var billboard = Describe();
        billboard["renderer"]!["renderMode"] = "Billboard";
        Assert.Empty(GameParticleSystem.From(billboard).UnreadModules);
        // and the seagulls' own picture is there
        Assert.NotNull(GameParticleSystem.Vanilla("seagulls").Texture);
        Assert.Equal(ParticleBlend.Multiply, GameParticleSystem.Vanilla("seagulls").Blend);
    }

    [Fact]
    public void AnHourInIsStillTheGamesRate()
    {
        // the seagulls' shape of it: a rate between 2 and 1, run at 0.6, prewarmed. Twenty seconds is twelve of the
        // system's: eighteen births exactly, so the same phase, and the same count at every hour.
        var d = Describe(life: 5);
        d["emission"]!["rateOverTime"] = JObject.Parse("{\"mode\":\"TwoConstants\",\"constant\":1,\"constantMin\":2,\"constantMax\":1,\"multiplier\":1}");
        Set(d, "main.simulationSpeed", 0.6);
        Set(d, "main.prewarm", true);
        Assert.Equal(7, At(d, 0.1).Count);
        Assert.Equal(7, At(d, 3600.1).Count);
        Assert.Equal(7, At(d, 3620.1).Count);
        // control: a faster rate has more out at the same moments
        d["emission"]!["rateOverTime"] = JObject.Parse("{\"mode\":\"Constant\",\"constant\":2.5,\"multiplier\":1}");
        Assert.Equal(12, At(d, 3600.1).Count);
        Assert.Equal(At(d, 0.1).Count, At(d, 3600.1).Count);
        // and the plain case of the brief
        var plain = Describe(rate: 2, life: 5);
        Assert.Equal(10, At(plain, 3600).Count);
        Assert.Equal(10, At(plain, 3620).Count);
    }

    [Fact]
    public void TheSeagullsHaveTheirBirdsOutAtTheStart()
    {
        var s = GameParticleSystem.Vanilla("seagulls");
        var into = new List<GameParticle>();
        Assert.Equal(7, GameParticles.At(s, 0.1, 1, into));   // prewarmed: a full cycle in, rate 1.5, lives of 5
        // control: the same system without prewarm has only the first bird at that moment
        var raw = JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "VanillaAmbience", "systems.json")));
        var plain = (JObject)raw["seagulls"]!.DeepClone();
        Set(plain, "main.prewarm", false);
        Assert.Equal(1, At(plain, 0.1).Count);
    }

    [Fact]
    public void TheSystemsOwnScaleIsInThePositionsAndSizes()
    {
        var one = At(Describe(), 9);
        var local = At(Set(Describe(), "transform.localScale", new[] { 0.9113923, 0.9113923, 0.9113923 }), 9);
        var hier = At(Set(Set(Describe(), "transform.localScale", new[] { 0.9113923, 0.9113923, 0.9113923 }), "main.scalingMode", "Hierarchy"), 9);
        var shape = At(Set(Set(Describe(), "transform.localScale", new[] { 0.9113923, 0.9113923, 0.9113923 }), "main.scalingMode", "Shape"), 9);
        Assert.Equal(1.0, one[0].Width, 9);
        Assert.Equal(0.9113923, local[0].Width, 9);
        Assert.Equal(0.9113923, local[0].Height, 9);
        Assert.Equal(one[0].X * 0.9113923, local[0].X, 9);
        Assert.Equal(local, hier);
        // control: Shape scales the emitter's shape only, so the size is the system's own
        Assert.Equal(1.0, shape[0].Width, 9);
        Assert.Equal(one[0].X * 0.9113923, shape[0].X, 9);
    }

    [Fact]
    public void TheTextureAndLevelPlaceFollowTheDescription()
    {
        Assert.Null(GameParticleSystem.From(Describe()).Texture);   // a flat material has no picture
        var proc = Describe();
        proc["renderer"]!["material"] = JObject.Parse("{\"procedural\":true,\"blend\":\"additive\"}");
        Assert.Null(GameParticleSystem.From(proc).Texture);
        Assert.Equal(ParticleBlend.Additive, GameParticleSystem.From(proc).Blend);
        Assert.NotNull(GameParticleSystem.Vanilla("seagulls").Texture);   // control: a textured one has it

        Assert.Equal((0.0, 0.0, 1.0, 1.0), GameParticleSystem.From(Describe()).LevelLocal);
        var placed = Describe();
        placed["transform"]!["levelLocal"] = JObject.Parse("{\"position\":[1.09,6.9,0],\"scale\":[0.9113923,0.8,1]}");
        Assert.Equal((1.09, 6.9, 0.9113923, 0.8), GameParticleSystem.From(placed).LevelLocal);
        var sg = GameParticleSystem.Vanilla("seagulls").LevelLocal;
        Assert.Equal(1.09, sg.X, 6);
        Assert.Equal(6.9, sg.Y, 6);
    }

    [Fact]
    public void AStartDelayHoldsBackTheFirstBirthUnlessPrewarmed()
    {
        var d = Set(Describe(), "main.startDelay.constant", 3.0);
        Assert.Empty(At(d, 2.9));
        Assert.Single(At(d, 3.0));           // control: born at the delay
        // prewarm ignores the delay (Unity greys it out): the system is already a cycle in
        var duration5 = Set(Set(Describe(rate: 2, life: 5), "main.startDelay.constant", 3.0), "main.prewarm", true);
        Assert.Equal(10, At(duration5, 0).Count);
        Assert.Equal(1, At(Describe(rate: 2, life: 5), 0).Count);          // control: no prewarm, one bird
        Assert.Empty(At(Set(Set(Describe(rate: 2, life: 5), "main.startDelay.constant", 3.0), "main.prewarm", false), 0));
    }

    [Fact]
    public void PrewarmIsOneDurationNotEnoughToFillTheLives()
    {
        // duration 2, lives of 5, rate 2: a cycle in has the births of two seconds (five, all alive)
        var d = Set(Set(Describe(rate: 2, life: 5), "main.duration", 2.0), "main.prewarm", true);
        Assert.Equal(5, At(d, 0).Count);
        // control: six seconds in, with no prewarm, is the full ten
        Assert.Equal(10, At(Set(Describe(rate: 2, life: 5), "main.duration", 2.0), 6).Count);
    }

    [Fact]
    public void TheSimulationSpeedScalesTime()
    {
        string fade = FadeOut;
        var fast = Set(Describe(modules: fade), "main.simulationSpeed", 2.0);
        Assert.Equal(0.5f, At(fast, 5)[0].A, 4);                // ten seconds of it: born at 8, aged 2 of 4
        Assert.Equal(0.75f, At(Describe(modules: fade), 5)[0].A, 4);   // control: at speed 1, aged 1
    }

    [Fact]
    public void TheCapRefusesAtBirthAndNeverAddsAParticleMidLife()
    {
        // rate 10, lives of 1, room for 5: births 0.0-0.4 are taken, 0.5-0.9 refused
        var capped = Set(Describe(rate: 10, life: 1, modules: FadeOut), "main.maxParticles", 5);
        var before = At(capped, 0.95).Select(p => Math.Round(p.A, 2)).OrderBy(a => a).ToArray();
        Assert.Equal(new[] { 0.05, 0.15, 0.25, 0.35, 0.45 }, before);
        // at 1.05 particle 0.0 has died and 1.0 is born; 0.5 does NOT appear at age 0.55
        var after = At(capped, 1.05).Select(p => Math.Round(p.A, 2)).OrderBy(a => a).ToArray();
        Assert.Equal(new[] { 0.05, 0.15, 0.25, 0.35, 0.95 }, after);
        // control: with room for all, the particle 0.5 is out at 1.05 (age 0.55, A 0.45)
        var open = At(Set(Describe(rate: 10, life: 1, modules: FadeOut), "main.maxParticles", 100), 1.05);
        Assert.Contains(open, p => Math.Abs(p.A - 0.45) < 1e-3);
        Assert.Equal(10, open.Count);
    }

    [Fact]
    public void ABurstGivesItsCountAtItsTime()
    {
        string one = "[" + Burst(1, 3) + "]";
        var d = Set(Bursts(Describe(rate: 0), one), "main.startLifetime.constant", 4.0);
        Assert.Equal(3, At(d, 1.5).Count);
        Assert.Empty(At(d, 0.5));                 // control: before it
        Assert.Equal(3, At(d, 6.5).Count);        // the loop's next cycle fires it again (born at 6)
        Assert.Empty(At(d, 5.5));                 // control: a cycle's quiet part (the first burst is dead, the next not yet)
    }

    [Fact]
    public void ACycleCountOfZeroRepeatsForEver()
    {
        // every second inside the five-second cycle: 1, 2, 3, 4; each lives half a second
        var d = Set(Bursts(Describe(rate: 0, life: 0.5), "[" + Burst(1, 1, cycles: 0, interval: 1) + "]"), "main.duration", 5.0);
        Assert.Single(At(d, 2.25));
        Assert.Single(At(d, 4.25));
        Assert.Empty(At(d, 4.75));
        // control: a cycle count of one fires once
        var once = Bursts(Describe(rate: 0, life: 0.5), "[" + Burst(1, 1, cycles: 1, interval: 1) + "]");
        Assert.Empty(At(once, 2.25));
        Assert.Single(At(once, 1.25));
    }

    [Fact]
    public void ABurstOfThreeHundredIsThreeHundredDistinctParticles()
    {
        var d = Bursts(Describe(rate: 0, life: 4), "[" + Burst(1, 300) + "]");
        var p = At(d, 1.5);
        Assert.Equal(300, p.Count);
        Assert.Equal(300, p.Select(q => q.X).Distinct().Count());
        // control: a burst of 30 has 30
        Assert.Equal(30, At(Bursts(Describe(rate: 0, life: 4), "[" + Burst(1, 30) + "]"), 1.5).Count);
    }

    /// <summary>Walks a system through t0..t1 in order and returns how old the youngest-looking new particle was at each step's
    /// end, for every particle that was not there at the step before: a refused particle that appears mid-life is old.
    /// A particle is told by its birth (t - age), age read off the fade (alpha 1 - age for a life of 1).</summary>
    private static double OldestNewcomer(JObject d, double t0, double t1, double step, out int mostOut)
    {
        var s = GameParticleSystem.From(d);
        var into = new List<GameParticle>();
        var before = new HashSet<long>();
        double oldest = 0;
        mostOut = 0;
        for (int i = 0; t0 + i * step <= t1 + 1e-9; i++)
        {
            double t = t0 + i * step;
            GameParticles.At(s, t, 1, into);
            mostOut = Math.Max(mostOut, into.Count);
            var now = new HashSet<long>();
            foreach (var p in into)
            {
                double age = 1 - p.A;
                now.Add((long)Math.Round((t - age) * 10000));
                if (i > 0 && !before.Contains((long)Math.Round((t - age) * 10000))) oldest = Math.Max(oldest, age);
            }
            before = now;
        }
        return oldest;
    }

    [Fact]
    public void ACappedSystemNeverShowsAParticleMidLifeAfterManyLifetimes()
    {
        var capped = Set(Describe(rate: 10, life: 1, modules: FadeOut), "main.maxParticles", 5);
        double oldest = OldestNewcomer(capped, 9.0, 11.0, 0.01, out int most);
        Assert.True(oldest <= 0.0101, "a refused particle appeared at age " + oldest);
        Assert.Equal(5, most);
        // control: with room for all, ten are out and none appears mid-life either
        var open = Set(Describe(rate: 10, life: 1, modules: FadeOut), "main.maxParticles", 100);
        Assert.True(OldestNewcomer(open, 9.0, 11.0, 0.01, out int openMost) <= 0.0101);
        Assert.InRange(openMost, 10, 11);
    }

    [Fact]
    public void AskingForAnEarlierMomentGivesTheSameAsAskingFresh()
    {
        var d = Set(Describe(rate: 10, life: 1, speed: 1, modules: FadeOut), "main.maxParticles", 5);
        var played = GameParticleSystem.From(d);
        var scratch = new List<GameParticle>();
        GameParticles.At(played, 20, 1, scratch);
        var back = new List<GameParticle>();
        GameParticles.At(played, 10.5, 1, back);
        var fresh = new List<GameParticle>();
        GameParticles.At(GameParticleSystem.From(d), 10.5, 1, fresh);
        Assert.NotEmpty(fresh);
        Assert.Equal(fresh, back);
        // control: another moment is another picture
        Assert.NotEqual(fresh, scratch);
    }

    [Fact]
    public void AReplayFromTheStartIsCheapAndTheNextFrameIsCheaper()
    {
        var s = GameParticleSystem.From(Set(Describe(rate: 10, life: 1, modules: FadeOut), "main.maxParticles", 5));
        var into = new List<GameParticle>();
        GameParticles.At(s, 0, 1, into);   // JIT and the first particles
        var watch = System.Diagnostics.Stopwatch.StartNew();
        GameParticles.At(s, 3600, 1, into);   // about 36000 births replayed
        double first = watch.Elapsed.TotalMilliseconds;
        watch.Restart();
        GameParticles.At(s, 3600.016, 1, into);
        double next = watch.Elapsed.TotalMilliseconds;
        Assert.True(first < 500, "the replay took " + first + " ms");
        Assert.True(next < 50, "the next frame took " + next + " ms");
        Assert.Equal(5, into.Count);
    }

    [Fact]
    public void TheShapesItDoesNotDrawAreNamed()
    {
        foreach (string shape in new[] { "ConeVolume", "Donut", "BoxShell", "BoxEdge" })
            Assert.Equal(new[] { "shape:" + shape }, GameParticleSystem.From(Set(Describe(), "shape.shapeType", shape)).UnreadModules.ToArray());
        foreach (string shape in new[] { "Sphere", "Hemisphere", "Cone", "Circle", "Edge", "Rectangle", "Box" })
            Assert.Empty(GameParticleSystem.From(Set(Describe(), "shape.shapeType", shape)).UnreadModules);
    }

    /// <summary>
    /// The seagulls are aligned to their direction, and Unity draws such a billboard as a card turned in 3D to face back along
    /// the way it set out (measured on every bird the game drew, S28, after 1.10.1): its right edge stays level, a bird going
    /// across the screen is a narrow sliver, one seen from behind is mirrored - about half of them, their directions being
    /// all round. Measured on the quads the player gives (what the drawers draw). Control: the same birds not aligned are
    /// flat squares turned in the screen's plane - none mirrored, as wide as they are high.
    /// </summary>
    [Fact]
    public void AnAlignedBirdIsACardTurnedIn3D()
    {
        var seagulls = GameParticleSystem.Vanilla("seagulls");
        Assert.True(seagulls.AlignToDirection);
        var flat = (JObject)seagulls.Description.DeepClone();
        flat["shape"]!["alignToDirection"] = false;
        (int Mirrored, int Level, double Narrow, int N) Quads(GameParticleSystem s)
        {
            var into = new List<GameParticle>();
            int mirrored = 0, level = 0, n = 0; double narrow = 0;
            for (int k = 0; k < 200; k++)
            {
                GameParticles.At(s, 3 + k * 0.37, 9, into);
                foreach (var p in into)
                {
                    n++;
                    if (p.RightX * p.UpY - p.RightY * p.UpX < 0) mirrored++;
                    if (Math.Abs(p.RightY) < 1e-12) level++;
                    narrow += Math.Sqrt(p.RightX * p.RightX + p.RightY * p.RightY) / Math.Sqrt(p.UpX * p.UpX + p.UpY * p.UpY);
                }
            }
            return (mirrored, level, narrow / n, n);
        }
        var card = Quads(seagulls);
        var square = Quads(GameParticleSystem.From(flat));
        Assert.True(card.N > 500, "too few birds to tell: " + card.N);
        Assert.InRange((double)card.Mirrored / card.N, 0.3, 0.7);
        Assert.Equal(card.N, card.Level);
        Assert.True(card.Narrow < 0.85, $"aligned birds are {card.Narrow:0.00} as wide as high on average - not turned in 3D");
        // Control: not aligned, flat squares.
        Assert.Equal(0, square.Mirrored);
        Assert.Equal(1.0, square.Narrow, 6);
    }

    // ── The weather's modules (Task 7) ──────────────────────────────────

    /// <summary>The weather systems of the game, each Inside and Outside form (systems.json).</summary>
    public static readonly TheoryData<string> WeatherIds = new()
    {
        "rainOutside", "rainInside", "rainInsideDrops", "snowOutside", "windOutside", "snowInside", "windInside",
        // The FX tab's game snow (the driving scene's) and speed lines (the car's), measured 2026-12-01.
        "snowDriving", "windDriving", "windCar",
    };

    /// <summary>
    /// Every module a weather system enables is read: none is named unread, and each one changes what comes out when it is
    /// switched off (a module listed as read but ignored would pass the first half alone). Control: a module the player does
    /// not read is named.
    /// </summary>
    [Theory]
    [MemberData(nameof(WeatherIds))]
    public void EveryWeatherSystemReadsEveryModuleItEnables(string id)
    {
        var s = GameParticleSystem.Vanilla(id);
        Assert.Empty(s.UnreadModules);
        var mods = (JObject)s.Description["modules"]!;
        var on = mods.Properties().Where(p => (bool?)p.Value["enabled"] == true).Select(p => p.Name).ToList();
        Assert.NotEmpty(on);
        var moments = new[] { 3.0, 4.37, 6.1 };
        string Picture(GameParticleSystem sys)
        {
            var sb = new System.Text.StringBuilder();
            var into = new List<GameParticle>();
            foreach (double t in moments)
            {
                GameParticles.At(sys, t, 5, into);
                foreach (var p in into)
                {
                    sb.Append(p.X.ToString("R")).Append(',').Append(p.Y.ToString("R")).Append(',').Append(p.Width.ToString("R")).Append(',')
                      .Append(p.A.ToString("R")).Append(',').Append(p.UpY.ToString("R")).Append(',').Append(p.Trail?.Count ?? -1).Append(';');
                    if (p.Trail != null) foreach (var q in p.Trail) sb.Append(q.X.ToString("R")).Append(' ').Append(q.Y.ToString("R")).Append(' ');
                }
            }
            return sb.ToString();
        }
        string all = Picture(s);
        foreach (string m in on)
        {
            var off = (JObject)s.Description.DeepClone();
            off["modules"]![m]!["enabled"] = false;
            Assert.True(Picture(GameParticleSystem.From(off)) != all, id + ": switching " + m + " off changed nothing - it is not read");
        }
        // Control: one it does not read is named.
        var collide = (JObject)s.Description.DeepClone();
        collide["modules"]!["collision"]!["enabled"] = true;
        Assert.Contains("collision", GameParticleSystem.From(collide).UnreadModules);
    }

    private static double Len(double x, double y) => Math.Sqrt(x * x + y * y);

    /// <summary>
    /// A stretched billboard (the rain) is drawn as the game draws it - measured in the game on every drop of both rains, the
    /// quads the renderer bakes (particles-record, Task 7 fix round 1):
    /// - the picture's u (its 64-pixel fade of the rain's 64x8 picture) runs BACK along the motion from the particle, which is the
    ///   streak's head (the quad's middle half a length behind it: -0.50000 lengths, at pivot 0);
    /// - its v (the 8-pixel profile) is the streak's width, the particle's size, to the motion's right;
    /// - its length is the width times the length scale plus the speed on the screen times the speed scale;
    /// - the pivot's y moves it forward along the motion by twice itself times the size (5.00 sizes for the game's 2.5); a plain
    ///   billboard's moves it along its own up by itself times the size (the snow: 2.50).
    /// Measured on the quads the player gives and on the matrix the drawer puts the picture on (u = 0 lands on the particle).
    /// Controls: the old orientation (the length on the up edge, the quad centred on the particle) fails these; a billboard is a
    /// square on its particle.
    /// </summary>
    [Fact]
    public void AStretchedRainDropIsDrawnAsTheGameDrawsIt()
    {
        var d = Describe(speed: 3, gravityMod: 1);
        d["renderer"]!["renderMode"] = "Stretch";
        d["renderer"]!["lengthScale"] = 2.0;
        d["renderer"]!["velocityScale"] = 0.25;
        d["renderer"]!["pivot"] = new JArray(0.0, 0.0, 0.0);
        foreach (double t in new[] { 8.5, 9.7 })   // born at 8: going right, then falling - the stretch turns with it
        {
            var p = At(d, t)[0];
            var before = At(d, t - 1e-5)[0];
            var after = At(d, t + 1e-5)[0];   // its motion now, from a hair either side (gravity bends it)
            double vx = (after.X - before.X) / 2e-5, vy = (after.Y - before.Y) / 2e-5, speed = Len(vx, vy), mx = vx / speed, my = vy / speed;
            double length = Len(p.RightX, p.RightY), width = Len(p.UpX, p.UpY);
            Assert.Equal(1.0, width, 9);                                       // the size
            Assert.Equal(width * 2.0 + speed * 0.25, length, 3);
            double back = (p.RightX * mx + p.RightY * my) / length;             // its u runs back along the motion
            Assert.True(back < -0.99999, $"at {t} the picture's u is {Math.Acos(Math.Clamp(-back, -1, 1)) * 180 / Math.PI:0.###} degrees off the way back");
            double right = (p.UpX * my - p.UpY * mx) / width;                   // its v to the motion's right
            Assert.True(right > 0.99999, $"at {t} the picture's v is {Math.Acos(Math.Clamp(right, -1, 1)) * 180 / Math.PI:0.###} degrees off the motion's right");
            Assert.Equal(-0.5 * length, p.OffsetX * mx + p.OffsetY * my, 6);   // its middle half a length behind the particle
            Assert.Equal(0.0, p.OffsetX * my - p.OffsetY * mx, 9);
            // The drawer: the picture's u = 0 edge on the particle (the head), u = 1 a length behind (Y down on the canvas).
            var m = View.Controls.PlacePreview.QuadMatrix(p, 50, 400, 300);
            var head = m.Transform(new System.Windows.Point(0, 0.5));
            var tail = m.Transform(new System.Windows.Point(1, 0.5));
            Assert.Equal(400.0, head.X, 6);
            Assert.Equal(300.0, head.Y, 6);
            Assert.Equal(400 - 50 * mx * length, tail.X, 6);
            Assert.Equal(300 + 50 * my * length, tail.Y, 6);
        }
        // The pivot's y: forward along the motion by twice itself times the size.
        var pivoted = (JObject)d.DeepClone();
        pivoted["renderer"]!["pivot"] = new JArray(0.0, 2.5, 0.0);
        var a = At(d, 9.7)[0]; var b = At(pivoted, 9.7)[0];
        double fx = -a.RightX / Len(a.RightX, a.RightY), fy = -a.RightY / Len(a.RightX, a.RightY);
        Assert.Equal(5.0 * a.Width, (b.OffsetX - a.OffsetX) * fx + (b.OffsetY - a.OffsetY) * fy, 9);
        Assert.Equal((a.X, a.Y), (b.X, b.Y));                                 // the particle itself does not move
        // Control: a billboard is a square on its particle; its pivot moves it along its own up by itself times its size.
        var flat = Describe(speed: 3, gravityMod: 1);
        flat["renderer"]!["renderMode"] = "Billboard";
        var f = At(flat, 9.7)[0];
        Assert.Equal(Len(f.RightX, f.RightY), Len(f.UpX, f.UpY), 9);
        Assert.Equal((0.0, 0.0), (f.OffsetX, f.OffsetY));
        flat["renderer"]!["pivot"] = new JArray(0.0, 2.5, 0.0);
        var fp = At(flat, 9.7)[0];
        Assert.Equal(2.5 * fp.UpX, fp.OffsetX, 9);
        Assert.Equal(2.5 * fp.UpY, fp.OffsetY, 9);
        // The game's own: the inside rain (pivot 2.5) drawn half a length back and five sizes forward of each drop, as the
        // game's quads were (5.001 sizes, rms 0.00002); the snow's quads 2.5 sizes above each flake; the rain a streak.
        var inside = new List<GameParticle>();
        GameParticles.At(GameParticleSystem.Vanilla("rainInside"), 5, 1, inside);
        Assert.True(inside.Count > 200);
        foreach (var r in inside.Where(r => Len(r.RightX, r.RightY) > 1e-9))
        {
            double l = Len(r.RightX, r.RightY), gx = -r.RightX / l, gy = -r.RightY / l;
            Assert.Equal(-0.5 * l + 5.0 * r.Width, r.OffsetX * gx + r.OffsetY * gy, 9);
        }
        var snow = new List<GameParticle>();
        GameParticles.At(GameParticleSystem.Vanilla("snowOutside"), 5, 1, snow);
        Assert.True(snow.Count > 100);
        Assert.All(snow, s => { Assert.Equal(0.0, s.OffsetX, 12); Assert.Equal(2.5 * s.Height, s.OffsetY, 12); });
        var rain = new List<GameParticle>();
        GameParticles.At(GameParticleSystem.Vanilla("rainOutside"), 5, 1, rain);
        var lengths = rain.Where(r => r.Width > 1e-4).Select(r => Len(r.RightX, r.RightY) / Len(r.UpX, r.UpY)).ToList();
        Assert.True(lengths.Count > 500 && lengths.Average() > 20, $"the rain's drops are {lengths.DefaultIfEmpty().Average():0.#} times as long as wide");
    }

    private const string WhiteColour = "{\"mode\":\"Color\",\"colorMin\":[1,1,1,1],\"colorMax\":[1,1,1,1]}";

    private static string Trails(double lifetime, bool dieWithParticles = true, double ratio = 1)
        => "\"trails\":{\"enabled\":true,\"ratio\":" + F(ratio) + ",\"lifetime\":" + Curve(lifetime) + ",\"minVertexDistance\":0.01,\"worldSpace\":false,"
         + "\"dieWithParticles\":" + (dieWithParticles ? "true" : "false") + ",\"sizeAffectsWidth\":true,\"sizeAffectsLifetime\":false,\"inheritParticleColor\":false,"
         + "\"colorOverLifetime\":" + WhiteColour + ",\"widthOverTrail\":" + Curve(1) + ",\"colorOverTrail\":" + WhiteColour + ",\"mode\":\"PerParticle\",\"textureMode\":\"Stretch\"}";

    /// <summary>
    /// A trail is the particle's own past: every point of it is where the particle was at an earlier moment of the trail's
    /// time (a quarter of its four-second life here), its head where the particle is now and its tail where it was a second
    /// ago - measured against the particle itself asked for at those moments, on a path gravity bends. Controls: no trail
    /// with the module off; one that dies with its particle is gone with it, one that does not stays a while, shortening.
    /// </summary>
    [Fact]
    public void ATrailFollowsWhereTheParticleWas()
    {
        var d = Describe(speed: 1, gravityMod: 1, modules: Trails(0.25));
        var now = At(d, 10)[0];                      // born at 8, aged 2: its trail is ages 1..2
        var trail = now.Trail;
        Assert.NotNull(trail);
        Assert.True(trail!.Count >= 8, "a trail of " + trail.Count + " points");
        var born = At(d, 8)[0];
        Assert.Equal(now.X, trail[0].X, 9);          // the head is the particle
        Assert.Equal(now.Y, trail[0].Y, 9);
        var second = At(d, 9)[0];
        Assert.Equal(second.X, trail[^1].X, 6);      // the tail is where it was a second ago
        Assert.Equal(second.Y, trail[^1].Y, 4);
        foreach (var q in trail)
        {
            double then = 8 + (q.X - born.X);        // it goes right at 1 a second: x tells the moment
            Assert.InRange(then, 9 - 1e-6, 10 + 1e-6);
            Assert.Equal(At(d, then)[0].Y, q.Y, 3);
        }
        // Younger than its trail's time: the trail reaches back to its birth.
        var young = At(d, 8.5)[0].Trail!;
        Assert.Equal(born.X, young[^1].X, 6);
        // Controls.
        Assert.Null(At(Describe(speed: 1, gravityMod: 1), 10)[0].Trail);
        Assert.Empty(At(d, 12.5).Where(p => p.A == 0));                          // dies with it: gone at 12 with the particle
        var stays = Describe(speed: 1, gravityMod: 1, modules: Trails(0.25, dieWithParticles: false));
        var after = At(stays, 12.5).Single(p => p.A == 0);                      // died at 12; its trail is ages 3.5..4
        Assert.NotNull(after.Trail);
        var dead = At(stays, 12 - 1e-7)[0];                                      // where it died
        Assert.True(Math.Abs(dead.X - after.Trail![0].X) < 1e-5 && Math.Abs(dead.Y - after.Trail[0].Y) < 1e-4,
            $"the dead one's trail starts at ({after.Trail[0].X}, {after.Trail[0].Y}), it died at ({dead.X}, {dead.Y})");
        Assert.Equal(born.X + 3.5, after.Trail[^1].X, 6);
        Assert.Empty(At(stays, 13.01).Where(p => p.A == 0));                    // and gone a second after
        // A system whose cap can bind (the wind's: room for ten) keeps its births in a replay, and its dead particles' trails
        // apart from the cap: the same trails as the plain path while the cap never refuses (one bird out at a time here).
        var capped = Set((JObject)stays.DeepClone(), "main.maxParticles", 2);
        Assert.True(GameParticleSystem.From(capped).CapCanBind);
        Assert.False(GameParticleSystem.From(stays).CapCanBind);
        foreach (double t in new[] { 9.0, 10.0, 12.5, 12.9, 13.01, 16.5, 20.2 })
            Assert.Equal(At(stays, t), At(capped, t));
    }

    private static string Push(double x, double y, string space = "World")
        => "\"forceOverLifetime\":{\"enabled\":true,\"x\":" + Curve(x) + ",\"y\":" + Curve(y) + ",\"z\":" + Curve(0) + ",\"space\":\"" + space + "\"}";

    private static string Slow(double limit, double dampen)
        => "\"limitVelocityOverLifetime\":{\"enabled\":true,\"separateAxes\":false,\"limit\":" + Curve(limit) + ",\"dampen\":" + F(dampen) + "}";

    /// <summary>A steady push moves a particle as a steady push does: half of it times the time squared, over what its own speed
    /// carries it. Control: without it, the speed alone.</summary>
    [Fact]
    public void APushOverLifeSpeedsItUp()
    {
        var plain = Describe(speed: 1);
        var pushed = Describe(speed: 1, modules: Push(3, -2));
        foreach (double age in new[] { 0.5, 1, 2, 3.5 })
        {
            GameParticle a = At(plain, 8 + age)[0], b = At(pushed, 8 + age)[0], born = At(plain, 8)[0];
            Assert.Equal(born.X + age, a.X, 6);                          // control: its speed, right at 1 a second
            Assert.InRange(b.X - a.X - 1.5 * age * age, -0.06 * age, 0.06 * age);   // a step or two of the sixty a second
            Assert.InRange(b.Y - a.Y + age * age, -0.06 * age, 0.06 * age);
        }
    }

    /// <summary>One set out at ten times its limit is soon at the limit: it goes on at that speed, well short of where it would
    /// have been. Controls: a limit above its speed, and one that slows nothing (dampen 0), change nothing.</summary>
    [Fact]
    public void ASpeedLimitSlowsItToTheLimit()
    {
        var fast = Describe(speed: 10);
        double X(JObject d, double age) => At(d, 8 + age)[0].X - At(fast, 8)[0].X;
        var limited = Describe(speed: 10, modules: Slow(1, 0.2));
        double atTwo = X(limited, 2), atThree = X(limited, 3);
        Assert.Equal(1, atThree - atTwo, 2);
        Assert.InRange(atTwo, 2, 5);
        Assert.Equal(20, X(fast, 2), 6);
        Assert.Equal(20, X(Describe(speed: 10, modules: Slow(12, 0.2)), 2), 2);
        Assert.Equal(20, X(Describe(speed: 10, modules: Slow(1, 0)), 2), 6);
    }

    /// <summary>One that turns over its life is turned by its rate times its age. Control: without it, not turned.</summary>
    [Fact]
    public void ATurnOverLifeTurnsIt()
    {
        var turning = Describe(modules: "\"rotationOverLifetime\":{\"enabled\":true,\"separateAxes\":false,\"z\":" + Curve(0.5) + "}");
        double still = At(Describe(), 9)[0].Rotation;
        double one = At(turning, 9)[0].Rotation - still, three = At(turning, 11)[0].Rotation - still;
        Assert.Equal(0, At(Describe(), 11)[0].Rotation - still, 9);
        Assert.Equal(0.5, Math.Abs(one), 2);
        Assert.Equal(1.5, Math.Abs(three), 2);
        Assert.Equal(Math.Sign(one), Math.Sign(three));
    }

    private static string Noise(double strength, double frequency = 0.5, double scroll = 0.3)
        => "\"noise\":{\"enabled\":true,\"separateAxes\":false,\"strength\":" + Curve(strength) + ",\"frequency\":" + F(frequency) + ",\"damping\":false,"
         + "\"octaveCount\":1,\"octaveMultiplier\":0.5,\"octaveScale\":2,\"scrollSpeed\":" + Curve(scroll) + ",\"remapEnabled\":false,"
         + "\"positionAmount\":" + Curve(1) + ",\"rotationAmount\":" + Curve(0) + ",\"sizeAmount\":" + Curve(0) + "}";

    /// <summary>
    /// Noise moves every particle off its path, but not the crowd: the mean of how far each was pushed is near nothing beside
    /// how far they were pushed (Unity's curl noise is a field the particles move through; the player's is a deterministic one of
    /// the same strength, frequency and scroll, held by statistics in the game in Task 11). Over five seeds and twenty-five
    /// moments. Controls: without noise each is exactly on its path; twice the strength pushes them about twice as far.
    /// </summary>
    [Fact]
    public void NoiseMovesItButNotOnAverage()
    {
        JObject Spread(string modules)
        {
            var d = Describe(rate: 50, life: 4, speed: 1, modules: modules);
            d["shape"]!["radius"] = 10.0;   // an edge twenty units long
            return d;
        }
        (double MeanX, double MeanY, double Rms, int N) Push(JObject with, JObject without)
        {
            var a = GameParticleSystem.From(with); var b = GameParticleSystem.From(without);
            var pa = new List<GameParticle>(); var pb = new List<GameParticle>();
            double sx = 0, sy = 0, s2 = 0; int n = 0;
            for (uint seed = 1; seed <= 5; seed++)
                for (int i = 0; i < 25; i++)
                {
                    double t = 10 + i * 2.3;
                    GameParticles.At(a, t, seed, pa); GameParticles.At(b, t, seed, pb);
                    Assert.Equal(pb.Count, pa.Count);
                    for (int k = 0; k < pa.Count; k++)
                    {
                        double dx = pa[k].X - pb[k].X, dy = pa[k].Y - pb[k].Y;
                        sx += dx; sy += dy; s2 += dx * dx + dy * dy; n++;
                    }
                }
            return (sx / n, sy / n, Math.Sqrt(s2 / n), n);
        }
        var plain = Spread("");
        var one = Push(Spread(Noise(1)), plain);
        Assert.True(one.N > 10000, "too few particles: " + one.N);
        Assert.True(one.Rms > 0.1, $"noise pushed them {one.Rms:0.###} on average");
        Assert.True(Math.Abs(one.MeanX) < 0.15 * one.Rms && Math.Abs(one.MeanY) < 0.15 * one.Rms,
            $"the crowd moved ({one.MeanX:0.###}, {one.MeanY:0.###}) against a push of {one.Rms:0.###}");
        // Controls.
        Assert.Equal(0, Push(plain, plain).Rms);
        var two = Push(Spread(Noise(2)), plain);
        Assert.InRange(two.Rms / one.Rms, 1.8, 2.2);
    }

    /// <summary>
    /// The snow's procedural glow (Cartoon FX Remaster's "Particle Procedural Glow", its Universal2D program as the game ships
    /// it): a round disc across the quad, brightest in the middle and fading to nothing at the quad's edge, from the material's
    /// own values - Circle Min and Max, Max Value, the power its keyword picks. Measured on the falloff the system gives.
    /// Controls: another Circle Max is another glow; a power of 8 falls faster than the snow's 4.
    /// </summary>
    [Fact]
    public void TheGlowIsADiscFadingOut()
    {
        var snow = GameParticleSystem.Vanilla("snowOutside");
        var glow = snow.Glow;
        Assert.NotNull(glow);
        Assert.Null(GameParticleSystem.Vanilla("rainOutside").Glow);      // a picture's system has none
        Assert.Equal(4, glow!.Power);
        // round: the same at the same distance whichever way
        Assert.Equal(glow.Alpha(0.5, 0, 1), glow.Alpha(0, 0.5, 1), 12);
        Assert.Equal(glow.Alpha(0.5, 0, 1), glow.Alpha(0.5 / Math.Sqrt(2), 0.5 / Math.Sqrt(2), 1), 12);
        // fading out from the middle, nothing at the quad's edge and beyond
        double last = double.MaxValue;
        for (int i = 0; i <= 20; i++)
        {
            double a = glow.Alpha(i / 20.0, 0, 1);
            Assert.True(a <= last + 1e-12, "it brightens at " + i / 20.0);
            last = a;
        }
        Assert.Equal(1.0, glow.Alpha(0, 0, 1), 9);                         // the middle: Circle Max 1.5 x alpha, capped at 1
        Assert.Equal(0.75, glow.Alpha(0, 0, 0.5), 9);                      // half the colour's alpha: 1.5 x 0.5
        Assert.Equal(0.0, glow.Alpha(1, 0, 1));
        Assert.Equal(0.0, glow.Alpha(0.8, 0.8, 1));                        // a corner
        Assert.True(glow.Alpha(0.5, 0, 1) > 0.2 && glow.Alpha(0.5, 0, 1) < 0.8);
        Assert.Equal(1.0, glow.ColourScale);                               // HDR Multiplier 0: the colour as it is
        // Controls: the material's values decide it.
        var dimmer = (JObject)snow.Description.DeepClone();
        dimmer["renderer"]!["material"]!["properties"]!["_GlowMax"] = 1.0;
        Assert.Equal(0.5, GameParticleSystem.From(dimmer).Glow!.Alpha(0, 0, 0.5), 9);
        var sharper = (JObject)snow.Description.DeepClone();
        sharper["renderer"]!["material"]!["properties"]!["_CFXR_GLOW_POW"] = 3.0;   // P8
        Assert.Equal(8, GameParticleSystem.From(sharper).Glow!.Power);
        Assert.True(GameParticleSystem.From(sharper).Glow!.Alpha(0.4, 0, 1) < glow.Alpha(0.4, 0, 1));
    }

    /// <summary>
    /// The wind blows across the screen: its system is turned 91 degrees about the vertical, so its box, which emits along its
    /// own depth, sends the trails along the screen. The player turns the system before it drops the depth. Measured on a box
    /// turned 90 degrees, and on the game's wind, whose particles spread across far more than its box. Control: unturned, the
    /// box sends them into the screen, where they do not move across it.
    /// </summary>
    [Fact]
    public void TheSystemsOwnTurnSendsTheWindAcross()
    {
        JObject Box(double turn)
        {
            var d = Describe(speed: 5);
            d["shape"] = JObject.Parse("{\"enabled\":true,\"shapeType\":\"Box\",\"scale\":[0,0,0],\"position\":[0,0,0],\"rotation\":[0,0,0]}");
            d["transform"]!["rot"] = new JArray(0.0, turn, 0.0);
            return d;
        }
        var start = At(Box(90), 8)[0]; var later = At(Box(90), 9)[0];
        Assert.Equal(5.0, later.X - start.X, 6);
        var still = At(Box(0), 9)[0];
        Assert.Equal(At(Box(0), 8)[0].X, still.X, 9);   // control: straight into the screen
        double Spread(GameParticleSystem s)
        {
            var into = new List<GameParticle>();
            double lo = double.MaxValue, hi = double.MinValue;
            for (int i = 0; i < 40; i++)
            {
                GameParticles.At(s, 3 + i * 0.73, 2, into);
                foreach (var p in into) { lo = Math.Min(lo, p.X); hi = Math.Max(hi, p.X); }
            }
            return hi - lo;
        }
        var wind = GameParticleSystem.Vanilla("windOutside");
        Assert.True(Spread(wind) > 25, $"the wind spreads {Spread(wind):0.#} across");
        // Without its noise (which wanders on its own), turned it crosses the screen; unturned it stays its box's width
        // (4.54 x its 0.76: 3.45 units).
        var calm = (JObject)wind.Description.DeepClone();
        calm["modules"]!["noise"]!["enabled"] = false;
        var calmUnturned = (JObject)calm.DeepClone();
        calmUnturned["transform"]!["rot"] = new JArray(0.0, 0.0, 0.0);
        double across = Spread(GameParticleSystem.From(calm)), into = Spread(GameParticleSystem.From(calmUnturned));
        Assert.True(across > 25, $"calm and turned it spreads {across:0.##}");
        Assert.True(into < 3.5, $"calm and unturned it spreads {into:0.##}");
    }

    /// <summary>
    /// Unity's Shape scaling: the transform's scale (the whole hierarchy's) sizes only where particles start, never their size or
    /// how far they move; the drawer takes them in the world's units, as a Local system's. Control: Hierarchy scales all of it.
    /// </summary>
    [Fact]
    public void ShapeScalesWhereTheyStartAndNothingElse()
    {
        JObject Scaled(string mode)
        {
            var d = Describe(speed: 1);
            d["main"]!["scalingMode"] = mode;
            d["transform"]!["localScale"] = new JArray(0.5, 0.5, 0.5);
            d["transform"]!["lossy"] = new JArray(0.25, 0.25, 0.25);   // under a parent at 0.5
            return d;
        }
        var one = At(Describe(speed: 1), 9)[0]; var oneBorn = At(Describe(speed: 1), 8)[0];
        var shape = At(Scaled("Shape"), 9)[0]; var shapeBorn = At(Scaled("Shape"), 8)[0];
        var hier = At(Scaled("Hierarchy"), 9)[0]; var hierBorn = At(Scaled("Hierarchy"), 8)[0];
        Assert.Equal(one.Width, shape.Width, 9);                       // its size is its own
        Assert.Equal(oneBorn.Y * 0.25, shapeBorn.Y, 9);                // where it starts: the whole hierarchy's scale
        Assert.Equal(1.0, shape.X - shapeBorn.X, 9);                   // how far it goes in a second: its speed, unscaled
        Assert.True(GameParticleSystem.From(Scaled("Shape")).InWorldUnits);
        Assert.True(GameParticleSystem.From(Scaled("Local")).InWorldUnits);
        // Control: Hierarchy scales its size and its motion by its own scale (the drawer adds the parents').
        Assert.Equal(one.Width * 0.5, hier.Width, 9);
        Assert.Equal(oneBorn.Y * 0.5, hierBorn.Y, 9);
        Assert.Equal(0.5, hier.X - hierBorn.X, 9);
        Assert.False(GameParticleSystem.From(Scaled("Hierarchy")).InWorldUnits);
    }

    /// <summary>
    /// Each picture is read as the game reads it, from the game's own texture (systems.json, the bridge's particles-json): the
    /// weather's pictures between texels from smaller copies (Bilinear, 7 or 8 of them), the seagulls' by the nearest texel
    /// with none (Point, 1) - the control, the two being different. A system's trail picture its own.
    /// </summary>
    [Fact]
    public void EachPictureIsReadAsTheGameReadsIt()
    {
        var rain = GameParticleSystem.Vanilla("rainOutside");
        Assert.Equal("Bilinear", rain.TextureFilter);
        Assert.Equal(7, rain.TextureMips);
        var wind = GameParticleSystem.Vanilla("windOutside").Trails!;
        Assert.Equal("Bilinear", wind.TextureFilter);
        Assert.Equal(7, wind.TextureMips);
        Assert.NotNull(wind.Texture);
        var drops = GameParticleSystem.Vanilla("rainInsideDrops").Trails!;
        Assert.Equal("Bilinear", drops.TextureFilter);
        Assert.Equal(8, drops.TextureMips);
        // Control: the seagulls are Point with no smaller copies.
        var gulls = GameParticleSystem.Vanilla("seagulls");
        Assert.Equal("Point", gulls.TextureFilter);
        Assert.Equal(1, gulls.TextureMips);
        Assert.Null(gulls.Trails);
        // The glow draws no picture.
        Assert.Null(GameParticleSystem.Vanilla("snowInside").TextureFilter);
        Assert.Equal(0, GameParticleSystem.Vanilla("snowInside").TextureMips);
    }

    /// <summary>
    /// Each picture is sampled as the game reads it, from its data (systems.json's textureFilter and textureMipmaps, Task 7) -
    /// not the nearest texel every picture of the game's got until Task 9b: the weather's (Bilinear, 7 copies) on the card
    /// between the four nearest texels of the copy nearest the size drawn, never past its seventh, and by WPF between its
    /// smaller copies (HighQuality); the seagulls' (Point, none smaller) by the nearest texel of the picture itself on both -
    /// the control, the two coming out different. Every other filter as its data says (Trilinear and Point with copies, Bilinear
    /// without), an author's own picture as the plugin loads it (Bilinear, every copy), and the snow's glow, which has no
    /// picture, read between texels in WPF as the card works it out at each pixel's middle. How the card draws by these is
    /// PlaceWeatherTests.TheCardReadsEachPictureAsTheGameDoes.
    /// </summary>
    [Fact]
    public void EachPictureIsSampledAsTheGameDoes()
    {
        static GameParticleSystem Filtered(string id, string filter, int mips)
        {
            var d = (JObject)GameParticleSystem.Vanilla(id).Description.DeepClone();
            d["renderer"]!["material"]!["textureFilter"] = filter;
            d["renderer"]!["material"]!["textureMipmaps"] = mips;
            return GameParticleSystem.From(d);
        }
        foreach (var id in new[] { "rainOutside", "rainInside" })
        {
            var rain = GameParticleSystem.Vanilla(id);
            Assert.Equal(Rendering.Gpu.PlaceSampling.GameBilinear, View.Controls.PlacePreview.CardSamplingOf(rain));
            Assert.Equal(System.Windows.Media.BitmapScalingMode.Linear, View.Controls.PlacePreview.WpfScalingOf(rain));
        }
        // Control: the seagulls' are read otherwise, both ways.
        var gulls = GameParticleSystem.Vanilla("seagulls");
        Assert.Equal(Rendering.Gpu.PlaceSampling.Full, View.Controls.PlacePreview.CardSamplingOf(gulls));
        Assert.Equal(System.Windows.Media.BitmapScalingMode.NearestNeighbor, View.Controls.PlacePreview.WpfScalingOf(gulls));
        // The other filters, as their data say.
        Assert.Equal(Rendering.Gpu.PlaceSampling.GameTrilinear, View.Controls.PlacePreview.CardSamplingOf(Filtered("rainOutside", "Trilinear", 7)));
        Assert.Equal(Rendering.Gpu.PlaceSampling.GamePoint, View.Controls.PlacePreview.CardSamplingOf(Filtered("rainOutside", "Point", 7)));
        Assert.Equal(Rendering.Gpu.PlaceSampling.Linear, View.Controls.PlacePreview.CardSamplingOf(Filtered("rainOutside", "Bilinear", 1)));
        Assert.Equal(System.Windows.Media.BitmapScalingMode.Linear, View.Controls.PlacePreview.WpfScalingOf(Filtered("rainOutside", "Bilinear", 1)));
        Assert.Equal(System.Windows.Media.BitmapScalingMode.NearestNeighbor, View.Controls.PlacePreview.WpfScalingOf(Filtered("rainOutside", "Point", 7)));
        // An author's own picture on the seagulls: as the plugin loads it, whatever the game's own was.
        var px = new byte[32 * 32 * 4];
        var own = System.Windows.Media.Imaging.BitmapSource.Create(32, 32, 96, 96, System.Windows.Media.PixelFormats.Pbgra32, null, px, 32 * 4);
        own.Freeze();
        var authors = GameParticleSystem.From(gulls.Description, own);
        Assert.Equal(Rendering.Gpu.PlaceSampling.GameBilinear, View.Controls.PlacePreview.CardSamplingOf(authors));
        Assert.Equal(System.Windows.Media.BitmapScalingMode.Linear, View.Controls.PlacePreview.WpfScalingOf(authors));
        // The glow: no picture of the game's; WPF's picture of it read between texels.
        Assert.Equal(System.Windows.Media.BitmapScalingMode.Linear, View.Controls.PlacePreview.WpfScalingOf(GameParticleSystem.Vanilla("snowOutside")));
    }

    /// <summary>
    /// The form WPF draws the card's linear-light blends in (WPF blends the screen's bytes, one picture over what is there - it
    /// has no additive blend and no linear one): one premultiplied over-blend, d (1 - beta) + gamma for what is there d, the
    /// closest such to the card's srgb(lin(d) (1 - a) + L a) (Alpha) or srgb(lin(d) + L a) (Additive), L the particle's light in
    /// linear light, a its alpha. It is exact over black - nothing behind it, as the inside weather has where it shows through
    /// a place's windows - and within the stated bound over every other byte d: <see cref="WpfParticleForm.OverBound"/>
    /// levels for Alpha, <see cref="WpfParticleForm.AddedBound"/> for Additive, at every alpha and for the weather's
    /// colours, white and black. Added light never darkens (white stays white). Its colour is never above white (a picture WPF can
    /// hold). Control: WPF's own over at the particle's alpha in the screen's bytes (what Task 3 drew for these) is far outside.
    /// </summary>
    [Fact]
    public void TheWpfFormsKeepWithinTheirBound()
    {
        static double Lin(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        static double Srgb(double l) { l = Math.Clamp(l, 0, 1); return l <= 0.0031308 ? 12.92 * l : 1.055 * Math.Pow(l, 1 / 2.4) - 0.055; }
        var lights = new[] { 1.0, Lin(0.9716981), Lin(0.7264151), Lin(0.9056604), 0.5, 0.1, 0.0 };
        foreach (var blend in new[] { ParticleBlend.Alpha, ParticleBlend.Additive })
        {
            double bound = blend == ParticleBlend.Additive ? WpfParticleForm.AddedBound : WpfParticleForm.OverBound;
            double worst = 0, worstBlack = 0, plainWorst = 0;
            foreach (double light in lights)
                for (int k = 1; k <= 128; k++)
                {
                    double a = k / 128.0;
                    var (beta, r, g, b) = WpfParticleForm.Form(blend, a, light, light, light);
                    Assert.True(r <= beta + 1e-9 && g <= beta + 1e-9 && b <= beta + 1e-9 && beta <= 1 + 1e-9, $"{blend} a {a} light {light}: a colour above white ({r}, {beta})");
                    for (int d = 0; d <= 255; d++)
                    {
                        double back = d / 255.0;
                        double card = blend == ParticleBlend.Additive ? Srgb(Lin(back) + light * a) : Srgb(Lin(back) * (1 - a) + light * a);
                        double wpf = back * (1 - beta) + g;
                        double plain = back * (1 - a) + Srgb(light) * a;
                        double apart = Math.Abs(wpf - card) * 255;
                        worst = Math.Max(worst, apart);
                        if (d == 0) worstBlack = Math.Max(worstBlack, apart);
                        plainWorst = Math.Max(plainWorst, Math.Abs(plain - card) * 255);
                        if (blend == ParticleBlend.Additive) Assert.True(wpf >= back - 1e-9, $"added light darkens: a {a}, light {light}, over {d}: {wpf * 255:F2}");
                    }
                }
            _out.WriteLine($"{blend}: the WPF form at most {worst:F2} levels from the card over any backdrop, {worstBlack:F4} over black; WPF's own over at most {plainWorst:F1}");
            Assert.True(worst <= bound, $"{blend}: the WPF form is {worst:F2} levels from the card, past its bound of {bound}");
            Assert.True(worstBlack < 0.5, $"{blend}: over black the WPF form is {worstBlack:F2} levels from the card");
            Assert.True(plainWorst > 2 * bound, $"control: WPF's own over is only {plainWorst:F1} levels from the card - the bound shows nothing");
        }
    }

    /// <summary>
    /// What WPF draws is further from the card than the form alone, and the bounds the drawing is held to are that worked out
    /// (Task 9b fix rounds 1 and 2): at a pixel a particle covers whole, the form for an alpha off the card's by half of
    /// <see cref="WpfParticleForm.AlphaStep"/> and, reading a smaller copy of its picture, <see cref="WpfParticleForm.Resampling"/>
    /// (measured) - its two numbers and both results rounded to bytes, a level for the card's 11-11-10 target -
    /// <see cref="WpfParticleForm.WholeOverBound"/> / <see cref="WpfParticleForm.WholeAddedBound"/> (and, said, what it is reading the
    /// full-size copy, with no resampling: the picture itself both ways); at any pixel, <see cref="WpfParticleForm.CoverBound"/> - with WPF
    /// laying the part a pixel is covered on in the screen's bytes (c x the form) where the card does it in linear light, the two
    /// covers up to <see cref="WpfParticleForm.CoverSlack"/> (measured) apart. Each constant is the most so found, rounded up: no
    /// more (it is not padded) and no less (it holds). For white, the weather's colours and greys to black; every backdrop byte;
    /// alphas in 128ths; covers in 32nds.
    /// </summary>
    [Fact]
    public void TheDrawingsBoundsAreWorkedOut()
    {
        static double Lin(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        static double Srgb(double l) { l = Math.Clamp(l, 0, 1); return l <= 0.0031308 ? 12.92 * l : 1.055 * Math.Pow(l, 1 / 2.4) - 0.055; }
        static double Byte(double v) => Math.Round(v * 255);
        var lights = new[] { 1.0, Lin(0.9716981), Lin(0.7264151), Lin(0.9056604), 0.5, 0.25, 0.1 };
        double step = WpfParticleForm.AlphaStep / 2, off = WpfParticleForm.Resampling + step, slack = WpfParticleForm.CoverSlack;
        double coverWorst = 0;
        var failures = new List<string>();
        foreach (var blend in new[] { ParticleBlend.Alpha, ParticleBlend.Additive })
        {
            double Card(double a, double light, double back) => Srgb(Lin(back) * (blend == ParticleBlend.Additive ? 1 : 1 - a) + light * a);
            double whole = 0, fullSize = 0;
            var cards = new double[33, 256];   // the card's byte at cover j/32 (32: whole) over each backdrop byte
            foreach (double light in lights)
                for (int k = 0; k <= 128; k++)
                {
                    double a = k / 128.0;
                    for (int j = 1; j <= 32; j++)
                        for (int d = 0; d <= 255; d++) cards[j, d] = Byte(Card(j / 32.0 * a, light, d / 255.0));
                    foreach (double drawn in new[] { a - off, a - step, a, a + step, a + off })
                    {
                        // Half an alpha step off: the full-size copy's; past it, a smaller copy's too.
                        bool full = Math.Abs(drawn - a) <= step + 1e-12;
                        var (beta, _, gamma, _) = WpfParticleForm.Form(blend, Math.Clamp(drawn, 0, 1), light, light, light);
                        double b = Byte(beta) / 255, g = Byte(gamma) / 255;
                        for (int d = 0; d <= 255; d++)
                        {
                            double back = d / 255.0;
                            double apart = Math.Abs(Byte(back * (1 - b) + g) - cards[32, d]) + 1;
                            whole = Math.Max(whole, apart);
                            if (full) fullSize = Math.Max(fullSize, apart);
                            if (drawn != a && full) continue;   // the cover's worst is at the alpha's furthest either way, as before
                            for (int j = 1; j <= 32; j++)
                            {
                                double c = j / 32.0;
                                foreach (double cw in new[] { c - slack, c, c + slack })
                                {
                                    double w = Math.Clamp(cw, 0, 1);
                                    coverWorst = Math.Max(coverWorst, Math.Abs(Byte(back * (1 - w * b) + w * g) - cards[j, d]) + 1);
                                }
                            }
                        }
                    }
                }
            bool added = blend == ParticleBlend.Additive;
            double stated = added ? WpfParticleForm.WholeAddedBound : WpfParticleForm.WholeOverBound;
            _out.WriteLine($"{blend}: a pixel covered whole at most {whole} levels from the card (stated {stated}); reading the full-size copy (no resampling) {fullSize}");
            if (!(whole <= stated && stated <= Math.Ceiling(whole))) failures.Add($"{blend}: worked out {whole} levels at a pixel covered whole, stated {stated}");
        }
        _out.WriteLine($"any pixel at most {coverWorst} levels from the card (stated {WpfParticleForm.CoverBound})");
        if (!(coverWorst <= WpfParticleForm.CoverBound && WpfParticleForm.CoverBound <= Math.Ceiling(coverWorst)))
            failures.Add($"worked out {coverWorst} levels at any pixel, stated {WpfParticleForm.CoverBound}");
        Assert.True(failures.Count == 0, string.Join("; ", failures));
    }

    /// <summary>
    /// What WPF reads between the texels of its picture of a particle stays in the whole bound (Task 9b fix round 2: the review
    /// found it was not held). WPF reads the form's numbers between texels (its Linear filter, on the bytes of the picture it is
    /// given); the card reads the alpha between them and blends after. For each held picture - the rain's, at the outside and the
    /// inside rain's own colours (at their alpha and fainter, as their colour over life fades them), at every copy the game has -
    /// and the snow's glow at alpha from a quarter to whole: WPF's picture exactly as it is made (WpfParticleForm.LightTexels,
    /// GlowTexels), read between each four neighbouring texels (64 points, an eighth of the way apart each way), against the
    /// card's blend of the alpha read there - for the rain the copy between its texels (the full-size copy the picture itself both
    /// ways; a smaller one WpfParticleForm.Resampling off either way, measured), for the glow the glow itself there - every fourth
    /// backdrop byte, a level for the card's target. The worst is within <see cref="WpfParticleForm.WholeOverBound"/> (rain) and
    /// <see cref="WpfParticleForm.WholeAddedBound"/> (snow), at every copy. Controls on the same measure (fix round 3), each past its
    /// bound: the outside rain's second copy with WPF's picture made twice as fine, and the snow's glow as WPF's own over draws it.
    /// </summary>
    [Fact]
    public void WhatWpfReadsBetweenTexelsIsWithinTheWholeBound()
    {
        static double Lin(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        static double Srgb(double l) { l = Math.Clamp(l, 0, 1); return l <= 0.0031308 ? 12.92 * l : 1.055 * Math.Pow(l, 1 / 2.4) - 0.055; }
        var backs = Enumerable.Range(0, 64).Select(i => i * 4).Append(255).ToArray();
        // The worst over WPF's picture read between each four neighbouring texels (green: beta, gamma), against the card at each
        // point: the alpha it reads there (cardAlpha, at a point in WPF's picture's texels) blended over each backdrop.
        static double Worst(byte[] px, int w, int h, Func<double, double, double> cardAlpha, Func<double, double, double> card, int[] backs, double[] offs)
        {
            double worst = 0;
            // Held at the picture's sides, as both read it (a copy one texel high is read along its length alone).
            for (int y = 0; y < Math.Max(1, h - 1); y++)
                for (int x = 0; x < Math.Max(1, w - 1); x++)
                {
                    int x1 = Math.Min(x + 1, w - 1), y1 = Math.Min(y + 1, h - 1);
                    int i00 = (y * w + x) * 4, i10 = (y * w + x1) * 4, i01 = (y1 * w + x) * 4, i11 = (y1 * w + x1) * 4;
                    if (px[i00 + 3] == 0 && px[i10 + 3] == 0 && px[i01 + 3] == 0 && px[i11 + 3] == 0) continue;
                    for (int ky = 0; ky < 8; ky++)
                        for (int kx = 0; kx < 8; kx++)
                        {
                            double tx = kx / 8.0, ty = ky / 8.0;
                            double Between(int c) => ((px[i00 + c] * (1 - tx) + px[i10 + c] * tx) * (1 - ty) + (px[i01 + c] * (1 - tx) + px[i11 + c] * tx) * ty) / 255;
                            double beta = Between(3), gamma = Between(1);
                            double a = cardAlpha(x + tx, y + ty);
                            foreach (double off in offs)
                                foreach (int d in backs)
                                {
                                    double back = d / 255.0;
                                    double apart = Math.Abs(Math.Round(255 * (back * (1 - beta) + gamma)) - Math.Round(255 * card(Math.Clamp(a + off, 0, 1), back))) + 1;
                                    if (apart > worst) worst = apart;
                                }
                        }
                }
            return worst;
        }
        var failures = new List<string>();

        // The rain: its picture's copies, the card reading each between its texels at the points WPF reads its finer picture at.
        var rain = GameParticleSystem.Vanilla("rainOutside");
        var picture = new System.Windows.Media.Imaging.FormatConvertedBitmap(rain.Texture!, System.Windows.Media.PixelFormats.Pbgra32, null, 0);
        int pw = picture.PixelWidth, ph = picture.PixelHeight;
        var level0 = new byte[pw * ph * 4];
        picture.CopyPixels(level0, pw * 4, 0);
        var copies = new List<(byte[] Px, int W, int H)> { (level0, pw, ph) };
        for (int l = 1; l < rain.TextureMips; l++) copies.Add(WpfParticleForm.HalfCopy(copies[^1].Px, copies[^1].W, copies[^1].H));
        // The worst of WPF's picture of copy l, s times finer, at a colour (red, green and blue; green measured).
        double RainWorst(int l, int s, double red, double colour, double colourAlpha)
        {
            var (cp, cw, ch) = copies[l];
            double light = Lin(colour), drawnAlpha = Math.Round(colourAlpha * 256) / 256;
            var px = WpfParticleForm.LightTexels(cp, cw, ch, ParticleBlend.Alpha, drawnAlpha, Lin(red), light, light, s);
            // The card's blend at the picture's alpha pa (times the colour's).
            double Card(double pa, double back) => Srgb(Lin(back) * (1 - pa * colourAlpha) + light * pa * colourAlpha);
            // The copy's alpha between its texels at a point of WPF's finer picture (in its texels).
            double CopyAlpha(double fx, double fy)
            {
                double cx = (fx + 0.5) / s - 0.5, cy = (fy + 0.5) / s - 0.5;
                int x0 = (int)Math.Floor(cx), y0 = (int)Math.Floor(cy);
                double ax = cx - x0, ay = cy - y0;
                int xa = Math.Clamp(x0, 0, cw - 1), xb = Math.Clamp(x0 + 1, 0, cw - 1), ya = Math.Clamp(y0, 0, ch - 1), yb = Math.Clamp(y0 + 1, 0, ch - 1);
                double top = cp[(ya * cw + xa) * 4 + 3] * (1 - ax) + cp[(ya * cw + xb) * 4 + 3] * ax;
                double bottom = cp[(yb * cw + xa) * 4 + 3] * (1 - ax) + cp[(yb * cw + xb) * 4 + 3] * ax;
                return (top * (1 - ay) + bottom * ay) / 255;
            }
            // The two ways' copies: the full-size one is the picture itself both ways; each smaller one up to Resampling apart in
            // the picture's alpha (each halving rounding to a byte).
            double[] offs = l == 0 ? new[] { 0.0 } : new[] { -WpfParticleForm.Resampling, 0, WpfParticleForm.Resampling };
            return Worst(px, cw * s, ch * s, CopyAlpha, Card, backs, offs);
        }
        // Each held system's own colour (as the game's data has it), at its own alpha and fainter (its colour over its life fades
        // it; never brighter).
        var rains = new[] { ("rainOutside", 0.9716981, 0.9671146, 0.4745098), ("rainInside", 0.7264151, 0.7264151, 1.0) };
        foreach (var (id, red, colour, heldAlpha) in rains)
            foreach (double colourAlpha in new[] { 1, 0.75, 0.5, 0.25 }.Select(f => heldAlpha * f))
                for (int l = 0; l < copies.Count; l++)
                {
                    double worst = RainWorst(l, WpfParticleForm.Supersample, red, colour, colourAlpha), bound = WpfParticleForm.WholeOverBound;
                    _out.WriteLine($"{id} at alpha {colourAlpha:F2}, copy {l} ({copies[l].W}x{copies[l].H}, WPF's picture {WpfParticleForm.Supersample} times finer): at most {worst} levels from the card (whole bound {bound})");
                    if (worst > bound) failures.Add($"{id} at alpha {colourAlpha:F2}, copy {l}: {worst} levels, past {bound}");
                }

        // The snow's glow: the card works the glow out at the point itself.
        var snow = GameParticleSystem.Vanilla("snowOutside");
        var glow = snow.Glow!;
        double snowColour = 0.9056604, snowLight = Lin(snowColour);
        const int n = 64;
        double GlowAlpha(double fx, double fy, double a) => glow.Alpha((fx + 0.5) / n * 2 - 1, (fy + 0.5) / n * 2 - 1, a);
        double GlowCard(double at, double back) => Srgb(Lin(back) + snowLight * glow.ColourScale * at);
        foreach (int level in new[] { 64, 128, 192, 256 })
        {
            double a = level / 256.0;
            var px = WpfParticleForm.GlowTexels(glow, ParticleBlend.Additive, a, snowLight, snowLight, snowLight, n);
            double worst = Worst(px, n, n, (fx, fy) => GlowAlpha(fx, fy, a), GlowCard, backs, new[] { 0.0 });
            double bound = WpfParticleForm.WholeAddedBound;
            _out.WriteLine($"snow's glow at alpha {a:F2}: at most {worst} levels from the card (whole bound {bound})");
            if (worst > bound) failures.Add($"the snow's glow at alpha {a:F2}: {worst} levels, past {bound}");
        }

        // Controls, on the same measure (each must be past its bound): the outside rain's second copy with WPF's picture made twice
        // as fine (its outermost texels where the card's read is flat at the copy's sides: WpfParticleForm.Supersample says why it
        // is 1); and the snow's glow as WPF's own over draws it (Task 3's: its colour's bytes at the glow's alpha, no linear light).
        var (outsideId, outsideRed, outsideColour, outsideAlpha) = rains[0];
        double twiceFiner = RainWorst(1, 2, outsideRed, outsideColour, outsideAlpha);
        var plainGlow = new byte[n * n * 4];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                double at = GlowAlpha(x, y, 1.0);
                int i = (y * n + x) * 4;
                plainGlow[i] = plainGlow[i + 1] = plainGlow[i + 2] = (byte)Math.Round(255 * snowColour * at);
                plainGlow[i + 3] = (byte)Math.Round(255 * at);
            }
        double plainOver = Worst(plainGlow, n, n, (fx, fy) => GlowAlpha(fx, fy, 1.0), GlowCard, backs, new[] { 0.0 });
        _out.WriteLine($"control, {outsideId}'s copy 1 twice as fine: {twiceFiner} levels (bound {WpfParticleForm.WholeOverBound}); the snow's glow in WPF's own over: {plainOver} (bound {WpfParticleForm.WholeAddedBound})");
        Assert.True(twiceFiner > WpfParticleForm.WholeOverBound, $"control: the rain's copy 1 twice as fine is within the bound too ({twiceFiner} levels) - the measure sees nothing");
        Assert.True(plainOver > WpfParticleForm.WholeAddedBound, $"control: the snow's glow in WPF's own over is within the bound too ({plainOver} levels) - the measure sees nothing");
        Assert.True(failures.Count == 0, "what WPF reads between texels is past the whole bound: " + string.Join("; ", failures));
    }
    /// <summary>
    /// How each system blends and whether the room's 2D lights touch it, from its material's shader (Task 9 draws by these, no
    /// guess): the snow's glow is additive and unlit; the drops draw only their trail, unlit like its Cartoon FX shader, while
    /// their own Sprite-Lit-Default material (lit) draws nothing (alpha 0); the wind draws only its trail (its own material clips
    /// every pixel below an alpha of 1, the wind's 0.2). Controls: the seagulls and the rain draw themselves; a trail on a
    /// Sprite-Lit-Default material is lit; the wind's material clipping at 0.1 would draw it.
    /// </summary>
    [Fact]
    public void EachSystemSaysHowItBlendsAndWhetherTheLightsTouchIt()
    {
        var snow = GameParticleSystem.Vanilla("snowOutside");
        Assert.Equal(ParticleBlend.Additive, snow.Blend);
        Assert.False(snow.Lit);
        Assert.True(snow.DrawsParticles);
        var drops = GameParticleSystem.Vanilla("rainInsideDrops");
        Assert.True(drops.Lit);                     // Sprite-Lit-Default...
        Assert.False(drops.DrawsParticles);         // ...draws nothing: its colour's alpha is 0
        Assert.NotNull(drops.Trails);
        Assert.False(drops.Trails!.Lit);            // what it draws, its trail, follows its own shader
        Assert.Equal(ParticleBlend.Alpha, drops.Trails.Blend);
        var wind = GameParticleSystem.Vanilla("windInside");
        Assert.False(wind.DrawsParticles);
        Assert.NotNull(wind.Trails);
        Assert.False(wind.Trails!.Lit);
        // Controls.
        var gulls = GameParticleSystem.Vanilla("seagulls");
        Assert.Equal(ParticleBlend.Multiply, gulls.Blend);
        Assert.False(gulls.Lit);
        Assert.True(gulls.DrawsParticles);
        var rain = GameParticleSystem.Vanilla("rainInside");
        Assert.True(rain.DrawsParticles);
        Assert.False(rain.Lit);
        Assert.Equal(ParticleBlend.Alpha, rain.Blend);
        var litTrail = (JObject)drops.Description.DeepClone();
        litTrail["renderer"]!["trailMaterial"] = litTrail["renderer"]!["material"]!.DeepClone();
        Assert.True(GameParticleSystem.From(litTrail).Trails!.Lit);
        var clipLow = (JObject)wind.Description.DeepClone();
        clipLow["renderer"]!["material"]!["properties"]!["_Cutoff"] = 0.1;
        Assert.True(GameParticleSystem.From(clipLow).DrawsParticles);
    }

    // ── What step 1 draws, byte for byte ────────────────────────────────

    /// <summary>Every number of every seagull the player gives at a set of moments and seeds, folded into one 64-bit FNV-1a
    /// hash of their bits (the fields step 1 draws: place, size, turn, colour, frame, stretch and the quad's edges).</summary>
    private static ulong SeagullsFingerprint(out int count)
    {
        var s = GameParticleSystem.Vanilla("seagulls");
        var into = new List<GameParticle>();
        ulong h = 14695981039346656037UL;
        void Mix(long bits) { for (int i = 0; i < 8; i++) { h ^= (byte)(bits >> (8 * i)); h *= 1099511628211UL; } }
        count = 0;
        foreach (uint seed in new uint[] { 1, 7, 0xBEEF, 0x9E3779B9 })
            foreach (double t in new[] { 0.1, 3.0, 7.3, 12.5, 60.016, 600.5, 3600.1 })
            {
                GameParticles.At(s, t, seed, into);
                Mix(into.Count);
                foreach (var p in into)
                {
                    count++;
                    foreach (double v in new[] { p.X, p.Y, p.Width, p.Height, p.Rotation, p.StretchX, p.StretchY, p.RightX, p.RightY, p.UpX, p.UpY })
                        Mix(BitConverter.DoubleToInt64Bits(v));
                    foreach (float v in new[] { p.R, p.G, p.B, p.A }) Mix(BitConverter.SingleToInt32Bits(v));
                    Mix(p.Frame);
                }
            }
        return h;
    }

    /// <summary>
    /// The seagulls step 1 shows are the same particles, bit for bit, after the weather's modules and the allocation work
    /// (Task 7): the fingerprint was taken from the player as Task 6 left it, before any change. It is the control for
    /// <see cref="AFrameOfRainAllocatesLittle"/> - nothing drawn changed - and holds the refreshed systems.json to the seagulls'
    /// numbers too. Control: another seed folds to another fingerprint.
    /// </summary>
    [Fact]
    public void TheSeagullsAreTheSameParticlesBitForBit()
    {
        ulong now = SeagullsFingerprint(out int count);
        Assert.True(count > 150, "too few birds to hold: " + count);
        Assert.True(now == SeagullsBefore, $"the seagulls changed: fingerprint 0x{now:X16} over {count} birds, before 0x{SeagullsBefore:X16}");
        // Control: one more seed changes the fold.
        var s = GameParticleSystem.Vanilla("seagulls");
        var a = new List<GameParticle>(); var b = new List<GameParticle>();
        GameParticles.At(s, 7.3, 1, a); GameParticles.At(s, 7.3, 2, b);
        Assert.NotEqual(a, b);
    }

    /// <summary>The fingerprint of the seagulls as Task 6 left the player (taken before Task 7 changed it).</summary>
    private const ulong SeagullsBefore = 0x37F83872296CDDFBUL;   // 204 birds, taken 2026-11-30 before any Task 7 change

    /// <summary>
    /// A frame of the outside rain - about a thousand drops - allocates almost nothing once warm: the births, the sort and each
    /// particle's numbers are worked out in buffers that are kept, with no closures, no delegates, no arrays per colour. Task 2's
    /// player made about seven objects per particle per frame (a list of births and a comparer per call, a closure and delegate
    /// per integral, two arrays per gradient read). The bound: 1 KB for the whole frame - a thousandth of a kilobyte a drop,
    /// and the same bound for a rain ten times thinner (so it does not grow with the drops). Measured on this thread alone.
    /// The control that nothing drawn changed is <see cref="TheSeagullsAreTheSameParticlesBitForBit"/>.
    /// </summary>
    [Fact]
    public void AFrameOfRainAllocatesLittle()
    {
        var rain = GameParticleSystem.Vanilla("rainOutside");
        var thin = (JObject)rain.Description.DeepClone();
        thin["emission"]!["rateOverTime"]!["constant"] = 100.0;
        long Frame(GameParticleSystem s, out int n)
        {
            var into = new List<GameParticle>(4096);
            GameParticles.At(s, 4.0, 3, into);        // warm: JIT, the system's tables, the buffers
            GameParticles.At(s, 4.0167, 3, into);
            long before = GC.GetAllocatedBytesForCurrentThread();
            n = GameParticles.At(s, 4.0333, 3, into);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
        long full = Frame(rain, out int drops);
        long sparse = Frame(GameParticleSystem.From(thin), out int few);
        _out.WriteLine($"a warm frame: {drops} drops {full} bytes, {few} drops {sparse} bytes");
        Assert.InRange(drops, 800, 1200);
        Assert.InRange(few, 60, 140);
        Assert.True(full < 1024, $"a frame of {drops} drops allocated {full} bytes ({(double)full / drops:0.#} a drop)");
        Assert.True(sparse < 1024, $"a frame of {few} drops allocated {sparse} bytes");
    }
}
