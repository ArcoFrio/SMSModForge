using System.Collections.Generic;
using System.Linq;
using SMSModForge.Model;

namespace SMSModForge.Services;

/// <summary>
/// Where a music track plays (2026-12-08, the Music tab): every line, rule, place hook, task and screen
/// whose actions switch to it, every button that switches to it on the way, every wallpaper that has it while the PC
/// is open, and - when it plays in place of one of the game's tracks - everywhere the game plays that one. The same walk a rename follows, so what this
/// lists is what renaming the track would change.
/// </summary>
public static class MusicUses
{
    public enum Kind { Switches, Button, Wallpaper }

    /// <summary>One place that switches to the track: how, where in words, and the path the editor goes there
    /// by (empty when it is no one record).</summary>
    public sealed record Use(Kind Kind, string Where, string Path);

    public static List<Use> Of(ModPack? pack, string key)
    {
        var uses = new List<Use>();
        if (pack == null || string.IsNullOrEmpty(key)) return uses;
        var seen = new HashSet<(Kind, string)>();
        void Add(Kind kind, PackWalk.Spot at)
        {
            if (seen.Add((kind, at.Where))) uses.Add(new Use(kind, at.Where, at.Path));
        }

        // The game finds a track by its name, as it is written: Transform.Find.
        foreach (var (a, at) in PackWalk.ActionsAt(pack))
        {
            if (a.Params == null) continue;
            foreach (var s in ActionSchemas.For(a.Type))
                if (s.Type == ParamType.MusicRef && a.Params.TryGetValue(s.Key, out var v) && v == key)
                    Add(Kind.Switches, at);
        }
        foreach (var (music, at) in PackWalk.MusicButtonsAt(pack))
            if (music == key) Add(Kind.Button, at);
        foreach (var w in pack.Wallpapers)
            if (w.Music == key) Add(Kind.Wallpaper, PackWalk.Wallpaper(w));

        return uses.OrderBy(u => u.Kind).ToList();
    }
}
