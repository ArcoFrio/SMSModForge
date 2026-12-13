using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SMSModForge.Model;
using SMSModForge.ViewModel;

namespace SMSModForge.View;

/// <summary>
/// An NPC's texture behind its row in the NPCs list (2.0.0, Arco's visual round: "Rows like Places', with the NPC's
/// texture. Semi-transparent background, but NOT stretched: only a strip of the texture that fits the row, aligned
/// to the row's right side"). The figure, cut to what of it is drawn, at its own shape: the band across its upper
/// half - head and shoulders - fills the strip from its right edge. Read off the UI thread, small, and again when the
/// NPC is given another texture. Shown through <see cref="PlaceArt"/>'s picture, as a place's is. The game's own people,
/// in the list under the pack's, have theirs the same way.
/// </summary>
public static class NpcArt
{
    /// <summary>The width a texture is read at: a strip is a few hundred wide.</summary>
    private const int ReadWidth = 320;

    private static readonly ConditionalWeakTable<INotifyPropertyChanged, Entry> Entries = new();

    /// <param name="npc">An <see cref="NpcViewModel"/>, or one of the game's people (<see cref="GamePersonRow"/>).</param>
    public static Entry EntryOf(INotifyPropertyChanged npc) => Entries.GetValue(npc, n => new Entry(n));

    /// <summary>The file its picture is read from now, or null.</summary>
    private static string? FileOf(INotifyPropertyChanged npc)
    {
        if (npc is GamePersonRow person) return person.PictureFile is { Length: > 0 } art ? art : null;
        string? root = PackRepository.ActivePackRoot;
        string sprite = (npc as NpcViewModel)?.Sprite ?? "";
        return string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(sprite) ? null : Path.Combine(root, sprite.Replace('/', Path.DirectorySeparatorChar));
    }

    /// <summary>One NPC's picture, read again when its texture changes.</summary>
    public sealed class Entry : INotifyPropertyChanged
    {
        private readonly WeakReference<INotifyPropertyChanged> _npc;
        private readonly Dispatcher _dispatcher;
        private int _asked;

        internal Entry(INotifyPropertyChanged npc)
        {
            _npc = new WeakReference<INotifyPropertyChanged>(npc);
            _dispatcher = Dispatcher.CurrentDispatcher;
            npc.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(NpcViewModel.Sprite) or nameof(GamePersonRow.PictureFile)) Read(); };
            Read();
        }

        private Brush? _picture;
        public Brush? Picture
        {
            get => _picture;
            private set
            {
                if (ReferenceEquals(_picture, value)) return;
                _picture = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Picture)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void Read()
        {
            if (!_npc.TryGetTarget(out var npc)) return;
            int asked = ++_asked;
            if (FileOf(npc) is not { } path) { Picture = null; return; }
            Task.Run(() => Strip(path)).ContinueWith(t =>
            {
                var brush = t.Status == TaskStatus.RanToCompletion ? t.Result : null;
                _dispatcher.BeginInvoke(new Action(() => { if (asked == _asked) Picture = brush; }));
            }, TaskScheduler.Default);
        }
    }

    /// <summary>The figure's head and shoulders as a brush filling a strip from its right edge, or null.</summary>
    internal static Brush? Strip(string path)
    {
        if (!File.Exists(path)) return null;
        var image = new BitmapImage();
        image.BeginInit();
        image.UriSource = new Uri(path, UriKind.Absolute);
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
        image.DecodePixelWidth = ReadWidth;
        image.EndInit();
        image.Freeze();
        var pixels32 = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        int w = pixels32.PixelWidth, h = pixels32.PixelHeight;
        var pixels = new byte[w * h * 4];
        pixels32.CopyPixels(pixels, w * 4, 0);

        // What of the texture is drawn: the figure, not the empty sheet round it.
        int left = w, right = -1, top = h, bottom = -1;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (pixels[(y * w + x) * 4 + 3] > 16)
                {
                    if (x < left) left = x;
                    if (x > right) right = x;
                    if (y < top) top = y;
                    if (y > bottom) bottom = y;
                }
        if (right < left || bottom < top) return null;
        double fw = right - left + 1, fh = bottom - top + 1;
        // The upper half: head and shoulders, whatever the strip's height.
        var bitmap = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
        bitmap.Freeze();
        var brush = new ImageBrush(bitmap)
        {
            ViewboxUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(left, top, fw, Math.Max(1, fh / 2)),
            Stretch = Stretch.UniformToFill,
            AlignmentX = AlignmentX.Right,
            AlignmentY = AlignmentY.Center,
        };
        brush.Freeze();
        return brush;
    }
}
