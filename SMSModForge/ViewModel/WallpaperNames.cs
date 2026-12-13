using System;
using System.Collections.Generic;
using System.Linq;
using SMSModForge.Model;

namespace SMSModForge.ViewModel;

/// <summary>
/// The PC's wallpapers as a box shows them, by name, while the pack stores the wallpaper's key - or, for one of the
/// game's, the name its object has (2.0.0, as <see cref="LevelNames"/> does for places).
/// </summary>
internal static class WallpaperNames
{
    /// <summary>The pack's own, then the game's. One of the pack's that changes one of the game's is left out: it is the
    /// game's that is selected.</summary>
    public static IEnumerable<(string Key, string Name)> All(ModPack? pack)
        => (pack?.Wallpapers ?? new()).Where(w => w.Changes == null)
               .Select(w => (w.Key, Name: string.IsNullOrWhiteSpace(w.DisplayName) ? w.Key : w.DisplayName))
               .OrderBy(w => w.Name, StringComparer.CurrentCultureIgnoreCase)
               .Concat(GameWallpapers.All.Select(g => (Key: g.Source, g.Name)));

    private static string? NameOf(string? key) => All(PackRepository.ActivePack).Where(w => w.Key == key).Select(w => w.Name).FirstOrDefault();

    /// <summary>What the box says for a stored key: the wallpaper's name, or the key itself when it names none.</summary>
    public static string Shown(string? key) => NameOf(key) ?? key ?? "";

    /// <summary>The key to store for what the box says: its own words keep the one it holds, a name typed stores that
    /// wallpaper's, anything else is stored as typed.</summary>
    public static string KeyFor(string? typed, string? current)
    {
        string text = typed ?? "", trimmed = text.Trim();
        if (trimmed.Length == 0) return text;
        if (string.Equals(NameOf(current)?.Trim(), trimmed, StringComparison.OrdinalIgnoreCase)) return current!;
        return All(PackRepository.ActivePack).Where(w => string.Equals(w.Name.Trim(), trimmed, StringComparison.OrdinalIgnoreCase))
                   .Select(w => w.Key).FirstOrDefault() ?? text;
    }
}
