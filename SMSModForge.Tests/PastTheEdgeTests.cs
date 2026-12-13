using System;
using System.Linq;
using SMSModForge.Model;
using SMSModForge.Rendering;
using SMSModForge.Rendering.Gpu;
using SMSModForge.Shared;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// A picture the jiggle carries past its own edge is drawn there, in the game (S41) and in the editor's previews (after
/// 1.10.1, the author: "What I wanted was for the movement to flow as normal, even past the borders set before"): the
/// shared rule of where (PastTheEdgeRule), and the previews' jiggle drawing past the picture by it - on the processor
/// and on the graphics card alike.
/// </summary>
public sealed class PastTheEdgeTests
{
    private readonly ITestOutputHelper _out;
    public PastTheEdgeTests(ITestOutputHelper o) => _out = o;

    private const int Size = 128;

    /// <summary>A clear picture with a magenta square from column <paramref name="left"/> to
    /// <paramref name="right"/> and row <paramref name="bottom"/> to <paramref name="top"/> (rows up from the bottom),
    /// BGRA rows from the top - and a mask of nothing but noise.</summary>
    private static (byte[] Art, byte[] Mask) Square(int left, int right, int bottom, int top)
    {
        var art = new byte[Size * Size * 4];
        var mask = new byte[Size * Size * 4];
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                int up = Size - 1 - y, i = (y * Size + x) * 4;
                if (x >= left && x < right && up >= bottom && up < top) { art[i] = 255; art[i + 2] = 255; art[i + 3] = 255; }
                mask[i] = 255; mask[i + 3] = 255;
            }
        return (art, mask);
    }

    /// <summary>No bounce, no wave; noise at no scale and no speed: every pixel carried the same way, always - by the
    /// game's own sums, about a sixth of the picture to the right (S40, S41).</summary>
    private static JiggleParams Carried => new()
    {
        Speed = 0f, Strength = 0f, Frequency = 4f, NoiseScale = 0f, NoiseSpeed = 0f, NoiseStrength = 0.4f,
    };

    private static int Magenta(byte[] px, int w, int x0, int x1)
    {
        int n = 0;
        for (int i = 0; i < px.Length; i += 4)
        {
            int x = i / 4 % w;
            if (x >= x0 && x < x1 && px[i + 2] > 200 && px[i] > 200) n++;
        }
        return n;
    }

    /// <summary>
    /// The rule: past an empty stretch of an edge, out as far as the jiggle reaches; past art the edge cuts, nothing
    /// (the shader would draw that edge's own pixels over again, all the way out); a stretch kept short of that art by
    /// the jiggle's reach along the edge; a corner only where both its edges are empty that far along.
    /// </summary>
    [Fact]
    public void StripsGoPastEmptyStretchesOfAnEdge_NotPastArtTheEdgeCuts()
    {
        // A torso cut by the bottom edge, columns 40 to 88; every other edge pixel empty.
        var (art, _) = Square(40, 88, 0, 50);
        var strips = JiggleShader.StripsOf(art, Size, Size, Carried);
        _out.WriteLine($"reach {strips.ReachX} x {strips.ReachY}: " + string.Join("  ", Enumerable.Range(0, strips.Count)
            .Select(i => $"{strips.Rects[i * 4]},{strips.Rects[i * 4 + 1]}..{strips.Rects[i * 4 + 2]},{strips.Rects[i * 4 + 3]}")));
        Assert.Equal(PastTheEdgeRule.ReachAcross(0f, 0.4f, Size), strips.ReachX);
        Assert.True(strips.ReachX > 30, "the jiggle's reach across is short of what the noise carries: " + strips.ReachX);
        Assert.True(strips.Covers(64, Size + 2), "nothing past the empty top edge");
        Assert.True(strips.Covers(-2, 64), "nothing past the empty left edge");
        Assert.True(strips.Covers(Size + 2, Size + 2), "nothing past the top right corner, both its edges empty");
        Assert.False(strips.Covers(64, -2), "past the torso the bottom edge cuts, something is drawn");
        // Beside the torso, kept short of it by the reach along the edge, then drawn again.
        Assert.False(strips.Covers(40 - strips.ReachX + 1, -2), "drawn right up beside the art on the edge");
        Assert.True(strips.Covers(40 - strips.ReachX - 1, -2), "nothing past the empty stretch beside the torso");
        // The picture itself is always drawn; a point far past every strip never.
        Assert.True(strips.Draws(64, 64));
        Assert.False(strips.Draws(Size + strips.ReachX + 5, 64));
    }

    /// <summary>
    /// The previews' jiggle on the processor, past the picture: a square four columns short of the picture's right
    /// edge, carried right past it. On the picture the pixels are exactly those of the picture drawn alone; past it the
    /// square goes on, whole - as many of its pixels as it has; drawn alone, the picture's edge cuts it. And past an
    /// edge that cuts art (the square up to the edge), nothing is drawn: no row of that edge's pixels over again.
    /// </summary>
    [Fact]
    public void TheProcessorDrawsTheJigglePastThePicture_AndNothingPastArtTheEdgeCuts()
    {
        var p = Carried;
        var (art, mask) = Square(68, Size - 4, 32, 96);
        var strips = JiggleShader.StripsOf(art, Size, Size, p);
        int rx = strips.ReachX, ry = strips.ReachY, w = Size + 2 * rx, h = Size + 2 * ry;
        var alone = new byte[Size * Size * 4];
        JiggleShader.Render(art, mask, Size, Size, p, (1f, 1f, 1f, 1f), 0f, alone, Size, Size, new JiggleShader.Sampling(1, 1, 1));
        var past = new byte[w * h * 4];
        JiggleShader.Render(art, mask, Size, Size, p, (1f, 1f, 1f, 1f), 0f, past, w, h, new JiggleShader.Sampling(1, 1, 1), strips);

        int differ = 0;
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
                for (int c = 0; c < 4; c++)
                    if (alone[(y * Size + x) * 4 + c] != past[((y + ry) * w + x + rx) * 4 + c]) differ++;
        int square = (Size - 4 - 68) * 64, cut = Magenta(alone, Size, 0, Size), whole = Magenta(past, w, 0, w), beyond = Magenta(past, w, rx + Size, w);
        _out.WriteLine($"reach {rx} x {ry}; square {square} pixels; drawn alone {cut}, past the picture {whole} ({beyond} past its right edge); {differ} bytes on the picture differ");
        // The same sums from the same coordinates - but for a float's last bit where an output's fraction is turned
        // into one reaching past the picture, which can tip a texel at its edge.
        Assert.True(differ <= Size * Size * 4 / 500, $"on the picture {differ} bytes differ from the picture drawn alone");
        Assert.InRange(whole, square - 64, square + 64);
        Assert.True(beyond > square / 10, "nothing of the square past the picture's edge");
        Assert.True(cut < square * 0.85, $"control: drawn alone the square is not cut ({cut} of {square})");

        // The same square up to the edge itself: past that edge nothing - the edge cuts the art.
        var (atEdge, _) = Square(68, Size, 32, 96);
        var cutStrips = JiggleShader.StripsOf(atEdge, Size, Size, p);
        var atEdgePast = new byte[w * h * 4];
        JiggleShader.Render(atEdge, mask, Size, Size, p, (1f, 1f, 1f, 1f), 0f, atEdgePast, w, h, new JiggleShader.Sampling(1, 1, 1), cutStrips);
        int streak = 0;
        for (int y = 32 + ry; y < 96 + ry; y++)
            for (int x = rx + Size; x < w; x++)
                if (atEdgePast[(y * w + x) * 4 + 3] > 0) streak++;
        _out.WriteLine($"the square up to the edge: {streak} pixels drawn past that edge beside it");
        Assert.Equal(0, streak);
    }

    /// <summary>
    /// The same on the graphics card (GpuAlone, the previews' with no backdrop): past the picture by the strips, its
    /// pixels the processor's - the person's shape moving by every layer, at the game's x2. Control: the card's frame a
    /// moment later is not it.
    /// </summary>
    [Fact]
    public void TheCardDrawsPastThePictureAsTheProcessorDoes()
    {
        using var card = GpuAlone.TryCreate();
        Assert.True(card != null, "no graphics card device: " + GpuDevice.SharedFailure);
        const int S = 256;
        var art = new byte[S * S * 4];
        var mask = new byte[S * S * 4];
        for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
            {
                var c = InGameSuitePacks.Looks.FigureAt(x, y);
                int i = (y * S + x) * 4;
                art[i] = c.B; art[i + 1] = c.G; art[i + 2] = c.R; art[i + 3] = c.A;
                mask[i] = (byte)(x * 255 / S); mask[i + 1] = (byte)(y * 255 / S); mask[i + 2] = 200; mask[i + 3] = 255;
            }
        var p = new JiggleParams { Speed = 3f, Strength = -0.05f, Frequency = 4f, NoiseScale = 5f, NoiseSpeed = 0.5f, NoiseStrength = 0.1f };
        var strips = JiggleShader.StripsOf(art, S, S, p);
        Assert.True(strips.Count > 0, "the figure has no empty edge to draw past");
        int w = (S + 2 * strips.ReachX) * 2, h = (S + 2 * strips.ReachY) * 2;
        var sampling = new JiggleShader.Sampling(2, 2, 1);
        const float Time = 4.4f;
        var cpu = new byte[w * h * 4];
        JiggleShader.Render(art, mask, S, S, p, (1f, 1f, 1f, 1f), Time, cpu, w, h, sampling, strips);
        var onCard = new byte[w * h * 4];
        card!.Draw(art, mask, S, S, p, (1f, 1f, 1f, 1f), Time, onCard, w, h, sampling, past: strips);
        var later = new byte[w * h * 4];
        card.Draw(art, mask, S, S, p, (1f, 1f, 1f, 1f), Time + 0.37f, later, w, h, sampling, past: strips);
        int same = 0, overOne = 0;
        for (int i = 0; i < cpu.Length; i++)
        {
            int d = Math.Abs(cpu[i] - onCard[i]);
            if (d == 0) same++;
            if (d > 1) overOne++;
        }
        int control = Enumerable.Range(0, cpu.Length).Count(i => Math.Abs(cpu[i] - later[i]) > 1);
        _out.WriteLine($"{w}x{h}: {same} of {cpu.Length} bytes the processor's, {overOne} more than a level off; a moment later {control}");
        Assert.True(control > 1000, "control: the card's frame a moment later passes for this one");
        Assert.True(overOne <= cpu.Length / 2000, $"the card is more than a level from the processor at {overOne} bytes");
        Assert.True(same > cpu.Length * 0.97, $"only {same} of {cpu.Length} bytes are the processor's");

        // And what the jiggle carries past the edge: the square carried past the right edge, on the card as on the
        // processor - whole.
        var carried = Carried;
        var (square, squareMask) = Square(68, Size - 4, 32, 96);
        var squareStrips = JiggleShader.StripsOf(square, Size, Size, carried);
        int sw = (Size + 2 * squareStrips.ReachX) * 2, sh = (Size + 2 * squareStrips.ReachY) * 2;
        var squareCpu = new byte[sw * sh * 4];
        JiggleShader.Render(square, squareMask, Size, Size, carried, (1f, 1f, 1f, 1f), 0f, squareCpu, sw, sh, sampling, squareStrips);
        var squareCard = new byte[sw * sh * 4];
        card.Draw(square, squareMask, Size, Size, carried, (1f, 1f, 1f, 1f), 0f, squareCard, sw, sh, sampling, past: squareStrips);
        int beyondCpu = Magenta(squareCpu, sw, (squareStrips.ReachX + Size) * 2, sw), beyondCard = Magenta(squareCard, sw, (squareStrips.ReachX + Size) * 2, sw);
        int off = Enumerable.Range(0, squareCpu.Length).Count(i => Math.Abs(squareCpu[i] - squareCard[i]) > 1);
        _out.WriteLine($"the square carried past the edge: {beyondCard} of its pixels past it on the card, {beyondCpu} on the processor; {off} bytes more than a level apart");
        Assert.True(beyondCard > 100, "the card drew nothing of the square past the picture's edge");
        Assert.Equal(beyondCpu, beyondCard);
        Assert.True(off <= squareCpu.Length / 2000, $"the card is more than a level from the processor at {off} bytes");
    }

    /// <summary>
    /// An NPC over a backdrop (the NPCs tab's preview over the PC's room: NpcRender.Body on the processor, GpuFrame.DrawNpc
    /// on the card): the square carried past its art's right edge is drawn there, lit as the rest of it, the card's frame
    /// the processor's. The control: without the strips, nothing of it past the art's edge.
    /// </summary>
    [Fact]
    public void An_NPC_over_a_backdrop_is_drawn_past_its_arts_edge_on_the_processor_and_the_card()
    {
        using var card = GpuFrame.TryCreate();
        Assert.True(card != null, "no graphics card device: " + GpuDevice.SharedFailure);
        var scene = new BackdropScene(PreviewBackdrop.Load(System.IO.Path.Combine(GameRun.RepoRoot(), "SMSModForge", "Resources", "Backdrops", "MyRoom")));
        scene.Prepare();
        const int N = BackdropRender.FrameSize;
        var p = Carried;
        var (art, mask) = Square(68, Size - 4, 32, 96);
        var strips = JiggleShader.StripsOf(art, Size, Size, p);
        var gi = NpcRender.Gi(scene.Backdrop);
        var giArt = new FakeGi.Art(art, Size, Size, NpcRender.Reach(scene.Backdrop.Gi, Size, Size));
        var light = new NpcLight(scene);
        float scale = NpcRender.ScreenPerArtPixel(0.79f), width = Size * scale, height = Size * scale;
        float left = scene.Left + MathF.Round((N - width) / 2f * 2f) / 2f, bottom = scene.FrameBottom + MathF.Round((N - height) / 2f * 2f) / 2f;
        int zoom = JiggleShader.GameZoom;
        var parts = BackdropRender.PostParts.All;

        float[] Body(EdgeStrips? past)
        {
            var body = new float[N * N * 4];
            NpcRender.Body(art, mask, Size, Size, p, (1f, 1f, 1f, 1f), 0f, gi, giArt, light.At, left, bottom, width, height,
                           scene.Left, scene.FrameBottom, body, true, scene.Decode, zoom, past);
            return body;
        }
        // Frame pixels right of the art's right edge with any of the NPC in them.
        int artRight = (int)MathF.Ceiling(left + width - scene.Left) + 1;
        int PastIt(float[] body)
        {
            int n = 0;
            for (int y = 0; y < N; y++)
                for (int x = artRight; x < N; x++)
                    if (body[(y * N + x) * 4 + 3] > 0.5f) n++;
            return n;
        }
        var withStrips = Body(strips);
        var without = Body(null);
        int past = PastIt(withStrips), pastWithout = PastIt(without);

        var cpu = new byte[N * N * 4];
        NpcRender.Compose(scene, BackdropRender.Scene(scene), new float[scene.Backdrop.BackgroundWidth * scene.Backdrop.BackgroundHeight * 4], new float[N * N],
                          parts, cpu, withStrips, null);
        var onCard = new byte[N * N * 4];
        card!.DrawNpc(scene, gi, true, light, art, null, mask, Size, Size, p, (1f, 1f, 1f, 1f), 0f, left, bottom, width, height, parts, zoom, onCard, null, strips);
        int overOne = Enumerable.Range(0, cpu.Length).Count(i => Math.Abs(cpu[i] - onCard[i]) > 1);
        _out.WriteLine($"the NPC {width:0.0} wide at {left - scene.Left:0.0}: {past} frame pixels of it past its art's edge, without the strips {pastWithout}; "
                       + $"the card's frame {overOne} bytes more than a level from the processor's");
        Assert.True(past > 20, "nothing of the square drawn past the NPC's art's edge");
        Assert.Equal(0, pastWithout);
        Assert.True(overOne <= cpu.Length / 5000, $"the card's NPC frame is more than a level from the processor's at {overOne} bytes");
    }
}
