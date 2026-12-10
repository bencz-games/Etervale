> **Issue note for the owner, not a pull request.** MonoGame's CONTRIBUTING.md ("Large Language Models /
> Generative AI") prohibits contributions made with generative AI, and this note was written by an AI agent, so what
> can go upstream is an issue or a fix written by a human. The facts below are the material for that.

# A frame that outgrows the uniform buffer stalls on the GPU

**Where:** `native/monogame/vulkan/MGG_Vulkan.cpp` (MonoGame v3.8.6), the per-frame uniform buffer.

**Problem:** every draw appends its constants to one 32 MB uniform buffer per frame. Upstream asserts at its end and,
in release builds, skips the copy, so the dynamic offsets point beyond the buffer (see `09-uniform-buffer-overflow.md`).
Submitting the commands so far and waiting for them before starting over (as an earlier fix here did) is correct, but
stalls the CPU on the GPU every frame of a scene that needs more, such as a crowd of skinned characters drawn into
several shadow maps.

**Fix:** keep a list of rings per frame and move to the next one (created once, then kept) when a ring is full. The
descriptor set cache key must then hold the ring as well as the frame index, since each ring is a buffer of its own.
