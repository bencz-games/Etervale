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
render pass), as `MGG_Texture_SetData`'s uploads do, and the texture counts as used and uploaded by that frame
(`frame`, `uploadFrame`), so its destruction waits for the frame and `GetData` flushes the frame first; an in-frame
`SetData` now marks `frame` too, which it did not. Elsewhere the transition is submitted with a fence and kept in
`pendingTransfers`, which `MGVK_CleanupPendingTransfers` retires without waiting. Later draws wait for the barrier (its
vertex and fragment stages, the later submissions in its second scope); later uploads and transitions of the image are
ordered after it as layout transitions of one image are.

Contract: a texture created on the render thread during a frame is filled from that thread. Another thread's `SetData`
would be submitted at once, ahead of the frame that holds the creation's transition, which would then discard it.

## Test

Windows, GTX 1050 Ti: the render benchmark's 278 texture uploads take 36–38 ms of the render thread instead of 79.5;
the suite, the actor and character-select look checks, the weather captures and `TextureLoadRepro`, `StateCacheRepro`,
`ComputeRepro` and `DepthSurfaceRepro` pass. Linux and macOS were not run.
