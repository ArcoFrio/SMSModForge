// The look's picture into the picture the window shows (after 1.10.1, GpuSharedPicture): the look's bytes as
// Post.hlsl's Present wrote them (BGRA, one uint a pixel, rows from the top), each into its own pixel, exactly -
// a byte b goes in as b / 255 and the B8G8R8A8 picture keeps b. GpuSharedLookTests holds it to the bytes the
// processor would have been given.

cbuffer ShowBuf : register(b0)
{
    uint LookW;
    uint3 ShowUnused;
};

StructuredBuffer<uint> Look : register(t0);

// One triangle over the whole picture: (-1, 1), (3, 1), (-1, -3) - clockwise on the screen, so drawn.
float4 ShowVertex(uint id : SV_VertexID) : SV_Position
{
    float2 uv = float2((id << 1) & 2, id & 2);
    return float4(uv * float2(2, -2) + float2(-1, 1), 0, 1);
}

float4 ShowPixel(float4 at : SV_Position) : SV_Target
{
    uint2 p = (uint2)at.xy;
    uint v = Look[p.y * LookW + p.x];
    return float4((v >> 16) & 255u, (v >> 8) & 255u, v & 255u, 255u) / 255.0;
}
