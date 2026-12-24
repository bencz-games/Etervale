# Rendering (Engine3D)

`Client/PristonTale.Engine3D/`: the original model, stage, animation and camera-path readers, asset path resolution,
client collision queries, the HDR renderer (scene, lighting, shadows, sky, post chain) and its diagnostics. Shader
sources are in [shaders.md](shaders.md); option fields in [client-settings.md](client-settings.md).

## Read this when

- Changing pass order, a render target, the light model, exposure, shadows, fog, IBL, SSR, volumetric light or AA.
- A surface is too bright/dark, shimmers, ghosts under TAA, or loses its shadow or occlusion.
- Loading a new original asset kind, or a stage/model/texture fails to load or looks wrong.
- Field streaming hitches (GPU upload steps) or a frame costs too much (statistics, profiler, `--benchmark-render`).
- Adding something that draws into the HDR scene (effects, portraits, tools).
- Changing how the weather tints the sky, light and fog, or how the rain and its splashes draw.
- Changing the realistic sky: its atmosphere, sun, moon, stars, clouds, their shadow, the aurora or the rainbow.
- Touching the boundary with the MonoGame Vulkan fork.

## Code map

| Path | Responsibility |
|---|---|
| `Formats/PristonSmdReader.cs` | Binary stage and model files (`.smd` stage, `.smd`/`.smb` model and skeleton): header kinds, material group, vertices, faces, texture links, lights, area index, animation keys. |
| `Formats/Gltf/GltfModelReader.cs`, `GltfModel.cs` | glTF 2.0 models (`.glb`, `.gltf`) through SharpGLTF: nodes, skins, primitives, animations, PBR materials, encoded images (below). |
| `Formats/PristonInxReader.cs` | Model-info files (`.inx`): mesh and motion file names, the sub model (`SubModelFile`, an alternate model on its own skeleton for the motions the main one lacks: client.md), LOD groups, motion table, talk motions; without an `.inx`, the descriptor beside it. |
| `Formats/PristonModelText.cs`, `PristonModelTextNames.cs` | Model descriptors in text (`.ini`, `.inf`) read into the same model info (below). |
| `Formats/PristonInxWriter.cs` | Writes model info as an `.inx` (`Compile`: a descriptor to the `.inx` beside it). |
| `Formats/PristonModelPaths.cs` | Which file a model, its motions or its model info is read from, whatever name the data gives. |
| `Formats/PristonActorLoader.cs` | Builds a `PristonActor` (mesh + skeleton + motions) from model info, or a skinned/rigid model without one. |
| `Equipment/EquipmentVisualTables.cs` | Generated item, body and equipment-bone tables (client.md); descriptors name weapons through it. |
| `Formats/PristonPhysiqueRepair.cs` | Moves a stray Physique vertex (bound four or more joints from the bone its edge neighbours follow, and twice as near that bone) to their bone, keeping its bind position, so it no longer pulls a spike out of a bending joint. |
| `Formats/PristonCameraPath.cs` | Cinematic camera paths (`.cam`) of the opening. |
| `Formats/PristonFormats.cs` | Format records (`PristonStage`, `PristonModel`, `PristonMaterial`, `PristonStageLight`, motions) and `PristonFormatConstants`. |
| `Formats/BinaryUtil.cs`, `PristonAssetCache.cs` | Bounds-checked `BinaryCursor`; case-insensitive cache of parsed stages and models. |
| `IO/ClientSettingsStore.cs` | `client-settings.json` persistence ([client-settings.md](client-settings.md)). |
| `IO/PristonWaveDecoder.cs` | WAV decoding for the audio library. |
| `IO/ItemIconFiles.cs` | Item inventory sprites (`it<KEY>.bmp`) by key and the inventory cells a sprite covers (22 pixels each); used by the HUD and the world importer. |
| `Physics/` | `PristonCollisionWorld`: client view of the shared `CollisionMesh` (`Shared/PristonTale.Geometry`) built from the stage faces flagged for collision; floor height and segment traces. |
| [`Rendering/PristonRenderer.cs`](../Client/PristonTale.Engine3D/Rendering/PristonRenderer.cs) | The renderer: state, construction, quality, the frame update and animation, frame graph (`Draw`), post chain (`ComposeScene`), disposal. One partial per topic: `.Actors` (actor API), `.ActorGeometry` (skinned meshes, bone maps, actor GPU resources, motion selection), `.Stages` (stage loading, budgeted streaming uploads, static shadow aggregates), `.StageGeometry` (groups, animated stage models and merges, bounds), `.Sky`, `.Lighting` (glow tuning, emitter colours, light selection), `.Shadows` (cascades, sun and lamp passes), `.Drawing` (queues, batches, depth pre-pass, outlines, temporal blend), `.Appearance` (gameplay looks), `.Portrait` (actor portraits with a studio light). |
| `Rendering/PristonSceneTargets.cs` | HDR scene, motion, pre-pass targets; sky composition; caller target capture and restore. |
| `Rendering/PristonShaderLibrary.cs` | Surface effects, frame constants, technique selection. |
| `Rendering/PristonMaterial*.cs`, `PristonMaterialAdapter.cs` | Original material to runtime material: queue classification, textures and layers, roughness/reflectance/shading model. |
| `Rendering/PristonTextureLoader.cs`, `PristonImageDecoder.cs`, `PristonMipChain.cs` | Texture decode off-thread, mip chain with alpha-coverage preservation (each chain built level by level over the front of two working buffers, pooled and reused up to 1024x1024 texels), GPU upload. |
| `Numerics/PristonSimd.cs` | Vector kernels over `Vector128/256/512` (SSE, AVX2, AVX-512 or NEON, whichever the JIT accelerates; scalar otherwise): bone matrix products, palette bounds, BMP row conversion, the alpha-coverage count. Each keeps the scalar code's operations and their order and never fuses a multiply and an add, so every width gives the scalar result bit for bit (`SimdTests`); the client log names the width at startup. |
| `Rendering/RenderBatch.cs`, `RenderStageHandle.cs`, `RenderQueueBuilder.cs`, `PristonRenderQueue.cs`, `BatchUploader.cs`, `PristonGpuMesh*.cs`, `PristonStaticArena.cs` | Batches, per-stage residency and shared static buffers, culling and sorting, dynamic-buffer uploads. |
| `Rendering/PristonModelAnimator.cs`, `AnimatedModelRuntime.cs`, `PristonSkinPalette.cs`, `PristonPaletteRows.cs`, `PristonPaletteAtlas.cs`, `PristonModelNormals.cs`, `PristonMotionSelection.cs`, `CrowdAnimationLod.cs` | Keyframe evaluation (each skeleton's channels prepared once as flat arrays of key frames and values, and its static objects' bind poses relative to their parents), animated scenery, bone palettes (current and previous pose) and the frame's palette atlas the vertex shaders read, rebuilt normals, motion clip choice, the crowd level of detail of actor poses. |
| `Rendering/PristonActorBounds.cs` | A legacy actor's world bounds: its vertices boxed per palette bone at preparation, each box under its own bone's matrix, widened by the distortion's wobble (tighter than the bind box under every bone, so fewer shadow cascades, lamp faces and views take it). |
| `Rendering/PristonVertexCacheOrder.cs` | Forsyth's vertex cache order: a character's meshes of materials drawn without blending are reordered at preparation (triangles and windings kept), so every pass transforms fewer vertices. |
| `Rendering/PristonCamera*.cs` | Orbit camera, collision, field-of-view limits. |
| `Rendering/PristonDayNightCycle.cs`, `DayNightSettings.cs` | Time of day, sun/moon direction and illuminance, sky colour, lamp factor, night hue. |
| `Rendering/Lighting/` | Photometry and exposure, stage baked light and floor light field, shadow cascades, lamp shadows, light culling, transient lights, environment lighting, volumetric light, calibration spheres. |
| `Rendering/Post/` | Post chain (`PristonPostProcessor`), auto exposure, bloom, colour grade, display transform CPU reference, GTAO/contact shadows, SSR, TAA, SMAA (`Smaa/` tables and credits), full-screen triangle. |
| `Rendering/Sky/` | Sky manifest (layers per profile), sky model library, profile selection, the fog's sky capture. |
| `Rendering/Atmosphere/`, `PristonRenderer.Atmosphere.cs` | The realistic sky (`PristonPhysicalSky`, `PristonCloudNoise`): physical atmosphere, sun, moon, stars, aurora, rainbow, cirrus, volumetric clouds and their shadow. |
| `Rendering/Weather/`, `PristonRenderer.Weather.cs` | `PristonWeather` (cloud, rain, flash, wind), the weather's sky, light and fog, `PristonRain` (GPU rain streaks and splashes) and `PristonRainOcclusion` (the surfaces rain stops on). |
| `Rendering/GlowRenderer.cs`, `PristonUnlitEffect.cs`, `PristonVfxEffect.cs`, `PristonMeshEffect.cs` | Lamp coronas and the effect shaders other projects draw with. |
| `Rendering/ClientSettings.cs`, `GraphicsOptions.cs`, `DistanceFogMode.cs`, `PresentationSettings.cs` | Options and the change event the renderer listens to. |
| `Diagnostics/` | `PristonFrameProfiler` (CPU and GPU timestamps per `RenderSection`), `PristonStreamingStats`, `FrameTiming`, `FramePacer`, `IClientLog`. |

## MonoGame fork

The Native fork can query BC and ASTC 4x4 sampled-image support via `GraphicsDevice.SupportsCompressedTexture2D`.
The query includes the requested dimensions, levels, layers, enabled feature and sampled/transfer image usage.
ASTC 4x4 linear and sRGB are separate formats; see [issue 038](../monogame/issues/038-compressed-texture-support.md).
The material cooker and game loader still use lossless RGBA8 DDS; compressed assets are not enabled by this API alone.

The client runs MonoGame's Native platform on Vulkan through the fork in `monogame/` (framework from source, native
runtime `mgruntime`, SM 6 effect processor); see [monogame/README.md](../monogame/README.md). Engine3D references
`monogame/framework/MonoGame.Framework/MonoGame.Framework.Native.csproj`. Engine3D relies on fork features: compute
effects and `StructuredBuffer` (light culling, exposure, SH), `GpuTimestampPool` (profiler), resolve of multisampled
float targets. Display limits of the platform (primary monitor only, desktop refresh rate) are handled in
`Client/PristonTale/Display/DisplayController.cs`. Fork changes go into `monogame/` with its own issue notes, not here.

## Threading and lifecycle

- All GPU work and every `PristonRenderer` member run on the main (game) thread. `Update` advances time of day,
  transient lights, sky-profile blending (2 s cross-fade) and animation; `Draw` renders the scene.
- Callers draw in this order (`Client/PristonTale.Gameplay/World/GameScene.Draw`): `PristonRenderer.Draw(camera)` ->
  effects that add to the HDR scene (monster mesh effects, return effect, original particles, skill VFX) ->
  `PristonRenderer.ComposeScene()` -> UI in sRGB. The HDR scene stays bound between `Draw` and `ComposeScene`.
- Asset preparation is off-thread: `PrepareStageTexturesAsync` / `PrepareActorResourcesAsync` decode textures (two
  decode slots) and build actor geometry on the thread pool; the field streamer
  (`Client/PristonTale.Gameplay/World/Streaming/FieldResourceStreamer.cs`) awaits them.
- GPU upload is incremental on the main thread: `AddStageIncrementally` returns an enumerator; each `MoveNext` does one
  indivisible step (one texture upload, one mesh upload, a material setup, or a poll of a worker task) and reports it
  to `PristonStreamingStats`. The streamer advances it within `FieldStreamingPolicy.UploadBudgetMilliseconds` (2 ms) and
  at most 32 steps per frame. The stage publishes (joins `_stages`) only at the end; an abandoned enumerator disposes
  its GPU resources.
- `RequirePreparedTextures()` (set by `GameScene`) makes an unprepared texture upload throw instead of decoding
  synchronously on the main thread. The synchronous `AddStage`/`Load` path is for loading screens and tools.
- Settings: `PresentationSettings.RenderingChanged` calls `ApplyQuality` on the main thread at the frame boundary; it
  may reallocate the sun shadow atlas (releasing the old one first) and reload the colour-grade LUT from disk.
- `ResetTemporalState()` after camera cuts and teleports: drops TAA history and snaps exposure.

## Original and glTF formats

The engine builds [SharpGLTF.Core 1.0.7](../ThirdParty/SharpGLTF.Core/README.md) from source so the same glTF reader
works with desktop and Android full trimming. Unknown JSON extensions keep their DOM; KTX2 headers use explicit
little-endian fields and validation diagnostics use the typed schema indexes. The desktop exporter continues to
reference SharpGLTF.Toolkit 1.0.7; the Core assembly retains its public strong-name identity.

Described in Etervale's terms; the readers of the original formats keep every field, including padding, for round-trip
checks.

Some shipped models, skeletons, model infos, descriptors and textures keep every byte XOR 0x82 (`AssetMask`); each
reader unmasks a file whose own opening reads only through the mask: an SMD or SMB its `SMD ` signature, a model info
its zero padding, a descriptor its comment, command or blank, a BMP its `BM`, a JPEG or PNG its marker, a TGA no colour
map and a true-colour or run-length type. The stage collision reader does the same.

| Format | Reader | Contents and conventions |
|---|---|---|
| Stage `.smd` | `PristonSmdReader.ReadStage` | Header string `SMD Stage data Ver 0.72` (also 0.73), material group, vertices (fixed-point position, BGRA 16-bit colour = authored light), faces (three indices, material, texture-link pointer), texture links (per-corner UVs, chained for extra layers), lights (28-byte records: type flags, position, range, colour), the area index, a source trailer. Positions convert as (x, y, -z). |
| Model `.smd`, skeleton `.smb` | `PristonSmdReader.ReadModel` | Header `SMD Model data Ver 0.62` or a binary model layout; objects with parent names, base transform, rotation/position/scale keys and frame ranges; physique bone per vertex. Positions convert as (x, z, -y). |
| Model info `.inx` | `PristonInxReader`, `PristonInxWriter` | Mesh, motion and sub-model file names, high/default/low LOD object groups, 512 motion entries of 172 bytes, talk and NPC motions; two layouts differ only in the item-code list width (written with short codes, names in CP949). Keywords from the path hash of the file's own path under the assets root (`PristonModelPaths.AssetPath`: from the given root, else from the path's `assets` folder; and the linked model's `.inx`) protect the model and, with character motions and no talk motions, each motion's start and end frame. Without a motion file a model plays the motions of the model it links to (`LinkFile`). |
| Model descriptor `.ini`, `.inf` | `PristonModelText` | CP949 text the model info is compiled from. Words split by spaces and tabs (a quoted word to its closing quote), lines of at most 511 bytes. `*모양파일` model, `*동작파일` motion file, `*보조동작파일` sub model, `*파일연결` linked model, `*표정파일`/`*표정파일연결` talk motions, each stored with the descriptor's directory; `*정밀모양`/`*보통모양`/`*저질모양` LOD names; `*동작모음` (and `*표정모음`) adds a motion file, the motions after it playing from it (`MotionFrame`; a glTF file may name a clip after it, its index + 1, read from the file's JSON alone, `GltfModelReader.ClipNames`). Any other command naming 동작 is a motion: start, end, up to four events (ticks from the start), then 반복 (loops) or a key character, then a chance `(n)` (lost when it follows the frames directly); its state from the words of its name, a death ending 8 frames early; `*착용무기` (모두, 없음, item categories), `*적용직업`, `*해당위치` (마을, 필드) and `*적용기술` restrict the motion before them. A command naming 표정 is a talk motion. The idle and talk chances fill the 100-slot selection tables, the largest taking the rest. Every descriptor of the game's characters reads as its shipped `.inx` (ModelTextTests) but three edited after it. |
| Camera path `.cam` | `PristonCameraPath.ReadCam` | Position and rotation keys of the opening cinematic, 160 ticks per frame. |
| Textures `.bmp`, `.tga`, `.jpg` | `PristonImageDecoder` | BMP (always opaque; a variant stores its first 14 header bytes with i*i added to byte i), TGA (alpha; true colour stored or run-length, plain or with the same masked header over 18 bytes), others through StbImageSharp; a missing extension is retried as `.bmp`, `.tga`, `.jpg`, `.jpeg`. |
| glTF `.glb`, `.gltf` | `GltfModelReader.Read` | Read in glTF space (right-handed, +Y up, metres); the `.gltf`'s external buffers and images are found through `AssetFiles`. The node hierarchy at rest (a sheared node matrix is refused); the triangle primitives of the default scene (strips and fans unrolled) with position, normal, tangent (w the bitangent sign), two UV sets, linear colour and four joints and weights (the four largest of `JOINTS_0`/`JOINTS_1`, summing 1; an unweighted vertex follows its first joint); a skinned primitive's vertices are in its skin's bind space, a rigid one's in its node's. Skins as joint nodes and inverse binds (identity when the file has none). `Bounds` is the extent drawn at rest. Animations keep translation, rotation and scale channels with their keys (step, linear, or cubic spline with in and out tangents per second). Materials: alpha mode and cutoff (masked only), double-sided, unlit, base colour, metallic-roughness (G roughness, B metallic), normal and scale, occlusion (R) and strength, emissive and strength (`KHR_materials_emissive_strength`), clearcoat with its roughness and normal, sheen colour and roughness, diffuse transmission and colour; spec-gloss materials take their diffuse as base colour, unmetallic, roughness 1 - glossiness. Each texture keeps its UV set (0 or 1; more is refused), wraps and `KHR_texture_transform`, and its PNG or JPEG image (the fallback when an extension put WebP, KTX2 or DDS first; none is refused). Images stay encoded. A primitive without normals takes flat ones and drops its tangents, as glTF requires; missing tangents stay zero. SharpGLTF's validation is skipped (exporters write cosmetic faults it refuses); data that would read out of range (an index past the vertices, an attribute shorter than the positions, a joint past the skin) is refused. Not read: morph targets and default weights, sampler filters, `EXT_mesh_gpu_instancing`, `KHR_materials_transmission`, `volume`, `ior`, `specular`, `anisotropy`, `iridescence`; Draco and meshopt compressed files do not load. |
| Sky manifest | `PristonSkyManifest` | Latin-1 text: profiles in braces, layer lines `FileName: ... FadeDelay: ... RGBA: r g b a`. Profile numbers come from field backdrop codes (`PristonSkyProfiles.Resolve`). |

- Fixed-point coordinates divide by `GameUnits.FixedScale` = 256. Distances are in Priston units (a map
  cell is 64 units).
- Animation time is in ticks of 160 per frame. Stage props advance 2000 ticks per second and start one frame in
  (160); actor motions use 160000/33 ticks per second scaled by the motion's playback rate.
- A skeleton merged from several motion files keeps, per bone and channel, the key range of each file. Only the range
  holding the frame is sampled: a bone with no keys there takes its bind pose (relative to its parent), a missing
  rotation the base rotation, a missing position the base position, a missing scale none. An actor's rotation does not
  interpolate toward a key past its motion's end frame; the key before it holds.
- Crowd level of detail (`CrowdAnimationLod`): a root actor samples its skeleton again every frame within 400 units of
  the focus of the last frame drawn (on screen or not), every second frame to 900, every fourth beyond and every eighth
  off screen (its last world bounds outside the view), staggered by its slot; a new motion is sampled at once, an actor
  coming into view at once, and its world moves the palette every frame. The world and motion setters
  (`SetActorWorld`, `SetActorMotion`, `RestartActorMotion`, `SeekActorMotion`) only store the change: the frame's
  animation update finds it and updates each actor once, by these rules (at once only under
  `UseExternalAnimationClock`, which runs no such update). The target frame's portrait actor
  (`PortraitActor`, set by `HudTargetPortrait`) samples every frame wherever it stands. The palette's pose is a copy
  (`ActorPose`), so bone queries and portraits evaluating into the animator's buffer never change what is drawn; an
  attached actor (a held weapon) hangs from that pose. The render statistics show the actors posed and the actors in the
  last update (`Pose n/m`, `LastAnimationCounts`). With 176 actors in Ricarten (`--benchmark-render` with a crowd of
  150, GTX 1050 Ti) the animation update costs about 1 ms of CPU a frame and allocates about 0.3 KB.
- glTF actors (`PristonActor.Gltf`, `Rendering/Gltf`): `GltfActorSource.Load` reads the model, scales it by
  `UnitsPerMetre` (30) into actor space, lays its clips one after another on the actor timeline (each from a whole
  frame, as `Skeleton.FrameRanges`, so a motion entry with `MotionFrame` k + 1 plays clip k), takes the nodes as the
  skeleton's objects (attachments by name), splits each primitive into batches of at most 64 bones with their own
  compact palettes (a rigid primitive follows its node), derives missing tangents for normal-mapped primitives
  (`GltfTangents`) and packs every material's maps (`GltfMaterialPacking`: six textures, the base colour sRGB with its
  mips in linear light (an opaque material's alpha ignored), the normals, surface, emissive, sheen and transmission
  with the clearcoat in the surface's and emissive's alpha; the maps of one texture share the first one's UV set, wraps
  and transform, a map read otherwise is left out; colour averaged in linear light beside an alpha of data, data maps
  as stored (`PristonMipChain.BuildData`, `BuildColourAndData`) and each packed normal pair as a whole direction made
  unit length again (`BuildNormalPairs`)). The source keeps its model without images. `GltfTimelineAnimator` poses
  the clip whose range holds the frame (`GltfAnimator`: step, linear with rotations by slerp, cubic spline) and gives
  the nodes' worlds then every skin's joint matrices (inverse bind x joint world); each batch's palette takes those
  times the actor's world; an attached glTF actor (held by another) keeps its own pose under that world. The GPU
  buffers are shared per source and released with its last actor; the materials' textures (`GltfMaterialRuntime`) are
  uploaded once and stay with the renderer, as the legacy textures stay in the texture loader's cache, and the source
  drops its packed maps (packing them again from the file if another renderer asks); a gameplay overlay (`ActorShade`)
  adds over the base colour as on a legacy actor; the queues read the material's legacy runtime (masked: alpha tested, blended:
  transparent, double-sided: no culling). `PristonActorLoader.Load` takes model info whose model resolves to a `.glb` or
  `.gltf` (a descriptor's `*동작모음` names the clip its motions play); `LoadGltf` loads one directly with its first
  clip as Stand. `--capture-gltf` draws glTF models beside a
  legacy NPC (testing.md).
- Materials: a TGA or opacity-mapped texture is a cut-out (alpha test at 60/255). Original blend types 2-6 draw late
  (blended queue) unless the material is an opaque cut-out; one layer above the base is carried over (multiply, add or
  sphere-map shine); there is no roughness or metalness in the data (`PristonMaterialAdapter` assigns 0.85 rough
  dielectric, water 0.12, shine 0.4). The ice surface flag is slippery floor only: the ice fields set it on snow,
  footprints and grass-to-snow tiles but not on the grass beside them, so it keeps the ground's 0.85.

## Scene data

- A stage becomes a `RenderStageHandle`: static batches (merged by material when it has no scroll, wind, layers or
  transparency), animated scenery groups sharing bone palettes, a static shadow aggregate per grid cell, the stage's
  lights split into ground lights and glow (corona) lights, `PristonStageBakedLight` and `PristonStageLightField`.
- The static batches and shadow aggregates of a stage share one vertex buffer and one index buffer
  (`PristonStaticArena`): each mesh lies at its base vertex and start index, its indices relative to it (16-bit while
  every mesh has at most 65535 vertices). The buffers are created once the stage's meshes are known; streaming creates
  them in one step and copies one mesh a step. Scrolling batches keep their own dynamic buffers.
- Stage normals: the stage file has none per vertex, so `PristonStageNormals` computes one per face corner over the whole
  stage before the faces are split by material: the area-weighted normals of every face touching the corner's position
  that leans at most 60 degrees (`CreaseDegrees`) from the corner's face. Faces of materials never drawn (invisible or without a texture) take no part, so a collision-only ramp or blocker on the ground's vertices does not bend it. Ground stays smooth across material and UV
  seams (the sun's N.L is continuous across ground triangles) and walls keep their edge with the floor. The normal
  rides on `PristonCornerVertex.Normal`; corners without one (models) are still averaged over their welded faces, and
  scrolling materials keep per-triangle normals.
- Actors (`AddActor`) get GPU resources shared per `PristonActor`, a bone palette (at most 64 bones,
  `PristonShaderLibrary.MaxBones`; every palette a frame draws goes once into the palette atlas, below), rebuilt
  normals, and can be attached to a parent bone (`AttachActor`). A corner keeps the file's smooth normal (as the
  original shades a body) while it lies within 40 degrees of the normal rebuilt from the bind-pose faces, and takes the
  rebuilt one beyond (a hard edge the file averaged across). The rebuilt normal averages the faces within 60 degrees of
  the corner's own, so hard surfaces keep their edges, except around a fold (a face creased against the faces across all
  three of its edges, the bend of a low-polygon body), where every face around a position is averaged so the bend shades
  without a flat triangle.
- Palette atlas (`PristonPaletteAtlas`, rows kept by `PristonPaletteRows`): every skinned pose a frame draws lives in
  one `Vector4` texture (1024 rows a line, growing by whole lines), each palette's rows (three per bone) followed by its
  previous frame's. After a queue is built (`PristonShaderLibrary.PlacePalettes`: the frame's opaque, cut-out,
  transparent and shadow-caster queues, or a portrait's) its palettes are placed and uploaded once, before the first
  pass; a draw passes only where its rows start (`PaletteBases`) instead of copying the palette into its constants
  (about 6 KB a skinned draw, in the pre-pass, the lit pass, each cascade and each lamp face). A palette packed after
  the placement, or placed for another motion frame, is placed again and uploaded at once
  (`PristonRenderStats.LatePalettePlacements`, in the render benchmark's last frame). The rows start over each frame:
  the upload is recorded in the frame's commands after every draw before it. Placement marks are unique across atlases
  (each renderer keeps one). The vertex shaders read the same floats the constants held: rigid actors render as they
  did, glTF actors (four weighted bones) within a few pixels of 3 levels, as the GPU compiler schedules the sums
  differently.
- Gameplay looks (`PristonRenderer.Appearance.cs`): `SetActorAppearance(handle, PristonActorAppearance)` sets a signed
  light tint (`Tint`, 1 = a white light added to the lit colour, negative takes light away; the surface shader's
  `ActorTint`), `Opacity` (below 1 the actor's batches move to the transparent queue, blend over the scene without
  depth writes and cast no shadow), `Wobble` (vertices shift up to 2 units along 32-unit sine waves, `ActorParams`),
  `CastsShadow`, an `Overlay` texture added as the second layer on uv0 and scrolled by a texture form state
  (`PrepareActorOverlayAsync` decodes it first; it shows once ready), and `Scale` of an attached item about its bone.
  `AddActorEcho(source, lagFrames, parent)` adds a copy that plays the source's clip `lagFrames` behind and hides while
  that frame lies before the clip start (afterimages), or a copy of an attached item on `parent` or the item's own
  parent (an enlarged weapon). Echoes cast no shadow; remove them with `RemoveActor`.
- `RenderQueueBuilder` frustum-culls batches by bounds and sorts: opaque and alpha-tested by state key then front to
  back, transparent back to front, shadow casters by state key. Shadow casters are collected before culling.
- Queues: `Opaque`, `AlphaTest`, `Transparent` (`PristonMaterialRuntimeFactory.Classify`).

## Frame graph

`PristonRenderer.Draw`, then `ComposeScene`. Each row is a `RenderSection` of the profiler.

| # | Section | Runs when | Work |
|---|---|---|---|
| 1 | `Lighting` | always | Day/night state, photometric light, exposure inputs; transient lights then nearest lamps up to `localLightLimit`. |
| 2 | `Queue` | always | Culling and sorting; shadow casters when a sun or lamp shadow redraws this frame. |
| 3 | `SunShadow` | sun shadows on and the refresh scheduler fires | Cascades of this refresh into their atlas tiles. |
| 4 | `LampShadows` | shadows on, lamps lit, rows to redraw | Cube faces of new lamp rows and one other row in turn. |
| 5 | `SkyCapture` | fog on, sky visible, sky changed | Four 32-px tiles of the dome for the fog colour. |
| 6 | `Environment` | IBL on, every 250 ms | Six dome faces, SH irradiance, octahedral map, prefiltered atlas. |
| 7 | `Sky` | always | Domes: their layers into the sky target (sRGB codes in half floats), then `SkyComposite` fills every scene target. Realistic sky: `SkyScene` straight into the scene's colour and motion, after the pre-pass's AO (between 9 and 10) only where no surface wrote a depth, else (no pre-pass, or a pre-passed surface whose blend reads the colour under it) over the whole target before the surfaces. |
| 8 | `Prepass` | no MSAA, not `Overdraw` | Depth, linear depth, normals (smoothness in alpha), motion of opaque surfaces and cut-outs. |
| 9 | `AmbientOcclusion` | pre-pass ran and AO or contact shadows on | Half-resolution depth copy, GTAO and contact shadows at half resolution, blur. |
| 10 | `LightCulling` | any local light | 16x16 tile masks (depth-bounded after the pre-pass). |
| - | (outline) | an actor with `SetActorOutline` | `DrawOutlines`: the actor flat in one colour, shifted 1.4 px scaled by the screen height over 600 (times the outline strength) in four directions, pushed back 16 units and writing depth, so the lit actor covers it and only a rim stays. |
| 11 | `Opaque`, `Masked` | always | Lit pass; after the pre-pass it tests its surfaces for equal depth without writing it (cut-out texels the pre-pass discarded fail before shading). Without the pre-pass, TAA motion is written here. |
| 12 | `Reflections` | pre-pass, SSR on, a surface with roughness < 0.3 seen | Scene copy and screen-space reflections. |
| 13 | `Transparent` | always | Blended queue, back to front. |
| - | (calibration) | `calibrationSpheres` | Grey and chrome sphere through the lit pass. |
| 14 | `Glow` | always | Coronas of glow lights and glow-emitter props, scaled by the lamp factor. |
| 15 | `Volumetric` | pre-pass, volumetric on, sun shadows on, sun up | March, accumulate, composite over the scene. |
| - | effects | caller | Rain (`PristonRain`), then particles, VFX, mesh effects into the bound HDR scene. |
| 16 | `Temporal` | TAA | Resolve into history (`ComposeScene`). |
| 17 | `Exposure` | auto exposure | Histogram and adaptation, no read-back. |
| 18 | `Bloom` | bloom not `Off` | Six-level pyramid. |
| 19 | `DisplayTransform` | always | Final pass into the caller's target (or an 8-bit target for FXAA/SMAA). |
| 20 | `PostAntiAliasing` | FXAA or SMAA | Filter into the caller's target. |

Mode switches: `Taa` and `Msaa` are exclusive; MSAA (2-4 samples) disables the pre-pass and therefore AO, contact
shadows, SSR, volumetric light, soft particles and depth-bounded tiles. `Overdraw` disables TAA, the pre-pass, the sky
and IBL and draws everything additive. `Underground` removes sun, sky dome and shadows and lights with a fixed ambient
and lamps at full.

## Render targets

| Target | Format | Notes |
|---|---|---|
| Scene colour + depth | HalfVector4, Depth32Float (reversed) | Pre-exposed linear radiance; MSAA when `Msaa`; `PreserveContents`, filled by `SkyComposite` or the realistic sky's `SkyScene`. With `Taa` and a viewport covering the caller's target, the caller's size times `renderScale` (as is every target below sized from the scene), the viewport scaled with it (`PristonSceneTargets.Viewport`). |
| Motion | HalfVector4 | TAA only: uv motion, previous view depth, view depth (negative on cut-outs). |
| Linear depth, normals | R32F, RGBA8 | Pre-pass only; `SceneLinearDepth` exposes the depth to effects (null without pre-pass). |
| Sky | sRGB codes in half floats | Dome layers with original blends, or the realistic sky, decoded into the scene. |
| Sun shadow atlas | D32F depth surface, `shadowMapSize` | 2x2 tiles from two cascades; casters write depth only (an opaque caster runs no pixel shader) and the lighting samples it; falls back by halves to 1024 if allocation fails. |
| Lamp shadow atlas | R32F | One row per lamp, six faces of `lampShadowTileSize`. |
| TAA history | 2 x HalfVector4 | Compressed colour and view depth, ping-pong; the caller's size, which the resolve outputs whatever the scene's. |
| Environment | 64-px face atlas, octahedral 128 base + 5 levels atlas, 32x32 BRDF LUT, SH buffer (10 entries) | Rebuilt every 250 ms. |
| Post | bloom pyramid (6 levels from half resolution), 8-bit LDR target for FXAA/SMAA, SMAA edges/weights | |

The caller's targets and viewport are captured in `PristonSceneTargets.Begin` and restored by `Compose`, so a scene can
render into the back buffer or any 8-bit target (portraits, captures). `sceneScalePercent` scales the HDR targets and
scene viewport only for a full back-buffer caller. The sky, pre-pass, motion and effects share that viewport; post
composition restores the output viewport, keeping HUD and pointer coordinates at the surface size. Off-screen and
partial-viewport callers retain their sizes. `PristonBoundTargets` saves and restores bindings without allocating:
the device copies exactly as many bindings as are bound, so it keeps one array for every count.

## Light model

All light is photometric (`Lighting/PristonPhotometry.cs`, `PristonDayNightCycle.cs`):

- **Sun:** keeps the game's hours (`GameHours`, which the server's night rules use too: day from 4:00, the evening glow
  from 22:00, night from 23:00): it rises at 4:00 and sets at 22:15 (`Sunrise`, `Sunset`), so the glow hour meets a low
  red sun and the night's start a dark sky; arc east (+X) to west, tilted toward -Z. The light gradient's keys
  (`DayNightSettings.DefaultGradient`) follow the same hours. The classic sky picks the day, glow and night profiles by
  those periods (`PristonSkyProfiles.Select`). Direct illuminance
  120000 lux reduced by air mass (Kasten-Young) and broadband extinction, faded over the disc crossing the horizon;
  reddened per channel by spectral extinction (the low sun turns orange).
- **Sky:** 1200 lux at the horizon plus 20000 x sin(elevation)^0.8, falling by e every 1.6 degrees below the horizon;
  cooler than the gradient's ambient when the sun is high.
- **Night:** the day/night gradient (`DayNightSettings.DefaultGradient`) gives original light levels; a level becomes
  illuminance as level^1.4 x 10 lux (`LevelToIlluminance`), at half scale for moon and night sky. The moon
  shines from a fixed high direction with the colour of sunlight; the night's blue is applied by mesopic vision in the
  final pass ([shaders.md](shaders.md)), so specular light keeps the colour of the diffuse light.
- **Ground bounce:** 0.2 albedo of the horizontal illuminance for downward surfaces.
- **Stage lamps:** authored colour as a original level x 2, inverse-square from a shared 150-unit reference, windowed to
  zero at the authored range (600 when unset), scaled by the field's lamp intensity and range and by the lamp factor
  (off above 4 degrees of sun elevation, full at 2 degrees below). Lamps flagged as lens lights get coronas only
  unless also dynamic.
- **Transient lights** (`PristonTransientLights`, combat and spells): at most 80 alive, the 8 nearest the focus shaded,
  power decaying 70 times a second; by day scaled to 12 % of the daylight so they still read.
- **Shader units:** light colour = illuminance / pi x pre-exposure. Pre-exposure = pi x 0.4 / 2^EV100 of the incident
  reading, so a white surface under the metered light is near 1 at every hour.
- **Exposure** (`PristonFrameExposure`, `Post/PristonAutoExposure`): incident EV100 = log2(E x 100 / 250) of the
  horizontal illuminance; display scale adds `CompensationStops` (+0.5 stop day key, a dimming of up to 1.9 stops below
  EV 15 for dusk and night) and the user's compensation. With `autoExposure` the GPU meters a reflected reading
  (K = 12.5) from a 128-bin histogram, blends it with the incident reading by day (weight 0.6, night: image only) and
  adapts in 0.6 s toward brighter, 2.2 s toward darker; the light model's own change applies at once.
- **Self-illumination and display-referred art** (sky, glows, particles, VFX) divide by the display scale; at night
  emissive albedo 1 is 40 cd/m^2 (`EmissiveLuminance`). Characters and monsters are not light sources: their
  self-illuminated parts stay at the display level by day and by night (`RenderBatch.IsActor`, `ActorReceiver`).
- **Authored per-vertex light:** stage vertex colours carry the art's shading and tint the albedo in linear light.
  Scenery models (windmills, cranes, flags, static or animated) have no vertex light, so each surface takes the mean
  linear luminance of the stage's vertex light on faces with the same texture, or the stage mean
  (`PristonStageBakedLight`). Actors take the light of the highest upward floor triangle under their feet, averaged over
  a few points (`PristonStageLightField`, `RenderBatch.FloorLight`, shader `DrawLight`); `ActorFloorLight = false`
  (character select) and portraits use full light. The authored light also occludes the sky's reflections.
- **Distance fog** (`PristonDistanceFog`): from 2208 units, opacity 0.85 x (1 - exp(-0.0003 d)), colour from the sky
  capture plus forward-scattered sun (Henyey-Greenstein g = 0.7, Schlick form); the sun term fades out by 7 degrees
  below the horizon, and as the opacity reaches its cap, since the capture already holds the sky's glow around the sun:
  a surface the fog hides takes the sky behind it, not a brighter silhouette.
  `Classic` draws as `Atmospheric`.
- **Foliage:** every cut-out outside the blended queue, including late-flagged leaves, is drawn opaque by the pre-pass
  with its own depth, motion and occlusion; the lit pass shades it at that depth. Two-sided lit cut-outs transmit 45 %
  of the sun from behind.

## Realistic sky

With `realisticSky` on (`PristonRenderer.RealisticSky`), `PristonPhysicalSky` (`Shaders/Passes/Atmosphere.fx`) paints
the sky instead of the painted domes over a game field outdoors (`FieldSky`, set by the game scene; the opening and the
other screens keep their domes); the domes stay the classic sky. For the fog's sky capture and the image-based
lighting it writes display-referred sRGB into the targets the domes use (`DrawPhysicalSky`, technique `Sky`, with an
8-bit dither). For the scene it draws straight into the HDR colour and motion targets (`DrawSceneSky`, technique
`SkyScene`: the same level over the display scale, brightened by a flash, the sky's motion marker and depth, no
dither in half floats): after the depth pre-pass with a depth test (`PristonDepth.Read`, the full-screen triangle at
the cleared depth), so only the pixels where the sky shows are shaded, and over the whole target before the surfaces
without the pre-pass or when the queue holds a pre-passed surface whose blend reads the colour under it
(`BlendsOverPrepass`: the lit pass draws only that surface at its pixels, so its translucent edges blend over the
colour already there, which must be the sky's and not the target's last frame). A surface whose output alpha is 1
does not read it: most of the original game's surfaces take the alpha blend at zero transparency over textures with
full alpha (`PristonTextureLoader.IsOpaque`, a world BMP) and vertices with full alpha (`RenderBatch.OpaqueVertices`),
so Ricarten's town draws the sky only where it shows. The domes' sky target and `SkyComposite` are not used then.

- Atmosphere (after Hillaire 2020): the transmittance table (256 x 64) and the multiple scattering table (32 x 32) are
  built once; the sky view (256 x 128, the sky's radiance around the viewer for the sun and the moon) whenever the sun
  or the moon moves or the moon's light against the sun's changes, however little, so a moving sky changes without
  steps; the exposure only scales its reads (`SkyViewLight`: both lights carry the same pre-exposure, so the scaled
  table is the rebuilt one), with a rebuild past a factor of two. The moon's sky fades out of it as the sun climbs from
  the horizon to about 3 degrees (`MoonSkyFades`), where it is a fraction of a level of the sun's, and is left out
  above (`UpdatePhysicalSky`, before the scene's targets bind). Rayleigh, Mie and ozone of a clear Earth day, lengths in km.
- Sun: the hour's direction (`PristonDayNightCycle`), 120000 lux outside the atmosphere in the frame's pre-exposed
  units; its disc (0.008 rad, limb-darkened, a soft edge) dimmed once by the air toward it, with the aureole the air
  scatters around it, and hidden by any cloud with a body (the share a cloud lets through would still clip white; the
  light through it is the cloud's own scattering). A morning mist veils the disc and widens the glow, so the sun shows
  as a soft bright patch. A soft knee above 0.6 of the display keeps a bright sky's and a sunlit cloud's hue and
  shading, and far past white (the sun) bleaches toward white-gold.
- Moon: a fixed high direction, its light 0.3 lux times its lit share; its disc (0.013 rad) lit as a sphere by its
  phase (`MoonPhase`, from the server clock: `WorldClock.MoonPhaseAt`, a cycle of 8 game days), mottled maria and a
  faint earthshine.
- Stars and the Milky Way: one star in a share of cells of a sky turning with the hour, twinkling, tinted; a faint
  mottled band; with the airglow they fade in as the sun sinks from 2 to 12 degrees below the horizon.
- Aurora (`Aurora`, the ice fields at night): thin folded green curtains turning violet at their tops, in 20 layers
  that stand them in rays, waving slowly between the horizon and the zenith.
- Rainbow (`RainbowStrength`): the primary bow at 40.6 to 42.5 degrees from the antisolar point and the fainter
  reversed secondary at 50.5 to 53.5, while a light rain falls (none in a downpour or without rain) through a sky the
  sun shines through, with the sun between 3 and 42 degrees up.
- Cirrus: a few patches of fine fibres combed along the wind at 8 km, most of the sky left clear, under a clear sky
  and fading as the clouds gather.
- Volumetric clouds (`cloudQuality`; after Schneider's Nubis): a cumulus layer from 1.5 to 4 km in a 64^3 half-float
  tiling noise volume (`PristonCloudNoise`: Perlin-Worley shape, Worley fBm detail; generated once on the thread pool from
  the client's start and shared by every renderer, `Shared`) under a broad coverage pattern (one
  slice of the volume's shape channel, baked into a 64^2 `HalfSingle` texture so a step reads it with one 2D fetch;
  where the height profile cannot reach the coverage's threshold the step skips the shape noise, since the density is
  zero there); the coverage grows from a fair sky's 30 % to 95 % of the visible sky as the clouds gather and closes
  further in rain, where a stratus deck fills the layer's lower half and the denser clouds go dark below. Single
  scattering with the powder effect, a diffuse multiple-scattering term that keeps a deck's base grey, and the sky's
  light; a strike lights the clouds from inside on its side of the sky (`PristonWeather.FlashAzimuth`, added as the sky
  draws, since the flash is too brief for the clouds' history). The clouds drift with a base wind plus the weather's and
  stay in place as the camera moves. Their hemisphere (azimuth by elevation, the elevation's square root down the
  height, so the low sky holds most texels) at 768 x 192, 1024 x 256 or 1536 x 384 marches one texel of each 2x2 block
  in turn each march, blended 3 % into its history (`CloudHistory` keeps 97 %): a texel waits four marches at most and
  the march's step jitter averages over about 130 marches (about two seconds at 60), so the texels updating in turn
  leave no grain. A new sky (start, warp, quality change) fills each texel with one march and then takes a plain average
  (the n-th march of a texel weighs 1 / (n + 1)) until the weight reaches 3 %, so its start shows no lattice. A march
  after a second without the sky (underground), a turn of the sun or the moon past 0.02 rad (a set hour), a change of
  coverage past 0.05 or of the exposure past a factor of two starts a new sky too, since the history holds another
  light. Between marches the history, which holds pre-exposed light, takes the exposure's ratio (`CloudMotion.z`).
  The clouds march, and their shadow redraws, at most 60 times
  a second (`CloudMarchRate`, through the sun shadow's `FixedRateRefreshScheduler`), so a faster frame rate costs no
  more cloud work a second; a frame between marches keeps the last one. The history follows the clouds: each march it is
  read where the cloud at a texel's direction (a third of the way up the layer) was seen at the last one, moved by the
  wind's and the camera's motion (`CloudMotion`; a jump past 2 km, a warp, starts the clouds over), so a drifting cloud
  leaves no second, wavering edge. The light march's samples are jittered each march too, so the clouds' shading shows
  no drifting contour bands. The march takes a step every 0.25 km of the layer crossed (12 to 48 steps) and 4 toward the
  light. The history is moved through a Catmull-Rom spline, which keeps the clouds' edges. The sky reads the hemisphere
  as the average of four bilinear reads half a texel around the direction on each axis (`ShownClouds`): the texel marched
  last stands out from the rest of its 2x2 block, a pattern two texels wide that this average cancels at every sub-texel
  position, where a spline would sharpen it into a grain that grows as the clouds drift. The
  eroding detail (a 1.4 km tile) fades out between 12 and 30 km, where its cells would shimmer, and far clouds fade into
  the haze over 35 km. The sun lights the clouds by day and the moon by night, and at night they keep a glow of their
  own (the night sky's, the moon's and the town's), so a stormy night shows its deck; under a closing sky the far haze
  takes the deck's grey instead of opening onto the horizon, the light that reaches the clouds turns grey as their
  ambient light does, and the whole sky loses 90 % of its hue (`ClosedSkyGrey`), so a rain or a storm at dawn or dusk
  shows a grey deck and grey fog, not an orange glow. A cloud with a body hides the stars and the moon as it hides the
  sun. Off: an overcast sky turns a flat grey instead.
- Cloud shadows: the clouds' transmittance toward the sun over 6 km around the camera (256^2), read by the surfaces'
  sun term (`Surface.fx` `CloudShadowAt`, `PristonCloudShadowFrame`) at the clear share of the sky (an overcast sky
  already dims the sun evenly), only while the sun stands more than about 3 degrees up
  (`PristonPhysicalSky.SunCastsCloudShadows`, a sine of 0.05). A march drawing no shadow (strength 0) skips its pass;
  the strength the surfaces read comes from the same march.

## Weather

`PristonRenderer.Weather` (`PristonWeather`: cloud and rain 0..1, the lightning flash 0..1, the wind) changes the frame
(`PristonRenderer.Weather.cs`):

- Sky: with the classic sky, half the sky clouded shows the rain dome (`FIELD_BACKIMAGE_RAIN`, profile 7) at every
  hour, as the original switched to it, cross-faded like any profile change (`SkyProfileNow`); the realistic sky draws
  the weather's clouds instead. The rain dome is an open cylinder whose rim stands about 22 degrees up: a profile whose
  opaque layers stop below 0.8 radians (`PristonSkyLibrary.OpenTopElevation`) leaves the zenith open, so at load its
  outermost opaque layer is mirrored up over its rim to the zenith (`CapAbove`: each vertex keeps its direction,
  distance and texture coordinates, its elevation below the rim becomes as far above it, stretched so the lowest ring
  meets at the zenith) and drawn right after that layer. The rim's vertices stay in place, so the clouds go on past the
  rim without a seam instead of the hour's clear colour showing above it.
- Light (`WeatherLight`, in `BuildFrameLighting`): an overcast or rainy sky is fully clouded, eased in and out over
  6 s; the direct sun keeps the clear share squared (`SunThrough`: none under a full cover, so an overcast day casts no
  shadows), or 70 % of it while a sunshower's break passes the sun (`PristonWeather.SunBreak`); full cloud keeps 70 % of
  the sky light, 60 % of it turned grey; the exposure meters the scene 0.62 times as bright (and 0.85 of that in full rain) so the weather
  darkens it; rain lights the lamps by its share, fully in a downpour; a full flash adds 0.6 of the metered
  illuminance as cold sky light the exposure does not meter (about twice a storm's light at its peak, at any hour) and
  draws the sky dome three times as bright (`SkyFlash`).
- Fog (`WeatherFog`): full rain starts the distance fog at 35 % of its distance and makes it four times as dense; a
  field with a morning mist (`MorningMist`: a forest's 1, or the strength `FieldDef.MorningMist` names, Ricarten's 0.8
  for a town in the clouds) brings it to 1 / (1 + 2 x strength) of its distance and makes it 1 + 2 x strength times
  as dense at 4:30 as the day breaks, rising from 3:00 and lifting by 8:00, and thickens the volumetric light's medium 1 + 3 x strength
  times, so the low sun draws shafts through it.
- `RainRadiance`: a drop's light, the sky light plus a quarter of the sun on a white surface, at least 0.07 of the
  metered level.

`PristonRain` draws between the opaque scene and the effects, testing the depth buffer without writing it:

- Drops (`Rain.fx` `Drops`): a fixed buffer of 18000 near and 10000 far streaks with seeds; the shader places each in a
  box 900 (near) or 2600 (far) units wide and 900 tall around a point 240 units ahead of the eye, falling at 0.8 to 1.2
  times 850 units per second plus the wind, wrapping as the camera moves, so nothing moves on the CPU. The shader's
  clock runs while it rains and wraps after an hour (`ClockPeriod`), so the drops jump only after an hour of rain. The
  rain's share of each layer is drawn. A streak spans 1/26 s of its velocity seen from the moving camera, at least 1.3
  pixels wide at 1080 lines; a drop thinner than that (0.5 units) fades by the ratio, so far rain reads as a veil. The
  part of a streak under the occlusion map's surface is discarded.
- Occlusion (`PristonRainOcclusion`): the highest walkable surface of every 8-unit cell in 256 x 256 cells around the
  player, from the loaded fields' collision, kept toroidally so a walk reads only the new rows (at most 4096 cells a
  frame); uploaded to an R32F texture at most every 0.1 s while it changes.
- Splashes (`Rain.fx` `Splashes`): up to 520 at full rain within 460 units of the player, on the map's surfaces (roofs
  and ground), 0.3 s each: a faint spreading ring and four fine droplets thrown up and out on a camera-facing quad. A
  lighter rain lands fewer (the rain's share to the power 1.5), smaller (half the size at the lightest) and fainter
  (35 % the opacity) splashes (`SplashesPerSecond`, `SplashSize`, `SplashOpacity`).

## Shadows

- **Sun cascades** (`Lighting/PristonShadowCascades.cs`): up to 4 over 9000 units of view depth from 60, practical split
  (lambda 0.8), each slice enclosed in a sphere, casters up to 4000 units beyond toward the light. A cascade's centre
  follows its focus by whole texels (`FollowFocus`: the sub-texel part of the focus's travel across the light is kept as
  a residual), so a still receiver keeps its place in the texel grid while the camera moves, and a turning sun pivots
  the grid about the focus, so still shadow edges stay in place. Cascades 0-1 refresh every update, 2 every second, 3
  every fourth on a refresh 2 skips, so no refresh draws more than three tiles; while the frame rate, smoothed over about
  20 frames, is above 125 FPS (until it falls below 115) cascade 1 takes every other refresh instead (those 2 skips), so
  its shadows still update at least 60 times a second; a new light direction or a focus jump over 350 units refreshes
  all. Refresh rate `shadowUpdateRate` (`FixedRateRefreshScheduler`), halved by moonlight. Between refreshes cascades
  0-1 (cascade 0 and every other frame cascade 1 at a high frame rate, `NearMaskFor`) still redraw on their current
  fit, so the characters near the camera cast from their current pose (a caster a refresh old darkens a running
  character lit from behind). With `shadowUpdateRate` 0 every frame refits the cascades it redraws every frame
  (`EveryFrameMask`), so their casters are also culled to their receivers' light-space footprint (`ReceiverFootprint`: the camera slice and the previous slice's blend
  band, widened by 24 texels of filter reach, and the farthest receiver from the light) and to the slice's own planes
  (its near and far depths and four sides, widened by the same reach): a caster wholly outside one of them whose shadow,
  swept along the light, never turns toward its inside shadows none of the slice; a map kept for later frames
  keeps its whole light box, which covers a camera that has turned since. Every cascade past the first also skips the
  casters whose shadow cannot reach a receiver that reads it (`ReachesReceivers`): a receiver reads cascade k only at a
  view depth of at least its near (the previous slice's blend band), so at least that far from the eye, whatever way the
  camera turns; a caster whose box swept along the light to the lowest stage, widened by the filter's reach, lies wholly
  nearer than that (less `EyeTravel`, 100 units) shadows none of them. A kept cascade is refitted once the eye has moved
  farther than `EyeTravel` from where it was fitted. Characters and monsters receive the sun's shadow 40 units further along the light
  (`ActorShadowBias`), so their own thin low-polygon bodies do not shade themselves in flickering triangles while
  buildings and trees still shade them. Over a cascade's blend band both cascades are sampled and blended, never one
  picked per pixel by noise. The filter is a continuous tent (`ShadowTent`): every texel it reaches is weighted by its
  distance to the point, so an edge slides continuously, and the result is the same in every frame. PCF (the moon): the
  5x5 tent, nine gathers. PCSS by day (light radius tangent 0.01): the 3x3 tent (four gathers), whose blocker count two
  rings of corners three and five texels out extend; a penumbra wider than 1.5 texels (tall casters far above the
  receiver) blends by 3 texels into a 16-tap disk of its radius, turned per pixel but not per frame, so the edges hold
  still on animated characters and without the temporal anti-aliasing. Casters draw two-sided, but for the sun's
  cascades a character's single-sided materials (not glTF) cull their back faces: a closed mesh's faces toward the light
  hold the depth nearest it either way. A character's shadow aggregate is split by sidedness for this. The wind/water
  displacement matches the lit pass.
- **Lamp shadows** (`Lighting/PristonLampShadows.cs`): the `lampShadowCount` lamps nearest the focus (after the
  transient lights) keep a row of six 90-degree cube faces storing distance / radius. A lamp keeps its row while it
  stays near; new rows draw at once, the others on every frame a skinned caster's bounds meet the lamp's sphere (and once
  more after the last one left, to clear its shadow), so the shadows follow moving actors without steps. Only skinned
  batches (actors, animated props) cast, those within the lamp's radius gathered once for its six faces (one farther
  away stands beyond every receiver it lights); the stage's own occlusion is in its authored light. The edge takes the 5x5 tent (`ShadowTent`), the same in every
  frame, not a few fixed taps that would print stepped copies of the silhouette. Characters and monsters do not receive lamp shadows
  (`ActorReceiver`): their smooth-shaded low-polygon bodies would be cut by the hard facets of their own and each
  other's silhouettes; they still cast onto the stage.
- `Ctrl+F5` toggles both in game.
- **Ground shadows** while shadow maps are off (`GameScene.Shadows.cs`): every character darkens the floor with
  `image/bshadow.bmp` one unit above its feet, turned with it (`VfxRenderer.AddGroundQuad`, the darkening blend), by its
  shadow size: half extents 12x10, 17x14, 26x20 or 38x30 units across and along it (players 1; a monster's or NPC's from
  its description, none for -1); a dead character's shadow goes 40 frames of 70 per second into its death.

## Screen-space and image-based passes

- **GTAO and contact shadows** (`Post/PristonScreenOcclusion.cs`): radius 90 units, at most 48 half-res pixels, its
  horizon steps reading a half-resolution copy of the depth (one texel per pixel); the contact march, 24 units toward
  the sun with 12-unit thickness and a fixed per-pixel jitter, reads the full-resolution depth, sun only. The lit pass
  upsamples by depth; AO also gives specular occlusion. The sun's visibility is the darker of the contact shadow and
  the cascades, so a surface both shade is not darkened twice; characters and monsters take no contact shadows (the march across
  their thin bodies left dark patches that moved with the view and the pose).
- **Image-based lighting** (`Lighting/PristonEnvironmentLighting.cs`): dome faces at 64 px, SH irradiance scaled to the
  light model's sky light (dome at most at its visible level, a uniform fill for the rest), five GGX levels from a
  128-px octahedral base (64 samples), split-sum table with multiple-scattering compensation. Off:
  hemispherical sky/ground ambient.
- **SSR** (`Post/PristonScreenReflections.cs`): rays up to 3000 units, after the opaque queues; a miss keeps the IBL.
- **Volumetric light** (`Lighting/PristonVolumetricLight.cs`): extinction 4e-5 per unit with a 600-unit scale height
  around 50 units below the focus, anisotropy 0.6, march to the fog start (at most 6000), history weight 0.125. The
  accumulation is upsampled by a 2x2 joint bilateral filter (bilinear in distance, steep in depth). The sky
  holds the air's own haze, so in front of it (and of what writes no depth, such as water) that share only darkens
  where shadowed; a thicker medium (the morning mist's) veils and dims it by the share the sky lacks (`SkyHaze`), so a
  misty sky and the water take the haze the surfaces do.

## Anti-aliasing

- **TAA** (`Post/PristonTemporalAntiAliasing.cs`): Halton (2, 3) jitter of 8 samples; current weight 0.08 at rest to
  0.35 at 3 px/frame, the ramp starting at 0.5 px (`StillSpeed`: leaves swaying and water rippling keep the weight at
  rest, where a heavier current frame shows the jitter as a pulse); a camera following a walking character keeps 79 %
  of the still frame's high-frequency detail (`--capture-motion`); variance clip gamma 1.25 over the 3x3 neighbourhood (a 5-tap cross left jittered stone and
  gold trims shimmering); Gaussian reconstruction of the current frame with sharpness 5 (a third of a pixel); the
  final pass's sharpening gets 0.4 more (capped at 1), since the average of the jittered frames keeps only about two
  thirds of fine texture contrast; depth tolerance 0.06; motion of skinned actors from the previous bone
  palette (`PristonSkinPalette` keeps the previous pose, stamped per motion frame, and the atlas holds it after the
  current one; a palette not packed in the motion frame, a still actor whose pose the level of detail kept, is placed
  once and read as both), of wind and water from the previous animation time. Cut-outs (foliage, flagged by a negative depth
  in the motion target) take a current weight of up to 0.3 and a gamma down to 0.9 in step with their speed (from 0.5,
  full at 3 px/frame), so moving leaves leave no ghost in the gaps, while leaves at rest keep the long history and show no
  frame's jitter over their fine texture. The current frame's nine Gaussian weights depend only on the jitter and are
  computed once a frame (`ReconstructionWeights`). Volumetric and AO noise rotate per frame only with TAA.
  Below 100% `renderScale` the `Upscale` technique resolves into the caller's size: the same Gaussian, now of each
  input neighbour's jittered sample's distance (in input pixels) from the output pixel, computed per pixel, and the
  current weight times the nearest sample's weight, so an output pixel far from every sample keeps more of its
  history; the jitter keeps its eight samples (a longer sequence moved the sky more from frame to frame). The scene's
  surfaces read their textures with a LOD bias of log2 of the scale
  (`FRAME_CONSTANTS` `MipBias`); the shadow casters and the sky's capture and environment faces, whose resolution is
  not the scene's, read them without it. The hover outline is measured in output pixels. The temporal `renderScale` takes priority over `sceneScalePercent`
when TAA is enabled, the viewport covers its target and `renderScale`
is below 100%. Otherwise, full back-buffer rendering can use
`sceneScalePercent`, preserving the mobile resolution policy.
The output resolution is tracked separately from the scene resolution.

- **Draw order:** a material's state sort key holds 16 bits of an FNV-1a hash of its base texture's name past the
  loader's absolute folder, folded to lower case, so batches tied in state and depth draw in one order on every install
  and in every process (an object's own hash code depends on what else the process allocated).
- **MSAA:** scene target requests 2-4 samples, negotiated against HDR colour
  and depth support; zero means single-sampled.
  The back buffer is never multisampled.
- **FXAA / SMAA 1x:** on the 8-bit display image after the final pass.

## Diagnostics

- `LastFrameStats` (`PristonRenderStats`): batches total/visible/culled, draw calls, triangles, state and texture
  changes, dynamic upload bytes, sun shadow update, lamp shadow cube maps redrawn (`L` in the title), shadow draw
  calls. Shown in the window title (`Ctrl+F3`).
- `Profiler` (`PristonFrameProfiler`): CPU time per `RenderSection`; GPU time from Vulkan timestamps after
  `EnableGpuTimers` (benchmark only), read back 4 frames later without waiting. Elapsed timestamps account for
  the graphics queue's counter width; unsupported queues leave GPU timers unavailable.
- `LastStreamingStats`: per `StreamingStep` count, total and worst main-thread milliseconds and bytes of the last stage
  upload (`[Stream] upload steps` log line). The same line includes the renderer's retained legacy texture count,
  RGBA mip payload bytes and missing-texture fallback entries. It excludes prepared CPU buffers, other loaders,
  render targets and driver allocations; compare with device memory samples instead of treating it as total GPU memory.
- `--benchmark-render <assets> <content> <report.json> <fieldId> <settings.json> [seconds runs hour orbit [distance
  [pitch [focusX focusZ [yaw]]]]]` in the regression runner writes frame/update/draw/present times, `CpuSectionsMs`,
  `GpuSectionsMs`, `StreamingUploadSteps` and a `<report>.png` capture ([testing.md](testing.md)).
- `--verify-shaders`, `--capture-sky`, `--check-look` and the render test suites (`RenderTests`, `RenderFidelityTests`,
  `PhotorealTests`, `MaterialAdapterTests`, `ShadowProjectionTests`, `SkinPaletteTests`, `ModelNormalTests`,
  `TransientLightTests`, `SkyTests`, `CameraTests`) cover the renderer.

## How to

- **Add a scene pass:** shader and owner per [shaders.md](shaders.md#how-to); add a `RenderSection` value; call it at
  the right point of `PristonRenderer.Draw` (or `PristonSceneTargets.Compose` for post), rebind the scene with
  `_sceneTargets.Bind()` and `_stateCache.InvalidateDeviceState()` after any off-screen target; gate it on the settings
  it needs (pre-pass, sun) and dispose it in `Dispose`; add a setting if optional
  ([client-settings.md](client-settings.md)); update the frame-graph table here and the benchmark section names in
  [testing.md](testing.md).
- **Draw something new into the HDR scene from another project:** draw between `Draw` and `ComposeScene`, use
  `PristonUnlitEffect` or `PristonVfxEffect` (display-referred colour divided by `SceneExposure`) and read
  `SceneLinearDepth` only when non-null.
- **Change a lighting constant:** the CPU side lives in `PristonPhotometry`, `PristonDayNightCycle` or the constants at
  the top of `PristonRenderer`; mirrored shader values are listed in [shaders.md](shaders.md#pitfalls). Re-run
  `--verify-shaders`, the render tests and `--benchmark-render` captures by day and at night (23:30).
- **Support a new original asset variant:** extend the reader in `Formats/`, keep unknown bytes in metadata, resolve paths
  through `AssetFiles`, add a fixture test (`BinaryCursorTests`, `RenderTests`), and describe the format here
  without citing the original source.
- **Add a streaming step:** yield a `StreamingWork` with a `StreamingStep` from `StageUploadSteps`; keep each step one
  indivisible GPU call; do CPU work in `Task.Run` and yield `StreamingWork.Wait` while polling.

## Pitfalls

- `Draw` leaves the HDR scene bound; anything drawn before `ComposeScene` lands in it, and the UI must come after.
- Scene depth is reversed (`PristonDepth`): 1 at the near plane, cleared to 0, tested with `GreaterEqual`, in a 32-bit
  float buffer. A camera, portrait or effect projection comes from `PristonDepth.Perspective`, and a scene draw uses
  `PristonDepth.Write`/`Read` (`Equal` for the lit pass over pre-passed surfaces, which must keep the pre-pass's vertex
  stage so their depth is bit-identical); MonoGame's `DepthStencilState.Default`/`DepthRead` and `Clear(Color)` (depth 1) reject
  everything there. Shadow maps keep the ordinary range. A 24-bit buffer with the near plane at 1 could not separate
  the original models' layered faces at range, and they flickered under the jitter.
- Binding a render target ends the Vulkan render pass; the profiler resets timestamps only outside one, so
  `_sceneTargets.Begin` precedes `Profiler.BeginFrame`.
- The sky capture is refreshed before the scene target is cleared, because binding another target may discard it.
- MonoGame clears `DiscardContents` targets on bind; scene, shadow and LDR targets are `PreserveContents` on purpose.
- Skinned meshes cull back faces like the stage (`PristonRasterizerStates.SingleSided`) unless the material is
  two-sided; drawn two-sided, the inner and back faces of clothes show through as dark triangles and fight the front
  faces while the model moves. Shadow casters draw two-sided, except a character's single-sided materials in the
  sun's cascades (see the sun shadow above).
- Cut-outs must stay in the alpha-tested queue (pre-pass depth, motion, AO); moving foliage to the blended queue makes
  it take the depth, motion and fog of what is behind (ghosted canopies under TAA).
- `_sunElevation` holds the sine of the elevation; thresholds such as `> -0.05` are in sine, not radians.
- Light selection is relative to the camera focus (`camera.Target`), not the camera position.
- Transient lights fill the first local-light slots; with `localLightLimit` 8 a fight can leave no stage lamps.
- Texture cache keys include the full directory: the same file name in two directories is two textures.
- A tool that renders every frame into a new 1920x1080 render target (created and disposed each frame) loses the
  Vulkan device after a few hundred frames; keep one target and reuse it, as `WeatherCaptureProbe` does.

## Offline material texture preparation

The legacy material texture loaders for the sky, opening, character selection, world and VFX optionally read `assets/cooked/etervale-material-v1/<key>.dds` with a `.dds.sha256` companion.
The key includes the preparation profile, source extension and SHA-256, opacity request flag and the distinct resolved
mask's extension and SHA-256. The profile is versioned whenever source decoding, opacity or mip rules change. The
DDS must contain a complete tightly packed classic RGBA8 mip chain with matching payload length and checksum.
ASTC 4x4 LDR can instead be stored in a restricted little-endian KTX 1 file `<key>.ktx` with `.ktx.sha256`:
2D, one face, no arrays or metadata, full mip chain and exact block lengths. The loader prefers ASTC only if the
Native capability query accepts the requested dimensions, levels and color format. The same encoded values are
sampled as UNORM for display-referred materials and sRGB for scene materials. Unsupported or corrupt ASTC falls
back to DDS, then the original source. Both formats use the existing GPU-thread upload path. The source files remain necessary for identity
and fallback. Missing, stale, invalid or unsupported cooked data falls back to the original preparation. UI, HUD atlas, icon, glTF and generated textures retain their own paths. The `[Cooked] sky` log reports hits, misses and
rejected files next to the existing `[Sky]` timing and texture payload size. `[Stream]` reports cumulative `cooked_hits`,
`cooked_misses` and `cooked_rejected` for the renderer's loader. `[Cooked] world` records the same cache and cook counters
once after the initial field and local player are added; it does not depend on a subsequent streaming publication.
It also counts cached ASTC textures and their compressed mip payload (`astc_textures`, `astc_texture_bytes`).
It describes the world renderer's cache at that point, not all later actors, UI textures or driver allocations.
Each loader checks for the profile at creation; no
textures are loaded merely because they have been cooked. Disable the optional cache by moving the profile directory
outside the asset root before starting the game. The existing DDS writer
receives exact precomputed pixels from [AssetDump](tools.md); DDS produced for Summit's own material/DIB profiles
is not accepted. ASTC hits are reported as `astc_hits` and `cooked_astc_hits`; texture byte estimates count compressed blocks. No memory budget or GPU lifetime changes are made by this path.

## Related

- [shaders.md](shaders.md): passes, conventions, register maps, shader validation.
- [client-settings.md](client-settings.md): every option, presets and GPU timings.
- [effects.md](effects.md): particles and VFX drawn into the HDR scene.
- [client.md](client.md): screens, `GameScene`, field streaming, HUD portrait.
- [world.md](world.md): server-side stage collision and the shared geometry.
- [testing.md](testing.md): regression runner, probes, benchmark arguments.
- [architecture.md](architecture.md): projects and threading model.
