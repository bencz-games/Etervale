// The sky's write into the scene's first targets (PristonSceneTargets): the colour, and in the temporal motion target
// (discarded when it is not bound) the sky's marker and depth, which the temporal resolve reprojects by the view
// direction (Passes/PostTemporal.fx).
#ifndef CORE_SCENE_SKY_HLSLI
#define CORE_SCENE_SKY_HLSLI

struct SceneOut
{
    float4 Color : SV_Target0;
    float4 Motion : SV_Target1;
};

SceneOut SkyFill(float3 radiance)
{
    SceneOut o;
    o.Color = float4(min(radiance, HdrCap), 1.0);
    o.Motion = float4(SkyMotionMarker, SkyMotionMarker, SkyDepth, SkyDepth);
    return o;
}

#endif
