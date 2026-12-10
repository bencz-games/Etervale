> **Issue note for the owner, not a pull request.** MonoGame's CONTRIBUTING.md ("Large Language Models /
> Generative AI") prohibits contributions made with generative AI, and this note was written by an AI agent, so what
> can go upstream is an issue or a fix written by a human. The facts below are the material for that.

# Vulkan capabilities are fixed values

**Where:** `native/monogame/vulkan/MGG_Vulkan.cpp`, `MGG_GraphicsDevice_GetCaps` (MonoGame v3.8.6).

**Problem:** the capabilities are hard-coded (with two notes saying so): 8 vertex texture slots while the runtime keeps
16 texture slots for every stage, so `GraphicsDevice.VertexTextures[8..15]` throws although the runtime could bind them;
anisotropy 16, 4 samples, DXT and depth clamp reported as supported on any device.

**Fix:** derive them from `VkPhysicalDeviceLimits` and the enabled features: the runtime's slot counts within
`maxPerStageDescriptorSampledImages`, `maxPerStageDescriptorSamplers` and `maxVertexInputBindings`,
`maxSamplerAnisotropy`, the common bits of `framebufferColorSampleCounts` and `framebufferDepthSampleCounts`, and the
`textureCompressionBC` and `depthClamp` features.
