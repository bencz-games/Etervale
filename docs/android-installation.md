# Android installation

Use this guide to install an existing Etervale APK or build one, supply its data and connect to a world. The
[Android platform documentation](android.md) describes the native runtime and package contracts. The
[baseline research record](research/astc-android-baseline.md) describes what was physically tested.

For scripted Android build, installation, original assets, local SQLite and cache deployment, see
[Operational workflows](operations.md).

## Requirements and package choice

- ARM64 Android device, API 26 (Android 8) or later, Vulkan-capable GPU and driver. API level and ABI are build
  requirements, not a guarantee of correct operation on every device.
- A computer with Android SDK platform-tools (`adb`), USB debugging enabled and the computer authorized on the
  intended phone. Have adequate free storage for original assets, optional cache and temporary copies.
- Original game assets from the archive linked in the [root README](../README.md#requirements), including generated
  VFX data. The APK includes compiled XNB content, not the original game data.
- Access to a provisioned Etervale server/account for remote play, or a separately imported SQLite world for a
  local host. The optional ASTC cache is not required for login or gameplay.

| Package | Remote Online/LAN join | Local Offline/LAN host and accounts |
|---|---|---|
| Debug | Yes | Included; provision the SQLite world first |
| Release (ordinary) | Yes | Disabled |
| Release-LocalServer | Yes | Experimental; not physically accepted by the ASTC baseline |

All packages use `com.etervale.game` and development signing. The tested baseline APK is Debug; it is not a
production-signed Release package. The baseline validated remote gameplay on an OPPO with Mali-G57 MC4, not all
launcher modes, lifecycle cases or other GPUs.

## 1. Obtain or build the APK

To use the existing baseline, download `etervale-android-Debug-tested.apk` and the other artifacts from the
[baseline release](https://github.com/GabrielAsafe/Etervale/releases/tag/baseline-2026-12-05). Verify hashes as
explained in [Installation and recovery](installation.md#6-restore-a-git-bundle-and-release-artifacts). The APK
SHA-256 recorded for the tested world diagnostic is:

```text
0937a9d6fb34e8c858ab1e8b20967e4b32230a061f2c5974e539e2d389c29a08
```

To build from source instead, clone the source and restore game data as in [Installation and recovery](installation.md).
Install the .NET 11 SDK and its Android workload (`dotnet workload install android`), Android SDK platforms 36 (Java
bridge) and 37 (managed build), build-tools 37.0.0, NDK 27.2.12479018, JDK 21, CMake, Git and Python 3.10 or later. Run the native and APK commands
in [the root README](../README.md#android-native-runtime-and-java-bridge) with the actual SDK, NDK and JDK paths.
For the ordinary Debug build, the verified output is `Android/build/apk/com.etervale.game-Debug.apk`.
The build tools do not install the package or copy raw assets. Rebuild the native runtime after native changes;
`--java-only` is not sufficient for a native ABI change. See [Android platform](android.md) for all build profiles.

## 2. Install the APK and original assets

The examples use a single authorized device and `adb` on PATH. If multiple devices are connected, specify
`adb -s SERIAL` in every command (replace SERIAL with the device's actual serial). These commands assume the
normal primary-user shared storage exposed as `/sdcard` on the tested phone.

```sh
adb devices -l
adb shell getprop ro.product.cpu.abilist
adb shell getprop ro.build.version.sdk
adb install -r etervale-android-Debug-tested.apk
```

Replace the APK path with the build output if building from source. `-r` keeps app data when the installed package
has the same signing identity. If Android rejects a different signing key or a downgrade, stop: do not uninstall or
clear the existing app merely to bypass it. Back up the world and settings before planning a migration.

Open the Etervale launcher once, then leave it without starting a game. On the host, extract the game data to a
folder named `assets`. Use the original data layout from the root README and generate `assets/Effect/Vfx` with the
[VfxImport tool](../README.md#run-migrate-import-and-connect) if not already present. The original source assets
must remain available even with ASTC enabled. Transfer this original asset directory (without generated caches
unless intentionally restoring one) from its parent directory:

```sh
adb shell mkdir -p /sdcard/Android/data/com.etervale.game/files
adb push assets /sdcard/Android/data/com.etervale.game/files/
adb shell ls /sdcard/Android/data/com.etervale.game/files/assets
```

The expected layout is:

```text
/sdcard/Android/data/com.etervale.game/files/
  client-settings.json             (created by the app)
  assets/
    char/
    Field/
    Effect/Vfx/
    image/
    sky/
    wav/
    Hud/
    GameServer/                   (required for local world preparation; retain original data)
    cooked/etervale-material-v1/  (optional)
```

Do not nest `assets/assets`. The launcher uses `GetExternalFilesDir(null)` when available and falls back to private
storage otherwise; if this path is not available on the target, inspect the launcher error and actual app storage
rather than creating unrelated folders. Do not root the device or weaken storage permissions to work around an
unsupported deployment. When updating an existing asset directory, back it up and avoid mixing different game data
versions. These ADB commands write into app-specific storage; uninstalling the app may remove that storage.

## 3. Connect to an existing server (Online or LAN join)

Provision and start the host server as described in
[desktop installation](installation.md#4-build-and-initialize-a-desktop-world).
For the upstream-compatible server, create the login account on the server using its account tool; remote account
creation in the Android launcher needs a server that implements the historical registration request.

Open the Android launcher and choose **Jogar online** for a remote server or **Multijogador local** to join a LAN
host. Enter the reachable host and port. With the default self-signed server certificate, provide the full TLS-pinned
URI or enter its certificate SHA-256 in the launcher pin field:

```text
tcp://192.168.1.10:10009?cert=<server-certificate-sha256>
```

This is an example private address; use your server's actual address and verified 64-hex-digit certificate
fingerprint. For LAN join a certificate pin is mandatory. On the phone, `localhost` is the phone itself, not the
PC. Make the host TCP port reachable on the intended network without exposing it unnecessarily. Check the
[server and TLS instructions](../README.md#run-migrate-import-and-connect). Use the normal login form with the
existing account and choose or create a character. A server using a certificate trusted by the client can use the
appropriate validated TLS connection configuration; do not disable certificate checks.

## 4. Provision a new local world (Offline or LAN host)

Skip this section for remote-only play. Debug includes a local server; ordinary Release does not. The local host
needs an imported catalog at the **private** app path `files/local-server/pristontale.db`, not beside the external
assets. It creates its own local server certificate and save journal. It does not initialize an empty catalog for you.

For a new world, on a desktop source checkout with the same original game assets, build WorldImport and use a new
SQLite database path (do not reuse your active server database). Run from the repository root; the import command
below is split for Bash, so use one line in PowerShell:

```sh
dotnet build tools/PristonTale.WorldImport -c Release -m:1 -warnaserror
dotnet run --project tools/PristonTale.WorldImport -c Release --no-build -- import \
  --sqlite data/android-local.db --source assets/GameServer --assets assets
dotnet run --project tools/PristonTale.WorldImport -c Release --no-build -- verify --sqlite data/android-local.db
```

With all writers stopped, use the SQLite CLI (`sqlite3`, installed separately) to make a consistent standalone
snapshot into a new transfer file; do not copy a live WAL-mode database alone:

```sh
sqlite3 data/android-local.db ".backup 'data/android-local-transfer.db'"
sqlite3 data/android-local-transfer.db "PRAGMA integrity_check;"
```

Continue only if the integrity check prints `ok`. For the development Debug APK, `run-as` can normally access its
private files. The following is a provisioning recipe for a **fresh** installation, not an update procedure for a
world containing accounts or characters. Its device-side database copy has not been physically tested as part of
the ASTC baseline. Do not transfer a real account database through shared storage.

Exit the game cleanly (local server stopped), then run:

```sh
adb shell am force-stop com.etervale.game
adb shell run-as com.etervale.game id
adb push data/android-local-transfer.db /sdcard/Android/data/com.etervale.game/files/local-world-import.db
adb shell "run-as com.etervale.game sh -c 'umask 077; mkdir -p files/local-server && test ! -e files/local-server/pristontale.db && test ! -e files/local-server/pristontale.db-wal && test ! -e files/local-server/pristontale.db-shm && cp /sdcard/Android/data/com.etervale.game/files/local-world-import.db files/local-server/pristontale.db.new && mv files/local-server/pristontale.db.new files/local-server/pristontale.db'"
adb shell run-as com.etervale.game ls -l files/local-server/pristontale.db
adb shell run-as com.etervale.game sha256sum files/local-server/pristontale.db
```

The long command deliberately refuses to replace an existing world or its WAL/SHM files. Stop on any nonzero exit;
if `run-as` is rejected or storage access fails, this method is unavailable for that package/device. Do not use root
or uninstall to bypass it. Non-debuggable local-server Release requires a separate supported provisioning method;
this baseline has not established one. Compare the reported SHA-256 with the host transfer file (use `sha256sum`,
`shasum -a 256` or `Get-FileHash`).
After the copy succeeds and is verified, remove only the temporary external transfer file:

```sh
adb shell rm /sdcard/Android/data/com.etervale.game/files/local-world-import.db
```

In the launcher, **Jogar offline** offers **Criar conta local** or an existing account. For LAN hosting, enable
**Permitir amigos na rede local** before starting the local world. It binds to the LAN and displays the actual
TLS-pinned address for joining clients; without LAN sharing it binds to loopback. Account management is under
**Gerir personagens**. Keep consistent backups of local world files and use the built-in character/account export
for its supported transfer scope; this export is not a full-world backup. See [Android platform](android.md) for
local-host and account transfer constraints.

## Optional ASTC material cache

The cache is an optional generated optimization for supported GPUs. It is not in the APK, the release bundle or the
public release attachments. Keep the original assets: the loader needs their identities and can fall back to them.
The active directory is `assets/cooked/etervale-material-v1`. Do not replace UI/HUD or glTF data with this cache.
See [rendering](rendering.md) for cache selection and [tools](tools.md) for preparation and cooking.

If you have the local baseline backup, verify the TAR against `SHA256SUMS.local` as in
[Installation and recovery](installation.md#6-restore-a-git-bundle-and-release-artifacts). Extract into a clean host
staging directory (Bash, macOS shell or Git Bash on Windows):

```sh
mkdir astc-staging
tar -xf /path/to/etervale-material-v1-astc.tar -C astc-staging
ls astc-staging/etervale-material-v1/manifest.json
```

The baseline archive contains 18,502 KTX files, 18,502 SHA-256 sidecars and one manifest. Verify the archive and
inventory before transferring. For a different data archive or cooker version, regenerate and verify the profile
using [the documented recipe](research/astc-android-baseline.md#reproduction) rather than assuming it matches.

After exiting the game cleanly, use an inactive destination and activate only after a successful transfer. The
following Bash commands assume the active profile and staging name do not already exist:

```sh
(
  set -e
  ROOT=/sdcard/Android/data/com.etervale.game/files/assets/cooked
  PROFILE=etervale-material-v1
  adb shell am force-stop com.etervale.game
  adb shell mkdir -p "$ROOT"
  adb shell "test ! -e '$ROOT/$PROFILE' && test ! -e '$ROOT/.incoming-install'"
  adb push "astc-staging/$PROFILE" "$ROOT/.incoming-install"
  adb shell "test -f '$ROOT/.incoming-install/manifest.json' && test ! -e '$ROOT/$PROFILE' && mv '$ROOT/.incoming-install' '$ROOT/$PROFILE'"
)
```

The individual-file ADB transfer is the method used by the baseline benchmark; it took a long time. The commands
check successful transfer and manifest presence, not a cryptographic rehash of all remote files. The runtime checks
individual cache entries and their checksums as they are read. Keep failed staging copies inactive until inspected.
An optimized single-TAR device deployment is future research, not a validated procedure. If no cache is available,
leave the active profile absent and use original assets. To disable a cache while retaining it, stop the game and
rename the active profile to a unique inactive name (never overwrite an existing backup).

## Validation and troubleshooting

- Confirm the launcher opens, the server/account login works and a character enters gameplay.
- If data is missing, verify `assets` is in the actual app files directory and that VFX were generated.
- If TLS fails, check the endpoint, server reachability and certificate fingerprint; do not bypass the pin.
- If the local world is missing, check the private SQLite location and imported catalog, not the external assets.
- If the optional cache is incompatible or corrupt, retain the original assets and disable the profile for diagnosis.
- For frame times and memory, use [the Android telemetry suite](../tests/android/README.md). For the measured baseline
  results and remaining device, visual and streaming checks, see
  [the research record](research/astc-android-baseline.md).

A successful install is not certification of every device, lifecycle operation or graphics setting. Debug native
hosting, LAN, account transfer and the new local database provisioning recipe need their own physical acceptance tests.
