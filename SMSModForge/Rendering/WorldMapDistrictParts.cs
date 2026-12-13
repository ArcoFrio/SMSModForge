using System;
using System.Collections.Generic;
using System.Linq;
using SMSModForge.Model;

namespace SMSModForge.Rendering;

/// <summary>
/// Which district each part of the World Map's picture shows (2.0.0, Arco's visual round 2, MA3: "either change the
/// entire texture, or just the individual district ones as well"): the part a district's button lights when it is
/// clicked - the game's own instructions remember it (<c>global worldmap-district</c>) before lighting it. Every part
/// is one district's in 1.8E; a part none names is listed by its own name.
/// </summary>
public static class WorldMapDistrictParts
{
    /// <summary>One part of the map's picture: its name under <c>Map_Big</c>, the district button that lights it
    /// (<c>District_Buttons</c>' child, null for none), the words on that button, and the part's art.</summary>
    public sealed record Entry(string Part, string? District, string? Words, int Width, int Height, string Path);

    private static IReadOnlyList<Entry>? _all;
    private static readonly object Gate = new();

    /// <summary>Every part, the districts' by their words, then any with none; empty when the game's map was not
    /// shipped.</summary>
    public static IReadOnlyList<Entry> All
    {
        get
        {
            lock (Gate) return _all ??= Read();
        }
    }

    private const string Buttons = "District_Buttons/";

    private static IReadOnlyList<Entry> Read()
    {
        var data = WorldMapData.Game;
        if (data == null) return Array.Empty<Entry>();
        var lit = new Dictionary<string, string>(StringComparer.Ordinal);   // part -> district
        foreach (var (path, lists) in data.Scripts)
        {
            if (!path.StartsWith(Buttons, StringComparison.Ordinal) || path.IndexOf('/', Buttons.Length) >= 0) continue;
            if (!lists.TryGetValue("click", out var steps)) continue;
            var remembered = steps.FirstOrDefault(st => st.Do == "remember" && !string.IsNullOrEmpty(st.Value));
            if (remembered != null) lit.TryAdd(remembered.Value, path.Substring(Buttons.Length));
        }
        var words = Words();
        return data.Parts
            .Select(part =>
            {
                string? district = lit.TryGetValue(part.Name, out var d) ? d : null;
                return new Entry(part.Name, district, district != null && words.TryGetValue(district, out var w) ? w : district,
                                 part.Width, part.Height, part.Path);
            })
            .OrderBy(e => e.District == null)
            .ThenBy(e => e.Words ?? e.Part, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>The words on each district's button, as the game's screen has them.</summary>
    private static Dictionary<string, string> Words()
    {
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        var vanilla = VanillaUiLibrary.Node(VanillaUiCatalog.Find(ViewModel.MainViewModel.MapButtonsScreen));
        if (vanilla == null) return found;
        var districts = VanillaUiSeed.FromBase(vanilla, VanillaUiLibrary.Assets.NameForKey).Children.FirstOrDefault(c => c.Name == "District_Buttons");
        foreach (var node in districts?.Children ?? new List<UiNodeDef>())
            if (WordsOf(node) is { } t) found.TryAdd(node.Name, t.Value.Trim());
        return found;
    }

    private static UiTextDef? WordsOf(UiNodeDef node)
        => node.Text is { } t && !string.IsNullOrWhiteSpace(t.Value) ? t : node.Children.Select(WordsOf).FirstOrDefault(t => t != null);
}
