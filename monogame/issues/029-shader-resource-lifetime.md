# Shader and descriptor pool lifetime

## Symptom

Shader disposal can destroy descriptor pools and pipelines
referenced by recorded or submitted commands.

## Cause

Native shader destruction is immediate. Compute shader
destruction waits for the entire device, which does not
protect commands that have not yet been submitted.

## Change

Remove retired shaders from future descriptor recycling
and invalidate their current stage bindings.

Preserve recorded descriptors and pipelines until the
existing frame retirement budget expires.

Destroy dependent graphics pipelines before their program
layouts. Retire compute pipelines and layouts through the
same mechanism. Clear invalid pipeline diagnostic handles.

Drain live and retired shaders during device shutdown
after the checked completion wait.

The runtime interface is unchanged.

## Test

StateCacheRepro disposes the shader-owning effect after
recording a draw and checks its output after Present.

Run ComputeRepro and repeat with Vulkan validation enabled.
Disposal must occur on the graphics thread.
