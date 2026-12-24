# 032. Android surface dimensions, orientation and input

Part: runtime and framework interface version.

Android SDL windows use the current display mode for their initial dimensions. Resize events forward the Vulkan
drawable extent when available. The swapchain requests identity transform when supported, otherwise retains the
surface transform; it prefers supported opaque alpha and then inherit on Android. Desktop policy is unchanged.

The SDL event bridge accepts direct touch, suppresses touch-generated mouse motion and buttons, and queues up to
512 events on the game thread. Consecutive movement of the same finger is coalesced. Focus loss, backgrounding and
overflow issue a reset event before any subsequent touches. The Android-only exports use C calling convention:

- `Etervale_Android_PopTouch(int*, int64_t*, int64_t*, float*, float*)`: returns 1 for an event, 0 when empty;
  event kinds 1 down, 2 motion, 3 up, 4 reset. Coordinates are normalized SDL coordinates.
- `Etervale_Android_StartTextInput()` / `Etervale_Android_StopTextInput()`: SDL text input lifecycle.
- `Etervale_Android_GetDrawableSize(int*, int*)`: returns 1 for a positive drawable size, 0 otherwise.

The consumer must use the game thread and reset its input state on event 4. The runtime and framework version are
11, skipping the incompatible historical value 10; the Android exports are not called on desktop. Managed Android consumers and the Java host are separate work.

## Verification

Check exported symbols, orientation and native dimensions, real mouse vs touch, multitouch, overflow, focus loss,
background/resume and the software keyboard on the Android host. Desktop display regression remains required.
