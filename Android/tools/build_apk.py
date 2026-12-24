#!/usr/bin/env python3
"""Compile current DesktopVK content, build the shared Android client and validate its Debug or Release APK."""
import argparse
import hashlib
import json
from pathlib import Path, PurePosixPath
import re
import struct
import subprocess
import tempfile
import zipfile

from build_native import (ANDROID, BRIDGE, COMPILE_API, NATIVE_API, NDK_VERSION, ROOT, RUNTIME,
                          elf_load_alignment, executable, externals, find_one, properties, publish,
                          require, run, verify_runtime)

PROJECT = ANDROID / "EtervaleAndroidGame/EtervaleAndroidGame.csproj"
CONTENT = ROOT / "Client/PristonTale/Content"
APP_ID = "com.etervale.game"
ABI = "arm64-v8a"
# The pinned native/Java bridge still compiles against COMPILE_API (36).
MANAGED_COMPILE_API = 37
TARGET_API = 36
BUILD_TOOLS = "37.0.0"


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest() if hasattr(hashlib, "file_digest") else sha256_stream(stream)


def sha256_stream(stream):
    value = hashlib.sha256()
    for block in iter(lambda: stream.read(1024 * 1024), b""):
        value.update(block)
    return value.hexdigest()


def content_names(mgcb):
    expected = set()
    for line in mgcb.read_text(encoding="utf-8").splitlines():
        if line.startswith("/copy:"):
            raise ValueError("Content copy entries require an explicit Android packaging policy")
        if not line.startswith("/build:"):
            continue
        value = line.removeprefix("/build:").split(";")[-1]
        path = PurePosixPath(value.strip().strip('"').replace("\\", "/")).with_suffix(".xnb")
        require(not path.is_absolute() and ".." not in path.parts, f"Invalid content output: {path}")
        require(path.as_posix() not in expected, f"Duplicate content output: {path}")
        expected.add(path.as_posix())
    require("Fonts/UI.xnb" in expected and any(p.startswith("Effects/") for p in expected), "Incomplete Content.mgcb")
    return expected


def inventory_content(stage, expected):
    paths = {p.relative_to(stage).as_posix(): p for p in stage.rglob("*.xnb") if p.is_file()}
    require(set(paths) == expected, f"Content mismatch: missing={sorted(expected - paths.keys())}, extra={sorted(paths.keys() - expected)}")
    for name, path in paths.items():
        with path.open("rb") as stream:
            require(stream.read(3) == b"XNB", f"Invalid XNB: {name}")
    return {name: digest(path) for name, path in sorted(paths.items())}


def validate_native_inputs(runtime, jar, record_path):
    record = json.loads(record_path.read_text(encoding="utf-8"))
    require(record["diagnostic"] is False and record["ndk"] == NDK_VERSION
            and record["native_api"] == NATIVE_API and record["compile_api"] == COMPILE_API,
            "Expected the ordinary native build record")
    require(record["externals"] == {name: entry[1] for name, entry in externals().items()}, "Native dependency pins changed")
    require(digest(runtime) == record["native_sha256"], "Runtime changed; rerun build-native")
    require(digest(jar) == record["jar_sha256"], "Java bridge changed; rerun build-native")
    return record


def zip_data_offset(stream, entry):
    stream.seek(entry.header_offset)
    header = stream.read(30)
    require(len(header) == 30 and header[:4] == b"PK\x03\x04", f"Invalid local ZIP header: {entry.filename}")
    name_len, extra_len = struct.unpack_from("<HH", header, 26)
    return entry.header_offset + 30 + name_len + extra_len


def inspect_apk(apk, expected_content, extracted_runtime):
    libraries = {}
    with zipfile.ZipFile(apk) as archive, apk.open("rb") as raw:
        entries = archive.infolist()
        names = [entry.filename for entry in entries]
        require(len(names) == len(set(names)), "Duplicate APK entries")
        require("AndroidManifest.xml" in names and "classes.dex" in names, "Incomplete APK")
        require(archive.testzip() is None, "APK CRC validation failed")
        prefix = "assets/Content/"
        packaged = {name[len(prefix):] for name in names if name.startswith(prefix) and not name.endswith("/")}
        require(packaged == set(expected_content), f"Packaged Content mismatch: {sorted(packaged ^ set(expected_content))}")
        for name, checksum in expected_content.items():
            with archive.open(prefix + name) as stream:
                require(sha256_stream(stream) == checksum, f"APK XNB changed: {name}")
        require(not any(name.startswith("assets/assets/") for name in names), "Raw game asset tree in APK")
        for entry in entries:
            if not entry.filename.startswith("lib/") or entry.is_dir():
                continue
            parts = entry.filename.split("/")
            require(len(parts) == 3 and parts[1] == ABI and parts[2].endswith(".so"), f"Unexpected ABI or library: {entry.filename}")
            require(entry.compress_type == zipfile.ZIP_STORED, f"Compressed native library: {entry.filename}")
            require(zip_data_offset(raw, entry) % 16384 == 0, f"APK native ZIP alignment is not 16 KiB: {entry.filename}")
            data = archive.read(entry)
            libraries[parts[2]] = {"sha256": hashlib.sha256(data).hexdigest(), "load_alignments": elf_load_alignment(data)}
            if parts[2] == "libmgruntime.so":
                extracted_runtime.write_bytes(data)
        require("libmgruntime.so" in libraries, "Packaged runtime missing")
        require({"libcoreclr.so", "libclrjit.so"} <= libraries.keys(), "Packaged .NET 11 CoreCLR/JIT runtime missing")
        require("libmonosgen-2.0.so" not in libraries, "Unexpected Mono runtime in .NET 11 APK")
        require(not any(re.match(r"lib(?:sdl2|faudio)(?:[.-]|$)", name, re.I) for name in libraries),
                "SDL2 and FAudio must be linked into mgruntime, not packaged separately")
        require(not any("VkLayer" in name for name in libraries), "Validation layer in ordinary APK")
    return libraries


def validate_badging(badging, configuration="Debug"):
    packages = re.findall(r"^package:\s+name='([^']+)'(?:\s|$)", badging, re.MULTILINE)
    minimums = re.findall(r"^(?:minSdkVersion|sdkVersion):\s*'([^']+)'\s*$", badging, re.MULTILINE)
    require(packages == [APP_ID], f"Unexpected package identity: expected {APP_ID}; found {packages!r}")
    require(bool(minimums) and all(value == str(NATIVE_API) for value in minimums),
            f"Unexpected minimum SDK: expected {NATIVE_API}; found {minimums!r}")
    targets = re.findall(r"^targetSdkVersion:\s*'([^']+)'\s*$", badging, re.MULTILINE)
    require(targets == [str(TARGET_API)], f"Unexpected target SDK: expected {TARGET_API}; found {targets!r}")
    if configuration == "Release":
        require(not re.search(r"^application-debuggable\b", badging, re.MULTILINE), "Release APK is debuggable")
    print(f"PASS APK identity: {packages[0]}; minimum SDK {NATIVE_API}; target SDK {TARGET_API}", flush=True)


def build_profile(configuration, local_server):
    require(not local_server or configuration == "Release", "--local-server is only valid with --configuration Release")
    return "Release-LocalServer" if local_server else configuration


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--sdk", type=Path, required=True)
    parser.add_argument("--ndk", type=Path, required=True)
    parser.add_argument("--jdk", type=Path, required=True)
    parser.add_argument("--build-tools", default=BUILD_TOOLS)
    parser.add_argument("--configuration", choices=("Debug", "Release"), default="Debug",
                        help="Release uses full trimming by default; APKs are development-signed")
    parser.add_argument("--local-server", action="store_true",
                        help="Experimental Release with the complete local server (no managed trimming or ReadyToRun)")
    args = parser.parse_args()
    profile = build_profile(args.configuration, args.local_server)
    local_server = args.configuration == "Debug" or args.local_server
    sdk, ndk, jdk = (p.resolve(strict=True) for p in (args.sdk, args.ndk, args.jdk))
    require(re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+", args.build_tools), "Specify an installed stable build-tools version")
    tools = sdk / "build-tools" / args.build_tools
    for api in (COMPILE_API, MANAGED_COMPILE_API):
        require((sdk / f"platforms/android-{api}/android.jar").is_file(), f"Android SDK platform {api} is required")
    dotnet_sdk = run("dotnet", "--version", cwd=ROOT, capture=True).strip()
    require(dotnet_sdk.startswith("11."), f"Select the .NET 11 SDK before building Android; found {dotnet_sdk}")
    require(properties(ndk / "source.properties")["Pkg.Revision"] == NDK_VERSION, f"Required NDK: {NDK_VERSION}")
    java = executable(jdk / "bin", "java")
    require(re.match(r"javac 21(?:\.|$)", run(executable(jdk / "bin", "javac"), "-version", capture=True).strip()), "Required JDK 21")
    zipalign, aapt2 = executable(tools, "zipalign"), executable(tools, "aapt2")
    signer = tools / "lib/apksigner.jar"
    require(signer.is_file(), f"Missing {signer}")
    readelfs = [p for d in (ndk / "toolchains/llvm/prebuilt").iterdir() for p in
                (d / "bin/llvm-readelf", d / "bin/llvm-readelf.exe") if p.is_file()]
    require(len(readelfs) == 1, "Expected one NDK llvm-readelf")
    runtime = RUNTIME / "bin/android-arm64/libmgruntime.so"
    jar = BRIDGE / "sdl2-android.jar"
    build = ANDROID / "build"
    native_record = validate_native_inputs(runtime, jar, build / "native-build.json")
    verify_runtime(runtime, readelfs[0])
    with tempfile.TemporaryDirectory(prefix="apk-", dir=build) as temp:
        work = Path(temp)
        stage = work / "content"
        stage.mkdir()
        run("dotnet", "tool", "restore", cwd=ROOT)
        run("dotnet", "build", ROOT / "monogame/pipeline/MonoGame.Effect.Processor/MonoGame.Effect.Processor.csproj",
            "-c", "Release", "-m:1", "-warnaserror", cwd=ROOT)
        expected = content_names(CONTENT / "Content.mgcb")
        run("dotnet", "tool", "run", "mgcb", "--", "/@:Content.mgcb", f"/outputDir:{stage}",
            f"/intermediateDir:{work / 'content-obj'}", "/rebuild", cwd=CONTENT)
        content = inventory_content(stage, expected)
        print(f"PASS current Content.mgcb: {len(content)} XNBs", flush=True)
        run("dotnet", "build", PROJECT, "-c", args.configuration, "-m:1", "-warnaserror", "--artifacts-path", work / "artifacts",
            f"-p:AndroidSdkDirectory={sdk}", f"-p:AndroidNdkDirectory={ndk}", f"-p:JavaSdkDirectory={jdk}",
            f"-p:AndroidSdkBuildToolsVersion={args.build_tools}", f"-p:EtervaleContentRoot={stage}",
            f"-p:EtervaleLocalServer={'true' if local_server else 'false'}", cwd=ROOT)
        apk = find_one(work / "artifacts/bin", f"{APP_ID}-Signed.apk")
        run(zipalign, "-c", "-P", "16", "4", apk)
        run(java, "-jar", signer, "verify", "--verbose", apk)
        badging = run(aapt2, "dump", "badging", apk, capture=True)
        validate_badging(badging, args.configuration)
        extracted_runtime = work / "libmgruntime.so"
        libraries = inspect_apk(apk, content, extracted_runtime)
        verify_runtime(extracted_runtime, readelfs[0])
        # The SDK can strip native binaries, so record both input and packaged digests rather than assuming byte identity.
        record = {"configuration": args.configuration, "profile": profile, "local_server": local_server, "package": APP_ID, "min_api": NATIVE_API, "build_tools": args.build_tools,
                  "managed_compile_api": MANAGED_COMPILE_API, "target_api": TARGET_API, "dotnet_sdk": dotnet_sdk,
                  "native_input": native_record, "content": content, "libraries": libraries, "apk_sha256": digest(apk)}
        manifest = work / "apk-build.json"
        manifest.write_text(json.dumps(record, indent=2) + "\n", encoding="utf-8")
        destination = build / "apk" / f"{APP_ID}-{profile}.apk"
        publish(apk, destination)
        record_name = "apk-build.json" if profile == "Debug" else f"apk-build-{profile}.json"
        publish(manifest, build / record_name)
        print(f"PASS Android {profile} APK: {destination}; {len(content)} XNBs; "
              f"{len(libraries)} aligned native libraries", flush=True)


if __name__ == "__main__":
    try:
        main()
    except (ValueError, KeyError, OSError, subprocess.CalledProcessError, zipfile.BadZipFile) as error:
        raise SystemExit(f"Android APK build failed: {error}") from error
