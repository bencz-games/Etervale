# Native graphics resource finalization

## Symptom

Garbage collection can invoke native graphics resource
destruction concurrently with rendering.

## Cause

GraphicsResource finalizers call Dispose(false) directly
from the garbage collector's finalizer thread.

## Change

The finalizer publishes a managed reference to the owning
device's finalization queue. The graphics thread drains
a snapshot of that queue after Present.

Device shutdown closes the queue, drains pending resources
and disposes the remaining registered resources before
destroying the native device.

Resurrection-tracking weak references preserve visibility
of resources whose finalizers are pending during shutdown.

Explicit disposal remains synchronous. Finalization
preserves Dispose(false) semantics and does not raise
the Disposing event.

This does not make arbitrary worker-thread disposal safe
or replace GPU fences and native resource retirement.

## Test

DepthSurfaceRepro creates an unreferenced texture and forces
garbage collection. The texture must remain alive and
undisposed until Present drains the finalization queue.

Explicit disposal must remain synchronous.
