# 021. A HalfSingle texture is one 16-bit float

Part: runtime.

## Symptom

A `Texture2D` or render target in `SurfaceFormat.HalfSingle` read back as zeros or garbage: the realistic sky's clouds,
reading their coverage pattern from such a texture, vanished.

## Cause

`ToVkFormat` in `vulkan/MGG_Vulkan.cpp` maps `MGSurfaceFormat::HalfSingle` to `VK_FORMAT_R32G32B32A32_SFLOAT`, a
16-byte texel, while the framework sizes a `HalfSingle` texel at 2 bytes (`GraphicsExtensions.GetSize`) and uploads
that many. The image holds an eighth of the data the shader expects, spread over the wrong channels.

## Change

`HalfSingle` maps to `VK_FORMAT_R16_SFLOAT`, whose sampling, linear filtering, colour attachment and blending Vulkan
requires of every device. The interface version (`MGVK_ETERVALE_RUNTIME_VERSION`, `MGG.EtervaleRuntimeVersion`) rises
to 8, so a runtime built before the change stops the framework at start instead of drawing a sky without clouds.

## Test

Windows, GTX 1050 Ti: the clouds' coverage pattern baked into a `HalfSingle` texture draws the same clouds as when it
was read from the noise volume (the weather and sky captures within 0.25 levels on average). Linux and macOS were not
run.
