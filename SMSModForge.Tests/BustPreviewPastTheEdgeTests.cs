using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SMSModForge.Model;
using SMSModForge.Rendering;
using SMSModForge.Services;
using SMSModForge.View.Controls;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// The Characters tab's bust preview draws what a bust's jiggle carries past its art's sides, as the game does (after
/// 1.10.1; the author: "What I wanted was for the movement to flow as normal, even past the borders set before" - "We
/// can go with widening the frame"). The preview is wider than the bust by <see cref="BackdropScene.BustMargin"/>
/// each side, alone and over a backdrop.
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class BustPreviewPastTheEdgeTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-bustpastedge-" + Guid.NewGuid().ToString("N"));
    private const int Size = JiggleShader.Size, Left = 180, Gap = 4, Top = 96, Bottom = 160;

    public BustPreviewPastTheEdgeTests(ITestOutputHelper o)
    {
        _out = o;
        Directory.CreateDirectory(Path.Combine(_dir, "Busts"));
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private void Png(string rel, Func<int, int, (byte B, byte G, byte R, byte A)> at)
    {
        var px = new byte[Size * Size * 4];
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                var (b, g, r, a) = at(x, y);
                int i = (y * Size + x) * 4;
                px[i] = b; px[i + 1] = g; px[i + 2] = r; px[i + 3] = a;
            }
        using var fs = File.Create(Path.Combine(_dir, rel));
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(Size, Size, 96, 96, PixelFormats.Bgra32, null, px, Size * 4)));
        enc.Save(fs);
    }

    /// <summary>A magenta square <see cref="Gap"/> texels short of the art's right side; every texel of the mask on
    /// the noise alone (blue), its jiggle at rest.</summary>
    private void Pack()
    {
        Png("Busts/anna.png", (x, y) => x >= Left && x < Size - Gap && y >= Top && y < Bottom
            ? ((byte)255, (byte)0, (byte)255, (byte)255) : ((byte)0, (byte)0, (byte)0, (byte)0));
        Png("Busts/noise.png", (_, _) => (255, 0, 0, 255));
        var pack = PackRepository.CreateEmpty("bustpastedge.pack");
        var anna = new CharacterDef { Key = "anna", Name = "Anna", DisplayName = "Anna" };
        anna.Outfits.Add(new OutfitDef
        {
            Key = "casual", GameObjectName = "Anna_Casual", BaseSprite = "Busts/anna.png", MaskSprite = "Busts/noise.png",
            Jiggle = new JiggleParams { Speed = 0f, Strength = 0f, Frequency = 4f, NoiseScale = 0f, NoiseSpeed = 0f, NoiseStrength = 0f },
        });
        pack.Characters.Add(anna);
        PackRepository.Save(pack, _dir);
    }

    /// <summary>The magenta square's columns in the picture the preview drew (its own pixels, the bust's square
    /// <see cref="JigglePreview.BustX"/> in), from rows the square is on.</summary>
    private static (int X0, int X1) Square(JigglePreview preview)
    {
        var bitmap = (WriteableBitmap)preview.Source;
        int w = bitmap.PixelWidth, h = bitmap.PixelHeight;
        var px = new byte[w * h * 4];
        bitmap.CopyPixels(px, w * 4, 0);
        int x0 = w, x1 = -1;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                if (px[i + 2] > 150 && px[i] > 150 && px[i + 1] < 100) { x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); }
            }
        return (x0, x1);
    }

    private static void Frames(JigglePreview preview, int count)
    {
        int from = preview.FramesShown;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (preview.FramesShown < from + count && clock.Elapsed < TimeSpan.FromSeconds(30)) WindowHarness.Wait(TimeSpan.FromMilliseconds(30));
    }

    /// <summary>
    /// At rest the square ends <see cref="Gap"/> texels short of the art's right side (the control: drawn where it is
    /// in the art). Carried a sixth of the art right (noise at no scale and no speed), its right side goes on past the
    /// art's side - many texels past it, out into the wider frame - where the bust's own square cut it
    /// <see cref="Gap"/> texels on before.
    /// </summary>
    private void Carried(string backdrop)
    {
        Pack();
        var was = PreviewBackdropManager.Current;
        try
        {
            var def = PreviewBackdropManager.All.First(d => d.Name == backdrop);
            PreviewBackdropManager.Apply(def);
            if (!def.IsNone) Assert.NotNull(def.BustSceneWaited());
            WindowHarness.Run(window =>
            {
                var vm = (MainViewModel)window.DataContext;
                vm.OpenPackFromPath(_dir);
                ((TabControl)window.FindName("MainTabs")).SelectedIndex = MainTab.Characters;
                WindowHarness.Pump();
                ((CheckBox)window.FindName("FadeInToggle")).IsChecked = false;
                ((CheckBox)window.FindName("BreathingToggle")).IsChecked = false;
                vm.SelectedCharacter = vm.Characters.First(c => c.Model.Key == "anna");
                vm.SelectedOutfit = vm.SelectedCharacter.Outfits.First();
                WindowHarness.Pump();
                window.UpdateLayout();
                var preview = (JigglePreview)window.FindName("PreviewControl");

                Frames(preview, 4);
                Assert.Equal(!def.IsNone, preview.OverBackdrop);
                var rest = Square(preview);
                vm.SelectedOutfit!.Model.Jiggle.NoiseStrength = 0.4f;
                Frames(preview, 4);
                var carried = Square(preview);
                int artRight = JigglePreview.BustX + JiggleShader.RenderSize;   // the art's right side in the picture
                double perTexel = JiggleShader.RenderSize / (double)Size;
                double restShort = (artRight - 1 - rest.X1) / perTexel, past = (carried.X1 - (artRight - 1)) / perTexel;
                _out.WriteLine($"{backdrop}: picture {((WriteableBitmap)preview.Source).PixelWidth} wide, the art's right side at {artRight}; "
                               + $"the square at rest {rest} ({restShort:0.0} texels short of it), carried {carried} ({past:0.0} texels past it)");
                Assert.Equal(JigglePreview.FrameWidth, ((WriteableBitmap)preview.Source).PixelWidth);
                Assert.True(rest.X1 > rest.X0, "control: the square is not drawn at rest");
                Assert.InRange(restShort, Gap - 1, Gap + 1);
                Assert.True(past > 8, $"the square's right side went {past:0.0} texels past the art's side: cut at the bust's own square");
            });
        }
        finally { PreviewBackdropManager.Apply(was); }
    }

    [Fact]
    public void A_busts_jiggle_is_drawn_past_its_arts_side_in_its_preview_alone() => Carried("None");

    [Fact]
    public void A_busts_jiggle_is_drawn_past_its_arts_side_in_its_preview_over_the_room() => Carried("MyRoom");
}
