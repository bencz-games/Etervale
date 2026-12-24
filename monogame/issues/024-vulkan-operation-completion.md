# Vulkan operation completion

## Symptom

Resources may be reused or released after an unsuccessful
submission or synchronization operation.

## Cause

Several Vulkan return values are ignored, or checked through
assertions that can be disabled in Release. Frame preparation and
swapchain recreation can also acquire the queue and transfer mutexes
in the opposite order from a worker upload.

## Change

Require successful submission, command-buffer operations,
fence operations and blocking waits before continuing.
Pending transfer polling retains resources on VK_NOT_READY
and releases them only on VK_SUCCESS.

Unexpected results terminate with the operation name and
Vulkan result. No additional GPU waits are introduced.
Paths that need both mutexes acquire the transfer mutex before the
queue mutex. Device idle during swapchain recreation is synchronized
with queue submissions. Device-loss recovery is not implemented.

The runtime interface is unchanged.

## Test

StateCacheRepro exercises command-buffer flushing.
ComputeRepro and TextureLoadRepro exercise uploads,
readbacks and pending transfer completion.
DepthSurfaceRepro checks rendering and readback.
TransferLifetimeRepro overlaps worker texture uploads with render
target retirement and swapchain resize, then reads the uploaded texel.

Repeat with Vulkan validation enabled.
