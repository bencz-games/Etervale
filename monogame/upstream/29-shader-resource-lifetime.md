> Issue note for the owner, not a pull request.
> This note was prepared with AI assistance.

# Shader and descriptor pool retirement

Recorded commands can continue to reference descriptor
sets and pipelines after managed shader disposal.

Remove disposed shaders from future bindings and descriptor
recycling, but defer native destruction until GPU completion.

Destroy dependent graphics pipelines before releasing
their program layouts. Apply the same retirement policy
to compute pipelines and descriptor pools.
