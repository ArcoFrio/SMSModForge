using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace SMSModForge.Rendering;

/// <summary>
/// A particle's trail as the game's mesh draws it (Task 9c: the wind's sweeps and the inside rain's drops measured in the game
/// with the bridge's particles-trails, ParticleSystemRenderer.BakeTrailsMesh): a ribbon of two vertices for each of the trail's
/// points, head first - its picture's u running from 0 at the head (the particle) to 1 at the tail by the length along it
/// (Stretch: the error of u against length was 3e-6, against the points' count 0.33); its v 1 on the side to the motion's right
/// and 0 on its left (177 of 177 wind sweeps); the two a width apart across the trail where it goes (the particle's size now,
/// times the width over the trail: 1.0000 of the size on every wind sweep; the drops 1.00 at the median, up to 3% more where
/// they turn); drawn as the strip of triangles the game's mesh is (i, i + 2, i + 1), (i + 1, i + 2, i + 3) - the same
/// triangles as a strip over the pairs. A class with no WPF object in it: the place preview's card list and its WPF drawing
/// both lay their trails out here.
/// </summary>
internal static class TrailRibbon
{
    /// <summary>One vertex: where it is on the canvas, the picture's point it shows (x the trail's u, y down from the picture's top:
    /// 1 - the game's v), and its colour (linear light, straight) and alpha - the trail's colour along it.</summary>
    internal struct Vertex
    {
        public double X, Y, U, PictureY;
        public float R, G, B, A;
    }

    /// <summary>
    /// The ribbon of one particle's trail into <paramref name="into"/> (cleared first): <paramref name="trail"/>'s points (the
    /// particle's units, Y up) put on the canvas at <paramref name="ppu"/> pixels a unit from <paramref name="originX"/>,
    /// <paramref name="originY"/> (Y down), then through <paramref name="then"/>; its width there
    /// <paramref name="width"/> (the particle's units) times the trail's width along it; its colour the particle's trail colour
    /// times the trail's along it, in linear light. Returns how many vertices (twice the points), 0 for a trail with no length.
    /// <paramref name="ahead"/> and <paramref name="uFromTail"/> are the controls of the tests that hold a trail to the game's: the
    /// trail laid ahead of the particle (mirrored through its head), its picture's u run from the tail.
    /// </summary>
    internal static int Build(GameParticleSystem.TrailSettings settings, IReadOnlyList<Point> trail, double originX, double originY, double ppu,
                              in Matrix then, double width, float r, float g, float b, float a, List<Vertex> into, bool ahead = false, bool uFromTail = false)
    {
        into.Clear();
        int n = trail.Count;
        if (n < 2) return 0;
        var at = Points;
        if (at.Length < n) at = Points = new Point[Math.Max(n, at.Length * 2)];
        for (int i = 0; i < n; i++)
        {
            double x = trail[i].X, y = trail[i].Y;
            if (ahead) { x = 2 * trail[0].X - x; y = 2 * trail[0].Y - y; }
            at[i] = then.Transform(new Point(originX + ppu * x, originY - ppu * y));
        }
        // The length along it, from the head.
        var along = Along;
        if (along.Length < n) along = Along = new double[Math.Max(n, along.Length * 2)];
        along[0] = 0;
        for (int i = 1; i < n; i++) along[i] = along[i - 1] + (at[i] - at[i - 1]).Length;
        double total = along[n - 1];
        if (!(total > 1e-9)) return 0;
        // Its width on the canvas: the transform's scale across (the drift is a move and a uniform scale at most).
        double scale = Math.Sqrt(Math.Abs(then.M11 * then.M22 - then.M12 * then.M21));
        double lr = Linear(r), lg = Linear(g), lb = Linear(b);
        var lastAcross = new Vector(0, 0);
        for (int i = 0; i < n; i++)
        {
            double u = along[i] / total;
            if (uFromTail) u = 1 - u;
            // Which way it goes there, toward its head: from the point behind to the one before (the ends from their one neighbour).
            var way = at[Math.Max(0, i - 1)] - at[Math.Min(n - 1, i + 1)];
            if (way.LengthSquared < 1e-18) way = i > 0 ? at[i - 1] - at[i] : at[i] - at[Math.Min(n - 1, i + 1)];
            // The motion's right, on the canvas (y down): the way turned a quarter clockwise.
            var across = way.LengthSquared > 1e-18 ? new Vector(-way.Y, way.X) : lastAcross;
            if (across.LengthSquared > 1e-18) across.Normalize();
            lastAcross = across;
            double half = 0.5 * width * settings.WidthAt(u) * ppu * scale;
            var (cr, cg, cb, ca) = settings.ColourAt(u);
            float vr = (float)(lr * Linear(cr)), vg = (float)(lg * Linear(cg)), vb = (float)(lb * Linear(cb)), va = (float)(a * ca);
            into.Add(new Vertex { X = at[i].X + across.X * half, Y = at[i].Y + across.Y * half, U = u, PictureY = 0, R = vr, G = vg, B = vb, A = va });
            into.Add(new Vertex { X = at[i].X - across.X * half, Y = at[i].Y - across.Y * half, U = u, PictureY = 1, R = vr, G = vg, B = vb, A = va });
        }
        return into.Count;
    }

    [ThreadStatic] private static Point[]? _points;
    [ThreadStatic] private static double[]? _along;

    private static Point[] Points { get => _points ??= new Point[64]; set => _points = value; }
    private static double[] Along { get => _along ??= new double[64]; set => _along = value; }

    /// <summary>The sRGB curve, from a colour's 0..1 (the game's numbers) to linear light, as the game's linear project takes a
    /// vertex colour (the drops' 0.4056 is the mesh's 35/255).</summary>
    internal static double Linear(double c)
    {
        c = Math.Clamp(c, 0, 1);
        return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }
}
