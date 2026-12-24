# Android tests and performance telemetry

The installed-game runner collects comparable samples without root, a test account, or an APK reinstall. This is
useful on devices that stutter, run out of memory or react differently to surface changes. It exercises the real
client, not a second renderer or a separate set of gameplay rules.

## Passive runner requirements and safety

- Python 3.10+ and Android SDK platform-tools (`adb`), with USB debugging authorized. The scripts use the Python
  standard library. Pass `--adb PATH` if needed, and `--serial SERIAL` when more than one device is attached.
- An installed Etervale build that emits the versioned `ETERVALE_PERF` samples, with its normal assets and server.
  Start the game yourself, enter the world, and open **More > Menu > Metrics** (the label becomes **Metrics: on**).
  The screen shows FPS/frame timing. Tap it again to stop
  publication; the preference is saved with the client settings. It is off by default. Release and Debug both
  support this opt-in stream. For the older Android 1.1 installation, enable its diagnostics overlay and use
  `--legacy`; only allowlisted fields are kept and newer fields remain unavailable. This needs no reinstall.
- No installation, data clearing, force-stop, account login, credential injection or database changes are performed.
  Rotation changes are opt-in (`--rotate`) and the two prior system rotation settings are restored in `finally`;
  if ADB disconnects or the process is killed, verify the rotation settings yourself.
- The report contains hardware model, Android and app versions, numeric metrics and scenario results. It does not
  include serial numbers, network addresses, names, chat, credentials, raw logcat or game data. Review reports
  before attaching them to a GitHub issue. Nothing is uploaded automatically.

## Run

From the repository root on Linux or macOS:

```sh
sh tests/android/collect-telemetry.sh --seconds 60 --out tests/android/results/phone-low-baseline
sh tests/android/run-tests.sh --seconds 30 --out tests/android/results/smoke
sh tests/android/run-tests.sh --expected-scale 50 --seconds 30 --out tests/android/results/low-scale
sh tests/android/collect-telemetry.sh --legacy --seconds 60 --out tests/android/results/original-1.1
sh tests/android/run-tests.sh --rotate --settle 8 --seconds 20 --out tests/android/results/rotation
```

On Windows PowerShell:

```powershell
& tests/android/collect-telemetry.ps1 --seconds 60 --out tests/android/results/phone-low-baseline
& tests/android/run-tests.ps1 --seconds 30 --out tests/android/results/smoke
& tests/android/run-tests.ps1 --rotate --settle 8 --seconds 20 --out tests/android/results/rotation
```

The output directory must be new. A single authorized device is selected automatically; use `--serial` to choose
one explicitly. The Python entry points accept the same arguments on all platforms. Run parser and runner tests:

```sh
python3 -B -m unittest discover -s tests/android -p 'test_*.py' -v
```

Use `python` instead of `python3` on Windows. The passive runner checks process continuity and fresh samples.
The rotation scenario requests four orientations, waits for settling, then checks the observed output dimensions
alternate consistently. `PASS` means only those assertions passed; `FAIL` means an observed failure or unavailable
capture process; `SKIP` means insufficient samples; `UNSUPPORTED` means rotation could not be demonstrated.
Exit codes are 0, 1 and 2 (skip/unsupported), respectively. `--expected-scale` checks the measured world dimensions
against an explicit scale; choose the preset in the game and let it settle first. `--build-id` optionally records an
operator-supplied build label, not a verified commit or binary digest.

## Metrics and comparison

Each capture contains `report.json`, `frames.csv` and `memory.csv`. The rotation/smoke runner adds `summary.json`.
`source_format` distinguishes v1 from the legacy stream; absent legacy fields remain empty. Timing samples use the
existing rolling `FrameTiming` window: FPS, p50/p95/p99 frame time, work p95/p99, present
p95/p99, pacing p95, managed bytes allocated per frame and count of frames over the 60 Hz budget. Samples also
record output and actual world scene dimensions (when present), requested scale, quality, AA, effective MSAA,
FPS cap, VSync, shadow/sky flags, draw calls, triangles and cumulative GC counts. They overlap; do not treat a
median of reported p95 values as the p95 of all individual frames. Memory samples use `dumpsys meminfo` and
`/proc/meminfo`; thermal status and battery temperature are optional. Empty CSV fields mean unavailable.

Compare the same map, camera, character, server mode, build, resolution and session duration after a warmup. Record
a baseline before changing graphics. Use the Gfx shortcut and select Low, Medium or High, then repeat; leave the
camera and surroundings comparable. Use the 25% scale only by explicitly editing `sceneScalePercent` in a settings
file when the game is stopped. Keep the two devices' results in different folders. The higher p95/p99 relative to
p50 can indicate stalls even when average FPS is reasonable. A rising PSS/RSS or increasing GC count can indicate
memory pressure; battery temperature is not GPU temperature. These measurements do not identify a cause alone.

The game's frame path publishes fixed-size samples into a bounded single-producer/single-consumer buffer; log
formatting and I/O are done by an Android worker. The existing profiler and F9 diagnostics remain separate.
Actual Vulkan validation, GPU pass timings, ANR/crash classification, and server-side tick/latency measurements
are not covered by the passive runner. The opt-in Debug benchmark below records startup and selected loading stages.
A process that stays alive is not necessarily responsive. Use the desktop
`--benchmark-render` probe and physical captures for visual/performance changes; see [testing](../../docs/testing.md).

## Concurrent texture and startup benchmark

`benchmark_e2e.py` reuses the passive collector for a warmup and a steady capture, with optional rotation. Use
`--observe` on already running games with Perf enabled. Use `--cold-start` only on a Debug APK containing the
benchmark hook, with each device already configured with the desired online server and with dedicated test accounts.
Close any valuable active game session before running it: the cold-start scenario force-stops the application.
No APK installation, database modification, or graphics preference change is performed by the runner.

```sh
python3 -B tests/android/benchmark_e2e.py --observe --device phone-a SERIAL_A --device phone-b SERIAL_B --out NEW_REPORT_DIR
python3 -B tests/android/benchmark_e2e.py --cold-start --device phone-a SERIAL_A --device phone-b SERIAL_B \
    --login phone-a ACCOUNT_A CHARACTER_A --login phone-b ACCOUNT_B CHARACTER_B --password TEST_PASSWORD --out NEW_REPORT_DIR
```

The same Python commands work on Windows (use `python` instead of `python3`, and put arguments on one line).
The cold-start request is written using `run-as` and standard input, with private permissions; the Debug host consumes
and deletes it before starting the game using the saved online endpoint. The runner also attempts cleanup in `finally`.
The ordinary login and character-selection APIs run against the real server; the native launcher dialogs are bypassed.
Test credentials are explicit command-line arguments and are not written to reports, source files or logs by the runner.
They may be visible in the host's shell history and process list. Do not use production credentials. Release builds
exclude the request reader and automatic login/selection paths. No test hooks are exposed through network requests.

`--apk PATH` verifies the installed APK SHA-256 on all devices before any force-stop; without it, the installed version
and an optional operator build label are recorded but the exact binary identity is not verified. The startup report
contains numeric host-relative milestone times, PSS/RSS samples and allowlisted sky/bootstrap/streaming/cache values where
emitted.
The first gameplay draw marker is recorded after rendering a world frame, not after presentation or full background
streaming completion. `--warmup` and `--seconds` control the subsequent steady capture; `--rotate` is optional and
uses the same restoration logic as the passive runner. Rotation is not part of the default texture comparison.
`cmd gpu vkjson` is queried after timing and only the advertised BC/ETC2/ASTC feature flags and GPU name are kept;
absence of a result means unknown support. The flags do not prove that the application enabled the format or that
its upload path supports it. Reports are written under the caller's new output directory.

Compare original and cooked assets on the same APK configuration, server, character, graphics settings, map and camera.
A passive run cannot measure cold-start time, and the cold-start benchmark does not automatically traverse fields.
The Debug hook has a focused C# regression case (build and run the test console in Debug with
`--filter "android benchmark request"`); the Python tests use synthetic log and capability data.
