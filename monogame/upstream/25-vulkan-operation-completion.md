> Issue note for the owner, not a pull request.
> This note was prepared with AI assistance.

# Vulkan operation results and resource completion

Check queue submission and blocking synchronization results
before releasing or reusing GPU resources.

A pending fence status must retain the associated transfer.
Only successful completion authorizes resource release.
Assertions alone do not provide Release error handling.

Preserve the existing swapchain acquire and present handling.
