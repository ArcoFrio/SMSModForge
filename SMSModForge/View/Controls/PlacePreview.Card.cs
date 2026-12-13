using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using SMSModForge.Rendering;
using SMSModForge.Rendering.Gpu;

namespace SMSModForge.View.Controls;

/// <summary>
/// The place's scene described for the graphics card (1.10.0, the author: "The
/// Places preview is very laggy with all checkboxes enabled on ultra, even
/// though it's barely using my PC's resources at all. When I stop moving my
/// mouse around and start again, there's also a stutter going on").
/// <para/>
/// The look over a place used to start from pictures of the world layer taken
/// by WPF's software renderer on the interface's thread (ten milliseconds and
/// more a frame, the whole editor waiting), and a still place was found still
/// by taking them again five times a second. Here the world layer is read
/// instead of photographed: every element it holds, in its order, as a
/// <see cref="PlaceItem"/> - a few microseconds - and
/// <list type="bullet">
/// <item>the card draws the scene from that list itself
/// (<see cref="GpuPlaceScene"/>), the interface's thread only putting the
/// finished picture on screen;</item>
/// <item>two lists the same are the same picture: a still place costs nothing,
/// and the frame after the mouse moves is drawn at once (no five-a-second
/// look, which showed the first movement up to a fifth of a second late);</item>
/// <item>drawing on the processor, the same list spares the captures while the
/// place is still.</item>
/// </list>
/// WPF stays the scene's owner: what is clicked, what is shown with the look
/// off, where everything is. Nothing is described twice.
/// </summary>
public sealed partial class PlacePreview
{
    private GpuPlaceScene? _cardScene;
    /// <summary>The card's way failed once (its device lost, a program that would not compile): the processor's
    /// from then on, for this preview.</summary>
    private bool _cardBroken;
    /// <summary>The look shown is the card's own drawing of the scene: the shaders' pictures stay on the card, and
    /// their own clock rests.</summary>
    private bool _cardLookCovers;
    private PlaceFrame _frameNext = new(), _frameLast = new();
    private bool _frameLastSet;
    /// <summary>The next look is worked out whether or not the scene's list changed (a tick box, the view, the lights).</summary>
    private bool _lookForce;

    /// <summary>Whether the look shown was drawn from the scene by the card itself - for tests.</summary>
    internal bool CardDrawsScene => _cardLookCovers;

    private readonly object _cardGate = new();

    /// <summary>This preview's scene on the card and its look there, made on first use - by whichever thread asks
    /// first (the look's, the character in the place's), once.</summary>
    private GpuPlaceScene? CardScene() { lock (_cardGate) return _cardScene ??= GpuPlaceScene.TryCreate(); }
    private GpuPost? CardPost() { lock (_cardGate) return _lookCard ??= GpuPost.TryCreate(); }

    /// <summary>
    /// Let go of this preview's scene and look on the card now, for a preview made to draw a picture or two and then
    /// dropped (the game's levels drawn one after another). Each kept a device's worth of its level's pictures until
    /// the collector came round, which it seldom does for so little of its own: the check drawing all 146 levels in one
    /// process grew past 14 GB (after 1.10.0). Made again on the next use.
    /// </summary>
    internal void ReleaseCard()
    {
        // The picture the window shows straight from the card too (after 1.10.1): the image is the interface's.
        if (Dispatcher.CheckAccess() && !_lookInFlight) ReleaseShared();
        lock (_cardGate)
        {
            _cardScene?.Dispose();
            _cardScene = null;
            _lookCard?.Dispose();
            _lookCard = null;
        }
    }

    /// <summary>The look is no longer the card's own drawing of the scene: the shaders' pictures, which stayed on
    /// the card meanwhile, are drawn into their bitmaps at once, and their own clock takes them from there.</summary>
    private void CardLookOver()
    {
        if (!_cardLookCovers) return;
        _cardLookCovers = false;
        StepShaders();
    }

    /// <summary>The next look is worked out anew: something outside the scene's list changed.</summary>
    private void LookAgain()
    {
        _lookSame = 0;
        _lookForce = true;
    }

    /// <summary>
    /// What the world layer draws now, into <paramref name="f"/>: every visible element in its order. False when
    /// something in it cannot be put that way (nothing of today's; a guard for what is added later) - the look is
    /// then worked out from captures, as before.
    /// </summary>
    private bool DescribeScene(PlaceFrame f, bool forCard)
    {
        bool shaders = false;
        float t = (float)_shaderClock.Elapsed.TotalSeconds;
        foreach (UIElement child in _worldLayer.Children)
        {
            if (child.Visibility != Visibility.Visible) continue;
            switch (child)
            {
                case Image img:
                    if (img.Source == null) continue;
                    if (!DescribeImage(f, img, forCard, t, ref shaders)) return false;
                    break;
                case Rectangle rect when rect.Fill is SolidColorBrush fill && rect.OpacityMask is ImageBrush { ImageSource: BitmapSource mask } && mask.IsFrozen:
                {
                    // A tint: the colour through the picture's own alpha.
                    ref var item = ref f.Add();
                    item.Bitmap = mask;
                    item.Kind = PlaceItemKind.Tint;
                    item.Sampling = PlaceSampling.Linear;
                    Colour(ref item, fill);
                    item.Opacity = (float)rect.Opacity;
                    Put(ref item, BoxOf(rect));
                    break;
                }
                case Ellipse disc when disc.Fill is SolidColorBrush fill && disc.Stroke == null:
                {
                    // An NPC's shadow: the game's circle sprite, tinted.
                    ref var item = ref f.Add();
                    item.BuiltIn = PlaceBuiltIn.Disc;
                    item.Kind = PlaceItemKind.Tint;
                    item.Sampling = PlaceSampling.Smooth;
                    Colour(ref item, fill);
                    item.Opacity = (float)disc.Opacity;
                    Put(ref item, BoxOf(disc));
                    break;
                }
                case GameParticleLayer layer:
                    // One of the game's particle systems (a pack place's seagulls): each particle, with its blend
                    // (PlacePreview.Ambience). They move all the time, so the frame differs with every step they take.
                    layer.Describe(f);
                    break;
                default:
                    return false;
            }
        }
        // The NPCs' wet drops: not in the scene's list - blended over it once it is lit (PlacePreview.Wet).
        CollectDrops(f);
        // The shaders' pictures change with their clock, the list staying the same.
        f.Stamp = !shaders ? 0 : forCard ? _shaderClock.ElapsedTicks : ShaderSteps;
        return true;
    }

    private bool DescribeImage(PlaceFrame f, Image img, bool forCard, float t, ref bool shaders)
    {
        var mode = RenderOptions.GetBitmapScalingMode(img);
        var sampling = mode == BitmapScalingMode.NearestNeighbor ? PlaceSampling.Nearest
                     : mode is BitmapScalingMode.HighQuality or BitmapScalingMode.Fant ? PlaceSampling.Smooth
                     : PlaceSampling.Linear;
        var target = img.Source is WriteableBitmap ? ShaderTargetOf(img) : null;
        if (img.Source is WriteableBitmap && target == null) return false;     // a picture that changes, not a shader's: not known here
        if (img.Source is not BitmapSource bmp) return false;
        ref var item = ref f.Add();
        if (target != null)
        {
            shaders = true;
            if (forCard)
            {
                var picture = item.OnCard = target.OnCard ??= new PlaceCardPicture();
                var quality = Services.PreviewQualityManager.Current.Sampling;
                f.DrawFirst.Add(() => picture.Drawn = DrawOnCard(target, t, quality));
                // A level's layer is read by its nearest pixel, as WPF reads it; an NPC's between four - or, drawn
                // coarser (a lower quality), by its blocks; enlarged past its own pixels, by its nearest, as WPF reads
                // it then (PlacePreview.SharpenWhenEnlarged).
                if (target.Params != null)
                    sampling = quality.Step > 1 || mode == BitmapScalingMode.NearestNeighbor ? PlaceSampling.Nearest : PlaceSampling.Linear;
            }
            else item.Bitmap = bmp;
        }
        else if (bmp.IsFrozen) item.Bitmap = bmp;
        else return false;
        item.Kind = PlaceItemKind.Picture;
        item.Sampling = sampling;
        item.Opacity = (float)img.Opacity;
        item.Lit = (byte)(_unlitElements.Contains(img) ? 2 : 1);
        Put(ref item, BoxOf(img));
        return true;
    }

    private ShaderTarget? ShaderTargetOf(Image img)
    {
        foreach (var s in _shaderTargets)
            if (ReferenceEquals(s.Image, img)) return s;
        return null;
    }

    /// <summary>A shader's picture drawn on the card and left there, for the scene to read; where it is.</summary>
    private static Func<(Vortice.Direct3D11.ID3D11ShaderResourceView? Bytes, int W, int H)> DrawOnCard(ShaderTarget s, float t, JiggleShader.Sampling sampling)
    {
        if (s.Params != null)
        {
            // At the art's own size, one sample a pixel at its middle, as on the processor (PlacePreview.Draw).
            if (s.OutW >= s.FullW && s.OutH >= s.FullH) sampling = new JiggleShader.Sampling(1, 1, 1);
            var card = s.Card ??= GpuAlone.TryCreate();
            if (card == null) return () => (null, 0, 0);
            if (s.LiveSource != null) OnArtGrid(s.LiveSource, s.SrcW, s.SrcH, s.Mask);
            card.DrawOnCard(s.Base, s.Mask, s.SrcW, s.SrcH, s.Params, s.Tint, t, s.OutW, s.OutH, sampling, maskStill: !s.LiveMask, past: s.Strips);
            return () => card.OnCard;
        }
        var milk = s.Milk ??= GpuMilking.TryCreate();
        if (milk == null) return () => (null, 0, 0);
        milk.DrawOnCard(s.Base, s.SrcW, s.SrcH, s.Mask, s.MaskW, s.MaskH, s.Milking, t, s.OutW, s.OutH, maskStill: !s.LiveMask);
        return () => milk.OnCard;
    }

    /// <summary>An element's box on the canvas: its unit square through its size, its own transform, and where the
    /// canvas has it - as WPF places it.</summary>
    private static Matrix BoxOf(FrameworkElement e)
    {
        double w = e.Width, h = e.Height;
        if (double.IsNaN(w)) w = e.ActualWidth;
        if (double.IsNaN(h)) h = e.ActualHeight;
        var m = new Matrix(w, 0, 0, h, 0, 0);
        if (e.RenderTransform is { } transform) m.Append(transform.Value);
        double left = Canvas.GetLeft(e), top = Canvas.GetTop(e);
        m.Translate(double.IsNaN(left) ? 0 : left, double.IsNaN(top) ? 0 : top);
        return m;
    }

    private static void Put(ref PlaceItem item, Matrix m)
    {
        item.M11 = m.M11; item.M12 = m.M12; item.M21 = m.M21; item.M22 = m.M22; item.OffsetX = m.OffsetX; item.OffsetY = m.OffsetY;
    }

    private static void Colour(ref PlaceItem item, SolidColorBrush brush)
    {
        var c = brush.Color;
        item.R = c.R / 255f; item.G = c.G / 255f; item.B = c.B / 255f;
        item.A = c.A / 255f * (float)brush.Opacity;
    }

    /// <summary>The view's place in a frame: the part of the canvas shown, at how many pixels, and what goes over it.</summary>
    private void Frame(PlaceFrame f, Rect rect, int vw, int vh, BackdropRender.PostParts parts, BackdropScene scene, PlaceLights? lights)
    {
        f.ViewX = rect.X; f.ViewY = rect.Y; f.ViewW = rect.Width; f.ViewH = rect.Height;
        f.Vw = vw; f.Vh = vh;
        f.CanvasW = CanvasWidth; f.CanvasH = CanvasHeight;
        f.Parts = parts;
        f.Scene = scene;
        f.Lights = lights;
        f.Masked = lights != null && _unlitElements.Count > 0;
    }

    /// <summary>The frame just described is the one the look shows (or is being worked out for): the next is
    /// compared with it.</summary>
    private void KeepFrame(bool described)
    {
        if (described) (_frameLast, _frameNext) = (_frameNext, _frameLast);
        _frameLastSet = described;
    }

    /// <summary>
    /// The frame drawn by the card - scene, lights, the game's look - off the interface's thread, then put on screen.
    /// The caller has kept the frame (<see cref="KeepFrame"/>): it is not touched again until this look is in.
    /// </summary>
    private void CardLook(PlaceFrame frame, Rect rect, int vw, int vh)
    {
        // Into the picture the window shows straight from the card, when there can be one (after 1.10.1); else back
        // to the processor and into a bitmap, as before.
        var shared = SharedFor(vw, vh);
        byte[]? output = shared != null ? null
            : _lookOut != null && _lookOut.Length == vw * vh * 4 ? _lookOut : (_lookOut = new byte[vw * vh * 4]);
        double dropsAt = _dropsCollectedAt;   // the frame's drops' moment (it was described just now)
        _cardLookCovers = true;
        if (frame.DrawFirst.Count > 0) ShaderSteps++;
        _lookInFlight = true;
        // The window does not read the picture while it is locked: it shows the last look meanwhile.
        if (shared != null) _cardImage!.Lock();
        var ui = TaskScheduler.FromCurrentSynchronizationContext();
        Task.Run(() =>
            {
                long w0 = System.Diagnostics.Stopwatch.GetTimestamp();
                var card = CardScene();
                var post = CardPost();
                if (card == null || post == null) throw new InvalidOperationException("no graphics card device");   // English on purpose: caught below, never shown
                card.Draw(frame, post, output, shared);
                LookOnCard = true;
                System.Threading.Interlocked.Add(ref LookTime.Work, System.Diagnostics.Stopwatch.GetTimestamp() - w0);
            })
            .ContinueWith(t =>
            {
                _lookInFlight = false;
                if (shared != null)
                {
                    if (!t.IsFaulted) _cardImage!.AddDirtyRect(new Int32Rect(0, 0, vw, vh));
                    _cardImage!.Unlock();
                }
                if (t.IsFaulted)
                {
                    // The processor's way from here on: the next tick takes it.
                    _cardBroken = true;
                    ReleaseShared();
                    CardLookOver();
                    _frameLastSet = false;
                    CardFailure = t.Exception?.GetBaseException().Message;
                    return;
                }
                if (!IsVisible) return;
                if (shared != null) ShowShared(rect);
                else ShowLook(output!, vw, vh, rect);
                LookDropsShown(dropsAt);
            }, ui);
    }

    /// <summary>Why the card's way was given up, when it was - for tests and the record.</summary>
    internal string? CardFailure { get; private set; }

    // ── The picture the window shows straight from the card (after 1.10.1) ──
    //
    // The author: "what's so different between full screen and normal previews that I get such an FPS drop on full
    // screen, even with a powerful GPU?" Each look was brought back from the card (CopyResource, Map, a copy out),
    // copied into the WriteableBitmap (WritePixels) and sent up to the card again by WPF: 15 MB each way at
    // 2560x1440, on the look's one thread and the interface's, one look at a time. Now the card draws the look into
    // a picture the window shows as it is (GpuSharedPicture, through WPF's D3DImage); WPF copies it on the card.

    private GpuSharedPicture? _shared;
    private CardImage? _cardImage;
    private bool _sharedBroken, _sharedSetAgain, _sharedWaiting;

    /// <summary>Once the card's picture can be made, after a look handed over the way before while it could not:
    /// the look drawn anew, the card's way.</summary>
    private void SharedReadyAgain()
    {
        if (!_sharedWaiting || GpuDevice.Shared is not { } gpu || !GpuSharedPicture.Prepared(gpu)) return;
        _sharedWaiting = false;
        LookAgain();
    }

    /// <summary>Why the look is not shown straight from the card, when it was given up - for tests and the record.</summary>
    internal string? SharedFailure { get; private set; }

    /// <summary>Whether the look on screen now is the card's picture itself (not a copy brought back) - for tests.</summary>
    internal bool LookShared => _lookImage.Source is CardImage && _lookImage.Visibility == Visibility.Visible;

    /// <summary>The way before 1.10.1 only, every look brought back to the processor: the control of the tests
    /// that measure the difference.</summary>
    internal static bool SharedLookOffForTests { get; set; }

    /// <summary>What the look on screen shows, as a bitmap - for tests: the bitmap itself, or the card's picture
    /// as WPF reads it back.</summary>
    internal BitmapSource? LookPicture() => _lookImage.Source switch
    {
        BitmapSource bitmap => bitmap,
        CardImage card => card.Copy(),
        _ => null,
    };

    /// <summary>The picture of the view's size the look is drawn into, the window's image showing it; null for the
    /// way before (no Direct3D 9Ex, a card Direct3D 9 does not see, the control). Never while a look is in flight:
    /// the picture a look draws into stays the image's until it is in.</summary>
    private GpuSharedPicture? SharedFor(int vw, int vh)
    {
        if (SharedLookOffForTests || _sharedBroken) return null;
        var gpu = GpuDevice.Shared;
        if (gpu == null) return null;
        // Direct3D 9 made on a thread of its own the first time: the way before for the few looks meanwhile, and
        // the look drawn anew once it is there (OnLookFrame), a still place too.
        if (!GpuSharedPicture.Prepared(gpu)) { _sharedWaiting = true; return null; }
        // On a monitor of another card the window draws on that one: the way before, which shows it there.
        if (!GpuSharedPicture.OnMonitor(gpu, DisplayRefresh.MonitorOf(this))) return null;
        if (_shared != null && _shared.Width == vw && _shared.Height == vh && !_sharedSetAgain) return _shared;
        var made = _shared != null && _shared.Width == vw && _shared.Height == vh ? _shared : null;
        if (made == null)
        {
            made = GpuSharedPicture.TryCreate(gpu, vw, vh, out string? why);
            if (made == null)
            {
                _sharedBroken = true;
                SharedFailure = why;
                return null;
            }
        }
        if (_cardImage == null)
        {
            _cardImage = new CardImage();
            // The window's card lost and back (the screen locked, Remote Desktop): the picture is given to it again,
            // and the next look drawn whatever the scene.
            _cardImage.IsFrontBufferAvailableChanged += (_, _) =>
            {
                if (!_cardImage.IsFrontBufferAvailable) return;
                _sharedSetAgain = true;
                LookAgain();
            };
        }
        _cardImage.Lock();
        // Software fallback: shown through the processor where the window cannot take it from the card (a monitor on
        // another card, Remote Desktop) - as slowly as before, never blank.
        _cardImage.SetBackBuffer(System.Windows.Interop.D3DResourceType.IDirect3DSurface9, made.Surface9, true);
        _cardImage.Unlock();
        _sharedSetAgain = false;
        if (!ReferenceEquals(made, _shared)) _shared?.Dispose();
        _shared = made;
        return made;
    }

    /// <summary>The card's picture let go of: the image shows nothing of it, and the next look is the way before.</summary>
    private void ReleaseShared()
    {
        if (_cardImage != null)
        {
            _cardImage.Lock();
            _cardImage.SetBackBuffer(System.Windows.Interop.D3DResourceType.IDirect3DSurface9, IntPtr.Zero);
            _cardImage.Unlock();
            if (ReferenceEquals(_lookImage.Source, _cardImage)) _lookImage.Source = null;
        }
        _shared?.Dispose();
        _shared = null;
    }

    /// <summary>The card's picture on screen: over exactly what the view showed, one picture pixel a screen pixel.</summary>
    private void ShowShared(Rect rect)
    {
        long p0 = System.Diagnostics.Stopwatch.GetTimestamp();
        if (!ReferenceEquals(_lookImage.Source, _cardImage)) _lookImage.Source = _cardImage;
        PutLook(rect, p0);
    }

    /// <summary>The look's picture on screen: over exactly what the view showed, one picture pixel a screen pixel.</summary>
    private void ShowLook(byte[] output, int vw, int vh, Rect rect)
    {
        long p0 = System.Diagnostics.Stopwatch.GetTimestamp();
        if (_lookBitmap == null || _lookBitmap.PixelWidth != vw || _lookBitmap.PixelHeight != vh)
            _lookBitmap = new WriteableBitmap(vw, vh, 96, 96, PixelFormats.Bgra32, null);
        if (!ReferenceEquals(_lookImage.Source, _lookBitmap)) _lookImage.Source = _lookBitmap;
        _lookBitmap.WritePixels(new Int32Rect(0, 0, vw, vh), output, vw * 4, 0);
        PutLook(rect, p0);
    }

    private void PutLook(Rect rect, long p0)
    {
        Canvas.SetLeft(_lookImage, rect.X); Canvas.SetTop(_lookImage, rect.Y);
        _lookImage.Width = rect.Width; _lookImage.Height = rect.Height;
        _lookViewRect = rect;
        _lookImage.Visibility = Visibility.Visible;
        LookPasses++;
        LookTime.Present += System.Diagnostics.Stopwatch.GetTimestamp() - p0;
    }

    /// <summary>
    /// As <see cref="RenderStill"/>, drawn by the card from the scene itself (the whole of the game's screen at
    /// 1920x1080) - for tests, which hold it to the processor's. Null with no card, or while the game's look is
    /// still loading. <paramref name="part"/>: a part of the screen only, drawn over the whole size (a view zoomed in).
    /// </summary>
    internal byte[]? RenderStillOnCard(bool look = true, bool lights = true, int width = 0, int height = 0, Rect? part = null, BackdropRender.PostParts? parts = null)
    {
        FlushRebuild();
        var scene = Services.PreviewBackdropManager.GameLook;
        if (scene == null) return null;
        var frame = new PlaceFrame();
        if (!DescribeScene(frame, forCard: true)) return null;
        // At the game's 1920x1080 screen, or at another size of it (the in-game checks' 960x540 test screen).
        int w = width > 0 ? width : (int)CanvasWidth, h = height > 0 ? height : (int)CanvasHeight;
        Frame(frame, part ?? new Rect(0, 0, CanvasWidth, CanvasHeight), w, h,
              parts ?? (look ? new BackdropRender.PostParts(true, true, true, WeatherLook()) : new BackdropRender.PostParts(false, false, false)),
              scene, lights && LookLights ? LightsNow() : null);
        var card = CardScene();
        var post = CardPost();
        if (card == null || post == null) return null;
        var output = new byte[w * h * 4];
        card.Draw(frame, post, output);
        return output;
    }
}
