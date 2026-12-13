using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SMSModForge.Localization;
using SMSModForge.Model;
using SMSModForge.Rendering;

namespace SMSModForge.Validation;

/// <summary>What a wallpaper does while it is up (2.0.0), where what it says is not what a player would get.</summary>
internal static class WallpaperChecks
{
    /// <summary>A GIF is kept as whole pictures on the graphics card; from here it is worth saying.</summary>
    public const int HeavyMegabytes = 400;

    public static void Add(List<ValidationIssue> issues, string packRoot, WallpaperDef w, string called, ISet<string> sounds, ISet<string> tracks)
    {
        string at = $"wallpapers[{w.Key}]";

        // The first whose conditions hold is shown: one with none always is, and neither the wallpaper's own nor any after it.
        int always = w.Pictures.FindIndex(p => p.Conditions.Count == 0 && !string.IsNullOrWhiteSpace(p.SpritePath));
        if (always >= 0) issues.Add(new(Severity.Warning, $"{at}.pictures[{always}].conditions", Loc.F("validation.wallpaper.pictureAlways", "name", called), "wallpaper.pictureAlways"));

        // Without the game's interface beside the editor, its sounds are not known, and a name may be one of them.
        if (VanillaUiLibrary.IsAvailable && !string.IsNullOrWhiteSpace(w.Sound) && !sounds.Contains(w.Sound.Trim()))
            issues.Add(new(Severity.Warning, $"{at}.sound", Loc.F("validation.wallpaper.unknownSound", "name", called, "sound", w.Sound), "wallpaper.unknownSound"));
        if (!string.IsNullOrWhiteSpace(w.Music) && !tracks.Contains(w.Music))
            issues.Add(new(Severity.Warning, $"{at}.music", Loc.F("validation.wallpaper.unknownTrack", "name", called, "track", w.Music), "wallpaper.unknownTrack"));

        if (string.IsNullOrWhiteSpace(packRoot)) return;
        foreach (var (path, where) in w.Files())
        {
            if (string.IsNullOrWhiteSpace(path) || Shared.MediaKinds.KindOf(path) != Shared.MediaKinds.Gif || Shared.PackPaths.IsFullPath(path)) continue;
            // Its pictures are written beside it as the pack is saved, with their size and number: the GIF is not opened here.
            string folder = Path.Combine(packRoot, Shared.MediaKinds.FramesFolderFor(path).Replace('/', Path.DirectorySeparatorChar));
            if (GifFrames.Read(folder) is not { } made) continue;
            long megabytes = (long)made.Width * made.Height * 4 * made.Delays.Count / (1024 * 1024);
            if (megabytes < HeavyMegabytes) continue;
            issues.Add(new(Severity.Info, $"{at}.{where}",
                           Loc.F("validation.wallpaper.heavyGif", "name", called, "path", path, "count", made.Delays.Count,
                                 "size", $"{made.Width} \u00d7 {made.Height}", "memory", megabytes), "wallpaper.heavyGif"));
        }
    }
}
