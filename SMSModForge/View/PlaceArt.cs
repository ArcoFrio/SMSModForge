using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Newtonsoft.Json;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.View.Controls;
using SMSModForge.ViewModel;

namespace SMSModForge.View;

/// <summary>
/// A place's picture, faint, behind its row in the Places lists (2.0.0, Arco: "the full squashed
/// art of the place (basically a screenshot of the preview without the things that start inactive) as a very
/// transparent background for each button"). The place as the game shows it on arrival
/// (<see cref="PlacePreview.AsTheGameShows"/>), drawn as the Places tab draws it.
/// <para/>
/// A row is given its place by <c>view:PlaceArt.Of</c> (a place, a game level the pack extends, or a tree's leaf
/// holding one); its template fills its strip with <c>view:PlaceArt.Picture</c>. Each picture is drawn from a copy of
/// the place, never the place itself (a preview hooks what it is given, and would stay in memory with it), one at a
/// time while the editor is idle, and again when an undo step changed the place, its art's files or an NPC it places.
/// Kept in memory only: a game level's picture is the game's art, which the editor shows and never writes out.
/// </summary>
public static class PlaceArt
{
    public static readonly DependencyProperty OfProperty = DependencyProperty.RegisterAttached(
        "Of", typeof(object), typeof(PlaceArt), new PropertyMetadata(null, OnOfChanged));

    public static object? GetOf(DependencyObject d) => d.GetValue(OfProperty);
    public static void SetOf(DependencyObject d, object? value) => d.SetValue(OfProperty, value);

    /// <summary>The row's place's picture as a brush filling the strip, or null (none yet, or not a place).</summary>
    public static readonly DependencyProperty PictureProperty = DependencyProperty.RegisterAttached(
        "Picture", typeof(Brush), typeof(PlaceArt), new PropertyMetadata(null));

    public static Brush? GetPicture(DependencyObject d) => (Brush?)d.GetValue(PictureProperty);
    public static void SetPicture(DependencyObject d, Brush? value) => d.SetValue(PictureProperty, value);

    /// <summary>Whether the row has a picture to show (a place, or an NPC): such a row is a picture row's height
    /// (2.0.0, <see cref="Controls.PictureRow"/>), from before its picture is drawn.</summary>
    public static readonly DependencyProperty HasProperty = DependencyProperty.RegisterAttached(
        "Has", typeof(bool), typeof(PlaceArt), new PropertyMetadata(false));

    public static bool GetHas(DependencyObject d) => (bool)d.GetValue(HasProperty);

    /// <summary>How many of its row's heights the row's picture strip is long: an NPC's figure at the row's end three,
    /// a place's <see cref="PlaceShare"/>.</summary>
    public static readonly DependencyProperty ShareProperty = DependencyProperty.RegisterAttached(
        "Share", typeof(double), typeof(PlaceArt), new PropertyMetadata(3.0));

    public static double GetShare(DependencyObject d) => (double)d.GetValue(ShareProperty);

    /// <summary>A place's strip, two and a half times the three rows' heights it was (Arco's visual round 2: "I wanted
    /// it at least 2.5x as big as it is, not saying I want you to increase the actual button size, just the art. Again,
    /// no stretching here and we should keep the strip approach"). Fitted to the strip's length, the picture is drawn
    /// as much bigger; past a narrow list's words, its far end goes under the list's edge.</summary>
    internal const double PlaceShare = 7.5;

    /// <summary>The size each picture is drawn at. A strip shows the band across its middle at the picture's own
    /// shape (2.0.0, Arco: "Row pictures not stretched. Only a strip of the art, no stretching, also when the
    /// list's divider is dragged"): before, the whole picture was squashed to the strip. Twice what it was since the
    /// strips are two and a half times as long (<see cref="PlaceShare"/>): a strip 480 wide at a row's 64 drew the
    /// picture's 384 pixels larger than they are.</summary>
    internal const int Width = 768, Height = 432;

    /// <summary>The pack the rows' places are in.</summary>
    private static MainViewModel? _pack;
    internal static MainViewModel? Pack => _pack;

    /// <summary>Draw the rows' places from <paramref name="vm"/>'s pack, and again after each undo step.</summary>
    public static void Watch(MainViewModel vm)
    {
        if (ReferenceEquals(_pack, vm)) return;
        if (_pack != null) _pack.Undo.StateChanged -= LookSoon;
        _pack = vm;
        vm.Undo.StateChanged += LookSoon;
        LookSoon();
    }

    private static void OnOfChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        object? record = e.NewValue is UnitLeafNode leaf ? leaf.Item : e.NewValue;
        if (record is PlaceViewModel or VanillaPlaceExtensionViewModel)
        {
            var entry = Entries.GetValue(record, r => new Entry(r));
            BindingOperations.SetBinding(d, PictureProperty, new Binding(nameof(Entry.Picture)) { Source = entry, Mode = BindingMode.OneWay });
            d.SetValue(HasProperty, true);
            d.SetValue(ShareProperty, PlaceShare);
            if (entry.Drawn == null) LookSoon();
        }
        else if (record is NpcViewModel or GamePersonRow)
        {
            BindingOperations.SetBinding(d, PictureProperty, new Binding(nameof(NpcArt.Entry.Picture)) { Source = NpcArt.EntryOf((INotifyPropertyChanged)record), Mode = BindingMode.OneWay });
            d.SetValue(HasProperty, true);
            d.ClearValue(ShareProperty);
        }
        else if (record is GameWallpaperRow games)
        {
            BindingOperations.ClearBinding(d, PictureProperty);
            SetPicture(d, WallpaperArt.StripOfGames(games.Id));
            d.SetValue(HasProperty, true);
            d.SetValue(ShareProperty, PlaceShare);
        }
        else if (record is WallpaperViewModel wallpaper)
        {
            BindingOperations.SetBinding(d, PictureProperty, new Binding(nameof(WallpaperArt.Entry.Picture)) { Source = WallpaperArt.EntryOf(wallpaper), Mode = BindingMode.OneWay });
            d.SetValue(HasProperty, true);
            d.SetValue(ShareProperty, PlaceShare);
        }
        else
        {
            d.ClearValue(PictureProperty);
            d.ClearValue(HasProperty);
            d.ClearValue(ShareProperty);
        }
    }

    // ── What is drawn ───────────────────────────────────────────────────────────────────────────────────────────

    private static readonly ConditionalWeakTable<object, Entry> Entries = new();

    /// <summary>A place's picture, and what it was drawn from.</summary>
    internal sealed class Entry : INotifyPropertyChanged
    {
        public Entry(object record) => Record = new WeakReference(record);

        public WeakReference Record { get; }

        /// <summary>What the picture shows, as text (<see cref="WhatIsDrawn"/>); null before the first.</summary>
        public string? Drawn { get; set; }

        private Brush? _picture;
        public Brush? Picture
        {
            get => _picture;
            set
            {
                if (ReferenceEquals(_picture, value)) return;
                _picture = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Picture)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    /// <summary>How many pictures have been drawn: for tests.</summary>
    internal static int DrawnCount { get; private set; }

    /// <summary>The picture of <paramref name="record"/> now, or null: for tests.</summary>
    internal static Brush? PictureOf(object record) => Entries.TryGetValue(record, out var e) ? e.Picture : null;

    private static bool _looking;

    /// <summary>Compare each shown place with its picture once the editor is idle, and draw those that differ.</summary>
    private static void LookSoon()
    {
        if (_looking || _pack == null) return;
        _looking = true;
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(DrawOne));
    }

    /// <summary>One place's picture drawn, if any differs, then the next at the next idle moment: a picture takes a
    /// few hundredths of a second, and a long list never holds the editor up for longer than one.</summary>
    private static void DrawOne()
    {
        _looking = false;
        var vm = _pack;
        if (vm == null) return;
        string? root = vm.PackRoot;
        var npcs = vm.Npcs.Select(n => n.Model).ToList();
        foreach (object record in Shown(vm))
        {
            if (!Entries.TryGetValue(record, out var entry)) continue;   // no row has asked for it
            string what = WhatIsDrawn(record, root, npcs);
            if (what == entry.Drawn) continue;
            entry.Drawn = what;
            entry.Picture = Draw(record, root, npcs);
            DrawnCount++;
            LookSoon();
            return;
        }
    }

    private static IEnumerable<object> Shown(MainViewModel vm)
        => vm.Places.Cast<object>().Concat(vm.VanillaExtensions).ToList();

    /// <summary>What a place's picture shows, as text: the place, the pack's folder, the NPCs it places and when its
    /// own art's files were last written. Two places alike in all of it look alike.</summary>
    internal static string WhatIsDrawn(object record, string? root, IReadOnlyList<NpcDef> npcs)
    {
        string place = record switch
        {
            PlaceViewModel p => "place " + JsonConvert.SerializeObject(p.Model),
            VanillaPlaceExtensionViewModel x => "level " + JsonConvert.SerializeObject(x.Model),
            _ => "",
        };
        var text = new System.Text.StringBuilder(place).Append('\n').Append(root);
        foreach (var npc in npcs)
            if (place.Contains("\"" + npc.Key + "\"", StringComparison.Ordinal))
                text.Append('\n').Append(JsonConvert.SerializeObject(npc));
        if (record is PlaceViewModel own && !string.IsNullOrWhiteSpace(root))
            foreach (string art in new[] { own.BaseSprite, own.SecondarySprite })
            {
                if (string.IsNullOrWhiteSpace(art)) continue;
                string file = Path.Combine(root!, art.Replace('/', Path.DirectorySeparatorChar));
                text.Append('\n').Append(File.Exists(file) ? File.GetLastWriteTimeUtc(file).Ticks : 0);
            }
        return text.ToString();
    }

    /// <summary>A place's picture for the Map tab's preview, drawn now (2.0.0): what a ring's button travels to, on
    /// the card shown while the pointer is on it.</summary>
    internal static Brush? CardPicture(object record, string? root, IReadOnlyList<NpcDef> npcs) => Draw(record, root, npcs);

    /// <summary>A game level's picture as the game shows it, for a level the pack does not extend.</summary>
    internal static Brush? CardPictureOfLevel(string goName, string? root, IReadOnlyList<NpcDef> npcs)
    {
        try
        {
            using var _ = UndoService.NotEdits();
            return Draw(new VanillaPlaceExtensionViewModel(new VanillaPlaceExtensionDef { Source = "vanilla:" + goName }), root, npcs);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>The place drawn from a copy of it, as a brush filling a strip; null when it could not be.</summary>
    private static Brush? Draw(object record, string? root, IReadOnlyList<NpcDef> npcs)
    {
        try
        {
            using var _ = UndoService.NotEdits();
            var placed = npcs.Select(n => new NpcViewModel(n)).ToList();
            PlacePreview preview;
            if (record is PlaceViewModel own)
            {
                if (string.IsNullOrWhiteSpace(root)) return null;
                var copy = JsonConvert.DeserializeObject<PlaceDef>(JsonConvert.SerializeObject(own.Model));
                if (copy == null) return null;
                preview = PackPreview(new PlaceViewModel(copy), root!, placed);
            }
            else if (record is VanillaPlaceExtensionViewModel level)
            {
                var copy = JsonConvert.DeserializeObject<VanillaPlaceExtensionDef>(JsonConvert.SerializeObject(level.Model));
                if (copy == null) return null;
                preview = LevelPreview(new VanillaPlaceExtensionViewModel(copy), root, placed);
            }
            else return null;
            var pixels = Still(preview);
            if (pixels == null) return null;
            var bitmap = BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Bgra32, null, pixels, Width * 4);
            bitmap.Freeze();
            var brush = new ImageBrush(bitmap) { Stretch = Stretch.UniformToFill, AlignmentX = AlignmentX.Right, AlignmentY = AlignmentY.Center };
            brush.Freeze();
            return brush;
        }
        catch (Exception)
        {
            // A place that cannot be drawn has no picture behind its row; the Places tab's own preview says why.
            return null;
        }
    }

    /// <summary>A preview laid out at the game's screen and drawn small, without the game's look or the place's lights
    /// (straight BGRA), or null.</summary>
    private static byte[]? Still(PlacePreview preview)
    {
        const int screenW = 1920, screenH = 1080;
        preview.Width = screenW; preview.Height = screenH;
        preview.Measure(new Size(screenW, screenH));
        preview.Arrange(new Rect(0, 0, screenW, screenH));
        preview.UpdateLayout();
        return preview.RenderStill(look: false, lights: false, width: Width, height: Height);
    }

    // ── The place as the game shows it on arrival (shared with the place pictures export) ───────────────────────

    /// <summary>A pack's place drawn as the game shows it on arrival, its place the preview's own as on the Places tab
    /// - and, being a still, without the place's ambience (its seagulls, PlacePreview.Ambience).</summary>
    internal static PlacePreview PackPreview(PlaceViewModel vm, string packFolder, IReadOnlyList<NpcViewModel>? npcs) => new()
    {
        AsTheGameShows = true, DataContext = vm,
        PackRoot = packFolder, BaseSprite = vm.BaseSprite, SecondarySprite = vm.SecondarySprite,
        MaskSprite = vm.MaskSprite, SecondaryMaskSprite = vm.SecondaryMaskSprite,
        LevelArtOrder = vm.BaseSortingOrder, LevelArtSecondaryOrder = vm.SecondarySortingOrder,
        GameObjects = vm.GameObjects, NpcCatalog = npcs, Shaders = false, ParallaxPreview = false,
        DimInactive = false, DimUnderInactiveParent = false,
    };

    /// <summary>A game level drawn as the game shows it on arrival, with the pack's extension of it.
    /// <paramref name="art"/>: where a picture of the level's is read from (the export's full-size art), else where
    /// the editor ships it.</summary>
    internal static PlacePreview LevelPreview(VanillaPlaceExtensionViewModel vm, string? packFolder,
                                              IReadOnlyList<NpcViewModel>? npcs, Func<string, string>? art = null)
    {
        art ??= path => path;
        return new PlacePreview
        {
            // The level's art comes with absolute paths; the folder is only what the preview requires to draw.
            PackRoot = packFolder ?? VanillaLevelCatalog.ArtRoot() ?? AppContext.BaseDirectory,
            BaseSprite = art(vm.PreviewBaseSprite), LevelArtOrder = vm.PreviewArtOrder,
            LevelArtPpu = vm.PreviewArtPpu, LevelArtIsTheGames = true, LevelArtPivotX = vm.PreviewArtPivotX,
            LevelArtPivotY = vm.PreviewArtPivotY, LevelPositionX = vm.PreviewLevelPositionX,
            LevelPositionY = vm.PreviewLevelPositionY, LevelVideoScreen = vm.PreviewVideoScreen,
            LevelVideoStill = art(vm.PreviewVideoStill), LevelArtUnlit = vm.PreviewArtUnlit,
            LevelScale = vm.PreviewLevelScale, NpcCatalog = npcs,
            GameObjects = vm.GameObjects, Shaders = false, ParallaxPreview = false, AsTheGameShows = true,
            DimInactive = false, DimUnderInactiveParent = false,
        };
    }
}
