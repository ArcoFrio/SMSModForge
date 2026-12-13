using System;
using System.IO;
using System.Linq;
using System.Windows.Controls;
using SMSModForge.Model;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// Going from scene to scene changes no scene's frame (2.0.0, Arco's visual round: "when switching between records,
/// the AnisRapiAffection01Scene01 one gets set back to Vanilla frame randomly"). The two Frame choices are one group;
/// moving to a scene with one of the game's frames ticked "Vanilla frame" while "Custom frame" was still bound to the
/// scene being left, and its being unticked was written into that scene as a switch to the game's frame - its picture
/// set aside, and its game frame, never seen in this session, lost.
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class SceneFrameKeptTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-sceneframe-kept-" + Guid.NewGuid().ToString("N"));

    public SceneFrameKeptTests(ITestOutputHelper o) { _out = o; Directory.CreateDirectory(_dir); }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    /// <summary>
    /// Three scenes - a frame of the pack's own with a game frame left beside it (as Arco's AnisRapi scene has), one
    /// of the pack's own alone, one of the game's - visited in every order, twice over, in both looks: every scene's
    /// frames are what they were saved with, and the toggle shows each one's own choice.
    /// </summary>
    [Theory]
    [InlineData("Light")]
    [InlineData("Neon")]
    public void MovingBetweenScenesChangesNoScenesFrame(string theme)
    {
        var pack = PackRepository.CreateEmpty("frames.pack");
        pack.Scenes.Add(new SceneDef { Key = "both", DisplayName = "Both", VanillaFrame = "SexyFrame.png", CustomFrameSprite = "UI/SharingFrame.png" });
        pack.Scenes.Add(new SceneDef { Key = "own", DisplayName = "Own", CustomFrameSprite = "UI/Own.png" });
        pack.Scenes.Add(new SceneDef { Key = "game", DisplayName = "Game", VanillaFrame = "PhotoFrame.png" });
        PackRepository.Save(pack, _dir);

        WindowHarness.Run(window =>
        {
            var before = Services.ThemeManager.Current;
            try
            {
                Services.ThemeManager.Apply(Services.ThemeManager.All.First(t => t.Name == theme));
                var vm = (MainViewModel)window.DataContext;
                vm.OpenPackFromPath(_dir);
                vm.SelectedTabIndex = MainTab.Scenes;
                WindowHarness.Pump();
                var game = (RadioButton)window.FindName("SceneFrameGame");
                var own = (RadioButton)window.FindName("SceneFrameOwn");
                var expected = vm.Scenes.ToDictionary(s => s.Key, s => (s.Model.VanillaFrame, s.Model.CustomFrameSprite));

                string[] walk = { "both", "game", "own", "game", "both", "own", "both", "game", "own", "both" };
                foreach (string key in walk.Concat(walk.Reverse()))
                {
                    vm.SelectedScene = vm.Scenes.Single(s => s.Key == key);
                    WindowHarness.Pump(); window.UpdateLayout(); WindowHarness.Pump();
                    foreach (var scene in vm.Scenes)
                        Assert.True(expected[scene.Key] == (scene.Model.VanillaFrame, scene.Model.CustomFrameSprite),
                            $"{theme}: at '{key}', scene '{scene.Key}' holds ({scene.Model.VanillaFrame}, {scene.Model.CustomFrameSprite}), "
                            + $"saved with {expected[scene.Key]}");
                    bool isOwn = vm.SelectedScene!.Model.CustomFrameSprite != null;
                    Assert.True(own.IsChecked == isOwn && game.IsChecked == !isOwn, $"{theme}: at '{key}' the toggle shows the other choice");
                }
            }
            finally { Services.ThemeManager.Apply(before); }
        });
    }
}
