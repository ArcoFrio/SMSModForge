using System;
using System.IO;
using System.Linq;
using NAudio.Vorbis;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using SMSModForge.Model;
using SMSModForge.Services.Audio;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// The editor's copies of the game's music recordings, to listen to in the Music tab (2026-12-08; the author: "I think
/// the compressed previews would be best"). The game's 37 recordings are 110 MB; the copies are smaller, made from
/// the game's own files by <see cref="Make_the_copies_from_the_games_files"/>.
/// </summary>
public sealed class GameMusicPreviewTests
{
    private readonly ITestOutputHelper _out;
    public GameMusicPreviewTests(ITestOutputHelper o) => _out = o;

    /// <summary>The most the copies may come to, all together: the editor's download carries them.</summary>
    private const long MostBytes = 32L * 1024 * 1024;

    /// <summary>
    /// Every recording a game track plays has a copy beside the editor, which reads as a sound of some length, and
    /// the copies come to no more than <see cref="MostBytes"/>. The control: a name that is none of the game's
    /// recordings has none.
    /// </summary>
    [Fact]
    public void Every_recording_the_games_tracks_play_has_a_copy_to_listen_to()
    {
        Assert.True(VanillaMusic.AllSongs.Count >= 30, $"only {VanillaMusic.AllSongs.Count} recordings");   // the control: a list read
        long total = 0;
        foreach (string song in VanillaMusic.AllSongs)
        {
            string? path = VanillaMusic.PreviewOf(song);
            Assert.True(path != null, $"no copy of \"{song}\" in {VanillaMusic.PreviewFolder}");
            using var reader = new VorbisWaveReader(path);
            Assert.True(reader.TotalTime > TimeSpan.FromSeconds(5), $"\"{song}\" reads as {reader.TotalTime.TotalSeconds:0.0} s");
            total += new FileInfo(path!).Length;
        }
        _out.WriteLine($"{VanillaMusic.AllSongs.Count} copies, {total / 1048576.0:0.0} MB");
        Assert.True(total <= MostBytes, $"the copies come to {total / 1048576.0:0.0} MB");
        Assert.Null(VanillaMusic.PreviewOf("No such recording"));
    }

    /// <summary>
    /// Every track's volume is the game's, and the quiet copies of a track are quieter than it (ShowerQuiet plays the
    /// shower at half). The control: a name that is not one of the game's has none.
    /// </summary>
    [Fact]
    public void Every_game_track_has_the_games_volume()
    {
        foreach (string track in VanillaMusic.All) Assert.NotNull(VanillaMusic.VolumeOf(track));
        Assert.Equal(0.4f, VanillaMusic.VolumeOf("Music"));
        Assert.True(VanillaMusic.VolumeOf("ShowerQuiet") < VanillaMusic.VolumeOf("Shower"));
        Assert.True(VanillaMusic.VolumeOf("DrivingQuiet") < VanillaMusic.VolumeOf("Driving"));
        Assert.Null(VanillaMusic.VolumeOf("NoSuchTrack"));
    }

    /// <summary>
    /// Pressed on a track, the Music tab plays the copy of its recording as loud as the game plays it - its
    /// AudioSource's volume through the game's mixer, as a pack's track - and says so. The game's own Music picks one
    /// of six songs each time it starts: each press plays the next. The controls: the beach and its quiet copy play
    /// one file at two volumes; Stop says nothing plays.
    /// </summary>
    [Fact]
    public void Playing_a_game_track_plays_its_recordings_copy_as_loud_as_the_game()
    {
        var vm = new ViewModel.MainViewModel();
        vm.NewPackCommand.Execute(null);   // an untitled pack under the harness: the tabs' lists made
        vm.GameTracks.Refresh();
        var rows = vm.GameTracks.Rows;
        Assert.Equal(VanillaMusic.All.Count, rows.Count);
        Assert.All(rows, r => Assert.True(r.CanPlay, r.Name + " has nothing to play"));
        var shower = rows.Single(r => r.Name == "Shower");
        var quiet = rows.Single(r => r.Name == "ShowerQuiet");
        Assert.True(vm.GameTracks.PlayCommand!.CanExecute(shower));
        vm.GameTracks.PlayCommand!.Execute(shower);
        string? showerFile = vm.MusicPreviewPlayer.LastPlayedFile;
        float? showerGain = vm.MusicPreviewPlayer.LastVolume;
        Assert.Equal(VanillaMusic.PreviewOf("shower"), showerFile);
        Assert.Equal(GameLoudness.Music(0.5f), showerGain!.Value, 5);
        Assert.Contains("shower", vm.GameTrackPlaying);

        vm.GameTracks.PlayCommand!.Execute(quiet);
        Assert.Equal(showerFile, vm.MusicPreviewPlayer.LastPlayedFile);
        Assert.Equal(GameLoudness.Music(0.25f), vm.MusicPreviewPlayer.LastVolume!.Value, 5);
        Assert.True(vm.MusicPreviewPlayer.LastVolume < showerGain, "the quiet shower plays as loud as the shower");

        // The game's own Music: each press the next of its six.
        var music = rows!.Single(r => r.Name == VanillaMusic.Default);
        var heard = Enumerable.Range(0, 7).Select(_ =>
        {
            vm.GameTracks.PlayCommand!.Execute(music);
            return (File: Path.GetFileNameWithoutExtension(vm.MusicPreviewPlayer.LastPlayedFile), Line: vm.GameTrackPlaying);
        }).ToList();
        foreach (var h in heard) _out.WriteLine($"{h.File}: {h.Line}");
        Assert.Equal(VanillaMusic.SongsOf(VanillaMusic.Default), heard.Take(6).Select(h => h.File));
        Assert.Equal(heard[0].File, heard[6].File);
        Assert.Contains("2", heard[1].Line);

        vm.StopGameTrackCommand.Execute(null);
        Assert.Null(vm.GameTrackPlaying);
    }

    /// <summary>
    /// Makes the copies from the game's own recordings, into the repository's Resources/VanillaMusic: set
    /// <c>SMSMODFORGE_MAKE_GAME_MUSIC</c> to the game's extracted AudioClip folder (1.8E). Optional:
    /// <c>SMSMODFORGE_GAME_MUSIC_QUALITY</c> (Vorbis quality, -0.1 to 1; -0.1 by default) and
    /// <c>SMSMODFORGE_GAME_MUSIC_RATE</c> (a sample rate to bring them to; their own by default). Says what each
    /// came to. Does nothing otherwise.
    /// </summary>
    [Fact]
    public void Make_the_copies_from_the_games_files()
    {
        string? from = Environment.GetEnvironmentVariable("SMSMODFORGE_MAKE_GAME_MUSIC");
        if (string.IsNullOrWhiteSpace(from))
        {
            _out.WriteLine("SMSMODFORGE_MAKE_GAME_MUSIC not set; nothing made.");
            return;
        }
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        float quality = float.TryParse(Environment.GetEnvironmentVariable("SMSMODFORGE_GAME_MUSIC_QUALITY"), System.Globalization.NumberStyles.Float, inv, out var q) ? q : -0.1f;
        int rate = int.TryParse(Environment.GetEnvironmentVariable("SMSMODFORGE_GAME_MUSIC_RATE"), out var r) ? r : 0;
        string to = Path.Combine(GameRun.RepoRoot(), "SMSModForge", "Resources", "VanillaMusic");
        Directory.CreateDirectory(to);
        long before = 0, after = 0;
        foreach (string song in VanillaMusic.AllSongs)
        {
            string source = Path.Combine(from, song + ".ogg");
            Assert.True(File.Exists(source), "not in the game's files: " + source);
            var sound = AudioData.Load(source);
            if (rate > 0 && rate != sound.SampleRate) sound = Resampled(sound, rate);
            string target = Path.Combine(to, song + ".ogg");
            sound.WriteOgg(target, quality);
            long a = new FileInfo(source).Length, b = new FileInfo(target).Length;
            before += a; after += b;
            _out.WriteLine($"{song}: {sound.Seconds:0} s, {sound.ChannelCount} ch, {sound.SampleRate} Hz - {a / 1048576.0:0.0} MB to {b / 1048576.0:0.00} MB");
        }
        _out.WriteLine($"{VanillaMusic.AllSongs.Count} recordings: {before / 1048576.0:0.0} MB to {after / 1048576.0:0.0} MB at quality {quality}");
    }

    /// <summary>A sound brought to another sample rate (NAudio's own resampler).</summary>
    private static AudioData Resampled(AudioData sound, int rate)
    {
        var source = new Services.SfxPreviewPlayer.MemorySound(sound, 0);
        var resampler = new WdlResamplingSampleProvider(source, rate);
        var all = new System.Collections.Generic.List<float>();
        var buffer = new float[rate * sound.ChannelCount];
        int got;
        while ((got = resampler.Read(buffer, 0, buffer.Length)) > 0) all.AddRange(buffer.Take(got));
        int frames = all.Count / sound.ChannelCount;
        var channels = new float[sound.ChannelCount][];
        for (int c = 0; c < channels.Length; c++)
        {
            channels[c] = new float[frames];
            for (int f = 0; f < frames; f++) channels[c][f] = all[f * sound.ChannelCount + c];
        }
        return new AudioData(channels, rate);
    }
}
