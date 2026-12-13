using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using SMSModForge.Localization;
using SMSModForge.Model;

namespace SMSModForge.ViewModel;

/// <summary>One of the game's music tracks in the Music tab's list.</summary>
public sealed class GameTrackRow : GameRow
{
    // Its tip is the recordings it plays, one a line: the track's own path says no more than its name.
    internal GameTrackRow(string track) : base(track, string.Join("\n", VanillaMusic.SongsOf(track)), track, "") { }

    /// <summary>The recording it plays, or that it picks one of several.</summary>
    public override string Note => VanillaMusic.SongLine(Id) ?? "";

    public override bool CanPlay => HasCopy(Id);

    /// <summary>Whether the editor has a copy of a song it plays, to listen to.</summary>
    internal static bool HasCopy(string? track) => VanillaMusic.SongsOf(track).Any(s => VanillaMusic.PreviewOf(s) != null);

    public string About => AboutOf(Id);

    /// <summary>"Rich and Luxury, 2:31", or every song it picks from.</summary>
    internal static string AboutOf(string? track)
    {
        var songs = VanillaMusic.SongsOf(track);
        string list = string.Join("\n", songs.Select(s => VanillaSounds.Find(s) is { } r ? Loc.F("music.game.song", "song", s, "length", GameSoundRow.LengthOf(r)) : s));
        return songs.Count > 1 ? Loc.F("music.game.songs", "count", songs.Count) + "\n" + list : list;
    }
}

/// <summary>The game's own tracks in the Music tab, under the pack's (2.0.0): <see cref="GameList{TRow,TRecord}"/>, each with a
/// play button. A track of the pack's that plays in one's place goes by it as one that changes it does.</summary>
public sealed class GameTrackList : GameList<GameTrackRow, MusicViewModel>
{
    /// <param name="play">Plays a row's track as the game plays it.</param>
    /// <param name="replace">Makes a track of the pack's that plays in a row's place.</param>
    public GameTrackList(Func<IEnumerable<MusicViewModel>> tracks, Action<MusicViewModel> goTo, Action<GameTrackRow> change, Action showing,
                         Action<GameTrackRow> play, Action<GameTrackRow> replace)
        : base(() => HeardFirst(tracks()), goTo, change, showing)
    {
        PlayCommand = new RelayCommand(p => { if ((p ?? Selected) is GameTrackRow row) play(row); }, p => (p ?? Selected) is GameTrackRow { CanPlay: true });
        ReplaceCommand = new RelayCommand(() => { if (Selected is { IsChanged: false } row) replace(row); }, () => Selected != null);
    }

    public override ICommand? PlayCommand { get; }

    /// <summary>The card's other button: a recording of the pack's in this one's place.</summary>
    public ICommand ReplaceCommand { get; }

    /// <summary>What is heard where two records are about one track: what plays in its place before what changes it, and of two
    /// in its place the last the game builds. The pack check says so of the others.</summary>
    private static IEnumerable<MusicViewModel> HeardFirst(IEnumerable<MusicViewModel> tracks)
    {
        var all = tracks.ToList();
        return all.Where(t => t.HasReplaces).Reverse().Concat(all.Where(t => !t.HasReplaces));
    }

    protected override IEnumerable<GameTrackRow> MakeRows() => VanillaMusic.All.Select(t => new GameTrackRow(t));
    protected override string? IdChangedBy(MusicViewModel track) => track.HasReplaces ? track.Replaces : track.Model.Changes?.Trim();
    protected override string NameOf(MusicViewModel track) => track.Display;
    protected override string ChangedBy(MusicViewModel track) => track.HasReplaces ? Loc.F("music.game.replacedBy", "name", track.Display) : base.ChangedBy(track);
    protected override string HeadingKey => "music.game.heading";
}

/// <summary>A choice in a music track's "Plays in place of" box: one of the game's tracks, or none ("").</summary>
public sealed record GameTrackOption(string Name, string Label);
