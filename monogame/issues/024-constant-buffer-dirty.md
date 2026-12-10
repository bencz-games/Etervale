# 024. A constant buffer is copied to the frame again only after it changes

Part: runtime.

## Symptom

Draws that bind the same constant buffers as the draw before still rebuilt their descriptor key, looked the set up and
copied every constant buffer into the frame's uniform ring. In the render benchmark's crowd of 600 actors at night the
render thread spent 21 ms a frame drawing.

## Cause

`MGG_Buffer_SetData` marks the buffer it writes (`dirty`) and `MGG_GraphicsDevice_SetConstantBuffer` marks the stage
dirty when the bound buffer is dirty, but the copy into the ring (`MGVK_BufferCopyAndFlush`) cleared the flag of its
destination, the ring, never of the source. A constant buffer written once stayed dirty, so every later draw that bound
it took the full descriptor and copy path.

## Change

`MGVK_BindShaderResources` clears the source buffer's flag once its content is in the ring. A new render pass, a
pipeline change and a flush (`MGVK_EnsureUniformSpace`) mark every stage dirty, so the ring always holds what is bound;
a renamed buffer marks the stages that bind it. The inherited note on a full ring is answered there:
`MGVK_EnsureUniformSpace` keeps a megabyte free before every draw.

## Test

Windows, GTX 1050 Ti, render benchmark, Ricarten at night: with 600 actors the draw time falls from 21.1 to 17.8 ms and
the frame rate rises from 43.3 to 50.7 FPS (GPU 19.0 to 16.2 ms); with 150 actors the draw time falls from 4.67 to 4.50 ms.
The weather and sky captures are identical with and without the change; `StateCacheRepro` (draws that change only
pixel-shader constants), the other three verification programs, the look checks and the suite pass. Linux and macOS were
not run.
