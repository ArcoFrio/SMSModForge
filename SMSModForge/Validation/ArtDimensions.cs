using System;
using System.Collections.Generic;
using System.IO;
using SMSModForge.Model;
using SMSModForge.Localization;

namespace SMSModForge.Validation;

/// <summary>
/// Checks that a pack's art is the size it will be drawn at.
/// <para/>
/// The runtime fits art of any size to the frame it was authored for, so a
/// wrong size no longer breaks anything. It is still worth saying: fitting is a
/// rescue, not a feature. Art authored at the frame's own size is the only art
/// whose pixels land one-to-one on screen, and an author who did not mean to
/// hand over a 512x512 bust wants to hear about it here rather than wonder why
/// it looks soft in game.
/// <para/>
/// Two things are worth separate messages, because they have different fixes:
/// a size that is simply not the expected one (rescaled, still fine), and an
/// ASPECT that is not the frame's (letterboxed, with transparent bars where the
/// art does not reach). The second is nearly always a mistake.
/// <para/>
/// MASKS are deliberately not checked. A mask is sampled in UV space, so its
/// resolution is free — PlaceFactory says as much where it loads one — and the
/// editor's own mask painter always writes a 256x256 buffer. Checking them
/// meant painting a place mask in ModForge produced a file ModForge then
/// complained about.
/// </summary>
internal static class ArtDimensions
{
    // Codes are stable identifiers an author's ignore list is keyed on; see
    // ValidationIssue.Code. Renaming one silently un-ignores it, so don't.
    public const string CodeBustSize    = "art.bustSize";
    public const string CodeBustAspect  = "art.bustAspect";
    public const string CodeLevelSize   = "art.levelSize";
    public const string CodeLevelAspect = "art.levelAspect";
    public const string CodeSceneSize   = "art.sceneSize";
    public const string CodeSceneAspect = "art.sceneAspect";
    public const string CodeUnreadable  = "art.unreadable";

    // The frames themselves live with the fitting rule, so a check and a
    // preview can never come to disagree about what the right size IS.
    public const int BustPixels = Rendering.ArtFit.BustPixels;
    public const int LevelWidth = Rendering.ArtFit.LevelWidth;
    public const int LevelHeight = Rendering.ArtFit.LevelHeight;
    public const int ScenePixels = Rendering.ArtFit.ScenePixels;

    /// <summary>
    /// Read a PNG's dimensions without decoding the pixels.
    /// <para/>
    /// Straight from the IHDR chunk, which the PNG format puts first: eight
    /// bytes of signature, then a chunk header, then width and height as
    /// big-endian 32-bit. Decoding whole images would make Validate as slow as
    /// the pack is large, for two numbers sitting at a fixed offset.
    /// </summary>
    public static bool TryReadPngSize(string absPath, out int width, out int height)
    {
        width = height = 0;
        try
        {
            using var f = File.OpenRead(absPath);
            Span<byte> head = stackalloc byte[24];
            if (f.Read(head) < 24) return false;

            // 89 P N G \r \n 26 \n
            if (head[0] != 0x89 || head[1] != 'P' || head[2] != 'N' || head[3] != 'G')
                return false;
            // Bytes 12..15 are the chunk type; it has to be IHDR for the
            // dimensions to be where we are about to look.
            if (head[12] != 'I' || head[13] != 'H' || head[14] != 'D' || head[15] != 'R')
                return false;

            width  = (head[16] << 24) | (head[17] << 16) | (head[18] << 8) | head[19];
            height = (head[20] << 24) | (head[21] << 16) | (head[22] << 8) | head[23];
            return width > 0 && height > 0;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// <see cref="TryReadPngSize"/>, remembered for the file as it is - its path, length and last write - so a check
    /// run on every save opens only the pictures that changed (2.0.0: opening all of a large pack's pictures again
    /// was a sixth of each save's check). A picture replaced is a different length or a later write, and read again.
    /// </summary>
    private static bool TryReadPngSizeKnown(FileInfo file, out int width, out int height)
    {
        var stamp = (file.Length, file.LastWriteTimeUtc.Ticks);
        if (SizesKnown.TryGetValue(file.FullName, out var known) && known.Stamp == stamp)
        {
            (width, height) = (known.Width, known.Height);
            return true;
        }
        // Only a size that was read is kept: one that could not be (a file held open by another program) is tried
        // again next time, as before.
        if (!TryReadPngSize(file.FullName, out width, out height)) return false;
        if (SizesKnown.Count > 50_000) SizesKnown.Clear();
        SizesKnown[file.FullName] = (stamp, width, height);
        return true;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, ((long, long) Stamp, int Width, int Height)> SizesKnown
        = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Compare one file against the frame it is drawn in, adding at most one
    /// issue. A missing file is not our business — the existing checks already
    /// report those, and reporting it twice helps nobody.
    /// </summary>
    public static void Check(List<ValidationIssue> issues, string packRoot, string rel,
                             string where, int frameW, int frameH,
                             string sizeCode, string aspectCode, string what)
    {
        if (string.IsNullOrWhiteSpace(packRoot) || string.IsNullOrWhiteSpace(rel)) return;

        string abs = Path.Combine(packRoot, rel.Replace('/', Path.DirectorySeparatorChar));
        var info = new FileInfo(abs);
        if (!info.Exists) return;

        if (!TryReadPngSizeKnown(info, out int w, out int h))
        {
            issues.Add(new(Severity.Warning, where,
                Loc.F("validation.art.unreadable", "what", what), CodeUnreadable));
            return;
        }

        if (w == frameW && h == frameH) return;

        // Aspect first: it is the more specific complaint, and saying both
        // about one file is just the same news twice.
        bool sameAspect = (long)w * frameH == (long)h * frameW;
        if (!sameAspect)
        {
            issues.Add(new(Severity.Warning, where,
                Loc.F("validation.art.aspect", "what", what, "size", $"{w}x{h}", "frame", $"{frameW}x{frameH}"),
                aspectCode));
            return;
        }

        issues.Add(new(Severity.Info, where,
            Loc.F("validation.art.size", "what", what, "size", $"{w}x{h}", "frame", $"{frameW}x{frameH}"),
            sizeCode));
    }

    /// <summary>Every art check across a pack.</summary>
    public static void CheckAll(List<ValidationIssue> issues, ModPack pack, string packRoot)
    {
        if (string.IsNullOrWhiteSpace(packRoot)) return;

        foreach (var c in pack.Characters)
        {
            foreach (var o in c.Outfits)
            {
                string w = $"characters[{c.Name}].outfits[{o.Key}]";

                Check(issues, packRoot, o.BaseSprite, $"{w}.baseSprite",
                      BustPixels, BustPixels, CodeBustSize, CodeBustAspect, Loc.T("validation.art.bust"));
                // A part borrowed from the game's own bust is the game's, at the
                // game's size: nothing of the pack's to measure.
                if (o.BlinkEnabled && !Shared.GameArt.IsBorrowed(o.BlinkSprite))
                    Check(issues, packRoot, o.BlinkSprite, $"{w}.blinkSprite",
                          BustPixels, BustPixels, CodeBustSize, CodeBustAspect, Loc.T("validation.art.blink"));

                // Overlays share the bust's frame exactly: they are separate
                // sprites drawn on the same rig, so a mismatch shows as a mouth
                // that sits in the wrong place rather than as a scaling nicety.
                if (o.Mouth != null && o.Mouth.Enabled && !string.IsNullOrWhiteSpace(o.Mouth.Prefix)
                    && !Shared.GameArt.IsBorrowed(o.Mouth.Prefix))
                    for (int i = 1; i <= 4; i++)
                        Check(issues, packRoot, o.Mouth.Prefix + i + ".PNG",
                              $"{w}.mouth[{i}]", BustPixels, BustPixels,
                              CodeBustSize, CodeBustAspect, Loc.F("validation.art.mouthFrame", "number", i));

                if (o.Expression != null && o.Expression.Enabled &&
                    !string.IsNullOrWhiteSpace(o.Expression.Prefix) && !Shared.GameArt.IsBorrowed(o.Expression.Prefix))
                    foreach (var name in new[] { "Happy", "Angry", "Sad", "Flirty" })
                        Check(issues, packRoot, o.Expression.Prefix + name + ".PNG",
                              $"{w}.expression[{name}]", BustPixels, BustPixels,
                              CodeBustSize, CodeBustAspect, Loc.F("validation.art.expression", "name", name));
            }
        }

        foreach (var p in pack.Places)
        {
            string w = $"places[{p.Key}]";
            Check(issues, packRoot, p.BaseSprite, $"{w}.baseSprite",
                  LevelWidth, LevelHeight, CodeLevelSize, CodeLevelAspect, Loc.T("validation.art.frontLayer"));
            Check(issues, packRoot, p.SecondarySprite, $"{w}.secondarySprite",
                  LevelWidth, LevelHeight, CodeLevelSize, CodeLevelAspect, Loc.T("validation.art.backLayer"));
        }

        foreach (var sc in pack.Scenes)
        {
            // Stills only. This reads a PNG header to get dimensions, so a
            // GIF or a video fails that read and gets reported as "not a PNG" -
            // which is true, useless, and wrong about the file being a problem.
            // Both are fitted at runtime exactly as a still is, so there is
            // nothing here they could get wrong.
            if (SMSModForge.Shared.MediaKinds.IsAnimated(sc.SceneSprite ?? "")) continue;

            // The art only. A scene's FRAME is checked against nothing on
            // purpose: it is a piece of design at whatever size it was drawn,
            // it is not fitted at runtime, and the two the tool ships are
            // 297x310 and 388x405 - so a 256 rule would call both of them
            // wrong.
            Check(issues, packRoot, sc.SceneSprite, $"scenes[{sc.Key}].sceneSprite",
                  ScenePixels, ScenePixels, CodeSceneSize, CodeSceneAspect, Loc.T("validation.art.scene"));
        }
    }
}
