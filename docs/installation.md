# Installation and recovery

Use this guide for a clean desktop installation or for restoring a project baseline from its release bundle. For
Android, follow [Android installation](android-installation.md). The root [README](../README.md) contains the
canonical build, import and run commands. Game data, local databases and generated native libraries are not in Git.

For the automated equivalents of the commands below, see [Operational workflows](operations.md).

## Choose the installation

- Desktop client and server: build from source on Windows, Linux or macOS.
- Android: install the tested development APK from the release, or build your own APK from the same source tag.
- Recovery or offline Git transport: restore the self-contained Git bundle described below.

The [baseline release](https://github.com/GabrielAsafe/Etervale/releases/tag/baseline-2026-12-05) identifies the
validated Android source baseline. It includes a tested Debug APK, source history bundle, telemetry and checksum
list. It does not include the original game data or the cooked ASTC library. The source tag and the attached APK
are distinct artifacts; the APK is a previously tested build, not a production-signed package. The research record
in [astc-android-baseline.md](research/astc-android-baseline.md) describes the tested scope and limitations.

## 1. Get the source

Install Git and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). Run the following in a terminal
(PowerShell on Windows or a shell on Linux/macOS):

```sh
git clone https://github.com/GabrielAsafe/Etervale.git
cd Etervale
git switch --detach baseline-2026-12-05
```

The tag is immutable. Use `git switch -c work/my-change` if you intend to change the source. Use `main` instead of
checking out the tag if you intentionally want current development, including subsequent documentation fixes.
A build on a different commit or machine is not necessarily byte-identical to the published APK.

## 2. Install platform dependencies

| Platform | Native client build requirements |
|---|---|
| Windows x64 | Visual Studio 2022 or 2026 with Desktop development with C++, Git |
| Linux x64/ARM64 | CMake, make, C++17 compiler, premake5, pkg-config, Git and audio development headers |
| macOS | Xcode and Vulkan SDK (MoltenVK), with `VULKAN_SDK` set, plus build tools required by the runtime script |

Use the exact package list and platform instructions in the [native runtime README](../monogame/runtime/README.md).
The client requires Vulkan 1.1 or later (via MoltenVK on macOS). For PostgreSQL on the server, install Docker with
Compose if using the supplied container configuration. SQLite is the default and does not require Docker.

On Linux, for example, Fedora needs `alsa-lib-devel pulseaudio-libs-devel pipewire-devel` and Debian/Ubuntu need
`libasound2-dev libpulse-dev libpipewire-0.3-dev`, in addition to the compiler and build tools above. Premake5 must
be on PATH. Do not copy a native library built for a different OS, architecture or incompatible glibc version.

## 3. Restore the original game data

Obtain the game data archive linked in the [root README requirements](../README.md#requirements), subject to its
separate licensing terms. Extract into the repository so that `assets/char`, `assets/Field`, `assets/GameServer`,
`assets/Hud/Fonts/DejaVuSans.ttf` and the other required paths exist. Do not create an extra nested `assets/assets`
folder. The archive is separate from the source release; its exact correspondence to the baseline benchmark data
has not been verified. Keep an authorized copy of the source data for reproducibility.

Do not commit these assets or local databases. The optional prepared or cooked material profile is not a replacement
for the original files. See [the rendering contract](rendering.md) and [the cooker instructions](tools.md).

## 4. Build and initialize a desktop world

1. Follow [Build](../README.md#build) to build the native runtime for your platform, restore .NET tools and packages,
   and compile the solution and WorldImport. Build the runtime again when its native source changes.
2. Follow [Run: migrate, import, and connect](../README.md#run-migrate-import-and-connect) to import and verify the
   authored world catalog, create a development account and start the server. Keep that terminal running.
3. Generate the client VFX data with the VfxImport command in the same section. If the tool has not already been
   built, run `dotnet build tools/PristonTale.VfxImport -c Release -m:1 -warnaserror` first.
4. Open another terminal at the repository root and start the desktop client as documented there.

All .NET commands work from PowerShell as well. If copying a multi-line Bash command, put it on a single line or
use PowerShell's continuation syntax instead of the Bash backslash. For example, the SQLite import is:

```powershell
dotnet run --project tools/PristonTale.WorldImport -c Release --no-build -- import --sqlite data/pristontale.db --source assets/GameServer --assets assets
```

Use a new database for a clean setup. Reimporting authored data into an existing database is not a substitute for
backing up accounts and characters. The server applies migrations, but the importer supplies its catalog. Use the
[PostgreSQL instructions](../README.md#postgresql) if intentionally choosing that backend.

## 5. Connect and validate

For the desktop client on the same host, use the default `localhost` endpoint. For remote clients, configure the
server address and certificate as described in the [root README](../README.md#run-migrate-import-and-connect),
[server configuration](server.md) and [client settings](client-settings.md). Use the server's real certificate
fingerprint; never disable TLS validation. Permit TCP 10009 in the host firewall only for intended clients.

Run the regression checks in [Validate](../README.md#validate). A successful build alone does not establish visual
or device compatibility. The ASTC baseline's physical evidence is for the tested Android scenario, not a new
Windows, Linux or macOS acceptance run.

## 6. Restore a Git bundle and release artifacts

Download the release artifacts into an empty directory from the
[baseline release](https://github.com/GabrielAsafe/Etervale/releases/tag/baseline-2026-12-05). With GitHub CLI
installed and authenticated if required, the equivalent is:

```sh
gh release download baseline-2026-12-05 --repo GabrielAsafe/Etervale
```

On Linux or in Git Bash, verify the artifacts with `sha256sum -c SHA256SUMS.release`. On macOS use
`shasum -a 256 -c SHA256SUMS.release`. On Windows PowerShell, compare the SHA-256 printed by `Get-FileHash` for
**each** artifact with its corresponding entry in `SHA256SUMS.release`. Stop if any file is absent or mismatched.
The checksum list verifies the artifacts it names; it does not independently establish publisher trust.

From that download directory, inspect and restore the self-contained baseline bundle:

```sh
git bundle list-heads etervale-baseline-2026-12-05.bundle
git clone --branch baseline-2026-12-05 ./etervale-baseline-2026-12-05.bundle Etervale
git -C Etervale bundle verify ../etervale-baseline-2026-12-05.bundle
git -C Etervale rev-parse HEAD
```

The tagged commit is `9bb899cbf21d70b25aecf275d5363616cef22e51`. This clone starts detached at the tag; the bundle
contains the integration, baseline and archival refs, not a working `main` branch. A bundle stores Git history,
not untracked or ignored data. Before using a network remote, inspect `git -C Etervale remote -v` and, if needed,
set the intended origin URL explicitly. Keep the archived baseline tag intact.

The separate local backup created by the baseline publication procedure includes `main-before-baseline.bundle`,
`etervale-material-v1-astc.tar`, `prepared-manifest.json`, `prepared-issues.json`, the tested APK and
`SHA256SUMS.local`. Verify it with the same checksum procedure using that list. The ASTC TAR contains the profile
directory `etervale-material-v1/`; install it only under `assets/cooked/`, following the
[Android cache instructions](android-installation.md#optional-astc-material-cache) for device deployment. The
TAR is not a public release attachment. If it is unavailable, the original assets still work; rebuilding the
optional cache is documented in [the research reproduction section](research/astc-android-baseline.md#reproduction).

Separately back up the original data archive, any SQLite databases and associated save journals, server TLS
certificate and settings. Stop the server cleanly and use a consistent SQLite backup rather than copying a live
WAL-mode database alone. None of those local state files is restored by a Git bundle.
