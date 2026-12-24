import json
import unittest
from types import SimpleNamespace
from unittest.mock import patch

from benchmark_e2e import gpu_features, texture_event, measure


class BenchmarkTests(unittest.TestCase):
    def test_device_features_are_explicit_and_unknown_is_not_false(self):
        data = {"devices": [{"properties": {"deviceName": "Test GPU", "deviceUUID": "private"},
                             "features": {"textureCompressionBC": 0, "textureCompressionETC2": 1}}]}
        self.assertEqual(gpu_features(json.dumps(data)), [{"name": "Test GPU", "textureCompressionBC": False,
            "textureCompressionETC2": True, "textureCompressionASTC_LDR": None}])
        data["devices"][0]["features"] = {"textureCompressionBC": 0.0, "textureCompressionETC2": 1.0,
                                          "textureCompressionASTC_LDR": 1.0}
        self.assertEqual(gpu_features(json.dumps(data)), [{"name": "Test GPU", "textureCompressionBC": False,
            "textureCompressionETC2": True, "textureCompressionASTC_LDR": True}])
        data["devices"][0]["features"] = {"textureCompressionBC": "0", "textureCompressionETC2": 0.5}
        self.assertEqual(gpu_features(json.dumps(data)), [{"name": "Test GPU", "textureCompressionBC": None,
            "textureCompressionETC2": None, "textureCompressionASTC_LDR": None}])
        self.assertEqual(gpu_features("unsupported"), [])

    def test_sky_summary_supports_decimal_comma(self):
        self.assertEqual(texture_event("[Sky] 35 profiles ready in 15185,3 ms; meshes 310904 B; textures 79518076 B."),
                         {"kind": "sky", "profiles": 35, "ms": 15185.3, "mesh_bytes": 310904, "texture_bytes": 79518076})

    def test_cooked_sky_metrics_are_explicit(self):
        self.assertEqual(texture_event("[Cooked] sky enabled=True hits=12 misses=3 rejected=1"),
                         {"kind": "cooked_sky", "enabled": True, "hits": 12, "misses": 3, "rejected": 1})
        self.assertEqual(texture_event("[Cooked] sky enabled=False hits=0 misses=0 rejected=0"),
                         {"kind": "cooked_sky", "enabled": False, "hits": 0, "misses": 0, "rejected": 0})
        self.assertIsNone(texture_event("[Cooked] sky enabled=True hits=12 misses=3 rejected=1 secret=123"))
        self.assertEqual(texture_event("[Cooked] sky enabled=True hits=12 misses=3 rejected=1 astc_hits=10"),
                         {"kind": "cooked_sky", "enabled": True, "hits": 12, "misses": 3, "rejected": 1, "astc_hits": 10})

    def test_initial_world_texture_cache_is_distinct_from_streaming(self):
        message = ("[Cooked] world textures=80 texture_bytes=1024 fallbacks=2; astc_textures=77 astc_texture_bytes=768; cooked_enabled=True "
                   "cooked_hits=77 cooked_misses=1 cooked_rejected=0 cooked_astc_hits=77")
        self.assertEqual(texture_event(message), {"kind": "world_cache", "textures": 80, "texture_bytes": 1024,
            "fallbacks": 2, "astc_textures": 77, "astc_texture_bytes": 768, "cooked_enabled": True, "cooked_hits": 77, "cooked_misses": 1,
            "cooked_rejected": 0, "cooked_astc_hits": 77})
        self.assertEqual(texture_event("[Cooked] world textures=2 texture_bytes=32 fallbacks=0; astc_textures=0 astc_texture_bytes=0; cooked_enabled=false"),
                         {"kind": "world_cache", "textures": 2, "texture_bytes": 32,
                          "fallbacks": 0, "astc_textures": 0, "astc_texture_bytes": 0, "cooked_enabled": False})
        self.assertIsNone(texture_event(message + " private=123"))

    def test_bootstrap_and_stream_filter_private_content(self):
        self.assertEqual(texture_event("[Bootstrap] sky_ms=3.0 secret=123"), {"kind": "bootstrap", "sky_ms": 3.0})
        self.assertEqual(texture_event("[Stream] upload steps /private/path: Texture n=2; textures=10 texture_bytes=500 fallbacks=1"),
                         {"kind": "stream_cache", "textures": 10, "texture_bytes": 500, "fallbacks": 1})
        self.assertEqual(texture_event("[Stream] upload steps private: textures=9 cooked_enabled=True cooked_hits=4 cooked_misses=2 cooked_rejected=0"),
                         {"kind": "stream_cache", "textures": 9, "cooked_hits": 4, "cooked_misses": 2, "cooked_rejected": 0})
        self.assertIsNone(texture_event("[Inventory] account=123"))
        event = texture_event("[Stream] upload steps village-2: TextureUpload n=11 total=51.0ms max=14.20ms bytes=4194304;")
        self.assertEqual(event["steps"]["TextureUpload"], {"count": 11, "total_ms": 51.0, "max_ms": 14.2, "bytes": 4194304})

    @patch("benchmark_e2e.capture")
    def test_a_login_screen_cannot_pass_world_capture(self, capture):
        device = SimpleNamespace(pid=lambda: 99)
        args = SimpleNamespace(interval=5, legacy=False, build_id=None)
        capture.return_value = ({"status": "PASS", "reason": "samples"}, [{"scene_w": None, "scene_h": None}])
        self.assertEqual(measure(device, None, args, 99, 60)[0], "SKIP")
        capture.return_value = ({"status": "PASS", "reason": "samples"}, [{"scene_w": 800, "scene_h": 600}])
        self.assertEqual(measure(device, None, args, 99, 60)[0], "PASS")


if __name__ == "__main__":
    unittest.main()
