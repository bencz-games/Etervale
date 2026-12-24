> Issue note for the owner, not a pull request.
> This note was prepared with AI assistance.

# Render target and attachment retirement

Private depth attachments must remain alive with their
framebuffer owner until recorded GPU work has completed.

Track the disposal frame as well as the latest recorded use.
Invalidate future bindings without modifying descriptors
referenced by already recorded commands.

Destroy framebuffers before their attachment image views.
Preserve the completion checks for outstanding transfers.
