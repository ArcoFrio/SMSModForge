using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using SMSModForge.Model;
using SMSModForge.Rendering;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>The game's own effects changed where they are (2.0.0, the FX tab's list of them), read back from the game.</summary>
public sealed partial class InGameSuiteTests
{
    /// <summary>
    /// P2: the pack's three changes are on the game's own objects, as the editor's preview makes them of the same settings:
    /// <list type="bullet">
    /// <item>the motorbike's fight cloud at Scale 2 and twice as many, its four systems. They go by their object's size, which
    /// Scale did not touch until 2.0.0;</item>
    /// <item>the driving weather's rain, three times the size at half the speed - weather no pack could change before;</item>
    /// <item>the pink flash's colour.</item>
    /// </list>
    /// Controls: the driving rain's splashes and the white flash, which no pack changes, are as they were measured in a game
    /// with no pack, and the changes are not.
    /// </summary>
    [Fact]
    public void P2_The_games_own_effects_are_changed_where_they_are()
    {
        if (Off) return;
        var game = _s.InGame();
        string File1(string said) => Regex.Match(said, @"[A-Za-z]:\\.*$").Value.Trim();
        string V(IEnumerable<double> v) => string.Join(", ", v.Select(x => x.ToString("0.####", CultureInfo.InvariantCulture)));

        // What a system is, in the numbers the settings change: start size and speed, how many a second and at most, its scale.
        static double[] Numbers(JToken j)
        {
            // By its mode: Unity keeps a lower constant (0) for a plain number too, and the editor's data says no mode for one.
            static IEnumerable<double> C(JToken? c)
            {
                if (c == null) return new[] { 0.0, 0.0 };
                string mode = (string?)c["mode"] ?? "Constant";
                Assert.True(mode is "Constant" or "TwoConstants", "a curve this check does not read: " + c.ToString(Newtonsoft.Json.Formatting.None));
                return mode == "Constant" ? new[] { (double)c["constant"]!, (double)c["constant"]! } : new[] { (double)c["constantMin"]!, (double)c["constantMax"]! };
            }
            return C(j["main"]!["startSize"]).Concat(C(j["main"]!["startSpeed"])).Concat(C(j["emission"]!["rateOverTime"]))
                .Append((double)j["main"]!["maxParticles"]!).Append((double)j["transform"]!["lossy"]![0]!).ToArray();
        }
        int n = 0;
        double[] InGame(string path) => Numbers(JObject.Parse(File.ReadAllText(File1(game.Ask($"particles-json gamefx{n++} {path}")))));
        static bool Near(double[] a, double[] b) => a.Zip(b).All(p => Math.Abs(p.First - p.Second) <= 1e-3 * Math.Max(1, Math.Abs(p.Second)));

        var failures = new List<string>();
        foreach (var def in InGameSuitePacks.Effects.GameChanges())
        {
            string path = Shared.Effects.Find(def.Template)!.GamePath;
            var systems = VanillaEffects.SystemsOf(path);
            Assert.NotEmpty(systems);
            foreach (var s in systems)
            {
                var measured = Numbers(s.Description);
                var editor = Numbers(EffectSettingsOnSystem.Apply(s, def).Description);
                var now = InGame(s.ScenePath);
                _out.WriteLine($"{s.ScenePath}: as it was ({V(measured)}); the editor ({V(editor)}); the game ({V(now)})");
                if (!Near(now, editor)) failures.Add($"{s.ScenePath}: the game has ({V(now)}), the editor makes it ({V(editor)})");
                if (Near(now, measured)) failures.Add($"control: {s.ScenePath} is as it was, ({V(measured)})");
            }
        }

        // The rain's splashes beside it: nobody's.
        var splash = VanillaEffects.All.Single(e => e.Path == InGameSuitePacks.Effects.DrivingSplashes);
        var untouched = Numbers(VanillaEffects.SystemsOf(splash.Path)[0].Description);
        var theirs = InGame(splash.Path);
        if (!Near(theirs, untouched)) failures.Add($"control: {splash.Path} is ({V(theirs)}), measured ({V(untouched)})");

        string pink = game.Ask("image-info " + Shared.Effects.GameFlashes.PinkPath), white = game.Ask("image-info " + Shared.Effects.GameFlashes.WhitePath);
        _out.WriteLine(pink + "\n" + white);
        if (!pink.Contains("colour " + InGameSuitePacks.Effects.PinkNow, StringComparison.OrdinalIgnoreCase)) failures.Add("the pink flash: " + pink);
        if (!white.Contains("colour #FFFFFF", StringComparison.OrdinalIgnoreCase)) failures.Add("control: the white flash: " + white);
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    /// <summary>
    /// P3: effects that play together (2.0.0). One played while its condition holds brings its fellow, which nothing else plays, and
    /// both go with it; two whose conditions come true at once play once each, not twice; one played by an action at a place of its
    /// own moves its fellow as far; stopping one stops both. Controls: none is there before, and the effects of other groups are
    /// not brought along.
    /// </summary>
    [Fact]
    public void P3_Effects_that_play_together_come_and_go_together()
    {
        if (Off) return;
        var game = _s.InGame();
        const string id = InGameSuitePacks.Effects.Id;
        string Name(string key) => "Effect " + id + "." + key;
        int Count(string key) => Kids(game, EffectsRoot).Count(k => k == Name(key));
        string[] all = { InGameSuitePacks.Effects.PairHolds, InGameSuitePacks.Effects.PairFellow, InGameSuitePacks.Effects.TwiceA,
                         InGameSuitePacks.Effects.TwiceB, InGameSuitePacks.Effects.PlacedA, InGameSuitePacks.Effects.PlacedB };
        string Out() => string.Join(" ", all.Select(Count));
        void Until(string key, bool there) => game.AskUntil("children " + EffectsRoot, k => k.Contains(Name(key), StringComparison.Ordinal) == there, 10);

        Assert.Equal("0 0 0 0 0 0", Out());
        game.Ask($"pset {id} pairOn true");
        Until(InGameSuitePacks.Effects.TwiceB, true);
        game.Ask("wait 1", 10);
        Assert.Equal("1 1 1 1 0 0", Out());
        game.Ask($"pset {id} pairOn false");
        // Both stop at once; each is taken away when its last particle has gone, and their lifetimes are random:
        // measured 2026-12-12, the fellow 0.4 s before the one it plays with. Together means within a second.
        DateTime? holdsGone = null, fellowGone = null;
        var giveUp = DateTime.Now.AddSeconds(10);
        while ((holdsGone == null || fellowGone == null) && DateTime.Now < giveUp)
        {
            string kids = game.Ask("children " + EffectsRoot);
            if (holdsGone == null && !kids.Contains(Name(InGameSuitePacks.Effects.PairHolds), StringComparison.Ordinal)) holdsGone = DateTime.Now;
            if (fellowGone == null && !kids.Contains(Name(InGameSuitePacks.Effects.PairFellow), StringComparison.Ordinal)) fellowGone = DateTime.Now;
        }
        Assert.True(holdsGone != null && fellowGone != null, "the pair did not go: " + Out());
        double apart = Math.Abs((holdsGone!.Value - fellowGone!.Value).TotalSeconds);
        _out.WriteLine($"the pair went {apart:0.00} s apart");
        Assert.True(apart < 1.5, $"the pair went {apart:0.00} s apart");
        Assert.Equal("0 0 1 1 0 0", Out());   // control: those two play until they are stopped

        game.Ask($"pset {id} pairAt true");
        Until(InGameSuitePacks.Effects.PlacedB, true);
        Assert.Equal("0 0 1 1 1 1", Out());
        double[] At(string key)
        {
            string said = game.Ask($"particles-json pair{key} {EffectsRoot}/{Name(key)}");
            var j = JObject.Parse(File.ReadAllText(Regex.Match(said, @"[A-Za-z]:\\.*$").Value.Trim()));
            return ((JArray)j["transform"]!["world"]!).Select(v => (double)v).ToArray();
        }
        double height = 2 * Shared.Effects.CameraHalfHeight, width = height * 16 / 9;
        double[] a = At(InGameSuitePacks.Effects.PlacedA), b = At(InGameSuitePacks.Effects.PlacedB);
        double across = (b[0] - a[0]) / width, up = (b[1] - a[1]) / height;
        _out.WriteLine($"played at 0.4, 0.3: its fellow is {across:0.###} of the screen to its right and {up:0.###} above it");
        // As they were set: 0.2 to the right and 0.1 up. Left where it was set, it would be 0.3 and 0.3 away.
        Assert.InRange(across, InGameSuitePacks.Effects.PlacedBX - InGameSuitePacks.Effects.PlacedAX - 0.02, InGameSuitePacks.Effects.PlacedBX - InGameSuitePacks.Effects.PlacedAX + 0.02);
        Assert.InRange(up, InGameSuitePacks.Effects.PlacedBY - InGameSuitePacks.Effects.PlacedAY - 0.02, InGameSuitePacks.Effects.PlacedBY - InGameSuitePacks.Effects.PlacedAY + 0.02);

        game.Ask($"pset {id} pairStop true");
        Until(InGameSuitePacks.Effects.PlacedA, false);
        Until(InGameSuitePacks.Effects.TwiceB, false);
        Assert.Equal("0 0 0 0 0 0", Out());
        game.Ask($"pset {id} pairAt false");
        game.Ask($"pset {id} pairStop false");
    }
}
