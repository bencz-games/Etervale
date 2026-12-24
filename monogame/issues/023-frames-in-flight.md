# 023. Frames in flight apart from the swapchain's images, and MAILBOX without vsync

Part: runtime.

## Symptom

- The number of frames the render thread records ahead of the GPU followed the swapchain's image count: a surface whose
  minimum is three images (Wayland, MoltenVK, some drivers) ran three frames ahead, a frame more of input-to-display
  latency than two images give.
- With vsync off, a driver without `VK_PRESENT_MODE_IMMEDIATE_KHR` (Wayland, MoltenVK) presented with FIFO, which held an
  unsynchronized frame rate at the display's.

## Cause

`MGVK_CreateSwapChain` sized the frame slots (`frames`), the frame index (`frame % swapchainCount`) and every age check
of in-flight resources (discarded buffers, in-frame staging, `freeFrames`) by `swapchainCount`, and chose IMMEDIATE or
else FIFO.

## Change

- `framesInFlight` (`MGVK_FramesInFlight`, 2, at most the image count) sizes the frame slots and drives the frame index
  and the in-flight checks; the per-image render-complete semaphores stay one per image.
- The swapchain asks for `MGVK_SwapchainImages` (2) images. Three were measured in the render benchmark (Ricarten,
  vsync, windowed, at 1080p and 1440p, at noon and at night): the frame rates were the same (60, 56.6 and 54.8 FPS where
  the GPU took 17-18 ms), and the render thread's pacing at night was burstier (frames 45-46 ms apart at the 95th
  percentile instead of 18-30), so two stay.
- With vsync off and no IMMEDIATE, MAILBOX is chosen when the surface offers it.

## Test

Windows, GTX 1050 Ti: the render benchmark as above; the suite, the look checks and `TextureLoadRepro`, `StateCacheRepro`,
`ComputeRepro`, `DepthSurfaceRepro` pass. On this driver IMMEDIATE exists and the minimum is two images, so neither
fallback runs here; Linux and macOS were not run.
