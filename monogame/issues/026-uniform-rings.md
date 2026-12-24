# 026. A frame whose constants outgrow its uniform ring goes on in another ring

Part: runtime.

## Symptom

In the render benchmark's crowd of 600 actors the frame's constants (a skinned draw copies about 6.5 KB, in the
pre-pass, the lit pass, every refreshed cascade and every lamp face) outgrew the frame's 32 MB uniform ring. At night,
with lamp shadows, every frame did: each submitted the commands recorded so far and waited for the GPU to finish them
before going on, and the render thread spent 19 ms a frame drawing (48 FPS). Whether a noon frame crossed the limit
depended on how many cascades it refreshed, so the same scene ran at 67 or 77 FPS.

## Cause

`MGVK_EnsureUniformSpace` kept one ring per frame and, when less than a megabyte was left, flushed and waited
(`MGVK_FlushCommands`) so the ring could start over.

## Change

- `MGVK_Frame` keeps its rings (`rings`, `ring`); `uniforms` is the current one. `MGVK_PrepareFrame` starts every frame
  in its first ring, creating it the first time.
- When a ring is full the frame goes on in its next ring, created the first time a frame needs it and then kept
  (`MGVK_AddUniformRing`, logged once per ring added to a frame in flight). The pipeline is marked dirty, so every stage
  copies its constants into the new ring.
- The descriptor set key and hash hold the ring beside the frame index for a shader with constants, so a set written
  for one ring is never found for another; a shader without constants keeps one set for every ring.
- Each frame in flight keeps at most `MGVK_MaxUniformRings` (four, 128 MB; 256 MB with two frames in flight), from the
  first frame that needed them until the frames are recreated. Past them (a capture that draws the scene many times
  before one Present) the commands so far are still submitted and waited for, with a message, and the frame starts over
  in its first ring.

Keeping bound descriptor sets across pipelines of the same program was also measured on top of this (the next
candidate for the per-draw cost): no difference (75.5 against 75.5 FPS at noon, 68.7 against 68.6 at night with 600
actors), so it is not part of the change.

## Test

Windows, GTX 1050 Ti:
- The weather and sky captures are bit-identical with and without the change, and with 2 MB rings, which switch rings
  on nearly every draw and reach the four-ring limit and its flush.
- Render benchmark, Ricarten with 600 actors, measured back to back: night 48.1 to 68.7 FPS (draw 19.2 to 10.3 ms, the
  interval's 99th percentile 26 to 15.9 ms), noon 67.6 to 75.5 FPS; the night frames keep two rings.
- The fork's four verification programs pass. Linux and macOS (MoltenVK) were not run.
