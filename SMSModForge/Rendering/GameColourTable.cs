using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace SMSModForge.Rendering;

/// <summary>
/// The game's colour as a table: what Beautify's look and the room's grading make of each colour, at the middle of
/// the screen (2.0.0, Arco's visual round 2, the Map tab's preview: "extremely laggy"). The map's preview put the
/// game's look over the map by capturing the window's picture of it five times a second or more and working the look
/// out over it - at the window's size, on the window's own thread. Measured at the game's map: the look is a shift of
/// colour, the same at the screen's middle and its edges (28 levels darker at both; the vignette and the bloom add next
/// to nothing over the map's dark colours). So the colours are put through the look once, into a table, and what is
/// drawn is looked up in it as it is painted; the map, framed by nothing, takes no vignette.
/// <para/>
/// 33 levels a channel, read between them (trilinear): sRGB in, sRGB out, straight (not premultiplied) colour.
/// </summary>
public sealed class GameColourTable
{
    private const int N = 33;
    private readonly byte[] _out;   // B, G, R per entry; entry (r, g, b) at ((b * N + g) * N + r)

    private GameColourTable(byte[] table) { _out = table; Id = System.Threading.Interlocked.Increment(ref _made); }

    private static int _made;

    /// <summary>Which table this is, for what is kept drawn in it.</summary>
    public int Id { get; }

    private static readonly ConditionalWeakTable<BackdropScene, GameColourTable> Made = new();

    /// <summary>The table of a scene's look (its post-processing settings and grading): made once.</summary>
    internal static GameColourTable Of(BackdropScene scene) => Made.GetValue(scene, Make);

    private static GameColourTable Make(BackdropScene scene)
    {
        int vw = N * N, vh = N;
        var view = new byte[vw * vh * 4];
        for (int b = 0; b < N; b++)
            for (int g = 0; g < N; g++)
                for (int r = 0; r < N; r++)
                {
                    // A row a blue level, g * N + r along it.
                    int i = (b * vw + g * N + r) * 4;
                    view[i] = Level(b); view[i + 1] = Level(g); view[i + 2] = Level(r); view[i + 3] = 255;
                }
        var output = new byte[view.Length];
        // Every pixel at the screen's middle: uv = (0.5, 0.5) whatever x and y.
        GamePost.LookOverView(null, new GamePost.Target(1, 1), view, vw, vh, 0f, 0.5f, 0f, 0.5f,
                              scene.Backdrop.Post, scene.Backdrop.GradingTable, scene.Decode,
                              new BackdropRender.PostParts(false, false, true), new GamePost.Work(), output);
        var table = new byte[N * N * N * 3];
        for (int b = 0; b < N; b++)
            for (int g = 0; g < N; g++)
                for (int r = 0; r < N; r++)
                {
                    int i = (b * vw + g * N + r) * 4, o = ((b * N + g) * N + r) * 3;
                    table[o] = output[i]; table[o + 1] = output[i + 1]; table[o + 2] = output[i + 2];
                }
        return new GameColourTable(table);
    }

    private static byte Level(int i) => (byte)Math.Round(i * 255.0 / (N - 1));

    /// <summary>For each byte value: the level below it and how far it is towards the next (0..256).</summary>
    private static readonly (int Low, int Toward)[] Steps = MakeSteps();

    private static (int, int)[] MakeSteps()
    {
        var steps = new (int, int)[256];
        for (int v = 0; v < 256; v++)
        {
            double at = v * (N - 1) / 255.0;
            int low = Math.Min((int)Math.Floor(at), N - 2);
            steps[v] = (low, (int)Math.Round((at - low) * 256));
        }
        return steps;
    }

    /// <summary>A straight sRGB colour as the game shows it.</summary>
    public void Grade(ref byte b, ref byte g, ref byte r)
    {
        var (r0, tr) = Steps[r];
        var (g0, tg) = Steps[g];
        var (b0, tb) = Steps[b];
        int outB = 0, outG = 0, outR = 0;
        for (int corner = 0; corner < 8; corner++)
        {
            int dr = corner & 1, dg = (corner >> 1) & 1, db = (corner >> 2) & 1;
            int w = (dr == 1 ? tr : 256 - tr) * (dg == 1 ? tg : 256 - tg) / 256 * (db == 1 ? tb : 256 - tb);
            if (w == 0) continue;
            int o = (((b0 + db) * N + g0 + dg) * N + r0 + dr) * 3;
            outB += _out[o] * w; outG += _out[o + 1] * w; outR += _out[o + 2] * w;
        }
        // The weights add up to 256 x 256.
        b = (byte)Math.Min(255, (outB + 32768) >> 16);
        g = (byte)Math.Min(255, (outG + 32768) >> 16);
        r = (byte)Math.Min(255, (outR + 32768) >> 16);
    }

    /// <summary>Premultiplied BGRA pixels as the game shows them, in place.</summary>
    public void GradePremultiplied(byte[] px, int width, int height)
    {
        Parallel.For(0, height, y =>
        {
            int end = (y + 1) * width * 4;
            for (int i = y * width * 4; i < end; i += 4)
            {
                int a = px[i + 3];
                if (a == 0) continue;
                byte b = Straight(px[i], a), g = Straight(px[i + 1], a), r = Straight(px[i + 2], a);
                Grade(ref b, ref g, ref r);
                px[i] = (byte)((b * a + 127) / 255); px[i + 1] = (byte)((g * a + 127) / 255); px[i + 2] = (byte)((r * a + 127) / 255);
            }
        });
    }

    private static byte Straight(byte c, int a) => a == 255 ? c : (byte)Math.Min(255, (c * 255 + a / 2) / a);
}
