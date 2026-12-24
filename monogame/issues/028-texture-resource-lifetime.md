# Texture and depth attachment lifetime

## Symptom

Texture retirement can release depth attachments or image
views while their owning render targets still need them.

## Cause

Private depth attachments are retired independently.
The retirement queue tracks last use but not disposal time.

## Change

Retire a render target together with its private depth image.
Track both the retirement frame and the last recorded use.

Clear future sampled and storage-image bindings without
rewriting descriptors used by recorded draws.

Destroy framebuffers before their attachment views.
Release private depth attachments after target cache removal.

Pending transfers retain their existing completion checks.
External images retain their synchronous ownership contract.

Dispose resources on the graphics thread and unbind active
render targets before disposal. External image owners must
also ensure no recorded commands still reference the image.

The runtime interface is unchanged.

## Test

StateCacheRepro renders into a temporary depth-backed target,
samples it into a persistent target and disposes it before
Present. The following frame verifies the sampled pixels.

Repeat with Vulkan validation enabled.
