> **Issue note for the owner, not a pull request.** MonoGame's CONTRIBUTING.md ("Large Language Models /
> Generative AI") prohibits contributions made with generative AI, and this note was written by an AI agent, so what
> can go upstream is an issue or a fix written by a human. The facts below are the material for that.

# HalfSingle textures use a four-channel 32-bit Vulkan format

**Where:** `native/monogame/vulkan/MGG_Vulkan.cpp`, `ToVkFormat` (MonoGame v3.8.6).

**Problem:** `MGSurfaceFormat::HalfSingle` returns `VK_FORMAT_R32G32B32A32_SFLOAT` (16 bytes a texel), while
`GraphicsExtensions.GetSize` gives `SurfaceFormat.HalfSingle` 2 bytes a texel and `SetData` uploads that size. A
`HalfSingle` texture samples as zeros or mixed-up values.

**Fix:** return `VK_FORMAT_R16_SFLOAT`, which Vulkan requires to be sampled, filtered and rendered to on every device.
