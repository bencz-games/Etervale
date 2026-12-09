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

- `Graphics/Effect/EffectParameter.cs`: `SetValue(Vector4[])` checks the element type once, writes each element's floats
  in place and gives the elements and the array one state key.
- `Graphics/Shader/ConstantBuffer.cs`: an array whose elements are scalars or vectors of floats, one register row
  each (`IsRowArray`), copies every element in one span copy when the array changed, as upstream copies it row by row.
  Matrices, structures and other element types keep the general path.

The bytes a constant buffer holds after an update are the same as before; only the work to produce them changed.

The inherited `TODO` comments of the two files are resolved:
- `ConstantBuffer.SetData` takes an `Array`: `Effect.ReadParameters` gives every numeric parameter a `float[]` or `int[]`,
  so the unreachable non-array case and its `NotImplementedException` are gone.
- Matrices stay column-major, the effect compiler's default that every effect of the game keeps; the comment states it.
- The dirty-state note of `ConstantBuffer.Update` described what the state keys already do and is removed.
- `EffectParameter.Data` holds arrays and resources, which are references: setting a value neither boxes nor allocates,
  so the note about boxing was wrong and is replaced by what the property holds.
- `GetValueSingle` keeps XNA's contract (an `int` or `bool` parameter throws `InvalidCastException`); its question is
  removed.

## Test

Windows, GTX 1050 Ti, Ricarten with 176 actors (`--benchmark-render`): CPU Draw 7.1 → 4.4 ms at noon and 8.6 → 4.6 ms at
night, together with the game no longer setting the previous pose for shadow casters. The regression suite, and the
`actor` and `charselect` look checks pass. Linux and macOS were not run.
