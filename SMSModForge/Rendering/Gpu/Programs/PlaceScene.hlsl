// A place's scene drawn by the graphics card (1.10.0): what the place preview's world layer holds -
// the level's art, its objects, its NPCs, their tints and shadows - as WPF draws it, picture by
// picture in the scene's order: premultiplied colour in the screen's own bytes (sRGB), each picture
// over what is under it. Beside it, the lit mask (PlacePreview.WithSilhouettes): every picture's
// silhouette, white where its material is lit and black where it is not. The game's particles (a pack place's
// seagulls, PlacePreview.Ambience; the weather, PlacePreview.Weather) are drawn with their materials' own blends -
// multiplied, added, over - and in linear light, as the game's URP blends them, through an sRGB view of the same
// canvas; nothing else is. Their pictures are read as the game reads them (its filter, its smaller copies), and the
// snow's procedural glow is worked out at each pixel as the game's program works it out. And a third target: the light
// the unlit particles give (the weather's rain and snow), in linear light - what each adds, less what is drawn over it
// covers - which PlaceLit keeps from the place's lights.
// GpuPlaceSceneTests holds the picture to the processor's (the preview's own capture).

cbuffer ItemBuf : register(b0)
{
    float4 ClipX;        // where the picture's corner (u, v in 0..1) lands: x = ClipX.x u + ClipX.y v + ClipX.z
    float4 ClipY;
    float4 Tint;         // a tint's colour (as the screen's bytes, straight) and alpha; a particle's colour
    float Opacity;
    uint Kind;           // 0 the picture; 1 its alpha filled with Tint; 2 a particle: the picture times Tint, blended as Blend says
    uint Sampling;       // 0 the nearest texel, 1 between four, 2 between four of its smaller copies, 3 the nearest of itself;
                         // a particle's picture with smaller copies as the game reads it: 4 Bilinear, 5 Trilinear, 6 Point
    uint FromBytes;      // the picture is a shader's, still on the card: a buffer of BGRA bytes
    uint BytesW;
    uint BytesH;
    uint Lit;            // in the lit mask: 0 not drawn, 1 lit, 2 unlit
    uint BlendMode;      // a particle's material: 0 over, 1 added, 2 multiplied, 3 over (premultiplied) - the blend state set to match
    float4 Edge;         // x, y: a pixel of the target in the picture's own u and v - how far past its sides it is drawn;
                         // z: a particle's colour scale (its glow's HDR multiplier); w: the copy of its picture read (4-6)
    float4 Cell;         // the part of the picture drawn, from its top left (u0, v0, u1, v1): all of it, or a sheet's cell
    float4 Glow;         // a particle's procedural glow: x its power (0, 2, 4, 8; below 0: none, its picture is drawn),
                         // y Circle Min, z Circle Max, w Max Value (GameParticleSystem.GlowSettings)
    float4 Ribbon;       // a trail's ribbon (Kind 3): x where its vertices start (uint), y how many copies of its picture the game
                         // has (uint), z its dissolve's smoothness (0: none), w its dissolve's flags (uint: 1 double, 2 inverted)
};

Texture2D<float4> Picture : register(t0);     // premultiplied, rows from the top
StructuredBuffer<uint> Bytes : register(t1);  // premultiplied BGRA, rows from the top
StructuredBuffer<float4> Ribbons : register(t2);  // the frame's ribbons' vertices, two each: (x, y on the canvas, u, y in the
                                                  // picture), (colour in linear light, alpha) - PlaceFrame.Ribbons
SamplerState NearestTexel : register(s0);
SamplerState FourTexels : register(s1);
SamplerState SmallerCopies : register(s2);
SamplerState CopyBetweenFour : register(s3);  // one copy, the nearest the size drawn: between its four nearest texels
SamplerState CopyNearest : register(s4);      // one copy, the nearest the size drawn: its nearest texel

struct Corner
{
    float4 pos : SV_Position;
    float2 uv : TEXCOORD0;
    float4 colour : TEXCOORD1;   // a ribbon's vertex colour (linear light) and alpha; white for anything else
};

// Four corners, a strip: (0,0) (1,0) (0,1) (1,1) - each a pixel past the picture's own side, so the pixels its
// edge only partly covers are drawn too (Pixel gives them their share). A ribbon's vertices are its own, by number: the
// strip of its pairs, the game's mesh's triangles, not drawn past its sides (the game draws its trails with no softened edge).
Corner Vertex(uint id : SV_VertexID)
{
    Corner o;
    if (Kind == 3u)
    {
        uint at = asuint(Ribbon.x) + id;
        float4 p = Ribbons[at * 2u], c = Ribbons[at * 2u + 1u];
        o.pos = float4(ClipX.x * p.x + ClipX.z, ClipY.y * p.y + ClipY.z, 0.0f, 1.0f);
        o.uv = p.zw;
        o.colour = c;
        return o;
    }
    float2 c = float2((float)(id & 1u), (float)(id >> 1));
    c = lerp(-Edge.xy, 1.0f + Edge.xy, c);
    o.pos = float4(ClipX.x * c.x + ClipX.y * c.y + ClipX.z, ClipY.x * c.x + ClipY.y * c.y + ClipY.z, 0.0f, 1.0f);
    o.uv = c;
    o.colour = float4(1.0f, 1.0f, 1.0f, 1.0f);
    return o;
}

// The Cartoon FX Ubershader's dissolve (GameParticleSystem.TrailDissolve.Alpha, its Universal2D program p1_ps_71 read from the
// game) at the trail's (u, v) - its TEXCOORD1 the trail's own uv (u, v, 0, 0), measured - for a pixel of alpha a.
float Step01(float t)
{
    t = saturate(t);
    return t * t * (t * -2.0f + 3.0f);
}

float DissolveAlpha(float u, float v, float a)
{
    float s = Ribbon.z;
    uint flags = asuint(Ribbon.w);
    float x = u;
    if ((flags & 2u) == 0u) x = 1.0f - x;
    float lo = x - s, k = 1.0f / ((x + s) - lo);
    float amount = u * (s * 2.0f + 1.0f) - s;
    float alpha = Step01((amount - lo) * k) * a;
    if ((flags & 1u) != 0u && v > 0.0f) alpha = saturate(alpha - Step01((amount - v - lo) * k));
    return min(alpha, 1.0f);
}

// A ribbon's picture at uv: the copy the game reads at this pixel - by the reference formula (the larger of a step along the
// target's x and one along its y, in texels: PlaceItem.CopyLod), its mapping straight on each triangle - never past its last.
float4 RibbonRead(float2 uv)
{
    uint pw, ph, levels;
    Picture.GetDimensions(0u, pw, ph, levels);
    float2 size = float2((float)pw, (float)ph);
    float lod = log2(max(max(length(ddx(uv) * size), length(ddy(uv) * size)), 1e-9f));
    float last = (float)min(max(asuint(Ribbon.y), 1u), levels) - 1.0f;
    if (Sampling == 1u) return Picture.SampleLevel(FourTexels, uv, 0.0f);
    if (Sampling == 3u) return Picture.SampleLevel(NearestTexel, uv, 0.0f);
    if (Sampling == 5u) return Picture.SampleLevel(SmallerCopies, uv, clamp(lod, 0.0f, last));
    float copy = clamp(floor(lod + 0.5f), 0.0f, last);
    if (Sampling == 6u) return Picture.SampleLevel(CopyNearest, uv, copy);
    return Picture.SampleLevel(CopyBetweenFour, uv, copy);
}

float4 ByteAt(int x, int y)
{
    x = clamp(x, 0, (int)BytesW - 1);
    y = clamp(y, 0, (int)BytesH - 1);
    uint p = Bytes[(uint)y * BytesW + (uint)x];
    return float4((float)((p >> 16) & 255u), (float)((p >> 8) & 255u), (float)(p & 255u), (float)(p >> 24)) / 255.0f;
}

float4 Read(float2 uv)
{
    if (FromBytes != 0u)
    {
        float fx = uv.x * (float)BytesW, fy = uv.y * (float)BytesH;
        if (Sampling == 0u) return ByteAt((int)floor(fx), (int)floor(fy));
        fx -= 0.5f; fy -= 0.5f;
        float x0 = floor(fx), y0 = floor(fy);
        float ax = fx - x0, ay = fy - y0;
        float4 top = lerp(ByteAt((int)x0, (int)y0), ByteAt((int)x0 + 1, (int)y0), ax);
        float4 bottom = lerp(ByteAt((int)x0, (int)y0 + 1), ByteAt((int)x0 + 1, (int)y0 + 1), ax);
        return lerp(top, bottom, ay);
    }
    // The nearest texel under the pixel's centre. (WPF works a picture's reading points out in fixed-point steps,
    // and where one falls on the line between two texels - art drawn at a whole number of pixels a texel, an
    // object placed on a half pixel - it can take the other: lines a pixel wide along those texels' sides, at up
    // to 1.3% of a level's pixels, measured over the game's levels. No one offset matches it: a 256th of a
    // pixel along made the Bath the same and the Air Duct worse.)
    if (Sampling == 0u) return Picture.Sample(NearestTexel, uv);
    if (Sampling == 1u) return Picture.Sample(FourTexels, uv);
    // The nearest texel of the picture itself, never a smaller copy: as the game reads the seagulls' picture (Point, none smaller).
    if (Sampling == 3u) return Picture.SampleLevel(NearestTexel, uv, 0.0f);
    // A particle's picture with smaller copies, as the game reads it (its filter, read from the game: the weather's Bilinear):
    // the copy GpuPlaceScene picked for the quad's size on this target (PlaceItem.CopyLod, never past the game's last copy) -
    // the same WPF picks, where the GPU's own pick is each maker's approximation.
    if (Sampling == 4u) return Picture.SampleLevel(CopyBetweenFour, uv, Edge.w);
    if (Sampling == 5u) return Picture.SampleLevel(SmallerCopies, uv, Edge.w);
    if (Sampling == 6u) return Picture.SampleLevel(CopyNearest, uv, Edge.w);
    return Picture.Sample(SmallerCopies, uv);
}

// The sRGB curve, from the screen's bytes to linear light (the curve the canvas's sRGB view uses the other way).
float3 ToLinear(float3 c)
{
    float3 low = c / 12.92f;
    float3 high = pow(max((c + 0.055f) / 1.055f, 0.0f), 2.4f);
    return lerp(high, low, (float3)(c <= 0.04045f));
}

struct Drawn
{
    float4 colour : SV_Target0;
    float4 lit : SV_Target1;
    float4 unlit : SV_Target2;   // the unlit particles' light (only bound while there is some)
};

// A particle's light given (or taken) at this pixel - its alpha a, its picture's colour and its own in linear light - into the
// three targets as its material blends (Kind 2 and 3 alike).
Drawn GameLight(float a, float3 texLinear, float3 tintLinear)
{
    Drawn o;
    o.lit = float4(0.0f, 0.0f, 0.0f, 0.0f);   // multiplied, added and unlit over keep the lit mask as it was (their blend state)
    if (BlendMode == 2u)
    {
        // Mobile/Particles/Multiply: what is there times lerp(white, texture x colour, a); the blend state multiplies -
        // the unlit light there too.
        o.colour = float4(1.0f - a + a * texLinear * tintLinear, 1.0f);
        o.unlit = o.colour;
        return o;
    }
    // Over (alpha, premultiplied) or added: the texture x colour, premultiplied by a. An unlit particle's own light goes
    // into the unlit light too; a lit one's does not (the lights light it with what is there).
    float3 light = texLinear * tintLinear * a;
    o.colour = float4(light, a);
    if (BlendMode == 1u)
    {
        o.unlit = Lit == 2u ? float4(light, 0.0f) : float4(0.0f, 0.0f, 0.0f, 0.0f);   // added to it (One, One)
        return o;
    }
    o.unlit = Lit == 2u ? float4(light, a) : float4(0.0f, 0.0f, 0.0f, a);       // over it: what it covers goes
    if (Lit == 1u) o.lit = float4(a, a, a, a);                                       // a lit one: lit as a lit picture
    return o;
}

// A trail's ribbon: its picture's copy at this pixel times its vertex colour (linear light already, as the game's mesh has it)
// and the material's colour scale (Tint: its HDR multiplier and, for the drops, its lighting's zero), its alpha through its
// dissolve - the whole of each pixel its triangles' centres fall in, no edge softened (the game's mesh is drawn so).
Drawn RibbonPixel(Corner i)
{
    float4 p = RibbonRead(i.uv);
    float a = p.a * i.colour.a;
    if (Ribbon.z > 0.0f) a = DissolveAlpha(i.uv.x, 1.0f - i.uv.y, a);
    a *= Opacity;
    float3 texLinear = ToLinear(saturate(p.rgb / max(p.a, 1e-6f)));
    return GameLight(a, texLinear, i.colour.rgb * Tint.rgb);
}

Drawn Pixel(Corner i)
{
    if (Kind == 3u) return RibbonPixel(i);
    // How much of this pixel the picture's rectangle covers: WPF smooths a picture's own sides so (a turned
    // object's, a level's art where the view goes past it), whatever is inside read as it is.
    float2 perPixel = float2(length(float2(ddx(i.uv.x), ddy(i.uv.x))), length(float2(ddx(i.uv.y), ddy(i.uv.y))));
    float2 inside = min(i.uv, 1.0f - i.uv) / max(perPixel, 1e-12f);
    float cover = saturate(inside.x + 0.5f) * saturate(inside.y + 0.5f);
    float2 uv = saturate(i.uv);
    if (any(Cell != float4(0.0f, 0.0f, 1.0f, 1.0f)))
    {
        // A sheet's cell, read no nearer its sides than half a texel: never from the cell beside it.
        uint pw, ph;
        Picture.GetDimensions(pw, ph);
        float2 inset = 0.5f / float2(max(pw, 1u), max(ph, 1u));
        uv = clamp(lerp(Cell.xy, Cell.zw, uv), Cell.xy + inset, Cell.zw - inset);
    }
    float4 p = Read(uv) * cover;
    Drawn o;
    if (Kind == 1u)
    {
        float a = p.a * Opacity * Tint.a;
        o.colour = float4(Tint.rgb * a, a);
        o.lit = float4(0.0f, 0.0f, 0.0f, 0.0f);
        o.unlit = float4(0.0f, 0.0f, 0.0f, a);   // what it covers of the unlit light goes, as of the colour
        return o;
    }
    if (Kind == 2u)
    {
        // A particle, drawn in LINEAR light as the game's URP blends it: into the canvas's sRGB view (GpuPlaceScene), which
        // reads what is there to linear, blends, and writes the result back as the screen's bytes. So what this gives is
        // linear too: its texture's colour (an sRGB picture, here premultiplied: p.rgb = texture x its alpha) and its
        // colour (the game's numbers, which a linear project takes to linear) through the sRGB curve; alphas as they are.
        float a;
        float3 texLinear;
        if (Glow.x >= 0.0f)
        {
            // The procedural glow (GameParticleSystem.GlowSettings.Alpha, the game's Universal2D program): no picture, a disc
            // worked out at this pixel's middle from the quad's - r in half-widths, g = max(0, 1 - r^2) squared as its power
            // says - its alpha min(1, min(30 g, 1) x clamp(lerp(Circle Min, Circle Max, g), 0, Max Value) x the colour's).
            float2 q = i.uv * 2.0f - 1.0f;
            float g = max(0.0f, 1.0f - dot(q, q));
            if (Glow.x >= 2.0f) g *= g;
            if (Glow.x >= 4.0f) g *= g;
            if (Glow.x >= 8.0f) g *= g;
            float body = min(max(lerp(Glow.y, Glow.z, g), 0.0f), Glow.w);
            a = min(min(30.0f * g, 1.0f) * body * Tint.a, 1.0f) * Opacity;
            texLinear = float3(1.0f, 1.0f, 1.0f);
        }
        else
        {
            a = p.a * Tint.a * Opacity;
            texLinear = ToLinear(saturate(p.rgb / max(p.a, 1e-6f)));
        }
        float3 tintLinear = ToLinear(saturate(Tint.rgb)) * Edge.z;
        return GameLight(a, texLinear, tintLinear);
    }
    o.colour = p * Opacity;
    float la = p.a * Opacity;
    o.lit = Lit == 1u ? float4(la, la, la, la) : (Lit == 2u ? float4(0.0f, 0.0f, 0.0f, la) : float4(0.0f, 0.0f, 0.0f, 0.0f));
    o.unlit = float4(0.0f, 0.0f, 0.0f, o.colour.a);   // what it covers of the unlit light goes, as of the colour
    return o;
}
