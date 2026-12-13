using System;
using System.Collections.Generic;
using System.Linq;
using SMSModForge.Localization;
using SMSModForge.Rendering;

namespace SMSModForge.Model;

/// <summary>
/// The game's own desktop wallpapers (2.0.0, 1.8E): <c>9_MainCanvas/Desktop/Wallpaper/Wallpaper (0)</c> to <c>(13)</c>, each
/// with its button in <c>9_MainCanvas/Wallpaperselection/UI_Core/List</c>. The number is the game's: what its variable
/// <c>Wallpaper</c> is set to. Nine of them are locked: their button's own script switches it off as the list opens until a
/// story variable is true (GAME_UPDATE_CHECKS.md).
/// </summary>
public static class GameWallpapers
{
    /// <param name="Number">The game's number for it.</param>
    /// <param name="Who">Whose picture it is, or nothing.</param>
    /// <param name="Opens">The game's variables that unlock it: one of them is enough. None: offered from the start.</param>
    /// <param name="NeverOffered">Nothing in the game sets what unlocks it.</param>
    public sealed record Entry(int Number, string Who, string[] Opens, bool NeverOffered = false)
    {
        /// <summary>Its object's name, which a pack's change names it by.</summary>
        public string Source => SMSModForge.Shared.ChosenWallpaper.GamesOwnName(Number);

        public bool Locked => Opens.Length > 0;

        /// <summary>"Wallpaper 8 (Katarina)".</summary>
        public string Name => Who.Length == 0 ? Loc.F("wallpapers.game.name", "number", Number) : Loc.F("wallpapers.game.nameOf", "number", Number, "who", Who);
    }

    private static Entry Free(int number, string who = "") => new(number, who, Array.Empty<string>());

    // English on purpose: the game's variables, and its characters' names.
    public static readonly IReadOnlyList<Entry> All = new[]
    {
        Free(0), Free(1), Free(2), Free(3), Free(4, "Anna"),
        new Entry(5, "Anna", new[] { "M-Stage-2-nude" }), new Entry(6, "Anna", new[] { "M-Stage-4-sex" }),
        new Entry(7, "Anna", new[] { "celeste-quest-done" }), new Entry(8, "Katarina", new[] { "katarina-player-friends" }),
        new Entry(9, "Anna", new[] { "M-Stage-6A-Romanced" }), new Entry(10, "Anna", new[] { "M-Stage-6A-Corrupted" }),
        new Entry(11, "Alice", new[] { "alice-solo-done" }),   // or "threesome-done", which nothing sets
        new Entry(12, "Isabella", new[] { "isabella-fucked" }, NeverOffered: true),
        new Entry(13, "Charlotte", new[] { "cheeseburger-done" }),
    };

    public static Entry? Find(string? source) => source == null ? null : All.FirstOrDefault(e => e.Source == source);

    /// <summary>Its picture, as the editor ships the game's; null without the game's extracted interface.</summary>
    public static UiSprite? Picture(string? source)
    {
        var image = ImageOf(source);
        if (image == null) return null;
        return image.SpriteKey.Length > 0 ? VanillaUiLibrary.Assets.Sprite(image.SpriteKey) : VanillaUiLibrary.Assets.SpriteByName(image.Sprite);
    }

    /// <summary>The file of that picture: what a mask for it is painted over.</summary>
    public static string? PictureFile(string? source)
    {
        var image = ImageOf(source);
        string file = image == null ? "" : VanillaUiLibrary.Assets.FileFor(image.SpriteKey.Length > 0 ? image.SpriteKey : image.Sprite);
        return file.Length > 0 ? file : null;
    }

    private static VanillaUiSurface.Image? ImageOf(string? source)
        => Find(source) == null || !VanillaUiLibrary.IsAvailable ? null
         : VanillaUiLibrary.Surface(GameDesktop.Surface)?.Root.Children.FirstOrDefault(c => c.Name == "Desktop")
               ?.Children.FirstOrDefault(c => c.Name == "Wallpaper")?.Children.FirstOrDefault(c => c.Name == source)?.Image;
}
