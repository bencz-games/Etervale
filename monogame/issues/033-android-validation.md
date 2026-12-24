# 033. Android Vulkan validation is opt-in at build time

Part: runtime.

Define `ETERVALE_VK_VALIDATION` for an Android diagnostic native build and package a compatible arm64
`VK_LAYER_KHRONOS_validation` library with the APK. The runtime requires the layer, debug utils and a supported
synchronization validation configuration extension. Layer settings are preferred; validation features are the
fallback. The debug messenger is created after instance loading and destroyed before the instance. Warnings and
errors are sent to Android logcat under `ETERVALE_VK_VALIDATION`. The definition is not enabled for ordinary
Release builds. No product environment variables configure validation.

## Verification

Verify the activation message and actual synchronization diagnostics in a diagnostic APK, then run rendering,
resize, upload and lifetime cases. A request to enable synchronization validation is not proof it is active.
A missing layer or required extension is a startup failure, not a successful diagnostic run.
