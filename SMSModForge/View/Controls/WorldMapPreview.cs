using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Newtonsoft.Json;
using SMSModForge.Localization;
using SMSModForge.Model;
using SMSModForge.Rendering;
using SMSModForge.Services;
using SMSModForge.ViewModel;

namespace SMSModForge.View.Controls;

/// <summary>
/// The Map tab's preview (2.0.0, Arco's visual round, M2): the World Map as the game shows it, with the pack's
/// buttons in it. "The full map sprite with its animation, every map button. Clicking a button opens its sub-items
/// with the game's little animation."
/// <list type="bullet">
/// <item>The picture: the game's twelve parts, or the pack's own picture over the space they cover, drawn through a
/// port of the game's map material (<see cref="WorldMapMaterial"/>) - its gradient, outline, hand-drawn wobble and
/// the pale fade it opens with, over the pack's fade length.</item>
/// <item>The district buttons and the rings of buttons, from the screen's tree as the UI tab holds it (so a restyle
/// shows), the pack's map buttons added to their rings as the plugin adds them - the last children, every child
/// spaced evenly round the pack's radius (the game's <c>ArrangeInCircle</c>).</item>
/// <item>What happens is what the game's own instructions do (<see cref="WorldMapData.Scripts"/>), played step by
/// step: a district's hover, its click (the zoom, the ring turning in), a ring's Return.</item>
/// <item>Pointing at a ring's button shows the place it travels to, named and pictured; clicking one of the pack's
/// picks its card. Picking a card takes the map to its ring and marks the button.</item>
/// </list>
/// Its data context is the editor's <see cref="MainViewModel"/>; it follows every change to the pack's map buttons,
/// the map's look and the screen's tree, made again when it is shown (Arco's visual round 2, "extremely laggy": it
/// was made again at every step of the pack's history, the Map tab open or not). Under <see cref="TestMode"/> its clock
/// runs only when a test moves it (<see cref="Advance"/>).
/// <para/>
/// Only the game's map and what the Map tab adds to it are drawn (round 2: "no unnecessary renders other than just
/// the vanilla map system plus what we add to it"): a restyle of the game's own objects shows, an object the pack put on
/// the map's screen itself does not. The whole map, top to bottom, with nothing behind it (round 2: "not on a frame
/// ... the actual full map from top to bottom"), in the game's colour (<see cref="GameColourTable"/>).
/// </summary>
public sealed partial class WorldMapPreview : Grid
{
    private const double ScreenW = 1920, ScreenH = 1080;

    private readonly Canvas _screen = new() { Width = ScreenW, Height = ScreenH };
    /// <summary>The part of the screen shown: the space the map takes at rest (<see cref="Frame"/>). A district zoomed
    /// into runs past it to the preview's own edges (cut at the map's space, it was a frame again).</summary>
    private readonly Canvas _view = new() { Width = ScreenW, Height = ScreenH };
    private readonly Canvas _core = new() { Width = ScreenW, Height = ScreenH };
    private readonly Canvas _picture = new() { Width = ScreenW, Height = ScreenH, IsHitTestVisible = false };
    private readonly Canvas _districts = new() { Width = ScreenW, Height = ScreenH };
    private readonly Canvas _rings = new() { Width = ScreenW, Height = ScreenH };
    private readonly MatrixTransform _coreTransform = new();
    private readonly Border _card;
    private readonly Image _cardPicture = new() { Width = 192, Height = 108, Stretch = Stretch.UniformToFill };
    private readonly TextBlock _cardName = new() { FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, MaxWidth = 192, Margin = new Thickness(0, 5, 0, 0) };
    private readonly TextBlock _cardNote = new() { TextWrapping = TextWrapping.Wrap, MaxWidth = 192, FontSize = 11 };
    private readonly TextBlock _missing = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Visibility = Visibility.Collapsed };

    /// <summary>
    /// The map at rest: often enough for the hand-drawn wobble (3.5 steps a second) and nothing more. While anything
    /// moves - a hover, a zoom, a ring turning in, the fade - the map moves with the display's own frames instead
    /// (<see cref="Wake"/>). It ran on this timer at 16 ms for all of it until 2.0.0, and Windows fires a timer like it
    /// about every 32 ms, unevenly: every animation of the map played at some 30 frames a second on a 165 Hz display
    /// (Arco: "The world map still feels very laggy").
    /// </summary>
    private readonly DispatcherTimer _clock = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(50) };
    private bool _everyFrame;
    private readonly DispatcherTimer _later = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(150) };
    private readonly Stopwatch _watch = new();
    private double _lastTick;

    public WorldMapPreview()
    {
        _core.RenderTransform = _coreTransform;
        _core.Children.Add(_picture);
        _core.Children.Add(_districts);
        _core.Children.Add(_rings);
        _screen.Children.Add(_core);
        _view.Children.Add(_screen);
        Children.Add(new Viewbox { Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Top, Child = _view });

        _missing.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextMuted");
        Children.Add(_missing);

        _cardName.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Text");
        _cardNote.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextMuted");
        var cardStack = new StackPanel();
        cardStack.Children.Add(new Border { Child = _cardPicture, CornerRadius = new CornerRadius(2), ClipToBounds = true });
        cardStack.Children.Add(_cardName);
        cardStack.Children.Add(_cardNote);
        _card = new Border
        {
            Child = cardStack, Padding = new Thickness(6), CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Visibility = Visibility.Collapsed, IsHitTestVisible = false,
        };
        _card.SetResourceReference(Border.BackgroundProperty, "Theme.Surface");
        _card.SetResourceReference(Border.BorderBrushProperty, "Theme.Border");
        Children.Add(_card);

        ClipToBounds = true;
        _clock.Tick += (_, _) => { if (!_everyFrame) Tick(); };
        _later.Tick += (_, _) => { _later.Stop(); if (IsVisible) Rebuild(); else _stale = true; };
        DataContextChanged += (_, e) => Follow(e.NewValue as MainViewModel);
        IsVisibleChanged += (_, _) => OnShown();
        Unloaded += (_, _) => { _clock.Stop(); Sleep(); };
    }

    // ── Following the pack ──────────────────────────────────────────────────────────────────────────────────────

    private MainViewModel? _vm;
    private MapLookViewModel? _look;
    private readonly HashSet<ObservableObject> _watched = new();

    private void Follow(MainViewModel? vm)
    {
        if (_vm != null)
        {
            _vm.PropertyChanged -= OnPackChanged;
            _vm.MapButtons.CollectionChanged -= OnButtonsChanged;
            _vm.GameMapChanges.CollectionChanged -= OnButtonsChanged;
            _vm.GameMap.PropertyChanged -= OnGameMapChanged;
            _vm.Undo.StateChanged -= Soon;
        }
        foreach (var b in _watched) b.PropertyChanged -= OnButtonChanged;
        _watched.Clear();
        Look(null);
        _vm = vm;
        if (vm != null)
        {
            vm.PropertyChanged += OnPackChanged;
            vm.MapButtons.CollectionChanged += OnButtonsChanged;
            vm.GameMapChanges.CollectionChanged += OnButtonsChanged;
            vm.GameMap.PropertyChanged += OnGameMapChanged;
            vm.Undo.StateChanged += Soon;
            WatchButtons();
            Look(vm.MapLook);
        }
        Soon();
    }

    private void Look(MapLookViewModel? look)
    {
        if (_look != null) _look.PropertyChanged -= OnLookChanged;
        _look = look;
        if (_look != null) _look.PropertyChanged += OnLookChanged;
    }

    private void OnPackChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.MapLook): Look(_vm?.MapLook); Soon(); break;
            case nameof(MainViewModel.PackRoot): Soon(); break;
            case nameof(MainViewModel.SelectedMapButton):
            // One of the game's made a change of: its row was picked already, so only this says so.
            case nameof(MainViewModel.SelectedGameMapButton): GoToSelected(); break;
        }
    }

    private void OnButtonsChanged(object? sender, NotifyCollectionChangedEventArgs e) { WatchButtons(); Soon(); }

    private void WatchButtons()
    {
        if (_vm == null) return;
        foreach (var b in _vm.MapButtons)
            if (_watched.Add(b)) b.PropertyChanged += OnButtonChanged;
        foreach (var b in _vm.GameMapChanges)
            if (_watched.Add(b)) b.PropertyChanged += OnButtonChanged;
    }

    /// <summary>One of the game's buttons picked in its list: shown on the map.</summary>
    private void OnGameMapChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GameMapButtonList.Selected)) GoToSelected();
    }

    private void OnButtonChanged(object? sender, PropertyChangedEventArgs e) => Soon();

    private void OnLookChanged(object? sender, PropertyChangedEventArgs e)
    {
        // A new fade length is shown by fading again; the rest is drawn again.
        if (e.PropertyName == nameof(MapLookViewModel.FadeSeconds)) _fadeFrom = _time;
        Soon();
    }

    /// <summary>Draw again once the changes stop (a slider dragged, words typed); at once under the tests. Not while
    /// the map is not shown: it is drawn again when it is.</summary>
    private void Soon()
    {
        if (_dragged != null) return;   // the one held is moved by hand; drawn again when it is let go (DropDistrict)
        if (!IsVisible) { _stale = true; _later.Stop(); return; }
        if (TestMode.Active) { Rebuild(); return; }
        _later.Stop();
        _later.Start();
    }

    /// <summary>Something changed while the map was not shown.</summary>
    private bool _stale;

    /// <summary>
    /// The map built and drawn before the Map tab is first opened (MainWindow.WarmUp): its parts, pictures and buttons,
    /// so the first visit only places them. Laying the tab out ahead did not reach it - the map builds when it is shown,
    /// and off screen it is not - and the first visit cost 460 to 780 ms, the second about 25 (UiDelayTests, 2.0.0).
    /// The game's colour still loading (it loads in the background as the editor opens), the map waits for it: built
    /// without it, the first visit would build it again in it (Tick).
    /// </summary>
    internal void BuildAhead()
    {
        if (IsVisible || _vm == null) return;
        if (!_colourAwaited && !TestMode.Active && PreviewQualityManager.Current.Colour && PreviewBackdropManager.GameLook == null)
        {
            _colourAwaited = true;
            var room = PreviewBackdropManager.All.First(d => !d.IsNone);
            Task.Run(() => room.SceneWaited())
                .ContinueWith(_ => Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, (Action)BuildAhead), TaskScheduler.Default);
            return;
        }
        if (_built != null && !_stale && ReferenceEquals(ColourNow(), _colour)) return;
        Rebuild();
    }

    /// <summary>The game's colour has been waited for once (BuildAhead): a look that cannot load is not waited for again.</summary>
    private bool _colourAwaited;

    private void OnShown()
    {
        if (IsVisible)
        {
            // The map is opened again: the game's fade from nothing, at rest. Under the tests its clock stands still,
            // so it is shown as it is once faded in; a test of the fade opens it again itself (Reopen).
            Rest();
            if (TestMode.Active) _fadeFrom = double.NegativeInfinity;
            if (_built == null || _stale) Rebuild();
            GoToSelected();
            if (TestMode.Active) PaintNow();
            else { _watch.Restart(); _lastTick = 0; _clock.Start(); Wake(); }
        }
        else { _clock.Stop(); Sleep(); }
    }

    /// <summary>Something has started moving: the map moves with every frame the display draws until it stops.</summary>
    private void Wake()
    {
        if ((TestMode.Active && !LiveClockForTests) || _everyFrame || !IsVisible) return;
        if (!_watch.IsRunning) { _watch.Restart(); _lastTick = 0; }
        CompositionTarget.Rendering += OnFrame;
        _everyFrame = true;
    }

    private void Sleep()
    {
        if (!_everyFrame) return;
        CompositionTarget.Rendering -= OnFrame;
        _everyFrame = false;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        Tick();
        if (!Moving) Sleep();
    }

    /// <summary>Whether anything is under way: a step still due, a tween, the fade.</summary>
    private bool Moving => _pending.Count > 0 || _tweens.Count > 0 || FadeAlpha() < (_values?.RestingAlpha ?? 1f);

    // ── What is drawn ───────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The map, or null before the first build.</summary>
    private WorldMapData? _data;
    private WorldMapMaterial.Values? _values;
    private string? _built;

    private sealed class Painted
    {
        public string Name = "";
        public WorldMapMaterial Material = null!;
        public WriteableBitmap Bitmap = null!;
        public int Step = int.MinValue;
        public float Blend = float.NaN, Alpha = float.NaN;
        public GameColourTable? Colour;
        /// <summary>A part's: the game's part it draws, its picture on the screen, and the pack's picture drawn in its
        /// place (the file and when it was written; null = the game's art).</summary>
        public WorldMapData.Part? Part;
        public Image? Image;
        public string? Source;
    }

    private readonly List<Painted> _parts = new();
    private Painted? _ownPicture;
    private string? _ownPicturePath;

    /// <summary>A ring of buttons: its layer, and its buttons in their order round it.</summary>
    private sealed class Ring
    {
        public string Name = "";
        public Canvas Layer = null!;
        public RotateTransform Turn = null!;
        public Point Centre;
        public bool Shown;
        public double Alpha, Angle;
        public readonly List<RingButton> Buttons = new();
    }

    private sealed class RingButton
    {
        public string Name = "";
        public MapButtonViewModel? Pack;
        /// <summary>One of the game's: what a change names it by, and the pack's change to it.</summary>
        public string? Source;
        public GameMapButtonDef? Change;
        public string? Level;
        public FrameworkElement Hit = null!;
        public Image Image = null!;
        public ImageSource Rest = null!, Hover = null!;
        public Ellipse? Mark;
    }

    private sealed class District
    {
        public string Name = "";
        public string? Ring;
        public FrameworkElement Visual = null!, Hit = null!;
        public ScaleTransform Scale = null!;
        public Ellipse Mark = null!;
        public double Size = 1;
    }

    private readonly Dictionary<string, Ring> _ringsByName = new(StringComparer.Ordinal);
    private readonly Dictionary<string, District> _districtsByName = new(StringComparer.Ordinal);

    private void Rebuild()
    {
        _data ??= WorldMapData.Game;
        if (_data == null)
        {
            _missing.Text = Loc.T("mapPreview.noData");
            _missing.Visibility = Visibility.Visible;
            return;
        }
        _missing.Visibility = Visibility.Collapsed;
        _stale = false;
        _colour = ColourNow();
        _values ??= new WorldMapMaterial.Values(_data.Look);
        if (_parts.Count == 0) BuildParts();
        BuildOwnPicture();
        BuildPartPictures();
        BuildButtons();
        Frame();
        _built = "built";
        Builds++;
        if (TestMode.Active) PaintNow(); else Paint();
        Place();
    }

    /// <summary>The game's colour (its post-processing and the room's grading) once the game's settings are loaded -
    /// at once under the tests - or none, when the preview quality draws none of the game's look.</summary>
    private GameColourTable? _colour;

    private static GameColourTable? ColourNow()
    {
        if (!PreviewQualityManager.Current.Colour) return null;
        var scene = TestMode.Active ? PreviewBackdropManager.All.First(d => !d.IsNone).SceneWaited() : PreviewBackdropManager.GameLook;
        return scene == null ? null : GameColourTable.Of(scene);
    }

    /// <summary>Where the districts' buttons are at rest, together.</summary>
    private Rect _districtsBox = Rect.Empty;

    /// <summary>The space the map takes at rest - its parts (or the pack's picture over them) and the districts'
    /// buttons - is what is shown: the screen's corners round it are nothing, and the game's screen cut the map's top
    /// and bottom off.</summary>
    private void Frame()
    {
        var box = PartsBounds();
        if (!_districtsBox.IsEmpty) box.Union(_districtsBox);
        if (box.IsEmpty) box = new Rect(0, 0, ScreenW, ScreenH);
        box.Inflate(8, 8);
        _view.Width = box.Width;
        _view.Height = box.Height;
        Canvas.SetLeft(_screen, -box.X);
        Canvas.SetTop(_screen, -box.Y);
    }

    private void BuildParts()
    {
        foreach (var part in _data!.Parts)
        {
            if (!File.Exists(part.Path)) continue;
            var on = _data.OnScreen(part);
            var image = new Image { Width = on.Width, Height = on.Height, Stretch = Stretch.Fill, Tag = part.Name };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
            Canvas.SetLeft(image, on.X);
            Canvas.SetTop(image, on.Y);
            _picture.Children.Add(image);
            _parts.Add(PaintedPart(part, image, null, null));
        }
    }

    /// <summary>A part painted anew: the game's art, or the pack's picture at <paramref name="path"/> stretched over
    /// the part's space, tinted and shaded as the part is (the plugin's <c>MapLookRuntime.ReplaceParts</c>). A new
    /// one rather than the old one changed, so a paint still running on the old one finishes into nothing shown.</summary>
    private Painted PaintedPart(WorldMapData.Part part, Image image, string? path, string? stamp)
    {
        var on = _data!.OnScreen(part);
        var material = path != null ? WorldMapMaterial.ForPicture(_values!, path, (int)Math.Max(1, on.Width * on.Height * 4), part.Color) : null;
        if (material == null) stamp = null;
        material ??= WorldMapMaterial.ForPart(_values!, part);
        var painted = new Painted
        {
            Name = part.Name, Material = material, Part = part, Image = image, Source = stamp,
            Bitmap = new WriteableBitmap(material.Width, material.Height, 96, 96, PixelFormats.Pbgra32, null),
        };
        image.Source = painted.Bitmap;
        return painted;
    }

    /// <summary>Each part in the pack's picture for it, or the game's again (Arco's visual round 2, MA3); over the
    /// pack's whole picture when there is one, as the plugin draws them, the game's own parts hidden under it.</summary>
    private void BuildPartPictures()
    {
        string? root = _vm?.PackRoot;
        for (int i = 0; i < _parts.Count; i++)
        {
            var p = _parts[i];
            string? path = null, stamp = null;
            if (_look != null && _look.Model.PartPictures.TryGetValue(p.Name, out var rel)
                && !string.IsNullOrWhiteSpace(rel) && !string.IsNullOrWhiteSpace(root))
            {
                path = System.IO.Path.Combine(root!, rel.Replace('/', System.IO.Path.DirectorySeparatorChar));
                stamp = File.Exists(path) ? path + "|" + File.GetLastWriteTimeUtc(path).Ticks : null;
            }
            if (stamp != p.Source) _parts[i] = p = PaintedPart(p.Part!, p.Image!, stamp != null ? path : null, stamp);
            p.Image!.Visibility = _ownPicture == null || p.Source != null ? Visibility.Visible : Visibility.Collapsed;
            Panel.SetZIndex(p.Image, p.Source != null ? 1 : 0);
        }
    }

    /// <summary>The space the game's parts cover together, on the screen at rest: where a pack's picture goes (the
    /// plugin's <c>MapLookRuntime.ReplacePicture</c>).</summary>
    private Rect PartsBounds()
    {
        Rect? all = null;
        foreach (var part in _data!.Parts)
        {
            var r = _data.OnScreen(part);
            all = all is { } a ? Rect.Union(a, r) : r;
        }
        return all ?? Rect.Empty;
    }

    private void BuildOwnPicture()
    {
        string rel = _look?.Picture ?? "";
        string? root = _vm?.PackRoot;
        string? path = string.IsNullOrWhiteSpace(rel) || string.IsNullOrWhiteSpace(root)
            ? null : System.IO.Path.Combine(root!, rel.Replace('/', System.IO.Path.DirectorySeparatorChar));
        string? stamp = path != null && File.Exists(path) ? path + "|" + File.GetLastWriteTimeUtc(path).Ticks : null;
        if (stamp == _ownPicturePath) return;
        _ownPicturePath = stamp;

        foreach (var image in _picture.Children.OfType<Image>().Where(i => i.Tag as string == OwnPictureTag).ToList())
            _picture.Children.Remove(image);
        _ownPicture = null;
        if (stamp != null)
        {
            var bounds = PartsBounds();
            // No more texels than the space has pixels at twice the map's size (a district's zoom).
            int most = (int)Math.Max(1, bounds.Width * bounds.Height * 4);
            var material = WorldMapMaterial.ForPicture(_values!, path!, most);
            if (material != null)
            {
                _ownPicture = new Painted
                {
                    Name = OwnPictureTag, Material = material,
                    Bitmap = new WriteableBitmap(material.Width, material.Height, 96, 96, PixelFormats.Pbgra32, null),
                };
                var image = new Image { Source = _ownPicture.Bitmap, Width = bounds.Width, Height = bounds.Height, Stretch = Stretch.Fill, Tag = OwnPictureTag };
                RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
                Canvas.SetLeft(image, bounds.X);
                Canvas.SetTop(image, bounds.Y);
                _picture.Children.Add(image);
            }
        }
        // The game's parts are hidden under a pack's picture, as the plugin hides them: BuildPartPictures, after.
    }

    private const string OwnPictureTag = "\u0001own";

    // ── Buttons, from the screen's tree ─────────────────────────────────────────────────────────────────────────

    /// <summary>Where Core rests (its anchored position): the Return instructions move it back there.</summary>
    private const double RestX = WorldMapData.RestX, RestY = WorldMapData.RestY;

    /// <summary>The screen's tree as the pack has it - the UI tab's, with any restyle - as a copy of its own, with
    /// what the game says of its objects on it; the game's when the pack does not change the screen.</summary>
    private UiNodeDef? CoreTree(out UiNodeDef? game)
    {
        game = null;
        var entry = VanillaUiCatalog.Find(MainViewModel.MapButtonsScreen);
        var vanilla = VanillaUiLibrary.Node(entry);
        if (vanilla == null) return null;
        game = VanillaUiSeed.FromBase(vanilla, VanillaUiLibrary.Assets.NameForKey);
        var ui = _vm?.Uis.FirstOrDefault(u => string.Equals(u.Source, MainViewModel.MapButtonsScreen, StringComparison.OrdinalIgnoreCase));
        if (ui == null || ui.Model.Nodes.Count == 0) return VanillaUiSeed.FromBase(vanilla, VanillaUiLibrary.Assets.NameForKey);
        // Only the game's objects (those bound to one), as the preview draws only them (TheGamesObjects): copying what
        // a pack put on the screen of its own took most of a build's time (a pack's 400 icons over the districts).
        var copy = ui.Model.Nodes.Select(BoundCopy).OfType<UiNodeDef>().ToList();
        if (ui.Model.Working && copy.Count == 1)
        {
            VanillaUiSeed.GameLookOnto(copy[0], game);
            return copy[0];
        }
        return VanillaUiSeed.Merge(vanilla, copy, out _, VanillaUiLibrary.Assets.NameForKey);
    }

    /// <summary>A copy of a game's object and of the game's objects under it, nothing the pack added.</summary>
    private static UiNodeDef? BoundCopy(UiNodeDef node)
    {
        if (!node.IsBound) return null;
        var children = node.Children;
        UiNodeDef copy;
        node.Children = new List<UiNodeDef>();
        try { copy = JsonConvert.DeserializeObject<UiNodeDef>(JsonConvert.SerializeObject(node))!; }
        finally { node.Children = children; }
        foreach (var child in children)
            if (BoundCopy(child) is { } kept) copy.Children.Add(kept);
        return copy;
    }

    private void BuildButtons()
    {
        _districts.Children.Clear();
        _rings.Children.Clear();
        _districtsByName.Clear();
        var wasShown = _ringsByName.Values.Where(r => r.Shown).ToDictionary(r => r.Name, r => (r.Alpha, r.Angle));
        _ringsByName.Clear();
        _card.Visibility = Visibility.Collapsed;
        _cardFor = null;

        var tree = CoreTree(out var game);
        _districtsBox = Rect.Empty;
        if (tree == null || game == null || !VanillaUiLibrary.Assets.IsAvailable) return;
        var core = TheGamesObjects(tree, game);
        _changes = ChangesNow();
        foreach (var node in core.Children.FirstOrDefault(c => c.Name == "District_Buttons")?.Children ?? new List<UiNodeDef>())
            if (_changes.TryGetValue(GameMapButtonDef.Districts + node.Name, out var moved))
            {
                Dress(node, moved.Label, moved.Picture);
                float x = node.Rect.Position.Length > 0 ? node.Rect.Position[0] : 0, y = node.Rect.Position.Length > 1 ? node.Rect.Position[1] : 0;
                node.Rect.Position = new[] { moved.X ?? x, moved.Y ?? y };
            }
        var rects = UiGeometry.ScreenRects(core, ScreenW, ScreenH);

        var districts = core.Children.FirstOrDefault(c => c.Name == "District_Buttons");
        if (districts != null)
            foreach (var node in districts.Children)
            {
                if (!rects.TryGetValue(node, out var rect)) continue;
                _changes.TryGetValue(GameMapButtonDef.Districts + node.Name, out var change);
                // One the game has switched off is there only when the pack brings it out; one the pack hides is not.
                if (change is { Hidden: true } || !node.StartActive && change is not { IgnoreLock: true }) continue;
                var piece = Piece(node, rect, _colour);
                if (piece == null) continue;
                _districtsBox.Union(new Rect(piece.Value.Left, piece.Value.Top, piece.Value.Bitmap.PixelWidth, piece.Value.Bitmap.PixelHeight));
                var scale = new ScaleTransform(1, 1, piece.Value.PivotX, piece.Value.PivotY);
                var image = new Image { Source = piece.Value.Bitmap, Width = piece.Value.Bitmap.PixelWidth, Height = piece.Value.Bitmap.PixelHeight, IsHitTestVisible = false };
                var hit = new Ellipse { Width = rect.Width, Height = rect.Height, Fill = Brushes.Transparent, Cursor = Cursors.Hand };
                var visual = new Canvas { Width = image.Width, Height = image.Height, RenderTransform = scale };
                visual.Children.Add(image);
                Canvas.SetLeft(hit, piece.Value.PivotX - rect.Width / 2);
                Canvas.SetTop(hit, piece.Value.PivotY - rect.Height / 2);
                var mark = Mark(Math.Max(rect.Width, rect.Height) + 10, piece.Value.PivotX, piece.Value.PivotY);
                visual.Children.Add(mark);
                visual.Children.Add(hit);
                Canvas.SetLeft(visual, piece.Value.Left);
                Canvas.SetTop(visual, piece.Value.Top);
                _districts.Children.Add(visual);
                var district = new District { Name = node.Name, Ring = _data!.RingOpenedBy(node.Name), Visual = visual, Hit = hit, Scale = scale, Mark = mark };
                _districtsByName[node.Name] = district;
                hit.MouseEnter += (_, _) => { if (DistrictsLive) Run(Script("District_Buttons/" + district.Name, "hoverEnter"), district.Name, "District_Buttons"); };
                hit.MouseLeave += (_, _) => Run(Script("District_Buttons/" + district.Name, "hoverExit"), district.Name, "District_Buttons");
                hit.MouseLeftButtonDown += (_, e) => { e.Handled = true; PressDistrict(district, e.GetPosition(_core)); };
                hit.MouseMove += (_, e) => { if (_dragged != null) HoldDistrict(e.GetPosition(_core)); };
                hit.MouseLeftButtonUp += (_, e) => { if (_dragged != null) { e.Handled = true; DropDistrict(pressed: true); } };
                hit.LostMouseCapture += (_, _) => DropDistrict(pressed: false);
            }

        var rings = core.Children.FirstOrDefault(c => c.Name == "Radial_Buttons");
        var gameRings = game.Children.FirstOrDefault(c => c.Name == "Radial_Buttons");
        if (rings != null)
            foreach (var node in rings.Children)
            {
                if (!rects.TryGetValue(node, out var rect)) continue;
                var ring = BuildRing(node, rect, gameRings?.Children.FirstOrDefault(c => c.Name == node.Name));
                if (ring == null) continue;
                if (wasShown.TryGetValue(ring.Name, out var was)) { ring.Shown = true; ring.Alpha = was.Alpha; ring.Angle = was.Angle; }
                _ringsByName[ring.Name] = ring;
                _rings.Children.Add(ring.Layer);
            }
        MarkSelected();
    }

    private Ring? BuildRing(UiNodeDef node, UiRect rect, UiNodeDef? gameNode)
    {
        var centre = new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
        var turn = new RotateTransform(0, 0, 0);
        var layer = new Canvas { Width = 0, Height = 0, RenderTransform = turn, Visibility = Visibility.Collapsed };
        Canvas.SetLeft(layer, centre.X);
        Canvas.SetTop(layer, centre.Y);
        var ring = new Ring { Name = node.Name, Layer = layer, Turn = turn, Centre = centre };

        // The ring's own picture, without its buttons.
        var kids = node.Children;
        node.Children = new List<UiNodeDef>();
        var circle = Piece(node, rect, _colour);
        node.Children = kids;
        if (circle != null)
        {
            var image = new Image { Source = circle.Value.Bitmap, Width = circle.Value.Bitmap.PixelWidth, Height = circle.Value.Bitmap.PixelHeight, IsHitTestVisible = false };
            Canvas.SetLeft(image, -circle.Value.PivotX);
            Canvas.SetTop(image, -circle.Value.PivotY);
            layer.Children.Add(image);
        }

        // The game's buttons, in their order: only those the game has (a restyle may hold one of the pack's buttons
        // by its name, which is added below with the rest of the pack's).
        var games = new HashSet<string>(gameNode?.Children.Select(c => c.Name) ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
        var children = new List<(UiNodeDef Node, MapButtonViewModel? Pack, GameMapButtonDef? Change)>();
        foreach (var child in kids)
        {
            if (!games.Contains(child.Name)) continue;
            if (!_changes.TryGetValue(GameMapButtonDef.Rings + node.Name + "/" + child.Name, out var change)) { children.Add((child, null, null)); continue; }
            if (change.Hidden) continue;   // out of the ring, which closes up (the plugin's GameMapRuntime.Hide)
            // A copy: the ring's first button is also the model of the pack's, as the game has it.
            var dressed = Copy(child);
            Dress(dressed, change.Label, change.Picture);
            children.Add((dressed, null, change));
        }
        // The model for the pack's buttons: a button of the ring that is not its Return (RadialButtonRuntime.FollowRingLook).
        var model = kids.FirstOrDefault(c => games.Contains(c.Name) && c.Name != "Return" && c.Image != null)
                    ?? kids.FirstOrDefault(c => games.Contains(c.Name) && c.Image != null);
        if (model != null && _vm != null)
            foreach (var pack in _vm.MapButtons.Where(b => string.Equals(b.District, node.Name, StringComparison.Ordinal)))
            {
                var own = model;
                if (pack.Picture.Length > 0) Dress(own = Copy(model), "", pack.Picture);
                children.Add((own, pack, null));
            }
        children = Shared.RingOrder.Of(children, c => c.Pack != null ? c.Pack.Model.Place : c.Change?.Place);

        double scale = node.Rect.Size.Length > 0 && node.Rect.Size[0] > 0 ? rect.Width / node.Rect.Size[0] : 1;
        RingRadiusDrawn = _look?.RingRadius ?? MapLookDef.GameRingRadius;
        double radius = RingRadiusDrawn * scale;
        double flat = _look?.RingFlat == true ? 0.5 : 1;
        int n = children.Count;
        for (int i = 0; i < n; i++)
        {
            var (child, pack, change) = children[i];
            // The words are the button's label's, a child of it ("Text (TMP)"): the pack's button shows its own,
            // as the plugin writes them into its copy of the model.
            var words = WordsOf(child);
            string? saved = words?.Value;
            string? savedColour = words?.Color;
            if (pack != null && words != null)
                words.Value = string.IsNullOrEmpty(pack.Label) ? pack.Target : pack.Label;
            var rest = Piece(child, null, _colour);
            if (words != null) words.Color = Hovered(savedColour);
            var hover = words != null ? Piece(child, null, _colour) : rest;
            if (words != null) { words.Value = saved ?? ""; words.Color = savedColour ?? "#FFFFFFFF"; }
            if (rest == null) continue;

            double angle = i * (360.0 / n) * Math.PI / 180;
            var at = new Point(Math.Cos(angle) * radius, -Math.Sin(angle) * radius * flat);
            var image = new Image { Source = rest.Value.Bitmap, Width = rest.Value.Bitmap.PixelWidth, Height = rest.Value.Bitmap.PixelHeight, IsHitTestVisible = false };
            Canvas.SetLeft(image, at.X - rest.Value.PivotX);
            Canvas.SetTop(image, at.Y - rest.Value.PivotY);
            layer.Children.Add(image);
            double size = child.Rect.Size.Length > 1 ? Math.Max(child.Rect.Size[0], child.Rect.Size[1]) * (child.Rect.Scale.Length > 0 ? child.Rect.Scale[0] : 1) : 64;
            var hit = new Ellipse { Width = size, Height = size, Fill = Brushes.Transparent, Cursor = Cursors.Hand };
            Canvas.SetLeft(hit, at.X - size / 2);
            Canvas.SetTop(hit, at.Y - size / 2);
            layer.Children.Add(hit);
            var button = new RingButton
            {
                Name = pack != null ? BareKey(pack.Target) : child.Name, Pack = pack, Change = change,
                Source = pack == null && child.Name != "Return" ? GameMapButtonDef.Rings + node.Name + "/" + child.Name : null,
                Level = pack == null ? _data!.LevelOf(node.Name, child.Name) : null,
                Hit = hit, Image = image, Rest = rest.Value.Bitmap, Hover = (hover ?? rest).Value.Bitmap,
            };
            if (pack != null || button.Source != null)
                layer.Children.Add(button.Mark = Mark(size + 14, at.X, at.Y));
            ring.Buttons.Add(button);
            string ringName = node.Name;
            hit.MouseEnter += (_, _) => { button.Image.Source = button.Hover; ShowCard(button); };
            hit.MouseLeave += (_, _) => { button.Image.Source = button.Rest; _card.Visibility = Visibility.Collapsed; _cardFor = null; };
            hit.MouseLeftButtonDown += (_, e) => { e.Handled = true; ClickRingButton(ringName, button); };
        }
        return ring;
    }

    /// <summary>
    /// The screen's tree (a copy of its own, <see cref="CoreTree"/>) with only the game's objects in it: what the pack
    /// changed on them (a restyle in the UI tab) stays, an object the pack put on the screen itself - a UI of its own
    /// over the districts, as a pack that shows where its characters are does - is left out (Arco's visual round 2: "no
    /// unnecessary renders other than just the vanilla map system plus what we add to it"). The Map tab's own buttons
    /// are added to their rings after.
    /// </summary>
    private static UiNodeDef TheGamesObjects(UiNodeDef tree, UiNodeDef game)
    {
        Keep(tree, game);
        return tree;

        static void Keep(UiNodeDef node, UiNodeDef game)
        {
            node.Children.RemoveAll(c => !game.Children.Any(g => g.Name == c.Name));
            foreach (var child in node.Children) Keep(child, game.Children.First(g => g.Name == child.Name));
        }
    }

    /// <summary>The ring drawn round the button picked, hidden until it is.</summary>
    private static Ellipse Mark(double size, double x, double y)
    {
        var mark = new Ellipse { Width = size, Height = size, StrokeThickness = 4, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        mark.SetResourceReference(Shape.StrokeProperty, "Theme.Accent");
        Canvas.SetLeft(mark, x - size / 2);
        Canvas.SetTop(mark, y - size / 2);
        return mark;
    }

    /// <summary>The pack's changes to the game's buttons, by the button; the last where there are two, as in the game.</summary>
    private Dictionary<string, GameMapButtonDef> _changes = new(StringComparer.Ordinal);

    private Dictionary<string, GameMapButtonDef> ChangesNow()
    {
        var changes = new Dictionary<string, GameMapButtonDef>(StringComparer.Ordinal);
        foreach (var c in _vm?.GameMapChanges ?? Enumerable.Empty<GameMapButtonViewModel>()) changes[c.Model.Source] = c.Model;
        return changes;
    }

    private static UiNodeDef Copy(UiNodeDef node) => JsonConvert.DeserializeObject<UiNodeDef>(JsonConvert.SerializeObject(node))!;

    /// <summary>A button in the pack's words and picture, as the plugin puts them on it: the picture untinted, over the
    /// space the button's own takes. A picture that cannot be read leaves the game's.</summary>
    private void Dress(UiNodeDef node, string label, string picture)
    {
        if (label.Length > 0 && WordsOf(node) is { } words) words.Value = label;
        if (picture.Length == 0 || string.IsNullOrWhiteSpace(_vm?.PackRoot)) return;
        string path = System.IO.Path.Combine(_vm!.PackRoot!, picture.Replace('/', System.IO.Path.DirectorySeparatorChar));
        if (PackPictures.NameOf(path) is not { } name) return;
        byte alpha = node.Image != null ? UiColor.Parse(node.Image.Tint).A : (byte)255;
        node.Image = new UiImageDef { Sprite = name, Tint = $"#FFFFFF{alpha:X2}" };
    }

    /// <summary>A button's words: its own, or its first child's that has some.</summary>
    private static UiTextDef? WordsOf(UiNodeDef node)
        => node.Text ?? node.Children.Select(WordsOf).FirstOrDefault(t => t != null);

    /// <summary>The words' colour while the pointer is on a ring's button: the game's buttons tint their LABEL by
    /// the button's highlighted colour (RadialButtonRuntime, measured from Seaside/Beach).</summary>
    private static string Hovered(string? colour)
    {
        var c = UiColor.Parse(colour);
        static byte M(byte v, double by) => (byte)Math.Round(v * by);
        return $"#{M(c.R, 1):X2}{M(c.G, 0.278):X2}{M(c.B, 0.501):X2}{c.A:X2}";
    }

    private static string BareKey(string token)
    {
        if (string.IsNullOrEmpty(token)) return token;
        if (token.StartsWith("self:", StringComparison.Ordinal)) return token["self:".Length..];
        if (token.StartsWith("vanilla:", StringComparison.Ordinal)) return token["vanilla:".Length..];
        if (token.StartsWith("pack:", StringComparison.Ordinal))
        {
            int dot = token.IndexOf('.');
            if (dot >= 0 && dot < token.Length - 1) return token[(dot + 1)..];
        }
        return token;
    }

    /// <summary>One object of the screen drawn on its own, cut to what it draws: its picture and where its pivot is
    /// in it. Drawn where it is centred on a canvas of its own, at the size the screen draws it, in the game's colour
    /// when <paramref name="colour"/> is given.</summary>
    private static (BitmapSource Bitmap, double PivotX, double PivotY, double Left, double Top)? Piece(UiNodeDef node, UiRect? onScreen, GameColourTable? colour)
    {
        // Kept by what the object is: a change to the pack draws again only what it changed (a whole build drew some
        // eighty pieces again, a third of a second, after every change made on the tab).
        string key = (colour?.Id ?? 0) + "|" + JsonConvert.SerializeObject(node);
        if (!Pieces.TryGetValue(key, out var kept))
        {
            if (Pieces.Count > 600) Pieces.Clear();
            Pieces[key] = kept = Draw(node, colour);
        }
        if (kept is not { } drawn) return null;
        double left = 0, top = 0;
        if (onScreen is { } s)
        {
            left = s.X + s.Width / 2 - drawn.PivotX;
            top = s.Y + s.Height / 2 - drawn.PivotY;
        }
        return (drawn.Bitmap, drawn.PivotX, drawn.PivotY, left, top);
    }

    private static readonly Dictionary<string, (BitmapSource Bitmap, double PivotX, double PivotY)?> Pieces = new(StringComparer.Ordinal);

    private static (BitmapSource Bitmap, double PivotX, double PivotY)? Draw(UiNodeDef node, GameColourTable? colour)
    {
        var r = node.Rect;
        var saved = (r.AnchorMin, r.AnchorMax, r.Position);
        double w = r.Size.Length > 1 ? r.Size[0] : 100, h = r.Size.Length > 1 ? r.Size[1] : 100;
        double sx = r.Scale.Length > 0 ? r.Scale[0] : 1, sy = r.Scale.Length > 1 ? r.Scale[1] : sx;
        // Room for its words, which may run past it (a label is a box of no size, its words centred on it).
        int cw = (int)Math.Ceiling(Math.Max(w * Math.Abs(sx), 1) + 480), ch = (int)Math.Ceiling(Math.Max(h * Math.Abs(sy), 1) + 240);
        byte[] px;
        try
        {
            r.AnchorMin = new[] { 0.5f, 0.5f };
            r.AnchorMax = new[] { 0.5f, 0.5f };
            float pvx = r.Pivot.Length > 0 ? r.Pivot[0] : 0.5f, pvy = r.Pivot.Length > 1 ? r.Pivot[1] : 0.5f;
            r.Position = new[] { (float)((pvx - 0.5) * w * sx), (float)((pvy - 0.5) * h * sy) };
            px = UiAuthoredRenderer.Render(node, cw, ch, PackPictures.Instance);
        }
        finally
        {
            (r.AnchorMin, r.AnchorMax, r.Position) = saved;
        }
        if (px.Length != cw * ch * 4) return null;

        // Cut to what is drawn.
        int x0 = cw, y0 = ch, x1 = -1, y1 = -1;
        for (int y = 0; y < ch; y++)
            for (int x = 0; x < cw; x++)
                if (px[(y * cw + x) * 4 + 3] != 0)
                {
                    if (x < x0) x0 = x;
                    if (x > x1) x1 = x;
                    if (y < y0) y0 = y;
                    if (y > y1) y1 = y;
                }
        if (x1 < 0) return null;
        int cutW = x1 - x0 + 1, cutH = y1 - y0 + 1;
        var cut = new byte[cutW * cutH * 4];
        for (int y = 0; y < cutH; y++)
            Buffer.BlockCopy(px, ((y + y0) * cw + x0) * 4, cut, y * cutW * 4, cutW * 4);
        colour?.GradePremultiplied(cut, cutW, cutH);
        var bitmap = BitmapSource.Create(cutW, cutH, 96, 96, PixelFormats.Pbgra32, null, cut, cutW * 4);
        bitmap.Freeze();
        // The node's centre is the canvas's centre.
        return (bitmap, cw / 2.0 - x0, ch / 2.0 - y0);
    }

    // ── The card: where a ring's button goes ────────────────────────────────────────────────────────────────────

    private readonly Dictionary<string, (string What, ImageSource? Picture)> _pictures = new(StringComparer.Ordinal);

    private void ShowCard(RingButton button)
    {
        if (_vm == null) return;
        string name, note;
        object? record = null;
        string? level = null;
        if (button.Pack is { } pack)
        {
            name = pack.TargetDisplay;
            note = Loc.T("mapPreview.packButton");
            Lead(pack.Target);
        }
        else if (button.Change is { Target.Length: > 0 } changed)
        {
            // One of the game's that the pack leads elsewhere.
            Lead(changed.Target);
            name = record is PlaceViewModel place ? place.Display : level != null ? VanillaPlaces.FindByGoName(level)?.DisplayName ?? level : changed.Target;
            note = Loc.T("mapPreview.changedButton");
        }
        else
        {
            level = button.Level;
            name = button.Name == "Return" ? Loc.T("mapPreview.return")
                 : level != null ? VanillaPlaces.FindByGoName(level)?.DisplayName ?? level : button.Name;
            note = Loc.T(button.Change != null ? "mapPreview.changedButton" : "mapPreview.gameButton");
        }

        void Lead(string target)
        {
            if (!PlaceTargetRef.TryParse(target, out var r)) return;
            if (r.Kind == PlaceTargetKind.Self) record = _vm!.Places.FirstOrDefault(p => p.Key == r.Key);
            else if (r.Kind == PlaceTargetKind.Vanilla) level = r.Key;
        }
        if (level != null)
            record = _vm.VanillaExtensions.FirstOrDefault(x => string.Equals(x.Source, "vanilla:" + level, StringComparison.Ordinal));
        _cardName.Text = name;
        _cardNote.Text = note;
        _cardPicture.Source = PictureOf(record, level);
        _cardPicture.Visibility = _cardPicture.Source != null ? Visibility.Visible : Visibility.Collapsed;
        _card.Visibility = Visibility.Visible;

        _cardFor = button;
        _cardSize = CardSize();
        PlaceCard();
    }

    /// <summary>The ring's button the card is for, while it shows.</summary>
    private RingButton? _cardFor;
    /// <summary>Its size, measured as it was shown: placing it again each frame does not measure it again.</summary>
    private (double W, double H) _cardSize;

    /// <summary>
    /// The card straight above its button, its middle over the button's, the same gap for every button; below it only
    /// where there is no room above. Placed again with each frame, so it stays with its button while the ring turns.
    /// It went beside the button on the side away from the ring's middle until 2.0.0, which put it above one button,
    /// beside the next and wherever the ring's turn had the button when the pointer came (Arco: "the place previews for
    /// it can appear in random places").
    /// </summary>
    private void PlaceCard()
    {
        if (_cardFor is not { } button || _card.Visibility != Visibility.Visible) return;
        var hit = button.Hit;
        if (PresentationSource.FromVisual(hit) == null) return;
        (double w, double h) = _cardSize;
        const double Gap = 8;
        var centre = hit.TranslatePoint(new Point(hit.Width / 2, hit.Height / 2), this);
        double radius = (hit.TranslatePoint(new Point(hit.Width, hit.Height / 2), this) - centre).Length;   // turned or not
        double x = centre.X - w / 2, y = centre.Y - radius - Gap - h;
        if (y < 4) y = centre.Y + radius + Gap;
        x = Math.Clamp(x, 4, Math.Max(4, ActualWidth - w - 4));
        y = Math.Clamp(y, 4, Math.Max(4, ActualHeight - h - 4));
        var margin = new Thickness(Math.Round(x), Math.Round(y), 0, 0);
        if (_card.Margin != margin) _card.Margin = margin;
    }

    /// <summary>Where the card is drawn, in this control.</summary>
    internal Rect CardBounds { get { var (w, h) = CardSize(); return new(_card.Margin.Left, _card.Margin.Top, w, h); } }

    /// <summary>
    /// The card's own size, as it is now. Its desired size holds its margin too (where it was put last), and stays what
    /// the last layout left until the card is measured again from the inside: a picture taken away or new words tell
    /// only their own parent. Until 2.0.0 each card was placed by the size of the one before it plus where that one had
    /// been - wherever the last button was.
    /// </summary>
    private (double W, double H) CardSize()
    {
        foreach (var inside in new UIElement[] { _cardPicture, _cardName, _cardNote })
            for (DependencyObject? e = inside; e != null && e != this; e = VisualTreeHelper.GetParent(e) ?? LogicalTreeHelper.GetParent(e))
                (e as UIElement)?.InvalidateMeasure();
        _card.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var m = _card.Margin;
        return (_card.DesiredSize.Width - m.Left - m.Right, _card.DesiredSize.Height - m.Top - m.Bottom);
    }

    /// <summary>A place's still, as the Places lists draw it, kept while it shows the same; the level's own when the
    /// pack does not extend it.</summary>
    private ImageSource? PictureOf(object? record, string? level)
    {
        if (_vm == null || (record == null && level == null)) return null;
        var npcs = _vm.Npcs.Select(n => n.Model).ToList();
        string key = record != null ? record.GetHashCode() + "|" + (record as PlaceViewModel)?.Key : "level|" + level;
        string what = record != null ? PlaceArt.WhatIsDrawn(record, _vm.PackRoot, npcs) : "level " + level;
        if (_pictures.TryGetValue(key, out var kept) && kept.What == what) return kept.Picture;
        var brush = record != null ? PlaceArt.CardPicture(record, _vm.PackRoot, npcs) : PlaceArt.CardPictureOfLevel(level!, _vm.PackRoot, npcs);
        var picture = (brush as ImageBrush)?.ImageSource;
        _pictures[key] = (what, picture);
        return picture;
    }

    // ── Clicks ──────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The ring open, or null at the map's rest.</summary>
    private string? OpenRing => _ringsByName.Values.FirstOrDefault(r => r.Shown)?.Name;

    /// <summary>The districts take the pointer only while nothing is playing and no ring is open, as the game's
    /// instructions switch their group off for the zoom and back on after a Return.</summary>
    private bool DistrictsLive => OpenRing == null && _pending.Count == 0 && _tweens.Count(t => !t.Key.StartsWith("hover.", StringComparison.Ordinal)) == 0;

    // The district picked is moved by dragging it (2.0.0, R4: "where it sits"); a press let go where it was opens it.
    private District? _dragged;
    private Point _dragFrom;
    private double _dragX, _dragY, _dragLeft, _dragTop;
    private bool _moved;

    private void PressDistrict(District district, Point at)
    {
        if (!DistrictsLive) return;
        string source = GameMapButtonDef.Districts + district.Name;
        if (_vm?.SelectedGameMapButton is not { } picked || picked.Model.Source != source) { ClickDistrict(district.Name); return; }
        _dragged = district;
        _moved = false;
        _dragFrom = at;
        (_dragX, _dragY) = (picked.X, picked.Y);
        (_dragLeft, _dragTop) = (Canvas.GetLeft(district.Visual), Canvas.GetTop(district.Visual));
        district.Hit.CaptureMouse();
    }

    /// <summary>The district held taken along with the pointer, on the map's own screen. Only it moves: the map drawn
    /// again would be another button under the pointer, and the one held would be let go.</summary>
    private void HoldDistrict(Point at)
    {
        if (_dragged == null || _vm?.SelectedGameMapButton is not { } picked) return;
        var by = at - _dragFrom;
        if (!_moved && by.Length < 4) return;
        _moved = true;
        picked.X = _dragX + by.X;
        picked.Y = _dragY - by.Y;   // up is up in the game
        Canvas.SetLeft(_dragged.Visual, _dragLeft + (picked.X - _dragX));
        Canvas.SetTop(_dragged.Visual, _dragTop - (picked.Y - _dragY));
    }

    /// <summary>The district let go: one step to undo, however far it went. Let go where it was, it was pressed.</summary>
    private void DropDistrict(bool pressed)
    {
        if (_dragged is not { } district) return;
        _dragged = null;
        district.Hit.ReleaseMouseCapture();
        if (!_moved)
        {
            if (pressed) ClickDistrict(district.Name);
            return;
        }
        _vm?.Undo.Checkpoint();
        Soon();
    }

    private void ClickDistrict(string name)
    {
        if (!DistrictsLive) return;
        if (_vm?.GameMap.RowOf(GameMapButtonDef.Districts + name) is { } row) _vm.GameMap.Selected = row;
        Run(Script("District_Buttons/" + name, "click"), name, "District_Buttons");
    }

    private void ClickRingButton(string ring, RingButton button)
    {
        if (_pending.Count > 0) return;
        if (button.Name == "Return" && button.Pack == null)
        {
            Run(Script("Radial_Buttons/" + ring + "/Return", "click"), "Return", ring);
            return;
        }
        if (button.Pack != null && _vm != null) _vm.SelectedMapButton = button.Pack;
        else if (button.Source != null && _vm?.GameMap.RowOf(button.Source) is { } row) _vm.GameMap.Selected = row;
    }

    /// <summary>The picked card's ring open, the map moved to it as the game's instructions move it - played to
    /// their end at once: a pick is a way to the button, not a show.</summary>
    private void GoToSelected()
    {
        MarkSelected();
        var games = _vm?.GameMap.Selected?.Game;
        string? ring = _vm?.SelectedMapButton?.District ?? (games is { IsDistrict: false } ? games.Ring : null);
        if (_data == null || !IsVisible) return;
        // One pressed on the map and changed while its ring is still opening: opened first.
        if (games is { IsDistrict: true } && _pending.Count > 0) Advance(Remaining());
        if (games is { IsDistrict: true } && OpenRing is { } shown)
        {
            // A district is seen on the whole map.
            Run(Script("Radial_Buttons/" + shown + "/Return", "click"), "Return", shown);
            Advance(Remaining());
            return;
        }
        if (ring == null || !_ringsByName.ContainsKey(ring) || OpenRing == ring) return;
        var district = _districtsByName.Values.FirstOrDefault(d => d.Ring == ring);
        if (district == null) return;
        if (OpenRing is { } open)
        {
            Run(Script("Radial_Buttons/" + open + "/Return", "click"), "Return", open);
            Advance(Remaining());
        }
        Run(Script("District_Buttons/" + district.Name, "click"), district.Name, "District_Buttons");
        Advance(Remaining());
    }

    /// <summary>How long until what is playing has ended.</summary>
    private double Remaining()
    {
        double end = _time;
        foreach (var p in _pending) end = Math.Max(end, p.At);
        foreach (var t in _tweens) end = Math.Max(end, t.Start + t.Seconds);
        // What the last of them starts (a ring's own opening) plays after it.
        return end - _time + 2.5;
    }

    private void MarkSelected()
    {
        var picked = _vm?.SelectedMapButton;
        string? games = _vm?.GameMap.Selected?.Game.Source;
        foreach (var ring in _ringsByName.Values)
            foreach (var b in ring.Buttons)
                if (b.Mark != null)
                    b.Mark.Visibility = (b.Pack != null ? ReferenceEquals(b.Pack, picked) : b.Source == games) ? Visibility.Visible : Visibility.Collapsed;
        foreach (var d in _districtsByName.Values)
            d.Mark.Visibility = GameMapButtonDef.Districts + d.Name == games ? Visibility.Visible : Visibility.Collapsed;
    }

    // ── The game's instructions, played ─────────────────────────────────────────────────────────────────────────

    private double _time;
    private double _fadeFrom;
    private double _coreScale = 1, _coreX = RestX, _coreY = RestY, _districtAlpha = 1;
    private readonly Dictionary<string, float> _blends = new(StringComparer.Ordinal);
    /// <summary>The game's global name variable <c>worldmap-district</c>: the part a district's click remembers.
    /// Empty when the game starts (resources.assets, 1.8E).</summary>
    private string? _remembered;

    private sealed class Tween
    {
        public string Key = "";
        public double Start, Seconds, From, To;
        public string Easing = "Linear";
        public Action<double> Set = null!;
    }

    private readonly List<Tween> _tweens = new();
    private readonly List<(double At, Action Do)> _pending = new();

    private IReadOnlyList<WorldMapData.Step> Script(string path, string when)
        => _data?.ScriptOf(path, when) ?? Array.Empty<WorldMapData.Step>();

    /// <summary>The steps as the game runs them: one after another, a wait or a step that waits holding the rest
    /// back; <paramref name="self"/> and its parent name what "self" and "parent of self" are.</summary>
    private void Run(IReadOnlyList<WorldMapData.Step> steps, string self, string parent)
    {
        double at = _time;
        _due = _time;
        foreach (var step in steps)
        {
            var s = step;
            switch (s.Do)
            {
                case "wait":
                    at += s.Seconds;
                    continue;
                case "scale" when Is(s.Target, "Core"):
                    Later(at, () => Animate("core.scale", () => _coreScale, v => _coreScale = v, s));
                    break;
                case "scale" when s.Target == "self":
                    Later(at, () => Animate("hover." + self, () => Hover(self), v => SetHover(self, v), s));
                    break;
                case "move" when Is(s.Target, "Core"):
                    Later(at, () =>
                    {
                        Animate("core.x", () => _coreX, v => _coreX = v, s, 0);
                        Animate("core.y", () => _coreY, v => _coreY = v, s, 1);
                    });
                    break;
                case "alpha":
                {
                    string target = Resolve(s.Target, self, parent);
                    if (target == "District_Buttons")
                        Later(at, () => Animate("districts.alpha", () => _districtAlpha, v => _districtAlpha = v, s));
                    else if (_ringsByName.TryGetValue(target, out var ring))
                        Later(at, () => Animate("ring.alpha." + ring.Name, () => ring.Alpha, v => ring.Alpha = v, s));
                    break;
                }
                case "turn":
                {
                    if (_ringsByName.TryGetValue(Resolve(s.Target, self, parent), out var ring))
                        Later(at, () => Animate("ring.turn." + ring.Name, () => ring.Angle, v => ring.Angle = v, s, 2));
                    break;
                }
                case "show" or "hide":
                {
                    string target = Resolve(s.Target, self, parent);
                    bool show = s.Do == "show";
                    if (_ringsByName.TryGetValue(target, out var ring))
                        Later(at, () =>
                        {
                            bool was = ring.Shown;
                            ring.Shown = show;
                            // A ring shown runs what it runs when it is switched on.
                            if (show && !was) Run(Script("Radial_Buttons/" + ring.Name, "enable"), ring.Name, "Radial_Buttons");
                        });
                    break;
                }
                case "material" when s.Target == "global worldmap-district" && s.Property == "_GradBlend":   // English on purpose: the game's variable, as map.json names it
                    // The part is whatever the variable holds as the step runs - see WorldMapData.
                    Later(at, () =>
                    {
                        if (_remembered is not { } part) return;
                        Animate("blend." + part, () => BlendOf(part), v => _blends[part] = (float)v, s);
                    });
                    break;
                case "remember" when s.Into == "global worldmap-district":   // English on purpose: the game's variable, as map.json names it
                    Later(at, () => _remembered = s.Value);
                    break;
            }
            if (s.Waits) at += s.Seconds;
        }
        Process();
    }

    private static bool Is(string target, string name) => string.Equals(target, name, StringComparison.Ordinal);

    private static string Resolve(string target, string self, string parent)
        => target == "self" ? self : target == "parent of self" ? parent : target;   // English on purpose: a target as map.json names it

    private void Later(double at, Action act) { _pending.Add((at, act)); Wake(); }

    /// <summary>A Game Creator tween: from where the value is as it starts, to the step's value, over its time and
    /// easing; another on the same value takes over from it (their Tween's hash).</summary>
    private void Animate(string key, Func<double> get, Action<double> set, WorldMapData.Step s, int component = 0)
    {
        if (s.To.Length <= component) return;
        _tweens.RemoveAll(t => t.Key == key);
        double to = s.To[component];
        if (s.Seconds <= 0) { set(to); return; }
        // From when the step was due: the clock moves in frames, and a step is run on the first one after it.
        _tweens.Add(new Tween { Key = key, Start = _due, Seconds = s.Seconds, From = get(), To = to, Easing = s.Easing, Set = set });
        Wake();
    }

    /// <summary>When the step being run was due.</summary>
    private double _due;

    private float BlendOf(string part) => _blends.TryGetValue(part, out var b) ? b : _values?.RestingBlend ?? 0.96f;

    private double Hover(string district) => _districtsByName.TryGetValue(district, out var d) ? d.Size : 1;

    private void SetHover(string district, double v)
    {
        if (_districtsByName.TryGetValue(district, out var d)) d.Size = v;
    }

    /// <summary>The map at rest, as it opens: nothing open, nothing playing, fading in from now.</summary>
    private void Rest()
    {
        _tweens.Clear();
        _pending.Clear();
        _coreScale = 1; _coreX = RestX; _coreY = RestY; _districtAlpha = 1;
        foreach (var ring in _ringsByName.Values) { ring.Shown = false; ring.Alpha = 0; ring.Angle = 0; }
        foreach (var d in _districtsByName.Values) d.Size = 1;
        _blends.Clear();
        _fadeFrom = _time;
        Place();
        Wake();
    }

    /// <summary>Time moved on: what is due run, the tweens moved, the picture drawn as it is now. The tests' clock.</summary>
    internal void Advance(double seconds)
    {
        double end = _time + Math.Max(0, seconds);
        // In steps, so what a step starts begins where it would have.
        while (_time < end)
        {
            double next = Math.Min(end, _time + 1.0 / 60);
            _time = next;
            Process();
        }
        Place();
        if (TestMode.Active) PaintNow(); else Paint();
    }

    private void Tick()
    {
        Ticks++;
        double now = _watch.Elapsed.TotalSeconds;
        double dt = Math.Min(0.1, now - _lastTick);
        _lastTick = now;
        _time += dt;
        Process();
        Place();
        // The game's settings came in (or the preview quality changed): the map in the game's colour.
        if (!ReferenceEquals(ColourNow(), _colour)) Rebuild();
        Paint();
    }

    private void Process()
    {
        // What is due, in the order it was given.
        while (true)
        {
            int i = _pending.FindIndex(p => p.At <= _time + 1e-9);
            if (i < 0) break;
            var (at, act) = _pending[i];
            _pending.RemoveAt(i);
            _due = at;
            act();
        }
        foreach (var t in _tweens.ToList())
        {
            double k = Math.Clamp((_time - t.Start) / t.Seconds, 0, 1);
            t.Set(t.From + (t.To - t.From) * Ease(t.Easing, k));
            if (k >= 1) _tweens.Remove(t);
        }
    }

    private static double Ease(string easing, double t) => easing switch
    {
        "QuadIn" => t * t,
        "QuadOut" => 1 - (1 - t) * (1 - t),
        "QuadInOut" => t < 0.5 ? 2 * t * t : 1 - Math.Pow(-2 * t + 2, 2) / 2,
        _ => t,
    };

    /// <summary>The objects where the state puts them.</summary>
    private void Place()
    {
        double s = _coreScale;
        _coreTransform.Matrix = new Matrix(s, 0, 0, s,
                                           ScreenW / 2 * (1 - s) + _coreX - RestX,
                                           ScreenH / 2 - _coreY - s * (ScreenH / 2 - RestY));
        _districts.Opacity = Math.Clamp(_districtAlpha, 0, 1);
        _districts.IsHitTestVisible = DistrictsLive;
        foreach (var d in _districtsByName.Values) { d.Scale.ScaleX = d.Size; d.Scale.ScaleY = d.Size; }
        foreach (var ring in _ringsByName.Values)
        {
            ring.Layer.Visibility = ring.Shown ? Visibility.Visible : Visibility.Collapsed;
            ring.Layer.Opacity = Math.Clamp(ring.Alpha, 0, 1);
            ring.Turn.Angle = -ring.Angle;   // Unity's z turns counter-clockwise on the screen
        }
        PlaceCard();
    }

    // ── Painting the picture ────────────────────────────────────────────────────────────────────────────────────

    private bool _painting;

    /// <summary>The fade's <c>_Alpha</c> now: FadeInAlpha's straight climb over the pack's fade length.</summary>
    private float FadeAlpha()
    {
        double length = _look?.FadeSeconds ?? MapLookDef.GameFadeSeconds;
        if (length <= 0) return _values?.RestingAlpha ?? 1f;
        return (float)Math.Clamp((_time - _fadeFrom) / length, 0, 1) * (_values?.RestingAlpha ?? 1f);
    }

    private IEnumerable<Painted> AllPainted() => _ownPicture != null ? _parts.Where(p => p.Source != null).Prepend(_ownPicture) : _parts;

    private List<(Painted P, int Step, float Blend, float Alpha)> Due()
    {
        var due = new List<(Painted, int, float, float)>();
        if (_values == null) return due;
        int step = WorldMapMaterial.WobbleStep(_values, _time);
        float alpha = FadeAlpha();
        foreach (var p in AllPainted())
        {
            float blend = p == _ownPicture ? _values.RestingBlend : BlendOf(p.Name);
            if (p.Step != step || p.Blend != blend || p.Alpha != alpha || p.Colour != _colour) due.Add((p, step, blend, alpha));
        }
        return due;
    }

    private static void Work(List<(Painted P, int Step, float Blend, float Alpha)> due, double time, GameColourTable? colour)
    {
        foreach (var (p, step, blend, alpha) in due)
        {
            if (p.Step != step || p.Blend != blend) p.Material.Shade(time, blend);
            p.Material.Finish(alpha, colour);
        }
    }

    private static void Show(List<(Painted P, int Step, float Blend, float Alpha)> due, GameColourTable? colour)
    {
        foreach (var (p, step, blend, alpha) in due)
        {
            p.Bitmap.WritePixels(new Int32Rect(0, 0, p.Material.Width, p.Material.Height), p.Material.Pixels, p.Material.Width * 4, 0);
            p.Step = step; p.Blend = blend; p.Alpha = alpha; p.Colour = colour;
        }
    }

    /// <summary>What has changed drawn on a worker, one batch at a time, and put on the screen when done.</summary>
    private void Paint()
    {
        if (_painting) return;
        var due = Due();
        if (due.Count == 0) return;
        _painting = true;
        double time = _time;
        var colour = _colour;
        Task.Run(() => Work(due, time, colour)).ContinueWith(t =>
        {
            if (t.Exception == null) Show(due, colour);
            _painting = false;
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>What has changed drawn now, on this thread.</summary>
    private void PaintNow()
    {
        var due = Due();
        Work(due, _time, _colour);
        Show(due, _colour);
    }

    // ── For tests ───────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The clock running as it does for a person, under the tests too (one test: the frames it moves with).</summary>
    internal static bool LiveClockForTests;
    /// <summary>How many times the clock has moved the map on.</summary>
    internal int Ticks { get; private set; }
    /// <summary>Whether the map moves with the display's frames now.</summary>
    internal bool EveryFrame => _everyFrame;

    /// <summary>The map opened again, fading in from now.</summary>
    internal void Reopen() { Rest(); if (TestMode.Active) PaintNow(); }

    /// <summary>How many times the map has been built from the pack.</summary>
    internal int Builds { get; private set; }

    /// <summary>The rings' radius the last build drew them at.</summary>
    internal double RingRadiusDrawn { get; private set; }

    /// <summary>Where each of the game's parts is drawn, in this control.</summary>
    internal List<(string Name, Rect Rect)> PartRects()
        => _picture.Children.OfType<Image>().Where(i => i.Tag is string t && t != OwnPictureTag && i.IsVisible)
                   .Select(i => ((string)i.Tag, i.TransformToAncestor(this).TransformBounds(new Rect(0, 0, i.ActualWidth, i.ActualHeight))))
                   .ToList();

    internal double CoreScale => _coreScale;
    /// <summary>A point of the game's 1920 x 1080 screen where this control draws it.</summary>
    internal Point OnScreen(double x, double y) => _screen.TranslatePoint(new Point(x, y), this);
    /// <summary>Where a ring's middle is drawn, in this control.</summary>
    internal Point? RingCentre(string ring)
        => _ringsByName.TryGetValue(ring, out var r) ? r.Layer.TranslatePoint(new Point(0, 0), this) : null;
    /// <summary>Where an object's middle is drawn, in this control.</summary>
    internal Point CentreOf(FrameworkElement e) => e.TranslatePoint(new Point(e.ActualWidth / 2, e.ActualHeight / 2), this);
    /// <summary>How many of this control's pixels one of the game's screen's is, times the map's zoom.</summary>
    internal double Scale => (OnScreen(1, 0).X - OnScreen(0, 0).X) * _coreScale;
    /// <summary>The middle of a part of the game's map, on the game's screen at rest.</summary>
    internal Point PartCentre(string part)
    {
        var p = _data!.Parts.First(x => x.Name == part);
        return _data!.ToScreen(p.X, p.Y);
    }
    internal string? RingShown => OpenRing;
    internal string? Remembered => _remembered;
    internal float BlendOfPart(string part) => BlendOf(part);
    internal IReadOnlyList<string> RingButtonNames(string ring)
        => _ringsByName.TryGetValue(ring, out var r) ? r.Buttons.Select(b => b.Name).ToList() : Array.Empty<string>();
    internal FrameworkElement? RingButtonHit(string ring, string button)
        => _ringsByName.TryGetValue(ring, out var r) ? r.Buttons.FirstOrDefault(b => b.Name == button)?.Hit : null;
    internal FrameworkElement? DistrictHit(string district)
        => _districtsByName.TryGetValue(district, out var d) ? d.Hit : null;
    /// <summary>A district held by its middle, taken this far and let go: what the mouse does, by the same three steps.
    /// Whether it moved.</summary>
    internal bool Drag(string district, Vector by)
    {
        var d = _districtsByName[district];
        PressDistrict(d, new Point(0, 0));
        HoldDistrict(new Point(by.X / 2, by.Y / 2));
        HoldDistrict(new Point(by.X, by.Y));
        bool moved = _dragged != null && _moved;
        DropDistrict(pressed: true);
        return moved;
    }
    internal bool CardShown => _card.Visibility == Visibility.Visible;
    internal string CardName => _cardName.Text;
    internal ImageSource? CardPicture => _cardPicture.Source;
    internal bool ButtonMarked(MapButtonViewModel button)
        => _ringsByName.Values.SelectMany(r => r.Buttons).Any(b => ReferenceEquals(b.Pack, button) && b.Mark?.Visibility == Visibility.Visible);
    internal void Click(FrameworkElement hit)
        => hit.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
    internal void PointAt(FrameworkElement hit, bool on)
        => hit.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = on ? UIElement.MouseEnterEvent : UIElement.MouseLeaveEvent });
}
