> **Issue note for the owner, not a pull request.** MonoGame's CONTRIBUTING.md ("Large Language Models /
> Generative AI") prohibits contributions made with generative AI, and this note was written by an AI agent, so what
> can go upstream is an issue or a fix written by a human. The facts below are the material for that.

# Vulkan device paths that fail away from one desktop GPU

**Where:** `native/monogame/vulkan/MGG_Vulkan.cpp` (MonoGame v3.8.6).

1. `ToVkFormat(MGDepthFormat)` maps `Depth24` and `Depth24Stencil8` to `VK_FORMAT_D24_UNORM_S8_UINT` on every
   platform but Apple, without asking the device. AMD GPUs do not support it as a depth attachment, so any render
   target or back buffer with 24-bit depth fails there. Query `vkGetPhysicalDeviceFormatProperties` once and fall
   back to `VK_FORMAT_D32_SFLOAT_S8_UINT`.
2. `MGVK_TryAcquireSwap` passes `VK_ERROR_OUT_OF_DATE_KHR` from `vkAcquireNextImageKHR` to `VK_CHECK_RESULT`, which
   only asserts; release builds then render and present with an undefined image index. The acquisition runs while the
   frame is being prepared and the recreation waits for the device and prepares it again, so it is simplest deferred
   (for example to the next `BeginFrame`), and the frame needs a back buffer to draw into meanwhile.
3. Buffers created with `VMA_MEMORY_USAGE_CPU_TO_GPU` are written through their mapping without
   `vmaFlushAllocation`; requiring `VK_MEMORY_PROPERTY_HOST_COHERENT_BIT` is the simplest fix.
4. The instance requests `VK_API_VERSION_1_0` but calls `vkGetPhysicalDeviceFeatures2` (core 1.1), and the
   allocator is created without `vulkanApiVersion`.
5. `depthClampEnable` and `VK_POLYGON_MODE_LINE` are used and BC formats created without enabling `depthClamp`,
   `fillModeNonSolid` and `textureCompressionBC`.
6. `MGG_GraphicsDevice_GetBackBufferData` waits on the frame's image-acquired semaphore even when an earlier submission
   already waited on it, and signals the image's render-complete semaphore, which `Present` signals again.
