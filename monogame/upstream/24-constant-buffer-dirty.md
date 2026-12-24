> **Issue note for the owner, not a pull request.** MonoGame's CONTRIBUTING.md ("Large Language Models /
> Generative AI") prohibits contributions made with generative AI, and this note was written by an AI agent, so what
> can go upstream is an issue or a fix written by a human. The facts below are the material for that.

# A constant buffer written once is copied and rebound by every later draw

**Where:** `native/monogame/vulkan/MGG_Vulkan.cpp`, `MGG_GraphicsDevice_SetConstantBuffer`, `MGVK_BufferCopyAndFlush`
and the uniform copy after the descriptor update (MonoGame v3.8.6).

**Problem:** `MGG_Buffer_SetData` sets `buffer->dirty`; `SetConstantBuffer` marks the stage dirty while the bound buffer
is dirty; the copy into the frame's uniform buffer clears `dirty` on the destination only. The source never becomes
clean, so every draw after its first update rebuilds the descriptor key, searches the set cache and copies the
constants again.

**Fix:** clear the source buffer's `dirty` after copying it into the frame's uniform buffer. New render passes, pipeline
changes and flushes already mark every stage dirty, so the copy still happens whenever the destination changes.
