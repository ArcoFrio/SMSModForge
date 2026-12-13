using System;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SMSModForge.Model;
using SMSModForge.View.Controls;
using Xunit;
using FX = SMSModForge.Shared.Effects;

namespace SMSModForge.Tests;

/// <summary>
/// The game's own pink flash and camera flash as FX templates (2026-12-08). Measured in the game
/// (6_Effects/KissFlash, 6_Effects/Camera_Flash): the Effect_Canvas piece's alpha goes up to its peak (Pink 0.3,
/// White 1) over 0.1 s and back to nothing over 2 s. The preview draws what was measured.
/// </summary>
public sealed class GameFlashTemplateTests
{
    private const int Side = 16;

    /// <summary>The preview's own drawing of the effect, <paramref name="seconds"/> after it starts, over black.</summary>
    private static Color DrawnAt(EffectDef def, double seconds)
    {
        Color c = default;
        var thread = new Thread(() =>
        {
            TestDesktop.Enter();
            var sim = new EffectPreview.Sim(def, null);
            sim.Step(seconds);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, Side, Side));
                sim.Draw(dc, new Size(Side, Side));
            }
            var bitmap = new RenderTargetBitmap(Side, Side, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var px = new byte[Side * Side * 4];
            bitmap.CopyPixels(px, Side * 4, 0);
            int i = (Side / 2 * Side + Side / 2) * 4;
            c = Color.FromArgb(px[i + 3], px[i + 2], px[i + 1], px[i]);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return c;
    }

    [Fact]
    public void ThePinkFlashIsTheGamesPinkAtAThirdThenGone()
    {
        var pink = new EffectDef { Key = "p", Template = FX.PinkFlash };
        var peak = DrawnAt(pink, FX.GameFlashes.RiseSeconds);
        // 0.3 of (0.959, 0.476, 1) over black.
        Assert.InRange(peak.R, 71, 75);
        Assert.InRange(peak.G, 34, 38);
        Assert.InRange(peak.B, 75, 78);
        // Half way down the fall, QuadInOut is at a half: 0.15.
        var half = DrawnAt(pink, FX.GameFlashes.RiseSeconds + FX.GameFlashes.FallSeconds / 2);
        Assert.InRange(half.B, 36, 40);
        var gone = DrawnAt(pink, FX.GameFlashes.Seconds + 0.05);
        Assert.True(gone.R < 3 && gone.G < 3 && gone.B < 3, $"still drawn after the flash: {gone}");
    }

    [Fact]
    public void TheCameraFlashIsFullWhite_AndTheForgeFlashIsNotTheGames()
    {
        var white = DrawnAt(new EffectDef { Key = "w", Template = FX.CameraFlash }, FX.GameFlashes.RiseSeconds);
        Assert.True(white.R > 250 && white.G > 250 && white.B > 250, $"the camera flash at its peak: {white}");

        // Control: ModForge's own flash with a pink colour keeps its own timing - at 0.1 s it is not at its peak
        // (15 % of its default seconds), and it never reads the game's numbers.
        var forge = DrawnAt(new EffectDef { Key = "f", Template = FX.ForgePrefix + "flash", Color = "#FF00FFFF" }, FX.GameFlashes.RiseSeconds);
        Assert.True(forge.R < 250, $"the forge flash took the game's timing: {forge}");
        Assert.False(FX.GameFlashes.Is(FX.ForgePrefix + "flash"));
        Assert.True(FX.Find(FX.PinkFlash)!.IsVanilla && FX.Find(FX.CameraFlash)!.IsVanilla);
        // Its colour alone is an author's to set, and only where the effect changes the game's flash (2.0.0); one that plays
        // the game's flash, with a colour left in it, plays it as the game does.
        Assert.Equal(FX.Settings.Color, FX.Find(FX.PinkFlash)!.Settings);
        var blue = DrawnAt(new EffectDef { Key = "b", Template = FX.CameraFlash, ChangesGame = true, Color = "#0000FF" }, FX.GameFlashes.RiseSeconds);
        Assert.True(blue.R < 5 && blue.G < 5 && blue.B > 250, $"the camera flash changed to blue: {blue}");
        var played = DrawnAt(new EffectDef { Key = "p", Template = FX.CameraFlash, Color = "#0000FF" }, FX.GameFlashes.RiseSeconds);
        Assert.True(played.R > 250 && played.G > 250 && played.B > 250, $"the camera flash played, not changed: {played}");
    }
}
