# Android ASTC baseline and future research — 2026-12-05

This research record freezes the observations used to establish the project baseline. It is not a specification for
all devices or a claim that the remaining rendering investigations are complete. Current contracts remain in
[rendering](../rendering.md), [tools](../tools.md), [testing](../testing.md) and [Android](../android.md).

## Baseline scope and evidence

- OPPO CPH2065, MediaTek MT6873, Mali-G57 MC4, Android 12/API 31, ARM64. Vulkan supports ASTC LDR and ETC2, not BC.
- Native interface 13, issue [038](../../monogame/issues/038-compressed-texture-support.md): exact compressed image
  capability query, linear/sRGB ASTC 4x4, correct partial edge blocks and small mip uploads. Physical probe: 13/13 checks.
- Preparation uses the existing Etervale material rules before encoding. The optional KTX 1 profile is
  `assets/cooked/etervale-material-v1`; supported ASTC is preferred, then DDS, then the original source.
  Originals are still required for identity and fallback. UI/HUD, glTF and generated images are separate paths.
- A/B used the same Debug APK, version 76 (`1.1-integration-launcher`), SHA-256
  `0bfd5f40ecbf2bf0351d5a6a5c8b44d7b1acec7a4d9a9828f3fbd7698206de93`.
- The world-cache diagnostic used a different Debug APK, SHA-256
  `0937a9d6fb34e8c858ab1e8b20967e4b32230a061f2c5974e539e2d389c29a08`.
  Both installed successfully and entered gameplay. APK package, signature, ARM64/16 KiB alignment and exports passed.
- Raw benchmark evidence: [astc-world-telemetry.zip](astc-world-telemetry.zip), 23 files, SHA-256
  `d5299721d4036ce091635bcf898f0c9df79cfa99c049ef05ea9bbcc49484027d`.
  It contains the two A/B captures, the world diagnostic, frame and memory CSVs and JSON reports.
  The recorded operator build IDs refer to the pre-commit integration revision, not the new baseline tag.

## Offline cook

| Item | Observed value |
|---|---:|
| Material variants | 18,502 |
| Mip levels | 144,448 |
| Prepared RGBA8 bytes | 5,050,175,544 |
| ASTC block bytes | 1,264,035,488 |
| KTX files (with container headers) | 1,265,797,408 bytes |
| ASTC payload reduction | 74.97% |
| Audit issues (unresolved/malformed inputs) | 335 |
| Published files (KTX, hashes, manifest) | 37,005 |
| ADB publication | 1,282,944,969 bytes in 1,587.291 s |

The full cook and integrity verification passed. The preparation was regenerated with zero missing, extra or changed
entries against the original manifest. Manifest SHA-256:
`d058c930569a05527a09376903ab78d13648e210ec2f4fc3aa94477474da5153`.
The 335 audit entries do not imply 335 failures in the tested gameplay scenario. Do not equate complete offline
encoding with complete runtime coverage. ASTC is lossy; byte and mip integrity do not prove visual equivalence.

## Controlled A/B results

Same APK, same Custom profile, internal resolution 1080 x 2400, 100% scale, shadows and sky enabled,
60 FPS cap, VSync and MSAA off. One run per condition; 99 frame samples and 11 steady memory samples each.

| Metric | Original | ASTC |
|---|---:|---:|
| Sky loading (ms) | 13,616.9 | 2,209.9 |
| Gameplay first draw (s) | 50.701 | 33.294 |
| Sky texture payload (bytes) | 79,518,076 | 19,887,632 |
| Sky profiles | 35 | 35 |
| Sky mesh payload (bytes) | 310,904 | 310,904 |
| Sky ASTC hits / misses / rejected | 0 / 0 / 0 (disabled) | 129 / 0 / 0 |
| Median steady PSS (MiB) | 1,604.42 | 1,334.40 |
| Median steady RSS (MiB) | 1,726.00 | 1,455.73 |
| Median steady Graphics PSS (MiB) | 1,015.38 | 758.48 |
| Peak sampled steady PSS (MiB) | 1,612.71 | 1,360.50 |
| Median reported FPS | 8.014 | 7.583 |
| Median reported frame p50 (ms) | 110.132 | 104.688 |
| Median reported frame p95 (ms) | 164.045 | 167.380 |
| Median reported frame p99 (ms) | 1,459.985 | 1,459.266 |
| Median reported work p95 (ms) | 140.632 | 142.534 |
| Median reported present p95 (ms) | 17.935 | 16.249 |
| FPS, samples at elapsed >= 50 s | 12.567 | 12.604 |
| Work p95, samples at elapsed >= 50 s (ms) | 89.415 | 84.974 |

Results: 17.407 s less startup time (-34.33%), 270.02 MiB less median PSS (-16.83%) and 256.90 MiB less median
Graphics PSS (-25.30%). The sky payload fell by approximately 75%. ASTC alone did not demonstrate an FPS gain.
Graphics PSS is Android-attributed memory, not a direct Vulkan allocation total; it overlaps PSS. Frame percentiles
above are medians of reported indicators, not percentiles computed from all raw frames. Sampling windows, caches,
server behavior, temperatures (reported battery peaks 23 vs 26 C) and run-to-run variance limit inference.
No per-pass GPU timestamps were captured in these runs.

## World-cache diagnostic and quality-profile confounder

The first A/B report had no stream-cache events. Its zero `world_astc_hits_observed` was absence of a measurement,
not proof of a world fallback. Initial `AddStage()` and later `AddStageIncrementally()` use different telemetry paths.
The additional `world_cache` event measured the initial renderer cache:

| Metric | Observed |
|---|---:|
| ASTC textures / all cached textures | 167 / 167 |
| ASTC payload | 3,628,720 bytes |
| ASTC read hits / misses / rejected | 174 / 0 / 0 |
| White fallback entries | 0 |
| Sky ASTC read hits / misses / rejected | 129 / 0 / 0 |
| First gameplay draw | 33.438 s |

Read hits and resident cache entries measure different things. Coverage is 100% only for the measured world cache;
streaming, all maps, characters, VFX and other devices are not proven by this event.

The diagnostic used Low quality, internal 540 x 1200 (50% scale, 75% fewer pixels), shadows and sky off, cap 30 FPS.
Its median reported FPS at elapsed >= 50 s was 29.397 and work p95 was 26.695 ms; last FPS sample was 29.686.
This is a different APK and multiple changed settings, so do not attribute its FPS gain to ASTC or any individual
setting. Sky assets were still loaded according to the sky event even with the render setting disabled.

## Reproduction

Build and run AssetDump in Release; use a new directory outside the asset root. Use the same source assets if
comparing manifest identities. Keep the original data separately from the generated cache.

```sh
dotnet build tools/PristonTale.AssetDump -c Release -m:1 -warnaserror
dotnet run --project tools/PristonTale.AssetDump -c Release --no-build -- \
  --prepare-material-textures assets /path/to/prepared
```

The Summit adapter was tested against `GabrielAsafe/priston_summit` commit
`0098d752650ecd91706933b10fc71fd8f410280b`. Use a separate checkout/copy; apply the two preserved patches in order:
[prepared](../../tools/texture-cooker/patches/summit-cooker-etervale-prepared.patch) then
[ASTC](../../tools/texture-cooker/patches/summit-cooker-etervale-astc.patch). The underlying cooker is external;
these adapters are preserved to avoid dependence on a temporary working directory. Arm astcenc 5.5.0 was used,
LDR linear encoding, 4x4 blocks, medium quality, one encoder thread per mip, four outer workers. Python Pillow is
required. From the patched Summit `SourceCode/tools` directory:

```sh
python3 -B -m unittest -v test_etervale_prepared test_etervale_astc
python3 -u -B cook_textures_dds.py --etervale-prepared /path/to/prepared/manifest.json \
  --etervale-astcenc /path/to/astcenc --etervale-astc-jobs 4 --output /path/to/cooked
```

Preserved patch SHA-256 values:

- Prepared: `f1c2402207724e7936b2dacb8376e07a1b5b09454ebac27a2867f2951bedd3b8`.
- ASTC: `fcff3af263c6923f89317d64c3d1e6fea7a1d2a9dd96532cf0bbfaf04da6678a`.

Validate manifest coverage, all KTX headers, full mip payload lengths and SHA-256 sidecars before publication.
Publish into a staging directory and rename to the profile only after validation, with the game stopped.
Moving the profile out of the active name before launching the game disables the optional cache; retain the data
for reuse. Do not delete the cooked profile or prepared inputs while the investigation depends on them.
Use the Android E2E benchmark and telemetry documented in [testing](../testing.md). The build tool does not include
raw assets in the APK. For the next publication, investigate TAR transfer and extraction on device instead of
37,005 individual ADB transfers; verify exact inventory and hashes before activation. It was not benchmarked here.

## Future research priorities (not part of this baseline)

1. Repeat the controlled A/B, alternating order and keeping camera, route, build, server, profile and thermal state
   fixed. Capture startup and a warmed steady-state period separately. Report variability and raw samples.
2. With ASTC fixed, isolate scale (100%, 75%, 50%), shadows (on/off) and sky (on/off), fixed cap and VSync.
   Compare to the 30 FPS budget of 33.33 ms. Do not change multiple settings while inferring individual costs.
3. Add GPU timings for major render passes, CPU update/draw, allocation/GC and pacing measurements. Investigate
   render targets, shadows, sky, transparent overdraw and shader costs only once measurements identify bottlenecks.
4. Capture visual A/B with identical camera, lighting and settings. Check alpha/cutout edges, sky gradients,
   animated materials and distant mips; compare the quality of alternative ASTC footprints only if justified.
5. Traverse maps to exercise streaming; cover opening, selection, equipment, models and VFX, investigate misses,
   verify lifetimes and fallback on non-ASTC devices. Test UI/HUD and glTF independently before changing their paths.
6. Triage the 335 audit issues against actual content and fallback behavior. Verify unsupported/corrupt cache data
   and stale source hashes fall back safely. Test Windows, Linux, macOS/MoltenVK and more Android GPUs.
7. Investigate faster publication and external asset packaging, keeping source and generated cache artifacts separate.

The baseline is a known working Android Debug scenario, not a universal release certification. New Release APKs,
desktop builds, visual acceptance and map-streaming coverage were not established by these ASTC experiments.
