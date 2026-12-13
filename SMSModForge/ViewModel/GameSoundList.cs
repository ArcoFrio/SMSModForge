using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using SMSModForge.Localization;
using SMSModForge.Model;

namespace SMSModForge.ViewModel;

/// <summary>One of the game's recordings in the SFX tab's list.</summary>
public sealed class GameSoundRow : GameRow
{
    internal GameSoundRow(VanillaSounds.Recording game)
        : base(game.Id, Where_(game), game.Id, Loc.T("sfx.game.group." + game.Group)) => Game = game;

    public VanillaSounds.Recording Game { get; }

    /// <summary>The objects that play it, for the row's tip.</summary>
    private static string Where_(VanillaSounds.Recording g) => string.Join("\n", g.By.Select(b => b.Path));

    /// <summary>"0.4 s", "3:28".</summary>
    public override string Note => LengthOf(Game);

    internal static string LengthOf(VanillaSounds.Recording g)
        => g.Seconds < 60 ? Loc.F("sfx.game.seconds", "seconds", g.Seconds.ToString(g.Seconds < 10 ? "0.0" : "0", System.Globalization.CultureInfo.InvariantCulture))
                          : $"{(int)g.Seconds / 60}:{(int)g.Seconds % 60:00}";

    public override bool CanPlay => VanillaSounds.PreviewOf(Id) != null;

    public string About => AboutOf(Game);

    /// <summary>Its group, its length and what plays it, in words.</summary>
    internal static string AboutOf(VanillaSounds.Recording g)
        => Loc.F("sfx.game.about", "group", Loc.T("sfx.game.group." + g.Group), "length", LengthOf(g));

    public string PlayedBy => PlayedByOf(Game);

    /// <summary>"9_MainCanvas/ShopCore ×80, …": where the game keeps what plays it. The typing sound is every character's.</summary>
    internal static string PlayedByOf(VanillaSounds.Recording g)
    {
        if (g.By.Count == 0) return Loc.T(g.Group == "typing" ? "sfx.game.playedBy.typing" : "sfx.game.playedBy.scripts");
        var parts = g.By.Select(b => b.Count > 1 ? $"{b.Path} ×{b.Count}" : b.Path).ToList();
        int rest = g.Uses - g.By.Sum(b => b.Count);
        return Loc.F(rest > 0 ? "sfx.game.playedBy.more" : "sfx.game.playedBy", "places", string.Join(", ", parts), "count", rest);
    }

    /// <summary>Said under a long one's Play: the editor has only its beginning.</summary>
    public string SampleNote => VanillaSounds.IsSample(Game) ? Loc.F("sfx.game.sample", "seconds", VanillaSounds.SampleSeconds) : "";
}

/// <summary>The game's own recordings in the SFX tab, under the pack's (2.0.0): <see cref="GameList{TRow,TRecord}"/>, by what
/// each is for, each with a play button.</summary>
public sealed class GameSoundList : GameList<GameSoundRow, SfxViewModel>
{
    /// <param name="play">Plays a row's recording as the game plays it.</param>
    public GameSoundList(Func<IEnumerable<SfxViewModel>> sounds, Action<SfxViewModel> goTo, Action<GameSoundRow> change, Action showing, Action<GameSoundRow> play)
        : base(sounds, goTo, change, showing)
        => PlayCommand = new RelayCommand(p => { if ((p ?? Selected) is GameSoundRow row) play(row); }, p => (p ?? Selected) is GameSoundRow { CanPlay: true });

    public override ICommand? PlayCommand { get; }

    /// <summary>Every text key built from a name here, for the check that every text in the English file is shown.</summary>
    public static IEnumerable<string> ComposedTextKeys() => VanillaSounds.Recordings.Select(g => "sfx.game.group." + g.Group).Distinct();

    protected override IEnumerable<GameSoundRow> MakeRows() => VanillaSounds.Recordings.Select(g => new GameSoundRow(g));
    protected override string? IdChangedBy(SfxViewModel sound) => sound.Model.Changes?.Trim();
    protected override string NameOf(SfxViewModel sound) => sound.Display;
    protected override string HeadingKey => "sfx.game.heading";
}
