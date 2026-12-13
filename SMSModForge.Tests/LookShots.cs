using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SMSModForge.View.Controls;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// The look's picture as a test reads it, shared by the place preview's ambience and weather tests (the review of Task 8:
/// the two held near-copies): wait until no look is being worked out, then make a new one come in after a change - a look
/// box switched and switched back, each switch waited for with nothing in flight before it (a look already on its way
/// would be taken for the switch's own, and the next switch would then ask for the look already shown and draw nothing
/// new) - and read what is on screen: the bitmap, or the card's picture as WPF reads it.
/// </summary>
internal static class LookShots
{
    /// <summary>What the look shows, as drawn (BGRA, rows from the top), and the part of the canvas it shows.</summary>
    internal sealed record Shot(byte[] Px, int W, int H, Rect View);

    /// <summary>Until no look is being worked out and none has come in for a while (a still place, under tests).</summary>
    internal static void Quiet(PlacePreview p)
    {
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(60);
        while (DateTime.UtcNow < until)
        {
            int passes = p.LookPasses;
            WindowHarness.Wait(TimeSpan.FromMilliseconds(250));
            if (!p.LookBusy && p.LookPasses == passes) return;
        }
        throw new Xunit.Sdk.XunitException("the look never came to rest");
    }

    /// <summary>
    /// The look's picture once a look made after <paramref name="change"/> has come in: the change, then
    /// <paramref name="flip"/> given each of <paramref name="states"/> in turn (a look box: each a new pass), each waited
    /// for with nothing in flight before it - so the picture read is one worked out from the state after the change,
    /// whether the change itself asked for a new look or not.
    /// </summary>
    internal static Shot After(PlacePreview p, Action change, string what, Action<bool> flip, params bool[] states)
    {
        change();
        foreach (bool state in states)
        {
            Quiet(p);
            int from = p.LookPasses;
            flip(state);
            Assert.True(WindowHarness.Until(() => p.LookPasses > from && !p.LookBusy, TimeSpan.FromSeconds(60)),
                        $"{what}: no new look came in with the box {(state ? "ticked" : "unticked")} (passes {p.LookPasses}, shown {p.LookShown}, "
                        + $"on the card {p.CardDrawsScene}, {p.CardFailure})");
        }
        Quiet(p);
        WindowHarness.Wait(TimeSpan.FromMilliseconds(300));
        var bmp = p.LookPicture() ?? throw new Xunit.Sdk.XunitException(what + ": no look on screen to read");
        var px = new byte[bmp.PixelWidth * bmp.PixelHeight * 4];
        new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0).CopyPixels(px, bmp.PixelWidth * 4, 0);
        return new Shot(px, bmp.PixelWidth, bmp.PixelHeight, p.LookViewRect);
    }
}
