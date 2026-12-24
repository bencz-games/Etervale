# 038 — Compressed sampled textures

## Need

Offline texture preparation can avoid runtime decoding. Native GPU compression can also reduce the sampled image
payload. A device may support ASTC LDR but not BC; advertising DXT support unconditionally is incorrect.

## Change

The Vulkan device enables the supported BC and ASTC LDR features. BC caps are derived from supported image formats.
`GraphicsDevice.SupportsCompressedTexture2D` queries the mapped format, enabled feature, linear filtering and
sampled/transfer source/transfer destination image usage, extent, levels and layers. ASTC 4x4 linear and sRGB are
mapped separately. Unsupported compressed `Texture2D` construction is rejected before Vulkan image creation.
Other ASTC footprints, ETC2 and compressed render targets are not added by this change.

The framework validates block-aligned compressed copy regions, retaining real texel extents at the right/bottom
edges and rounding only the payload size to full blocks. This includes mip levels smaller than a block.
The runtime and framework require interface version 13.

## Verification

`runtime/repro/AstcTextureRepro` uploads constant-colour ASTC blocks for a non-block-aligned 7x5 image and its full
mip chain. It reads back the compressed bytes and renders each level to an RGBA8 target, checking linear and sRGB
sampling and alpha. Unsupported devices must reject construction. The Android probe uses the same test body in a
separate diagnostic APK. Physical tests are required before compressed game assets are enabled.
