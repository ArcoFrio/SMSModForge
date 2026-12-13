// The bust's body over a backdrop on the graphics card (1.9.1): the game's own bust program
// (GameBustProgram, generated) run at every one of the game's pixels in the preview's frame -
// zoom x zoom of them in each frame pixel (JiggleShader.GameZoom) - averaged, premultiplied, in
// linear light. BackdropRender.Body is the same on the processor, with the program cut into its
// parts; GpuBodyTests holds the two to each other.
//
// Textures are read as the processor reads them: the art and mask by the texel under the uv
// (clamped), the background bilinear in float32 (GameSampling) - so the card and the processor
// differ only by Direct3D's own rounding of division, roots and powers.

cbuffer Cb0Buf : register(b0) { float4 cb0[138]; };
cbuffer Cb1Buf : register(b1) { float4 cb1[5]; };
cbuffer FrameBuf : register(b2)
{
    int Left;            // the frame's bottom-left screen pixel
    int FrameBottom;
    int BustBottom;      // where the bust's art rect starts (screen rows from the bottom)
    int Zoom;
    float ScreenW;
    float ScreenH;
    float Silhouette;    // the intro's black silhouette, 0 for none
    uint BodyShows;
    float4 Tint;         // the vertex colour: linear rgb, alpha
    float Share;         // 1 / (Zoom * Zoom)
    uint WithSilhouette;
    int FrameW;          // the frame across (BackdropScene.Width): the bust's square and Margin each side
    int Margin;          // screen pixels the frame reaches past the bust's art each side (after 1.10.1; 0: the bust's own square)
    uint StripCount;     // the strips past the art's edges where it is drawn too (Shared/PastTheEdgeRule, as the game plugin)
    float3 Pad;
};
Texture2D<float4> Art : register(t0);          // linear rgb (the game's decode), alpha; rows from the bottom
Texture2D<float4> Mask : register(t1);         // as stored; rows from the bottom
Texture2D<float4> Background : register(t2);   // the room the fake GI reads, linear; rows from the bottom
StructuredBuffer<float4> Strips : register(t3);           // u0, v0, u1, v1 each
RWStructuredBuffer<float4> Body : register(u0);           // FrameW x N, rows from the top
RWStructuredBuffer<float4> SilhouetteOut : register(u1);

#define N 512

// On the bust's art, or in one of its strips past the edges (EdgeStrips.DrawsUv; BackdropRender.Body).
bool Draws(float u, float v)
{
    if (u >= 0.0f && u < 1.0f && v >= 0.0f && v < 1.0f) return true;
    for (uint i = 0; i < StripCount; i++)
    {
        float4 r = Strips[i];
        if (u >= r.x && u < r.z && v >= r.y && v < r.w) return true;
    }
    return false;
}

float4 PointRead(Texture2D<float4> t, float u, float v)
{
    uint w, h; t.GetDimensions(w, h);
    precise float fx = floor(u * (float)w), fy = floor(v * (float)h);
    int x = fx < 0.0f ? 0 : (fx > (float)(w - 1) ? (int)(w - 1) : (int)fx);
    int y = fy < 0.0f ? 0 : (fy > (float)(h - 1) ? (int)(h - 1) : (int)fy);
    return t.Load(int3(x, y, 0));
}

float4 BilinearRead(Texture2D<float4> t, float u, float v)
{
    uint w, h; t.GetDimensions(w, h);
    precise float fx = u * (float)w - 0.5f, fy = v * (float)h - 0.5f;
    precise float x0 = floor(fx), y0 = floor(fy);
    precise float ax = fx - x0, ay = fy - y0;
    int xa = x0 < 0.0f ? 0 : (x0 > (float)(w - 1) ? (int)(w - 1) : (int)x0);
    int xb = x0 + 1.0f < 0.0f ? 0 : (x0 + 1.0f > (float)(w - 1) ? (int)(w - 1) : (int)(x0 + 1.0f));
    int ya = y0 < 0.0f ? 0 : (y0 > (float)(h - 1) ? (int)(h - 1) : (int)y0);
    int yb = y0 + 1.0f < 0.0f ? 0 : (y0 + 1.0f > (float)(h - 1) ? (int)(h - 1) : (int)(y0 + 1.0f));
    float4 p00 = t.Load(int3(xa, ya, 0)), p10 = t.Load(int3(xb, ya, 0)), p01 = t.Load(int3(xa, yb, 0)), p11 = t.Load(int3(xb, yb, 0));
    precise float bx = 1.0f - ax, by = 1.0f - ay;
    precise float4 bottom = p00 * bx + p10 * ax;
    precise float4 top = p01 * bx + p11 * ax;
    precise float4 c = bottom * by + top * ay;
    return c;
}

float4 S0(float u, float v) { return float4(1.0f, 1.0f, 1.0f, 1.0f); }   // the bust's 2D light: the global light, white at 1
float4 S1(float u, float v) { return PointRead(Art, u, v); }
float4 S2(float u, float v) { return PointRead(Mask, u, v); }
float4 S3(float u, float v) { return BilinearRead(Background, u, v); }

#include "GameBustProgram"

// One of the game's pixels: the program's colour there (premultiplied), or none.
float4 Shade(float u, float v, float sx, float sy, float4 colour)
{
    GameInputs i;
    i.v1x = colour.x; i.v1y = colour.y; i.v1z = colour.z; i.v1w = colour.w;
    i.v2x = u; i.v2y = v; i.v2z = u; i.v2w = v;
    i.v3x = sx / ScreenW; i.v3y = sy / ScreenH; i.v3z = 0.0f; i.v3w = 1.0f;
    GameRegisters r = (GameRegisters)0;
    Program(r, i);
    if (r.Discarded) return float4(0.0f, 0.0f, 0.0f, 0.0f);
    return float4(r.o0x, r.o0y, r.o0z, r.o0w);
}

[numthreads(16, 16, 1)]
void Main(uint3 id : SV_DispatchThreadID)
{
    int x = (int)id.x, y = (int)id.y;
    if (x >= FrameW || y >= N) return;
    int G = N * Zoom;    // the game's pixels across the bust's art
    int sy = FrameBottom + (N - 1 - y);
    precise float4 sums[2] = { float4(0.0f, 0.0f, 0.0f, 0.0f), float4(0.0f, 0.0f, 0.0f, 0.0f) };
    // One loop over every program run, so the program is compiled into the kernel once.
    int runs = Zoom * Zoom * 2;
    [loop] for (int k = 0; k < runs; k++)
    {
        int which = k & 1, sample = k >> 1, sub = sample / Zoom, subX = sample % Zoom;
        if (which == 0 && BodyShows == 0u) continue;
        if (which == 1 && WithSilhouette == 0u) continue;
        precise float rowCentre = ((float)(Zoom - 1 - sub) + 0.5f) / (float)Zoom;
        precise float v = ((float)(FrameBottom + (N - 1 - y)) + rowCentre - (float)BustBottom) / (float)N;
        precise float syc = (float)sy + rowCentre;
        int gx = (x - Margin) * Zoom + subX;
        precise float u = ((float)gx + 0.5f) / (float)G;
        if (!Draws(u, v)) continue;                       // off the bust's quad and its strips: nothing drawn
        precise float sxc = (float)(Left + x) + ((float)subX + 0.5f) / (float)Zoom;
        float4 colour = which == 0 ? Tint : float4(0.0f, 0.0f, 0.0f, Tint.w * Silhouette);
        sums[which] += Shade(u, v, sxc, syc, colour);
    }
    precise float4 body = sums[0], silhouette = sums[1];
    uint o = (uint)(y * FrameW + x);
    Body[o] = body * Share;
    if (WithSilhouette != 0u) SilhouetteOut[o] = silhouette * Share;
}
