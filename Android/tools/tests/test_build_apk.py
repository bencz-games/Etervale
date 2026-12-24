import hashlib
from pathlib import Path
import struct
import sys
import tempfile
import unittest
import zipfile

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from build_apk import build_profile, content_names, inspect_apk, inventory_content, validate_badging


def elf(machine=183, alignment=16384):
    data = bytearray(120)
    data[:7] = b"\x7fELF\x02\x01\x01"
    struct.pack_into("<HHI", data, 16, 3, machine, 1)
    struct.pack_into("<Q", data, 32, 64)
    struct.pack_into("<HH", data, 54, 56, 1)
    struct.pack_into("<IIQQQQQQ", data, 64, 1, 5, 0, 0, 0, len(data), len(data), alignment)
    return bytes(data)


def package(path, native, *, aligned=True, abi="arm64-v8a", compress=False, extra_content=False, coreclr=True, mono=False):
    content = b"XNB fixture"
    with zipfile.ZipFile(path, "w") as archive:
        archive.writestr("AndroidManifest.xml", b"manifest")
        archive.writestr("classes.dex", b"dex")
        archive.writestr("assets/Content/Fonts/UI.xnb", content)
        if extra_content:
            archive.writestr("assets/Content/stale.xnb", content)
        native_files = {"libmgruntime.so": native}
        if coreclr:
            native_files.update({"libcoreclr.so": elf(), "libclrjit.so": elf()})
        if mono:
            native_files["libmonosgen-2.0.so"] = elf()
        for filename, data in native_files.items():
            name = f"lib/{abi}/{filename}"
            entry = zipfile.ZipInfo(name)
            if aligned:
                padding = (-(archive.fp.tell() + 30 + len(name) + 4)) % 16384
                entry.extra = struct.pack("<HH", 0xCAFE, padding) + bytes(padding)
            entry.compress_type = zipfile.ZIP_DEFLATED if compress else zipfile.ZIP_STORED
            archive.writestr(entry, data)
    return {"Fonts/UI.xnb": hashlib.sha256(content).hexdigest()}


class PackagingTests(unittest.TestCase):
    def test_release_local_server_has_separate_output_profile(self):
        self.assertEqual(build_profile("Debug", False), "Debug")
        self.assertEqual(build_profile("Release", False), "Release")
        self.assertEqual(build_profile("Release", True), "Release-LocalServer")
        with self.assertRaisesRegex(ValueError, "only valid with --configuration Release"):
            build_profile("Debug", True)

    def test_badging(self):
        package = "package: name='com.etervale.game' versionCode='74' versionName='1.1-integration'\n"
        for field in ("sdkVersion", "minSdkVersion"):
            with self.subTest(field=field):
                validate_badging(package + f"{field}:'26'\ntargetSdkVersion:'36'\n")
        for metadata in ("minSdkVersion:'24'", "sdkVersion:'260'", "targetSdkVersion:'26'", "",
                         "minSdkVersion:'26'\nsdkVersion:'24'"):
            with self.subTest(metadata=metadata), self.assertRaisesRegex(ValueError, "minimum SDK"):
                validate_badging(package + metadata + "\n")
        with self.assertRaisesRegex(ValueError, "package identity"):
            validate_badging(package.replace("com.etervale.game", "com.example.game") + "minSdkVersion:'26'\n")

    def test_target_sdk(self):
        badging = "package: name='com.etervale.game'\nminSdkVersion:'26'\n"
        for target in ("", "targetSdkVersion:'37'\n", "targetSdkVersion:'36'\ntargetSdkVersion:'37'\n"):
            with self.subTest(target=target), self.assertRaisesRegex(ValueError, "target SDK"):
                validate_badging(badging + target)

    def test_release_is_not_debuggable(self):
        badging = "package: name='com.etervale.game'\nminSdkVersion:'26'\ntargetSdkVersion:'36'\n"
        validate_badging(badging, "Release")
        validate_badging(badging + "application-debuggable\n", "Debug")
        with self.assertRaisesRegex(ValueError, "Release APK is debuggable"):
            validate_badging(badging + "application-debuggable\n", "Release")

    def test_content_inventory(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            mgcb = root / "Content.mgcb"
            mgcb.write_text("/build:Fonts/UI.spritefont\n/build:Shaders/Surface.fx;Effects/Static.fx\n", encoding="utf-8")
            expected = content_names(mgcb)
            self.assertEqual(expected, {"Fonts/UI.xnb", "Effects/Static.xnb"})
            stage = root / "stage"
            for name in expected:
                path = stage / name
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_bytes(b"XNB fixture")
            self.assertEqual(set(inventory_content(stage, expected)), expected)
            (stage / "stale.xnb").write_bytes(b"XNB fixture")
            with self.assertRaisesRegex(ValueError, "Content mismatch"):
                inventory_content(stage, expected)
            mgcb.write_text(mgcb.read_text() + "/build:Other.fx;Effects/Static.fx\n", encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "Duplicate content"):
                content_names(mgcb)

    def test_valid_package(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            apk = root / "game.apk"
            content = package(apk, elf())
            extracted = root / "runtime.so"
            libraries = inspect_apk(apk, content, extracted)
            self.assertEqual(libraries["libmgruntime.so"]["load_alignments"], [16384])
            self.assertIn("libcoreclr.so", libraries)
            self.assertIn("libclrjit.so", libraries)
            self.assertEqual(extracted.read_bytes(), elf())

    def test_invalid_packages(self):
        cases = [
            (elf(62), {}, "AArch64"),
            (elf(alignment=4096), {}, "load alignment"),
            (elf(), {"aligned": False}, "ZIP alignment"),
            (elf(), {"abi": "x86_64"}, "Unexpected ABI"),
            (elf(), {"compress": True}, "Compressed native"),
            (elf(), {"extra_content": True}, "Packaged Content mismatch"),
            (elf(), {"coreclr": False}, "CoreCLR/JIT"),
            (elf(), {"mono": True}, "Unexpected Mono"),
        ]
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            for native, options, message in cases:
                with self.subTest(message=message):
                    apk = root / "game.apk"
                    content = package(apk, native, **options)
                    with self.assertRaisesRegex(ValueError, message):
                        inspect_apk(apk, content, root / "runtime.so")


if __name__ == "__main__":
    unittest.main()
