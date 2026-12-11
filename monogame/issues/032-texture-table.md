# 032. The texture table (bindless textures)

Parts: runtime, framework, pipeline.

## Need

A draw binds its textures through the descriptor set of its shaders, one draw at a time: an indirect draw of many
commands (issue 031) shares one set, so all its commands see the same textures. To draw the scenery's batches, each
with its own material, in one indirect draw (and later to shade what a ray hits, which may be any material), shaders
must reach every texture through an index: a table of textures bound once, which a draw indexes with data of its own.

## Cause

MonoGame binds a texture to a shader register; Vulkan's descriptor indexing (`VK_EXT_descriptor_indexing`, core in
1.2) is not enabled and no shader can declare an array of textures the runtime fills.

## Change

**Runtime** (`src/vulkan/MGG_Vulkan.cpp`):
- Where the driver has `VK_EXT_descriptor_indexing` with runtime descriptor arrays, partially bound bindings, sampled
  images written after binding, unused descriptors written while pending and non-uniform indexing of sampled images (and
  the instance is Vulkan 1.1 or later), the device is created with them and holds a texture table: one descriptor set of
  up to 16384 sampled images (binding 0, fewer where the update-after-bind limits, less the programs' own resources, are
  lower) and 16 samplers (binding 1), from a pool of its own.
- A shader whose SPIR-V decorates a resource with descriptor set 2 declares the table (`MGVK_DeclaresTable`): its
  program's pipeline layout takes the table's layout as set 2 (a compute shader's as set 2 after an empty set 1), and
  the table is bound after the program's own sets (another program's layout disturbs it). A program whose stages have no
  resources of their own binds the table alone.
- `MGG_TextureTable_Add(device, texture)` writes the texture into a free slot and returns it (the same slot while the
  texture stays in the table; -1 when no slot is free, a freed one waiting out the frames in flight; -2 for a texture
  that is not 2D with one layer resting in the sampled layout, since the table's descriptors are `Texture2D`);
  `MGG_TextureTable_Remove(device, texture)` frees the slot, which is reused only once no frame in flight can read it,
  and makes the texture's destruction wait as long. Destroying a texture removes it.
  `MGG_TextureTable_SetSampler(device, slot, state)` writes a sampler slot; `MGG_TextureTable_Capacity(device)` returns
  the number of texture slots (0 without the table). The table's bookkeeping and writes take a lock of their own: a
  texture may be destroyed on another thread.
- The SPIR-V scans of a shader (its vertex inputs, its use of the table) share one walk of the declarations
  (`MGVK_ForEachDeclaration`).
- `MGG_GraphicsDevice_GetFeatures` reports the table as bit 8.

**Framework**: `GraphicsDevice.TextureTable` (`Graphics/TextureTable.cs`), null without
`GraphicsDeviceFeatures.TextureTable`: `Capacity`, `Add(Texture2D)` (throws for an array texture, one not in the sampled
layout, or when no slot is free), `Remove(texture)`, `SetSampler(slot, state)` (a static state such as
`SamplerState.LinearWrap` is cloned for the table, as the sampler collections do) and `SamplerSlots` (16). A shader that
needs the table is refused at load on a device without it (`ShaderRequirements.TextureTable`). An index that may differ
within one draw or dispatch (per instance, vertex, pixel or thread) goes through `NonUniformResourceIndex`.

**Pipeline**: the effect compiler takes descriptor set 2 as the table: `[[vk::binding(0, 2)]] Texture2D Name[]` and
`[[vk::binding(1, 2)]] SamplerState Name[]` only (anything else there, a cube, array, multisampled or storage image
among them, is an error), leaves them out of the shader's own bindings and marks the shader's requirement. A table
texture is sampled with a table sampler: the reflection gives a sampler of the shader's own its binding through an image
of the shader's own it samples, so a sampler of the shader's own that samples only table textures, or an array of
samplers outside the table, is an error. The effect parser accepts the table's array of samplers (`SamplerState Name[]`;
`MGFX.tpg` and the generated `Parser.cs` changed alike). Built-in vertex inputs (`SV_InstanceID`) are no longer taken
for vertex elements (they have no location).

Interface version 13 (issue 002).

## Test

`../runtime/repro/TextureTableRepro`: 2 × 1 textures of known values in the table, read back exactly: slots given in
order and the same slot for a texture added twice; a pixel shader sampling its slot with the point and the linear table
samplers; a vertex shader reading the slot of its indirect command's instance; a program with only the table; a compute
shader; a removed and a disposed texture's slots not reused in the same frame nor the next, reused nine frames later,
and the reused slots reading their new textures. All nine pass on Windows (GTX 1050 Ti, driver 581.57, 16384 slots). The
validation layers were not run (no Vulkan SDK on the machine); Linux and macOS were not run.
