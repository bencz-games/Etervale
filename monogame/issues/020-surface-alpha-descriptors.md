# Surface alpha and empty descriptor bindings

## Symptom

Swapchain creation can request an unsupported composite alpha
mode. Graphics programs without resource bindings can submit
a descriptor binding command with a count of zero.

## Cause

The runtime assumes opaque surface composition is available
and binds descriptor sets without checking the set count.

## Change

Select a composite alpha mode supported by the surface,
preferring opaque composition. Skip graphics descriptor
binding when the program has no descriptor sets.

The runtime interface is unchanged.

## Test

Create and resize a window with Vulkan validation enabled.
Verify the selected alpha mode belongs to the surface's
supported modes. Exercise graphics programs with and without
resource bindings and check for validation errors.

Run StateCacheRepro and the shader verification probe.
A surface supporting only non-opaque composition is required
to exercise the alpha fallback.
