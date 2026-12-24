> Issue note for the owner, not a pull request.
> This note was prepared with AI assistance.

# Swapchain recreation and resource ownership

Destroy cached framebuffers and attachment views before
destroying their swapchain. Do not free swapchain-owned
images through the Vulkan memory allocator.

When recreation replaces frame storage, references into
the previous frame vector become invalid. Complete the
previous frame's bookkeeping before recreation.

Explicitly recycle idle descriptors and release old command
buffers when the swapchain image count changes.
