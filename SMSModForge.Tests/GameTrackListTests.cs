using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Newtonsoft.Json.Linq;
using SMSModForge.Localization;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.Services.Audio;
using SMSModForge.Shared;
using SMSModForge.Validation;
using SMSModForge.View;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>The game's own tracks on the Music tab (2.0.0, Arco's visual round 2, R4): the list, what a change to one is,
/// and what the pack's checks and the main menu say of two about one.</summary>
public sealed class GameTrackListTests
{
    private static GameTrackList List(params MusicViewModel[] pack)
    {
        var list = new GameTrackList(() => pack, _ => { }, _ => { }, () => { }, _ => { }, _ => { });
        list.Refresh();
        return list;
    }

    [Fact]
    public void EveryTrackIsListedWithWhatItPlays()
    {
        var list = List();
        Assert.Equal(VanillaMusic.All, list.Rows.Select(r => r.Id));
        foreach (var r in list.Rows)
        {
            Assert.True(r.CanPlay, r.Id);
            Assert.DoesNotContain("music.game.", r.Note + r.About);
            Assert.Matches(@", (\d+(\.\d)? s|\d+:\d\d)$", r.About);     // its recording's length is known
        }
        var music = list.Rows.Single(r => r.Id == VanillaMusic.Default);
        Assert.Equal(7, music.About.Split('\n').Length);                // what it does, and its six songs
        Assert.Single(list.Rows.Single(r => r.Id == "Beach").About.Split('\n'));   // control: one recording, one line
        list.FilterText = "shower";
        Assert.Equal(new[] { "Shower", "ShowerQuiet" }, list.View!.Cast<GameTrackRow>().Select(r => r.Id));
    }

    [Fact]
    public void ARowSaysWhatIsHeardInItsPlace()
    {
        MusicViewModel Of(string key, string? changes = null, string? replaces = null)
            => new(new MusicDef { Key = key, DisplayName = key, Changes = changes, Replaces = replaces });
        var softer = Of("softer", changes: "Beach");
        var first = Of("first", replaces: "Mall");
        var last = Of("last", replaces: "Mall");
        var under = Of("under", changes: "Mall");
        var list = List(softer, under, first, last, Of("own"));
        GameTrackRow Row(string id) => list.Rows.Single(r => r.Id == id);
        Assert.Same(softer, Row("Beach").ChangeRecord);
        Assert.Equal(Loc.F("fx.game.changedBy", "name", "softer"), Row("Beach").ChangedBy);
        Assert.Same(last, Row("Mall").ChangeRecord);                    // the last the game builds
        Assert.Equal(Loc.F("music.game.replacedBy", "name", "last"), Row("Mall").ChangedBy);
        Assert.Null(Row("Suburban").ChangeRecord);                      // control
        Assert.Equal(Loc.F("music.game.heading", "count", VanillaMusic.All.Count, "changed", 2), list.Heading);
    }

    /// <summary>A mark is set on the editor's copy and read on the game's recording: the two must be as long, or it would loop
    /// somewhere else in the game.</summary>
    [Fact]
    public void TheCopiesAreAsLongAsTheGamesRecordings()
    {
        double worst = 0;
        foreach (string song in VanillaMusic.AllSongs)
        {
            double copy = AudioData.Load(VanillaMusic.PreviewOf(song)!).Seconds, game = VanillaSounds.Find(song)!.Seconds;
            worst = Math.Max(worst, Math.Abs(copy - game));
            Assert.True(Math.Abs(copy - game) <= 0.06, $"{song}: the copy is {copy:0.000} s, the game's {game:0.000} s");
        }
        Assert.True(Math.Abs(VanillaSounds.Find("shower")!.Seconds - VanillaSounds.Find("Rich and Luxury")!.Seconds) > 0.06, "control: two that differ are told apart (worst " + worst + ")");
    }

    [Fact]
    public void AChangeIsKeptAsTimesTheGames_AndWritesOnlyWhatItSets()
    {
        var def = new MusicDef { Key = "driving", Changes = "Driving" };
        var vm = new MusicViewModel(def);
        Assert.Equal(1, vm.VolumeValue);
        Assert.Equal("1.0", vm.VolumeText);
        vm.VolumeText = "2";
        vm.Speed = 1.25;
        Assert.Equal((2f, 1.25), (def.Volume, def.Speed));
        Assert.Equal(GameLoudness.Mixer * 0.75f * 2, GameLoudness.GameTrack("Driving", def.Volume), 5);
        var written = JObject.FromObject(def);
        Assert.Equal("Driving", (string?)written["changes"]);
        vm.VolumeValue = 1;
        vm.Speed = 1;
        Assert.Null(def.Volume);
        Assert.Null(def.Speed);
        // Control: a track of the pack's keeps its AudioSource's volume, and writes neither field.
        var own = new MusicViewModel(new MusicDef { Key = "own" }) { VolumeValue = 2 };
        Assert.Equal(1f, own.Model.Volume);
        Assert.Null(JObject.FromObject(own.Model)["changes"]);
        Assert.Null(JObject.FromObject(own.Model)["speed"]);

        // Let go of, it is as loud as it was beside a track's own level, and its marks in the game's recording go.
        vm.VolumeValue = 2; vm.Speed = 1.5; def.LoopFrom = 3;
        vm.LetGoOfTheGames();
        Assert.Equal((null, 1f, null, null), (def.Changes, def.Volume, def.Speed, def.LoopFrom));
        Assert.Equal(2, vm.VolumeValue);
    }

    [Fact]
    public void ThePackCheckAndTheMenuSayWhatIsNotHeard()
    {
        var pack = PackRepository.CreateEmpty("tracks.pack");
        MusicDef Add(string key, string? changes = null, string? replaces = null)
        {
            var m = new MusicDef { Key = key, DisplayName = key, Changes = changes, Replaces = replaces, AudioPath = changes == null ? "Audio/x.ogg" : "" };
            pack.Music.Add(m);
            return m;
        }
        Add("fine", changes: "Beach");
        Add("nowhere", changes: "NoSuchTrack");
        Add("again", changes: "Beach");
        Add("stand-in", replaces: "Mall");
        Add("unheard", changes: "Mall");
        var said = PackValidator.Validate(pack, Path.GetTempPath()).Where(i => i.Code?.StartsWith("music.") == true).Select(i => (i.Code!, i.Where)).ToHashSet();
        Assert.Contains(("music.noGameTrack", "music[nowhere].changes"), said);
        Assert.Contains(("music.changedTwice", "music[again].changes"), said);
        Assert.Contains(("music.changedAndReplaced", "music[unheard].changes"), said);
        Assert.DoesNotContain(said, s => s.Where.Contains("[fine]"));     // control

        // Two packs: each setting something else of one track is no conflict, both setting one is.
        static JObject Pack(string id, params (string Field, JToken Value)[] sets)
        {
            var m = new JObject { ["key"] = id, ["changes"] = "Beach", ["audioPath"] = "" };
            foreach (var (f, v) in sets) m[f] = v;
            return new JObject { ["packId"] = id, ["music"] = new JArray(m) };
        }
        Assert.Equal(0, GameSoundListTests.ConflictsOf(Pack("a", ("volume", 0.5)), Pack("b", ("speed", 1.5))));
        Assert.Equal(1, GameSoundListTests.ConflictsOf(Pack("a", ("volume", 0.5)), Pack("b", ("volume", 2))));
    }
}

/// <summary>The same on screen, in both looks.</summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class GameTrackTabTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-gametrack-" + Guid.NewGuid().ToString("N"));
    public GameTrackTabTests(ITestOutputHelper o) { _out = o; Directory.CreateDirectory(_dir); }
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

    private static void Settle(Window window) { window.UpdateLayout(); WindowHarness.Pump(); window.UpdateLayout(); }

    private static void Shoot(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("SMSMODFORGE_SHOT_DIR") is not { Length: > 0 } dir) return;
        var root = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
        var bmp = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(root);
        Directory.CreateDirectory(dir);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bmp));
        using var f = File.Create(Path.Combine(dir, name + ".png"));
        png.Save(f);
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Neon")]
    public void HearOne_ChangeIt_MarkItsLoop_AndTheGamesIsBackWhenItGoes(string theme)
    {
        Directory.CreateDirectory(Path.Combine(_dir, "Audio"));
        new AudioData(new[] { new float[8000] }, 8000).WriteWav(Path.Combine(_dir, "Audio", "calm.wav"));
        var pack = PackRepository.CreateEmpty("gametrack.pack");
        pack.Music.Add(new MusicDef { Key = "calm", DisplayName = "Calm", AudioPath = "Audio/calm.wav" });
        var talk = new DialogueDef { Key = "talk", Nodes = { new DialogueNodeDef { Id = 1 } } };
        talk.Nodes[0].ActionsOnStart.Add(new NodeActionDef { Type = NodeActionTypes.Music, Params = { ["music"] = "Shower" } });
        pack.Dialogues.Add(talk);
        PackRepository.Save(pack, _dir);
        WindowHarness.Run(window =>
        {
            var before = ThemeManager.Current;
            try
            {
                ThemeManager.Apply(ThemeManager.All.First(t => t.Name == theme));
                var vm = (MainViewModel)window.DataContext;
                window.Width = 1600; window.Height = 1000;
                vm.OpenPackFromPath(_dir);
                vm.SelectedTabIndex = MainTab.Music;
                Settle(window);

                T Named<T>(string name) where T : FrameworkElement => (T)window.FindName(name);
                void Press(Button b) { Assert.True(b.IsVisible && b.IsEnabled, b.Name); b.Command.Execute(b.CommandParameter); Settle(window); }
                var player = vm.MusicPreviewPlayer;
                var list = Under<ListBox>(Named<FrameworkElement>("GameMusicPanel")).Single();
                var card = Named<FrameworkElement>("GameTrackCard");
                var changes = Named<FrameworkElement>("ChangedGameTrackBox");
                var speed = Named<Slider>("GameTrackSpeed");
                GameTrackRow Row(string id) => vm.GameTracks.Rows.Single(r => r.Id == id);
                SfxEditorViewModel Strip()
                {
                    var e = vm.MusicEditor!;
                    for (int i = 0; i < 400 && e.Current == null; i++) WindowHarness.Wait(TimeSpan.FromMilliseconds(20));
                    Assert.NotNull(e.Current);
                    Settle(window);
                    return e;
                }
                int Sliders() => Under<Slider>(Named<FrameworkElement>("MusicEditorBox")).Count(s => s.IsVisible);
                Button Cut() => Under<Button>(Named<FrameworkElement>("MusicEditorBox")).Single(b => b.Command == vm.MusicEditor!.SplitCommand);

                Assert.Equal(VanillaMusic.All.Count, list.Items.Count);
                Assert.Equal("calm", vm.SelectedMusic?.Key);
                Assert.False(card.IsVisible || changes.IsVisible || speed.IsVisible);   // control: one of the pack's own
                Strip();
                Assert.True(Cut().IsVisible);
                Assert.Equal(6, Sliders());
                Assert.True(Named<FrameworkElement>("MusicReplacesTick").IsVisible);

                // Picked: its card takes the pane, and plays it as the game does.
                list.SelectedItem = Row("Shower");
                Settle(window);
                Assert.True(card.IsVisible && card.ActualHeight > 120);
                Assert.Null(vm.SelectedMusic);
                Press(Named<Button>("PlayGameTrackButton"));
                Assert.Equal("shower.ogg", Path.GetFileName(player.LastPlayedFile));
                Assert.Equal(GameLoudness.Music(0.5f), player.LastVolume!.Value, 5);
                Shoot(window, "gametrack-card-" + theme);

                // Its button makes the record that changes it: the game's recording on the strip, to mark and not to cut.
                Press(Named<Button>("ChangeGameTrackButton"));
                var def = Assert.Single(vm.Pack.Music, m => m.Changes != null);
                Assert.Equal("Shower", def.Changes);
                Assert.Same(def, vm.SelectedMusic?.Model);
                Assert.False(card.IsVisible);
                Assert.True(changes.IsVisible && speed.IsVisible);
                Assert.Same(Row("Shower"), list.SelectedItem);
                Assert.False(Named<FrameworkElement>("MusicReplacesTick").IsVisible);
                Assert.Single(vm.MusicKeyOptions, o => o == "Shower");  // the game's: nothing switches to the change by name
                Assert.DoesNotContain(def.Key, vm.MusicKeyOptions.Where(o => o != "Shower"));
                Assert.Contains("calm", vm.MusicKeyOptions);            // control
                Assert.Single(vm.SelectedMusicUses);                    // the line that switches to the game's track
                var strip = Strip();
                double long_ = VanillaSounds.Find("shower")!.Seconds;
                Assert.InRange(strip.Length, long_ - 0.06, long_ + 0.06);
                Assert.False(Cut().IsVisible);
                Assert.Equal(0, Sliders());

                strip.Cursor = 2;
                var from = Under<Button>(Named<FrameworkElement>("MusicEditorBox")).Single(b => b.Command == strip.LoopFromCursorCommand);
                Press(from);
                speed.Value = 2;
                vm.SelectedMusic!.VolumeValue = 0.5;
                vm.SelectedMusic.FadeIn = 1.5;
                Settle(window);
                Assert.Equal((2.0, 2.0, 0.5f, 1.5), (def.LoopFrom, def.Speed, def.Volume, def.FadeIn));
                // The longest of the labels beside the sliders is drawn whole (it was cut at 140 until 2.0.0).
                Assert.Null(VisualTreeHelper.GetClip(Named<TextBlock>("MusicFadeOutLabel")));
                Assert.True(Named<TextBlock>("MusicFadeOutLabel").ActualWidth > 140);
                Shoot(window, "gametrack-record-" + theme);
                vm.PlayMusicCommand.Execute(null);
                for (int i = 0; i < 400 && strip.IsPreparing; i++) WindowHarness.Wait(TimeSpan.FromMilliseconds(20));
                var played = player.LastPlayed!.Value;
                Assert.Equal(strip.Length / 2, played.Sound.Seconds, 1);             // twice as fast
                Assert.Equal(GameLoudness.Music(0.25f), player.LastVolume!.Value, 5);
                Assert.Equal(1.0, strip.LoopFrames(played.Sound)!.Value.Start / (double)played.Sound.SampleRate, 2);   // the mark, at that speed
                Press(Named<Button>("HearGameTrackButton"));                         // and the game's, to hear it against
                Assert.Equal(GameLoudness.Music(0.5f), player.LastVolume!.Value, 5);

                // A copy of it is a track of the pack's own: two cannot change the same one.
                typeof(MainViewModel).GetMethod("DuplicateActiveItem", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(vm, null);
                Settle(window);
                Assert.Single(vm.Pack.Music, m => m.Changes != null);
                Assert.Equal(3, vm.Pack.Music.Count);

                // The one that picks among songs has no strip, and says so.
                list.SelectedItem = Row(VanillaMusic.Default);
                Settle(window);
                Press(Named<Button>("ChangeGameTrackButton"));
                Assert.Equal(VanillaMusic.Default, vm.SelectedMusic!.Model.Changes);
                Assert.Null(vm.MusicEditor);
                Assert.True(vm.SelectedMusic.SaysNoLoopPart);
                Shoot(window, "gametrack-random-" + theme);

                // The card's other button: one of the pack's in its place.
                list.SelectedItem = Row("Mall");
                Settle(window);
                Press(Named<Button>("ReplaceGameTrackButton"));
                Assert.Equal("Mall", vm.SelectedMusic!.Replaces);
                Assert.False(vm.SelectedMusic.ChangesGame);
                Assert.Same(vm.SelectedMusic, Row("Mall").ChangeRecord);

                // Taken away, the game's is its own again.
                vm.SelectedMusic = vm.Music.Single(m => m.Model == def);
                vm.RemoveMusicCommand.Execute(null);
                Settle(window);
                Assert.False(Row("Shower").IsChanged);
            }
            finally { ThemeManager.Apply(before); }
        });
    }
}
