using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using NAudio.Wave;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.Services.Audio;
using SMSModForge.Shared;
using SMSModForge.Localization;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// A music track's intro and the part that loops, and its fades (2026-12-08): the rule the game plays them by
/// (<see cref="MusicPlay"/>), the editor's marks on the strip, and the preview that loops the marked part. The
/// preview and the game work the frames out by the same rule, so what is heard in the editor is the game's join.
/// </summary>
public sealed class MusicLoopTests
{
    private readonly ITestOutputHelper _out;
    public MusicLoopTests(ITestOutputHelper o) => _out = o;

    // ── The rule ─────────────────────────────────────────────────────────

    [Fact]
    public void NothingMarked_LoopsWhole()
    {
        Assert.False(MusicPlay.LoopFrames(null, null, 1, 1000, 10_000, out _, out _));
    }

    [Fact]
    public void TheMarkedPart_InFramesOfTheFile()
    {
        Assert.True(MusicPlay.LoopFrames(2, 6, 1, 1000, 10_000, out long start, out long end));
        Assert.Equal(2000, start);
        Assert.Equal(6000, end);
    }

    [Fact]
    public void AFasterTrack_IsShorterInTheFile_SoItsMarksAreEarlier()
    {
        // The strip is the track as cut; the file the game plays is made at the edit's speed.
        Assert.True(MusicPlay.LoopFrames(2, 6, 2, 1000, 10_000, out long start, out long end));
        Assert.Equal(1000, start);
        Assert.Equal(3000, end);
    }

    [Fact]
    public void OnlyAStart_LoopsToTheEnd_AndAnEndPastTheFileStopsAtIt()
    {
        Assert.True(MusicPlay.LoopFrames(3, null, 1, 1000, 10_000, out long start, out long end));
        Assert.Equal((3000L, 10_000L), (start, end));
        Assert.True(MusicPlay.LoopFrames(3, 50, 1, 1000, 10_000, out start, out end));
        Assert.Equal((3000L, 10_000L), (start, end));
    }

    [Fact]
    public void APartTooShort_OrTheWholeFile_IsNoPart()
    {
        Assert.False(MusicPlay.LoopFrames(2, 2.01, 1, 1000, 10_000, out _, out _));
        Assert.False(MusicPlay.LoopFrames(0, 10, 1, 1000, 10_000, out _, out _));
        // The control: a part just long enough is one.
        Assert.True(MusicPlay.LoopFrames(2, 2 + MusicPlay.MinLoop + 0.001, 1, 1000, 10_000, out _, out _));
    }

    [Fact]
    public void AFade_IsKeptInTenths_UpToItsLongest_AndEasesAtBothEnds()
    {
        Assert.Equal(1.3, MusicPlay.FadeSeconds(1.26));
        Assert.Equal(MusicPlay.MaxFade, MusicPlay.FadeSeconds(99));
        Assert.Equal(0, MusicPlay.FadeSeconds(-3));
        Assert.Equal(0f, MusicPlay.FadeAt(0, 2));
        Assert.Equal(0.5f, MusicPlay.FadeAt(1, 2), 3);
        Assert.Equal(1f, MusicPlay.FadeAt(2, 2));
        // Eased: a tenth of the way in it has come up far less than a tenth.
        Assert.True(MusicPlay.FadeAt(0.2, 2) < 0.05f);
    }

    // ── The preview ──────────────────────────────────────────────────────

    /// <summary>One channel whose every sample is its own frame number, so where the reading went is read
    /// straight off what it gave.</summary>
    private static AudioData Ramp(int frames, int rate = 1000)
        => new(new[] { Enumerable.Range(0, frames).Select(i => (float)i).ToArray() }, rate);

    [Fact]
    public void ThePreview_PlaysTheIntroOnce_ThenGoesRoundThePart_WithNoGap()
    {
        var memory = new SfxPreviewPlayer.MemorySound(Ramp(1000), 0, (300, 600));
        var got = new float[1200];
        Assert.Equal(1200, memory.Read(got, 0, got.Length));
        Assert.Equal(599f, got[599]);
        Assert.Equal(300f, got[600]);   // straight back to the part's start
        Assert.Equal(599f, got[899]);
        Assert.Equal(300f, got[900]);
        Assert.DoesNotContain(got, s => s >= 600);   // what comes after the part is never heard
    }

    [Fact]
    public void ThePreview_WithoutAPart_StopsAtTheEnd()
    {
        // The control: the same reading, nothing looping.
        var memory = new SfxPreviewPlayer.MemorySound(Ramp(1000), 0);
        var got = new float[1200];
        Assert.Equal(1000, memory.Read(got, 0, got.Length));
    }

    [Fact]
    public void ThePlayingLine_GoesRoundThePartToo()
    {
        var memory = new SfxPreviewPlayer.MemorySound(Ramp(1000), 0, (300, 600));
        memory.Read(new float[1000], 0, 1000);
        // 0.8 s heard: 0.6 s to the part's end, then 0.2 s into the part again.
        Assert.Equal(0.5, memory.Place(0.8), 3);
        Assert.Equal(0.45, memory.Place(0.45), 3);
        // Played from past the part's end: the reading went to its start at once.
        var late = new SfxPreviewPlayer.MemorySound(Ramp(1000), 800, (300, 600));
        var first = new float[1];
        late.Read(first, 0, 1);
        Assert.Equal(300f, first[0]);
        Assert.Equal(0.35, late.Place(0.85), 3);
    }

    // ── The editor's marks ──────────────────────────────────────────────

    /// <summary>A track of <paramref name="seconds"/> in a pack folder of its own, read by the editor.</summary>
    private static async Task<(SfxEditorViewModel Editor, MusicDef Music, string Root, int[] Steps)> Track(double seconds = 10)
    {
        string root = Path.Combine(Path.GetTempPath(), "smsmodforge-musicloop-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        int rate = 8000;
        new AudioData(new[] { new float[(int)(seconds * rate)] }, rate).WriteWav(Path.Combine(root, "track.wav"));
        var music = new MusicDef { Key = "track", AudioPath = "track.wav" };
        var steps = new int[1];
        var editor = new SfxEditorViewModel(EditableSound.Of(music), () => root, () => steps[0]++, new SfxPreviewPlayer());
        await editor.Loading;
        Assert.NotNull(editor.Current);
        return (editor, music, root, steps);
    }

    [Fact]
    public async Task MarksAreKeptOnTheTrack_InSecondsOnTheStrip_AndEachIsAStep()
    {
        var (ed, music, root, steps) = await Track();
        try
        {
            ed.Cursor = 2.5;
            ed.LoopFromCursorCommand.Execute(null);
            ed.Cursor = 8;
            ed.LoopToCursorCommand.Execute(null);
            Assert.Equal(2.5, music.LoopFrom);
            Assert.Equal(8, music.LoopTo);
            Assert.True(ed.HasLoopPart);
            Assert.Equal(2, steps[0]);
            // Not an edit: no file is made for a track that only loops part of itself.
            Assert.Null(music.Edit);
            _out.WriteLine(ed.LoopSummary);
            Assert.Contains(2.5.ToString("0.000", System.Globalization.CultureInfo.CurrentCulture), ed.LoopSummary);

            ed.ClearLoopCommand.Execute(null);
            Assert.Null(music.LoopFrom);
            Assert.Null(music.LoopTo);
            Assert.False(ed.HasLoopPart);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task AMarkAtTheStripsEnd_IsNoMark_AndTheTwoNeverCross()
    {
        var (ed, music, root, _) = await Track();
        try
        {
            ed.SetLoopFrom(0.0004);
            Assert.Null(music.LoopFrom);
            ed.SetLoopTo(ed.Length);
            Assert.Null(music.LoopTo);

            ed.SetLoopTo(4);
            ed.SetLoopFrom(9);   // past the end mark: stops short of it
            Assert.Equal(4 - MusicPlay.MinLoop, music.LoopFrom!.Value, 5);
            ed.SetLoopTo(1);     // before the start mark: stops just after it
            Assert.Equal(4, music.LoopTo!.Value, 5);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task ATrackThatDoesNotLoop_ShowsNoMarks_AndKeepsThemForWhenItDoes()
    {
        var (ed, music, root, _) = await Track();
        try
        {
            ed.SetLoopFrom(3);
            Assert.True(ed.ShowsLoop);
            music.Loop = false;
            ed.LoopChanged();
            Assert.False(ed.ShowsLoop);
            Assert.False(ed.HasLoopPart);
            Assert.False(ed.LoopFromCursorCommand.CanExecute(null));
            music.Loop = null;
            ed.LoopChanged();
            Assert.True(ed.HasLoopPart);
            Assert.Equal(3, music.LoopFrom);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task ThePreviewLoopsWhatTheGameWill_AtTheTracksSpeed()
    {
        var (ed, music, root, _) = await Track();
        var player = new SfxPreviewPlayer();
        try
        {
            ed = new SfxEditorViewModel(EditableSound.Of(music), () => root, () => { }, player);
            await ed.Loading;
            ed.Speed = 2;
            ed.SetLoopFrom(2);
            ed.SetLoopTo(6);
            ed.PlayFromStart();
            var sound = player.LastPlayed!.Value.Sound;
            Assert.True(MusicPlay.LoopFrames(2, 6, 2, sound.SampleRate, sound.Frames, out long start, out long end));
            Assert.Equal((start, end), player.LastLoop);
            // At twice the speed the part is a second in, in the file the game plays.
            Assert.Equal(sound.SampleRate, start);

            // The control: a track that loops whole plays once here, as it always has.
            ed.ClearLoop();
            ed.PlayFromStart();
            Assert.Null(player.LastLoop);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void AnSfx_HasNoLoopMarks()
    {
        var sfx = new SfxDef { Key = "pop", AudioPath = "" };
        var ed = new SfxEditorViewModel(EditableSound.Of(sfx), () => null, () => { }, new SfxPreviewPlayer());
        Assert.False(ed.ShowsLoop);
        Assert.False(ed.LoopFromCursorCommand.CanExecute(null));
    }

    // ── The track's settings ────────────────────────────────────────────

    [Fact]
    public void TheLoopBox_LeavesUnsetWhatThePackLeft_AndFadesKeepTenths()
    {
        var music = new MusicDef();
        var vm = new MusicViewModel(music);
        Assert.True(vm.Loops);
        vm.Loops = false;
        Assert.False(music.Loop);
        vm.Loops = true;
        Assert.Null(music.Loop);   // the game's own loop, not a true the pack never had

        vm.FadeIn = 2.345;
        Assert.Equal(2.3, music.FadeIn);
        vm.FadeIn = 0;
        Assert.Null(music.FadeIn);
        vm.FadeOut = 40;
        Assert.Equal(MusicPlay.MaxFade, music.FadeOut);

        vm.Replaces = "Beach";
        Assert.Equal("Beach", music.Replaces);
        Assert.Contains("Rich and Luxury", vm.ReplacesNote);
        vm.Replaces = null!;   // a list being rebuilt says nothing
        Assert.Equal("Beach", music.Replaces);
        vm.Replaces = "";
        Assert.Null(music.Replaces);
    }

    /// <summary>The game's Music picks one of six songs each time it comes on (measured in game, 2026-12-08): the
    /// editor says so wherever it names what a game track plays, and lists the six. Beach is the control: one song.</summary>
    [Fact]
    public void TheGamesMusic_IsSaidToPickASongAtRandom_AndATrackWithOneSongNamesIt()
    {
        var songs = VanillaMusic.SongsOf(VanillaMusic.Default);
        Assert.Equal(6, songs.Count);
        Assert.Contains("Relaxing Barber Shop - Loop", songs);
        Assert.Equal("NS-Funky 2", songs[0]);   // the scene's own, for any number but 1 to 5
        Assert.Equal(new[] { "Rich and Luxury" }, VanillaMusic.SongsOf("Beach"));
        Assert.Empty(VanillaMusic.SongsOf("NoSuchTrack"));

        Assert.Equal(Loc.F("music.game.random", "count", 6), VanillaMusic.SongLine(VanillaMusic.Default));
        Assert.Equal("Rich and Luxury", VanillaMusic.SongLine("Beach"));

        var vm = new MusicViewModel(new MusicDef()) { Replaces = VanillaMusic.Default };
        Assert.Equal(Loc.F("music.replaces.noteRandom", "track", "Music", "count", 6, "songs", string.Join(", ", songs)), vm.ReplacesNote);
        Assert.Contains("Lounge Music", vm.ReplacesNote);
        vm.Replaces = "Beach";
        Assert.Equal(Loc.F("music.replaces.note", "track", "Beach", "song", "Rich and Luxury"), vm.ReplacesNote);
    }

    [Fact]
    public void ATrackSavedWithNoneOfThis_IsWrittenAsBefore()
    {
        string json = Newtonsoft.Json.JsonConvert.SerializeObject(new MusicDef { Key = "m", AudioPath = "m.ogg" });
        foreach (var field in new[] { MusicPlay.ReplacesField, MusicPlay.LoopFromField, MusicPlay.LoopToField,
                                      MusicPlay.FadeInField, MusicPlay.FadeOutField })
            Assert.DoesNotContain("\"" + field + "\"", json);
        // The control: set, they are written under the names the game reads.
        json = Newtonsoft.Json.JsonConvert.SerializeObject(new MusicDef
            { Replaces = "Beach", LoopFrom = 1, LoopTo = 2, FadeIn = 1, FadeOut = 1 });
        foreach (var field in new[] { MusicPlay.ReplacesField, MusicPlay.LoopFromField, MusicPlay.LoopToField,
                                      MusicPlay.FadeInField, MusicPlay.FadeOutField })
            Assert.Contains("\"" + field + "\"", json);
    }

    // ── Where it plays ──────────────────────────────────────────────────

    [Fact]
    public void WhereItPlays_FindsEveryLineRuleAndButtonThatSwitchesToIt_AndNothingElse()
    {
        var pack = new ModPack();
        pack.Music.Add(new MusicDef { Key = "calm" });
        var d = new DialogueDef { Key = "talk" };
        var node = new DialogueNodeDef { Id = 3 };
        node.ActionsOnStart.Add(new NodeActionDef { Type = NodeActionTypes.Music, Params = { ["music"] = "calm" } });
        d.Nodes.Add(node);
        var other = new DialogueNodeDef { Id = 4 };
        other.ActionsOnStart.Add(new NodeActionDef { Type = NodeActionTypes.Music, Params = { ["music"] = "Beach" } });
        d.Nodes.Add(other);
        pack.Dialogues.Add(d);
        var rule = new UpdateRuleDef { Key = "night" };
        rule.Actions.Add(new NodeActionDef { Type = NodeActionTypes.Music, Params = { ["music"] = "calm" } });
        pack.IntegrationRules.Add(rule);
        var place = new PlaceDef { Key = "park" };
        place.NavigatorButtons.Add(new NavigatorButtonDef { Music = "calm" });
        pack.Places.Add(place);
        pack.MapButtons.Add(new MapButtonDef { Label = "Pier", Music = "Calm" });   // another name: case counts in the game

        var uses = MusicUses.Of(pack, "calm");
        foreach (var u in uses) _out.WriteLine($"{u.Kind} {u.Where} -> {u.Path}");
        Assert.Equal(3, uses.Count);
        Assert.Contains(uses, u => u.Kind == MusicUses.Kind.Switches && u.Path == "dialogues[talk].nodes[id=3]");
        Assert.Contains(uses, u => u.Kind == MusicUses.Kind.Switches && u.Path == "integrationRules[night]");
        Assert.Contains(uses, u => u.Kind == MusicUses.Kind.Button && u.Path == "places[park]");
    }

    // ── The pack check ──────────────────────────────────────────────────

    [Fact]
    public void ReplacingATrackTheGameDoesNotHave_OrOneAlreadyReplaced_IsWarned()
    {
        var pack = new ModPack();
        pack.Music.Add(new MusicDef { Key = "a", Replaces = "Beach" });
        pack.Music.Add(new MusicDef { Key = "b", Replaces = "Beach" });
        pack.Music.Add(new MusicDef { Key = "c", Replaces = "Bech" });
        pack.Music.Add(new MusicDef { Key = "d", Replaces = "Music" });   // the control: fine
        var issues = Validation.PackValidator.Validate(pack, "")
            .Where(i => i.Where.StartsWith("music[", StringComparison.Ordinal)).ToList();
        foreach (var i in issues) _out.WriteLine($"{i.Where}: {i.Message}");
        Assert.Contains(issues, i => i.Where == "music[b].replaces");
        Assert.Contains(issues, i => i.Where == "music[c].replaces");
        Assert.DoesNotContain(issues, i => i.Where.StartsWith("music[a]", StringComparison.Ordinal));
        Assert.DoesNotContain(issues, i => i.Where.StartsWith("music[d]", StringComparison.Ordinal));
    }
}
