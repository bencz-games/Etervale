#!/usr/bin/env python3
"""Concurrent Android startup and texture-performance benchmark (Debug login or passive observation)."""

import argparse
import concurrent.futures
import hashlib
import json
import re
import subprocess
import threading
import time
import uuid
from pathlib import Path

from collect_telemetry import (AdbError, Device, MEMORY_FIELDS, PACKAGE, capture,
                               memory_sample, metadata, safe_value, write_csv, write_json)
from regression import RotationSettings, evaluate_rotation, orientation

REQUEST = "files/.etervale-benchmark-request"
TEMP = "files/.etervale-benchmark-tmp"
REQUIRED = {"request_loaded", "login_first_draw", "login_submitted", "login_succeeded",
            "roster_ready", "character_selected", "gameplay_first_draw"}
LINE = re.compile(r"^\d\d-\d\d\s+\S+\s+(\d+)\s+\d+\s+[VDIWEF]\s+DOTNET\s*:\s+(.*)$")
MARKER = re.compile(r"\[E2E\] ([0-9a-f]{32}) ([a-z_]+)$")
SKY = re.compile(r"\[Sky\] (\d+) profiles ready in (\d+(?:[.,]\d+)?) ms; meshes (\d+) B; textures (\d+) B\.$")
NUMERIC = re.compile(r"([a-z][a-z0-9_]*)=([0-9]+(?:[.,][0-9]+)?)")
FEATURES = ("textureCompressionBC", "textureCompressionETC2", "textureCompressionASTC_LDR")
STREAM = re.compile(r"\b(TextureUpload|MaterialSetup|StaticMeshUpload|AnimatedMeshUpload|ShadowAggregateUpload|PreparationWait|Publish)"
                    r" n=(\d+) total=(\d+(?:\.\d+)?)ms max=(\d+(?:\.\d+)?)ms bytes=(\d+)")


def gpu_features(source):
    try:
        data = json.loads(source)
    except (ValueError, TypeError):
        return []
    devices = data.get("devices", []) if isinstance(data, dict) else data
    if not isinstance(devices, list):
        return []
    result = []
    for device in devices:
        if not isinstance(device, dict):
            continue
        props = device.get("properties", {})
        features = device.get("features", {})
        if not isinstance(props, dict) or not isinstance(features, dict):
            continue
        entry = {"name": safe_value(str(props.get("deviceName", "")))}
        for key in FEATURES:
            value = features.get(key)
            entry[key] = bool(value) if type(value) in (bool, int, float) and value in (0, 1) else None
        result.append(entry)
    return result


def texture_event(message):
    if sky := SKY.fullmatch(message):
        return {"kind": "sky", "profiles": int(sky[1]), "ms": float(sky[2].replace(",", ".")),
                "mesh_bytes": int(sky[3]), "texture_bytes": int(sky[4])}
    if cooked := re.fullmatch(r"\[Cooked\] sky enabled=(True|False|true|false)(?: hits=(\d+) misses=(\d+) rejected=(\d+)(?: astc_hits=(\d+))?)?", message):
        event = {"kind": "cooked_sky", "enabled": cooked[1].lower() == "true",
                "hits": int(cooked[2] or 0), "misses": int(cooked[3] or 0), "rejected": int(cooked[4] or 0)}
        if cooked[5] is not None:
            event["astc_hits"] = int(cooked[5])
        return event
    if world := re.fullmatch(r"\[Cooked\] world textures=(\d+) texture_bytes=(\d+) fallbacks=(\d+); "
                            r"astc_textures=(\d+) astc_texture_bytes=(\d+); "
                            r"cooked_enabled=(True|False|true|false)(?: cooked_hits=(\d+) cooked_misses=(\d+)"
                            r" cooked_rejected=(\d+) cooked_astc_hits=(\d+))?", message):
        event = {"kind": "world_cache", "textures": int(world[1]), "texture_bytes": int(world[2]),
                 "fallbacks": int(world[3]), "astc_textures": int(world[4]), "astc_texture_bytes": int(world[5]),
                 "cooked_enabled": world[6].lower() == "true"}
        if world[7] is not None:
            event.update(cooked_hits=int(world[7]), cooked_misses=int(world[8]),
                         cooked_rejected=int(world[9]), cooked_astc_hits=int(world[10]))
        return event
    if message.startswith("[Bootstrap] "):
        allowed = {"ui_ms", "sky_ms", "effects_init_ms", "audio_ms", "opening_ms", "total_ms",
                   "atlas_bytes", "sky_texture_bytes"}
        kind = "bootstrap"
    elif message.startswith("[Stream] upload steps "):
        allowed = {"textures", "texture_bytes", "fallbacks", "cooked_hits", "cooked_misses", "cooked_rejected", "cooked_astc_hits"}
        kind = "stream_cache"
    else:
        return None
    # Never retain paths, raw messages, account data or arbitrary key/value pairs.
    values = {key: float(value.replace(",", ".")) if "." in value or "," in value else int(value)
              for key, value in NUMERIC.findall(message) if key in allowed}
    if kind == "stream_cache":
        steps = {step: {"count": int(count), "total_ms": float(total), "max_ms": float(maximum), "bytes": int(size)}
                 for step, count, total, maximum, size in STREAM.findall(message)}
        if steps:
            values["steps"] = steps
    return {"kind": kind, **values} if values else None


class Trace:
    def __init__(self, device, nonce):
        self.device = device
        self.nonce = nonce
        self.started = time.monotonic()
        self.events = []
        self.pid = None
        self.lock = threading.Lock()
        self.proc = None
        self.thread = None

    def __enter__(self):
        self.proc = subprocess.Popen(self.device.command + ["logcat", "-v", "threadtime", "-T", "1",
                                                              "-s", "DOTNET:I", "*:S"], stdout=subprocess.PIPE,
                                     stderr=subprocess.DEVNULL, text=True, encoding="utf-8", errors="replace")
        self.thread = threading.Thread(target=self.read, daemon=True)
        self.thread.start()
        return self

    def read(self):
        for line in self.proc.stdout:
            match = LINE.fullmatch(line.rstrip())
            if not match:
                continue
            pid, message = int(match[1]), match[2]
            marker = MARKER.fullmatch(message)
            with self.lock:
                if marker and marker[1] == self.nonce:
                    if self.pid is None and marker[2] == "request_loaded":
                        self.pid = pid
                    if pid == self.pid:
                        self.events.append({"kind": "stage", "stage": marker[2], "elapsed_s": self.elapsed()})
                elif pid == self.pid:
                    event = texture_event(message)
                    if event:
                        self.events.append({**event, "elapsed_s": self.elapsed()})

    def elapsed(self):
        return round(time.monotonic() - self.started, 3)

    def snapshot(self):
        with self.lock:
            return self.pid, list(self.events)

    def __exit__(self, *unused):
        if self.proc.poll() is None:
            self.proc.terminate()
        try:
            self.proc.wait(timeout=5)
        except subprocess.TimeoutExpired:
            self.proc.kill()
            self.proc.wait(timeout=5)
        self.thread.join(timeout=5)
        self.proc.stdout.close()


def check_pid(device, expected):
    if expected is None or device.pid() != expected:
        raise AdbError("game process disappeared or changed")


def write_request(device, nonce, account, password, character):
    payload = "\n".join((nonce, account, password, character)) + "\n"
    command = f"run-as {PACKAGE} sh -c 'umask 077; mkdir -p files && cat > {TEMP} && mv {TEMP} {REQUEST}'"
    try:
        subprocess.run(device.command + ["shell", "-T", command], input=payload, text=True, capture_output=True,
                       timeout=30, check=True)
    except (OSError, subprocess.SubprocessError):
        raise AdbError("cannot write the private Debug request") from None


def cleanup_request(device):
    device.run("shell", "run-as", PACKAGE, "rm", "-f", REQUEST, TEMP)


def startup(device, trace, args, memory):
    component = device.run("shell", "cmd", "package", "resolve-activity", "--brief", "-a",
                           "android.intent.action.MAIN", "-c", "android.intent.category.LAUNCHER", "-p", PACKAGE).splitlines()[-1]
    if not re.fullmatch(re.escape(PACKAGE) + r"/[\w.$]+", component):
        raise AdbError("launcher component could not be resolved")
    device.run("shell", "am", "start", "-n", component, timeout=30)
    deadline = time.monotonic() + args.startup_timeout
    next_poll = 0
    observed_pid = None
    while time.monotonic() < deadline:
        if trace.proc.poll() is not None:
            raise AdbError("startup logcat stopped")
        pid, events = trace.snapshot()
        stages = {e["stage"] for e in events if e["kind"] == "stage"}
        failures = sorted(s for s in stages if s.startswith("failed_") or s == "session_ended")
        if failures:
            raise AdbError("startup failed: " + ", ".join(failures))
        if "gameplay_first_draw" in stages:
            if not REQUIRED.issubset(stages):
                raise AdbError("incomplete startup milestones")
            check_pid(device, pid)
            return pid
        if time.monotonic() >= next_poll:
            current = device.pid()
            if observed_pid is not None and current != observed_pid:
                raise AdbError("game process changed during startup")
            if current is not None:
                observed_pid = current
                memory.append({"elapsed_s": trace.elapsed(), **memory_sample(device, current)})
            next_poll = time.monotonic() + args.interval
        time.sleep(0.25)
    raise AdbError("startup timeout; verify the installed Debug hook and saved online server")


def measure(device, folder, args, pid, seconds):
    check_pid(device, pid)
    report, rows = capture(device, folder, seconds, args.interval, args.legacy, args.build_id)
    check_pid(device, pid)
    if report["status"] == "PASS" and not any(r["scene_w"] is not None and r["scene_h"] is not None for r in rows):
        return "SKIP", "no world scene samples", rows
    return report["status"], report["reason"], rows


def scenarios(device, folder, args, pid, result):
    time.sleep(args.warmup)
    status, reason, rows = measure(device, folder / "steady", args, pid, args.seconds)
    result["steady"] = {"status": status, "reason": reason, "samples": len(rows)}
    if status != "PASS" or not args.rotate:
        return status
    phases = []
    with RotationSettings(device) as rotation:
        for index in range(4):
            rotation.rotate(index)
            time.sleep(args.settle)
            status, reason, rows = measure(device, folder / f"rotation-{index}", args, pid, args.rotation_seconds)
            phases.append({"status": status, "reason": reason, "orientation": orientation(rows)})
    status, reason = evaluate_rotation(phases)
    result["rotation"] = {"status": status, "reason": reason, "phases": phases}
    return status


def run_device(label, device, info, login, args):
    folder = args.out / label
    folder.mkdir()
    result = {"status": "FAIL", "device": info, "mode": "observe" if args.observe else "cold-start"}
    trace = None
    memory = []
    request_written = False
    try:
        print(f"[{label}] start", flush=True)
        if args.observe:
            pid = device.pid()
            check_pid(device, pid)
            result["status"] = scenarios(device, folder, args, pid, result)
        else:
            device.run("shell", "am", "force-stop", PACKAGE)
            if device.pid() is not None:
                raise AdbError("previous process did not stop")
            nonce = uuid.uuid4().hex
            request_written = True
            write_request(device, nonce, login[0], args.password, login[1])
            with Trace(device, nonce) as trace:
                pid = startup(device, trace, args, memory)
                print(f"[{label}] gameplay confirmed", flush=True)
                result["status"] = scenarios(device, folder, args, pid, result)
                if trace.proc.poll() is not None:
                    raise AdbError("startup/stream trace stopped before benchmark end")
    except (AdbError, OSError, subprocess.SubprocessError, IndexError) as error:
        result["status"] = "FAIL"
        result["reason"] = str(error) if isinstance(error, AdbError) else "local I/O or ADB failure"
    finally:
        if request_written:
            try:
                cleanup_request(device)
            except AdbError:
                result["status"] = "FAIL"
                result["request_cleanup"] = "FAIL"
        if trace is not None:
            _, events = trace.snapshot()
            write_json(folder / "loading.json", events)
            write_csv(folder / "startup-memory.csv", memory, ("elapsed_s", *MEMORY_FIELDS))
        # Probe after timed collection to avoid warming the driver before the run.
        try:
            raw = device.run("shell", "cmd", "gpu", "vkjson", timeout=60)
            features = gpu_features(raw)
        except AdbError:
            features = []
        result["vulkan_devices"] = features
        write_json(folder / "summary.json", result)
        print(f"[{label}] {result['status']}", flush=True)
    return result["status"]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--adb", default="adb")
    parser.add_argument("--device", nargs=2, action="append", metavar=("LABEL", "SERIAL"), required=True)
    parser.add_argument("--login", nargs=3, action="append", metavar=("LABEL", "ACCOUNT", "CHARACTER"), default=[])
    parser.add_argument("--password", help="Shared test password; sent via stdin, not written in reports")
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--observe", action="store_true", help="Already in world with Perf enabled; no restart or credentials")
    mode.add_argument("--cold-start", action="store_true", help="Force-stop the Debug app, use private login request and saved online endpoint")
    parser.add_argument("--legacy", action="store_true", help="Observe older 1.1 metrics only")
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--build-id")
    parser.add_argument("--apk", type=Path, help="Require the installed base.apk SHA256 to match this local APK before testing")
    parser.add_argument("--startup-timeout", type=int, default=300)
    parser.add_argument("--seconds", type=int, default=90)
    parser.add_argument("--interval", type=int, default=5)
    parser.add_argument("--warmup", type=int, default=15)
    parser.add_argument("--rotate", action="store_true")
    parser.add_argument("--settle", type=int, default=8)
    parser.add_argument("--rotation-seconds", type=int, default=20)
    args = parser.parse_args()
    labels = [x[0] for x in args.device]
    serials = [x[1] for x in args.device]
    if len(set(labels)) != len(labels) or len(set(serials)) != len(serials) or not all(re.fullmatch(r"[A-Za-z0-9_-]{1,32}", x) for x in labels):
        parser.error("labels and device serials must be unique; use simple labels")
    if args.out.exists() or not 15 <= args.seconds <= 3600 or not 1 <= args.interval <= 60 or not 0 <= args.warmup <= 120:
        parser.error("use a new output directory, 15..3600 seconds, interval 1..60 and warmup 0..120")
    if not 30 <= args.startup_timeout <= 900 or not 15 <= args.rotation_seconds <= 600 or not 0 <= args.settle <= 60:
        parser.error("invalid startup or rotation duration")
    if args.build_id is not None and safe_value(args.build_id) is None:
        parser.error("invalid build label")
    logins = {label: (account, character) for label, account, character in args.login}
    def valid_credential(value):
        return re.fullmatch(r"[A-Za-z0-9._-]{1,20}", value or "") is not None
    if args.cold_start and (args.legacy or set(logins) != set(labels) or len(args.login) != len(labels) or not valid_credential(args.password)
                            or any(not valid_credential(a) or not c.strip() or len(c) > 128 or any(ord(x) < 32 or ord(x) == 127 for x in c)
                                   for a, c in logins.values())):
        parser.error("cold start needs one valid test login per device and the shared password; legacy is observe-only")
    if args.observe and (args.login or args.password):
        parser.error("observe mode does not accept credentials")
    try:
        expected = hashlib.sha256(args.apk.read_bytes()).hexdigest() if args.apk else None
        ready = []
        for label, serial in args.device:
            device = Device.select(args.adb, serial)
            info = metadata(device)
            if args.cold_start:
                if not device.run("shell", "run-as", PACKAGE, "id").startswith("uid="):
                    raise AdbError(f"{label}: Debug run-as unavailable")
                device.run("shell", "run-as", PACKAGE, "test", "-s", "files/online-address.txt")
            if expected:
                path = device.run("shell", "pm", "path", PACKAGE).splitlines()
                bases = [s[8:] for s in path if s.startswith("package:") and s.endswith("/base.apk")]
                if len(bases) != 1 or not re.fullmatch(r"/[A-Za-z0-9_./~+=-]+", bases[0]):
                    raise AdbError(f"{label}: installed base.apk not found")
                digest = device.run("shell", "sha256sum", bases[0], timeout=60).split()[0]
                if digest != expected:
                    raise AdbError(f"{label}: installed APK differs from the requested file")
                info["apk_sha256"] = digest
            ready.append((label, device, info))
        # No device is stopped until all preflight checks pass.
        args.out.mkdir(parents=True, exist_ok=False)
        with concurrent.futures.ThreadPoolExecutor(max_workers=len(ready)) as pool:
            jobs = {label: pool.submit(run_device, label, device, info, logins.get(label), args) for label, device, info in ready}
            statuses = {label: job.result() for label, job in jobs.items()}
        write_json(args.out / "summary.json", statuses)
        print(json.dumps(statuses, indent=2), flush=True)
        return 0 if all(s == "PASS" for s in statuses.values()) else 1 if "FAIL" in statuses.values() else 2
    except (AdbError, OSError, IndexError) as error:
        print("FAIL:", str(error) if isinstance(error, AdbError) else "preflight/report I/O failed")
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
