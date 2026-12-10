# 028. Clearing a rectangle of the render targets

Parts: runtime, framework.

## Need

Etervale's shadow maps are atlases: the sun's cascades are tiles of one depth surface (issue 016) and each lamp's six
cube faces are tiles of another target, and a frame redraws only some of them. `GraphicsDevice.Clear` clears the whole
target, so each redrawn tile was cleared by drawing a full-screen triangle over its viewport with the depth test
always passing: 16.7 million depth writes for a 4096 × 4096 cascade tile, about 0.3 ms a frame of a GTX 1050 Ti with an
8192 atlas (measured by drawing the triangle twice).

## Cause

MonoGame's `Clear` has no rectangle: XNA 4 clears the whole render target whatever the viewport, and the runtime's
`MGG_GraphicsDevice_Clear` passes the targets' full size to `vkCmdClearAttachments`, which itself takes any rectangle
inside the render pass.

## Change

**Runtime** (`src/vulkan/MGG_Vulkan.cpp`): `MGG_GraphicsDevice_ClearRectangle(device, options, color, depth, stencil,
x, y, width, height)` clears the rectangle of the bound targets with `vkCmdClearAttachments`, as
`MGG_GraphicsDevice_Clear` clears all of them (both go through `MGVK_Clear`). The rectangle is clipped to the targets;
nothing is recorded when nothing of it is left.

**Framework** (`Graphics/GraphicsDevice.ClearRectangle.cs`): `GraphicsDevice.Clear(Rectangle, ClearOptions, Vector4,
float, int)`; like Vulkan's clear it ignores the viewport and the scissor rectangle.

Interface version 10 (issue 002).

## Test

`repro/DepthSurfaceRepro` (`../runtime/repro`) clears rectangles of a depth surface under a one-column viewport (the
cleared columns, one rectangle clipped to the surface and one wholly outside it are read back exactly) and of a
`Single` colour target with a 24-bit depth buffer (colour and depth, depth alone: a later draw passes the depth test
only where the depth was cleared).

Windows, GTX 1050 Ti, Ricarten with 600 actors: the sun's cascade tiles and the lamps' faces cleared this way take
the sun's shadows from 2.97 to 2.67 ms of GPU at noon and the lamps' from 1.35 to 0.82 ms at night. The weather
captures are bit-identical for the sun's cascades; with the lamps' faces, one capture differs in 279 pixels (at most 7
levels), the same image a pass that starts every face from a fresh render pass gives. Linux and macOS were not run.
