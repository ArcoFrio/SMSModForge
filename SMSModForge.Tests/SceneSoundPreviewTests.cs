using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using NAudio.Vorbis;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.Services.Audio;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;
using Show = SMSModForge.Shared.SceneShow;

namespace SMSModForge.Tests;

/// <summary>
/// Arco's visual round 2, the Scenes tab: "Could we add a preview button right next to the Sound field just so we can
/// hear it?" What the scene plays as it appears, from the pack's own sound or the editor's copy of the game's.
/// </summary>
public sealed class SceneSoundPreviewTests
{
    private readonly ITestOutputHelper _out;
    public SceneSoundPreviewTests(ITestOutputHelper o) => _out = o;

    [Fact]
    public void EveryGameSoundHasACopyToHear()
    {
        var offered = SceneShowOptions.Sounds(null, Array.Empty<string>())
            .Where(o => o.Value.StartsWith(SceneShowOptions.ClipToken, StringComparison.Ordinal))
            .Select(o => o.Value.Substring(SceneShowOptions.ClipToken.Length))
            .Concat(Show.KissClips).Append(Show.CameraClip).Distinct().ToList();
        // The Scenes tab's box offers sixteen, the kisses and the camera's pop among them; the SFX tab lists them all.
        Assert.Equal(16, offered.Count);
        Assert.Equal(255, VanillaSounds.Recordings.Count);
        Assert.All(offered, name => Assert.NotNull(VanillaSounds.Find(name)));
        long bytes = 0;
        foreach (var game in VanillaSounds.Recordings)
        {
            string? copy = VanillaSounds.PreviewOf(game.Name);
            Assert.True(copy != null, "no copy of the game's " + game.Name);
            using var reader = new VorbisWaveReader(copy);
            double lasts = VanillaSounds.IsSample(game) ? VanillaSounds.SampleSeconds : game.Seconds;
            Assert.True(Math.Abs(reader.TotalTime.TotalSeconds - lasts) < 0.1, $"{game.Name}: {reader.TotalTime.TotalSeconds:0.00} s of {lasts:0.00}");
            if (VanillaSounds.PreviewFileOf(game.Name) == copy) bytes += new FileInfo(copy).Length;
        }
        _out.WriteLine($"{VanillaSounds.All.Count} copies of their own, {bytes / 1024} KB; {VanillaSounds.Recordings.Count(VanillaSounds.IsSample)} of them only the beginning");
        Assert.InRange(bytes, 1, 12 << 20);   // part of every download
        // The control: a name that is none of the game's has none.
        Assert.Null(VanillaSounds.PreviewOf("No Such Sound"));
    }

    /// <summary>
    /// Makes the copies from the game's own files, into the repository's Resources/VanillaSounds: set
    /// <c>SMSMODFORGE_MAKE_GAME_SOUNDS</c> to the game's extracted AudioClip folder (1.8E). Optional:
    /// <c>SMSMODFORGE_GAME_SOUNDS_QUALITY</c> (Vorbis quality, -0.1 to 1; 0.2 by default). Does nothing otherwise.
    /// </summary>
    [Fact]
    public void Make_the_copies_from_the_games_files()
    {
        string? from = Environment.GetEnvironmentVariable("SMSMODFORGE_MAKE_GAME_SOUNDS");
        if (string.IsNullOrWhiteSpace(from))
        {
            _out.WriteLine("SMSMODFORGE_MAKE_GAME_SOUNDS not set; nothing made.");
            return;
        }
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        float quality = float.TryParse(Environment.GetEnvironmentVariable("SMSMODFORGE_GAME_SOUNDS_QUALITY"),
            System.Globalization.NumberStyles.Float, inv, out var q) ? q : 0.2f;
        string to = Path.Combine(GameRun.RepoRoot(), "SMSModForge", "Resources", "VanillaSounds");
        Directory.CreateDirectory(to);
        long before = 0, after = 0;
        foreach (string name in VanillaSounds.All)
        {
            string source = Path.Combine(from, name + ".ogg");
            Assert.True(File.Exists(source), "not in the game's files: " + source);
            var sound = AudioData.Load(source);
            // A long one's beginning, faded out over its last second so it reads as a sample rather than as a cut.
            if (VanillaSounds.IsSample(VanillaSounds.Find(name)!))
            {
                int frames = sound.FrameAt(VanillaSounds.SampleSeconds), fade = sound.SampleRate;
                sound = new AudioData(sound.Channels.Select(c => c.Take(frames).Select((s, i) => s * Math.Min(1f, (frames - i) / (float)fade)).ToArray()).ToArray(), sound.SampleRate);
            }
            string target = Path.Combine(to, name + ".ogg");
            sound.WriteOgg(target, quality);
            long a = new FileInfo(source).Length, b = new FileInfo(target).Length;
            before += a; after += b;
            _out.WriteLine($"{name}: {sound.Seconds:0.0} s, {sound.ChannelCount} ch, {sound.SampleRate} Hz - {a / 1024} KB to {b / 1024} KB");
        }
        _out.WriteLine($"{VanillaSounds.All.Count} sounds: {before / 1024} KB to {after / 1024} KB at quality {quality}");
    }
}

/// <summary>The play button beside the Sound box, in the window.</summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class SceneSoundPlayButtonTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-scenesound-" + Guid.NewGuid().ToString("N"));

    public SceneSoundPlayButtonTests(ITestOutputHelper o)
    {
        _out = o;
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static void Press(Button b) => ((IInvokeProvider)new ButtonAutomationPeer(b).GetPattern(PatternInterface.Invoke)!).Invoke();

    private static void Settle(Window window) { WindowHarness.Pump(); window.UpdateLayout(); WindowHarness.Pump(); }

    private static void InLook(string theme, Action body)
    {
        var was = ThemeManager.Current;
        try
        {
            ThemeManager.Apply(ThemeManager.All.First(t => t.Name == theme));
            body();
        }
        finally { ThemeManager.Apply(was); }
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Neon")]
    public void TheButtonBesideTheSoundBox_PlaysWhatTheSceneWillPlay(string theme)
    {
        Directory.CreateDirectory(Path.Combine(_dir, "Audio"));
        new AudioData(new[] { new float[8000] }, 8000).WriteWav(Path.Combine(_dir, "Audio", "boom.wav"));
        var pack = PackRepository.CreateEmpty("scenesound.pack");
        pack.Sfx.Add(new SfxDef { Key = "boom", AudioPath = "Audio/boom.wav" });
        pack.Scenes.Add(new SceneDef { Key = "hug", Sound = SceneSoundMode.Kiss });
        PackRepository.Save(pack, _dir);

        WindowHarness.Run(window => InLook(theme, () =>
        {
            window.Width = 1600; window.Height = 1000;
            var vm = (MainViewModel)window.DataContext;
            vm.OpenPackFromPath(_dir);
            vm.SelectedTabIndex = MainTab.Scenes;
            vm.SelectedScene = vm.Scenes.Single();
            Settle(window);
            var player = vm.MusicPreviewPlayer;
            var play = (Button)window.FindName("SceneSoundPlay");
            var box = (ComboBox)window.FindName("SceneSound");
            Assert.True(play.IsVisible, "no play button by the Sound box");
            // Beside the box, on its line.
            var b = box.TransformToAncestor(window).TransformBounds(new Rect(0, 0, box.ActualWidth, box.ActualHeight));
            var p = play.TransformToAncestor(window).TransformBounds(new Rect(0, 0, play.ActualWidth, play.ActualHeight));
            _out.WriteLine($"{theme}: box {b}, button {p}");
            Assert.InRange(p.Left, b.Right, b.Right + 12);
            Assert.True(p.Top < b.Bottom && p.Bottom > b.Top, "the button is not on the box's line");

            string Heard() { Press(play); Settle(window); return Path.GetFileNameWithoutExtension(player.LastPlayedFile ?? ""); }

            // A kiss, as the game's scenes play it: kiss1 or kiss2 at half volume - in turn here.
            Assert.Equal("kiss1", Heard());
            Assert.Equal(GameLoudness.Sfx(Show.KissVolume), player.LastVolume);
            Assert.Equal("kiss2", Heard());
            // The camera's pop.
            box.SelectedValue = SceneShowOptions.ModeToken + SceneSoundMode.Flash;
            Settle(window);
            Assert.Equal(Show.CameraClip, Heard());
            // One of the game's, from the editor's copy.
            box.SelectedValue = SceneShowOptions.ClipToken + "door-knock";
            Settle(window);
            Assert.Equal("door-knock", Heard());
            Assert.StartsWith(VanillaSounds.PreviewFolder, player.LastPlayedFile);
            // One of the pack's own.
            box.SelectedValue = SceneShowOptions.ClipToken + "boom";
            Settle(window);
            Assert.Equal("boom", Heard());
            Assert.StartsWith(_dir, player.LastPlayedFile);
            // The control: Silent has nothing to hear.
            box.SelectedValue = SceneShowOptions.ModeToken + SceneSoundMode.Silent;
            Settle(window);
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
            Settle(window);
            Assert.False(play.IsEnabled, "the play button is on for a silent scene");
            player.Stop();
        }));
    }
}
