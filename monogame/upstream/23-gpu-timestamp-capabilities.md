> Issue note for the owner, not a pull request.
> This note was prepared with AI assistance.

# GPU timestamp counter width

Timestamp queries depend on timestampValidBits of the selected
graphics queue family. A zero width means timestamps are unsupported.

Subtract raw timestamp pairs modulo their valid bit width
before converting the elapsed ticks using timestampPeriod.
Do not shift by 64 bits when constructing the mask.

Preserve non-blocking query retrieval.
