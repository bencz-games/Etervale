// The effect of IndirectDrawRepro (Program.cs lists the checks): a column of the target per draw command, its value
// read by the vertex shader from Values at the command's instance (SV_InstanceID counts from its first instance); a
// compute pass that writes eight commands and the number to draw.
cbuffer Params : register(b0)
{
    uint DrawCount;     // Commands: the count it writes
    uint3 Padding;
};

StructuredBuffer<float> Values : register(t0);
RWByteAddressBuffer Commands : register(u0);
RWByteAddressBuffer Count : register(u1);

struct VsIn
{
    float4 Position : POSITION0;
    float2 Uv : TEXCOORD0;
};

struct VsOut
{
    float4 Position : SV_Position;
    nointerpolation float Value : TEXCOORD0;
};

VsOut VS_Column(VsIn i, uint instance : SV_InstanceID)
{
    VsOut o;
    o.Position = i.Position;
    o.Value = Values[instance];
    return o;
}

float4 PS_Column(VsOut i) : SV_Target0
{
    return float4(i.Value, 0, 0, 1);
}

// Command c draws column c (six indices from 6c) as instance c.
[numthreads(8, 1, 1)]
void CS_Commands(uint3 id : SV_DispatchThreadID)
{
    uint c = id.x;
    uint offset = c * 20;
    Commands.Store(offset, 6);
    Commands.Store(offset + 4, 1);
    Commands.Store(offset + 8, 6 * c);
    Commands.Store(offset + 12, 0);
    Commands.Store(offset + 16, c);
    if (c == 0)
    {
        Count.Store(0, DrawCount);
    }
}

technique Column { pass P0 { VertexShader = compile vs_6_0 VS_Column(); PixelShader = compile ps_6_0 PS_Column(); } }
technique Commands { pass P0 { ComputeShader = compile cs_6_0 CS_Commands(); } }
