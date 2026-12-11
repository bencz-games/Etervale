// The effect of TextureTableRepro (Program.cs lists the checks): a column of the target per draw, written with what a
// stage reads from the texture table (descriptor set 2).
cbuffer Params : register(b0)
{
    uint Slot;          // the table texture a draw or dispatch reads
    uint Sampler;       // the table sampler it samples with
    float2 Uv;
    float4 Column;      // x left, y right edge of the column in clip space
};

[[vk::binding(0, 2)]] Texture2D TableTextures[];
[[vk::binding(1, 2)]] SamplerState TableSamplers[];
StructuredBuffer<uint> Slots : register(t0);
RWStructuredBuffer<float> Results : register(u0);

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

float4 ColumnPosition(float4 position)
{
    return float4(position.x > 0.0 ? Column.y : Column.x, position.y, 0.0, 1.0);
}

// The pixel shader samples the table.
VsOut VS_Plain(VsIn i)
{
    VsOut o;
    o.Position = ColumnPosition(i.Position);
    o.Value = 0.0;
    return o;
}

float4 PS_Sampled(VsOut i) : SV_Target0
{
    return float4(TableTextures[Slot].Sample(TableSamplers[Sampler], Uv).r, 0, 0, 1);
}

// The vertex shader reads the table at the slot of its indirect command's instance.
VsOut VS_Instance(VsIn i, uint instance : SV_InstanceID)
{
    VsOut o;
    o.Position = i.Position;
    o.Value = TableTextures[NonUniformResourceIndex(Slots[instance])].SampleLevel(TableSamplers[0], float2(0.25, 0.5), 0).r;
    return o;
}

float4 PS_Value(VsOut i) : SV_Target0
{
    return float4(i.Value, 0, 0, 1);
}

// Neither stage has a resource of its own: the program binds the table alone.
float4 VS_Full(VsIn i) : SV_Position
{
    return i.Position;
}

float4 PS_TableOnly(float4 position : SV_Position) : SV_Target0
{
    return float4(TableTextures[1].Load(int3(0, 0, 0)).r, 0, 0, 1);
}

[numthreads(4, 1, 1)]
void CS_Read(uint3 id : SV_DispatchThreadID)
{
    Results[id.x] = TableTextures[NonUniformResourceIndex(Slots[id.x])].Load(int3(0, 0, 0)).r;
}

technique Sampled { pass P0 { VertexShader = compile vs_6_0 VS_Plain(); PixelShader = compile ps_6_0 PS_Sampled(); } }
technique Instance { pass P0 { VertexShader = compile vs_6_0 VS_Instance(); PixelShader = compile ps_6_0 PS_Value(); } }
technique TableOnly { pass P0 { VertexShader = compile vs_6_0 VS_Full(); PixelShader = compile ps_6_0 PS_TableOnly(); } }
technique Read { pass P0 { ComputeShader = compile cs_6_0 CS_Read(); } }
