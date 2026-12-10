# 022. Creating a texture does not wait for the GPU

Part: runtime.

## Symptom

Streaming a field's textures cost far more on the render thread than their uploads: in the render benchmark the 278
texture uploads of Ricarten took 79.5 ms of the render thread in all.

## Cause

`MGVK_Texture_Create` moves the new image to its shader-read layout with a command buffer it submits and then waits
for (`MGVK_ExecuteAndFreeCommandBuffer`, `vkWaitForFences`). The queue still holds the frames on the GPU, so every new
texture waited for them, up to a frame.

## Change

On the render thread while a frame records, the transition goes into the frame's command buffer (after ending its
render pass), as `MGG_Texture_SetData`'s uploads do; elsewhere it is submitted with a fence and kept in
`pendingTransfers`, which `MGVK_CleanupPendingTransfers` retires without waiting. The barrier's second scope covers
every command later in submission order, so later draws and uploads of the texture wait for it.

## Test

Windows, GTX 1050 Ti: the render benchmark's 278 texture uploads take 36–38 ms of the render thread instead of 79.5;
the suite, the actor and character-select look checks, the weather captures and `TextureLoadRepro`, `StateCacheRepro`,
`ComputeRepro` and `DepthSurfaceRepro` pass. Linux and macOS were not run.
