> Issue note for the owner, not a pull request.
> This note was prepared with AI assistance.

# Sampler destruction and pending descriptor references

Sampler destruction must wait for GPU commands that reference
the sampler to complete. Managed bindings must not recreate
or retain disposed sampler handles.

Use the existing frame retirement policy and invalidate
the corresponding bindings when disposal is requested.
