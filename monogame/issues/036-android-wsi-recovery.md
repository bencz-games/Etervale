# 036. Android Vulkan surface recovery

## Problem

Android can replace the native window without changing the SDL window identity. An old Vulkan surface may then
report out-of-date or surface-lost results. An acquisition failure does not provide an image index or signal
its acquisition semaphore. Preparing a recording frame or submitting that semaphore after a failed acquisition
is invalid.

## Fix

Android recreates the surface and swapchain on WSI invalidation. The pinned static SDL2 activity mutex protects
reading the current ANativeWindow; a temporary acquired reference keeps it alive during Vulkan surface creation.
The surface owns its reference thereafter. Resize and next-frame preparation also compare native-window identity. The old queue is idle
before its swapchain and synchronization objects are destroyed. A replacement gets new present semaphores.

The acquire timeout is finite. Out-of-date and surface-lost results request recreation; timeout and not-ready
retry without resetting a fence or publishing an index. SDL event pumping runs outside both GPU locks. A two-second
active retry budget excludes time blocked in SDL's pause pump. Quit is not consumed by the recovery path.
If recovery cannot obtain an image, resize returns zero or begin-frame returns minus one; the framework reports
failure instead of issuing GPU commands. The Android worker closes the client and awaits its asynchronous shutdown
outside the game loop before releasing the SDL reservation. Reopening the game is the fallback.

The native interface is version 12. Desktop retains its existing WSI result policy. The native-window resize path
refreshes the managed frame index after native resize; the initial-device failure path can dispose without a default
texture. Device loss and other unexpected Vulkan failures are not treated as recoverable surface changes.

## Verification

Run `python3 -B Android/tools/test_android_wsi.py --compiler c++` for the production acquisition/retry logic against
mocked Vulkan and SDL calls. Build the runtime on desktop and Android, then build the managed client and Android APK.
On a device, test same-size surface replacement, rotation, repeated background/foreground, Back during suspension,
restart after surface loss, and normal shutdown. Check Android logs and Vulkan validation for invalid image indices,
semaphores and surface lifetime errors. A mock test does not establish driver behavior or successful device recovery.
