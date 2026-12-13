using System;
using System.Linq;
using SMSModForge.Model;

namespace SMSModForge.ViewModel;

/// <summary>
/// A level as a box shows it once chosen: by its place's name, while the pack goes on storing the level's token
/// (<c>vanilla:&lt;level&gt;</c>, <c>place:&lt;key&gt;</c>) - 2.0.0, Arco's visual round: "after selecting, the text
/// should display the place's name rather than the identifier like it is currently". Read from the pack that is open
/// and the game's place list, so a renamed place reads by its new name.
/// </summary>
internal static class LevelNames
{
    /// <summary>The place's name for a level token; null for anything that is not a known level.</summary>
    public static string? NameOf(string? token)
    {
        if (string.IsNullOrEmpty(token)) return null;
        if (token.StartsWith("vanilla:", StringComparison.Ordinal))
            return VanillaPlaces.FindByGoName(token.Substring("vanilla:".Length))?.DisplayName;
        if (token.StartsWith("place:", StringComparison.Ordinal))
        {
            string key = token.Substring("place:".Length);
            var place = PackRepository.ActivePack?.Places.FirstOrDefault(p => p.Key == key);
            return place == null ? null : string.IsNullOrWhiteSpace(place.DisplayName) ? place.Key : place.DisplayName;
        }
        return null;
    }

    /// <summary>What the box says for a stored value: the place's name, or the value itself when it names no known
    /// level (a <c>{placeholder}</c> a rule fills in, a level the list does not have - which then reads red).</summary>
    public static string Shown(string? token) => NameOf(token) ?? token ?? "";

    /// <summary>
    /// The value to store for what the box says. Its own words back (the box re-saying the level it holds) keep the
    /// level held; a place's name, typed, stores that place's token - the pack's place first where one of the game's
    /// has the same name, as the list puts the pack's first; anything else is stored as typed.
    /// </summary>
    public static string TokenFor(string? typed, string? current)
    {
        string text = typed ?? "";
        string trimmed = text.Trim();
        if (trimmed.Length == 0) return text;
        if (NameOf(current) is { } held && string.Equals(held.Trim(), trimmed, StringComparison.OrdinalIgnoreCase))
            return current!;
        var place = PackRepository.ActivePack?.Places.FirstOrDefault(
            p => string.Equals(p.DisplayName?.Trim(), trimmed, StringComparison.OrdinalIgnoreCase));
        if (place != null) return "place:" + place.Key;
        var vanilla = VanillaPlaces.All.FirstOrDefault(
            v => string.Equals(v.DisplayName, trimmed, StringComparison.OrdinalIgnoreCase));
        if (vanilla != null) return "vanilla:" + vanilla.GoName;
        return text;
    }
}
