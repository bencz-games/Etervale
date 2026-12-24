# 031. Shader descriptor pools grow in blocks

Part: runtime.

Mobile GPUs should not allocate 16384 descriptor sets for every loaded shader before that shader is used.
Android allocates 256 sets per block on first use; desktop retains its initial block of 16384. Cache misses
allocate a new block when the free list is empty. Each shader owns every pool allocated for it; the retirement
path of issue 029 destroys all of them after the existing GPU-completion condition. Failed pool or set creation
is fatal, including Release. No public API changes.

## Verification

Run StateCacheRepro, ComputeRepro and TextureLoadRepro. On Android, exercise more than 256 distinct descriptor
keys while retaining their sets in flight, then retire the shader and verify validation and render output.
Compare startup and peak memory with the previous Android runtime; block capacity is not a memory measurement.
