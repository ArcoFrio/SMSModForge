using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using SMSModForge.Model;
using SMSModForge.Shared;

namespace SMSModForge.Rendering;

/// <summary>
/// A wallpaper that moves, as the PC shows it (2.0.0): its picture and its layers, each where the mouse has it and
/// jiggled where its mask says, under the desktop's icons. Mixed in linear light, as the game mixes
/// (<see cref="UiCompositor.Blend"/>), at the size it is drawn at. What stands still is drawn by
/// <see cref="GameDesktop"/> alone, at the game's size.
/// </summary>
public sealed class WallpaperScene
{
    /// <summary>One picture of it: the wallpaper's own, or a layer's.</summary>
    public sealed class Sheet
    {
        /// <summary>In linear light, premultiplied, rows from the top, <see cref="W"/> by <see cref="H"/>.</summary>
        internal Vector4[] Pixels = Array.Empty<Vector4>();
        internal int W, H;

        public double Move;

        /// <summary>The mask of what jiggles: straight BGRA, rows from the top, <see cref="MaskW"/> by <see cref="MaskH"/>; null for none.</summary>
        public byte[]? Mask;
        public int MaskW, MaskH;
        public JiggleParams Jiggle = new();

        /// <summary>The picture now: premultiplied BGRA, rows from the top (a GIF's frame, or the still). One much finer than
        /// <paramref name="across"/> pixels, what it is drawn at, is kept at that: read between its pixels, a picture made
        /// that much smaller would sparkle.</summary>
        public void Show(byte[] bgra, int w, int h, int across)
        {
            if (w > across * 1.25)
            {
                Shrink(bgra, w, h, across, Math.Max(1, (int)Math.Round(h * (double)across / w)));
                return;
            }
            if (Pixels.Length != w * h) Pixels = new Vector4[w * h];
            W = w; H = h;
            var to = Pixels;
            Parallel.For(0, h, y =>
            {
                for (int i = y * w, end = i + w; i < end; i++) to[i] = Light(bgra, i * 4);
            });
        }

        /// <summary>Each pixel the mean, in light, of those it stands for.</summary>
        private void Shrink(byte[] bgra, int w, int h, int tw, int th)
        {
            if (Pixels.Length != tw * th) Pixels = new Vector4[tw * th];
            W = tw; H = th;
            var to = Pixels;
            Parallel.For(0, th, y =>
            {
                double y0 = (double)y * h / th, y1 = (double)(y + 1) * h / th;
                for (int x = 0; x < tw; x++)
                {
                    double x0 = (double)x * w / tw, x1 = (double)(x + 1) * w / tw;
                    var sum = Vector4.Zero;
                    float share = 0;
                    for (int sy = (int)y0; sy < Math.Min(h, Math.Ceiling(y1)); sy++)
                    {
                        float down = (float)(Math.Min(y1, sy + 1) - Math.Max(y0, sy));
                        for (int sx = (int)x0; sx < Math.Min(w, Math.Ceiling(x1)); sx++)
                        {
                            float part = down * (float)(Math.Min(x1, sx + 1) - Math.Max(x0, sx));
                            if (part <= 0) continue;
                            sum += Light(bgra, (sy * w + sx) * 4) * part;
                            share += part;
                        }
                    }
                    to[y * tw + x] = share > 0 ? sum / share : default;
                }
            });
        }
    }

    private static readonly float[] ToLinear = MakeToLinear();
    private static readonly byte[] ToStored = MakeToStored();

    private static float[] MakeToLinear()
    {
        var made = new float[256];
        for (int i = 0; i < 256; i++)
        {
            double c = i / 255.0;
            made[i] = (float)(c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4));
        }
        return made;
    }

    // Fine enough that no stored value is missed: near black a step of one is 0.0003 of the light.
    private const int Steps = 1 << 14;

    private static byte[] MakeToStored()
    {
        var made = new byte[Steps + 1];
        for (int i = 0; i <= Steps; i++)
        {
            double l = (double)i / Steps, c = l <= 0.0031308 ? l * 12.92 : 1.055 * Math.Pow(l, 1 / 2.4) - 0.055;
            made[i] = (byte)Math.Clamp(Math.Round(c * 255), 0, 255);
        }
        return made;
    }

    /// <summary>A stored pixel (premultiplied by its alpha after the sRGB curve, as every buffer here is) as premultiplied light.</summary>
    private static Vector4 Light(byte[] bgra, int at)
    {
        int a = bgra[at + 3];
        if (a == 0) return default;
        if (a == 255) return new Vector4(ToLinear[bgra[at]], ToLinear[bgra[at + 1]], ToLinear[bgra[at + 2]], 1f);
        float alpha = a / 255f;
        return new Vector4(ToLinear[Straight(bgra[at], a)] * alpha, ToLinear[Straight(bgra[at + 1], a)] * alpha,
                           ToLinear[Straight(bgra[at + 2], a)] * alpha, alpha);
    }

    private static int Straight(int value, int alpha) => Math.Min(255, (value * 255 + alpha / 2) / alpha);

    /// <summary>
    /// Draws it: <paramref name="sheets"/> from the back, then <paramref name="over"/> (the desktop's icons and bar, the
    /// output's size, or null), into <paramref name="output"/>: opaque BGRA, rows from the top. The mouse is 0 to 1 across
    /// and up the screen.
    /// </summary>
    public static void Draw(IReadOnlyList<Sheet> sheets, Sheet? over, double mouseX, double mouseY, double time, byte[] output, int width, int height)
    {
        var placed = new (Sheet Sheet, float Scale, float Right, float Up, JiggleShader.Frame? Jiggle)[sheets.Count];
        for (int i = 0; i < sheets.Count; i++)
        {
            var s = sheets[i];
            WallpaperMotion.Offset((float)s.Move, (float)mouseX, (float)mouseY, out float right, out float up);
            placed[i] = (s, WallpaperMotion.Scale((float)s.Move), right / WallpaperMotion.ScreenWidth, up / WallpaperMotion.ScreenHeight,
                         s.Mask != null ? new JiggleShader.Frame(s.Jiggle, (float)time) : null);
        }

        Parallel.For(0, height, y =>
        {
            float sv = 1f - (y + 0.5f) / height;
            int at = y * width * 4;
            for (int x = 0; x < width; x++, at += 4)
            {
                float su = (x + 0.5f) / width;
                var light = new Vector4(0, 0, 0, 1);   // behind a picture with holes in it the screen is black
                for (int i = 0; i < placed.Length; i++)
                {
                    ref var p = ref placed[i];
                    var s = p.Sheet;
                    if (s.W == 0) continue;
                    float u = 0.5f + (su - 0.5f - p.Right) / p.Scale, v = 0.5f + (sv - 0.5f - p.Up) / p.Scale;
                    if (p.Jiggle is { } jiggle && s.Mask is { } mask)
                    {
                        var m = MaskAt(mask, s.MaskW, s.MaskH, u, v);
                        var (du, dv) = jiggle.Offset(m.Z, m.Y, m.X, m.W, u, v);
                        u += du;
                        v += dv;
                    }
                    var c = Sample(s, u, v);
                    light = c + light * (1f - c.W);
                }
                if (over != null && over.W == width && over.H == height)
                {
                    var c = over.Pixels[y * width + x];
                    light = c + light * (1f - c.W);
                }
                output[at] = ToStored[(int)(Math.Clamp(light.X, 0f, 1f) * Steps + 0.5f)];
                output[at + 1] = ToStored[(int)(Math.Clamp(light.Y, 0f, 1f) * Steps + 0.5f)];
                output[at + 2] = ToStored[(int)(Math.Clamp(light.Z, 0f, 1f) * Steps + 0.5f)];
                output[at + 3] = 255;
            }
        });
    }

    /// <summary>The mask at (u, v), between its four nearest pixels: it is far coarser than the picture. B, G, R, A, 0 to 1.</summary>
    private static Vector4 MaskAt(byte[] mask, int w, int h, float u, float v)
    {
        float x = u * w - 0.5f, y = (1f - v) * h - 0.5f;
        float fx = MathF.Floor(x), fy = MathF.Floor(y);
        int x0 = Math.Clamp((int)fx, 0, w - 1), x1 = Math.Clamp((int)fx + 1, 0, w - 1);
        int y0 = Math.Clamp((int)fy, 0, h - 1), y1 = Math.Clamp((int)fy + 1, 0, h - 1);
        Vector4 At(int px, int py) { int i = (py * w + px) * 4; return new Vector4(mask[i], mask[i + 1], mask[i + 2], mask[i + 3]); }
        return Vector4.Lerp(Vector4.Lerp(At(x0, y0), At(x1, y0), x - fx), Vector4.Lerp(At(x0, y1), At(x1, y1), x - fx), y - fy) / 255f;
    }

    /// <summary>The picture at (u, v), v from its foot, between its four nearest pixels; past its edge, its edge.</summary>
    private static Vector4 Sample(Sheet s, float u, float v)
    {
        float x = u * s.W - 0.5f, y = (1f - v) * s.H - 0.5f;
        float fx = MathF.Floor(x), fy = MathF.Floor(y);
        int x0 = Math.Clamp((int)fx, 0, s.W - 1), x1 = Math.Clamp((int)fx + 1, 0, s.W - 1);
        int y0 = Math.Clamp((int)fy, 0, s.H - 1), y1 = Math.Clamp((int)fy + 1, 0, s.H - 1);
        float tx = x - fx, ty = y - fy;
        var top = Vector4.Lerp(s.Pixels[y0 * s.W + x0], s.Pixels[y0 * s.W + x1], tx);
        var foot = Vector4.Lerp(s.Pixels[y1 * s.W + x0], s.Pixels[y1 * s.W + x1], tx);
        return Vector4.Lerp(top, foot, ty);
    }
}
