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

/// <summary>The game's own recordings on the SFX tab (2.0.0, Arco's visual round 2, R4): the list, what a change does to a
/// recording, and what the pack's checks and the main menu say of two that change one.</summary>
public sealed class GameSoundListTests
{
    private static GameSoundList List(params SfxViewModel[] pack)
    {
        var list = new GameSoundList(() => pack, _ => { }, _ => { }, () => { }, _ => { });
        list.Refresh();
        return list;
    }

    [Fact]
    public void EveryRecordingIsListedByWhatItIsFor()
    {
        var list = List();
        Assert.Equal(255, list.Rows.Count);
        Assert.Equal(255, list.Rows.Select(r => r.Id).Distinct().Count());
        Assert.Equal(VanillaSounds.Groups.Select(g => Loc.T("sfx.game.group." + g)), list.Rows.Select(r => r.Where).Distinct());
        foreach (var r in list.Rows)
        {
            Assert.True(r.CanPlay, r.Id);
            Assert.Matches(@"^(\d+(\.\d)? s|\d+:\d\d)$", r.Note);
            Assert.DoesNotContain("sfx.game.", r.Where + r.Note + r.About + r.PlayedBy);   // a key with no text shows as itself
        }
        Assert.Contains("sfx.game.", Loc.T("sfx.game.nothingLikeThis"));   // control
        // Found by a word of its name, its group's, or where the game has what plays it.
        list.FilterText = "kiss";
        Assert.Equal(new[] { "kiss1", "kiss2" }, list.View!.Cast<GameSoundRow>().Select(r => r.Id));
        list.FilterText = "InsideCar";
        Assert.Equal(56, list.View.Cast<object>().Count());
        // One whose name ends in a space in the game is found without it, as a pack names it.
        Assert.EndsWith(" ", VanillaSounds.Find("JL179_01 - Blue")!.Name);
        Assert.NotNull(VanillaSounds.Find("JL179_01 - Blue "));
        Assert.Null(VanillaSounds.Find("Button-2"));   // control: only the menu kit's own pages, never shown, have it
    }

    [Fact]
    public void AChangeIsLouderAndHigherByWhatItSays()
    {
        // Two channels apart: a tone on one, silence on the other.
        const int rate = 8000;
        var tone = new float[rate * 2];
        for (int f = 0; f < rate; f++) tone[f * 2] = (float)(0.5 * Math.Sin(2 * Math.PI * 100 * f / rate));
        static (double Peak, int Crossings, double Other) Heard(float[] s)
        {
            var left = s.Where((_, i) => i % 2 == 0).ToArray();
            return (left.Max(Math.Abs), Enumerable.Range(1, left.Length - 1).Count(i => left[i - 1] < 0 && left[i] >= 0), s.Where((_, i) => i % 2 == 1).Max(Math.Abs));
        }
        var was = Heard(tone);
        Assert.Equal(tone, SoundChange.Make(tone, 2, 1f, 1f));   // control: nothing asked, nothing changed

        var louder = Heard(SoundChange.Make(tone, 2, 1.2f, 1f));
        Assert.Equal(was.Peak * 1.44, louder.Peak, 3);            // by the square, as the game's own volumes
        Assert.Equal(was.Crossings, louder.Crossings);
        Assert.Equal(0, louder.Other);
        Assert.All(SoundChange.Make(tone, 2, 0f, 1f), s => Assert.Equal(0f, s));

        // Twice the pitch: as many waves in half the time. Half of it: twice the time.
        var high = SoundChange.Make(tone, 2, 1f, 2f);
        Assert.Equal(tone.Length / 2, high.Length);
        Assert.InRange(Heard(high).Crossings, was.Crossings - 1, was.Crossings + 1);
        Assert.Equal(was.Peak, Heard(high).Peak, 2);
        var deep = SoundChange.Make(tone, 2, 1f, 0.5f);
        Assert.Equal(tone.Length * 2, deep.Length);
        Assert.InRange(Heard(deep).Crossings, was.Crossings - 1, was.Crossings + 1);
        Assert.Equal(0, Heard(deep).Other);
        Assert.Empty(SoundChange.Make(Array.Empty<float>(), 2, 1f, 2f));
    }

    private static List<string> Codes(params SfxDef[] sounds)
    {
        var pack = new ModPack { PackId = "sound.pack" };
        pack.Sfx.AddRange(sounds);
        return PackValidator.Validate(pack, Path.GetTempPath()).Where(i => i.Where.StartsWith("sfx[", StringComparison.Ordinal)).Select(i => i.Code ?? "file").ToList();
    }

    [Fact]
    public void ThePacksChecksKnowThem()
    {
        static SfxDef Change(string key, string game, string path = "") => new() { Key = key, DisplayName = key, Changes = game, AudioPath = path };
        Assert.Empty(Codes(Change("a", "kiss1"), Change("b", "JL179_01 - Blue")));
        Assert.Equal(new[] { "sfx.noGameSound" }, Codes(Change("a", "No Such Sound")));
        Assert.Equal(new[] { "sfx.changedTwice" }, Codes(Change("a", "kiss1"), Change("b", "kiss1")));
        Assert.Single(Codes(Change("a", "kiss1", "Audio/not-there.ogg")));   // the recording in its place has to be there
    }

    [Fact]
    public void ASoundOfThePacksOwnIsWrittenAsBefore()
    {
        string Of(SfxDef s) => Newtonsoft.Json.JsonConvert.SerializeObject(s);
        string own = Of(new SfxDef { Key = "a", AudioPath = "a.ogg" });
        Assert.DoesNotContain("changes", own);
        Assert.DoesNotContain("pitch", own);
        Assert.Contains("\"changes\":\"kiss1\",\"pitch\":0.8", Of(new SfxDef { Key = "a", Changes = "kiss1", Pitch = 0.8f }));   // control
    }

    /// <summary>How many things two packs set differently, as the main menu counts them.</summary>
    internal static int ConflictsOf(JObject a, JObject b)
        => PackConflicts.Find(new List<KeyValuePair<string, List<PackConflicts.Change>>> { new("a", PackConflicts.Of(a)), new("b", PackConflicts.Of(b)) }).Count;

    /// <summary>The main menu's warning: two packs that set the same thing of one of the game's differently.</summary>
    [Fact]
    public void TwoPacksThatChangeOneSound_AreSaidOnTheMainMenu()
    {
        static KeyValuePair<string, List<PackConflicts.Change>> Pack(string id, string manifest) => new(id, PackConflicts.Of(JObject.Parse(manifest)));
        static List<PackConflicts.Clash> Between(string a, string b) => PackConflicts.Find(new List<KeyValuePair<string, List<PackConflicts.Change>>> { Pack("a", a), Pack("b", b) });
        const string soft = "{sfx:[{key:'x',displayName:'X',audioPath:'',changes:'kiss1',defaultVolume:0.5}]}";
        const string softer = "{sfx:[{key:'y',displayName:'Y',audioPath:'',changes:'kiss1',defaultVolume:0.2}]}";
        var clash = Assert.Single(Between(soft, softer));
        Assert.Equal("sound kiss1", clash.LaterChange.Thing);
        Assert.Equal("defaultVolume", clash.LaterChange.Field);
        // Controls: another sound, another thing of the same one, the same level, and sounds of the packs' own.
        Assert.Empty(Between(soft, softer.Replace("kiss1", "kiss2")));
        Assert.Empty(Between(soft, "{sfx:[{key:'y',changes:'kiss1',pitch:2}]}"));
        Assert.Empty(Between(soft, soft));
        Assert.Empty(Between(soft.Replace("changes", "was"), softer.Replace("changes", "was")));
        // The others a pack changes as a whole: a wallpaper, a button of the map, an effect.
        Assert.Single(Between("{wallpapers:[{key:'x',changes:'Wallpaper (3)',hidden:true}]}", "{wallpapers:[{key:'y',changes:'Wallpaper (3)',hidden:false}]}"));
        Assert.Single(Between("{gameMapButtons:[{source:'Beach',label:'Sea'}]}", "{gameMapButtons:[{source:'Beach',label:'Shore'}]}"));
        Assert.Empty(Between("{gameMapButtons:[{source:'Beach',label:'Sea'}]}", "{gameMapButtons:[{source:'Beach',label:''}]}"));
        Assert.Single(Between("{effects:[{key:'x',template:'fog',changesGame:true,size:2}]}", "{effects:[{key:'y',template:'fog',changesGame:true,size:3}]}"));
        Assert.Empty(Between("{effects:[{key:'x',template:'fog',size:2}]}", "{effects:[{key:'y',template:'fog',changesGame:true,size:3}]}"));
    }
}

/// <summary>The same in the drawn window, in both looks: the list under the pack's, each row's play button, the card, the
/// sound its button makes, and the way back. With SMSMODFORGE_SHOT_DIR set, pictures to look at.</summary>
[Trait("Speed", "Slow")]   // builds a real window
public sealed class GameSoundTabTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-gamesound-" + Guid.NewGuid().ToString("N"));
    public GameSoundTabTests(ITestOutputHelper o) { _out = o; Directory.CreateDirectory(_dir); }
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
    public void HearOne_ChangeIt_AndTheGamesIsBackWhenItGoes(string theme)
    {
        Directory.CreateDirectory(Path.Combine(_dir, "Audio"));
        new AudioData(new[] { new float[8000] }, 8000).WriteWav(Path.Combine(_dir, "Audio", "boom.wav"));
        var pack = PackRepository.CreateEmpty("gamesound.pack");
        pack.Sfx.Add(new SfxDef { Key = "boom", DisplayName = "Boom", AudioPath = "Audio/boom.wav" });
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
                vm.SelectedTabIndex = MainTab.Sfx;
                Settle(window);

                T Named<T>(string name) where T : FrameworkElement => (T)window.FindName(name);
                void Press(Button b) { Assert.True(b.IsVisible && b.IsEnabled, b.Name); b.Command.Execute(b.CommandParameter); Settle(window); }
                var player = vm.MusicPreviewPlayer;
                var list = Under<ListBox>(Named<FrameworkElement>("GameSoundsPanel")).Single();
                var card = Named<FrameworkElement>("GameSoundCard");
                var changes = Named<FrameworkElement>("ChangedGameSoundBox");
                GameSoundRow Row(string id) => vm.GameSounds.Rows.Single(r => r.Id == id);

                Assert.Equal(255, list.Items.Count);
                var rows = Under<ListBoxItem>(list).Where(r => r.IsVisible).ToList();
                _out.WriteLine($"{theme}: {rows.Count} rows drawn, the list {list.ActualWidth:0} x {list.ActualHeight:0}, a row {rows[0].ActualHeight:0.#} tall");
                Assert.True(rows.Count >= 8);
                Assert.Equal("boom", vm.SelectedSfx?.Key);
                Assert.False(card.IsVisible);
                Assert.False(changes.IsVisible);            // control: one of the pack's own changes nothing
                Assert.False(Named<FrameworkElement>("GameSoundPitch").IsVisible);
                Assert.True(Named<FrameworkElement>("SfxUsesBox").IsVisible);

                // A row's button plays it, and picks nothing.
                var play = Under<Button>(rows[2]).Single();
                Press(play);
                Assert.Equal(((GameSoundRow)rows[2].DataContext).Id + ".ogg", Path.GetFileName(player.LastPlayedFile));
                Assert.Equal(GameLoudness.Sfx(null), player.LastVolume);
                Assert.Equal("boom", vm.SelectedSfx?.Key);

                // Picked: its card takes the pane.
                list.SelectedItem = Row("kiss1");
                Settle(window);
                Assert.True(card.IsVisible && card.ActualHeight > 120);
                Assert.Null(vm.SelectedSfx);
                Assert.Single(vm.Pack.Sfx);
                Assert.Contains("6_Effects", Named<TextBlock>("GameSoundPlayedBy").Text);
                Press(Named<Button>("PlayGameSoundButton"));
                Assert.Equal("kiss1.ogg", Path.GetFileName(player.LastPlayedFile));
                Shoot(window, "gamesound-card-" + theme);

                // Its button makes the sound that changes it: the game's recording still, changed as it says.
                Press(Named<Button>("ChangeGameSoundButton"));
                var def = Assert.Single(vm.Pack.Sfx, s => s.Changes != null);
                Assert.Equal("kiss1", def.Changes);
                Assert.Same(def, vm.SelectedSfx?.Model);
                Assert.False(card.IsVisible);
                Assert.True(changes.IsVisible);
                Assert.True(Row("kiss1").IsChanged);
                Assert.Same(Row("kiss1"), list.SelectedItem);
                Assert.False(Named<FrameworkElement>("SfxUsesBox").IsVisible);
                Assert.DoesNotContain(def.Key, vm.SfxKeyOptions);    // nothing plays it by name
                Assert.Contains("boom", vm.SfxKeyOptions);           // control
                var pitch = Named<Slider>("GameSoundPitch");
                Assert.True(pitch.IsVisible);
                double game = AudioData.Load(VanillaSounds.PreviewOf("kiss1")!).Seconds;
                pitch.Value = 2;
                vm.SelectedSfx!.DefaultVolumeValue = 0.5;
                Settle(window);
                Assert.Equal((2f, 0.5f), (def.Pitch, def.DefaultVolume));
                vm.PlaySfxCommand.Execute(null);
                Assert.Equal(game / 2, player.LastPlayed!.Value.Sound.Seconds, 2);
                Assert.Equal(GameLoudness.Sfx(0.5f), player.LastVolume);
                Press(Named<Button>("HearGameSoundButton"));         // and the game's, to hear it against
                Assert.Equal(GameLoudness.Sfx(null), player.LastVolume);
                Shoot(window, "gamesound-record-" + theme);

                // A recording of the pack's in its place: the sound editor is for it, and the pitch is the editor's.
                vm.SelectedSfx!.AudioPath = "Audio/boom.wav";
                Settle(window);
                Assert.False(pitch.IsVisible);
                vm.PlaySfxCommand.Execute(null);
                Assert.Equal("boom.wav", Path.GetFileName(player.LastPlayedFile));
                Assert.Equal("", vm.LastSfxVariant);
                vm.SelectedSfx!.AudioPath = "";
                Settle(window);
                Assert.True(pitch.IsVisible);

                // A copy of it is a sound of the pack's own: two cannot change the same one.
                typeof(MainViewModel).GetMethod("DuplicateActiveItem", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(vm, null);
                Settle(window);
                Assert.Single(vm.Pack.Sfx, s => s.Changes != null);
                Assert.Equal(3, vm.Pack.Sfx.Count);
                vm.RemoveSfxCommand.Execute(null);
                Settle(window);

                // Elsewhere and back by the row; saved and read back; removed, and the game's is its own again.
                vm.SelectedSfx = vm.Sfx.First(s => s.Key == "boom");
                Settle(window);
                Assert.Null(list.SelectedItem);
                list.SelectedItem = Row("kiss1");
                Settle(window);
                Assert.Same(def, vm.SelectedSfx?.Model);
                PackRepository.Save(vm.Pack, _dir);
                var read = PackRepository.Load(_dir).Sfx.Single(s => s.Key != "boom");
                Assert.Equal(("kiss1", 2f, 0.5f), (read.Changes, read.Pitch, read.DefaultVolume));
                vm.RemoveSfxCommand.Execute(null);
                Settle(window);
                Assert.False(Row("kiss1").IsChanged);
                Assert.Null(list.SelectedItem);
                player.Stop();
            }
            finally { ThemeManager.Apply(before); }
        });
    }

    /// <summary>A row that names one of the game's sounds goes on naming it when the pack's change of that sound is renamed:
    /// the two can have the same name, and the row means the game's.</summary>
    [Fact]
    public void RenamingAChange_LeavesWhatPlaysTheGamesSoundAlone()
    {
        var pack = PackRepository.CreateEmpty("gamesound.rename");
        pack.Sfx.Add(new SfxDef { Key = "kiss1", DisplayName = "kiss1", Changes = "kiss1" });
        pack.Sfx.Add(new SfxDef { Key = "boom", DisplayName = "boom", AudioPath = "Audio/boom.wav" });
        var line = new DialogueNodeDef { Id = 1 };
        foreach (string clip in new[] { "kiss1", "boom" })
            line.ActionsOnStart.Add(new NodeActionDef { Type = "PlaySFX", Params = new Dictionary<string, string> { ["clip"] = clip } });
        pack.Dialogues.Add(new DialogueDef { Key = "d", Nodes = { line } });
        PackRepository.Save(pack, _dir);
        WindowHarness.Run(window =>
        {
            var vm = (MainViewModel)window.DataContext;
            vm.OpenPackFromPath(_dir);
            vm.SelectedTabIndex = MainTab.Sfx;
            Settle(window);
            string Clips() => string.Join(",", vm.Pack.Dialogues.Single().Nodes.Single().ActionsOnStart.Select(a => a.Params["clip"]));
            foreach (string was in new[] { "kiss1", "boom" })
            {
                vm.SelectedSfx = vm.Sfx.First(s => s.Key == was);
                Settle(window);
                vm.SelectedSfx!.Key = "soft_" + was;
                vm.CommitPendingRenames();
            }
            _out.WriteLine(Clips());
            Assert.Equal("kiss1,soft_boom", Clips());   // the control with it: the pack's own is followed
        });
    }
}
