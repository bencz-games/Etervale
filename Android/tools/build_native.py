#!/usr/bin/env python3
"""Build the pinned ARM64 runtime and SDL Java bridge; no APK or installation."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import shutil
import struct
import subprocess
import tempfile
import zipfile

ROOT = Path(__file__).resolve().parents[2]
ANDROID = ROOT / "Android"
RUNTIME = ROOT / "monogame/runtime"
BRIDGE = ANDROID / "EtervaleSDL2Java"
NDK_VERSION = "27.2.12479018"
NATIVE_API = 26
COMPILE_API = 36
JAVA_VERSION = 21
JAVA_PACKAGE = "android-project/app/src/main/java/org/libsdl/app"
# Git blob IDs from the SDL2 revision in externals.txt. The Java bridge is built from that revision.
JAVA_BLOBS = {
    "HIDDevice.java": "955df5d14c0887cfaa6332586645ff290010ee36",
    "HIDDeviceBLESteamController.java": "ee5521fd5e3fe643eae80f9cf6a76c015578f940",
    "HIDDeviceManager.java": "21a1c1d18eea5886dc7698a11c394e92d2fd29b0",
    "HIDDeviceUSB.java": "bfe0cf954d95b5f8f23f2e6330db98a675ebb9b4",
    "SDL.java": "139be9d151c39aca71e4da0be5095dddceaa3951",
    "SDLActivity.java": "974044f3ec749b0eda8abe6bde998321a440fdcc",
    "SDLAudioManager.java": "7c821a4097b7c61441d457a14748bd6b94670fc1",
    "SDLControllerManager.java": "9d8b20b7bbf7c2750055472b59bb447d1080c6fe",
    "SDLSurface.java": "0857e4b6f3dbd830add6fe9c6a4d7b648589e122",
}


def require(condition, message):
    if not condition:
        raise ValueError(message)


def run(*args, cwd=None, capture=False):
    command = [str(arg) for arg in args]
    print("+", subprocess.list2cmdline(command), flush=True)
    return subprocess.run(command, cwd=cwd, check=True, text=True,
                          stdout=subprocess.PIPE if capture else None).stdout


def properties(path):
    return {
        key.strip(): value.strip() for key, value in
        (line.split("=", 1) for line in path.read_text(encoding="utf-8").splitlines() if "=" in line)
    }


def executable(directory, name):
    candidates = [p for p in (directory / name, directory / (name + ".exe")) if p.is_file()]
    require(len(candidates) == 1, f"Expected one {name} in {directory}")
    return candidates[0]


def find_one(directory, name):
    matches = sorted(directory.rglob(name))
    require(len(matches) == 1 and matches[0].is_file(), f"Expected one {name} in {directory}: {matches}")
    return matches[0]


def externals():
    result = {}
    for line in (RUNTIME / "externals.txt").read_text(encoding="utf-8").splitlines():
        if not line.strip() or line.lstrip().startswith("#"):
            continue
        name, mode, relative, revision, _licence, url = line.split()
        if name in ("sdl2", "faudio"):
            require(mode == "fetched" and re.fullmatch(r"[0-9a-f]{40}", revision), f"Invalid pin: {name}")
            require(name not in result, f"Duplicate external: {name}")
            result[name] = (relative, revision, url)
    require(set(result) == {"sdl2", "faudio"}, "Missing native dependency pins")
    return result


def prepare_dependency(name, entry, work):
    relative, revision, url = entry
    destination = work / name
    local = RUNTIME / "src" / relative
    # An existing desktop dependency may contain applied patches or build files. Use only its Git objects.
    if (local / ".git").exists() and subprocess.run(
            ["git", "-C", str(local), "cat-file", "-e", revision + "^{commit}"],
            stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL).returncode == 0:
        run("git", "-c", "core.autocrlf=false", "clone", "--shared", "--no-checkout", "--no-tags", local, destination)
    else:
        destination.mkdir()
        run("git", "init", "-q", cwd=destination)
        run("git", "fetch", "--depth", "1", url, revision, cwd=destination)
    run("git", "-c", "core.autocrlf=false", "checkout", "--detach", revision, cwd=destination)
    require(run("git", "rev-parse", "HEAD", cwd=destination, capture=True).strip() == revision,
            f"Wrong external revision: {name}")
    for patch in sorted((RUNTIME / "patches" / name).glob("*.patch")):
        run("git", "apply", "--check", patch, cwd=destination)
        run("git", "apply", patch, cwd=destination)
    return destination


def git_blob(data):
    return hashlib.sha1(f"blob {len(data)}\0".encode("ascii") + data).hexdigest()


def patch_java_activity(source):
    # The complete input and output blob identities pin these exact Java source edits.
    activity = source / "SDLActivity.java"
    data = activity.read_bytes()
    require(git_blob(data) == JAVA_BLOBS[activity.name], "Unexpected original SDLActivity.java")
    text = data.decode("utf-8")
    edits = json.loads((BRIDGE / "SDLActivity.edits.json").read_text(encoding="utf-8"))
    for edit in edits:
        require(text.count(edit["old"]) == 1, "SDLActivity edit does not match exactly once")
        text = text.replace(edit["old"], edit["new"], 1)
    data = text.encode("utf-8")
    expected = "8062c2086295822f1fd9089e2401e07dec7c88b3"
    actual = git_blob(data)
    require(actual == expected, f"Unexpected patched SDLActivity.java: {actual}")
    activity.write_bytes(data)


def build_java(sdl, javac, jar, android_jar, work):
    source = work / "java"
    source.mkdir()
    for name, expected in JAVA_BLOBS.items():
        original = sdl / JAVA_PACKAGE / name
        data = original.read_bytes()
        blob = git_blob(data)
        require(blob == expected, f"Unexpected SDL Java source {name}: {blob}")
        (source / name).write_bytes(data)
    # Apply the managed-loop patch only to the generated Java copy, not the fetched dependency.
    patch_java_activity(source)
    bridge_sources = ("EtervaleSDLActivity.java", "ManagedSession.java")
    for name in bridge_sources:
        shutil.copyfile(BRIDGE / "src/org/libsdl/app" / name, source / name)
    classes = work / "classes"
    classes.mkdir()
    run(javac, "--release", "11", "-Werror", "-encoding", "UTF-8", "-classpath", android_jar,
        "-d", classes, *sorted(source.glob("*.java")))
    output = work / "sdl2-android.jar"
    run(jar, "--create", "--file", output, "--date=2026-01-01T00:00:00Z", "-C", classes, ".")
    with zipfile.ZipFile(output) as archive:
        names = archive.namelist()
        require(archive.testzip() is None and len(names) == len(set(names)), "Invalid Java archive")
        for name in (*JAVA_BLOBS, *bridge_sources):
            require("org/libsdl/app/" + name.replace(".java", ".class") in names, f"Missing Java class: {name}")
    return output


def elf_load_alignment(raw):
    require(len(raw) >= 64 and raw[:7] == b"\x7fELF\x02\x01\x01", "Expected little-endian ELF64")
    require(struct.unpack_from("<HHI", raw, 16) == (3, 183, 1), "Expected AArch64 shared ELF object")
    offset = struct.unpack_from("<Q", raw, 32)[0]
    size, count = struct.unpack_from("<HH", raw, 54)
    require(size == 56 and 0 < count < 65535 and offset + size * count <= len(raw), "Invalid ELF program headers")
    loads = []
    for index in range(count):
        kind, _, pos, address, _, files, memory, align = struct.unpack_from("<IIQQQQQQ", raw, offset + index * size)
        if kind == 1:
            require(align >= 16384 and align & (align - 1) == 0 and (address - pos) % align == 0,
                    f"Invalid ELF load alignment: {align:#x}")
            require(files <= memory and pos + files <= len(raw), "Invalid ELF segment file range")
            loads.append(align)
    require(loads, "Missing ELF load segments")
    return loads


def verify_runtime(path, readelf):
    loads = elf_load_alignment(path.read_bytes())
    dynamic = run(readelf, "--wide", "-d", path, capture=True)
    needed = re.findall(r"\(NEEDED\).*?\[([^]]+)\]", dynamic)
    allowed = {"libandroid.so", "liblog.so", "libdl.so", "libm.so", "libz.so", "libOpenSLES.so", "libEGL.so",
               "libGLESv1_CM.so", "libGLESv2.so", "libc.so", "libvulkan.so", "libaaudio.so", "libjnigraphics.so"}
    require("libc.so" in needed and set(needed) <= allowed, f"Unexpected native dependencies: {needed}")
    managed = (ROOT / "monogame/framework/MonoGame.Framework/Platform/Native/Graphics.Interop.Etervale.cs").read_text()
    expected = set(re.findall(r'EntryPoint\s*=\s*"([^"]+)"', managed))
    require("MGG_Etervale_RuntimeVersion" in expected, "Missing managed ABI declaration")
    expected.update({"Etervale_Android_PopTouch", "Etervale_Android_StartTextInput", "Etervale_Android_StopTextInput",
                     "Etervale_Android_GetDrawableSize", "Java_org_libsdl_app_SDLActivity_nativeRunMain",
                     "Java_org_libsdl_app_SDLActivity_nativeSetupJNI"})
    actual = set()
    for line in run(readelf, "--wide", "--dyn-syms", path, capture=True).splitlines():
        fields = line.split()
        if (len(fields) >= 8 and fields[0].endswith(":") and fields[6] != "UND"
                and fields[4] in ("GLOBAL", "WEAK") and fields[5] in ("DEFAULT", "PROTECTED")):
            actual.add(fields[7].split("@")[0])
    require(expected <= actual, f"Missing exported symbols: {sorted(expected - actual)}")
    print(f"PASS Android ELF: arm64, alignments {loads}, {len(expected)} required exports", flush=True)
    return {"alignment": loads, "needed": needed, "exports_checked": len(expected)}


def publish(source, destination):
    destination.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.NamedTemporaryFile(dir=destination.parent, delete=False) as handle:
        temporary = Path(handle.name)
    try:
        shutil.copyfile(source, temporary)
        temporary.replace(destination)
    finally:
        temporary.unlink(missing_ok=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--sdk", type=Path, required=True)
    parser.add_argument("--ndk", type=Path, required=True)
    parser.add_argument("--jdk", type=Path, required=True)
    parser.add_argument("--jobs", type=int, default=2)
    parser.add_argument("--diagnostic", action="store_true", help="Build validation-enabled runtime separately")
    parser.add_argument("--java-only", action="store_true", help="Rebuild Java against the existing verified ordinary runtime")
    args = parser.parse_args()
    require(args.jobs > 0, "--jobs must be positive")
    require(not (args.java_only and args.diagnostic), "--java-only uses the ordinary runtime record")
    sdk, ndk, jdk = (p.resolve(strict=True) for p in (args.sdk, args.ndk, args.jdk))
    require(properties(ndk / "source.properties").get("Pkg.Revision") == NDK_VERSION,
            f"Required NDK revision: {NDK_VERSION}")
    android_jar = sdk / f"platforms/android-{COMPILE_API}/android.jar"
    require(android_jar.is_file(), f"Install Android SDK platform {COMPILE_API}: {android_jar}")
    toolchain = ndk / "build/cmake/android.toolchain.cmake"
    require(toolchain.is_file(), f"Missing NDK toolchain: {toolchain}")
    javac, jar = executable(jdk / "bin", "javac"), executable(jdk / "bin", "jar")
    java = run(javac, "-version", capture=True).strip()
    require(re.match(rf"javac {JAVA_VERSION}(?:\.|$)", java), f"Required JDK {JAVA_VERSION}, found {java}")
    tools = [p for d in (ndk / "toolchains/llvm/prebuilt").iterdir() for p in
             (d / "bin/llvm-readelf", d / "bin/llvm-readelf.exe") if p.is_file()]
    require(len(tools) == 1, f"Expected one NDK llvm-readelf: {tools}")
    readelf = tools[0]
    pins = externals()
    output = ANDROID / "build"
    output.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="native-", dir=output) as temp:
        work = Path(temp)
        sdl = prepare_dependency("sdl2", pins["sdl2"], work)
        java_archive = build_java(sdl, javac, jar, android_jar, work)
        if args.java_only:
            record_path = output / "native-build.json"
            manifest = json.loads(record_path.read_text(encoding="utf-8"))
            destination = RUNTIME / "bin/android-arm64/libmgruntime.so"
            jar_path = BRIDGE / "sdl2-android.jar"
            require(manifest["diagnostic"] is False and manifest["ndk"] == NDK_VERSION
                    and manifest["native_api"] == NATIVE_API and manifest["compile_api"] == COMPILE_API,
                    "Expected the ordinary native build record")
            require(manifest["externals"] == {name: pin[1] for name, pin in pins.items()}, "Native dependency pins changed")
            require(hashlib.sha256(destination.read_bytes()).hexdigest() == manifest["native_sha256"],
                    "Runtime changed; run the ordinary native build")
            manifest["elf"] = verify_runtime(destination, readelf)
            manifest["java"] = java
            manifest["jar_sha256"] = hashlib.sha256(java_archive.read_bytes()).hexdigest()
            record = work / "manifest.json"
            record.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
            publish(java_archive, jar_path)
            publish(record, record_path)
            print(f"PASS Java-only bridge: {jar_path}; verified unchanged runtime: {destination}", flush=True)
            return
        faudio = prepare_dependency("faudio", pins["faudio"], work)
        common = [f"-DCMAKE_TOOLCHAIN_FILE={toolchain}", "-DANDROID_ABI=arm64-v8a",
                  f"-DANDROID_PLATFORM=android-{NATIVE_API}", "-DANDROID_STL=c++_static",
                  "-DCMAKE_BUILD_TYPE=Release", "-DCMAKE_POSITION_INDEPENDENT_CODE=ON"]
        sdl_build, faudio_build, native_build = work / "sdl-build", work / "faudio-build", work / "runtime-build"
        run("cmake", "-S", sdl, "-B", sdl_build, *common,
            "-DSDL_STATIC=ON", "-DSDL_SHARED=OFF", "-DSDL_TEST=OFF", "-DSDL_VULKAN=ON")
        run("cmake", "--build", sdl_build, "--parallel", args.jobs)
        run("cmake", "-S", faudio, "-B", faudio_build, *common, "-DBUILD_SHARED_LIBS=OFF", "-DBUILD_SDL3=OFF",
            f"-DCMAKE_C_STANDARD_INCLUDE_DIRECTORIES={sdl / 'include'}")
        run("cmake", "--build", faudio_build, "--parallel", args.jobs)
        run("cmake", "-S", ANDROID / "EtervaleNativeRuntime", "-B", native_build, *common,
            f"-DETERVALE_SDL_SOURCE={sdl}", f"-DETERVALE_FAUDIO_SOURCE={faudio}",
            f"-DETERVALE_SDL_STATIC={find_one(sdl_build, 'libSDL2.a')}",
            f"-DETERVALE_FAUDIO_STATIC={find_one(faudio_build, 'libFAudio.a')}",
            f"-DETERVALE_VK_VALIDATION={'ON' if args.diagnostic else 'OFF'}")
        run("cmake", "--build", native_build, "--parallel", args.jobs)
        library = find_one(native_build, "libmgruntime.so")
        details = verify_runtime(library, readelf)
        destination = (output / "diagnostic/libmgruntime.so" if args.diagnostic else
                       RUNTIME / "bin/android-arm64/libmgruntime.so")
        jar_path = BRIDGE / "sdl2-android.jar"
        manifest = {"ndk": NDK_VERSION, "native_api": NATIVE_API, "compile_api": COMPILE_API,
                    "java": java, "externals": {name: pin[1] for name, pin in pins.items()},
                    "diagnostic": args.diagnostic, "elf": details,
                    "native_sha256": hashlib.sha256(library.read_bytes()).hexdigest(),
                    "jar_sha256": hashlib.sha256(java_archive.read_bytes()).hexdigest()}
        record = work / "manifest.json"
        record.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
        publish(library, destination)
        publish(java_archive, jar_path)
        publish(record, output / ("diagnostic-build.json" if args.diagnostic else "native-build.json"))
        print(json.dumps(manifest, indent=2), flush=True)
        print(f"PASS native runtime and Java bridge: {destination}; {jar_path}", flush=True)


if __name__ == "__main__":
    try:
        main()
    except (ValueError, OSError, subprocess.CalledProcessError) as error:
        raise SystemExit(f"Android build failed: {error}") from error
