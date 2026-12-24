#!/usr/bin/env python3
"""Collect only allowlisted Etervale metrics from an installed, running Android game."""

import argparse
import collections
import csv
import datetime
import json
import math
import re
import statistics
import subprocess
import threading
import time
from pathlib import Path

PACKAGE = "com.etervale.game"
SCHEMA = "etervale.android.telemetry/1"
TAG = re.compile(r"^I/ETERVALE_PERF\(\s*\d+\):\s+v1\s+(.+)$")
FLOATS = ("fps", "frame_p50", "frame_p95", "frame_p99", "work_p95", "work_p99",
          "present_p95", "present_p99", "pacing_p95", "alloc")
COUNTS = ("over60", "frames", "width", "height", "scale", "scene_w", "scene_h",
          "draws", "tris", "msaa", "cap", "vsync", "shadows", "sky", "gc0", "gc1", "gc2")
ENUMS = {"quality": ("Custom", "Low", "Medium", "High", "Ultra"),
         "aa": ("Off", "Fxaa", "Smaa", "Msaa", "Taa")}
FIELDS = (*FLOATS, *COUNTS, *ENUMS)
NULLABLE = ("scene_w", "scene_h", "draws", "tris", "msaa")
MEMORY_FIELDS = ("pss_kib", "rss_kib", "graphics_pss_kib", "ram_total_kib", "ram_available_kib",
                 "thermal_status", "battery_temp_c")


class AdbError(RuntimeError):
    pass


class Device:
    def __init__(self, adb, serial):
        self.command = [adb, "-s", serial]

    @classmethod
    def select(cls, adb, serial):
        try:
            result = subprocess.run([adb, "devices"], capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=15, check=True)
        except (OSError, subprocess.SubprocessError):
            raise AdbError("Cannot list ADB devices") from None
        devices = [line.split()[0] for line in result.stdout.splitlines()
                   if len(line.split()) >= 2 and line.split()[1] == "device"]
        if serial is not None:
            if serial not in devices:
                raise AdbError("Selected device is not authorized or available")
        elif len(devices) != 1:
            raise AdbError("Connect exactly one authorized device or specify --serial")
        else:
            serial = devices[0]
        return cls(adb, serial)

    def run(self, *args, timeout=15):
        try:
            result = subprocess.run(self.command + list(args), capture_output=True, text=True, encoding="utf-8", errors="replace",
                                    timeout=timeout, check=True)
        except (OSError, subprocess.SubprocessError):
            # Never include the serial, command line or unfiltered device output in reports.
            raise AdbError(f"ADB {args[0]} failed or timed out") from None
        return result.stdout.strip()

    def optional(self, *args):
        try:
            return self.run(*args, timeout=10)
        except AdbError:
            return ""

    def pid(self):
        value = self.optional("shell", "pidof", PACKAGE)
        return int(value) if re.fullmatch(r"[1-9][0-9]{0,9}", value) else None

    def logcat(self, pid):
        try:
            return subprocess.Popen(self.command + ["logcat", f"--pid={pid}", "-v", "brief", "-T", "1",
                                                    "-s", "ETERVALE_PERF:I", "*:S"],
                                    stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, text=True,
                                    encoding="utf-8", errors="replace", bufsize=1)
        except OSError:
            raise AdbError("Cannot start filtered logcat") from None


def parse_sample(line):
    match = TAG.fullmatch(line.strip())
    if not match:
        return None
    parts = match[1].split()
    if len(parts) != len(FIELDS) or any(part.count("=") != 1 for part in parts):
        return None
    raw = dict(part.split("=", 1) for part in parts)
    if set(raw) != set(FIELDS):
        return None
    sample = {}
    for key in FLOATS:
        if not re.fullmatch(r"[0-9]{1,14}(?:\.[0-9]{1,6})?", raw[key]):
            return None
        number = float(raw[key])
        if not math.isfinite(number):
            return None
        sample[key] = number
    for key in COUNTS:
        if not re.fullmatch(r"-?[0-9]{1,12}", raw[key]):
            return None
        number = int(raw[key])
        if number == -1 and key in NULLABLE:
            sample[key] = None
        elif number < 0:
            return None
        else:
            sample[key] = number
    for key, allowed in ENUMS.items():
        if raw[key] not in allowed:
            return None
        sample[key] = raw[key]
    if (sample["width"] < 1 or sample["height"] < 1 or sample["frames"] < 1 or sample["fps"] <= 0
            or sample["over60"] > sample["frames"] or sample["scale"] not in (25, 50, 75, 100)
            or any(sample[key] not in (0, 1) for key in ("vsync", "shadows", "sky"))
            or not sample["frame_p50"] <= sample["frame_p95"] <= sample["frame_p99"]):
        return None
    return sample


# Android 1.1's F9 log includes world coordinates and status text. Extract only the numeric allowlist;
# never retain the message itself. Fields not present in the old stream remain unavailable.
LEGACY_PREFIX = re.compile(
    r"^I/ETERVALE_PERF\(\s*\d+\):\s+FPS (\d+) \(cap (unlimited|\d+), VSync (on|off)\) \| "
    r"frame p95/p99 ([0-9.,]+)/([0-9.,]+) ms, work ([0-9.,]+) ms, present ([0-9.,]+) ms, "
    r"pacing ([0-9.,]+) ms, ([0-9.,]+) KB/frame \| (\d+)x(\d+) \| ")


def parse_legacy_sample(line):
    line = line.strip()
    match = LEGACY_PREFIX.match(line)
    if not match:
        return None
    a = match.groups()
    row = dict.fromkeys(FIELDS)
    try:
        row.update(fps=float(a[0]), cap=0 if a[1] == "unlimited" else int(a[1]), vsync=int(a[2] == "on"),
                   frame_p95=float(a[3].replace(",", ".")), frame_p99=float(a[4].replace(",", ".")),
                   work_p95=float(a[5].replace(",", ".")), present_p95=float(a[6].replace(",", ".")),
                   pacing_p95=float(a[7].replace(",", ".")), alloc=float(a[8].replace(",", ".")) * 1024,
                   width=int(a[9]), height=int(a[10]))
    except (ValueError, OverflowError):
        return None
    if (row["width"] <= 0 or row["height"] <= 0 or row["fps"] <= 0
            or row["frame_p95"] > row["frame_p99"] or any(not math.isfinite(row[key]) for key in FLOATS if row[key] is not None)):
        return None
    rest = line[match.end():]
    scene = re.search(r"\bscene3D=(\d+)x(\d+)\b", rest)
    if scene:
        row["scene_w"], row["scene_h"] = int(scene[1]), int(scene[2])
    row["draws"] = number(r"\bDraw (\d+)\b", rest)
    row["tris"] = number(r"\bTri (\d+)\b", rest)
    quality = re.search(r"\| quality=(Custom|Low|Medium|High|Ultra) AA=(Off|Fxaa|Smaa|Msaa|Taa)\b", rest)
    if quality:
        row["quality"], row["aa"] = quality[1], quality[2]
    sky = re.search(r"\brealisticSky=(True|False)\b", rest)
    if sky:
        row["sky"] = int(sky[1] == "True")
    shadows = re.search(r"\bShadows (on|ON|OFF)\b", rest)
    if shadows:
        row["shadows"] = int(shadows[1].lower() == "on")
    gc = re.search(r"\| gcCollectionsTotal gen0=(\d+) gen1=(\d+) gen2=(\d+)\b", rest)
    if gc:
        row["gc0"], row["gc1"], row["gc2"] = map(int, gc.groups())
    # The legacy MSAA field is requested, not actual. Do not mix it with the v1 effective MSAA field.
    return row


def number(pattern, source):
    match = re.search(pattern, source, re.MULTILINE)
    return int(match[1]) if match else None


def memory_sample(device, pid):
    mem = device.optional("shell", "dumpsys", "meminfo", str(pid))
    system = device.optional("shell", "cat", "/proc/meminfo")
    thermal = device.optional("shell", "dumpsys", "thermalservice")
    battery = device.optional("shell", "dumpsys", "battery")
    temperature = number(r"^\s*temperature:\s*(-?\d+)\s*$", battery)
    return {
        "pss_kib": number(r"\bTOTAL PSS:\s*(\d+)", mem),
        "rss_kib": number(r"\bTOTAL RSS:\s*(\d+)", mem),
        "graphics_pss_kib": number(r"^\s*Graphics:\s*(\d+)\b", mem),
        "ram_total_kib": number(r"^MemTotal:\s*(\d+)\s*kB", system),
        "ram_available_kib": number(r"^MemAvailable:\s*(\d+)\s*kB", system),
        "thermal_status": number(r"^\s*Thermal Status:\s*([0-6])\s*$", thermal),
        "battery_temp_c": temperature / 10 if temperature is not None else None,
    }


def safe_value(value):
    # Only explicitly requested hardware/version properties, not serial, fingerprint or account information.
    return value if re.fullmatch(r"[A-Za-z0-9 ._()+/-]{1,96}", value) else None


def metadata(device):
    props = {"model": "ro.product.model", "manufacturer": "ro.product.manufacturer",
             "soc": "ro.soc.model", "soc_manufacturer": "ro.soc.manufacturer",
             "android": "ro.build.version.release", "sdk": "ro.build.version.sdk", "abi": "ro.product.cpu.abi"}
    result = {key: safe_value(device.optional("shell", "getprop", prop)) for key, prop in props.items()}
    package = device.optional("shell", "dumpsys", "package", PACKAGE)
    result["version_code"] = number(r"\bversionCode=(\d+)\b", package)
    version = re.search(r"^\s*versionName=([^\r\n]+)$", package, re.MULTILINE)
    result["version_name"] = safe_value(version[1]) if version else None
    result["package"] = PACKAGE
    return result


def write_json(path, value):
    with path.open("x", encoding="utf-8", newline="\n") as stream:
        json.dump(value, stream, indent=2, allow_nan=False)
        stream.write("\n")


def write_csv(path, rows, fields):
    with path.open("x", encoding="utf-8", newline="") as stream:
        writer = csv.DictWriter(stream, fieldnames=fields)
        writer.writeheader()
        writer.writerows(rows)


def evaluate(rows, process_stable, logcat_ok):
    if not process_stable:
        return "FAIL", "game process exited or changed"
    if not logcat_ok:
        return "FAIL", "filtered logcat stopped early"
    if len(rows) < 2:
        return "SKIP", "not enough fresh performance samples; enable Metrics (More > Menu) and enter the world"
    return "PASS", "process remained present and the versioned performance stream was observed"


def capture(device, folder, seconds, interval, legacy=False, build_id=None):
    folder.mkdir(parents=True, exist_ok=False)
    info = metadata(device)
    info["operator_build_id"] = build_id
    rows = collections.deque(maxlen=seconds * 4 + 32)
    memory = []
    started = time.monotonic()
    utc = datetime.datetime.now(datetime.timezone.utc).isoformat()
    pid = device.pid()
    stable = pid is not None
    logcat_ok = False
    reader = None
    proc = None
    try:
        if pid is not None:
            proc = device.logcat(pid)

            def read():
                # -T 1 can replay one previous sample. Never count that first matching row as fresh.
                first = True
                for line in proc.stdout:
                    sample = parse_legacy_sample(line) if legacy else parse_sample(line)
                    if sample is None:
                        continue
                    if first:
                        first = False
                        continue
                    sample["elapsed_s"] = round(time.monotonic() - started, 3)
                    rows.append(sample)

            reader = threading.Thread(target=read, daemon=True)
            reader.start()
            deadline = started + seconds
            while time.monotonic() < deadline:
                if device.pid() != pid:
                    stable = False
                    break
                if proc.poll() is not None:
                    break
                row = memory_sample(device, pid)
                row["elapsed_s"] = round(time.monotonic() - started, 3)
                memory.append(row)
                remaining = deadline - time.monotonic()
                if remaining > 0:
                    time.sleep(min(interval, remaining))
            stable = stable and device.pid() == pid
            logcat_ok = proc.poll() is None
    except AdbError:
        logcat_ok = False
    finally:
        if proc is not None:
            if proc.poll() is None:
                proc.terminate()
            try:
                proc.wait(timeout=5)
            except subprocess.TimeoutExpired:
                proc.kill()
                proc.wait(timeout=5)
            if reader is not None:
                reader.join(timeout=5)
            if proc.stdout is not None:
                proc.stdout.close()
    frames = list(rows)
    status, reason = evaluate(frames, stable, logcat_ok)
    if pid is None:
        status, reason = "SKIP", "game was not running at collection start"
    report = {"schema": SCHEMA, "status": status, "reason": reason, "started_utc": utc,
              "requested_seconds": seconds, "elapsed_seconds": round(time.monotonic() - started, 3),
              "device": info, "source_format": "android-1.1-legacy" if legacy else "v1",
              "frame_samples": len(frames), "memory_samples": len(memory),
              "median_reported": {key: statistics.median(values) if values else None
                                  for key in FLOATS for values in [[row[key] for row in frames if row[key] is not None]]},
              "memory_peak": {key: max(values) if values else None
                              for key in ("pss_kib", "rss_kib", "graphics_pss_kib", "thermal_status", "battery_temp_c")
                              for values in [[row[key] for row in memory if row[key] is not None]]},
              "memory_fields_available": [key for key in MEMORY_FIELDS if any(row[key] is not None for row in memory)],
              "limitations": ["No raw logcat, crash backtrace, account, IP, serial or game data is collected.",
                              "Process continuity is not proof of responsiveness, Vulkan validation or successful gameplay.",
                              "GPU timings and server metrics are not captured by this runner."]}
    write_csv(folder / "frames.csv", frames, ("elapsed_s", *FIELDS))
    write_csv(folder / "memory.csv", memory, ("elapsed_s", *MEMORY_FIELDS))
    write_json(folder / "report.json", report)
    return report, frames


def arguments(description):
    parser = argparse.ArgumentParser(description=description)
    parser.add_argument("--adb", default="adb", help="ADB executable or explicit path")
    parser.add_argument("--serial", help="ADB device serial (required for multiple devices)")
    parser.add_argument("--seconds", type=int, default=30, help="Measurement duration in seconds (5..3600)")
    parser.add_argument("--interval", type=int, default=5, help="Device memory/thermal polling interval (1..60 s)")
    parser.add_argument("--legacy", action="store_true", help="Read the Android 1.1 F9 log (allowlisted fields only)")
    parser.add_argument("--build-id", help="Optional operator-supplied build identifier; not automatically verified")
    parser.add_argument("--out", type=Path, required=True, help="New report directory; never overwritten")
    return parser


def validate(parser, args):
    if not 5 <= args.seconds <= 3600 or not 1 <= args.interval <= 60:
        parser.error("seconds must be 5..3600 and interval 1..60")
    if args.legacy and args.seconds < 15:
        parser.error("legacy samples are emitted every three seconds; use at least 15 seconds")
    if args.build_id is not None and safe_value(args.build_id) is None:
        parser.error("build-id must be a short non-sensitive identifier")
    if args.out.exists():
        parser.error("output directory already exists")


def exit_code(status):
    return 0 if status == "PASS" else 1 if status == "FAIL" else 2


def main():
    parser = arguments(__doc__)
    args = parser.parse_args()
    validate(parser, args)
    try:
        device = Device.select(args.adb, args.serial)
        report, _ = capture(device, args.out, args.seconds, args.interval, args.legacy, args.build_id)
    except (AdbError, OSError) as exc:
        print(f"FAIL: {exc}" if isinstance(exc, AdbError) else "FAIL: cannot create or finish report")
        return 1
    print(f"{report['status']}: {report['reason']}")
    return exit_code(report["status"])


if __name__ == "__main__":
    raise SystemExit(main())
