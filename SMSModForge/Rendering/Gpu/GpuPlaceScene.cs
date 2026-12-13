using System;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace SMSModForge.Rendering.Gpu;

/// <summary>What a picture of the place's scene is drawn as.</summary>
internal enum PlaceItemKind : byte
{
    /// <summary>The picture itself.</summary>
    Picture,
    /// <summary>Its alpha filled with a colour (a tint, a shadow's disc, a marker's line).</summary>
    Tint,
    /// <summary>One of a particle system's particles: its cell of the picture (<see cref="PlaceItem.U0"/>...) times its
    /// colour, blended as its material blends (<see cref="PlaceItem.Blend"/>), in linear light. Lit by the place's lights
    /// only when its material is lit (<see cref="PlaceItem.Lit"/> 1): the light an unlit one gives is kept apart from
    /// what the lights light (GpuPlaceScene's unlit light) and added back after them, as the game draws an unlit material
    /// over what its lights have lit; what it covers keeps its own light.</summary>
    Particle,
    /// <summary>A particle's trail (Task 9c): the ribbon the game's mesh is, the frame's <see cref="PlaceFrame.Ribbons"/> from
    /// <see cref="PlaceItem.RibbonStart"/> (<see cref="PlaceItem.RibbonCount"/> vertices, a strip) - its picture along it, each
    /// vertex's colour (linear light) times the item's colour (<see cref="PlaceItem.R"/>..: the trail material's colour scale), its
    /// dissolve (<see cref="PlaceItem.Dissolve"/>) - blended as a particle is. Drawn with no softened edge, as the game draws it.</summary>
    Ribbon,
}

/// <summary>How a picture is read where it is drawn smaller or larger than it is.</summary>
internal enum PlaceSampling : byte
{
    /// <summary>The nearest texel (WPF's NearestNeighbor: the level's art, its objects).</summary>
    Nearest,
    /// <summary>Between its four nearest (WPF's default).</summary>
    Linear,
    /// <summary>Between four of its smaller copies (WPF's HighQuality: an NPC's pose).</summary>
    Smooth,
    /// <summary>The nearest texel of the picture itself, never a smaller copy, however small it is drawn: as the game reads the
    /// seagulls' picture (Point filtering, no smaller copies - read from the game, S31, after 1.10.1).</summary>
    Full,
    /// <summary>As the game reads one of its particle pictures that has smaller copies with Bilinear filtering (the weather's:
    /// read from the game, Task 7): between the four nearest texels of the copy nearest the size it is drawn at (the copies
    /// themselves not blended), never past the last copy the game has (<see cref="PlaceItem.Mips"/>).</summary>
    GameBilinear,
    /// <summary>As <see cref="GameBilinear"/>, with Trilinear filtering: between the two nearest copies as well.</summary>
    GameTrilinear,
    /// <summary>As <see cref="GameBilinear"/>, with Point filtering: the nearest texel of the nearest copy.</summary>
    GamePoint,
}

/// <summary>A picture the card keeps itself, made here: a disc (a shadow, a marker's drop) or a plain fill.</summary>
internal enum PlaceBuiltIn : byte { None, Disc, Solid }

/// <summary>A shader's picture, drawn on the card and left there: where the scene reads it from, once drawn.</summary>
internal sealed class PlaceCardPicture
{
    /// <summary>Its bytes on the card (premultiplied BGRA, rows from the top) and their size, after
    /// <see cref="PlaceFrame.DrawFirst"/> has run; null when it could not be drawn.</summary>
    public Func<(ID3D11ShaderResourceView? Bytes, int W, int H)> Drawn = () => (null, 0, 0);
}

/// <summary>
/// One thing the place's world layer draws, as the card is to draw it: the
/// picture, where its unit square lands on the canvas (the game's 1920x1080
/// screen), how it is read and blended.
/// </summary>
internal struct PlaceItem
{
    /// <summary>A still picture (frozen: read on any thread).</summary>
    public BitmapSource? Bitmap;
    /// <summary>A picture's premultiplied BGRA, taken on the interface's thread (one that is not frozen).</summary>
    public byte[]? Pixels;
    public int PixelsW, PixelsH;
    /// <summary>A shader's picture, on the card.</summary>
    public PlaceCardPicture? OnCard;
    public PlaceBuiltIn BuiltIn;
    /// <summary>Canvas point = (u, v) through this: x = M11 u + M21 v + OffsetX, y = M12 u + M22 v + OffsetY.</summary>
    public double M11, M12, M21, M22, OffsetX, OffsetY;
    public float Opacity;
    public PlaceItemKind Kind;
    public PlaceSampling Sampling;
    /// <summary>In the lit mask: 0 not drawn, 1 lit, 2 drawn with the unlit material.</summary>
    public byte Lit;
    /// <summary>A tint's colour (the screen's bytes over 255, straight) and alpha; a particle's colour.</summary>
    public float R, G, B, A;
    /// <summary>How a particle is blended with what is there (<see cref="PlaceItemKind.Particle"/>; Alpha for anything else).</summary>
    public ParticleBlend Blend;
    /// <summary>The part of the picture drawn, from its top left: the whole of it, or a sheet's cell.</summary>
    public float U0, V0, U1 = 1f, V1 = 1f;
    /// <summary>How many copies of a particle's picture the game has, itself included (the <see cref="PlaceSampling.GameBilinear"/>
    /// kinds read none smaller than the last of them); 0 for as many as there are.</summary>
    public byte Mips;
    /// <summary>A particle whose material draws no picture but works its own out across the quad (the snow's Cartoon FX
    /// "Particle Procedural Glow"): the glow's numbers, worked out at each pixel's middle as the game's program does. Null
    /// for any other.</summary>
    public GameParticleSystem.GlowSettings? Glow;
    /// <summary>A ribbon's vertices in <see cref="PlaceFrame.Ribbons"/> (<see cref="PlaceItemKind.Ribbon"/>).</summary>
    public int RibbonStart, RibbonCount;
    /// <summary>A ribbon's dissolve (the inside drops' trail material's), null for none.</summary>
    public GameParticleSystem.TrailDissolve? Dissolve;
    /// <summary>In the game's picture of the Default and UI layers the flares leave out (Beautify's _AFSourceDepth): a particle
    /// or a trail of the game's.</summary>
    public bool InFlaresLayer;

    public PlaceItem() { }

    /// <summary>
    /// How many texels of a picture <paramref name="texW"/> x <paramref name="texH"/> one pixel steps over, as a log2 (the copy's
    /// level of detail), for a quad whose unit square lands on the pixels through x = a u + b v, y = c u + d v: the larger of a
    /// step along the screen's x and one along its y (the reference formula; GPUs approximate it each their own way - the card's
    /// read a streak 2.7 pixels wide from the copy past WPF's, fix round 1 - so the card and WPF both pick by this). A quad's
    /// mapping is straight, so it is the same all over it.
    /// </summary>
    public static double CopyLod(double a, double b, double c, double d, int texW, int texH)
    {
        double det = a * d - b * c;
        if (Math.Abs(det) < 1e-12) return 32;
        double dudx = d / det, dudy = -b / det, dvdx = -c / det, dvdy = a / det;
        double alongX = Math.Sqrt(texW * dudx * (texW * dudx) + texH * dvdx * (texH * dvdx));
        double alongY = Math.Sqrt(texW * dudy * (texW * dudy) + texH * dvdy * (texH * dvdy));
        return Math.Log2(Math.Max(1e-9, Math.Max(alongX, alongY)));
    }

    /// <summary>The copy a point read between copies (mip point) takes at <paramref name="lod"/>: the nearest, never past the last
    /// of <paramref name="mips"/>.</summary>
    public static int CopyAt(double lod, int mips) => mips <= 1 ? 0 : Math.Clamp((int)Math.Floor(lod + 0.5), 0, mips - 1);

    public readonly bool SameAs(in PlaceItem o)
        => ReferenceEquals(Bitmap, o.Bitmap) && ReferenceEquals(Pixels, o.Pixels) && ReferenceEquals(OnCard, o.OnCard) && BuiltIn == o.BuiltIn
           && M11 == o.M11 && M12 == o.M12 && M21 == o.M21 && M22 == o.M22 && OffsetX == o.OffsetX && OffsetY == o.OffsetY
           && Opacity == o.Opacity && Kind == o.Kind && Sampling == o.Sampling && Lit == o.Lit
           && R == o.R && G == o.G && B == o.B && A == o.A
           && Blend == o.Blend && U0 == o.U0 && V0 == o.V0 && U1 == o.U1 && V1 == o.V1
           && Mips == o.Mips && ReferenceEquals(Glow, o.Glow)
           && RibbonStart == o.RibbonStart && RibbonCount == o.RibbonCount && ReferenceEquals(Dissolve, o.Dissolve) && InFlaresLayer == o.InFlaresLayer;
}

/// <summary>
/// A frame of the place preview for the card: the scene's pictures in their
/// order, the part of the canvas the view shows and at how many pixels, and
/// what of the game's look goes over it. Two frames that are
/// <see cref="SameAs"/> draw the same picture - which is how a still place is
/// known to be still, without drawing it.
/// </summary>
internal sealed class PlaceFrame
{
    public PlaceItem[] Items = new PlaceItem[64];
    public int Count;
    /// <summary>The shaders' pictures, drawn on the card before the scene reads them.</summary>
    public readonly List<Action> DrawFirst = new();
    /// <summary>What changes the pictures though the list stays the same: the shaders' clock.</summary>
    public long Stamp;
    public double ViewX, ViewY, ViewW, ViewH;
    public int Vw, Vh;
    public double CanvasW, CanvasH;
    /// <summary>Something in the scene is drawn with the unlit material: the lit mask is read.</summary>
    public bool Masked;
    public PlaceLights? Lights;
    public BackdropRender.PostParts Parts;
    public BackdropScene? Scene;
    /// <summary>The NPCs' wet drops (WetDrops): blended over the lit place, before the look.</summary>
    public WetDrops.Drop[] Drops = new WetDrops.Drop[16];
    public int DropCount;
    /// <summary>The trails' ribbons' vertices (<see cref="PlaceItemKind.Ribbon"/>), <see cref="RibbonStride"/> floats each: where on
    /// the canvas (x, y), the picture's point (u, y from its top), the colour (linear light, straight) and alpha.</summary>
    public float[] Ribbons = new float[RibbonStride * 256];
    public int RibbonVertices;
    public const int RibbonStride = 8;

    public void Clear()
    {
        Array.Clear(Items, 0, Count);
        Count = 0;
        DrawFirst.Clear();
        Stamp = 0;
        Masked = false;
        Lights = null;
        Scene = null;
        DropCount = 0;
        RibbonVertices = 0;
    }

    /// <summary>A ribbon's vertices at the end of <see cref="Ribbons"/>: where they start.</summary>
    public int AddRibbon(System.Collections.Generic.List<TrailRibbon.Vertex> vertices)
    {
        int start = RibbonVertices;
        int need = (start + vertices.Count) * RibbonStride;
        if (need > Ribbons.Length) Array.Resize(ref Ribbons, Math.Max(need, Ribbons.Length * 2));
        int o = start * RibbonStride;
        foreach (var v in vertices)
        {
            Ribbons[o] = (float)v.X; Ribbons[o + 1] = (float)v.Y; Ribbons[o + 2] = (float)v.U; Ribbons[o + 3] = (float)v.PictureY;
            Ribbons[o + 4] = v.R; Ribbons[o + 5] = v.G; Ribbons[o + 6] = v.B; Ribbons[o + 7] = v.A;
            o += RibbonStride;
        }
        RibbonVertices = start + vertices.Count;
        return start;
    }

    /// <summary>A new item at the end, as <c>new PlaceItem()</c> makes one (the whole picture, blended over).</summary>
    public ref PlaceItem Add()
    {
        if (Count == Items.Length) Array.Resize(ref Items, Items.Length * 2);
        Items[Count] = new PlaceItem();
        return ref Items[Count++];
    }

    public void AddDrop(in WetDrops.Drop d)
    {
        if (DropCount == Drops.Length) Array.Resize(ref Drops, Drops.Length * 2);
        Drops[DropCount++] = d;
    }

    /// <summary>The drops, as the processor's passes take them (a copy: the frame is used again).</summary>
    public WetDrops.Over? DropsOver(double canvasW, double canvasH)
    {
        var mips = WetDrops.Texture;
        if (DropCount == 0 || mips == null) return null;
        var copy = new WetDrops.Drop[DropCount];
        Array.Copy(Drops, copy, DropCount);
        return new WetDrops.Over(copy, DropCount, mips, canvasW, canvasH);
    }

    /// <param name="butStamp">Whatever the shaders' clock says.</param>
    public bool SameAs(PlaceFrame o, bool butStamp = false)
    {
        if (Count != o.Count || (!butStamp && Stamp != o.Stamp) || Vw != o.Vw || Vh != o.Vh || ViewX != o.ViewX || ViewY != o.ViewY || ViewW != o.ViewW || ViewH != o.ViewH
            || CanvasW != o.CanvasW || CanvasH != o.CanvasH || Masked != o.Masked || !ReferenceEquals(Lights, o.Lights) || Parts != o.Parts
            || !ReferenceEquals(Scene, o.Scene) || DropCount != o.DropCount || RibbonVertices != o.RibbonVertices) return false;
        for (int i = 0; i < Count; i++)
            if (!Items[i].SameAs(o.Items[i])) return false;
        if (!Ribbons.AsSpan(0, RibbonVertices * RibbonStride).SequenceEqual(o.Ribbons.AsSpan(0, RibbonVertices * RibbonStride))) return false;
        for (int i = 0; i < DropCount; i++)
        {
            ref readonly var a = ref Drops[i];
            ref readonly var b = ref o.Drops[i];
            if (a.X != b.X || a.Y != b.Y || a.W != b.W || a.H != b.H || a.Alpha != b.Alpha) return false;
        }
        return true;
    }
}

/// <summary>
/// The place preview's scene drawn by the graphics card (1.10.0, the author:
/// "The Places preview is very laggy with all checkboxes enabled on ultra, even
/// though it's barely using my PC's resources at all"). Until then the look
/// over a place took the scene from WPF's software renderer on the interface's
/// thread - two to four pictures of the whole world layer a frame, ten
/// milliseconds and more each time - decoded and lit it on the processor, and
/// only then handed it to the card: thirty looks a second in a small view,
/// with the interface's thread held for a third of every frame.
/// <para/>
/// Here the card draws the scene itself: every picture of the world layer as
/// WPF draws it (premultiplied, in the screen's own bytes, in the scene's
/// order - Programs/PlaceScene.hlsl), at the view's pixels and, for the bloom,
/// the whole screen at the game's size; into the camera's format and through
/// the place's lights (Programs/PlaceLit.hlsl, <see cref="PlaceLights"/>
/// operation for operation); then the game's look as before
/// (<see cref="GpuPost"/>). The shaders' pictures are read where the card drew
/// them. One readback, of the view's bytes.
/// <para/>
/// The processor's way (PlacePreview.RenderStill, GamePost.LookOverView) stays
/// the reference - it is what the in-game suite holds to the game - and the
/// fallback; GpuPlaceSceneTests holds this to it.
/// </summary>
internal sealed class GpuPlaceScene : IDisposable
{
    private const Format Bytes = Format.B8G8R8A8_UNorm;
    private const int ScreenW = PlaceLights.ScreenW, ScreenH = PlaceLights.ScreenH;

    private readonly GpuDevice _gpu;
    private readonly ID3D11VertexShader _vertex;
    private readonly ID3D11PixelShader _pixel;
    private readonly ID3D11ComputeShader _lit;
    private readonly ID3D11BlendState _over, _overUnlit, _added, _multiplied;
    private readonly ID3D11RasterizerState _raster;
    private readonly ID3D11SamplerState _nearest, _linear, _smooth, _copyBetweenFour, _copyNearest;
    private readonly GpuConstants _itemCb, _litCb;

    /// <summary>What the scene is drawn into: its colour and its lit mask. The colour is the screen's bytes, written two
    /// ways: as they are (<see cref="ColourTarget"/>, every picture as WPF draws it) and through an sRGB view
    /// (<see cref="LinearTarget"/>, the game's particles: what is there read in linear light, blended and written back,
    /// as the game's URP blends). Beside them, while unlit particles add light of their own (<see cref="HasUnlit"/>), that
    /// light, in linear light (<see cref="Unlit"/>): what each adds, less what is drawn over it covers - the part of the
    /// colour the place's lights are not to touch (PlaceLit takes it out before them and puts it back after).</summary>
    private sealed class Canvas : IDisposable
    {
        public ID3D11Texture2D Colour = null!, Lit = null!;
        public ID3D11RenderTargetView ColourTarget = null!, LinearTarget = null!, LitTarget = null!;
        public ID3D11ShaderResourceView ColourRead = null!, LitRead = null!;
        /// <summary>Made the first time a frame has unlit light to keep (the weather on): none for a place without it.</summary>
        public ID3D11Texture2D? Unlit;
        public ID3D11RenderTargetView? UnlitTarget;
        public ID3D11ShaderResourceView? UnlitRead;
        public int W, H;
        /// <summary>The scene last drawn into it has unlit particles that add light (the unlit light was drawn).</summary>
        public bool HasUnlit;
        public void Dispose()
        {
            ColourTarget.Dispose(); LinearTarget.Dispose(); LitTarget.Dispose(); UnlitTarget?.Dispose();
            ColourRead.Dispose(); LitRead.Dispose(); UnlitRead?.Dispose();
            Colour.Dispose(); Lit.Dispose(); Unlit?.Dispose();
        }
    }

    private Canvas? _view, _screen;
    private GpuTexture? _viewLit, _screenLit;

    /// <summary>A picture on the card, with its smaller copies.</summary>
    private sealed class Held : IDisposable
    {
        public ID3D11Texture2D Texture = null!;
        public ID3D11ShaderResourceView Read = null!;
        public long UsedAt;
        public void Dispose() { Read.Dispose(); Texture.Dispose(); }
    }

    private readonly Dictionary<object, Held> _pictures = new(ReferenceEqualityComparer.Instance);
    private Held? _disc, _solid;
    private long _frame;

    // The lights' tables: the lookups once, the rest for the lights last drawn with.
    private GpuTexture? _look, _angle, _falloff;
    private float[]? _falloffOf;
    private ID3D11Buffer? _decode, _texels, _rows, _glows;
    private ID3D11ShaderResourceView? _decodeRead, _texelsRead, _rowsRead, _glowsRead;
    private float[]? _decodeOf;
    private PlaceLights? _lightsOf;
    private int _lightRows;

    private GpuPlaceScene(GpuDevice gpu)
    {
        _gpu = gpu;
        string scene = GpuPrograms.Source("PlaceScene");
        _vertex = gpu.Vertex(scene, "Vertex", "PlaceScene");
        _pixel = gpu.Pixel(scene, "Pixel", "PlaceScene");
        _lit = gpu.Kernel(GpuPrograms.Source("PlaceLit"), "Lit", "PlaceLit");
        // Premultiplied over what is there, as WPF blends - the lit mask and the unlit light too: what a picture covers of
        // the unlit light goes (the program gives it nothing of its own there).
        _over = gpu.Device.CreateBlendState(new BlendDescription(Blend.One, Blend.InverseSourceAlpha, Blend.One, Blend.InverseSourceAlpha));
        // A particle's material (PlaceItemKind.Particle): over what is there, its colour added to it, or what is there
        // multiplied by the factor the program works out (Mobile/Particles/Multiply's "Blend Zero SrcColor"). The unlit light
        // (Canvas.Unlit) goes the same way as the colour - an unlit particle's own light in it, what it covers of the light
        // there gone - and the lit mask keeps what is there for all but a lit particle drawn over (_over): what it changes
        // keeps the light it had.
        static RenderTargetBlendDescription Target(Blend source, Blend destination, Blend sourceAlpha, Blend destinationAlpha) => new()
        {
            BlendEnable = true,
            SourceBlend = source, DestinationBlend = destination, BlendOperation = BlendOperation.Add,
            SourceBlendAlpha = sourceAlpha, DestinationBlendAlpha = destinationAlpha, BlendOperationAlpha = BlendOperation.Add,
            RenderTargetWriteMask = ColorWriteEnable.All,
        };
        var kept = Target(Blend.Zero, Blend.One, Blend.Zero, Blend.One);
        var overUnlit = new BlendDescription { IndependentBlendEnable = true };
        overUnlit.RenderTarget[0] = Target(Blend.One, Blend.InverseSourceAlpha, Blend.One, Blend.InverseSourceAlpha);
        overUnlit.RenderTarget[1] = kept;
        overUnlit.RenderTarget[2] = Target(Blend.One, Blend.InverseSourceAlpha, Blend.Zero, Blend.One);
        _overUnlit = gpu.Device.CreateBlendState(overUnlit);
        var added = new BlendDescription { IndependentBlendEnable = true };
        added.RenderTarget[0] = Target(Blend.One, Blend.One, Blend.One, Blend.InverseSourceAlpha);
        added.RenderTarget[1] = kept;
        added.RenderTarget[2] = Target(Blend.One, Blend.One, Blend.Zero, Blend.One);
        _added = gpu.Device.CreateBlendState(added);
        var multiplied = new BlendDescription { IndependentBlendEnable = true };
        multiplied.RenderTarget[0] = Target(Blend.Zero, Blend.SourceColor, Blend.Zero, Blend.One);
        multiplied.RenderTarget[1] = kept;
        multiplied.RenderTarget[2] = Target(Blend.Zero, Blend.SourceColor, Blend.Zero, Blend.One);
        _multiplied = gpu.Device.CreateBlendState(multiplied);
        _raster = gpu.Device.CreateRasterizerState(RasterizerDescription.CullNone);
        _nearest = gpu.Device.CreateSamplerState(new SamplerDescription(Filter.MinMagMipPoint, TextureAddressMode.Clamp, TextureAddressMode.Clamp, TextureAddressMode.Clamp,
                                                                        0f, 1, ComparisonFunction.Never, 0f, 0f));
        _linear = gpu.Device.CreateSamplerState(new SamplerDescription(Filter.MinMagLinearMipPoint, TextureAddressMode.Clamp, TextureAddressMode.Clamp, TextureAddressMode.Clamp,
                                                                       0f, 1, ComparisonFunction.Never, 0f, 0f));
        _smooth = gpu.Device.CreateSamplerState(new SamplerDescription(Filter.MinMagMipLinear, TextureAddressMode.Clamp, TextureAddressMode.Clamp, TextureAddressMode.Clamp,
                                                                       0f, 1, ComparisonFunction.Never, 0f, float.MaxValue));
        // The game's particle pictures with smaller copies (PlaceSampling.GameBilinear, GamePoint): one copy read, the one
        // nearest the size drawn - Unity's Bilinear and Point (its Trilinear is _smooth's).
        _copyBetweenFour = gpu.Device.CreateSamplerState(new SamplerDescription(Filter.MinMagLinearMipPoint, TextureAddressMode.Clamp, TextureAddressMode.Clamp, TextureAddressMode.Clamp,
                                                                                0f, 1, ComparisonFunction.Never, 0f, float.MaxValue));
        _copyNearest = gpu.Device.CreateSamplerState(new SamplerDescription(Filter.MinMagMipPoint, TextureAddressMode.Clamp, TextureAddressMode.Clamp, TextureAddressMode.Clamp,
                                                                            0f, 1, ComparisonFunction.Never, 0f, float.MaxValue));
        _itemCb = new GpuConstants(gpu, ItemFloats);
        _litCb = new GpuConstants(gpu, 20);
    }

    /// <summary>One for a preview, or null when the PC has no card to draw on.</summary>
    public static GpuPlaceScene? TryCreate()
    {
        var gpu = GpuDevice.Shared;
        if (gpu == null) return null;
        lock (gpu.Gate) return new GpuPlaceScene(gpu);
    }

    /// <summary>
    /// The frame through the game's look, into <paramref name="output"/> (BGRA,
    /// the view's pixels, rows from the top) - as GamePost.LookOverView gives it
    /// from the preview's own captures - or into <paramref name="into"/>, the
    /// picture the window shows straight from the card (after 1.10.1).
    /// </summary>
    public void Draw(PlaceFrame f, GpuPost post, byte[]? output, GpuSharedPicture? into = null)
    {
        if (f.Scene == null) throw new InvalidOperationException("a frame with no look to draw");   // English on purpose: a programming error, never shown
        lock (_gpu.Gate)
        {
            // The shaders' pictures first: each sets the card up for itself.
            foreach (var first in f.DrawFirst) first();
            var ctx = _gpu.Clean();
            _frame++;
            bool bloom = f.Parts.Bloom;
            Raster(ctx, f, ref _view, f.Vw, f.Vh, f.ViewX, f.ViewY, f.ViewW, f.ViewH);
            if (bloom) Raster(ctx, f, ref _screen, ScreenW, ScreenH, 0, 0, f.CanvasW, f.CanvasH);
            // What the flares leave out, under a weather's Volume: the game's particles alone (FlaresLayer).
            var flaresLayer = LeavesFlaresLayerOut(f) ? FlaresLayer(ctx, f) : null;
            ctx.ClearState();

            // A view pixel's centre on the screen: uv, v up (past its edges too) - PlacePreview.LookTick's.
            float ax = (float)(f.ViewW / f.Vw / f.CanvasW), bx = (float)(f.ViewX / f.CanvasW);
            float ay = (float)(-f.ViewH / f.Vh / f.CanvasH), by = (float)(1.0 - f.ViewY / f.CanvasH);
            Light(ctx, f, _view!, ref _viewLit, false, ax, bx, ay, by);
            if (bloom) Light(ctx, f, _screen!, ref _screenLit, true, 0f, 0f, 0f, 0f);
            post.LookFromCard(_viewLit!, bloom ? _screenLit : null, f.Vw, f.Vh, ax, bx, ay, by, f.Scene, f.Parts, output, into,
                              flaresLayer, flaresLayerFromTop: true);
            LetGo();
        }
    }

    private ID3D11Texture2D? _captureBack;
    private int _captureW, _captureH;

    /// <summary>
    /// The frame's scene alone, as drawn - what a capture of the world layer gives (premultiplied BGRA, the
    /// frame's pixels, rows from the top) - and, when asked, its lit mask and the light its unlit particles give
    /// (<paramref name="unlit"/>: linear RGB, rows from the top; true when there was any to give): for the character
    /// standing in the place, whose backdrop is made from it and lit as the look lights the scene
    /// (PlacePreview.BuildStandInScene: the unlit light out before the lights and back after, as PlaceLit does).
    /// </summary>
    public bool Capture(PlaceFrame f, byte[] colour, byte[]? lit, float[]? unlit = null)
    {
        lock (_gpu.Gate)
        {
            foreach (var first in f.DrawFirst) first();
            var ctx = _gpu.Clean();
            _frame++;
            Canvas? canvas = f.Vw == ScreenW && f.Vh == ScreenH ? _screen : _view;
            Raster(ctx, f, ref canvas, f.Vw, f.Vh, f.ViewX, f.ViewY, f.ViewW, f.ViewH);
            if (f.Vw == ScreenW && f.Vh == ScreenH) _screen = canvas; else _view = canvas;
            ctx.ClearState();
            if (_captureBack == null || _captureW != f.Vw || _captureH != f.Vh)
            {
                _captureBack?.Dispose();
                _captureBack = _gpu.Device.CreateTexture2D(new Texture2DDescription(Bytes, (uint)f.Vw, (uint)f.Vh, 1, 1, BindFlags.None,
                                                                                    ResourceUsage.Staging, CpuAccessFlags.Read));
                _unlitBack?.Dispose();
                _unlitBack = null;
                _captureW = f.Vw; _captureH = f.Vh;
            }
            Back(ctx, canvas!.Colour, colour, f.Vw, f.Vh);
            if (lit != null) Back(ctx, canvas.Lit, lit, f.Vw, f.Vh);
            bool hasUnlit = unlit != null && canvas.HasUnlit && canvas.Unlit != null;
            if (hasUnlit) BackUnlit(ctx, canvas.Unlit!, unlit!, f.Vw, f.Vh);
            LetGo();
            return hasUnlit;
        }
    }

    private ID3D11Texture2D? _unlitBack;

    /// <summary>The unlit light read back: half floats to RGB floats, rows from the top.</summary>
    private void BackUnlit(ID3D11DeviceContext ctx, ID3D11Texture2D from, float[] into, int w, int h)
    {
        _unlitBack ??= _gpu.Device.CreateTexture2D(new Texture2DDescription(Format.R16G16B16A16_Float, (uint)w, (uint)h, 1, 1, BindFlags.None,
                                                                            ResourceUsage.Staging, CpuAccessFlags.Read));
        ctx.CopyResource(_unlitBack, from);
        var map = ctx.Map(_unlitBack, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        try
        {
            unsafe
            {
                for (int y = 0; y < h; y++)
                {
                    var row = (Half*)(map.DataPointer + y * (int)map.RowPitch);
                    for (int x = 0; x < w; x++)
                    {
                        int o = (y * w + x) * 3;
                        into[o] = (float)row[x * 4]; into[o + 1] = (float)row[x * 4 + 1]; into[o + 2] = (float)row[x * 4 + 2];
                    }
                }
            }
        }
        finally { ctx.Unmap(_unlitBack, 0); }
    }

    private void Back(ID3D11DeviceContext ctx, ID3D11Texture2D from, byte[] into, int w, int h)
    {
        ctx.CopyResource(_captureBack!, from);
        var map = ctx.Map(_captureBack!, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        try
        {
            for (int y = 0; y < h; y++)
                System.Runtime.InteropServices.Marshal.Copy(map.DataPointer + y * (int)map.RowPitch, into, y * w * 4, w * 4);
        }
        finally { ctx.Unmap(_captureBack!, 0); }
    }

    // ── The scene, picture by picture ───────────────────────────────────

    private void Raster(ID3D11DeviceContext ctx, PlaceFrame f, ref Canvas? canvas, int w, int h, double viewX, double viewY, double viewW, double viewH)
    {
        if (canvas == null || canvas.W != w || canvas.H != h)
        {
            canvas?.Dispose();
            canvas = NewCanvas(w, h);
        }
        // The unlit light, drawn only when an unlit particle adds some (the weather's rain and snow; never the seagulls, whose
        // Multiply only darkens what is there - the place's lights darken by as much either way).
        bool unlit = false;
        for (int i = 0; i < f.Count && !unlit; i++)
        {
            ref readonly var item = ref f.Items[i];
            unlit = item.Kind is PlaceItemKind.Particle or PlaceItemKind.Ribbon && item.Blend != ParticleBlend.Multiply && item.Lit == 2 && item.Opacity > 0f;
        }
        canvas.HasUnlit = unlit;
        if (unlit && canvas.Unlit == null)
        {
            // The unlit particles' light, in linear light and unclamped (the game's camera target is floating point).
            canvas.Unlit = _gpu.NewTexture(new Texture2DDescription(Format.R16G16B16A16_Float, (uint)w, (uint)h, 1, 1, BindFlags.ShaderResource | BindFlags.RenderTarget));
            canvas.UnlitTarget = _gpu.Device.CreateRenderTargetView(canvas.Unlit);
            canvas.UnlitRead = _gpu.Device.CreateShaderResourceView(canvas.Unlit);
        }
        static ID3D11RenderTargetView[] Targets(Canvas c, bool linear)
            => c.HasUnlit ? new[] { linear ? c.LinearTarget : c.ColourTarget, c.LitTarget, c.UnlitTarget! }
                          : new[] { linear ? c.LinearTarget : c.ColourTarget, c.LitTarget };
        ctx.OMSetRenderTargets(Targets(canvas, false));
        ctx.RSSetViewport(0f, 0f, w, h);
        var nothing = new Color4(0f, 0f, 0f, 0f);
        ctx.ClearRenderTargetView(canvas.ColourTarget, nothing);
        ctx.ClearRenderTargetView(canvas.LitTarget, nothing);
        if (unlit) ctx.ClearRenderTargetView(canvas.UnlitTarget!, nothing);
        DrawItems(ctx, f, canvas, w, h, viewX, viewY, viewW, viewH, flaresLayer: false);
    }

    /// <summary>The frame's items onto what is set to draw into: the canvas's targets, or - <paramref name="flaresLayer"/> - the
    /// flares' layer's one target, its items alone (<see cref="PlaceItem.InFlaresLayer"/>), in linear light as they are.</summary>
    private void DrawItems(ID3D11DeviceContext ctx, PlaceFrame f, Canvas? canvas, int w, int h, double viewX, double viewY, double viewW, double viewH, bool flaresLayer)
    {
        static ID3D11RenderTargetView[] Targets(Canvas c, bool linear)
            => c.HasUnlit ? new[] { linear ? c.LinearTarget : c.ColourTarget, c.LitTarget, c.UnlitTarget! }
                          : new[] { linear ? c.LinearTarget : c.ColourTarget, c.LitTarget };
        ctx.OMSetBlendState(_over);
        ctx.RSSetState(_raster);
        ctx.IASetInputLayout(null);
        ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleStrip);
        ctx.VSSetShader(_vertex);
        ctx.PSSetShader(_pixel);
        ctx.VSSetConstantBuffer(0, _itemCb.Buffer);
        ctx.PSSetConstantBuffer(0, _itemCb.Buffer);
        ctx.PSSetSampler(0, _nearest);
        ctx.PSSetSampler(1, _linear);
        ctx.PSSetSampler(2, _smooth);
        ctx.PSSetSampler(3, _copyBetweenFour);
        ctx.PSSetSampler(4, _copyNearest);
        // The trails' ribbons' vertices, once for the whole frame: the vertex program reads them by number.
        if (f.RibbonVertices > 0) ctx.VSSetShaderResource(2, RibbonsOnCard(ctx, f));

        static float U(int v) => BitConverter.Int32BitsToSingle(v);
        Span<float> cb = stackalloc float[ItemFloats];
        // A target pixel in canvas units, each way: what a picture's sides are drawn out by.
        double pixelX = viewW / w, pixelY = viewH / h;
        // Canvas -> clip: x = (cx - viewX) * 2 / viewW - 1, y = 1 - (cy - viewY) * 2 / viewH.
        double kx = 2.0 / viewW, ky = -2.0 / viewH;
        var blendSet = _over;
        bool linearSet = false;
        for (int i = 0; i < f.Count; i++)
        {
            ref var item = ref f.Items[i];
            if (!(item.Opacity > 0f)) continue;
            if (flaresLayer && !item.InFlaresLayer) continue;
            bool game = item.Kind is PlaceItemKind.Particle or PlaceItemKind.Ribbon;
            // A particle over what is there: a lit one through the lit mask as a lit picture is; an unlit one leaves the mask
            // as it was (what it covers is lit as it was) and puts its light in the unlit light instead.
            var blend = !game ? _over
                      : item.Blend == ParticleBlend.Multiply ? _multiplied
                      : item.Blend == ParticleBlend.Additive ? _added
                      : item.Lit == 2 ? _overUnlit
                      : _over;
            if (!ReferenceEquals(blend, blendSet)) { ctx.OMSetBlendState(blend); blendSet = blend; }
            // The game's particles blend in linear light (its URP does): through the canvas's sRGB view, which reads what
            // is there to linear, blends, and writes it back as the screen's bytes. Everything else as WPF blends. (The flares'
            // layer is a linear picture of its own: its one target, as it is.)
            bool linear = game && !flaresLayer;
            if (linear != linearSet && canvas != null)
            {
                ctx.OMSetRenderTargets(Targets(canvas, linear));
                linearSet = linear;
            }
            ID3D11ShaderResourceView? picture = null, bytes = null;
            int bw = 0, bh = 0;
            if (item.OnCard != null)
            {
                (bytes, bw, bh) = item.OnCard.Drawn();
                if (bytes == null || bw <= 0 || bh <= 0) continue;
            }
            else
            {
                picture = PictureOf(ctx, item);
                if (picture == null) continue;
            }
            bool ribbon = item.Kind == PlaceItemKind.Ribbon;
            if (ribbon && (item.RibbonCount < 3 || item.RibbonStart + item.RibbonCount > f.RibbonVertices)) continue;
            cb.Clear();
            if (ribbon)
            {
                // Its vertices are on the canvas already: canvas -> clip alone.
                cb[0] = (float)kx; cb[1] = 0f; cb[2] = (float)(-viewX * kx - 1.0);
                cb[4] = 0f; cb[5] = (float)ky; cb[6] = (float)(-viewY * ky + 1.0);
            }
            else
            {
                cb[0] = (float)(item.M11 * kx); cb[1] = (float)(item.M21 * kx); cb[2] = (float)((item.OffsetX - viewX) * kx - 1.0);
                cb[4] = (float)(item.M12 * ky); cb[5] = (float)(item.M22 * ky); cb[6] = (float)((item.OffsetY - viewY) * ky + 1.0);
            }
            cb[8] = item.R; cb[9] = item.G; cb[10] = item.B; cb[11] = item.A;
            cb[12] = item.Opacity; cb[13] = U((int)item.Kind); cb[14] = U((int)item.Sampling); cb[15] = U(bytes != null ? 1 : 0);
            cb[16] = U(bw); cb[17] = U(bh); cb[18] = U(item.Lit); cb[19] = U((int)item.Blend);
            // A pixel in the picture's own u and v: over the length, in pixels, of each of its sides.
            double sideU = Math.Sqrt(item.M11 / pixelX * (item.M11 / pixelX) + item.M12 / pixelY * (item.M12 / pixelY));
            double sideV = Math.Sqrt(item.M21 / pixelX * (item.M21 / pixelX) + item.M22 / pixelY * (item.M22 / pixelY));
            cb[20] = (float)Math.Min(4.0, 1.0 / Math.Max(sideU, 1e-6)); cb[21] = (float)Math.Min(4.0, 1.0 / Math.Max(sideV, 1e-6));
            if (ribbon) { cb[20] = 0f; cb[21] = 0f; }   // not drawn past its sides: no softened edge, as the game's mesh
            // A particle's colour scale (its glow's HDR multiplier), and the copy of its picture read (the game's kinds of
            // sampling): picked from the quad's size on this target by PlaceItem.CopyLod, as WPF picks it.
            var glow = item.Glow;
            cb[22] = glow != null ? (float)glow.ColourScale : 1f;
            cb[23] = 0f;
            if (!ribbon && item.Sampling is PlaceSampling.GameBilinear or PlaceSampling.GameTrilinear or PlaceSampling.GamePoint && item.Bitmap != null)
            {
                int texW = Math.Max(1, (int)Math.Round(item.Bitmap.PixelWidth * (item.U1 - item.U0)));
                int texH = Math.Max(1, (int)Math.Round(item.Bitmap.PixelHeight * (item.V1 - item.V0)));
                double lod = PlaceItem.CopyLod(item.M11 / pixelX, item.M21 / pixelX, item.M12 / pixelY, item.M22 / pixelY, texW, texH);
                int last = Math.Max(0, (item.Mips > 0 ? item.Mips : 16) - 1);
                cb[23] = item.Sampling == PlaceSampling.GameTrilinear ? (float)Math.Clamp(lod, 0, last) : PlaceItem.CopyAt(lod, last + 1);
            }
            // The part of the picture drawn (a sheet's cell; the whole of it for anything but a particle).
            cb[24] = item.U0; cb[25] = item.V0; cb[26] = item.U1; cb[27] = item.V1;
            // Its procedural glow (none: a power below 0).
            cb[28] = glow != null ? glow.Power : -1f;
            cb[29] = (float)(glow?.CircleMin ?? 0); cb[30] = (float)(glow?.CircleMax ?? 0); cb[31] = (float)(glow?.MaxValue ?? 0);
            // A ribbon: where its vertices start; how many copies of its picture the game has (the copy is picked at each pixel,
            // from how far apart its pixels are in the picture: per triangle, its mapping being straight - PlaceItem.CopyLod's
            // reference formula, which WPF picks by too); its dissolve (none: smooth 0).
            cb[32] = U(item.RibbonStart);
            cb[33] = U(Math.Max(0, (item.Mips > 0 ? item.Mips : 16)));
            var dissolve = item.Dissolve;
            cb[34] = (float)(dissolve?.Smooth ?? 0);
            cb[35] = U((dissolve?.Double == true ? 1 : 0) | (dissolve?.Invert == true ? 2 : 0));
            _itemCb.Upload(_gpu, cb);
            ctx.PSSetShaderResource(0, picture!);
            ctx.PSSetShaderResource(1, bytes!);
            ctx.Draw(ribbon ? (uint)item.RibbonCount : 4u, 0);
        }
    }

    /// <summary>Floats in an item's constants: the 32 of a picture's, and a ribbon's own.</summary>
    private const int ItemFloats = 36;

    private ID3D11Buffer? _ribbons;
    private ID3D11ShaderResourceView? _ribbonsRead;
    private int _ribbonsRoom;

    /// <summary>The frame's ribbons' vertices on the card (made again as their number grows; filled every frame): two float4s a
    /// vertex, as <see cref="PlaceFrame.Ribbons"/> holds them.</summary>
    private ID3D11ShaderResourceView RibbonsOnCard(ID3D11DeviceContext ctx, PlaceFrame f)
    {
        int floats = f.RibbonVertices * PlaceFrame.RibbonStride;
        if (_ribbons == null || _ribbonsRoom < floats)
        {
            _ribbonsRead?.Dispose(); _ribbons?.Dispose();
            _ribbonsRoom = Math.Max(PlaceFrame.RibbonStride * 1024, floats * 2);
            _ribbons = _gpu.Device.CreateBuffer(new BufferDescription((uint)(_ribbonsRoom * 4), BindFlags.ShaderResource, ResourceUsage.Default,
                                                                      CpuAccessFlags.None, ResourceOptionFlags.BufferStructured, 16));
            _ribbonsRead = _gpu.Device.CreateShaderResourceView(_ribbons);
        }
        unsafe
        {
            fixed (float* p = f.Ribbons)
            {
                var box = new Box(0, 0, 0, floats * 4, 1, 1);
                ctx.UpdateSubresource(_ribbons, 0, box, (IntPtr)p, 0, 0);
            }
        }
        return _ribbonsRead!;
    }

    private GpuTexture? _flaresLayer;
    private ID3D11RenderTargetView? _flaresLayerTarget;

    /// <summary>
    /// The game's picture of what the flares leave out (Beautify's _AFSourceDepth, Task 8/9c): what is drawn on the Default and UI
    /// layers - the game's particles and their trails, every one that gives light, the weather's included wherever the scene
    /// hides them (the picture holds nothing else: measured, the inside rain's streaks all over it though only its window shows
    /// them) - drawn alone over black at the game's 960x540, in linear light into 8-bit bytes (the game's ARGB32: its
    /// UNorm, as it stores its numbers). Rows from the top, as drawn.
    /// </summary>
    private GpuTexture FlaresLayer(ID3D11DeviceContext ctx, PlaceFrame f)
    {
        if (_flaresLayer == null)
        {
            _flaresLayer = GpuTexture.CreateTarget(_gpu, ScreenW, ScreenH, Format.R8G8B8A8_UNorm, out var target);
            _flaresLayerTarget = target;
        }
        ctx.OMSetRenderTargets(_flaresLayerTarget!);
        ctx.RSSetViewport(0f, 0f, ScreenW, ScreenH);
        ctx.ClearRenderTargetView(_flaresLayerTarget!, new Color4(0f, 0f, 0f, 1f));
        ctx.RSSetState(_raster);
        ctx.IASetInputLayout(null);
        ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleStrip);
        ctx.VSSetShader(_vertex);
        ctx.PSSetShader(_pixel);
        ctx.VSSetConstantBuffer(0, _itemCb.Buffer);
        ctx.PSSetConstantBuffer(0, _itemCb.Buffer);
        ctx.PSSetSampler(0, _nearest);
        ctx.PSSetSampler(1, _linear);
        ctx.PSSetSampler(2, _smooth);
        ctx.PSSetSampler(3, _copyBetweenFour);
        ctx.PSSetSampler(4, _copyNearest);
        if (f.RibbonVertices > 0) ctx.VSSetShaderResource(2, RibbonsOnCard(ctx, f));
        DrawItems(ctx, f, null, ScreenW, ScreenH, 0, 0, f.CanvasW, f.CanvasH, flaresLayer: true);
        ctx.ClearState();
        return _flaresLayer;
    }

    /// <summary>The flares' layer left out of no look (both ways) - the control of the test that holds the flares to the game's
    /// stepping around the weather.</summary>
    internal static bool FlaresLayerOffForTests { get; set; }

    /// <summary>Whether a frame's look leaves its flares' layer out: its flares drawn, under settings that ask for it (a weather's
    /// Volume: BEAUTIFY_ANAMORPHIC_FLARES_USE_LAYER), with something of the game's in it.</summary>
    internal static bool LeavesFlaresLayerOut(PlaceFrame f)
    {
        if (FlaresLayerOffForTests || !f.Parts.Bloom || !f.Parts.Flares || f.Scene == null) return false;
        var post = f.Parts.Weather ?? f.Scene.Backdrop.Post;
        if (!post.FlaresLeaveOutLayer) return false;
        for (int i = 0; i < f.Count; i++)
            if (f.Items[i].InFlaresLayer && f.Items[i].Opacity > 0f) return true;
        return false;
    }

    private Canvas NewCanvas(int w, int h)
    {
        var desc = new Texture2DDescription(Bytes, (uint)w, (uint)h, 1, 1, BindFlags.ShaderResource | BindFlags.RenderTarget);
        // The colour typeless, so it can be written as the screen's bytes and through an sRGB view; read as the bytes.
        var colourDesc = new Texture2DDescription(Format.B8G8R8A8_Typeless, (uint)w, (uint)h, 1, 1, BindFlags.ShaderResource | BindFlags.RenderTarget);
        var c = new Canvas { W = w, H = h, Colour = _gpu.NewTexture(colourDesc), Lit = _gpu.NewTexture(desc) };
        c.ColourTarget = _gpu.Device.CreateRenderTargetView(c.Colour, new RenderTargetViewDescription(c.Colour, RenderTargetViewDimension.Texture2D, Bytes));
        c.LinearTarget = _gpu.Device.CreateRenderTargetView(c.Colour, new RenderTargetViewDescription(c.Colour, RenderTargetViewDimension.Texture2D, Format.B8G8R8A8_UNorm_SRgb));
        c.LitTarget = _gpu.Device.CreateRenderTargetView(c.Lit);
        c.ColourRead = _gpu.Device.CreateShaderResourceView(c.Colour, new ShaderResourceViewDescription(c.Colour, ShaderResourceViewDimension.Texture2D, Bytes));
        c.LitRead = _gpu.Device.CreateShaderResourceView(c.Lit);
        return c;
    }

    private ID3D11ShaderResourceView? PictureOf(ID3D11DeviceContext ctx, in PlaceItem item)
    {
        if (item.BuiltIn == PlaceBuiltIn.Disc) return (_disc ??= Keep(ctx, DiscPixels(), DiscSize, DiscSize)).Read;
        if (item.BuiltIn == PlaceBuiltIn.Solid) return (_solid ??= Keep(ctx, new byte[] { 255, 255, 255, 255 }, 1, 1)).Read;
        object? key = (object?)item.Bitmap ?? item.Pixels;
        if (key == null) return null;
        if (!_pictures.TryGetValue(key, out var held))
        {
            byte[] px; int w, h;
            if (item.Bitmap != null) px = Pbgra(item.Bitmap, out w, out h);
            else { px = item.Pixels!; w = item.PixelsW; h = item.PixelsH; }
            if (w <= 0 || h <= 0 || px.Length < w * h * 4) return null;
            _pictures[key] = held = Keep(ctx, px, w, h);
        }
        held.UsedAt = _frame;
        return held.Read;
    }

    /// <summary>A picture's premultiplied BGRA (a frozen picture: read on this thread).</summary>
    internal static byte[] Pbgra(BitmapSource bmp, out int w, out int h)
    {
        BitmapSource src = bmp.Format == PixelFormats.Pbgra32 ? bmp : new FormatConvertedBitmap(bmp, PixelFormats.Pbgra32, null, 0);
        w = src.PixelWidth; h = src.PixelHeight;
        var px = new byte[w * h * 4];
        src.CopyPixels(px, w * 4, 0);
        return px;
    }

    /// <summary>The picture on the card with its smaller copies made (each half the one before, as a HighQuality
    /// picture is read when drawn small).</summary>
    private Held Keep(ID3D11DeviceContext ctx, byte[] pbgra, int w, int h)
    {
        var desc = new Texture2DDescription(Bytes, (uint)w, (uint)h, 1, 0, BindFlags.ShaderResource | BindFlags.RenderTarget,
                                            ResourceUsage.Default, CpuAccessFlags.None, 1, 0, ResourceOptionFlags.GenerateMips);
        var texture = _gpu.Device.CreateTexture2D(desc);
        unsafe
        {
            fixed (byte* p = pbgra)
                ctx.UpdateSubresource(texture, 0, null, (IntPtr)p, (uint)(w * 4), 0);
        }
        var read = _gpu.Device.CreateShaderResourceView(texture);
        ctx.GenerateMips(read);
        return new Held { Texture = texture, Read = read, UsedAt = _frame };
    }

    private const int DiscSize = 256;

    /// <summary>A white disc touching its square's sides, its edge a pixel soft: what an Ellipse is filled through.</summary>
    private static byte[] DiscPixels()
    {
        var px = new byte[DiscSize * DiscSize * 4];
        const float r = DiscSize / 2f;
        for (int y = 0; y < DiscSize; y++)
            for (int x = 0; x < DiscSize; x++)
            {
                float dx = x + 0.5f - r, dy = y + 0.5f - r;
                float cover = Math.Clamp(r - MathF.Sqrt(dx * dx + dy * dy) + 0.5f, 0f, 1f);
                byte a = (byte)(cover * 255f + 0.5f);
                int i = (y * DiscSize + x) * 4;
                px[i] = px[i + 1] = px[i + 2] = px[i + 3] = a;
            }
        return px;
    }

    /// <summary>Pictures no frame has drawn for a while (another place's) leave the card.</summary>
    private void LetGo()
    {
        if ((_frame & 255) != 0 || _pictures.Count == 0) return;
        List<object>? gone = null;
        foreach (var (key, held) in _pictures)
            if (_frame - held.UsedAt > 600) (gone ??= new()).Add(key);
        if (gone == null) return;
        foreach (var key in gone)
        {
            _pictures[key].Dispose();
            _pictures.Remove(key);
        }
    }

    // ── Into the camera's target, lit ───────────────────────────────────

    private void Light(ID3D11DeviceContext ctx, PlaceFrame f, Canvas canvas, ref GpuTexture? target, bool screenRows, float ax, float bx, float ay, float by)
    {
        if (target == null || target.W != canvas.W || target.H != canvas.H)
        {
            target?.Dispose();
            target = GpuTexture.Create<float>(_gpu, canvas.W, canvas.H, Format.R32G32B32A32_Float, true);
        }
        var decode = f.Scene!.Decode;
        if (!ReferenceEquals(_decodeOf, decode))
        {
            _decodeRead?.Dispose(); _decode?.Dispose();
            (_decode, _decodeRead) = Floats(decode, 4);
            _decodeOf = decode;
        }
        var lights = f.Lights;
        if (lights != null) Tables(lights);

        static float U(int v) => BitConverter.Int32BitsToSingle(v);
        var (tw, th) = lights?.TextureSize ?? (0, 0);
        // The NPCs' wet drops, and the particle texture's copies (once).
        var mips = f.DropCount > 0 ? WetDrops.Texture : null;
        int drops = mips != null ? DropsOnCard(ctx, f) : 0;
        float canvasW = (float)f.CanvasW, canvasH = (float)f.CanvasH;
        // WetDrops.Over: the target's pixels to a canvas pixel, as the processor works it out.
        float dropScale = screenRows ? canvas.W / canvasW : 1f / (ax * canvasW);
        // The unlit particles' light, taken out before the lights and put back after them (only where lights light).
        bool unlit = canvas.HasUnlit && lights != null;
        _litCb.Upload(_gpu, new[]
        {
            U(canvas.W), U(canvas.H), U(screenRows ? 1 : 0), U(f.Masked && lights != null ? 1 : 0),
            ax, bx, ay, by,
            U(lights != null ? 1 : 0), U(lights != null ? _lightRows : 0), U(tw), U(th),
            U(drops), U(mips?.Full ?? 0), U(mips?.Levels ?? 0), dropScale,
            canvasW, canvasH, U(unlit ? 1 : 0), 0f,
        });
        ctx.CSSetShader(_lit);
        ctx.CSSetConstantBuffer(0, _litCb.Buffer);
        ctx.CSSetShaderResource(0, canvas.ColourRead);
        ctx.CSSetShaderResource(1, canvas.LitRead);
        ctx.CSSetShaderResource(2, _decodeRead!);
        if (lights != null)
        {
            ctx.CSSetShaderResource(3, _texelsRead!);
            ctx.CSSetShaderResource(4, _look!.Read);
            ctx.CSSetShaderResource(5, _angle!.Read);
            ctx.CSSetShaderResource(6, _falloff!.Read);
            if (_rowsRead != null) ctx.CSSetShaderResource(7, _rowsRead);
            if (_glowsRead != null) ctx.CSSetShaderResource(8, _glowsRead);
        }
        if (drops > 0)
        {
            ctx.CSSetShaderResource(9, _dropsRead!);
            ctx.CSSetShaderResource(10, _dropAlphaRead!);
        }
        if (unlit) ctx.CSSetShaderResource(11, canvas.UnlitRead!);
        ctx.CSSetUnorderedAccessView(0, target.Write!);
        ctx.Dispatch((uint)((canvas.W + 15) / 16), (uint)((canvas.H + 15) / 16), 1);
        ctx.CSSetUnorderedAccessView(0, null);
        for (uint slot = 0; slot <= 11; slot++) ctx.CSSetShaderResource(slot, null);
    }

    // The drops' rows (made again as their number grows; filled every frame) and the texture's copies.
    private ID3D11Buffer? _drops, _dropAlpha;
    private ID3D11ShaderResourceView? _dropsRead, _dropAlphaRead;
    private int _dropsRoom;
    private float[]? _dropRows;
    private const int DropStride = 12;

    /// <summary>The frame's drops on the card, for both of its targets: how many.</summary>
    private int DropsOnCard(ID3D11DeviceContext ctx, PlaceFrame f)
    {
        var mips = WetDrops.Texture!;
        if (_dropAlpha == null)
            (_dropAlpha, _dropAlphaRead) = Floats(mips.Alpha, 4);
        if (_drops == null || _dropsRoom < f.DropCount)
        {
            _dropsRead?.Dispose(); _drops?.Dispose();
            _dropsRoom = Math.Max(16, f.DropCount * 2);
            _dropRows = new float[_dropsRoom * DropStride];
            (_drops, _dropsRead) = Floats(_dropRows, DropStride * 4);
        }
        var rows = _dropRows!;
        Array.Clear(rows);
        for (int i = 0; i < f.DropCount; i++)
        {
            ref readonly var d = ref f.Drops[i];
            int o = i * DropStride;
            rows[o] = (float)d.X; rows[o + 1] = (float)d.Y; rows[o + 2] = (float)d.W; rows[o + 3] = (float)d.H; rows[o + 4] = d.Alpha;
            rows[o + 5] = WetDrops.Linear(d.R); rows[o + 6] = WetDrops.Linear(d.G); rows[o + 7] = WetDrops.Linear(d.B); rows[o + 8] = d.Solid ? 1f : 0f; rows[o + 9] = d.Lit ? 1f : 0f;
        }
        unsafe
        {
            fixed (float* p = rows)
                ctx.UpdateSubresource(_drops!, 0, null, (IntPtr)p, 0, 0);
        }
        return f.DropCount;
    }

    private (ID3D11Buffer, ID3D11ShaderResourceView) Floats(ReadOnlySpan<float> data, int stride)
    {
        ID3D11Buffer buffer;
        unsafe
        {
            fixed (float* p = data)
                buffer = _gpu.Device.CreateBuffer(new BufferDescription((uint)(data.Length * 4), BindFlags.ShaderResource, ResourceUsage.Default,
                                                                        CpuAccessFlags.None, ResourceOptionFlags.BufferStructured, (uint)stride), new SubresourceData((IntPtr)p));
        }
        return (buffer, _gpu.Device.CreateShaderResourceView(buffer));
    }

    /// <summary>The lights' tables on the card: made again only for other lights.</summary>
    private void Tables(PlaceLights lights)
    {
        _look ??= GpuTexture.Create<float>(_gpu, 256, 256, Format.R32_Float, false, PlaceLights.LookTable);
        _angle ??= GpuTexture.Create<float>(_gpu, 256, 256, Format.R32_Float, false, PlaceLights.AngleTable);
        var falloff = lights.FalloffTexels;
        if (!ReferenceEquals(_falloffOf, falloff))
        {
            _falloff?.Dispose();
            _falloff = GpuTexture.Create<float>(_gpu, FalloffLookup.Width, FalloffLookup.Height, Format.R32_Float, false, falloff);
            _falloffOf = falloff;
        }
        if (ReferenceEquals(_lightsOf, lights)) return;
        _texelsRead?.Dispose(); _texels?.Dispose(); _rowsRead?.Dispose(); _rows?.Dispose(); _glowsRead?.Dispose(); _glows?.Dispose();
        _rows = null; _rowsRead = null; _glows = null; _glowsRead = null;
        (_texels, _texelsRead) = Floats(lights.Texels, 4);

        // The lights with a glow, in the place's order (PlaceLights.Apply's loop).
        static float U(int v) => BitConverter.Int32BitsToSingle(v);
        var rows = new List<float>();
        var glows = new List<float[]>();
        var all = lights.Lights;
        var shaped = lights.ShapedGlows;
        for (int k = 0; k < all.Count; k++)
        {
            var l = all[k];
            if (l.VolumeOpacity <= 0f) continue;
            bool isShaped = shaped[k] != null;
            if (!isShaped && l.Shape != null) continue;
            float turn = l.Rotation * MathF.PI / 180f;
            rows.AddRange(new[]
            {
                l.X, l.Y, l.Radius, l.VolumeOpacity,
                MathF.Cos(turn), MathF.Sin(turn), l.InnerRadiusMult, l.InnerAngle,
                l.OuterAngle, l.R, l.G, l.B,
                l.Falloff, U(isShaped ? 1 : 0), U(glows.Count * ScreenW * ScreenH * 3), U(l.Rotation != 0f ? 1 : 0),
            });
            if (isShaped) glows.Add(shaped[k]!);
        }
        _lightRows = rows.Count / 16;
        if (_lightRows > 0) (_rows, _rowsRead) = Floats(rows.ToArray(), 64);
        if (glows.Count > 0)
        {
            var joined = new float[glows.Count * ScreenW * ScreenH * 3];
            for (int g = 0; g < glows.Count; g++) Array.Copy(glows[g], 0, joined, g * ScreenW * ScreenH * 3, ScreenW * ScreenH * 3);
            (_glows, _glowsRead) = Floats(joined, 4);
        }
        _lightsOf = lights;
    }

    public void Dispose()
    {
        lock (_gpu.Gate)
        {
            foreach (var held in _pictures.Values) held.Dispose();
            _pictures.Clear();
            _disc?.Dispose(); _solid?.Dispose(); _captureBack?.Dispose(); _unlitBack?.Dispose();
            _view?.Dispose(); _screen?.Dispose(); _viewLit?.Dispose(); _screenLit?.Dispose();
            _look?.Dispose(); _angle?.Dispose(); _falloff?.Dispose();
            _decodeRead?.Dispose(); _decode?.Dispose(); _texelsRead?.Dispose(); _texels?.Dispose();
            _rowsRead?.Dispose(); _rows?.Dispose(); _glowsRead?.Dispose(); _glows?.Dispose();
            _dropsRead?.Dispose(); _drops?.Dispose(); _dropAlphaRead?.Dispose(); _dropAlpha?.Dispose();
            _ribbonsRead?.Dispose(); _ribbons?.Dispose(); _flaresLayerTarget?.Dispose(); _flaresLayer?.Dispose();
            _over.Dispose(); _overUnlit.Dispose(); _added.Dispose(); _multiplied.Dispose(); _raster.Dispose();
            _nearest.Dispose(); _linear.Dispose(); _smooth.Dispose(); _copyBetweenFour.Dispose(); _copyNearest.Dispose();
            _itemCb.Dispose(); _litCb.Dispose();
        }
    }
}
