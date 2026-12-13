using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SMSModForge.Rendering;
using SMSModForge.Rendering.Gpu;
using SMSModForge.View.Controls;
using Xunit;
using Color4 = Vortice.Mathematics.Color4;

namespace SMSModForge.Tests;

/// <summary>
/// The window shows a picture straight from the card (after 1.10.1, the full-screen preview's frame rate): drawn on
/// the previews' Direct3D 11 device into a <see cref="GpuSharedPicture"/>, put in a <see cref="CardImage"/>, and what
/// WPF shows of it is what was drawn - read by WPF itself, and as a picture of an Image showing it. Two pictures of
/// two colours: each shows its own (a surface that was not really handed over, or read from the wrong one, shows
/// the other or nothing).
/// </summary>
public sealed class GpuSharedPictureTests
{
    private static void OnSta(Action body)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { TestDesktop.Enter(); body(); } catch (Exception e) { failure = e; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) throw new Exception(failure.Message, failure);
    }

    private static (byte B, byte G, byte R, byte A) PixelOf(BitmapSource picture, int x, int y)
    {
        var converted = picture.Format == PixelFormats.Bgra32 || picture.Format == PixelFormats.Pbgra32
            ? picture : new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0);
        var px = new byte[4];
        converted.CopyPixels(new Int32Rect(x, y, 1, 1), px, 4, 0);
        return (px[0], px[1], px[2], px[3]);
    }

    /// <summary>What the window shows of <paramref name="picture"/>, read by WPF itself: straight BGRA, rows from the top.</summary>
    private static byte[] Shown(GpuSharedPicture picture)
    {
        byte[]? bytes = null;
        OnSta(() =>
        {
            var image = new CardImage();
            image.Lock();
            image.SetBackBuffer(D3DResourceType.IDirect3DSurface9, picture.Surface9, true);
            image.AddDirtyRect(new Int32Rect(0, 0, picture.Width, picture.Height));
            image.Unlock();
            var copy = image.Copy() ?? throw new Xunit.Sdk.XunitException("WPF read nothing back from the shared picture");
            var converted = copy.Format == PixelFormats.Bgra32 ? copy : new FormatConvertedBitmap(copy, PixelFormats.Bgra32, null, 0);
            bytes = new byte[picture.Width * picture.Height * 4];
            converted.CopyPixels(bytes, picture.Width * 4, 0);
        });
        return bytes!;
    }

    /// <summary>
    /// A place's look drawn into the window's picture is exactly the look the previews were given back before - every
    /// byte (Programs/Show.hlsl puts each byte in as it is). Control: a picture of the same size the look was not drawn
    /// into differs nearly everywhere.
    /// </summary>
    [Fact]
    public void TheSharedPictureHoldsExactlyTheLookReadBack()
    {
        var gpu = GpuDevice.Shared;
        Assert.True(gpu != null, "no graphics card device: " + GpuDevice.SharedFailure);
        var room = new BackdropScene(PreviewBackdrop.Load(System.IO.Path.Combine(GameRun.RepoRoot(), "SMSModForge", "Resources", "Backdrops", "MyRoom")));
        room.Prepare();
        using var milking = GpuMilking.TryCreate();
        using var scene = GpuPlaceScene.TryCreate();
        using var post = GpuPost.TryCreate();
        var frame = PlaceFrameSamples.Make(room, milking!, BackdropRender.PostParts.All);
        var readBack = new byte[frame.Vw * frame.Vh * 4];
        scene!.Draw(frame, post!, readBack);

        using var shared = GpuSharedPicture.TryCreate(gpu!, frame.Vw, frame.Vh, out string? why) ?? throw new Xunit.Sdk.XunitException("no shared picture: " + why);
        using var untouched = GpuSharedPicture.TryCreate(gpu!, frame.Vw, frame.Vh, out why) ?? throw new Xunit.Sdk.XunitException("no shared picture: " + why);
        scene.Draw(frame, post!, null, shared);
        var shown = Shown(shared);
        int off = 0;
        for (int i = 0; i < readBack.Length; i++) if (readBack[i] != shown[i]) off++;
        Assert.True(off == 0, $"{off} of {readBack.Length} bytes of the look in the window's picture are not the look read back");

        var nothing = Shown(untouched);
        int differ = 0;
        for (int i = 0; i < readBack.Length; i += 4) if (readBack[i] != nothing[i] || readBack[i + 1] != nothing[i + 1] || readBack[i + 2] != nothing[i + 2]) differ++;
        Assert.True(differ > readBack.Length / 4 * 0.9, $"a picture the look was not drawn into matches it at {readBack.Length / 4 - differ} of {readBack.Length / 4} pixels - the comparison sees nothing");
    }

    [Fact]
    public void TheWindowShowsWhatTheCardDrewIntoTheSharedPicture()
    {
        var gpu = GpuDevice.Shared;
        Assert.True(gpu != null, "no graphics card device: " + GpuDevice.SharedFailure);
        const int W = 64, H = 32;
        using var first = GpuSharedPicture.TryCreate(gpu!, W, H, out string? why) ?? throw new Xunit.Sdk.XunitException("no shared picture: " + why);
        using var second = GpuSharedPicture.TryCreate(gpu!, W, H, out why) ?? throw new Xunit.Sdk.XunitException("no shared picture: " + why);
        var colours = new[] { (B: (byte)51, G: (byte)102, R: (byte)204), (B: (byte)230, G: (byte)153, R: (byte)25) };
        lock (gpu!.Gate)
        {
            var ctx = gpu.Clean();
            ctx.ClearRenderTargetView(first.Target, new Color4(colours[0].R / 255f, colours[0].G / 255f, colours[0].B / 255f, 1f));
            ctx.ClearRenderTargetView(second.Target, new Color4(colours[1].R / 255f, colours[1].G / 255f, colours[1].B / 255f, 1f));
            gpu.Finish();
        }
        OnSta(() =>
        {
            foreach (var (picture, colour) in new[] { (first, colours[0]), (second, colours[1]) })
            {
                var image = new CardImage();
                image.Lock();
                image.SetBackBuffer(D3DResourceType.IDirect3DSurface9, picture.Surface9, true);
                image.AddDirtyRect(new Int32Rect(0, 0, W, H));
                image.Unlock();
                Assert.Equal(W, image.PixelWidth);
                Assert.Equal(H, image.PixelHeight);

                var copy = image.Copy();
                Assert.True(copy != null, "WPF read nothing back from the shared picture");
                Assert.Equal((colour.B, colour.G, colour.R, (byte)255), PixelOf(copy!, W / 2, H / 2));

                // As the window draws it: an Image showing it, drawn into a bitmap.
                var shown = new Image { Source = image, Width = W, Height = H, Stretch = Stretch.Fill };
                shown.Measure(new Size(W, H));
                shown.Arrange(new Rect(0, 0, W, H));
                var shot = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
                shot.Render(shown);
                Assert.Equal((colour.B, colour.G, colour.R, (byte)255), PixelOf(shot, W / 2, H / 2));
            }
        });
    }
}
