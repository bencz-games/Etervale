# Sampler resource lifetime

## Symptom

A disposed sampler can still be referenced by recorded
or submitted GPU commands.

## Cause

The native destruction queue does not track sampler age.
Managed and native bindings can retain disposed samplers.

## Change

Restore the default sampler in affected managed slots.
Clear native references when retirement is requested.

Record the retirement frame and use the existing freeFrames
budget before destroying the native sampler. An all-resource
drain requires GPU completion.

Reject disposed handles and check sampler creation results.
No additional per-frame wait or slot scan is introduced.

Resource disposal must run on the graphics thread.
The runtime interface is unchanged.

## Test

StateCacheRepro disposes a bound sampler after recording a draw,
draws again using the default, then checks both regions on
the following frame. Repeat with Vulkan validation enabled.
