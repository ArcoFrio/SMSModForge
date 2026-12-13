using System;
using System.IO;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.View.Controls;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// The NPCs tab's preview draws what an NPC's jiggle carries past its picture's edge, as the game does (after 1.10.1,
/// S41; the author: "What I wanted was for the movement to flow as normal, even past the borders set before").
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class NpcPreviewPastTheEdgeTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-npcpastedge-" + Guid.NewGuid().ToString("N"));
    private const int Size = 128, Left = 68, Gap = 4;

    public NpcPreviewPastTheEdgeTests(ITestOutputHelper o)
    {
        _out = o;
        Directory.CreateDirectory(Path.Combine(_dir, "Npcs"));
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private void Png(string rel, Func<int, int, (byte B, byte G, byte R, byte A)> at, int w, int h)
    {
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var (b, g, r, a) = at(x, y);
                int i = (y * w + x) * 4;
                px[i] = b; px[i + 1] = g; px[i + 2] = r; px[i + 3] = a;
            }
        using var fs = File.Create(Path.Combine(_dir, rel));
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4)));
        enc.Save(fs);
    }

    /// <summary>The magenta square's columns as the preview draws it.</summary>
    private static (int X0, int X1) Square(NpcPreview preview)
    {
        int w = (int)Math.Round(preview.ActualWidth), h = (int)Math.Round(preview.ActualHeight);
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(preview);
        var px = new byte[w * h * 4];
        rtb.CopyPixels(px, w * 4, 0);
        int x0 = w, x1 = -1;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                if (px[i + 2] > 200 && px[i] > 200 && px[i + 1] < 80) { x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); }
            }
        return (x0, x1);
    }

    private static void Frames(NpcPreview npc, int count)
    {
        int from = npc.FramesShown;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (npc.FramesShown < from + count && clock.Elapsed < TimeSpan.FromSeconds(30)) WindowHarness.Wait(TimeSpan.FromMilliseconds(30));
    }

    /// <summary>
    /// Alone (no backdrop): a magenta square four texels short of the NPC's picture's right edge, its jiggle at rest,
    /// then carrying everything a sixth of the picture right (noise at no scale and no speed). Carried, the square's
    /// right side goes on past where its picture ends - many texels past it, not cut four texels on as the picture's
    /// edge cut it. The control: at rest, the square where it is drawn in the art.
    /// </summary>
    [Fact]
    public void An_NPCs_jiggle_is_drawn_past_its_pictures_edge_in_its_preview()
    {
        Png("Npcs/guard.png", (x, y) => x >= Left && x < Size - Gap && y >= 32 && y < 96 ? ((byte)255, (byte)0, (byte)255, (byte)255) : ((byte)0, (byte)0, (byte)0, (byte)0), Size, Size);
        Png("Npcs/noise.png", (_, _) => (255, 0, 0, 255), Size, Size);
        var pack = PackRepository.CreateEmpty("npcpastedge.pack");
        pack.Npcs.Add(new NpcDef
        {
            Key = "guard", DisplayName = "Guard", Sprite = "Npcs/guard.png", Mask = "Npcs/noise.png",
            Jiggle = new JiggleParams { Speed = 0f, Strength = 0f, Frequency = 4f, NoiseScale = 0f, NoiseSpeed = 0f, NoiseStrength = 0f },
        });
        PackRepository.Save(pack, _dir);

        var was = PreviewBackdropManager.Current;
        try
        {
            WindowHarness.Run(window =>
            {
                PreviewBackdropManager.Apply(PreviewBackdropManager.All.First(d => d.IsNone));
                var vm = (MainViewModel)window.DataContext;
                vm.OpenPackFromPath(_dir);
                ((TabControl)window.FindName("MainTabs")).SelectedIndex = MainTab.Npcs;
                WindowHarness.Pump();
                vm.SelectedNpc = vm.Npcs.First();
                WindowHarness.Pump();
                window.UpdateLayout();
                var npc = NpcPreviewIn(window);

                Frames(npc, 3);
                var rest = Square(npc);
                vm.SelectedNpc!.Model.Jiggle.NoiseStrength = 0.4f;
                Frames(npc, 3);
                var carried = Square(npc);
                double texel = (rest.X1 - rest.X0 + 1) / (double)(Size - Gap - Left);
                double past = (carried.X1 - rest.X1) / texel;
                _out.WriteLine($"the square at rest {rest}, carried {carried}: its right side {past:0.0} texels on (its picture ends {Gap} on); "
                               + $"strips {npc.Strips?.Count ?? 0}, reach {npc.Strips?.ReachX ?? 0}");
                Assert.True(rest.X1 > rest.X0, "control: the square is not drawn at rest");
                Assert.NotNull(npc.Strips);
                Assert.True(past > Gap + 8, $"the square's right side went {past:0.0} texels on: cut where its picture ends ({Gap})");
            });
        }
        finally { PreviewBackdropManager.Apply(was); }
    }

    private static NpcPreview NpcPreviewIn(System.Windows.DependencyObject root)
    {
        System.Collections.Generic.IEnumerable<NpcPreview> All(System.Windows.DependencyObject d)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            {
                var c = VisualTreeHelper.GetChild(d, i);
                if (c is NpcPreview n) yield return n;
                foreach (var m in All(c)) yield return m;
            }
        }
        return All(root).Single(n => n.IsVisible);
    }
}
