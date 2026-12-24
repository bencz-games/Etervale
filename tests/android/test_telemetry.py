import unittest
from unittest.mock import patch

from collect_telemetry import AdbError, Device, FIELDS, evaluate, memory_sample, parse_legacy_sample, parse_sample, safe_value
from regression import RotationSettings, evaluate_rotation, evaluate_scale, orientation

SAMPLE = ("I/ETERVALE_PERF( 1234): v1 fps=29.500 frame_p50=33.000 frame_p95=50.000 frame_p99=70.000 "
          "work_p95=25.000 work_p99=40.000 present_p95=4.000 present_p99=6.000 pacing_p95=1.000 "
          "alloc=1024.000 over60=100 frames=120 width=1920 height=1080 scale=50 scene_w=960 scene_h=540 "
          "draws=123 tris=456 msaa=0 quality=Low aa=Off cap=30 vsync=0 shadows=0 sky=0 gc0=3 gc1=2 gc2=1")


class TelemetryTests(unittest.TestCase):
    def test_legacy_allowlist(self):
        line = ("I/ETERVALE_PERF( 1234): FPS 29 (cap 30, VSync off) | frame p95/p99 50,0/70,0 ms, work 25,0 ms, "
                "present 4,0 ms, pacing 1,0 ms, 1,0 KB/frame | 1920x1080 | Shadows OFF | Pos 123 456 | "
                "Draw 123 | Tri 456 | scene3D=960x540 | private-name | quality=Low AA=Off MSAA=4 | "
                "realisticSky=False | gcCollectionsTotal gen0=3 gen1=2 gen2=1")
        row = parse_legacy_sample(line)
        self.assertEqual(row["scene_w"], 960)
        self.assertEqual(row["alloc"], 1024)
        self.assertEqual(row["frame_p99"], 70)
        self.assertIsNone(row["msaa"])
        self.assertIsNone(row["frame_p50"])
        self.assertNotIn("private-name", str(row))
        self.assertNotIn("Pos", str(row))

    def test_scale_assertions(self):
        row = parse_sample(SAMPLE)
        self.assertEqual(evaluate_scale([row], 50)[0], "PASS")
        self.assertEqual(evaluate_scale([row], 75)[0], "FAIL")
        self.assertEqual(evaluate_scale([], 50)[0], "SKIP")

    def test_numeric_sample(self):
        row = parse_sample(SAMPLE)
        self.assertEqual(set(row), set(FIELDS))
        self.assertEqual(row["scene_w"], 960)
        self.assertEqual(row["frame_p99"], 70)

    def test_refuses_unrecognized_and_sensitive_text(self):
        for line in (SAMPLE + " account=secret", SAMPLE.replace("quality=Low", "quality=private"),
                     SAMPLE.replace("fps=29.500", "fps=NaN"), SAMPLE.replace("width=1920", "width=-1"),
                     SAMPLE.replace("over60=100", "over60=121"), SAMPLE.replace("frame_p99=70.000", "frame_p99=1.000"),
                     SAMPLE.replace("v1 ", "v2 "), "I/other(1234): private"):
            self.assertIsNone(parse_sample(line))

    def test_unavailable_values_are_not_zero(self):
        row = parse_sample(SAMPLE.replace("scene_w=960", "scene_w=-1").replace("draws=123", "draws=-1"))
        self.assertIsNone(row["scene_w"])
        self.assertIsNone(row["draws"])
        self.assertEqual(row["msaa"], 0)

    def test_memory_parser_only_known_fields(self):
        class Fake:
            def optional(self, *args):
                if "meminfo" in args:
                    return "TOTAL PSS: 10000 TOTAL RSS: 20000\n Graphics: 3000\n Secret=123"
                if "/proc/meminfo" in args:
                    return "MemTotal: 3000000 kB\nMemAvailable: 100000 kB"
                if "thermalservice" in args:
                    return "Thermal Status: 3"
                if "battery" in args:
                    return "temperature: 325"
                return ""
        row = memory_sample(Fake(), 10)
        self.assertEqual(row["pss_kib"], 10000)
        self.assertEqual(row["rss_kib"], 20000)
        self.assertEqual(row["graphics_pss_kib"], 3000)
        self.assertEqual(row["thermal_status"], 3)
        self.assertEqual(row["battery_temp_c"], 32.5)
        self.assertNotIn("Secret", row)
        self.assertIsNone(safe_value("secret\naddress"))

    def test_no_samples_not_pass(self):
        self.assertEqual(evaluate([], True, True)[0], "SKIP")
        self.assertEqual(evaluate([{}, {}], False, True)[0], "FAIL")
        self.assertEqual(evaluate([{}, {}], True, False)[0], "FAIL")
        self.assertEqual(evaluate([{}, {}], True, True)[0], "PASS")

    @patch("collect_telemetry.subprocess.run")
    def test_requires_device_selection(self, run):
        run.return_value.stdout = "List of devices attached\nprivate-a\tdevice\nprivate-b\tdevice\n"
        with self.assertRaises(AdbError):
            Device.select("adb", None)
        self.assertEqual(Device.select("adb", "private-b").command, ["adb", "-s", "private-b"])

    def test_rotation_outcomes(self):
        def phases(values):
            return [{"status": "PASS", "orientation": value} for value in values]
        self.assertEqual(evaluate_rotation(phases(["landscape", "portrait", "landscape", "portrait"]))[0], "PASS")
        self.assertEqual(evaluate_rotation(phases(["landscape"] * 4))[0], "UNSUPPORTED")
        self.assertEqual(evaluate_rotation(phases(["landscape", None, "landscape", "portrait"]))[0], "FAIL")
        self.assertIsNone(orientation([{"width": 100, "height": 200}, {"width": 200, "height": 100}]))

    def test_restore_rotation_even_after_exception(self):
        class Fake:
            def __init__(self):
                self.settings = {"accelerometer_rotation": "1", "user_rotation": "null"}
            def run(self, *args):
                action, key = args[2], args[4]
                if action == "get":
                    return self.settings[key]
                self.settings[key] = args[5] if action == "put" else "null"
                return ""
        device = Fake()
        original = dict(device.settings)
        with self.assertRaises(RuntimeError):
            with RotationSettings(device) as rotation:
                rotation.rotate(3)
                raise RuntimeError("test")
        self.assertEqual(device.settings, original)


if __name__ == "__main__":
    unittest.main()
