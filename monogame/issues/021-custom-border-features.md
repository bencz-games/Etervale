# Custom border colour capabilities

## Symptom

Device initialization or sampler creation can fail when
custom border colours are not fully supported.

## Cause

The Vulkan 1.0 instance enables the physical-device-properties
extension but uses the Vulkan 1.1 core feature-query entry point.
The runtime also assumes format-independent custom colours
are available.

## Change

Query the features through vkGetPhysicalDeviceFeatures2KHR.
Enable custom colours only when both required features exist.
Otherwise use floating-point transparent black as the fallback.

The runtime interface is unchanged.

## Test

StateCacheRepro samples outside a texture with three standard
border colours and one custom colour. The standard colours
must match exactly. The custom colour must match on a
supporting device or return transparent black as a fallback.

Verify both capability paths with Vulkan validation enabled.
