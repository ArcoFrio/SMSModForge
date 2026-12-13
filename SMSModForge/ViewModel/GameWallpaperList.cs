using System;
using System.Collections.Generic;
using System.Linq;
using SMSModForge.Localization;
using SMSModForge.Model;

namespace SMSModForge.ViewModel;

/// <summary>One of the game's wallpapers in the Wallpapers tab's list.</summary>
public sealed class GameWallpaperRow : GameRow
{
    internal GameWallpaperRow(GameWallpapers.Entry game)
        : base(game.Source, "9_MainCanvas/Desktop/Wallpaper/" + game.Source, game.Name, "") => Game = game;   // English on purpose: where the game's scene keeps it

    public GameWallpapers.Entry Game { get; }

    public override string Note => Game.NeverOffered ? Loc.T("wallpapers.game.neverOffered") : Game.Locked ? Loc.T("wallpapers.game.locked") : "";

    /// <summary>What the player has to have done in the game for it to be offered.</summary>
    public string Opens => OpensOf(Game);

    internal static string OpensOf(GameWallpapers.Entry? game)
        => game == null ? "" : !game.Locked ? Loc.T("wallpapers.game.opens.free")
            : Loc.F(game.NeverOffered ? "wallpapers.game.opens.never" : "wallpapers.game.opens", "what", string.Join(" ", game.Opens.Select(VanillaVariableHints.For)));
}

/// <summary>The game's own wallpapers in the Wallpapers tab, under the pack's (2.0.0): <see cref="GameList{TRow,TRecord}"/>.
/// One the pack does not change is shown on the desktop beside the list.</summary>
public sealed class GameWallpaperList : GameList<GameWallpaperRow, WallpaperViewModel>
{
    public GameWallpaperList(Func<IEnumerable<WallpaperViewModel>> wallpapers, Action<WallpaperViewModel> goTo, Action<GameWallpaperRow> change, Action showing)
        : base(wallpapers, goTo, change, showing) { }

    protected override IEnumerable<GameWallpaperRow> MakeRows() => GameWallpapers.All.Select(g => new GameWallpaperRow(g));
    protected override string? IdChangedBy(WallpaperViewModel wallpaper) => wallpaper.Model.Changes;
    protected override string NameOf(WallpaperViewModel wallpaper) => wallpaper.Display;
    protected override string HeadingKey => "wallpapers.game.heading";
}
