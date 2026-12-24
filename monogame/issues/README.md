# monogame/issues: one document per change of the fork

Each document says what was needed or what went wrong (symptom or need), why (cause), what the fork changes (change)
and how the change is verified (test), for any of the fork's parts (`../runtime`, `../framework`, and the effect
processor `../pipeline`). Numbered in order of arrival.

The runtime's changes made before the fork took this form (changes 1–19: independent blend, render targets kept across
frames, GPU timestamps, vertex inputs by semantic, exact-match caches, read-back, viewport, uniform overflow, descriptor
sets, pixel-shader constants, resize mid-frame, frames-in-flight buffers, texture upload order, flush without acquire,
asynchronous frame capture, unreachable defaults, hidden window) are described in `../runtime/README.md` and, as
upstream notes, in `../upstream/`.

| # | Document | Part |
|---|---|---|
| 001 | [framework-from-source](001-framework-from-source.md) | framework |
| 002 | [runtime-version](002-runtime-version.md) | runtime, framework |
| 003 | [frame-capture-api](003-frame-capture-api.md) | framework |
| 004 | [gpu-timestamps-api](004-gpu-timestamps-api.md) | framework |
| 005 | [compute-and-uav](005-compute-and-uav.md) | runtime, framework, processor |
| 006 | [structured-buffers](006-structured-buffers.md) | runtime, framework, processor |
| 007 | [mgcb-profiles](007-mgcb-profiles.md) | processor, framework |
| 008 | [shader-model-6.5](008-shader-model-6.5.md) | processor, framework |
| 009 | [audio-buffer-reuse](009-audio-buffer-reuse.md) | runtime |
| 010 | [sdl2-alsa-default-device](010-sdl2-alsa-default-device.md) | runtime (SDL2 patch, build) |
| 011 | [texture-load-binding](011-texture-load-binding.md) | processor |
| 012 | [pipeline-statistics](012-pipeline-statistics.md) | runtime, framework |
| 013 | [no-overwrite-uploads](013-no-overwrite-uploads.md) | runtime, framework |
| 014 | [float-depth](014-float-depth.md) | runtime, framework |
| 015 | [msaa-keeps-samples](015-msaa-keeps-samples.md) | runtime |
| 016 | [depth-surface-targets](016-depth-surface-targets.md) | runtime, framework |
| 017 | [window-maximize](017-window-maximize.md) | runtime, framework |
| 018 | [window-size-before-swapchain](018-window-size-before-swapchain.md) | framework |
| 019 | [mono-pan](019-mono-pan.md) | runtime |

## GabrielAsafe fork changes

| # | Document | Part |
|---|---|---|
| 020 | [surface-alpha-descriptors](020-surface-alpha-descriptors.md) | runtime |
| 021 | [custom-border-features](021-custom-border-features.md) | runtime |
| 022 | [gpu-timestamp-capabilities](022-gpu-timestamp-capabilities.md) | runtime, framework |
| 023 | [render-target-msaa-capabilities](023-render-target-msaa-capabilities.md) | runtime, framework |
| 024 | [vulkan-operation-completion](024-vulkan-operation-completion.md) | runtime |
| 025 | [native-resource-finalization](025-native-resource-finalization.md) | framework |
| 026 | [swapchain-resource-lifetime](026-swapchain-resource-lifetime.md) | runtime |
| 027 | [sampler-resource-lifetime](027-sampler-resource-lifetime.md) | runtime, framework |
| 028 | [texture-resource-lifetime](028-texture-resource-lifetime.md) | runtime |
| 029 | [shader-resource-lifetime](029-shader-resource-lifetime.md) | runtime |
| 030 | [android-fence-completion](030-android-fence-completion.md) | runtime |
| 031 | [descriptor-pool-blocks](031-descriptor-pool-blocks.md) | runtime |
| 032 | [android-surface-input](032-android-surface-input.md) | runtime, framework |
| 033 | [android-validation](033-android-validation.md) | runtime |
| 034 | [native-clang-enums](034-native-clang-enums.md) | runtime |
| 035 | [xnb-reader-factories](035-xnb-reader-factories.md) | framework |
| 036 | [android-wsi-recovery](036-android-wsi-recovery.md) | runtime, framework |
| 037 | [primary-touch-pointer](037-primary-touch-pointer.md) | framework |

## bencz-games upstream changes

| # | Document | Part |
|---|---|---|
| 020 | [array-parameter-copy](020-array-parameter-copy.md) | framework |
| 021 | [half-single-format](021-half-single-format.md) | runtime |
| 022 | [texture-create-no-wait](022-texture-create-no-wait.md) | runtime |
| 023 | [frames-in-flight](023-frames-in-flight.md) | runtime |
| 024 | [constant-buffer-dirty](024-constant-buffer-dirty.md) | runtime |
| 025 | [device-robustness](025-device-robustness.md) | runtime |
| 026 | [uniform-rings](026-uniform-rings.md) | runtime |
| 027 | [device-caps](027-device-caps.md) | runtime |
| 028 | [rectangle-clear](028-rectangle-clear.md) | runtime, framework |
| 029 | [present-timings](029-present-timings.md) | runtime, framework |
| 030 | [net11-framework](030-net11-framework.md) | framework |
| 031 | [indirect-draws](031-indirect-draws.md) | runtime, framework |
| 032 | [texture-table](032-texture-table.md) | runtime, framework, pipeline |
