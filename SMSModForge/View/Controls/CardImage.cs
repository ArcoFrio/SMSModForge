using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace SMSModForge.View.Controls;

/// <summary>
/// A picture the window shows straight from the card (<see cref="Rendering.Gpu.GpuSharedPicture"/>, after 1.10.1):
/// WPF's own <see cref="D3DImage"/>, with a way to read what it shows.
/// </summary>
internal sealed class CardImage : D3DImage
{
    /// <summary>What the window shows from it, read off the card by WPF itself (the copy it makes to draw it without
    /// the card, as a RenderTargetBitmap does) - for tests.</summary>
    internal BitmapSource? Copy() => CopyBackBuffer();

    protected override Freezable CreateInstanceCore() => new CardImage();
}
