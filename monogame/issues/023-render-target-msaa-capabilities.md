# Render target multisample capabilities

## Symptom

A framebuffer sample count may be unsupported by the
colour or depth format of a render target.

## Cause

Device-wide sample limits do not describe the supported
sample counts of individual image formats.

## Change

Query the colour and depth attachment formats and intersect
their sample masks with the relevant framebuffer limits.
Select a supported count no greater than the request.

The scene retains its requested count for allocation caching.
Zero represents single-sample rendering.

The query covers single-level, single-layer 2D colour targets.
The runtime interface is version 9.

## Test

Compile-time checks cover sparse sample masks and fallback.
DepthSurfaceRepro renders and reads HDR targets requested
with zero, two and four samples.
Repeat with Vulkan validation on devices with different masks.
