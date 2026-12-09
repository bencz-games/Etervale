# 020. An array parameter is set and copied in one pass

Part: framework.

## Symptom

Setting a `Vector4[]` effect parameter cost several microseconds a draw. The game's skinned surfaces set two
192-row bone palettes (current and previous pose, about 6 KB) whenever the drawn palette changes, so a crowd of 176
actors spent 2–3 ms of the frame's CPU in the parameter and constant-buffer code alone.

## Cause

`EffectParameter.SetValue(Vector4[])` called `SetValue(Vector4)` on each element, which checked the element's class and
type and drew a new state key per element. `ConstantBuffer.SetParameter` then walked every declared element through
the recursive path, testing `is Array` and calling `Buffer.BlockCopy` once per 16-byte row, for all declared elements
whatever the number set.

## Change

- `Graphics/Effect/EffectParameter.cs`: `SetValue(Vector4[])` writes each element's floats in place and gives the
  elements and the array one state key.
- `Graphics/Shader/ConstantBuffer.cs`: an array whose elements are scalars or vectors of floats, one register row
  each (`IsRowArray`), copies only the elements whose state key is newer than the buffer's last update, each in one span
  copy. Matrices, structures and other element types keep the general path.

The bytes a constant buffer holds after an update are the same as before; only the work to produce them changed.

## Test

Windows, GTX 1050 Ti, Ricarten with 176 actors (`--benchmark-render`): CPU Draw 7.1 → 4.4 ms at noon and 8.6 → 4.6 ms at
night, together with the game no longer setting the previous pose for shadow casters. The regression suite, and the
`actor` and `charselect` look checks pass. Linux and macOS were not run.
