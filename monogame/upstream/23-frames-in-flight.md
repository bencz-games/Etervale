> **Issue note for the owner, not a pull request.** MonoGame's CONTRIBUTING.md ("Large Language Models /
> Generative AI") prohibits contributions made with generative AI, and this note was written by an AI agent, so what
> can go upstream is an issue or a fix written by a human. The facts below are the material for that.

# Frames in flight follow the swapchain's image count, and vsync off falls back to FIFO

**Where:** `native/monogame/vulkan/MGG_Vulkan.cpp`, `MGVK_CreateSwapChain`, `MGG_GraphicsDevice_Present` (MonoGame v3.8.6).

**Problem:**
- The frame slots, the frame index and the resource ages use `swapchainCount`, so a surface whose minimum image count
  is three keeps three frames in flight, a frame more of input latency than two.
- With `syncInterval` 0 only IMMEDIATE is tried; where it is missing (Wayland, MoltenVK) FIFO caps the frame rate at the
  display's.

**Fix:** keep a separate frames-in-flight count (two, at most the image count) for the frame slots, the frame index and
the in-flight checks, with one render-complete semaphore per image; with vsync off, take MAILBOX when IMMEDIATE is
missing.
