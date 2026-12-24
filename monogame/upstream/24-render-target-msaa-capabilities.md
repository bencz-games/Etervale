> Issue note for the owner, not a pull request.
> This note was prepared with AI assistance.

# Render target sample-count capabilities

Framebuffer sample-count limits alone cannot establish
support for multisampling a particular image format.

Query the image format properties using the attachment usage
flags and intersect the supported sample counts of the colour
and depth attachments with the relevant framebuffer limits.

Choose the largest supported count within the request.
