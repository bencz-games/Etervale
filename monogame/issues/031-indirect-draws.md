# 031. Indirect draws

Parts: runtime, framework.

## Need

Etervale draws its scenery one batch at a time: each draw is recorded by the CPU with its own constants, and each
shadow cascade, the depth pre-pass and the lit pass record it again. To cull the scenery on the GPU and draw what
survives without the CPU knowing the result, a compute pass must write the draw commands and a draw must take them from
the buffer: an indexed indirect draw of many commands, whose count the GPU may also write.

## Cause

MonoGame has no indirect draw. The fork's compute path (issues 005 and 006) writes storage buffers and dispatches from
one (`DispatchIndirect`), and every storage buffer already has the indirect-buffer usage and the barriers after a
dispatch or an upload reach the indirect-command read; only the draws are missing.

## Change

**Runtime** (`src/vulkan/MGG_Vulkan.cpp`):
- The device is created with `multiDrawIndirect` and `drawIndirectFirstInstance` where supported, and with
  `VK_KHR_draw_indirect_count` where the driver has it.
- `MGG_GraphicsDevice_DrawIndexedIndirect(device, primitiveType, arguments, byteOffset, drawCount)` records
  `vkCmdDrawIndexedIndirect` of `drawCount` commands (`VkDrawIndexedIndirectCommand`, 20 bytes) from a storage buffer;
  `MGG_GraphicsDevice_DrawIndexedIndirectCount(..., count, countOffset, maxDrawCount)` records
  `vkCmdDrawIndexedIndirectCountKHR`, the count read from a storage buffer. Both prepare the draw as an indexed draw
  does (uniform space, render pass, pipeline of the primitive type, index buffer) and stamp the buffers they read with
  the frame.
- `MGG_GraphicsDevice_GetFeatures(device)` returns the features enabled, as bits: 1 multi-draw indirect, 2 indirect
  first instance, 4 indirect draw count. `MGG_GraphicsDevice_GetMaxDrawIndirectCount(device)` returns
  `maxDrawIndirectCount` (1 without multi-draw indirect), the most commands one draw may take, the count read by the GPU
  included.
- The indexed draws, direct and indirect, share their preparation (`MGVK_BeginIndexedDraw`).

**Framework** (`Graphics/GraphicsDevice.Indirect.cs`): `GraphicsDevice.Features` (`GraphicsDeviceFeatures`),
`MaxDrawIndirectCount`, `DrawIndexedPrimitivesIndirect(primitiveType, arguments, byteOffset, drawCount)` and
`DrawIndexedPrimitivesIndirectCount(primitiveType, arguments, byteOffset, count, countOffset, maxDrawCount)`, with
`IndexedIndirectCommandSize` (20). The commands and the count live in `BufferShaderAccess.ReadWrite` storage buffers;
more commands than `MaxDrawIndirectCount` (a counted draw's maximum included), or a counted draw without
`DrawIndirectCount`, throws `NotSupportedException`; the indirect draws and `DispatchIndirect` validate their buffers
alike. The effect compiler does not ask DXC for `-fvk-support-nonzero-base-instance`, so a vertex shader's
`SV_InstanceID` counts from the command's first instance: the first instance can name the command's own data in a
storage buffer, which needs `DrawIndirectFirstInstance` (a command's first instance is read by the GPU, so it is not
checked).

Interface version 12 (issue 002).

## Test

`../runtime/repro/IndirectDrawRepro`: an 8 × 4 target, one column per command, each written with the value its vertex
shader reads at `SV_InstanceID`, read back and compared exactly: one command uploaded from the CPU; four at a byte offset
with one of instance count 0; eight commands and a count of 5 written by a dispatch, drawn counted with at most 8; a
count of 12 with at most 3; two uploads into the same buffer in one frame, each drawn into its own target. All six pass
on Windows (GTX 1050 Ti, driver 581.57, all three features reported). The validation layers were not run (no Vulkan
SDK on the machine); Linux and macOS were not run.
