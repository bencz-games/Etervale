# 034. Native enum handling and window destruction

## Problem

Clang diagnoses incomplete enum switches in the image-create flag conversion and mapped-buffer rename path.
The SDL window destructor also has an empty conditional body, so it calls SDL_DestroyWindow even for a null
native window.

## Fix

The image-create flags are zero for 2D and 3D images and cube-compatible for cube images. Storage buffers are
not mapped buffers: their uploads use MGG_Buffer_SetStorageData. The mapped-buffer write entry point rejects
storage buffers even in Release, and its rename switch explicitly rejects that type. The window destructor
calls SDL_DestroyWindow only when the native window exists. No interface or ABI change is needed.

## Verification

Build the Android native runtime with Clang and -Werror=switch, in ordinary and diagnostic configurations.
Run the desktop texture, compute, state-cache and concurrent-transfer repros. Full device checks are separate.
