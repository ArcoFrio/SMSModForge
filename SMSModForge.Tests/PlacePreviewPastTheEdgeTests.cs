using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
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
/// The place preview draws what an object's jiggle carries past its picture's edge, as the game does (after 1.10.1,
/// S41; the author: "What I wanted was for the movement to flow as normal, even past the borders set before").
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class PlacePreviewPastTheEdgeTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-pastedge-" + Guid.NewGuid().ToString("N"));
    private const int Size = 128;

    public PlacePreviewPastTheEdgeTests(ITestOutputHelper o)
    {
        _out = o;
        Directory.CreateDirectory(Path.Combine(_dir, "Art"));
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { /* temp */ } }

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

    /// <summary>A grey place with one object: a magenta square four columns short of its picture's right edge, moved
    /// by a jiggle mask of nothing but noise at no scale and no speed - carried right, past the edge, always.</summary>
    private void MakePack()
    {
        Png("Art/front.png", (_, _) => (0x40, 0x40, 0x40, 255), 256, 144);
        Png("Art/back.png", (_, _) => (0x40, 0x40, 0x40, 255), 256, 144);
        Png("Art/square.png", (x, y) => x >= 68 && x < Size - 4 && y >= 32 && y < 96 ? ((byte)255, (byte)0, (byte)255, (byte)255) : ((byte)0, (byte)0, (byte)0, (byte)0), Size, Size);
        Png("Art/noise.png", (_, _) => (255, 0, 0, 255), 64, 64);
        var pack = PackRepository.CreateEmpty("pastedge.pack");
        pack.Places.Add(new PlaceDef
        {
            Key = "Room", InternalName = "Room", DisplayName = "Room", BaseSprite = "Art/front.png", SecondarySprite = "Art/back.png",
            GameObjects =
            {
                new GameObjectDef
                {
                    Name = "Square", Sprite = "Art/square.png", SortingOrder = 5, Mask = "Art/noise.png", MaskKind = GameObjectDef.MaskJiggle,
                    Jiggle = new JiggleParams { Speed = 0f, Strength = 0f, Frequency = 4f, NoiseScale = 0f, NoiseSpeed = 0f, NoiseStrength = 0.4f },
                },
            },
        });
        PackRepository.Save(pack, _dir);
    }

    private static T Field<T>(object o, string name)
        => (T)o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(o)!;

    /// <summary>The magenta the preview draws, over the art's own box and right of it, out to as far again.</summary>
    private static (int OnArt, int PastIt) Drawn(PlacePreview preview, Image image, int rx, int ry, string? keepAs = null)
    {
        preview.UpdateLayout();
        var art = image.TransformToAncestor(preview).TransformBounds(new Rect(rx, ry, Size, Size));
        int w = (int)Math.Ceiling(preview.ActualWidth), h = (int)Math.Ceiling(preview.ActualHeight);
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(preview);
        if (keepAs != null)
        {
            using var fs = File.Create(keepAs);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            enc.Save(fs);
        }
        var px = new byte[w * h * 4];
        rtb.CopyPixels(px, w * 4, 0);
        int on = 0, past = 0;
        for (int y = (int)art.Top; y < (int)art.Bottom; y++)
            for (int x = (int)art.Left; x < (int)(art.Right + art.Width); x++)
            {
                if (x < 0 || y < 0 || x >= w || y >= h) continue;
                int i = (y * w + x) * 4;
                if (!(px[i + 2] > 200 && px[i] > 200 && px[i + 1] < 80)) continue;
                if (x < (int)art.Right - 1) on++;
                else if (x > (int)art.Right + 1) past++;
            }
        return (on, past);
    }

    /// <summary>
    /// With the shaders on, the object's picture covers its strips (as much more of its art's pixels each way as the
    /// jiggle can carry anything, the art where it was), and the square the jiggle carries past the art's right edge is
    /// drawn there. The control: with the shaders off the picture is the art's own, and nothing of it is past its edge.
    /// </summary>
    [Fact]
    public void An_objects_jiggle_is_drawn_past_its_pictures_edge_in_the_place_preview()
    {
        MakePack();
        WindowHarness.Run(window =>
        {
            var vm = (MainViewModel)window.DataContext;
            vm.OpenPackFromPath(_dir);
            ((TabControl)window.FindName("MainTabs")).SelectedIndex = MainTab.Places;
            WindowHarness.Pump();
            vm.SelectedPlace = vm.Places.First();
            WindowHarness.Pump();
            var preview = (PlacePreview)window.FindName("PlacePreviewMain");
            var toggle = (CheckBox)window.FindName("PlaceShaders");

            // The look over the scene is drawn again on its own clock, as below: until it has been, it is the one drawn
            // with the shaders on (the full run of 2026-12-12: 252 on the art and 68 past it with them off - exactly
            // what the shaders drew; never alone, where the look had not come in yet).
            int looks = preview.LookPasses;
            toggle.IsChecked = false;
            WindowHarness.Until(() => preview.LookPasses > looks, TimeSpan.FromSeconds(5));
            WindowHarness.Wait(TimeSpan.FromMilliseconds(800));
            WindowHarness.Pump();
            var plain = preview.ObjectImageFor("Square")!;
            Assert.Equal(Size, plain.Width);
            var (plainOn, plainPast) = Drawn(preview, plain, 0, 0);
            if (plainPast > 0)
            {
                // What a run that fails here had left behind (2026-12-08: it failed in a long run, never alone).
                string shot = Path.Combine(Path.GetTempPath(), "smsmodforge-pastedge-plain-" + Guid.NewGuid().ToString("N") + ".png");
                Drawn(preview, plain, 0, 0, shot);
                var box = plain.TransformToAncestor(preview).TransformBounds(new Rect(0, 0, Size, Size));
                _out.WriteLine($"shaders off, drawn past: parallax {EditorPrefs.PlacePreviewParallax}, shaders {EditorPrefs.PlacePreviewShaders}, "
                               + $"drift {preview.Drift}, transform {plain.RenderTransform.Value}, box {box}, "
                               + $"source {(plain.Source as BitmapSource)?.PixelWidth}x{(plain.Source as BitmapSource)?.PixelHeight} {plain.Source?.GetType().Name}; "
                               + $"preview {preview.ActualWidth}x{preview.ActualHeight}; picture {shot}");
            }

            toggle.IsChecked = true;
            Assert.True(WindowHarness.Until(() => preview.ShaderSteps > 0, TimeSpan.FromSeconds(10)), "the preview never drew its shaders");
            WindowHarness.Pump();
            var image = preview.ObjectImageFor("Square")!;
            int rx = (int)Math.Round((image.Width - Size) / 2), ry = (int)Math.Round((image.Height - Size) / 2);
            var expected = SMSModForge.Rendering.JiggleShader.StripsOf(
                SquarePixels(), Size, Size, vm.SelectedPlace!.Model.GameObjects.Single(g => g.Name == "Square").Jiggle!);
            var target = ((IEnumerable)Field<object>(preview, "_shaderTargets")).Cast<object>()
                .Single(t => ReferenceEquals(t.GetType().GetField("Image")!.GetValue(t), image));
            object F(string n) => target.GetType().GetField(n)!.GetValue(target)!;
            var output = (byte[])F("Output");
            int ow = (int)F("OutW"), oh = (int)F("OutH");
            int bufferPast = 0, bufferOn = 0, artRight = (int)Math.Round((double)(rx + Size) * ow / image.Width);
            for (int i = 0; i < output.Length; i += 4)
                if (output[i + 2] > 200 && output[i] > 200) { if (i / 4 % ow >= artRight) bufferPast++; else bufferOn++; }
            _out.WriteLine($"its picture {ow}x{oh}, source {((Image)F("Image")).Source?.GetType().Name}: magenta on the art {bufferOn}, past it {bufferPast}");
            // The view as shown: its look is drawn again on its own clock.
            WindowHarness.Wait(TimeSpan.FromMilliseconds(800));
            WindowHarness.Pump();
            var (on, past) = Drawn(preview, image, rx, ry);
            _out.WriteLine($"picture {image.Width}x{image.Height} (reach {rx} x {ry}, the rule's {expected.ReachX} x {expected.ReachY}); "
                           + $"magenta on the art {on}, past its edge {past}; shaders off: {plainOn} and {plainPast}");
            Assert.Equal(expected.ReachX, rx);
            Assert.Equal(expected.ReachY, ry);
            Assert.True(past > on / 10, "nothing of the square drawn past the art's edge");
            Assert.True(plainPast == 0, "control: with the shaders off something is drawn past the art's edge");
            Assert.True(plainOn > 0, "control: with the shaders off the square is not drawn at all");
        });
    }

    private static byte[] SquarePixels()
    {
        var px = new byte[Size * Size * 4];
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
                if (x >= 68 && x < Size - 4 && y >= 32 && y < 96)
                {
                    int i = (y * Size + x) * 4;
                    px[i] = 255; px[i + 2] = 255; px[i + 3] = 255;
                }
        return px;
    }
}
