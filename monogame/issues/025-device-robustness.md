# 025. The device runs on GPUs and platforms beyond the one it was written on

Part: runtime.

## Symptom

The runtime was only exercised on one NVIDIA GPU on Windows, and several paths would fail elsewhere:
- `Depth24` and `Depth24Stencil8` were always `D24_UNORM_S8_UINT` outside Apple platforms, which AMD GPUs cannot use
  as an attachment: a render target with that depth (the lamp shadow atlas) could not be created.
- A swapchain found out of date when a frame acquired its image (Wayland, some resizes) was a fatal result in debug
  builds and, in release builds, left the frame with an undefined image index that Present then used.
- Host-visible memory written by the CPU was never flushed, which is only correct where the chosen type is coherent.
- The instance asked for Vulkan 1.0: `vkGetPhysicalDeviceFeatures2` was called on it, and SPIR-V 1.5 shaders (shader
  model 6.5, `008-shader-model-6.5.md`) are not valid on a 1.0 device.
- Rasterizer states used depth clamping and non-solid fill, and DXT textures used BC formats, without enabling the
  features.
- Reading the back buffer waited on the frame's acquisition again after an earlier flush had waited on it, and signalled
  the image's render semaphore, which Present then signalled a second time.

## Change

- **Depth formats.** `ToVkFormat(device, MGDepthFormat)` gives `Depth24` and `Depth24Stencil8` the device's
  depth-stencil format: `D24_UNORM_S8_UINT` where it can be an attachment, otherwise `D32_SFLOAT_S8_UINT`; the
  specification requires one of the two.
- **Out-of-date acquisition.** A failed acquisition clears the frame's image; when the swapchain is out of date
  `MGVK_TryAcquireSwap` sets `swapchainOutOfDate`, and `MGG_GraphicsDevice_BeginFrame` recreates the swapchain with the
  same settings (`MGVK_ResizeSwapchain`, split out of `MGG_GraphicsDevice_ResizeSwapchain`, which submits what the frame
  recorded so far) and the frame acquires again. The recreation waits for the device and prepares the frame again, so
  it is not done inside the acquisition, in the middle of preparing the frame; any recreation clears the flag. A
  recording frame still without an image (or with a surface of zero extent) draws its back buffer into
  `detachedBackBuffer`, an off-screen target of the back buffer's size and formats destroyed with the swapchain, and
  Present submits it, signalling its fence but no semaphore, and presents nothing.
- **Coherent mapped memory.** `MGVK_RequireCoherent` requires `HOST_COHERENT` for `CPU_TO_GPU` and `GPU_TO_CPU`
  allocations (VMA already does for `CPU_ONLY`). Every device has a host-visible coherent type.
- **Vulkan version.** The instance asks for the loader's version up to 1.3. The device's version is the lower of the
  instance's and the device's; the allocator receives it, so it uses the core dedicated-allocation and bind paths.
  Feature queries use the core entry point on a 1.1 instance and the extension's on a 1.0 one, and a 1.0 loader
  without `vkEnumerateInstanceVersion` is treated as 1.0.
- **Features.** `depthClamp`, `fillModeNonSolid` and `textureCompressionBC` are enabled where supported; a device
  without the first two draws with depth clipping and solid fill.
- **Back buffer read.** It fills the data with zeros for a frame without an image, waits on the acquisition only
  once a frame, and leaves the render semaphore to Present.
- The inherited notes of the two touched creation functions are answered: the application names stay fixed, and the
  `VK_GOOGLE_hlsl_functionality1` decorations exist only in the effect processor's reflection build, whose stored SPIR-V
  is compiled again without them.

## Test

Windows, GTX 1050 Ti (Vulkan 1.4 loader and driver; the instance now runs at 1.3):
- The weather and sky captures are bit-identical with and without the change, and also with `D32_SFLOAT_S8_UINT`
  forced for `Depth24`. A night render benchmark with it forced shows the same lamp lighting and actor shadows.
- A build that fails every 97th acquisition from frame 120 on (without acquiring) ran `--validate-display` through its
  windowed, borderless and fullscreen scenarios with 12 failures and no error; the weather captures ran through 82.
- The fork's four verification programs, the look checks, the suite and `--validate-display` pass; the render benchmark
  is unchanged (night with 150 actors 82.4 against 82.1 FPS, noon with 600 actors 67.9 against 67.6).
- Linux, macOS and AMD hardware were not run.
