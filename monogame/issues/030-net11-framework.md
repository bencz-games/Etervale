# 030. The framework builds for .NET 11

Parts: framework.

## Need

The game runs on .NET 11 with its async methods compiled to runtime async (the repository's `Directory.Build.targets`).
The framework was a netstandard2.1 library: it ran on the same runtime but kept compiler-built state machines and could
use none of the APIs newer than netstandard2.1.

## Cause

Upstream builds `MonoGame.Framework.Native` for netstandard2.1, so one package serves every runtime.

## Change

`MonoGame.Framework.Native.csproj` targets net11.0, which the game loads and which takes runtime async from the
repository's `Directory.Build.targets`, and net8.0, which only the effect compiler (`../pipeline`) references: it is
compiled against the fork's types (the storage and acceleration-structure parameter kinds), and MGCB, which loads it, is
a .NET 8 tool. The unused `NETSTANDARD` define is gone; the language version is the target's default.

.NET 11's analyzers found five things the netstandard2.1 build did not report, fixed at their cause with the behaviour
kept:

- `LzxDecoder` and `Texture2D.Native` (`PlatformFromStream`, `PlatformReload`) read a stream whose length they had
  checked with `Read`, which may return less: `ReadExactly` (CA2022).
- `Mouse.Native.PlatformSetPosition` compared the window's `nint` handle with `null`, which is never true: the clause is
  gone (CS0472).
- `Texture2D.Native` and `VertexBuffer.Native` compared a span with `null`, which compares it with the empty span: they
  compare with `Span<T>.Empty` explicitly (CA2265).
- StbImageSharp's PNG decoder allocated its four constant interlacing tables on the stack in each of the seven passes:
  they are allocated once before the loop (CA2014).

## Test

The solution builds with warnings as errors; the client loads the net11.0 assembly (its two async methods are runtime
async), the effect compiler the net8.0 one. The suite passes (897), the 108 GPU shader checks pass through MGCB's
content build, and the 48 weather captures are identical. Windows, GTX 1050 Ti, 600 actors at noon, alternating with the
netstandard2.1 build: 87.8 and 88.1 FPS (GPU 11.06 and 11.05 ms) before, 87.8 and 87.8 FPS (11.07 and 11.07 ms) after.
