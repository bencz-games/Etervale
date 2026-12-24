# Swapchain resource lifetime

## Symptom

Swapchain recreation can leave stale target references,
destroy resources out of order or access replaced frame data.

## Cause

Swapchain images and frame resources have different owners
and lifetimes. Present retains a reference to its frame
across a call that can recreate the frame vector.

## Change

Invalidate old target bindings. Destroy framebuffers before
attachment views and destroy views before the swapchain.
Swapchain images are owned by Vulkan, not VMA.

When the image count changes, recycle idle descriptor sets,
collect captures, release old command buffers and calculate
the frame index from the new image count.

Complete frame bookkeeping before recreation.

No additional blocking waits are introduced.
The runtime interface is unchanged.

## Test

StateCacheRepro alternates window dimensions during its
first eight stress frames while checking rendered pixels.

Run with Vulkan validation and exercise resize, fullscreen,
minimize and restore separately. Window resizing does not
necessarily change the swapchain image count.
