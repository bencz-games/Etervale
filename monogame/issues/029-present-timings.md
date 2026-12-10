# 029. Where Present's time goes

Parts: runtime, framework.

## Need

A frame's `Present` holds the submission of its commands, `vkQueuePresentKHR`, the wait for the GPU to finish the frame
in flight whose resources the next frame reuses, and the acquisition of the next swapchain image. Measured from the
game, `Present` is one number: 7 ms of it in a frame bound by the GPU, under 1 ms in a frame bound by the CPU, without
telling whether the CPU waited for the GPU, for the display (vertical sync) or for the driver.

## Cause

MonoGame reports nothing of the steps inside `Present`.

## Change

**Runtime** (`src/vulkan/MGG_Vulkan.cpp`): `MGG_GraphicsDevice_Present` times its submission and `vkQueuePresentKHR`,
and `MGVK_TryAcquireSwap`, which prepares the next frame at the end of it, its fence wait and its acquisition;
`MGG_GraphicsDevice_GetPresentTimings(device, timings)` writes the last `Present`'s four values in milliseconds.

**Framework** (`Graphics/GraphicsDevice.PresentTimings.cs`): `GraphicsDevice.PresentTimings`, a `PresentTimings` of
`Submit`, `QueuePresent`, `FenceWait` and `Acquire`, zero after a `Present` that had no frame to present. Under vertical
sync the wait for the display lands in the fence wait, the acquisition or `QueuePresent`, depending on the driver.

Interface version 11 (issue 002).

## Test

Windows, GTX 1050 Ti, the game's render benchmark with 600 actors: 1920x1080 bound by the GPU, present 6.84 ms of which
6.60 ms the fence wait; 800x600 bound by the CPU, present 0.74 ms of which 0.55 ms the fence wait; 800x600 under vertical
sync at 60 Hz, present 10.89 ms of which 10.71 ms the fence wait and 0.02 ms the acquisition: on this driver the frame's
submission waits for the image the display holds, so the display's wait shows as the fence's. Linux and macOS were not
run.
