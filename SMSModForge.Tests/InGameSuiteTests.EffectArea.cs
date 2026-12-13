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
using FX = SMSModForge.Shared.Effects;

namespace SMSModForge.Tests;

/// <summary>
/// An effect's Area (after 1.10.1, the author: "I wanted to be able to change their effective area by dragging instead, like
/// we already do with the wet effect"), in the game: where its particles start, stretched along the screen.
/// </summary>
public sealed partial class InGameSuiteTests
{
    /// <summary>
    /// S39: an effect's Area stretches the emitter's shape along the screen's width and height - whichever of its axes lies that
    /// way once the game has turned it - and leaves the particles as big. In the bare place:
    /// <list type="bullet">
    /// <item>RainArea, the game's rain at Area 0.5 x 2. Its falling rain is a rectangle laid flat, so its x is halved and its y,
    /// which goes into the screen, is left alone. Its drops spread across about half as far as RainPlain's (the control) at
    /// one moment, as far as the preview's do. Its splashes' box is half as wide and twice as tall.</item>
    /// <item>GullsArea: the seagulls' sphere three times as wide and half as tall.</item>
    /// <item>DriftArea: ModForge's drifting box half as wide and twice as tall, DriftPlain's the control.</item>
    /// </list>
    /// Every shape is read back from the game's copy and compared with what the editor makes of the same settings.
    /// </summary>
    [Fact]
    public void S39_An_effects_Area_stretches_where_its_particles_start_in_the_game()
    {
        if (Off) return;
        var game = _s.InGame();
        Travel(game, AmbienceToken(InGameSuitePacks.Ambience.BareKey), "_" + InGameSuitePacks.Ambience.BareObject);
        string level = "5_Levels/" + game.Ask("level").Split(' ').Last().Trim();
        string File1(string said) => Regex.Match(said, @"[A-Za-z]:\\.*$").Value.Trim();
        string Copy(string obj) => $"{level}/{obj}/Effect {InGameSuitePacks.Ambience.Id}.{obj}";
        double[] ShapeOf(string id, string path)
        {
            var j = JObject.Parse(File.ReadAllText(File1(game.Ask("particles-json " + id + " " + path))));
            return ((JArray)j["shape"]!["scale"]!).Select(v => (double)v).ToArray();
        }
        string V(double[] v) => string.Join(", ", v.Select(x => x.ToString("0.####", CultureInfo.InvariantCulture)));
        var failures = new List<string>();
        void Same(string what, double[] game, double[] editor)
        {
            _out.WriteLine($"{what}: the game's copy ({V(game)}), the editor's ({V(editor)})");
            for (int i = 0; i < 3; i++)
                if (Math.Abs(game[i] - editor[i]) > 1e-3 * Math.Max(1, Math.Abs(editor[i])))
                    failures.Add($"{what}: the game's shape scale is ({V(game)}), the editor makes it ({V(editor)})");
        }
        static EffectDef Area(string template, float? w, float? h) => new() { Key = "", DisplayName = "", Template = template, AreaWidth = w, AreaHeight = h };
        const float W = InGameSuitePacks.Ambience.AreaW, H = InGameSuitePacks.Ambience.AreaH;

        // The rain: the falling rain (its rectangle laid flat) and the splashes (a box on the screen), against the rain as it is.
        var rainDef = Area(FX.VanillaPrefix + "rain", W, H);
        var falling = GameParticleSystem.Vanilla("rainInside");
        var splashes = GameParticleSystem.Vanilla("rainInsideDrops");
        var plainFalling = ShapeOf("areaplainfall", Copy(InGameSuitePacks.Ambience.RainPlain) + "/CFXR4 Rain Falling");
        var areaFalling = ShapeOf("areafall", Copy(InGameSuitePacks.Ambience.RainArea) + "/CFXR4 Rain Falling");
        var areaSplashes = ShapeOf("areasplash", Copy(InGameSuitePacks.Ambience.RainArea) + "/Particle System");
        Assert.True(V(plainFalling) == V(falling.ShapeScale),
                    $"control: the rain as it is has the shape ({V(plainFalling)}) in the game, not the measured one ({V(falling.ShapeScale)})");
        Same("the rain's falling rain at Area 0.5 x 2", areaFalling, EffectSettingsOnSystem.Apply(falling, rainDef).ShapeScale);
        Same("the rain's splashes at Area 0.5 x 2", areaSplashes, EffectSettingsOnSystem.Apply(splashes, rainDef).ShapeScale);
        if (Math.Abs(areaFalling[1] - plainFalling[1]) > 1e-3)
            failures.Add($"the rain's height went into its depth: its shape's y is {areaFalling[1]}, the game's {plainFalling[1]}");

        // How far across its drops are at one moment, the falling rain's (world x, the camera being square to it), against the rain as
        // it is - and the preview's, at a moment of its own player.
        double Across(string obj)
        {
            var xs = new List<double>();
            bool inFalling = false;
            foreach (var line in File.ReadLines(File1(game.Ask("particles-live " + level + "/" + obj, 60))))
            {
                if (line.StartsWith("== ", StringComparison.Ordinal)) inFalling = line.Contains("/CFXR4 Rain Falling ", StringComparison.Ordinal);
                else if (inFalling && line.StartsWith("p ", StringComparison.Ordinal))
                    xs.Add(Nums(Regex.Match(line, @"worldOwn=(\S+)").Groups[1].Value)[0]);
            }
            Assert.True(xs.Count > 100, $"{obj}'s falling rain has {xs.Count} drops out: too few to measure");
            return xs.Max() - xs.Min();
        }
        double gameRatio = Across(InGameSuitePacks.Ambience.RainArea) / Across(InGameSuitePacks.Ambience.RainPlain);
        static double PreviewAcross(GameParticleSystem s)
        {
            var list = new List<GameParticle>();
            GameParticles.At(s, 6, 11, list);
            return list.Max(p => p.X) - list.Min(p => p.X);
        }
        double previewRatio = PreviewAcross(EffectSettingsOnSystem.Apply(falling, rainDef)) / PreviewAcross(EffectSettingsOnSystem.Apply(falling, Area(FX.VanillaPrefix + "rain", null, null)));
        _out.WriteLine($"the drops across at Area 0.5 against the rain as it is: the game {gameRatio:0.###} times as far, the preview {previewRatio:0.###}");
        // Half, and a little more: the drops drift sideways as they fall, as far whatever the width (the editor's 0.533).
        if (gameRatio < 0.45 || gameRatio > 0.6) failures.Add($"the game's drops at Area 0.5 spread {gameRatio:0.###} times as far across as the rain's own, not half");
        if (Math.Abs(gameRatio - previewRatio) > 0.05) failures.Add($"the drops at Area 0.5 spread {gameRatio:0.###} times as far in the game, {previewRatio:0.###} in the preview");

        // The seagulls' sphere: an ellipse, three times as wide and half as tall.
        var gulls = GameParticleSystem.Vanilla("seagulls");
        Same("the seagulls at Area 3 x 0.5", ShapeOf("areagulls", Copy(InGameSuitePacks.Ambience.GullsArea)),
             EffectSettingsOnSystem.Apply(gulls, Area(FX.VanillaPrefix + "seagulls", InGameSuitePacks.Ambience.GullsAreaW, InGameSuitePacks.Ambience.GullsAreaH)).ShapeScale);

        // ModForge's drifting: its box (17 x 8.5) half as wide and twice as tall; the plain one the control.
        var drift = ShapeOf("areadrift", Copy(InGameSuitePacks.Ambience.DriftArea));
        var driftPlain = ShapeOf("areadriftplain", Copy(InGameSuitePacks.Ambience.DriftPlain));
        _out.WriteLine($"ModForge's drifting: as it is ({V(driftPlain)}), at Area 0.5 x 2 ({V(drift)})");
        Assert.True(Math.Abs(driftPlain[0] - 17) < 1e-3 && Math.Abs(driftPlain[1] - 8.5) < 1e-3, $"control: ModForge's drifting box is ({V(driftPlain)}), not 17 x 8.5");
        if (Math.Abs(drift[0] - 17 * W) > 1e-3 || Math.Abs(drift[1] - 8.5 * H) > 1e-3 || Math.Abs(drift[2] - driftPlain[2]) > 1e-6)
            failures.Add($"ModForge's drifting at Area 0.5 x 2 has the box ({V(drift)}), not ({17 * W}, {8.5 * H}, {driftPlain[2]})");

        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }
}
