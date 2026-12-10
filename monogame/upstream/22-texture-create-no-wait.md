> **Issue note for the owner, not a pull request.** MonoGame's CONTRIBUTING.md ("Large Language Models /
> Generative AI") prohibits contributions made with generative AI, and this note was written by an AI agent, so what
> can go upstream is an issue or a fix written by a human. The facts below are the material for that.

# Creating a texture waits for the whole queue

**Where:** `native/monogame/vulkan/MGG_Vulkan.cpp`, `MGVK_Texture_Create` (MonoGame v3.8.6).

**Problem:** the new image's transition to `VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL` is submitted through
`MGVK_ExecuteAndFreeCommandBuffer`, which waits on a fence. The submission queues behind the frames already on the GPU,
so creating a texture during play blocks the calling thread for up to a frame.

**Fix:** record the transition into the frame's command buffer when the render thread is recording one, as
`MGG_Texture_SetData` can; otherwise submit it with a fence kept in `pendingTransfers` and free it when the fence
signals. The barrier orders it before every later command in submission order.
