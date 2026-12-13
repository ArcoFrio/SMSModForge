using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SMSModForge.ViewModel;

namespace SMSModForge.View;

/// <summary>
/// The levels' pictures at the size a dropdown shows them (2.0.0): drawn as the Places list's are
/// (<see cref="PlaceArt"/>), one at a time while the editor is idle, for the rows in sight only, and kept small - a
/// list of the game's hundred levels at the size they are drawn would hold a hundred megabytes. A place of the pack's,
/// or a level it adds to, is drawn again once it has changed.
/// <para/>
/// Kept in memory only: a game level's picture is the game's art, which the editor shows and never writes out.
/// </summary>
internal static class LevelThumbs
{
    /// <summary>Twice a row's picture, for a screen scaled up.</summary>
    internal const int Width = 114, Height = 64;

    private const string Games = "vanilla:", Packs = "place:", Own = "self:";

    private static readonly Dictionary<string, (string What, ImageSource? Picture)> Kept = new(StringComparer.Ordinal);
    private static readonly LinkedList<(string Token, Func<bool> Wanted, Action<ImageSource?> Give)> Waiting = new();
    private static bool _busy;
    private static DateTime _askedAt;

    /// <summary>How long after the last row came into sight the drawing starts: a list being scrolled is not held up by
    /// a tenth of a second for each picture on the way.</summary>
    private static readonly TimeSpan Settled = TimeSpan.FromMilliseconds(120);

    /// <summary>How many have been drawn: for tests.</summary>
    internal static int DrawnCount { get; private set; }

    /// <summary>Whether a stored word names a level: a place of the pack's, or one of the game's.</summary>
    public static bool IsLevel(string? token)
        => token != null && (token.StartsWith(Games, StringComparison.Ordinal) || token.StartsWith(Packs, StringComparison.Ordinal) || token.StartsWith(Own, StringComparison.Ordinal));

    /// <summary>The picture of <paramref name="token"/>'s level, given at once when it is known and once it is drawn
    /// otherwise - unless it is not <paramref name="wanted"/> any more by then (the row scrolled out of sight).</summary>
    public static void Ask(string token, Func<bool> wanted, Action<ImageSource?> give)
    {
        if (Kept.TryGetValue(token, out var kept))
        {
            give(kept.Picture);
            if (kept.What == WhatIsDrawn(token)) return;
        }
        Waiting.AddLast((token, wanted, give));
        _askedAt = DateTime.UtcNow;
        NextSoon();
    }

    private static void NextSoon()
    {
        if (_busy || Waiting.Count == 0) return;
        _busy = true;
        var wait = _askedAt + Settled - DateTime.UtcNow;
        if (wait <= TimeSpan.Zero) { Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(Next)); return; }
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = wait };
        timer.Tick += (_, _) => { timer.Stop(); _busy = false; NextSoon(); };
        timer.Start();
    }

    private static void Next()
    {
        _busy = false;
        while (Waiting.First is { } first)
        {
            Waiting.RemoveFirst();
            var (token, wanted, give) = first.Value;
            if (!wanted()) continue;
            string what = WhatIsDrawn(token);
            if (!Kept.TryGetValue(token, out var kept) || kept.What != what)
            {
                Kept[token] = kept = (what, Draw(token));
                DrawnCount++;
            }
            give(kept.Picture);
            break;
        }
        NextSoon();
    }

    /// <summary>The pack's own record of a level: its place, or what it adds to the game's. Null for a level of the
    /// game's it leaves alone.</summary>
    private static object? RecordOf(string token)
    {
        if (PlaceArt.Pack is not { } vm) return null;
        if (token.StartsWith(Games, StringComparison.Ordinal))
            return vm.VanillaExtensions.FirstOrDefault(x => string.Equals(x.Source, token, StringComparison.OrdinalIgnoreCase));
        string key = token.Substring(token.IndexOf(':') + 1);
        return vm.Places.FirstOrDefault(p => p.Key == key);
    }

    private static string WhatIsDrawn(string token)
        => RecordOf(token) is { } record ? PlaceArt.WhatIsDrawn(record, PlaceArt.Pack!.PackRoot, PlaceArt.Pack.Npcs.Select(n => n.Model).ToList()) : "";

    private static ImageSource? Draw(string token)
    {
        string? root = PlaceArt.Pack?.PackRoot;
        var npcs = PlaceArt.Pack?.Npcs.Select(n => n.Model).ToList() ?? new();
        var brush = RecordOf(token) is { } record ? PlaceArt.CardPicture(record, root, npcs)
                  : token.StartsWith(Games, StringComparison.Ordinal) ? PlaceArt.CardPictureOfLevel(token.Substring(Games.Length), root, npcs)
                  : null;
        if ((brush as ImageBrush)?.ImageSource is not BitmapSource large) return null;
        var small = new WriteableBitmap(new TransformedBitmap(large, new ScaleTransform((double)Width / large.PixelWidth, (double)Height / large.PixelHeight)));
        small.Freeze();
        return small;
    }
}
