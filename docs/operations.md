# Operational workflows

Use this guide to automate [installation and recovery](installation.md), [Android deployment](android-installation.md),
[asset tools](tools.md) and [testing](testing.md). The command-line entry point orchestrates the existing project tools;
it does not implement a second client, server, importer or cooker. The source baseline tag is immutable. These scripts
are separate development tooling, not part of the already tested APK.

## Requirements and safety

- Python 3.10+, Git and the relevant toolchains from the installation guides. On Windows, use `python` from PowerShell;
  on Linux/macOS, substitute `python3` if `python` is not installed. Run examples from the repository root.
- Obtain the separately supplied original data archive with permission to use it. The game archive is not fetched by
  these scripts: its exact baseline identity is unverified and it is not included in the repository or release.
- Supply actual SDK, NDK, JDK, encoder, output and device paths. Examples use `PATH`, `SERIAL` and `TAG` placeholders;
  replace them before running. Quote paths containing spaces. No machine-specific values are built into the commands.
- Work on an isolated branch from current `main` for new development. If an existing worktree has modifications,
  leave them intact; use `git worktree add -b work/my-change NEW_DIRECTORY origin/main` after fetching and reviewing
  the target revision. Worktrees share Git refs, but not untracked game assets or generated native libraries.
- Stop valuable game/server sessions cleanly before device deployment, world provisioning or benchmarks. Device
  commands may force-stop the app after the caller explicitly invokes them. They never uninstall the app, clear its
  data, overwrite an existing original asset tree, or replace a local world database. Retained profiles are not deleted.
- Do not run these operations concurrently on the same assets, worktree, output or device. A failed transfer leaves an
  inactive staging path for inspection. After a disconnect, interrupt or reboot, inspect the device before retrying.
- Keep private databases, original data, certificates, settings, save journals, prepared pixels and cooked assets out
  of Git and public releases. Check release contents and authorization before publication.

```sh
python -B scripts/etervale.py --help
python -B scripts/etervale.py build --help
```

## 1. Setup, data, build and run

Install Python, Git and .NET 10 first. `setup` checks the documented dependencies; it does not install every OS tool.
Use `--install` to explicitly restore the .NET tools. On Fedora, Debian or Ubuntu, `--install-system` runs the system
package manager with `sudo` for the documented desktop native dependencies. Review the package manager's prompt.
Premake5, Visual Studio, Xcode, Vulkan SDK/MoltenVK and .NET SDK installation remain external prerequisites. See
[the native runtime README](../monogame/runtime/README.md). Install `premake5` separately if it is missing.

```sh
python -B scripts/etervale.py setup --target desktop
python -B scripts/etervale.py setup --target desktop --install --install-system
python -B scripts/etervale.py install-assets --source /path/to/extracted/assets
python -B scripts/etervale.py build --target desktop
python -B scripts/etervale.py setup-world --sqlite data/pristontale.db --vfx
python -B scripts/etervale.py create-account --sqlite data/pristontale.db --account demo
python -B scripts/etervale.py run-server
```

The `--install-system` example is Linux-only; on Windows/macOS use the native guide and `setup --install`.
`install-assets` copies an extracted original-only tree into a new `assets/` directory, hashes it and refuses to
replace an existing directory. To reuse an already restored original asset directory, provide it separately or link
it on platforms that support directory links. Do not mix different source data identities. For builds, the repository
root must contain the documented assets and font. A new worktree does not inherit ignored data from another worktree.
`build --target desktop` builds the ordinary runtime and Release solution; `--reuse-native` skips the native build
only when the existing runtime is known to match the checked-out source. `build --target server` builds only the
server, importer and account tool. `setup-world` imports then verifies a new SQLite world and optionally builds and
runs VfxImport. The equivalent `vfx --assets PATH` regenerates VFX independently. Reimport into an existing world
only after a consistent backup and explicit `--allow-existing`. PostgreSQL import uses `--postgres CONNECTION_STRING
--allow-existing`; the server configuration remains the documented appsettings/command-line contract. The account
command targets an existing SQLite file and prompts without echo. The existing account tool uses positional
credentials, which can still be visible in the host process list; use dedicated development credentials only.

In another terminal:

```sh
python -B scripts/etervale.py run-client
```

The run commands start existing Release builds. Pass optional application arguments after `--`. Use the server's
actual settings and TLS identity; see [root README](../README.md#run-migrate-import-and-connect).

## 2. Android setup, package and installation

Install Android command-line tools and JDK 21 first. `setup --target android --install` uses the SDK's own manager
for SDK platforms 36 and 37, NDK 27.2.12479018, build-tools 37.0.0, platform-tools, and the .NET 11 Android workload. Pass
`--sdkmanager PATH` if the command-line tools are not in the SDK's `cmdline-tools/latest/bin` directory. The SDK
manager handles license prompts. Use explicit SDK, NDK and JDK directories in all Android build commands.

```sh
python -B scripts/etervale.py setup --target android --install --sdk SDK_PATH --ndk NDK_PATH --jdk JDK_PATH
python -B scripts/etervale.py build --target android --sdk SDK_PATH --ndk NDK_PATH --jdk JDK_PATH
python -B scripts/etervale.py android-install --serial SERIAL --apk Android/build/apk/com.etervale.game-Debug.apk
```

The default Android build is Debug; `--configuration Release` builds remote-only, and adding `--local-server` builds
the experimental local-host profile. These delegate to the existing native and APK validators; all use development
signing. Reuse an existing native runtime only with explicit `--reuse-native` and known matching source.
`android-install` uses `adb install -r`, optionally verifies `--sha256 EXPECTED`, then verifies the installed base APK digest. It does not
uninstall or clear data if signing fails. All device commands accept `--adb PATH` and require `--serial SERIAL`.

Open the launcher once and exit it before installing original assets. Prepare VFX with `vfx` on the host if needed.

```sh
python -B scripts/etervale.py android-assets --serial SERIAL --assets /path/to/original-only/assets
```

The original data transfer uses a unique inactive staging directory, an exact file count and full SHA-256 verification
on the device, then renames to the fresh `assets/` destination. It requires the device's `sha256sum -c` and normal
app-specific shared storage. On unsupported devices, stop and follow the manual guide; do not weaken permissions.
Do not include `cooked/` in the original transfer. `android-install --assets PATH` combines install and asset deployment
when the app storage is already available; the two-step procedure is recommended for a fresh phone. Original assets
are required even with ASTC. Review the [connection and account instructions](android-installation.md).

For Debug Offline/LAN host, import a fresh catalog and provision the private SQLite file:

```sh
python -B scripts/etervale.py android-local-world --serial SERIAL --assets assets --out /path/to/new-local-world
```

The command imports and verifies a new catalog, takes a consistent SQLite snapshot, checks `run-as`, hashes the private
candidate before activating it, and refuses an existing DB, WAL, SHM or rollback journal. The new catalog has no
existing accounts or characters. This recipe requires the Debug APK and normal app storage. It does not import an
existing account database. Provisioning and Offline/LAN still require physical acceptance on the target device.

## 3. Prepare, cook and verify ASTC

Install Arm astcenc 5.5.0 from its official release for your host architecture, and provide the actual executable.
Use a Python virtual environment with Pillow, or explicitly run `setup --target cooker --install` in that environment.
The script does not silently download or execute an arbitrary encoder binary. The cooker uses the two preserved
Summit patches, verifies the pinned upstream blob identities, runs the adapter's tests and a real codec round-trip,
then calls the original prepared-material encoder. A local Summit clone containing the pinned revision may be passed
with `--summit PATH`; otherwise the script fetches that revision from the documented fork into a disposable directory.
The external cooker is not modified in place.

```sh
python -B scripts/etervale.py setup --target cooker
python -B scripts/etervale.py prepare-textures --assets assets --prepared /path/to/new-prepared
python -B scripts/etervale.py cook-textures --prepared /path/to/prepared --encoder /path/to/astcenc --out /path/to/cooked
python -B scripts/etervale.py verify-textures --profile /path/to/cooked/etervale-material-v1 --prepared-manifest /path/to/prepared/manifest.json
```

The `cook-textures` command accepts existing prepared data, never regenerates it, and resumes verified output with
the existing incremental cooker state. Add `--jobs 4` to select the outer parallelism (1..8). For the exact baseline
asset set, optionally require the prepared manifest SHA-256 with `--expect-manifest-sha` and the value in the
[research record](research/astc-android-baseline.md#offline-cook). A different original data set may have a different
variant count; the validator checks the complete supplied inventory, not a hard-coded count. It independently checks
KTX headers, full mip chains, source/prepared identities, block payload lengths, SHA-256 and exact file set. The
original 18,502 variants remain the reference, not a universal asset count. Keep generated output outside source.

## 4. Physical probe and device cache deployment

The existing native GPU probe checks non-block-aligned and small mips, linear/sRGB sampling and unsupported-format
rejection. On a desktop with its matching native runtime built:

```sh
python -B scripts/etervale.py probe-astc
```

For Android, build an isolated diagnostic APK from the committed source in a dedicated temporary Git worktree. It
copies the required font and uses the existing probe body. It does not edit the caller's worktree or install an APK.
The temporary diagnostic worktree alone is removed after the build; the diagnostic APK and probe metadata remain.

```sh
python -B scripts/etervale.py probe-astc --target android --sdk SDK_PATH --ndk NDK_PATH --jdk JDK_PATH --out /path/to/new-probe
python -B scripts/etervale.py android-install --serial SERIAL --apk /path/to/new-probe/ASTC-Probe-Debug.apk
```

Open the launcher and choose online mode as in the original diagnostic; it runs on the first rendered frame and exits.
The launcher requires its normal assets and endpoint. No account login is needed for the probe. Collect the result
before installing the normal APK again:

```sh
python -B scripts/etervale.py probe-collect --serial SERIAL --out /path/to/new-probe
```

The collection verifies the installed diagnostic APK and checks the unique probe markers, saving only allowlisted
results. An unsupported device does not get an ASTC `PASS`. The diagnostic APK is not a gameplay build. Reinstall
the normal Debug APK with matching signing identity and verify that it starts before testing gameplay.
The baseline probe was physically tested; the new isolated orchestration still needs its own physical run.

Deploy the verified profile as **inactive** first. The default transport is individual-file ADB push as used in the
baseline. `--transport tar` packs and hashes a single archive, extracts into staging and rehashes the resulting files;
this alternative is experimental until physically measured. Both require adequate space for staging; TAR needs
additional temporary host and device storage. No transfer is activated until the full device inventory and hashes pass.

```sh
python -B scripts/etervale.py deploy-textures --serial SERIAL --profile /path/to/cooked/etervale-material-v1 --name astc-test
python -B scripts/etervale.py profile-switch --serial SERIAL --name astc-test --activate --profile /path/to/cooked/etervale-material-v1
python -B scripts/etervale.py profile-switch --serial SERIAL --name astc-test
```

The last command disables ASTC and retains it under `astc-test`. To use ASTC for normal play, activate explicitly after
physical format verification. The inactive name must be free, and the active name must be absent when activating.
`deploy-textures --activate` combines publication and activation. The `profile-switch` activation requires the local
verified profile to match the device contents. The runtime still checks format support, source identities and per-entry
integrity; no cache is a substitute for the originals. Never discard the retained cache during diagnosis.

## 5. Run tests and compare performance

```sh
python -B scripts/etervale.py test --scope scripts
python -B scripts/etervale.py test --scope managed
python -B scripts/etervale.py test --scope all --jdk JDK_PATH
```

`scripts` runs the operational, Android telemetry/benchmark and APK validation Python tests without assets or device.
`managed` additionally builds and runs the existing Release regression console and Debug benchmark-hook case;
its native desktop library must be available. `all` adds the host C++ WSI test and Java session test (`--compiler`
selects the host C++17 compiler). Hardware-specific tests remain separate. The GitHub Actions workflow runs only
asset-free Python tests on Linux, Windows and macOS; it is not a full native/managed/device acceptance matrix.

For a controlled one-device A/B comparison, install the same normal Debug APK, configure its saved online endpoint,
choose a stable graphics profile, and prepare a dedicated test account and character. Leave the active cooked profile
absent; select a verified existing inactive device directory (no repeated transfer). Exit valuable sessions first.

```sh
python -B scripts/etervale.py benchmark --serial SERIAL --apk /path/to/normal-Debug.apk --profile /path/to/cooked/etervale-material-v1 --remote-profile astc-test --account demo --character Demo --out /path/to/new-ab-run
```

The wrapper prompts for the dedicated password, verifies the installed APK and retained cache, runs the existing
E2E runner twice, and restores the inactive cache in `finally` after the ASTC run. Credentials are not echoed or
written to reports by the wrapper, but the existing runner receives them as process arguments. Do not use production
credentials. If the device disconnects or the process is killed, inspect the printed paths; restoration cannot be
guaranteed in those cases. The report checks observed graphics configuration, sky hits, payload, first draw, cache
coverage and medians of reported frame/memory indicators. It fails on a configuration mismatch. This is one A/B
pair, not statistical acceptance or GPU pass timing. No stream event does not imply a failed initial world cache.
Use [Android tests and telemetry](../tests/android/README.md) for passive and rotation captures, and
[research](research/astc-android-baseline.md) for controlled experimental design.

## 6. Backup, recovery and release

Commit reviewed source changes separately. `backup` refuses a dirty source worktree; it does not commit or push.
Create a private local backup using an existing ref. Optional original data, SQLite snapshot, APK, telemetry, prepared
manifest/issues and ASTC archive are selected explicitly. The backup checksums cover every selected artifact; keep
separate consistent backups of save journals, TLS certificate and settings according to the installation guide.
Do not publish private backups, especially bundles made with `--all-refs`. The latter include all refs reachable by
Git, including other local branches. Use a single tag ref for a release bundle.

```sh
python -B scripts/etervale.py backup --ref refs/tags/TAG --out /path/to/new-backup
python -B scripts/etervale.py verify-backup --backup /path/to/new-backup
python -B scripts/etervale.py restore-bundle --backup /path/to/new-backup --ref TAG --out /path/to/new-checkout
```

For a separately selected backup with ASTC and a tested APK, add `--profile PATH --prepared-manifest PATH --apk PATH`.
Other optional arguments are described by `backup --help`. Use `--sqlite PATH` only for a trusted private backup;
SQLite is copied using its snapshot API, not by copying a live WAL database alone. `restore-bundle` clones into a new
directory; it never replaces an existing checkout. To verify the earlier published release, use
`--checksums SHA256SUMS.release`; for restore also use `--bundle etervale-baseline-2026-12-05.bundle` and the tag.

For a new release, create and review a new tag and push it explicitly using Git. The release command requires the
local tag to match the already-published remote tag and a verified single-tag backup. It never creates or moves tags,
force-pushes branches, replaces an existing release or uploads the original data, database or ASTC TAR. Authenticate
GitHub CLI separately. Explicitly include an APK and/or reviewed telemetry only if appropriate; do not label an
unvalidated APK as certified. The command creates a draft and verifies the attachments by downloading and hashing
them. Pass `--publish` on the initial invocation only when ready to publish after validation. If an operation fails
or a draft already exists, inspect it manually rather than replacing it. The baseline release is not modified.

```sh
python -B scripts/etervale.py release --repo OWNER/REPOSITORY --tag TAG --backup /path/to/new-backup --notes /path/to/release-notes.md
```

The original Git history, local game data and operational evidence are distinct artifacts. A Git bundle alone does
not recover a local world, original archive, cooked cache or device configuration.
