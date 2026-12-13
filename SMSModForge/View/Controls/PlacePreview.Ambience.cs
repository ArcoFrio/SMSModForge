using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SMSModForge.Rendering;
using SMSModForge.Rendering.Gpu;

namespace SMSModForge.View.Controls;

/// <summary>
/// A pack place's own ambience in its preview (2026-11-29, the author: "on the secret beach seeing the seagulls and
/// hearing the effects. Should also be togglable, as both are a bit intrusive, but default to on"): the game's
/// seagulls, <c>5_Levels/14_Beach/Particle System (2)</c>, which a pack place keeps when Keep seagulls is ticked
/// (PlaceFactory builds every pack place on a copy of that level). They are played by <see cref="GameParticles"/> from
/// the game's own description (VanillaAmbience/systems.json), where the game has them at every moment.
/// <para/>
/// The system is a layer of the scene (<see cref="GameParticleLayer"/>): sorted with the place's pictures at its
/// sorting order, as the game sorts its renderers, and placed where the game has it - at its place under the level's
/// root (<see cref="GameParticleSystem.LevelLocal"/>), whose frame is the one a top-level child of the level has (the
/// NPCs object grafts onto the level the same way; <see cref="LevelRootFrame"/>), drifting with the root's own drift.
/// With the game's look on, the look describes each particle (DescribeScene) and the card draws it with its material's
/// blend in linear light, as the game's URP does (GpuPlaceScene: Multiply darkens what is there by the bird's alpha,
/// what is there read to linear and written back); the processor's look takes the layer in its captures as WPF draws
/// it. With the look off, WPF draws it: Multiply as black at the opacity that darkens the screen's bytes as the linear
/// blend does (<see cref="Darkening"/>); a blend that gives light (the weather's over and added, Task 9b) in WPF's closest
/// form of the card's (<see cref="WpfForm"/>, within <see cref="WpfWholeOverBound"/>). Each picture is read as the game reads it
/// (<see cref="CardSamplingOf"/>, <see cref="WpfScalingOf"/>), an unlit material's light is kept from the place's lights,
/// and a system whose particles draw nothing of themselves draws no quad. Their trails (Task 9c: the wind's, the inside drops')
/// are drawn as the game's mesh lays them (<see cref="TrailRibbon"/>: a ribbon a trail, its picture along it, its material's
/// colour scale and dissolve) - on the card as ribbons of triangles (<see cref="PlaceItemKind.Ribbon"/>), in WPF as the same
/// triangles, each pixel whole or not at all as the game's are. Nothing is kept per particle: each frame works
/// them out from the time alone, and they do not move under tests.
/// <para/>
/// Only for a pack place - the preview's DataContext a PlaceViewModel - whose Keep seagulls is ticked, with
/// <see cref="AmbientEffects"/> on: never for a game level the pack extends, never for the place pictures export
/// (<see cref="AsTheGameShows"/>). Keep seagulls is pack data, so the window's undo puts it back; the preview follows
/// the place's change.
/// </summary>
public sealed partial class PlacePreview
{
    public static readonly DependencyProperty AmbientEffectsProperty =
        DependencyProperty.Register(nameof(AmbientEffects), typeof(bool), typeof(PlacePreview), new PropertyMetadata(true, OnAmbientChanged));

    /// <summary>Whether the place's own ambience is shown (the page's Ambient effects tick): the seagulls a pack place
    /// keeps. Never an effect the author put on an object, which always shows.</summary>
    public bool AmbientEffects { get => (bool)GetValue(AmbientEffectsProperty); set => SetValue(AmbientEffectsProperty, value); }

    private static void OnAmbientChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is PlacePreview p) p.AmbienceMayHaveChanged();
    }

    /// <summary>
    /// One of the game's particle systems in the scene: drawn by WPF where the look does not cover it, and described to
    /// the look particle by particle (<see cref="Describe"/>). Placed on the canvas itself; its own transform is the
    /// level's drift with the cursor.
    /// </summary>
    internal sealed class GameParticleLayer : FrameworkElement
    {
        private readonly Action<DrawingContext, GameParticleLayer> _draw;
        private readonly Action<PlaceFrame, GameParticleLayer> _describe;
        internal readonly List<Rect> Boxes = new();

        /// <summary>A layer drawn by <paramref name="draw"/> (WPF) and described by <paramref name="describe"/> (the look): the
        /// place preview's own, and the FX tab's preview holds one of the same kind.</summary>
        internal GameParticleLayer(Action<DrawingContext, GameParticleLayer> draw, Action<PlaceFrame, GameParticleLayer> describe,
                                   GameParticleSystem system, uint seed)
        {
            _draw = draw;
            _describe = describe;
            System = system;
            Seed = seed;
            IsHitTestVisible = false;
        }

        internal GameParticleLayer(PlacePreview owner, GameParticleSystem system, uint seed)
            : this(owner.DrawParticles, owner.DescribeParticles, system, seed) { }

        /// <summary>The system it plays. An object's effect gets a new one when its settings change (EffectSettingsOnSystem).</summary>
        public GameParticleSystem System { get; internal set; }

        /// <summary>Where the system stands, on the canvas before the layer's drift - an object's effect, which stands AT its
        /// object; the weather, which stands where the game has it from the camera (PlacePreview.Weather). Null for a place's
        /// own ambience, which stands at its place under the level's root (LevelLocal).</summary>
        internal Point? Anchor { get; set; }

        /// <summary>The settings <see cref="System"/> was made with: the system is made again only when this changes.</summary>
        internal string? SettingsKey { get; set; }

        /// <summary>The sorting order the layer was put in the scene at (an object's effect: its Behind or Front). Kept here so a change
        /// of the layer is found without building the scene again to look.</summary>
        internal int Order { get; set; }

        /// <summary>The seed its particles' draws are made from: the same birds every time the place is built.</summary>
        internal uint Seed { get; }

        /// <summary>How many particles the last drawing drew (measured as it drew them).</summary>
        public int DrawnCount { get; internal set; }

        /// <summary>How many trails the last drawing drew (Task 9c) - for tests.</summary>
        public int TrailCount { get; internal set; }

        /// <summary>How many particles the system had out near the screen at the last drawing, whether each draws itself or not
        /// (the inside rain's drops have no alpha of their own and are seen through their trails alone) - for tests.</summary>
        public int OutCount { get; internal set; }

        /// <summary>The moment the last drawing was of; NaN before any.</summary>
        internal double DrawnAt { get; set; } = double.NaN;

        /// <summary>Where each particle the last drawing drew is on the canvas (its quad's bounds, drifted) - for tests.</summary>
        internal IReadOnlyList<Rect> DrawnBoxes => Boxes;

        /// <summary>One particle as the last drawing drew it: the matrix that put its picture's unit square on the canvas
        /// (drifted), the sheet's cell, the colour's alpha, and which of the player's particles it is (its place in what
        /// GameParticles.At gave for the moment) - for the in-game checks, which hold what is drawn to the game, and for tests
        /// that hold a particle's drawing to its motion.</summary>
        internal readonly record struct DrawnQuad(Matrix M, int Frame, float A, int Index = -1, int Key = -1);

        internal readonly List<DrawnQuad> Quads = new();

        /// <summary>Every particle the last drawing drew, as it drew it - for tests.</summary>
        internal IReadOnlyList<DrawnQuad> DrawnQuads => Quads;

        /// <summary>Where on the canvas the last drawing put the system's own origin (a particle at 0,0 of the system's
        /// space, drifted) - for tests.</summary>
        internal Point DrawnOrigin { get; set; }

        /// <summary>What the lit mask's capture draws of it (PlacePreview.WithSilhouettes): null its own colours (the scene);
        /// false its particles in black, where they are and as solid as WPF draws them (an unlit material); true in white (a
        /// lit one).</summary>
        internal bool? Silhouette { get; set; }

        protected override void OnRender(DrawingContext dc) => _draw(dc, this);

        /// <summary>Its particles now, into the look's frame: one item each, in the order the game draws them.</summary>
        public void Describe(PlaceFrame f) => _describe(f, this);
    }

    private readonly List<GameParticleLayer> _ambientLayers = new();

    /// <summary>The place's own particle systems in the scene now - for tests.</summary>
    internal IReadOnlyList<GameParticleLayer> AmbientLayers => _ambientLayers;

    /// <summary>The ties of the scene's sort at one sorting order: the level's pictures (0) under the place's own
    /// systems, which are children of the level's root made with it, under the pack's objects made after them (also 1,
    /// added later: the sort keeps that order).</summary>
    private const int AmbientTie = 1;

    /// <summary>The level root's frame, in the level's own units (which the canvas draws through <see cref="WorldPpu"/>
    /// from <see cref="WorldOriginX"/>, <see cref="WorldOriginY"/>): what a top-level child the level composes sits in -
    /// the ParentWorld the scene walk gives the NPCs object, which grafts onto the level as the game's own children are.</summary>
    private static Aff LevelRootFrame => Aff.Identity;

    // ── Who gets them ───────────────────────────────────────────────────

    private INotifyPropertyChanged? _ambientSource;

    /// <summary>The place shown is followed for Keep seagulls: called once, from the constructor. Weakly: the place does
    /// not keep the preview alive (the pictures export makes one preview after another for a place).</summary>
    private void AddAmbience()
    {
        DataContextChanged += (_, e) =>
        {
            if (_ambientSource != null) PropertyChangedEventManager.RemoveHandler(_ambientSource, OnAmbientSourceChanged, string.Empty);
            _ambientSource = e.NewValue as ViewModel.PlaceViewModel;
            if (_ambientSource != null) PropertyChangedEventManager.AddHandler(_ambientSource, OnAmbientSourceChanged, string.Empty);
            AmbienceMayHaveChanged();
        };
    }

    private void OnAmbientSourceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(ViewModel.PlaceViewModel.KeepSeagulls)) AmbienceMayHaveChanged();
    }

    /// <summary>Whether the scene shows the beach's seagulls: a pack place keeping them, the tick on, not the export -
    /// and the game's description of them there to read.</summary>
    private bool WantsSeagulls()
        => AmbientEffects && !AsTheGameShows && DataContext is ViewModel.PlaceViewModel { KeepSeagulls: true } && Seagulls() != null;

    /// <summary>Something that decides what ambience is shown changed: the scene is built again when that changes it.</summary>
    private void AmbienceMayHaveChanged()
    {
        if (WantsSeagulls() == (_ambientLayers.Count > 0)) return;
        QueueRebuild();
        LookAgain();
    }

    /// <summary>The game's seagulls, or null when the editor's copy of the game's data is not there to read (read once).</summary>
    private static GameParticleSystem? Seagulls() => _seagulls.Value;

    private static readonly Lazy<GameParticleSystem?> _seagulls = new(() =>
    {
        try { return GameParticleSystem.Vanilla("seagulls"); }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or KeyNotFoundException or Newtonsoft.Json.JsonException)
        {
            return null;
        }
    });

    /// <summary>
    /// The place's own systems into the scene's sort (from RebuildOverlayGos, before the pack's objects): at their
    /// sorting order, drifting as the level's root does (<paramref name="levelGain"/>) - they are its children, and
    /// simulate in their own space, so their particles go with it.
    /// </summary>
    private void CollectAmbience(List<(int Order, int Tie, UIElement Element)> drawables, double levelGain)
    {
        _ambientLayers.Clear();
        if (WantsSeagulls() && Seagulls() is { } seagulls)
        {
            // Seeded by its id (PlacePreview.Float's hash): the same birds where they were when the place is built again.
            var layer = new GameParticleLayer(this, seagulls, SeedOf(seagulls.Id));
            ReadAsTheGame(layer);
            drawables.Add((seagulls.SortingOrder, AmbientTie, layer));
            TrackParallax(layer, levelGain);
            _ambientLayers.Add(layer);
        }
        SyncAmbientClock();
    }

    /// <summary>How WPF reads a layer's picture, as the game reads it (<see cref="WpfScalingOf"/>). Set wherever a layer's
    /// system is.</summary>
    internal static void ReadAsTheGame(GameParticleLayer layer)
        => RenderOptions.SetBitmapScalingMode(layer, WpfScalingOf(layer.System));

    /// <summary>
    /// How WPF reads a system's picture, from the game's data (Task 9b; until then every picture of the game's was read by its
    /// nearest texel, as the seagulls' is): one the game reads by its nearest texel (Point: the seagulls', S31) so; any other
    /// between its four nearest texels - of the copy the game reads at the size it is drawn, which the drawing picks itself
    /// (<see cref="CopyLevel"/>: the weather's, with 7 or 8 copies, and an author's own picture, which the plugin loads with
    /// every copy), as the card reads it (fix round 1: WPF's own smaller copies, HighQuality, read a streak a pixel wide from
    /// its middle row where the game reads the copy that averages across it - 30 levels brighter). The snow's glow has no
    /// picture of the game's: WPF's picture of it (<see cref="GlowCell"/>) is read between texels too, as near as WPF comes to
    /// the card working it out at each pixel's middle, as the game's program does.
    /// </summary>
    internal static BitmapScalingMode WpfScalingOf(GameParticleSystem s)
    {
        if (s.Texture != null && string.Equals(s.TextureFilter, "Point", StringComparison.OrdinalIgnoreCase)) return BitmapScalingMode.NearestNeighbor;
        return BitmapScalingMode.Linear;
    }

    /// <summary>
    /// The copy of a picture the game reads for a quad drawn by <paramref name="m"/> (its unit square on the canvas) at
    /// <paramref name="scale"/> pixels to a canvas unit, the picture's cell <paramref name="cellW"/> x <paramref name="cellH"/>
    /// texels with <paramref name="mips"/> copies: how many texels a pixel steps over, the nearest copy to its log2, never past the
    /// last (<see cref="PlaceItem.CopyLod"/>, <see cref="PlaceItem.CopyAt"/> - what the card picks too).
    /// </summary>
    internal static int CopyLevel(in Matrix m, double scale, int cellW, int cellH, int mips)
    {
        if (mips <= 1 || scale <= 0) return 0;
        return PlaceItem.CopyAt(PlaceItem.CopyLod(m.M11 * scale, m.M21 * scale, m.M12 * scale, m.M22 * scale, cellW, cellH), mips);
    }

    /// <summary>How the card reads a system's picture, from the game's data (<see cref="GameParticleSystem.TextureFilter"/>,
    /// <see cref="GameParticleSystem.TextureMips"/>, read from the game: Task 7): Point with none smaller by the nearest texel
    /// of the picture itself (the seagulls'); with smaller copies as Unity reads them - Bilinear between the four nearest texels
    /// of the copy nearest the size drawn (the weather's), Trilinear between two copies as well, Point the nearest texel of
    /// that copy - never past the last copy the game has; Bilinear or Trilinear with none smaller between four texels.</summary>
    internal static PlaceSampling CardSamplingOf(GameParticleSystem s)
    {
        bool copies = s.TextureMips > 1;
        if (string.Equals(s.TextureFilter, "Point", StringComparison.OrdinalIgnoreCase)) return copies ? PlaceSampling.GamePoint : PlaceSampling.Full;
        if (string.Equals(s.TextureFilter, "Trilinear", StringComparison.OrdinalIgnoreCase)) return copies ? PlaceSampling.GameTrilinear : PlaceSampling.Linear;
        return copies ? PlaceSampling.GameBilinear : PlaceSampling.Linear;
    }

    /// <summary>The layers out of the scene with the rest of it (a placeholder shown).</summary>
    private void ClearAmbience()
    {
        _ambientLayers.Clear();
        _effectGameLayers.Clear();
        _weatherLayers.Clear();
        SyncAmbientClock();
    }

    // ── The clock ───────────────────────────────────────────────────────

    private readonly System.Diagnostics.Stopwatch _ambientClock = System.Diagnostics.Stopwatch.StartNew();
    private bool _ambientTicking;

    /// <summary>The moment the ambience is drawn at under tests (the seagulls are prewarmed: a full sky from the start).</summary>
    internal const double AmbientTestTime = 3.0;

    /// <summary>A test's own clock for the ambience.</summary>
    internal Func<double>? AmbientClockForTests { get; set; }

    /// <summary>The ambience's moment: the clock's since the preview was made; the same every time under tests (or what
    /// a test sets). The systems are prewarmed, so the first moment is as full as any.</summary>
    internal double AmbientTime => AmbientClockForTests?.Invoke()
                                   ?? (Services.TestMode.Active ? AmbientTestTime : _ambientClock.Elapsed.TotalSeconds);

    /// <summary>The moment drawn: <see cref="AmbientTime"/> in sixtieths of a second, as the wet drops are
    /// (<see cref="WetStep"/>) - a place with nothing else moving is drawn again sixty times a second at most.</summary>
    internal double AmbientStep => Math.Floor(AmbientTime * StepsASecond) / StepsASecond;

    /// <summary>How many steps a second the ambience moves in - for the timing tests.</summary>
    internal const double StepsASecondForTests = StepsASecond;

    private bool _ambientTicksUnderTests;

    /// <summary>
    /// The ambience's clock ticks under tests too - for tests that let the birds fly (the review of Task 3: the per-frame
    /// path was otherwise never run by a test). It is the editor's own clock: the same Rendering handler, subscribed by
    /// the same <see cref="SyncAmbientClock"/>; the moment is still the test's (<see cref="AmbientClockForTests"/>, else
    /// the fixed test moment).
    /// </summary>
    internal bool AmbientTicksUnderTestsForTests
    {
        get => _ambientTicksUnderTests;
        set { _ambientTicksUnderTests = value; SyncAmbientClock(); }
    }

    /// <summary>Whether the ambience's Rendering handler is running now - for tests.</summary>
    internal bool AmbientTicking => _ambientTicking;

    /// <summary>The particles move with every display frame while there are any and the preview is shown (never under
    /// tests, unless one asks: <see cref="AmbientTicksUnderTestsForTests"/>): the WPF layer is drawn again; the look
    /// describes them anew each time it looks.</summary>
    private void SyncAmbientClock()
    {
        bool want = (_ambientLayers.Count > 0 || _effectGameLayers.Count > 0 || _weatherLayers.Count > 0) && IsVisible
                    && (!Services.TestMode.Active || _ambientTicksUnderTests);
        if (want == _ambientTicking) return;
        if (want) CompositionTarget.Rendering += OnAmbientFrame;
        else CompositionTarget.Rendering -= OnAmbientFrame;
        _ambientTicking = want;
    }

    private void OnAmbientFrame(object? sender, EventArgs e)
    {
        // Under a look the card draws from the scene's list, its picture has them: the layer under it is not drawn again
        // for nobody to see. The processor's look takes the layer in its captures, and draws it again itself (LookTick).
        if (_cardLookCovers && LookShown) return;
        StepAmbience();
    }

    /// <summary>Each layer not drawn at the moment now is drawn again (at the next layout pass: before a capture, which
    /// lays the world layer out first).</summary>
    private void StepAmbience()
    {
        if (_ambientLayers.Count == 0 && _effectGameLayers.Count == 0 && _weatherLayers.Count == 0) return;
        double step = AmbientStep;
        foreach (var layer in _ambientLayers)
            if (layer.DrawnAt != step) layer.InvalidateVisual();
        foreach (var layer in _weatherLayers)
            if (layer.DrawnAt != step) layer.InvalidateVisual();
        foreach (var layer in AllEffectGameLayers)
            if (layer.DrawnAt != step) layer.InvalidateVisual();
    }

    // ── Where a particle is ─────────────────────────────────────────────

    private readonly List<GameParticle> _particleScratch = new();

    /// <summary>
    /// The matrix that puts a particle's quad (its unit square, its picture's top left at 0,0) on the canvas, before the
    /// layer's drift: centred where the particle is, the system at its place under the level's root - by LevelLocal's X
    /// and Y alone, as the particle's numbers already have the system's own scale - and turned by its rotation
    /// (anticlockwise in the game's Y-up space, so the other way on the Y-down canvas).
    /// </summary>
    private Matrix ParticleMatrix(GameParticleLayer layer, in GameParticle p)
    {
        var (ppu, x, y) = ParticlePlace(layer, p);
        return QuadMatrix(p, ppu, x, y);
    }

    /// <summary>Where a particle is on the canvas, before the layer's drift, and the canvas pixels to its units - what
    /// <see cref="ParticleMatrix"/> puts its quad about.</summary>
    private (double Ppu, double X, double Y) ParticlePlace(GameParticleLayer layer, in GameParticle p)
    {
        var s = layer.System;
        double ppu = ParticlePpu(s);
        if (layer.Anchor is { } at)
        {
            // An object's effect: its copy stands under the object, at the game's scale whatever the object's and turned
            // as its source is (EffectRuntime.CopyGames) - the particles are about the object's place as they are. The
            // weather: at the scene's root, where the game has it from the camera, in the world's units as well.
            return (ppu, at.X + ppu * p.X, at.Y - ppu * p.Y);
        }
        // The system at its place under the level's root (in the level's units), its particles about it in theirs.
        var (lx, ly, _, _) = s.LevelLocal;
        var system = LevelRootFrame.Then(new Aff(1, 0, 0, 1, lx, ly));
        double ox = WorldOriginX + WorldPpu * system.Tx, oy = WorldOriginY - WorldPpu * system.Ty;
        double x = system.A * p.X + system.C * p.Y, y = system.B * p.X + system.D * p.Y;
        return (ppu, ox + ppu * x, oy - ppu * y);
    }

    /// <summary>The middle of a particle's quad on the canvas, before the layer's drift (where <see cref="QuadMatrix"/> centres
    /// it), worked out without the quad: for one that draws nothing, only counted.</summary>
    private Point ParticleCentre(GameParticleLayer layer, in GameParticle p)
    {
        var (ppu, x, y) = ParticlePlace(layer, p);
        return new Point(x + p.OffsetX * ppu, y - p.OffsetY * ppu);
    }

    /// <summary>
    /// Canvas pixels to a unit of a system's particles. One that scales by the whole hierarchy has its particles in the level's
    /// units (the root's 0.79 in them); one that scales by its own scale alone (Local: the seagulls) ignores every parent's
    /// scale, the level root's too, so its particles are in the world's units - measured in the game, the seagulls were drawn
    /// 1/0.79 as big and as fast as the level's units made them (S28, after 1.10.1). One that scales its shape alone (Shape: most
    /// of the weather) has the whole hierarchy's scale on where its particles start, already applied by the player, and its
    /// sizes and motion unscaled (Unity: "does not affect their size or movement"): the world's units too
    /// (<see cref="GameParticleSystem.InWorldUnits"/>, Task 7).
    /// </summary>
    internal double ParticlePpu(GameParticleSystem s) => s.InWorldUnits ? PixelsPerUnit : WorldPpu;

    /// <summary>The matrix that puts a particle's picture (its unit square, the picture's top left at 0,0) on a Y-down canvas
    /// at <paramref name="ppu"/> pixels a unit, for a particle at <paramref name="cx"/>, <paramref name="cy"/>: the picture's right
    /// edge along the particle's RightX/RightY, its top along UpX/UpY (GameParticle) - square and turned, the game's 3D card, or
    /// a stretched streak whose u runs back from the particle at its head - its middle where the particle's OffsetX/OffsetY
    /// put it (0, 0: on the particle; a stretched one half a length behind; the renderer's pivot).</summary>
    internal static Matrix QuadMatrix(in GameParticle p, double ppu, double cx, double cy)
    {
        cx += p.OffsetX * ppu;
        cy -= p.OffsetY * ppu;
        double m11 = p.RightX * ppu, m12 = -p.RightY * ppu, m21 = -p.UpX * ppu, m22 = p.UpY * ppu;
        return new Matrix(m11, m12, m21, m22, cx - (m11 + m21) / 2, cy - (m12 + m22) / 2);
    }

    /// <summary>Whether a particle at <paramref name="m"/> is near enough to the screen to be worth drawing (the screen, and
    /// as far again round it, as the wet drops: a view zoomed out or panned past the screen).</summary>
    private static bool Near(in Matrix m) => Near(new Point(m.OffsetX + m.M11 / 2 + m.M21 / 2, m.OffsetY + m.M12 / 2 + m.M22 / 2));

    /// <summary>Whether a particle whose quad's middle is at <paramref name="centre"/> is near enough to the screen to count.</summary>
    private static bool Near(Point centre)
    {
        var (l, t, r, b) = DropArea();
        return centre.X >= l && centre.X <= r && centre.Y >= t && centre.Y <= b;
    }

    /// <summary>A sheet's cell (counted left to right, top to bottom) as the part of the picture it is.</summary>
    private static (float U0, float V0, float U1, float V1) Cell(GameParticleSystem s, int frame)
    {
        int tx = Math.Max(1, s.TilesX), ty = Math.Max(1, s.TilesY);
        frame = Math.Clamp(frame, 0, tx * ty - 1);
        int col = frame % tx, row = frame / tx;
        return ((float)col / tx, (float)row / ty, (float)(col + 1) / tx, (float)(row + 1) / ty);
    }

    private static float Unit(float v) => Math.Clamp(float.IsNaN(v) ? 0f : v, 0f, 1f);

    // ── WPF's form of the card's blends (WpfParticleForm) ───────────────

    /// <summary>How far WPF's drawing of a particle that gives light can be from the card's at a pixel the particle covers whole,
    /// over any backdrop, in levels of the screen's bytes: over 32, added 32 (<see cref="WpfParticleForm.WholeOverBound"/> says
    /// why).</summary>
    internal const double WpfWholeOverBound = WpfParticleForm.WholeOverBound, WpfWholeAddedBound = WpfParticleForm.WholeAddedBound;

    /// <summary>How far WPF's drawing can be from the card's at any pixel, a particle's edges included: 194
    /// (<see cref="WpfParticleForm.CoverBound"/> says why).</summary>
    internal const double WpfCoverBound = WpfParticleForm.CoverBound;

    /// <summary>WPF's own over at the particle's alpha in the screen's bytes (Task 3's drawing of every blend but Multiply), in
    /// place of <see cref="WpfForm"/> - the control of the tests that hold the form to the card.</summary>
    internal static bool PlainWpfBlendForTests { get; set; }

    /// <summary>The closest form WPF can draw of the card's linear-light blend (<see cref="WpfParticleForm.Form"/>): its Beta, how
    /// much of what is there it takes, and its colour, premultiplied.</summary>
    internal static (double Beta, double R, double G, double B) WpfForm(ParticleBlend blend, double a, double lightR, double lightG, double lightB)
        => WpfParticleForm.Form(blend, a, lightR, lightG, lightB);

    // ── Described to the look ───────────────────────────────────────────

    private void DescribeParticles(PlaceFrame f, GameParticleLayer layer)
    {
        var s = layer.System;
        // A system whose particles draw nothing of themselves (the wind, whose material clips them all; the inside rain's drops,
        // which have no alpha) is seen through its trails alone (Task 9c): no quad of its own.
        if (!s.DrawsParticles && (s.Trails == null || !DrawTrails)) return;
        GameParticles.At(s, AmbientStep, layer.Seed, _particleScratch);
        var drift = layer.RenderTransform?.Value ?? Matrix.Identity;
        if (s.DrawsParticles) DescribeQuads(f, layer, drift);
        if (s.Trails != null && DrawTrails) DescribeTrails(f, layer, drift);
    }

    /// <summary>The game's particles' trails are drawn (Task 9c) - off only for tests, as the control of the trails' checks.</summary>
    internal static bool DrawTrails { get; set; } = true;

    /// <summary>Controls of the tests that hold the trails to the game's (both ways): each trail laid ahead of its particle; its
    /// picture's u run from its tail; drawn without its dissolve; its colour without its program's lighting (its HDR
    /// multiplier alone).</summary>
    internal static bool TrailsAheadForTests { get; set; }
    internal static bool TrailsUFromTailForTests { get; set; }
    internal static bool TrailDissolveOffForTests { get; set; }
    internal static bool TrailLightingOffForTests { get; set; }

    /// <summary>A trail's material's colour scale as drawn (<see cref="GameParticleSystem.TrailSettings.ColourScale"/>).</summary>
    private static (double R, double G, double B) ScaleOf(GameParticleSystem.TrailSettings t)
        => TrailLightingOffForTests ? (t.HdrScale, t.HdrScale, t.HdrScale) : t.ColourScale;

    /// <summary>A trail's dissolve as drawn.</summary>
    private static GameParticleSystem.TrailDissolve? DissolveOf(GameParticleSystem.TrailSettings t) => TrailDissolveOffForTests ? null : t.Dissolve;

    private readonly List<TrailRibbon.Vertex> _ribbonScratch = new();

    /// <summary>Where a layer's particles' units are on the canvas, before its drift: canvas = origin + ppu (x, -y).</summary>
    private (double Ppu, double X, double Y) ParticleOrigin(GameParticleLayer layer)
    {
        var (ppu, x, y) = ParticlePlace(layer, new GameParticle(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 1));
        return (ppu, x, y);
    }

    /// <summary>How the card reads a trail's picture, from the game's data (its trail material's filter and copies, as
    /// <see cref="CardSamplingOf"/> a particle's).</summary>
    internal static PlaceSampling CardSamplingOf(GameParticleSystem.TrailSettings t)
    {
        bool copies = t.TextureMips > 1;
        if (string.Equals(t.TextureFilter, "Point", StringComparison.OrdinalIgnoreCase)) return copies ? PlaceSampling.GamePoint : PlaceSampling.Full;
        if (string.Equals(t.TextureFilter, "Trilinear", StringComparison.OrdinalIgnoreCase)) return copies ? PlaceSampling.GameTrilinear : PlaceSampling.Linear;
        return copies ? PlaceSampling.GameBilinear : PlaceSampling.Linear;
    }

    /// <summary>
    /// A layer's particles' trails into the look's frame (Task 9c): a ribbon item each, laid out as the game's mesh is
    /// (<see cref="TrailRibbon"/>), on the canvas through the layer's drift - its picture read as the game reads it, its colour
    /// times the trail material's colour scale, its dissolve, blended as the material blends, unlit or lit as it is. In the
    /// flares' layer, as everything of the game's that gives light is.
    /// </summary>
    private void DescribeTrails(PlaceFrame f, GameParticleLayer layer, in Matrix drift)
    {
        var s = layer.System;
        var t = s.Trails!;
        var (ppu, ox, oy) = ParticleOrigin(layer);
        float opacity = (float)layer.Opacity;
        var sampling = CardSamplingOf(t);
        byte mips = (byte)Math.Clamp(t.TextureMips, 0, 255);
        byte lit = (byte)(t.Lit ? 1 : 2);
        var (l, top, r, b) = DropArea();
        foreach (var p in _particleScratch)
        {
            if (p.Trail == null || !(p.TrailA > 0f)) continue;
            int n = TrailRibbon.Build(t, p.Trail, ox, oy, ppu, drift, p.TrailWidth, p.TrailR, p.TrailG, p.TrailB, p.TrailA, _ribbonScratch,
                                      TrailsAheadForTests, TrailsUFromTailForTests);
            if (n < 4 || !NearBox(_ribbonScratch, l, top, r, b)) continue;
            ref var item = ref f.Add();
            if (t.Texture != null) item.Bitmap = t.Texture;
            else item.BuiltIn = PlaceBuiltIn.Solid;
            item.Kind = PlaceItemKind.Ribbon;
            item.Blend = t.Blend;
            item.Sampling = sampling;
            item.Mips = mips;
            item.Lit = lit;
            item.Opacity = opacity;
            var scale = ScaleOf(t);
            item.R = (float)scale.R; item.G = (float)scale.G; item.B = (float)scale.B; item.A = 1f;
            item.Dissolve = DissolveOf(t);
            item.InFlaresLayer = t.Blend != ParticleBlend.Multiply;
            item.RibbonStart = f.AddRibbon(_ribbonScratch);
            item.RibbonCount = n;
        }
    }

    /// <summary>Whether a ribbon's box reaches the area worth drawing (<see cref="DropArea"/>).</summary>
    private static bool NearBox(List<TrailRibbon.Vertex> vertices, double l, double t, double r, double b)
    {
        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        foreach (var v in vertices)
        {
            if (v.X < x0) x0 = v.X;
            if (v.X > x1) x1 = v.X;
            if (v.Y < y0) y0 = v.Y;
            if (v.Y > y1) y1 = v.Y;
        }
        return x1 >= l && x0 <= r && y1 >= t && y0 <= b;
    }

    private void DescribeQuads(PlaceFrame f, GameParticleLayer layer, in Matrix drift)
    {
        var s = layer.System;
        float opacity = (float)layer.Opacity;
        // Each picture read as the game reads it, from its data: the seagulls' by the nearest texel of the picture itself (Point,
        // none smaller: S31 - from its smaller copies the card left a bird's darkest pixel at 109 over a grey of 155, the game
        // 101), the weather's between texels of the copy nearest its size (Bilinear, 7 or 8 copies), an author's own as the
        // plugin loads it (Bilinear, every copy).
        var sampling = CardSamplingOf(s);
        byte mips = (byte)Math.Clamp(s.TextureMips, 0, 255);
        // Lit by the place's lights only when its material is (Sprite-Lit-Default); the game's particle shaders are unlit.
        byte lit = (byte)(s.Lit ? 1 : 2);
        // No picture, a procedural glow (the snow): worked out at each pixel by the card, as the game's program does.
        var glow = s.Texture == null ? s.Glow : null;
        foreach (var p in _particleScratch)
        {
            if (!(p.A > 0f)) continue;
            var m = ParticleMatrix(layer, p);
            if (!Near(m)) continue;
            m.Append(drift);
            ref var item = ref f.Add();
            if (s.Texture != null) item.Bitmap = s.Texture;
            else item.BuiltIn = PlaceBuiltIn.Solid;   // a flat material: a plain quad of its colour (or the glow worked out over it)
            item.Kind = PlaceItemKind.Particle;
            item.Blend = s.Blend;
            item.Sampling = sampling;
            item.Mips = mips;
            item.Glow = glow;
            item.Lit = lit;
            item.Opacity = opacity;
            // In the game's picture of what the flares leave out (the Default and UI layers) when it gives light: a Multiply
            // particle over black leaves it black.
            item.InFlaresLayer = s.Blend != ParticleBlend.Multiply;
            item.R = Unit(p.R); item.G = Unit(p.G); item.B = Unit(p.B); item.A = Unit(p.A);
            (item.U0, item.V0, item.U1, item.V1) = Cell(s, p.Frame);
            Put(ref item, m);
        }
    }

    // ── Drawn by WPF ────────────────────────────────────────────────────

    /// <summary>
    /// The particles by WPF, at the moment now (or, for the lit mask's capture, at the moment its colours were drawn at, in
    /// black or white: <see cref="GameParticleLayer.Silhouette"/>). Multiply - in the game, what is there times f = 1 - a +
    /// a x picture x colour (a the picture's alpha times the colour's), in linear light - as black over it at opacity
    /// 1 - f^(1/2.2) (<see cref="DarkCell"/>, <see cref="Darkening"/>). WPF blends the screen's bytes and cannot read what is
    /// there, and srgb(lin(d) x f) is d x f^(1/2.2) for every d once the sRGB curve is taken as the 2.2 power: so one black
    /// at that opacity darkens as the card's linear blend does (within a level or two; exact for grey pictures and colours,
    /// the birds' black among them). The blends that give light - over (the rain), added (the snow) - in WPF's form of the
    /// card's (<see cref="WpfForm"/>: it has no additive blend nor a linear one), worked out for each pixel of the picture
    /// (<see cref="LightCell"/>, <see cref="GlowCell"/>). A system whose particles draw nothing of themselves draws no quad;
    /// they are counted all the same.
    /// </summary>
    private void DrawParticles(DrawingContext dc, GameParticleLayer layer)
    {
        bool silhouette = layer.Silhouette != null;
        double at = silhouette && !double.IsNaN(layer.DrawnAt) ? layer.DrawnAt : AmbientStep;
        var s = layer.System;
        GameParticles.At(s, at, layer.Seed, _particleScratch);
        var drift = layer.RenderTransform?.Value ?? Matrix.Identity;
        if (!silhouette)
        {
            layer.Boxes.Clear();
            layer.Quads.Clear();
            var origin = ParticleMatrix(layer, new GameParticle(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 1));
            origin.Append(drift);
            layer.DrawnOrigin = origin.Transform(new Point(0.5, 0.5));
        }
        bool draws = s.DrawsParticles;
        double scale = ParticlePixelScale;
        int drawn = 0, near = 0;
        for (int i = 0; i < _particleScratch.Count; i++)
        {
            var p = _particleScratch[i];
            if (!draws || !(p.A > 0f))
            {
                // Out, but nothing of it drawn (no alpha, or a material that clips all it has): counted where it is, its quad
                // not made.
                if (Near(ParticleCentre(layer, p))) near++;
                continue;
            }
            var m = ParticleMatrix(layer, p);
            if (!Near(m)) continue;
            near++;
            DrawQuad(dc, s, p, m, layer.Silhouette, scale);
            drawn++;
            if (silhouette) continue;
            var onCanvas = m;
            onCanvas.Append(drift);
            var box = new Rect(onCanvas.Transform(new Point(0, 0)), onCanvas.Transform(new Point(1, 1)));
            box.Union(new Rect(onCanvas.Transform(new Point(1, 0)), onCanvas.Transform(new Point(0, 1))));
            layer.Boxes.Add(box);
            layer.Quads.Add(new GameParticleLayer.DrawnQuad(onCanvas, p.Frame, p.A, i, p.Key));
        }
        int trails = 0;
        if (s.Trails != null && DrawTrails && (!silhouette || TrailsGiveLight(s))) trails = DrawTrailsOf(dc, layer, scale);
        // The lit mask's drawing leaves what the drawing of its colours counted.
        if (silhouette) return;
        layer.DrawnCount = drawn;
        layer.OutCount = near;
        layer.TrailCount = trails;
        layer.DrawnAt = at;
    }

    /// <summary>Whether a system's trails give light of their own (the wind's white; not the inside drops', whose program's
    /// lighting is black): what of them the lit mask holds.</summary>
    internal static bool TrailsGiveLight(GameParticleSystem s)
        => s.Trails is { } t && t.Blend != ParticleBlend.Multiply && Math.Max(t.ColourScale.R, Math.Max(t.ColourScale.G, t.ColourScale.B)) > 0;

    /// <summary>
    /// The particles' trails by WPF (Task 9c), as the game's mesh lays them (<see cref="TrailRibbon"/>): each segment's two
    /// triangles - the game's own, (i, i + 2, i + 1) and (i + 1, i + 2, i + 3) - filled with the trail's picture mapped on them
    /// straight (as a card maps a triangle), the copy the card reads at that triangle's size (<see cref="CopyLevel"/>, the
    /// reference formula the card's pixels pick by), in WPF's form of the card's blend at the trail's colour, its dissolve
    /// worked into each texel (<see cref="WpfParticleForm.LightTexels"/>); with no edge softened, as the game draws them (WPF's
    /// aliased edges: a pixel whole or not at all, by its middle). For the lit mask (the layer's <see cref="GameParticleLayer.Silhouette"/>)
    /// the same in white or black. Returns how many trails it drew.
    /// </summary>
    private int DrawTrailsOf(DrawingContext dc, GameParticleLayer layer, double scale)
    {
        var s = layer.System;
        var t = s.Trails!;
        var (ppu, ox, oy) = ParticleOrigin(layer);
        var group = new DrawingGroup();
        RenderOptions.SetEdgeMode(group, EdgeMode.Aliased);
        RenderOptions.SetBitmapScalingMode(group, BitmapScalingMode.Linear);
        int drawn = 0;
        var (l, top, r, b) = DropArea();
        using (var gc = group.Open())
        {
            foreach (var p in _particleScratch)
            {
                if (p.Trail == null || !(p.TrailA > 0f)) continue;
                int n = TrailRibbon.Build(t, p.Trail, ox, oy, ppu, Matrix.Identity, p.TrailWidth, p.TrailR, p.TrailG, p.TrailB, p.TrailA, _ribbonScratch,
                                          TrailsAheadForTests, TrailsUFromTailForTests);
                if (n < 4 || !NearBox(_ribbonScratch, l, top, r, b)) continue;
                DrawRibbon(gc, t, _ribbonScratch, layer.Silhouette, scale);
                drawn++;
            }
        }
        if (drawn > 0)
        {
            group.Freeze();
            dc.DrawDrawing(group);
        }
        return drawn;
    }

    /// <summary>One ribbon by WPF: its segments' triangles, each filled with its trail's picture mapped onto it straight.</summary>
    internal static void DrawRibbon(DrawingContext dc, GameParticleSystem.TrailSettings t, List<TrailRibbon.Vertex> v, bool? silhouette, double scale)
    {
        var picture = t.Texture;
        int pw = picture?.PixelWidth ?? 1, ph = picture?.PixelHeight ?? 1;
        for (int i = 0; i + 3 < v.Count; i += 2)
        {
            var a0 = v[i]; var b0 = v[i + 1]; var a1 = v[i + 2]; var b1 = v[i + 3];
            double du = a1.U - a0.U;
            if (!(du > 1e-12)) continue;
            // The segment's colour: its two ends' (constant along every trail of the game's).
            float cr = (a0.R + a1.R) * 0.5f, cg = (a0.G + a1.G) * 0.5f, cb = (a0.B + a1.B) * 0.5f, ca = (a0.A + a1.A) * 0.5f;
            // Each triangle: the unit square's (u, the picture's y) onto the canvas, straight.
            var first = new Matrix((a1.X - a0.X) / du, (a1.Y - a0.Y) / du, b0.X - a0.X, b0.Y - a0.Y, 0, 0);
            first.OffsetX = a0.X - first.M11 * a0.U; first.OffsetY = a0.Y - first.M12 * a0.U;
            var second = new Matrix((b1.X - b0.X) / du, (b1.Y - b0.Y) / du, b1.X - a1.X, b1.Y - a1.Y, 0, 0);
            second.OffsetX = b1.X - second.M11 * b1.U - second.M21; second.OffsetY = b1.Y - second.M12 * b1.U - second.M22;
            Triangle(dc, t, first, new Point(a0.X, a0.Y), new Point(a1.X, a1.Y), new Point(b0.X, b0.Y), cr, cg, cb, ca, silhouette, scale, pw, ph);
            Triangle(dc, t, second, new Point(b0.X, b0.Y), new Point(a1.X, a1.Y), new Point(b1.X, b1.Y), cr, cg, cb, ca, silhouette, scale, pw, ph);
        }
    }

    private static void Triangle(DrawingContext dc, GameParticleSystem.TrailSettings t, Matrix m, Point p0, Point p1, Point p2,
                                 float r, float g, float b, float a, bool? silhouette, double scale, int pw, int ph)
    {
        var geometry = new StreamGeometry();
        using (var c = geometry.Open())
        {
            c.BeginFigure(p0, true, true);
            c.LineTo(p1, false, false);
            c.LineTo(p2, false, false);
        }
        geometry.Freeze();
        int alpha = (int)Math.Round(Unit(a) * AlphaSteps);
        int level = t.Texture != null ? CopyLevel(m, scale, pw, ph, t.TextureMips) : 0;
        var cell = TrailCell(t, level, alpha, r, g, b, silhouette);
        if (cell == null) return;
        var brush = new ImageBrush(cell) { Viewport = new Rect(0, 0, 1, 1), ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill, Transform = new MatrixTransform(m) };
        brush.Freeze();
        dc.DrawGeometry(brush, null, geometry);
    }

    // A trail's pictures for WPF, by its settings: per copy, alpha (256ths), light (its linear colour in 4096ths) and silhouette.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GameParticleSystem.TrailSettings, Dictionary<long, BitmapSource>> _trailCells = new();

    /// <summary>
    /// A trail's picture (its copy <paramref name="level"/>) as WPF draws the light it gives (<see cref="WpfParticleForm.LightTexels"/>):
    /// its alpha at <paramref name="alpha"/> 256ths of the trail colour's, its light the colour (linear light) times the material's
    /// colour scale, its dissolve worked out at each texel's middle - or that picture's silhouette in white or black.
    /// </summary>
    private static BitmapSource? TrailCell(GameParticleSystem.TrailSettings t, int level, int alpha, float r, float g, float b, bool? silhouette)
    {
        var cells = _trailCells.GetValue(t, _ => new Dictionary<long, BitmapSource>());
        var scale = ScaleOf(t);
        var dissolve = DissolveOf(t);
        int lr = Math.Clamp((int)Math.Round(r * scale.R * 4095), 0, 4095), lg = Math.Clamp((int)Math.Round(g * scale.G * 4095), 0, 4095),
            lb = Math.Clamp((int)Math.Round(b * scale.B * 4095), 0, 4095);
        long key = ((long)Math.Clamp(level, 0, 15) << 54) | ((long)Math.Clamp(alpha, 0, AlphaSteps) << 45) | ((long)lr << 33) | ((long)lg << 21) | ((long)lb << 9)
                   | (silhouette == null ? 0L : silhouette.Value ? 1L : 2L) | (dissolve == null ? 4L : 0L) | (PlainWpfBlendForTests ? 8L : 0L);
        if (cells.TryGetValue(key, out var made)) return made;
        byte[] copy; int w, h;
        if (t.Texture != null) (copy, w, h) = CopyOf(t.Texture, 1, 1, 0, level);
        else { copy = new byte[] { 255, 255, 255, 255 }; w = h = 1; }
        double a = (double)Math.Clamp(alpha, 0, AlphaSteps) / AlphaSteps;
        var px = PlainWpfBlendForTests ? PlainTexels(copy, w, h, a, lr / 4095.0, lg / 4095.0, lb / 4095.0, dissolve)
               : WpfParticleForm.LightTexels(copy, w, h, t.Blend, a, lr / 4095.0, lg / 4095.0, lb / 4095.0, WpfParticleForm.Supersample, dissolve);
        if (silhouette is { } white)
            for (int i = 0; i < px.Length; i += 4) { byte beta = px[i + 3]; px[i] = px[i + 1] = px[i + 2] = white ? beta : (byte)0; }
        int s = WpfParticleForm.Supersample;
        var picture = BitmapSource.Create(w * s, h * s, 96, 96, PixelFormats.Pbgra32, null, px, w * s * 4);
        picture.Freeze();
        return cells[key] = picture;
    }

    /// <summary>The steps of the colour's alpha WPF's pictures of a particle are made at (<see cref="WpfParticleForm.AlphaStep"/>):
    /// 256ths. Sixty-fourths, as the first drawing had them, moved a faint particle over black by 10 to 20 levels.</summary>
    private const int AlphaSteps = 256;

    private double _particleDrawScale = double.NaN;

    /// <summary>The screen's pixels to a canvas unit the particles are drawn at: the view's own (its fit, its zoom, the monitor's
    /// DPI) - what the screen shows and what the processor's look takes - unless a capture of its own size is being drawn
    /// (<see cref="ParticlesDrawnAt"/>). It picks the copy of a picture WPF reads, as the game picks it by the size drawn.</summary>
    internal double ParticlePixelScale
    {
        get
        {
            if (!double.IsNaN(_particleDrawScale)) return _particleDrawScale;
            double sc = _fitScale * _zoom;
            if (!(sc > 0) || double.IsInfinity(sc)) return 1;
            return sc * VisualTreeHelper.GetDpi(this).DpiScaleX;
        }
    }

    /// <summary>The particles drawn again at <paramref name="scale"/> pixels to a canvas unit, until the returned is disposed (a
    /// still of the whole screen, RenderStill): the copies of their pictures that size's.</summary>
    private IDisposable ParticlesDrawnAt(double scale)
    {
        double was = _particleDrawScale;
        _particleDrawScale = scale;
        RedrawParticleLayers();
        return new WhenDone(() =>
        {
            _particleDrawScale = was;
            RedrawParticleLayers();
        });
    }

    private void RedrawParticleLayers()
    {
        if (_ambientLayers.Count == 0 && _weatherLayers.Count == 0 && _effectGameLayers.Count == 0) return;
        foreach (var layer in _ambientLayers) layer.InvalidateVisual();
        foreach (var layer in _weatherLayers) layer.InvalidateVisual();
        foreach (var layer in AllEffectGameLayers) layer.InvalidateVisual();
        _worldLayer.UpdateLayout();
    }

    private sealed class WhenDone : IDisposable
    {
        private Action? _then;
        public WhenDone(Action then) => _then = then;
        public void Dispose()
        {
            var then = _then;
            _then = null;
            then?.Invoke();
        }
    }

    /// <summary>One particle by WPF, its unit square put on the canvas by <paramref name="m"/>: as the place preview draws it, and
    /// as the FX tab's preview does (the same blend, the same cell of the same picture), at <paramref name="scale"/> pixels to a
    /// unit of the canvas it is drawn on (which copy of a picture is read). For the lit mask (<paramref name="silhouette"/> not
    /// null), one that gives light as solid as it is drawn, in black (unlit) or white (lit).</summary>
    internal static void DrawQuad(DrawingContext dc, GameParticleSystem s, in GameParticle p, Matrix m, bool? silhouette = null, double scale = 1)
    {
        var unit = new Rect(0, 0, 1, 1);
        dc.PushTransform(new MatrixTransform(m));
        if (s.Blend == ParticleBlend.Multiply)
        {
            float luma = Unit(0.2126f * Unit(p.R) + 0.7152f * Unit(p.G) + 0.0722f * Unit(p.B));
            if (s.Texture == null) dc.DrawRectangle(Brush(0f, 0f, 0f, (float)Darkening(Unit(p.A), 1, luma)), null, unit);
            // The cell's darkening at the colour's alpha (in sixty-fourths) and luma (in sixteenths).
            else dc.DrawImage(DarkCell(s.Texture, s.TilesX, s.TilesY, p.Frame, (int)Math.Round(Unit(p.A) * 64), (int)Math.Round(luma * 16)), unit);
        }
        else if (PlainWpfBlendForTests) DrawPlain(dc, s, p, unit);
        else
        {
            // The light it gives in WPF's form of the card's blend, at the colour's alpha in 256ths and its own bytes - from the
            // copy of its picture the game reads at the size it is drawn.
            int alpha = (int)Math.Round(Unit(p.A) * AlphaSteps);
            byte r = ToByte(p.R), g = ToByte(p.G), b = ToByte(p.B);
            BitmapSource? cell = null;
            if (s.Texture != null)
            {
                var (cw, ch) = CellSize(s.Texture, s.TilesX, s.TilesY);
                int level = CopyLevel(m, scale, cw, ch, s.TextureMips);
                cell = LightCell(s.Texture, s.TilesX, s.TilesY, p.Frame, level, s.Blend, alpha, r, g, b);
            }
            else if (s.Glow != null) cell = GlowCell(s.Glow, s.Blend, alpha, r, g, b);
            if (cell == null)
            {
                // A flat material: one form for the whole quad.
                var (beta, fr, fg, fb) = WpfForm(s.Blend, (double)alpha / AlphaSteps, WpfParticleForm.LinearBytes[r], WpfParticleForm.LinearBytes[g], WpfParticleForm.LinearBytes[b]);
                if (beta > 0)
                {
                    var brush = silhouette is { } whiteOne ? Brush(whiteOne ? 1f : 0f, whiteOne ? 1f : 0f, whiteOne ? 1f : 0f, (float)beta)
                                                           : Brush((float)(fr / beta), (float)(fg / beta), (float)(fb / beta), (float)beta);
                    dc.DrawRectangle(brush, null, unit);
                }
            }
            else if (silhouette is { } white)
            {
                dc.PushOpacityMask(new ImageBrush(cell) { Viewport = unit, ViewportUnits = BrushMappingMode.Absolute });
                dc.DrawRectangle(white ? Brushes.White : Brushes.Black, null, unit);
                dc.Pop();
            }
            else dc.DrawImage(cell, unit);
        }
        dc.Pop();
    }

    /// <summary>A trail's picture in WPF's own over (<see cref="PlainWpfBlendForTests"/>): its colour's bytes at its alpha, no linear
    /// light - the control of the test that holds the trails to the card.</summary>
    private static byte[] PlainTexels(byte[] copy, int w, int h, double alpha, double lightR, double lightG, double lightB, GameParticleSystem.TrailDissolve? dissolve)
    {
        var px = new byte[w * h * 4];
        byte B(double v) => (byte)Math.Clamp((int)Math.Round(v * 255), 0, 255);
        double cr = WpfParticleForm.Srgb(lightR), cg = WpfParticleForm.Srgb(lightG), cb = WpfParticleForm.Srgb(lightB);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                double a = copy[i + 3] / 255.0 * alpha;
                if (dissolve != null) a = dissolve.Alpha((x + 0.5) / w, 1 - (y + 0.5) / h, a);
                px[i] = B(cb * a); px[i + 1] = B(cg * a); px[i + 2] = B(cr * a); px[i + 3] = B(a);
            }
        return px;
    }

    /// <summary>WPF's own over at the particle's alpha (Task 3's drawing): <see cref="PlainWpfBlendForTests"/>.</summary>
    private static void DrawPlain(DrawingContext dc, GameParticleSystem s, in GameParticle p, Rect unit)
    {
        if (s.Texture == null) dc.DrawRectangle(Brush(p.R, p.G, p.B, p.A), null, unit);
        else
        {
            dc.PushOpacityMask(new ImageBrush(CellOf(s.Texture, s.TilesX, s.TilesY, p.Frame)) { Viewport = unit, ViewportUnits = BrushMappingMode.Absolute });
            dc.DrawRectangle(Brush(p.R, p.G, p.B, p.A), null, unit);
            dc.Pop();
        }
    }

    private static byte ToByte(float v) => (byte)Math.Clamp((int)Math.Round(Unit(v) * 255f), 0, 255);

    /// <summary>A sheet's cell's size in texels.</summary>
    private static (int W, int H) CellSize(BitmapSource sheet, int tilesX, int tilesY)
        => (Math.Max(1, sheet.PixelWidth / Math.Max(1, tilesX)), Math.Max(1, sheet.PixelHeight / Math.Max(1, tilesY)));

    // A cell's copies, premultiplied BGRA (each made once, from the one before).
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BitmapSource, Dictionary<int, (byte[] Px, int W, int H)>> _copies = new();

    /// <summary>
    /// A sheet's cell's copy <paramref name="level"/> (0 the cell itself), premultiplied BGRA: each copy half the one before each
    /// way (never under a texel), each texel the mean of the two by two it covers rounded to a byte - as the card makes its copies
    /// (GpuPlaceScene.Keep's GenerateMips) and the game's are made (a box filter, Unity's default).
    /// </summary>
    private static (byte[] Px, int W, int H) CopyOf(BitmapSource sheet, int tilesX, int tilesY, int frame, int level)
    {
        var copies = _copies.GetValue(sheet, _ => new Dictionary<int, (byte[], int, int)>());
        int key = (Math.Max(0, frame) << 5) | Math.Clamp(level, 0, 31);
        if (copies.TryGetValue(key, out var made)) return made;
        (byte[] Px, int W, int H) copy;
        if (level <= 0)
        {
            var pbgra = new FormatConvertedBitmap(CellOf(sheet, tilesX, tilesY, frame), PixelFormats.Pbgra32, null, 0);
            int w = pbgra.PixelWidth, h = pbgra.PixelHeight;
            var px = new byte[w * h * 4];
            pbgra.CopyPixels(px, w * 4, 0);
            copy = (px, w, h);
        }
        else
        {
            var (src, sw, sh) = CopyOf(sheet, tilesX, tilesY, frame, level - 1);
            copy = WpfParticleForm.HalfCopy(src, sw, sh);
        }
        return copies[key] = copy;
    }

    // The light cells: a picture's cell (one of its copies) in WPF's form of a blend, at a colour's alpha and bytes (frozen; made
    // once each).
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BitmapSource, Dictionary<long, BitmapSource>> _lightCells = new();

    private static long LightKey(int frame, int level, ParticleBlend blend, int alpha, byte r, byte g, byte b)
        => ((long)Math.Clamp(frame, 0, 0xFFFF) << 38) | ((long)Math.Clamp(level, 0, 15) << 34) | ((long)(blend == ParticleBlend.Additive ? 1 : 0) << 33)
           | ((long)Math.Clamp(alpha, 0, AlphaSteps) << 24) | ((long)r << 16) | ((long)g << 8) | b;

    /// <summary>
    /// A sheet's cell - its copy <paramref name="level"/> (<see cref="CopyOf"/>) - as WPF draws the light it gives at a colour of
    /// alpha <paramref name="alpha"/> / 256 and bytes <paramref name="r"/>.. (<see cref="WpfParticleForm.LightTexels"/>: finer than
    /// the copy by <see cref="WpfParticleForm.Supersample"/>, each texel the form for the copy read between its texels there).
    /// </summary>
    private static BitmapSource LightCell(BitmapSource sheet, int tilesX, int tilesY, int frame, int level, ParticleBlend blend, int alpha, byte r, byte g, byte b)
    {
        var cells = _lightCells.GetValue(sheet, _ => new Dictionary<long, BitmapSource>());
        long key = LightKey(frame, level, blend, alpha, r, g, b);
        if (cells.TryGetValue(key, out var made)) return made;
        var (copy, w, h) = CopyOf(sheet, tilesX, tilesY, frame, level);
        double a = (double)Math.Clamp(alpha, 0, AlphaSteps) / AlphaSteps;
        int s = WpfParticleForm.Supersample;
        var px = WpfParticleForm.LightTexels(copy, w, h, blend, a, WpfParticleForm.LinearBytes[r], WpfParticleForm.LinearBytes[g], WpfParticleForm.LinearBytes[b], s);
        var light = BitmapSource.Create(w * s, h * s, 96, 96, PixelFormats.Pbgra32, null, px, w * s * 4);
        light.Freeze();
        return cells[key] = light;
    }

    /// <summary>How many pixels across WPF's picture of a glow is: finer than any flake is drawn.</summary>
    private const int GlowCellSize = 64;

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GameParticleSystem.GlowSettings, Dictionary<long, BitmapSource>> _glowCells = new();

    /// <summary>
    /// The procedural glow (the snow's: <see cref="GameParticleSystem.GlowSettings"/>, the game's own program's numbers) as a
    /// picture for WPF, at a colour of alpha <paramref name="alpha"/> / 256 and bytes <paramref name="r"/>..: each pixel the glow's
    /// alpha at its middle (the colour's alpha within it, as the program has it) in WPF's form of the blend, for the colour's light
    /// times the glow's HDR multiplier.
    /// </summary>
    private static BitmapSource GlowCell(GameParticleSystem.GlowSettings glow, ParticleBlend blend, int alpha, byte r, byte g, byte b)
    {
        var cells = _glowCells.GetValue(glow, _ => new Dictionary<long, BitmapSource>());
        long key = LightKey(0, 0, blend, alpha, r, g, b);
        if (cells.TryGetValue(key, out var made)) return made;
        const int n = GlowCellSize;
        double a = (double)Math.Clamp(alpha, 0, AlphaSteps) / AlphaSteps;
        var px = WpfParticleForm.GlowTexels(glow, blend, a, WpfParticleForm.LinearBytes[r], WpfParticleForm.LinearBytes[g], WpfParticleForm.LinearBytes[b], n);
        var picture = BitmapSource.Create(n, n, 96, 96, PixelFormats.Pbgra32, null, px, n * 4);
        picture.Freeze();
        return cells[key] = picture;
    }

    private static SolidColorBrush Brush(float r, float g, float b, float a)
    {
        static byte B(float v) => (byte)Math.Clamp((int)Math.Round(Unit(v) * 255f), 0, 255);
        var brush = new SolidColorBrush(Color.FromArgb(B(a), B(r), B(g), B(b)));
        brush.Freeze();
        return brush;
    }

    // A picture's cells and their darkenings, made once each (frozen; the interface's thread alone draws with them).
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BitmapSource, Dictionary<int, BitmapSource>> _cells = new();

    private static Dictionary<int, BitmapSource> CellsOf(BitmapSource sheet)
        => _cells.GetValue(sheet, _ => new Dictionary<int, BitmapSource>());

    /// <summary>A sheet's cell, as a picture of its own.</summary>
    private static BitmapSource CellOf(BitmapSource sheet, int tilesX, int tilesY, int frame)
    {
        var cells = CellsOf(sheet);
        int key = -1 - Math.Max(0, frame);
        if (cells.TryGetValue(key, out var made)) return made;
        int tx = Math.Max(1, tilesX), ty = Math.Max(1, tilesY);
        int at = Math.Clamp(frame, 0, tx * ty - 1), col = at % tx, row = at / tx;
        int cw = sheet.PixelWidth / tx, ch = sheet.PixelHeight / ty;
        BitmapSource cell = tx == 1 && ty == 1 ? sheet : new CroppedBitmap(sheet, new Int32Rect(col * cw, row * ch, cw, ch));
        if (!cell.IsFrozen) cell.Freeze();
        return cells[key] = cell;
    }

    /// <summary>The sRGB curve, from the screen's bytes (0..1) to linear light.</summary>
    private static double Linear(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);

    /// <summary>
    /// The opacity of the black that darkens as Multiply does in linear light: 1 - f^(1/2.2), f = 1 - a + a x picture x
    /// colour, a = <paramref name="pictureAlpha"/> x <paramref name="alpha"/>, picture and colour their lumas (the screen's
    /// bytes) taken to linear - see <see cref="DrawParticles"/>.
    /// </summary>
    private static double Darkening(double alpha, double pictureAlpha, double colourLuma, double pictureLuma = 1)
    {
        double a = Math.Clamp(alpha * pictureAlpha, 0, 1);
        double f = 1 - a + a * Linear(Math.Clamp(pictureLuma, 0, 1)) * Linear(Math.Clamp(colourLuma, 0, 1));
        return 1 - Math.Pow(Math.Max(0, f), 1 / 2.2);
    }

    /// <summary>
    /// A cell as the darkening Multiply makes of it at a colour of alpha <paramref name="sixtyFourths"/> / 64 and luma
    /// <paramref name="sixteenths"/> / 16: black, each pixel at <see cref="Darkening"/>'s opacity for its own alpha and
    /// luma (exact where picture and colour are grey, the birds' black among them).
    /// </summary>
    private static BitmapSource DarkCell(BitmapSource sheet, int tilesX, int tilesY, int frame, int sixtyFourths, int sixteenths)
    {
        var cells = CellsOf(sheet);
        int alphaLevel = Math.Clamp(sixtyFourths, 0, 64), lumaLevel = Math.Clamp(sixteenths, 0, 16);
        int key = (Math.Max(0, frame) << 12) | (alphaLevel << 5) | lumaLevel;
        if (cells.TryGetValue(key, out var made)) return made;
        var cell = CellOf(sheet, tilesX, tilesY, frame);
        var pbgra = new FormatConvertedBitmap(cell, PixelFormats.Pbgra32, null, 0);
        int w = pbgra.PixelWidth, h = pbgra.PixelHeight;
        var px = new byte[w * h * 4];
        pbgra.CopyPixels(px, w * 4, 0);
        double alpha = alphaLevel / 64.0, tint = lumaLevel / 16.0;
        for (int i = 0; i < px.Length; i += 4)
        {
            int a = px[i + 3];
            double luma = a > 0 ? Math.Min(1, (0.0722 * px[i] + 0.7152 * px[i + 1] + 0.2126 * px[i + 2]) / a) : 0;
            px[i] = px[i + 1] = px[i + 2] = 0;
            px[i + 3] = (byte)Math.Clamp((int)Math.Round(255 * Darkening(alpha, a / 255.0, tint, luma)), 0, 255);
        }
        var dark = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, px, w * 4);
        dark.Freeze();
        return cells[key] = dark;
    }

    // ── For tests ───────────────────────────────────────────────────────

    /// <summary>Whether the last look's scene was put as a list (DescribeScene) - for tests. When it cannot be, the look
    /// is worked out from captures alone, and a still place is not found still.</summary>
    internal bool LookDescribed { get; private set; }

    private int _lookMultiply, _lookAdditive, _lookOver;

    /// <summary>How many particles of the blend the last look's frame held - for tests.</summary>
    internal int LookItemsOf(ParticleBlend blend) => blend switch
    {
        ParticleBlend.Multiply => _lookMultiply,
        ParticleBlend.Additive => _lookAdditive,
        _ => _lookOver,
    };

    /// <summary>The look worked out from <paramref name="f"/>, described or not: noted for tests.</summary>
    private void NoteLookFrame(PlaceFrame f, bool described)
    {
        LookDescribed = described;
        _lookMultiply = _lookAdditive = _lookOver = 0;
        if (!described) return;
        for (int i = 0; i < f.Count; i++)
        {
            ref readonly var item = ref f.Items[i];
            if (item.Kind != PlaceItemKind.Particle) continue;
            if (item.Blend == ParticleBlend.Multiply) _lookMultiply++;
            else if (item.Blend == ParticleBlend.Additive) _lookAdditive++;
            else _lookOver++;
        }
    }

    /// <summary>The part of the canvas the look on screen shows - for tests, which find a canvas point in its picture.</summary>
    internal Rect LookViewRect => _lookViewRect;

    /// <summary>Whether a look is being worked out now - for tests, which wait for it to be in before asking for another.</summary>
    internal bool LookBusy => _lookInFlight;

    /// <summary>The scene as DescribeScene puts it now, or null when it cannot - for tests.</summary>
    internal PlaceFrame? DescribeNowForTests(bool forCard = false)
    {
        FlushRebuild();
        var f = new PlaceFrame();
        return DescribeScene(f, forCard) ? f : null;
    }
}
