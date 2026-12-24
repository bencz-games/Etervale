# Android platform

The Android runtime builds the same MonoGame Vulkan sources as desktop, linked with SDL2 and FAudio for ARM64.
The Java SDL activity supplies the Android surface. The managed host owns the game loop and orientation.
The managed project compiles the shared client; its Android host supplies storage paths and packaged XNB streams.

For APK installation, original assets, local SQLite provisioning and the optional ASTC cache, follow
[Android installation](android-installation.md). This document describes the build and runtime contracts.

## Read this when

- Building the native Android runtime or changing SDL Java, JNI or Android surface handling.
- Checking Android native dependency pins, ABI or load-segment alignment.

## Code map

| Path | Role |
|---|---|
| `Android/EtervaleNativeRuntime/CMakeLists.txt` | ARM64 native build of the shared runtime |
| `Android/tools/build_native.py` | Portable build, dependency preparation and ELF/Java validation |
| `Android/EtervaleSDL2Java/SDLActivity.edits.json` | Exact edits for managed-loop and lifecycle ownership |
| `Android/EtervaleSDL2Java/src/org/libsdl/app/EtervaleSDLActivity.java` | Native library selection, surface readiness and immersive display |
| `Android/EtervaleAndroidGame/` | Android application project, activity and APK content provider |
| `Android/tools/build_apk.py` | Fresh DesktopVK content build, Debug/Release APK packaging and archive validation |
| `monogame/runtime/externals.txt` | Native dependency pins and licence information |

## Build contract

The build takes explicit Android SDK, NDK and JDK directories. It uses NDK 27.2.12479018, native API 26,
SDK platform 36 for the Java bridge, JDK 21 (Java 11 bytecode), CMake, Git and Python 3.10 or later. APK packaging
additionally requires the .NET 11 Android workload, SDK platform 37 and build-tools 37.0.0. ARM64 is the supported build target.
The desktop solution does not require the Android SDK or workload. See the [README](../README.md#build) for commands.

SDL2 and FAudio are obtained at the revisions in `externals.txt`. Existing desktop dependency Git objects can be reused;
checked-out desktop sources and their build products are not modified. The build applies the official dependency patches
in isolated checkouts. It compiles the Java sources from that same pinned SDL2 checkout, verifies their blob identities,
and applies exact managed-loop and lifecycle edits only to the generated Java copy. The resulting activity must match its expected
blob identity before compilation. SDL's licence stays with the pinned dependency.
The subclass loads `mgruntime`, not a second SDL shared library. `ManagedSession` owns a UI-thread reservation for
one SDL activity and one managed game worker. The activity must attach to that reservation, reach SDL's resumed state,
and have a valid surface before the worker starts. An orphan or duplicate activity cannot initialize SDL.

The Java bridge passes pause/resume notifications to SDL while the managed worker is active. Back and activity
destruction request managed shutdown and wake a paused SDL event pump; the game consumes the request on its own
thread. If the activity is destroyed during shutdown, native activity cleanup is deferred until the worker disposes
the game. The UI thread does not join the game thread. The reservation prevents overlapping native sessions.
The runtime recreates the Vulkan surface from the current Android native window on WSI invalidation, even when the SDL
window is unchanged. Acquisition uses finite waits and a bounded active retry budget, with SDL lifecycle pumping
outside the GPU locks. The managed host closes the session and reports an error if no drawable image can be acquired;
reopening from the launcher is the fallback. See [issue 036](../monogame/issues/036-android-wsi-recovery.md).
Device validation of background/resume and surface replacement remains required.

`AndroidClientInput` drains the existing direct-touch bridge on the game thread and maps normalized coordinates to
backbuffer pixels. The single primary contact drives the existing pointer consumers; secondary contacts are not
promoted to pointer presses. Resize, focus loss and screen transitions cancel pending pointer input. The mobile host opens the login form directly
without loading the opening cinematic; tapping a login field requests SDL text input and leaving login hides it.
In gameplay, two sticks claim independent contacts before pointer routing. The movement stick supplies camera-relative
destinations to the existing movement, collision and reporting path; the camera stick uses the existing orbit bounds.
Menus, chat, modal windows, focus loss and resize cancel stick ownership and any unsaved layout edit.
The shortcut bar uses the same drawable-pixel bounds for drawing and hit testing. More opens a context menu for
Run, Edit, Gfx, Map, Inv, Skills, Stats, Quest, Party, Menu and Item. The three potion slots, Target, Attack, Skill,
Chat, Talk and Loot remain direct. Hidden shortcuts do not capture touches. A contact is owned until release,
and duplicate actions in one frame are coalesced. The shortcuts do not synthesize keyboard
or mouse presses. Edit moves the left and right control groups independently. Group/Single switches to individual control movement;
with the minimap visible, drag the map or its title in either mode to position it independently. Save persists the map position; Cancel discards it.
Size cycles 80/90/100% within the control slots, Opacity cycles 40/55/70/85/100%, and Hand mirrors the layout.
Save accepts the normalized
layout, Reset restores defaults, and Cancel discards changes. Positions that would overlap or leave their half of the
viewport fall back to their group layout. The settings store saves accepted
layouts asynchronously. Gfx opens Settings; its quality row applies the explicit mobile presets in
[client-settings.md](client-settings.md). More > Menu > Metrics toggles bounded, opt-in performance samples in Release and Debug
and displays a compact FPS/frame timing readout centered horizontally with an inset from the top of the drawable viewport.
See [Android tests and telemetry](../tests/android/README.md) for collection, privacy and limitations.
Two fingers starting in the world or camera pad zoom using the existing camera distance limits. World gestures
are routed separately from HUD pointer contacts; a short single-contact release selects, while a pinch never selects.
Target cycles loaded living
monsters, Attack uses the selected enemy or the nearest monster, Skill uses the bound skill (right socket preferred),
Talk approaches the nearest eligible NPC, Item cycles nearby drops, Loot collects the selected drop, and Map toggles
the existing minimap. World taps select enemies and drops or approach NPCs; movement uses the stick. Chat opens
the existing chat input. Send or Enter submits and releases mobile keyboard focus; Cancel closes the chat input.
The host requests text input for character names, chat, item counts, shop signs and clan names.
In gameplay, the compact bottom HUD draws the existing central gauges, potion belt, clock and skill sockets in a
scaled region; eight F1-F8 slots select the assigned skill and its permitted socket without synthesizing key presses.
Open Skills, tap a learned skill, then tap a slot above the skill panel to assign it. The Skill button uses the active
socket (the selected shortcut or tapped socket); icons show the cooldown. Basic attack uses the Attack button. The profile is keyed by class and character name, loaded before gameplay and saved
by a bounded writer in the settings directory. Mobile HUD scaling fits the 800x600 design canvas fractionally;
inventory, status, skills, party and quest panels are centered, with a large independent Back control.
The desktop bottom bar is not drawn or hit-tested on mobile. The compact region and shortcut row use the reserved
bottom strip; their position is responsive rather than draggable.
Physical touch checks are required.

The native binary and Java archive are published only after both build and validation steps succeed. For Java-only
changes, pass `--java-only` to rebuild the archive and update its recorded hash against the verified existing ordinary
runtime; do not use this option after native source changes. The ordinary runtime
is `monogame/runtime/bin/android-arm64/libmgruntime.so`; diagnostic builds are written separately to
`Android/build/diagnostic/libmgruntime.so`. The Java archive is `Android/EtervaleSDL2Java/sdl2-android.jar`.
The build record in `Android/build/` contains the dependency revisions, toolchain versions, output hashes and ELF checks.
These are generated files, not tracked source. The build verifies AArch64, 16 KiB ELF load segments, native dependency
names and the required interop exports; those checks do not verify APK ZIP alignment or device behavior.

## Managed project and package

`EtervaleAndroidGame` targets `net11.0-android37.0` with CoreCLR, ARM64 and API 26 or later. The manifest retains
`targetSdkVersion=36` pending device validation of Android 17 behavior changes. It compiles the official `Game1`
and display sources and references Gameplay; it does not reference the desktop executable or start a separate SDL loop.
The project is outside the desktop solution. Its host opens the SDL activity, checks readiness, and starts the game on
one process-lifetime managed graphics worker with explicit settings and asset paths. Each session disposes its game
before the Java reservation is released; the worker is reused so MonoGame's static graphics thread identity remains valid.
The launcher handles the same display configuration changes as the SDL activity and does not start a session after its
activity has been destroyed. The host sets `PresentationSettings.SurfaceOwnedDisplay`:
SDL supplies the initial window extent, and the shared presentation controller does not apply or save desktop window
geometry on Android. VSync uses the current back-buffer extent; the HUD omits the four desktop display rows.
Surface replacement, backgrounding, repeated sessions and shutdown require device verification.

The launcher restores the original Etervale Portuguese home screen, offline, local multiplayer, online and account
management choices. Online and LAN clients remember their respective addresses in private storage and accept a
complete TLS-pinned connection URI. LAN joins require the host's certificate pin. The selected endpoint is passed
explicitly to the shared client for that session; it does not overwrite the common presentation settings.
The existing-account path uses the normal game login screen. Remote account creation uses the fork's historical
registration request and requires a remote server that implements it; the upstream server still requires provisioned accounts.

Debug builds and the experimental local-server Release profile host the shared server with SQLite in the app's private
`files/local-server` directory. They require an already provisioned `pristontale.db` with a populated catalog and the
external game assets. A private world binds only to `127.0.0.1`;
explicit LAN sharing binds to IPv4 any and displays TLS-pinned connection addresses. The server stops after the game
worker completes and the SDL reservation is released. Account creation, import and export use the historical schema-40
`priston.universal/2` format on trusted local worlds while no game is running. Transfers retain the existing checks
for pending saves, character names, item identities, catalog version and destination-account conflicts. The original
format transfers characters and warehouses, not the complete world or clan data. Keep a database backup before testing.
The ordinary Release retains the same home screen and remote connection features but disables the local host and local
account management. The experimental `--configuration Release --local-server` profile enables the same complete server
and account management as Debug, using the existing persistence and migration libraries. Managed trimming and ReadyToRun
are disabled for this profile because the original server and its dependencies require reflection. The application-wide
reflection-based JSON switch is enabled; the client's generated contracts and registered XNB readers remain unchanged.
This profile requires physical validation before acceptance.
The desktop regression suite checks account transfer across two migrated temporary SQLite worlds, including password
validation, character and warehouse preservation, collision refusal and pending saves. Physical offline/LAN/online
and account management validation is still required.

The package tool requires the ordinary runtime and Java hashes from the native build record. It builds the official
MGCB plugin, compiles `Content.mgcb` into a fresh directory, checks the complete output set and packages those XNBs.
The app reads the packaged XNBs through `TitleContainer.ContentProvider`. It uses registered reader factories, including
for SpriteFont's closed generic readers. The reflection fallback is disabled
(see [issue 035](../monogame/issues/035-xnb-reader-factories.md)). Raw game data remains external in the app's
files directory (`assets/`); the tool does not copy, install or overwrite game data. Client translation file routing
and the in-world mobile controls require managed platform integration.

All APK profiles use the application ID `com.etervale.game`. The build verifies the APK signature, package identity,
minimum and target API, the CoreCLR/JIT libraries, XNB hashes, duplicate entries and all native libraries: ARM64 ELF load alignment and uncompressed ZIP
data offsets aligned to 16 KiB. It also checks native runtime exports and rejects separately packaged SDL2/FAudio.
The package tool defaults to Debug; pass `--configuration Release` for full trimming, or add `--local-server` to
build the experimental hosted Release profile without managed trimming or ReadyToRun. The ordinary Release retains full
trimming, strict individual linker warnings and disabled reflection-based JSON serialization. Both profiles treat build
warnings as errors. SharpGLTF.Core is built from the vendored
source (see [rendering.md](rendering.md)). Release packaging rejects a debuggable manifest. The APK and its hash
inventory are published only after validation. Debug, Release and Release-LocalServer outputs and records are separate.
All use the SDK's local development signing key, not a distribution certificate; the tool installs none of them.

## Verification

Run `python3 -B -m unittest discover -s Android/tools/tests` (or `py -3 -B -m unittest discover -s Android/tools/tests`
on Windows) for the package validator regression cases. To test the Java reservation and teardown state machine
without an Android device, run:

```bash
python3 -B Android/tools/test_managed_session.py --jdk /path/to/jdk
```

Build the ordinary runtime and, with `--diagnostic`, the validation-enabled runtime. The latter requires a packaged
validation layer when it runs (see [issue 033](../monogame/issues/033-android-validation.md)). The native build does not produce
an APK. Run the package tool separately to build and validate a Debug or Release APK. Neither tool installs an app or copies raw assets.
On a device, test the actual native window size, orientation, focus, touch, IME, background/resume and shutdown before
accepting the platform. Keep the desktop runtime validation independent of the Android SDK.

## Related

- [MonoGame runtime](../monogame/runtime/README.md)
- [Client](client.md), [rendering](rendering.md), [testing](testing.md)
