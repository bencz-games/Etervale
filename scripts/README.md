# Operational scripts

The portable entry point is `python -B scripts/etervale.py`. It requires Python 3.10 or later and invokes the project's
existing build, import, native, cooker and benchmark tools. It never uses a fixed workstation path or device serial.
See [Operational workflows](../docs/operations.md) for all commands, setup requirements, safety and limitations.

```sh
python -B scripts/etervale.py --help
python -B scripts/etervale.py test --scope scripts
```

Modules are organized by responsibility: `common.py` (process, hash and storage helpers), `desktop.py` (host build
and world preparation), `textures.py` (offline cook and verification), `android.py` (device operations and reports),
`publication.py` (bundles and releases), `codec_smoke.py` (real encoder smoke test), and `etervale.py` (CLI).
`test_etervale.py` exercises these contracts without requiring original data or an Android device.
