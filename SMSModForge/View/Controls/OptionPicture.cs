using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SMSModForge.Model;
using SMSModForge.Shared;
using SMSModForge.ViewModel;

namespace SMSModForge.View.Controls;

/// <summary>A row whose list of targets is one of a category's things, in a level where they are in one.</summary>
internal interface ITargetRow
{
    /// <summary>What the row's target is picked among now: its category, as the pack stores it, and its level.</summary>
    (string Category, string Level) PicksAmong { get; }
}

/// <summary>
/// The small picture beside a level, an object, an NPC, a bust or a scene in a dropdown (2.0.0, Arco's R5: "the object
/// and level pickers would show pictures"). It is the open list's only: where the same words are the closed box's it
/// takes no room. A thing without a picture keeps the room, so that the names stay in line; a list of things that have
/// none (the UI's) has no room for one.
/// <para/>
/// A row asks for its picture once it is in sight: a list makes all of its rows as it opens, and drawing the game's
/// hundred and fifty levels for the ten that are seen took the editor eighteen seconds.
/// </summary>
public sealed class OptionPicture : Border
{
    private const double High = 32, LevelWide = 57;

    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private int _asked;
    private string? _level, _art;
    private bool _waiting;
    private ScrollViewer? _list;

    /// <summary>What is shown now: for tests.</summary>
    internal ImageSource? Picture => _image.Source;

    public OptionPicture()
    {
        Child = _image;
        Height = High;
        Margin = new Thickness(0, 1, 8, 1);
        VerticalAlignment = VerticalAlignment.Center;
        Visibility = Visibility.Collapsed;
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
        Loaded += (_, _) =>
        {
            for (DependencyObject? at = this; at != null && _list == null; at = VisualTreeHelper.GetParent(at)) _list = at as ScrollViewer;
            if (_list != null) _list.ScrollChanged += OnScrolled;
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            if (_list != null) _list.ScrollChanged -= OnScrolled;
            _list = null;
        };
        DataContextChanged += (_, _) => { if (IsLoaded) Refresh(); };
        // What was typed hides the rows that do not answer to it, and brings others up into sight.
        IsVisibleChanged += (_, _) => Look();
    }

    private void OnScrolled(object sender, ScrollChangedEventArgs e) => Look();

    private bool InSight()
    {
        if (!IsLoaded || !IsVisible) return false;
        if (_list is not { } list) return true;
        var here = TransformToAncestor(list).TransformBounds(new Rect(RenderSize));
        return here.Bottom > 0 && here.Top < list.ActualHeight;
    }

    /// <summary>Ask for the picture, if it is in sight and has none.</summary>
    private void Look()
    {
        if (_waiting || _image.Source != null || _level == null && string.IsNullOrWhiteSpace(_art) || !InSight()) return;
        int asked = _asked;
        if (_level != null)
        {
            _waiting = true;
            LevelThumbs.Ask(_level, () => asked == _asked && (InSight() || (_waiting = false)), picture =>
            {
                if (asked != _asked) return;
                _waiting = false;
                _image.Source = picture;
            });
        }
        else Load(_art!, asked);
    }

    private ComboBox? Box()
    {
        for (DependencyObject? at = this; at != null; at = VisualTreeHelper.GetParent(at))
            if (at is ComboBoxItem item) return ItemsControl.ItemsControlFromItemContainer(item) as ComboBox;
        return null;
    }

    private void Refresh()
    {
        _asked++;
        _waiting = false;
        _image.Source = null;
        var box = Box();
        string? level = null, art = null;
        bool has = false;
        if (box != null && DataContext is NavigatorTargetOption option)
        {
            if (LevelThumbs.IsLevel(option.Token)) level = option.Token;
            else art = NodeActionViewModel.BustArtLookup?.Invoke(option.Token);
            has = level != null || !string.IsNullOrEmpty(art);
        }
        else if (box?.DataContext is ITargetRow row && DataContext is string name)
        {
            var (category, at) = row.PicksAmong;
            has = category is NodeActionViewModel.CatBust or NodeActionViewModel.CatOverlay or NodeActionViewModel.CatNpcs or NodeActionViewModel.CatScene;
            if (has)
                art = NodeActionViewModel.SceneOf(category, name) is { } scene ? (string.IsNullOrEmpty(scene.GamePicture) ? scene.SceneSprite : scene.GamePicture)
                                                                               : NodeActionViewModel.ArtOf(category, name, at, "", placesToo: false);
        }
        Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        Width = level != null ? LevelWide : High;
        _level = level;
        _art = art;
        // Where the row is, is known once the list has been laid out.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(Look));
    }

    private void Load(string sprite, int asked)
    {
        string? root = PackRepository.ActivePackRoot;
        string? path = PackPaths.IsFullPath(sprite) ? sprite : string.IsNullOrEmpty(root) ? null : Path.Combine(root, sprite.Replace('/', Path.DirectorySeparatorChar));
        if (path == null || !File.Exists(path)) { _art = null; return; }
        const int side = (int)High * 2;   // a screen scaled up, and smoothing to work from
        if (Thumbnails.TryCached(path, side, out var hit)) { _image.Source = hit; return; }
        Task.Run(() => Thumbnails.Load(path, side)).ContinueWith(t => Dispatcher.InvokeAsync(() => { if (asked == _asked) _image.Source = t.Result; }), TaskScheduler.Default);
    }
}
