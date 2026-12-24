# 037 — Primary touch pointer

## Need

The Native runtime's Android direct-touch queue filters SDL's synthetic mouse events. The client must supply a
single pointer to the existing mouse-based widgets while retaining the identity and ordering of touch contacts.

## Change

The Native Mouse implementation accepts an optional game-thread pointer snapshot for the primary window. Native
mouse events continue to update the underlying window state. With no override, the original behavior is unchanged.
The Android host clears the override when its game worker ends. No native export or ABI change is needed.

## Verification

`TouchPointerTests` exercise the production pointer adapter: short taps, distinct contact identities, cancellation,
bounded queue behavior and allocations. The actual APK must additionally be exercised with touch, resize, focus
loss, and a hardware mouse on an Android device.
