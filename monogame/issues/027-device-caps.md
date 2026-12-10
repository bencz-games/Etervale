# 027. The device's capabilities come from the device

Part: runtime.

## Symptom

`GraphicsDevice` offered 8 vertex texture slots although the runtime keeps 16 textures and samplers for every stage:
a vertex shader reading a texture at `t11` (the game's palette atlas) failed in `TextureCollection` with an index out
of range. The other capabilities were fixed values written for one desktop GPU: anisotropy 16, 4 samples of
multisampling, DXT textures and depth clamping always supported.

## Change

`MGG_GraphicsDevice_GetCaps` reports:
- texture and vertex texture slots: the runtime's 16 (`MAX_TEXTURE_SLOTS`) within the device's per-stage sampled image
  and sampler limits; vertex buffer slots: the runtime's 8 within `maxVertexInputBindings`;
- anisotropy: `maxSamplerAnisotropy` when `samplerAnisotropy` is enabled, otherwise 1 (and no anisotropic filtering);
- multisampling: the highest count both colour and depth framebuffers support;
- DXT/S3TC and depth clamping: whether `textureCompressionBC` and `depthClamp` were enabled (issue 025);
- 24-bit depth stays supported: it takes D32F S8 where D24 S8 is missing (issue 025).

The swapchain's sample count is clamped by the same rule (`MGVK_MaxSampleCount`). The interface version rises to 9: the
game's vertex shaders read a texture at `t11`, which a runtime offering 8 vertex slots refuses at the first draw.

The two inherited notes asking for the device's own values are answered by this.

## Test

Windows, GTX 1050 Ti: the vertex shaders read the game's palette atlas at `t11`; the weather captures, the look checks,
the shader verification and the fork's four verification programs pass. Linux and macOS were not run.
