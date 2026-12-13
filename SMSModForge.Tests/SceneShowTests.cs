using System;
using System.IO;
using System.Linq;
using System.Windows.Controls;
using Newtonsoft.Json.Linq;
using SMSModForge.Model;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;
using FX = SMSModForge.Shared.Effects;
using Show = SMSModForge.Shared.SceneShow;

namespace SMSModForge.Tests;

/// <summary>
/// What a scene does as it appears, its sound and its effect chosen apart (2026-12-08, Shared.SceneShow). Measured
/// in the game: the "kiss" signal plays kiss1/kiss2 and shows the pink flash, "flash" plays the camera's pop and
/// shows the white one; a pack's own scene is made from a prototype whose trigger raises "kiss".
/// </summary>
public sealed class SceneShowRuleTests
{
    [Theory]
    // A pack written before: exactly what it did.
    [InlineData("Kiss", null, null, "kiss", "signal kiss")]
    [InlineData("Flash", null, null, "kiss", "signal flash")]
    [InlineData("Silent", null, null, "kiss", "nothing")]
    [InlineData("None", null, null, "kiss", "keep")]
    [InlineData(null, null, null, "kiss", "nothing")]            // a pack's scene with no sound: Silent
    // The sound and the effect a signal does anyway: still the signal, as the game raises it.
    [InlineData("Kiss", null, FX.PinkFlash, "kiss", "signal kiss")]
    [InlineData("Flash", null, FX.CameraFlash, "kiss", "signal flash")]
    [InlineData("None", null, FX.PinkFlash, "kiss", "keep")]
    // Apart: the sound of one, the effect of the other, or none.
    [InlineData("Kiss", null, "", "kiss", "sound kiss, skip")]
    [InlineData("Kiss", null, FX.CameraFlash, "kiss", "sound kiss, effect " + FX.CameraFlash + ", skip")]
    [InlineData("Silent", null, FX.PinkFlash, "kiss", "effect " + FX.PinkFlash + ", skip")]
    [InlineData("None", null, "", "kiss", "sound kiss, skip")]
    [InlineData("Silent", "door-knock", null, "kiss", "clip door-knock, skip")]
    [InlineData("Silent", "door-knock", FX.PinkFlash, "kiss", "clip door-knock, effect " + FX.PinkFlash + ", skip")]
    [InlineData("Silent", "", "", "kiss", "nothing")]
    [InlineData("Silent", null, "mySparkles", "kiss", "effect mySparkles, skip")]
    public void APacksOwnScene(string? mode, string? clip, string? effect, string own, string expected)
        => Assert.Equal(expected, Describe(Show.For(mode, clip, effect, own)));

    [Theory]
    // One of the game's scenes, whose own signal is "flash" (a photo), or none at all.
    [InlineData("None", null, null, "flash", "keep")]
    [InlineData("None", null, FX.CameraFlash, "flash", "keep")]
    [InlineData("None", null, FX.PinkFlash, "flash", "sound flash, effect " + FX.PinkFlash + ", skip")]
    [InlineData("None", null, null, null, "keep")]
    [InlineData("None", null, FX.PinkFlash, null, "effect " + FX.PinkFlash + ", skip")]
    [InlineData(null, null, null, "flash", "keep")]               // a game scene with no sound: None
    [InlineData("Silent", null, null, "flash", "nothing")]
    public void OneOfTheGamesScenes(string? mode, string? clip, string? effect, string? own, string expected)
        => Assert.Equal(expected, Describe(Show.For(mode, clip, effect, own, missing: "None")));

    [Fact]
    public void TheSignalsAreWhatTheGameMeasured()
    {
        Assert.Equal(new[] { "kiss1", "kiss2" }, Show.KissClips);
        Assert.Equal(0.5f, Show.KissVolume);
        Assert.Equal(FX.PinkFlash, Show.EffectOf(Show.Kiss));
        Assert.Equal(FX.CameraFlash, Show.EffectOf(Show.Flash));
        // Control: a signal that is neither shows nothing.
        Assert.Equal("", Show.EffectOf("FadeUI"));
        Assert.Equal("", Show.EffectOf(null!));
    }

    private static string Describe(Show.Plan p)
    {
        if (p.Keep) return "keep";
        if (p.Signal != null) return "signal " + p.Signal;
        var parts = new System.Collections.Generic.List<string>();
        if (p.SoundOf != null) parts.Add("sound " + p.SoundOf);
        if (p.Clip != null) parts.Add("clip " + p.Clip);
        if (p.Effect != null) parts.Add("effect " + p.Effect);
        if (p.SkipCheck) parts.Add("skip");
        return parts.Count == 0 ? "nothing" : string.Join(", ", parts);
    }
}

[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class SceneShowOnScreenTests
{
    private readonly ITestOutputHelper _out;
    public SceneShowOnScreenTests(ITestOutputHelper o) => _out = o;

    [Fact]
    public void TheSoundAndEffectBoxesAreGrouped_AndEachChoiceIsSavedApart()
    {
        string root = Path.Combine(Path.GetTempPath(), "smsmodforge-sceneshow-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var pack = PackRepository.CreateEmpty("sceneshow.pack");
            pack.Sfx.Add(new SfxDef { Key = "myChime", DisplayName = "My chime" });
            pack.Effects.Add(new EffectDef { Key = "mySparkles", DisplayName = "My sparkles", Template = FX.ForgePrefix + "burst" });
            PackRepository.Save(pack, root);
            WindowHarness.Run(window =>
            {
                var vm = (MainViewModel)window.DataContext;
                vm.OpenPackFromPath(root);
                WindowHarness.Pump();
                var tabs = (TabControl)window.FindName("MainTabs");
                for (int i = 0; i < tabs.Items.Count; i++)
                    if (tabs.Items[i] is TabItem t && (t.Header as string) == Localization.Loc.T("scenes.scenes")) tabs.SelectedIndex = i;
                WindowHarness.Pump();
                vm.AddSceneCommand.Execute(null);
                WindowHarness.Pump();
                window.UpdateLayout();
                var scene = vm.SelectedScene!;
                var sound = (ComboBox)window.FindName("SceneSound");
                var effect = (ComboBox)window.FindName("SceneEffect");
                Assert.True(sound.IsVisible && effect.IsVisible);

                // Grouped: the scenes' own, the game's, the pack's - in that order, with a note beside the game's.
                var sounds = sound.Items.Cast<SceneShowOption>().ToList();
                var headings = sounds.Select(o => o.Group).Distinct().ToList();
                Assert.Equal(new[]
                {
                    Localization.Loc.T("scenes.sound.group.scenes"), Localization.Loc.T("scenes.sound.group.game"),
                    OptionGroups.ThisPack,
                }, headings);
                Assert.Equal(3, sounds.Count(o => o.Group == headings[0]));          // Kiss, Camera flash, Silent: no None
                Assert.DoesNotContain(sounds, o => o.Value == SceneShowOptions.ModeToken + SceneSoundMode.None);
                Assert.Contains(sounds, o => o.Value == SceneShowOptions.ClipToken + "kiss1" && o.Note.Length > 0);
                Assert.Contains(sounds, o => o.Value == SceneShowOptions.ClipToken + "myChime" && o.Group == headings[2]);
                var effects = effect.Items.Cast<SceneShowOption>().ToList();
                Assert.Equal(FX.PinkFlash, effects[0].Value);
                Assert.Equal(FX.CameraFlash, effects[1].Value);
                Assert.Equal("", effects[2].Value);
                Assert.Contains(effects, o => o.Value == FX.VanillaPrefix + "heartShower");
                Assert.Contains(effects, o => o.Value == "mySparkles" && o.Label == "My sparkles");

                // A new scene is a Kiss: the pink flash comes with it, as before - and nothing extra is written.
                Assert.Equal(SceneSoundMode.Kiss, scene.Model.Sound);
                Assert.Equal(FX.PinkFlash, Assert.IsType<SceneShowOption>(effect.SelectedItem).Value);
                Assert.Null(scene.Model.Effect);

                // Silent: no sound, and the pink flash stays - the effect is no longer the sound's.
                vm.Undo.Checkpoint();
                sound.SelectedValue = SceneShowOptions.ModeToken + SceneSoundMode.Silent;
                WindowHarness.Pump();
                Assert.Equal(SceneSoundMode.Silent, scene.Model.Sound);
                Assert.Equal(FX.PinkFlash, scene.Model.Effect);
                Assert.Equal(FX.PinkFlash, Assert.IsType<SceneShowOption>(effect.SelectedItem).Value);
                // Kiss again: the pink flash is Kiss's own, so nothing of the scene's own is written.
                sound.SelectedValue = SceneShowOptions.ModeToken + SceneSoundMode.Kiss;
                WindowHarness.Pump();
                Assert.Null(scene.Model.Effect);

                // The pack's own sound: it replaces Kiss's, and the pink flash stays.
                vm.Undo.Checkpoint();
                sound.SelectedValue = SceneShowOptions.ClipToken + "myChime";
                WindowHarness.Pump();
                Assert.Equal("myChime", scene.Model.SoundClip);
                Assert.Equal(SceneSoundMode.Silent, scene.Model.Sound);
                Assert.Equal(FX.PinkFlash, scene.Model.Effect);
                Assert.Equal(FX.PinkFlash, Assert.IsType<SceneShowOption>(effect.SelectedItem).Value);

                // The pack's own effect instead.
                vm.Undo.Checkpoint();
                effect.SelectedValue = "mySparkles";
                WindowHarness.Pump();
                Assert.Equal("mySparkles", scene.Model.Effect);

                // Saved for real: the two choices, and the plugin's rule reads them as two parts.
                PackRepository.Save(vm.Pack, root);
                var saved = JObject.Parse(File.ReadAllText(Path.Combine(root, PackRepository.ManifestFileName)));
                var written = saved["scenes"]!.Single(s => (string?)s["key"] == scene.Key);
                _out.WriteLine("saved: " + written.ToString(Newtonsoft.Json.Formatting.None));
                Assert.Equal("myChime", (string?)written[Show.ClipField]);
                Assert.Equal("mySparkles", (string?)written[Show.EffectField]);
                var plan = Show.For((string?)written[Show.SoundField], (string?)written[Show.ClipField], (string?)written[Show.EffectField], Show.Kiss);
                Assert.Equal("myChime", plan.Clip);
                Assert.Equal("mySparkles", plan.Effect);
                Assert.Null(plan.Signal);

                // Ctrl+Z (the window's): the pink flash again, in the box too.
                RealKeys.Press(window, System.Windows.Input.Key.Z, System.Windows.Input.ModifierKeys.Control);
                WindowHarness.Pump();
                Assert.Equal(FX.PinkFlash, vm.SelectedScene!.Model.Effect);
                Assert.Equal(FX.PinkFlash, Assert.IsType<SceneShowOption>(effect.SelectedItem).Value);
            });
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }
}
