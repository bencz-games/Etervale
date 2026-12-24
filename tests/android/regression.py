#!/usr/bin/env python3
"""ADB regression runner for a manually started game, with opt-in rotation."""

import statistics
import time

from collect_telemetry import (AdbError, Device, arguments, capture, exit_code, validate, write_json)


def orientation(rows):
    values = {"landscape" if r["width"] > r["height"] else "portrait" if r["height"] > r["width"] else "square" for r in rows}
    return next(iter(values)) if len(values) == 1 else None


def evaluate_scale(rows, expected):
    world = [row for row in rows if row["scene_w"] is not None and row["scene_h"] is not None]
    if not world:
        return "SKIP", "no measured world scene dimensions"
    for row in world:
        if (row["scale"] not in (None, expected)
                or row["scene_w"] != max(1, row["width"] * expected // 100)
                or row["scene_h"] != max(1, row["height"] * expected // 100)):
            return "FAIL", "scene dimensions do not match the expected scale"
    return "PASS", "measured scene dimensions match the expected scale"


def evaluate_rotation(phases):
    if any(p["status"] == "FAIL" for p in phases):
        return "FAIL", "one or more captures failed"
    if any(p["status"] != "PASS" for p in phases):
        return "SKIP", "one or more phases lacked fresh samples"
    directions = [p["orientation"] for p in phases]
    if None in directions:
        return "FAIL", "output orientation was inconsistent during a measured phase"
    if len(set(directions)) == 1:
        return "UNSUPPORTED", "requested rotations did not change the measured output orientation"
    if directions[0] != directions[2] or directions[1] != directions[3] or directions[0] == directions[1]:
        return "FAIL", "the measured orientations did not alternate consistently"
    if "square" in directions:
        return "UNSUPPORTED", "square output does not establish orientation changes"
    return "PASS", "process and samples survived four requested orientations"


class RotationSettings:
    KEYS = ("accelerometer_rotation", "user_rotation")

    def __init__(self, device):
        self.device = device
        self.original = {}

    def __enter__(self):
        for key in self.KEYS:
            value = self.device.run("shell", "settings", "get", "system", key)
            if value not in ("null", "0", "1", "2", "3"):
                raise AdbError("Rotation settings could not be read safely")
            self.original[key] = value
        return self

    def rotate(self, value):
        self.device.run("shell", "settings", "put", "system", "accelerometer_rotation", "0")
        self.device.run("shell", "settings", "put", "system", "user_rotation", str(value))

    def __exit__(self, kind, value, trace):
        failed = False
        for key in reversed(self.KEYS):
            previous = self.original[key]
            try:
                if previous == "null":
                    self.device.run("shell", "settings", "delete", "system", key)
                else:
                    self.device.run("shell", "settings", "put", "system", key, previous)
                actual = self.device.run("shell", "settings", "get", "system", key)
                if actual != previous:
                    failed = True
            except AdbError:
                failed = True
        if failed:
            raise AdbError("Rotation settings could not be restored; check the device rotation preference")


def phase(device, folder, args, index):
    report, rows = capture(device, folder, args.seconds, args.interval, args.legacy, args.build_id)
    status, reason = report["status"], report["reason"]
    if status == "PASS" and args.expected_scale is not None:
        status, reason = evaluate_scale(rows, args.expected_scale)
    return {"phase": index, "status": status, "reason": reason,
            "orientation": orientation(rows), "frame_samples": len(rows),
            "median_sample_fps": statistics.median(row["fps"] for row in rows) if rows else None,
            "median_sample_p95_ms": statistics.median(row["frame_p95"] for row in rows) if rows else None}


def main():
    parser = arguments(__doc__)
    parser.add_argument("--rotate", action="store_true", help="Explicitly allow changing system rotation; restores it afterwards")
    parser.add_argument("--expected-scale", type=int, choices=(25, 50, 75, 100), help="Assert actual world scene dimensions")
    parser.add_argument("--settle", type=int, default=8, help="Seconds to settle after each rotation (0..60)")
    args = parser.parse_args()
    validate(parser, args)
    if not 0 <= args.settle <= 60:
        parser.error("settle must be 0..60")
    try:
        device = Device.select(args.adb, args.serial)
        args.out.mkdir(parents=True, exist_ok=False)
    except (AdbError, OSError) as exc:
        print(f"FAIL: {exc}" if isinstance(exc, AdbError) else "FAIL: cannot create report directory")
        return 1
    phases = []
    try:
        if args.rotate:
            original_pid = device.pid()
            if original_pid is None:
                raise AdbError("Start the game before the rotation scenario")
            with RotationSettings(device) as rotation:
                for index in range(4):
                    rotation.rotate(index)
                    time.sleep(args.settle)
                    if device.pid() != original_pid:
                        raise AdbError("Game process changed between rotation phases")
                    phases.append(phase(device, args.out / f"rotation-{index}", args, index))
                    if device.pid() != original_pid:
                        raise AdbError("Game process changed during rotation")
            status, reason = evaluate_rotation(phases)
        else:
            phases.append(phase(device, args.out / "observe", args, 0))
            status, reason = phases[0]["status"], phases[0]["reason"]
    except (AdbError, OSError) as exc:
        status, reason = "FAIL", str(exc) if isinstance(exc, AdbError) else "report I/O failed"
    except KeyboardInterrupt:
        status, reason = "FAIL", "interrupted by operator"
    write_json(args.out / "summary.json", {"schema": "etervale.android.regression/1", "status": status,
                                            "reason": reason, "rotation_requested": args.rotate, "expected_scale": args.expected_scale, "phases": phases})
    print(f"{status}: {reason}")
    return exit_code(status)


if __name__ == "__main__":
    raise SystemExit(main())
