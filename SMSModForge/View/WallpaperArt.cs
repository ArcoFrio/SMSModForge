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
/// A wallpaper's picture behind its row in the Wallpapers list (2.0.0, Arco's visual round 2: rows like Places', "the
/// wallpaper image only", not the desktop's other elements): the band across its middle at its own shape, as long as a
/// place's. Read off the UI thread, small, and again when the wallpaper is given another picture. Shown through
/// <see cref="PlaceArt"/>'s picture, as a place's is.
/// </summary>
public static class WallpaperArt
{
    private static readonly ConditionalWeakTable<WallpaperViewModel, Entry> Entries = new();

    public static Entry EntryOf(WallpaperViewModel wallpaper) => Entries.GetValue(wallpaper, w => new Entry(w));

    private static readonly System.Collections.Generic.Dictionary<string, Brush?> Games = new();

    /// <summary>One of the game's wallpapers as a brush filling a strip, or null.</summary>
    public static Brush? StripOfGames(string? source)
    {
        if (GameWallpapers.Find(source) == null) return null;
        lock (Games)
        {
            if (Games.TryGetValue(source!, out var known)) return known;
            Brush? made = null;
            if (GameWallpapers.Picture(source) is { } p)
            {
                var image = BitmapSource.Create(p.Width, p.Height, 96, 96, PixelFormats.Pbgra32, null, p.Pixels, p.Width * 4);
                image.Freeze();
                made = AsStrip(image);
            }
            return Games[source!] = made;
        }
    }

    /// <summary>One wallpaper's picture, read again when its file changes.</summary>
    public sealed class Entry : INotifyPropertyChanged
    {
        private readonly WeakReference<WallpaperViewModel> _wallpaper;
        private readonly Dispatcher _dispatcher;
        private int _asked;

        internal Entry(WallpaperViewModel wallpaper)
        {
            _wallpaper = new WeakReference<WallpaperViewModel>(wallpaper);
            _dispatcher = Dispatcher.CurrentDispatcher;
            wallpaper.PropertyChanged += (_, e) =>
            {
                if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(WallpaperViewModel.SpritePath)) Read();
            };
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
            if (!_wallpaper.TryGetTarget(out var wallpaper)) return;
            int asked = ++_asked;
            string? path = Controls.WallpaperPreview.FileOf(PackRepository.ActivePackRoot, wallpaper.SpritePath);
            // One that changes the game's and keeps its picture.
            if (path == null) { Picture = string.IsNullOrWhiteSpace(wallpaper.SpritePath) ? StripOfGames(wallpaper.Changes) : null; return; }
            Task.Run(() => Strip(path)).ContinueWith(t =>
            {
                var brush = t.Status == TaskStatus.RanToCompletion ? t.Result : null;
                _dispatcher.BeginInvoke(new Action(() => { if (asked == _asked) Picture = brush; }));
            }, TaskScheduler.Default);
        }
    }

    /// <summary>The picture as a brush filling a strip from its right edge, or null.</summary>
    internal static Brush? Strip(string path)
    {
        if (!File.Exists(path)) return null;
        var image = new BitmapImage();
        image.BeginInit();
        image.UriSource = new Uri(path, UriKind.Absolute);
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
        image.DecodePixelWidth = PlaceArt.Width;
        image.EndInit();
        image.Freeze();
        return AsStrip(image);
    }

    private static Brush AsStrip(ImageSource image)
    {
        var brush = new ImageBrush(image) { Stretch = Stretch.UniformToFill, AlignmentX = AlignmentX.Right, AlignmentY = AlignmentY.Center };
        brush.Freeze();
        return brush;
    }
}
